"""Runs senders/cron/heartbeat.py against tools/test_receiver.py: python3 -m unittest discover tests"""
import json
import os
import socket
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SENDER = ROOT / "senders/cron/heartbeat.py"
RECEIVER = ROOT / "tools/test_receiver.py"
TOKEN = "odr1_" + "A" * 43


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class CronSender(unittest.TestCase):
    def setUp(self):
        self.dir = Path(tempfile.mkdtemp())
        self.game = socket.socket()
        self.game.bind(("127.0.0.1", 0))
        self.game.listen()
        rport = free_port()
        (self.dir / "status").write_text("204")
        self.log = open(self.dir / "recv.log", "w")
        self.recv = subprocess.Popen([sys.executable, str(RECEIVER), "--port", str(rport), "--token", TOKEN,
                                      "--status-file", str(self.dir / "status")], stdout=self.log, stderr=self.log)
        for _ in range(50):
            try:
                socket.create_connection(("127.0.0.1", rport), timeout=0.2).close()
                break
            except OSError:
                time.sleep(0.1)
        (self.dir / "online.txt").write_text("7\n")
        (self.dir / "hb.ini").write_text(
            "[heartbeat]\nname = Test\n"
            f"game_port = {self.game.getsockname()[1]}\nplayers_file = {self.dir / 'online.txt'}\n"
            f"url = http://127.0.0.1:{rport}/v1/heartbeat\nstate_file = {self.dir / 'state.json'}\n")

    def tearDown(self):
        self.recv.terminate()
        self.recv.wait()
        self.log.close()
        self.game.close()

    def run_sender(self, status=None, *extra):
        if status:
            (self.dir / "status").write_text(str(status))
        env = dict(os.environ, REGISTRY_TOKEN=TOKEN)
        r = subprocess.run([sys.executable, str(SENDER), "--config", str(self.dir / "hb.ini"), *extra],
                           env=env, capture_output=True, text=True)
        self.assertNotIn(TOKEN, r.stdout + r.stderr)  # on every path, errors included
        return r

    def received(self):
        time.sleep(0.2)
        return [l for l in (self.dir / "recv.log").read_text().splitlines() if "POST" in l]

    def state(self):
        return json.loads((self.dir / "state.json").read_text())

    def test_sends_count_and_never_the_token(self):
        r = self.run_sender()
        self.assertEqual(r.returncode, 0, r.stderr)
        lines = self.received()
        self.assertEqual(len(lines), 1)
        self.assertIn("token=ok", lines[0])
        self.assertIn('"players": 7', lines[0])
        self.assertNotIn(TOKEN, (self.dir / "recv.log").read_text() + r.stdout + r.stderr)

    def test_closed_port_sends_nothing(self):
        self.game.close()
        r = self.run_sender()
        self.assertEqual(r.returncode, 0)
        self.assertEqual(self.received(), [])

    def test_401_stops_until_reset(self):
        self.run_sender(401)
        r = self.run_sender(204)
        self.assertEqual(r.returncode, 1)
        self.assertIn("stopped", r.stderr)
        self.assertEqual(len(self.received()), 1)

    def test_422_waits_an_hour(self):
        before = time.time()
        self.run_sender(422)
        self.assertGreaterEqual(self.state()["next_at"], before + 3590)
        self.run_sender(204)
        self.assertEqual(len(self.received()), 1)

    def test_5xx_backs_off_doubling(self):
        self.run_sender(500)
        first = self.state()["next_at"] - time.time()
        s = self.state()
        s["next_at"] = 0
        (self.dir / "state.json").write_text(json.dumps(s))
        self.run_sender(503)
        second = self.state()["next_at"] - time.time()
        self.assertAlmostEqual(second + 30, 2 * (first + 30), delta=5)
        self.assertEqual(self.state()["fails"], 2)

    def test_unreadable_count_is_left_out_not_sent_as_zero(self):
        (self.dir / "online.txt").write_text("garbage")
        r = self.run_sender()
        line = self.received()[0]
        self.assertNotIn('"players"', line)
        self.assertIn('"name": "Test"', line)
        self.assertIn("without one", r.stderr)

    def test_no_count_source_sends_status_only(self):
        ini = self.dir / "hb.ini"
        ini.write_text("\n".join(l for l in ini.read_text().splitlines() if not l.startswith("players_file")) + "\n")
        r = self.run_sender()
        self.assertEqual(r.returncode, 0, r.stderr)
        line = self.received()[0]
        self.assertNotIn('"players"', line)
        self.assertIn("token=ok", line)
        self.assertEqual(r.stderr, "")  # status-only is a normal setup, not a warning

    def test_zero_is_sent_as_zero(self):
        (self.dir / "online.txt").write_text("0\n")
        self.run_sender()
        self.assertIn('"players": 0', self.received()[0])

    def test_refuses_plain_http_to_remote(self):
        ini = self.dir / "hb.ini"
        ini.write_text(ini.read_text().replace("http://127.0.0.1", "http://example.org"))
        self.assertEqual(self.run_sender().returncode, 2)


if __name__ == "__main__":
    unittest.main()
