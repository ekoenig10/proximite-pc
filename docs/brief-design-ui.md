# Brief design UI — Proximité PC (Expert en Design)

**Périmètre : interface uniquement (exe WPF + icônes Android). Aucune modification de la logique BLE, du moteur, des seuils par défaut ni du protocole PXK1.**
Verdict de départ : pas « IA marketing », mais « dashboard sombre générique / outil de debug ». L'icône est le point le plus faible.

## P0 — Hiérarchie et langage
- **En-tête** : un seul état en grand (pastille + PROCHE / HÉSITANT / LOIN / PERDU) avec une phrase claire dessous (« Téléphone à environ 1 m, signal stable »). Mode Simulation/Réel en interrupteur visible à droite. Retirer le badge de thème ; le choix du thème reste dans Apparence.
- **Sous le graphe**, seulement 3 chiffres : signal actuel (dBm), stabilité, temps avant verrouillage. Tout le reste (Hampel, Theil-Sen, PXK1, annonces, appareils, journal) va dans un volet repliable « Diagnostic », fermé par défaut.
- **Renommer** : « Seuil proche », « Seuil de sortie », « Seuil loin », « Considéré perdu après ». Les termes techniques passent en infobulle.
- **Graphe** : seuils en lignes fines, libellés à droite sans chevauchement (décaler si moins de 14 px d'écart), bandes à 6–8 % d'opacité maximum. Échelle Y auto qui garde les 3 seuils visibles (min = seuil loin − 5). Légende avec 2 séries par défaut (signal filtré, décision) ; brutes et rejets en option.

## P1 — Palette et thèmes
- Vert = PROCHE uniquement, ambre = HÉSITANT, rouge = LOIN/PERDU. Accent #0067C0 en clair, #4CC2FF en sombre (actions et liens). « Signal authentifié : oui » en texte normal avec une icône.
- **Sombre** : fond #1C1C1C ou Mica, surfaces #2B2B2B, bordure 1 px #3A3A3A, pas d'ombre.
- **Clair** : fond #F3F3F3, surfaces #FFFFFF, bordure #E5E5E5 ; plus de beige ni de menthe ; champs blancs à bordure grise.
- Contraste AA partout, y compris les libellés du graphe (4,5:1).

## P1 — Typographie
- Segoe UI Variable, corps 14 px, titres de section en casse normale 14 semibold (pas de petites capitales grises), état principal 28 semibold.
- Chiffres tabulaires (Typography.NumeralAlignment = Tabular), Cascadia Mono 12 px pour le journal seulement, unités en colonne fixe, champs alignés à droite.

## P2 — Densité et forme
- Grille 8 px, padding 16, 24 px entre les groupes. Deux panneaux séparés par des filets (au lieu de 6 cartes) : gauche (état, graphe, 3 chiffres) ; droit (Mode, Seuils, Appairage, Application).
- Contrôles Fluent natifs (WPF-UI ou équivalent : ToggleSwitch, NumberBox, Expander), coins 4 px. « Appliquer » en bouton principal, « Valeurs par défaut » en bouton secondaire discret.
- QR APK à 160 px avec un lien court « Ouvrir dans Drive » (ou GitHub), pas l'URL brute.

## P2 — Logo et icônes
- Un glyphe unique : cadenas à anse attachée et une seule onde courte, ou téléphone emboîté dans le cadenas. Grille 24 px, trait 2 px, glyphe blanc sur bleu profond #1E3A5F ou vert sapin #1F4D3A (pas de turquoise).
- Versions 16/20 px dessinées à part (sans trou de serrure, anse simplifiée), puis 32/48/256. Vérifier sur barre des tâches claire et sombre.
- Android : icône adaptative (glyphe dans la zone de sécurité 66 dp sur 108 dp, fond uni séparé, couche monochrome pour Android 13+) ; `ic_proxkey.xml` de notification en blanc pur, aligné sur le nouveau glyphe.

## Contrôle final (obligatoire)
- Captures de la fenêtre seule (DwmGetWindowAttribute + PrintWindow, jamais l'écran) des 4 états (PROCHE, HÉSITANT, LOIN, PERDU) en clair et en sombre, à 1024×640 et en plein écran.
- Aucun libellé de graphe qui se chevauche (vérifier à 1024×640).
- Planche d'icônes 16/20/32/48/256 sur fond clair et sombre.
- Tout dans un dossier `captures-design` (à côté de `docs`/dans `C:\Users\e.koenig\Desktop\Outils\ble-proximite\`), chemins listés dans le journal de tâche.
- Tests existants re-lancés ; aucun test moteur modifié ; version exe 1.2.1 (APK inchangé sauf icônes : si les icônes Android changent, APK 1.2.1 / versionCode 10201, même keystore, SHA-256 noté, **sans** rien envoyer en ligne).
- Contraintes inchangées : pas de mode réel, pas de publication GitHub, pas de secret, ne pas fermer la fenêtre NPU, ne pas tuer de processus Cursor.