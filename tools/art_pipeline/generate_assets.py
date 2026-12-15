#!/usr/bin/env python3
"""Deterministic art/audio pipeline for Vaelmoor (T6.3).

Generates every raw asset the asset manifest points at, using only the Python
standard library plus ffmpeg for Ogg Vorbis encoding:

  * 64x64 RGBA sprites in ``Content/Raw/Sprites`` following the style lock in
    ``docs/art_bible_prompts.md`` (3/4 top-down, 42-48 px body, feet at y=54,
    hard alpha, 1 px ``#121016`` outline).
  * Fully opaque, seamless 64x64 ground and wall tiles.
  * 44.1 kHz mono PCM WAV one-shots with no leading silence.
  * 30-60 s seamless Ogg Vorbis ambient loops normalised to -18 LUFS with a static EBU R128
    measurement and gain trim.

The script is intentionally reproducible: every random source is seeded, the
PNG encoder is byte-stable and the audio synthesis is sample-deterministic.
Run it from the repository root:

    python3 tools/art_pipeline/generate_assets.py

It is a development tool: the generator is NOT loaded by the game and is not
part of the runtime build.
"""

from __future__ import annotations

import math
import random
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import wave
import zlib
from pathlib import Path

SIZE = 64
DARK = (0x12, 0x10, 0x16)

REPO_ROOT = Path(__file__).resolve().parents[2]
SPRITE_DIR = REPO_ROOT / "src" / "Vaelmoor" / "Content" / "Raw" / "Sprites"
AUDIO_DIR = REPO_ROOT / "src" / "Vaelmoor" / "Content" / "Raw" / "Audio"


# ---------------------------------------------------------------------------
# Palette (style-locked, docs/art_bible_prompts.md)
# ---------------------------------------------------------------------------

STEEL = (0x53, 0x5D, 0x6B)
STEEL_LIGHT = (0x7A, 0x86, 0x95)
STEEL_DARK = (0x39, 0x40, 0x4B)
SLATE = (0x3F, 0x4A, 0x59)
CRIMSON = (0x8A, 0x2F, 0x36)
CRIMSON_DARK = (0x5A, 0x1F, 0x26)
AMBER = (0xF2, 0xA1, 0x3C)
AMBER_LIGHT = (0xFF, 0xD2, 0x7A)
LEATHER = (0x3B, 0x31, 0x28)
LEATHER_LIGHT = (0x5C, 0x4A, 0x38)
MOSS = (0x46, 0x55, 0x3F)
MOSS_LIGHT = (0x6D, 0x7A, 0x55)
MOSS_DARK = (0x30, 0x3B, 0x2E)
BONE = (0xCF, 0xC6, 0xB4)
BONE_DARK = (0x9C, 0x93, 0x82)
ASH = (0x63, 0x5A, 0x4E)
ASH_LIGHT = (0x83, 0x78, 0x68)
RUST = (0x7A, 0x3A, 0x32)
RUST_DARK = (0x51, 0x26, 0x24)
GHOUL = (0x8C, 0x94, 0x88)
GHOUL_DARK = (0x5F, 0x68, 0x5F)
TEAL = (0x4F, 0x8F, 0x7A)
TEAL_LIGHT = (0x7F, 0xCF, 0xB8)
TEAL_DARK = (0x2E, 0x5E, 0x51)
WOOD = (0x5A, 0x41, 0x2E)
WOOD_DARK = (0x3B, 0x2A, 0x1E)
WOOD_LIGHT = (0x7A, 0x5C, 0x40)
STONE = (0x4A, 0x4C, 0x52)
STONE_LIGHT = (0x68, 0x6B, 0x71)
STONE_DARK = (0x32, 0x34, 0x3A)
SKIN = (0xC2, 0xA1, 0x82)
SKIN_DARK = (0x93, 0x75, 0x5C)


# ---------------------------------------------------------------------------
# PNG encoder / tiny raster canvas
# ---------------------------------------------------------------------------


class Canvas:
    """64x64 straight-alpha RGBA canvas with the primitives the sprites need."""

    def __init__(self, size: int = SIZE) -> None:
        self.size = size
        self.px: list[list[tuple[int, int, int, int] | None]] = [
            [None] * size for _ in range(size)
        ]

    def put(self, x: int, y: int, color: tuple[int, int, int], alpha: int = 255) -> None:
        if 0 <= x < self.size and 0 <= y < self.size:
            self.px[y][x] = (color[0], color[1], color[2], alpha)

    def rect(self, x0: int, y0: int, x1: int, y1: int, color: tuple[int, int, int]) -> None:
        for y in range(min(y0, y1), max(y0, y1) + 1):
            for x in range(min(x0, x1), max(x0, x1) + 1):
                self.put(x, y, color)

    def ellipse(
        self,
        cx: float,
        cy: float,
        rx: float,
        ry: float,
        color: tuple[int, int, int],
    ) -> None:
        if rx <= 0 or ry <= 0:
            return

        for y in range(int(math.floor(cy - ry)), int(math.ceil(cy + ry)) + 1):
            for x in range(int(math.floor(cx - rx)), int(math.ceil(cx + rx)) + 1):
                dx = (x - cx) / rx
                dy = (y - cy) / ry

                if (dx * dx) + (dy * dy) <= 1.0:
                    self.put(x, y, color)

    def poly(self, points: list[tuple[float, float]], color: tuple[int, int, int]) -> None:
        if len(points) < 3:
            return

        min_y = max(0, int(math.floor(min(p[1] for p in points))))
        max_y = min(self.size - 1, int(math.ceil(max(p[1] for p in points))))

        for y in range(min_y, max_y + 1):
            scan = y + 0.5
            nodes: list[float] = []

            for i in range(len(points)):
                x0, y0 = points[i]
                x1, y1 = points[(i + 1) % len(points)]

                if (y0 <= scan < y1) or (y1 <= scan < y0):
                    nodes.append(x0 + ((scan - y0) / (y1 - y0)) * (x1 - x0))

            nodes.sort()

            for i in range(0, len(nodes) - 1, 2):
                left = int(math.floor(nodes[i] + 0.5))
                right = int(math.ceil(nodes[i + 1] - 0.5))

                for x in range(left, right + 1):
                    self.put(x, y, color)

    def line(
        self,
        x0: int,
        y0: int,
        x1: int,
        y1: int,
        color: tuple[int, int, int],
        thickness: int = 1,
    ) -> None:
        dx = abs(x1 - x0)
        dy = -abs(y1 - y0)
        sx = 1 if x0 < x1 else -1
        sy = 1 if y0 < y1 else -1
        err = dx + dy
        half = thickness // 2

        while True:
            if thickness <= 1:
                self.put(x0, y0, color)
            else:
                self.rect(x0 - half, y0 - half, x0 + half, y0 + half, color)

            if x0 == x1 and y0 == y1:
                break

            doubled = 2 * err

            if doubled >= dy:
                err += dy
                x0 += sx

            if doubled <= dx:
                err += dx
                y0 += sy

    def shade(self) -> None:
        """Top-left key light plus a deterministic per-pixel value jitter."""
        occupied = [(x, y) for y in range(self.size) for x in range(self.size) if self.px[y][x]]
        if not occupied:
            return

        min_x = min(p[0] for p in occupied)
        max_x = max(p[0] for p in occupied)
        min_y = min(p[1] for p in occupied)
        max_y = max(p[1] for p in occupied)
        width = max(1, max_x - min_x)
        height = max(1, max_y - min_y)

        for x, y in occupied:
            r, g, b, a = self.px[y][x]  # type: ignore[misc]
            ramp = ((x - min_x) / width + (y - min_y) / height) * 0.5
            noise = _hash01(x, y) * 0.06 - 0.03
            factor = max(0.72, min(1.16, 1.12 - (ramp * 0.34) + noise))
            self.px[y][x] = (
                _clamp_byte(r * factor),
                _clamp_byte(g * factor),
                _clamp_byte(b * factor),
                a,
            )

    def outline(self, color: tuple[int, int, int] = DARK) -> None:
        """Recolours silhouette-edge pixels, producing a clean 1 px dark rim."""
        source = [row[:] for row in self.px]

        for y in range(self.size):
            for x in range(self.size):
                if source[y][x] is None:
                    continue

                edge = False

                for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
                    if not (0 <= nx < self.size and 0 <= ny < self.size) or source[ny][nx] is None:
                        edge = True
                        break

                if edge:
                    self.px[y][x] = (color[0], color[1], color[2], 255)

    def bbox(self) -> tuple[int, int, int, int] | None:
        xs: list[int] = []
        ys: list[int] = []

        for y in range(self.size):
            for x in range(self.size):
                if self.px[y][x] is not None and self.px[y][x][3] > 0:  # type: ignore[index]
                    xs.append(x)
                    ys.append(y)

        if not xs:
            return None

        return min(xs), min(ys), max(xs), max(ys)

    def rows(self) -> list[list[tuple[int, int, int, int]]]:
        return [[pixel if pixel is not None else (0, 0, 0, 0) for pixel in row] for row in self.px]


def _hash01(x: int, y: int, seed: int = 0x5EED) -> float:
    value = (x * 374761393 + y * 668265263 + seed * 1442695040888963407) & 0xFFFFFFFF
    value = (value ^ (value >> 13)) * 1274126177 & 0xFFFFFFFF
    return ((value ^ (value >> 16)) & 0xFFFFFF) / 0xFFFFFF


def _clamp_byte(value: float) -> int:
    return max(0, min(255, int(round(value))))


def _png_chunk(kind: bytes, payload: bytes) -> bytes:
    return (
        struct.pack(">I", len(payload))
        + kind
        + payload
        + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)
    )


def write_png(path: Path, rows: list[list[tuple[int, int, int, int]]]) -> None:
    height = len(rows)
    width = len(rows[0])
    raw = bytearray()

    for row in rows:
        raw.append(0)  # filter: none

        for r, g, b, a in row:
            raw.extend((r, g, b, a))

    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    payload = (
        b"\x89PNG\r\n\x1a\n"
        + _png_chunk(b"IHDR", header)
        + _png_chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + _png_chunk(b"IEND", b"")
    )
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(payload)


def scale_nearest(rows: list[list[tuple[int, int, int, int]]], factor: int) -> list[list[tuple[int, int, int, int]]]:
    result: list[list[tuple[int, int, int, int]]] = []

    for row in rows:
        expanded = [(r, g, b, a) for (r, g, b, a) in row for _ in range(factor)]
        for _ in range(factor):
            result.append(expanded)

    return result


# ---------------------------------------------------------------------------
# Character and prop sprites
# ---------------------------------------------------------------------------


def draw_humanoid(
    *,
    cloak: tuple[int, int, int],
    body: tuple[int, int, int],
    trim: tuple[int, int, int],
    leg: tuple[int, int, int],
    boot: tuple[int, int, int],
    head: tuple[int, int, int],
    accent: tuple[int, int, int] = AMBER,
    hood: bool = False,
    helmet: bool = False,
    hat: bool | tuple[int, int, int] = False,
    weapon: str = "sword",
    shield: bool = False,
    backpack: bool = False,
    staff: bool = False,
    face: tuple[int, int, int] = SKIN,
) -> Canvas:
    c = Canvas()

    # Cloak / coat behind the body.
    c.poly([(24, 21), (40, 21), (44, 38), (41, 50), (34, 47), (32, 50), (30, 47), (23, 50), (20, 38)], cloak)
    c.rect(24, 42, 40, 45, cloak)

    if backpack:
        c.ellipse(32, 30, 12, 12, LEATHER)
        c.rect(22, 26, 42, 34, LEATHER)
        c.rect(24, 22, 30, 26, LEATHER_LIGHT)

    # Legs and boots: the lowest row is the y=54 foot anchor.
    c.rect(25, 39, 30, 52, leg)
    c.rect(34, 39, 39, 52, leg)
    c.rect(24, 51, 30, 54, boot)
    c.rect(34, 51, 40, 54, boot)

    # Torso.
    c.rect(25, 21, 39, 41, body)
    c.rect(25, 21, 39, 24, trim)
    c.rect(26, 37, 38, 40, trim)

    # Arms.
    c.rect(21, 23, 25, 40, body)
    c.rect(39, 23, 43, 40, body)
    c.rect(20, 38, 25, 42, head if helmet else body)
    c.rect(39, 38, 44, 42, head if helmet else body)

    if shield:
        c.ellipse(20, 32, 6, 9, WOOD)
        c.ellipse(20, 32, 4, 7, STEEL_LIGHT)
        c.rect(19, 24, 21, 40, STEEL)

    # Head / headgear.
    if hood:
        c.ellipse(32, 16, 8, 9, cloak)
        c.ellipse(32, 17, 6, 7, (0x1C, 0x1F, 0x22))
        c.ellipse(32, 18, 5, 5, face)
        c.rect(27, 17, 37, 20, cloak)
    elif helmet:
        c.ellipse(32, 15, 7, 8, head)
        c.rect(26, 14, 38, 18, head)
        c.rect(27, 15, 37, 16, (0x16, 0x18, 0x1E))
        c.rect(31, 8, 33, 11, trim)
        c.rect(26, 19, 38, 21, STEEL_DARK)
    elif hat:
        c.ellipse(32, 16, 7, 7, head)
        c.poly([(21, 13), (43, 13), (39, 9), (32, 7), (25, 9)], hat if isinstance(hat, tuple) else head)
        c.rect(22, 13, 42, 14, trim)
        c.ellipse(32, 18, 5, 5, face)
    else:
        c.ellipse(32, 16, 7, 8, head)
        c.ellipse(32, 18, 5, 6, face)

    # Face shadow / eyes.
    c.rect(29, 17, 30, 18, DARK)
    c.rect(34, 17, 35, 18, DARK)

    # Gear.
    if weapon == "sword":
        c.line(44, 40, 50, 20, STEEL_LIGHT, 2)
        c.line(45, 40, 50, 22, STEEL)
        c.rect(42, 38, 47, 40, WOOD_DARK)
    elif weapon == "dagger":
        c.line(44, 38, 48, 29, STEEL_LIGHT, 2)
        c.rect(42, 37, 46, 39, LEATHER)
    elif weapon == "crossbow":
        c.line(21, 31, 43, 31, WOOD, 2)
        c.line(24, 26, 24, 36, WOOD_DARK, 2)
        c.line(40, 26, 40, 36, WOOD_DARK, 2)
        c.line(24, 26, 40, 36, BONE_DARK)
        c.line(24, 36, 40, 26, BONE_DARK)
        c.line(36, 31, 47, 31, STEEL_LIGHT, 1)
    elif weapon == "bow":
        for offset, dx in ((-8, 2), (-6, 1), (-3, 0), (0, 0), (3, 0), (6, 1), (8, 2)):
            c.put(44 + dx, 33 + offset, WOOD_LIGHT)
        c.line(44, 25, 44, 41, BONE_DARK)

    if staff:
        c.rect(45, 20, 47, 54, WOOD)
        c.ellipse(46, 18, 4, 4, TEAL)
        c.ellipse(46, 18, 2, 2, TEAL_LIGHT)

    # Off-hand lantern hanging at the belt, kept inside the silhouette.
    c.rect(28, 35, 35, 42, STEEL_DARK)

    c.shade()
    c.outline()

    # Accents survive the outline: bright eyes and the lantern core.
    if hood:
        c.put(30, 18, accent)
        c.put(34, 18, accent)

    c.rect(29, 36, 34, 41, accent)
    c.rect(30, 37, 31, 39, AMBER_LIGHT)
    c.put(32, 37, AMBER_LIGHT)

    return c


def draw_direwolf() -> Canvas:
    c = Canvas()
    # Tail sweeping to the upper left.
    c.poly([(22, 33), (25, 29), (16, 18), (14, 20), (19, 32)], ASH)
    # High shoulder hump / mane and body mass.
    c.ellipse(32, 26, 15, 17, ASH)
    c.ellipse(32, 21, 12, 11, ASH_LIGHT)
    c.ellipse(32, 30, 10, 12, (0x54, 0x4C, 0x41))

    # Pale bone ridge along the back, top reaches y=9.
    for index, x in enumerate((21, 26, 31, 36, 41)):
        top = 9 + (index % 2)
        c.poly([(x - 3, 19), (x, top), (x + 3, 19)], BONE_DARK)

    # Four tapered legs with broad paws on the y=54 line.
    for x, shade in ((19, ASH), (25, ASH_LIGHT), (36, ASH_LIGHT), (42, ASH)):
        c.poly([(x, 38), (x + 5, 38), (x + 6, 52), (x - 1, 52)], shade)
        c.rect(x - 2, 51, x + 6, 54, (0x3A, 0x32, 0x2B))
        c.put(x + 5, 50, BONE_DARK)
        c.put(x + 6, 50, BONE_DARK)

    # Dark mane framing the head.
    c.ellipse(32, 41, 12, 10, (0x3E, 0x36, 0x2E))
    # Head facing the camera, with a pale muzzle.
    c.ellipse(32, 43, 9, 7, ASH_LIGHT)
    c.poly([(25, 39), (19, 30), (30, 36)], ASH)
    c.poly([(39, 39), (45, 30), (34, 36)], ASH)
    c.poly([(21, 31), (18, 26), (25, 29)], (0x54, 0x4C, 0x41))
    c.poly([(43, 31), (46, 26), (39, 29)], (0x54, 0x4C, 0x41))
    c.ellipse(32, 49, 6, 5, BONE_DARK)
    c.rect(30, 50, 34, 54, (0x3A, 0x32, 0x2B))

    c.shade()
    c.outline()

    # Feral red eyes and pale fangs after the rim.
    c.put(28, 42, (0xC0, 0x3A, 0x2E))
    c.put(29, 42, (0xC0, 0x3A, 0x2E))
    c.put(35, 42, (0xC0, 0x3A, 0x2E))
    c.put(36, 42, (0xC0, 0x3A, 0x2E))
    c.put(29, 52, BONE)
    c.put(35, 52, BONE)
    return c


def draw_mireghoul() -> Canvas:
    c = Canvas()
    # Hunched back and tattered grave cloth.
    c.ellipse(32, 29, 12, 14, GHOUL_DARK)
    c.poly([(22, 30), (42, 30), (39, 46), (33, 40), (30, 47), (24, 43)], (0x3D, 0x44, 0x3E))
    # Long arms.
    c.rect(18, 24, 23, 49, GHOUL)
    c.rect(41, 24, 46, 49, GHOUL)
    c.rect(17, 47, 22, 52, GHOUL_DARK)
    c.rect(42, 47, 47, 52, GHOUL_DARK)
    # Legs.
    c.rect(26, 42, 30, 52, GHOUL_DARK)
    c.rect(34, 42, 38, 52, GHOUL_DARK)
    c.rect(24, 51, 30, 54, GHOUL)
    c.rect(34, 51, 40, 54, GHOUL)
    # Skull-like head, top at y=8.
    c.ellipse(32, 16, 8, 9, GHOUL)
    c.ellipse(32, 19, 5, 5, (0x53, 0x5A, 0x52))
    c.rect(29, 12, 35, 14, TEAL_DARK)
    c.rect(27, 7, 29, 11, BONE_DARK)
    c.rect(35, 7, 37, 11, BONE_DARK)
    # Ribs.
    for y in (25, 29, 33):
        c.rect(27, y, 37, y + 1, BONE_DARK)

    c.shade()
    c.outline()

    c.put(29, 16, TEAL_LIGHT)
    c.put(35, 16, TEAL_LIGHT)
    c.put(31, 22, TEAL)
    return c


def draw_cursedstag() -> Canvas:
    c = Canvas()
    # Lean cursed body with a hunched shoulder hump.
    c.ellipse(32, 30, 13, 12, ASH)
    c.ellipse(32, 25, 10, 9, ASH_LIGHT)
    c.ellipse(32, 33, 9, 9, (0x54, 0x4C, 0x41))
    # Twisted bone antlers, top at y=9.
    for side in (-1, 1):
        base_x = 32 + (side * 9)
        c.line(base_x, 18, base_x + (side * 4), 12, BONE_DARK, 2)
        c.line(base_x + (side * 4), 12, base_x + (side * 7), 9, BONE_DARK, 2)
        c.line(base_x + (side * 2), 15, base_x + (side * 8), 15, BONE, 2)
        c.line(base_x, 18, base_x + (side * 10), 19, BONE_DARK, 2)
    # Four tapered legs with broad hooves on the y=54 line.
    for x, shade in ((20, ASH), (26, ASH_LIGHT), (36, ASH_LIGHT), (42, ASH)):
        c.poly([(x, 38), (x + 5, 38), (x + 5, 52), (x - 1, 52)], shade)
        c.rect(x - 2, 51, x + 5, 54, (0x3A, 0x32, 0x2B))
    # Head facing the camera with a pale muzzle.
    c.ellipse(32, 43, 8, 7, ASH_LIGHT)
    c.ellipse(32, 49, 5, 5, BONE_DARK)
    c.rect(29, 51, 35, 54, (0x3A, 0x32, 0x2B))

    c.shade()
    c.outline()

    # Glowing cursed eyes after the rim.
    c.put(28, 42, (0xC0, 0x3A, 0x2E))
    c.put(29, 42, (0xC0, 0x3A, 0x2E))
    c.put(35, 42, (0xC0, 0x3A, 0x2E))
    c.put(36, 42, (0xC0, 0x3A, 0x2E))
    return c


def draw_swamplurker() -> Canvas:
    c = Canvas()
    # Huge hunched back draped in rotting mire cloth.
    c.ellipse(32, 30, 15, 14, GHOUL_DARK)
    c.poly([(18, 28), (46, 28), (42, 46), (36, 40), (32, 48), (27, 40), (22, 46)], (0x3D, 0x44, 0x3E))
    # Long grasping arms.
    c.rect(14, 26, 19, 50, GHOUL)
    c.rect(45, 26, 50, 50, GHOUL)
    c.rect(13, 48, 19, 53, GHOUL_DARK)
    c.rect(45, 48, 51, 53, GHOUL_DARK)
    # Short legs.
    c.rect(25, 42, 30, 52, GHOUL_DARK)
    c.rect(34, 42, 39, 52, GHOUL_DARK)
    c.rect(23, 51, 30, 54, GHOUL)
    c.rect(34, 51, 41, 54, GHOUL)
    # Low skull head with a bony crest, top at y=9.
    c.ellipse(32, 18, 8, 9, GHOUL)
    c.ellipse(32, 21, 5, 5, (0x53, 0x5A, 0x52))
    c.rect(27, 9, 29, 14, BONE_DARK)
    c.rect(35, 9, 37, 14, BONE_DARK)
    c.rect(31, 8, 33, 13, BONE)
    c.rect(29, 15, 35, 16, TEAL_DARK)
    # Ribs.
    for y in (27, 31, 35):
        c.rect(26, y, 38, y + 1, BONE_DARK)

    c.shade()
    c.outline()

    c.put(29, 18, TEAL_LIGHT)
    c.put(35, 18, TEAL_LIGHT)
    c.put(31, 24, TEAL)
    return c


def draw_campfire() -> Canvas:
    c = Canvas()
    # Stone ring.
    for angle in range(0, 360, 30):
        rad = math.radians(angle)
        c.ellipse(32 + math.cos(rad) * 18, 48 + math.sin(rad) * 7, 3, 2, STONE)
    # Logs.
    c.line(20, 52, 43, 42, WOOD, 4)
    c.line(44, 52, 21, 42, WOOD_DARK, 4)
    # Flames.
    c.poly([(32, 14), (39, 30), (36, 40), (32, 44), (28, 40), (25, 30)], (0xC8, 0x53, 0x27))
    c.poly([(32, 20), (37, 32), (34, 40), (32, 42), (29, 37), (27, 30)], AMBER)
    c.poly([(32, 27), (35, 34), (33, 40), (32, 41), (30, 36), (30, 31)], AMBER_LIGHT)
    # Embers.
    for x, y in ((24, 20), (40, 24), (19, 32), (45, 35), (36, 12)):
        c.put(x, y, AMBER_LIGHT)

    c.shade()
    c.outline()
    c.put(32, 34, (0xFF, 0xEF, 0xBE))
    return c


def draw_portal() -> Canvas:
    c = Canvas()
    c.ellipse(32, 32, 22, 24, TEAL_DARK)
    c.ellipse(32, 32, 19, 21, (0x18, 0x2A, 0x2C))
    c.ellipse(32, 32, 15, 17, TEAL)
    c.ellipse(32, 32, 11, 13, (0x12, 0x1E, 0x22))
    # Rune stones around the rim.
    for angle in range(0, 360, 45):
        rad = math.radians(angle)
        c.ellipse(32 + math.cos(rad) * 22, 32 + math.sin(rad) * 24, 3, 3, STONE_LIGHT)
    c.shade()
    c.outline()
    for x, y in ((32, 17), (44, 27), (32, 47), (20, 27), (38, 22), (26, 39)):
        c.put(x, y, TEAL_LIGHT)
    return c


def draw_loot() -> Canvas:
    c = Canvas()
    c.poly([(22, 36), (42, 36), (44, 45), (20, 45)], LEATHER_LIGHT)
    c.rect(21, 44, 43, 53, LEATHER)
    c.rect(21, 44, 43, 46, WOOD_DARK)
    c.rect(30, 40, 34, 47, AMBER)
    c.rect(31, 41, 33, 44, AMBER_LIGHT)
    c.rect(23, 48, 27, 50, RUST)
    c.rect(36, 48, 40, 50, RUST)
    c.shade()
    c.outline()
    c.put(32, 42, (0xFF, 0xF0, 0xC0))
    c.put(18, 32, AMBER_LIGHT)
    c.put(46, 34, AMBER)
    return c


def draw_marker() -> Canvas:
    c = Canvas()
    c.poly([(32, 8), (42, 20), (32, 32), (22, 20)], (0xC8, 0x8A, 0x2E))
    c.rect(30, 14, 34, 24, AMBER_LIGHT)
    c.rect(30, 27, 34, 31, AMBER_LIGHT)
    c.rect(31, 34, 33, 46, (0x8A, 0x5E, 0x2A))
    c.shade()
    c.outline()
    c.put(31, 17, (0xFF, 0xF0, 0xC8))
    return c


# ---------------------------------------------------------------------------
# Tiles, walls and ground
# ---------------------------------------------------------------------------


def _periodic_noise(x: int, y: int, seed: int) -> float:
    """Smooth, tileable 64-period value noise from a few sine octaves."""
    value = 0.0

    for kx, ky, amplitude in ((1, 1, 0.45), (2, 3, 0.25), (3, 2, 0.18), (5, 4, 0.12)):
        phase = ((seed * 37 + kx * 11 + ky * 7) % 360) * math.pi / 180.0
        value += math.sin((2.0 * math.pi * kx * x / SIZE) + phase) * math.cos(
            (2.0 * math.pi * ky * y / SIZE) + phase * 0.5
        ) * amplitude

    return value


def draw_ground(
    base: tuple[int, int, int],
    *,
    seed: int,
    amplitude: float,
    speckle: tuple[int, int, int],
    speckle_count: int,
    feature: str = "",
) -> Canvas:
    c = Canvas()

    for y in range(SIZE):
        for x in range(SIZE):
            noise = _periodic_noise(x, y, seed) * amplitude
            detail = (_hash01(x, y, seed) - 0.5) * amplitude * 0.35
            factor = 1.0 + noise + detail
            c.put(
                x,
                y,
                (
                    _clamp_byte(base[0] * factor),
                    _clamp_byte(base[1] * factor),
                    _clamp_byte(base[2] * factor),
                ),
            )

    rng = random.Random(seed)

    for _ in range(speckle_count):
        x = rng.randrange(4, SIZE - 4)
        y = rng.randrange(4, SIZE - 4)
        length = rng.randrange(1, 3)
        c.rect(x, y, x + length, y, speckle)

    if feature == "camp":
        # Trampled dirt, a few pebbles and a hint of grass.
        for cx, cy in ((14, 18), (47, 41), (30, 52), (52, 12)):
            c.ellipse(cx, cy, 3, 2, (0x4A, 0x47, 0x3E))
            c.ellipse(cx - 1, cy - 1, 2, 1, (0x5A, 0x57, 0x4C))
        for x, y in ((8, 44), (11, 42), (55, 24), (57, 27)):
            c.put(x, y, MOSS_DARK)
            c.put(x + 1, y - 1, MOSS_DARK)
    elif feature == "woods":
        # Curled roots and moss patches that wrap safely inside the tile.
        for points in (
            [(4, 50), (14, 47), (20, 51), (28, 48)],
            [(36, 10), (43, 14), (50, 11), (58, 15)],
        ):
            for i in range(len(points) - 1):
                c.line(points[i][0], points[i][1], points[i + 1][0], points[i + 1][1], WOOD_DARK, 2)
        for cx, cy in ((12, 20), (46, 38), (30, 8)):
            c.ellipse(cx, cy, 4, 3, MOSS_DARK)
            c.ellipse(cx - 1, cy - 1, 2, 1, MOSS)
    elif feature == "swamp":
        # Shallow mire puddles with a teal rim.
        for cx, cy, rx, ry in ((18, 20, 8, 4), (46, 44, 9, 5), (34, 8, 6, 3)):
            c.ellipse(cx, cy, rx + 1, ry + 1, (0x2C, 0x33, 0x2D))
            c.ellipse(cx, cy, rx, ry, (0x33, 0x45, 0x40))
            c.ellipse(cx - 1, cy - 1, rx - 3, ry - 2, (0x3B, 0x55, 0x4C))
            c.put(cx - 2, cy - 1, TEAL_DARK)
        for x, y in ((10, 38), (52, 16), (26, 56)):
            c.rect(x, y, x + 1, y + 1, (0x5E, 0x5A, 0x50))

    return c


def draw_wall(kind: str) -> Canvas:
    c = Canvas()

    if kind == "world":
        c.rect(0, 0, 63, 63, STONE_DARK)
        for row in range(4):
            offset = 0 if row % 2 == 0 else 8
            for col in range(4):
                x0 = offset + col * 16
                c.rect(x0 + 1, row * 16 + 1, x0 + 15, row * 16 + 15, STONE)
                c.rect(x0 + 1, row * 16 + 1, x0 + 15, row * 16 + 3, STONE_LIGHT)
    elif kind == "camp":
        # Vertical palisade logs bound with iron bands.
        c.rect(0, 0, 63, 63, WOOD_DARK)
        for index in range(8):
            x = index * 8
            c.rect(x + 1, 0, x + 7, 63, WOOD if index % 2 == 0 else WOOD_LIGHT)
            c.rect(x + 1, 0, x + 2, 63, WOOD_LIGHT)
            c.rect(x + 6, 0, x + 7, 63, WOOD_DARK)
        c.rect(0, 12, 63, 15, STEEL_DARK)
        c.rect(0, 48, 63, 51, STEEL_DARK)
        c.rect(0, 12, 63, 12, STEEL)
    elif kind == "woods":
        # Mossy dark stone with creeping roots.
        c.rect(0, 0, 63, 63, STONE_DARK)
        for row in range(4):
            for col in range(4):
                x0 = col * 16 + (8 if row % 2 else 0)
                c.rect(x0 + 1, row * 16 + 1, x0 + 14, row * 16 + 14, (0x3E, 0x46, 0x40))
                c.rect(x0 + 1, row * 16 + 1, x0 + 14, row * 16 + 2, (0x55, 0x5F, 0x52))
        for points in ([(2, 10), (14, 18), (8, 32), (20, 44), (14, 62)], [(48, 0), (42, 14), (54, 26), (46, 40)]):
            for i in range(len(points) - 1):
                c.line(points[i][0], points[i][1], points[i + 1][0], points[i + 1][1], WOOD_DARK, 3)
        for cx, cy in ((10, 52), (50, 8), (30, 28), (58, 54)):
            c.ellipse(cx, cy, 5, 3, MOSS_DARK)
            c.ellipse(cx - 1, cy - 1, 3, 2, MOSS)
    elif kind == "swamp":
        # Cracked, water-stained stone with necrotic slime and bone.
        c.rect(0, 0, 63, 63, (0x35, 0x3A, 0x36))
        for row in range(4):
            for col in range(4):
                x0 = col * 16 + (8 if row % 2 else 0)
                c.rect(x0 + 1, row * 16 + 1, x0 + 14, row * 16 + 14, (0x43, 0x4A, 0x44))
                c.rect(x0 + 1, row * 16 + 1, x0 + 14, row * 16 + 2, (0x59, 0x63, 0x58))
        c.line(6, 4, 20, 26, (0x28, 0x2D, 0x29), 2)
        c.line(20, 26, 12, 46, (0x28, 0x2D, 0x29), 2)
        c.line(44, 2, 38, 22, (0x28, 0x2D, 0x29), 2)
        c.line(38, 22, 52, 40, (0x28, 0x2D, 0x29), 2)
        for cx, cy in ((14, 44), (48, 52), (44, 14)):
            c.ellipse(cx, cy, 6, 3, TEAL_DARK)
            c.ellipse(cx - 1, cy - 1, 4, 2, TEAL)
        for x, y in ((10, 14), (28, 50), (54, 34), (34, 16)):
            c.rect(x, y, x + 2, y + 1, BONE_DARK)

    c.shade()
    return c


# ---------------------------------------------------------------------------
# Sprite registry
# ---------------------------------------------------------------------------


def build_sprites() -> dict[str, Canvas]:
    sprites: dict[str, Canvas] = {}

    sprites["player_vanguard"] = draw_humanoid(
        cloak=CRIMSON_DARK,
        body=STEEL,
        trim=CRIMSON,
        leg=STEEL_DARK,
        boot=(0x26, 0x2A, 0x30),
        head=STEEL_LIGHT,
        helmet=True,
        shield=True,
    )
    sprites["player_stalker"] = draw_humanoid(
        cloak=MOSS_DARK,
        body=LEATHER,
        trim=CRIMSON_DARK,
        leg=(0x2B, 0x2A, 0x26),
        boot=(0x20, 0x1E, 0x1B),
        head=MOSS,
        hood=True,
        weapon="dagger",
        face=SKIN_DARK,
    )
    sprites["player_witchhunter"] = draw_humanoid(
        cloak=(0x3A, 0x33, 0x39),
        body=(0x4B, 0x40, 0x42),
        trim=CRIMSON,
        leg=(0x2C, 0x27, 0x2A),
        boot=(0x1F, 0x1C, 0x21),
        head=(0x2C, 0x2A, 0x33),
        hat=(0x2C, 0x2A, 0x33),  # type: ignore[arg-type]
        weapon="crossbow",
        face=SKIN,
    )
    sprites["enemy_direwolf"] = draw_direwolf()
    sprites["enemy_deserterbandit"] = draw_humanoid(
        cloak=RUST_DARK,
        body=RUST,
        trim=LEATHER,
        leg=(0x33, 0x2B, 0x25),
        boot=(0x24, 0x1F, 0x1A),
        head=(0x4A, 0x39, 0x2C),
        hood=True,
        face=SKIN_DARK,
    )
    sprites["enemy_banditarcher"] = draw_humanoid(
        cloak=(0x4A, 0x2C, 0x28),
        body=RUST,
        trim=LEATHER_LIGHT,
        leg=(0x33, 0x2B, 0x25),
        boot=(0x24, 0x1F, 0x1A),
        head=(0x4A, 0x39, 0x2C),
        hood=True,
        weapon="bow",
        face=SKIN_DARK,
    )
    sprites["enemy_mireghoul"] = draw_mireghoul()
    sprites["enemy_cursedstag"] = draw_cursedstag()
    sprites["enemy_cultistacolyte"] = draw_humanoid(
        cloak=(0x2E, 0x24, 0x3A),
        body=(0x3E, 0x30, 0x4E),
        trim=CRIMSON,
        leg=(0x24, 0x1E, 0x2C),
        boot=(0x1A, 0x16, 0x22),
        head=(0x2E, 0x24, 0x3A),
        hood=True,
        staff=True,
        accent=TEAL_LIGHT,
        face=(0x8C, 0x94, 0x88),
    )
    sprites["enemy_swamplurker"] = draw_swamplurker()
    sprites["npc_warden"] = draw_humanoid(
        cloak=SLATE,
        body=(0x3F, 0x5A, 0x7A),
        trim=(0xB0, 0x8A, 0x3E),
        leg=(0x2E, 0x35, 0x40),
        boot=(0x25, 0x29, 0x30),
        head=STEEL_LIGHT,
        helmet=True,
        shield=True,
    )
    sprites["npc_quartermaster"] = draw_humanoid(
        cloak=(0x4A, 0x3B, 0x2C),
        body=(0x5E, 0x4A, 0x35),
        trim=(0x8A, 0x6A, 0x3E),
        leg=(0x39, 0x2E, 0x24),
        boot=(0x28, 0x22, 0x1B),
        head=(0x4A, 0x3B, 0x2C),
        backpack=True,
        weapon="",
        face=SKIN,
    )
    sprites["npc_mosswitch"] = draw_humanoid(
        cloak=MOSS_DARK,
        body=MOSS,
        trim=MOSS_LIGHT,
        leg=(0x2E, 0x33, 0x28),
        boot=(0x26, 0x2A, 0x22),
        head=MOSS_DARK,
        hood=True,
        staff=True,
        accent=TEAL_LIGHT,
        face=(0xB7, 0xAA, 0x8C),
    )
    sprites["world_campfire"] = draw_campfire()
    sprites["world_portal"] = draw_portal()
    sprites["loot_drop"] = draw_loot()
    sprites["npc_marker"] = draw_marker()

    sprites["world_wall"] = draw_wall("world")
    sprites["wall_camp"] = draw_wall("camp")
    sprites["wall_woods"] = draw_wall("woods")
    sprites["wall_swamp"] = draw_wall("swamp")

    sprites["zone_camp_ground"] = draw_ground(
        (0x3F, 0x3C, 0x32), seed=11, amplitude=0.13, speckle=(0x4C, 0x48, 0x3C), speckle_count=38, feature="camp"
    )
    sprites["zone_woods_ground"] = draw_ground(
        (0x2C, 0x37, 0x2D), seed=23, amplitude=0.12, speckle=(0x3B, 0x47, 0x37), speckle_count=44, feature="woods"
    )
    sprites["zone_swamp_ground"] = draw_ground(
        (0x2E, 0x38, 0x33), seed=37, amplitude=0.14, speckle=(0x3B, 0x48, 0x42), speckle_count=48, feature="swamp"
    )
    sprites["tile_swamp_ground"] = draw_ground(
        (0x2F, 0x39, 0x32), seed=53, amplitude=0.12, speckle=(0x3C, 0x47, 0x3F), speckle_count=40, feature="swamp"
    )

    return sprites


# ---------------------------------------------------------------------------
# Audio synthesis
# ---------------------------------------------------------------------------

AUDIO_RATE = 44100
AMBIENT_RATE = 44100
AMBIENT_SECONDS = 45.0
TAU = math.pi * 2.0


def _write_wav(path: Path, samples: list[float], rate: int, gain_db: float = 0.0) -> None:
    peak = max(1e-9, max(abs(sample) for sample in samples))
    gain = (0.89 / peak) * (10.0 ** (gain_db / 20.0))
    ceiling = 0.98

    if peak * gain > ceiling:
        gain = ceiling / peak

    frames = bytearray()

    for sample in samples:
        value = int(max(-1.0, min(1.0, sample * gain)) * 32767)
        frames.extend(struct.pack("<h", value))

    path.parent.mkdir(parents=True, exist_ok=True)

    with wave.open(str(path), "wb") as handle:
        handle.setnchannels(1)
        handle.setsampwidth(2)
        handle.setframerate(rate)
        handle.writeframes(bytes(frames))


def _envelope(index: int, total: int, attack: int, release: int) -> float:
    if index < attack:
        return index / max(1, attack)

    tail = total - index

    if tail <= release:
        return tail / max(1, release)

    return 1.0


def _add_burst(buffer: list[float], start: int, burst: list[float], *, wrap: bool) -> None:
    length = len(buffer)

    for index, value in enumerate(burst):
        position = start + index

        if wrap:
            position %= length
        elif position >= length:
            break

        buffer[position] += value


def _crackle(length: int, rng: random.Random, low: float, high: float, amp: float) -> list[float]:
    burst = []

    for index in range(length):
        progress = index / length
        value = (rng.random() * 2.0 - 1.0) * (1.0 - progress) ** 2.4
        value += math.sin(TAU * (low + (high - low) * progress) * index / AMBIENT_RATE) * (1.0 - progress) ** 3.0 * 0.4
        burst.append(value * amp)

    return burst


def _ambient_camp(length: int) -> list[float]:
    rng = random.Random(0xC4A9)
    buffer = [0.0] * length

    for index in range(length):
        time = index / AMBIENT_RATE
        fire = (
            math.sin(TAU * 58.0 * time) * 0.10
            + math.sin(TAU * 87.0 * time + 0.7) * 0.05
            + math.sin(TAU * 143.0 * time + 1.9) * 0.02
        )
        wind = (
            math.sin(TAU * 96.0 * time + 0.4) * 0.035
            + math.sin(TAU * 121.0 * time + 2.1) * 0.025
            + math.sin(TAU * 177.0 * time + 3.4) * 0.016
        ) * (0.7 + 0.3 * math.sin(TAU * (2.0 / AMBIENT_SECONDS) * time))
        buffer[index] = fire + wind

    for _ in range(34):
        start = rng.randrange(0, length)
        _add_burst(
            buffer,
            start,
            _crackle(rng.randrange(280, 900), rng, 700.0, 2600.0, rng.uniform(0.05, 0.16)),
            wrap=True,
        )

    return buffer


def _ambient_woods(length: int) -> list[float]:
    rng = random.Random(0x50F7)
    buffer = [0.0] * length

    for index in range(length):
        time = index / AMBIENT_RATE
        wind = (
            math.sin(TAU * 64.0 * time + 0.2) * 0.045
            + math.sin(TAU * 89.0 * time + 1.7) * 0.03
            + math.sin(TAU * 131.0 * time + 2.9) * 0.02
        ) * (0.6 + 0.4 * math.sin(TAU * (3.0 / AMBIENT_SECONDS) * time))
        leaves = (
            math.sin(TAU * 1103.0 * time + 0.8) * 0.008
            + math.sin(TAU * 1477.0 * time + 2.2) * 0.007
            + math.sin(TAU * 1861.0 * time + 4.1) * 0.006
        ) * (0.5 + 0.5 * math.sin(TAU * (5.0 / AMBIENT_SECONDS) * time + 1.1))
        buffer[index] = wind + leaves

    # Creaking branches.
    for _ in range(9):
        start = rng.randrange(0, length)
        duration = rng.randrange(3000, 7000)
        creak = []

        for index in range(duration):
            progress = index / duration
            frequency = rng.uniform(42.0, 70.0) * (1.0 + 0.15 * math.sin(TAU * 2.0 * progress))
            value = math.sin(TAU * frequency * index / AMBIENT_RATE) * math.sin(math.pi * progress)
            creak.append(value * 0.05)

        _add_burst(buffer, start, creak, wrap=True)

    # Distant crows: a rough two-syllable caw.
    for _ in range(5):
        start = rng.randrange(0, length)
        caw = []

        for index in range(4200):
            progress = index / 4200.0
            frequency = 430.0 if progress < 0.42 else 360.0
            value = math.sin(TAU * frequency * index / AMBIENT_RATE)
            value += 0.35 * math.sin(TAU * frequency * 2.02 * index / AMBIENT_RATE)
            caw.append(value * math.sin(math.pi * progress) ** 1.6 * 0.045)

        _add_burst(buffer, start, caw, wrap=True)

    return buffer


def _ambient_swamp(length: int) -> list[float]:
    rng = random.Random(0x5A11)
    buffer = [0.0] * length

    for index in range(length):
        time = index / AMBIENT_RATE
        drone = (
            math.sin(TAU * 41.0 * time) * 0.085
            + math.sin(TAU * 55.0 * time + 0.6) * 0.045
            + math.sin(TAU * 82.0 * time + 1.3) * 0.02
        )
        mire = math.sin(TAU * 113.0 * time + 2.4) * 0.015 * (0.5 + 0.5 * math.sin(TAU * (2.0 / AMBIENT_SECONDS) * time))
        buffer[index] = drone + mire

    # Bubbles rising through the mire.
    for _ in range(46):
        start = rng.randrange(0, length)
        duration = rng.randrange(900, 2200)
        bubble = []

        for index in range(duration):
            progress = index / duration
            frequency = 170.0 + (520.0 * progress)
            value = math.sin(TAU * frequency * index / AMBIENT_RATE) * (1.0 - progress) ** 2.2
            bubble.append(value * rng.uniform(0.04, 0.09))

        _add_burst(buffer, start, bubble, wrap=True)

    # Water drips.
    for _ in range(16):
        start = rng.randrange(0, length)
        drip = []

        for index in range(700):
            progress = index / 700.0
            value = math.sin(TAU * (1500.0 - 500.0 * progress) * index / AMBIENT_RATE) * (1.0 - progress) ** 3.5
            drip.append(value * 0.05)

        _add_burst(buffer, start, drip, wrap=True)

    return buffer


def _ambient_bgm_swamp(length: int) -> list[float]:
    rng = random.Random(0xB6A5)
    buffer = [0.0] * length

    for index in range(length):
        time = index / AMBIENT_RATE
        swell = 0.55 + 0.45 * math.sin(TAU * (1.0 / AMBIENT_SECONDS) * time)
        drone = (
            math.sin(TAU * 36.7 * time) * 0.08
            + math.sin(TAU * 55.0 * time + 0.4) * 0.045
            + math.sin(TAU * 73.4 * time + 2.0) * 0.03
            + math.sin(TAU * 110.0 * time + 3.1) * 0.018
        )
        whisper = math.sin(TAU * 220.0 * time + 0.9) * 0.008 * (0.5 + 0.5 * math.sin(TAU * (3.0 / AMBIENT_SECONDS) * time))
        pulse = math.sin(TAU * (22.0 / AMBIENT_SECONDS) * time) ** 18 * math.sin(TAU * 55.0 * time) * 0.06
        buffer[index] = (drone * swell) + whisper + pulse

    return buffer


def _sfx_sword_swing() -> list[float]:
    rng = random.Random(0x51A6)
    length = int(0.28 * AUDIO_RATE)
    samples = []
    low = 0.0

    for index in range(length):
        progress = index / length
        cutoff = 0.06 + 0.34 * math.sin(math.pi * progress)
        low += cutoff * ((rng.random() * 2.0 - 1.0) - low)
        whoosh = low * math.sin(math.pi * progress) ** 1.4
        tone = math.sin(TAU * (420.0 + 900.0 * progress) * index / AUDIO_RATE) * 0.10
        samples.append((whoosh * 1.5) + (tone * math.sin(math.pi * progress)))

    return samples


def _sfx_parry() -> list[float]:
    rng = random.Random(0x9A77)
    length = int(0.42 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        value = 0.0

        for partial, decay in ((523.0, 9.0), (1187.0, 12.0), (1743.0, 15.0), (2589.0, 20.0), (3411.0, 26.0)):
            value += math.sin(TAU * partial * time) * math.exp(-decay * time) * 0.16

        ring = (rng.random() * 2.0 - 1.0) * math.exp(-70.0 * time) * 0.5
        body = math.sin(TAU * 190.0 * time) * math.exp(-18.0 * time) * 0.15
        samples.append((value + ring + body) * min(1.0, progress * 900.0))

    return samples


def _sfx_entity_die() -> list[float]:
    rng = random.Random(0xDEAD)
    length = int(0.85 * AUDIO_RATE)
    samples = []
    phase = 0.0
    noise = 0.0

    for index in range(length):
        progress = index / length
        frequency = 150.0 * (1.0 - 0.72 * progress) + 35.0
        phase += TAU * frequency / AUDIO_RATE
        saw = ((phase / math.pi) % 2.0) - 1.0
        noise += 0.15 * ((rng.random() * 2.0 - 1.0) - noise)
        growl = (saw * 0.32) + (noise * 0.22)
        envelope = min(1.0, progress * 40.0) * (1.0 - progress) ** 1.8
        samples.append(growl * envelope)

    return samples


def _sfx_item_pickup() -> list[float]:
    length = int(0.38 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        first = math.sin(TAU * 880.0 * time) * math.exp(-9.0 * time)
        second = math.sin(TAU * 1320.0 * time) * math.exp(-7.0 * max(0.0, time - 0.07))
        sparkle = math.sin(TAU * 1760.0 * time) * math.exp(-16.0 * time) * 0.35
        samples.append((first * 0.5 + second * 0.45 + sparkle) * min(1.0, progress * 500.0))

    return samples


def _sfx_bow_shoot() -> list[float]:
    rng = random.Random(0xB0A7)
    length = int(0.32 * AUDIO_RATE)
    samples = []
    noise = 0.0

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        noise += 0.4 * ((rng.random() * 2.0 - 1.0) - noise)
        thwip = math.sin(TAU * (160.0 - 95.0 * progress) * time) * math.exp(-22.0 * time)
        string = math.sin(TAU * 610.0 * time) * math.exp(-28.0 * time) * 0.25
        samples.append((noise * math.exp(-35.0 * time) * 0.7) + thwip * 0.45 + string)

    return samples


def _sfx_lantern_toggle() -> list[float]:
    rng = random.Random(0x1A27)
    length = int(0.2 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        click = (rng.random() * 2.0 - 1.0) * math.exp(-420.0 * time) * 0.6
        tink = (
            math.sin(TAU * 2340.0 * time) * math.exp(-38.0 * time) * 0.25
            + math.sin(TAU * 3100.0 * time) * math.exp(-50.0 * time) * 0.15
        )
        flame = math.sin(TAU * 130.0 * time) * math.exp(-22.0 * time) * 0.08
        samples.append(click + tink + flame)

    return samples


def _sfx_portal_enter() -> list[float]:
    length = int(0.95 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        frequency = 180.0 * (1.0 + 4.2 * progress)
        shimmer = (
            math.sin(TAU * frequency * time + math.sin(TAU * 7.0 * time) * 0.8) * 0.35
            + math.sin(TAU * frequency * 1.5 * time + 1.7) * 0.18
            + math.sin(TAU * frequency * 2.02 * time + 3.1) * 0.10
        )
        envelope = min(1.0, progress * 22.0) * (1.0 - progress) ** 1.2
        samples.append(shimmer * envelope)

    return samples


def _sfx_dread_rattled() -> list[float]:
    length = int(0.55 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        rattled = (
            math.sin(TAU * 220.0 * time) * 0.25
            + math.sin(TAU * 415.0 * time) * 0.08
        ) * math.exp(-4.5 * time)
        wobble = math.sin(TAU * 11.0 * time) * 0.08 * math.exp(-3.0 * time)
        envelope = min(1.0, progress * 40.0) * (1.0 - progress) ** 1.2
        samples.append((rattled + wobble) * envelope)

    return samples


def _sfx_dread_terrified() -> list[float]:
    length = int(0.85 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        terrified = (
            math.sin(TAU * 174.0 * time) * 0.35
            + math.sin(TAU * 261.0 * time) * 0.12
            + math.sin(TAU * 522.0 * time) * 0.06
        ) * math.exp(-2.8 * time)
        wobble = math.sin(TAU * 16.0 * time) * 0.12 * math.exp(-2.0 * time)
        envelope = min(1.0, progress * 30.0) * (1.0 - progress) ** 1.1
        samples.append((terrified + wobble) * envelope)

    return samples


def _ffmpeg(*args: str) -> None:
    result = subprocess.run(
        ["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", *args],
        capture_output=True,
        text=True,
    )

    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg failed: {result.stderr.strip()}")


def _encode_ambient(name: str, samples: list[float], work_dir: Path) -> None:
    measured = work_dir / f"{name}_measure.wav"
    source = work_dir / f"{name}.wav"
    _write_wav(measured, samples, AMBIENT_RATE)
    loudness = _measure_lufs(measured)
    _write_wav(source, samples, AMBIENT_RATE, gain_db=-18.0 - loudness)
    target = AUDIO_DIR / f"{name}.ogg"
    _ffmpeg(
        "-i",
        str(source),
        "-c:a",
        "libvorbis",
        "-q:a",
        "5",
        "-ar",
        "44100",
        # The Ogg muxer randomises the bitstream serial and stamps the encoder version by default, so the
        # same PCM would produce a different file on every run. Bitexact output keeps the shipped .ogg bytes
        # stable across regenerations (the decoded samples are unaffected).
        "-fflags",
        "+bitexact",
        str(target),
    )


def _measure_lufs(path: Path) -> float:
    """Integrated loudness of a WAV via ffmpeg's EBU R128 meter, in LUFS."""
    result = subprocess.run(
        [
            "ffmpeg",
            "-hide_banner",
            "-nostats",
            "-i",
            str(path),
            "-af",
            "ebur128=peak=true",
            "-f",
            "null",
            "-",
        ],
        capture_output=True,
        text=True,
    )

    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg loudness analysis failed: {result.stderr.strip()}")

    matches = re.findall(r"I:\s+(-?\d+(?:\.\d+)?) LUFS", result.stderr)

    if not matches:
        raise RuntimeError("ffmpeg loudness analysis produced no integrated LUFS value")

    return float(matches[-1])


def build_audio() -> None:
    AUDIO_DIR.mkdir(parents=True, exist_ok=True)

    effects = {
        "sfx_sword_swing": _sfx_sword_swing,
        "sfx_parry": _sfx_parry,
        "sfx_entity_die": _sfx_entity_die,
        "sfx_item_pickup": _sfx_item_pickup,
        "sfx_bow_shoot": _sfx_bow_shoot,
        "sfx_lantern_toggle": _sfx_lantern_toggle,
        "sfx_portal_enter": _sfx_portal_enter,
        "sfx_dread_rattled": _sfx_dread_rattled,
        "sfx_dread_terrified": _sfx_dread_terrified,
    }

    for name, factory in effects.items():
        _write_wav(AUDIO_DIR / f"{name}.wav", factory(), AUDIO_RATE)

    length = int(AMBIENT_SECONDS * AMBIENT_RATE)

    with tempfile.TemporaryDirectory(prefix="vaelmoor-audio-") as directory:
        work = Path(directory)
        _encode_ambient("ambient_camp", _ambient_camp(length), work)
        _encode_ambient("ambient_woods", _ambient_woods(length), work)
        _encode_ambient("ambient_swamp", _ambient_swamp(length), work)
        _encode_ambient("bgm_ash_swamp", _ambient_bgm_swamp(length), work)


# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------


def main() -> int:
    SPRITE_DIR.mkdir(parents=True, exist_ok=True)
    sprites = build_sprites()

    for name, canvas in sprites.items():
        write_png(SPRITE_DIR / f"{name}.png", canvas.rows())

        box = canvas.bbox()

        if box is not None:
            left, top, right, bottom = box
            print(f"{name:24s} 64x64  bbox x{left}-{right} y{top}-{bottom}")

    # Optional human-readable contact sheet for quick art review.
    if "--contact-sheet" in sys.argv:
        cell = 64
        columns = 5
        rows = (len(sprites) + columns - 1) // columns
        sheet = [[(0x14, 0x12, 0x18, 255)] * (columns * cell) for _ in range(rows * cell)]

        for index, canvas in enumerate(sprites.values()):
            origin_x = (index % columns) * cell
            origin_y = (index // columns) * cell
            pixels = canvas.rows()

            for y in range(cell):
                for x in range(cell):
                    pixel = pixels[y][x]

                    if pixel[3] > 0:
                        sheet[origin_y + y][origin_x + x] = pixel

        write_png(REPO_ROOT / "art_contact_sheet.png", scale_nearest(sheet, 2))
        print("wrote art_contact_sheet.png")

    if "--skip-audio" not in sys.argv:
        if shutil.which("ffmpeg") is None:
            print("ffmpeg is required to encode Ogg Vorbis ambience", file=sys.stderr)
            return 1

        build_audio()

    print(f"Generated {len(sprites)} sprites and 13 audio assets.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
