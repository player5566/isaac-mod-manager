@echo off
rem Build Isaac Mod Manager with the .NET Framework compiler that ships with Windows (C# 5)
rem Usage: build.bat [nopause] [output.exe]
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
cd /d "%~dp0"
set OUT=%~2
if "%OUT%"=="" set OUT=..\ModManager.exe
"%FW%\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32icon:app.ico /resource:guide-zh.txt,guide-zh.txt /resource:guide-en.txt,guide-en.txt /resource:lang-en.txt,lang-en.txt /resource:lang-zh-CN.txt,lang-zh-CN.txt "/out:%OUT%" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\System.Net.Http.dll" /r:Microsoft.CSharp.dll Lang.cs Core.cs Windows.cs Ui.cs MainForm.cs Online.cs Launcher.cs Locate.cs Update.cs ConfigForm.cs Guide.cs Companions.cs Kinds.cs Share.cs HintList.cs Program.cs
if errorlevel 1 (
  echo BUILD FAILED
  if not "%1"=="nopause" pause
  exit /b 1
)
echo OK: %OUT%
