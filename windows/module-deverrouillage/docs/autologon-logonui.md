# Autologon LogonUI (Win11)

## Comportement attendu

1. Le provider reçoit `Advise` puis poll le pipe.
2. Jeton valide + mot de passe descellé → `_autoLogonArmed` + `CredentialsChanged`.
3. LogonUI rappelle **GetCredentialCount** avec `bAutoLogon=TRUE` et `dwDefault=0`.
4. Puis **SetSelected(pbAutoLogon=TRUE)** puis **GetSerialization**.

En CPUS_LOGON (souvent utilisé par Windows 11 même pour le déverrouillage) : sérialisation `KerbInteractiveLogon`.
En CPUS_UNLOCK_WORKSTATION : `KerbWorkstationUnlockLogon`.

## Rideau de l'écran de verrouillage

Sur certaines builds Windows 11, LogonUI n'appelle `GetSerialization` qu'après que le rideau (swipe / touche) a été levé, même si la tuile est prête et `bAutoLogon=TRUE`. L'appli ProximitePC réveille déjà l'écran au passage PROCHE. **Aucun contournement sale** (pas d'injection d'input) : documenter seulement.

## Journal

`GetCredentialCount`, `SetSelected` et `GetSerialization` sont toujours journalisés (`force=true`, pas de rate-limit).
`deltaMs` utilise `%d` (wvsprintfW ne gère pas `%lld`).
