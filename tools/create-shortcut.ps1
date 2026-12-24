# Cria (ou atualiza) o atalho do MonitorHub no menu Iniciar do usuario atual.
$ErrorActionPreference = 'Stop'
$program = (Resolve-Path (Join-Path $PSScriptRoot '..\dist\MonitorHub.exe')).Path
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'MonitorHub.lnk'

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($link)
$shortcut.TargetPath = $program
$shortcut.WorkingDirectory = Split-Path $program
$shortcut.IconLocation = "$program,0"
$shortcut.Description = 'Janelas e brilho das telas'
$shortcut.Save()

Write-Host "Atalho no menu Iniciar: $link"
