# Proximité PC

Outil personnel pour **verrouiller mon PC Windows** quand je m’éloigne avec mon téléphone (Samsung Galaxy S24 FE), via Bluetooth Low Energy. Le PC **ne se déverrouille jamais tout seul** : Windows Hello reste le seul moyen d’ouvrir la session.

Licence MIT — © 2026 Enzo Koenig.

![ProximitePC thème sombre](docs/img/exe-theme-sombre.png)

![ProximitePC thème clair](docs/img/exe-theme-clair.png)

## Installation

### Téléphone (Android 12+)

1. Télécharger l’APK via le QR dans l’exe (GitHub Releases : `…/releases/latest/download/ProximitePC.apk`) une fois le compte GitHub renseigné.
2. Autoriser l’installation depuis cette source, puis ouvrir **Proximité PC**.
3. Accorder l’émission Bluetooth et l’exemption batterie (sinon le débit tombe souvent vers ~1 annonce/s sur Samsung).

### PC (Windows 10/11 x64)

1. Copier `ProximitePC.exe` (portable, self-contained .NET 8) où vous voulez — **pas besoin d’installateur**.
2. Lancer l’exe : mode **simulation** par défaut (aucune action réelle).
3. Bouton **Afficher le QR d’appairage** → scanner avec le téléphone (ou coller la clé hex à la main).
4. Calibrer (collé / 2 m / 5 m / 10 m), puis activer le **mode réel** seulement si les seuils vous conviennent.

## Fonctionnement

Le téléphone émet une annonce BLE **PXK1** (HMAC, compteur 30 s) ~toutes les **100 ms** (APK 1.2+), aussi en scan response. Le PC authentifie, dédoublonne les paires advertising/scan response (~40 ms), filtre le RSSI (Hampel, p75/p45, pente) et affiche :

| État | Sens |
|------|------|
| **PROCHE** | Téléphone dans la zone « ≤ ~2 m » (seuils par défaut −72/−78) |
| **HÉSITANT** | Entre PROCHE et LOIN |
| **LOIN** | Au-delà d’environ **5 m** (seuil −88), confirmé ~4–5 s |
| **PERDU** | Plus d’annonce authentifiée depuis N secondes |

Garde-fous : PROCHE stable ≥ 5 s avant tout verrouillage ; ≤ 1 verrouillage / 2 min ; doute (non auth / PERDU / scanner KO) = **pas** de verrouillage.

## Sécurité

Voir [`docs/securite.md`](docs/securite.md) et [`docs/audit-securite.md`](docs/audit-securite.md).

En bref : clé dans Keystore (Android) / DPAPI (Windows) ; comparaison HMAC en temps constant ; anti-rejeu ; **0 déverrouillage** ; journaux sans secret ; MAJ HTTPS + SHA-256 (+ même certificat APK).

## Limites

- Le RSSI n’est pas une distance métrique : corps, poche, multipath faussent les dBm.
- Windows seulement (exe) ; Android 12+ (API 31+).
- Un relais BLE court (~90 s) peut retarder un verrouillage ; il n’ouvre pas la session.
- Vol du téléphone appairé = émetteur légitime entre de mauvaises mains.

## FAQ

**Le débit d’annonces est faible (~0,5/s).**  
Vérifier l’exemption batterie Samsung et l’APK ≥ 1.2 (émission 100 ms). Le stack Windows ne livre pas toutes les trames radio.

**L’exe et le téléphone ne s’appairent plus.**  
Régénérer le QR sur le PC et rescanner (une nouvelle clé invalide l’ancienne).

**Où sont les journaux ?**  
PC : `%APPDATA%\ble-proximite\journaux\`. Android : bouton « Consulter le journal » (partage texte / presse-papiers).

**Mises à jour GitHub ?**  
`GITHUB_OWNER` = `ekoenig10` (compte GitHub d'Enzo) ; le QR APK et le bouton MAJ pointent vers les Releases de `ekoenig10/proximite-pc`, surchargeable dans l'exe et l'APK. Seule source : GitHub Releases. Voir [`docs/publication.md`](docs/publication.md).

## Contenu du dépôt

| Dossier | Rôle |
|---------|------|
| `android/` | Appli Kotlin `fr.koenig.proxkey` |
| `windows/` | Appli .NET 8 WPF + tests |
| `docs/` | Protocole, calibrage, réception, sécurité, publication |

## Build

- Android : `android/build.sh` + keystore hors dépôt (voir `android/README.md`).
- Windows : `cd windows` puis `.\publier.ps1` → `windows/publish/ProximitePC.exe`.

## Contribution

Voir [`CONTRIBUTING.md`](CONTRIBUTING.md). Signaler une vulnérabilité : [`SECURITY.md`](SECURITY.md).

## Licence

[MIT](LICENSE).
