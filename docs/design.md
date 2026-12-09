# Tokens de design — Proximité PC

Référence versionnée des rôles de couleur et d’espacement (Fluent / Windows 11).
Les dictionnaires vivent dans `App.xaml` et `ThemeApplier.cs`.

## Couleurs (rôles)

| Rôle | Sombre | Clair | Usage |
|------|--------|-------|-------|
| `BgBrush` | `#1C1C1C` | `#F3F3F3` | Fond fenêtre |
| `PanelBrush` | `#2B2B2B` | `#FFFFFF` | Panneaux |
| `TextBrush` | `#F3F3F3` | `#1A1A1A` | Texte principal |
| `DimBrush` | `#C2C2C2` | `#5C5C5C` | Texte secondaire |
| `AccentBrush` | `#4CC2FF` | `#0067C0` | Accent |
| `GreenBrush` | `#3DDC84` | `#0F7B0F` | PROCHE |
| `AmberBrush` | `#FFB020` | `#9A6700` | HÉSITANT |
| `RedBrush` | `#FF6B6B` / `#C42B1C` | Danger / LOIN |

Bandes du graphe : vert / ambre / rouge vifs à ~8 % d’opacité (pas les teintes assombries du thème).

## Espacements et rayons

- Multiples de **4** px (marges 8 / 12 / 16 / 24).
- Rayons de contrôle : **4** (chips) / **8** (boutons).

## Typographie

- Famille : Segoe UI Variable / Segoe UI.
- Rôles : titre d’état (grand), métriques tabulaires, labels `Dim`, journal mono compact.
