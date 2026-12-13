# Writing a sender

A sender sends one HTTPS request every few minutes. The full contract is [protocol-v1.md](protocol-v1.md); this
page is the practical version.

## Two ways to do it

- **Inside the server** (a script, module or plugin). It knows the exact connected count and its own uptime, and it
  stops when the server stops. Best when the server software can make HTTPS calls from a background thread.
- **Outside the server** (cron, a sidecar, a systemd timer). It needs no change to the server: check the game port,
  read a count from a status file, a log or the database, and send. [`senders/cron/`](../senders/cron/) does this
  and works for any server. Use it where the scripting layer can't reach the network (several emulators sandbox
  Lua, for example).

## The request

```
POST https://registry.eveofdarkness.org/v1/heartbeat
Authorization: Bearer odr1_...
Content-Type: application/json
User-Agent: MySender/1.0

{"v": 1, "name": "My Shard", "players": 12, "interval_s": 300, "uptime_s": 86400, "script": "1.0"}
```

Only `v` and `name` are required. Send `players` if you can (see rule 7), `interval_s` so the registry knows when
you're late, and `uptime_s` if you know it, so restarts show up in the history.

## The minimum: status only

A sender that only checks that the game port answers, and sends no count, is enough to be listed as up or down.
This shell version runs from cron every 5 minutes:

```sh
#!/bin/sh
# Status only: if the game port answers, say the server is up. Run from cron every 5 minutes.
nc -z -w 5 127.0.0.1 10300 || exit 0
curl -fsS --max-time 10 https://registry.eveofdarkness.org/v1/heartbeat \
  -H "Authorization: Bearer $(cat /etc/freeshard/token)" \
  -H "Content-Type: application/json" -H "User-Agent: status-only-sh/1" \
  -d '{"v": 1, "name": "My Shard", "interval_s": 300}'
```

It doesn't follow rule 5 (it keeps sending after a 401 or 429). For that, and for a count when you have one, use
[`senders/cron/`](../senders/cron/), which sends status-only heartbeats when no count source is configured.

## Rules

1. **Never block the game.** Send from a background thread, a timer callback with async I/O, or another process.
   Use a timeout (10 seconds is plenty). An unreachable registry must never freeze the server.
2. **Never log the token.** Not in errors, not in debug output, not in the request dump.
3. **At most one heartbeat a minute.** 300 seconds is the default. The registry records at most one per 50 seconds.
4. **First heartbeat about 30 seconds after start**, once the server accepts logins, then at the interval.
5. **Handle every response:**

   | Response | Do |
   |---|---|
   | `204` | Carry on. |
   | `401`, `403` | Stop sending and say so in the log. Only a new token helps: you may watch for a new token and resume when it changes, but never retry with the same one. |
   | `422` | Log the `field` and `message` once. Retry at most hourly, don't stop. |
   | `429` | Wait `Retry-After` seconds if given, otherwise one interval. |
   | `5xx`, timeout, network error | Back off, doubling the wait up to an hour. Back to normal after a success. |

6. **Don't send a "going down" heartbeat.** You don't need one: the registry marks a server down when heartbeats
   stop, and crashes don't send one anyway.
7. **`players` is connected clients**, as your server counts them: login screens, staff and alts included. Say in
   your README what your count includes. If you can't read the count, leave `players` out; never send 0 for
   "unknown".
8. **HTTPS only** to the registry. Plain HTTP is fine only to a loopback test receiver.

## Testing

Run the stand-in registry and point your sender at it:

```sh
python3 tools/test_receiver.py --port 8099 --token test-token
echo 500 > status   # change the answer while it runs: 204, 401, 422, 429, 500
```

It prints each heartbeat, with `token=ok` or `token=BAD`, never the token itself. Check that your sender backs off
on `500`, retries hourly on `422`, waits on `429` and stops on `401`.

Then register a test server on the registry, set it to **private** so it isn't listed, and send real heartbeats.
Its page shows each one as it arrives.

## Sharing it

Put it in `senders/<software>/` with a README and open a PR: see [CONTRIBUTING.md](../CONTRIBUTING.md).
