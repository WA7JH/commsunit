# Builds CommsUnit.exe on Windows with the C# compiler that ships with Visual Studio / Build Tools.
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force build | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$csc = $null
if (Test-Path $vswhere) {
  $vs = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
  if ($vs) { $csc = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe' }
}
if (-not $csc -or -not (Test-Path $csc)) { throw 'Roslyn csc.exe not found. Install Visual Studio Build Tools (MSBuild).' }

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'System.dll','System.Core.dll','System.Web.Extensions.dll','System.Windows.Forms.dll','System.Drawing.dll',
        'System.Management.dll','System.ServiceProcess.dll','System.Security.dll','System.Xml.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll' |
        ForEach-Object { "/r:$fw\$_" }
$res = @('src\ui.html,ui.html','src\icon.png,icon.png','docs\CommsUnit-User-Guide.pdf,guide-user.pdf','docs\CommsUnit-Quick-Start-Guides.pdf,guide-quick.pdf','src\sym0.png,sym0.png','src\sym1.png,sym1.png','src\sym2.png,sym2.png',
         'src\vendor\leaflet.js,leaflet.js','src\vendor\leaflet.css,leaflet.css',
         'src\vendor\markercluster.js,markercluster.js','src\vendor\markercluster.css,markercluster.css','src\share.html,share.html','src\mapdraw.js,mapdraw.js','src\mapdraw.css,mapdraw.css','src\icons.zip,icons.zip',
         'src\roku\manifest,roku/manifest','src\roku\source\main.brs,roku/source/main.brs','src\roku\components\MapScene.xml,roku/components/MapScene.xml','src\roku\components\MapScene.brs,roku/components/MapScene.brs','src\roku\components\Fetch.xml,roku/components/Fetch.xml','src\roku\components\Fetch.brs,roku/components/Fetch.brs','src\roku\images\icon_hd.png,roku/images/icon_hd.png','src\roku\images\corner_l.png,roku/images/corner_l.png','src\roku\images\corner_r.png,roku/images/corner_r.png','src\roku\images\icon_fhd.png,roku/images/icon_fhd.png','src\roku\images\splash_fhd.png,roku/images/splash_fhd.png','src\roku\sounds\surf.mp3,roku/sounds/surf.mp3','src\ambient.bin,ambient.bin') |
        ForEach-Object { "/resource:$_" }
# The drone receiver's program for ESP32-S3 boards, if it's there (the release build puts it there)
$board = 'build\firmware\remoteid-esp32s3.bin'
if (Test-Path $board) { $res += "/resource:$board,remoteid-esp32s3.bin" }

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /out:build\CommsUnit.exe /win32icon:src\icon.ico @res @refs (Get-ChildItem src\host\*.cs).FullName
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
Write-Host 'Built build\CommsUnit.exe'
