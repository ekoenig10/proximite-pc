# Politique de sécurité

## Périmètre

Proximité PC (APK Android + exe Windows) : protocole PXK1, stockage de clé, vérificateur HMAC, mises à jour, journaux.

Hors périmètre : le stack Bluetooth du système d’exploitation, Windows Hello, les appareils non appairés, les builds non signées avec le certificat de release.

## Signalement

Signaler via les GitHub Security Advisories du dépôt (onglet Security → Report a vulnerability) : https://github.com/ekoenig10/proximite-pc/security/advisories/new

Ne pas ouvrir d’issue publique avec une clé, un HMAC, un keystore ou un dump de session d’appairage.

## Délai de réponse

Objectif réaliste : accusé de réception sous **7 jours**, évaluation initiale sous **30 jours**. Pas de programme de bug bounty.

## Versions supportées

La dernière release taguée `v*` est la référence. Les correctifs de sécurité partent de cette branche.
