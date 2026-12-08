@echo off
rem 文献管理 x Claude Code 中継を起動する（ダブルクリック）。使っている間はこの窓を開いたままにする。
chcp 65001 >nul
cd /d "%~dp0"
set "PATH=%USERPROFILE%\.local\bin;%APPDATA%\npm;%PATH%"
set PYTHONUTF8=1
where py >nul 2>nul && (py -3 bunken-helper.py & goto :end)
where python >nul 2>nul && (python bunken-helper.py & goto :end)
echo Python がありません。Microsoft Store で「Python 3.12」を入れるか、PowerShell で  winget install Python.Python.3.12  を実行してから、もう一度開いてください。
:end
pause
