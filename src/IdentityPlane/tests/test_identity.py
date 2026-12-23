#!/usr/bin/env python3
"""Run Identity protocol and administration checks against disposable PostgreSQL."""
import concurrent.futures
import json
import os
import re
import secrets
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import uuid

from oidc_client import (
    CONSOLE_CLIENT, CONSOLE_REDIRECT, ISSUER, REDIRECT, WEB_CLIENT, LoginForm,
    auth_query, browser, error_redirect, get_code, get_human, jwt_claims, machine_credentials, ok, request, token,
)


def test_protocol():
    configured = json.loads(os.environ.get("WION_IDENTITY_MCP_CLIENTS_JSON", "[]"))
    machine_scope = configured[0]["scope"] if configured else "mcp_erp_read"
    client = browser()
    deadline = time.monotonic() + 45
    while True:
        try:
            status, _, body = request(client, "/.well-known/openid-configuration")
            if status not in (502, 503, 504):
                break
        except (OSError, urllib.error.URLError):
            pass
        if time.monotonic() >= deadline:
            raise RuntimeError("Identity discovery did not become ready.")
        time.sleep(0.5)
    assert status == 200
    discovery = json.loads(body)
    assert discovery["issuer"].rstrip("/") == ISSUER
    assert "S256" in discovery["code_challenge_methods_supported"]
    ok("discovery + S256 advertised")

    url, _ = auth_query()
    status, headers, _ = request(client, url)
    assert error_redirect(status, headers), "missing PKCE must be rejected"
    url, _ = auth_query(secrets.token_urlsafe(48), "https://evil.invalid/callback")
    status, headers, _ = request(client, url)
    assert status >= 400 and not headers.get("Location", "").startswith("https://evil.invalid")
    ok("missing PKCE and unregistered redirect rejected")

    verifier = secrets.token_urlsafe(48)
    code = get_code(client, verifier)
    status, _ = token(client, grant_type="authorization_code", client_id="wionagent-web",
        code=code, redirect_uri=REDIRECT, code_verifier=secrets.token_urlsafe(48))
    assert status == 400
    ok("wrong PKCE rejected")
    verifier = secrets.token_urlsafe(48)
    code = get_code(client, verifier)
    exchange = {"grant_type": "authorization_code", "client_id": "wionagent-web",
                "code": code, "redirect_uri": REDIRECT, "code_verifier": verifier}
    status, issued = token(client, **exchange)
    assert status == 200 and "access_token" in issued
    claims = jwt_claims(issued["access_token"])
    aud = claims["aud"]
    assert (aud == "wionagent-api" or aud == ["wionagent-api"]) and claims["wion_actor_type"] == "human"
    status, _ = token(client, **exchange)
    assert status == 400
    ok("authenticated authorization code, audience, single-use code")
    # OpenIddict may revoke tokens tied to a replayed code. Use a fresh grant for refresh validation.
    verifier = secrets.token_urlsafe(48)
    status, issued = token(client, **dict(exchange, code=get_code(client, verifier), code_verifier=verifier))
    assert status == 200
    refresh = issued.get("refresh_token")
    assert refresh, "offline_access should issue refresh token"
    status, _ = token(client, grant_type="refresh_token", client_id="wionagent-web", refresh_token=refresh, scope=machine_scope)
    assert status == 400
    status, refreshed = token(client, grant_type="refresh_token", client_id="wionagent-web", refresh_token=refresh)
    assert status == 200 and "access_token" in refreshed
    ok("refresh succeeds without scope elevation")

    profile, machine_form = machine_credentials(client, refreshed["access_token"])
    status, machine_tokens = token(client, **machine_form)
    assert status == 200
    machine = jwt_claims(machine_tokens["access_token"])
    aud = machine["aud"]
    assert aud in (profile["resource"], [profile["resource"]])
    assert machine["wion_actor_type"] == "machine" and machine["org"] == profile["organizationId"]
    assert machine["project"] == profile["projectId"] and machine["sub"] == "service:" + profile["clientId"]
    for override in [{"client_secret": "bad-secret"}, {"scope": "wionagent_api"},
                     {"client_id": "unknown-client"}, {"resource": "wionagent-api"},
                     {"grant_type": "urn:ietf:params:oauth:grant-type:token-exchange"}]:
        status, _ = token(client, **dict(machine_form, **override))
        assert status in (400, 401)
    ok("client credentials are bound to their exact resource, scope and project")

    def refresh_once(_):
        return token(browser(), grant_type="refresh_token", client_id="wionagent-web",
                     refresh_token=refreshed["refresh_token"])[0]

    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        assert sorted(pool.map(refresh_once, range(2))) == [200, 400], "Only one concurrent refresh may redeem a token"
    ok("concurrent refresh was redeemed exactly once")


def refresh(client, issued, client_id=WEB_CLIENT):
    return token(client, grant_type="refresh_token", client_id=client_id, refresh_token=issued["refresh_token"])


def query_json(client, path, expected=200, **options):
    status, _, body = request(client, path, **options)
    assert status == expected, f"{path}: expected {expected}, got {status}"
    return json.loads(body) if body else None


def test_console_and_user_administration():
    operator = browser()
    for path in ("/identity/", "/identity/callback"):
        status, _, html = request(operator, path)
        assert status == 200 and '<base href="/identity/">' in html, "Identity Console entry point missing"
        script = re.search(r'<script[^>]+src="([^"]+)"', html)
        assert script, "Identity Console JavaScript bundle missing"
        asset = urllib.parse.urljoin(ISSUER + "/identity/", script[1])
        with operator.open(asset, timeout=8) as response:
            assert response.status == 200 and "javascript" in response.headers.get("Content-Type", "")
            assert response.read(32), "Identity Console bundle was empty"

    issued = get_human(operator, client_id=CONSOLE_CLIENT, redirect=CONSOLE_REDIRECT)
    access = {"bearer": issued["access_token"]}
    profile = query_json(operator, "/v1/identity/me", **access)
    assert profile["subject"] == os.environ.get("WION_IDENTITY_SEED_SUBJECT", "local:platform-admin")
    configuration = query_json(operator, "/v1/identity/configuration", **access)
    assert configuration["consoleClientId"] == CONSOLE_CLIENT
    assert configuration["redirectUri"] == CONSOLE_REDIRECT
    assert configuration["issuer"].rstrip("/") == ISSUER
    assert request(operator, "/v1/identity/me")[0] == 401

    name = "identity-smoke-" + uuid.uuid4().hex
    password = "Aa1!" + secrets.token_urlsafe(24)
    user = query_json(operator, "/v1/identity/users", **access, json_body={"username": name, "password": password})
    user_path = "/v1/identity/users/" + user["subject"]
    directory = "/v1/identity/users?search=" + name
    member = browser()
    member_tokens = get_human(member, username=name, password=password)
    assert request(member, "/v1/identity/me", bearer=member_tokens["access_token"])[0] == 403
    assert request(member, "/v1/identity/users", bearer=member_tokens["access_token"],
                   json_body={"username": name, "password": password})[0] == 403

    query_json(operator, user_path + "/revoke-sessions", 204, **access, method="POST")
    assert refresh(member, member_tokens)[0] == 400, "revoked user session could still refresh"
    member_tokens = get_human(browser(), username=name, password=password)
    query_json(operator, user_path + "/disable", 204, **access, method="POST")
    assert query_json(operator, directory, **access)["items"][0]["status"] == "disabled"
    assert refresh(browser(), member_tokens)[0] == 400, "disabled user session could still refresh"
    query_json(operator, user_path + "/enable", 204, **access, method="POST")
    assert query_json(operator, directory, **access)["items"][0]["status"] == "active"
    get_human(browser(), username=name, password=password)
    ok("Identity Console loads and its PKCE client allows only the Identity administrator to manage users and sessions")


def test_client_administration():
    client = browser()
    human = get_human(client)
    profile, form = machine_credentials(client, human["access_token"], use_configured=False)
    status, machine = token(client, **form)
    assert status == 200
    secret = os.environ.get("WION_ERP_INTROSPECTION_SECRET", "local-only-erp-introspection-secret-01")
    introspection = {"client_id": "wionagent-erp", "client_secret": secret}

    def is_active(access):
        response = query_json(client, "/connect/introspect", form=dict(introspection, token=access))
        return response["active"]

    assert is_active(machine["access_token"])
    directory = query_json(client, "/v1/identity/clients?search=" + profile["clientId"], bearer=human["access_token"])
    registered, = directory["items"]
    assert registered["revision"] == "1" and registered["projectId"] == profile["projectId"]
    assert form["client_secret"] not in json.dumps(directory)
    path = "/v1/identity/clients/" + profile["clientId"] + "/credential"
    change = {"bearer": human["access_token"], "method": "PUT"}
    rotated = query_json(client, path, **change, json_body={"expectedRevision": 1, "revoke": False})
    assert rotated["revision"] == 2
    assert token(client, **form)[0] in (400, 401)
    assert not is_active(machine["access_token"])
    query_json(client, path, 409, **change, json_body={"expectedRevision": 1, "revoke": True})
    status, replacement = token(client, **dict(form, client_secret=rotated["secret"]))
    assert status == 200 and is_active(replacement["access_token"])
    query_json(client, path, 204, **change, json_body={"expectedRevision": 2, "revoke": True})
    assert not is_active(replacement["access_token"])
    revoked, = query_json(client, "/v1/identity/clients?search=" + profile["clientId"],
                          bearer=human["access_token"])["items"]
    assert revoked["revision"] == "3" and not revoked["enabled"]
    ok("client rotation and revocation update the persisted revision and invalidate issued tokens")


def test_restart(compose):
    client = browser()
    issued = get_human(client)
    subject = query_json(client, "/v1/identity/me", bearer=issued["access_token"])["subject"]
    discovery = query_json(client, "/.well-known/openid-configuration")
    keys = query_json(client, discovery["jwks_uri"])["keys"]
    assert keys, "OIDC signing key is missing"

    subprocess.run([*compose, "stop", "identity-api", "postgres"], check=True)
    subprocess.run([*compose, "rm", "--force", "identity-api"], check=True)
    subprocess.run([*compose, "up", "-d", "--no-recreate", "--wait", "--wait-timeout", "120", "identity-api"], check=True)

    assert query_json(client, discovery["jwks_uri"])["keys"] == keys, "OIDC key ring changed after recreate"
    assert query_json(client, "/v1/identity/me", bearer=issued["access_token"])["subject"] == subject
    assert refresh(client, issued)[0] == 200, "refresh token did not survive API recreation"
    get_human(client, expect_login=False)
    ok("signing keys, tokens and the browser cookie survive PostgreSQL restart and API recreation")


def test_logout():
    client = browser()
    issued = get_human(client)
    status, _, html = request(client, "/connect/logout")
    assert status == 200
    form = LoginForm()
    form.feed(html)
    assert request(client, "/connect/logout", {})[0] == 400
    assert request(client, "/connect/logout", form.fields)[0] in (200, 204, 302)
    assert refresh(client, issued)[0] == 400
    assert request(client, "/v1/identity/me", bearer=issued["access_token"])[0] == 401
    ok("CSRF-protected logout revokes the access and refresh tokens")


if __name__ == "__main__":
    test_protocol()
    test_console_and_user_administration()
    test_client_administration()
    if len(sys.argv) > 1:
        test_restart(sys.argv[1:])
    test_logout()
