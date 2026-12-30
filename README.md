# Freeshard Server Registry

A public, opt-in list of community game servers, with open data on how many people play on them.

- **Site:** https://registry.eveofdarkness.org/
- **Live API:** https://registry.eveofdarkness.org/api/v1/docs
- **Open data (CC0):** https://registry.eveofdarkness.org/data/registry/

Any community server can take part: emulators, private servers, test shards. The registry started with DAoC
freeshards (OpenDAoC and Dawn of Light), and other freeshard projects are welcome.

## How it works

1. An operator registers a server on the site and gets a token.
2. The server sends a small HTTPS heartbeat every few minutes: its name and how many clients are connected.
3. The registry shows which servers are up, keeps each server's history, and publishes it.

The registry never sees anything about players: no names, no accounts, no IP addresses of players. Operators choose
whether their server is **public** (listed), **unlisted** (counted, not listed) or **private** (counted under an
anonymous id only). A server is shown down when its heartbeats stop, so a crash needs no special handling.

## What's here

| Path | For | What |
|---|---|---|
| [`docs/protocol-v1.md`](docs/protocol-v1.md) | sender authors | The heartbeat: request, fields, responses, rate, what's recorded and for how long |
| [`docs/writing-a-sender.md`](docs/writing-a-sender.md) | sender authors | How to write one for your server software |
| [`docs/launchers.md`](docs/launchers.md) | launcher and site authors | Show a server's status: C# and JavaScript to copy |
| [`docs/api-v1.md`](docs/api-v1.md) | launchers, sites, bots | Reading server lists, status and history |
| [`docs/data.md`](docs/data.md) | researchers | The nightly open data files |
| [`docs/emulators.md`](docs/emulators.md) | sender authors | Where a heartbeat could hook into other emulators (leads, not tested) |
| [`senders/opendaoc/`](senders/opendaoc/) | operators | Drop-in script for OpenDAoC, with install instructions |
| [`senders/cron/`](senders/cron/) | operators | Out-of-process sender for any server: port check plus a player count from a file, command or log. Use it for Dawn of Light |
| [`tools/test_receiver.py`](tools/test_receiver.py) | sender authors | A local stand-in registry for testing |
| [`games.json`](games.json) | everyone | The game codes the registry knows |

## Running a server?

1. Register it at https://registry.eveofdarkness.org/operators/register/.
2. Install a script:
   - **OpenDAoC:** [instructions](senders/opendaoc/README.md#install) for `RegistryHeartbeat.cs`.
   - **Dawn of Light and everything else:** [instructions](senders/cron/README.md#install) for the cron script.
3. Your server's page on the registry shows when the first heartbeat arrives.

## Contributing

Senders for other server software, new games, fixes to the docs: see [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

Code and docs: MIT ([LICENSE](LICENSE)). The registry's data: CC0, published with its own licence file.
