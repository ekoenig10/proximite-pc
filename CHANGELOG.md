# Changelog

Format [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/),
versionnement sémantique.

## [1.2.5] / [1.2.3] - 2026-12-09

### Ajouté

- Journal forensic Windows (niveau Détaillé par défaut) : une ligne/annonce (RSSI, BT anonymisé, compteur, keyId, auth/rejet, doublon), chaque calcul filtre (p75/p45/pente/n/Hampel), chaque tick FSM, UI/calibrage/thème, exceptions avec pile, veille système.
- Panneau Journal : lignes complètes, filtre catégorie, défilement auto optionnel, export CSV journal + CSV graphe aligné.
- Journal Android : niveau Détaillé, rotation 5×2 Mo, écriture async, cycles service / batterie / BT / émissions ; export/partage conservé.
- Test : aucune ligne de journal ne contient la clé de test ; adresse BT jamais en clair.

### Modifié

- Exe **1.2.3** ; APK **1.2.5** (versionCode 10205).
- Design : icône 16 px pixel-perfect, glyphe recentré, bandes graphe vert/ambre/rouge neutres 6–8 %, interrupteur « Mode réel (verrouille le PC) » + badge SIMULATION.

## [1.2.4] - 2026-12-09

### Modifié

- Android : mises à jour exclusivement via GitHub Releases ; hôtes autorisés réduits ; message « Compte GitHub non configuré ».

## [1.2.2] - 2026-12-09

### Sécurité

- Suivi manuel des redirections HTTPS pour les mises à jour Android (refus https→http).
- Effacement explicite de la clé en mémoire à la fermeture de la fenêtre d’appairage PC.
- Exe : plus aucune source hors GitHub Releases (QR APK, MAJ) ; hôtes autorisés + redirections limitées.

### Modifié

- Réglages par défaut : `ApkUrl` dérivé de `GITHUB_OWNER` (vide = « Compte GitHub non configuré »).

## [1.2.1] - 2026-12-09

### Ajouté

- Journal local Android (niveaux, rotation, consultation / partage texte).
- Journal Windows rotatif (`%APPDATA%\ble-proximite\journaux\`), niveaux info/debug, export CSV.

## [1.2.0] - 2026-12-09

### Ajouté

- APK : émission ~100 ms, scan response PXK1, exemption batterie visible.
- Exe : dédoublonnage advertising/scan response (~40 ms) pour taux et filtres.
- Workflow Releases : APK + exe + `.sha256` + `version.json` compact.

## [1.1.3] - 2026-12-09

### Corrigé

- Réactivité PROCHE/LOIN, watcher BLE Active + SamplingInterval=0, thème en-tête.

## [1.1.2] - 2026-12-09

### Corrigé

- Axe Y du graphe sur données visibles, logo, thème.

## [1.1.1] - 2026-12-09

### Ajouté

- Seuils prudents (≤ 2 m = PROCHE, LOIN ~5 m), garde-fous verrouillage, calibrage 2/5/10 m.

## [1.1.0] - 2026-12-09

### Ajouté

- Android Code Scanner, moteur Windows .NET 8, mises à jour version.json.

## [1.0.0] - 2026-12-09

### Ajouté

- Première version publique locale : émission PXK1, verrouillage session, appairage QR.
