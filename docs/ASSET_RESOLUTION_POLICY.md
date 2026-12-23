# Asset Resolution Policy (T13.2)

Canonical rule: **2 source pixels per world unit** (`2 px/u`).

```
texture_px = world_frame_u * 2      (per axis)
world_frame_u = texture_px / 2
```

The single source of truth in code is `AssetResolution` (`src/Vaelmoor/Services/AssetResolution.cs`),
mirrored by the `resolution` block of `src/Vaelmoor/Data/Assets/manifest.json`.
`RenderSystem` (`TexturePixelSize`, `WorldTileSize`, `BossTexturePixelSize`, `WeaponTexturePixelSize`,
`WeaponWorldSize`, `ShieldWorldSize`) derives its constants from it.

## Rules

1. **Density is fixed, footprint is authored.** A sprite is drawn at the pixel grid only when its canvas
   is exactly `world_frame * 2`. Never raise canvas size alone: a larger canvas needs a matching
   world-frame or display-scale decision. Fake "HD" upscales are forbidden.
2. **Sprite sheets** keep square cells; the density rule applies to one cell, never to the whole strip.
3. **No runtime downsampling.** A 128 px canvas must never be squeezed into a 16 u footprint; author the
   small category at its own canvas instead (`loot_drop` = 32x32 for 16 u).
4. **Exceptions** are empty today. A new exception needs a line in the manifest `resolution.exceptions`
   list, a row in the table below and a guard-test update.
5. **Missing assets** still fall back to a greybox / silent no-op with one startup warning. The fallback
   draws the category world frame, so a missing sprite keeps the footprint of the shipped one.
6. **Future native-4K / hi-bit tier** (4 px/u, 256 px characters) needs full re-authoring of every
   category. It is out of scope until after the vertical-slice playtest.

## Category table

| Key prefix / category | Canvas (px) | World frame (u) | Density (px/u) | Display scale | Notes |
| --- | --- | --- | --- | --- | --- |
| `player_*`, `enemy_*`, `npc_*` | 128 | 64 | 2.0 | 1:1 texel to virtual pixel | Body height 84–96 px, foot anchor y ≈ 108 |
| `boss_*` | 256 | 128 | 2.0 | 1:1 | Two world tiles |
| `wpn_*` (detached weapon) | 64 | 32 | 2.0 | 1:1 | `RenderSystem.WeaponWorldSize`, centered on the hand anchor |
| `shd_*` (detached shield) | 64 | 32 | 2.0 | 1:1 | `RenderSystem.ShieldWorldSize`, centered on the off-hand anchor |
| `wall_*`, `world_wall` | 128 | 64 | 2.0 | 1:1 | One map tile |
| `zone_*_ground`, `floor_*` | 128 | 64 | 2.0 | 1:1 | Seamless tile |
| `npc_marker` | 128 | 64 | 2.0 | 1:1 | Floating quest marker |
| `world_portal` | 128 | 64 | 2.0 | 1:1 | Trigger collider stays 48 u |
| `world_campfire` | 128 | 64 | 2.0 | 1:1 | Trigger radius in data, frame one tile |
| `loot_drop` / `loot/drop` | 32 | 16 | 2.0 | 1:1 | Small world-frame category |
| `projectile_bolt` / `projectile/bolt` | 24 | 12 | 2.0 | 1:1 | Small world-frame category; greybox only today |
| `prop_*` world props | 128 | 64 | 2.0 | 1:1 | Greybox only today |
| UI / inventory icons | — | — | — | — | Separate tier; not world sprites, not covered by this policy |

## What changed in T13.2

- Detached gear: `WeaponWorldSize` 26 u → 32 u and `ShieldWorldSize` 20 u → 32 u. A 64 px overlay now
  matches the 2 px/u density of the body it attaches to; hand anchors are unchanged because they mark the
  hand position, not the weapon length.
- `loot_drop.png` regenerated at 32x32 (16 u footprint) instead of 128x128 (8 px/u), so the pickup renders
  on the same pixel grid as the rest of the world.
- Portal and campfire sprites now draw at one world tile (64 u, 128 px) instead of 48 u (2.67 px/u).
  Their colliders and trigger sizes are unchanged.
