# Protocole PXK1

## Annonce BLE

- Mode legacy, non connectable, manufacturer data company ID `0xFFFF`
- 19 octets : `version(1)=0x01 | keyId(4) | compteur(4 BE) | HMAC(10)`
- `keyId` = SHA-256(clé)[:4] (non secret)
- `compteur` = floor(unix_time / 30)
- `HMAC` = HMAC-SHA256(clé, `"PXK1" || compteur`)[:10]
- **Paquet d'annonce principal** : PXK1 seul (AD 23 octets) — format figé, compatible exe ≤ 1.5.0

## Scan response (APK ≥ 1.6.1)

Deux structures AD constructeur **uniquement** dans la scan response (Active scan Windows), sans toucher au PXK1 ni au paquet principal :

| Company ID | Données | AD |
|---|---|---|
| `0xFFFF` | PXK1 (19 o) | 23 o |
| `0xFFFE` (`COMPANY_ID_VERSION`) | version (4 o) | 8 o |

- 4 octets version : `versionCode` (uint16 big-endian) + marque 2 octets
- Marque = HMAC-SHA256(clé, `"PXKV" || compteur || versionCode_BE2`)[:2] (intégrité légère, informative)
- Total scan response = 23 + 8 = **31 octets** (limite legacy)
- **Pourquoi 0xFFFE** : `AdvertiseData` stocke les manufacturer data dans un `SparseArray` indexé par company ID ; deux `addManufacturerData(0xFFFF, …)` → le 2ᵉ **remplace** le 1ᵉʳ (bug APK 1.6.0 : seule la version partait, sans PXK1)
- Repli session : si démarrage / `setScanResponseData` échoue avec `ADVERTISE_FAILED_DATA_TOO_LARGE`, scan response = PXK1 seul (émission jamais cassée par la section version)
- Les vieux PC ignorent `0xFFFE` ; ils reconnaissent toujours l'annonce principale PXK1 sous `0xFFFF`

### Compat APK 1.6.0 (déjà installée)

Scan response = version seule sous `0xFFFF` (4 o), sans PXK1. L'exe ≥ 1.6.1 accepte cette trame **si** c'est une scan response, l'adresse a livré un PXK1 authentifié dans les 60 s, et la marque est valide pour `LastCounter±1`.

## Vérification PC

- Fenêtres de compteur acceptées : −1 / 0 / +1
- Anti-rejeu : compteur ≥ dernier compteur accepté
- Comparaison HMAC en temps constant (`CryptographicOperations.FixedTimeEquals` / `hmac.compare_digest`)
- Parseur BLE : PXK1 = section `0xFFFF` longueur 19 ; version = section longueur 4 sous `0xFFFE` (ou repli `0xFFFF` / 23 concaténés)

## Repli

iBeacon Home Assistant (UUID `479445d9-c118-4622-a8e7-fe02951000a8`, major 100, minor 40004) : affichage / secours uniquement. Les actions de verrouillage exigent un signal PXK1 authentifié.

## Appairage

- Clé 32 octets aléatoires
- QR : `PXK1:<base64url sans padding>`
- PC : DPAPI CurrentUser, entropie fixe historique `PXK1-ble-proximite-FICE26V` (ne pas renommer sans migration Unprotect), fichier `%APPDATA%\ble-proximite\cle-telephone.dpapi`
- Téléphone : Android Keystore (non exportable)
