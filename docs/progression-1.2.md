# Progression mission 1.2 (locale, rien publié)

## Niveau Arke (brief 15 points, .NET 8 WPF + Kotlin)

| Point | Commit | État |
|-------|--------|------|
| P0.1 CI `ci.yml` | `de1960c` | Fait — push/PR : gitleaks + `dotnet build/test` + `./gradlew test assembleDebug` ; actions épinglées SHA ; `permissions: contents: read` |
| P0.2 Durcir `release.yml` | `4cf0b48` | Fait — SHA, perms read/write, wipe keystore, vérif tag exe+APK |
| P0.3 Signature minisign | `7551a14` | Fait — Ed25519/NSec+BouncyCastle ; secret hors dépôt ; docs/signature-mises-a-jour.md |
| P0.4 Une version | `6440c34` | Fait — 1.3.0 exe/APK/version.json + VersionConsistencyTests ; migration journal Détaillé ; bandes graphe vives |
| P0.5 README | `7a9a7b6` | Fait — captures récentes, tableau téléchargement, sources officielles, FAQ |
| P1.6 Analyseurs | `28bdab0` | Fait — AnalysisLevel + TreatWarningsAsErrors (+ WarningsNotAsErrors CA secondaires) ; Lint/detekt |
| P1.7 Tests source | `debfe97` | Fait — SourceChecksTests ; label « Rejets d'auth » |
| P1.8 Tests Android / vecteurs | `70add58` | Fait — Payload/KeyVault + testdata/pxk1-vectors.json (SDK Android local absent : CI) |
| P1.9 Découpage MainWindow | `8bec088` | Fait — ViewModels/Services/IBle (~737 lignes code-behind) |
| P1.10 Dependabot | `80a4048` | Fait — NuGet/Gradle/Actions hebdo groupé |
| P2.11 design.md | `39bf948` | Fait — tokens |
| P2.12 Accessibilité UIA | — | Non fait (temps) |
| P2.13 Captures auto / LOIN / scroll | — | Non fait (temps) ; phrase LOIN et scroll 1024×640 restent |
| P2.14 architecture + CONTRIBUTING | `39bf948` | Fait |
| P2.15 changesets + THIRD_PARTY | `39bf948` | Fait (changeset simple ; pas d'assemblage auto changelog au tag) |
| Fixes journal/bandes | `6440c34` | JournalLevelUserChosen ; bandes ARGB fixes vert/ambre/rouge ~8 % |

| Partie | Commit | État |
|--------|--------|------|
| A — Dédoublonnage | `dbc8ead` | Fait — mesure 60 s : 0,65 auth/s = uniques, 0 doublon (APK 1.2 pas encore installé sur le téléphone de test) |
| B — Journaux | `2a9d5f2` | Fait — exe + APK 1.2.1 |
| C — Releases GitHub | `b2d4867` | Fait — workflow Releases (source unique) |
| D — Audit | `07493f8` | Fait — `docs/audit-securite.md`, correctifs, APK 1.2.2 |
| E — Préparation publi | `bc9af43` | Fait — README, SECURITY, CHANGELOG, templates, annonce |

## Journal complet + finitions design (exe 1.2.3 / APK 1.2.5)

| Bloc | Commit | État |
|------|--------|------|
| Journal Windows (core + wiring) | `e8373a3` | Fait — Détaillé défaut, async 5×2 Mo, DeviceAnon, filtre/FSM/BLE, tests secrets |
| Panneau Journal + design | `bb55ee0` | Fait — pas de troncature, filtres, autoscroll, CSV graphe ; icônes/bandes/badge |
| Journal Android | `8f362d2` | Fait — Détaillé, 5×2 Mo async, tick/batterie/BT/émission ; versionCode 10205 |
| Docs / SHA builds | `941920e` | Fait — Exe 1.2.3 + APK 1.2.5 ; Desktop exe intact ; rien publié |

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
| `windows/publish/ProximitePC.exe` | 1.2.1 | `4E91EE5A4A64ACBC92E4E0CA3CB64586D140832FDA55E2CE6D9DDB2EBBD6C817` | Publish local design ; backup `windows/publish-backup-1.2.0-*` |
| `windows/publish/ProximitePC.exe` | 1.2.2 | `17F855D7B577D6B01617088D746914B0871F25E64BC4667F9ECBB5FF861D4260` | Releases seules ; backup `windows/publish-backup-1.2.1-*` ; **pas** touché `Desktop\ProximitePC.exe` |
| `android/sortie/ProximitePC-1.2.3.apk` | 1.2.3 / code 10203 | `4E2490A5F1CD223A6EA694F655622D09CA239A72140EEDD91E5D92020376DBE6` | Design icônes ; cert `14798e5c…c57e` |
| `android/sortie/ProximitePC-1.2.4.apk` | 1.2.4 / code 10204 | `007AD75380C366ACD6D9D31B9221B85F6EA39E2AAC6667DFDD3912A228C4CA58` | Signé emby-prod, même cert `14798e5c…c57e` ; **rien envoyé en ligne** |
| `windows/publish/ProximitePC.exe` | 1.2.3 | `68A34E7E0908E1FF26F6B0E55CD56995C28C390AFC365C4CEC4A8F7D229AA419` | Journal forensic + design ; backup `windows/publish-backup-1.2.2-*` ; **pas** touché `Desktop\ProximitePC.exe` |
| `android/sortie/ProximitePC-1.2.5.apk` | 1.2.5 / code 10205 | `21A1AE94B3286039F7F8CC6D5ACB1FCE2E066787AA79024FD054025C70B0B385` | Signé emby-prod, cert `14798e5c…c57e` ; **rien envoyé en ligne** |

### Sans source tierce (GitHub Releases uniquement)

| Bloc | Commit | État |
|------|--------|------|
| Exe 1.2.2 | `9c61c14` | Fait — ApkUrl / MAJ / allowlist hôtes |
| Android 1.2.4 | `f7f283c` (+ fix inputStream) | Fait — allowlist + message compte |
| Docs / version.json | `7986a24` | Fait — aucune mention de source tierce |
| Builds locaux | (journal) | Exe + APK SHA ci-dessus ; Desktop exe intact |

### Captures (`captures-design/`, hors dépôt)

Instance test : `--demo --data-dir %TEMP%\proximite-pc-design-captures` (pas de lecture/écriture de `%APPDATA%\ble-proximite\reglages.json` d’Enzo). Capture fenêtre via DwmGetWindowAttribute + PrintWindow.

- `etat-{proche,hesitant,loin,perdu}-{sombre,clair}-{1024x640,plein}.png` (16 fichiers)
- `planche-icones-clair.png`, `planche-icones-sombre.png`
- Script : `lancer-captures.ps1`

Note P0 : `SettingsStore.SetDataDirectoryOverride` pour `--data-dir` (isolation test). Aucun changement de seuils/protocole/BLE/moteur.

## P1.9 — Découpe MainWindow (ViewModel + services)

| Bloc | Commit | État |
|------|--------|------|
| P1.9 MainWindow | `8bec088` | ViewModel état UI, `JournalUiService` / `UpdateUiService` / `SettingsUiService`, `ProximityRuntime`, `IBleAdvertisementSource` + `ReplayBleAdvertisementSource` (tests) ; `MainWindow` ~730 lignes (binding + dialogues) |

Aucun remote, aucun push.

## Anti-faux-LOIN + verrouillage sans veille (1.3.1)

| Bloc | Commit | État |
|------|--------|------|
| B — Actions (Lock seul, hold scan, réveil) | `490de01` | Fait — plus de MonitorPower ; PowerRequest System+Execution en mode réel ; tests source |
| A — Moteur anti-faux-LOIN | `5d1d786` | Fait — trou ≠ LOIN ; ≥6 / 4,5 s ; garde PROCHE 60 s ; retour 1 annonce ; rejeux |
| Version / publish | `247875b` | Exe **1.3.1** dans `windows/publish` ; Desktop non touché ; rien publié |

### Build 1.3.1

| Artefact | Version | SHA-256 | Notes |
|----------|---------|---------|-------|
| `windows/publish/ProximitePC.exe` | 1.3.1 | `1A4DCC80E7E0878D02A6FEFC720C79B221A6222F136F0A49E37244521479E3B0` | backup `windows/publish-backup-1.3.0-*` ; **pas** touché `Desktop\ProximitePC.exe` |

Preuve manuelle veille : `docs/test-verrouillage-sans-veille.md` + `tools/test-verrou-sans-sommeil.ps1` — **ne pas lancer** si l’utilisateur est présent.

## Préparation release 1.3.1 (vérifs, aucune publication)

| Bloc | Commit | État |
|------|--------|------|
| 1 — Ménage progression + gitignore publish-backup | `d7e0f51`+`20f223e` | OK |
| 2 — SECURITY.md signalement GitHub Advisories | `7bd96a7` | OK |
| 3 — Build/test .NET Release | preuve ci-dessous | OK — 0 err / 22 warn CA ; **101** tests |
| 4 — APK 1.3.1 emby-prod | `10d00aa` | OK — test+lint+detekt ; cert 14798e5c… ; SHA 4a0a081f… |
| 5 — Unicité versions | `eafa119` | OK — VersionConsistencyTests vert |
| 6 — Signatures minisign hors dépôt | hors git | OK — ble-proximite/release-1.3.1/ ALL_SIGS_OK |
| 7 — Scan gitleaks historique | `f67ade9` | OK — 55 commits, no leaks |
| 8 — Données personnelles doc | `b985d67` | OK — entropie DPAPI laissée + documentée |
| 9 — Rapport final | | OK — rien publié |

### Build .NET Release (preuve)

- `dotnet build -c Release` : 0 erreur, 22 avertissements (CA1305, CA1870, CA1861, CA1859, CA1001) — non bloquants.
- `dotnet test -c Release` : **101 réussis**, 0 échec.

### APK 1.3.1

- `android/sortie/ProximitePC-1.3.1.apk` SHA-256 `4a0a081f15624c04ee56da3b48363f51410a57812d993d44b61749bec0ca8ff8`
- Certificat apksigner SHA-256 `14798e5c030b27fd33782c307f59c21bbfb5816eec6eee94bc5774b81290c57e`
- Unit tests Android : 4 méthodes (debug+release).

### Gitleaks

- Binaire Outils-Dev/gitleaks v8.30.1 (zip SHA d29144de…2afc4e)
- `gitleaks git --log-opts=--all` : **no leaks found** (55 commits)
