# Architecture — Proximité PC

## Couches

| Couche | Emplacement | Rôle |
|--------|-------------|------|
| **Views** | `windows/ProximitePC/Views`, `MainWindow.xaml` | Affichage WPF, thèmes |
| **ViewModels / Services** | `ViewModels/`, `Services/` | État affiché, journal UI, MAJ, réglages, runtime |
| **Engine** | `Engine/` | FSM, filtres RSSI, journal, réglages, MAJ, crypto PXK1, DPAPI |
| **Ble** | `Ble/` | `IBleAdvertisementSource` + `BleWatcher` (WinRT) |
| **Android** | `android/app/.../proxkey` | Émission BLE, Keystore, MAJ |

Les dépendances vont vers le bas : Views → Services/ViewModels → Engine/Ble. La crypto et le stockage de clé ne remontent pas vers l’UI.

## Crypto et clés

- Protocole PXK1 : HMAC-SHA256 tronqué, compteur 30 s — `PxkVerifier` (C#) / `KeyVault`+`Payload` (Kotlin).
- PC : clé protégée DPAPI (`DpapiKeyStore`).
- Android : Android Keystore non exportable.
- Mises à jour : signature minisign Ed25519 (`Minisign`) + SHA-256 ; hôtes GitHub uniquement.

## Tests

- `.NET` : `windows/ProximitePC.Tests` (moteur, journal, sécurité, source checks, vecteurs partagés).
- Android : `android/app/src/test` (Payload, KeyVault, vecteurs `testdata/pxk1-vectors.json`).
