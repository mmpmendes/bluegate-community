"""Actual authenticated Web entry-point, no database/credentials/Docker.

Verifies the closed schema-group capability before connecting, session protection,
strict request shape, no review created from an unqualified request, and no generic
preview/Apply side effect. Real provider qualification is a separate fixture.
"""
import http.cookiejar
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
if __name__ != "__main__":
    raise RuntimeError("Run as an isolated explicit Web test")
if os.environ.get("BLUEGATE_SCHEMA_REVIEW_CLOSED_WEB_ONLY") != "1":
    raise SystemExit("Explicit closed Web selector required")
app = ROOT / "src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll"
assert app.is_file(), "Build exact Release product first"
dotnet = os.environ.get("DB_SECURITY_DOTNET", "dotnet")
with socket.socket() as s:
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
base = f"http://127.0.0.1:{port}"
count = 0


def check(ok, label):
    global count
    assert ok, label
    count += 1
    print(f"PASS {count} {label}", flush=True)


with tempfile.TemporaryDirectory(prefix="bluegate-ordinary-schema-closed-") as lab:
    tmp = Path(lab)
    env = {k:v for k,v in os.environ.items() if not k.startswith("DBCOMPARE_")}
    env.update(DBCOMPARE_WEB_PORT=str(port), DBCOMPARE_WEB_WORK=str(tmp / "work"), DBCOMPARE_IDLE_SECONDS="60")
    with (tmp / "web.log").open("w+") as log:
        proc = subprocess.Popen([dotnet, str(app)], cwd=app.parent, env=env, stdout=log, stderr=subprocess.STDOUT)
        try:
            cookies = http.cookiejar.CookieJar()
            client = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(cookies))
            token = None

            def request(path, body=None, auth=True, extra=None):
                headers = {"X-DbCompare-Client":"web-v1"}
                if auth and token:
                    headers["X-DbCompare-Token"] = token
                if extra:
                    headers.update(extra)
                data = None
                if body is not None:
                    headers["Content-Type"] = "application/json"
                    data = json.dumps(body).encode()
                req = urllib.request.Request(base + path, data=data, headers=headers)
                try:
                    result = client.open(req, timeout=4)
                except urllib.error.HTTPError as error:
                    result = error
                with result:
                    raw = result.read()
                    return result.code, json.loads(raw) if raw and result.headers.get("Content-Type", "").startswith("application/json") else None

            for _ in range(100):
                if proc.poll() is not None:
                    raise RuntimeError("Isolated Web process failed startup")
                try:
                    status, session = request("/api/session")
                    if status == 200:
                        break
                except (OSError, urllib.error.URLError):
                    time.sleep(0.1)
            else:
                raise RuntimeError("Isolated Web startup timed out")
            token = session["token"]
            check(bool(token), "authenticated ephemeral session")
            route = "/api/ddl/ordinary-schema/"
            check(request(route + "capability", auth=False)[0] == 403, "schema capability requires token")
            status, cap = request(route + "capability")
            check(status == 200 and cap == dict(mode="ordinary_schema_group", canPreview=False, canPreviewExecution=False, canApply=False, canExport=False), "closed unconnected capability, no executable fallback")
            check(request(route + "preview")[0] == 404, "no server-held group review initially")
            check(request(route + "preview", {"catalogId":"schema", "wholeSchema":True}, auth=False)[0] == 403, "review POST requires token")
            check(request(route + "preview", {"catalogId":"schema", "wholeSchema":True, "sql":"unsafe"})[0] == 400, "unknown client SQL field rejected")
            status, refused = request(route + "preview", {"catalogId":"schema", "wholeSchema":True})
            check(status == 409 and refused["code"] == "connect", "no review before exact connection and comparison")
            check(request(route + "preview")[0] == 404, "rejected request creates no schema review")
            status, rejected = request(route + "review-execution", {"catalogId":"schema", "readReviewSha256":"a"*64,"restoredBackup":"synthetic"})
            check(status == 409 and rejected["code"] == "connect", "no execution review before connection")
            status, rejected = request(route + "apply", {"revisionId":"synthetic", "reviewSha256":"a"*64,"executionReviewSha256":"b"*64,"confirmation":"synthetic", "reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"wholeGroupConfirmed":True,"writer":"synthetic"})
            check(status == 409 and rejected["code"] == "connect", "no grouped dispatch before connection")
            check(request("/api/preview")[0] == 404 and request("/api/review")[0] == 404, "no generic preview or execution review created")
            check(request("/api/invalidate", {})[0] == 200 and request(route + "preview")[0] == 404, "invalidation leaves no group artefact")
        finally:
            proc.terminate()
            try:
                proc.wait(timeout=15)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait(timeout=5)
print(f"Closed ordinary schema Web checks: {count}")
