# Module de déverrouillage (intégré à ProximitePC)

Sources du Credential Provider Windows, compilées en DLL puis **embarquées** dans `ProximitePC.exe` (1.7.0+).

## Contenu

- `src/provider/` — DLL COM Credential Provider (C++)
- `src/harness/` — tests hors LogonUI
- `tools/build-cpp.ps1` — MSVC (CI) ou llvm-mingw (local)
- `docs/` — protocole, autologon LogonUI

Les projets C# Protocol / Seal / Bridge vivent dans `windows/ProximitePC.Deverrouillage/` (une seule implémentation).

## Build

```powershell
.\tools\build-cpp.ps1 -Version 1.7.0
```

Puis `dotnet build` / `publish` de `ProximitePC` embarque `out\ProximiteDeverrouillageProvider.dll`.

## Installation

Depuis l’appli : Réglages → Déverrouillage Windows → Installer / Mettre à jour (UAC).  
CLI élevé : `ProximitePC.exe --installer-module` / `--desinstaller-module`.
