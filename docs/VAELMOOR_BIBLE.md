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

## 5. Phase 12 Character Silhouette & Customization Rules
- **Grounded grimdark design language:** all player silhouettes are practical, weathered adventurers. Armour and clothing are layered for survival (mail, gambeson, leather, cloaks, scarves, satchels), not for display. **No sexualized armour, bare-midriff cheesecake, exaggerated anatomy, or pin-up poses** for any gender; female and male builds are distinguished through believable proportion and equipment cuts.
- **Readable gender cues at 64px:** both builds must stay recognisable when a `128x128` sprite is displayed at `64x64` world size. Male silhouettes use broader shoulders/upper torso, a straighter waist-to-hip line and a heavier jaw/beard; female silhouettes use narrower shoulders and waist, a clear waist-to-hip skirt/cloak flare, visible tied hair or braids, and the same practical armour coverage. Cues must survive helmet, hood and hat headgear (face opening, hair edge, jaw/beard, torso cut).
- **Class identity:** Vanguard reads as a broad armoured shield-bearer, Stalker as a compact hooded dagger fighter, and WitchHunter as a hat/coat-and-crossbow marksman. Equipment and stance reinforce the class without relying on colour alone.
- **Palette & layering:** use only the 32-colour master palette (`docs/assets/vaelmoor_palette.hex`); sprites keep hard `0/255` binary alpha, a `1–2 px` `#121016` outline, **84–96 px** body height, foot anchor **y ≈ 108**, and body centroid **x ≈ 64** on `128x128`. Head/face/hair/beard details must sit above the body layers and remain visible under every headgear variant; no clipping, floating accessories or palette-only preset swaps.
- **Eight-preset distinctness:** every class × gender has 8 presets that differ in pixel content, silhouette mask (cuts, accessories, hair/headgear accents) and palette usage. A preset may not be a duplicate or a colour-swap-only copy of another.
- **Automated gates & contact sheet:** `CharacterSilhouetteTests` enforces gender silhouette metrics, preset distinctness, head/face/hair/beard readability and 64px downscale readability. Regenerate the human review sheet from the repository root with:
  `python3 tools/art_pipeline/generate_character_contact_sheet.py`
  It deterministically writes `docs/assets/review/phase12_character_presets.png` (all class × gender × preset × direction cells on ash/moss swatches, palette strips, and a 64x64 world-size preview strip). Commit the regenerated sheet with any character-art change and complete `docs/CHARACTER_ART_REVIEW.md` before merging.
