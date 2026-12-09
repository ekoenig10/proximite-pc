# Calibrage RSSI

## Contexte radio (littérature)

- Les canaux d’annonce BLE 37/38/39 n’ont pas le même path-loss ni le même bruit ; le corps atténue fortement (shadowing unilatéral).
- Modèle usuel : log-distance path loss + terme gaussien ; filtres median / Kalman 1D / Hampel pour le bruit.
- Sur ce projet, Windows ne sépare pas les canaux : on traite une seule série RSSI.

## Algorithme v1.1

1. **Hampel** sur la fenêtre (présence) : rejette les creux isolés (> 3 MAD) avant le **quantile haut p75**
2. **Quantile bas p45** sur les mesures brutes pour la décision LOIN (ne pas Hampel-er un vrai départ)
3. **Tendance** : (médiane 0–2,5 s − médiane 2,5–7,5 s) / 5 → si ≤ −1,5 dB/s, confirmation LOIN raccourcie (3 s au lieu de 5)
4. Seuils par défaut (à recalibrer après passage en TX_HIGH / 250 ms) : entrée −66, sortie −70, LOIN −80

## Assistant PC

Collé → assis → debout 1 m → 2 m (~20 s chacun) :

- Entrée PROCHE ≈ p25 « assis »
- LOIN ≈ milieu entre p10 « assis » et p90 « 1 m »

## Replay CSV (annonces authentifiées ~18:15–18:37, cadence ~1,5 s)

| Métrique | Avant (médiane 6 s) | Après (v1.1) |
|---|---:|---:|
| LOIN faux assis (épisodes) | 4 | 2 |
| Bascules PROCHE↔HÉSITANT | 94 | 63 |
| Délai LOIN 18:32:46 | 11,6 s | 12,1 s |
| Délai LOIN 18:33:10 | 13,1 s | — |
| Délai LOIN 18:36:26 | — | 13,6 s |

Objectif « 0 LOIN assis + départ ≤ 8 s » **non atteint** sur ces traces espacées (1 annonce / ~1,5 s). L’APK 1.1 (250 ms, TX HIGH) doit fournir assez d’échantillons ; **rejouer le calibrage personnel** ensuite.
