# Protocole de jeton de déverrouillage (pipe nommé)

Version **1**. Transport local uniquement. Aucun secret de session Windows dans le message.

## Rôles

| Rôle | Processus | Identité |
|------|-----------|----------|
| Émetteur | Exe Proximité PC (session utilisateur) | Utilisateur interactif |
| Consommateur | DLL fournisseur d’identifiants (LogonUI) | SYSTEM |

Le fournisseur **ne lit jamais** le BLE. Seul l’émetteur valide PXK1 (HMAC, compteur, anti-rejeu) puis émet un jeton.

## Pipe

- Nom : `\\.\pipe\ProximitePC-Deverrouillage-v1`
- Mode : message, duplex, 1 instance
- ACL : `SYSTEM` (lecture/écriture) + SID utilisateur propriétaire de la session (lecture/écriture) ; **pas** Everyone, **pas** Users
- Timeout lecture côté fournisseur : **250 ms** max (thread worker, jamais bloquer le thread COM LogonUI)

## Message binaire (endian little)

| Offset | Taille | Champ | Description |
|--------|--------|-------|-------------|
| 0 | 4 | `magic` | ASCII `PXDU` (0x55445850) |
| 4 | 2 | `version` | 1 |
| 6 | 2 | `flags` | bit0 = PROCHE obligatoire pour usage |
| 8 | 8 | `timestamp_unix_ms` | UTC ms depuis epoch |
| 16 | 16 | `nonce` | 16 octets CSPRNG |
| 32 | 4 | `state` | 1=PROCHE, 2=HESITANT, 3=LOIN |
| 36 | 4 | `key_id_prefix` | 4 premiers octets du keyId d’appairage (public) |
| 40 | 32 | `mac` | HMAC-SHA256 |

Taille totale : **72 octets**.

### Données signées

```
signed = magic ‖ version ‖ flags ‖ timestamp ‖ nonce ‖ state ‖ key_id_prefix
mac = HMAC-SHA256(K_pipe, signed)
```

`K_pipe` = **32 octets aléatoires** générés à la configuration (pas dérivés de la clé d’appairage — SYSTEM ne peut pas lire le DPAPI utilisateur).

Stockage :

| Copie | Chemin | Protection |
|-------|--------|------------|
| SYSTEM (DLL) | `%ProgramData%\ProximitePC\Deverrouillage\cle-pipe-system.bin` | RSA machine TPM + DPAPI LocalMachine, ACL SYSTEM+Admins |
| Exe (Bridge) | `%APPDATA%\ble-proximite\cle-pipe.dpapi` | DPAPI CurrentUser |

La clé d’appairage **n’apparaît jamais** dans le message ni dans `K_pipe`.

## Règles d’acceptation (consommateur)

1. `magic` + `version` exacts
2. `state == PROCHE` (1) et bit0 de `flags` positionné
3. `|now - timestamp| ≤ 2000 ms` (horloge locale)
4. `nonce` jamais vu (cache LRU 64 entrées, TTL 5 s) — sinon rejet anti-rejeu
5. `mac` valide en temps constant
6. Une acceptation **consomme** le nonce (usage unique)

Tout échec → **aucune tuile active / pas de GetSerialization** (repli silencieux).

## Mode appairage limité

- Désactivé par défaut
- Activation explicite en session déverrouillée, durée **120 s**, journalisée
- Hors fenêtre : l’émetteur n’écrit aucun jeton

## Hors scope de ce dépôt

L’intégration émetteur dans l’exe Proximité PC se fait dans `proximite-pc-depot` (autre tâche). Ici : types .NET partageables + faux serveur de test.
