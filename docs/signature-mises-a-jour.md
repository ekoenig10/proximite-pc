# Signature des mises à jour (minisign / Ed25519)

Proximité PC refuse toute mise à jour sans signature **minisign** valide (algo `Ed`, Ed25519).
Le SHA-256 reste un contrôle complémentaire.

## Format

- Fichiers signés à chaque release : `ProximitePC.exe`, `ProximitePC.apk`, `version.json`
- Voisins publiés : `*.sha256` et `*.minisig`
- Commentaire de confiance (trusted comment) : `{nom-fichier} {version}`  
  Exemples : `ProximitePC.exe 1.3.0`, `ProximitePC.apk 1.3.0`, `version.json 1.3.0`
- Compatibilité : format [minisign](https://jedisct1.github.io/minisign/) algo `Ed` ; implémentation via **NSec** (.NET) et **BouncyCastle** (Android). Un fichier signé avec l’outil officiel `minisign -S` (mode non haché `Ed`) est vérifiable si la clé et le commentaire correspondent.

## Clés

| Élément | Emplacement |
|---------|-------------|
| Clé **publique** | Embarquée dans l’exe (`UpdateTrust.MinisignPublicKeyBase64`) et l’APK (`MinisignKeys.PUBLIC_KEY_BASE64`) |
| Clé **privée** | **Hors dépôt** — jamais dans un commit, un chat, un journal ou une issue |

### Génération (une fois)

Sur la machine de confiance (recommandé : emby-prod, utilisateur `enzo`) :

```powershell
dotnet run --project windows/tools/GenMinisignKeys -- `
  $HOME/.proximite-pc/minisign `
  windows/ProximitePC/Engine/Minisign.cs `
  android/app/src/main/java/fr/koenig/proxkey/MinisignKeys.kt
```

Le dossier privé doit avoir des permissions restrictives (utilisateur seul).
Copier ensuite `minisign.key` vers emby-prod si la génération a eu lieu ailleurs, puis **effacer** toute copie locale inutile.

### Secret GitHub Actions

Créer le secret de dépôt `MINISIGN_SECRET_JSON` avec le **contenu texte** de `minisign.key`
(une ligne `base64(seed).base64(keyId)`). Ne jamais coller cette valeur dans une issue ou un log.

Le workflow `release.yml` signe les artefacts après build, avant publication.

## Vérification locale

```powershell
dotnet run --project windows/tools/SignRelease -- ProximitePC.exe ProximitePC.exe 1.3.0 $HOME/.proximite-pc/minisign/minisign.key
```
