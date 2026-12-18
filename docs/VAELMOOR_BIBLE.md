# VAELMOOR — CANONICAL STYLE & EXPANSION BIBLE

## 1. World & Narrative Tone
- **Genre:** Grimdark low-fantasy action RPG (inspirations: *Blasphemous*, *Darkest Dungeon*, *Gothic*).
- **Themes:** Ash, peat bogs, rusted iron, bone relics, quiet decay, desperate survival.
- **Forbidden:** High-fantasy tropes (elves, glowing magic crystals, neon colors, clean heroic armor, comedic relief).
- **Naming Convention:** Grounded, bleak, archaic (e.g., *Warden*, *Mire Crawler*, *Rot Warden*, *Tarnished Blade*).

## 2. Visual Art Rules (Pixel Art)
- **Master Palette:** `docs/assets/vaelmoor_palette.hex` (32 colors, enforced via `tools/art_pipeline/ingest_assets.py`).
- **Dimensions:** Ground tiles `128x128` (world `64x64`), Characters/NPCs/Enemies `128x128` (`_down`, `_up`, `_side`), Bosses `256x256`, Handheld weapons/shields `64x64` (pointing straight up).
- **Sprite Prompt Suffix:** `16-bit dark fantasy pixel art, grimdark gothic aesthetic, muted earthy palette of ash grey, peat brown, moss green and tarnished iron, crisp 1px dark outline, top-down 3/4 RPG perspective, clean pixel grid, no anti-aliasing, solid magenta background #FF00FF`
- **Tile Prompt Suffix:** `16-bit dark fantasy pixel art, grimdark gothic aesthetic, muted earthy palette of ash grey, peat brown, moss green and tarnished iron, seamless top-down RPG ground tile, clean pixel grid, no anti-aliasing, no borders`

## 3. Audio Rules
- **Tone:** Dry, close-up, organic foley; sparse low-register dark ambient (cello drones, cold wind, crackling embers).
- **Levels:** Combat/UI SFX normalized to `-3 dBFS`; Footsteps and Ambient loops normalized to `-14 dBFS`.

## 4. Expansion Checklist (Per New Biome / Content Pack)
1. Define biome/enemy/quest entries in `src/Vaelmoor/Data/**/*.json` + localization keys in `en.json` & `pl.json`.
2. Register new asset keys in `Data/Assets/manifest.json`.
3. Generate raw assets using suffixes above -> drop in `Content/Raw/Incoming/` -> run `python3 tools/art_pipeline/ingest_assets.py`.
4. Verify with `dotnet test Vaelmoor.sln --nologo -v q`.
