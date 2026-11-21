# Read API, version 1

Live status and player counts of registered servers, for launchers, websites and bots.

- Base URL: `https://registry.eveofdarkness.org/api/v1/`
- Interactive docs and the OpenAPI schema: [`/api/v1/docs`](https://registry.eveofdarkness.org/api/v1/docs)
- No key, no sign-up. Responses carry `Access-Control-Allow-Origin: *`, so a web page can call it directly.
- Responses are cached for 60 seconds (`Cache-Control: public, max-age=60`). Poll no more often than that.
- Fields are only ever added within v1. Ignore fields you don't know.
- All times are UTC, ISO 8601.

## What you can see

The site's visibility rules apply (see [protocol-v1.md](protocol-v1.md), 3.3):

| Server visibility | In `/servers` | `/servers/{id}` | Address | In `/totals` |
|---|---|---|---|---|
| public | yes | yes | if the server publishes one | overall and `by_game` |
| unlisted | no | yes | never | overall and `by_game` |
| private | no | 404 | never | overall only |

## Endpoints

### `GET /servers`

Every public server, sorted by players (most first), then name. Servers that have gone away (no heartbeat for 30
days) are left out unless you ask for `status=gone`.

| Parameter | Example | Meaning |
|---|---|---|
| `game` | `daoc` | A game code from `/games` |
| `software` | `opendaoc` | Server software, as registered |
| `status` | `up` | `up`, `down`, `new` (registered, no heartbeat yet) or `gone` |
| `country` | `DE` | ISO 3166-1 alpha-2 |

```
curl 'https://registry.eveofdarkness.org/api/v1/servers?game=daoc&status=up'
```

```json
[
  {
    "id": "srv_abc123def4", "name": "Example Shard", "game": "daoc", "game_name": "Dark Age of Camelot",
    "software": "opendaoc", "software_name": "OpenDAoC", "purpose": "live", "country": "DE", "region": "",
    "website": "https://example.org", "listed": true, "status": "up", "status_since": "2026-11-18T09:12:00Z",
    "players": 42, "address": "play.example.org:10300", "ruleset": "classic-1.65",
    "last_heartbeat_at": "2026-11-21T14:05:31Z"
  }
]
```

- `players` is the server's own count of connected clients (protocol-v1 3.2), and `null` unless the server is up.
- `address` is empty unless the server is public and its last heartbeat published an address.

### `GET /servers/{id}`

One public or unlisted server, same fields. 404 for a private or unknown id.

### `GET /servers/{id}/history`

Hourly or daily figures for one server.

| Parameter | Default | Limit |
|---|---|---|
| `period` | `hour` | `hour` or `day` |
| `start`, `end` | last 48 hours / last 30 days | at most 31 days of hours, 366 of days, per request |

Each point: `period_start`, `connected_min`, `connected_max`, `connected_mean`, `connected_median`, `connected_p90`,
`up_share` (0–1, the share of the period the server was up) and `registry_outage` (the registry itself was down
during the period, so a gap isn't the server's fault). Time the server spent private is left out.

For longer ranges or every server at once, download the [open data](data.md) instead.

### `GET /totals`

```json
{"servers_up": 12, "players": 640, "servers_registered": 15,
 "by_game": {"daoc": {"servers_up": 11, "players": 610}}}
```

`servers_up` and `players` count every server, private ones included. `by_game` counts only public and unlisted
servers, so a private server can't be singled out.

### `GET /games`

The game codes the `game` filter takes: `[{"code": "daoc", "name": "Dark Age of Camelot"}]`. To add a game, see
[CONTRIBUTING.md](../CONTRIBUTING.md).

## For launcher authors

- Fetch `/servers?game=<code>&status=up` when the launcher opens and at most once a minute after that.
- Show `players` as "connected", not "players": it includes login screens, staff and alts.
- Connect to `address` only if it's non-empty. An empty address means the operator didn't publish one; don't guess.
- If the registry is unreachable, keep the last list you had and say how old it is.

## Not in v1

Private and unlisted servers' data is not available by authentication. The heartbeat token is never accepted here:
it would ship inside launchers, leak, and let anyone forge heartbeats. If there's demand, a separate read-only key per
server, made and revoked on the server's page, may be added later.
