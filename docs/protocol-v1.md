# Server registry protocol, version 1

Status: **version 1, live** at `registry.eveofdarkness.org`. This is the contract between a game server's heartbeat
sender and the registry that receives it. Reference senders are in [`senders/`](../senders/); any server software can
implement the same request.

The key words MUST, SHOULD and MAY are used as in RFC 2119.

## 1. Overview

A registered server sends a small HTTPS request, the **heartbeat**, at a fixed interval. The registry records that
the server is up and how many clients it has connected. From those records it shows which servers are up and keeps
each server's population history.

- One direction only: the registry answers with a status code and, on a rejection, a short JSON body. A sender
  MUST NOT act on anything in a response other than what this document describes.
- No player data: the heartbeat carries totals only. No names, accounts or player IP addresses.

## 2. Registration and tokens

An operator registers a server on the registry's website and receives a **token** for it. One token per server.

- Format: `odr1_` followed by 43 base64url characters (32 random bytes). Senders MUST treat it as opaque.
- The registry shows the token once, at issue, and stores only its SHA-256 hash.
- Rotating a token revokes the old one immediately.
- Senders MUST NOT log the token.

## 3. The heartbeat request

```
POST /v1/heartbeat HTTP/1.1
Host: registry.eveofdarkness.org
Authorization: Bearer odr1_...
Content-Type: application/json
User-Agent: <YourSender>/<version>
```

- HTTPS only. The registry does not answer heartbeats over plain HTTP. (A sender MAY allow plain HTTP to a loopback
  address, for tests against a local stand-in receiver. That is never the registry.)
- `Content-Type`: `application/json`, with or without a `charset=utf-8` parameter. Any other charset is rejected.
- `User-Agent`: required, and it SHOULD name the sender and its version. A library's default user agent may be
  blocked by the registry's network edge.
- Body: one JSON object, UTF-8, at most 4096 bytes.
- Interval: the operator chooses it. It MUST be at least 60 seconds; 300 is the default.

### 3.1 Body fields

| Key | Type | Required | Limits | Meaning |
|---|---|---|---|---|
| `v` | integer | yes | `1` | Protocol version. |
| `name` | string | yes | 1–64 characters | The server's own name, as configured on the server. |
| `players` | integer | no | 0–100000 | Connected clients. Shown by the registry as **connected**: see 3.2. Leave it out (or send `null`) if the sender doesn't know the count. |
| `visibility` | string | no | `public`, `unlisted`, `private` | Can make the visibility chosen at registration more restrictive, never less. See 3.3. |
| `address` | string | no | `host:port`, at most 255 characters, port 1–65535 | Where the server says players connect. Shown only to the server's operators, never published. See 3.3. |
| `ruleset` | string | no | at most 64 characters | Free text, e.g. `classic-1.65`. |
| `software` | string | no | at most 64 characters | Server software, e.g. `OpenDAoC`. Reported only: see 3.4. |
| `uptime_s` | integer | no | ≥ 0 | Seconds since the server process started. |
| `interval_s` | integer | no | 60–3600 | The sender's configured interval. Lets the registry judge "late". |
| `script` | string | no | at most 32 characters | The sender's version. |

- Unknown keys MUST be ignored by the registry, so senders can add fields without a new protocol version.
- Text fields: control characters are rejected; leading and trailing whitespace is trimmed.
- An optional key sent with an empty string is treated as absent.

### 3.2 What `players` means

`players` is the number of connected game clients as the server counts them. In OpenDAoC that is
`ClientService.ClientCount`; other software should send its nearest equivalent. It includes clients on the login and character-select screens, GMs, and several clients
run by one person. The registry therefore labels it **connected**, never "players", wherever it is shown. It is
self-reported, and the registry says so.

A heartbeat without `players` is **status-only**: the server is up, and its count isn't reported. The registry
stores it as "not reported", never as 0, shows "Not sent" instead of a number, and leaves the server out of the
connected figures and totals while still counting it as up. Send 0 only when the server knows nobody is connected.
A sender that can't read the count on one occasion should leave `players` out, not send 0.

### 3.3 Visibility

The operator chooses a server's visibility when registering it, and can change it on the registry's site. A
heartbeat's `visibility` applies only if it is more restrictive: a server registered as `unlisted` that sends
`public` stays unlisted, and one that sends `private` is treated as private. Most senders leave it out.

- `public`: listed, with the connect address the operator entered on the registry site, if any.
- `unlisted`: not in the public list, and no address is published. Its name and
  connected counts are still shared: in totals, history and the exported census data.
- `private`: for test servers and private shards. Its name and address are never published. Its connected counts
  are published anonymously: in totals, history and the exported census data, under a stable id that doesn't
  identify the server, never under its name.

**Addresses.** The registry publishes only the connect address the operator enters on the registry site, and only
for a `public` listing. The `address` a heartbeat sends is never published, whatever the visibility: the operator
sees it on their page as what the server reports. A `public` listing can't have a private, loopback or
internal-network connect address; `unlisted` and `private` listings can. A heartbeat is never rejected for its
`address`, and nothing changes automatically. The operator's page explains instead: it says when the reported
address isn't public (players are given only the registered address), and when it differs from the registered one
(the operator can mark that as expected, e.g. behind NAT or Docker). A public reported address can be filled into
the form in one click; the operator still saves it.

### 3.4 Name and server type

The registry lists a server under the name given at registration. The `name` in the heartbeat is recorded as the
server's reported name. If the two differ, the registry tells the operator; it does not rename the listing.

The same applies to the server type: the game and the server software are given at registration, and those are what
the registry shows. The heartbeat's `software` is recorded as reported.

## 4. Responses

| Status | Body | Meaning | What the sender should do |
|---|---|---|---|
| `204` | none | Accepted and recorded. | Continue at the normal interval. |
| `401` | none | Token missing or unknown. | Stop sending. Only a new token fixes it (see below). |
| `403` | none | Token revoked. | Stop sending. Only a new token fixes it (see below). |
| `422` | JSON, 4.1 | The body was rejected. Nothing was recorded. | Log `field` and `message` once; retry at most hourly. |
| `429` | none | Too many heartbeats from this token. | Back off; honour `Retry-After` (seconds) if present. |
| `5xx`, timeout | any | The registry has a problem. | Back off, doubling up to one hour; resume the normal interval after a success. |

A `422` does not mean "stop": the cause can be on the registry's side (a validation bug, or a limit that changes).
A sender that stops would stay silent until someone restarts it.

`401` and `403` are used only for token problems, because a sender stops sending on them. Only a new token fixes
it: a sender may watch for a new token (its configuration, a file, an environment variable) and resume when the
token changes, but must not retry with the same token. A server that a moderator has suspended still gets `204`: its heartbeats are recorded, but it is not listed
while suspended. The operator sees the suspension on their page, and lifting it needs nothing from the server.

### 4.1 Rejection body

```json
{"error":"invalid_field","field":"players","message":"must be an integer from 0 to 100000"}
```

- `error`: `invalid_field`, or `invalid_json` when the body isn't a JSON object (then `field` is `null`).
- `field`: the top-level key that was rejected (or `null`).
- `message`: plain text, at most 200 characters, safe to log. It never contains the token.
- **Key order is guaranteed: `error`, then `field`, then `message`, with no other keys before them.** Senders may
  rely on this to read `field` without a JSON parser.
- One rejected field is reported per response, the first one found in the table order of 3.1.

The registry also shows the operator the last rejected heartbeat on the server's page: when, which field, and the
message. An operator whose sender's log isn't watched still finds out.

## 5. Rate

- The registry records at most one heartbeat per token per 50 seconds. Extra heartbeats get `429` and are not
  recorded.
- Exception: a heartbeat whose `uptime_s` is lower than the previous one's **and at most 120** is a restart, and it
  is recorded despite the limit, at most once per 50-second window. A server that restarts quickly does not lose
  its first heartbeat (which comes about 30 seconds after start), and the restart shows in its history. Falling
  `uptime_s` values above 120 get no exception.
- The registry limits by token, not by source IP.

## 6. What the registry records

For every accepted heartbeat: the server, the time the registry received it (its own clock, UTC), `players`,
`uptime_s`, and the optional fields. History is append-only.

**Up, late, down.** With `I` = `interval_s` if sent, else the median gap between that server's recent heartbeats,
else 300:

- **up**: the last heartbeat arrived within `2 × I + 120` seconds;
- **down**: after that;
- **gone**: no heartbeat for 30 days (a registry setting). The server is delisted and its alerts pause; its history
  stays. Its next accepted heartbeat lists it again, or the operator can re-enable it on the registry's site.
  Nothing has to be registered again.
- **maintenance**: reserved for a planned outage that the operator sets on the registry's site. Not used yet.

The registry works out statuses once a minute and stores them; every reader (the public API, the monitoring
feed) sees that stored status. So a server that stops shows as down between `I + 120` and `2 × I + 180`
seconds after it stops (`2 × I + 120` to `2 × I + 180` after its last heartbeat): 7 to 13 minutes at the
default interval, 3 to 5 minutes at 60 seconds.

**Registry outages.** The registry records its own outages. A gap in a server's history that falls inside a
registry outage is not counted as that server's downtime, and it is excluded from any analysis of its population.

## 7. Retention and privacy

| Data | Kept |
|---|---|
| Each heartbeat | 90 days |
| Hourly rollups: min, max and mean `players`, number of heartbeats | 2 years |
| Daily rollups | indefinitely |
| Token | SHA-256 hash only, until revoked |
| Request source IP | not written to the registry's database. The latest one per server is kept in memory for at most 24 hours, shown only to that server's operators, and never in the API or exports. |

Population history is per-server totals; it contains no player data.

**Source IPs in logs.** The registry's database never stores a request's source IP. The latest source IP of each
server is kept only in memory (tmpfs), for at most 24 hours, and shown only to that server's operators. The web
server, the application
server and the operating system log it, for operations and abuse handling, and those logs are deleted after
**30 days**. This applies to every server that sends heartbeats, including `private` and `unlisted`
servers and servers that send no `address`: their IP appears in these logs like any other.

The 30 days is set in the deployment configuration of every log that sees requests (web server access and error
logs, application and application-server logs, the system journal if the application logs there), not only stated
here. Automated tests check both halves: no source IP reaches the database on any path, including errors (`422`,
`500`, a crash), and every log's configured retention is at most the stated period.

## 8. Changes

- Reading the registry (server lists, status, history) is a separate API: [api-v1.md](api-v1.md).
- Planned: an optional heartbeat field `bots`, the number of bots the server itself runs, self-declared.

New optional fields are added within version 1. A change that breaks existing senders gets a new version
(`/v2/heartbeat`), and `/v1/` keeps working.
