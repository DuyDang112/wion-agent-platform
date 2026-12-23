#!/usr/bin/env python3
"""Check the Identity token contract at the Control Plane HTTP boundary."""
import os
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src/IdentityPlane/tests"))

origin = f"http://127.0.0.1:{os.getenv('WION_CONTROL_CONSOLE_PORT', '8094')}"
os.environ.setdefault("WION_TEST_IDENTITY_ISSUER", origin)
os.environ.setdefault("WION_TEST_IDENTITY_REDIRECT",
                      os.environ["WION_TEST_IDENTITY_ISSUER"].rstrip("/") + "/console/callback")
os.environ.setdefault("WION_IDENTITY_SEED_PASSWORD", "WionAgent-Local-Demo1!")

from oidc_client import browser, get_human, machine_credentials, ok, request, token


def main():
    control = os.environ.get("WION_TEST_OIDC_CONTROL_BASE_URL", origin).rstrip("/")
    url = control + "/v1/organizations"
    client = browser()
    human = get_human(client)
    _, machine_form = machine_credentials(client, human["access_token"])
    status, machine = token(client, **machine_form)
    assert status == 200, "machine token issuance failed"

    assert request(client, url)[0] == 401
    assert request(client, url, bearer=human["access_token"])[0] == 200
    assert request(client, url, bearer=machine["access_token"])[0] == 401
    assert request(client, url, bearer=human["id_token"])[0] == 401
    bad = human["access_token"].split(".")
    bad[2] = ("B" if bad[2][0] == "A" else "A") + bad[2][1:]
    assert request(client, url, bearer=".".join(bad))[0] == 401
    ok("Control Plane validates human access tokens and denies missing, machine, ID and altered tokens")


if __name__ == "__main__":
    main()
