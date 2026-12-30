# OpenDAoC

`RegistryHeartbeat.cs` is a drop-in server script. It runs inside the game server, sends a heartbeat every 5
minutes, and knows the exact connected count and the server's uptime. It needs no database change and no client
change.

**Dawn of Light (DOLSharp):** this script does not work there, because it uses OpenDAoC's `ClientService`. Use the
[cron sender](../cron/) instead.

## Install

For the Docker image, see [Docker](#docker).

1. Download [`RegistryHeartbeat.cs`](https://raw.githubusercontent.com/joej/freeshard-registry/main/senders/opendaoc/RegistryHeartbeat.cs)
   into the server's `scripts/` folder.
2. Add `System.Net.Http` to the script assemblies in `config/serverconfig.xml` (comma-separated if there are
   others):

   ```xml
   <ScriptAssemblies>System.Net.Http</ScriptAssemblies>
   ```

   Without this line the server stops at startup with `Script compilation: False` (current OpenDAoC reports it as
   `BadImageFormatException: Bad IL format`).
3. Register the server at https://registry.eveofdarkness.org/operators/register/. Copy its token from the Tokens
   tab of your server's page and put it in a file:

   ```sh
   (umask 077; echo 'odr1_...' > config/registry-token)
   ```

4. Restart the server. Its log says where the token came from, then `Registry heartbeat 0.8.0: every 300 s to ...`.
   Your server's page on the registry shows the first heartbeat about 30 seconds later.

### Docker

1. Put `RegistryHeartbeat.cs` in the `scripts` folder the container uses.
2. Set two environment variables on the game server's container, instead of editing `serverconfig.xml` and writing
   the token file:

   ```
   SCRIPT_ASSEMBLIES=System.Net.Http
   REGISTRY_TOKEN=odr1_...
   ```

3. Recreate the container, so that it gets the new variables.

### If nothing arrives

| What you see | What to do |
|---|---|
| The server stops at startup with `Script compilation: False` or `Bad IL format` | `System.Net.Http` is missing from the script assemblies (step 2). |
| No line with `Registry heartbeat` in the log | The script isn't in the `scripts` folder the server reads. |
| The log says there is no token | Check the file's name and folder: `config/registry-token`, with no `.txt` at the end. |
| The log says the token was refused | Get a new token on the Tokens tab (Replace the token) and put it where the old one was. |
| The log says a field was rejected | Fix that field. The script tries again within an hour, or at once after a restart. |
| The log says the registry can't be reached | The server needs outgoing HTTPS to `registry.eveofdarkness.org`. |

Still stuck? [Open an issue](https://github.com/joej/freeshard-registry/issues), without the token.

## The token

The script takes the token from the first of these that is set:

| Order | Where | Change it without a restart? |
|---|---|---|
| 1 | the `REGISTRY_TOKEN` environment variable | no: change it and restart the server |
| 2 | the file `config/registry-token` in the server folder (first line), or the file named by `REGISTRY_TOKEN_FILE` | yes: write the new token into the file |
| 3 | the server property `registry_token` (category "registry") | yes: change it, then type `/serverproperties refresh` in game (Admin) |

**To change the token**, get a new one on the Tokens tab of your server's page at registry.eveofdarkness.org
(Replace the token), then write it into the file. "Replace the token" issues a new token and revokes the old ones.
The script picks it up within 10 minutes, or within one interval if that's shorter.

- The log says which of the three is in use, never the token itself. If a higher one overrides `registry_token`,
  the log says so, so a change to the property that seems to do nothing is explained.
- Prefer the file or the environment variable. With OpenDAoC's default logging (Debug), the server writes every
  server property's value to `logs/server.log` at startup, so a token in `registry_token` ends up in the log.
- If the registry refuses the token (401 unknown, 403 revoked), the script sends nothing more with it. The log
  says what to do: get a new token on the Tokens tab of your server's page (Replace the token), then put it where
  the old one was. The script looks for a new token every 10 minutes (or every interval if shorter), without
  contacting the registry, and starts sending again as soon as the token changes.
- With no token at all, it sends nothing and looks for one on the same schedule, so you can add the file later
  without a restart.

## Settings

All optional server properties, category "registry":

| Property | Default | What |
|---|---|---|
| `registry_url` | `https://registry.eveofdarkness.org/v1/heartbeat` | The heartbeat endpoint. https only; http only to a loopback test receiver. |
| `registry_enabled` | true | false pauses the heartbeat without removing the token. |
| `registry_interval_seconds` | 300 | 60 to 3600. |
| `registry_ruleset` | empty | Free text, e.g. `classic-1.65`. |

The listing itself (its name, public, unlisted or private, and the address players connect to) is set on the
registry's site, not here.

## What it sends

Every interval, as JSON: the server name, the number of connected clients (`ClientService.ClientCount`: login and
character-select screens, GMs and alts included), the address this server gives clients (`RegionIP` and the login
port, left out while `RegionIP` is unset), the ruleset if set, `"software": "OpenDAoC"`, the uptime, the interval
and the script's version.

Nothing about players: no names, no accounts, no IP addresses. The registry never publishes the address the script
reports; it shows it only to you, next to the address you registered, and warns you if they differ.

The script never runs anything the registry sends back. It reads the status code, `Retry-After` on a 429, and on a
422 the rejected field and message, which it logs.

## How it reacts to the registry's answer

| Answer | What the script does |
|---|---|
| 2xx | Delivered. Back to the normal interval. |
| 401, 403 | Sends nothing more with that token; logs what to do; looks for a new token and resumes when it changes. |
| 422 | Logs the rejected field and message once, then retries hourly. |
| 429 | Waits for `Retry-After` (kept within 60 s to an hour) if given, otherwise backs off. |
| Other errors, no answer | Logs the first failure and every 12th; from the 3rd in a row, backs off (doubling, up to an hour). |

A server name or `registry_ruleset` outside the registry's limits (1 to 64 characters, no control characters) is
reported at startup, and the heartbeat doesn't start.

## Testing

Run the stand-in registry from this repo next to the server, and point `registry_url` at it:

```sh
python3 tools/test_receiver.py --port 8099 --token test-token
```

Set `registry_url` to `http://127.0.0.1:8099/v1/heartbeat`, `registry_interval_seconds` to 60, put `test-token`
in `config/registry-token`, and restart. Write `401`, `429` or `500` into the receiver's `status` file to see the
script's reaction.

## Changes

- **0.8.0**: the token can come from `REGISTRY_TOKEN` or `config/registry-token`, ahead of `registry_token`. After
  a 401 or 403 the script waits for a new token instead of stopping until a restart. The log names the token's
  source and says how to replace a refused token.
- **0.7.0**: reports the address the server gives clients.
- **0.6.0**: the token alone turns it on; `registry_url` defaults to this registry.
