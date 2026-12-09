# Proximité PC (appli Android maison)

Émet en continu, depuis le Galaxy S24 FE, une annonce BLE chiffrée que FICE26V vérifie
(`proximite_core.py`, classe `VerifPXK`).

## Version 1.2.0 (versionCode 10200)
- **Émission plus dense** : défaut **INTERVAL_LOW (~100 ms)** + **TX_HIGH** (migration auto depuis le défaut 1.1 à 250 ms ;
  un choix explicite « 1 s » est conservé). Mode legacy scannable : le même payload PXK1 est aussi placé en
  *scan response* pour le scan Active Windows, sans changer le protocole.
- **Renouvellement 30 s sans trou** : `setAdvertisingData` / `setScanResponseData` sur le set existant (plus d'arrêt/relance).
- **Batterie Samsung** : bouton visible « Autoriser en arrière-plan » (`REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`) ;
  sans exemption, Doze/économie peut limiter l'émission à ~1 annonce/s.
- Service foreground `connectedDevice`, notification persistante (IMPORTANCE_LOW).

## Version 1.1 (versionCode 2)
- **Scan QR** : Google Code Scanner (`play-services-code-scanner`, remplace ZXing). Le scanner tourne dans Play Services :
  l'appli **ne demande pas la permission CAMERA**. En cas d'indisponibilité, la saisie manuelle de la clé reste disponible.
- **Permission INTERNET : uniquement pour les mises à jour** (lecture de `version.json`, téléchargement de l'APK), à la demande
  via le bouton « Vérifier les mises à jour ». Aucune télémétrie. `REQUEST_INSTALL_PACKAGES` sert à installer l'APK téléchargé
  (SHA-256 vérifié avant installation, confirmation par Android via `PackageInstaller`).
- **Réglages d'émission** : intervalle **100 ms (défaut 1.2)** / 250 ms / 1 s ; puissance TX LOW / MEDIUM / **HIGH (défaut)**.
  Réglages mémorisés (SharedPreferences), l'émission est redémarrée au changement.

### Source des mises à jour
Renseigner `UpdateConfig.GITHUB_OWNER` et `UpdateConfig.GITHUB_REPO` dans `UpdateChecker.kt` : l'URL utilisée est alors
`https://github.com/ekoenig10/REPO/releases/latest/download/version.json`. Vides : « Compte GitHub non configuré »
(champ pour saisir le compte). Une URL personnalisée reste possible si elle pointe vers un hôte GitHub autorisé
(`github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`). Format de `version.json` :

```json
{"versionCode":10204,"versionName":"1.2.4","apkUrl":"https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.apk","sha256":"<64 hex>","notes":"…"}
```
L'APK n'est installée que si `versionCode` est supérieur à celui installé et si son SHA-256 correspond.
Les mises à jour doivent être signées avec le même keystore que l'APK installée.

### Batterie (estimations, à mesurer sur le téléphone)
| intervalle | coût relatif de l'émission |
|---|---|
| 1 s | référence (1.0) |
| 250 ms | ≈ x4 par rapport à 1 s |
| 100 ms (défaut 1.2) | encore davantage (≈ x10 en théorie) |

TX HIGH consomme un peu plus que MEDIUM, lui-même un peu plus que LOW. Le coût total reste faible face à l'écran,
mais baisser l'intervalle à 1 s et/ou le TX en LOW économise de la batterie au prix d'une détection moins réactive.

## Format de l'annonce
Annonce legacy non connectable, données constructeur, company ID 0xFFFF (19 octets) :

| octets | contenu |
|---|---|
| 0 | version 0x01 |
| 1-4 | identifiant de clé = SHA-256(clé)[0:4] (public) |
| 5-8 | compteur = temps Unix / 30 s, big-endian |
| 9-18 | HMAC-SHA256(clé, "PXK1" ‖ compteur)[0:10] |

Le PC accepte les fenêtres -1, 0 et +1 et refuse un compteur plus ancien que le plus récent déjà accepté.

## Build (emby-prod, sans sudo ni Docker)
    ~/projets/ble-proximite-android/setup-toolchain.sh   # JDK 17, SDK 34, Gradle 8.7 dans ./toolchain
    ~/projets/ble-proximite-android/build.sh             # APK signée dans ./sortie (ProximitePC-1.2.0.apk)
Le keystore (`keystore/`, droits 700/600) reste sur emby-prod et n'est jamais copié ailleurs.
Le garder : sans lui, une mise à jour de l'appli impose de désinstaller la précédente.

## Côté PC
- `appairage.py` (lanceur bureau `Proximite-Appairage-Telephone.cmd`) : génère la clé, la range chiffrée par DPAPI
  dans `%APPDATA%\ble-proximite\cle-telephone.dpapi`, l'affiche en QR code dans une fenêtre locale.
- `appairage.py --test` : vérifie la réception du signal authentifié sans afficher la clé.