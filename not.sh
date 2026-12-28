#!/usr/bin/env bash
# The not tool straight from the framework's folder, without installing it: ./not.sh designer [project],
# ./not.sh validate, ./not.sh mcp, ... (like `not`). It builds the tool first (the first time also its client, which
# needs Node.js); the build's output goes to stderr, so `not.sh mcp` keeps stdout for the MCP client.
tool="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/Designer/NotDesigner"
program="$tool/bin/Debug/net10.0/NotDesigner.dll"
[ -f "$tool/wwwroot/index.html" ] || echo "Building the designer's client (once)..." >&2
if ! dotnet build "$tool" -nologo -v q >&2; then
  # A designer of this folder that is running keeps its program: start that one.
  [ -f "$program" ] || exit 1
  echo "The build failed; starting the program built last." >&2
fi
exec dotnet "$program" "$@"
