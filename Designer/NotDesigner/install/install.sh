#!/usr/bin/env bash
# Installs the not tool (NotFramework.Tool: the designer, validate, the MCP server for AI agents) from the package next
# to this script, for the current user: afterwards `not designer` works in every new terminal. Needs the .NET SDK 10
# or newer (https://dotnet.microsoft.com/download) and git. An installed not of another version is replaced.
# Run it with: bash install.sh
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
package="$(ls "$here"/NotFramework.Tool.*.nupkg 2>/dev/null | head -n 1 || true)"
if [ -z "$package" ]; then echo "There is no NotFramework.Tool package next to this script ($here)." >&2; exit 1; fi
version="$(basename "$package" .nupkg)"
version="${version#NotFramework.Tool.}"

if ! command -v dotnet >/dev/null; then echo "The .NET SDK is needed (10 or newer): https://dotnet.microsoft.com/download" >&2; exit 1; fi
sdk="$(dotnet --version)"
if [ "${sdk%%.*}" -lt 10 ]; then echo ".NET SDK $sdk is too old: not needs 10 or newer (https://dotnet.microsoft.com/download)." >&2; exit 1; fi

# Another version goes first: an update does not go back to an older one, and a package of the same version may differ.
if dotnet tool list --global | grep -qi '^notframework\.tool '; then
  dotnet tool uninstall --global NotFramework.Tool >/dev/null
fi
dotnet tool install --global NotFramework.Tool --version "$version" --add-source "$here" --ignore-failed-sources

echo
echo "not $version is installed. Start the designer with: not designer"
if ! command -v not >/dev/null; then
  echo "Put dotnet's tools folder on the PATH, e.g. in ~/.bashrc or ~/.zshrc: export PATH=\"\$PATH:\$HOME/.dotnet/tools\""
fi
