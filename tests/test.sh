#!/bin/sh
# Builds and runs the automated tests (Linux with Mono).
set -e
cd "$(dirname "$0")/.."
out="$(mktemp -d)"
mcs -sdk:4.5 -out:"$out/tests.exe" -main:Tests -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.ServiceProcess.dll \
  -r:System.Management.dll -r:System.Web.Extensions.dll *.cs tests/Tests.cs
status=0
mono "$out/tests.exe" || status=$?
rm -rf "$out"
exit $status
