r"""The signing check workflow's helpers (.github/workflows/signing-check.yml), which publish nothing:
  python signing_check.py claims          the job's own GitHub identity token, read in this job only: its issuer, audience and subject are the
                                          ones the signing identity trusts (the subject computed from this repository and the ccs-signing
                                          environment). Prints only "matches" or "differs" for each; the token and its values are never shown.
  python signing_check.py make-test EXE   a tiny Windows program of no use, compiled here with .NET Framework's own compiler, to be signed
                                          and verified and then thrown away with the job (never uploaded)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import base64, json, os, subprocess, sys, urllib.request

ISSUER = "https://token.actions.githubusercontent.com"
AUDIENCE = "api://AzureADTokenExchange"
ENVIRONMENT = "ccs-signing"

def expected_subject() -> str:
    """GitHub's immutable subject for a job in an environment: repo:ACCOUNT@ACCOUNT_ID/NAME@REPO_ID:environment:ENV"""
    account, aid = os.environ["GITHUB_REPOSITORY_OWNER"], os.environ["GITHUB_REPOSITORY_OWNER_ID"]
    name = os.environ["GITHUB_REPOSITORY"].split("/", 1)[1]; rid = os.environ["GITHUB_REPOSITORY_ID"]
    return f"repo:{account}@{aid}/{name}@{rid}:environment:{ENVIRONMENT}"

def claims() -> int:
    url, tok = os.environ.get("ACTIONS_ID_TOKEN_REQUEST_URL"), os.environ.get("ACTIONS_ID_TOKEN_REQUEST_TOKEN")
    if not url or not tok: print("no identity token is available to this job (id-token: write and the environment are required)"); return 1
    req = urllib.request.Request(url + "&audience=" + urllib.parse.quote(AUDIENCE), headers={"Authorization": "bearer " + tok})
    with urllib.request.urlopen(req, timeout=60) as r: jwt = json.load(r)["value"]
    body = jwt.split(".")[1]; body += "=" * (-len(body) % 4)
    c = json.loads(base64.urlsafe_b64decode(body))
    checks = {"issuer": c.get("iss") == ISSUER, "audience": c.get("aud") == AUDIENCE, "subject": c.get("sub") == expected_subject(), "environment": c.get("environment") == ENVIRONMENT}
    for k, v in checks.items(): print(f"identity token {k}: {'matches' if v else 'differs'}")
    return 0 if all(checks.values()) else 1

def make_test(exe: str) -> int:
    src = os.path.splitext(exe)[0] + ".cs"
    open(src, "w", encoding="ascii").write("static class P { static int Main() { return 0; } }\n")
    csc = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe")
    r = subprocess.run([csc, "/nologo", "/target:exe", "/out:" + exe, src], capture_output=True, text=True)
    print(r.stdout.strip()); return r.returncode

if __name__ == "__main__":
    import urllib.parse   # noqa: E402 (claims)
    if len(sys.argv) >= 2 and sys.argv[1] == "claims": sys.exit(claims())
    if len(sys.argv) >= 3 and sys.argv[1] == "make-test": sys.exit(make_test(sys.argv[2]))
    print(__doc__); sys.exit(2)
