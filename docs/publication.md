# Publication GitHub

## Préparation

Le dépôt `proximite-pc-depot` est la copie locale de travail. Push / remote / tag / release GitHub uniquement avec accord explicite d’Enzo.

## Compte et dépôt

1. Compte GitHub : **`ekoenig10`** (`GITHUB_OWNER` — déjà renseigné dans `UpdateConfig`, surchargeable dans l’exe / l’APK)
2. Dépôt : **`proximite-pc`** (`GITHUB_REPO` — déjà renseigné)
3. **Public** recommandé si les liens `releases/latest/download/...` doivent marcher sans auth (QR APK + MAJ)
4. Les constantes sont déjà renseignées ; une surcharge utilisateur (compte / dépôt / URL) reste possible. Aucune autre source de téléchargement.

### URLs de téléchargement (seule source)

```
https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.exe
https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.apk
https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.exe.sha256
https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.apk.sha256
https://github.com/ekoenig10/proximite-pc/releases/latest/download/version.json
```

Le modèle `version.json` à la racine du dépôt utilise le même schéma ; le hash `exeSha256` / `sha256` APK est renseigné lors de la publication manuelle.

## Flux de publication réel (local uniquement)

**Les releases ne passent pas par GitHub Actions.** Le keystore Android et la clé minisign restent hors dépôt et hors secrets GitHub.

1. Build / tests locaux (`dotnet test -c Release` depuis `windows\`, APK via `android/` si besoin).
2. `dotnet publish` de l’exe (self-contained win-x64) vers un dossier de préparation.
3. Signature **minisign** locale de l’exe / APK / `version.json` (outil `windows/tools/SignRelease`).
4. APK release signée avec le keystore local (hors CI).
5. Création ou mise à jour manuelle de la [GitHub Release](https://github.com/ekoenig10/proximite-pc/releases) (assets + notes), sans laisser un workflow Actions écraser une release déjà publiée.

Le workflow `.github/workflows/release.yml` est en `workflow_dispatch` uniquement : un job de garde **échoue toujours** avec un message clair, pour éviter toute publication / écrasement automatique. Ne créez **aucun** secret `ANDROID_KEYSTORE_*` ni `MINISIGN_SECRET_JSON` sur GitHub.

## CI (intégration continue)

`.github/workflows/ci.yml` : gitleaks, build provider C++ (MSVC), build+tests .NET avec DLL embarquée (windows-latest), build+tests Android debug (ubuntu-latest). Pas de signature, pas d’upload de release.

## Schéma `versionCode` (référence)

Tag / version `MAJOR.MINOR.PATCH` → `versionCode = MAJOR×10000 + MINOR×100 + PATCH`.

Exemples : `1.1.0` → `10100`, `1.6.1` → `10601`. L’APK peut rester figée (ex. 1.6.1) tandis que l’exe avance (notes dans `version.json`).

Artifacts de release attendus : `ProximitePC.exe` (+ `.sha256` / `.minisig`), `ProximitePC.apk` (+ `.sha256` / `.minisig`), `version.json` (+ `.minisig`). Noms alignés sur `UpdateChecker.Parse`.

**Module Déverrouillage (1.7.0+)** : plus de zip séparé — la DLL est embarquée dans l’exe ; installation via Réglages (UAC). L’asset historique `ProximitePC-Deverrouillage.zip` (1.5.0) peut être retiré des prochaines releases (garder éventuellement sur les anciennes notes).

## Règles de mise à jour (clients)

- HTTPS uniquement
- Hôtes autorisés : `github.com`, `api.github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`
- Redirections limitées (≤ 5), chaque saut contrôlé (même règles)
- Vérification **minisign** obligatoire (exe, APK, `version.json`) + SHA-256 complémentaire
- Pas de rétrogradation (version / `versionCode` strictement supérieur)
- **Exe 1.4.0+** : auto-maj optionnelle (`AutoUpdate`, défaut on) — swap `.old` + accusé `--apres-maj` (30 s) sinon rollback ; depuis **1.6.2** application auto aussi en mode réel (persisté) ; dossier exe non inscriptible → désactivé
- APK : vérification du **même certificat** avant `PackageInstaller` ; notification ~12 h avec lien (install manuelle)
- Taille max APK ~80 Mo ; exe ~120 Mo

## Simulation locale du calcul versionCode

```bash
# PowerShell
$ver='1.2.4'; $a=$ver.Split('.'); [int]$a[0]*10000+[int]$a[1]*100+[int]$a[2]
# → 10204
```

Valider la syntaxe YAML : `python -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml')); yaml.safe_load(open('.github/workflows/release.yml'))"`.
