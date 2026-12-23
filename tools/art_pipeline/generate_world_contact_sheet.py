#!/usr/bin/env python3
"""Deterministic Phase 13 world-art contact sheet for human readability review (T13.3).

Builds ``docs/assets/review/phase13_world_assets.png`` from the shipped world art:

  * every zone ground and wall tile tiled 3x3 at the real 128 px source size (64 u world
    tile), which shows seam continuity immediately,
  * the same tiles under simulated ambient darkness (0.45) and warm lantern light,
  * every world prop, hazard and pickup on neutral ash / moss swatches, also unlit and lantern-lit.

There is no random source in this script: running it twice writes byte-identical PNG bytes.
Regenerate from the repository root with:

    python3 tools/art_pipeline/generate_world_contact_sheet.py
"""

from __future__ import annotations

import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_assets as ga  # noqa: E402
import generate_character_contact_sheet as sheet  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUTPUT = REPO_ROOT / "docs" / "assets" / "review" / "phase13_world_assets.png"
PALETTE_PATH = REPO_ROOT / "docs" / "assets" / "vaelmoor_palette.hex"

ZONES = (("camp", "CAMP"), ("woods", "WOODS"), ("swamp", "SWAMP"))
PROP_KEYS = (
    "prop_bear_trap",
    "prop_oil_barrel",
    "prop_one_way_gate",
    "prop_lore_tablet",
    "prop_corpse_clue",
    "prop_lore_altar",
    "world_campfire",
    "world_portal",
    "loot_drop",
    "npc_marker",
)

MARGIN = 24
GAP = 12
TILE = 128
PANEL = TILE * 3
PROP_CELL = 128
PROP_GAP = 6
LABEL_H = 16

ASH_SWATCH = sheet.ASH_SWATCH
MOSS_SWATCH = sheet.MOSS_SWATCH
SHEET_BG = sheet.SHEET_BG
TEXT = sheet.TEXT
MUTED_TEXT = sheet.MUTED_TEXT
HEADER_TEXT = sheet.HEADER_TEXT

AMBIENT_DARKNESS = 0.45
LANTERN_RADIUS = 150.0
LANTERN_AMBIENT = 0.45


def scale(pixel: tuple[int, int, int, int], red: float, green: float, blue: float) -> tuple[int, int, int, int]:
    return (
        ga._clamp_byte(pixel[0] * red),
        ga._clamp_byte(pixel[1] * green),
        ga._clamp_byte(pixel[2] * blue),
        pixel[3],
    )


def darken(pixels: list[list[tuple[int, int, int, int]]], darkness: float = AMBIENT_DARKNESS) -> list[list[tuple[int, int, int, int]]]:
    """Ambient darkness pass: plain multiply, matching the runtime unlit overlay."""
    factor = 1.0 - darkness
    return [[scale(pixel, factor, factor, factor) for pixel in row] for row in pixels]


def lantern_lit(
    pixels: list[list[tuple[int, int, int, int]]],
    radius: float = LANTERN_RADIUS,
    ambient: float = LANTERN_AMBIENT,
) -> list[list[tuple[int, int, int, int]]]:
    """Warm radial lantern light over the unlit floor, centred on the panel middle."""
    size = len(pixels)
    center = (size - 1) / 2.0
    result = []

    for y, row in enumerate(pixels):
        out_row = []

        for x, pixel in enumerate(row):
            distance = math.hypot(x - center, y - center)
            lit = max(0.0, 1.0 - (distance / radius)) ** 1.6
            light = ambient + ((1.0 - ambient) * lit)
            out_row.append(scale(pixel, light * 1.06, light, light * 0.82))

        result.append(out_row)

    return result


def tile_3x3(pixels: list[list[tuple[int, int, int, int]]]) -> list[list[tuple[int, int, int, int]]]:
    size = len(pixels)
    tiled = []

    for y in range(size * 3):
        source_row = pixels[y % size]
        tiled_row = []

        for x in range(size * 3):
            tiled_row.append(source_row[x % size])

        tiled.append(tiled_row)

    return tiled


def panel(sprite: ga.Canvas, variant: str, swatch: tuple[int, int, int]) -> list[list[tuple[int, int, int, int]]]:
    pixels = sprite.rows()

    if variant == "dark":
        pixels = darken(pixels)
    elif variant == "lantern":
        pixels = lantern_lit(pixels)

    tiled = tile_3x3(pixels)
    background = (swatch[0], swatch[1], swatch[2], 255)

    for y in range(PANEL):
        row = tiled[y]

        for x in range(PANEL):
            if row[x][3] == 0:
                row[x] = background

    return tiled


def prop_canvas(sprite: ga.Canvas) -> list[list[tuple[int, int, int, int]]]:
    """Every prop cell is 128x128; small world drops are upscaled with nearest-neighbour."""
    if sprite.size == PROP_CELL:
        return sprite.rows()

    factor = max(1, PROP_CELL // sprite.size)
    return ga.scale_nearest(sprite.rows(), factor)


def build_sheet(sprites: dict[str, ga.Canvas]) -> list[list[tuple[int, int, int, int]]]:
    panels = 6
    width = (MARGIN * 2) + (panels * PANEL) + ((panels - 1) * GAP)
    palette = sheet.read_palette()
    palette_cols = 16
    palette_rows = (len(palette) + palette_cols - 1) // palette_cols

    header_height = 48
    palette_height = 24 + (palette_rows * 22) + 16
    zone_height = (LABEL_H + PANEL + 18) * len(ZONES)
    prop_row_height = PROP_CELL + LABEL_H + 10
    prop_height = 30 + (prop_row_height * 3) + 8
    height = MARGIN + header_height + zone_height + prop_height + palette_height + MARGIN

    canvas = sheet.new_sheet(width, height, SHEET_BG)
    cursor_y = MARGIN

    sheet.center_text(canvas, width // 2, cursor_y, "VAELMOOR PHASE 13 WORLD ART REVIEW", HEADER_TEXT, 3)
    sheet.center_text(
        canvas,
        width // 2,
        cursor_y + 24,
        "ZONE FLOOR AND WALL TILES TILED 3X3 AT 128 PX - 64 U - ASH/MOSS SWATCHES - AMBIENT DARKNESS AND LANTERN LIGHT",
        MUTED_TEXT,
        1,
    )
    cursor_y += header_height

    for zone_key, zone_label in ZONES:
        ground = f"zone_{zone_key}_ground"
        wall = f"wall_{zone_key}"
        labels = (
            f"{zone_label} GROUND NEUTRAL",
            f"{zone_label} WALL NEUTRAL",
            f"{zone_label} GROUND DARK 0-45",
            f"{zone_label} WALL DARK 0-45",
            f"{zone_label} GROUND LANTERN",
            f"{zone_label} WALL LANTERN",
        )
        variants = ("neutral", "neutral", "dark", "dark", "lantern", "lantern")
        sources = (ground, wall, ground, wall, ground, wall)

        for index in range(panels):
            cell_x = MARGIN + (index * (PANEL + GAP))
            swatch = ASH_SWATCH if index % 2 == 0 else MOSS_SWATCH
            sheet.fill_rect(canvas, cell_x, cursor_y, cell_x + PANEL, cursor_y + PANEL, swatch)
            sheet.blit(canvas, cell_x, cursor_y, panel(sprites[sources[index]], variants[index], swatch))
            sheet.fill_rect(canvas, cell_x, cursor_y - 1, cell_x + PANEL, cursor_y, SHEET_BG)
            sheet.center_text(canvas, cell_x + (PANEL // 2), cursor_y + PANEL + 4, labels[index], TEXT if index < 2 else MUTED_TEXT, 1)

        cursor_y += LABEL_H + PANEL + 18

    sheet.draw_text(canvas, MARGIN, cursor_y, "WORLD PROPS - HAZARDS - GATES - PICKUPS", TEXT, 2)
    cursor_y += 30

    for row_index, variant in enumerate(("neutral", "dark", "lantern")):
        row_y = cursor_y + (row_index * prop_row_height)
        row_label = ("NEUTRAL", "AMBIENT DARKNESS 0-45", "LANTERN LIGHT")[row_index]

        for index, key in enumerate(PROP_KEYS):
            cell_x = MARGIN + (index * (PROP_CELL + PROP_GAP))
            swatch = ASH_SWATCH if ((index + row_index) % 2 == 0) else MOSS_SWATCH
            sheet.fill_rect(canvas, cell_x, row_y, cell_x + PROP_CELL, row_y + PROP_CELL, swatch)

            pixels = prop_canvas(sprites[key])

            if variant == "dark":
                pixels = darken(pixels)
            elif variant == "lantern":
                pixels = lantern_lit(pixels)

            sheet.blit(canvas, cell_x, row_y, pixels)
            sheet.center_text(canvas, cell_x + (PROP_CELL // 2), row_y + PROP_CELL + 2, key.replace("_", " "), TEXT, 1)

        label_x = MARGIN + (len(PROP_KEYS) * (PROP_CELL + PROP_GAP)) + 8
        sheet.draw_text(canvas, label_x, row_y + 52, row_label, MUTED_TEXT, 1)

    cursor_y += prop_height
    sheet.draw_text(canvas, MARGIN, cursor_y, f"VAELMOOR MASTER PALETTE - {len(palette)} SWATCHES", TEXT, 2)
    cursor_y += 24
    swatch_w = 56
    swatch_h = 18

    for index, color in enumerate(palette):
        col = index % palette_cols
        row_index = index // palette_cols
        x = MARGIN + (col * (swatch_w + 4))
        y = cursor_y + (row_index * 22)
        sheet.fill_rect(canvas, x, y, x + swatch_w, y + swatch_h, color)

    return canvas


def main() -> int:
    output = DEFAULT_OUTPUT

    if "--output" in sys.argv:
        index = sys.argv.index("--output")

        if index + 1 >= len(sys.argv):
            print("--output requires a path argument", file=sys.stderr)
            return 2

        output = Path(sys.argv[index + 1]).resolve()

    sprites = ga.build_sprites()
    canvas = build_sheet(sprites)
    ga.write_png(output, canvas)
    print(f"wrote {output} ({len(canvas[0])}x{len(canvas)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
