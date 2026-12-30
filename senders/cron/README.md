# Cron sender

For any server software without its own sender, including Dawn of Light (DOLSharp). It runs from cron, outside the
game server, so it can't slow the game down and needs no change to it.

Each run it:
1. checks that the game port answers (if not, it sends nothing, and the registry shows the server down once
   heartbeats stop);
2. reads the connected count from a file, a command or the last matching log line, if one is configured;
3. sends one heartbeat, and remembers any back-off the registry asked for until the next run.

It needs Python 3.8 or later and nothing else. These instructions are for Linux.

## Install

Register the server at https://registry.eveofdarkness.org/operators/register/ first, to get its token. Then:

```sh
curl -O https://raw.githubusercontent.com/joej/freeshard-registry/main/senders/cron/heartbeat.py
curl -O https://raw.githubusercontent.com/joej/freeshard-registry/main/senders/cron/heartbeat.example.ini
sudo install -m 755 heartbeat.py /usr/local/bin/freeshard-heartbeat
sudo install -d -m 700 /etc/freeshard /var/lib/freeshard-heartbeat
sudo install -m 600 heartbeat.example.ini /etc/freeshard/heartbeat.ini
sudo sh -c 'umask 077; cat > /etc/freeshard/token'                         # paste the token, Enter, Ctrl-D
```

Edit `/etc/freeshard/heartbeat.ini`: the server's name, its port, and where the player count comes from (below). For
up or down only, delete the `players_file` line. Then print what would be sent, without sending it:

```sh
sudo freeshard-heartbeat --config /etc/freeshard/heartbeat.ini --dry-run
```

If that looks right, add this line to root's crontab (`sudo crontab -e`):

```
*/5 * * * * REGISTRY_TOKEN_FILE=/etc/freeshard/token /usr/local/bin/freeshard-heartbeat --config /etc/freeshard/heartbeat.ini
```

Your server's page on the registry shows the first heartbeat within 5 minutes.

Run it no more often than every minute, and set `interval_s` to match the crontab.

## Where the player count comes from

Most servers can write a number somewhere. In order of preference:

- **A status file** the server writes (`players_file`), plain number or JSON (`players_key`).
- **A command** (`players_command`), e.g. a database query on an "online" table.
- **A log line** (`players_log` and `players_regex`): the last match in the last 256 KB of the log.

With none of the three set, it sends **status-only** heartbeats: the registry shows the server as up or down, with
no player count. If a configured count can't be read, it sends that run's heartbeat without a count (never 0), so
the server still shows as up, and says why on stderr.

## What it doesn't know

It can't send `uptime_s`, so a quick restart doesn't show in the server's history. A sender inside the server
(like [`senders/opendaoc`](../opendaoc/)) can.

## If it stops

After a 401 or 403 the token was refused, and it stops sending until you fix the token and delete the state file.
It says so on every run, in cron's mail or log.
