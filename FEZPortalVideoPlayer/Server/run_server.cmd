@echo off
rem Starts video_server.py, setting up its Python packages in .venv the first time.
rem   run_server.cmd                                   the FEZ test video
rem   run_server.cmd "https://youtu.be/..."            any YouTube video (quote URLs)
rem   run_server.cmd clip.mp4 --size 320x182 --quality 60
setlocal
cd /d "%~dp0"
if not exist .venv\Scripts\python.exe (
    echo First run: setting up yt-dlp, ffmpeg and Pillow in .venv ...
    python -m venv .venv || goto :failed
    .venv\Scripts\python.exe -m pip install --disable-pip-version-check -q -r requirements.txt || goto :failed
)
if "%~1"=="" (
    .venv\Scripts\python.exe video_server.py https://youtu.be/0KtH6_i0wfA
) else (
    .venv\Scripts\python.exe video_server.py %*
)
exit /b %errorlevel%

:failed
echo Setup failed. Delete the .venv folder and try again.
exit /b 1
