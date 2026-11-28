param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\deployment')
)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!(Test-Path (Join-Path $repo 'backend\src\Urbanova.Api\appsettings.Production.json'))) {
    throw 'Create private appsettings.Production.json from appsettings.Production.example.json and configure real hosting settings before preparing the backend ZIP.'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$stage = Join-Path $output ('build-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$backend = Join-Path $stage 'backend'
$frontend = Join-Path $stage 'frontend'
$source = Join-Path $stage 'frontend-source'
New-Item -ItemType Directory -Path $backend, $frontend, $source -Force | Out-Null

function Assert-Exit([string]$Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step failed (exit $LASTEXITCODE)." }
}

Push-Location (Join-Path $repo 'backend')
try {
    dotnet publish src/Urbanova.Api/Urbanova.Api.csproj -p:PublishProfile=MonsterAsp -o $backend
    Assert-Exit 'Backend publish'
    dotnet ef migrations script --idempotent --project src/Urbanova.Infrastructure --startup-project src/Urbanova.Api --configuration Release --output (Join-Path $output 'database-update.sql')
    Assert-Exit 'Database script generation'
} finally { Pop-Location }

# Credentials and host-specific settings belong only in the private backend ZIP.
if (Test-Path (Join-Path $backend 'appsettings.Local.json')) { throw 'Local settings were published.' }
if (Test-Path (Join-Path $backend 'appsettings.Development.json')) { throw 'Development settings were published.' }
if (Test-Path (Join-Path $backend 'wwwroot')) { throw 'Stale frontend assets were published.' }
[xml]$iis = Get-Content (Join-Path $backend 'web.config')
$aspnet = $iis.configuration.location.'system.webServer'.aspNetCore
if ($aspnet.processPath -ne '.\Urbanova.Api.exe') { throw 'Expected a self-contained IIS application.' }
if (@($aspnet.environmentVariables.environmentVariable | Where-Object { $_.name -eq 'ASPNETCORE_ENVIRONMENT' -and $_.value -eq 'Production' }).Count -ne 1) {
    throw 'IIS must use Production.'
}

Push-Location (Join-Path $repo 'frontend')
$previousApi = $env:VITE_API_URL
try {
    $env:VITE_API_URL = 'https://urbanova.runasp.net'
    npm.cmd run build
    Assert-Exit 'Frontend production build'
} finally {
    $env:VITE_API_URL = $previousApi
    Pop-Location
}

# Vercel Build Output API: deploy the actual production assets without a remote build.
$vercelOutput = Join-Path $frontend '.vercel\output'
$static = Join-Path $vercelOutput 'static'
New-Item -ItemType Directory -Path $static -Force | Out-Null
Copy-Item -Path (Join-Path $repo 'frontend\dist\*') -Destination $static -Recurse
@'
{"version":3,"routes":[{"handle":"filesystem"},{"src":"/.*","dest":"/index.html"}]}
'@ | Set-Content -Path (Join-Path $vercelOutput 'config.json') -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot 'deploy-vercel.cmd') $frontend
Copy-Item (Join-Path $PSScriptRoot 'VERCEL.txt') (Join-Path $frontend 'README.txt')

# A separate source bundle supports importing the frontend as a Git project in Vercel.
foreach ($name in @('src', 'public', 'index.html', 'package.json', 'package-lock.json', 'vite.config.js', 'vercel.json', '.gitignore')) {
    $path = Join-Path $repo ('frontend\' + $name)
    if (Test-Path $path) { Copy-Item -LiteralPath $path -Destination $source -Recurse }
}
'VITE_API_URL=https://urbanova.runasp.net' | Set-Content (Join-Path $source '.env.production') -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot 'VERCEL.txt') (Join-Path $source 'DEPLOY.txt')

# ZipFile includes the hidden .vercel directory; Compress-Archive can omit hidden files.
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($bundle in @(
    @{ Directory = $backend; Name = 'urbanova-backend-monsterasp-win-x86.zip' },
    @{ Directory = $frontend; Name = 'urbanova-frontend-vercel.zip' },
    @{ Directory = $source; Name = 'urbanova-frontend-source.zip' }
)) {
    $archive = Join-Path $output $bundle.Name
    if (Test-Path -LiteralPath $archive) { throw "Archive already exists: $archive. Select a new output directory." }
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle.Directory, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
}
Copy-Item (Join-Path $PSScriptRoot 'DEPLOYMENT.ar.md') $output
Get-ChildItem $output -File | Select-Object Name, Length
