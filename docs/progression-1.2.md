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
| P0 — Hiérarchie / langage | *(en cours)* | En-tête état unique, mode Simulation/Réel à droite, 3 chiffres, Diagnostic replié, seuils renommés, graphe (libellés droite anti-chevauchement, bandes ≤8 %, Y auto avec seuils, légende 2 séries + options) |
| P1 — Palette / typo | — | À faire |
| P2 — Densité / forme | — | À faire (QR 160 + lien Drive déjà amorcés en P0) |
| Icônes / logo | — | À faire |
| Build exe 1.2.1 + captures | — | À faire |

Note P0 : `SettingsStore.SetDataDirectoryOverride` ajouté pour instances de test (`--data-dir`) sans toucher `%APPDATA%\ble-proximite` d'Enzo. Pas de changement de seuils/protocole/BLE.

Aucun remote, aucun push.
