# Déverrouillage — parcours dans l’exe (1.5.0)

Option **désactivée par défaut**. Le gros paquet module n’est **pas** embarqué dans `ProximitePC.exe` (limite auto-maj ~100 Mo).

## Prérequis

- Compte Enzo **non admin** : l’UAC demandera un **autre** compte administrateur (normal).
- Téléphone appairé et annonces PXK1 authentifiées.
- Mode simulation OK : Win+L manuel pour tester le pipe.

## Étapes (Enzo)

1. Ouvrir **ProximitePC** (pas l’exe du Bureau tant que vous n’avez pas remplacé volontairement).
2. Panneau de droite → section **Déverrouillage**.
3. **Installer le module** :
   - Si `paquet\` local (dépôt module) est présent et SHA-256 OK → utilisé tel quel.
   - Sinon téléchargement GitHub Releases de `ProximitePC-Deverrouillage.zip` + `.minisig` + `.sha256`, extraction sous `%LOCALAPPDATA%\ProximitePC\deverrouillage-paquet\1.5.0\`.
   - Puis UAC → script `Installer-Deverrouillage` (partie machine : DLL, COM, clé RSA, ACL).
4. **Autoriser / mettre à jour le mot de passe** (session Enzo, **non élevée**) :
   - Cocher le consentement.
   - Saisir le mot de passe Windows dans la PasswordBox.
   - Valider → scellement (publique machine + DPAPI) + clé pipe user/system.
5. Cocher **Déverrouillage automatique** (actif seulement si module + blob + clé pipe prêts).
6. Verrouiller (Win+L), rapprocher le téléphone → « Prêt à déverrouiller » si PROCHE authentifié récent.

## Autres actions

| Bouton | Effet |
|--------|--------|
| Tester le scellement | Présence / taille blob + clé publique + clé pipe — **ne descelle pas** |
| Révoquer | Efface blob + clé pipe utilisateur (ce que la session peut effacer) |
| Désinstaller | UAC → `Desinstaller-Deverrouillage.ps1 -Oui` |

## Indicateurs

- Proximité : état FSM + RSSI filtré.
- **Prêt à déverrouiller** = module installé **et** blob **et** clé pipe **et** option cochée **et** téléphone PROCHE authentifié récent. Sinon la liste « manque : … » précise le trou.

## Fichiers release à signer (Enzo)

- `ProximitePC.exe` (+ `.minisig` / `.sha256`)
- `ProximitePC-Deverrouillage.zip` (+ `.minisig` commentaire `ProximitePC-Deverrouillage.zip 1.5.0` / `.sha256`)

Construction zip module (sans signature) : `proximite-pc-deverrouillage\tools\build-release-zip.ps1`.
