# LinkBraid

Windows app (C#, .NET 10, WPF) that shares internet traffic across two or more connections: Ethernet, WiFi and USB (phone, modem, adapter).

## Always

- Never leave the PC without internet: save the system proxy and interface metrics before changing them, and restore them on every exit path.
- Before testing anything that changes those settings, start a 60-second auto-restore in a separate process and say so first.
- Never assume exactly two connections. Code, layout and tests must handle any number.
- When any other line drops, nothing on the main line may change: no metric change, no proxy restart, no closed connections.
- List every adapter. Merge only the ones the user has ticked, and start every new one unticked.
- In Gaming mode, never switch the main line automatically unless it goes down.
- The proxy listens on `127.0.0.1` only.
- No drivers, packet capture or virtual adapters in this version.
- Never save visited sites or send any data out. `docs/PRIVACY.md` lists every connection the app and the setup make: add none without asking, and keep it true.
- Do not disable adapters, change DNS, firewall or WiFi profiles, or add TCP or registry "gaming tweaks".
- Ookla's Speedtest program is never part of the repo or the setup, and is not downloaded or started before the user accepts Ookla's terms in the window.
- Never promise more speed than is real: one connection uses one line, and ping is never combined.
- Ask before installing software or adding NuGet packages other than `CommunityToolkit.Mvvm` and the xUnit template's own.
- Quote every path: the user folder contains an apostrophe.

## Commands

- Build: `dotnet build`
- Test: `dotnet test`
- Run: `dotnet run --project src/LinkBraid.App`
- Setup: `powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-installer.ps1` (writes `dist/LinkBraid-Setup.exe`, needs Inno Setup 6 and internet). `tools/installer-check.ps1` installs and removes it, so it only runs on GitHub.
- Release: raise `<Version>` in `Directory.Build.props` and push. GitHub builds and tests it (`.github/workflows/build.yml`). A tag `vX.Y.Z` makes a draft release with the setup. Publish it only when asked to: every installed LinkBraid offers it within a day, so the tag has to be `vX.Y.Z` and the file has to keep its name.
- The repo is public. Commit no network names, addresses or pictures of the real window.

## Git

No Git name or email is set on this PC. Ask before the first commit.
