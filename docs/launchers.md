# Showing server status in a launcher

Your launcher, website or bot can read live status and player counts from the registry with one HTTPS request. No key,
no sign-up. Copy the code below into your own project; it's MIT, like the rest of this repo.

## What you can show

| You want | Request |
|---|---|
| Your own server's status and count | `/servers/{id}` |
| Several servers you chose | `/servers?ids=srv_a,srv_b` |
| Every public server for a game | `/servers?game=daoc` |
| A chart of the last 48 hours | `/servers/{id}/history` |

The base URL is `https://registry.eveofdarkness.org/api/v1`. The ID (`srv_` and 10 characters) is on your server's
page on the registry. Your server has to be [registered](https://registry.eveofdarkness.org/operators/register/), as
**public** or **unlisted**. An unlisted server isn't in the public list, but your launcher can still read it by ID.
Private servers can't be read.

Your players see only the servers you ask for: a launcher for one server never has to show any other.

## Try it first with demo data

Add `demo=1` to any request to get invented servers. They change through the hour: one is down from :10 to :20, for
example. `demo=429` always answers "too many requests", to test your back-off.

```sh
curl 'https://registry.eveofdarkness.org/api/v1/servers/srv_demo000001?demo=1'
```

Demo IDs work only with `demo=1`, and real IDs only without it.

## C#

For .NET 6 or later.

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

public record ShardStatus(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("players")] int? Players);

public static class Registry
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var http = new HttpClient
        {
            BaseAddress = new Uri("https://registry.eveofdarkness.org/api/v1/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MyLauncher/1.0"); // your launcher's name and version
        return http;
    }

    // Null means "can't tell right now": keep showing the last answer, and don't show the server as down.
    public static async Task<ShardStatus?> GetAsync(string id)
    {
        try { return await Http.GetFromJsonAsync<ShardStatus>($"servers/{id}"); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static string Describe(ShardStatus? s) => s switch
    {
        null => "Status unavailable",
        { Status: "up", Players: int n } => $"Up, {n} connected",
        { Status: "up" } => "Up",
        { Status: "maintenance" } => "Maintenance",
        { Status: "new" } => "No status yet",
        _ => "Down",
    };
}
```

Use it when the launcher opens, then at most once a minute:

```csharp
label.Text = Registry.Describe(await Registry.GetAsync("srv_abc123def4"));
```

## JavaScript

For web pages, Electron and Node 18 or later. The API allows requests from any site.

```js
// null means "can't tell right now": keep showing the last answer, and don't show the server as down.
async function shardStatus(id) {
  try {
    const r = await fetch(`https://registry.eveofdarkness.org/api/v1/servers/${id}`,
                          { signal: AbortSignal.timeout(10000) });
    return r.ok ? await r.json() : null;
  } catch {
    return null;
  }
}

function describe(s) {
  if (!s) return "Status unavailable";
  if (s.status === "up") return s.players === null ? "Up" : `Up, ${s.players} connected`;
  return { maintenance: "Maintenance", new: "No status yet" }[s.status] ?? "Down";
}
```

```js
document.querySelector("#status").textContent = describe(await shardStatus("srv_abc123def4"));
```

## Rules

- Ask at most once every 60 seconds. Answers are cached for that long anyway.
- On `429`, wait for the seconds in `Retry-After`.
- Outside a browser, send a `User-Agent` that names your launcher.
- Credit "Eve of Darkness registry" near the data.
- Never put the heartbeat token in a launcher. Reading needs no key, and anyone who found the token could send false
  heartbeats for your server.

Every field and filter: [api-v1.md](api-v1.md). Questions: [open an issue](https://github.com/joej/freeshard-registry/issues).
