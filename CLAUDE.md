# LinkBraid

Windows app (C#, .NET 10, WPF) that shares internet traffic across two or more connections: Ethernet, WiFi and USB (phone, modem, adapter). The full design, rules and phases are in `PROMPT.md`. Read it before changing anything.

## Always

- Work one phase at a time, and stop at the end of each for testing.
- Never leave the PC without internet: save the system proxy and interface metrics before changing them, and restore them on every exit path.
- Before testing anything that changes those settings, start a 60-second auto-restore in a separate process and say so first.
- Never assume exactly two connections. Code, layout and tests must handle any number.
- When any other line drops, nothing on the main line may change: no metric change, no proxy restart, no closed connections.
- List every adapter. Merge only the ones the user has ticked, and start every new one unticked.
- In Gaming mode, never switch the main line automatically unless it goes down.
- The proxy listens on `127.0.0.1` only.
- No drivers, packet capture or virtual adapters in this version.
- Ask before installing software or adding NuGet packages that `PROMPT.md` does not allow.
- Quote every path: the user folder contains an apostrophe.

## Commands

Available once Phase 1 has created the solution:

- Build: `dotnet build`
- Test: `dotnet test`
- Run: `dotnet run --project src/LinkBraid.App`

## Git

No Git name or email is set on this PC. Ask before the first commit.
