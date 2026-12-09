# Publication GitHub

## Préparation (locale faite, rien en ligne)

Le dépôt `proximite-pc-depot` est initialisé en local sans remote.

## Compte et dépôt proposés

1. Compte GitHub personnel d’Enzo
2. Nom proposé : **`proximite-pc`**
3. **Public** recommandé si les liens `releases/latest/download/...` doivent marcher sans auth (QR APK + MAJ Android/Windows)
4. Alternative privée : dépôt public dédié aux releases uniquement, ou lien Google Drive pour APK / `version.json`

## Secrets GitHub Actions (tag `v*`)

| Secret | Contenu |
|--------|---------|
| `ANDROID_KEYSTORE_BASE64` | Keystore `.jks` encodé base64 |
| `ANDROID_KEYSTORE_PASSWORD` | Mot de passe store |
| `ANDROID_KEY_ALIAS` | `proxkey` |
| `ANDROID_KEY_PASSWORD` | Mot de passe clé |

Ne jamais committer le keystore ni les `.pass`.

## Schéma `versionCode` (CI)

Tag `vMAJOR.MINOR.PATCH` → `versionCode = MAJOR×10000 + MINOR×100 + PATCH`.

Exemples : `v1.1.0` → `10100`, `v1.2.3` → `10203`. Le `version.json` de release est **compact** (une seule ligne JSON).

## Après création du dépôt

1. Remplir `GITHUB_OWNER` / `GITHUB_REPO` (Android `UpdateConfig` + Windows `UpdateConfig`)
2. `git remote add origin …` puis push **seulement avec accord explicite**
3. Tag `v1.1.0` → workflow `release.yml` produit APK + exe + `version.json`
