# Sécurité — modèle de menace

## Ce que l’outil protège

- **Verrouillage de la session Windows** quand le téléphone appairé s’éloigne (RSSI + confirmation), pour limiter l’accès physique opportuniste au PC du cabinet.
- **Authentification des annonces BLE** (PXK1 / HMAC) : un appareil voisin ne peut pas facilement usurper le signal sans la clé d’appairage.
- **Pas de déverrouillage** : Windows Hello / l’utilisateur reste le seul moyen d’ouvrir la session. L’outil ne contourne pas l’écran de verrouillage.

## Ce que l’outil ne protège pas

| Menace | Réalité |
|---|---|
| Vol du téléphone appairé | L’attaquant émet des annonces valides → le PC peut rester « PROCHE » / ne pas verrouiller. |
| Relais / rejeu BLE ≤ ~90 s | Une annonce capturée reste dans la fenêtre compteur (−1/0/+1 × 30 s). Peut **empêcher** un verrouillage ; **n’ouvre jamais** la session. |
| Compromission du compte Windows | DPAPI Unprotect possible → clé lisible. |
| Attaquant déjà sur la session déverrouillée | Hors périmètre (l’outil agit quand on s’éloigne). |
| Exactitude distance RSSI | Corps, poche, multipath → pas une barrière cryptographique. |

## Principes d’implémentation

- Clé 32 o CSPRNG ; Android Keystore (non exportable) / DPAPI CurrentUser.
- Comparaison HMAC en temps constant ; anti-rejeu (compteur ≥ max accepté).
- Tag tronqué 10 o ; `keyId` public 4 o (non secret).
- Mode réel **jamais** persisté ; garde-fous (PROCHE stable ≥ 5 s, ≤ 1 verrouillage / 2 min, doute = pas d’action).
- Journaux : jamais clé / HMAC / QR `PXK1:`.
- MAJ : HTTPS, hôtes GitHub uniquement, redirections limitées, SHA-256, pas de rétrogradation, même certificat APK, action utilisateur.
- `allowBackup=false`, `FLAG_SECURE` appairage, composants non exportés sauf `BootReceiver` (BOOT).

Détail des constats : [`audit-securite.md`](audit-securite.md). Protocole : [`protocole-pxk1.md`](protocole-pxk1.md).
