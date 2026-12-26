#!/usr/bin/env python3
"""Deterministic external-asset ingestion for Vaelmoor (T11.1 / T20.1).

Scans ``src/Vaelmoor/Content/Raw/Incoming`` for PNG/JPEG sprites and WAV
audio whose basenames resolve to keys in ``Data/Assets/manifest.json``,
applies the Vaelmoor palette/chroma-key/size rules and writes the processed
assets under ``src/Vaelmoor/Content/Raw``.  Only the Python standard library
and ``ffmpeg`` are required.

T20.1 static-only smart ingestor:
- Cutout background removal for non-tile categories via corner flood-fill
  (tolerance 38) against ``#FF00FF``, binary alpha 0/255 and a 1 px ink rim.
- Palette quantization to ``docs/assets/vaelmoor_palette.hex``.
- Nearest-neighbour scaling only.
- No animation-frame synthesis: a single incoming frame is never expanded
  into a walk/windup/strike strip.  Multi-frame sheets are accepted only when
  the supplied strip matches the expected manifest/target geometry exactly
  and every frame contains art.

Run from the repository root:

    python3 tools/art_pipeline/ingest_assets.py
    python3 tools/art_pipeline/ingest_assets.py --verify-sample

Use ``--repo-root`` to point the same pipeline at a fixture tree.
"""

from __future__ import annotations

import argparse
import contextlib
import io
import json
import math
import shutil
import struct
import subprocess
import sys
import tempfile
import wave
import zlib
from dataclasses import dataclass
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]

PALETTE_RELATIVE = Path("docs") / "assets" / "vaelmoor_palette.hex"
MANIFEST_RELATIVE = Path("src") / "Vaelmoor" / "Data" / "Assets" / "manifest.json"
RAW_CONTENT_RELATIVE = Path("src") / "Vaelmoor" / "Content" / "Raw"
INCOMING_RELATIVE = RAW_CONTENT_RELATIVE / "Incoming"

IMAGE_EXTENSIONS = {".png", ".jpg", ".jpeg"}
AUDIO_EXTENSIONS = {".wav"}
IGNORED_NAMES = {"README.md", ".gitkeep"}

BASENAME_ALIASES = {
    "tile_camp_ground": "zone_camp_ground",
    "tile_woods_ground": "zone_woods_ground",
    "tile_swamp_ground": "zone_swamp_ground",
}

CHROMA_KEY = (255, 0, 255)
CUTOUT_TOLERANCE = 38.0
INK_RIM = (0x12, 0x10, 0x16)

TARGET_SIZE = 128
BOSS_SIZE = 256
GEAR_SIZE = 64
LOOT_SIZE = 32
PROJECTILE_SIZE = 24
SHEET_FRAMES_PLAYER = 8
SHEET_FRAMES_ENEMY = 6
SHEET_FRAMES_BOSS = 6

CHARACTER_BODY_HEIGHT = 88  # + 2 px ink rim => 90 px body height
CHARACTER_BOTTOM_ROW = 107  # + 1 px ink rim => lowest opaque row y=108
BOSS_BODY_HEIGHT = 180  # + 2 px ink rim => 182 px body height
BOSS_BOTTOM_ROW = 215  # + 1 px ink rim => lowest opaque row y=216
GENERIC_MARGIN_SMALL = 4
GENERIC_MARGIN_LARGE = 8
GENERIC_MARGIN_TINY = 2

AUDIO_RATE = 44100
SILENCE_DBFS = -45.0
SFX_PEAK_DBFS = -3.0
SOFT_PEAK_DBFS = -14.0
# Full-bleed ground tiles must stay muted and low-contrast so actors read clearly (AssetIntegrityTests).
FLOOR_MAX_LUMINANCE = 81.0
FLOOR_MAX_SPAN = 70.0
FLOOR_MAX_MEAN = 90.0
SEAM_BLEND_BAND = 8


class IngestError(Exception):
    """A user-facing ingestion failure."""


@dataclass(frozen=True)
class Geometry:
    kind: str  # "single" or "sheet"
    frame_width: int
    frame_height: int
    frames: int


def load_palette(path: Path) -> list[tuple[int, int, int]]:
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except OSError as error:
        raise IngestError(f"Cannot read palette '{path}': {error}") from error

    colors: list[tuple[int, int, int]] = []

    for line_number, raw_line in enumerate(lines, start=1):
        value = raw_line.strip().lstrip("#")

        if not value:
            continue

        if len(value) != 6:
            raise IngestError(f"Palette line {line_number} must be a 6-digit RGB hex value: '{raw_line}'.")

        try:
            colors.append((int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16)))
        except ValueError as error:
            raise IngestError(f"Palette line {line_number} is not valid hex: '{raw_line}'.") from error

    if len(colors) != 32:
        raise IngestError(f"Palette '{path}' must contain exactly 32 colors, found {len(colors)}.")

    return colors


def load_manifest(path: Path) -> dict[str, str]:
    try:
        payload = json.loads(path.read_text(encoding="utf-8"))
    except OSError as error:
        raise IngestError(f"Cannot read manifest '{path}': {error}") from error
    except json.JSONDecodeError as error:
        raise IngestError(f"Manifest '{path}' is not valid JSON: {error}") from error

    assets = payload.get("assets") if isinstance(payload, dict) else None

    if not isinstance(assets, list):
        raise IngestError(f"Manifest '{path}' must contain an 'assets' array.")

    entries: dict[str, str] = {}

    for entry in assets:
        if not isinstance(entry, dict):
            continue

        key = entry.get("key")
        asset_path = entry.get("path")

        if isinstance(key, str) and isinstance(asset_path, str) and key and asset_path:
            entries[key.strip().lower()] = asset_path.strip()

    if not entries:
        raise IngestError(f"Manifest '{path}' has no usable asset entries.")

    return entries


def resolve_key(file_name: str, manifest_keys: dict[str, str]) -> str:
    suffix = Path(file_name).suffix.lower()

    if suffix not in IMAGE_EXTENSIONS and suffix not in AUDIO_EXTENSIONS:
        raise IngestError(
            f"Unsupported incoming file '{file_name}'. Supported formats are PNG, JPEG and WAV."
        )

    stem = Path(file_name).stem.lower()
    key = BASENAME_ALIASES.get(stem, stem)

    if key not in manifest_keys:
        alias_note = f" (alias of '{key}')" if stem in BASENAME_ALIASES else ""
        raise IngestError(
            f"Incoming file '{file_name}'{alias_note} does not map to any key in the asset manifest."
        )

    target = manifest_keys[key]

    if suffix in IMAGE_EXTENSIONS and not target.lower().endswith(".png"):
        raise IngestError(f"Incoming image '{file_name}' targets non-PNG manifest path '{target}'.")

    if suffix in AUDIO_EXTENSIONS and not target.lower().endswith(".wav"):
        raise IngestError(
            f"Incoming WAV '{file_name}' targets '{target}'; the WAV pipeline only writes .wav manifest entries."
        )

    return key


def is_floor_key(key: str) -> bool:
    return key.startswith("floor_") or key.endswith("_ground")


def is_wall_key(key: str) -> bool:
    return key.startswith("wall_") or key == "world_wall"


def is_tile_key(key: str) -> bool:
    return is_floor_key(key) or is_wall_key(key)


def is_sheet_key(key: str) -> bool:
    return key.startswith(("player_", "enemy_", "boss_"))


def is_character_key(key: str) -> bool:
    return key.startswith(("player_", "npc_", "enemy_"))


def is_boss_key(key: str) -> bool:
    return key.startswith("boss_")


def default_canvas_size(key: str) -> int:
    if is_boss_key(key):
        return BOSS_SIZE

    if key.startswith(("wpn_", "shd_", "icon_", "armor_")):
        return GEAR_SIZE

    if key.startswith("loot"):
        return LOOT_SIZE

    if key.startswith("projectile"):
        return PROJECTILE_SIZE

    return TARGET_SIZE


def run_ffmpeg(args: list[str], description: str) -> bytes:
    result = subprocess.run(
        ["ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin", *args],
        capture_output=True,
    )

    if result.returncode != 0:
        message = result.stderr.decode("utf-8", errors="replace").strip()
        raise IngestError(f"ffmpeg failed while {description}: {message or 'unknown error'}")

    return result.stdout


def parse_image_size(path: Path, data: bytes) -> tuple[int, int]:
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        if len(data) < 24 or data[12:16] != b"IHDR":
            raise IngestError(f"Incoming PNG '{path.name}' has no valid IHDR header.")

        width, height = struct.unpack(">II", data[16:24])

        if width <= 0 or height <= 0:
            raise IngestError(f"Incoming PNG '{path.name}' has invalid dimensions.")

        return width, height

    if data.startswith(b"\xff\xd8"):
        index = 2

        while index + 4 <= len(data):
            while index < len(data) and data[index] != 0xFF:
                index += 1

            while index < len(data) and data[index] == 0xFF:
                index += 1

            if index >= len(data):
                break

            marker = data[index]
            index += 1

            if marker in (0xD8, 0xD9) or 0xD0 <= marker <= 0xD7:
                continue

            if index + 2 > len(data):
                break

            length = struct.unpack(">H", data[index : index + 2])[0]

            if length < 2 or index + length > len(data):
                break

            if marker in (0xC0, 0xC1, 0xC2, 0xC3, 0xC5, 0xC6, 0xC7, 0xC9, 0xCA, 0xCB, 0xCD, 0xCE, 0xCF):
                if length < 7:
                    break

                height, width = struct.unpack(">HH", data[index + 3 : index + 7])

                if width <= 0 or height <= 0:
                    raise IngestError(f"Incoming JPEG '{path.name}' has invalid dimensions.")

                return width, height

            if marker == 0xDA:
                break

            index += length

        raise IngestError(f"Incoming JPEG '{path.name}' has no supported SOF header.")

    raise IngestError(f"Incoming image '{path.name}' is not a valid PNG or JPEG file.")


def nearest_palette_color(rgb: tuple[int, int, int], palette: list[tuple[int, int, int]]) -> tuple[int, int, int]:
    best = palette[0]
    best_distance = float("inf")

    for swatch in palette:
        dr = rgb[0] - swatch[0]
        dg = rgb[1] - swatch[1]
        db = rgb[2] - swatch[2]
        distance = (dr * dr) + (dg * dg) + (db * db)

        if distance < best_distance:
            best_distance = distance
            best = swatch

    return best


def luminance(rgb: tuple[int, int, int]) -> float:
    return (0.299 * rgb[0]) + (0.587 * rgb[1]) + (0.114 * rgb[2])


def select_palette(key: str, palette: list[tuple[int, int, int]]) -> list[tuple[int, int, int]]:
    if not is_floor_key(key):
        return palette

    # Keep floor tiles in the dark, low-contrast range (span <= 70, mean <= 90) while staying on-palette.
    dark = [swatch for swatch in palette if luminance(swatch) <= FLOOR_MAX_LUMINANCE]

    if not dark:
        raise IngestError("Palette has no dark colours suitable for floor tiles.")

    return dark


def _png_chunk(kind: bytes, payload: bytes) -> bytes:
    return (
        struct.pack(">I", len(payload))
        + kind
        + payload
        + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)
    )


def encode_png_rect(width: int, height: int, pixels: list[tuple[int, int, int, int]]) -> bytes:
    raw = bytearray()

    for y in range(height):
        raw.append(0)
        row = y * width

        for x in range(width):
            r, g, b, a = pixels[row + x]
            raw.extend((r, g, b, a))

    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)

    return (
        b"\x89PNG\r\n\x1a\n"
        + _png_chunk(b"IHDR", header)
        + _png_chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + _png_chunk(b"IEND", b"")
    )


def encode_png(size: int, pixels: list[tuple[int, int, int, int]]) -> bytes:
    return encode_png_rect(size, size, pixels)


def _is_binary_alpha_rgba(pixels: list[tuple[int, int, int, int]]) -> bool:
    return all(pixel[3] in (0, 255) for pixel in pixels)


def _is_chroma_like(rgb: tuple[int, int, int], tolerance: float) -> bool:
    dr = rgb[0] - CHROMA_KEY[0]
    dg = rgb[1] - CHROMA_KEY[1]
    db = rgb[2] - CHROMA_KEY[2]
    return (dr * dr) + (dg * dg) + (db * db) <= tolerance * tolerance


def _is_background_pixel(pixel: tuple[int, int, int, int], tolerance: float) -> bool:
    if pixel[3] == 0:
        return True

    return _is_chroma_like((pixel[0], pixel[1], pixel[2]), tolerance)


def cutout_background(
    pixels: list[tuple[int, int, int, int]],
    width: int,
    height: int,
    tolerance: float = CUTOUT_TOLERANCE,
) -> list[tuple[int, int, int, int]]:
    """Corner flood-fill background removal plus global chroma-fringe stripping.

    Pixels reachable from any image corner through transparent/chroma-like
    pixels are made fully transparent, then any remaining near-magenta fringe
    pixels are stripped.  Alpha is always binary 0/255.
    """
    out = list(pixels)
    transparent = (0, 0, 0, 0)

    # Flood-fill from the four corners through background/chroma pixels.
    stack: list[tuple[int, int]] = []
    for corner_x, corner_y in ((0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1)):
        index = (corner_y * width) + corner_x
        if _is_background_pixel(pixels[index], tolerance):
            stack.append((corner_x, corner_y))

    visited = bytearray(width * height)

    while stack:
        x, y = stack.pop()
        index = (y * width) + x

        if visited[index]:
            continue

        if not _is_background_pixel(pixels[index], tolerance):
            continue

        visited[index] = 1
        out[index] = transparent

        if x > 0:
            stack.append((x - 1, y))
        if x + 1 < width:
            stack.append((x + 1, y))
        if y > 0:
            stack.append((x, y - 1))
        if y + 1 < height:
            stack.append((x, y + 1))

    # Strip any remaining fringe pixels close to the chroma key and force binary alpha.
    for index, pixel in enumerate(out):
        if pixel[3] == 0 or _is_chroma_like((pixel[0], pixel[1], pixel[2]), tolerance):
            out[index] = transparent
        elif pixel[3] != 255:
            out[index] = (pixel[0], pixel[1], pixel[2], 255)

    return out


def quantize_pixels(
    pixels: list[tuple[int, int, int, int]],
    palette: list[tuple[int, int, int]],
) -> list[tuple[int, int, int, int]]:
    out: list[tuple[int, int, int, int]] = []

    for r, g, b, a in pixels:
        if a == 0:
            out.append((0, 0, 0, 0))
            continue

        mapped = nearest_palette_color((r, g, b), palette)
        out.append((mapped[0], mapped[1], mapped[2], 255))

    return out


def resize_nearest_rgba(
    pixels: list[tuple[int, int, int, int]],
    width: int,
    height: int,
    new_width: int,
    new_height: int,
) -> list[tuple[int, int, int, int]]:
    resized: list[tuple[int, int, int, int]] = [(0, 0, 0, 0)] * (new_width * new_height)

    for y in range(new_height):
        source_y = min(height - 1, int((y + 0.5) * height / new_height))
        source_row = source_y * width

        for x in range(new_width):
            source_x = min(width - 1, int((x + 0.5) * width / new_width))
            resized[(y * new_width) + x] = pixels[source_row + source_x]

    return resized


def resize_nearest_rgb(
    pixels: list[tuple[int, int, int]],
    width: int,
    height: int,
    new_width: int,
    new_height: int,
) -> list[tuple[int, int, int]]:
    resized: list[tuple[int, int, int]] = [(0, 0, 0)] * (new_width * new_height)

    for y in range(new_height):
        source_y = min(height - 1, int((y + 0.5) * height / new_height))
        source_row = source_y * width

        for x in range(new_width):
            source_x = min(width - 1, int((x + 0.5) * width / new_width))
            resized[(y * new_width) + x] = pixels[source_row + source_x]

    return resized


def _opaque_bounds(
    pixels: list[tuple[int, int, int, int]],
    width: int,
    height: int,
) -> tuple[int, int, int, int] | None:
    left = width
    right = -1
    top = height
    bottom = -1

    for y in range(height):
        row = y * width

        for x in range(width):
            if pixels[row + x][3] != 0:
                left = min(left, x)
                right = max(right, x)
                top = min(top, y)
                bottom = max(bottom, y)

    if right < left or bottom < top:
        return None

    return left, top, right, bottom


def crop_to_bounds(
    pixels: list[tuple[int, int, int, int]],
    width: int,
    bounds: tuple[int, int, int, int],
) -> tuple[list[tuple[int, int, int, int]], int, int]:
    left, top, right, bottom = bounds
    crop_width = right - left + 1
    crop_height = bottom - top + 1
    cropped: list[tuple[int, int, int, int]] = []

    for y in range(top, bottom + 1):
        row = y * width

        for x in range(left, right + 1):
            cropped.append(pixels[row + x])

    return cropped, crop_width, crop_height


def add_ink_rim(
    pixels: list[tuple[int, int, int, int]],
    width: int,
    height: int,
    ink: tuple[int, int, int],
) -> list[tuple[int, int, int, int]]:
    """Add a 1 px ink rim on transparent pixels that touch an opaque pixel (4-neighbour)."""
    out = list(pixels)
    rim_color = (ink[0], ink[1], ink[2], 255)

    for y in range(height):
        row = y * width

        for x in range(width):
            if pixels[row + x][3] != 0:
                continue

            touches = False
            if x > 0 and pixels[row + x - 1][3] != 0:
                touches = True
            elif x + 1 < width and pixels[row + x + 1][3] != 0:
                touches = True
            elif y > 0 and pixels[row - width + x][3] != 0:
                touches = True
            elif y + 1 < height and pixels[row + width + x][3] != 0:
                touches = True

            if touches:
                out[row + x] = rim_color

    return out


def _paste(
    destination: list[tuple[int, int, int, int]],
    destination_width: int,
    source: list[tuple[int, int, int, int]],
    source_width: int,
    source_height: int,
    offset_x: int,
    offset_y: int,
) -> None:
    for y in range(source_height):
        for x in range(source_width):
            destination[((offset_y + y) * destination_width) + offset_x + x] = source[(y * source_width) + x]


def _render_cutout(
    key: str,
    pixels: list[tuple[int, int, int, int]],
    width: int,
    height: int,
    palette: list[tuple[int, int, int]],
    canvas_width: int,
    canvas_height: int,
) -> list[tuple[int, int, int, int]]:
    """Cutout, quantize, trim, nearest-scale and anchor a single cutout cell."""
    cleaned = cutout_background(pixels, width, height)
    quantized = quantize_pixels(cleaned, palette)
    bounds = _opaque_bounds(quantized, width, height)

    if bounds is None:
        raise IngestError("fully transparent after background removal")

    cropped, crop_width, crop_height = crop_to_bounds(quantized, width, bounds)
    ink = nearest_palette_color(INK_RIM, palette)

    if is_character_key(key) or is_boss_key(key):
        if is_boss_key(key):
            target_height = BOSS_BODY_HEIGHT
            bottom_row = BOSS_BOTTOM_ROW
        else:
            target_height = CHARACTER_BODY_HEIGHT
            bottom_row = CHARACTER_BOTTOM_ROW

        max_width = max(1, canvas_width - 4)
        scale = min(target_height / crop_height, max_width / crop_width)
        scaled_width = max(1, min(max_width, int(round(crop_width * scale))))
        scaled_height = max(1, min(target_height, int(round(crop_height * scale))))
        scaled = resize_nearest_rgba(cropped, crop_width, crop_height, scaled_width, scaled_height)
        canvas: list[tuple[int, int, int, int]] = [(0, 0, 0, 0)] * (canvas_width * canvas_height)
        offset_x = max(0, (canvas_width - scaled_width) // 2)
        offset_y = bottom_row - scaled_height + 1
        _paste(canvas, canvas_width, scaled, scaled_width, scaled_height, offset_x, offset_y)
        return add_ink_rim(canvas, canvas_width, canvas_height, ink)

    if (key.startswith(("loot", "projectile"))):
        margin = GENERIC_MARGIN_TINY
    elif min(canvas_width, canvas_height) <= GEAR_SIZE:
        margin = GENERIC_MARGIN_SMALL
    else:
        margin = GENERIC_MARGIN_LARGE

    # Reserve one extra pixel for the ink rim so the final sprite stays inside the margin.
    max_side = max(1, min(canvas_width, canvas_height) - 2 * (margin + 1))
    scale = min(max_side / crop_width, max_side / crop_height)
    scaled_width = max(1, min(max_side, int(round(crop_width * scale))))
    scaled_height = max(1, min(max_side, int(round(crop_height * scale))))
    scaled = resize_nearest_rgba(cropped, crop_width, crop_height, scaled_width, scaled_height)
    canvas = [(0, 0, 0, 0)] * (canvas_width * canvas_height)
    offset_x = (canvas_width - scaled_width) // 2
    offset_y = (canvas_height - scaled_height) // 2
    _paste(canvas, canvas_width, scaled, scaled_width, scaled_height, offset_x, offset_y)
    return add_ink_rim(canvas, canvas_width, canvas_height, ink)


def _decode_rgba(source: Path, width: int, height: int) -> list[tuple[int, int, int, int]]:
    decoded = run_ffmpeg(
        [
            "-i",
            str(source),
            "-frames:v",
            "1",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgba",
            "-",
        ],
        f"decoding image '{source.name}'",
    )

    if len(decoded) != width * height * 4:
        raise IngestError(
            f"Decoded image '{source.name}' has {len(decoded)} bytes; expected {width * height * 4}."
        )

    return [
        (decoded[offset], decoded[offset + 1], decoded[offset + 2], decoded[offset + 3])
        for offset in range(0, len(decoded), 4)
    ]


def _read_existing_size(target: Path) -> tuple[int, int] | None:
    if not target.exists() or not target.is_file():
        return None

    try:
        data = target.read_bytes()
        return parse_image_size(target, data)
    except (OSError, IngestError):
        return None


def resolve_geometry(key: str, target: Path) -> Geometry:
    """Determine the expected output geometry from the existing target asset or category defaults.

    An existing shipped strip (e.g. 1024x128 player sheet, 768x128 enemy sheet,
    1536x256 boss sheet) tells us that the manifest expects a complete
    multi-frame sheet.  An existing single-cell target expects one frame.
    """
    existing = _read_existing_size(target)

    if existing is not None:
        existing_width, existing_height = existing

        if (
            is_sheet_key(key)
            and existing_height > 0
            and existing_width > existing_height
            and existing_width % existing_height == 0
        ):
            return Geometry(
                "sheet",
                existing_height,
                existing_height,
                existing_width // existing_height,
            )

        return Geometry("single", existing_width, existing_height, 1)

    if is_boss_key(key):
        return Geometry("sheet", BOSS_SIZE, BOSS_SIZE, SHEET_FRAMES_BOSS)

    if key.startswith("player_"):
        return Geometry("single", TARGET_SIZE, TARGET_SIZE, 1)

    if key.startswith("enemy_"):
        return Geometry("single", TARGET_SIZE, TARGET_SIZE, 1)

    if key.startswith("npc_"):
        return Geometry("single", TARGET_SIZE, TARGET_SIZE, 1)

    canvas = default_canvas_size(key)
    return Geometry("single", canvas, canvas, 1)


def process_tile(
    key: str,
    rgba: list[tuple[int, int, int, int]],
    width: int,
    height: int,
    palette: list[tuple[int, int, int]],
) -> bytes:
    rgb = [(r, g, b) for r, g, b, _ in rgba]
    resized = resize_nearest_rgb(rgb, width, height, TARGET_SIZE, TARGET_SIZE)
    blended = _blend_seams(resized, TARGET_SIZE)
    active_palette = select_palette(key, palette)
    pixels = [(*nearest_palette_color(color, active_palette), 255) for color in blended]

    if is_floor_key(key):
        pixels = _enforce_floor_luminance(pixels, palette)

    return encode_png(TARGET_SIZE, pixels)


def _blend_seams(
    pixels: list[tuple[int, int, int]],
    size: int,
    band: int = SEAM_BLEND_BAND,
) -> list[tuple[int, int, int]]:
    """Mirror/offset seam blending across opposite edges so the tile wraps seamlessly."""
    out = list(pixels)
    effective_band = max(1, min(band, size // 2))

    def mix(a: tuple[int, int, int], b: tuple[int, int, int], weight: float) -> tuple[int, int, int]:
        return (
            int(round(a[0] * (1.0 - weight) + b[0] * weight)),
            int(round(a[1] * (1.0 - weight) + b[1] * weight)),
            int(round(a[2] * (1.0 - weight) + b[2] * weight)),
        )

    for offset in range(effective_band):
        weight = (effective_band - offset) / (2.0 * effective_band)

        for y in range(size):
            left_index = (y * size) + offset
            right_index = (y * size) + (size - 1 - offset)
            left = out[left_index]
            right = out[right_index]
            out[left_index] = mix(left, right, weight)
            out[right_index] = mix(right, left, weight)

    for offset in range(effective_band):
        weight = (effective_band - offset) / (2.0 * effective_band)

        for x in range(size):
            top_index = (offset * size) + x
            bottom_index = ((size - 1 - offset) * size) + x
            top = out[top_index]
            bottom = out[bottom_index]
            out[top_index] = mix(top, bottom, weight)
            out[bottom_index] = mix(bottom, top, weight)

    return out


def _enforce_floor_luminance(
    pixels: list[tuple[int, int, int, int]],
    palette: list[tuple[int, int, int]],
) -> list[tuple[int, int, int, int]]:
    lums = [luminance((r, g, b)) for r, g, b, _ in pixels]

    if not lums:
        return pixels

    span = max(lums) - min(lums)
    mean = sum(lums) / len(lums)

    if span <= FLOOR_MAX_SPAN and mean <= FLOOR_MAX_MEAN:
        return pixels

    ceiling = min(FLOOR_MAX_LUMINANCE, FLOOR_MAX_MEAN)
    low = max(0.0, (max(lums) if max(lums) <= ceiling else ceiling) - FLOOR_MAX_SPAN)
    candidates = [swatch for swatch in palette if low <= luminance(swatch) <= ceiling]

    if not candidates:
        candidates = [min(palette, key=luminance)]

    return [
        (*nearest_palette_color((r, g, b), candidates), 255) if a else (0, 0, 0, 0)
        for r, g, b, a in pixels
    ]


def process_image(
    key: str,
    source: Path,
    palette: list[tuple[int, int, int]],
    target: Path,
) -> bytes:
    data = source.read_bytes()
    width, height = parse_image_size(source, data)
    rgba = _decode_rgba(source, width, height)

    if is_tile_key(key):
        return process_tile(key, rgba, width, height, palette)

    geometry = resolve_geometry(key, target)

    if geometry.kind == "sheet":
        expected_width = geometry.frame_width * geometry.frames
        expected_height = geometry.frame_height
        actual_width = width
        actual_height = height

        if actual_width != expected_width or actual_height != expected_height:
            if actual_width == actual_height or actual_width % actual_height != 0:
                reason = (
                    f"a single {actual_width}x{actual_height} frame cannot be expanded; "
                    f"supply a complete {geometry.frames}-frame {expected_width}x{expected_height} strip"
                )
            else:
                reason = (
                    f"supplied strip {actual_width}x{actual_height} does not match the expected "
                    f"{geometry.frames}-frame {expected_width}x{expected_height} sheet"
                )

            raise IngestError(
                f"Rejected '{source.name}' for '{key}': {reason}. "
                "No animation frames are synthesized; the existing asset is left untouched."
            )

        sheet: list[tuple[int, int, int, int]] = [(0, 0, 0, 0)] * (expected_width * expected_height)
        frame_width = geometry.frame_width
        frame_height = geometry.frame_height

        for frame in range(geometry.frames):
            cell: list[tuple[int, int, int, int]] = []

            for y in range(frame_height):
                row = y * actual_width + frame * frame_width

                for x in range(frame_width):
                    cell.append(rgba[row + x])

            try:
                rendered = _render_cutout(key, cell, frame_width, frame_height, palette, frame_width, frame_height)
            except IngestError as error:
                raise IngestError(
                    f"Rejected '{source.name}' for '{key}': frame {frame} is invalid ({error}). "
                    "Every frame of a sheet must be supplied; the existing asset is left untouched."
                ) from error

            _paste(sheet, expected_width, rendered, frame_width, frame_height, frame * frame_width, 0)

        return encode_png_rect(expected_width, expected_height, sheet)

    canvas_width = geometry.frame_width
    canvas_height = geometry.frame_height

    try:
        rendered_single = _render_cutout(key, rgba, width, height, palette, canvas_width, canvas_height)
    except IngestError as error:
        if str(error) == "fully transparent after background removal":
            raise IngestError(
                f"Rejected '{source.name}' for '{key}': image is fully transparent after background removal."
            ) from error

        raise

    return encode_png_rect(canvas_width, canvas_height, rendered_single)


def peak_target_dbfs(key: str) -> float:
    if key.startswith("sfx_step_") or key.startswith("ambient_") or key.startswith("bgm_"):
        return SOFT_PEAK_DBFS

    return SFX_PEAK_DBFS


def encode_wav(samples: list[float], sample_rate: int) -> bytes:
    frames = bytearray()

    for sample in samples:
        value = max(-32768, min(32767, int(round(sample * 32767.0))))
        frames.extend(struct.pack("<h", value))

    buffer = io.BytesIO()

    with wave.open(buffer, "wb") as handle:
        handle.setnchannels(1)
        handle.setsampwidth(2)
        handle.setframerate(sample_rate)
        handle.writeframes(bytes(frames))

    return buffer.getvalue()


def process_audio(key: str, source: Path) -> bytes:
    decoded = run_ffmpeg(
        [
            "-i",
            str(source),
            "-vn",
            "-map",
            "0:a:0",
            "-ac",
            "1",
            "-ar",
            str(AUDIO_RATE),
            "-f",
            "f32le",
            "-",
        ],
        f"decoding audio '{source.name}'",
    )

    if not decoded or len(decoded) % 4 != 0:
        raise IngestError(f"Decoded audio '{source.name}' is empty or malformed.")

    samples = [value[0] for value in struct.iter_unpack("<f", decoded)]
    threshold = 10.0 ** (SILENCE_DBFS / 20.0)
    first = 0

    while first < len(samples):
        value = samples[first]

        if math.isfinite(value) and abs(value) >= threshold:
            break

        first += 1

    last = len(samples) - 1

    while last >= first:
        value = samples[last]

        if math.isfinite(value) and abs(value) >= threshold:
            break

        last -= 1

    if first > last:
        raise IngestError(f"Incoming WAV '{source.name}' is entirely below the {SILENCE_DBFS} dBFS silence floor.")

    trimmed = samples[first : last + 1]
    peak = max(abs(sample) for sample in trimmed)

    if peak <= 0.0:
        raise IngestError(f"Incoming WAV '{source.name}' has no measurable signal.")

    target_amplitude = 10.0 ** (peak_target_dbfs(key) / 20.0)
    scale = target_amplitude / peak
    normalized = [sample * scale for sample in trimmed]

    return encode_wav(normalized, AUDIO_RATE)


@dataclass(frozen=True)
class IncomingFile:
    path: Path
    key: str
    target: str


def collect_inputs(
    incoming: Path,
    manifest: dict[str, str],
) -> tuple[list[IncomingFile], list[tuple[Path, str]]]:
    """Resolve every incoming file independently; never abort the whole batch per file."""

    if not incoming.exists():
        return [], []

    if not incoming.is_dir():
        raise IngestError(f"Incoming path '{incoming}' is not a directory.")

    files = sorted(
        (path for path in incoming.iterdir() if path.is_file() and path.name not in IGNORED_NAMES),
        key=lambda path: path.name.lower(),
    )

    resolved: list[IncomingFile] = []
    rejected: list[tuple[Path, str]] = []
    grouped: dict[str, list[Path]] = {}

    for path in files:
        try:
            key = resolve_key(path.name, manifest)
        except IngestError as error:
            rejected.append((path, str(error)))
            continue

        grouped.setdefault(key, []).append(path)

    for key in sorted(grouped):
        group = grouped[key]

        if len(group) > 1:
            names = " and ".join(f"'{path.name}'" for path in group)
            message = f"Ambiguous incoming assets: {names} both map to manifest key '{key}'."

            for path in group:
                rejected.append((path, message))

            continue

        resolved.append(IncomingFile(group[0], key, manifest[key]))

    return resolved, rejected


def ingest(repo_root: Path) -> int:
    if shutil.which("ffmpeg") is None:
        raise IngestError("ffmpeg is required to decode incoming images and audio.")

    palette = load_palette(repo_root / PALETTE_RELATIVE)
    manifest = load_manifest(repo_root / MANIFEST_RELATIVE)
    raw_root = (repo_root / RAW_CONTENT_RELATIVE).resolve()
    incoming = repo_root / INCOMING_RELATIVE
    inputs, rejected = collect_inputs(incoming, manifest)

    if not inputs and not rejected:
        print("No incoming assets to ingest.")
        return 0

    for path, message in rejected:
        print(f"REJECTED {path.name}: {message}", file=sys.stderr)

    accepted = 0
    failed = 0

    for item in inputs:
        target = (raw_root / item.target).resolve()

        try:
            if raw_root not in target.parents:
                raise IngestError(
                    f"Manifest path for '{item.key}' escapes the raw content directory: '{item.target}'."
                )

            suffix = item.path.suffix.lower()

            if suffix in IMAGE_EXTENSIONS:
                payload = process_image(item.key, item.path, palette, target)
            else:
                payload = process_audio(item.key, item.path)
        except IngestError as error:
            failed += 1
            print(f"REJECTED {item.path.name}: {error}", file=sys.stderr)
            continue

        # Write only after a full pass; the incoming file stays on any rejection.
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(payload)
        item.path.unlink()
        accepted += 1
        print(
            f"ACCEPTED {item.path.name} -> {item.key} "
            f"({target.relative_to(raw_root).as_posix()}, {len(payload)} bytes)"
        )

    rejected_count = len(rejected) + failed

    if rejected_count:
        print(
            f"Bulk ingest: {accepted} accepted, {rejected_count} rejected; "
            "rejected inputs kept in Incoming."
        )
        return 1

    print(f"Ingested {accepted} asset(s); processed inputs removed from Incoming.")
    return 0


# ---------------------------------------------------------------------------
# Self-contained verification sample (--verify-sample)
# ---------------------------------------------------------------------------

def _decode_png_rgba(data: bytes) -> tuple[int, int, list[tuple[int, int, int, int]]]:
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise AssertionError("Not a PNG file.")

    offset = 8
    width = height = 0
    idat = bytearray()

    while offset + 8 <= len(data):
        length = struct.unpack(">I", data[offset : offset + 4])[0]
        kind = data[offset + 4 : offset + 8]
        payload = data[offset + 8 : offset + 8 + length]
        offset += 12 + length

        if kind == b"IHDR":
            width, height, bit_depth, color_type, _, _, interlace = struct.unpack(">IIBBBBB", payload)
            if (bit_depth, color_type, interlace) != (8, 6, 0):
                raise AssertionError("Unexpected PNG header format.")
        elif kind == b"IDAT":
            idat.extend(payload)
        elif kind == b"IEND":
            break

    raw = zlib.decompress(bytes(idat))
    stride = width * 4
    pixels: list[tuple[int, int, int, int]] = []
    cursor = 0

    for _ in range(height):
        if raw[cursor] != 0:
            raise AssertionError("Unsupported PNG row filter in ingest output.")
        cursor += 1
        row = raw[cursor : cursor + stride]
        cursor += stride

        for x in range(0, stride, 4):
            pixels.append((row[x], row[x + 1], row[x + 2], row[x + 3]))

    return width, height, pixels


def _sample_palette_pixels(pixels: list[tuple[int, int, int, int]], palette: list[tuple[int, int, int]]) -> None:
    palette_set = set(palette)

    for r, g, b, a in pixels:
        if a == 0:
            continue
        if (r, g, b) not in palette_set:
            raise AssertionError(f"Output pixel ({r},{g},{b}) is not on the Vaelmoor palette.")


def _sample_canvas_alpha(pixels: list[tuple[int, int, int, int]], width: int, height: int) -> None:
    if pixels[0][3] != 0 or pixels[width - 1][3] != 0 or pixels[(height - 1) * width][3] != 0 or pixels[-1][3] != 0:
        raise AssertionError("Output sprite has an opaque corner.")


def _sample_bounds(pixels: list[tuple[int, int, int, int]], width: int, height: int) -> tuple[int, int, int, int]:
    bounds = _opaque_bounds(pixels, width, height)

    if bounds is None:
        raise AssertionError("Output sprite is fully transparent.")

    return bounds


def _write_fixture_png(path: Path, width: int, height: int, painter) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pixels = [painter(x, y) for y in range(height) for x in range(width)]
    path.write_bytes(encode_png_rect(width, height, pixels))


def _write_fixture_manifest(root: Path, entries: dict[str, str]) -> None:
    directory = root / MANIFEST_RELATIVE.parent
    directory.mkdir(parents=True, exist_ok=True)
    payload = {"assets": [{"key": key, "path": path} for key, path in entries.items()]}
    (directory / MANIFEST_RELATIVE.name).write_text(json.dumps(payload, indent=2), encoding="utf-8")


def _fixture_palette(root: Path, palette_path: Path) -> list[tuple[int, int, int]]:
    target = root / PALETTE_RELATIVE
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(palette_path, target)
    return load_palette(target)


def _run_fixture_ingest(root: Path) -> tuple[int, str]:
    diagnostics = io.StringIO()

    with contextlib.redirect_stderr(diagnostics):
        try:
            return ingest(root), diagnostics.getvalue()
        except IngestError as error:
            return 2, diagnostics.getvalue() + str(error)


def verify_sample(palette_path: Path) -> int:
    palette = load_palette(palette_path)

    with tempfile.TemporaryDirectory(prefix="vaelmoor-ingest-sample-") as temporary:
        root = Path(temporary)
        _fixture_palette(root, palette_path)

        # --- Positive samples: cutout, icon, floor tile ---
        positive = root / "positive"
        _fixture_palette(positive, palette_path)
        _write_fixture_manifest(
            positive,
            {
                "enemy_sample": "Sprites/enemy_sample.png",
                "icon_sample": "Sprites/icon_sample.png",
                "zone_camp_ground": "Sprites/zone_camp_ground.png",
            },
        )
        incoming = positive / INCOMING_RELATIVE

        body_color = palette[1]
        icon_color = palette[14]

        def enemy_painter(x: int, y: int) -> tuple[int, int, int, int]:
            # 512x512 magenta canvas with a blob and near-magenta fringe (within tolerance 38).
            if 160 <= x <= 350 and 120 <= y <= 430:
                return (*body_color, 255)
            if (155 <= x <= 159 or 351 <= x <= 355) and 120 <= y <= 430:
                return (245, 20, 245, 255)  # fringe within tolerance 38 of #FF00FF
            return (255, 0, 255, 255)

        def icon_painter(x: int, y: int) -> tuple[int, int, int, int]:
            if 64 <= x <= 191 and 64 <= y <= 191:
                return (*icon_color, 255)
            return (255, 0, 255, 255)

        def floor_painter(x: int, y: int) -> tuple[int, int, int, int]:
            base = palette[(x // 16 + y // 16) % 4]
            shade = 6 if (x + y) % 5 == 0 else 0
            return (
                max(0, base[0] - shade),
                max(0, base[1] - shade),
                max(0, base[2] - shade),
                255,
            )

        _write_fixture_png(incoming / "enemy_sample.png", 512, 512, enemy_painter)
        _write_fixture_png(incoming / "icon_sample.png", 256, 256, icon_painter)
        _write_fixture_png(incoming / "zone_camp_ground.png", 256, 256, floor_painter)

        code, message = _run_fixture_ingest(positive)
        if code != 0:
            print(f"verify-sample FAIL: positive ingest failed: {message}", file=sys.stderr)
            return 1

        raw = positive / RAW_CONTENT_RELATIVE

        # Cutout checks
        enemy_path = raw / "Sprites" / "enemy_sample.png"
        en_width, en_height, enemy_pixels = _decode_png_rgba(enemy_path.read_bytes())
        if (en_width, en_height) != (128, 128):
            raise AssertionError(f"enemy_sample expected 128x128, got {en_width}x{en_height}.")
        if any(pixel[3] not in (0, 255) for pixel in enemy_pixels):
            raise AssertionError("enemy_sample has non-binary alpha.")
        _sample_canvas_alpha(enemy_pixels, en_width, en_height)
        _sample_palette_pixels(enemy_pixels, palette)
        left, top, right, bottom = _sample_bounds(enemy_pixels, en_width, en_height)
        height = bottom - top + 1
        if not (84 <= height <= 96):
            raise AssertionError(f"enemy_sample body height {height} is outside 84-96 px.")
        if bottom != 108:
            raise AssertionError(f"enemy_sample lowest opaque row is {bottom}; expected 108.")
        centroid_x = (left + right) / 2.0
        if abs(centroid_x - 64.0) > 2.0:
            raise AssertionError(f"enemy_sample bbox centre x={centroid_x}; expected 64.")
        if any(r >= 245 and g <= 10 and b >= 245 for r, g, b, a in enemy_pixels if a != 0):
            raise AssertionError("enemy_sample still contains magenta background pixels.")
        if any((r, g, b) == (245, 20, 245) for r, g, b, a in enemy_pixels if a != 0):
            raise AssertionError("enemy_sample still contains chroma fringe pixels.")
        print("verify-sample PASS: cutout (128x128, 90px body, bottom y=108, binary alpha, trimmed, outlined)")

        # Icon checks
        icon_path = raw / "Sprites" / "icon_sample.png"
        ic_width, ic_height, icon_pixels = _decode_png_rgba(icon_path.read_bytes())
        if (ic_width, ic_height) != (64, 64):
            raise AssertionError(f"icon_sample expected 64x64, got {ic_width}x{ic_height}.")
        _sample_canvas_alpha(icon_pixels, ic_width, ic_height)
        _sample_palette_pixels(icon_pixels, palette)
        i_left, i_top, i_right, i_bottom = _sample_bounds(icon_pixels, ic_width, ic_height)
        if i_left < 4 or i_top < 4 or i_right > 59 or i_bottom > 59:
            raise AssertionError("icon_sample breaks the 4px margin inside 64x64.")
        print("verify-sample PASS: icon (64x64, 4px margin, palette-clean cutout)")

        # Floor tile checks
        floor_path = raw / "Sprites" / "zone_camp_ground.png"
        fl_width, fl_height, floor_pixels = _decode_png_rgba(floor_path.read_bytes())
        if (fl_width, fl_height) != (128, 128):
            raise AssertionError(f"zone_camp_ground expected 128x128, got {fl_width}x{fl_height}.")
        if any(pixel[3] != 255 for pixel in floor_pixels):
            raise AssertionError("zone_camp_ground must stay fully opaque.")
        _sample_palette_pixels(floor_pixels, palette)
        lums = [luminance((r, g, b)) for r, g, b, _ in floor_pixels]
        if max(lums) - min(lums) > FLOOR_MAX_SPAN:
            raise AssertionError("zone_camp_ground luminance span exceeds 70.")
        if sum(lums) / len(lums) > FLOOR_MAX_MEAN:
            raise AssertionError("zone_camp_ground mean luminance exceeds 90.")
        print("verify-sample PASS: floor tile (128x128 opaque, seamless palette, luminance clamped)")

        # --- Negative sample: single frame targeting a multi-frame sheet ---
        negative = root / "negative"
        _fixture_palette(negative, palette_path)
        _write_fixture_manifest(negative, {"player_sheet_sample": "Sprites/player_sheet_sample.png"})
        existing_path = negative / RAW_CONTENT_RELATIVE / "Sprites" / "player_sheet_sample.png"
        existing_path.parent.mkdir(parents=True, exist_ok=True)
        existing_pixels = [(*palette[0], 255)] * (1024 * 128)
        existing_bytes = encode_png_rect(1024, 128, existing_pixels)
        existing_path.write_bytes(existing_bytes)

        incoming_negative = negative / INCOMING_RELATIVE
        _write_fixture_png(incoming_negative / "player_sheet_sample.png", 512, 512, enemy_painter)

        code, message = _run_fixture_ingest(negative)
        if code == 0:
            print("verify-sample FAIL: single-frame base targeting a sheet was accepted.", file=sys.stderr)
            return 1
        if "sheet" not in message.lower() or "player_sheet_sample" not in message:
            print(f"verify-sample FAIL: rejection message unclear: {message}", file=sys.stderr)
            return 1
        if existing_path.read_bytes() != existing_bytes:
            print("verify-sample FAIL: existing multi-frame asset was modified on rejection.", file=sys.stderr)
            return 1
        if not (incoming_negative / "player_sheet_sample.png").exists():
            print("verify-sample FAIL: rejected incoming file was removed.", file=sys.stderr)
            return 1
        print("verify-sample PASS: frame-mismatch rejected (single frame vs multi-frame sheet), existing asset untouched")

    print("verify-sample: all checks passed.")
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Ingest external Vaelmoor sprites and audio.")
    parser.add_argument(
        "--repo-root",
        type=Path,
        default=REPO_ROOT,
        help="Repository root containing docs/ and src/ (defaults to this script's repository).",
    )
    parser.add_argument(
        "--verify-sample",
        action="store_true",
        help="Run the self-contained sample verification (cutouts, icons, floor tiles, frame-mismatch rejection).",
    )
    parser.add_argument(
        "--all-incoming",
        action="store_true",
        help="Bulk mode: process every PNG/JPEG/WAV in Incoming with per-file accept/reject report (default when no flag is given).",
    )
    args = parser.parse_args(argv)

    try:
        if args.verify_sample:
            return verify_sample(args.repo_root.resolve() / PALETTE_RELATIVE)

        return ingest(args.repo_root.resolve())
    except IngestError as error:
        print(f"ingest_assets: error: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
