# Calibrage RSSI

Réception / dédoublonnage advertising↔scan response (APK 1.2+) : voir [`reception.md`](reception.md).

## Contexte radio (littérature)

- Les canaux d’annonce BLE 37/38/39 n’ont pas le même path-loss ni le même bruit ; le corps atténue fortement (shadowing unilatéral).
- Modèle usuel : log-distance path loss + terme gaussien ; filtres median / Kalman 1D / Hampel pour le bruit.
- Sur ce projet, Windows ne sépare pas les canaux : on traite une seule série RSSI.

## Algorithme v1.1

1. **Hampel** sur la fenêtre (présence) : rejette les creux isolés (> 3 MAD) avant le **quantile haut p75**
2. **Quantile bas p45** sur les mesures brutes pour la décision LOIN (ne pas Hampel-er un vrai départ)
3. **Tendance** : (médiane 0–2,5 s − médiane 2,5–7,5 s) / 5 → si ≤ −1,5 dB/s, confirmation LOIN raccourcie
4. **Règle métier (1.1.1)** : tout ce qui est à **2 m ou moins = PROCHE** (jamais de verrouillage). LOIN seulement **au-delà d’environ 5 m**, confirmé.
5. Seuils par défaut prudents (sans mesures 5 m / 10 m) : entrée **−72**, sortie **−78**, LOIN **−88**, confirmation **8 s** / tendance **5 s**.

## Algorithme v1.3.1 (anti-faux-LOIN) — historique

Paramètres **avant** (incident 09/12/2026 22:23) → **après 1.3.1** :

| Paramètre | Avant | Après 1.3.1 |
|-----------|------:|------:|
| Entrée / sortie / LOIN (dBm) | −72 / −78 / −88 | inchangé |
| Min. échantillons LOIN | aucun | **≥ 6** / **≥ 4,5 s**, aucun trou **> 1,5 s** |
| Trou de réception | comptait comme « sous LOIN » | **jamais LOIN** ; confirmation RAZ |
| Action LOIN | Lock + MonitorPower off | **LockWorkStation seul** |

## Algorithme v1.6.0 (accord 10/12 : loin OU silence = verrouillage)

Seuils dBm **inchangés** (−72 / −78 / −88). Seule la **logique** de décision change.

| Règle | Comportement |
|-------|----------------|
| Fenêtre LOIN | **Glissante `ConfirmLoinSec`** : p75 des annonces **authentifiées** reçues (Hampel). Les trous ne comptent pas d’échantillons et **ne remettent pas** le timer à zéro. |
| Signal faible intermittent | Si p75 &lt; seuil `Loin` pendant ≥ `ConfirmLoinSec` (raccourci si tendance descendante) → décision **LOIN**. Pas d’exigence de régularité / couverture minimale. |
| Silence | Aucune annonce authentifiée depuis `PerduApresSec` (8 s) → état **PERDU** + décision **LOIN** si le téléphone a déjà été vu **PROCHE** (`_lastProcheT`). Sinon Hésitant (démarrage sans téléphone). |
| Retour PROCHE | p75 fenêtre affichage ≥ `EntreeProche`, ou **1** annonce ≥ entrée si déjà en décision LOIN. Hystérésis : un signal entre `Loin` et `SortieProche` ne repasse pas PROCHE. |
| Actions | Après PROCHE stable ≥ 5 s (`_seenClose`) : verrouillage en mode réel. Silence PERDU : le drapeau Runtime `authenticated=false` **ne bloque plus**. Scanner BLE en erreur : **toujours** bloqué (panne PC). |

Rejeu 10/12 16:34 (médiane ≈ −92, trous jusqu’à 6,8 s) → LOIN ; silence BT coupé → LOIN + LockWorkStation ; assis / collé → pas de LOIN.

## Assistant PC (1.1.1)

Collé → **2 m** → **5 m** → **10 m** (~20 s chacun) :

- Entrée PROCHE ≈ p10 « 2 m » (même les creux à 2 m restent PROCHE)
- Sortie ≈ entrée − 5 dB
- LOIN ≈ milieu entre p10 « 2 m » et p90 « 5 m », plafonné à ≤ −82 dBm et sortie − 8 dB

### Incident 09/12/2026 ~19:36 (mode réel)

L’ancien assistant (collé / assis / 1 m / 2 m) a proposé **LOIN −71** (entrée −64, sortie −68). Téléphone collé : creux RSSI typiques −70…−74 → faux LOIN et verrouillages en boucle (19:36:52, 19:37:08, 19:37:51). Correctif : nouveaux seuils + garde-fous (PROCHE stable ≥ 5 s, ≤ 1 verrouillage / 2 min, doute = pas d’action).

## Garde-fous actions

- Mode réel **persisté** (`ModeReel` dans `reglages.json`, défaut true depuis 1.6.2) ; garde-fou `_seenClose` inchangé au démarrage.
- Pas de verrouillage si scanner en erreur, ou PROCHE pas encore stable 5 s (`_seenClose`).
- Silence (PERDU) après PROCHE stable → verrouillage autorisé (plus de blocage « doute non authentifié » / « silence non concluant »).
- Signal LOIN avec état non-PERDU et non authentifié → toujours bloqué (doute).
- Après un verrouillage : il faut à nouveau un PROCHE stable ; cooldown 120 s.

## Replay CSV (annonces authentifiées ~18:15–18:37, cadence ~1,5 s)

| Métrique | Avant (médiane 6 s) | Après (v1.1) |
|---|---:|---:|
| LOIN faux assis (épisodes) | 4 | 2 |
| Bascules PROCHE↔HÉSITANT | 94 | 63 |
| Délai LOIN 18:32:46 | 11,6 s | 12,1 s |
| Délai LOIN 18:33:10 | 13,1 s | — |
| Délai LOIN 18:36:26 | — | 13,6 s |

Objectif « 0 LOIN assis + départ ≤ 8 s » **non atteint** sur ces traces espacées. Avec APK 1.1 (250 ms) + seuils 1.1.1, rejouer le calibrage collé / 2 m / 5 m / 10 m.
