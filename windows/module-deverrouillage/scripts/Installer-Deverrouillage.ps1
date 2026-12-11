#Requires -Version 5.1
<#
.SYNOPSIS
  Installe la partie machine (DLL + COM + clé RSA + ACL), puis lance le consentement
  dans la session de l'utilisateur interactif (non élevé).
.NOTES
  -WhatIf par défaut. -ConfirmerExplicitement pour écrire (UAC normale via RunAs).
  L'utilisateur Enzo n'est pas admin : l'élévation tourne sous un AUTRE compte.
  Jamais lancer l'app de consentement depuis le processus élevé.
  Mise à jour : conserve Actif/BesoinResaisie/Domaine/Utilisateur ; ne recrée pas la clé TPM
  (Setup sans --force) ; si la DLL est verrouillée par LogonUI, copie versionnée + InprocServer32.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [switch]$ConfirmerExplicitement,
    [string]$DllSource = '',
    [string]$SetupExe = '',
    [string]$ConfigExe = '',
    [string]$InstallDir = 'C:\Program Files\ProximitePC\Deverrouillage',
    [string]$Clsid = '{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}',
    [string]$UtilisateurCible = '',
    [switch]$PartieMachineSeule
)

$ErrorActionPreference = 'Stop'
$WhatIfPreference = -not $ConfirmerExplicitement
$ScriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$PaquetRoot = Split-Path -Parent $ScriptDir

function Resolve-PaquetPath([string]$relativeUnderPaquet) {
    $p = Join-Path $PaquetRoot $relativeUnderPaquet
    if (Test-Path $p) { return $p }
    return $null
}

if (-not $DllSource) {
    $DllSource = Resolve-PaquetPath 'bin\ProximiteDeverrouillageProvider.dll'
    if (-not $DllSource) { $DllSource = Join-Path $PaquetRoot 'out\ProximiteDeverrouillageProvider.dll' }
}
if (-not $SetupExe) {
    $SetupExe = Resolve-PaquetPath 'bin\ProximiteDeverrouillage.Setup.exe'
    if (-not $SetupExe) {
        $SetupExe = Join-Path $PaquetRoot 'src\ProximiteDeverrouillage.Setup\bin\Release\net8.0-windows\ProximiteDeverrouillage.Setup.exe'
    }
}
if (-not $ConfigExe) {
    $ConfigExe = Resolve-PaquetPath 'bin\Proximite-Deverrouillage-Config.exe'
    if (-not $ConfigExe) {
        $ConfigExe = Join-Path $PaquetRoot 'src\ProximiteDeverrouillage.Config\bin\Release\net8.0-windows\win-x64\publish\Proximite-Deverrouillage-Config.exe'
    }
    if (-not (Test-Path $ConfigExe)) {
        $ConfigExe = Join-Path $PaquetRoot 'src\ProximiteDeverrouillage.Config\bin\Release\net8.0-windows\Proximite-Deverrouillage-Config.exe'
    }
}

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = New-Object Security.Principal.WindowsPrincipal($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-CurrentUserSid {
    return [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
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

function New-DesktopShortcut([string]$targetSid, [string]$exePath) {
    $profile = Get-ProfilePathFromSid $targetSid
    if (-not $profile -or -not (Test-Path $exePath)) { return }
    $desktop = Join-Path $profile 'Desktop'
    if (-not (Test-Path $desktop)) { return }
    $lnk = Join-Path $desktop 'Proximite PC - Consentement deverrouillage.lnk'
    $w = New-Object -ComObject WScript.Shell
    $s = $w.CreateShortcut($lnk)
    $s.TargetPath = $exePath
    $s.WorkingDirectory = Split-Path $exePath -Parent
    $s.Description = 'Consentement deverrouillage (session utilisateur, non eleve)'
    $s.Save()
    Write-Host "Raccourci Bureau: $lnk"
}

function Save-OurRegValues([string]$ourKey) {
    $saved = @{
        HadKey = $false
        Actif = $null
        BesoinResaisie = $null
        Domaine = $null
        Utilisateur = $null
    }
    if (-not (Test-Path $ourKey)) { return $saved }
    $saved.HadKey = $true
    $p = Get-ItemProperty -Path $ourKey -ErrorAction SilentlyContinue
    if ($null -ne $p.Actif) { $saved.Actif = [int]$p.Actif }
    if ($null -ne $p.BesoinResaisie) { $saved.BesoinResaisie = [int]$p.BesoinResaisie }
    if ($null -ne $p.Domaine) { $saved.Domaine = [string]$p.Domaine }
    if ($null -ne $p.Utilisateur) { $saved.Utilisateur = [string]$p.Utilisateur }
    return $saved
}

function Restore-OurRegValues([string]$ourKey, $saved) {
    New-Item -Path $ourKey -Force | Out-Null
    if ($saved.HadKey) {
        if ($null -ne $saved.Actif) {
            New-ItemProperty -Path $ourKey -Name 'Actif' -PropertyType DWord -Value $saved.Actif -Force | Out-Null
        }
        if ($null -ne $saved.BesoinResaisie) {
            New-ItemProperty -Path $ourKey -Name 'BesoinResaisie' -PropertyType DWord -Value $saved.BesoinResaisie -Force | Out-Null
        }
        if ($null -ne $saved.Domaine) {
            New-ItemProperty -Path $ourKey -Name 'Domaine' -PropertyType String -Value $saved.Domaine -Force | Out-Null
        }
        if ($null -ne $saved.Utilisateur) {
            New-ItemProperty -Path $ourKey -Name 'Utilisateur' -PropertyType String -Value $saved.Utilisateur -Force | Out-Null
        }
    } else {
        New-ItemProperty -Path $ourKey -Name 'Actif' -PropertyType DWord -Value 0 -Force | Out-Null
        New-ItemProperty -Path $ourKey -Name 'BesoinResaisie' -PropertyType DWord -Value 1 -Force | Out-Null
    }
}

function Install-ProviderDll([string]$source, [string]$installDir, [string]$clsidKey) {
    $canonical = Join-Path $installDir 'ProximiteDeverrouillageProvider.dll'
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $dest = $canonical
    $copied = $false

    if (Test-Path $canonical) {
        $bak = Join-Path $installDir ("ProximiteDeverrouillageProvider.bak-$stamp.dll")
        try {
            Move-Item -Force -Path $canonical -Destination $bak -ErrorAction Stop
        } catch {
            Write-Warning "DLL en cours d'usage (LogonUI) — copie versionnee."
            $dest = Join-Path $installDir ("ProximiteDeverrouillageProvider-$stamp.dll")
            # Tentative de rename au prochain redemarrage
            try {
                $pending = Join-Path $installDir ("ProximiteDeverrouillageProvider.old-$stamp.dll")
                [void][System.IO.File]::Move($canonical, $pending)
            } catch {
                # MoveFileEx DELETE_ON_REBOOT best-effort via cmd
                $oldLocked = $canonical
                cmd /c "move /Y `"$oldLocked`" `"$installDir\ProximiteDeverrouillageProvider.pending-delete.dll`" >nul 2>&1" | Out-Null
            }
        }
    }

    try {
        Copy-Item -Force $source $dest -ErrorAction Stop
        $copied = $true
    } catch {
        $dest = Join-Path $installDir ("ProximiteDeverrouillageProvider-$stamp.dll")
        Copy-Item -Force $source $dest -ErrorAction Stop
        $copied = $true
        Write-Host "DLL installee sous nom versionne: $dest"
    }

    if (-not $copied) { throw "Impossible de copier la DLL." }

    $shaSrc = "$source.sha256"
    if (Test-Path $shaSrc) {
        Copy-Item -Force $shaSrc "$dest.sha256" -ErrorAction SilentlyContinue
        if ($dest -ne $canonical) {
            Copy-Item -Force $shaSrc "$canonical.sha256" -ErrorAction SilentlyContinue
        }
    }

    $inproc = Join-Path $clsidKey 'InprocServer32'
    New-Item -Path $inproc -Force | Out-Null
    Set-ItemProperty -Path $inproc -Name '(default)' -Value $dest
    Set-ItemProperty -Path $inproc -Name 'ThreadingModel' -Value 'Apartment'
    return $dest
}

function Install-MachinePart {
    param([string]$TargetSid)

    if (-not (Test-Path $DllSource)) { throw "DLL introuvable: $DllSource" }
    $expectedHashFile = "$DllSource.sha256"
    $actual = (Get-FileHash -Algorithm SHA256 $DllSource).Hash.ToLower()
    if (Test-Path $expectedHashFile) {
        $expected = (Get-Content $expectedHashFile -Raw).Trim().ToLower()
        if ($actual -ne $expected) { throw "Hash DLL mismatch. Refus." }
    } else {
        Write-Warning "Pas de fichier .sha256 — hash actuel: $actual"
    }

    if (-not $TargetSid) {
        $TargetSid = Get-ExplorerOwnerSid
        if (-not $TargetSid) { throw "Impossible de determiner l'utilisateur interactif (explorer.exe). Passer -UtilisateurCible SID." }
    }
    Write-Host "Utilisateur cible SID=$TargetSid (pas le compte admin UAC)"

    $backupRoot = Join-Path $env:ProgramData "ProximitePC\Deverrouillage\backup-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
    $cpKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$Clsid"
    $clsidKey = "HKLM:\SOFTWARE\Classes\CLSID\$Clsid"
    $ourKey = "HKLM:\SOFTWARE\ProximitePC\Deverrouillage"

    try {
        Checkpoint-Computer -Description "ProximitePC-Deverrouillage-preinstall" -RestorePointType MODIFY_SETTINGS -ErrorAction SilentlyContinue
    } catch { Write-Warning "Point de restauration indisponible." }

    New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null
    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $env:ProgramData 'ProximitePC\Deverrouillage\donnees') | Out-Null

    if (Test-Path $cpKey) { reg export "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$Clsid" (Join-Path $backupRoot 'cp.reg') /y | Out-Null }
    if (Test-Path $clsidKey) { reg export "HKLM\SOFTWARE\Classes\CLSID\$Clsid" (Join-Path $backupRoot 'clsid.reg') /y | Out-Null }
    if (Test-Path $ourKey) { reg export "HKLM\SOFTWARE\ProximitePC\Deverrouillage" (Join-Path $backupRoot 'our.reg') /y | Out-Null }

    $saved = Save-OurRegValues $ourKey

    # Ne pas ecraser sealed-password / cle-pipe / cle publique
    $dataDir = Join-Path $env:ProgramData 'ProximitePC\Deverrouillage\donnees'
    Get-ChildItem $dataDir -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item -Force $_.FullName (Join-Path $backupRoot $_.Name) -ErrorAction SilentlyContinue
    }

    $destDll = Install-ProviderDll -source $DllSource -installDir $InstallDir -clsidKey $clsidKey

    # ACL InstallDir via SID (S-1-5-18, S-1-5-32-544, S-1-5-32-545)
    $acl = Get-Acl $InstallDir
    $acl.SetAccessRuleProtection($true, $false)
    $acl.Access | ForEach-Object { [void]$acl.RemoveAccessRule($_) }
    foreach ($pair in @(
        @('S-1-5-18', 'FullControl'),
        @('S-1-5-32-544', 'FullControl'),
        @('S-1-5-32-545', 'ReadAndExecute')
    )) {
        $sid = New-Object System.Security.Principal.SecurityIdentifier($pair[0])
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, $pair[1], 'ContainerInherit,ObjectInherit', 'None', 'Allow')
        $acl.AddAccessRule($rule)
    }
    Set-Acl $InstallDir $acl

    New-Item -Path $clsidKey -Force | Out-Null
    Set-ItemProperty -Path $clsidKey -Name '(default)' -Value 'Proximite PC Deverrouillage Provider'
    # Inproc deja pose par Install-ProviderDll ; reposer si besoin
    $inproc = Join-Path $clsidKey 'InprocServer32'
    New-Item -Path $inproc -Force | Out-Null
    Set-ItemProperty -Path $inproc -Name '(default)' -Value $destDll
    Set-ItemProperty -Path $inproc -Name 'ThreadingModel' -Value 'Apartment'

    New-Item -Path $cpKey -Force | Out-Null
    Set-ItemProperty -Path $cpKey -Name '(default)' -Value 'Proximite PC Deverrouillage'

    Restore-OurRegValues $ourKey $saved

    if (-not (Test-Path $SetupExe)) { throw "Setup.exe introuvable: $SetupExe" }
    $destSetup = Join-Path $InstallDir 'ProximiteDeverrouillage.Setup.exe'
    Copy-Item -Force $SetupExe $destSetup
    Write-Host "Cle RSA machine : ouverture/creation sans --force (conserve TPM existant)..."
    & $destSetup '--installer-machine' '--utilisateur-sid' $TargetSid
    if ($LASTEXITCODE -ne 0) { throw "Setup.exe a echoue (code $LASTEXITCODE)" }

    # Re-restaurer apres Setup (ne doit pas toucher Actif, mais prudence)
    Restore-OurRegValues $ourKey $saved

    if (Test-Path $ConfigExe) {
        $destConfig = Join-Path $InstallDir 'Proximite-Deverrouillage-Config.exe'
        Copy-Item -Force $ConfigExe $destConfig
        $cfgDir = Split-Path $ConfigExe -Parent
        Get-ChildItem $cfgDir -Filter '*.dll' -ErrorAction SilentlyContinue | ForEach-Object {
            Copy-Item -Force $_.FullName (Join-Path $InstallDir $_.Name) -ErrorAction SilentlyContinue
        }
        New-DesktopShortcut -targetSid $TargetSid -exePath $destConfig
    } else {
        Write-Warning "Config.exe introuvable — raccourci non cree."
    }

    $logDir = Join-Path $env:ProgramData 'ProximitePC\Deverrouillage'
    Add-Content -Path (Join-Path $logDir 'events.log') -Value "$(Get-Date -Format o) INFO install-machine OK dll=$actual sid=$TargetSid dest=$destDll"
    Write-Host "Partie machine terminee. DLL=$destDll"
}

function Start-ConsentAppUnelevated {
    $candidates = @(
        $ConfigExe,
        (Join-Path $InstallDir 'Proximite-Deverrouillage-Config.exe'),
        (Resolve-PaquetPath 'bin\Proximite-Deverrouillage-Config.exe')
    ) | Where-Object { $_ -and (Test-Path $_) }
    $exe = $candidates | Select-Object -First 1
    if (-not $exe) {
        Write-Warning "App consentement introuvable. Utilisez le raccourci Bureau apres build/paquet."
        return
    }
    Write-Host "Lancement consentement (non eleve): $exe"
    Start-Process -FilePath $exe
}

Write-Host "=== Installer Deverrouillage Proximite PC ==="
Write-Host "WhatIf=$WhatIfPreference  ConfirmerExplicitement=$ConfirmerExplicitement  PartieMachineSeule=$PartieMachineSeule"

if ($WhatIfPreference) {
    Write-Host "[WhatIf] Copierait DLL (versionnee si verrouillee), enregistrerait CLSID $Clsid, ouvrirait cle RSA sans --force, conserverait Actif/BesoinResaisie/Domaine/Utilisateur."
    Write-Host "[WhatIf] Puis lancerait le consentement dans la session utilisateur (pas sous le compte admin UAC)."
    Write-Host "[WhatIf] Relancer avec -ConfirmerExplicitement (UAC)."
    exit 0
}

# --- Flux non élevé : élève la partie machine, puis consentement ---
if (-not (Test-IsAdmin)) {
    if ($PartieMachineSeule) {
        Write-Error "PartieMachineSeule requiert une elevation."
        exit 2
    }
    $sid = if ($UtilisateurCible) { $UtilisateurCible } else { Get-CurrentUserSid }
    Write-Host "Elevation UAC pour la partie machine (SID cible=$sid)..."
    $argList = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath,
        '-ConfirmerExplicitement', '-PartieMachineSeule',
        '-UtilisateurCible', $sid
    )
    if ($DllSource) { $argList += @('-DllSource', $DllSource) }
    if ($SetupExe) { $argList += @('-SetupExe', $SetupExe) }
    if ($ConfigExe) { $argList += @('-ConfigExe', $ConfigExe) }
    $p = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList -Wait -PassThru
    $code = $p.ExitCode
    if ($code -ne 0) {
        Write-Error "Partie machine echouee (code $code)."
        exit $code
    }
    Start-ConsentAppUnelevated
    Write-Host "OK. Saisir le mot de passe dans l'ecran de consentement (votre session)."
    exit 0
}

# --- Flux élevé : machine seulement ---
if (-not $UtilisateurCible) {
    $UtilisateurCible = Get-ExplorerOwnerSid
}
Install-MachinePart -TargetSid $UtilisateurCible
exit 0
