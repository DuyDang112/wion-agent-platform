"""HTTP client for the disposable Identity and cross-plane smoke suites."""
import base64
import hashlib
import html.parser
import http.cookiejar
import json
import os
import secrets
import urllib.error
import urllib.parse
import urllib.request
import uuid

ISSUER = os.environ.get("WION_TEST_IDENTITY_ISSUER", "http://127.0.0.1:8092").rstrip("/")
REDIRECT = os.environ.get("WION_TEST_IDENTITY_REDIRECT", "http://127.0.0.1:8091/callback")
USERNAME = os.environ.get("WION_IDENTITY_SEED_USERNAME", "admin")
PASSWORD = os.environ["WION_IDENTITY_SEED_PASSWORD"]
WEB_CLIENT = "wionagent-web"
CONSOLE_CLIENT = "wionagent-identity-console"
CONSOLE_REDIRECT = ISSUER + "/identity/callback"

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

def request(opener, url, form=None, bearer=None, *, json_body=None, method=None):
    if url.startswith("/"):
        url = ISSUER + url
    headers = {"Accept": "application/json"}
    if bearer:
        headers["Authorization"] = "Bearer " + bearer
    data = None if form is None else urllib.parse.urlencode(form).encode()
    if json_body is not None:
        data = json.dumps(json_body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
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

def auth_query(verifier=None, redirect=REDIRECT, *, client_id=WEB_CLIENT):
    scope = "openid profile offline_access wionagent_api"
    params = {"client_id": client_id, "redirect_uri": redirect, "response_type": "code",
              "scope": scope, "state": secrets.token_urlsafe(24)}
    if verifier:
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
        params.update(code_challenge=challenge, code_challenge_method="S256")
    return "/connect/authorize?" + urllib.parse.urlencode(params), params["state"]

def error_redirect(status, headers):
    return status >= 400 or "error" in urllib.parse.parse_qs(urllib.parse.urlparse(headers.get("Location", "")).query)

def get_code(opener, verifier, *, client_id=WEB_CLIENT, redirect=REDIRECT,
             username=USERNAME, password=PASSWORD, expect_login=True):
    url, expected_state = auth_query(verifier, redirect, client_id=client_id)
    status, headers, _ = request(opener, url)
    location = headers.get("Location", "")
    path = urllib.parse.urlparse(location).path
    if status == 302 and path in ("/login", "/identity/sign-in"):
        assert expect_login, "the existing browser session stopped working"
        if path == "/identity/sign-in":
            status, _, body = request(opener, "/identity/interaction/login?" + urllib.parse.urlencode({"returnUrl": url}))
            assert status == 200, "console login antiforgery endpoint failed"
            csrf = json.loads(body)
            fields = {csrf["name"]: csrf["value"], "returnUrl": url}
        else:
            status, _, html = request(opener, location)
            assert status == 200, "login page failed"
            form = LoginForm()
            form.feed(html)
            assert "__RequestVerificationToken" in form.fields, "missing login antiforgery field"
            fields = form.fields

        bad, _, _ = request(opener, "/login", {"username": username, "password": password, "returnUrl": url})
        assert bad == 400, "missing CSRF token must fail"
        status, headers, _ = request(opener, "/login", dict(fields, username=username, password=password))
        assert status == 302, "valid login should redirect"
        status, headers, _ = request(opener, headers["Location"])

    assert status == 302, "authorization did not redirect"
    target = urllib.parse.urlparse(headers["Location"])
    assert urllib.parse.urlunparse(target._replace(query="", fragment="")) == redirect, "wrong redirect"
    query = urllib.parse.parse_qs(target.query)
    assert query.get("state") == [expected_state] and "code" in query, "state/code validation failed"
    return query["code"][0]


def get_human(opener, *, client_id=WEB_CLIENT, redirect=REDIRECT, **login):
    verifier = secrets.token_urlsafe(48)
    code = get_code(opener, verifier, client_id=client_id, redirect=redirect, **login)
    status, issued = token(opener, grant_type="authorization_code", client_id=client_id,
                           code=code, redirect_uri=redirect, code_verifier=verifier)
    assert status == 200, "authorization code exchange failed"
    return issued


def machine_credentials(opener, human_access, *, use_configured=True):
    configured = json.loads(os.environ.get("WION_IDENTITY_MCP_CLIENTS_JSON", "[]")) if use_configured else []
    if configured:
        profile = configured[0]
        secret = os.environ[profile["secretEnv"]]
    else:
        profile = {"clientId": "oidc-smoke-" + uuid.uuid4().hex, "scope": "mcp_erp_read",
                   "organizationId": str(uuid.uuid4()), "projectId": str(uuid.uuid4()), "resource": "wionagent-erp"}
        registration = {key: value for key, value in profile.items() if key != "resource"}
        status, _, body = request(opener, "/v1/identity/clients", bearer=human_access,
                                  json_body=dict(registration, audience=profile["resource"]))
        assert status == 200, "machine client registration failed"
        secret = json.loads(body)["secret"]
    return profile, {"grant_type": "client_credentials", "client_id": profile["clientId"],
                     "client_secret": secret, "scope": profile["scope"]}
