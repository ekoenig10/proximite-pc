# Progression mission 1.2 (locale, rien publié)

| Partie | Commit | État |
|--------|--------|------|
| A — Dédoublonnage | `dbc8ead` | Fait — mesure 60 s : 0,65 auth/s = uniques, 0 doublon (APK 1.2 pas encore installé sur le téléphone de test) |
| B — Journaux | `2a9d5f2` | Fait — exe + APK 1.2.1 |
| C — Releases GitHub | `b2d4867` | Fait — workflow Releases (source unique) |
| D — Audit | `07493f8` | Fait — `docs/audit-securite.md`, correctifs, APK 1.2.2 |
| E — Préparation publi | `bc9af43` | Fait — README, SECURITY, CHANGELOG, templates, annonce |

## Design UI 1.2.1 (interface seule)

| Bloc | Commit | État |
|------|--------|------|
| P0 — Hiérarchie / langage | `9806d15` | Fait — en-tête, Diagnostic, 3 métriques, graphe épuré |
| P1 — Palette / typo | `820e3c5` | Fait — tokens Fluent, Segoe UI Variable, AA |
| P2 — Densité / forme | `4df3431` | Fait — deux panneaux + filets |
| Icônes / logo | `50d39df` | Fait — glyphe cadenas+onde #1E3A5F, adaptive Android, APK 1.2.3 |
| Polish countdown PERDU | `e151b47` | `StLockCountdown` reste « – » en PERDU/RECHERCHE |
| SHA APK 1.2.3 | `b84901f` | Hash local noté, rien publié |

### Build

| Artefact | Version | SHA-256 | Notes |
|----------|---------|---------|-------|
| `windows/publish/ProximitePC.exe` | 1.2.1 | `4E91EE5A4A64ACBC92E4E0CA3CB64586D140832FDA55E2CE6D9DDB2EBBD6C817` | Publish local ; backup `windows/publish-backup-1.2.0-*` ; **pas** touché `Desktop\ProximitePC.exe` |
| `android/sortie/ProximitePC-1.2.3.apk` | 1.2.3 / code 10203 | `4E2490A5F1CD223A6EA694F655622D09CA239A72140EEDD91E5D92020376DBE6` | Signé emby-prod, cert SHA-256 `14798e5c…c57e` (identique) ; **rien envoyé en ligne** |

### Captures (`C:\Users\e.koenig\Desktop\Outils\ble-proximite\captures-design`)

Instance test : `--demo --data-dir %TEMP%\proximite-pc-design-captures` (pas de lecture/écriture de `%APPDATA%\ble-proximite\reglages.json` d’Enzo). Capture fenêtre via DwmGetWindowAttribute + PrintWindow.

- `etat-{proche,hesitant,loin,perdu}-{sombre,clair}-{1024x640,plein}.png` (16 fichiers)
- `planche-icones-clair.png`, `planche-icones-sombre.png`
- Script : `lancer-captures.ps1`

Note P0 : `SettingsStore.SetDataDirectoryOverride` pour `--data-dir` (isolation test). Aucun changement de seuils/protocole/BLE/moteur.

Aucun remote, aucun push.
