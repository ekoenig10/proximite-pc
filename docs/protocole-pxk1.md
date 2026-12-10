# Protocole PXK1

## Annonce BLE

- Mode legacy, non connectable, manufacturer data company ID `0xFFFF`
- 19 octets : `version(1)=0x01 | keyId(4) | compteur(4 BE) | HMAC(10)`
- `keyId` = SHA-256(clé)[:4] (non secret)
- `compteur` = floor(unix_time / 30)
- `HMAC` = HMAC-SHA256(clé, `"PXK1" || compteur`)[:10]
- **Paquet d'annonce principal** : PXK1 seul (AD 23 octets) — format figé, compatible exe ≤ 1.5.0

## Scan response (APK ≥ 1.6.0)

Deuxième structure AD constructeur `0xFFFF` (8 octets AD) **uniquement** dans la scan response (Active scan Windows), sans toucher au PXK1 ni au paquet principal :

- 4 octets de données : `versionCode` (uint16 big-endian) + marque 2 octets
- Marque = HMAC-SHA256(clé, `"PXKV" || compteur || versionCode_BE2`)[:2] (intégrité légère, informative)
- Total scan response = 23 + 8 = **31 octets** (limite legacy)
- Les vieux PC ignorent la 2ᵉ section (filtre longueur 19) ; les nouveaux la lisent si PXK1 authentifié

## Vérification PC

- Fenêtres de compteur acceptées : −1 / 0 / +1
- Anti-rejeu : compteur ≥ dernier compteur accepté
- Comparaison HMAC en temps constant (`CryptographicOperations.FixedTimeEquals` / `hmac.compare_digest`)
- Parseur BLE : plusieurs sections constructeur tolérées ; PXK1 = longueur 19 ; version APK = longueur 4

## Repli

iBeacon Home Assistant (UUID `479445d9-c118-4622-a8e7-fe02951000a8`, major 100, minor 40004) : affichage / secours uniquement. Les actions de verrouillage exigent un signal PXK1 authentifié.

## Appairage

- Clé 32 octets aléatoires
- QR : `PXK1:<base64url sans padding>`
- PC : DPAPI CurrentUser, entropie fixe historique `PXK1-ble-proximite-FICE26V` (ne pas renommer sans migration Unprotect), fichier `%APPDATA%\ble-proximite\cle-telephone.dpapi`
- Téléphone : Android Keystore (non exportable)
