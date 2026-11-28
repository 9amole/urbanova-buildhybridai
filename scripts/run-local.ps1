# Runs the whole URBANOVA stack on this PC: the S20 engine, the .NET API and the React frontend.
# Keys are generated once into .local/secrets.json (git-ignored) and passed through environment variables.
# They are never printed.
#
#   powershell -ExecutionPolicy Bypass -File scripts\run-local.ps1 [-Python <path to python.exe>] [-Only engine|api|web]
param(
  [string]$Python = '',
  [ValidateSet('all', 'engine', 'api', 'web')][string]$Only = 'all'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$local = Join-Path $root '.local'
New-Item -ItemType Directory -Force (Join-Path $local 'engine-data') | Out-Null
$secretsFile = Join-Path $local 'secrets.json'

function New-Key([int]$bytes = 48) {
  $b = New-Object byte[] $bytes
  [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
  return [Convert]::ToBase64String($b).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}
if (-not (Test-Path $secretsFile)) {
  @{ serviceKey = New-Key; jwtKey = New-Key 64; otpHashKey = New-Key } | ConvertTo-Json | Out-File -Encoding utf8 $secretsFile
  Write-Host 'Generated local keys in .local/secrets.json (not shown, not committed).'
}
$s = Get-Content $secretsFile -Raw | ConvertFrom-Json
$dataDir = Join-Path $local 'engine-data'
$fileStore = Join-Path $dataDir 'filestore'

if (-not $Python) {
  $candidates = @((Join-Path $root 'ai-engine\.venv\Scripts\python.exe'), (Join-Path $root '..\urbanova-phase1\.venv\Scripts\python.exe'))
  $Python = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $Python) { throw 'No Python venv found. Create one in ai-engine\.venv (pip install -r ai-engine\requirements.txt) or pass -Python.' }
}

if ($Only -in 'all', 'engine') {
  $engineEnv = @{
    URBANOVA_SERVICE_MODE = 'live'; URBANOVA_SERVICE_KEYS = $s.serviceKey; URBANOVA_DATA_DIR = $dataDir
    URBANOVA_FILESTORE = 'local'; URBANOVA_FILESTORE_ROOT = $fileStore; PYTHONIOENCODING = 'utf-8'
  }
  $engineEnv.GetEnumerator() | ForEach-Object { Set-Item "env:$($_.Key)" $_.Value }
  Start-Process -FilePath $Python -ArgumentList '-m', 'urbanova.service' -WorkingDirectory (Join-Path $root 'ai-engine') `
    -RedirectStandardOutput (Join-Path $local 'engine.log') -RedirectStandardError (Join-Path $local 'engine.err.log') -WindowStyle Hidden
  Write-Host 'Engine starting on http://127.0.0.1:8080 (logs: .local/engine*.log)'
}

if ($Only -in 'all', 'api') {
  $apiEnv = @{
    ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = 'http://localhost:5202'
    ConnectionStrings__UrbanovaDb = 'Server=(localdb)\MSSQLLocalDB;Database=Urbanova_Hybrid;Trusted_Connection=True;TrustServerCertificate=True'
    Jwt__Key = $s.jwtKey; EmailVerification__OtpHashKey = $s.otpHashKey
    AiEngineService__Enabled = 'true'; AiEngineService__BaseUrl = 'http://127.0.0.1:8080'; AiEngineService__ServiceKey = $s.serviceKey
    AiEngineService__WorkRequestTimeoutSeconds = '900'; AiEngineService__QuickRequestTimeoutSeconds = '90'
    EngineWorkspace__TenantId = 'local-dev'; EngineWorkspace__FileStoreRoot = $fileStore
  }
  $apiEnv.GetEnumerator() | ForEach-Object { Set-Item "env:$($_.Key)" $_.Value }
  # Run dotnet from outside backend/ so backend/global.json (SDK 10.0.402) does not block an older 10.0 SDK.
  Push-Location $local
  try {
    & dotnet ef database update --project (Join-Path $root 'backend\src\Urbanova.Infrastructure') --startup-project (Join-Path $root 'backend\src\Urbanova.Api')
    if ($LASTEXITCODE -ne 0) { throw 'Database migration failed.' }
  } finally { Pop-Location }
  Start-Process -FilePath 'dotnet' -ArgumentList 'run', '--project', (Join-Path $root 'backend\src\Urbanova.Api'), '--no-launch-profile' -WorkingDirectory $local `
    -RedirectStandardOutput (Join-Path $local 'api.log') -RedirectStandardError (Join-Path $local 'api.err.log') -WindowStyle Hidden
  Write-Host 'API starting on http://localhost:5202 (logs: .local/api*.log)'
}

if ($Only -in 'all', 'web') {
  Start-Process -FilePath 'npm.cmd' -ArgumentList '--prefix', (Join-Path $root 'frontend'), 'run', 'dev', '--', '--port', '5173' -WindowStyle Hidden
  Write-Host 'Frontend starting on http://localhost:5173'
}
