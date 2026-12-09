# Proximité PC

Détection de proximité BLE entre un téléphone Android (Samsung Galaxy S24 FE) et un PC Windows : verrouillage de session quand vous vous éloignez, rallumage d’écran / maintien éveillé au retour. Le **déverrouillage** reste Windows Hello (visage) — jamais par script.

Licence MIT — © 2026 Enzo Koenig.

## Contenu

| Dossier | Rôle |
|---------|------|
| `android/` | Appli Kotlin `fr.koenig.proxkey` (émission BLE chiffrée PXK1) |
| `windows/` | Appli .NET 8 WPF portable `ProximitePC` (scan BLE + graphe + actions) |
| `docs/` | Protocole PXK1, sécurité, calibrage, publication |

## Fonctionnement rapide

1. Sur le PC : lancer `ProximitePC.exe` (simulation par défaut) → **Appairer** → QR `PXK1:…`
2. Sur le téléphone : installer l’APK → scanner le QR (Google Code Scanner) ou saisie manuelle
3. Le téléphone émet une annonce BLE chiffrée (HMAC) toutes les ~250 ms
4. Le PC filtre le RSSI (Hampel + quantiles) et décide PROCHE / HÉSITANT / LOIN
5. Activer le **mode réel** seulement après calibrage (confirmation demandée)

## Réseau

- **Android** : permission `INTERNET` **uniquement** pour vérifier / télécharger une mise à jour (`version.json` + APK). Aucune télémétrie, aucun autre appel réseau.
- **Windows** : vérification optionnelle de mise à jour GitHub Releases (si `GITHUB_OWNER` / `GITHUB_REPO` renseignés). Pas de serveur HTTP local (éviterait une règle pare-feu / URL ACL admin sur profil domaine).

## Build

### Android (signé)

Toolchain utilisateur (JDK 17, Gradle 8.7, AGP 8.5.2). Keystore hors dépôt. Voir `android/README.md` et `android/build.sh`.

### Windows

```powershell
# SDK .NET 8 (niveau utilisateur)
# puis :
cd windows
.\publier.ps1
```

Sortie : single-file self-contained `win-x64`, aucun runtime à installer.

## Mise à jour

Fichier `version.json` :

```json
{"versionCode":2,"versionName":"1.1","apkUrl":"…","sha256":"…","notes":"…"}
```

Les constantes `GITHUB_OWNER` / `GITHUB_REPO` sont vides par défaut (« source non configurée ») ; l’URL est aussi réglable dans l’UI. En attendant un dépôt public : lien Drive pour le QR APK.

## Ce que ce projet ne fait pas

- Pas de service Windows, pas de tâche planifiée, rien dans LogonUI
- Pas de credential provider, pas de déverrouillage automatique
- Pas de stockage de mot de passe
