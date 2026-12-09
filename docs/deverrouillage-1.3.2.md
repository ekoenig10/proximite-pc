# Déverrouillage automatique — exe 1.3.2

Option **Déverrouillage automatique (expérimental)** : **off** par défaut.

## Simulation

Le mode simulation ne verrouille pas. Pour tester demain sans mode réel : Win+L manuellement pendant que l’exe tourne ; une annonce PXK1 PROCHE authentifiée déclenche `NotifyProche` et le pipe peut émettre un jeton si la session est verrouillée.

## Prérequis

1. Paquet D installé + consentement (crée `%APPDATA%\ble-proximite\cle-pipe.dpapi`).
2. Case expérimentale cochée dans Réglages.
3. Publish : `windows\publish\ProximitePC.exe` (ne remplace pas le Bureau tant qu’Enzo ne le fait pas).

## Sources

`windows\ProximitePC.Deverrouillage\` — copie MIT depuis `proximite-pc-deverrouillage` (voir ORIGINE.md).
