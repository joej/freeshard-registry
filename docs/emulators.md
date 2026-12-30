# Emulators: where a heartbeat could go

**Unverified.** These are leads from a survey, not checked against each project's source. Before writing a sender,
confirm the hook exists in the version you run. Corrections are welcome: see [CONTRIBUTING.md](../CONTRIBUTING.md).

Only OpenDAoC has a tested sender ([`senders/opendaoc/`](../senders/opendaoc/)). It does not compile on Dawn of
Light (DOLSharp), which has no `ClientService`. Every server can use the out-of-process
[`senders/cron/`](../senders/cron/) today.

## Extension mechanisms

| Emulator | Game | Stack | Extension mechanism | Suggested heartbeat strategy |
|---|---|---|---|---|
| OpenDAoC / DOL | Dark Age of Camelot | C# | runtime-compiled C# scripts | C# script on `ScriptLoadedEvent` with a timer and `HttpClient`; `ScriptUnloadedEvent` for shutdown |
| ACE | Asheron's Call | C# | Harmony patching / C# mods | C# mod with an async `HttpClient` timer |
| AzerothCore | World of Warcraft | C++ | C++ modules, Eluna (Lua) | `WorldScript::OnUpdate` accumulating time, async HTTP; Eluna sandboxes sockets |
| TrinityCore | World of Warcraft | C++ | C++ scripts, Eluna | `WorldScript` `OnUpdate`/`OnShutdown`, worker thread |
| CMaNGOS | World of Warcraft | C++ | C++ (ScriptDev2), optional Eluna | C++ hook in `World::Update` or a background thread |
| LandSandBoat | Final Fantasy XI | C++ | embedded Lua, C++ modules | C++ module with a timer thread (Lua has no `io`/`os`) |
| Sapphire | Final Fantasy XIV | C++ | C++ dynamic modules | module with a detached thread |
| EQEmu | EverQuest | C++ | Lua, Perl | global Lua timer needs LuaSocket, or a sidecar reading a status file |
| EQ2Emu | EverQuest II | C++ | Lua (quest-scoped) | C++ background thread |
| SWGEmu (Core3) | Star Wars Galaxies | C++ | Lua (sandboxed) | recurring C++ `Task` |
| SWG Source / Legends | Star Wars Galaxies (NGE) | C++ / Java | Java, Python | Java `ScheduledExecutorService` |
| SEGS | City of Heroes | C++ | Lua | C++ timer in the map or auth server |
| Ouroboros | City of Heroes | C | data files, C source | patch the C main loop |

## Notes

1. Never block the main simulation tick: unreachable-registry timeouts would freeze the server. Use a worker
   thread, async HTTP or fire-and-forget.
2. Lua sandboxing in EQEmu, LandSandBoat and SWGEmu stops direct network calls without changing the bindings.
3. Shutdown hooks fire only on clean exits; the registry must time heartbeats out to mark crashed servers down.

## Finding emulators

- fishiatee/awesome-privateserver: curated list with maintenance status, languages and licences.
- GitHub topics `server-emulator` and `private-server`.
- Game-specific lists, e.g. Alurith/awesome-uo for Ultima Online (ServUO, ModernUO, POL, Sphere, UOX3).

