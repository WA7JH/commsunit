#!/bin/bash
set -e
cd "$(dirname "$0")"
mkdir -p build
API=/usr/lib/mono/4.6-api
mcs -sdk:4.5 -nostdlib -noconfig -target:winexe -platform:anycpu -optimize+ -out:build/CommsUnit.exe -win32icon:src/icon.ico -resource:src/ui.html,ui.html -resource:src/icon.png,icon.png -resource:src/vendor/markercluster.js,markercluster.js -resource:src/vendor/markercluster.css,markercluster.css -resource:src/sym0.png,sym0.png -resource:src/sym1.png,sym1.png -resource:src/sym2.png,sym2.png -resource:src/vendor/leaflet.js,leaflet.js -resource:src/vendor/leaflet.css,leaflet.css -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Web.Extensions.dll -r:$API/System.Windows.Forms.dll -r:$API/System.Drawing.dll -r:$API/System.Management.dll -r:$API/System.ServiceProcess.dll -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll src/Host.cs
