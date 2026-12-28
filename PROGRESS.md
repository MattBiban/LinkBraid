# LinkBraid progress

**Now:** 1.0.2 is built: `publish\LinkBraid.exe`. It no longer asks a needless question when the main line comes back. What is left needs your hands (see *Needs you*).

Legend: [x] done and checked, [ ] not done yet

## Phase 1: See every adapter
- [x] Solution and projects
- [x] Read and sort every adapter
- [x] Ping, loss, speed and online/offline rules
- [x] Live monitor
- [x] Window: cards, "Other adapters", Merge ticks, rename
- [x] Checked against `Get-NetAdapter` and `ping -S`

## Phase 2: Combine engine
- [x] Adapter chooser
- [x] Proxy (HTTP, HTTPS, SOCKS5)
- [x] Failover (tested with 2, 3 and 4 lines)
- [x] Real parallel download: cable 24 + WiFi 47 = 72.5 Mbps together

## Phase 3: The Combine button
- [x] System proxy on and off
- [x] Restore on quit, kill, restart of the app and the Windows shutdown message (the PC itself was not shut down)
- [x] Real browsing test: WiFi dropped mid-browse, all 16 page loads worked
- [x] Real cable test: cable pulled, pages loaded over WiFi 21 s later (the exact switching time was not measured). Plugged back in: card back in 0.8 s, 127 of 127 pages loaded

## Phase 4: Main connection and Gaming mode
- [x] Main connection rules
- [x] Admin helper
- [x] Gaming mode
- [x] Real switching test: every option works within about a second; Ethernet download and ping untouched while WiFi was gone
- [x] Real Gaming mode test: main line 3.6 ms under a 31 Mbps download, 3.7 ms idle

## Phase 5: Finish
- [x] Graph with a picker (download, upload, both, ping, per line, 1/5/15 min)
- [x] Final design
- [x] Tray, settings, messages
- [x] Single-file exe (883 KB). Repeated on it: Combine, WiFi drop, force-close, Wi-Fi as main, Gaming mode, quit and the shutdown message

Build it again with `dotnet publish src/LinkBraid.App -c Release -o publish`.

## Needs you
- **Try a phone or USB adapter** as a third connection. That has only been tested with pretend lines.
