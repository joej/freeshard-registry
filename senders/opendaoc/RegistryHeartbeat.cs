// RegistryHeartbeat.cs: tells a server registry that this OpenDAoC server is up, and how many clients are connected.
//
// Install:
//   1. Copy this file into the server's scripts/ folder.
//   2. Add System.Net.Http to the script assemblies in config/serverconfig.xml (comma-separated if there are others):
//        <ScriptAssemblies>System.Net.Http</ScriptAssemblies>
//      With the Docker image, set SCRIPT_ASSEMBLIES=System.Net.Http instead. Scripts are compiled against the
//      assemblies already loaded at startup, and System.Net.Http isn't one of them. Without this line the server
//      stops at startup with "Script compilation: False", which current OpenDAoC reports as
//      "BadImageFormatException: Bad IL format" for GameServerScripts.dll.
//   3. Give it the token the registry gave you, in one of these (the first one set wins):
//        - the REGISTRY_TOKEN environment variable;
//        - a file: config/registry-token in the server folder, or the path in REGISTRY_TOKEN_FILE (first line);
//        - the server property registry_token (category "registry").
//      Then restart. Until a token is set, the script sends nothing; it looks for one at least every 10 minutes.
//
// To change the token, put the new one where the old one was. The script picks it up within 10 minutes (within
// one interval if that is shorter):
//   - file: just write the new token into it;
//   - registry_token: change it, then type /serverproperties refresh in game (Admin);
//   - REGISTRY_TOKEN: change it and restart the server (a running process can't see the change).
// It logs which of the three it uses, never the token.
//
// Optional server properties:
//   registry_url                the heartbeat endpoint. Default: the Eve of Darkness registry,
//                               https://registry.eveofdarkness.org/v1/heartbeat. Set it to use another registry
//                               (https; http only for localhost tests).
//   registry_enabled            default true. Set false to pause the heartbeat without removing the token.
//   registry_interval_seconds   default 300, 60 to 3600.
//   registry_ruleset            free text, e.g. classic-1.65.
//
// The listing (its name, whether it's public, unlisted or private, and the address players connect to) is set when
// you register the server on the registry's site, not here. The script also reports the address this server gives
// clients: RegionIP (from serverconfig.xml, or the public IP that UPnP detected) and the login Port. The registry
// only compares it with the registered address and tells you on your server's page if they differ (behind NAT or
// in Docker they often do). Nothing is reported while RegionIP is unset (0.0.0.0).
//
// With OpenDAoC's default logging (Debug), the server logs every server property's value at startup, so a token in
// registry_token appears in logs/server.log. The file and the environment variable keep it out of the log.
//
// What it sends, every interval, as JSON: the server name, the number of connected clients, the address above if
// set, the ruleset if set, the server software ("OpenDAoC"), the server's uptime in seconds, its heartbeat interval,
// and this script's version.
// Nothing about players: no names, no accounts, no IP addresses. It never runs anything the registry sends back: it
// reads the HTTP status code, the Retry-After header on a 429, and on a 422 the rejected field and message, which it
// logs. After a 401 or 403 (token unknown or revoked) it sends nothing more until the token changes.

using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DOL.Events;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts
{
    public static class RegistryHeartbeat
    {
        public const string Version = "0.8.0";

        public const string DefaultUrl = "https://registry.eveofdarkness.org/v1/heartbeat";

        [ServerProperty("registry", "registry_enabled", "Send a heartbeat when registry_token is set. False pauses it.", true)]
        public static bool ENABLED;

        [ServerProperty("registry", "registry_url", "Registry heartbeat endpoint (https).", DefaultUrl)]
        public static string URL;

        [ServerProperty("registry", "registry_token", "Token issued by the registry, sent as a Bearer header. The REGISTRY_TOKEN environment variable and the config/registry-token file take priority.", "")]
        public static string TOKEN;

        [ServerProperty("registry", "registry_interval_seconds", "Seconds between heartbeats (60 to 3600).", 300)]
        public static int INTERVAL_SECONDS;

        [ServerProperty("registry", "registry_ruleset", "Ruleset, free text (e.g. classic-1.65).", "")]
        public static string RULESET;

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static Timer timer;
        private static int sending;          // 1 while a heartbeat is in flight: never overlap
        private static int failures;         // consecutive failures, for back-off and quiet logging
        private static Uri endpoint;
        private static string lastRejection;  // the last 422 logged, so a repeated rejection is logged once
        private static string token;          // the token in use; never logged
        private static string tokenSource;    // where it came from, for the log
        private static string rejectedToken;  // the token a 401/403 rejected: not sent again
        private static bool tokenFileError;   // a token file read error was logged; log the next one only after a success

        // How often to look for a new token while there is none, or after one was rejected: every 10 minutes, or
        // every interval if that's shorter. Looking costs nothing; nothing is sent until the token changes.
        private static TimeSpan TokenCheck => Interval < TimeSpan.FromMinutes(10) ? Interval : TimeSpan.FromMinutes(10);
        private static string TokenCheckText => $"{TokenCheck.TotalSeconds:0} s";

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            if (!ENABLED)
                return;

            string problem = Validate();
            if (problem != null)
            {
                log.Error($"Registry heartbeat not started: {problem}");
                return;
            }

            UpdateToken();
            if (token == null)
            {
                log.Info($"Registry heartbeat {Version}: no token set (REGISTRY_TOKEN, {TokenFileName} or registry_token); checking every {TokenCheckText}");
                timer = new Timer(_ => _ = Beat(), null, TokenCheck, TokenCheck);
                return;
            }

            log.Info($"Registry heartbeat {Version}: every {Interval.TotalSeconds:0} s to {endpoint.GetLeftPart(UriPartial.Path)}");
            timer = new Timer(_ => _ = Beat(), null, TimeSpan.FromSeconds(30), Interval);
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            timer?.Dispose();
            timer = null;
        }

        private static TimeSpan Interval => TimeSpan.FromSeconds(Math.Clamp(INTERVAL_SECONDS, 60, 3600));

        private static string Validate()
        {
            if (!Uri.TryCreate(URL, UriKind.Absolute, out Uri uri))
                return "registry_url is not a valid URL";
            bool local = uri.IsLoopback;
            if (uri.Scheme != Uri.UriSchemeHttps && !(local && uri.Scheme == Uri.UriSchemeHttp))
                return "registry_url must use https (http is allowed only for localhost tests)";

            // The registry's limits (protocol v1, 3.1). Checked once here, so a bad setting is reported at
            // startup instead of as a 422 every hour.
            string name = GameServer.Instance.Configuration.ServerName?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 64 || HasControl(name))
                return "the server name must be 1 to 64 characters with no control characters";
            if (!string.IsNullOrWhiteSpace(RULESET) && (RULESET.Trim().Length > 64 || HasControl(RULESET)))
                return "registry_ruleset must be at most 64 characters with no control characters";
            endpoint = uri;
            return null;
        }

        private static string TokenFileName => Environment.GetEnvironmentVariable("REGISTRY_TOKEN_FILE") is { Length: > 0 } path
            ? path
            : Path.Combine("config", "registry-token");

        // The token and where it came from, in priority order: environment, file, server property. Null if none is set.
        private static (string Token, string Source) ReadToken()
        {
            string env = Clean(Environment.GetEnvironmentVariable("REGISTRY_TOKEN"));
            if (env != null)
                return (env, "the REGISTRY_TOKEN environment variable");

            string name = TokenFileName;
            string path = Path.IsPathRooted(name) ? name : Path.Combine(GameServer.Instance.Configuration.RootDirectory, name);
            try
            {
                if (File.Exists(path))
                {
                    string line;
                    using (var reader = new StreamReader(path))
                        line = reader.ReadLine();
                    tokenFileError = false;
                    string fromFile = Clean(line);
                    if (fromFile != null)
                        return (fromFile, name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!tokenFileError)
                    log.Warn($"Registry heartbeat: can't read {name} ({ex.GetType().Name}); trying registry_token");
                tokenFileError = true;
            }

            string property = Clean(TOKEN);
            return property != null ? (property, "the registry_token server property") : (null, null);
        }

        private static string HowToReplace(string source) => source switch
        {
            "the REGISTRY_TOKEN environment variable" => "set REGISTRY_TOKEN to it and restart the server",
            "the registry_token server property" => "set registry_token to it and type /serverproperties refresh (no restart needed)",
            _ => $"write it into {source} (no restart needed)",
        };

        private static string Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // Reads the token again and logs where it now comes from if that, or the token, changed. Never logs the token.
        private static void UpdateToken()
        {
            (string newToken, string source) = ReadToken();
            if (newToken == token && source == tokenSource)
                return;

            if (newToken == null)
                log.Warn($"Registry heartbeat: the token was removed from {tokenSource}; nothing is sent until one is set");
            else if (token == null)
                log.Info($"Registry heartbeat: using the token from {source}");
            else if (newToken != token)
                log.Info($"Registry heartbeat: new token, from {source}");
            else
                log.Info($"Registry heartbeat: the same token now comes from {source}");

            // A lower-priority registry_token is ignored: say so, so a change to the property isn't a mystery.
            if (newToken != null && source != "the registry_token server property" && Clean(TOKEN) != null)
                log.Info($"Registry heartbeat: registry_token is also set, but {source} takes priority");

            token = newToken;
            tokenSource = source;
        }

        private static bool HasControl(string s)
        {
            foreach (char c in s)
                if (char.IsControl(c))
                    return true;
            return false;
        }

        private static async Task Beat()
        {
            if (Interlocked.Exchange(ref sending, 1) == 1)
                return;
            try
            {
                bool waiting = token == null || rejectedToken != null;
                UpdateToken();
                if (token == null)
                    return;
                if (token == rejectedToken)
                    return;  // still the rejected token: wait for a new one without sending
                if (HasControl(token) || token.Contains(' '))
                {
                    log.Error($"Registry heartbeat: the token in {tokenSource} has spaces or control characters; check it");
                    rejectedToken = token;
                    return;
                }
                if (waiting)
                {
                    // A token has just appeared, or replaced a rejected one: back to the normal interval.
                    if (rejectedToken != null)
                        log.Info("Registry heartbeat: the rejected token was replaced; sending again");
                    rejectedToken = null;
                    timer?.Change(Interval, Interval);
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.UserAgent.ParseAdd($"OpenDAoC-RegistryHeartbeat/{Version}");
                request.Content = new StringContent(Body(), Encoding.UTF8, "application/json");

                using HttpResponseMessage response = await http.SendAsync(request).ConfigureAwait(false);
                int code = (int) response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    if (failures > 0)
                        log.Info($"Registry heartbeat: delivered again after {failures} failure(s)");
                    failures = 0;
                    if (lastRejection != null)
                        log.Info("Registry heartbeat: accepted again after being rejected");
                    lastRejection = null;
                    if (log.IsDebugEnabled)
                        log.Debug($"Registry heartbeat: {code}");
                }
                else if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    // A bad token won't fix itself: send nothing more with it. Look for a new one every 10 minutes,
                    // without contacting the registry, and resume as soon as it changes.
                    string what = code == 403 ? "revoked" : "doesn't know";
                    log.Error($"Registry heartbeat: {code}, the registry {what} the token from {tokenSource}. "
                        + $"Get a new token on the Tokens tab of your server's page at {endpoint.Host} (Replace the token), then {HowToReplace(tokenSource)}. "
                        + $"Nothing is sent until the token changes; checking every {TokenCheckText}.");
                    rejectedToken = token;
                    timer?.Change(TokenCheck, TokenCheck);
                }
                else if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
                {
                    // The registry rejected a field. Retry hourly rather than stop: the cause may be on the
                    // registry's side and be fixed there without anyone restarting this server.
                    string body = await ReadLimited(response).ConfigureAwait(false);
                    string why = $"field {JsonString(body, "field") ?? "(none)"}: {JsonString(body, "message") ?? "(no message)"}";
                    if (why != lastRejection)
                        log.Error($"Registry heartbeat: 422, the registry rejected {why}. Retrying hourly.");
                    lastRejection = why;
                    timer?.Change(TimeSpan.FromHours(1), Interval);
                }
                else if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    // Honour Retry-After (seconds) when given, within 60 s to an hour; otherwise back off as usual.
                    TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta;
                    Failed("HTTP 429", true, retryAfter);
                }
                else
                    Failed($"HTTP {code}", false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Failed(ex is TaskCanceledException ? "timed out" : ex.Message, false);
            }
            catch (Exception ex)
            {
                log.Error("Registry heartbeat: unexpected error", ex);
            }
            finally
            {
                Volatile.Write(ref sending, 0);
            }
        }

        private static void Failed(string why, bool slowDown, TimeSpan? retryAfter = null)
        {
            failures++;
            // Log the first failure, then every 12th, so an outage doesn't flood the log.
            if (failures == 1 || failures % 12 == 0)
                log.Warn($"Registry heartbeat failed ({why}); {failures} in a row. The server is not affected.");
            if (retryAfter is TimeSpan wait)
                timer?.Change(TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, 60, 3600)), Interval);
            else if (slowDown || failures >= 3)
            {
                // Back off: double the interval per failure, up to an hour; the normal interval returns on success.
                double seconds = Math.Min(3600, Interval.TotalSeconds * Math.Pow(2, Math.Min(failures, 6)));
                timer?.Change(TimeSpan.FromSeconds(seconds), Interval);
            }
        }

        private static async Task<string> ReadLimited(HttpResponseMessage response)
        {
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return body.Length > 4096 ? body[..4096] : body;
        }

        // The string value of a top-level key in a small JSON object, or null (missing, null or not a string).
        // Hand-rolled so the script needs no JSON library beyond what every server has loaded. The result is
        // cut to 200 characters and stripped of control characters before it reaches the log.
        private static string JsonString(string json, string key)
        {
            int i = json.IndexOf($"\"{key}\"", StringComparison.Ordinal);
            if (i < 0)
                return null;
            i += key.Length + 2;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != ':')
                return null;
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != '"')
                return null;
            var sb = new StringBuilder();
            for (i++; i < json.Length && sb.Length < 200; i++)
            {
                char c = json[i];
                if (c == '"')
                    return sb.ToString();
                if (c == '\\' && i + 1 < json.Length)
                {
                    char e = json[++i];
                    if (e == 'u' && i + 4 < json.Length && int.TryParse(json.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int u))
                    {
                        c = (char) u;
                        i += 4;
                    }
                    else
                        c = e switch { 'n' or 'r' or 't' or 'b' or 'f' => ' ', _ => e };
                }
                if (!char.IsControl(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Body()
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"v\":1");
            Field(sb, "name", GameServer.Instance.Configuration.ServerName?.Trim());
            sb.Append(",\"players\":").Append(ClientService.Instance.ClientCount.ToString(CultureInfo.InvariantCulture));
            string address = ServerAddress();
            if (address != null)
                Field(sb, "address", address);
            if (!string.IsNullOrWhiteSpace(RULESET))
                Field(sb, "ruleset", RULESET.Trim());
            Field(sb, "software", "OpenDAoC");
            long uptime = Math.Max(0, (long) (DateTime.Now - GameServer.Instance.StartupTime).TotalSeconds);  // never negative, e.g. across a clock change
            sb.Append(",\"uptime_s\":").Append(uptime.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"interval_s\":").Append(((int) Interval.TotalSeconds).ToString(CultureInfo.InvariantCulture));
            Field(sb, "script", Version);
            return sb.Append('}').ToString();
        }

        // The address this server gives clients (RegionIP and the login Port), as host:port with IPv6 in brackets, or
        // null while RegionIP is unset. Read on every heartbeat: UPnP may detect RegionIP after the script starts.
        internal static string ServerAddress()
        {
            var config = GameServer.Instance.Configuration;
            return FormatAddress(config.RegionIP, config.Port);
        }

        internal static string FormatAddress(IPAddress ip, int port)
        {
            if (ip == null || port < 1 || port > 65535)
                return null;
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast)
                || ip.Equals(IPAddress.IPv6None))
                return null;
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            string p = port.ToString(CultureInfo.InvariantCulture);
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal)
                    return null;  // needs a zone id, never reachable from outside the link
                return $"[{ip}]:{p}";
            }
            return $"{ip}:{p}";
        }

        private static void Field(StringBuilder sb, string key, string value)
        {
            sb.Append(",\"").Append(key).Append("\":\"");
            foreach (char c in value ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int) c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
