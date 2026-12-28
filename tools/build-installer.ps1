# Builds dist/LinkBraid-Setup.exe:  powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1
# Needs Inno Setup 6:              winget install JRSoftware.InnoSetup --scope user
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing. Install it with: winget install JRSoftware.InnoSetup --scope user' }

# The setup is small: it downloads .NET from Microsoft on a PC that has none. This looks up the newest 10.0 and pins the exact files. They stay in dist for the next time.
$list = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
$net = $list.'latest-runtime'
if ($net -notmatch '^10\.0\.\d+$') { throw "Microsoft lists .NET $net, which is no finished 10.0." }
$latest = $list.releases | Where-Object { $_.runtime.version -eq $net } | Select-Object -First 1
$defines = @("/DNetVersion=$net")
$bytes = 0
New-Item -ItemType Directory dist -Force | Out-Null
foreach ($part in @('Net', 'runtime', 'dotnet-runtime-win-x64.zip'), @('Desktop', 'windowsdesktop', 'windowsdesktop-runtime-win-x64.zip')) {
    $file = $latest.($part[1]).files | Where-Object name -eq $part[2]
    $path = ([uri]$file.url).AbsolutePath -replace '^/dotnet/', ''
    $zip = 'dist\' + ($path -split '/')[-1]
    if (-not (Test-Path -LiteralPath $zip)) {
        curl.exe -fsSL -o $zip $file.url
        if ($LASTEXITCODE) { throw "$zip could not be downloaded." }
    }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA512).Hash -ne $file.hash) {
        Remove-Item -LiteralPath $zip
        throw "$zip is not what Microsoft lists, so it was removed. Run this again to download it."
    }
    $bytes += (Get-Item -LiteralPath $zip).Length
    $defines += "/D$($part[0])Path=$path", "/D$($part[0])Hash=$((Get-FileHash -LiteralPath $zip).Hash.ToLower())"
}
$defines += "/DNetMB=$([Math]::Round($bytes / 1e6))"

# A folder of its own, emptied first: publishing never removes files that no longer belong.
$files = 'dist\installer-files'
if (Test-Path -LiteralPath $files) { Remove-Item -LiteralPath $files -Recurse -Force }
# The path is relative to the project, because the SDK's copy step fails on full paths with an apostrophe.
dotnet publish src/LinkBraid.App -c Release -r win-x64 --self-contained false -p:PublishDir=..\..\dist\installer-files\ -v quiet
if ($LASTEXITCODE) { throw 'Publishing failed.' }
New-Item -ItemType Directory "$files\licenses" | Out-Null
Copy-Item LICENSE "$files\licenses\linkbraid.txt"
Copy-Item THIRD-PARTY-NOTICES.md "$files\licenses\third-party.txt"

& $iscc /Q @defines installer\LinkBraid.iss
if ($LASTEXITCODE) { throw 'Building the installer failed.' }
Remove-Item -LiteralPath $files -Recurse -Force
'{0}  {1:n1} MB, downloads .NET {2} where it is missing' -f 'dist\LinkBraid-Setup.exe', ((Get-Item dist\LinkBraid-Setup.exe).Length / 1MB), $net
