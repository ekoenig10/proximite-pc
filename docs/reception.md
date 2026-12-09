# Réception BLE et dédoublonnage (1.2)

## Problème

Depuis l’APK **1.2.0**, le téléphone émet toutes les **~100 ms** le même payload PXK1 en **advertising** et en **scan response** (legacy scannable). Le stack Windows livre souvent les deux comme deux événements distincts, à quelques millisecondes d’écart, avec le **même compteur** (le compteur PXK1 ne change que toutes les **30 s**).

Conséquences si on injecte tout dans les filtres :

- le taux « annonces/s » est artificiellement doublé ;
- Hampel / p75 / p45 / pente voient deux échantillons quasi identiques par événement radio.

Un dédoublonnage naïf « une seule fois par compteur » serait pire : sur 30 s à 10 Hz, on ne garderait qu’**une** mesure RSSI.

## Règle retenue (écart ≥ 40 ms)

Après authentification HMAC, pour un couple `(keyId[4], compteur)` :

| Cas | Traitement |
|---|---|
| Même `(keyId, compteur)` à **&lt; 40 ms** de la précédente acceptée | **Doublon ignoré** pour taux + filtres |
| Même `(keyId, compteur)` à **≥ 40 ms** | **Unique** : nouvelle mesure RSSI |
| Compteur ou keyId différent | Toujours unique |

Constante : `AdvertisementDeduper.GapMs = 40`. Rétention d’état : 2 s.

Justification du seuil :

- advertising + scan response du même événement arrivent typiquement en **&lt; 20 ms** ;
- l’intervalle d’émission Android 1.2 est **~100 ms** → une vraie annonce suivante reste au-delà de 40 ms ;
- marge : 40 ms est sous la moitié de 100 ms, au-dessus du jitter radio local.

On conserve aussi le drapeau `IsScanResponse` (WinRT) pour le journal debug ; le critère décisif reste l’écart temporel (robuste si le type n’est pas renseigné).

## Signal vu vs taux / filtres

| Compteur | Alimenté par |
|---|---|
| « Signal vu » / silence / PERDU / `authenticated` | **Toute** annonce authentifiée (y compris doublon) |
| Taux affiché / Hampel / p75 / p45 / pente / fenêtre | Annonces **uniques** seulement |
| Rejeu hostile (`compteur < maxAccepté`) | `PxkVerifier` — inchangé ; un doublon n’est **pas** un rejeu |

## Mesure avant / après

Mode : `ProximitePC.exe --measure-rate 60 --measure-out <fichier> --quit-after-capture`  
(lance une **autre** instance ; ne remplace pas celle déjà ouverte).

Champs rapportés : `authentifiees`, `uniques`, `doublons_ignores`, `filtres_echantillons`, payloads `0xFFFF`, BLE brutes.

| Session | Contexte | auth/s | uniques/s | doublons/s | filtres |
|---|---|---:|---:|---:|---:|
| Avant (1.1.3) | `captures-1.1.3/rate-apres.txt` | 0,55 | = auth | ~0 | = auth |
| Après (exe 1.2.0, dédoublonnage) | `rate-1.2.0-dedup.txt`, 60 s, 2026-12-09 | **0,65** | **0,65** | **0,00** | 39 |

**Lecture :** sur cette session, `doublons_ignores=0` — le téléphone n’envoyait probablement **pas encore** le couple advertising + scan response de l’APK 1.2.0 (taux ~0,65/s proche de 1.1.3). Le dédoublonnage est actif et testé unitairement (10 ms → ignore, 100 ms → garde) ; une remesure après installation de l’APK 1.2.0 doit faire apparaître un ratio doublons ≈ auth si Windows livre bien les deux.

## Tests

Voir `AdvertisementDeduperTests` : doublon 10 ms, conservation 100 ms, compteurs/keyId distincts, extraction depuis payload.
