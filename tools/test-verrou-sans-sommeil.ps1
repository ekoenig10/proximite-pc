#Requires -Version 5.1
<#
.SYNOPSIS
  Preuve manuelle : LockWorkStation sans entrée en veille moderne (Kernel-Power 506).

.DESCRIPTION
  N'active PAS le mode réel de ProximitePC. Verrouille la session Windows directement,
  attend >= 90 s (LogonUI), puis vérifie l'absence d'événements Kernel-Power 506.

  NE PAS LANCER si l'utilisateur est présent devant le PC : la session sera verrouillée.

.PARAMETER WaitSeconds
  Durée minimale de session verrouillée (défaut 90).

.PARAMETER AppLog
  Chemin optionnel vers un journal appli (niveau Détaillé) pour compter les lignes [ble].

.EXAMPLE
  pwsh -File tools\test-verrou-sans-sommeil.ps1
#>
[CmdletBinding()]
param(
    [int] $WaitSeconds = 90,
    [string] $AppLog = ""
)

$ErrorActionPreference = "Stop"

Write-Host "ATTENTION : ce script verrouille la session dans 5 s. Ctrl+C pour annuler."
Start-Sleep -Seconds 5

Add-Type -Namespace Native -Name User32 -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError=true)]
public static extern bool LockWorkStation();
"@

$t0 = Get-Date
Write-Host ("t0 = {0:yyyy-MM-dd HH:mm:ss}" -f $t0)

if (-not [Native.User32]::LockWorkStation()) {
    throw "LockWorkStation a échoué (Win32=$( [Runtime.InteropServices.Marshal]::GetLastWin32Error() ))."
}

$deadline = $t0.AddSeconds($WaitSeconds)
$logonOk = $false
while ((Get-Date) -lt $deadline) {
    $logon = Get-Process -Name "LogonUI" -ErrorAction SilentlyContinue
    if ($logon) { $logonOk = $true }
    Start-Sleep -Seconds 5
}

$t1 = Get-Date
Write-Host ("t1 = {0:yyyy-MM-dd HH:mm:ss}  LogonUI vu = {1}" -f $t1, $logonOk)

# Kernel-Power : 506 entrée veille moderne, 507 sortie, 566 infos liées.
$events = Get-WinEvent -FilterHashtable @{
    LogName = "System"
    ProviderName = "Microsoft-Windows-Kernel-Power"
    Id = 506, 507, 566
    StartTime = $t0
    EndTime = $t1
} -ErrorAction SilentlyContinue

$e506 = @($events | Where-Object { $_.Id -eq 506 })
$e507 = @($events | Where-Object { $_.Id -eq 507 })
$e566 = @($events | Where-Object { $_.Id -eq 566 })

Write-Host ("Kernel-Power 506 = {0}  507 = {1}  566 = {2}" -f $e506.Count, $e507.Count, $e566.Count)
foreach ($e in $e506) {
    Write-Host ("  FAIL 506 @ {0:HH:mm:ss}  {1}" -f $e.TimeCreated, ($e.Message -replace "\s+", " ").Substring(0, [Math]::Min(160, $e.Message.Length)))
}

$bleCount = $null
if ($AppLog -and (Test-Path -LiteralPath $AppLog)) {
    $lines = Get-Content -LiteralPath $AppLog -ErrorAction SilentlyContinue
    $bleCount = @($lines | Where-Object {
        $_ -match "\[ble\]" -and $_ -match ($t0.ToString("HH:mm"))
    }).Count
    Write-Host ("Lignes [ble] approximatives dans AppLog pendant la fenêtre : {0}" -f $bleCount)
}

if (-not $logonOk) {
    Write-Host "RESULTAT : INCONCLUSIF (LogonUI jamais vu — session peut-être non verrouillée)."
    exit 2
}
if ($e506.Count -gt 0) {
    Write-Host "RESULTAT : ECHEC — des 506 (veille moderne) pendant le verrouillage."
    exit 1
}

Write-Host "RESULTAT : OK — aucun 506 pendant LockWorkStation >= ${WaitSeconds}s."
exit 0
