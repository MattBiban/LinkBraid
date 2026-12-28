# Privacy

LinkBraid has no account, no advertising and no statistics. Its makers get no data from you or your PC. The sites you visit are never saved.

LinkBraid contacts other computers only for this:

| When | Who | What for | Can you avoid it? |
|---|---|---|---|
| About once a second on each ticked connection, and every 10 to 60 seconds on the others. Faster for 15 seconds when Gaming mode compares your lines | Your ping target: `1.1.1.1` (Cloudflare), unless you choose another in the settings | To see whether the connection works, and how fast it answers | Choose another ping target |
| That target is slow or silent | `1.1.1.1` (Cloudflare) or `8.8.8.8` (Google) | To tell a silent target from a dead connection | No |
| A connection comes online | `1.1.1.1` (Cloudflare) | To ask which public IP address it has, so LinkBraid can warn you when two connections share one internet line | No |
| Shortly after every start and then once a day, or once an hour while GitHub doesn't answer | GitHub | To ask for the number of the newest version | Yes, with **Look for updates once a day** in the settings |
| You press **Look for an update** | GitHub | The same, at once | Don't press it |
| You press **Update now** | GitHub | To download the new version | Don't press it |
| You accept Ookla's terms for the speed test | Ookla | To download its Speedtest program (1 MB) and ask for the servers near you | Don't accept them |
| You start a speed test, or open its list of servers | Ookla and the test server, often run by an internet provider | To measure your speed. See below | Don't start one |
| The setup runs on a PC without .NET 10 | Microsoft | To download it | Install it yourself first |

Cloudflare, Google, GitHub, Microsoft and Ookla then see your IP address, as with any website. LinkBraid adds nothing about you, at most its own name.

**The speed test** is Ookla's own program, and LinkBraid starts it only after you accept Ookla's terms in the window. It sends Ookla your IP address, a number for your PC, your Windows version and the results. Ookla may share them, for example with internet providers. Its [privacy policy](https://www.speedtest.net/about/privacy) applies. LinkBraid itself keeps the results only until you close it. Ookla's program keeps a small settings file in `%APPDATA%\Ookla`, which stays when you uninstall LinkBraid.

**While Combine is on,** your browser and other programs that follow the Windows proxy setting go through LinkBraid on your own PC. It passes their connections on and keeps a site's name in memory for as long as it needs it to stay on one connection. HTTPS stays encrypted, so LinkBraid can't read what is inside. Its proxy listens on `127.0.0.1` only and can't be reached from the network.

**To keep games on your main line,** LinkBraid looks at which program opens a connection through it, and whether Windows lists that program as a game. In Gaming mode it also looks every few seconds at which programs have connections open, and over which line, to tell you when a game is on the wrong one. This is neither saved nor sent.

Your settings are in `%LOCALAPPDATA%\LinkBraid`. They hold your choices, such as the connections you ticked and any sites you listed under **Always on one connection**, and the name of your last WiFi network, so LinkBraid can connect to it again. They stay on your PC.
