# Mise à jour automatique (exe 1.4.0+)

## Fonctionnement

1. Au démarrage (~30 s) puis toutes les ~6 h (jitter 0–30 min), l’exe interroge
   `GET https://api.github.com/repos/ekoenig10/proximite-pc/releases/latest` (sans jeton).
2. Si une version **strictement supérieure** est annoncée et que `AutoUpdate` est
   activé : téléchargement de `ProximitePC.exe` + `.minisig` (+ `.sha256` si présent)
   dans `%LOCALAPPDATA%\ProximitePC\maj` (ou `maj/` à côté de l’exe).
3. Vérifications : hôtes GitHub HTTPS, taille bornée, **minisign** (clé publique
   embarquée) puis SHA-256. Échec → fichier supprimé, notif d’erreur, pas de swap ;
   anti-boucle : au plus une tentative / version / 6 h.
4. **Application** (simulation **ou** mode réel depuis 1.6.2) : renomme l’exe
   courant en `ProximitePC.exe.old`, place le nouveau, le lance avec
   `--apres-maj <pidAncien>`. L’ancien attend un fichier accusé
   `demarre-<pid>.ok` (30 s). Accusé OK → l’ancien se ferme (libère le mutex ;
   `.old` conservé, une génération). Pas d’accusé → tue **uniquement** le nouveau
   pid, restaure `.old`, marque la version en échec (anti-boucle 6 h **sur cette
   version uniquement** — une version supérieure reste tentable).
5. **Mode réel** : désormais **persisté** (`ModeReel`) ; le nouveau processus
   repart en mode réel avec le garde-fou « PROCHE stable » → pas de verrouillage
   immédiat. `ApplyPendingIfAny` reste pour une maj déjà téléchargée (pending).

## Mutex et ordre d’accusé (1.6.0)

`Local\ProximitePC.SingleInstance` : une seule instance.

**Ordre obligatoire** dans le nouveau processus (`App.OnStartup` via
`AfterUpdateBootstrap`) :

1. Parser `--apres-maj <pid>`
2. Écrire immédiatement `demarre-<pid>.ok` (`WriteStartupAck`)
3. **Ensuite** attendre jusqu’à ~35 s que l’ancien libère le mutex

Écrire l’accusé seulement après le mutex (comportement ≤ 1.5.0) provoquait un
interblocage : l’ancien attend l’accusé 30 s pendant que le nouveau attend le
mutex 35 s → rollback.

## Android

Vérification légère ~12 h (réutilise le tick BLE / `UpdateChecker`) : notification
canal « Mises à jour » avec lien vers l’APK ou la page release. Aucune installation
automatique. Une notification par `versionCode`. Réglage on/off dans l’appli.

## Retour arrière manuel

Si une maj pose problème : fermer ProximitePC, renommer `ProximitePC.exe.old` en
`ProximitePC.exe` (dans le dossier de l’exe).
