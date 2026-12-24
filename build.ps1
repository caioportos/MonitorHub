# Compila, testa e publica o MonitorHub na pasta "dist". Com -Atalho, cria também o atalho no menu Iniciar.
# Se o MonitorHub estiver aberto a partir de "dist", feche-o antes (ícone perto do relógio > Sair).
param([switch]$Atalho)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Set-Location $PSScriptRoot

dotnet run --project tests/MonitorHub.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Os testes falharam; nada foi publicado.' }

dotnet publish src/MonitorHub.App -c Release -o dist --nologo
if ($LASTEXITCODE -ne 0) { throw 'A publicação falhou.' }

if ($Atalho) { & (Join-Path $PSScriptRoot 'tools\create-shortcut.ps1') }

Write-Host "Pronto: $PSScriptRoot\dist\MonitorHub.exe"
