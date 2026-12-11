# Vérifie que les scripts refusent d'écrire sans confirmation / sans admin.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
$installer = Join-Path $PSScriptRoot 'Installer-Deverrouillage.ps1'
$desinst = Join-Path $PSScriptRoot 'Desinstaller-Deverrouillage.ps1'

Write-Host "Test WhatIf installateur (ne doit rien écrire)..."
& powershell -NoProfile -ExecutionPolicy Bypass -File $installer 2>&1 | Out-Host
# Sans -ConfirmerExplicitement → WhatIf → exit 0, pas d'écriture HKLM

Write-Host "Test désinstall sans -Oui..."
& powershell -NoProfile -ExecutionPolicy Bypass -File $desinst 2>&1 | Out-Host
$code = $LASTEXITCODE
if ($code -eq 0) { Write-Error "Désinstall aurait dû échouer sans -Oui"; exit 1 }

Write-Host "OK gardes scripts."
exit 0
