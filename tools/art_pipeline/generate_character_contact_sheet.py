#!/usr/bin/env python3
"""Deterministic Phase 12 character contact sheet for human art review.

Builds ``docs/assets/review/phase12_character_presets.png`` from the shipped
``player_<class>_<gender>_<preset>_<direction>`` sprites:

  * every class x gender x preset x direction at full 128x128 resolution,
  * labeled cells on neutral ash / moss swatches,
  * the 32-colour Vaelmoor palette strips,
  * a 64x64 downscaled strip preview matching the in-game world display size.

The sprite generator is deterministic, so running this script twice produces
byte-identical PNG bytes. Regenerate from the repository root with:

    python3 tools/art_pipeline/generate_character_contact_sheet.py
"""

from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_assets as ga  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUTPUT = REPO_ROOT / "docs" / "assets" / "review" / "phase12_character_presets.png"
PALETTE_PATH = REPO_ROOT / "docs" / "assets" / "vaelmoor_palette.hex"

CLASSES = ("vanguard", "stalker", "witchhunter")
GENDERS = ("male", "female")
DIRECTIONS = ("down", "up", "side")
PRESET_COUNT = 8

MARGIN = 24
GAP = 6
CELL = 128
CELL64 = 64
GAP64 = 4
LABEL_LINE_H = 12
LABEL_H = LABEL_LINE_H * 2 + 4
ROW_H = CELL + LABEL_H + 8
ROW64_H = CELL64 + 8

ASH_SWATCH = (0x63, 0x5A, 0x4E)
MOSS_SWATCH = (0x46, 0x55, 0x3F)
SHEET_BG = (0x12, 0x10, 0x16)
TEXT = (0xCF, 0xC6, 0xB4)
MUTED_TEXT = (0x9C, 0x93, 0x82)
HEADER_TEXT = (0xFF, 0xD2, 0x7A)

# Compact 3x5 pixel font (rows are top to bottom, '1' is an inked pixel).
FONT = {
    "A": ("010", "101", "111", "101", "101"),
    "B": ("110", "101", "110", "101", "110"),
    "C": ("011", "100", "100", "100", "011"),
    "D": ("110", "101", "101", "101", "110"),
    "E": ("111", "100", "110", "100", "111"),
    "F": ("111", "100", "110", "100", "100"),
    "G": ("011", "100", "101", "101", "011"),
    "H": ("101", "101", "111", "101", "101"),
    "I": ("111", "010", "010", "010", "111"),
    "J": ("001", "001", "001", "101", "010"),
    "K": ("101", "101", "110", "101", "101"),
    "L": ("100", "100", "100", "100", "111"),
    "M": ("101", "111", "111", "101", "101"),
    "N": ("101", "111", "111", "111", "101"),
    "O": ("010", "101", "101", "101", "010"),
    "P": ("110", "101", "110", "100", "100"),
    "Q": ("010", "101", "101", "111", "011"),
    "R": ("110", "101", "110", "101", "101"),
    "S": ("011", "100", "010", "001", "110"),
    "T": ("111", "010", "010", "010", "010"),
    "U": ("101", "101", "101", "101", "111"),
    "V": ("101", "101", "101", "101", "010"),
    "W": ("101", "101", "111", "111", "101"),
    "X": ("101", "101", "010", "101", "101"),
    "Y": ("101", "101", "010", "010", "010"),
    "Z": ("111", "001", "010", "100", "111"),
    "0": ("111", "101", "101", "101", "111"),
    "1": ("010", "110", "010", "010", "111"),
    "2": ("110", "001", "010", "100", "111"),
    "3": ("110", "001", "010", "001", "110"),
    "4": ("101", "101", "111", "001", "001"),
    "5": ("111", "100", "110", "001", "110"),
    "6": ("011", "100", "111", "101", "111"),
    "7": ("111", "001", "010", "010", "010"),
    "8": ("111", "101", "111", "101", "111"),
    "9": ("111", "101", "111", "001", "110"),
    " ": ("000", "000", "000", "000", "000"),
    "-": ("000", "000", "111", "000", "000"),
    "/": ("001", "001", "010", "100", "100"),
    ":": ("000", "010", "000", "010", "000"),
}


def new_sheet(width: int, height: int, color: tuple[int, int, int]) -> list[list[tuple[int, int, int, int]]]:
    return [[(color[0], color[1], color[2], 255)] * width for _ in range(height)]


def fill_rect(sheet, x0: int, y0: int, x1: int, y1: int, color: tuple[int, int, int]) -> None:
    height = len(sheet)
    width = len(sheet[0])
    rgba = (color[0], color[1], color[2], 255)
    for y in range(max(0, y0), min(height, y1)):
        row = sheet[y]
        for x in range(max(0, x0), min(width, x1)):
            row[x] = rgba


def draw_text(sheet, x: int, y: int, text: str, color: tuple[int, int, int], scale: int = 1) -> None:
    cursor = x
    for character in text.upper():
        glyph = FONT.get(character, FONT[" "])
        for gy, row_bits in enumerate(glyph):
            for gx, bit in enumerate(row_bits):
                if bit != "1":
                    continue
                for sy in range(scale):
                    for sx in range(scale):
                        px = cursor + (gx * scale) + sx
                        py = y + (gy * scale) + sy
                        if 0 <= py < len(sheet) and 0 <= px < len(sheet[0]):
                            sheet[py][px] = (color[0], color[1], color[2], 255)
        cursor += (len(glyph[0]) + 1) * scale


def text_width(text: str, scale: int = 1) -> int:
    return len(text) * 4 * scale


def center_text(sheet, center_x: int, y: int, text: str, color: tuple[int, int, int], scale: int = 1) -> None:
    draw_text(sheet, center_x - (text_width(text, scale) // 2), y, text, color, scale)


def blit(sheet, origin_x: int, origin_y: int, pixels: list[list[tuple[int, int, int, int]]]) -> None:
    for y, row in enumerate(pixels):
        target_y = origin_y + y
        if target_y < 0 or target_y >= len(sheet):
            continue
        target_row = sheet[target_y]
        for x, pixel in enumerate(row):
            if pixel[3] == 0:
                continue
            target_x = origin_x + x
            if 0 <= target_x < len(target_row):
                target_row[target_x] = pixel


def downscale64(rows: list[list[tuple[int, int, int, int]]]) -> list[list[tuple[int, int, int, int]]]:
    """2x2 box downscale with hard any-opaque alpha (preserves the silhouette read)."""
    result = []
    for y in range(0, ga.STANDARD_SIZE, 2):
        out_row = []
        for x in range(0, ga.STANDARD_SIZE, 2):
            red = green = blue = count = 0
            for dy in (0, 1):
                for dx in (0, 1):
                    pixel = rows[y + dy][x + dx]
                    if pixel[3] == 0:
                        continue
                    red += pixel[0]
                    green += pixel[1]
                    blue += pixel[2]
                    count += 1
            if count == 0:
                out_row.append((0, 0, 0, 0))
            else:
                out_row.append((round(red / count), round(green / count), round(blue / count), 255))
        result.append(out_row)
    return result


def read_palette() -> list[tuple[int, int, int]]:
    colors = []
    for line in PALETTE_PATH.read_text(encoding="utf-8").splitlines():
        value = line.strip()
        if len(value) != 6:
            continue
        colors.append((int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16)))
    return colors


def first_frame_rows(sprite) -> list[list[tuple[int, int, int, int]]]:
    rows = sprite.rows()
    if isinstance(sprite, ga.SpriteSheet):
        return [row[:ga.STANDARD_SIZE] for row in rows]
    return rows


def build_sheet(sprites: dict[str, ga.Canvas]) -> list[list[tuple[int, int, int, int]]]:
    cols = PRESET_COUNT * len(DIRECTIONS)
    width = (MARGIN * 2) + (cols * CELL) + ((cols - 1) * GAP)

    palette = read_palette()
    palette_cols = 16
    palette_rows = (len(palette) + palette_cols - 1) // palette_cols
    palette_height = palette_rows * 22

    header_height = 46
    palette_block = 30 + palette_height + 18
    main_height = len(CLASSES) * len(GENDERS) * ROW_H
    preview_height = 34 + len(CLASSES) * len(GENDERS) * ROW64_H
    height = MARGIN + header_height + palette_block + main_height + 18 + preview_height + MARGIN

    sheet = new_sheet(width, height, SHEET_BG)
    cursor_y = MARGIN

    center_text(sheet, width // 2, cursor_y, "VAELMOOR PHASE 12 CHARACTER PRESET REVIEW", HEADER_TEXT, 3)
    center_text(
        sheet,
        width // 2,
        cursor_y + 24,
        "EVERY CLASS X GENDER X PRESET X DIRECTION - ASH/MOSS SWATCHES - 128X128 SOURCE + 64X64 WORLD PREVIEW",
        MUTED_TEXT,
        1,
    )
    cursor_y += header_height

    draw_text(sheet, MARGIN, cursor_y, f"VAELMOOR MASTER PALETTE - {len(palette)} SWATCHES", TEXT, 2)
    cursor_y += 22
    swatch_w = 56
    swatch_h = 18
    for index, color in enumerate(palette):
        col = index % palette_cols
        row = index // palette_cols
        x = MARGIN + col * (swatch_w + 4)
        y = cursor_y + row * 22
        fill_rect(sheet, x, y, x + swatch_w, y + swatch_h, color)
    cursor_y += palette_height + 18

    for row_index, character_class in enumerate(CLASSES):
        for gender_index, gender in enumerate(GENDERS):
            grid_row = (row_index * len(GENDERS)) + gender_index
            row_y = cursor_y + grid_row * ROW_H
            gender_short = "M" if gender == "male" else "F"

            for preset in range(1, PRESET_COUNT + 1):
                for direction_index, direction in enumerate(DIRECTIONS):
                    col = ((preset - 1) * len(DIRECTIONS)) + direction_index
                    cell_x = MARGIN + col * (CELL + GAP)
                    swatch = ASH_SWATCH if ((grid_row + preset + direction_index) % 2 == 0) else MOSS_SWATCH
                    fill_rect(sheet, cell_x, row_y, cell_x + CELL, row_y + CELL, swatch)

                    key = f"player_{character_class}_{gender}_{preset}_{direction}"
                    blit(sheet, cell_x, row_y, first_frame_rows(sprites[key]))

                    line1 = f"{character_class} {gender_short}"
                    line2 = f"P{preset} {direction}"
                    center_text(sheet, cell_x + (CELL // 2), row_y + CELL + 3, line1, TEXT, 1)
                    center_text(sheet, cell_x + (CELL // 2), row_y + CELL + 3 + LABEL_LINE_H, line2, MUTED_TEXT, 1)

    preview_y = cursor_y + main_height + 18
    center_text(sheet, width // 2, preview_y, "64X64 WORLD DISPLAY PREVIEW - 2X2 BOX DOWNSCALE", TEXT, 2)
    preview_y += 24

    strip_w = (cols * CELL64) + ((cols - 1) * GAP64)
    strip_x = MARGIN

    for row_index, character_class in enumerate(CLASSES):
        for gender_index, gender in enumerate(GENDERS):
            grid_row = (row_index * len(GENDERS)) + gender_index
            row_y = preview_y + grid_row * ROW64_H
            swatch = ASH_SWATCH if (grid_row % 2 == 0) else MOSS_SWATCH
            fill_rect(sheet, strip_x, row_y, strip_x + strip_w, row_y + CELL64, swatch)

            for preset in range(1, PRESET_COUNT + 1):
                for direction_index, direction in enumerate(DIRECTIONS):
                    col = ((preset - 1) * len(DIRECTIONS)) + direction_index
                    cell_x = strip_x + col * (CELL64 + GAP64)
                    cell_bg = ASH_SWATCH if ((col + direction_index) % 2 == 0) else MOSS_SWATCH
                    fill_rect(sheet, cell_x, row_y, cell_x + CELL64, row_y + CELL64, cell_bg)
                    key = f"player_{character_class}_{gender}_{preset}_{direction}"
                    blit(sheet, cell_x, row_y, downscale64(first_frame_rows(sprites[key])))

            label_x = strip_x + strip_w + 16
            draw_text(sheet, label_x, row_y + 18, f"{character_class} {gender}", TEXT, 2)
            draw_text(sheet, label_x, row_y + 38, "P1-P8 / DOWN UP SIDE", MUTED_TEXT, 1)

    return sheet


def main() -> int:
    output = DEFAULT_OUTPUT
    if "--output" in sys.argv:
        index = sys.argv.index("--output")
        if index + 1 >= len(sys.argv):
            print("--output requires a path argument", file=sys.stderr)
            return 2
        output = Path(sys.argv[index + 1]).resolve()

    sprites = ga.build_sprites()
    sheet = build_sheet(sprites)
    ga.write_png(output, sheet)
    print(f"wrote {output} ({len(sheet[0])}x{len(sheet)})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
