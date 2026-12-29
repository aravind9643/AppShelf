# Tests, publishes the app to artifacts\AppShelf, and builds the installer in artifacts.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
function Invoke-Step { & $dotnet @args; if ($LASTEXITCODE) { throw "dotnet $($args[0]) failed" } }

Invoke-Step test tests/AppShelf.Tests --filter 'Category!=Live'
# Start from an empty folder, so files from older builds never reach the installer.
$app = Join-Path $PSScriptRoot 'artifacts\AppShelf'
if (Test-Path $app) { Remove-Item -LiteralPath $app -Recurse }
Invoke-Step publish src/AppShelf.App -c Release -o $app -v q
# Always rebuilt: a skipped build could leave an older app in the installer.
Invoke-Step build installer -c Release -v q --no-incremental
Get-ChildItem artifacts\*.msi | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB) } }, LastWriteTime
