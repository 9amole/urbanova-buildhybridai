@echo off
setlocal
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo Install Node.js 22 or newer first, then run this file again.
  pause
  exit /b 1
)
echo Link to the EXISTING Vercel project for urbanova-arch.vercel.app.
call npx --yes vercel@latest link
if errorlevel 1 goto failed
call npx --yes vercel@latest deploy --prebuilt --prod
if errorlevel 1 goto failed
echo Deployment completed. Check the production URL printed above.
pause
exit /b 0
:failed
echo Deployment failed. Read the error above. If login is required, run: npx vercel login
pause
exit /b 1
