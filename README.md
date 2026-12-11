# Proximité PC

Outil personnel pour **verrouiller un PC Windows** quand le téléphone s’éloigne, via Bluetooth Low Energy. Le PC **ne se déverrouille jamais tout seul** : Windows Hello reste le seul moyen d’ouvrir la session.

Licence MIT — © 2026 Enzo Koenig. Version courante : **exe 1.6.5** / **APK 1.6.1** (`version.json` : versionCode 10601 + `exeSha256`). Module Déverrouillage : **1.5.0**.

![ProximitePC thème sombre](docs/img/exe-theme-sombre.png)

![ProximitePC thème clair](docs/img/exe-theme-clair.png)

## Téléchargement

| Fichier | Emplacement | SHA-256 |
|---------|-------------|---------|
| `ProximitePC.exe` | [GitHub Releases](https://github.com/ekoenig10/proximite-pc/releases/latest) | publié avec chaque release (`ProximitePC.exe.sha256`) |
| `ProximitePC.apk` | idem | `ProximitePC.apk.sha256` |
| `ProximitePC-Deverrouillage.zip` | idem (optionnel) | module déverrouillage (+ `.minisig` / `.sha256`) — pas dans l’exe |
| `version.json` | idem | + signatures `.minisig` (minisign / Ed25519) |

Les hashes exacts de chaque version sont dans les notes de release et les fichiers `.sha256` joints. Les builds locaux de développement notent aussi les SHA dans [`docs/progression-1.2.md`](docs/progression-1.2.md).

## Sources officielles

- **Seul canal de distribution** : les [GitHub Releases](https://github.com/ekoenig10/proximite-pc/releases) du dépôt `ekoenig10/proximite-pc`.
- Aucune autre source (miroir, Drive, site tiers) n’est autorisée. Un exécutable ou APK trouvé ailleurs doit être considéré comme non fiable.
- Vérifier la signature **minisign** (commentaire de confiance = nom du fichier + version) et, en complément, le SHA-256. Voir [`docs/signature-mises-a-jour.md`](docs/signature-mises-a-jour.md).
- **Publication** : locale uniquement (keystore / minisign hors GitHub) — voir [`docs/publication.md`](docs/publication.md). Le workflow Actions `release.yml` ne publie plus sur tag.

## Installation

### Téléphone (Android 12+)

1. Télécharger l’APK depuis GitHub Releases (`ProximitePC.apk`).
2. Autoriser l’installation depuis cette source, puis ouvrir **Proximité PC**.
3. Accorder l’émission Bluetooth et l’exemption batterie (sinon le débit tombe souvent vers ~1 annonce/s sur Samsung).

### PC (Windows 10/11 x64)

1. Copier `ProximitePC.exe` (portable, self-contained .NET 8) où vous voulez — **pas besoin d’installateur**.
2. Lancer l’exe : **mode réel** par défaut (persisté dans `reglages.json` ; simulation possible et aussi mémorisée). La croix masque dans la zone de notification.
3. Bouton **Afficher le QR d’appairage** → scanner avec le téléphone (ou coller la clé hex à la main) — requis pour activer le mode réel.
4. Calibrer (collé / 2 m / 5 m / 10 m) si les seuils par défaut ne conviennent pas.
5. (Optionnel) Section **Déverrouillage** : installer le module (UAC admin), autoriser le mot de passe, cocher l’auto — voir [`docs/deverrouillage-interface.md`](docs/deverrouillage-interface.md).

## Fonctionnement

Le téléphone émet une annonce BLE authentifiée ~toutes les **100 ms**. Le PC authentifie, dédoublonne, filtre le RSSI et affiche :

| État | Sens |
|------|------|
| **PROCHE** | Téléphone dans la zone « ≤ ~2 m » (seuils par défaut −72/−78) |
| **HÉSITANT** | Entre PROCHE et LOIN |
| **LOIN** | Au-delà d’environ **5 m** (seuil −88), confirmé ~4–5 s |
| **PERDU** | Plus d’annonce authentifiée depuis N secondes |

Garde-fous : PROCHE stable ≥ 5 s avant tout verrouillage ; ≤ 1 verrouillage / 2 min ; doute (non auth / PERDU / scanner KO) = **pas** de verrouillage.

## Sécurité

Voir [`docs/securite.md`](docs/securite.md) et [`docs/audit-securite.md`](docs/audit-securite.md).

En bref : clé dans Keystore (Android) / DPAPI (Windows) ; comparaison HMAC en temps constant ; anti-rejeu ; **0 déverrouillage** ; journaux sans secret ; MAJ HTTPS + **signature minisign** + SHA-256 (+ même certificat APK). Exe : auto-maj optionnelle (voir [`docs/mise-a-jour-auto.md`](docs/mise-a-jour-auto.md)).

## Limites

- Le RSSI n’est pas une distance métrique : corps, poche, multipath faussent les dBm.
- Windows seulement (exe) ; Android 12+ (API 31+).
- Un relais BLE court (~90 s) peut retarder un verrouillage ; il n’ouvre pas la session.
- Vol du téléphone appairé = émetteur légitime entre de mauvaises mains.

## FAQ

<details>
<summary>Le débit d’annonces est faible (~0,5/s).</summary>

Vérifier l’exemption batterie Samsung et l’APK ≥ 1.2 (émission 100 ms). Le stack Windows ne livre pas toutes les trames radio.
</details>

<details>
<summary>L’exe et le téléphone ne s’appairent plus.</summary>

Régénérer le QR sur le PC et rescanner (une nouvelle clé invalide l’ancienne).
</details>

<details>
<summary>Où sont les journaux ?</summary>

PC : `%APPDATA%\ble-proximite\journaux\` (niveau **Détaillé** par défaut). Android : bouton « Consulter le journal ».
</details>

<details>
<summary>Comment vérifier une mise à jour ?</summary>

Télécharger uniquement depuis GitHub Releases. Contrôler le `.minisig` (obligatoire) puis le `.sha256`. L’appli refuse une MAJ sans signature valide.
</details>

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
