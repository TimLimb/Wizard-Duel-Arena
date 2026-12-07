# Wizard Duel Arena

*Chess with fireballs.* A turn-based 1v1 spell duel on a 16×16 arena against a rival wizard who thinks ahead. CS 481 final project (beta build).

**▶ Play the beta in your browser:** https://timlimb.github.io/Wizard-Duel-Arena/

## How to play

Each turn you act, the rival wizard acts, then every imp acts. Both wizards gain +1 mana per turn (max 6).

| Action | Cost | Effect |
|---|---|---|
| Move (click a green tile) | free | Step one tile in any of 8 directions |
| **[1] Fireball** | 2 mana | Hits the first thing in a straight line: 3 damage to a wizard, 2 to an imp, smashes a wall |
| **[2] Stone Wall** | 1 mana | A wall within 2 tiles; lasts 3 turns, blocks fireballs and paths |
| **[3] Blink** | 2 mana | Teleport up to 3 tiles |
| **[4] Summon Imp** | 3 mana | A 3 HP imp that hunts the rival (1 dmg), max 2 |
| **[Space] Wait** | — | Skip your action |

Right-click or Esc cancels a spell; Esc pauses. **Red tiles** are the rival's fireball lines for next turn ([D] toggles them), and hovering over a spell, wizard, imp or wall shows details. Win by bringing the rival to 0 HP, or have more HP when turn 60 ends.

**Levels:** Apprentice (searches 1 ply, blunders often), Adept (3 plies), Archmage (5 plies, never blunders).

## AI

- **Rival wizard:** alpha-beta minimax with iterative deepening and a 0.9 s time cap. Static evaluator weighs HP, mana, imps, and open fireball lines; an open line for the side about to act counts as nearly a sure hit. Average branching factor ≈ 36. The in-game "Rival's mind" panel shows depth reached, positions searched, think time and evaluation for every move.
- **Imps:** a finite state machine (Seek → Attack → Flee, Seek ↔ Guard) with 8-way A* pathfinding that treats enemy fireball lines as costly.

## Project layout

- `Assets/Scripts/WizardDuel/` — all game code (`GameBootstrap` builds the scene at runtime; `BoardState`, `MinimaxAI`, `ImpBrain`, `Pathfinder`, `AudioManager`, `SpriteAnim`)
- `Assets/Scripts/Editor/PixelArtImporter.cs` — imports character sheets and tiles as crisp, uncompressed pixel art
- `Assets/Resources/` — sprites (`Sprites/Anim`), sound effects (`Audio`) and fonts (`Fonts`), loaded at runtime
- `Assets/Scenes/SampleScene.unity` — the single scene
- `docs/` — the WebGL build served by GitHub Pages

Built with Unity 6 (6000.5).

## Credits

- Character art: Wizard Pack and Evil Wizard by LuizMelo (CC0); imp sprite sheet from itch.io
- Tiles, fonts and sound effects: [Kenney](https://kenney.nl) (CC0) — Tiny Dungeon, Kenney Fonts, RPG Audio, Impact Sounds, Interface Sounds
- Music and the fireball sound are synthesized in code
