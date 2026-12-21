#!/usr/bin/env python3
"""Real HTTP protocol checks. Start compose.identity.yaml or host-run Identity.Api first.
Uses no external packages. Never prints tokens, credentials or authorization codes."""
import base64
import concurrent.futures
import hashlib
import html.parser
import http.cookiejar
import json
import os
import secrets
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ISSUER = os.environ.get("WION_TEST_IDENTITY_ISSUER", "http://127.0.0.1:8092").rstrip("/")
REDIRECT = os.environ.get("WION_TEST_IDENTITY_REDIRECT", "http://127.0.0.1:8091/callback")
USERNAME = os.environ.get("WION_IDENTITY_SEED_USERNAME", "admin")
PASSWORD = os.environ["WION_IDENTITY_SEED_PASSWORD"]
CONTROL = os.environ.get("WION_TEST_OIDC_CONTROL_BASE_URL")

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None

class LoginForm(html.parser.HTMLParser):
    def __init__(self):
        super().__init__()
        self.fields = {}
    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if tag == "input" and fields.get("type") == "hidden":
            self.fields[fields["name"]] = fields.get("value", "")

def browser():
    return urllib.request.build_opener(NoRedirect(),
        urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))

def request(opener, url, form=None, bearer=None):
    if url.startswith("/"):
        url = ISSUER + url
    headers = {"Accept": "application/json"}
    if bearer:
        headers["Authorization"] = "Bearer " + bearer
    data = None if form is None else urllib.parse.urlencode(form).encode()
    req = urllib.request.Request(url, data=data, headers=headers)
    try:
        response = opener.open(req, timeout=8)
    except urllib.error.HTTPError as exc:
        response = exc
    with response:
        return response.code, response.headers, response.read(131072).decode()

def ok(label):
    print("PASS:", label, flush=True)

def jwt_claims(token):
    part = token.split(".")[1]
    return json.loads(base64.urlsafe_b64decode(part + "=" * (-len(part) % 4)))

def token(opener, **form):
    status, _, body = request(opener, "/connect/token", form)
    return status, json.loads(body)

def auth_query(verifier=None, redirect=REDIRECT, scope="openid profile offline_access wionagent_api"):
    params = {"client_id": "wionagent-web", "redirect_uri": redirect, "response_type": "code",
              "scope": scope, "state": secrets.token_urlsafe(24)}
    if verifier:
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
        params.update(code_challenge=challenge, code_challenge_method="S256")
    return "/connect/authorize?" + urllib.parse.urlencode(params), params["state"]

def error_redirect(status, headers):
    return status >= 400 or "error" in urllib.parse.parse_qs(urllib.parse.urlparse(headers.get("Location", "")).query)

def get_code(opener, verifier):
    url, expected_state = auth_query(verifier)
    status, headers, _ = request(opener, url)
    if status == 302 and "/login" in headers.get("Location", ""):
        login = headers["Location"]
        status, _, html = request(opener, login)
        assert status == 200, "login page failed"
        form = LoginForm()
        form.feed(html)
        assert "__RequestVerificationToken" in form.fields, "missing login antiforgery field"
        bad, _, _ = request(opener, "/login", {"username": USERNAME, "password": PASSWORD, "returnUrl": url})
        assert bad == 400, "missing CSRF token must fail"
        status, headers, _ = request(opener, "/login", dict(form.fields, username=USERNAME, password=PASSWORD))
        assert status == 302, "valid login should redirect"
        status, headers, _ = request(opener, headers["Location"])
    assert status == 302, "authorization did not redirect"
    target = urllib.parse.urlparse(headers["Location"])
    assert urllib.parse.urlunparse(target._replace(query="", fragment="")) == REDIRECT, "wrong redirect"
    q = urllib.parse.parse_qs(target.query)
    assert q.get("state") == [expected_state] and "code" in q, "state/code validation failed"
    return q["code"][0]

def main():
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

    if configured:
        client_config = configured[0]
        machine_id = client_config["clientId"]
        machine_secret = os.environ[client_config["secretEnv"]]
    else:
        machine_id = "oidc-smoke-" + uuid.uuid4().hex
        client_config = {"organizationId": str(uuid.uuid4()), "projectId": str(uuid.uuid4()), "resource": "wionagent-erp"}
        body = {"clientId": machine_id, "organizationId": client_config["organizationId"],
                "projectId": client_config["projectId"], "audience": client_config["resource"], "scope": machine_scope}
        registration = urllib.request.Request(ISSUER + "/v1/identity/clients", data=json.dumps(body).encode(),
            headers={"Content-Type": "application/json", "Authorization": "Bearer " + refreshed["access_token"]})
        with client.open(registration, timeout=15) as response:
            machine_secret = json.load(response)["secret"]

    machine_form = {"grant_type": "client_credentials", "client_id": machine_id, "client_secret": machine_secret, "scope": machine_scope}
    status, machine_tokens = token(client, **machine_form)
    assert status == 200
    machine = jwt_claims(machine_tokens["access_token"])
    aud = machine["aud"]
    assert (aud == client_config["resource"] or aud == [client_config["resource"]])
    assert machine["wion_actor_type"] == "machine" and machine["org"] == client_config["organizationId"]
    assert machine["project"] == client_config["projectId"] and machine["sub"].startswith("service:")
    for override in [{"client_secret": "bad-secret"}, {"scope": "wionagent_api"},
                     {"client_id": "unknown-client"}, {"resource": "wionagent-api"},
                     {"grant_type": "urn:ietf:params:oauth:grant-type:token-exchange"}]:
        status, _ = token(client, **dict(machine_form, **override))
        assert status == 400 or status == 401
    ok("client credentials, wrong secret/scope/client/resource, token exchange fail closed")

    if CONTROL:
        url = CONTROL.rstrip("/") + "/v1/organizations"
        assert request(client, url)[0] == 401
        assert request(client, url, bearer=refreshed["access_token"])[0] == 200
        assert request(client, url, bearer=machine_tokens["access_token"])[0] == 401
        assert request(client, url, bearer=issued["id_token"])[0] == 401
        bad = refreshed["access_token"].split(".")
        bad[2] = ("B" if bad[2][0] == "A" else "A") + bad[2][1:]
        assert request(client, url, bearer=".".join(bad))[0] == 401
        ok("Control Plane validates signed human API tokens and rejects ID/machine/tampered/missing tokens")
    else:
        print("SKIP: Control Plane integration (set WION_TEST_OIDC_CONTROL_BASE_URL)")

    def refresh_once(_):
        return token(browser(), grant_type="refresh_token", client_id="wionagent-web",
                     refresh_token=refreshed["refresh_token"])[0]

    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        assert sorted(pool.map(refresh_once, range(2))) == [200, 400], "Only one concurrent refresh may redeem a token"
    ok("concurrent refresh was redeemed exactly once")
    print("OAuth2 protocol smoke finished.")

if __name__ == "__main__":
    main()
