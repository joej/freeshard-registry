"""A stand-in registry for testing a heartbeat sender: logs every heartbeat and answers with a chosen status.

    python3 test_receiver.py [--port 8099] [--status 204] [--token secret]

Listens on 127.0.0.1 only. Prints one line per request: time, method, path, whether the Bearer token matched (the
token itself is never printed), the User-Agent and the JSON body. To change the answer while it runs (to test the
script's error handling), write a status code into the file named by --status-file, e.g. `echo 500 > status`.
A 422 is sent with the registry's v1 rejection body, naming the field "name"; a 429 with Retry-After: 120.
"""
import argparse
import json
import sys
import time
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8099)
    ap.add_argument("--status", type=int, default=204)
    ap.add_argument("--status-file", default="status")
    ap.add_argument("--token", default="test-token")
    a = ap.parse_args()
    status_file = Path(a.status_file)

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
            try:
                status = int(status_file.read_text().strip())
            except (OSError, ValueError):
                status = a.status
            auth = self.headers.get("Authorization", "")
            token_ok = auth == f"Bearer {a.token}"
            if not token_ok and status < 400:
                status = 401
            try:
                parsed = json.dumps(json.loads(body), ensure_ascii=False)
            except ValueError:
                parsed = f"NOT JSON: {body[:200]!r}"
            print(f"{time.strftime('%H:%M:%S')} {self.command} {self.path} token={'ok' if token_ok else 'BAD'} "
                  f"-> {status} ua={self.headers.get('User-Agent')!r} body={parsed}", flush=True)
            reply = b""
            if status == 422:  # the registry's v1 rejection body
                reply = json.dumps({"error": "invalid_field", "field": "name",
                                    "message": "test rejection from test_receiver"}).encode()
            self.send_response(status)
            if reply:
                self.send_header("Content-Type", "application/json")
            if status == 429:
                self.send_header("Retry-After", "120")
            self.send_header("Content-Length", str(len(reply)))
            self.end_headers()
            self.wfile.write(reply)

        def log_message(self, *args):
            pass

    print(f"listening on 127.0.0.1:{a.port}, answering {a.status} (override: {status_file})", flush=True)
    HTTPServer(("127.0.0.1", a.port), Handler).serve_forever()


if __name__ == "__main__":
    sys.exit(main())
