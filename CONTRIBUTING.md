# Contributing

Fork the repo, make your change on a branch, and open a pull request. Small PRs are easiest to review. For anything
large, open an issue first so we can agree on the shape.

## Adding a game

The registry classifies servers by **game** only: what the players' client connects to. Server software is free text
and isn't curated, because players choose a server by game, not by what runs it. Client patch versions (e.g. DAoC
1.127) aren't tracked.

To add a game:

1. Add an entry to [`games.json`](games.json):

   ```json
   {"code": "uo", "name": "Ultima Online", "added": "2026-12-01"}
   ```

2. In the PR, link the game's main community emulator or server project, so reviewers know which game you mean.
3. Once merged, the registry adds the code. It then appears in the registration form, the API's `/games` and the
   data.

Until a game has a code, servers can still register as "Another game".

### Game codes

- Lowercase letters, digits and hyphens: `[a-z0-9-]`, 2 to 24 characters.
- The game's common short name, the one its community uses: `daoc`, `uo`, `eq`, `wow`, `swg`, `ffxi`.
- One code per game, not per expansion or era: `wow`, not `wow-classic`. A server's era or ruleset goes in its
  `ruleset` heartbeat field (e.g. `classic-1.12`).
- Codes are never renamed or reused once added. A game's `name` can be corrected.
- `other` is reserved.

## Adding a sender

A sender is the code that sends heartbeats from a server. Read [docs/writing-a-sender.md](docs/writing-a-sender.md)
first.

- Put it in `senders/<software>/`, named after the server software in lowercase (`senders/azerothcore/`,
  `senders/servuo/`). If it covers several (like OpenDAoC and DOL), name it after the main one and say so in its
  README.
- Include a `README.md`: what it supports and which versions you tested, how to install it, how to configure it,
  and what it sends for `players`.
- Set `User-Agent` to `<sender-name>/<version>` and send `script` with your version.
- Test it against [`tools/test_receiver.py`](tools/test_receiver.py), including the error statuses. Say in the PR
  what you tested.
- It must never log the token and never block the game's main loop.
- Your code is MIT-licensed like the rest of the repo, unless it has to follow the emulator's own licence. If so, say
  so in its README and put a LICENSE file in its folder.

## Changing the protocol or the API

Version 1 only grows: new optional fields, never a changed or removed one. Propose additions in an issue. A
breaking change would be a version 2 alongside version 1.

## Correcting the docs or the emulator list

PRs welcome. Mark anything you haven't checked against the emulator's source as unverified.
