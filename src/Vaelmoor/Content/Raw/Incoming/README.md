# Incoming External Assets

Drop external files here, then run from the repository root:

```bash
python3 tools/art_pipeline/ingest_assets.py
```

## Naming & Supported Keys

- File basename must equal an asset key in `src/Vaelmoor/Data/Assets/manifest.json`.
- Supported basename aliases:
  - `tile_camp_ground` -> `zone_camp_ground`
  - `tile_woods_ground` -> `zone_woods_ground`
  - `tile_swamp_ground` -> `zone_swamp_ground`
- Unmapped names or two files resolving to the same key are rejected before anything is written or removed.

## Formats

- Sprites/tiles: `.png`, `.jpg`, `.jpeg` (RGBA decode; output is a 128x128 PNG, or 256x256 for `boss_*`, 64x64 for `wpn_*`/`shd_*`).
- Sprites are chroma-keyed (`#FF00FF` within RGB distance 45 becomes transparent), quantized to `docs/assets/vaelmoor_palette.hex`, and nearest-neighbor resized. Ground tiles (`floor_*` / `*_ground`) are quantized within the palette's dark low-contrast range so actors stay readable.
- Audio: `.wav` matching `.wav` manifest entries (16-bit 44100 Hz mono output). Silence below -45 dBFS is trimmed; peaks are normalized to -3 dBFS for SFX and -14 dBFS for footsteps/ambient loops.
- Existing target assets are overwritten deterministically. Processed inputs are removed from this folder after a successful run; this README is kept.
