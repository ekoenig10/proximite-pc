# Intégration dans l’exe Proximité PC

Option **désactivée par défaut**. À brancher dans `proximite-pc-depot` (autre tâche) via le package `ProximiteDeverrouillage.Bridge`.

## Prérequis

1. L’utilisateur a activé le déverrouillage via `Proximite-Deverrouillage-Config` (consentement + mot de passe scellé).
2. Fichier `%APPDATA%\ble-proximite\cle-pipe.dpapi` présent (créé à la config).
3. Case / setting « Déverrouillage automatique (expérimental) » = off par défaut.

## Code à ajouter (~15 lignes)

```csharp
// using ProximiteDeverrouillage.Bridge;
// Champ d'instance :
private UnlockPipeServer? _unlockPipe;

// Au démarrage (si option expérimentale cochée) :
if (settings.DeverrouillageAutomatiqueExperimental)
{
    try
    {
        _unlockPipe = UnlockPipeServer.FromUserSealedKey();
        _unlockPipe.Start();
    }
    catch
    {
        // Clé absente / option inactive → ignorer silencieusement
    }
}

// Quand une annonce PXK1 authentifiée PROCHE vient d'être acceptée :
_unlockPipe?.NotifyProche(annonce.TimestampUtc);

// À l'arrêt :
if (_unlockPipe is not null)
    await _unlockPipe.DisposeAsync();
```

## Contrat

| Entrée | Effet |
|--------|--------|
| `NotifyProche(ts)` avec `ts` frais (≤ 2 s) + session verrouillée | Jeton HMAC prêt pour le prochain client pipe (LogonUI) |
| Session non verrouillée | Aucun jeton |
| Annonce périmée / LOIN | Ne pas appeler `NotifyProche` |

Ne jamais dériver la clé de pipe depuis la clé d’appairage (DPAPI utilisateur illisible sous SYSTEM).
