# Progression mission 1.2 (locale, rien publié)

| Partie | Commit | État |
|--------|--------|------|
| A — Dédoublonnage | `dbc8ead` | Fait — mesure 60 s : 0,65 auth/s = uniques, 0 doublon (APK 1.2 pas encore installé sur le téléphone de test) |
| B — Journaux | `2a9d5f2` | Fait — exe + APK 1.2.1 |
| C — Releases / Drive | `b2d4867` | Fait — workflow + repli Drive 1.2.0 |
| D — Audit | `07493f8` | Fait — `docs/audit-securite.md`, correctifs, APK 1.2.2 |
| E — Préparation publi | `bc9af43` | Fait — README, SECURITY, CHANGELOG, templates, annonce |

## Design UI 1.2.1 (interface seule)

| Bloc | Commit | État |
|------|--------|------|
| P0 — Hiérarchie / langage | `9806d15` | Fait — en-tête, Diagnostic, 3 métriques, graphe épuré |
| P1 — Palette / typo | `820e3c5` | Fait — tokens Fluent, Segoe UI Variable, AA |
| P2 — Densité / forme | `4df3431` | Fait — deux panneaux + filets |
| Icônes / logo | *(en cours)* | Glyphe cadenas+onde #1E3A5F, 16/20/32/48/256, adaptive Android, ic_proxkey blanc, APK 1.2.3 |
| Build exe 1.2.1 + captures | — | À faire |

Note P0 : `SettingsStore.SetDataDirectoryOverride` ajouté pour instances de test (`--data-dir`) sans toucher `%APPDATA%\ble-proximite` d'Enzo. Pas de changement de seuils/protocole/BLE.

Aucun remote, aucun push.
