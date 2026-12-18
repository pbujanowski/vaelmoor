# Vaelmoor — Style Bible & Environment Assets (Pack A1)

## 1. Repository Workflow
1. Drop all externally generated raw `.png` and `.wav` files into:
   `src/Vaelmoor/Content/Raw/Incoming/`
2. Run the ingestion script (`T10.9`):
   `python3 tools/art_pipeline/ingest_assets.py`
   - Strips `#FF00FF` background cleanly (`alpha = 0`).
   - Quantizes sprites to Vaelmoor's unified 32-color dark-fantasy palette.
   - Enforces exact dimensions (`64x64`, `128x128`, `256x256`) and moves files to `Sprites/`, `Tiles/`, and `Audio/`.

## 2. Master Style Bible (Append to EVERY Prompt)
- **Sprite Style Suffix:**
  `16-bit dark fantasy pixel art, grimdark gothic aesthetic, muted earthy palette of ash grey, peat brown, moss green and tarnished iron, crisp 1px dark outline, top-down 3/4 RPG perspective, clean pixel grid, no anti-aliasing, solid magenta background #FF00FF`
- **Tile Style Suffix (No Magenta Background):**
  `16-bit dark fantasy pixel art, grimdark gothic aesthetic, muted earthy palette of ash grey, peat brown, moss green and tarnished iron, seamless top-down RPG ground tile, clean pixel grid, no anti-aliasing, no borders`
- **Strict Rules:**
  - Generate all characters/enemies **empty-handed** (`no weapons in hands`).
  - Generate all weapons/shields pointing **straight up (12 o'clock)** on `64x64`.

## 3. Pack A1: Tiles & World Props (`Retro Diffusion`)
- `tile_camp_ground.png` (`128x128`, Tileset): `packed dark mud and worn cobblestones with sparse dead moss, ` + *[Tile Style Suffix]*
- `tile_woods_ground.png` (`128x128`, Tileset): `damp peat forest floor, fallen pine needles, twisted roots and dark lichen, ` + *[Tile Style Suffix]*
- `tile_swamp_ground.png` (`128x128`, Tileset): `stagnant murky black bog water puddles and wet ash mud, ` + *[Tile Style Suffix]*
- `prop_campfire_lit.png` (`128x128`, Sprite): `stone ring campfire with burning logs and warm amber flames, ` + *[Sprite Style Suffix]*
- `prop_campfire_unlit.png` (`128x128`, Sprite): `extinguished stone ring campfire with charred logs and grey ash, ` + *[Sprite Style Suffix]*
- `prop_dead_tree.png` (`128x128`, Sprite): `gnarled leafless dead oak tree with twisted grey bark, ` + *[Sprite Style Suffix]*
- `prop_ruin_pillar.png` (`128x128`, Sprite): `crumbling mossy gothic stone pillar ruin, ` + *[Sprite Style Suffix]*
- `prop_chest_closed.png` (`128x128`, Sprite): `iron-bound weathered oak treasure chest closed, ` + *[Sprite Style Suffix]*
- `prop_chest_open.png` (`128x128`, Sprite): `iron-bound weathered oak treasure chest open and empty, ` + *[Sprite Style Suffix]*
