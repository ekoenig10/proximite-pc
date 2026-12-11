# Audit de sécurité — Proximité PC 1.2

**Date :** 2026-12-09  
**Méthode :** revue défensive du code source (skill `audit-securite-source`, profil quick élargi). Lecture seule du dépôt local + corrections ciblées. Aucun sondage de prod, aucun secret affiché.  
**Périmètre :** Android (`fr.koenig.proxkey`), Windows (`ProximitePC` .NET 8), workflow `.github/workflows/release.yml`, docs de publication.  
**Non couvert :** analyse dynamique runtime, fuzzing radio BLE, revue du stack Windows Bluetooth, reverse de l’APK tiers.

## Carte des frontières de confiance

| Frontière | Entrée | Contrôle attendu |
|---|---|---|
| Annonce BLE anonyme | manufacturer 0xFFFF 19 o | HMAC + fenêtre compteur + anti-rejeu |
| QR / saisie appairage | `PXK1:` ou 64 hex | longueur 32 o, stockage Keystore/DPAPI |
| Réseau (MAJ) | `version.json` + APK/exe | HTTPS, hôtes GitHub seuls, redirections ≤ 5, SHA-256, no rétrograd, cert APK |
| Utilisateur local PC | mode réel, seuils | ModeReel persisté (défaut true) ; garde-fous verrouillage (`_seenClose`) |
| Boot Android | `BOOT_COMPLETED` | `enabled` + clé présente |

## Failles / constats par gravité

### Critique

*Aucune confirmée.* Pas d’exécution de code à distance, pas de déverrouillage, pas de secret d’appairage en clair dans le dépôt courant.

### Haute

| ID | Description | Impact | Statut |
|---|---|---|---|
| H1 | URL de mise à jour personnalisable (APK) : un utilisateur (ou malware local) pourrait pointer vers un `version.json` hostile | Téléchargement d’un APK contrôlé par l’attaquant — **bloqué** si SHA/cert ne matchent pas le signataire d’origine | **Atténué** (HTTPS + SHA-256 + vérif certificat explicite, commit Partie C/D). Risque résiduel : DoS de MAJ / confusion de l’utilisateur. |
| H2 | Relais / rejeu BLE d’une annonce capturée | Une annonce reste cryptographiquement acceptable jusqu’à ~90 s (fenêtres −1/0/+1 × 30 s) tant que le compteur ≥ max accepté | **Non « corrigeable » sans changer le protocole** — documenté (risque résiduel). Le PC **ne déverrouille jamais** ; un rejeu peut seulement **empêcher** un verrouillage (maintenir l’illusion de présence). |

### Moyenne

| ID | Description | Impact | Statut |
|---|---|---|---|
| M1 | Tag HMAC tronqué à **10 octets** (80 bits) | Force brute offline du tag pour un compteur connu : ~2^80 (hors portée pratique) ; pas d’amplification sans la clé | **Accepté / documenté**. |
| M2 | `keyId` public sur 4 octets | Collisions 2^32 ; traçage de l’appareil appairé sur la radio | **Accepté** (identifiant non secret par design). |
| M3 | Redirections HTTP suivies automatiquement (Android `HttpURLConnection`) | Risque de bascule https→http sur une Location malveillante | **Corrigé** : suivi manuel, HTTPS only (≤ 5 sauts), hôtes GitHub uniquement. |
| M4 | Fenêtre d’appairage PC : clé hex affichable ; buffer non effacé à la fermeture | Lecture mémoire locale post-fermeture | **Corrigé** : `Array.Clear` à la fermeture. |
| M5 | `BootReceiver` `exported=true` | Requis pour `BOOT_COMPLETED` ; un broadcast forgé avec l’action exacte peut tenter un start | **Accepté** : garde `isEnabled` + `hasKey` ; service non exporté. |

### Basse

| ID | Description | Impact | Statut |
|---|---|---|---|
| B1 | Entropie DPAPI en clair dans le binaire (`PXK1-ble-proximite-FICE26V`, constante historique volontairement inchangée — migration requise si renommée) | Facilite Unprotect **seulement** sous le même compte Windows | **Info / design** (compatible scripts Python). |
| B2 | Journal debug (si activé) : RSSI + compteur + keyId | Fuite d’infos non secrètes ; utile au calibrage | **OK** — filtre anti-secret (≥ 20 hex / `PXK1:`). |
| B3 | Mentions de noms de secrets Actions dans l’historique git (`ANDROID_KEYSTORE_*`) | Pas de valeurs | **Info** — pas de rotation nécessaire. |

### Info

- Permissions Android justifiées : `INTERNET` (MAJ), `REQUEST_INSTALL_PACKAGES` (MAJ), `BLUETOOTH_ADVERTISE`, FGS `connectedDevice`, `POST_NOTIFICATIONS`, `RECEIVE_BOOT_COMPLETED`, `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, `USE_EXACT_ALARM` (tick 30 s), `WAKE_LOCK`. `ACCESS_NETWORK_STATE` retiré.
- `allowBackup=false`, règles d’extraction vides, `FLAG_SECURE` sur l’UI d’appairage.
- Mode réel jamais dans `reglages.json`.
- Exe : pas d’install auto des MAJ ; ouverture HTTPS manuelle.
- MAJ : hôtes autorisés uniquement `github.com`, `api.github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com` (exe + APK). Aucune autre source de téléchargement.

## Corrections appliquées dans cet audit

| Correctif | Commit |
|---|---|
| Dédoublonnage (pas de traitement « rejeu » des doublons physiques) | `dbc8ead` |
| Journaux sans clé/HMAC + test | `2a9d5f2` |
| MAJ : SHA, cert APK, versionCode strict, workflow `.sha256` | `b2d4867` |
| Redirections HTTPS manuelles (Android) ; clear clé PairingWindow ; APK 1.2.2 | commit Partie D |
| Source unique GitHub Releases ; allowlist hôtes + redirections limitées (exe 1.2.2 / APK 1.2.4) | (commits « sans source tierce ») |

## Tests ajoutés / rejoués

- `AdvertisementDeduperTests`, `JournalTests` (absence de clé/HMAC), `SecurityTests` (hôtes MAJ, refus hors GitHub), tests PXK (`FixedTimeEquals`).
- Total : **78** tests .NET verts (`dotnet test` Release, 2026-12-09).

## Couverture

**Lu :** protocole PXK1, `PxkVerifier`, `DpapiKeyStore`, `KeyVault`, `BeaconService`, `UpdateChecker` (Android/Windows), `ActionController`, `Journal`, `BleWatcher`, Manifest, `release.yml`, historique git filtré.  
**Non lu en profondeur :** toolchain Gradle distante, tous les layouts générés, scripts Python historiques hors dépôt.

## Risques résiduels (à vivre avec)

1. Relais BLE ≤ ~90 s → peut retarder/empêcher un verrouillage ; ne donne pas de session.
2. Vol du téléphone appairé → l’attaquant possède l’émetteur légitime.
3. Compromission du compte Windows → DPAPI Unprotect possible.
4. URL MAJ personnalisée malveillante → install refusée sans bon cert/SHA, mais confusion possible.
