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
        'System.Management.dll','System.ServiceProcess.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll' |
        ForEach-Object { "/r:$fw\$_" }
$res = @('src\ui.html,ui.html','src\icon.png,icon.png','src\sym0.png,sym0.png','src\sym1.png,sym1.png','src\sym2.png,sym2.png',
         'src\vendor\leaflet.js,leaflet.js','src\vendor\leaflet.css,leaflet.css',
         'src\vendor\markercluster.js,markercluster.js','src\vendor\markercluster.css,markercluster.css') |
        ForEach-Object { "/resource:$_" }

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /out:build\CommsUnit.exe /win32icon:src\icon.ico @res @refs src\Host.cs
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
Write-Host 'Built build\CommsUnit.exe'
