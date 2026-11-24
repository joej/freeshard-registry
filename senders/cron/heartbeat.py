#!/usr/bin/env python3
"""Freeshard Server Registry heartbeat, run from cron. Python 3.8+, standard library only.

Works with any server software: it runs outside the game server, checks that the game port answers, reads the
player count from a file, a log line or a command, and sends one heartbeat (docs/protocol-v1.md). With no count
source configured it sends a status-only heartbeat: up, with no player count.

    */5 * * * *  REGISTRY_TOKEN_FILE=/etc/freeshard/token /usr/local/bin/heartbeat.py --config /etc/freeshard/heartbeat.ini

If the game port doesn't answer, nothing is sent: the registry marks the server down when heartbeats stop.
The token is read from REGISTRY_TOKEN, REGISTRY_TOKEN_FILE or `token_file` in the config. It is never printed.
"""

import argparse
import configparser
import json
import os
import re
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

VERSION = "0.2.0"
DEFAULT_URL = "https://registry.eveofdarkness.org/v1/heartbeat"


def log(msg):
    print(f"freeshard-heartbeat: {msg}", file=sys.stderr)


def port_open(host, port, timeout=5.0):
    try:
        with socket.create_connection((host, port), timeout=timeout):
            return True
    except OSError:
        return False


def players_from(cfg):
    """The connected count, from the first configured source: players_file, players_command or players_log.
    None if none is configured: the heartbeat is then status-only."""
    if cfg.get("players_file"):
        text = Path(cfg["players_file"]).read_text(errors="replace")
        key = cfg.get("players_key")
        if key:  # a JSON status file: {"players": 12} or {"status": {"online": 12}} with players_key = status.online
            value = json.loads(text)
            for part in key.split("."):
                value = value[part]
            return int(value)
        return int(text.strip().split()[0])
    if cfg.get("players_command"):
        out = subprocess.run(cfg["players_command"], shell=True, capture_output=True, text=True, timeout=20)
        if out.returncode != 0:
            raise RuntimeError(f"players_command exited {out.returncode}")
        return int(out.stdout.strip().split()[0])
    if cfg.get("players_log"):
        pattern = re.compile(cfg.get("players_regex", r"(\d+) (?:players|clients) online"))
        with open(cfg["players_log"], "rb") as f:  # read the tail only: logs can be large
            f.seek(0, os.SEEK_END)
            f.seek(max(0, f.tell() - 256 * 1024))
            lines = f.read().decode(errors="replace").splitlines()
        for line in reversed(lines):
            m = pattern.search(line)
            if m:
                return int(m.group(1))
        raise RuntimeError("no line in players_log matched players_regex")
    return None


def read_token(cfg):
    token = os.environ.get("REGISTRY_TOKEN", "").strip()
    path = os.environ.get("REGISTRY_TOKEN_FILE") or cfg.get("token_file")
    if not token and path:
        token = Path(path).read_text().strip()
    return token


class State:
    """Remembers between cron runs when the next heartbeat may be sent, and whether the token was refused."""

    def __init__(self, path):
        self.path = Path(path)
        try:
            self.data = json.loads(self.path.read_text())
        except (OSError, ValueError):
            self.data = {}

    def save(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(self.data))
        os.replace(tmp, self.path)


def send(url, token, body, timeout=10):
    req = urllib.request.Request(url, data=json.dumps(body).encode(), method="POST", headers={
        "Authorization": f"Bearer {token}", "Content-Type": "application/json",
        "User-Agent": f"freeshard-cron-heartbeat/{VERSION}"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, r.headers, b""
    except urllib.error.HTTPError as e:
        return e.code, e.headers, e.read(2048)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--config", required=True)
    ap.add_argument("--dry-run", action="store_true", help="print the body instead of sending it")
    a = ap.parse_args(argv)

    parser = configparser.ConfigParser(interpolation=None)
    if not parser.read(a.config):
        log(f"can't read {a.config}")
        return 2
    cfg = parser["heartbeat"]
    url = cfg.get("url", DEFAULT_URL)
    if not url.startswith("https://") and not re.match(r"http://(127\.0\.0\.1|localhost|\[::1\])[:/]", url):
        log("url must be https (plain http only to a loopback test receiver)")
        return 2
    interval = max(60, cfg.getint("interval_s", 300))
    state = State(cfg.get("state_file", "/var/lib/freeshard-heartbeat/state.json"))
    now = time.time()

    if state.data.get("stopped"):
        log(f"stopped: the registry refused the token ({state.data['stopped']}). Set a new token and delete "
            f"{state.path}.")
        return 1
    if now < state.data.get("next_at", 0):
        return 0  # backing off after an error

    host, port = cfg.get("game_host", "127.0.0.1"), cfg.getint("game_port")
    if not port_open(host, port):
        log(f"{host}:{port} doesn't answer; not sending")
        return 0
    try:
        players = players_from(cfg)
    except Exception as e:  # a missing file or an odd log line shouldn't stop the server being shown as up
        log(f"can't read the player count ({e}); sending the heartbeat without one")
        players = None

    body = {"v": 1, "name": cfg["name"], "interval_s": interval, "script": f"cron-{VERSION}"}
    if players is not None:  # left out, not 0: 0 would mean "up, nobody connected"
        body["players"] = max(0, players)
    for key in ("visibility", "address", "ruleset", "software"):
        if cfg.get(key):
            body[key] = cfg[key]

    if a.dry_run:
        print(json.dumps(body))
        return 0
    token = read_token(cfg)
    if not token:
        log("no token: set REGISTRY_TOKEN, REGISTRY_TOKEN_FILE or token_file")
        return 2

    try:
        status, headers, raw = send(url, token, body)
    except (urllib.error.URLError, OSError) as e:
        status, headers, raw = 0, {}, str(e).encode()

    fails = state.data.get("fails", 0)
    if status == 204:
        state.data = {}
    elif status in (401, 403):
        state.data["stopped"] = f"HTTP {status}"
        log(f"HTTP {status}: token missing, unknown or revoked. Not sending again until reset.")
    elif status == 422:
        try:
            err = json.loads(raw)
            log(f"rejected: {err.get('field')}: {err.get('message')}")
        except ValueError:
            log("rejected (422)")
        state.data["next_at"] = now + 3600
    elif status == 429:
        retry = headers.get("Retry-After") if headers else None
        state.data["next_at"] = now + (int(retry) if retry and str(retry).isdigit() else interval)
    else:  # 5xx, timeout, network error: back off, doubling up to an hour
        fails += 1
        state.data["fails"] = fails
        state.data["next_at"] = now + min(3600, interval * 2 ** (fails - 1)) - 30
        log(f"registry unavailable ({status or raw.decode(errors='replace')[:100]}); retrying later")
    state.save()
    return 0 if status == 204 else 1


if __name__ == "__main__":
    sys.exit(main())
