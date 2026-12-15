# Changelog

Format [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/),
versionnement sémantique.

## [1.8.5] - 2026-12-15

### Corrigé

- **Soft lock PC mort** : hooks seulement après HWND (Arm), souris fail-open si non armé, keep-top sans voler le focus, secours clavier Ctrl+Shift+Alt+K.

### Modifié

- Journal : en LOIN/PERDU, Detailed (filtre/fsm/graph + non-PXK1) limité à **1× / 60 s** — conserve une nuit de logs.
- Rotation journal : **30 × 2 Mo** (au lieu de 5).
- Transitions SoftLock / PROCHE / `auth=ok` restent en Info ou Detailed non bridé.
- Exe **1.8.5** ; APK reste **1.6.1**.

## [1.8.4] - 2026-12-14

### Corrigé

- **Soft lock PC mort (1.8.3)** : hooks installés avant HWND + souris fail-closed + `SetForeground` 250 ms bloquaient la session déjà ouverte. Hooks seulement après HWND (`Arm`), souris fail-open si non armé, plus de blocage « Win maintenue = tout le clavier », keep-top 1 s sans voler le focus, secours **Ctrl+Shift+Alt+K**.

### Modifié

- Exe **1.8.4** ; APK reste **1.6.1**. Pas de démarrage auto tant que non validé.

## [1.8.3] - 2026-12-14

### Corrigé

- **Verrou logiciel « troué »** : avec des apps ouvertes, l’écran noir restait parfois derrière / cliquable. Overlay forcé au-dessus (timer + `SetWindowPos`), clics hors overlay mangés (hook souris), raccourcis Win+… / Alt+Espace renforcés.

### Modifié

- Exe **1.8.3** ; APK reste **1.6.1**.

## [1.8.2] - 2026-12-13

### Corrigé

- **Flash écran noir téléphone collé** : un trou BLE de ~2 s n’est plus un LOIN si la dernière annonce était encore PROCHE (silence min. 6 s).
- **Interface** : plus de phrase « LOIN sans action : au plus un verrouillage toutes les 15 s… » sur l’état Proche.

### Modifié

- Exe **1.8.2** ; APK reste **1.6.1**.

## [1.8.1] - 2026-12-13

### Corrigé

- **Verrou trop lent / « LOIN mais rien »** : cooldown 120 s → **15 s** ; PROCHE stable **2 s** (plus 5 s) ; confirmation calibrage **2 s** (plus forcé à 8 s).
- **Sanitize** : ne réécrit plus un LOIN volontairement serré (ex. −70) au démarrage.

### Modifié

- Exe **1.8.1** ; APK reste **1.6.1**.

## [1.8.0] - 2026-12-13

### Ajouté

- **Verrou logiciel** : au LOIN, plein écran noir (plus de `LockWorkStation` / écran de verrouillage Windows pour ce flux). Au PROCHE, fermeture automatique. Secours batterie morte : saisie du mot de passe Windows sur l’écran noir (`LogonUser`).
- **Raccourcis** : blocage Win / Alt+Tab / Ctrl+Esc / Ctrl+Shift+Esc / Alt+F4 pendant le verrou (Ctrl+Alt+Suppr reste une limite système Windows).

### Corrigé

- **Thème** : fenêtres Calibrage / Appairage / dialogues alignées sur le thème sombre/clair (plus de fond blanc + texte illisible).
- **Bridge** : PROCHE frais aussi en HÉSITANT ; détection session verrouillée plus fiable (LogonUI).

### Modifié

- Exe **1.8.0** ; APK reste **1.6.1**.

## [1.7.1] - 2026-12-12

### Ajouté

- **Activation en 1 clic** : bouton « Activer le déverrouillage automatique » (une autorisation Windows, attente de fin, puis saisie du mot de passe dans l’UI) ; bandeau « Une mise à jour de sécurité est nécessaire » après maj de l’exe.
- **CI** : compilation C++ unique (artefact → job .NET), `timeout-minutes`, `dotnet test --blame-hang-timeout 5m`, licences Android sans `yes | sdkmanager`.

### Corrigé

- **Invisible** : plus aucun lancement PowerShell / `.cmd` / `.ps1` depuis l’appli ; mode `--installer-module` / `--desinstaller-module` sans fenêtre ni instance unique.
- **Tests** : clés de test sans TPM (évite blocage CI sur `CngKey.Create`).

### Modifié

- Exe **1.7.1** ; APK reste **1.6.1**.

## [1.7.0] - 2026-12-11

### Ajouté

- **Module Windows intégré** : sources C++ sous `windows/module-deverrouillage/`, DLL embarquée dans `ProximitePC.exe` (version + SHA-256), installation / mise à jour / désinstallation en 1 clic (UAC) depuis Réglages — plus besoin de zip / Setup / scripts séparés.
- **Interface** : section « Déverrouillage Windows » unifiée (état Non installé / Mise à jour disponible / À jour, compte, diagnostic events.log, boutons Installer / Mettre à jour / Désinstaller).
- **CI** : compilation MSVC du provider C++ + harnais ; l’exe de test embarque la DLL.

### Corrigé

- **Autologon** : `dwDefault=NO_DEFAULT` tant que non prêt, latch `_autoLogonArmed` après `CredentialsChanged`, journal forcé de `GetCredentialCount` / `SetSelected` / `GetSerialization`, `deltaMs` via `%d` (wvsprintfW).

### Modifié

- Exe **1.7.0** ; APK reste **1.6.1** ; asset `ProximitePC-Deverrouillage.zip` plus nécessaire pour les nouvelles installs (l’historique 1.5.0 peut rester sur GitHub).

## [1.6.6] - 2026-12-11

### Corrigé

- **Déverrouillage** : après rescellement du mot de passe, le serveur de pipe recharge la nouvelle clé (synchro avec le module) ; rechargement aussi si `cle-pipe.dpapi` change ; arrêt à la révocation ; diagnostics sans secret.

### Modifié

- **Interface** : thème clair/sombre en interrupteur « Thème sombre » (accessible).
- **Simulation** : mode simulation et signal de démonstration entièrement retirés — l'appli est toujours en mode réel ; `ModeReel` n'est plus écrit dans `reglages.json`.
- Exe **1.6.6** ; APK reste **1.6.1** ; module Déverrouillage reste **1.5.0**.

## [1.6.5] - 2026-12-11

### Ajouté

- **Interface** : dialogues WPF stylisés (`StyledDialog`) — thème sombre, pastille colorée, boutons primaires ; remplacent tous les `MessageBox` natifs Windows.
- **CI** : job Android sans `setup-android` (SDK de l’image + `platforms;android-34` / `build-tools;34.0.0`) ; `release.yml` en `workflow_dispatch` uniquement (garde FR, publication locale documentée).

### Corrigé

- **Tests** : flush journal déterministe (sentinelle FIFO) ; test d’interblocage post-maj synchronisé (plus de flaky sous charge).

### Modifié

- Exe **1.6.5** ; APK reste **1.6.1** ; module Déverrouillage reste **1.5.0**.

## [1.6.4] - 2026-12-11

### Ajouté

- **Interface** : panneau de droite (réglages / options / déverrouillage / mises à jour) dépliable et repliable via le bouton **Réglages ◂ / ▸** ; préférence `PanneauReglagesReplie` dans `reglages.json` (défaut déplié) ; auto-dépliage si action requise (mot de passe, module, échec HKLM) sans écraser la préférence.

### Modifié

- Exe **1.6.4** ; APK reste **1.6.1** ; module Déverrouillage reste **1.5.0**.

## [1.6.3] - 2026-12-11

### Corrigé

- **Déverrouillage** : écriture du registre machine (HKLM) avec les seuls droits SetValue+QueryValues (ACL Setup) ; échec remonté clairement si la clé machine n'est pas mise à jour ; statut UI aligné sur le provider (HKLM prioritaire sur HKCU).
- **Veille** : à la reprise (PowerMode Resume ou trou de minuteur &gt; ~10 s), le silence de veille n'est plus compté — pas de faux verrouillage ; un vrai silence ≥ `PerduApresSec` après reprise verrouille toujours.
- **Interface** : libellés français courants sans coupure, panneau Déverrouillage simplifié (une ligne d'état, étape utile, paramètres avancés repliés), détails techniques repliés.

### Modifié

- Exe **1.6.3** ; APK reste **1.6.1** ; module Déverrouillage reste **1.5.0**.

## [1.6.2] - 2026-12-11

### Ajouté

- **Exe** : icône zone de notification (tray) — croix / réduction → continue en arrière-plan ; Quitter / fin de session Windows / auto-maj → arrêt propre ; balloon une fois par session.
- **Exe** : 2ᵉ instance signale la 1ʳᵉ (réaffiche la fenêtre) puis quitte silencieusement ; `--tray` / `--minimise` ; nouvelles inscriptions démarrage auto avec `--tray`.
- **Exe** : `ModeReel` dans `reglages.json` (défaut **true**, rétro-compatible) — mode réel par défaut et persisté ; bascule UI/tray sauvegardée immédiatement.

### Modifié

- Auto-maj : application automatique aussi en mode réel (persisté + garde-fou « PROCHE stable » au redémarrage).
- APK reste **1.6.1** ; module Déverrouillage reste **1.5.0**.

## [1.6.1] - 2026-12-10

### Corrigé

- **Android** : la scan response 1.6.0 plaçait PXK1 et la version sous le **même** company ID `0xFFFF`. `AdvertiseData` utilise un `SparseArray` indexé par company ID → le 2ᵉ `addManufacturerData` **écrasait** le PXK1 ; seule la version (4 o) partait. Le PC n’authentifiait plus aucune scan response → version APK jamais lue (« inconnue / non détectée »). Correctif : version sous `0xFFFE` (`COMPANY_ID_VERSION`) ; repli session PXK1 seul si `ADVERTISE_FAILED_DATA_TOO_LARGE`.
- **Exe** : lit la version sous `0xFFFE` ; accepte aussi les trames « version seule » (bug APK 1.6.0 déjà installée) si adresse récemment authentifiée + marque ±1 ; bouton **Vérifier** affiche l’âge de la dernière scan response version.

## [1.6.0] - 2026-12-10

### Ajouté

- **Android** : version APK (`versionCode`) dans la *scan response* (2ᵉ AD constructeur, PXK1 inchangé, ≤ 31 octets) ; affichage `versionName (versionCode)` dans l’appli.
- **Exe** : contrôle de version APK (installée vs `version.json`) dans le panneau Application Android, indicateur coloré, classe `ApkVersionStatus` testable.
- **Android** : permission `BLUETOOTH_CONNECT` + bouton « Activer le Bluetooth » (`ACTION_REQUEST_ENABLE`, repli réglages).

### Corrigé

- **Moteur** : signal faible intermittent (p75 &lt; Loin sur `ConfirmLoinSec`, trous autorisés) → décision LOIN ; silence ≥ `PerduApresSec` après PROCHE → LOIN (plus de RAZ / « Hésitant » sur trou). Voir `docs/calibrage.md`.
- **Actions** : verrouillage sur PERDU/silence après PROCHE stable (suppression des blocages « non authentifié » et « silence non concluant » pour ce cas) ; scanner en erreur toujours bloqué.
- **Auto-maj** : écrire l’accusé `--apres-maj` *avant* d’attendre le mutex (interblocage 1.4.0→1.5.0 / rollback). Voir `docs/mise-a-jour-auto.md`.
- **Tests** : pipe Déverrouillage isolé (plus de conflit avec exe live).

## [1.5.0] - 2026-12-10

### Ajouté

- **Exe** : panneau **Déverrouillage** (état, installer/désinstaller via UAC `runas`, autoriser mot de passe scellé, tester le scellement sans descellement, révoquer, case auto).
- Paquet module publié à part : `ProximitePC-Deverrouillage.zip` (+ minisig/SHA-256), extrait sous `%LOCALAPPDATA%\ProximitePC\deverrouillage-paquet\` — **non** embarqué dans l’exe (&lt; 100 Mo).
- Doc : [`docs/deverrouillage-interface.md`](docs/deverrouillage-interface.md).

### Corrigé

- Tests / harnais : journal `events.log` isolé (env `PROXIMITEPC_EVENTS_LOG` / mode harnais → temp), plus d’écriture forcée dans le vrai ProgramData.

## [1.4.0] - 2026-12-10

- 1.4.0 : cible GitHub figée par test

### Ajouté

- **Exe** : mise à jour automatique signée (`AutoUpdater`) — vérif. GitHub Releases au démarrage (~30 s) puis toutes les ~6 h (jitter) ; téléchargement borné + minisign obligatoire + SHA-256 ; remplacement sûr (`.old` + accusé `--apres-maj`) avec rollback si pas d’accusé ; anti-boucle 6 h / version ; mutex d’instance unique.
- **Mode réel** : jamais de redémarrage auto — télécharge/vérifie puis notifie « mise à jour prête, cliquer pour redémarrer » ; application seulement sur action utilisateur. Le mode réel n’est toujours pas persisté (redémarrage = simulation).
- **Réglage** `AutoUpdate` (défaut true, rétro-compatible) + case « Installer automatiquement les mises à jour signées ». Le bouton « Vérifier les mises à jour » applique aussi si AutoUpdate est actif.
- **Android** : vérification périodique légère (~12 h via tick BLE existant) ; notification canal « Mises à jour » avec lien APK/release (installation manuelle) ; une notif par version ; réglage on/off.

### Sécurité

- Hôtes GitHub uniquement, HTTPS, pas d’UAC, écritures limitées au dossier exe + `%LOCALAPPDATA%\ProximitePC\maj` ; dossier exe non inscriptible → auto-maj désactivée (notif une fois).

## [1.3.3] - 2026-12-10

### Corrigé

- Bandes du graphe RSSI : milieu transparent (plus d’ambre → brun sur fond sombre) ; zones proche/loin en vert/rouge d’état purs ≤ 6 % d’opacité (dictionnaires de thème).

## [1.3.2] - 2026-12-10

### Ajouté

- Option expérimentale « Déverrouillage automatique » (off par défaut) : Bridge pipe nommé + `NotifyProche` sur annonce PXK1 PROCHE authentifiée ; session verrouillée (WTS / heuristique). Fonctionne en simulation si Win+L manuel.
- Sources Bridge/Protocol/Seal embarquées sous `windows/ProximitePC.Deverrouillage/` (origine dépôt D, MIT).

## [1.3.1] - 2026-12-09

### Corrigé

- Faux LOIN après trou de réception (incident 22:23) : confirmation gelée/RAZ, min. 6 échantillons / 4,5 s, garde PROCHE récent 60 s.
- Sur veille moderne, plus d’extinction écran forcée (qui mettait tout le PC en veille et coupait le scan BLE) : LOIN = `LockWorkStation` uniquement ; hold alimentation scan en mode réel ; réveil sans commande MonitorPower.

### Ajouté

- Tests rejeu anti-faux-LOIN ; garde source anti-API veille ; `docs/test-verrouillage-sans-veille.md` + `tools/test-verrou-sans-sommeil.ps1` (manuel, ne pas lancer si présent).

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

- Réglages par défaut : `ApkUrl` dérivé de `GITHUB_OWNER` (valeur par défaut : `ekoenig10`).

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
