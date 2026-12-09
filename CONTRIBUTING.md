# Contribution

1. Fork / branche locale, un sujet par MR.
2. Tests :
   - Windows : `dotnet test windows/ProximitePC.Tests/ProximitePC.Tests.csproj -c Release`
   - Android : `cd android && ./gradlew test` (SDK Android requis)
3. Pas de secret dans le diff (clé d’appairage, HMAC, keystore, minisign privée, tokens).
4. Messages de commit en français, atomiques (style Conventional Commits : `feat:`, `fix:`, `docs:`, `ci:`…).
5. Android : même keystore de release ; ne jamais committer le `.jks` ni `local.properties`.
6. Un changement visible utilisateur → fichier dans `.changeset/` (assemblé dans `CHANGELOG.md` au tag).
7. Voir aussi `docs/architecture.md` et `docs/design.md`.

Signaler les bugs via les modèles d’issue. Sécurité : `SECURITY.md`.
