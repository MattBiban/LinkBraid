<div align="center">

<img src="docs/logo.png" width="72" alt="">

# LinkBraid

**Use all your internet connections at the same time.**

A small Windows app that shares your traffic across Ethernet, WiFi and USB, and keeps one line clear for your game.

![Windows 11](https://img.shields.io/badge/Windows-11-2f81f7)
![.NET 10](https://img.shields.io/badge/.NET-10-6a4ce2)

<img src="docs/combine.png" width="760" alt="LinkBraid with three connections, Ethernet, Wi-Fi and a phone, braided together by the Combine button, above a live speed graph">

<sub>Shown with sample data.</sub>

</div>

## What it does

- **Combine.** Tick the connections you want and press one button. Browsing and downloads are shared across all of them.
- **Keeps going.** When a line drops, new connections use the ones that are left. Your main line is not touched.
- **Main connection.** Choose which line games and calls use, or let LinkBraid pick by ping.
- **Gaming mode.** Locks your main line and moves browsing and downloads to the others, so a download does not raise your ping.
- **Shows everything.** Live speed, ping and packet loss for every line, with a graph of the last 1, 5 or 15 minutes.
- **Any number of lines.** Plug in a phone or USB adapter and it appears by itself, unticked until you say so.

## What to expect

LinkBraid gives each new connection to one line. Many connections together can reach the speed of all your lines added up. One connection cannot.

| Gets faster | Stays the same |
|---|---|
| Pages with many parts | A single-connection download |
| Several downloads at once | A video call |
| Downloads that open many connections | A game |

**Ping is never combined.** A game uses one line, so LinkBraid helps you use the right one.

Measured on one PC with a cable and WiFi:

| Test | Result |
|---|---|
| Parallel download | 24 Mbps on the cable + 47 on WiFi = 72.5 together |
| WiFi dropped while browsing | All 14 page loads worked |
| Gaming mode during a 44 Mbps download | Ping 3.8 ms, against 3.9 ms idle |

## Gaming mode

<img src="docs/gaming.png" width="760" alt="LinkBraid in Gaming mode: Ethernet runs alone and is marked Kept clear for games, while Wi-Fi and the phone are braided together">

Games and calls stay on the main line, and everything that follows the Windows proxy setting uses the others. Programs that ignore that setting, such as many game launchers, still download over the main line.

## Get started

You need Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
git clone https://github.com/MattBiban/LinkBraid.git
cd LinkBraid
dotnet publish src/LinkBraid.App -c Release -o publish
```

1. Start `publish\LinkBraid.exe`.
2. Tick **Merge** on the connections you want to use.
3. Press **Combine**.
4. Before a game, switch on **Gaming mode**.

Closing the window keeps LinkBraid running next to the clock. **Quit** is in that icon's menu.

To look around without changing anything, start it with sample data: `LinkBraid.exe --sample 3`.

## What it changes on your PC

LinkBraid changes two Windows settings, and only when you ask it to:

- **The system proxy,** while Combine is on. It points to LinkBraid's own proxy, which listens on `127.0.0.1` only.
- **The network metrics,** when your main connection has to change. This needs administrator rights, so Windows may ask you first.

The old values are saved before every change. They come back when you turn the feature off or quit, and also after a crash, a force-close or a restart. If something ever looks wrong, run:

```
LinkBraid.exe --restore
```

There are no drivers, no packet capture and no virtual adapters. The sites you visit are never saved. LinkBraid itself only sends ping checks and looks up your public IP address, to notice when two lines share one internet connection.

## Limits

- IPv4 only.
- Programs that ignore the Windows proxy setting are not combined. They use the main line.
- Some networks give every line the same internet connection. LinkBraid warns you, because combining those adds no speed.
- Not tested yet: unplugging a network cable while Combine is on, and a real phone or USB adapter as a third line.

## For developers

| Folder | What is in it |
|---|---|
| `src/LinkBraid.Core` | Adapters, health checks, the proxy, main connection rules and restoring. No user interface |
| `src/LinkBraid.App` | The WPF window, tray icon and settings |
| `tests/LinkBraid.Tests` | xUnit tests |

```
dotnet build
dotnet test
dotnet run --project src/LinkBraid.App
```

The full design and its rules are in [PROMPT.md](PROMPT.md).
