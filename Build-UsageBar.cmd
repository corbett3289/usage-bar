@echo off
setlocal
set "framework=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "source=%~dp0"
set "output=%~dp0bin"

if not exist "%framework%\csc.exe" (
    echo The Windows .NET Framework compiler was not found.
    exit /b 1
)
if not exist "%output%" mkdir "%output%"

"%framework%\csc.exe" /nologo /langversion:5 /optimize+ /warnaserror /target:exe /main:UsageBar.ClaudeStatusline ^
    /reference:System.Web.Extensions.dll /out:"%output%\ClaudeStatusline.exe" ^
    "%source%QuotaWindow.cs" "%source%ClaudeStatusline.cs"
if errorlevel 1 exit /b 1

"%framework%\csc.exe" /nologo /langversion:5 /optimize+ /warnaserror /target:winexe /main:UsageBar.Program ^
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll ^
    /reference:"%framework%\WPF\UIAutomationClient.dll" /reference:"%framework%\WPF\UIAutomationTypes.dll" /reference:"%framework%\WPF\WindowsBase.dll" ^
    /win32manifest:"%source%UsageBar.manifest" /out:"%output%\UsageBar.exe" ^
    "%source%Program.cs" "%source%DetailsForm.cs" "%source%QuotaWindow.cs" "%source%ManualClaude.cs" ^
    "%source%TaskbarOverlay.cs" "%source%ClaudeStatusline.cs" "%source%ClaudeDesktop.cs" "%source%CodexProvider.cs" "%source%AgentActivity.cs" "%source%DisplayOptions.cs" "%source%CardModel.cs"
if errorlevel 1 exit /b 1

echo Built %output%\UsageBar.exe
