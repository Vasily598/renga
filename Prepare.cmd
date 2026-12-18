@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Microsoft .NET Framework 4.8 x64 is required.
  goto :failed
)
if not exist "build" mkdir "build" || goto :failed
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /out:build\Prepare.exe /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll tools\Prepare.cs
if errorlevel 1 goto :failed
"build\Prepare.exe" "%~1"
if errorlevel 1 goto :failed
if exist "src\Plugin.cs" (
  "%CSC%" /nologo /target:library /platform:x64 /optimize+ /codepage:65001 /out:build\RengaCutter.dll /reference:build\Interop.Renga.dll /reference:build\Renga.NET.PluginUtility.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll src\*.cs
  if errorlevel 1 goto :failed
  set "FILES=src"
) else (
  copy /y "plugin\RengaCutter.dll" "build\RengaCutter.dll" >nul || goto :failed
  set "FILES=plugin"
)
if not exist "Ready\RengaCutter" mkdir "Ready\RengaCutter" || goto :failed
for %%F in (Interop.Renga.dll Interop.stdole.dll Renga.NET.PluginUtility.dll RengaCutter.dll) do (
  copy /y "build\%%F" "Ready\RengaCutter\%%F" >nul || goto :failed
)
for %%F in (Cut.png RengaCutter.rndesc) do (
  copy /y "%FILES%\%%F" "Ready\RengaCutter\%%F" >nul || goto :failed
)
echo.
echo Done. Copy Ready\RengaCutter to the Plugins directory of Renga.
popd
if "%~1"=="" pause
exit /b 0

:failed
echo.
echo Setup failed. See the message above. Do not install incomplete files.
popd
if "%~1"=="" pause
exit /b 1
