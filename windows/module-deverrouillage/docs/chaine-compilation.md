# Chaîne de compilation C++ (portable, espace utilisateur)

| Élément | Valeur |
|---------|--------|
| Outil | llvm-mingw 20251216 UCRT x86_64 (LLVM 21.1.8) |
| Source | https://github.com/mstorsjo/llvm-mingw/releases/download/20251216/llvm-mingw-20251216-ucrt-x86_64.zip |
| SHA-256 | `2d96a4b758f7f8deaec5065833fe025aa53cfc5f704d0524002510984da0ccf4` |
| Emplacement | `C:\Users\e.koenig\Outils-Dev\llvm-mingw-20251216-ucrt-x86_64\` |
| Script | `tools\build-cpp.ps1` |
| Flags | `-std=c++17 -O2 -static -static-libgcc -static-libstdc++` |
| Libs | bcrypt, crypt32, advapi32, ole32, oleaut32, ncrypt |

Pas d’installateur machine, pas de Visual Studio, pas de droits admin pour compiler.

En-têtes Credential Provider : sous-ensemble local `credentialprovider_min.h` (ABI x64 alignée docs Microsoft).

Sorties : `out\ProximiteDeverrouillageProvider.dll`, `out\ProviderHarness.exe`, `.sha256`.
