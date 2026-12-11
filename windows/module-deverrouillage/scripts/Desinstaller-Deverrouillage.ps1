#Requires -Version 5.1
<#
.SYNOPSIS
  Retire le fournisseur, la clé CNG/TPM, les ACL/données et le raccourci.
  Utilisable en SSH (pc-fic-new). Idempotent. Sans UI. -Oui requis.
#>
[CmdletBinding()]
param(
    [switch]$Oui,
    [string]$Clsid = '{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}',
    [string]$InstallDir = 'C:\Program Files\ProximitePC\Deverrouillage',
    [string]$UtilisateurCible = ''
)

$ErrorActionPreference = 'Continue'
$ScriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$PaquetRoot = Split-Path -Parent $ScriptDir

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = New-Object Security.Principal.WindowsPrincipal($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-ExplorerOwnerSid {
    try {
        $procs = Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction Stop
        foreach ($proc in $procs) {
            $r = Invoke-CimMethod -InputObject $proc -MethodName GetOwnerSid -ErrorAction SilentlyContinue
            if ($r -and $r.Sid) { return [string]$r.Sid }
        }
    } catch { }
    return $null
}

function Get-ProfilePathFromSid([string]$sid) {
    try {
        $p = Get-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid" -ErrorAction Stop
        return [string]$p.ProfileImagePath
    } catch { return $null }
}

if (-not (Test-IsAdmin)) {
    Write-Error "Administrateur requis. Echec clair — pas d'elevation interactive (SSH)."
    exit 2
}
if (-not $Oui) {
    Write-Error "Passer -Oui pour confirmer la desinstallation (pas de prompt)."
    exit 3
}

$cpKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$Clsid"
$clsidKey = "HKLM:\SOFTWARE\Classes\CLSID\$Clsid"
$ourKey = "HKLM:\SOFTWARE\ProximitePC\Deverrouillage"

# 1) Retirer l'enregistrement
if (Test-Path $cpKey) { Remove-Item -Recurse -Force $cpKey; Write-Host "CP retire" } else { Write-Host "CP deja absent" }
if (Test-Path $clsidKey) { Remove-Item -Recurse -Force $clsidKey; Write-Host "CLSID retire" } else { Write-Host "CLSID deja absent" }
if (Test-Path $ourKey) {
    try {
        New-ItemProperty -Path $ourKey -Name 'Actif' -PropertyType DWord -Value 0 -Force | Out-Null
    } catch { }
    try { Remove-Item -Recurse -Force $ourKey; Write-Host "Cle registre ProximitePC retiree" } catch {
        Write-Host "Cle registre laisse a Actif=0 (suppression impossible)"
    }
}

# 2) Détruire blobs (ancien + donnees\)
$dataRoots = @(
    (Join-Path $env:ProgramData 'ProximitePC\Deverrouillage'),
    (Join-Path $env:ProgramData 'ProximitePC\Deverrouillage\donnees')
)
foreach ($dataDir in $dataRoots) {
    foreach ($name in @('sealed-password.bin', 'cle-pipe-system.bin', 'cle-rsa-publique.spki', 'state.json')) {
        $p = Join-Path $dataDir $name
        if (Test-Path $p) { Remove-Item -Force $p -ErrorAction SilentlyContinue; Write-Host "Detruit $p" }
    }
}

# Clé pipe user : profil interactif si connu, sinon profil courant (SSH admin ≠ Enzo)
$sids = @()
if ($UtilisateurCible) { $sids += $UtilisateurCible }
$ex = Get-ExplorerOwnerSid
if ($ex) { $sids += $ex }
$sids += [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$sids = $sids | Select-Object -Unique
foreach ($sid in $sids) {
    $profile = Get-ProfilePathFromSid $sid
    if (-not $profile) { continue }
    $userPipe = Join-Path $profile 'AppData\Roaming\ble-proximite\cle-pipe.dpapi'
    if (Test-Path $userPipe) {
        Remove-Item -Force $userPipe -ErrorAction SilentlyContinue
        Write-Host "Cle pipe user detruite ($sid)"
    }
    $lnk = Join-Path $profile 'Desktop\Proximite PC - Consentement deverrouillage.lnk'
    if (Test-Path $lnk) {
        Remove-Item -Force $lnk -ErrorAction SilentlyContinue
        Write-Host "Raccourci retire"
    }
}

# 3) Supprimer clé CNG/TPM via Setup
$setupCandidates = @(
    (Join-Path $InstallDir 'ProximiteDeverrouillage.Setup.exe'),
    (Join-Path $PaquetRoot 'bin\ProximiteDeverrouillage.Setup.exe'),
    (Join-Path $PaquetRoot 'src\ProximiteDeverrouillage.Setup\bin\Release\net8.0-windows\ProximiteDeverrouillage.Setup.exe')
)
$setup = $setupCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($setup) {
    & $setup '--supprimer-cle'
    Write-Host "Setup --supprimer-cle execute (code $LASTEXITCODE)"
} else {
    Write-Host "Setup.exe introuvable — cle CNG a supprimer manuellement si presente (ProximitePC-Deverrouillage-RSA)."
}

# 4) DLL / InstallDir
foreach ($name in @('ProximiteDeverrouillageProvider.dll', 'ProximiteDeverrouillageProvider.dll.sha256', 'ProximiteDeverrouillage.Setup.exe', 'Proximite-Deverrouillage-Config.exe')) {
    $p = Join-Path $InstallDir $name
    if (Test-Path $p) {
        try {
            Remove-Item -Force $p -ErrorAction Stop
            Write-Host "Supprime $name"
        } catch {
            Write-Host "$name verrouille — enregistrement deja retire ; supprimer apres redemarrage: $p"
        }
    }
}
if (Test-Path $InstallDir) {
    try {
        Remove-Item -Recurse -Force $InstallDir -ErrorAction Stop
        Write-Host "InstallDir supprime"
    } catch {
        Write-Host "InstallDir partiellement conserve (fichiers verrouilles)"
    }
}

$log = Join-Path $env:ProgramData 'ProximitePC\Deverrouillage\events.log'
Add-Content -Path $log -Value "$(Get-Date -Format o) INFO uninstall -Oui" -ErrorAction SilentlyContinue
Write-Host "Desinstallation terminee (idempotente)."
exit 0
