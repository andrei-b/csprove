@echo off
setlocal
set DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false
set APPDATA=%~dp0tools\home
if exist "%~dp0tools\dotnet\dotnet.exe" set "DOTNET_ROOT=%~dp0tools\dotnet"
if defined DOTNET_ROOT set "PATH=%DOTNET_ROOT%;%PATH%"
set "DOTNET_CLI_HOME=%~dp0tools\home"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "NUGET_PACKAGES=%~dp0tools\cache"
if /i "%~1"=="--build" goto build
if "%~1"=="" goto demo
dotnet "%~dp0Verifier\bin\Release\net8.0\Verifier.dll" %*
exit /b %errorlevel%
:demo
dotnet "%~dp0Verifier\bin\Release\net8.0\Verifier.dll" "%~dp0Samples\bin\Release\net8.0\Samples.dll" --method Examples.Clamp
pause
exit /b
:build
pushd "%~dp0"
if exist tools\NuGet.Config (
 dotnet restore MiniRattle.sln --configfile tools\NuGet.Config --source tools\packages -m:1 || exit /b 1
) else (
 dotnet restore MiniRattle.sln -m:1 || exit /b 1
)
for %%C in (Debug Release) do (
 dotnet build MiniRattle.sln --no-restore -m:1 -c %%C --disable-build-servers || exit /b 1
 dotnet Tests\bin\%%C\net8.0\Tests.dll || exit /b 1
 dotnet Verifier\bin\%%C\net8.0\Verifier.dll Advanced\bin\%%C\net8.0\Advanced.dll --msbuild || exit /b 1
 dotnet Advanced\bin\%%C\net8.0\Advanced.dll || exit /b 1
)
popd

