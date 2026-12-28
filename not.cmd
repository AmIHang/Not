@echo off
rem The not tool straight from the framework's folder, without installing it: not.cmd designer [project], not.cmd
rem validate, not.cmd mcp, ... (like `not`). It builds the tool first (the first time also its client, which needs
rem Node.js); the build's output goes to stderr, so `not.cmd mcp` keeps stdout for the MCP client.
setlocal
set "tool=%~dp0Designer\NotDesigner"
set "program=%tool%\bin\Debug\net10.0\NotDesigner.dll"
if not exist "%tool%\wwwroot\index.html" echo Building the designer's client (once)... 1>&2
dotnet build "%tool%" -nologo -v q 1>&2
if errorlevel 1 (
  rem A designer of this folder that is running keeps its program: start that one.
  if not exist "%program%" exit /b 1
  echo The build failed; starting the program built last. 1>&2
)
dotnet "%program%" %*
