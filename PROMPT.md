# LinkBraid: project prompt

You are building a small Windows 11 desktop app that uses two or more internet connections at the same time and shares traffic across all of them, the way Connectify Dispatch used to. Connections can be an Ethernet cable, WiFi, or anything over USB, such as a phone, modem, network adapter or WiFi stick.

Never assume there are exactly two. Two is the usual case today, a third over USB is planned, and the code and layout must work with any number.

The design below is settled. Work through the phases in order, and stop after each one so I can try it. Ask me only when something blocks you or changes what the app does.

## What I want

1. See every network adapter on the PC, which ones have working internet, and their live ping and speed.
2. Tick the ones I want to merge. Nothing is merged unless I tick it.
3. Press one button to combine the ticked ones.
4. Choose the main connection myself, or let the app pick it by ping.
5. If any other connection drops, the main one carries on as if nothing happened.
6. Turn on Gaming mode to keep my ping low and steady while everything else uses the other lines.
7. Plug in another connection at any time and see it appear without restarting the app.

Keep it very simple: one main window, few settings, plain words.

## What "combined" means

Each new connection an app opens is assigned to one adapter and stays there until it closes. Many connections at once can add up to the speed of all the lines together.

- **Gets faster:** pages with many requests, several downloads at once, downloads that use many connections.
- **Does not get faster:** one single-connection download, one video call, one game. Splitting a single connection needs a server on the internet that joins the pieces again (Speedify works this way). That is out of scope.
- **Ping is never combined.** A game uses one line, so the app's job is to choose the right one.

The UI must never promise more than this.

## How Connectify Dispatch behaved

Use this as the reference for behaviour, not for its name, logo or artwork.

- It placed each new socket on an adapter when the socket opened. Two 20 Mbps lines did not give one download 40 Mbps, but programs using many sockets could reach the full total. [PCWorld review](https://www.pcworld.com/article/451885/review-connectify-dispatch-combines-network-adapters-to-increase-speed-and-reliability.html)
- It scored lines continuously on speed, load and reliability. [MIT Technology Review](https://www.technologyreview.com/2012/08/15/255461/software-makes-the-most-of-your-internet-connections/) (written before launch)
- The main window had an adapter list under a throughput graph. Hovering over an adapter highlighted its part of the graph. [Connectify 5 notes](https://connectify.me/blog/release-notes/new-release-connectify-5/)
- It kept HTTPS connections to one host on the same line, because some bank sites broke when they were split. This could be turned off. (Same notes.)
- Later versions had rules per app: smart balancing (default), only this adapter, any adapter except, round robin, lowest latency, do not dispatch, blocked. [Connectify 7.2 notes](https://connectify.me/blog/release-notes/connectify-7-2-now-available/)
- It failed over automatically when a line died.

## How it works

**First, find every adapter. Then I decide.**

- Read every network adapter Windows knows about: Ethernet, WiFi, USB, mobile broadband, Bluetooth, VPN and virtual ones. Hide none of them silently.
- Test each connected adapter by itself for working internet, using a socket bound to that adapter.
- Adapters with internet get a full card and a "Merge" tick box. All others go in a folded "Other adapters" list with a plain reason, such as "Disconnected" or "No internet". They move up to a card by themselves once they get internet.
- **Every box starts unticked,** and my choice is remembered for each adapter. In this document, "allowed" means ticked.
- Until I tick something, the app only watches and changes nothing.
- Ticking a VPN, virtual or Bluetooth adapter is my choice, but show a short note first. A VPN usually runs over one of the other lines, so merging it with that line adds no speed and may bypass or break the VPN.

Combine and Main connection each cover what the other cannot. Gaming mode sits on top of both.

### 1. Combine: a local proxy

- Run a proxy on `127.0.0.1` that accepts HTTP, HTTPS (`CONNECT`) and SOCKS5 (TCP only).
- For each new connection, choose an adapter, bind the outgoing socket to that adapter's IPv4 address, connect, then copy bytes both ways.
- While Combine is on, set this proxy as the Windows system proxy. Put the old setting back when it is turned off.
- This covers browsers and any app that follows the Windows proxy setting. Many games, launchers and calls ignore it.

### 2. Main connection

Everything that does not use the proxy, such as games and calls, follows the Windows default route. The app chooses which adapter that is by changing the IPv4 interface metrics.

| Option | Behaviour |
|---|---|
| **Auto: lowest ping** (default) | Uses the allowed adapter with the lowest ping |
| **Auto: highest ping** | Uses the allowed adapter with the highest ping, which leaves the faster-responding lines free |
| **Any connection by name** | My choice. Never changed for ping reasons, only if it goes down |

The main adapter gets the lowest metric. The others keep their order behind it.

**If any other connection drops:** nothing on the main connection may change. Do not touch the metrics, restart the proxy, or close any connection that uses a healthy line. Close only the proxy connections that were on the dead line. New connections use the lines that are left.

**If the main connection drops:** send new traffic to the best remaining line at once and show a clear message. "Best" follows the chosen Auto option, or lowest ping if I picked the main connection myself. A running game will usually disconnect and need to reconnect, and the app cannot prevent that. When the main line has been healthy for 30 seconds, switch back automatically. In Gaming mode, show a "Switch back" button instead, because the game may now be on another line.

**Switching while a game runs:** open TCP connections stay on their old line, but UDP game traffic can move as soon as the default route changes, which can disconnect the game. So:

- Auto switches only when another line has been better for the chosen option by at least 5 ms for 10 seconds, and at most once every 30 seconds. A dead line is replaced immediately.
- When I change the main connection by hand, warn that it can disconnect a running game.

### 3. Gaming mode

One switch in the main window. While it is on:

- **The main connection is locked.** No automatic switching, unless the line goes down.
- **The main line is kept clear.** All proxy traffic, such as browsing and downloads, is shared across the other lines. It uses the main line only if no other allowed line is healthy. This stops a download from raising the game's ping.
- **Auto picks the steadiest line before locking,** not just the lowest average. Score each line over 15 seconds as median ping + 2 x jitter, and rule out a line with more than 1% loss if another has less. Use at least 5 probes a second for this test only. With a manual choice, or Auto: highest ping, lock the current main line.
- **Ping is measured to the ping target,** which can be the game's own server. If that server does not answer ping, fall back to `1.1.1.1` and say so.
- **A small warning appears** if the main line's ping stays 30 ms above normal for 5 seconds, or if packets are lost.

Traffic that ignores the proxy, such as a game launcher's download, still uses the main line. Say this in the Gaming mode tooltip.

Do not add TCP or registry "gaming tweaks". Changing TCP timestamps, RSC, LSO, the initial timeout and the congestion provider was tried on this PC and gave no gain.

### Choosing an adapter for a new proxy connection

1. Ignore adapters that are not allowed or not healthy.
2. If the site already has open connections, or had one in the last 10 minutes, use the same adapter. Match by registrable domain. Last two labels plus a short list such as `com.lb` and `co.uk` is enough.
3. Exception: once one exact host has 4 connections open, spread further ones to that host, so big downloads can use every line. Never do this for sites on the user's "Keep on one connection" list.
4. Otherwise choose the adapter with the most free capacity: estimated capacity minus current use. Estimate capacity from the best 5-second throughput seen recently, and treat adapters as equal until there is data. Count connections that have just been assigned, so a burst does not all land on one adapter.
5. If connecting fails before any data was sent, retry once on another allowed adapter.

Gaming mode adds to rule 1: also leave out the main line, as long as another allowed line is healthy. Connections already open on the main line when Gaming mode starts are left to finish.

### Health and failover

- Probe each ticked adapter once a second. Probe unticked ones every 10 seconds, or every 60 if metered, to save data. Three failures in a row, or a Windows "disconnected" event, means it is down.
- When an adapter goes down, close its proxy connections so apps reconnect on another line.
- Bring it back after 5 good probes in a row.

### Connections that come and go

- A phone or modem can be plugged in or pulled out at any time. Add or remove its card within about 5 seconds, with no restart.
- **A phone may cost money per GB.** Put a "may use mobile data" note on USB phones, modems and any connection Windows marks as metered.
- Remember the tick and "main" for each connection when it is unplugged, and use them again when it returns. If my chosen main connection comes back, follow the 30-second rule above.

## Main window

```
+----------------------------------------------------------+
|  LinkBraid                                    [Settings] |
|                                                          |
|   [ COMBINE: ON ]        81 Mbps down     11 Mbps up     |
|   Gaming mode [ off ]                                    |
|                                                          |
|   ~~~~ graph, last 60 s, one colour per adapter ~~~~     |
|                                                          |
|  +------------------------+  +------------------------+  |
|  | Ethernet     Connected |  | WiFi         Connected |  |
|  | network name           |  | network name           |  |
|  | Ping 4 ms   Loss 0%    |  | Ping 9 ms   Loss 0%    |  |
|  | Down 24     Up 3       |  | Down 39     Up 6       |  |
|  | 12 connections         |  | 18 connections         |  |
|  | [x] Merge              |  | [x] Merge              |  |
|  | MAIN CONNECTION        |  | [ Set as main ]        |  |
|  +------------------------+  +------------------------+  |
|  +------------------------+                              |
|  | Phone (USB)  Connected |   More cards appear here     |
|  | may use mobile data    |   as you plug things in.     |
|  | Ping 41 ms  Loss 0%    |                              |
|  | Down 18     Up 2       |                              |
|  | 7 connections          |                              |
|  | [x] Merge              |                              |
|  | [ Set as main ]        |                              |
|  +------------------------+                              |
|  > Other adapters (4): Bluetooth, Wi-Fi 2, ...           |
|                                                          |
|  Main connection:      [ Auto: lowest ping        v ]    |
|  Games and calls use Ethernet now.                       |
+----------------------------------------------------------+
```

- Cards wrap to fit the window and scroll when there are many. The main connection's card always comes first.
- Name USB connections by what they are, such as "Phone (USB)", not "Ethernet 3". Let me rename any card.
- Follow the Windows light or dark theme. Work with keyboard only and at 100% to 200% scaling. Never use colour as the only signal.
- "Set as main" on a card is the same as picking that adapter in the list, and it also ticks the adapter.
- Main connection and Gaming mode also work while Combine is off.
- Closing the window minimises to the tray. Quit is in the tray menu and restores all settings first.
- Plain messages for these cases:
  - Only one connection is online: explain that combining needs at least two.
  - WiFi is off while the cable is in: offer a "Connect WiFi" button.
  - Two connections lead to the same internet line, such as a USB phone that is itself on the home WiFi: name them and warn that combining those two adds no speed.
  - Fewer than two connections are ticked: Combine is greyed out and says "Tick at least two connections".
  - Another line dropped: "WiFi dropped. Ethernet is still your main connection."
  - The main line dropped: say which line is used now, and that a running game may need to reconnect.
- Settings: ping target (default `1.1.1.1`, can be a game server), "Keep each website on one connection" (on), the "Keep on one connection" list, start with Windows (off).

## Tech

- C#, .NET 10, WPF, MVVM. Built from VS Code with the `dotnet` CLI.
- Projects: `src/LinkBraid.Core` (no UI), `src/LinkBraid.App` (WPF), `tests/LinkBraid.Tests` (xUnit).
- Keep separate, testable units: adapter monitor, ping prober, adapter chooser, proxy server, system proxy setting, main connection setting, gaming mode rules.
- Prefer the .NET base library. Ask before adding a NuGet package, apart from the xUnit template's own packages and `CommunityToolkit.Mvvm`.

## Facts already checked on this PC

- Installed: .NET SDK 10.0.401, VS Code with the C# Dev Kit, Git, Node.
- **Binding works.** With the cable as the default route, a socket bound to the WiFi address went out through the WiFi router.
- **Combining works.** Two separate internet lines downloaded at the same moment: 24 Mbps on the cable plus 39 Mbps on WiFi, 63 in total.
- **WiFi switches itself off.** It dropped 45 seconds after the cable was plugged in, and stayed connected after a manual reconnect. Windows has a policy for this, ["Minimize the number of simultaneous connections"](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-wcm), which is not set on this PC. The exact cause is not proven. Offer a manual reconnect, and do not change the policy without asking me.
- **.NET's `Ping` class cannot choose a source address.** Use `IcmpSendEcho2Ex` from `iphlpapi.dll`, or time a TCP connect on a bound socket.
- **Public speed tests block repeats.** Cloudflare returned 403, and OVH and Hetzner returned 429, after a few runs. Do not depend on them in automated tests.
- The system proxy is currently off, with no PAC script.
- The user folder has an apostrophe in its name, so quote every path in scripts.

## Technical notes

- Besides binding, set [`IP_UNICAST_IF`](https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-ip-socket-options) on each outgoing socket. The IPv4 interface index must be in network byte order. This matters when two routers use the same address range, such as `192.168.1.x`.
- IPv4 only for now. Resolve names to IPv4, and reject IPv6 literals cleanly.
- An adapter without an IPv4 address and default gateway cannot have internet, so skip the test and list it under "Other adapters". Leave out only the loopback and Windows' internal filter entries, which are not real adapters.
- The WiFi card in this PC shows up as five adapters (`Wi-Fi` to `Wi-Fi 5`). Normally only one is connected, so the rest belong under "Other adapters".
- A phone sharing its internet over USB normally looks like an Ethernet adapter to Windows. Tell it apart by a device ID that starts with `USB\`.
- Windows' built-in USB network drivers, used by Android phones, are present on this PC. Apple's USB network driver was not found, so an iPhone over USB may need the Apple Devices app. Tell me instead of installing it.
- To spot connections on the same line, compare gateway MAC addresses, then the public IP seen through each adapter.
- Changing interface metrics needs administrator rights. Run the app as a normal user, and start the same exe once with `--helper` through UAC when it is first needed. The helper accepts only "set main adapter" and "restore", over a named pipe limited to the current user. It restores the metrics and exits if the app disappears.

## Rules

1. **Never leave the PC without internet.** Before changing the system proxy or metrics, save the old values to `%LOCALAPPDATA%\LinkBraid\restore.json`. Restore them on turning off, quitting, crashing and Windows shutdown. On start, restore anything left over. Also support `LinkBraid.exe --restore`.
2. **While developing, protect your own connection.** Before any test that changes the system proxy or metrics, start a separate process that restores them after 60 seconds, and tell me first.
3. The proxy listens on `127.0.0.1` only, never on the network.
4. Do not save visited sites to disk or send any data out. The only outside traffic the app creates is ping probes and the public IP check.
5. No kernel drivers, packet capture or virtual adapters in this version. They can upset antivirus and game anti-cheat.
6. Do not disable adapters or change DNS, firewall or WiFi profiles.
7. Do not install software on my PC without asking.

## Phases

Finish each phase with passing tests, a short summary, and exact steps for me to try it.

**Phase 1: See every adapter.** Window with a card for each adapter that has internet, the "Other adapters" list, Merge tick boxes that are remembered, live ping, loss and speed. Updates as cables, WiFi and USB come and go. Changes nothing in Windows.
*Done when:* every adapter shown by `Get-NetAdapter` appears in the window with the right status, unplugging the cable updates its card within 3 seconds, a newly plugged connection gets a card within 5, the layout holds up with 1 to 5 cards using sample data, and each ping matches `ping -S <adapter address> 1.1.1.1` within a few ms.

**Phase 2: Combine engine.** Proxy and adapter chooser, tested without touching the system proxy.
*Done when:* unit tests cover every chooser rule and failover with 2, 3 and 4 connections, and `curl.exe -x http://127.0.0.1:<port>` with 8 or more parallel downloads shows traffic on every allowed connection, reaching at least 80% of the lines' separate speeds added up.
*Tip:* in automated tests, use a local server and treat `127.0.0.2`, `127.0.0.3` and so on as the adapters. Test a real third connection once I plug one in, and tell me if that has not been done.

**Phase 3: The Combine button.** System proxy on and off, with every restore path from rule 1.
*Done when:* browsing works with Combine on, pulling the cable mid-browse recovers within about 5 seconds, and killing the app in Task Manager then starting it again restores the old proxy setting.

**Phase 4: Main connection and Gaming mode.** The main choice, the helper, the switching rules and Gaming mode.
*Done when:*
- Each option changes which adapter new non-proxy connections use, and quitting restores the original metrics.
- With Ethernet as main, turning WiFi off during a long download and a running ping on Ethernet interrupts neither. The same holds the other way round.
- With Gaming mode on, a large download through the proxy uses only the other lines, and the main line's average ping stays within about 5 ms of idle.

**Phase 5: Finish.** Graph, tray, settings, messages, and a single-file exe.

## Later, not now

Rules per app, backup-only adapters, data limits, IPv6, and a whole-PC mode that also combines apps ignoring the proxy. That last one needs a virtual adapter or driver, so research it and ask me first.

## Start here

1. Read this file and `CLAUDE.md`.
2. Tell me in a few lines how you will build Phase 1, and mention anything here that looks wrong.
3. Build Phase 1, then stop.
