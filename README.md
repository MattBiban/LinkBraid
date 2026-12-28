<div align="center">

<img src="docs/logo.png" width="72" alt="">

# LinkBraid

**Use all your internet connections at the same time.**

A small, free and open-source Windows app that shares your traffic across Ethernet, WiFi and USB, and keeps one line clear for your game.

![Licence: MIT](https://img.shields.io/badge/licence-MIT-00a888)
![Windows 11](https://img.shields.io/badge/Windows-11-2f81f7)
![.NET 10](https://img.shields.io/badge/.NET-10-6a4ce2)

<img src="docs/combine.png" width="760" alt="LinkBraid with three connections, Ethernet, Wi-Fi and a phone, braided together by the Combine button, above a live speed graph">

<sub>Shown with sample data.</sub>

[Install](#install) · [How to use it](#how-to-use-it) · [What to expect](#what-to-expect) · [Gaming mode](#gaming-mode) · [Speed test](#speed-test) · [Fixing problems](#fixing-problems) · [Build it yourself](#build-it-yourself)

</div>

## What it does

- **Combine.** Tick the connections you want and press one button. Browsing and downloads are shared across all of them.
- **Keeps going.** When a line drops, new connections use the ones that are left. Your main line is not touched.
- **Main connection.** Choose which line games and calls use, or let LinkBraid pick by ping.
- **Gaming mode.** Locks your main line and moves browsing and downloads to the others, so a download does not raise your ping.
- **Shows everything.** Live speed, ping and packet loss for every line, with a graph of the last 1, 5 or 15 minutes.
- **Speed test.** Runs Ookla's Speedtest on every line at the same time, with a server near you, and shows each line and the total.
- **Any number of lines.** Plug in a phone or USB adapter and it appears by itself, unticked until you say so.

## Install

1. Download `LinkBraid-Setup.exe` from the [latest release](../../releases/latest) and run it. You need 64-bit Windows 11.
2. The setup isn't code-signed, so Windows may say it "protected your PC". Choose **More info**, then **Run anyway**.
3. Open LinkBraid from the Start menu.

The setup is about 3 MB and needs no administrator rights. If your PC doesn't have .NET 10 yet, it downloads that from Microsoft (76 MB) into LinkBraid's own folder.

### Updates

Shortly after every start and then once a day, LinkBraid asks GitHub whether there is a newer version. If there is, a message with **Update now** appears at the top of the window. LinkBraid then downloads the new version, checks its SHA-256, installs it and opens again. Your settings stay, but Combine and Gaming mode are off afterwards.

Nothing about you or your PC is sent, see [Privacy](docs/PRIVACY.md). Under **Settings** you can see which version you have, look for a new one at once, or keep LinkBraid from looking by itself.

Version 1.1.0 can't do this yet. If you have it, run the new setup once.

## How to use it

1. Tick **Merge** on the connections you want to use. Nothing is shared until you tick at least two.
2. Press **Combine**.
3. Under **Main connection**, choose which line games and calls use, or let LinkBraid pick by ping.
4. Before a game, switch on **Gaming mode**.

Under **Settings** you can choose a dark or light look, or let it follow Windows.

Closing the window keeps LinkBraid running next to the clock. **Quit** is in that icon's menu, and puts your Windows settings back.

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

Games and calls stay on the main line, with TCP and UDP. LinkBraid recognises a game by Windows' own list of the games on your PC. Browsing and downloads that follow the Windows proxy setting use the other lines. Programs that ignore that setting, such as many game launchers, still download over the main line.

A game that is already running can't change lines. If it is still on another one, LinkBraid tells you. Log out and in again, or restart the game, to move it.

## Speed test

<img src="docs/speedtest.png" width="760" alt="A maximized LinkBraid window: the live graph on the left, and on the right a finished speed test with the speed of Ethernet, Wi-Fi and both together">

Under **Speed test by Ookla**, choose a server near you or keep the nearest one, then press **Start test**. It tests every ticked line at the same time for about half a minute, so the total is what your lines really reach together. The result depends on the server, so compare a few.

- The test is Ookla's own program. LinkBraid downloads it from Ookla once you accept Ookla's terms. They allow personal, non-commercial use only.
- Ookla gets your IP address and the results, see [Privacy](docs/PRIVACY.md).
- On a fast line, one test can use more than 1 GB. LinkBraid asks first when a line may use mobile data.

LinkBraid is not made or supported by Ookla.

## What it changes on your PC

LinkBraid changes two Windows settings, and only when you ask it to:

- **The system proxy,** while Combine is on. It points to LinkBraid's own proxy, which listens on `127.0.0.1` only.
- **The network metrics,** when your main connection has to change. This needs administrator rights, so Windows may ask you first.

The old values are saved before every change. They come back when you turn the feature off or quit, and also after a crash, a force-close or a restart. If something ever looks wrong, [put them back by hand](#fixing-problems).

There are no drivers, no packet capture and no virtual adapters. The sites you visit are never saved. LinkBraid itself only sends ping checks, looks up your public IP address, asks GitHub for a newer version and runs a speed test when you start one. [Privacy](docs/PRIVACY.md) lists every connection it makes.

## Fixing problems

| Problem | Try this |
|---|---|
| **No internet after LinkBraid closed** | Press **Windows+R** and run `"%LOCALAPPDATA%\Programs\LinkBraid\LinkBraid.exe" --restore`. It puts the old Windows settings back. |
| **Combine is greyed out** | Tick **Merge** on at least two connections. |
| **WiFi goes off when the cable is in** | Windows can do that by itself. Press **Connect WiFi** in LinkBraid. |
| **A download isn't faster** | It probably uses a single connection. See [What to expect](#what-to-expect). |
| **A connection is missing** | Look under **Other adapters**. It says there why it can't be used. |
| **A game has the ping of the wrong line** | Switch on **Gaming mode**. If the game is on another line, LinkBraid says so. Log out and in again to move it. |
| **A website signs you out** | Add it under **Settings > Always on one connection**. |

## Uninstall

Remove LinkBraid under **Windows Settings > Apps**. It closes first and puts your Windows settings back.

This also removes Ookla's program, if you used the speed test. Your own settings stay in `%LOCALAPPDATA%\LinkBraid`. Delete that folder if you don't want them any more.

## Limits

- IPv4 only.
- Programs that ignore the Windows proxy setting are not combined. They use the main line.
- Some networks give every line the same internet connection. LinkBraid warns you, because combining those adds no speed.
- Not tested yet: a real phone or USB adapter as a third line.

## Build it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build
dotnet test
dotnet run --project src/LinkBraid.App
```

- **Look around without changing anything:** `dotnet run --project src/LinkBraid.App -- --sample 3` shows three made-up connections.
- **Make the setup file:** install [Inno Setup 6](https://jrsoftware.org/isinfo.php), then run `powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1`. The first run downloads .NET. The result is `dist/LinkBraid-Setup.exe`.
- **On GitHub:** every change is built and tested there too. The setup is installed, updated and removed on GitHub's machines, and kept with each run under [Actions](../../actions).

| Folder | What is in it |
|---|---|
| `src/LinkBraid.Core` | Adapters, health checks, the proxy, main connection rules and restoring. No user interface |
| `src/LinkBraid.App` | The WPF window, tray icon and settings |
| `tests/LinkBraid.Tests` | xUnit tests |
| `installer`, `tools` | The setup, and the script that checks it |

Bug reports and pull requests are welcome. Please say which Windows version and which connections you use, and run the tests before you send a change. [CLAUDE.md](CLAUDE.md) has the rules the code follows. The most important one: never leave the PC without internet.

## Licence

[MIT](LICENSE). Use it, change it and share it, also commercially. That doesn't cover Ookla's speed test, which has its own terms. The software LinkBraid builds on is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
