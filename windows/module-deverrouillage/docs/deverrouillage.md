# Procédure — Déverrouillage automatique

## Prérequis

- Windows 11, compte domaine ou local (ex. `FIC-EXP\…`)
- Paquet prêt : `paquet\` (DLL + Config + Setup + scripts)
- Droits admin **uniquement** pour l’installation (UAC normale, autre compte admin si besoin)
- ProximitePC **1.3.2+** avec Bridge intégré (option « Déverrouillage automatique (expérimental) », **désactivée par défaut**)

## Architecture (résumé)

1. **Config** : valide le mot de passe une fois (`LogonUser`), le scelle (RSA **machine** TPM/`ProximitePC-Deverrouillage-RSA` + DPAPI LocalMachine), génère une **clé de pipe** 32 o scellée (a) SYSTEM sous `%ProgramData%\ProximitePC\Deverrouillage\cle-pipe-system.bin`, (b) utilisateur sous `%APPDATA%\ble-proximite\cle-pipe.dpapi`. Enregistre Domaine/Utilisateur (pas de secret) dans le registre.
2. **Exe** (Bridge, ProximitePC 1.3.2+) : si option expérimentale cochée + session verrouillée + annonce PXK1 PROCHE fraîche → jeton HMAC sur le pipe.
3. **DLL** (LogonUI) : `ICredentialProviderSetUserArray` + `GetUserSid` rattachent la tuile au compte verrouillé (sinon Windows 11 la range sous « Autre utilisateur », absent de l’écran de déverrouillage). Thread de fond (~150 ms) lit le pipe ; latch prêt 6 s ; descellement TPM une fois par session de verrouillage ; transitions `CredentialsChanged` seulement non-prêt↔prêt ; `dwDefault=0` + `bAutoLogonWithDefault=TRUE` si prêt.
4. **Échec auth** (`ReportResult` NTSTATUS &lt; 0) → `BesoinResaisie=1`, `Actif=0`, plus aucune tentative auto.
5. **Rideau / écran noir** : aucun contournement dans LogonUI. Si l’appli réveille déjà l’affichage (`SendInput` / `ES_DISPLAY_REQUIRED`), l’autologon peut démarrer dès que LogonUI est actif ; sinon l’utilisateur touche le clavier/souris une fois. Pas de service ni tâche planifiée côté module.

## Installation (Enzo — manuel)

Paquet à utiliser : **`paquet\`** (pas les scripts racine pour le parcours nominal).

1. Double-cliquer `paquet\Installer-Deverrouillage.cmd`
2. UAC → Oui (compte **administrateur** ; le compte Enzo n’est pas admin)
3. Écran de consentement : lire les risques, cocher, saisir **vous-même** le mot de passe
4. Vérifier « État : actif »
5. Dans ProximitePC (Bureau, **1.3.2+**), cocher « Déverrouillage automatique (expérimental) »
6. Verrouiller (Win+L), éloigner puis rapprocher le téléphone

Désinstallation d’urgence (double-clic) : `paquet\Desinstaller-Deverrouillage-Urgence.cmd`

## Désinstallation

```powershell
.\paquet\scripts\Desinstaller-Deverrouillage.ps1 -Oui
```

## Désinstallation d'urgence par SSH via pc-fic-new

Depuis une session SSH **admin** (`grokbot`), sans UI :

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Users\e.koenig\Desktop\Outils\proximite-pc-deverrouillage\paquet\scripts\Desinstaller-Deverrouillage.ps1" -Oui
```

- Chemin vérifié : `paquet\scripts\Desinstaller-Deverrouillage.ps1` existe.
- Le script exige le switch `-Oui` (sinon exit 3, pas de prompt).
- Après coup : la clé CLSID `{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}` doit être **absente** de  
  `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers`.
- Si LogonUI plantait au point d’empêcher une session normale : démarrer en **mode sans échec**, puis lancer le même script `-Oui` (ou le `.cmd` d’urgence) avec un compte admin.

## Récupération

| Situation | Action |
|-----------|--------|
| Mode sans échec | Autre compte admin → script `-Oui` |
| WinRE | `reg load` → supprimer Credential Providers `{8F3E2A1B-…}` |
| Tuile mot de passe | **Toujours** disponible |

## Tests automatisés (hors LogonUI)

```powershell
.\tools\test-parcours.ps1
```

## Risques résiduels

- **Pas de SEH** (llvm-mingw) : seulement `try/catch` C++ — un crash dur (AV hors exception C++) peut faire planter **LogonUI**.
- Relais BLE en **direct** (pas de couche réseau intermédiaire dédiée au déverrouillage).
- Un **admin local** peut contourner / désinstaller / lire les artefacts machine.
- Le **premier déverrouillage réel** (Win+L + téléphone) n’a pas encore été validé en conditions réelles.
- Fonctionne aussi en **mode simulation** de l’exe (jeton émis sans proximité physique réelle selon la config Bridge).

## SEH

llvm-mingw : pas de `__try/__except` fiable avec C++ — toutes les méthodes COM sont en `try/catch`. Documenté dans le code (`shortcut:`). Voir aussi « Risques résiduels ».
