# Publication GitHub

## Préparation (locale faite, rien en ligne)

Le dépôt `proximite-pc-depot` est initialisé en local **sans remote**. Aucun push tant qu’Enzo ne l’autorise pas.

## Compte et dépôt proposés

1. Compte GitHub personnel d’Enzo (`GITHUB_OWNER` — constante unique dans `UpdateConfig`, surchargeable dans l’exe / l’APK)
2. Nom proposé : **`proximite-pc`** (`GITHUB_REPO`)
3. **Public** recommandé si les liens `releases/latest/download/...` doivent marcher sans auth (QR APK + MAJ)
4. Tant que le compte est vide : **Compte GitHub non configuré** (QR APK et bouton MAJ affichent ce message + champ pour renseigner le compte). Aucune autre source de téléchargement.

### URLs de téléchargement (seule source)

```
https://github.com/<compte>/proximite-pc/releases/latest/download/ProximitePC.exe
https://github.com/<compte>/proximite-pc/releases/latest/download/ProximitePC.apk
https://github.com/<compte>/proximite-pc/releases/latest/download/ProximitePC.exe.sha256
https://github.com/<compte>/proximite-pc/releases/latest/download/ProximitePC.apk.sha256
https://github.com/<compte>/proximite-pc/releases/latest/download/version.json
```

Le modèle `version.json` à la racine du dépôt utilise le même schéma ; la CI remplace `OWNER` / `sha256` à la publication d’un tag.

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

Exemples : `v1.1.0` → `10100`, `v1.2.1` → `10201`. Le workflow injecte versionName/versionCode dans Gradle et Version dans le csproj avant build.

Artifacts de release : APK, exe, `.sha256` des deux, `version.json` **compact** (une ligne).

## Règles de mise à jour (clients)

- HTTPS uniquement
- Hôtes autorisés : `github.com`, `api.github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`
- Redirections limitées (≤ 5), chaque saut contrôlé (même règles)
- Vérification SHA-256 de l’APK (obligatoire) ; exe : hash publié, pas d’install auto
- Pas de rétrogradation (`versionCode` strictement supérieur)
- APK : vérification explicite du **même certificat** de signature avant `PackageInstaller`
- Rien d’installé sans action utilisateur
- Taille max APK ~80 Mo

## Après création du dépôt

1. Remplir `GITHUB_OWNER` (Android + Windows `UpdateConfig`) — ou la surcharge utilisateur
2. Créer les 4 secrets Actions
3. `git remote add origin …` puis push **seulement avec accord explicite**
4. Tag `v1.2.4` (ou suivant) → workflow `release.yml`

## Simulation locale du calcul versionCode

```bash
# PowerShell
$ver='1.2.4'; $a=$ver.Split('.'); [int]$a[0]*10000+[int]$a[1]*100+[int]$a[2]
# → 10204
```

Valider la syntaxe YAML : ouvrir `.github/workflows/release.yml` dans un linter, ou `actionlint` si disponible.
