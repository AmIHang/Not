# Installs the not tool (NotFramework.Tool: the designer, validate, the MCP server for AI agents) from the package next
# to this script, for the current user: afterwards `not designer` works in every new terminal. Needs the .NET SDK 10
# or newer (https://dotnet.microsoft.com/download) and git. An installed not of another version is replaced.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$package = Get-ChildItem -Path $here -Filter 'NotFramework.Tool.*.nupkg' | Select-Object -First 1
if (-not $package) { throw "There is no NotFramework.Tool package next to this script ($here)." }
$version = $package.BaseName.Substring('NotFramework.Tool.'.Length)

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The .NET SDK is needed (10 or newer): https://dotnet.microsoft.com/download' }
$sdk = (& dotnet --version) -as [string]
if ([int]($sdk.Split('.')[0]) -lt 10) { throw ".NET SDK $sdk is too old: not needs 10 or newer (https://dotnet.microsoft.com/download)." }

# Another version goes first: an update does not go back to an older one, and a package of the same version may differ.
if (& dotnet tool list --global | Select-String -SimpleMatch 'notframework.tool') {
  & dotnet tool uninstall --global NotFramework.Tool | Out-Null
}
& dotnet tool install --global NotFramework.Tool --version $version --add-source $here --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "not $version is installed. Start the designer with: not designer"
if (-not (Get-Command not -ErrorAction SilentlyContinue)) {
  Write-Host "Open a new terminal first (dotnet's tools folder, $env:USERPROFILE\.dotnet\tools, is on the PATH there)."
}
