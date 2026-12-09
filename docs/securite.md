# Sécurité

## Principes

- La clé d’appairage n’est jamais journalisée, affichée par défaut, ni écrite en clair
- Pas de déverrouillage automatique (Windows Hello uniquement)
- Mode réel off par défaut ; confirmation explicite pour l’activer
- Garde-fous : pas de verrouillage si jamais vu PROCHE, si PERDU, si scanner en erreur
- `allowBackup=false`, `FLAG_SECURE` sur l’écran d’appairage Android
- Keystore Android / DPAPI Windows pour la clé

## Réseau

- Android : `INTERNET` seulement pour `version.json` + téléchargement APK (SHA-256 vérifié avant install PackageInstaller)
- Aucune télémétrie
- Pas de serveur HTTP local côté PC (HttpListener / URL ACL admin sur profil domaine)

## Mises à jour

- APK : même certificat de signature → mise à jour sans désinstaller
- Exe : propose le téléchargement GitHub Releases, n’installe rien tout seul
