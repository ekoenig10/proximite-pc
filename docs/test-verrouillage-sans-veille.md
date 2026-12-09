# Preuve : verrouillage sans veille moderne

## Contexte

Sur un PC Windows en veille moderne S0 uniquement, l’ancienne commande MonitorPower (`WM_SYSCOMMAND` / `0xF170` = 2) déclenchait un événement Kernel-Power **506** et mettait tout le PC en veille → le scan BLE s’arrêtait.

Depuis 1.3.1, au LOIN l’appli appelle **uniquement** `LockWorkStation`. Windows éteint l’écran selon ses propres délais d’alimentation (ne pas les modifier pour ce test).

## Prérequis

- Session utilisable ; l’utilisateur **doit être absent** pendant ≥ 90 s (LogonUI).
- Journal de l’appli en niveau **Détaillé**.
- Ne **pas** activer le mode réel via ce script : le script appelle `LockWorkStation` directement.
- Ne pas lancer le script pendant une session de travail active sans accord.

## Script

```powershell
pwsh -File tools\test-verrou-sans-sommeil.ps1
```

Le script :

1. Note l’heure de début (`t0`).
2. Appelle `user32!LockWorkStation`.
3. Attend ≥ 90 s en vérifiant que LogonUI est présent.
4. Relit le journal Système (Kernel-Power 506 / 507 / 566) entre `t0` et maintenant.
5. Optionnel : si un fichier journal appli est fourni (`-AppLog`), cherche des lignes `[ble]` pendant la fenêtre.

## Critères de succès

| Critère | Attendu |
|---------|---------|
| Kernel-Power **506** pendant le verrouillage | **Aucun** |
| Session verrouillée ≥ 90 s | LogonUI présent |
| Annonces BLE (journal appli Détaillé, `[ble]`) | Continuent d’arriver si l’appli tourne en mode réel avec hold alimentation |

## Critère d’échec typique (régression)

Des 506 « veille moderne, motif … MonitorPower » pendant la fenêtre = réintroduction d’une extinction écran forcée.
