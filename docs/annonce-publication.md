# Brouillon — annonce publique (LinkedIn / réseau)

*Ne pas publier tant qu’Enzo n’a pas validé le texte et le lien.*

---

J’ai publié Proximité PC, un petit outil que j’utilise au cabinet : mon téléphone (Android) signale sa présence au PC en Bluetooth chiffré, et Windows se verrouille quand je m’éloigne. Pas de déverrouillage automatique — Windows Hello s’en charge. L’idée était simple : ne pas laisser une session ouverte sur le bureau quand je sors de la pièce, sans coller un script opaque dans LogonUI.

Côté technique, c’est une appli Android qui émet une annonce BLE authentifiée (HMAC, compteur 30 s) et un exe Windows portable (.NET 8) qui filtre le RSSI, avec des garde-fous : pas de verrouillage si le signal n’est pas authentifié, si le téléphone n’a pas été vu proche de façon stable, ou s’il y a un doute. Les seuils se calibrent ; le mode réel est mémorisé (`ModeReel`, défaut actif depuis 1.6.2).

Limites assumées : le RSSI n’est pas une règle à mètre près (corps, poche, multipath), un relais BLE court peut retarder un verrouillage, et ce n’est pas un antivol. Code et builds sous licence MIT : `<lien du dépôt>`.

Si vous testez ou voyez un trou, les retours m’intéressent — surtout sur d’autres téléphones Android et d’autres contrôleurs Bluetooth PC.

---

(~180 mots)
