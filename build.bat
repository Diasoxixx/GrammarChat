@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET SDK was not found.
  echo Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0
  echo then run this file again.
  pause
  exit /b 1
)
dotnet build GrammarChat.csproj -c Release
if errorlevel 1 (
  echo.
  echo Build failed. Copy the errors above and send them to Claude.
  pause
  exit /b 1
)
echo.
echo Done. Your DLL is here:
for /r bin %%f in (GrammarChat.dll) do if exist "%%f" echo %%f
pause
