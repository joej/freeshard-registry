# Read API, version 1

Live status and player counts of registered servers, for launchers, websites and bots.

- Base URL: `https://registry.eveofdarkness.org/api/v1/`
- Interactive docs and the OpenAPI schema: [`/api/v1/docs`](https://registry.eveofdarkness.org/api/v1/docs)
- No key, no sign-up. Responses carry `Access-Control-Allow-Origin: *`, so a web page can call it directly.
- Responses are cached for 60 seconds (`Cache-Control: public, max-age=60`). Poll no more often than that.
- Fields are only ever added within v1. Ignore fields you don't know.
- All times are UTC, ISO 8601.

## Usage policy

- Free for any use, including launchers, websites, bots and apps.
- Poll no more often than once every 60 seconds.
- Send a `User-Agent` that names your client and its version, e.g. `MyLauncher/1.2`.
- At most 120 requests a minute from one client; past that the API answers `429`.
- Back off when told to: on `429`, wait for the `Retry-After` seconds; on `5xx` or a timeout, retry later, waiting
  longer each time.
- Where you show the data, credit "Eve of Darkness registry".
- Access may be limited for abuse.
- The [terms of use](https://registry.eveofdarkness.org/terms/) apply. The API and its data come as is, without
  warranty. If you show them in your own site, launcher or app, you are responsible for it and its users.

Questions, or a use that doesn't fit these rules: [open an issue](https://github.com/joej/freeshard-registry/issues).

## What you can see

The site's visibility rules apply (see [protocol-v1.md](protocol-v1.md), 3.3):

| Server visibility | In `/servers` | `/servers/{id}` and `?ids=` | Address | In `/totals` |
|---|---|---|---|---|
| public | yes | yes | if the operator entered a public connect address | overall and `by_game` |
| unlisted | no | yes | never | overall and `by_game` |
| private | no | no (404, or left out) | never | overall only |

## Status

Every server has one `status`:

| Value | Meaning |
|---|---|
| `new` | Registered, no heartbeat yet. |
| `up` | Heartbeats are arriving. |
| `down` | Heartbeats stopped. |
| `gone` | No heartbeat for 30 days. Delisted; its history stays. |
| `maintenance` | Reserved for a planned outage set by the operator. Not sent yet. |

**This list is fixed for v1.** A new value would ship only in a new API version (`/api/v2`), so a v1 client never
meets one it doesn't know.

## Endpoints

### `GET /servers`

Every public server, sorted by players (most first), then name. Servers that have gone away are left out unless you
ask for `status=gone`.

| Parameter | Example | Meaning |
|---|---|---|
| `ids` | `srv_abc123def4,srv_x9y8z7w6v5` | Fetch these servers in one request. See below. |
| `game` | `daoc` | A game code from `/games` |
| `software` | `opendaoc` | Server software, as registered |
| `status` | `up` | One of the values in [Status](#status) |
| `country` | `DE` | ISO 3166-1 alpha-2 |

```
curl -A 'MyLauncher/1.2' 'https://registry.eveofdarkness.org/api/v1/servers?game=daoc&status=up'
```

```json
[
  {
    "id": "srv_abc123def4", "name": "Example Shard", "game": "daoc", "game_name": "Dark Age of Camelot",
    "software": "opendaoc", "software_name": "OpenDAoC", "purpose": "live", "country": "DE", "region": "",
    "website": "https://example.org", "discord": "https://discord.gg/abc123", "listed": true, "status": "up", "status_since": "2026-11-18T09:12:00Z",
    "players": 42, "address": "play.example.org:10300", "ruleset": "classic-1.65",
    "last_heartbeat_at": "2026-11-21T14:05:31Z"
  }
]
```

- `discord` is a Discord invite link (always `https://discord.gg/<code>`) the operator registered, or empty.
- `players` is the server's own count of connected clients (protocol-v1 3.2). It is `null` unless the server is up,
  and also when the server is up but sends no count (a status-only heartbeat).
- `address` is empty unless the server is public and its operator entered a connect address on the registry site (never one a heartbeat sends; protocol-v1 3.3). An address that isn't publicly reachable is never published.
- `status_since` and `last_heartbeat_at` are `null` for a server that has never sent a heartbeat.

**Several servers at once: `ids`.** Up to 100 ids, comma-separated, for a client that keeps a list of saved servers.
It follows the rules of `/servers/{id}`: public and unlisted servers are returned, and an id that is private,
unknown or misspelt is left out without an error. With `ids`, servers that have gone away are included, so a client
can tell a saved server that went away from one that was removed. The other filters still apply.

```
curl -A 'MyLauncher/1.2' 'https://registry.eveofdarkness.org/api/v1/servers?ids=srv_abc123def4,srv_x9y8z7w6v5'
```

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
during the period, so a gap isn't the server's fault). The `connected_*` figures are `null` for a period in which
the server sent no count. Time the server spent private is left out.

For longer ranges or every server at once, download the [open data](data.md) instead.

### `GET /totals`

```json
{"servers_up": 12, "servers_up_no_count": 1, "players": 640, "servers_registered": 15,
 "by_game": {"daoc": {"servers_up": 11, "servers_up_no_count": 1, "players": 610}}}
```

`servers_up` and `players` count every server, private ones included. `servers_up_no_count` is how many of the
servers up send no count; `players` is the sum over the others. `by_game` counts only public and unlisted servers,
so a private server can't be singled out.

### `GET /games`

The game codes the `game` filter takes, with their names: `[{"code": "daoc", "name": "Dark Age of Camelot"}]`. To add
a game, see [CONTRIBUTING.md](../CONTRIBUTING.md).

## For launcher authors

Code to copy: [launchers.md](launchers.md).

- Fetch `/servers?game=<code>&status=up` when the launcher opens and at most once a minute after that.
- To refresh a saved list of servers, use one `?ids=` request, not one request per server.
- Show `players` as "connected", not "players": it includes login screens, staff and alts. Show `null` as "not
  reported", never as 0.
- Connect to `address` only if it's non-empty. An empty address means the operator didn't publish one; don't guess.
- If the registry is unreachable, keep the last list you had and say how old it is.

## Not in v1

Private and unlisted servers' data is not available by authentication. The heartbeat token is never accepted here:
it would ship inside launchers, leak, and let anyone forge heartbeats. If a way for operators to read their own
servers' data is added, it will use the operator signing in to the registry, never a key shipped in a client.
