# Installs, updates and removes the real dist/LinkBraid-Setup.exe, and changes the proxy setting on the way.
# That is why it only runs on GitHub's machines (.github/workflows/build.yml), never on a PC somebody uses.
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This check replaces the LinkBraid of this PC, so it only runs on GitHub.' }
$root = Split-Path $PSScriptRoot
Set-Location -LiteralPath $root
$app = "$env:LOCALAPPDATA\Programs\LinkBraid"; $exe = "$app\LinkBraid.exe"; $data = "$env:LOCALAPPDATA\LinkBraid"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LinkBraid_is1'
$link = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\LinkBraid.lnk"
$none = "$env:TEMP\no-net-here"; New-Item -ItemType Directory $none -Force | Out-Null

$script:bad = 0
function Confirm-That($name, $ok) { if ($ok) { "ok    $name" } else { "FAIL  $name"; $script:bad++ } }
# Start-Process -Wait would also wait for the LinkBraid that the setup opens again.
function Start-Quietly($file, $more = '') {
    $p = Start-Process $file "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $more" -PassThru; $null = $p.Handle
    if ($p.WaitForExit(120000)) { $p.ExitCode } else { 'still running' }
}
function Start-Setup($more = '') { Start-Quietly 'dist\LinkBraid-Setup.exe' "/LOG=dist\setup.log $more" }
function Wait-Until($what) { $end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end) { if (& $what) { return $true }; Start-Sleep -Milliseconds 200 }; $false }
function Get-App { @(Get-Process LinkBraid -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }
function Get-Runtime { ((Get-App)[0].Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName }
function Test-Ready { $signal = $null; $there = [Threading.EventWaitHandle]::TryOpenExisting('Local\LinkBraid.Quit', [ref]$signal); if ($there) { $signal.Dispose() }; $there }

# Sets the Windows proxy the way LinkBraid does.
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class Proxy {
  [StructLayout(LayoutKind.Sequential)] struct Option { public int Id; public IntPtr Value; }
  [StructLayout(LayoutKind.Sequential)] struct List { public int Size; public IntPtr Connection; public int Count; public int Error; public IntPtr Options; }
  [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "InternetSetOptionW")] static extern bool Set(IntPtr h, int option, ref List list, int size);
  public static bool Use(string server) {
    int one = Marshal.SizeOf(typeof(Option)); IntPtr options = Marshal.AllocHGlobal(2 * one);
    Marshal.StructureToPtr(new Option { Id = 1, Value = (IntPtr)3 }, options, false);
    Marshal.StructureToPtr(new Option { Id = 2, Value = Marshal.StringToHGlobalUni(server) }, IntPtr.Add(options, one), false);
    var list = new List { Size = Marshal.SizeOf(typeof(List)), Count = 2, Options = options };
    return Set(IntPtr.Zero, 75, ref list, list.Size);
  }
}
"@
function Get-Proxy { $k = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'; "$($k.ProxyEnable) $($k.ProxyServer)" }

# A PC without .NET.
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run LinkBraid '"C:\old place\LinkBraid.exe" --tray'
Confirm-That 'installs on a PC without .NET' ((Start-Setup "/NETROOT=`"$none`"") -eq 0 -and (Test-Path -LiteralPath $exe))
$own = (Get-ChildItem -LiteralPath "$app\dotnet\shared\Microsoft.WindowsDesktop.App" -ErrorAction SilentlyContinue).Name
Confirm-That 'gets .NET 10 from Microsoft' ($own -match '^10\.0\.\d+$' -and -not (Test-Path -LiteralPath "$app\dotnet-new"))
Confirm-That 'brings the licences' ((Test-Path -LiteralPath "$app\licenses\linkbraid.txt") -and (Test-Path -LiteralPath "$app\licenses\third-party.txt"))
Confirm-That 'does not say where it was built' (-not [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($exe)).Contains($root))
Confirm-That 'is in the Start menu' (Test-Path -LiteralPath $link)
Confirm-That 'is listed in Windows, with its version' ((Get-ItemProperty $entry).DisplayVersion -match '^\d+\.\d+\.\d+$')
Confirm-That 'starts with Windows from the new place' ((Get-ItemProperty $run).LinkBraid -eq "`"$exe`" --tray")
Confirm-That 'stays closed when it was closed' ((Get-App).Count -eq 0)

$sample = Start-Process $exe '--sample 3' -PassThru; $null = $sample.Handle
Confirm-That 'shows its window' (Wait-Until { (Get-App).Count -and (Get-App)[0].MainWindowTitle -eq 'LinkBraid' })
Confirm-That 'runs on the .NET that came with it' ((Get-Runtime) -like "$app\dotnet\*")
$null = (Get-App)[0].CloseMainWindow()
Confirm-That 'closes without an error' ($sample.WaitForExit(20000) -and $sample.ExitCode -eq 0)

# An update while it runs, on a PC that has a .NET for all apps by now.
Start-Process $exe '--tray'; $null = Wait-Until { Test-Ready }; $before = (Get-App)[0].Id
Confirm-That 'updates while it runs' ((Start-Setup) -eq 0)
Confirm-That 'is open again after that' ((Wait-Until { Test-Ready }) -and (Get-App).Count -eq 1 -and (Get-App)[0].Id -ne $before)
Confirm-That 'and still in the tray' ((Get-CimInstance Win32_Process -Filter "ProcessId=$((Get-App)[0].Id)").CommandLine -like '*--tray*')
Confirm-That 'an update from the window brings the window back' ((Start-Setup '/WINDOW=1') -eq 0 -and (Wait-Until { (Get-App).Count -and (Get-App)[0].MainWindowTitle -eq 'LinkBraid' }))

Confirm-That 'uninstalls while it runs' ((Start-Quietly "$app\unins000.exe") -eq 0 -and (Wait-Until { -not (Test-Path -LiteralPath $app) }) -and (Get-App).Count -eq 0)
Confirm-That 'leaves nothing in the Start menu, the list of apps or the start of Windows' (-not (Test-Path -LiteralPath $link) -and -not (Test-Path $entry) -and $null -eq (Get-ItemProperty $run).LinkBraid)

# A PC that has .NET, and a LinkBraid that crashed while Combine was on.
Confirm-That 'uses the .NET the PC has' ((Start-Setup) -eq 0 -and -not (Test-Path -LiteralPath "$app\dotnet"))
Start-Process $exe '--sample 3'
Confirm-That 'shows its window on that too' ((Wait-Until { (Get-App).Count -and (Get-App)[0].MainWindowTitle -eq 'LinkBraid' }) -and (Get-Runtime) -like "$env:ProgramFiles\dotnet\*")
$null = (Get-App)[0].CloseMainWindow(); $null = Wait-Until { (Get-App).Count -eq 0 }
New-Item -ItemType Directory $data -Force | Out-Null
[IO.File]::WriteAllText("$data\restore.json", '{"Proxy":{"Flags":1,"Server":null,"Bypass":null,"AutoConfigUrl":null},"OurProxy":"127.0.0.1:9","Metrics":[],"Owner":0}')
New-Item -ItemType Directory "$data\speedtest" -Force | Out-Null; [IO.File]::WriteAllText("$data\speedtest\speedtest.exe", 'pretend')
[IO.File]::WriteAllText("$data\settings.json", '{}')
$null = [Proxy]::Use('127.0.0.1:9'); $was = Get-Proxy
$null = Start-Quietly "$app\unins000.exe"; $null = Wait-Until { -not (Test-Path -LiteralPath $app) }
Confirm-That 'uninstalling after a crash puts the proxy setting back' ($was -eq '1 127.0.0.1:9' -and (Get-Proxy) -like '0*' -and -not (Test-Path -LiteralPath "$data\restore.json"))
Confirm-That 'uninstalling keeps the settings but not the speed test program' ((Test-Path -LiteralPath "$data\settings.json") -and -not (Test-Path -LiteralPath "$data\speedtest"))

if ($script:bad) { "$script:bad failed"; Get-Content dist\setup.log -Tail 40 -ErrorAction SilentlyContinue; exit 1 }
'All passed'
