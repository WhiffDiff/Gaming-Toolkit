#!/bin/sh
set -e
cd "$(dirname "$0")"
python3 makeicon.py
python3 makeres.py
mcs -sdk:4.5 -target:winexe -platform:anycpu -optimize+ -win32res:app.res -resource:logo.png,logo.png -resource:app.ico,app.ico -out:GamingToolkit.exe \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.ServiceProcess.dll -r:System.Management.dll -r:System.Web.Extensions.dll \
  Core.cs Windows.cs App.cs Settings.cs Extras.cs LogView.cs Controls.cs Updates.cs Pages.cs SafeDelete.cs Apps.cs Hints.cs Views.cs Checks.cs Storage.cs Cards.cs MyPc.cs
