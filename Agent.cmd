@echo off
setlocal
if exist "%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" (
 "%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe" -I "%~dp0agent.py" %*
) else (
 python -I "%~dp0agent.py" %*
)
