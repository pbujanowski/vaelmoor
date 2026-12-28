#!/usr/bin/env python3
"""Deterministic HD art/audio pipeline for Vaelmoor (T7.1).

Generates every raw asset the asset manifest points at, using only the Python
standard library plus ffmpeg for Ogg Vorbis encoding:

  * 128x128 RGBA sprites in ``Content/Raw/Sprites`` following the HD style lock
    in ``docs/art_bible_prompts.md`` (3/4 top-down, 84-96 px body, feet at
    y=108, centered at x=64, hard binary alpha, crisp #121016 outline).
  * 1024x128 horizontal 8-frame ``player_*`` sprite strips: frame 0 Idle,
    frames 1-4 Walk, frame 5 Windup, frame 6 Strike, frame 7 Stagger (T15.2).
  * 768x128 horizontal 6-frame ``enemy_*`` strips (0 Idle, 1-3 Walk/Prowl,
    4 Windup, 5 Strike) and 1536x256 6-frame ``boss_*`` strips (T15.3).
  * 256x256 boss sprites (``boss_*``) with feet at y=216, centered at x=128.
  * 64x64 detached weapon/shield overlays (``wpn_*``, ``shd_*``) centered on
    grip pivot (32, 32), oriented upright.
  * Fully opaque, 100% seamless 128x128 ground and wall tiles with wrap
    validation.
  * 44.1 kHz mono PCM WAV one-shots with no leading silence.
  * 30-60 s seamless Ogg Vorbis ambient loops normalised to -18 LUFS.

The script is intentionally reproducible: every random source is seeded, the
PNG encoder is byte-stable and the audio synthesis is sample-deterministic.
Run it from the repository root:

    python3 tools/art_pipeline/generate_assets.py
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

STANDARD_SIZE = 128

# Small-frame category canvas: 32x32 = 16u world drop footprint at 2 px/u (T13.2).
LOOT_SIZE = 32
BOSS_SIZE = 256
WEAPON_SIZE = 64
SIZE = STANDARD_SIZE
DARK = (0x12, 0x10, 0x16)

REPO_ROOT = Path(__file__).resolve().parents[2]
SPRITE_DIR = REPO_ROOT / "src" / "Vaelmoor" / "Content" / "Raw" / "Sprites"
AUDIO_DIR = REPO_ROOT / "src" / "Vaelmoor" / "Content" / "Raw" / "Audio"
MAP_DIR = REPO_ROOT / "src" / "Vaelmoor" / "Content" / "Raw" / "Maps"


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
ASH_DARK = (0x3E, 0x36, 0x2E)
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
WITCH_PALE = (0xB7, 0xAA, 0x8C)
FERAL_RED = (0xC0, 0x3A, 0x2E)
FLAME_ORANGE = (0xC8, 0x53, 0x27)
EMBER_CORE = (0xFF, 0xEF, 0xBE)


# ---------------------------------------------------------------------------
# PNG encoder / raster canvas
# ---------------------------------------------------------------------------


class Canvas:
    """Square straight-alpha RGBA canvas with pixel-art primitives and wrapping."""

    def __init__(self, size: int = STANDARD_SIZE) -> None:
        self.size = size
        self.width = size
        self.height = size
        self.px: list[list[tuple[int, int, int, int] | None]] = [
            [None] * size for _ in range(size)
        ]

    def put(self, x: int, y: int, color: tuple[int, int, int], alpha: int = 255) -> None:
        if 0 <= x < self.size and 0 <= y < self.size:
            self.px[y][x] = (color[0], color[1], color[2], alpha)

    def put_wrap(self, x: int, y: int, color: tuple[int, int, int], alpha: int = 255) -> None:
        wx = x % self.size
        wy = y % self.size
        self.px[wy][wx] = (color[0], color[1], color[2], alpha)

    def rect(self, x0: int, y0: int, x1: int, y1: int, color: tuple[int, int, int]) -> None:
        for y in range(min(y0, y1), max(y0, y1) + 1):
            for x in range(min(x0, x1), max(x0, x1) + 1):
                self.put(x, y, color)

    def rect_wrap(self, x0: int, y0: int, x1: int, y1: int, color: tuple[int, int, int]) -> None:
        for y in range(min(y0, y1), max(y0, y1) + 1):
            for x in range(min(x0, x1), max(x0, x1) + 1):
                self.put_wrap(x, y, color)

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

    def ellipse_wrap(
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
                    self.put_wrap(x, y, color)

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
        wrap: bool = False,
    ) -> None:
        dx = abs(x1 - x0)
        dy = -abs(y1 - y0)
        sx = 1 if x0 < x1 else -1
        sy = 1 if y0 < y1 else -1
        err = dx + dy
        half = thickness // 2

        while True:
            if thickness <= 1:
                if wrap:
                    self.put_wrap(x0, y0, color)
                else:
                    self.put(x0, y0, color)
            else:
                if wrap:
                    self.rect_wrap(x0 - half, y0 - half, x0 + half, y0 + half, color)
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

    def shade(self, *, wrap: bool = False) -> None:
        """Top-left key light using crisp cel-shaded pixel-art bands."""
        occupied = [(x, y) for y in range(self.size) for x in range(self.size) if self.px[y][x]]
        if not occupied:
            return

        if wrap:
            for x, y in occupied:
                r, g, b, a = self.px[y][x]  # type: ignore[misc]
                dither = 0.02 if ((x + y) & 1) == 0 else -0.02
                factor = 1.0 + dither
                self.px[y][x] = (
                    _clamp_byte(r * factor),
                    _clamp_byte(g * factor),
                    _clamp_byte(b * factor),
                    a,
                )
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
            dither = 0.04 if ((x ^ y) & 1) == 0 else -0.04
            t = ramp + dither
            if t < 0.28:
                factor = 1.10
            elif t < 0.58:
                factor = 1.00
            elif t < 0.82:
                factor = 0.90
            else:
                factor = 0.82
            self.px[y][x] = (
                _clamp_byte(r * factor),
                _clamp_byte(g * factor),
                _clamp_byte(b * factor),
                a,
            )

    def outline(self, color: tuple[int, int, int] = DARK, thickness: int = 1) -> None:
        """Recolours silhouette-edge pixels, producing a crisp 1-2 px dark rim."""
        source = [row[:] for row in self.px]
        radius = max(1, thickness)

        for y in range(self.size):
            for x in range(self.size):
                if source[y][x] is None:
                    continue

                edge = False
                for dy in range(-radius, radius + 1):
                    for dx in range(-radius, radius + 1):
                        if abs(dx) + abs(dy) > radius:
                            continue
                        if dx == 0 and dy == 0:
                            continue
                        nx, ny = x + dx, y + dy
                        if not (0 <= nx < self.size and 0 <= ny < self.size) or source[ny][nx] is None:
                            edge = True
                            break
                    if edge:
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
# Character and prop sprites (128x128, foot anchor x=64, y=108)
# ---------------------------------------------------------------------------


from dataclasses import dataclass


@dataclass(frozen=True)
class CharacterBuild:
    """Parametric proportion profile shared by all directional humanoid renderers (T12.1)."""

    key: str
    female: bool
    chest_half: int
    waist_half: int
    hip_half: int
    hem_half: int
    shoulder_half: int
    pauldron_rx: int
    pauldron_ry: int
    neck_half: int
    head_rx: int
    head_ry: int
    jaw_half: int
    face_bottom: int
    stance_half: int
    leg_half: int
    boot_half: int
    boot_top: int
    cloak_top: int
    cloak_mid: int
    cloak_hem: int
    side_chest_back: int
    side_chest_front: int
    side_waist_back: int
    side_waist_front: int
    side_hip_back: int
    side_hip_front: int
    side_hem_back: int
    side_hem_front: int
    has_beard: bool


MALE_BUILD = CharacterBuild(
    key="male",
    female=False,
    chest_half=18,
    waist_half=17,
    hip_half=18,
    hem_half=21,
    shoulder_half=27,
    pauldron_rx=9,
    pauldron_ry=7,
    neck_half=5,
    head_rx=14,
    head_ry=16,
    jaw_half=10,
    face_bottom=48,
    stance_half=10,
    leg_half=6,
    boot_half=9,
    boot_top=97,
    cloak_top=20,
    cloak_mid=18,
    cloak_hem=22,
    side_chest_back=53,
    side_chest_front=79,
    side_waist_back=54,
    side_waist_front=78,
    side_hip_back=53,
    side_hip_front=79,
    side_hem_back=47,
    side_hem_front=81,
    has_beard=True,
)

FEMALE_BUILD = CharacterBuild(
    key="female",
    female=True,
    chest_half=14,
    waist_half=11,
    hip_half=18,
    hem_half=24,
    shoulder_half=21,
    pauldron_rx=6,
    pauldron_ry=5,
    neck_half=3,
    head_rx=12,
    head_ry=15,
    jaw_half=7,
    face_bottom=46,
    stance_half=8,
    leg_half=4,
    boot_half=6,
    boot_top=98,
    cloak_top=16,
    cloak_mid=12,
    cloak_hem=26,
    side_chest_back=55,
    side_chest_front=76,
    side_waist_back=57,
    side_waist_front=71,
    side_hip_back=52,
    side_hip_front=79,
    side_hem_back=43,
    side_hem_front=82,
    has_beard=False,
)


def _ellipse_mask(cx: float, cy: float, rx: float, ry: float):
    def inside(x: int, y: int) -> bool:
        dx = (x - cx) / rx
        dy = (y - cy) / ry
        return (dx * dx) + (dy * dy) <= 1.0

    return inside


def _point_in_poly(x: int, y: int, points: list[tuple[float, float]]) -> bool:
    px = x + 0.5
    py = y + 0.5
    inside = False
    j = len(points) - 1
    for i in range(len(points)):
        xi, yi = points[i]
        xj, yj = points[j]
        if ((yi > py) != (yj > py)) and (px < ((xj - xi) * (py - yi) / (yj - yi)) + xi):
            inside = not inside
        j = i
    return inside


def _composite_masked(dst: Canvas, src: Canvas, mask) -> None:
    for y in range(src.size):
        row = src.px[y]
        for x in range(src.size):
            pixel = row[x]
            if pixel is not None and mask(x, y):
                dst.px[y][x] = pixel


def _profile_face_poly(build: CharacterBuild) -> list[tuple[float, float]]:
    if build.female:
        return [(62, 28), (72, 29), (78, 34), (74, 37), (75, 42), (71, 47), (64, 47), (60, 36)]
    return [(60, 27), (75, 28), (83, 34), (78, 37), (81, 43), (76, 49), (64, 49), (58, 36)]


def _profile_eye_rect(build: CharacterBuild) -> tuple[int, int, int, int]:
    return (70, 35, 72, 36) if build.female else (73, 34, 76, 36)


def _front_eye_rects(build: CharacterBuild) -> tuple[tuple[int, int, int, int], tuple[int, int, int, int]]:
    offset = max(3, build.jaw_half - 4)
    return (64 - offset - 1, 36, 64 - offset, 37), (64 + offset, 36, 64 + offset + 1, 37)


def _front_face_layer(build: CharacterBuild, face: tuple[int, int, int]) -> Canvas:
    layer = Canvas(STANDARD_SIZE)
    cx = 64
    jh = build.jaw_half
    bottom = build.face_bottom
    top = 33
    if build.female:
        layer.ellipse(cx, top + 4, jh + 1, 10, face)
        layer.poly(
            [(cx - jh, top + 3), (cx + jh, top + 3), (cx + jh - 1, bottom - 6),
             (cx + 2, bottom - 1), (cx - 2, bottom - 1), (cx - jh + 1, bottom - 6)],
            face,
        )
    else:
        layer.rect(cx - jh, top + 1, cx + jh, bottom - 4, face)
        layer.rect(cx - jh + 2, bottom - 3, cx + jh - 2, bottom, face)
    for eye_l, eye_t, eye_r, eye_b in _front_eye_rects(build):
        layer.rect(eye_l, eye_t, eye_r, eye_b, DARK)
    if build.has_beard:
        layer.rect(cx - jh + 2, bottom - 4, cx + jh - 2, bottom - 1, ASH_DARK)
        layer.rect(cx - jh + 1, top + 5, cx - jh + 2, bottom - 4, ASH_DARK)
        layer.rect(cx + jh - 2, top + 5, cx + jh - 1, bottom - 4, ASH_DARK)
    return layer


def _front_hair_in_opening(layer: Canvas, build: CharacterBuild, hair: tuple[int, int, int]) -> None:
    cx = 64
    jh = build.jaw_half
    layer.rect(cx - jh - 1, 32, cx + jh + 1, 34, hair)
    layer.rect(cx - jh - 1, 35, cx - jh + 1, 43, hair)
    layer.rect(cx + jh - 1, 35, cx + jh + 1, 43, hair)


def _draw_back_hair(c: Canvas, build: CharacterBuild, direction: str, hair: tuple[int, int, int] | None) -> None:
    if hair is None:
        return
    if direction == "down":
        c.ellipse(64, 30, build.head_rx + 2, build.head_ry, hair)
        c.rect(64 - build.head_rx - 2, 30, 64 - build.jaw_half - 1, 46, hair)
        c.rect(64 + build.jaw_half + 1, 30, 64 + build.head_rx + 2, 46, hair)
    elif direction == "up":
        c.ellipse(64, 30, build.head_rx + 2, build.head_ry + 1, hair)
        c.rect(64 - build.head_rx - 2, 30, 64 + build.head_rx + 2, 46, hair)
    else:
        c.ellipse(61, 31, build.head_rx + 1, build.head_ry, hair)
        c.rect(47, 30, 61 + build.head_rx, 46, hair)


def _draw_braid(c: Canvas, build: CharacterBuild, direction: str, hair: tuple[int, int, int] | None) -> None:
    if hair is None or not build.female:
        return
    if direction == "side":
        segments = [(44, 44, 49, 49), (42, 50, 47, 58), (41, 59, 46, 67), (42, 68, 46, 75)]
    else:
        segments = [(82, 44, 87, 49), (81, 50, 85, 58), (82, 59, 86, 67), (81, 68, 85, 75)]
    for index, (x0, y0, x1, y1) in enumerate(segments):
        c.rect(x0, y0, x1, y1, hair)
        if index < len(segments) - 1:
            c.rect(x0 + 1, y1 - 1, x1 - 1, y1, LEATHER)


def _draw_cloak_front(c: Canvas, build: CharacterBuild, cloak: tuple[int, int, int], seam: bool) -> None:
    top, mid, hem = build.cloak_top, build.cloak_mid, build.cloak_hem
    c.poly(
        [
            (64 - top, 40), (64 + top, 40), (64 + mid, 66), (64 + hem, 100),
            (64 + hem - 7, 93), (64, 100), (64 - hem + 7, 93), (64 - hem, 100), (64 - mid, 66),
        ],
        cloak,
    )
    c.line(64 - top + 3, 46, 64 - mid + 2, 66, DARK, 1)
    c.line(64 + top - 3, 46, 64 + mid - 2, 66, DARK, 1)
    c.line(64 - mid + 2, 68, 64 - hem + 6, 94, DARK, 1)
    c.line(64 + mid - 2, 68, 64 + hem - 6, 94, DARK, 1)
    if seam:
        c.line(64, 48, 64, 92, DARK, 1)


def _draw_front_legs(c: Canvas, build: CharacterBuild, leg: tuple[int, int, int], boot: tuple[int, int, int], trim: tuple[int, int, int]) -> None:
    for center in (64 - build.stance_half, 64 + build.stance_half):
        c.rect(center - build.leg_half, 76, center + build.leg_half, 104, leg)
        c.rect(center - build.leg_half, 84, center + build.leg_half, 89, trim)
        c.rect(center - build.boot_half, build.boot_top, center + build.boot_half, 108, boot)
        c.rect(center - build.boot_half, build.boot_top, center + build.boot_half, build.boot_top + 2, LEATHER_LIGHT)


def _torso_half(build: CharacterBuild, y: int) -> int:
    if y <= 50:
        return build.chest_half
    if y <= 62:
        t = (y - 50) / 12.0
        return int(round(build.chest_half + ((build.waist_half - build.chest_half) * t)))
    t = min(1.0, (y - 62) / 12.0)
    return int(round(build.waist_half + ((build.hip_half - build.waist_half) * t)))


def _draw_front_torso(c: Canvas, build: CharacterBuild, body: tuple[int, int, int], trim: tuple[int, int, int], cloak: tuple[int, int, int], back: bool) -> None:
    for y in range(42, 81):
        half = _torso_half(build, y)
        c.rect(64 - half, y, 64 + half, y, trim if y <= 48 else body)
    if build.female:
        if not back:
            c.line(64, 49, 64, 64, DARK, 1)
            c.line(58, 49, 61, 66, DARK, 1)
            c.line(70, 49, 67, 66, DARK, 1)
        else:
            c.rect(64 - 5, 54, 64 + 5, 64, trim)
            c.line(64, 54, 64, 64, DARK, 1)
        for y in range(70, 96):
            t = (y - 70) / 25.0
            half = int(round(build.hip_half + ((build.hem_half - build.hip_half) * t)))
            c.rect(64 - half, y, 64 + half, y, cloak)
        for y in range(70, 93):
            t = (y - 70) / 22.0
            half = max(2, int(round(7 - (4 * t))))
            c.rect(64 - half, y, 64 + half, y, body)
        for y in range(84, 96):
            gap = (y - 84) // 3
            if gap > 0:
                c.rect(64 - gap, y, 64 + gap, y, DARK)
        for y in (93, 94, 95):
            gap = (y - 84) // 3
            half = int(round(build.hip_half + ((build.hem_half - build.hip_half) * ((y - 70) / 25.0))))
            c.rect(64 - half, y, 64 - gap - 1, y, trim)
            c.rect(64 + gap + 1, y, 64 + half, y, trim)
        c.line(64 - 12, 72, 64 - 15, 92, DARK, 1)
        c.line(64 + 12, 72, 64 + 15, 92, DARK, 1)
        belt = build.waist_half + 1
        c.rect(64 - belt, 64, 64 + belt, 66, trim)
        c.rect(64 - belt, 67, 64 + belt, 72, LEATHER)
        c.rect(64 - 3, 66, 64 + 3, 73, STEEL_LIGHT)
        c.rect(64 - 1, 68, 64 + 1, 71, AMBER)
        c.rect(64 + 4, 66, 64 + 5, 84, trim)
    else:
        belt = _torso_half(build, 75)
        c.rect(64 - belt, 72, 64 + belt, 78, LEATHER)
        c.rect(64 - 4, 72, 64 + 4, 78, STEEL_LIGHT)
        c.rect(64 - 2, 74, 64 + 2, 76, AMBER)
        if back:
            c.rect(64 - 12, 56, 64 + 12, 62, trim)
            c.line(64, 49, 64, 92, DARK, 1)
        else:
            c.line(64, 49, 64, 71, DARK, 1)
        c.rect(64 - belt, 79, 64 + belt, 82, LEATHER)


def _draw_front_arms(c: Canvas, build: CharacterBuild, body: tuple[int, int, int], trim: tuple[int, int, int], hand: tuple[int, int, int]) -> None:
    inner = build.chest_half - 3
    if build.female:
        for y in range(46, 81):
            if y < 54:
                outer = build.shoulder_half
            elif y < 66:
                t = (y - 54) / 12.0
                outer = int(round(build.shoulder_half - (8 * t)))
            elif y < 72:
                outer = build.shoulder_half - 8
            else:
                t = (y - 72) / 8.0
                outer = int(round((build.shoulder_half - 8) + (4 * t)))
            for sign in (-1, 1):
                xa, xb = sorted((64 + (sign * outer), 64 + (sign * inner)))
                c.rect(xa, y, xb, y, body)
    else:
        for sign in (-1, 1):
            xa, xb = sorted((64 + (sign * build.shoulder_half), 64 + (sign * inner)))
            c.rect(xa, 46, xb, 80, body)
    for sign in (-1, 1):
        px = 64 + (sign * (build.chest_half + 2))
        c.ellipse(px, 47, build.pauldron_rx, build.pauldron_ry, trim)
        gauntlet_outer = build.chest_half + 3 if build.female else build.shoulder_half + 1
        gx0, gx1 = sorted((64 + (sign * gauntlet_outer), 64 + (sign * (inner - 1))))
        c.rect(gx0, 74, gx1, 85, hand)


def _draw_side_legs(c: Canvas, build: CharacterBuild, leg: tuple[int, int, int], boot: tuple[int, int, int], trim: tuple[int, int, int]) -> None:
    leg_half = max(3, build.leg_half - 1)
    boot_half = max(4, build.boot_half - 2)
    back_c = 64 - build.stance_half + 1
    front_c = 64 + build.stance_half - 1
    for center in (back_c, front_c):
        c.rect(center - leg_half, 76, center + leg_half, 104, leg)
        c.rect(center - leg_half, 84, center + leg_half, 89, trim)
        c.rect(center - boot_half, build.boot_top, center + boot_half, 108, boot)
        c.rect(center - boot_half, build.boot_top, center + boot_half, build.boot_top + 2, LEATHER_LIGHT)


def _side_span(build: CharacterBuild, y: int) -> tuple[int, int]:
    if y <= 50:
        return build.side_chest_back, build.side_chest_front
    if y <= 62:
        t = (y - 50) / 12.0
        return (
            int(round(build.side_chest_back + ((build.side_waist_back - build.side_chest_back) * t))),
            int(round(build.side_chest_front + ((build.side_waist_front - build.side_chest_front) * t))),
        )
    t = min(1.0, (y - 62) / 12.0)
    return (
        int(round(build.side_waist_back + ((build.side_hip_back - build.side_waist_back) * t))),
        int(round(build.side_waist_front + ((build.side_hip_front - build.side_waist_front) * t))),
    )


def _draw_side_torso(c: Canvas, build: CharacterBuild, body: tuple[int, int, int], trim: tuple[int, int, int], cloak: tuple[int, int, int]) -> None:
    for y in range(42, 81):
        x0, x1 = _side_span(build, y)
        c.rect(x0, y, x1, y, trim if y <= 48 else body)
    if build.female:
        c.line(68, 49, 66, 64, DARK, 1)
        for y in range(70, 96):
            t = (y - 70) / 25.0
            x0 = int(round(build.side_hip_back + ((build.side_hem_back - build.side_hip_back) * t)))
            x1 = int(round(build.side_hip_front + ((build.side_hem_front - build.side_hip_front) * t)))
            c.rect(x0, y, x1, y, cloak)
        for y in (93, 94, 95):
            t = (y - 70) / 25.0
            x0 = int(round(build.side_hip_back + ((build.side_hem_back - build.side_hip_back) * t)))
            x1 = int(round(build.side_hip_front + ((build.side_hem_front - build.side_hip_front) * t)))
            c.rect(x0, y, x1, y, trim)
        c.line(56, 76, 46, 94, DARK, 1)
        c.line(72, 72, 76, 92, DARK, 1)
        c.rect(build.side_waist_back, 64, build.side_waist_front, 66, trim)
        c.rect(build.side_waist_back, 67, build.side_waist_front, 72, LEATHER)
        c.rect(66, 66, 71, 73, STEEL_LIGHT)
        c.rect(68, 68, 69, 71, AMBER)
    else:
        x0, x1 = _side_span(build, 75)
        c.rect(x0, 72, x1, 78, LEATHER)
        c.rect(66, 72, 74, 78, STEEL_LIGHT)
        c.rect(68, 74, 71, 76, AMBER)
        c.line(64, 49, 64, 71, DARK, 1)


def _draw_side_arm(c: Canvas, build: CharacterBuild, body: tuple[int, int, int], trim: tuple[int, int, int], hand: tuple[int, int, int]) -> None:
    x1 = build.side_chest_front
    width = 10 if build.female else 14
    x0 = x1 - width + 1
    c.rect(x0, 48, x1, 74, body)
    px = x1 - 6
    c.ellipse(px, 47, build.pauldron_rx, build.pauldron_ry, trim)
    c.rect(x0 - 1, 74, x1 + 1, 84, hand)


def _draw_head_down(c: Canvas, build: CharacterBuild, *, cloak: tuple[int, int, int], head: tuple[int, int, int], face: tuple[int, int, int], trim: tuple[int, int, int], hood: bool, helmet: bool, hat: bool | tuple[int, int, int], hair: tuple[int, int, int] | None) -> None:
    cx = 64
    if hood:
        rx, ry = build.head_rx + 2, build.head_ry + 1
        c.ellipse(cx, 31, rx, ry, cloak)
        c.poly([(cx - rx + 2, 28), (cx, 14), (cx + rx - 2, 28)], cloak)
        open_rx = build.jaw_half + 3
        c.ellipse(cx, 35, open_rx, 13, (0x1C, 0x1F, 0x22))
        layer = _front_face_layer(build, face)
        if hair is not None and build.female:
            _front_hair_in_opening(layer, build, hair)
        _composite_masked(c, layer, _ellipse_mask(cx, 35, open_rx, 13))
        c.rect(cx - 4, 20, cx + 4, 22, trim)
    elif helmet:
        rx = build.head_rx + 1
        c.ellipse(cx, 31, rx, build.head_ry, head)
        c.rect(cx - rx + 1, 28, cx + rx - 1, 38, head)
        bottom = build.face_bottom
        c.rect(cx - build.jaw_half - 3, bottom, cx + build.jaw_half + 3, bottom + 3, STEEL_DARK)
        op_l, op_r, op_t = cx - build.jaw_half - 1, cx + build.jaw_half + 1, 33
        c.rect(op_l, op_t, op_r, bottom, (0x1C, 0x1F, 0x22))
        layer = _front_face_layer(build, face)
        if hair is not None and build.female:
            _front_hair_in_opening(layer, build, hair)
        _composite_masked(c, layer, lambda x, y: op_l <= x <= op_r and op_t <= y <= bottom)
        c.rect(op_l - 2, op_t - 2, op_r + 2, op_t - 1, STEEL_DARK)
        c.rect(op_l - 2, op_t, op_l - 1, bottom - 1, STEEL_DARK)
        c.rect(op_r + 1, op_t, op_r + 2, bottom - 1, STEEL_DARK)
        c.rect(cx - 3, 15, cx + 3, 24, trim)
        c.rect(cx - 5, 21, cx + 5, 23, trim)
        c.line(cx - 7, 28, cx - 7, 39, STEEL_DARK, 1)
        c.line(cx + 7, 28, cx + 7, 39, STEEL_DARK, 1)
    elif hat:
        hat_color = hat if isinstance(hat, tuple) else head
        if hair is not None:
            c.ellipse(cx, 30, build.head_rx + 1, build.head_ry, hair)
        else:
            c.ellipse(cx, 31, build.head_rx, build.head_ry, head)
        layer = _front_face_layer(build, face)
        _composite_masked(c, layer, lambda x, y: True)
        if hair is not None and build.female:
            c.rect(cx - build.head_rx - 2, 31, cx - build.jaw_half - 1, 46, hair)
            c.rect(cx + build.jaw_half + 1, 31, cx + build.head_rx + 2, 46, hair)
        brim = build.head_rx + 10
        c.poly([(cx - brim, 28), (cx + brim, 28), (cx + brim - 8, 19), (cx, 14), (cx - brim + 8, 19)], hat_color)
        c.rect(cx - brim + 2, 26, cx + brim - 2, 29, trim)
        c.rect(cx - 3, 25, cx + 3, 30, AMBER)
        c.line(cx - brim + 2, 29, cx + brim - 2, 29, STEEL_DARK, 1)
    else:
        if hair is not None:
            c.ellipse(cx, 29, build.head_rx + 1, build.head_ry - 1, hair)
            c.rect(cx - build.head_rx - 1, 30, cx - build.jaw_half - 1, 46, hair)
            c.rect(cx + build.jaw_half + 1, 30, cx + build.head_rx + 1, 46, hair)
        else:
            c.ellipse(cx, 31, build.head_rx, build.head_ry, head)
        layer = _front_face_layer(build, face)
        _composite_masked(c, layer, lambda x, y: True)


def _draw_head_up(c: Canvas, build: CharacterBuild, *, cloak: tuple[int, int, int], head: tuple[int, int, int], trim: tuple[int, int, int], hood: bool, helmet: bool, hat: bool | tuple[int, int, int], hair: tuple[int, int, int] | None) -> None:
    cx = 64
    if hood:
        rx, ry = build.head_rx + 2, build.head_ry + 1
        c.ellipse(cx, 31, rx, ry, cloak)
        c.poly([(cx - rx + 2, 28), (cx, 14), (cx + rx - 2, 28)], cloak)
        c.ellipse(cx, 30, rx - 3, ry - 3, cloak)
        c.rect(cx - 6, 22, cx + 6, 25, trim)
        c.rect(cx - build.neck_half - 5, 42, cx + build.neck_half + 5, 48, cloak)
    elif helmet:
        rx = build.head_rx + 1
        c.ellipse(cx, 31, rx, build.head_ry, head)
        c.rect(cx - rx + 1, 28, cx + rx - 1, 40, head)
        c.rect(cx - build.jaw_half - 3, build.face_bottom - 1, cx + build.jaw_half + 3, build.face_bottom + 3, STEEL_DARK)
        c.rect(cx - 3, 15, cx + 3, 24, trim)
        c.rect(cx - 5, 21, cx + 5, 23, trim)
        c.line(cx, 26, cx, 39, STEEL_DARK, 1)
        c.rect(cx - 8, 39, cx + 8, 41, STEEL_DARK)
    elif hat:
        hat_color = hat if isinstance(hat, tuple) else head
        if hair is not None:
            c.ellipse(cx, 30, build.head_rx + 1, build.head_ry, hair)
            c.rect(cx - build.head_rx - 1, 30, cx + build.head_rx + 1, 46, hair)
        else:
            c.ellipse(cx, 31, build.head_rx, build.head_ry, head)
        brim = build.head_rx + 10
        c.poly([(cx - brim, 28), (cx + brim, 27), (cx + brim - 9, 19), (cx, 14), (cx - brim + 9, 19)], hat_color)
        c.rect(cx - brim + 2, 26, cx + brim - 2, 29, trim)
        c.rect(cx - 3, 25, cx + 3, 30, AMBER)
        c.line(cx - brim + 2, 29, cx + brim - 2, 29, STEEL_DARK, 1)
    else:
        if hair is not None:
            c.ellipse(cx, 30, build.head_rx + 1, build.head_ry, hair)
            c.rect(cx - build.head_rx - 1, 30, cx + build.head_rx + 1, 46, hair)
        else:
            c.ellipse(cx, 31, build.head_rx, build.head_ry, head)


def _composite_profile_face(c: Canvas, build: CharacterBuild, face: tuple[int, int, int], hair: tuple[int, int, int] | None) -> None:
    poly = _profile_face_poly(build)
    layer = Canvas(STANDARD_SIZE)
    layer.poly(poly, face)
    if hair is not None and build.female:
        layer.ellipse(60, 29, build.head_rx, 5, hair)
        layer.rect(57, 30, 62, 43, hair)
        layer.rect(63, 27, 73, 29, hair)
    ex0, ey0, ex1, ey1 = _profile_eye_rect(build)
    layer.rect(ex0, ey0, ex1, ey1, DARK)
    if build.has_beard:
        layer.rect(63, 43, 79, 47, ASH_DARK)
        layer.rect(70, 40, 81, 43, ASH_DARK)
    _composite_masked(c, layer, lambda x, y: _point_in_poly(x, y, poly))


def _draw_head_side(c: Canvas, build: CharacterBuild, *, cloak: tuple[int, int, int], head: tuple[int, int, int], face: tuple[int, int, int], trim: tuple[int, int, int], hood: bool, helmet: bool, hat: bool | tuple[int, int, int], hair: tuple[int, int, int] | None) -> None:
    cx = 64
    if hood:
        rx, ry = build.head_rx + 2, build.head_ry + 1
        c.ellipse(cx, 31, rx, ry, cloak)
        c.poly([(cx - rx + 2, 28), (cx, 14), (cx + rx - 2, 28)], cloak)
        c.ellipse(67, 34, build.jaw_half + 3, 12, (0x1C, 0x1F, 0x22))
        _composite_profile_face(c, build, face, hair)
        c.rect(cx - 5, 21, cx + 5, 23, trim)
    elif helmet:
        rx = build.head_rx + 1
        c.ellipse(cx, 31, rx, build.head_ry, head)
        c.rect(cx - rx + 1, 28, cx + rx - 3, 40, head)
        c.ellipse(67, 34, build.jaw_half + 4, 12, (0x1C, 0x1F, 0x22))
        _composite_profile_face(c, build, face, hair)
        c.rect(cx - 3, 15, cx + 3, 24, trim)
        c.rect(cx - 5, 21, cx + 5, 23, trim)
        c.line(cx - 8, 28, cx - 8, 40, STEEL_DARK, 1)
        c.rect(cx - build.jaw_half - 5, build.face_bottom, cx + 1, build.face_bottom + 3, STEEL_DARK)
    elif hat:
        hat_color = hat if isinstance(hat, tuple) else head
        if hair is not None:
            c.ellipse(61, 31, build.head_rx + 1, build.head_ry, hair)
        else:
            c.ellipse(64, 31, build.head_rx, build.head_ry, head)
        _composite_profile_face(c, build, face, hair)
        extent = build.head_rx + 10
        back = cx - extent
        front = cx + extent
        c.poly([(back + 2, 27), (front, 25), (front - 10, 19), (cx, 14), (back + 12, 19)], hat_color)
        c.rect(back + 4, 25, front - 4, 28, trim)
        c.rect(66, 25, 72, 30, AMBER)
        c.line(back + 4, 28, front - 4, 28, STEEL_DARK, 1)
    else:
        if hair is not None:
            c.ellipse(61, 31, build.head_rx + 1, build.head_ry, hair)
        else:
            c.ellipse(64, 31, build.head_rx, build.head_ry, head)
        _composite_profile_face(c, build, face, hair)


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
    direction: str = "down",
    female: bool = False,
    hair: tuple[int, int, int] | None = None,
    variant: int = 0,
    appearance_preset: bool = False,
) -> Canvas:
    build = FEMALE_BUILD if female else MALE_BUILD

    if direction == "up":
        return _draw_humanoid_up(
            build=build, cloak=cloak, body=body, trim=trim, leg=leg, boot=boot, head=head,
            accent=accent, hood=hood, helmet=helmet, hat=hat, weapon=weapon, shield=shield,
            backpack=backpack, staff=staff, face=face, hair=hair, variant=variant,
            appearance_preset=appearance_preset,
        )

    if direction == "side":
        return _draw_humanoid_side(
            build=build, cloak=cloak, body=body, trim=trim, leg=leg, boot=boot, head=head,
            accent=accent, hood=hood, helmet=helmet, hat=hat, weapon=weapon, shield=shield,
            backpack=backpack, staff=staff, face=face, hair=hair, variant=variant,
            appearance_preset=appearance_preset,
        )

    c = Canvas(STANDARD_SIZE)
    _draw_cloak_front(c, build, cloak, False)

    if backpack:
        c.ellipse(64, 58, 24, 23, LEATHER)
        c.rect(44, 50, 84, 68, LEATHER)
        c.rect(48, 42, 62, 52, LEATHER_LIGHT)
        c.rect(68, 42, 80, 52, LEATHER_LIGHT)
        c.rect(52, 54, 76, 57, WOOD_DARK)
        c.rect(58, 52, 60, 62, AMBER)
        c.rect(68, 52, 70, 62, AMBER)

    _draw_back_hair(c, build, "down", hair)
    _draw_front_legs(c, build, leg, boot, trim)
    _draw_front_torso(c, build, body, trim, cloak, False)
    c.rect(64 - build.neck_half, 42, 64 + build.neck_half, 52, face)
    _draw_front_arms(c, build, body, trim, head if helmet else LEATHER_LIGHT)

    if shield:
        c.ellipse(38, 64, 13, 19, WOOD)
        c.ellipse(38, 64, 10, 16, STEEL_DARK)
        c.ellipse(38, 64, 8, 13, STEEL_LIGHT)
        c.rect(36, 48, 40, 80, STEEL)
        c.ellipse(38, 64, 3, 4, AMBER)

    _draw_head_down(
        c, build, cloak=cloak, head=head, face=face, trim=trim, hood=hood, helmet=helmet,
        hat=hat, hair=hair,
    )
    _draw_braid(c, build, "down", hair)

    if weapon == "sword":
        c.line(88, 80, 102, 38, STEEL_LIGHT, 4)
        c.line(90, 80, 102, 42, STEEL, 2)
        c.rect(83, 76, 95, 80, WOOD_DARK)
        c.rect(86, 80, 90, 85, LEATHER)
        c.rect(86, 85, 90, 87, AMBER)
    elif weapon == "mace":
        c.line(86, 88, 98, 44, WOOD_DARK, 4)
        c.line(87, 86, 98, 46, WOOD, 1)
        c.ellipse(99, 40, 8, 9, STEEL_DARK)
        c.ellipse(99, 40, 6, 7, STEEL)
        c.rect(95, 32, 103, 36, STEEL_LIGHT)
        c.rect(88, 86, 92, 91, LEATHER)
    elif weapon == "dagger":
        c.line(87, 76, 97, 56, STEEL_LIGHT, 3)
        c.line(89, 76, 97, 58, STEEL, 1)
        c.rect(83, 74, 92, 77, LEATHER)
    elif weapon == "crossbow":
        c.line(42, 62, 86, 62, WOOD, 4)
        c.line(44, 51, 44, 73, WOOD_DARK, 3)
        c.line(84, 51, 84, 73, WOOD_DARK, 3)
        c.line(44, 51, 84, 73, BONE_DARK, 1)
        c.line(44, 73, 84, 51, BONE_DARK, 1)
        c.line(72, 62, 95, 62, STEEL_LIGHT, 2)
    elif weapon == "bow":
        for offset, dx in (
            (-16, 4), (-14, 3), (-11, 2), (-7, 1), (-3, 0),
            (0, 0), (3, 0), (7, 1), (11, 2), (14, 3), (16, 4),
        ):
            c.rect(88 + dx, 66 + offset, 90 + dx, 67 + offset, WOOD_LIGHT)
        c.line(88, 50, 88, 82, BONE_DARK, 1)

    if staff:
        c.rect(90, 38, 95, 108, WOOD)
        c.rect(91, 40, 92, 107, WOOD_LIGHT)
        c.ellipse(92, 34, 8, 8, TEAL_DARK)
        c.ellipse(92, 34, 5, 5, TEAL)
        c.ellipse(92, 34, 3, 3, TEAL_LIGHT)

    c.rect(56, 70, 71, 85, STEEL_DARK)
    c.rect(60, 67, 67, 70, STEEL)

    _apply_character_details(
        c, "down", build=build, cloak=cloak, trim=trim, head=head, face=face, hood=hood, helmet=helmet,
        hat=hat, hair=hair, female=female, variant=variant,
        appearance_preset=appearance_preset,
    )
    c.shade()
    c.outline(thickness=1)

    if hood:
        for x0, y0, x1, y1 in _front_eye_rects(build):
            c.rect(x0, y0, x1, y1, accent)

    c.rect(58, 72, 69, 83, accent)
    c.rect(60, 74, 65, 80, AMBER_LIGHT)
    c.rect(61, 75, 63, 78, EMBER_CORE)
    return c


def _draw_humanoid_up(
    *,
    build: CharacterBuild,
    cloak: tuple[int, int, int],
    body: tuple[int, int, int],
    trim: tuple[int, int, int],
    leg: tuple[int, int, int],
    boot: tuple[int, int, int],
    head: tuple[int, int, int],
    accent: tuple[int, int, int],
    hood: bool,
    helmet: bool,
    hat: bool | tuple[int, int, int],
    weapon: str,
    shield: bool,
    backpack: bool,
    staff: bool,
    face: tuple[int, int, int],
    hair: tuple[int, int, int] | None,
    variant: int,
    appearance_preset: bool = False,
) -> Canvas:
    c = Canvas(STANDARD_SIZE)
    _draw_cloak_front(c, build, cloak, True)

    if backpack:
        c.ellipse(64, 58, 22, 20, LEATHER)
        c.rect(46, 46, 82, 70, LEATHER)
        c.rect(48, 40, 60, 48, LEATHER_LIGHT)
        c.rect(68, 40, 80, 48, LEATHER_LIGHT)
        c.rect(48, 54, 80, 58, WOOD_DARK)
        c.rect(54, 48, 58, 68, LEATHER_LIGHT)
        c.rect(70, 48, 74, 68, LEATHER_LIGHT)
        c.rect(58, 60, 70, 68, LEATHER)
        c.rect(60, 62, 68, 66, AMBER)

    _draw_back_hair(c, build, "up", hair)
    _draw_front_legs(c, build, leg, boot, trim)
    _draw_front_torso(c, build, body, trim, cloak, True)
    c.rect(64 - build.neck_half, 42, 64 + build.neck_half, 52, face)
    _draw_front_arms(c, build, body, trim, head if helmet else LEATHER_LIGHT)

    if shield:
        c.ellipse(64, 60, 17, 22, WOOD)
        c.ellipse(64, 60, 13, 18, STEEL_DARK)
        c.ellipse(64, 60, 9, 14, STEEL)
        c.rect(62, 44, 66, 76, STEEL_LIGHT)
        c.ellipse(64, 60, 4, 5, AMBER)

    _draw_head_up(
        c, build, cloak=cloak, head=head, trim=trim, hood=hood, helmet=helmet, hat=hat, hair=hair,
    )
    _draw_braid(c, build, "up", hair)

    if weapon == "sword":
        c.line(88, 80, 102, 38, STEEL_LIGHT, 4)
        c.line(90, 80, 102, 42, STEEL, 2)
        c.rect(83, 76, 95, 80, WOOD_DARK)
        c.rect(86, 80, 90, 85, LEATHER)
        c.rect(86, 85, 90, 87, AMBER)
    elif weapon == "mace":
        c.line(86, 88, 98, 44, WOOD_DARK, 4)
        c.line(87, 86, 98, 46, WOOD, 1)
        c.ellipse(99, 40, 8, 9, STEEL_DARK)
        c.ellipse(99, 40, 6, 7, STEEL)
        c.rect(95, 32, 103, 36, STEEL_LIGHT)
        c.rect(88, 86, 92, 91, LEATHER)
    elif weapon == "dagger":
        c.line(87, 76, 97, 56, STEEL_LIGHT, 3)
        c.line(89, 76, 97, 58, STEEL, 1)
        c.rect(83, 74, 92, 77, LEATHER)
    elif weapon == "crossbow":
        c.line(42, 62, 86, 62, WOOD, 4)
        c.line(44, 51, 44, 73, WOOD_DARK, 3)
        c.line(84, 51, 84, 73, WOOD_DARK, 3)
        c.line(44, 51, 84, 73, BONE_DARK, 1)
        c.line(44, 73, 84, 51, BONE_DARK, 1)
        c.line(72, 62, 95, 62, STEEL_LIGHT, 2)
    elif weapon == "bow":
        for offset, dx in (
            (-16, 4), (-14, 3), (-11, 2), (-7, 1), (-3, 0),
            (0, 0), (3, 0), (7, 1), (11, 2), (14, 3), (16, 4),
        ):
            c.rect(88 + dx, 66 + offset, 90 + dx, 67 + offset, WOOD_LIGHT)
        c.line(88, 50, 88, 82, BONE_DARK, 1)

    if staff:
        c.rect(90, 38, 95, 108, WOOD)
        c.rect(91, 40, 92, 107, WOOD_LIGHT)
        c.ellipse(92, 34, 8, 8, TEAL_DARK)
        c.ellipse(92, 34, 5, 5, TEAL)
        c.ellipse(92, 34, 3, 3, TEAL_LIGHT)

    c.rect(56, 70, 71, 85, STEEL_DARK)
    c.rect(60, 67, 67, 70, STEEL)

    _apply_character_details(
        c, "up", build=build, cloak=cloak, trim=trim, head=head, face=face, hood=hood, helmet=helmet,
        hat=hat, hair=hair, female=build.female, variant=variant,
        appearance_preset=appearance_preset,
    )
    c.shade()
    c.outline(thickness=1)

    c.rect(58, 72, 69, 83, accent)
    c.rect(60, 74, 65, 80, AMBER_LIGHT)
    c.rect(61, 75, 63, 78, EMBER_CORE)
    return c


def _draw_humanoid_side(
    *,
    build: CharacterBuild,
    cloak: tuple[int, int, int],
    body: tuple[int, int, int],
    trim: tuple[int, int, int],
    leg: tuple[int, int, int],
    boot: tuple[int, int, int],
    head: tuple[int, int, int],
    accent: tuple[int, int, int],
    hood: bool,
    helmet: bool,
    hat: bool | tuple[int, int, int],
    weapon: str,
    shield: bool,
    backpack: bool,
    staff: bool,
    face: tuple[int, int, int],
    hair: tuple[int, int, int] | None,
    variant: int,
    appearance_preset: bool = False,
) -> Canvas:
    c = Canvas(STANDARD_SIZE)
    top_back = build.side_chest_back + 5
    trail = build.side_hem_back - 8
    c.poly(
        [
            (top_back, 40), (top_back - 10, 54), (trail, 76), (trail + 5, 98),
            (top_back, 93), (build.side_hip_front - 2, 88), (build.side_hip_front - 3, 54),
        ],
        cloak,
    )
    c.rect(top_back - 4, 82, build.side_hip_front - 4, 90, cloak)
    c.line(top_back - 10, 54, trail + 6, 94, DARK, 1)
    c.line(top_back + 2, 48, top_back - 8, 92, DARK, 1)

    _draw_back_hair(c, build, "side", hair)
    _draw_side_legs(c, build, leg, boot, trim)
    _draw_side_torso(c, build, body, trim, cloak)
    c.rect(64 - build.neck_half - 2, 42, 64 + build.neck_half - 2, 52, face)
    _draw_side_arm(c, build, body, trim, head if helmet else LEATHER_LIGHT)

    if backpack:
        c.rect(42, 46, 58, 72, LEATHER)
        c.rect(44, 42, 54, 50, LEATHER_LIGHT)
        c.rect(42, 54, 58, 58, WOOD_DARK)
        c.rect(50, 58, 56, 66, AMBER)

    if shield:
        c.ellipse(74, 64, 10, 17, WOOD)
        c.ellipse(74, 64, 7, 14, STEEL_DARK)
        c.ellipse(74, 64, 5, 10, STEEL_LIGHT)
        c.ellipse(74, 64, 2, 3, AMBER)

    _draw_head_side(
        c, build, cloak=cloak, head=head, face=face, trim=trim, hood=hood, helmet=helmet,
        hat=hat, hair=hair,
    )
    _draw_braid(c, build, "side", hair)

    if weapon == "sword":
        c.line(78, 78, 98, 38, STEEL_LIGHT, 4)
        c.line(80, 78, 98, 42, STEEL, 2)
        c.rect(73, 74, 85, 78, WOOD_DARK)
        c.rect(76, 78, 80, 83, LEATHER)
        c.rect(76, 83, 80, 85, AMBER)
    elif weapon == "mace":
        c.line(76, 88, 96, 44, WOOD_DARK, 4)
        c.line(77, 86, 96, 46, WOOD, 1)
        c.ellipse(97, 40, 8, 9, STEEL_DARK)
        c.ellipse(97, 40, 6, 7, STEEL)
        c.rect(93, 32, 101, 36, STEEL_LIGHT)
        c.rect(78, 86, 82, 91, LEATHER)
    elif weapon == "dagger":
        c.line(78, 74, 92, 54, STEEL_LIGHT, 3)
        c.line(80, 74, 92, 56, STEEL, 1)
        c.rect(74, 72, 83, 75, LEATHER)
    elif weapon == "crossbow":
        c.line(58, 62, 96, 62, WOOD, 4)
        c.line(66, 51, 66, 73, WOOD_DARK, 3)
        c.line(86, 51, 86, 73, WOOD_DARK, 3)
        c.line(66, 51, 86, 73, BONE_DARK, 1)
        c.line(66, 73, 86, 51, BONE_DARK, 1)
        c.line(86, 62, 103, 62, STEEL_LIGHT, 2)
    elif weapon == "bow":
        for offset, dx in (
            (-16, 4), (-14, 3), (-11, 2), (-7, 1), (-3, 0),
            (0, 0), (3, 0), (7, 1), (11, 2), (14, 3), (16, 4),
        ):
            c.rect(88 + dx, 60 + offset, 90 + dx, 61 + offset, WOOD_LIGHT)
        c.line(88, 44, 88, 76, BONE_DARK, 1)

    if staff:
        c.rect(84, 38, 89, 108, WOOD)
        c.rect(85, 40, 86, 107, WOOD_LIGHT)
        c.ellipse(86, 34, 8, 8, TEAL_DARK)
        c.ellipse(86, 34, 5, 5, TEAL)
        c.ellipse(86, 34, 3, 3, TEAL_LIGHT)

    c.rect(52, 70, 65, 84, STEEL_DARK)
    c.rect(56, 67, 62, 70, STEEL)

    _apply_character_details(
        c, "side", build=build, cloak=cloak, trim=trim, head=head, face=face, hood=hood, helmet=helmet,
        hat=hat, hair=hair, female=build.female, variant=variant,
        appearance_preset=appearance_preset,
    )
    c.shade()
    c.outline(thickness=1)

    ex0, ey0, ex1, ey1 = _profile_eye_rect(build)
    if hood:
        c.rect(ex0, ey0, ex1, ey1, accent)
    elif not helmet and not hat:
        c.rect(ex0, ey0, ex1, ey1, DARK)

    c.rect(54, 72, 63, 82, accent)
    c.rect(56, 74, 61, 80, AMBER_LIGHT)
    c.rect(57, 75, 59, 78, EMBER_CORE)
    return c


def _draw_variant_head_accent(
    c: Canvas,
    direction: str,
    variant: int,
    hair: tuple[int, int, int] | None,
    trim: tuple[int, int, int],
) -> None:
    """Adds a class-appropriate headgear accent so preset hair colours read on every silhouette."""
    accent = hair if hair is not None else trim
    if direction == "side":
        if variant in (0, 2, 4, 6):
            c.poly([(54, 18), (64, 14), (67, 20), (58, 23)], accent)
            c.rect(56, 20, 65, 22, trim)
        else:
            c.poly([(52, 19), (40, 15), (46, 26), (56, 23)], accent)
            c.rect(45, 22, 53, 24, trim)
        return

    if variant in (0, 2, 4, 6):
        c.poly([(60, 18), (64, 14), (68, 18), (68, 22), (60, 22)], accent)
        c.rect(60, 20, 68, 22, trim)
    else:
        c.poly([(72, 19), (83, 15), (80, 27), (71, 24)], accent)
        c.rect(72, 22, 79, 24, trim)


def _draw_variant_face_details(
    c: Canvas,
    direction: str,
    build: CharacterBuild,
    variant: int,
    trim: tuple[int, int, int],
    hair: tuple[int, int, int] | None,
) -> None:
    """Adds scars, war paint, eye glints and beards so faces differ across presets."""
    if direction == "up":
        return

    if direction == "side":
        ex0, ey0, ex1, ey1 = _profile_eye_rect(build)
        fx = 64
        fy = build.face_bottom
        if variant == 0:
            c.line(fx + 7, 36, fx + 11, fy - 5, RUST_DARK, 1)
        elif variant == 1:
            c.rect(fx + 5, 39, fx + 13, 41, trim)
            c.rect(fx + 7, 43, fx + 12, 44, trim)
        elif variant == 2:
            c.rect(ex0, ey0, ex1, ey1, AMBER)
            c.line(fx + 8, 34, fx + 10, 44, RUST_DARK, 1)
        elif variant == 3:
            c.rect(fx + 6, 37, fx + 8, fy - 4, CRIMSON_DARK)
            c.rect(fx + 10, 37, fx + 12, fy - 4, CRIMSON_DARK)
        elif variant == 4:
            c.rect(ex0, ey0, ex1, ey1, DARK)
            c.line(fx + 6, 36, fx + 10, 42, ASH_DARK, 1)
            c.rect(fx + 1, fy - 4, fx + 12, fy - 1, hair if hair is not None else ASH_DARK)
        elif variant == 5:
            c.rect(fx + 4, 34, fx + 12, 36, BONE_DARK)
            c.rect(fx + 6, 40, fx + 11, 41, BONE_DARK)
        elif variant == 6:
            c.rect(fx + 5, 38, fx + 12, 39, CRIMSON_DARK)
            c.rect(fx + 5, 41, fx + 12, 42, CRIMSON_DARK)
            c.rect(ex0, ey0, ex1, ey1, AMBER)
        else:
            c.rect(ex0, ey0, ex1, ey1, BONE)
            c.line(fx + 8, 32, fx + 11, 44, CRIMSON_DARK, 1)
        return

    cx = 64
    jh = build.jaw_half
    top = 33
    bottom = build.face_bottom
    eye_l, eye_r = _front_eye_rects(build)

    if variant == 0:
        c.line(cx + jh - 1, top + 2, cx + jh - 4, bottom - 4, RUST_DARK, 1)
    elif variant == 1:
        c.rect(cx - jh + 1, top + 7, cx - 2, top + 8, trim)
        c.rect(cx + 2, top + 7, cx + jh - 1, top + 8, trim)
        c.rect(cx - jh + 2, top + 11, cx - 3, top + 12, trim)
        c.rect(cx + 3, top + 11, cx + jh - 2, top + 12, trim)
    elif variant == 2:
        c.rect(eye_l[0], eye_l[1], eye_l[2], eye_l[3], AMBER)
        c.rect(eye_r[0], eye_r[1], eye_r[2], eye_r[3], AMBER)
        c.line(cx + 2, top + 2, cx + jh - 4, bottom - 5, RUST_DARK, 1)
    elif variant == 3:
        c.rect(cx - jh + 1, top + 6, cx - jh + 3, bottom - 5, CRIMSON_DARK)
        c.rect(cx + jh - 3, top + 6, cx + jh - 1, bottom - 5, CRIMSON_DARK)
    elif variant == 4:
        c.rect(eye_l[0], eye_l[1], eye_l[2], eye_l[3], DARK)
        c.line(cx - jh + 1, top + 3, cx + jh - 2, bottom - 4, ASH_DARK, 1)
        if build.has_beard:
            c.rect(cx - jh + 1, bottom - 5, cx + jh - 1, bottom - 1, hair if hair is not None else ASH_DARK)
    elif variant == 5:
        c.rect(cx - jh + 1, top + 1, cx + jh - 1, top + 3, BONE_DARK)
        c.rect(cx - jh + 2, top + 8, cx - jh + 4, top + 10, BONE)
        c.rect(cx + jh - 4, top + 8, cx + jh - 2, top + 10, BONE)
    elif variant == 6:
        c.rect(eye_l[0], eye_l[1], eye_l[2], eye_l[3], AMBER)
        c.rect(eye_r[0], eye_r[1], eye_r[2], eye_r[3], AMBER)
        c.rect(cx - jh + 1, top + 8, cx + jh - 1, top + 9, CRIMSON_DARK)
        c.rect(cx - jh + 3, top + 12, cx + jh - 3, top + 13, CRIMSON_DARK)
    else:
        c.rect(eye_l[0], eye_l[1], eye_l[2], eye_l[3], BONE)
        c.rect(eye_r[0], eye_r[1], eye_r[2], eye_r[3], BONE)
        c.line(cx + 1, top + 1, cx + 3, bottom - 3, CRIMSON_DARK, 1)


def _draw_variant_cloak_cut(
    c: Canvas,
    direction: str,
    build: CharacterBuild,
    variant: int,
    cloak: tuple[int, int, int],
    trim: tuple[int, int, int],
) -> None:
    """Changes mantle, collar, sash and coat-tail cuts across the eight presets."""
    cx = 64
    sh = build.shoulder_half
    ch = build.chest_half
    hip = build.hip_half

    if direction == "side":
        if variant == 0:
            c.poly([(52, 42), (80, 42), (84, 48), (72, 52), (52, 50)], trim)
            c.rect(54, 49, 78, 51, cloak)
        elif variant == 1:
            c.rect(48, 30, 56, 48, cloak)
            c.rect(48, 30, 50, 48, trim)
            c.rect(72, 40, 80, 46, trim)
        elif variant == 2:
            c.poly([(54, 44), (66, 43), (84, 80), (74, 84)], trim)
            c.rect(76, 88, 82, 98, cloak)
            c.rect(76, 94, 82, 96, trim)
        elif variant == 3:
            c.poly([(50, 42), (82, 42), (86, 50), (70, 54), (50, 51)], cloak)
            c.line(51, 50, 84, 50, trim, 2)
            c.poly([(70, 58), (82, 60), (85, 76), (74, 72)], trim)
        elif variant == 4:
            c.poly([(44, 76), (54, 74), (56, 100), (46, 98)], cloak)
            c.line(45, 97, 55, 98, trim, 2)
            c.rect(70, 82, 78, 102, cloak)
            c.rect(77, 82, 79, 102, trim)
        elif variant == 5:
            c.poly([(50, 42), (68, 42), (66, 54), (50, 56)], trim)
            c.line(51, 54, 66, 53, cloak, 1)
            c.poly([(52, 54), (62, 55), (60, 72), (50, 68)], cloak)
        elif variant == 6:
            c.poly([(48, 44), (80, 44), (84, 54), (60, 58), (48, 52)], trim)
            for x in (48, 56, 64, 72, 80):
                c.poly([(x - 3, 96), (x, 104), (x + 3, 96)], trim)
            c.line(46, 60, 54, 82, DARK, 1)
        else:
            c.poly([(46, 40), (56, 38), (58, 96), (48, 94)], cloak)
            c.line(48, 42, 49, 94, trim, 2)
            c.rect(54, 30, 60, 48, trim)
            c.rect(60, 32, 66, 44, cloak)
        return

    if variant == 0:
        c.poly([(cx - sh - 1, 42), (cx + sh + 1, 42), (cx + sh, 49), (cx + ch, 53), (cx - ch, 53), (cx - sh, 49)], trim)
        c.poly([(cx - sh + 3, 44), (cx + sh - 3, 44), (cx + sh - 3, 47), (cx + ch - 3, 50), (cx - ch + 3, 50), (cx - sh + 3, 47)], cloak)
    elif variant == 1:
        c.rect(cx - build.jaw_half - 6, 30, cx - build.jaw_half - 3, 48, cloak)
        c.rect(cx + build.jaw_half + 3, 30, cx + build.jaw_half + 6, 48, cloak)
        c.rect(cx - build.jaw_half - 6, 30, cx - build.jaw_half - 5, 48, trim)
        c.rect(cx + build.jaw_half + 5, 30, cx + build.jaw_half + 6, 48, trim)
        c.rect(cx - sh + 1, 40, cx + sh - 1, 44, cloak)
        c.rect(cx - sh + 2, 44, cx + sh - 2, 46, trim)
    elif variant == 2:
        c.poly([(cx - sh + 2, 40), (cx - sh + 8, 40), (cx + hip, 68), (cx + hip - 7, 72)], trim)
        c.line(cx - sh + 5, 42, cx + hip - 4, 69, cloak, 1)
        c.rect(cx - hip, 98, cx - hip + 7, 103, trim)
        c.rect(cx + hip - 7, 98, cx + hip, 103, trim)
    elif variant == 3:
        c.poly([(cx - sh - 2, 40), (cx + sh + 2, 40), (cx + sh, 50), (cx + sh - 4, 56), (cx - ch, 50), (cx - sh + 4, 56), (cx - sh, 50)], cloak)
        c.line(cx - sh + 2, 49, cx + sh - 2, 49, trim, 2)
        c.poly([(cx + ch - 4, 52), (cx + ch, 52), (cx + ch - 1, 68), (cx + ch - 4, 66)], trim)
    elif variant == 4:
        c.poly([(cx - hip - 4, 76), (cx - hip + 4, 76), (cx - hip + 3, 103), (cx - hip - 3, 100)], cloak)
        c.line(cx - hip - 2, 99, cx - hip + 2, 101, trim, 2)
        c.poly([(cx + hip - 4, 76), (cx + hip + 4, 76), (cx + hip + 3, 103), (cx + hip - 3, 100)], cloak)
        c.line(cx + hip - 2, 99, cx + hip + 2, 101, trim, 2)
    elif variant == 5:
        c.poly([(cx - sh - 1, 40), (cx + 2, 42), (cx - 6, 78), (cx - sh + 2, 68)], trim)
        c.line(cx - sh + 2, 46, cx + 1, 45, cloak, 1)
        c.rect(cx - sh, 68, cx - sh + 8, 74, cloak)
    elif variant == 6:
        c.poly([(cx - sh - 1, 40), (cx + sh + 1, 40), (cx + sh - 2, 52), (cx, 58), (cx - sh + 2, 52)], trim)
        c.line(cx - sh + 4, 50, cx + sh - 4, 50, cloak, 1)
        for x in (cx - hip, cx - hip + 6, cx, cx + hip - 6, cx + hip):
            c.poly([(x - 3, 94), (x, 102), (x + 3, 94)], trim)
        c.rect(cx - 4, 62, cx + 4, 64, DARK)
    else:
        c.poly([(cx - sh + 4, 40), (cx + sh - 4, 40), (cx + sh - 7, 50), (cx - sh + 7, 50)], cloak)
        c.line(cx - sh + 4, 40, cx + sh - 4, 40, trim, 2)
        c.line(cx, 50, cx, 70, trim, 2)
        c.poly([(cx - hip - 1, 70), (cx - hip + 5, 70), (cx - hip + 3, 104), (cx - hip - 4, 100)], trim)
        c.poly([(cx + hip - 5, 70), (cx + hip + 1, 70), (cx + hip + 4, 100), (cx + hip - 3, 104)], trim)
        c.rect(cx - build.jaw_half - 5, 29, cx + build.jaw_half + 5, 33, trim)


def _draw_variant_accessory(
    c: Canvas,
    direction: str,
    build: CharacterBuild,
    variant: int,
    cloak: tuple[int, int, int],
    trim: tuple[int, int, int],
) -> None:
    """Adds pouches, rosaries, bone charms, bandoliers and reliquaries tied to each preset."""
    if direction == "side":
        if variant == 0:
            for i, y in enumerate(range(74, 96, 3)):
                c.rect(58 + (i % 2), y, 60 + (i % 2), y + 1, BONE if i % 2 == 0 else BONE_DARK)
            c.rect(57, 96, 62, 99, AMBER)
        elif variant == 1:
            c.rect(56, 72, 67, 84, LEATHER_LIGHT)
            c.rect(56, 72, 67, 76, LEATHER)
            c.rect(60, 74, 63, 77, AMBER)
        elif variant == 2:
            for x, y in ((66, 48), (68, 51), (70, 54), (72, 57)):
                c.rect(x, y, x + 1, y + 1, BONE_DARK)
            c.rect(71, 58, 77, 65, BONE)
            c.rect(73, 60, 75, 63, BONE_DARK)
        elif variant == 3:
            c.line(76, 44, 54, 82, LEATHER_LIGHT, 3)
            c.rect(62, 62, 66, 66, AMBER)
            c.rect(48, 72, 58, 82, LEATHER_LIGHT)
            c.rect(48, 72, 58, 75, LEATHER)
        elif variant == 4:
            c.rect(58, 72, 72, 86, LEATHER)
            c.rect(58, 72, 72, 76, LEATHER_LIGHT)
            c.rect(64, 76, 67, 80, AMBER)
            for i, y in enumerate(range(76, 96, 3)):
                c.rect(74 + (i % 2), y, 76 + (i % 2), y + 1, BONE)
        elif variant == 5:
            for y in (80, 86, 92):
                c.line(58, y, 60, y + 5, BONE_DARK, 1)
                c.rect(56, y + 4, 60, y + 8, BONE)
        elif variant == 6:
            c.rect(54, 70, 78, 72, BONE_DARK)
            c.rect(60, 74, 70, 84, LEATHER_LIGHT)
            c.rect(60, 74, 70, 77, LEATHER)
            for x in (56, 64, 72):
                c.rect(x, 94, x + 2, 98, BONE)
        else:
            for i, x in enumerate((60, 64, 68, 72)):
                c.rect(x, 52 + i, x + 1, 53 + i, BONE_DARK)
            c.rect(66, 58, 74, 65, STEEL_LIGHT)
            c.rect(68, 60, 72, 63, AMBER)
            c.rect(58, 74, 68, 86, LEATHER_LIGHT)
            c.rect(58, 74, 68, 77, LEATHER)
        return

    if variant == 0:
        x0 = 73 if direction == "down" else 55
        for i, y in enumerate(range(78, 96, 3)):
            c.rect(x0 + (i % 2), y, x0 + 1 + (i % 2), y + 1, BONE if i % 2 == 0 else BONE_DARK)
        c.rect(x0, 96, x0 + 3, 99, AMBER)
    elif variant == 1:
        x0 = 44 if direction == "down" else 74
        c.rect(x0, 72, x0 + 12, 86, LEATHER_LIGHT)
        c.rect(x0, 72, x0 + 12, 76, LEATHER)
        c.rect(x0 + 4, 74, x0 + 8, 78, AMBER)
    elif variant == 2:
        for i, x in enumerate(range(52, 78, 4)):
            y = 48 + (i % 2)
            c.rect(x, y, x + 1, y + 1, BONE_DARK)
        c.rect(62, 55, 67, 62, BONE)
        c.rect(64, 57, 65, 60, BONE_DARK)
    elif variant == 3:
        c.line(84, 44, 46, 82, LEATHER_LIGHT, 3)
        c.rect(62, 60, 67, 65, AMBER)
        c.rect(42, 72, 54, 84, LEATHER_LIGHT)
        c.rect(42, 72, 54, 76, LEATHER)
    elif variant == 4:
        c.rect(70, 72, 84, 88, LEATHER)
        c.rect(70, 72, 84, 77, LEATHER_LIGHT)
        c.rect(74, 78, 78, 82, AMBER)
        for i, y in enumerate(range(78, 96, 3)):
            c.rect(49 + (i % 2), y, 51 + (i % 2), y + 1, BONE)
    elif variant == 5:
        for x0 in (47, 76):
            c.line(x0, 80, x0 + 2, 86, BONE_DARK, 1)
            c.rect(x0 - 1, 86, x0 + 4, 92, BONE)
            c.rect(x0 + 1, 88, x0 + 2, 90, BONE_DARK)
    elif variant == 6:
        c.rect(46, 70, 82, 72, BONE_DARK)
        c.rect(70, 74, 82, 86, LEATHER_LIGHT)
        c.rect(70, 74, 82, 78, LEATHER)
        c.rect(74, 76, 78, 80, AMBER)
        for x in (50, 56, 62):
            c.rect(x, 94, x + 2, 98, BONE)
    else:
        for i, x in enumerate((54, 58, 62, 66, 70, 74)):
            y = 49 + (i % 2)
            c.rect(x, y, x + 1, y + 1, BONE_DARK)
        c.rect(61, 57, 69, 65, STEEL_LIGHT)
        c.rect(63, 59, 67, 63, AMBER)
        x0 = 42 if direction == "down" else 74
        c.rect(x0, 73, x0 + 11, 86, LEATHER_LIGHT)
        c.rect(x0, 73, x0 + 11, 77, LEATHER)


def _apply_character_details(
    c: Canvas,
    direction: str,
    *,
    build: CharacterBuild,
    cloak: tuple[int, int, int],
    trim: tuple[int, int, int],
    head: tuple[int, int, int],
    face: tuple[int, int, int],
    hood: bool,
    helmet: bool,
    hat: bool | tuple[int, int, int],
    hair: tuple[int, int, int] | None,
    female: bool,
    variant: int,
    appearance_preset: bool = False,
) -> None:
    """Applies curated appearance presets before shading (T10.7, T12.1, T12.2)."""
    if not appearance_preset:
        # NPCs retain the compact T10.7/T12.1 cloth accents only.
        if variant == 1:
            if direction == "side":
                c.rect(60, 54, 72, 64, trim)
            else:
                width = 4 if build.female else 6
                c.rect(64 - width, 54, 64 + width, 64, trim)
        elif variant == 2:
            if direction == "side":
                c.rect(build.side_chest_back + 4, 44, build.side_chest_front - 2, 49, trim)
                c.rect(64, 56, 72, 62, trim)
            else:
                half = build.chest_half - 2
                c.rect(64 - half, 44, 64 + half, 49, trim)
                c.rect(64 - 4, 56, 64 + 4, 62, trim)
        return

    _ = (head, face, hood, helmet, hat)
    preset = variant % 8
    _draw_variant_cloak_cut(c, direction, build, preset, cloak, trim)
    _draw_variant_accessory(c, direction, build, preset, cloak, trim)
    _draw_variant_face_details(c, direction, build, preset, trim, hair)
    _draw_variant_head_accent(c, direction, preset, hair, trim)

    if female and hair is not None and direction != "up" and preset in (1, 3, 5, 7):
        if direction == "side":
            c.rect(43, 74, 47, 84, hair)
            c.rect(44, 78, 46, 80, LEATHER)
        else:
            c.rect(81, 74, 85, 84, hair)
            c.rect(82, 78, 84, 80, LEATHER)

def draw_direwolf(direction: str = "down") -> Canvas:
    if direction == "up":
        return _draw_direwolf_up()
    if direction == "side":
        return _draw_direwolf_side()

    c = Canvas(STANDARD_SIZE)

    # Tail sweeping to the upper left.
    c.poly([(44, 66), (51, 58), (32, 34), (27, 38), (38, 64)], ASH)
    c.poly([(36, 54), (44, 58), (30, 36)], ASH_LIGHT)

    # Muscular torso & thick shoulder ruff.
    c.ellipse(64, 52, 30, 34, ASH)
    c.ellipse(64, 42, 24, 22, ASH_LIGHT)
    c.ellipse(64, 60, 20, 23, ASH_DARK)

    # Pale jagged bone ridge along the spine, top reaches y=16.
    for index, x in enumerate((42, 52, 62, 72, 82)):
        top = 16 + (index % 2) * 3
        c.poly([(x - 6, 38), (x, top), (x + 6, 38)], BONE_DARK)
        c.poly([(x - 3, 36), (x, top + 2), (x + 3, 36)], BONE)

    # Four tapered legs with broad paws anchored at y=108.
    for x, shade in ((38, ASH), (50, ASH_LIGHT), (72, ASH_LIGHT), (84, ASH)):
        c.poly([(x, 76), (x + 10, 76), (x + 12, 104), (x - 2, 104)], shade)
        c.rect(x - 4, 102, x + 12, 108, ASH_DARK)
        c.rect(x + 8, 100, x + 11, 103, BONE_DARK)

    # Shaggy dark mane framing the head.
    c.ellipse(64, 82, 24, 19, ASH_DARK)

    # Head, ears, and pale snout.
    c.ellipse(64, 86, 18, 14, ASH_LIGHT)
    c.poly([(50, 78), (37, 58), (60, 72)], ASH)
    c.poly([(78, 78), (91, 58), (68, 72)], ASH)
    c.poly([(42, 62), (35, 52), (50, 58)], ASH_DARK)
    c.poly([(86, 62), (93, 52), (78, 58)], ASH_DARK)
    c.ellipse(64, 98, 12, 9, BONE_DARK)
    c.rect(60, 100, 68, 108, ASH_DARK)

    c.shade()
    c.outline(thickness=1)

    # Feral red eyes and pale fangs.
    c.rect(56, 83, 59, 85, FERAL_RED)
    c.rect(69, 83, 72, 85, FERAL_RED)
    c.rect(58, 103, 60, 106, BONE)
    c.rect(68, 103, 70, 106, BONE)
    return c


def _draw_direwolf_up() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Tail draping to the upper left.
    c.poly([(44, 62), (51, 54), (32, 34), (27, 38), (38, 60)], ASH)
    c.poly([(36, 52), (44, 55), (30, 36)], ASH_LIGHT)

    # Muscular back and shoulder ruff seen from behind.
    c.ellipse(64, 62, 28, 26, ASH)
    c.ellipse(64, 54, 24, 20, ASH_LIGHT)
    c.ellipse(64, 72, 20, 16, ASH_DARK)
    for index, x in enumerate((46, 55, 64, 73, 82)):
        top = 30 + (index % 2) * 3
        c.poly([(x - 5, 46), (x, top), (x + 5, 46)], BONE_DARK)
        c.poly([(x - 2, 44), (x, top + 2), (x + 2, 44)], BONE)

    # Four legs with paws anchored at y=108.
    for x, shade in ((38, ASH), (50, ASH_LIGHT), (72, ASH_LIGHT), (84, ASH)):
        c.poly([(x, 76), (x + 10, 76), (x + 12, 104), (x - 2, 104)], shade)
        c.rect(x - 4, 102, x + 12, 108, ASH_DARK)
        c.rect(x + 8, 100, x + 11, 103, BONE_DARK)

    # Back of the shaggy head and ears, no face.
    c.ellipse(64, 44, 20, 17, ASH_DARK)
    c.ellipse(64, 30, 16, 14, ASH_LIGHT)
    c.poly([(49, 30), (40, 16), (58, 24)], ASH)
    c.poly([(79, 30), (88, 16), (70, 24)], ASH)
    c.poly([(44, 20), (39, 16), (52, 24)], ASH_DARK)
    c.poly([(84, 20), (89, 16), (76, 24)], ASH_DARK)
    c.ellipse(64, 38, 11, 9, ASH)

    c.shade()
    c.outline(thickness=1)
    return c


def _draw_direwolf_side() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Tail streaming behind to the left.
    c.poly([(44, 60), (36, 46), (22, 38), (28, 54), (40, 68)], ASH)
    c.poly([(34, 52), (42, 58), (26, 40)], ASH_LIGHT)

    # Elongated torso profile.
    c.ellipse(60, 58, 32, 22, ASH)
    c.ellipse(58, 50, 26, 16, ASH_LIGHT)
    c.ellipse(60, 66, 24, 14, ASH_DARK)

    # Bone ridge along the top of the back.
    for x in (40, 50, 60, 70):
        c.poly([(x - 5, 42), (x, 30), (x + 5, 42)], BONE_DARK)
        c.poly([(x - 2, 40), (x, 32), (x + 2, 40)], BONE)

    # Four legs in profile with paws at y=108.
    for x, shade in ((36, ASH), (48, ASH_LIGHT), (70, ASH_LIGHT), (82, ASH)):
        c.poly([(x, 72), (x + 10, 72), (x + 11, 102), (x - 2, 102)], shade)
        c.rect(x - 3, 102, x + 11, 108, ASH_DARK)
        c.rect(x + 7, 100, x + 10, 103, BONE_DARK)

    # Forward head, ears, snout and fangs.
    c.ellipse(84, 50, 16, 16, ASH_DARK)
    c.ellipse(90, 42, 16, 13, ASH_LIGHT)
    c.poly([(82, 32), (78, 16), (94, 29)], ASH)
    c.poly([(96, 32), (102, 16), (88, 29)], ASH)
    c.poly([(100, 42), (116, 50), (100, 54), (94, 48)], BONE_DARK)
    c.rect(112, 48, 116, 51, DARK)
    c.rect(98, 53, 100, 57, BONE)
    c.rect(104, 53, 106, 56, BONE)

    c.shade()
    c.outline(thickness=1)

    c.rect(96, 39, 99, 41, FERAL_RED)
    return c


def draw_mireghoul(direction: str = "down") -> Canvas:
    if direction == "up":
        return _draw_mireghoul_up()
    if direction == "side":
        return _draw_mireghoul_side()

    c = Canvas(STANDARD_SIZE)

    # Hunched corpse-grey back and tattered grave cloth.
    c.ellipse(64, 58, 24, 28, GHOUL_DARK)
    c.poly([(44, 60), (84, 60), (79, 94), (67, 82), (60, 96), (48, 86)], (0x3D, 0x44, 0x3E))

    # Long grasping arms and claws.
    c.rect(36, 48, 46, 98, GHOUL)
    c.rect(82, 48, 92, 98, GHOUL)
    c.rect(34, 94, 44, 104, GHOUL_DARK)
    c.rect(84, 94, 94, 104, GHOUL_DARK)
    c.rect(35, 102, 37, 106, BONE_DARK)
    c.rect(40, 102, 42, 106, BONE_DARK)
    c.rect(86, 102, 88, 106, BONE_DARK)
    c.rect(91, 102, 93, 106, BONE_DARK)

    # Legs anchored at y=108.
    c.rect(52, 84, 60, 104, GHOUL_DARK)
    c.rect(68, 84, 76, 104, GHOUL_DARK)
    c.rect(48, 102, 60, 108, GHOUL)
    c.rect(68, 102, 80, 108, GHOUL)

    # Skull-like head, top reaches y=15.
    c.ellipse(64, 32, 16, 18, GHOUL)
    c.ellipse(64, 38, 10, 10, GHOUL_DARK)
    c.rect(58, 24, 70, 28, TEAL_DARK)
    c.rect(54, 15, 58, 22, BONE_DARK)
    c.rect(70, 15, 74, 22, BONE_DARK)

    # Exposed ribcage.
    for y in (50, 58, 66):
        c.rect(54, y, 74, y + 3, BONE_DARK)
        c.rect(56, y, 72, y + 1, BONE)

    c.shade()
    c.outline(thickness=1)

    c.rect(57, 31, 60, 33, TEAL_LIGHT)
    c.rect(68, 31, 71, 33, TEAL_LIGHT)
    c.rect(62, 43, 66, 45, TEAL)
    return c


def _draw_mireghoul_up() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Hunched back draped in tattered grave cloth.
    c.ellipse(64, 58, 24, 28, GHOUL_DARK)
    c.poly([(42, 60), (86, 60), (80, 94), (68, 82), (60, 96), (48, 86)], (0x3D, 0x44, 0x3E))

    # Both long arms and claws seen from behind.
    c.rect(36, 48, 46, 98, GHOUL)
    c.rect(82, 48, 92, 98, GHOUL)
    c.rect(34, 94, 46, 104, GHOUL_DARK)
    c.rect(84, 94, 96, 104, GHOUL_DARK)
    for x in (35, 40, 86, 91):
        c.rect(x, 102, x + 2, 106, BONE_DARK)

    # Legs and feet anchored at y=108.
    c.rect(52, 84, 60, 104, GHOUL_DARK)
    c.rect(68, 84, 76, 104, GHOUL_DARK)
    c.rect(48, 102, 60, 108, GHOUL)
    c.rect(68, 102, 80, 108, GHOUL)

    # Back of the skull and bony crest.
    c.ellipse(64, 32, 16, 18, GHOUL)
    c.ellipse(64, 32, 11, 13, GHOUL_DARK)
    c.rect(54, 15, 58, 22, BONE_DARK)
    c.rect(70, 15, 74, 22, BONE_DARK)
    c.line(64, 20, 64, 54, BONE_DARK, 2)
    for y in (50, 58, 66):
        c.rect(54, y, 74, y + 3, BONE_DARK)

    c.shade()
    c.outline(thickness=1)
    return c


def _draw_mireghoul_side() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Tattered shroud trailing behind the hunched profile.
    c.poly([(42, 58), (72, 54), (78, 92), (66, 84), (54, 100), (44, 88)], (0x3D, 0x44, 0x3E))
    c.ellipse(58, 58, 24, 26, GHOUL_DARK)

    # Rear arm and reaching forward arm with claws.
    c.rect(36, 54, 46, 98, GHOUL)
    c.rect(34, 96, 46, 104, GHOUL_DARK)
    c.rect(72, 52, 84, 98, GHOUL)
    c.rect(74, 96, 86, 104, GHOUL_DARK)
    c.rect(35, 102, 37, 106, BONE_DARK)
    c.rect(40, 102, 42, 106, BONE_DARK)
    c.rect(76, 102, 78, 106, BONE_DARK)
    c.rect(81, 102, 83, 106, BONE_DARK)

    # Legs anchored at y=108.
    c.rect(52, 82, 60, 104, GHOUL_DARK)
    c.rect(68, 82, 76, 104, GHOUL_DARK)
    c.rect(48, 102, 60, 108, GHOUL)
    c.rect(68, 102, 80, 108, GHOUL)

    # Exposed ribs along the profile torso.
    for y in (54, 62, 70):
        c.rect(60, y, 74, y + 3, BONE_DARK)
        c.rect(62, y, 72, y + 1, BONE)

    # Skull-like profile head facing right.
    c.ellipse(78, 34, 15, 17, GHOUL)
    c.ellipse(84, 38, 9, 10, GHOUL_DARK)
    c.poly([(86, 34), (98, 42), (84, 48)], GHOUL_DARK)
    c.rect(72, 16, 76, 24, BONE_DARK)
    c.rect(80, 16, 84, 24, BONE_DARK)

    c.shade()
    c.outline(thickness=1)

    c.rect(83, 31, 86, 33, TEAL_LIGHT)
    c.rect(88, 43, 92, 45, TEAL)
    return c


def draw_shadowstalker(direction: str = "down") -> Canvas:
    """Tattered hooded wraith: a light-dissolving shadow stalker hallucination (T7.4)."""
    if direction == "up":
        return _draw_shadowstalker_up()
    if direction == "side":
        return _draw_shadowstalker_side()

    c = Canvas(STANDARD_SIZE)

    cloak = (0x1C, 0x1F, 0x22)  # Cowl shadow
    body = (0x2B, 0x2A, 0x26)  # Stalker leg
    tatter = (0x16, 0x18, 0x1E)  # Visor slit

    # Ragged cloak silhouette; the lowest tatters reach the y=108 foot anchor.
    c.poly(
        [
            (45, 40),
            (52, 28),
            (64, 14),
            (76, 28),
            (83, 40),
            (88, 74),
            (82, 90),
            (86, 100),
            (78, 96),
            (74, 108),
            (68, 97),
            (64, 108),
            (60, 97),
            (54, 108),
            (50, 96),
            (42, 100),
            (46, 90),
            (40, 74),
        ],
        cloak,
    )

    # Inner robe and ragged hem.
    c.rect(50, 42, 78, 92, body)
    c.poly([(50, 88), (78, 88), (74, 104), (64, 98), (56, 104)], body)

    # Shoulders and long reaching arms ending in pale claws.
    c.ellipse(48, 44, 9, 7, cloak)
    c.ellipse(80, 44, 9, 7, cloak)
    c.line(46, 50, 36, 78, cloak, 5)
    c.line(82, 50, 92, 78, cloak, 5)
    c.line(36, 78, 32, 88, tatter, 2)
    c.line(92, 78, 96, 88, tatter, 2)
    c.rect(33, 86, 35, 92, TEAL)
    c.rect(93, 86, 95, 92, TEAL)

    # Hood cowl and the void where a face should be.
    c.ellipse(64, 33, 16, 17, cloak)
    c.ellipse(64, 36, 11, 13, DARK)
    c.rect(50, 40, 78, 47, cloak)
    c.rect(52, 44, 76, 47, TEAL_DARK)

    c.outline(thickness=1)

    # Teal eyes survive the outline.
    c.rect(57, 34, 60, 36, TEAL_LIGHT)
    c.rect(68, 34, 71, 36, TEAL_LIGHT)
    return c


def _draw_shadowstalker_up() -> Canvas:
    c = Canvas(STANDARD_SIZE)
    cloak = (0x1C, 0x1F, 0x22)
    body = (0x2B, 0x2A, 0x26)
    tatter = (0x16, 0x18, 0x1E)

    # Same ragged cloak outline, seen from behind.
    c.poly(
        [
            (45, 40), (52, 28), (64, 14), (76, 28), (83, 40), (88, 74),
            (82, 90), (86, 100), (78, 96), (74, 108), (68, 97), (64, 108),
            (60, 97), (54, 108), (50, 96), (42, 100), (46, 90), (40, 74),
        ],
        cloak,
    )
    c.rect(50, 42, 78, 92, body)
    c.poly([(50, 88), (78, 88), (74, 104), (64, 98), (56, 104)], body)
    c.line(64, 46, 64, 92, DARK, 1)
    c.ellipse(48, 44, 9, 7, cloak)
    c.ellipse(80, 44, 9, 7, cloak)
    c.line(46, 50, 36, 78, cloak, 5)
    c.line(82, 50, 92, 78, cloak, 5)
    c.line(36, 78, 32, 88, tatter, 2)
    c.line(92, 78, 96, 88, tatter, 2)
    c.rect(33, 86, 35, 92, TEAL)
    c.rect(93, 86, 95, 92, TEAL)

    # Solid hood back without the void or eyes.
    c.ellipse(64, 33, 16, 17, cloak)
    c.ellipse(64, 32, 11, 13, body)
    c.rect(50, 40, 78, 46, cloak)
    c.rect(52, 44, 76, 47, TEAL_DARK)

    c.outline(thickness=1)
    return c


def _draw_shadowstalker_side() -> Canvas:
    c = Canvas(STANDARD_SIZE)
    cloak = (0x1C, 0x1F, 0x22)
    body = (0x2B, 0x2A, 0x26)
    tatter = (0x16, 0x18, 0x1E)

    # Profile cloak with tattered trailing hem, top y=14 and bottom y=108.
    c.poly(
        [
            (58, 38), (64, 14), (74, 28), (80, 42), (82, 74), (78, 92),
            (82, 100), (74, 96), (70, 108), (66, 98), (60, 108), (56, 96),
            (48, 100), (52, 90), (42, 92), (44, 74), (48, 54),
        ],
        cloak,
    )
    c.rect(56, 42, 76, 90, body)
    c.poly([(56, 86), (76, 86), (72, 102), (64, 96), (58, 102)], body)
    c.ellipse(72, 44, 9, 7, cloak)
    c.line(74, 50, 94, 76, cloak, 5)
    c.line(94, 76, 98, 86, tatter, 2)
    c.rect(95, 84, 97, 90, TEAL)
    c.line(54, 50, 40, 80, cloak, 5)
    c.line(40, 80, 36, 90, tatter, 2)

    # Hooded profile with a single teal eye.
    c.ellipse(68, 32, 15, 17, cloak)
    c.ellipse(74, 35, 8, 11, DARK)
    c.rect(52, 40, 78, 47, cloak)
    c.rect(54, 44, 76, 47, TEAL_DARK)

    c.outline(thickness=1)

    c.rect(76, 33, 79, 35, TEAL_LIGHT)
    return c


def draw_cursedstag(direction: str = "down") -> Canvas:
    if direction == "up":
        return _draw_cursedstag_up()
    if direction == "side":
        return _draw_cursedstag_side()

    c = Canvas(STANDARD_SIZE)

    # Lean cursed body with hunched shoulder hump.
    c.ellipse(64, 60, 26, 24, ASH)
    c.ellipse(64, 50, 20, 18, ASH_LIGHT)
    c.ellipse(64, 66, 18, 18, ASH_DARK)

    # Twisted branching bone antlers, top reaches y=16.
    for side in (-1, 1):
        bx = 64 + (side * 18)
        c.line(bx, 36, bx + (side * 8), 23, BONE_DARK, 4)
        c.line(bx + (side * 8), 23, bx + (side * 14), 16, BONE, 3)
        c.line(bx + (side * 4), 29, bx + (side * 17), 29, BONE, 3)
        c.line(bx, 36, bx + (side * 20), 38, BONE_DARK, 3)

    # Four tapered legs with hooves on y=108.
    for x, shade in ((40, ASH), (52, ASH_LIGHT), (72, ASH_LIGHT), (84, ASH)):
        c.poly([(x, 76), (x + 10, 76), (x + 10, 104), (x - 2, 104)], shade)
        c.rect(x - 4, 102, x + 10, 108, ASH_DARK)

    # Head facing the camera with pale skull muzzle.
    c.ellipse(64, 86, 16, 14, ASH_LIGHT)
    c.ellipse(64, 98, 10, 9, BONE_DARK)
    c.rect(58, 102, 70, 108, ASH_DARK)

    c.shade()
    c.outline(thickness=1)

    c.rect(56, 83, 59, 85, FERAL_RED)
    c.rect(69, 83, 72, 85, FERAL_RED)
    return c


def _draw_cursedstag_up() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Hunched back seen from behind.
    c.ellipse(64, 60, 26, 24, ASH)
    c.ellipse(64, 50, 20, 18, ASH_LIGHT)
    c.ellipse(64, 66, 18, 18, ASH_DARK)

    # Twisted branching antlers, top reaches y=16.
    for side in (-1, 1):
        bx = 64 + (side * 18)
        c.line(bx, 36, bx + (side * 8), 23, BONE_DARK, 4)
        c.line(bx + (side * 8), 23, bx + (side * 14), 16, BONE, 3)
        c.line(bx + (side * 4), 29, bx + (side * 17), 29, BONE, 3)
        c.line(bx, 36, bx + (side * 20), 38, BONE_DARK, 3)

    # Four legs and rump tuft with hooves on y=108.
    for x, shade in ((40, ASH), (52, ASH_LIGHT), (72, ASH_LIGHT), (84, ASH)):
        c.poly([(x, 76), (x + 10, 76), (x + 10, 104), (x - 2, 104)], shade)
        c.rect(x - 4, 102, x + 10, 108, ASH_DARK)
    c.ellipse(64, 80, 9, 11, ASH_DARK)

    # Rear head and pale crest, no face.
    c.ellipse(64, 38, 16, 14, ASH_LIGHT)
    c.ellipse(64, 35, 10, 8, BONE_DARK)
    c.rect(58, 26, 70, 32, ASH_DARK)

    c.shade()
    c.outline(thickness=1)
    return c


def _draw_cursedstag_side() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Antlers sweeping up and back from the forward head, top y=16.
    c.line(86, 38, 82, 26, BONE_DARK, 4)
    c.line(82, 26, 86, 16, BONE, 3)
    c.line(84, 28, 70, 22, BONE, 3)
    c.line(88, 38, 100, 22, BONE_DARK, 4)
    c.line(100, 22, 105, 16, BONE, 3)
    c.line(94, 28, 107, 28, BONE, 3)

    # Tail tuft behind to the left.
    c.poly([(34, 54), (24, 46), (20, 58), (32, 64)], ASH_DARK)
    c.poly([(30, 56), (24, 50), (22, 58)], ASH_LIGHT)

    # Lean profile body.
    c.ellipse(58, 58, 30, 22, ASH)
    c.ellipse(56, 50, 24, 16, ASH_LIGHT)
    c.ellipse(58, 66, 22, 14, ASH_DARK)

    # Four profile legs with hooves on y=108.
    for x, shade in ((36, ASH), (48, ASH_LIGHT), (68, ASH_LIGHT), (80, ASH)):
        c.poly([(x, 72), (x + 10, 72), (x + 10, 104), (x - 2, 104)], shade)
        c.rect(x - 4, 102, x + 10, 108, ASH_DARK)

    # Forward head, pale muzzle and snout.
    c.ellipse(82, 48, 15, 14, ASH_DARK)
    c.ellipse(88, 42, 15, 13, ASH_LIGHT)
    c.poly([(98, 41), (112, 50), (98, 54), (90, 48)], BONE_DARK)
    c.rect(108, 48, 112, 51, DARK)

    c.shade()
    c.outline(thickness=1)

    c.rect(91, 39, 94, 41, FERAL_RED)
    return c


def draw_swamplurker(direction: str = "down") -> Canvas:
    if direction == "up":
        return _draw_swamplurker_up()
    if direction == "side":
        return _draw_swamplurker_side()

    c = Canvas(STANDARD_SIZE)

    # Massive hunched back draped in rotting mire cloth.
    c.ellipse(64, 60, 30, 28, GHOUL_DARK)
    c.poly([(36, 56), (92, 56), (84, 92), (72, 80), (64, 96), (54, 80), (44, 92)], (0x3D, 0x44, 0x3E))

    # Long grasping arms & claws.
    c.rect(28, 52, 38, 100, GHOUL)
    c.rect(90, 52, 100, 100, GHOUL)
    c.rect(26, 96, 38, 106, GHOUL_DARK)
    c.rect(90, 96, 102, 106, GHOUL_DARK)

    # Heavy legs anchored at y=108.
    c.rect(50, 84, 60, 104, GHOUL_DARK)
    c.rect(68, 84, 78, 104, GHOUL_DARK)
    c.rect(46, 102, 60, 108, GHOUL)
    c.rect(68, 102, 82, 108, GHOUL)

    # Low skull head with bony crest, top reaches y=16.
    c.ellipse(64, 36, 16, 18, GHOUL)
    c.ellipse(64, 42, 10, 10, GHOUL_DARK)
    c.rect(54, 18, 58, 28, BONE_DARK)
    c.rect(70, 18, 74, 28, BONE_DARK)
    c.rect(62, 16, 66, 26, BONE)
    c.rect(58, 30, 70, 32, TEAL_DARK)

    for y in (54, 62, 70):
        c.rect(52, y, 76, y + 3, BONE_DARK)

    c.shade()
    c.outline(thickness=1)

    c.rect(57, 35, 60, 37, TEAL_LIGHT)
    c.rect(68, 35, 71, 37, TEAL_LIGHT)
    c.rect(62, 47, 66, 49, TEAL)
    return c


def _draw_swamplurker_up() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Massive back draped in rotting mire cloth.
    c.ellipse(64, 60, 30, 28, GHOUL_DARK)
    c.poly([(36, 58), (92, 58), (84, 92), (72, 80), (64, 96), (54, 80), (44, 92)], (0x3D, 0x44, 0x3E))

    # Long arms and claws seen from behind.
    c.rect(28, 52, 38, 100, GHOUL)
    c.rect(90, 52, 100, 100, GHOUL)
    c.rect(26, 96, 38, 106, GHOUL_DARK)
    c.rect(90, 96, 102, 106, GHOUL_DARK)

    # Heavy legs anchored at y=108.
    c.rect(50, 84, 60, 104, GHOUL_DARK)
    c.rect(68, 84, 78, 104, GHOUL_DARK)
    c.rect(46, 102, 60, 108, GHOUL)
    c.rect(68, 102, 82, 108, GHOUL)

    # Back of the low skull with bony crest, top reaches y=16.
    c.ellipse(64, 36, 16, 18, GHOUL)
    c.ellipse(64, 36, 10, 12, GHOUL_DARK)
    c.rect(54, 18, 58, 28, BONE_DARK)
    c.rect(70, 18, 74, 28, BONE_DARK)
    c.rect(62, 16, 66, 26, BONE)
    c.line(64, 42, 64, 72, BONE_DARK, 2)

    for y in (54, 62, 70):
        c.rect(52, y, 76, y + 3, BONE_DARK)

    c.shade()
    c.outline(thickness=1)
    return c


def _draw_swamplurker_side() -> Canvas:
    c = Canvas(STANDARD_SIZE)

    # Hunched profile with mire cloth trailing left.
    c.poly([(34, 58), (68, 54), (80, 90), (66, 82), (52, 98), (40, 86)], (0x3D, 0x44, 0x3E))
    c.ellipse(56, 60, 28, 26, GHOUL_DARK)

    # Rear arm and long forward reaching arm.
    c.rect(30, 54, 40, 98, GHOUL)
    c.rect(28, 96, 40, 104, GHOUL_DARK)
    c.rect(76, 52, 88, 98, GHOUL)
    c.rect(78, 96, 90, 104, GHOUL_DARK)

    # Legs anchored at y=108.
    c.rect(50, 84, 60, 104, GHOUL_DARK)
    c.rect(68, 84, 78, 104, GHOUL_DARK)
    c.rect(46, 102, 60, 108, GHOUL)
    c.rect(68, 102, 82, 108, GHOUL)

    # Exposed ribs on the profile torso.
    for y in (56, 64, 72):
        c.rect(58, y, 76, y + 3, BONE_DARK)
        c.rect(60, y, 74, y + 1, BONE)

    # Low skull profile facing right with bony crest, top y=16.
    c.ellipse(80, 36, 15, 17, GHOUL)
    c.ellipse(86, 40, 9, 10, GHOUL_DARK)
    c.poly([(88, 36), (100, 44), (86, 50)], GHOUL_DARK)
    c.rect(80, 16, 84, 26, BONE)
    c.rect(72, 18, 76, 28, BONE_DARK)

    c.shade()
    c.outline(thickness=1)

    c.rect(85, 33, 88, 35, TEAL_LIGHT)
    c.rect(90, 45, 94, 47, TEAL)
    return c


# ---------------------------------------------------------------------------
# Boss sprite (256x256, foot anchor x=128, y=216)
# ---------------------------------------------------------------------------


def draw_boss_mire_sovereign() -> Canvas:
    c = Canvas(BOSS_SIZE)

    # Tattered mire-shroud & hulking abyssal carapace torso.
    c.poly(
        [
            (72, 84),
            (184, 84),
            (196, 164),
            (172, 200),
            (148, 178),
            (128, 206),
            (108, 178),
            (84, 200),
            (60, 164),
        ],
        MOSS_DARK,
    )
    c.ellipse(128, 114, 58, 52, GHOUL_DARK)
    c.ellipse(128, 98, 48, 34, STONE_DARK)

    # Armored abyssal shoulder carapace pauldrons.
    c.ellipse(76, 94, 24, 18, STONE)
    c.ellipse(180, 94, 24, 18, STONE)
    c.ellipse(76, 90, 16, 11, STONE_LIGHT)
    c.ellipse(180, 90, 16, 11, STONE_LIGHT)

    # Massive grasping arms and bone claws.
    c.rect(46, 96, 68, 188, GHOUL)
    c.rect(188, 96, 210, 188, GHOUL)
    c.rect(42, 182, 68, 204, GHOUL_DARK)
    c.rect(188, 182, 214, 204, GHOUL_DARK)
    for cx in (46, 56, 66, 190, 200, 210):
        c.poly([(cx - 3, 202), (cx, 214), (cx + 3, 202)], BONE)

    # Heavy pillar legs anchored at y=216.
    c.rect(96, 164, 118, 208, GHOUL_DARK)
    c.rect(138, 164, 160, 208, GHOUL_DARK)
    c.rect(90, 204, 120, 216, STONE_DARK)
    c.rect(136, 204, 166, 216, STONE_DARK)

    # Horned skull crown, top reaches y=34 (height = 216 - 34 + 1 = 183 px).
    c.ellipse(128, 66, 26, 28, GHOUL)
    c.ellipse(128, 76, 16, 14, GHOUL_DARK)
    for side in (-1, 1):
        hx = 128 + (side * 22)
        c.line(hx, 60, hx + (side * 22), 42, BONE_DARK, 7)
        c.line(hx + (side * 22), 42, hx + (side * 34), 34, BONE, 5)
        c.line(hx + (side * 12), 50, hx + (side * 28), 54, BONE_DARK, 4)

    # Exposed ribcage framing the glowing weak-point cavity.
    for y in (104, 118, 132, 146):
        c.rect(96, y, 160, y + 6, BONE_DARK)
        c.rect(100, y, 156, y + 3, BONE)

    # Recessed teal weak-point core in chest.
    c.ellipse(128, 124, 18, 22, TEAL_DARK)

    c.shade()
    c.outline(thickness=2)

    # Glowing eyes & necrotic weak-point core survive the outline.
    c.rect(114, 62, 121, 66, TEAL_LIGHT)
    c.rect(135, 62, 142, 66, TEAL_LIGHT)
    c.ellipse(128, 124, 12, 15, TEAL)
    c.ellipse(128, 124, 6, 8, TEAL_LIGHT)
    return c


def draw_boss_ashen_inquisitor() -> Canvas:
    """Ashen Inquisitor mini-boss (T19.1): charred abbot plate, tall ember-ember crown, branding iron."""
    c = Canvas(BOSS_SIZE)

    # Tattered burnt abbey cloak behind the charred plate torso.
    c.poly(
        [
            (78, 82),
            (178, 82),
            (196, 154),
            (184, 204),
            (160, 178),
            (142, 208),
            (124, 178),
            (106, 206),
            (86, 176),
            (64, 204),
            (52, 152),
        ],
        CRIMSON_DARK,
    )
    c.ellipse(128, 112, 56, 54, ASH_DARK)
    c.ellipse(128, 96, 46, 32, STEEL_DARK)

    # Scorched pauldrons with rust trim.
    c.ellipse(74, 94, 25, 18, RUST_DARK)
    c.ellipse(182, 94, 25, 18, RUST_DARK)
    c.ellipse(74, 90, 16, 10, RUST)
    c.ellipse(182, 90, 16, 10, RUST)

    # Gaunt arms and ash-stained gauntlets.
    c.rect(44, 96, 66, 186, ASH_DARK)
    c.rect(190, 96, 212, 186, ASH_DARK)
    c.rect(40, 180, 68, 204, STEEL_DARK)
    c.rect(188, 180, 216, 204, STEEL_DARK)
    for cx in (44, 54, 64, 192, 202, 212):
        c.poly([(cx - 3, 202), (cx, 214), (cx + 3, 202)], BONE_DARK)

    # Legs grounded at the foot anchor y=216.
    c.rect(96, 162, 118, 206, STEEL_DARK)
    c.rect(138, 162, 160, 206, STEEL_DARK)
    c.rect(92, 204, 120, 216, ASH_DARK)
    c.rect(136, 204, 164, 216, ASH_DARK)

    # Branding iron held upright in the right hand.
    c.line(212, 186, 212, 70, WOOD_DARK, 8)
    c.line(214, 184, 214, 74, WOOD, 2)
    c.poly([(196, 42), (228, 42), (224, 78), (200, 78)], STEEL_DARK)
    c.poly([(201, 47), (223, 47), (220, 73), (204, 73)], CRIMSON_DARK)

    # Ember crown and ashen hood beneath a tall inquisitor mitre.
    c.ellipse(128, 66, 27, 29, ASH_DARK)
    c.ellipse(128, 72, 20, 22, BONE_DARK)
    c.ellipse(128, 80, 13, 13, GHOUL)
    c.poly([(104, 44), (128, 12), (152, 44)], STEEL_DARK)
    c.poly([(112, 42), (128, 22), (144, 42)], CRIMSON_DARK)
    c.rect(104, 42, 152, 50, STEEL_DARK)
    c.rect(108, 44, 148, 47, RUST)
    c.line(128, 20, 128, 42, AMBER, 3)

    # Rib plates framing the burning brand sigil on the chest.
    for y in (104, 118, 132, 146):
        c.rect(96, y, 160, y + 6, BONE_DARK)
        c.rect(100, y, 156, y + 3, BONE)
    c.ellipse(128, 124, 18, 22, ASH_DARK)

    c.shade()
    c.outline(thickness=2)

    # Ember eyes and chest sigil survive the outline.
    c.rect(117, 66, 124, 71, AMBER_LIGHT)
    c.rect(132, 66, 139, 71, AMBER_LIGHT)
    c.ellipse(128, 124, 12, 15, RUST_DARK)
    c.ellipse(128, 124, 8, 10, AMBER)
    c.ellipse(128, 124, 3, 5, EMBER_CORE)
    c.rect(128, 42, 130, 50, AMBER_LIGHT)
    return c


def draw_boss_void_shepherd() -> Canvas:
    """The Void Shepherd final boss (T19.2): ash-black robes, antlered skull, hollow amber-sparked core."""
    c = Canvas(BOSS_SIZE)

    # Tattered ash-black robes trailing behind the hollow torso.
    c.poly(
        [
            (74, 80),
            (182, 80),
            (202, 158),
            (190, 210),
            (164, 182),
            (146, 212),
            (128, 184),
            (110, 212),
            (92, 182),
            (66, 210),
            (54, 158),
        ],
        ASH_DARK,
    )
    c.ellipse(128, 112, 56, 54, STONE_DARK)

    # Void pauldrons in slate and cold iron.
    c.ellipse(72, 94, 25, 18, STEEL_DARK)
    c.ellipse(184, 94, 25, 18, STEEL_DARK)
    c.ellipse(72, 90, 16, 10, SLATE)
    c.ellipse(184, 90, 16, 10, SLATE)

    # Long draped arms and clawed gauntlets grounded at the foot anchor y=216.
    c.rect(42, 98, 66, 188, ASH_DARK)
    c.rect(190, 98, 214, 188, ASH_DARK)
    c.rect(38, 182, 68, 210, STONE_DARK)
    c.rect(188, 182, 218, 210, STONE_DARK)
    for cx in (44, 54, 64, 192, 202, 212):
        c.poly([(cx - 3, 208), (cx, 216), (cx + 3, 208)], BONE_DARK)

    # Robe legs.
    c.rect(100, 166, 120, 212, STONE_DARK)
    c.rect(136, 166, 156, 212, STONE_DARK)
    c.rect(94, 206, 122, 216, ASH_DARK)
    c.rect(134, 206, 162, 216, ASH_DARK)

    # Antlered skull visage beneath the void cowl.
    c.ellipse(128, 66, 26, 28, ASH_DARK)
    c.ellipse(128, 72, 19, 20, BONE_DARK)
    c.ellipse(128, 78, 13, 12, BONE)
    for side in (-1, 1):
        hx = 128 + (side * 20)
        c.line(hx, 52, hx + (side * 20), 36, BONE_DARK, 7)
        c.line(hx + (side * 20), 36, hx + (side * 32), 24, BONE, 5)
        c.line(hx + (side * 10), 44, hx + (side * 26), 46, BONE_DARK, 4)
        c.line(hx + (side * 24), 32, hx + (side * 18), 18, BONE, 4)

    # Ribcage framing the hollow dark chest cavity.
    for y in (104, 118, 132, 146):
        c.rect(94, y, 162, y + 6, BONE_DARK)
        c.rect(98, y, 158, y + 3, BONE)
    c.ellipse(128, 124, 20, 24, DARK)

    # Void crook held upright in the right hand.
    c.line(212, 190, 212, 64, WOOD_DARK, 8)
    c.line(214, 188, 214, 68, WOOD, 2)
    c.ellipse(212, 52, 12, 14, STEEL_DARK)

    c.shade()
    c.outline(thickness=2)

    # Hollow eye sockets and the faint amber core spark survive the outline.
    c.ellipse(119, 68, 6, 7, DARK)
    c.ellipse(137, 68, 6, 7, DARK)
    c.ellipse(128, 124, 8, 10, STONE_DARK)
    c.ellipse(128, 124, 4, 6, AMBER_LIGHT)
    return c


def draw_boss_crypt_warden() -> Canvas:
    """Crypt Warden mini-boss (T18.3): hooded ossuary plate, ember brazier core, wick blade."""
    c = Canvas(BOSS_SIZE)

    # Tattered grave-shroud and broad crypt-plate torso.
    c.poly(
        [
            (70, 86),
            (186, 86),
            (198, 162),
            (172, 200),
            (146, 176),
            (128, 204),
            (110, 176),
            (84, 200),
            (58, 162),
        ],
        ASH_DARK,
    )
    c.ellipse(128, 114, 58, 54, SLATE)
    c.ellipse(128, 98, 48, 34, STONE_DARK)

    # Heavy stone pauldrons with bone rivets.
    c.ellipse(74, 94, 25, 19, STONE)
    c.ellipse(182, 94, 25, 19, STONE)
    c.ellipse(74, 90, 16, 11, STONE_LIGHT)
    c.ellipse(182, 90, 16, 11, STONE_LIGHT)

    # Chained arms ending in gauntlets.
    c.rect(44, 96, 68, 188, SLATE)
    c.rect(188, 96, 212, 188, SLATE)
    c.rect(40, 182, 68, 206, STEEL_DARK)
    c.rect(188, 182, 216, 206, STEEL_DARK)
    for cx in (44, 54, 64, 192, 202, 212):
        c.poly([(cx - 3, 204), (cx, 216), (cx + 3, 204)], BONE)

    # Pillar legs grounded at the foot anchor y=216.
    c.rect(96, 164, 118, 208, STEEL_DARK)
    c.rect(138, 164, 160, 208, STEEL_DARK)
    c.rect(90, 204, 120, 216, STONE_DARK)
    c.rect(136, 204, 166, 216, STONE_DARK)

    # Hooded skull face beneath a broken crypt helm.
    c.ellipse(128, 66, 28, 30, ASH_DARK)
    c.ellipse(128, 72, 22, 24, BONE_DARK)
    c.ellipse(128, 80, 14, 14, BONE)
    c.rect(120, 66, 126, 71, EMBER_CORE)
    c.rect(130, 66, 136, 71, EMBER_CORE)
    c.line(128, 42, 128, 54, BONE, 6)
    c.line(108, 48, 118, 40, BONE_DARK, 5)
    c.line(148, 48, 138, 40, BONE_DARK, 5)

    # Ribcage plates around a burning brazier core in the chest.
    for y in (104, 118, 132, 146):
        c.rect(96, y, 160, y + 6, BONE_DARK)
        c.rect(100, y, 156, y + 3, BONE)
    c.ellipse(128, 124, 18, 22, ASH_DARK)

    c.shade()
    c.outline(thickness=2)

    # Ember eyes and brazier core survive the outline.
    c.rect(118, 66, 124, 71, AMBER_LIGHT)
    c.rect(132, 66, 138, 71, AMBER_LIGHT)
    c.ellipse(128, 124, 12, 15, CRIMSON)
    c.ellipse(128, 124, 7, 9, AMBER)
    c.ellipse(128, 124, 3, 5, EMBER_CORE)
    return c


# ---------------------------------------------------------------------------
# Detached weapon & shield overlays (64x64, grip pivot centered at 32, 32)
# ---------------------------------------------------------------------------


def draw_wpn_sword() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Pommel & grip centered around (32, 32), blade upright pointing up.
    c.ellipse(32, 54, 4, 3, STEEL_LIGHT)
    c.rect(30, 32, 34, 52, LEATHER)
    c.rect(22, 29, 42, 33, WOOD_DARK)
    c.rect(24, 30, 40, 32, STEEL_LIGHT)
    c.poly([(29, 29), (35, 29), (34, 10), (32, 4), (30, 10)], STEEL_LIGHT)
    c.line(32, 9, 32, 27, STEEL_DARK, 1)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_dagger() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 45, 3, 2, STEEL_DARK)
    c.rect(30, 32, 34, 43, LEATHER)
    c.rect(25, 30, 39, 33, STEEL_DARK)
    c.poly([(30, 30), (34, 30), (34, 16), (32, 10), (30, 16)], STEEL_LIGHT)
    c.line(32, 15, 32, 28, STEEL, 1)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_halberd() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Long shaft passing through grip pivot (32, 32).
    c.rect(30, 12, 34, 58, WOOD)
    c.rect(31, 14, 32, 57, WOOD_LIGHT)
    # Spear tip at top.
    c.poly([(29, 14), (35, 14), (32, 3)], STEEL_LIGHT)
    # Crescent axe head.
    c.poly([(34, 14), (47, 10), (49, 24), (34, 24)], STEEL)
    c.poly([(44, 11), (47, 10), (49, 24), (45, 23)], STEEL_LIGHT)
    c.rect(28, 16, 36, 22, STEEL_DARK)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_bow() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Curved upright longbow with grip at (32, 32).
    for offset, dx in (
        (-22, -6), (-18, -4), (-14, -2), (-9, -1), (-4, 0),
        (0, 0), (4, 0), (9, -1), (14, -2), (18, -4), (22, -6),
    ):
        c.rect(31 + dx, 32 + offset, 34 + dx, 33 + offset, WOOD_LIGHT if abs(offset) > 5 else LEATHER)
    c.line(26, 10, 26, 54, BONE_DARK, 1)
    # Nocked upright arrow.
    c.line(32, 14, 32, 48, WOOD, 1)
    c.poly([(29, 16), (35, 16), (32, 8)], STEEL_LIGHT)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_crossbow() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Stock upright through (32, 32).
    c.rect(30, 16, 34, 50, WOOD)
    c.rect(31, 28, 33, 48, LEATHER_LIGHT)
    # Prod arms.
    c.line(14, 22, 50, 22, STEEL_DARK, 3)
    c.line(14, 22, 32, 30, BONE_DARK, 1)
    c.line(50, 22, 32, 30, BONE_DARK, 1)
    # Loaded bolt.
    c.line(32, 10, 32, 29, STEEL_LIGHT, 2)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_staff() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(30, 18, 34, 58, WOOD)
    c.rect(31, 20, 32, 57, WOOD_LIGHT)
    c.ellipse(32, 13, 7, 7, TEAL_DARK)
    c.ellipse(32, 13, 5, 5, TEAL)
    c.shade()
    c.outline(thickness=1)
    c.ellipse(32, 13, 3, 3, TEAL_LIGHT)
    return c


def draw_shd_iron() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.poly([(14, 14), (50, 14), (48, 38), (32, 52), (16, 38)], STEEL_DARK)
    c.poly([(18, 18), (46, 18), (44, 36), (32, 47), (20, 36)], STEEL)
    c.rect(30, 18, 34, 46, STEEL_LIGHT)
    c.rect(18, 30, 46, 34, STEEL_LIGHT)
    c.ellipse(32, 32, 5, 5, AMBER)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_lantern() -> Canvas:
    """Iron-framed hand lantern with a warm amber core, centered on grip pivot (32, 32) (T10.5)."""
    c = Canvas(WEAPON_SIZE)
    # Handle hoop.
    c.rect(30, 8, 34, 20, STEEL_DARK)
    c.rect(24, 12, 40, 16, STEEL_DARK)
    # Top cap.
    c.poly([(22, 20), (42, 20), (38, 26), (26, 26)], STEEL)
    c.rect(24, 21, 40, 24, STEEL_LIGHT)
    # Iron frame box and glass.
    c.rect(20, 24, 44, 52, STEEL_DARK)
    c.rect(22, 26, 42, 50, STEEL)
    c.rect(25, 29, 39, 47, AMBER)
    c.rect(27, 31, 37, 45, AMBER_LIGHT)
    c.ellipse(32, 38, 5, 6, EMBER_CORE)
    # Frame bars.
    c.rect(31, 26, 33, 50, STEEL_DARK)
    c.rect(24, 37, 40, 39, STEEL_DARK)
    # Base.
    c.rect(20, 52, 44, 58, STEEL_DARK)
    c.rect(24, 54, 40, 56, STEEL)
    c.shade()
    c.outline(thickness=1)
    # Warm core survives the outline.
    c.ellipse(32, 38, 4, 5, AMBER_LIGHT)
    c.ellipse(32, 38, 2, 3, EMBER_CORE)
    return c


def draw_wpn_cinder_censer() -> Canvas:
    """Iron thurible swinging from a chain, amber coals glowing through the vents (T17.3)."""
    c = Canvas(WEAPON_SIZE)
    # Chain and suspension ring, crossing the grip pivot at (32, 32).
    c.ellipse(32, 6, 4, 3, STEEL_DARK)
    c.rect(31, 6, 33, 20, STEEL_DARK)
    for y in (9, 13, 17):
        c.rect(30, y, 34, y + 1, STEEL)
    # Lid and riveted collar.
    c.poly([(22, 22), (42, 22), (38, 28), (26, 28)], STEEL_DARK)
    c.rect(24, 23, 40, 26, STEEL)
    # Tapered bowl.
    c.poly([(20, 28), (44, 28), (40, 50), (24, 50)], STEEL_DARK)
    c.poly([(23, 30), (41, 30), (38, 47), (26, 47)], STEEL)
    # Vent slots let the ember light out.
    for x in (26, 30, 34):
        c.rect(x, 34, x + 2, 38, AMBER)
    # Foot of the censer.
    c.rect(27, 50, 37, 54, STEEL_DARK)
    c.rect(25, 54, 39, 56, STEEL)
    c.shade()
    c.outline(thickness=1)
    # Embers survive the outline so the catalyst reads in darkness.
    c.rect(28, 40, 36, 45, AMBER)
    c.ellipse(32, 42, 3, 3, AMBER_LIGHT)
    c.rect(31, 41, 33, 44, EMBER_CORE)
    return c


def draw_wpn_void_idol() -> Canvas:
    """Hooded stone idol with a hollow face and twin teal eyes (T17.3)."""
    c = Canvas(WEAPON_SIZE)
    # Stepped plinth.
    c.rect(22, 54, 42, 60, STONE_DARK)
    c.rect(25, 50, 39, 56, STONE)
    # Draped robe body crossing the grip pivot.
    c.poly([(26, 50), (38, 50), (41, 30), (32, 12), (24, 30)], STONE_DARK)
    c.poly([(29, 47), (35, 47), (37, 31), (32, 17), (27, 31)], STONE)
    c.line(32, 20, 32, 46, STONE_DARK, 1)
    c.line(26, 34, 38, 34, STONE_DARK, 1)
    # Hood and hollow face.
    c.poly([(23, 21), (41, 21), (37, 11), (27, 11)], STONE_DARK)
    c.ellipse(32, 22, 8, 8, ASH_DARK)
    c.ellipse(32, 23, 6, 6, DARK)
    # Curled horns.
    c.poly([(24, 15), (16, 8), (22, 20)], BONE_DARK)
    c.poly([(40, 15), (48, 8), (42, 20)], BONE_DARK)
    c.shade()
    c.outline(thickness=1)
    # Emissive teal gaze survives the outline.
    c.rect(28, 21, 30, 24, TEAL_LIGHT)
    c.rect(34, 21, 36, 24, TEAL_LIGHT)
    c.rect(31, 37, 33, 40, TEAL)
    return c


def draw_wpn_blood_chalice() -> Canvas:
    """Iron chalice brimming with crimson blood and a bone spine finial (T17.3)."""
    c = Canvas(WEAPON_SIZE)
    # Base and stem through the grip pivot.
    c.ellipse(32, 56, 12, 4, STEEL_DARK)
    c.ellipse(32, 55, 9, 3, STEEL)
    c.rect(30, 30, 34, 54, STEEL_DARK)
    c.rect(31, 31, 33, 53, STEEL_LIGHT)
    # Knop.
    c.ellipse(32, 42, 4, 3, STEEL)
    # Cup.
    c.poly([(20, 14), (44, 14), (40, 34), (24, 34)], STEEL_DARK)
    c.poly([(23, 16), (41, 16), (38, 31), (26, 31)], STEEL)
    c.rect(18, 12, 46, 16, STEEL_DARK)
    c.rect(20, 13, 44, 15, STEEL_LIGHT)
    # Blood filling the bowl, overflowing the rim.
    c.poly([(25, 20), (39, 20), (36, 31), (28, 31)], CRIMSON_DARK)
    c.rect(24, 18, 40, 21, CRIMSON)
    c.rect(23, 20, 27, 24, CRIMSON_DARK)
    # Bone spine rising from the blood.
    c.rect(31, 4, 33, 14, BONE_DARK)
    c.poly([(29, 10), (35, 10), (34, 4), (30, 4)], BONE)
    c.shade()
    c.outline(thickness=1)
    # Bright blood and bone tip survive the outline.
    c.rect(25, 18, 39, 20, CRIMSON)
    c.rect(31, 5, 33, 12, BONE)
    c.ellipse(32, 19, 3, 2, FERAL_RED)
    return c


def draw_wpn_vanguard_sword() -> Canvas:
    """Broad Vanguard issue blade with a crimson-wrapped crossguard (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 56, 4, 3, AMBER)
    c.rect(30, 34, 34, 54, CRIMSON_DARK)
    c.rect(20, 30, 44, 35, STEEL_DARK)
    c.rect(22, 32, 42, 33, CRIMSON)
    c.poly([(27, 30), (37, 30), (36, 9), (32, 3), (28, 9)], STEEL_LIGHT)
    c.poly([(32, 29), (35, 29), (34, 11), (32, 7)], STEEL)
    c.line(32, 10, 32, 27, STEEL_DARK, 1)
    c.rect(28, 24, 36, 26, AMBER)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_wpn_shadowfang_kris() -> Canvas:
    """Serpentine Stalker kris with a dull green-black blade and fang pommel (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.rect(30, 32, 34, 48, LEATHER)
    c.ellipse(29, 51, 3, 3, BONE_DARK)
    c.ellipse(35, 53, 3, 3, BONE_DARK)
    c.rect(25, 30, 39, 33, MOSS_DARK)
    # Wavy kris blade.
    c.poly([(31, 30), (35, 30), (38, 24), (34, 20), (38, 14), (33, 8), (29, 14), (32, 20), (28, 24), (31, 24)], GHOUL_DARK)
    c.line(32, 28, 34, 10, TEAL_DARK, 1)
    c.rect(30, 18, 33, 21, TEAL)
    c.shade()
    c.outline(thickness=1)
    c.ellipse(32, 20, 2, 2, TEAL_LIGHT)
    return c


def draw_wpn_blessed_repeater() -> Canvas:
    """Ornate repeating crossbow with bone inlays and twin amber-loaded rails (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.rect(29, 12, 35, 54, WOOD_DARK)
    c.rect(31, 20, 33, 50, WOOD_LIGHT)
    c.rect(25, 24, 39, 30, BONE_DARK)
    c.rect(27, 25, 37, 27, AMBER)
    # Heavy twin prod with curled tips.
    c.line(12, 18, 52, 18, STEEL_DARK, 3)
    c.line(12, 18, 20, 27, STEEL, 2)
    c.line(52, 18, 44, 27, STEEL, 2)
    c.rect(10, 15, 15, 21, STEEL_LIGHT)
    c.rect(49, 15, 54, 21, STEEL_LIGHT)
    c.line(32, 8, 32, 24, BONE, 2)
    c.poly([(28, 9), (36, 9), (32, 3)], STEEL_LIGHT)
    c.rect(29, 38, 35, 43, CRIMSON)
    c.ellipse(32, 42, 3, 3, AMBER_LIGHT)
    c.shade()
    c.outline(thickness=1)
    return c


# ---------------------------------------------------------------------------
# Unique 64x64 item, relic and armor sprites (T15.1)
# ---------------------------------------------------------------------------


def _clean_icon(c: Canvas) -> Canvas:
    c.shade()
    c.outline(thickness=1)
    return c


def draw_icon_lantern_oil() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Squat oil can with a top handle and amber gauge.
    c.rect(18, 26, 46, 50, LEATHER)
    c.rect(21, 28, 43, 47, LEATHER_LIGHT)
    c.rect(24, 18, 32, 26, STEEL_DARK)
    c.rect(38, 16, 48, 22, STEEL)
    c.rect(22, 14, 34, 18, STEEL_DARK)
    c.rect(24, 16, 30, 17, AMBER)
    c.rect(25, 32, 39, 43, AMBER)
    c.rect(27, 34, 33, 41, AMBER_LIGHT)
    c.rect(35, 34, 37, 41, EMBER_CORE)
    c.rect(18, 46, 46, 49, STEEL_DARK)
    return _clean_icon(c)


def draw_icon_sedative_tincture() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(29, 10, 35, 15, BONE_DARK)
    c.rect(26, 15, 38, 21, STEEL_LIGHT)
    c.ellipse(32, 38, 15, 18, GHOUL_DARK)
    c.ellipse(32, 38, 11, 14, GHOUL)
    c.ellipse(32, 41, 8, 9, TEAL)
    c.rect(28, 30, 31, 45, TEAL_LIGHT)
    c.rect(21, 34, 43, 38, BONE_DARK)
    c.ellipse(32, 44, 3, 3, TEAL_LIGHT)
    return _clean_icon(c)


def draw_icon_whetstone() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.poly([(10, 40), (40, 14), (54, 22), (24, 50)], STONE)
    c.poly([(14, 39), (40, 18), (50, 22), (24, 45)], STONE_LIGHT)
    c.line(20, 42, 46, 20, ASH_DARK, 2)
    c.line(26, 47, 50, 25, STONE_DARK, 1)
    c.rect(36, 30, 43, 33, BONE_DARK)
    c.rect(40, 26, 44, 31, LEATHER_LIGHT)
    return _clean_icon(c)


def draw_icon_silver_bolt() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    for offset in (0, 8, 16):
        c.line(14 + offset, 48, 30 + offset, 18, WOOD_LIGHT, 2)
        c.poly([(28 + offset, 20), (34 + offset, 17), (32 + offset, 10)], STEEL_LIGHT)
        c.rect(11 + offset, 47, 17 + offset, 51, BONE_DARK)
        c.line(12 + offset, 50, 17 + offset, 45, BONE, 1)
    c.rect(18, 36, 46, 40, STEEL)
    c.rect(20, 37, 44, 38, STEEL_LIGHT)
    return _clean_icon(c)


def draw_icon_fire_oil_flask() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(29, 9, 35, 14, WOOD_DARK)
    c.rect(25, 14, 39, 20, STEEL_DARK)
    c.ellipse(32, 38, 16, 18, STEEL_DARK)
    c.ellipse(32, 38, 12, 14, CRIMSON_DARK)
    c.ellipse(32, 40, 9, 11, FLAME_ORANGE)
    c.poly([(32, 28), (38, 40), (35, 48), (29, 48), (26, 40)], AMBER)
    c.ellipse(32, 42, 4, 5, AMBER_LIGHT)
    c.ellipse(32, 43, 2, 3, EMBER_CORE)
    return _clean_icon(c)


def draw_icon_healing_draught() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(28, 8, 36, 14, WOOD_DARK)
    c.rect(29, 14, 35, 22, BONE)
    c.rect(25, 20, 39, 26, STEEL_DARK)
    c.rect(24, 26, 40, 52, BONE_DARK)
    c.rect(27, 28, 37, 50, CRIMSON)
    c.rect(29, 30, 32, 46, CRIMSON_DARK)
    c.rect(24, 36, 40, 40, BONE)
    c.rect(30, 30, 34, 46, BONE)
    c.ellipse(32, 30, 2, 2, AMBER_LIGHT)
    return _clean_icon(c)


def draw_icon_stamina_tonic() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(29, 7, 35, 12, BONE_DARK)
    c.rect(30, 12, 34, 26, STEEL_LIGHT)
    c.poly([(24, 28), (40, 28), (42, 54), (22, 54)], MOSS_DARK)
    c.poly([(27, 31), (37, 31), (39, 51), (25, 51)], MOSS_LIGHT)
    c.rect(29, 34, 33, 48, TEAL_LIGHT)
    c.rect(31, 36, 32, 46, EMBER_CORE)
    c.rect(22, 44, 42, 47, MOSS)
    c.rect(32, 12, 34, 26, TEAL_LIGHT)
    return _clean_icon(c)


def draw_icon_grave_moss() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 42, 20, 12, MOSS_DARK)
    for cx, cy, rx, ry, col in (
        (20, 38, 9, 8, MOSS_DARK), (32, 34, 11, 10, MOSS),
        (44, 39, 9, 8, MOSS_DARK), (26, 43, 9, 8, MOSS_LIGHT),
        (39, 44, 8, 7, MOSS), (32, 47, 10, 6, MOSS_LIGHT),
    ):
        c.ellipse(cx, cy, rx, ry, col)
    c.rect(20, 26, 23, 35, BONE_DARK)
    c.rect(43, 28, 46, 36, BONE)
    c.ellipse(32, 22, 4, 5, TEAL_DARK)
    c.ellipse(32, 21, 2, 2, TEAL)
    return _clean_icon(c)


def draw_icon_wolf_pelt() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 34, 16, 20, ASH_DARK)
    c.ellipse(32, 35, 12, 16, ASH)
    c.poly([(18, 22), (12, 12), (24, 18)], ASH_DARK)
    c.poly([(46, 22), (52, 12), (40, 18)], ASH_DARK)
    c.poly([(20, 48), (12, 56), (27, 53)], ASH_DARK)
    c.poly([(44, 48), (52, 56), (37, 53)], ASH_DARK)
    c.ellipse(32, 26, 8, 7, ASH_LIGHT)
    c.rect(26, 30, 38, 34, STEEL_DARK)
    c.rect(24, 36, 40, 40, ASH_LIGHT)
    c.ellipse(32, 45, 5, 5, BONE_DARK)
    return _clean_icon(c)


def draw_icon_corrupted_iron() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.poly([(10, 40), (18, 22), (46, 16), (54, 32), (44, 50), (16, 52)], STEEL_DARK)
    c.poly([(15, 39), (21, 25), (44, 21), (49, 33), (41, 46), (19, 47)], STEEL)
    c.rect(21, 27, 43, 31, STEEL_LIGHT)
    c.line(24, 44, 34, 30, CRIMSON, 2)
    c.line(34, 30, 42, 24, FERAL_RED, 1)
    c.line(28, 24, 36, 40, RUST_DARK, 1)
    c.ellipse(37, 35, 3, 3, CRIMSON)
    c.ellipse(37, 35, 1, 1, FERAL_RED)
    c.rect(12, 44, 18, 48, RUST)
    return _clean_icon(c)


def draw_icon_beast_hide() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.poly([(16, 10), (48, 12), (54, 28), (48, 50), (34, 56), (16, 52), (10, 32)], LEATHER)
    c.poly([(20, 15), (44, 17), (48, 29), (44, 45), (33, 51), (20, 47), (15, 32)], LEATHER_LIGHT)
    c.ellipse(32, 32, 13, 12, ASH)
    c.rect(20, 11, 24, 16, WOOD_DARK)
    c.rect(42, 12, 46, 17, WOOD_DARK)
    c.rect(12, 30, 17, 34, WOOD_DARK)
    c.rect(47, 30, 52, 34, WOOD_DARK)
    c.rect(31, 51, 35, 56, WOOD_DARK)
    c.rect(26, 28, 38, 32, BONE_DARK)
    return _clean_icon(c)


def draw_icon_wolf_fang() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.poly([(22, 12), (42, 14), (44, 30), (36, 48), (32, 57), (26, 46), (20, 30)], BONE)
    c.poly([(26, 17), (37, 18), (38, 30), (32, 47), (28, 32)], BONE_DARK)
    c.poly([(28, 16), (35, 17), (34, 30), (32, 39), (30, 30)], WITCH_PALE)
    c.rect(20, 11, 44, 16, ASH_DARK)
    c.line(23, 14, 41, 14, LEATHER_LIGHT, 1)
    c.ellipse(32, 54, 2, 3, BONE_DARK)
    return _clean_icon(c)


def draw_icon_bandit_coin() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 33, 19, 19, STONE_DARK)
    c.ellipse(32, 32, 16, 16, BONE_DARK)
    c.ellipse(32, 32, 13, 13, ASH)
    c.ellipse(32, 32, 9, 9, ASH_DARK)
    c.poly([(32, 22), (38, 32), (32, 42), (26, 32)], BONE_DARK)
    c.rect(30, 27, 34, 37, CRIMSON_DARK)
    c.line(18, 38, 22, 44, RUST_DARK, 2)
    c.rect(14, 18, 18, 22, RUST)
    return _clean_icon(c)


def draw_icon_archer_arrow() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.line(14, 50, 44, 16, WOOD_LIGHT, 3)
    c.poly([(40, 17), (52, 8), (46, 22)], STEEL_LIGHT)
    c.poly([(43, 15), (52, 8), (48, 19)], STEEL)
    c.line(12, 44, 20, 52, BONE, 2)
    c.poly([(10, 48), (20, 40), (22, 46), (16, 54)], CRIMSON)
    c.poly([(16, 42), (24, 36), (26, 42), (20, 48)], CRIMSON_DARK)
    c.rect(26, 36, 30, 40, BONE_DARK)
    return _clean_icon(c)


def draw_icon_ghoul_essence() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(29, 8, 35, 14, BONE_DARK)
    c.rect(25, 14, 39, 22, STEEL_DARK)
    c.ellipse(32, 38, 15, 16, GHOUL_DARK)
    c.ellipse(32, 39, 11, 12, GHOUL)
    c.ellipse(32, 41, 8, 9, MOSS_LIGHT)
    c.ellipse(32, 42, 5, 6, TEAL_LIGHT)
    c.ellipse(31, 41, 2, 2, EMBER_CORE)
    c.line(18, 34, 24, 42, BONE_DARK, 1)
    c.line(46, 34, 40, 42, BONE_DARK, 1)
    c.rect(22, 28, 42, 31, STEEL_DARK)
    c.rect(22, 47, 42, 50, STEEL_DARK)
    return _clean_icon(c)


def draw_icon_swamp_heart() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(25, 26, 10, 11, CRIMSON_DARK)
    c.ellipse(39, 26, 10, 11, CRIMSON_DARK)
    c.poly([(15, 30), (32, 54), (49, 30), (44, 42), (32, 55), (20, 42)], CRIMSON_DARK)
    c.ellipse(25, 27, 7, 8, RUST)
    c.ellipse(39, 27, 7, 8, RUST)
    c.poly([(21, 30), (32, 46), (43, 30), (36, 38), (32, 42), (28, 38)], MOSS_DARK)
    c.line(24, 24, 33, 35, TEAL_DARK, 2)
    c.line(40, 24, 35, 32, TEAL_DARK, 2)
    c.ellipse(32, 34, 4, 5, CRIMSON)
    c.ellipse(31, 33, 2, 2, FERAL_RED)
    return _clean_icon(c)


def draw_icon_mireheart_relic() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(24, 25, 11, 11, BONE_DARK)
    c.ellipse(40, 25, 11, 11, BONE_DARK)
    c.poly([(13, 28), (32, 56), (51, 28), (44, 42), (32, 56), (20, 42)], BONE_DARK)
    c.ellipse(24, 25, 7, 7, BONE)
    c.ellipse(40, 25, 7, 7, BONE)
    c.poly([(20, 29), (32, 47), (44, 29), (36, 40), (32, 44), (28, 40)], CRIMSON_DARK)
    c.ellipse(32, 34, 5, 6, CRIMSON)
    c.ellipse(31, 33, 2, 2, AMBER_LIGHT)
    c.rect(31, 10, 33, 20, BONE)
    c.ellipse(32, 9, 4, 4, TEAL_DARK)
    c.ellipse(32, 9, 2, 2, TEAL_LIGHT)
    return _clean_icon(c)


def draw_icon_bandit_ledger() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(14, 10, 46, 54, LEATHER)
    c.rect(17, 12, 43, 52, WOOD_DARK)
    c.rect(20, 15, 40, 49, BONE_DARK)
    c.rect(22, 17, 38, 47, BONE)
    c.rect(14, 10, 18, 54, CRIMSON_DARK)
    c.rect(24, 21, 34, 23, ASH_DARK)
    c.rect(24, 27, 36, 29, ASH_DARK)
    c.rect(24, 33, 32, 35, ASH_DARK)
    c.rect(35, 42, 41, 50, AMBER)
    c.rect(37, 44, 39, 48, CRIMSON)
    c.rect(42, 42, 46, 50, STEEL_DARK)
    return _clean_icon(c)


def draw_icon_lantern_of_dawn() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Dawn-ray halo behind an ornate lantern.
    for angle_x, angle_y in ((32, 6), (12, 14), (52, 14), (8, 34), (56, 34)):
        c.line(32, 34, angle_x, angle_y, AMBER, 1)
    c.rect(28, 12, 36, 18, AMBER)
    c.poly([(22, 20), (42, 20), (38, 26), (26, 26)], BONE_DARK)
    c.rect(22, 26, 42, 50, BONE_DARK)
    c.rect(25, 28, 39, 48, AMBER_LIGHT)
    c.rect(28, 31, 36, 45, EMBER_CORE)
    c.rect(31, 28, 33, 48, BONE_DARK)
    c.rect(25, 37, 39, 39, BONE_DARK)
    c.rect(22, 50, 42, 54, STEEL_DARK)
    c.ellipse(32, 38, 4, 4, AMBER_LIGHT)
    return _clean_icon(c)


def draw_icon_brazier_wick() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Braided charred wick with a glowing ember tip.
    c.ellipse(32, 52, 15, 5, ASH_DARK)
    c.ellipse(32, 50, 12, 4, SLATE)
    c.line(22, 48, 38, 40, WOOD_DARK, 5)
    c.line(26, 44, 42, 40, WOOD, 4)
    c.line(28, 46, 38, 26, ASH_DARK, 6)
    c.line(36, 42, 26, 24, SLATE, 5)
    c.rect(28, 18, 36, 30, ASH_DARK)
    c.ellipse(32, 18, 6, 8, AMBER)
    c.ellipse(32, 17, 3, 5, EMBER_CORE)
    return _clean_icon(c)


def draw_icon_abbey_seal() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Charred wax seal with a burning cross and two hanging ribbons.
    c.poly([(22, 38), (18, 58), (26, 52), (28, 60), (31, 40)], CRIMSON_DARK)
    c.poly([(34, 40), (37, 60), (43, 52), (50, 58), (44, 38)], CRIMSON_DARK)
    c.ellipse(32, 30, 21, 21, CRIMSON_DARK)
    c.ellipse(32, 30, 17, 17, CRIMSON)
    c.ellipse(32, 30, 13, 13, ASH_DARK)
    c.rect(30, 17, 34, 43, STEEL_DARK)
    c.rect(21, 26, 43, 30, STEEL_DARK)
    c.ellipse(32, 30, 5, 5, AMBER)
    c.ellipse(32, 29, 2, 3, EMBER_CORE)
    c.rect(30, 12, 34, 18, AMBER)
    return _clean_icon(c)


def draw_icon_gold() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    for cx, cy, rx, ry, col in (
        (23, 46, 15, 6, BONE_DARK), (23, 43, 15, 6, AMBER),
        (39, 48, 14, 6, BONE_DARK), (39, 45, 14, 6, AMBER),
        (31, 38, 15, 6, BONE_DARK), (31, 35, 15, 6, AMBER),
        (23, 30, 14, 6, BONE_DARK), (23, 27, 14, 6, AMBER_LIGHT),
        (38, 26, 12, 5, BONE_DARK), (38, 23, 12, 5, AMBER_LIGHT),
    ):
        c.ellipse(cx, cy, rx, ry, col)
    c.rect(27, 24, 30, 28, EMBER_CORE)
    c.rect(20, 25, 23, 28, EMBER_CORE)
    c.rect(33, 33, 36, 36, EMBER_CORE)
    c.rect(26, 42, 29, 45, EMBER_CORE)
    c.rect(42, 44, 45, 47, EMBER_CORE)
    return _clean_icon(c)


def draw_icon_shattered_navigators_compass() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.ellipse(32, 33, 21, 21, STONE_DARK)
    c.ellipse(32, 33, 17, 17, STEEL_DARK)
    c.ellipse(32, 33, 13, 13, BONE_DARK)
    c.ellipse(32, 33, 10, 10, ASH_DARK)
    # Crack splitting the dial.
    c.line(32, 12, 28, 26, DARK, 2)
    c.line(28, 26, 35, 34, DARK, 2)
    c.line(35, 34, 30, 52, DARK, 2)
    c.poly([(32, 18), (37, 32), (32, 40), (27, 32)], CRIMSON)
    c.poly([(32, 24), (35, 32), (32, 37), (29, 32)], TEAL_LIGHT)
    c.ellipse(32, 33, 3, 3, AMBER)
    c.rect(30, 8, 34, 12, STEEL_LIGHT)
    return _clean_icon(c)


def draw_icon_blackwood_wolf_fang() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.line(10, 12, 32, 26, LEATHER_LIGHT, 2)
    c.line(54, 12, 32, 26, LEATHER_LIGHT, 2)
    c.ellipse(32, 24, 9, 7, WOOD_DARK)
    c.ellipse(32, 24, 5, 4, MOSS_DARK)
    c.poly([(24, 30), (40, 30), (38, 42), (32, 56), (26, 42)], BONE)
    c.poly([(28, 32), (36, 32), (34, 42), (32, 50), (30, 42)], BONE_DARK)
    c.rect(22, 28, 42, 33, ASH_DARK)
    c.ellipse(32, 51, 2, 3, BONE_DARK)
    c.ellipse(32, 22, 2, 2, CRIMSON)
    return _clean_icon(c)


def draw_icon_jar_of_mire_willo_the_wisp() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    c.rect(24, 10, 40, 16, WOOD_DARK)
    c.rect(22, 15, 42, 20, STEEL_DARK)
    c.poly([(18, 22), (46, 22), (50, 48), (44, 54), (20, 54), (14, 48)], GHOUL_DARK)
    c.poly([(21, 24), (43, 24), (46, 47), (41, 51), (23, 51), (18, 47)], TEAL_DARK)
    c.ellipse(32, 39, 10, 12, TEAL)
    c.ellipse(32, 38, 6, 8, TEAL_LIGHT)
    c.ellipse(31, 36, 3, 4, EMBER_CORE)
    c.ellipse(34, 42, 2, 3, MOSS_LIGHT)
    c.line(22, 28, 18, 34, BONE_DARK, 1)
    c.line(42, 28, 46, 34, BONE_DARK, 1)
    c.rect(28, 23, 36, 25, STEEL)
    return _clean_icon(c)


def draw_icon_executioners_iron_brand() -> Canvas:
    c = Canvas(WEAPON_SIZE)
    # Heavy branding iron with a hooked, rune-marked head.
    c.line(14, 52, 40, 18, STEEL_DARK, 4)
    c.line(16, 52, 42, 18, STEEL_LIGHT, 1)
    c.rect(10, 49, 19, 56, LEATHER)
    c.rect(8, 25, 24, 42, CRIMSON_DARK)
    c.poly([(26, 12), (48, 8), (56, 20), (46, 28), (38, 20), (28, 26)], STEEL)
    c.poly([(32, 14), (44, 11), (49, 19), (43, 23), (37, 17), (31, 21)], STEEL_LIGHT)
    c.line(36, 14, 44, 22, CRIMSON, 2)
    c.line(44, 13, 38, 24, FERAL_RED, 1)
    c.ellipse(46, 17, 3, 3, AMBER_LIGHT)
    c.ellipse(46, 17, 1, 1, EMBER_CORE)
    c.rect(20, 34, 28, 38, BONE_DARK)
    return _clean_icon(c)


def draw_armor_ragged_cloak() -> Canvas:
    """Modular ragged shoulder cloak overlay, centered on the torso (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.poly([(14, 18), (32, 10), (50, 18), (55, 40), (48, 36), (46, 55), (38, 48), (34, 58), (28, 49), (20, 56), (16, 36), (9, 42)], CRIMSON_DARK)
    c.poly([(18, 20), (32, 14), (46, 20), (49, 35), (43, 32), (41, 47), (35, 43), (32, 52), (28, 43), (22, 47), (20, 32), (15, 36)], RUST)
    c.poly([(22, 21), (32, 17), (42, 21), (38, 26), (26, 26)], LEATHER)
    c.ellipse(32, 23, 4, 4, AMBER)
    c.ellipse(32, 23, 2, 2, BONE_DARK)
    c.line(22, 32, 20, 44, CRIMSON, 1)
    c.line(42, 32, 43, 44, CRIMSON, 1)
    c.line(29, 34, 28, 46, CRIMSON_DARK, 1)
    c.rect(30, 38, 34, 42, LEATHER_LIGHT)
    return _clean_icon(c)


def draw_armor_vanguard_cuirass() -> Canvas:
    """Modular Vanguard steel breastplate overlay with crimson trim (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.poly([(17, 16), (28, 12), (36, 12), (47, 16), (52, 30), (46, 52), (32, 56), (18, 52), (12, 30)], STEEL_DARK)
    c.poly([(21, 19), (28, 16), (36, 16), (43, 19), (47, 30), (42, 46), (32, 50), (22, 46), (17, 30)], STEEL)
    c.poly([(26, 18), (32, 22), (38, 18), (36, 30), (32, 34), (28, 30)], STEEL_LIGHT)
    c.rect(15, 38, 49, 42, CRIMSON_DARK)
    c.rect(18, 39, 46, 41, CRIMSON)
    c.line(32, 22, 32, 49, STEEL_DARK, 1)
    c.ellipse(32, 30, 4, 4, STEEL_LIGHT)
    c.ellipse(32, 30, 2, 2, AMBER)
    c.rect(20, 45, 44, 48, STEEL_DARK)
    return _clean_icon(c)


def draw_armor_warden_chainmail() -> Canvas:
    """Modular Warden chainmail hauberk overlay with woven iron rings (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    c.poly([(18, 14), (32, 10), (46, 14), (52, 28), (50, 50), (42, 56), (22, 56), (14, 50), (12, 28)], ASH_DARK)
    c.poly([(21, 17), (32, 14), (43, 17), (48, 28), (46, 48), (40, 52), (24, 52), (18, 48), (16, 28)], STEEL_DARK)
    # Chainmail ring dither pattern.
    for y in range(20, 51, 4):
        for x in range(20 + ((y // 4) % 2) * 2, 46, 4):
            c.rect(x, y, x + 2, y + 2, STEEL)
            c.put(x, y, STEEL_LIGHT)
    c.poly([(25, 56), (32, 48), (39, 56), (32, 60)], ASH)
    c.rect(18, 39, 46, 42, LEATHER)
    c.rect(30, 40, 34, 42, AMBER)
    c.line(21, 18, 32, 22, STEEL_LIGHT, 1)
    c.line(43, 18, 32, 22, STEEL_LIGHT, 1)
    return _clean_icon(c)


def draw_armor_bogwalker_boots() -> Canvas:
    """Modular Bogwalker wading boots/greaves overlay, positioned on the lower body (T15.1)."""
    c = Canvas(WEAPON_SIZE)
    for left in (True, False):
        if left:
            c.rect(14, 16, 28, 44, LEATHER)
            c.poly([(12, 42), (30, 42), (32, 52), (10, 52)], LEATHER_LIGHT)
            c.rect(11, 48, 31, 54, WOOD_DARK)
            c.rect(16, 20, 26, 24, MOSS_DARK)
            c.rect(16, 30, 26, 34, MOSS)
            c.line(18, 18, 18, 42, LEATHER_LIGHT, 1)
        else:
            c.rect(36, 16, 50, 44, LEATHER)
            c.poly([(34, 42), (52, 42), (54, 52), (32, 52)], LEATHER_LIGHT)
            c.rect(33, 48, 53, 54, WOOD_DARK)
            c.rect(38, 20, 48, 24, MOSS_DARK)
            c.rect(38, 30, 48, 34, MOSS)
            c.line(46, 18, 46, 42, LEATHER_LIGHT, 1)
    c.rect(27, 18, 37, 26, MOSS_DARK)
    c.rect(29, 20, 35, 24, TEAL_DARK)
    c.rect(30, 21, 34, 23, TEAL_LIGHT)
    c.rect(14, 44, 30, 47, MOSS_DARK)
    c.rect(34, 44, 50, 47, MOSS_DARK)
    return _clean_icon(c)


# ---------------------------------------------------------------------------
# Props (128x128)
# ---------------------------------------------------------------------------


def draw_merchant_stall() -> Canvas:
    """Wooden canopy counter with crates and a lantern for the Quartermaster (T15.4)."""
    c = Canvas(STANDARD_SIZE)
    # Back posts and striped canopy.
    c.rect(22, 44, 30, 108, WOOD_DARK)
    c.rect(98, 44, 106, 108, WOOD_DARK)
    c.poly([(12, 44), (64, 16), (116, 44)], CRIMSON_DARK)
    c.poly([(20, 42), (64, 21), (108, 42)], CRIMSON)
    for x in (34, 58, 82):
        c.poly([(x, 42), (x + 10, 23), (x + 18, 23), (x + 8, 42)], CRIMSON_DARK)
    c.rect(14, 42, 114, 48, WOOD_DARK)
    c.rect(16, 43, 112, 46, WOOD_LIGHT)
    # Counter front and top.
    c.rect(26, 78, 102, 110, WOOD_DARK)
    c.rect(30, 80, 98, 106, WOOD)
    c.rect(24, 74, 104, 80, WOOD_LIGHT)
    for x in (36, 60, 84):
        c.rect(x, 82, x + 2, 104, WOOD_DARK)
    # Crates on the counter corners.
    c.rect(30, 62, 54, 76, WOOD_DARK)
    c.rect(32, 64, 52, 74, WOOD_LIGHT)
    c.rect(33, 66, 51, 68, WOOD_DARK)
    c.rect(76, 66, 96, 76, WOOD_DARK)
    c.rect(78, 68, 94, 74, LEATHER_LIGHT)
    # Hanging lantern with amber glow.
    c.rect(60, 48, 64, 56, STEEL_DARK)
    c.rect(54, 56, 70, 72, STEEL_DARK)
    c.rect(57, 58, 67, 70, AMBER)
    c.rect(60, 60, 64, 68, EMBER_CORE)
    c.shade()
    c.outline(thickness=1)
    c.rect(60, 60, 64, 67, AMBER_LIGHT)
    return c


def draw_alchemy_table() -> Canvas:
    """Bubbling mire cauldron, mortar and dried herbs for the Moss Witch (T15.4)."""
    c = Canvas(STANDARD_SIZE)
    # Trestle table.
    c.rect(14, 74, 114, 84, WOOD_DARK)
    c.rect(18, 76, 110, 82, WOOD_LIGHT)
    c.rect(22, 82, 30, 112, WOOD_DARK)
    c.rect(98, 82, 106, 112, WOOD_DARK)
    c.rect(34, 82, 94, 88, WOOD_DARK)
    # Cauldron over embers.
    c.ellipse(64, 66, 30, 22, STEEL_DARK)
    c.ellipse(64, 62, 27, 17, STEEL)
    c.ellipse(64, 48, 24, 8, STEEL_DARK)
    c.ellipse(64, 48, 20, 5, MOSS_DARK)
    c.ellipse(54, 46, 7, 3, MOSS)
    c.ellipse(74, 48, 8, 3, TEAL)
    for x, y in ((48, 38), (60, 32), (72, 36), (82, 42), (54, 44)):
        c.ellipse(x, y, 4, 4, MOSS_LIGHT)
        c.ellipse(x - 1, y - 1, 2, 2, TEAL_LIGHT)
    c.rect(40, 82, 88, 90, FLAME_ORANGE)
    c.rect(44, 84, 84, 88, AMBER)
    # Mortar and pestle on the right.
    c.ellipse(106, 70, 10, 7, STONE_DARK)
    c.ellipse(106, 68, 8, 5, STONE_LIGHT)
    c.line(102, 66, 96, 52, WOOD_LIGHT, 3)
    # Dried herb bundles hanging on the left.
    for x in (12, 22):
        c.line(x, 44, x, 64, MOSS_DARK, 2)
        c.ellipse(x, 66, 5, 7, MOSS)
        c.ellipse(x - 1, 64, 3, 4, MOSS_LIGHT)
    c.shade()
    c.outline(thickness=1)
    c.ellipse(72, 30, 3, 3, TEAL_LIGHT)
    c.rect(60, 42, 68, 44, TEAL_LIGHT)
    return c


def draw_guard_post() -> Canvas:
    """Weapon rack, iron brazier and tactical map board for the Warden (T15.4)."""
    c = Canvas(STANDARD_SIZE)
    # Map board on the left.
    c.rect(10, 20, 60, 74, WOOD_DARK)
    c.rect(14, 24, 56, 70, WOOD)
    c.rect(16, 26, 54, 68, BONE_DARK)
    c.poly([(20, 56), (34, 40), (48, 50), (40, 64), (24, 64)], ASH)
    c.rect(28, 36, 34, 42, RUST)
    c.rect(38, 50, 46, 56, TEAL_DARK)
    c.rect(14, 20, 56, 24, STEEL_DARK)
    # Weapon rack on the right.
    c.rect(72, 26, 118, 32, WOOD_DARK)
    c.rect(72, 102, 118, 110, WOOD_DARK)
    c.rect(74, 30, 80, 108, WOOD_DARK)
    c.rect(110, 30, 116, 108, WOOD_DARK)
    for x in (86, 98):
        c.rect(x, 18, x + 4, 108, WOOD)
        c.poly([(x - 2, 18), (x + 2, 4), (x + 6, 18)], STEEL_LIGHT)
        c.rect(x - 2, 18, x + 6, 24, STEEL_DARK)
    # Iron brazier in front.
    c.rect(58, 94, 82, 110, STEEL_DARK)
    c.rect(62, 92, 78, 102, STEEL)
    c.ellipse(70, 88, 12, 5, STONE_DARK)
    c.poly([(64, 86), (70, 72), (76, 86)], FLAME_ORANGE)
    c.poly([(67, 85), (70, 77), (73, 85)], AMBER_LIGHT)
    c.shade()
    c.outline(thickness=1)
    c.rect(68, 78, 72, 84, EMBER_CORE)
    return c


def draw_decor_camp_cobbles() -> Canvas:
    """Worn flagstones and scattered straw painted over the camp floor (T15.5, non-solid scatter)."""
    c = Canvas(STANDARD_SIZE)
    stones = (
        (34, 38, 13, 9), (64, 32, 11, 8), (92, 42, 14, 9),
        (26, 66, 12, 9), (56, 62, 15, 10), (88, 70, 13, 9),
        (38, 92, 13, 8), (70, 94, 14, 9), (98, 96, 10, 7),
    )

    for cx, cy, rx, ry in stones:
        c.ellipse(cx, cy + 1, rx + 1, ry + 1, ASH_DARK)
        c.ellipse(cx, cy, rx, ry, ASH)
        c.line(cx - rx + 3, cy - 1, cx + rx - 3, cy + 1, ASH_DARK, 1)

    for x, y, length in ((20, 50, 8), (46, 48, 7), (78, 54, 9), (30, 78, 8), (60, 82, 7), (100, 62, 8), (16, 94, 7), (84, 106, 9), (108, 82, 6)):
        c.line(x, y, x + length, y - 3, LEATHER_LIGHT, 1)

    c.shade()
    return c


def draw_decor_woods_roots() -> Canvas:
    """Mossy tree roots and fallen leaves painted over the woods floor (T15.5, non-solid scatter)."""
    c = Canvas(STANDARD_SIZE)
    roots = (
        ((12, 30), (44, 42)), ((44, 42), (70, 36)), ((70, 36), (104, 48)),
        ((22, 86), (52, 78)), ((52, 78), (84, 86)), ((84, 86), (112, 78)),
        ((14, 60), (34, 66)), ((94, 58), (114, 64)),
    )

    for (x0, y0), (x1, y1) in roots:
        c.line(x0, y0 + 2, x1, y1 + 2, WOOD_DARK, 5)
        c.line(x0, y0, x1, y1, WOOD, 2)

    for cx, cy, rx, ry in ((40, 42, 8, 4), (76, 38, 9, 4), (48, 78, 8, 4), (94, 84, 9, 4), (24, 66, 6, 3)):
        c.ellipse(cx, cy, rx, ry, MOSS_DARK)
        c.ellipse(cx - 1, cy - 1, max(2, rx - 3), max(1, ry - 1), MOSS)

    for x, y in ((30, 24), (58, 52), (86, 62), (44, 100), (100, 28), (72, 104), (18, 46)):
        c.ellipse(x, y, 4, 2, LEATHER_LIGHT)
        c.put(x, y, MOSS_LIGHT)

    c.shade()
    return c


def draw_decor_swamp_bones() -> Canvas:
    """Half-sunken ribcage, reeds and a bog puddle over the swamp floor (T15.5, non-solid scatter)."""
    c = Canvas(STANDARD_SIZE)
    # Shallow bog puddle.
    c.ellipse(64, 76, 36, 18, (0x2C, 0x33, 0x2D))
    c.ellipse(62, 74, 31, 14, TEAL_DARK)
    c.ellipse(56, 72, 18, 8, MOSS_DARK)
    # Spine and half-sunken ribs.
    c.line(40, 88, 88, 84, BONE_DARK, 4)

    for x, top in ((46, 62), (56, 58), (66, 58), (76, 62)):
        c.line(x, 80, x + 2, top, BONE_DARK, 3)
        c.line(x + 1, 78, x + 2, top + 4, BONE, 1)

    # Reeds around the puddle.
    for x, height in ((20, 28), (26, 22), (98, 30), (104, 24), (80, 18)):
        c.line(x, 92, x + 2, 92 - height, MOSS_DARK, 2)
        c.ellipse(x + 3, 92 - height, 2, 4, MOSS)

    c.shade()
    return c


def draw_prop_supply_crates() -> Canvas:
    """Banded timber crates and a hooped barrel used as solid tactical cover (T15.5)."""
    c = Canvas(STANDARD_SIZE)
    # Lower crate.
    c.rect(16, 66, 70, 108, WOOD_DARK)
    c.rect(20, 70, 66, 104, WOOD)
    c.rect(20, 70, 66, 74, WOOD_LIGHT)
    c.rect(38, 70, 44, 104, WOOD_DARK)
    c.rect(20, 84, 66, 88, STEEL_DARK)
    c.rect(22, 85, 64, 86, STEEL)
    # Upper crate, offset so the silhouette steps.
    c.rect(34, 34, 84, 68, WOOD_DARK)
    c.rect(38, 38, 80, 64, WOOD)
    c.rect(38, 38, 80, 42, WOOD_LIGHT)
    c.rect(56, 38, 62, 64, WOOD_DARK)
    c.rect(38, 50, 80, 54, STEEL_DARK)
    c.rect(40, 51, 78, 52, STEEL)
    c.line(40, 58, 54, 44, WOOD_DARK, 2)
    # Barrel on the right.
    c.ellipse(98, 86, 18, 24, WOOD_DARK)
    c.rect(82, 70, 114, 102, WOOD_DARK)
    c.ellipse(98, 86, 15, 21, WOOD)
    c.rect(85, 70, 111, 102, WOOD)
    c.rect(84, 74, 112, 79, WOOD_DARK)
    c.rect(85, 75, 111, 78, STEEL_DARK)
    c.rect(84, 94, 112, 99, WOOD_DARK)
    c.rect(85, 95, 111, 98, STEEL_DARK)
    c.ellipse(98, 66, 14, 5, WOOD_DARK)
    c.ellipse(98, 66, 11, 3, WOOD_LIGHT)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_prop_gnarled_tree() -> Canvas:
    """Ancient deadwood trunk with clutching branches that block ranged sight lines (T15.5)."""
    c = Canvas(STANDARD_SIZE)
    # Root flare.
    c.poly([(24, 108), (40, 92), (88, 92), (106, 108), (92, 110), (78, 102), (50, 102), (36, 110)], WOOD_DARK)
    # Twisted trunk.
    c.poly([(46, 106), (50, 66), (56, 40), (66, 22), (74, 40), (78, 72), (82, 106)], WOOD_DARK)
    c.poly([(52, 104), (56, 68), (60, 44), (66, 30), (70, 46), (73, 74), (76, 104)], WOOD)
    # Left clawing branch.
    c.poly([(55, 54), (36, 38), (18, 30), (12, 22), (22, 20), (40, 30), (58, 42)], WOOD_DARK)
    c.line(54, 50, 34, 36, WOOD, 3)
    c.line(32, 35, 16, 26, WOOD, 2)
    # Right gnarled branch.
    c.poly([(72, 44), (92, 32), (110, 16), (116, 20), (104, 36), (78, 54)], WOOD_DARK)
    c.line(75, 44, 94, 32, WOOD, 3)
    c.line(96, 30, 110, 20, WOOD, 2)
    # Bark grooves and hollow knot.
    c.line(60, 96, 63, 52, WOOD_DARK, 2)
    c.line(70, 94, 69, 56, WOOD_LIGHT, 2)
    c.ellipse(66, 76, 5, 7, WOOD_DARK)
    c.ellipse(66, 77, 3, 4, DARK)
    # Moss at the roots.
    c.ellipse(36, 104, 8, 3, MOSS_DARK)
    c.ellipse(90, 103, 9, 3, MOSS_DARK)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_prop_ruined_pillar() -> Canvas:
    """Crumbling bog stone monolith with a snapped crown and mossy cracks (T15.5)."""
    c = Canvas(STANDARD_SIZE)
    # Stepped plinth.
    c.rect(28, 96, 100, 110, STONE_DARK)
    c.rect(32, 98, 96, 107, STONE)
    c.rect(32, 98, 96, 100, STONE_LIGHT)
    # Snapped column.
    c.poly([(40, 98), (42, 46), (52, 30), (68, 36), (72, 44), (78, 60), (80, 98)], STONE_DARK)
    c.poly([(46, 96), (48, 50), (55, 38), (65, 42), (68, 50), (73, 64), (74, 96)], STONE)
    c.poly([(48, 52), (55, 38), (65, 42), (62, 46), (52, 58)], STONE_LIGHT)
    # Fracture lines.
    c.line(58, 62, 66, 74, STONE_DARK, 2)
    c.line(66, 74, 60, 88, STONE_DARK, 2)
    c.line(52, 80, 62, 84, STONE_DARK, 2)
    # Carved groove and moss.
    c.rect(58, 54, 61, 82, STONE_DARK)
    c.ellipse(46, 100, 9, 4, MOSS_DARK)
    c.ellipse(82, 98, 8, 4, MOSS_DARK)
    c.ellipse(48, 44, 5, 3, MOSS_DARK)
    c.ellipse(70, 66, 4, 5, MOSS_DARK)
    c.shade()
    c.outline(thickness=1)
    return c


def draw_campfire() -> Canvas:
    c = Canvas(STANDARD_SIZE)
    # Faceted stone ring.
    for angle in range(0, 360, 30):
        rad = math.radians(angle)
        sx = 64 + math.cos(rad) * 36
        sy = 96 + math.sin(rad) * 14
        c.ellipse(sx, sy, 7, 5, STONE_DARK)
        c.ellipse(sx - 1, sy - 1, 5, 3, STONE)
    # Crossed charred logs.
    c.line(38, 102, 88, 82, WOOD, 8)
    c.line(90, 102, 40, 82, WOOD_DARK, 8)
    # Multi-layered flames.
    c.poly([(64, 26), (80, 60), (74, 82), (64, 90), (54, 82), (48, 60)], FLAME_ORANGE)
    c.poly([(64, 40), (75, 64), (70, 82), (64, 86), (57, 78), (53, 62)], AMBER)
    c.poly([(64, 54), (70, 70), (67, 81), (64, 83), (60, 76), (59, 64)], AMBER_LIGHT)
    # Rising sparks.
    for x, y in ((46, 38), (82, 46), (36, 62), (92, 68), (72, 22)):
        c.rect(x, y, x + 2, y + 2, AMBER_LIGHT)

    c.shade()
    c.outline(thickness=1)
    c.rect(63, 66, 66, 72, EMBER_CORE)
    return c


def draw_portal() -> Canvas:
    c = Canvas(STANDARD_SIZE)
    c.ellipse(64, 64, 46, 48, TEAL_DARK)
    c.ellipse(64, 64, 39, 41, (0x18, 0x2A, 0x2C))
    c.ellipse(64, 64, 31, 33, TEAL)
    c.ellipse(64, 64, 22, 24, (0x12, 0x1E, 0x22))
    # Rune stones around the perimeter.
    for angle in range(0, 360, 45):
        rad = math.radians(angle)
        cx = 64 + math.cos(rad) * 45
        cy = 64 + math.sin(rad) * 48
        c.ellipse(cx, cy, 7, 7, STONE)
        c.ellipse(cx - 1, cy - 1, 4, 4, STONE_LIGHT)
    c.shade()
    c.outline(thickness=1)
    for x, y in ((64, 34), (88, 54), (64, 94), (40, 54), (76, 44), (52, 78)):
        c.rect(x - 1, y - 1, x + 1, y + 1, TEAL_LIGHT)
    return c


def draw_loot() -> Canvas:
    # Authored directly at the 2 px/u tier: 32x32 canvas for the 16u world drop footprint (T13.2).
    c = Canvas(LOOT_SIZE)
    # Strapped leather satchel / strongbox.
    c.poly([(11, 18), (21, 18), (22, 22), (10, 22)], LEATHER_LIGHT)
    c.rect(10, 22, 21, 27, LEATHER)
    c.rect(10, 22, 21, 23, WOOD_DARK)
    c.rect(12, 19, 13, 26, RUST)
    c.rect(18, 19, 19, 26, RUST)
    c.rect(15, 20, 17, 24, AMBER)
    c.rect(15, 21, 16, 22, AMBER_LIGHT)
    c.shade()
    c.outline(thickness=1)
    c.rect(15, 21, 15, 22, EMBER_CORE)
    c.rect(8, 16, 9, 17, AMBER_LIGHT)
    c.rect(23, 17, 24, 18, AMBER)
    return c


def draw_bear_trap() -> Canvas:
    """Rust-fanged bear trap; jaw line and chain keep the hazard readable in the dark (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Anchor chain trailing to the right.
    for index in range(5):
        cx = 96 + (index * 5)
        cy = 88 - (index % 2)
        c.ellipse(cx, cy, 3, 2, STEEL_DARK)
        c.put(cx, cy, STEEL)
    # Base ring.
    c.ellipse(62, 74, 34, 23, STEEL_DARK)
    c.ellipse(62, 74, 30, 19, STEEL)
    c.ellipse(62, 74, 23, 14, STEEL_DARK)
    c.ellipse(62, 74, 14, 8, (0x1C, 0x1F, 0x22))
    # Upper jaw with bone fangs.
    c.ellipse(62, 56, 33, 9, RUST)
    c.ellipse(62, 56, 30, 6, RUST_DARK)

    for x in range(32, 95, 7):
        c.poly([(x, 58), (x + 5, 58), (x + 2, 47)], BONE_DARK)

    # Lower jaw with bone fangs.
    c.ellipse(62, 92, 33, 9, RUST)
    c.ellipse(62, 92, 30, 6, RUST_DARK)

    for x in range(32, 95, 7):
        c.poly([(x, 90), (x + 5, 90), (x + 2, 101)], BONE_DARK)

    # Pressure plate.
    c.rect(47, 69, 77, 79, STEEL_LIGHT)
    c.rect(51, 71, 73, 77, STEEL)
    c.shade()
    c.outline(thickness=1)

    for x in range(34, 94, 7):
        c.put(x + 1, 57, BONE)

    return c


def draw_oil_barrel() -> Canvas:
    """Iron-hooped oil barrel with a warm bung glint so the hazard stays lit-readable (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Barrelled stave body: the bulge keeps the silhouette round instead of boxy.
    c.ellipse(64, 66, 28, 34, WOOD_DARK)
    c.rect(38, 40, 90, 92, WOOD_DARK)
    c.ellipse(64, 66, 25, 31, WOOD)
    c.rect(41, 40, 87, 92, WOOD)

    for x in range(47, 85, 8):
        c.rect(x, 38, x + 1, 94, WOOD_LIGHT)

    # Iron hoops.
    for y in (44, 64, 84):
        c.rect(41, y, 87, y + 5, DARK)
        c.rect(42, y + 1, 86, y + 4, STEEL_DARK)
        c.rect(42, y + 1, 86, y + 2, STEEL)
        c.rect(62, y + 1, 66, y + 4, STEEL_LIGHT)

    c.ellipse(64, 96, 22, 7, WOOD_DARK)
    # Spilled oil pool.
    c.ellipse(88, 104, 15, 6, (0x1A, 0x16, 0x22))
    c.ellipse(91, 104, 8, 3, (0x24, 0x1E, 0x2C))
    # Open bung and amber hazard mark.
    c.ellipse(64, 36, 8, 3, WOOD_DARK)
    c.rect(56, 38, 72, 42, AMBER)
    c.rect(58, 39, 70, 41, AMBER_LIGHT)
    c.shade()
    c.outline(thickness=1)
    c.rect(60, 39, 69, 40, EMBER_CORE)
    return c


def draw_one_way_gate() -> Canvas:
    """One-way iron portcullis in stone jambs; the amber key-wedge reads under darkness (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Jambs.
    c.rect(14, 18, 30, 110, STONE_DARK)
    c.rect(16, 20, 28, 108, STONE)
    c.rect(16, 20, 28, 24, STONE_LIGHT)
    c.rect(98, 18, 114, 110, STONE_DARK)
    c.rect(100, 20, 112, 108, STONE)
    c.rect(100, 20, 112, 24, STONE_LIGHT)
    # Lintel.
    c.rect(14, 16, 114, 32, STONE_DARK)
    c.rect(16, 18, 112, 30, STONE)
    c.rect(16, 18, 112, 21, STONE_LIGHT)
    # Iron grid.
    for x in range(36, 96, 10):
        c.rect(x, 32, x + 3, 104, STEEL_DARK)
        c.rect(x, 32, x + 1, 104, STEEL)

    for y in range(44, 104, 16):
        c.rect(34, y, 97, y + 3, STEEL_DARK)
        c.rect(34, y, 97, y + 1, STEEL)

    # Hinges and the locked wedge plate.
    c.rect(30, 42, 36, 48, RUST)
    c.rect(30, 88, 36, 94, RUST)
    c.poly([(52, 60), (76, 60), (76, 72), (64, 82), (52, 72)], DARK)
    c.poly([(55, 62), (73, 62), (73, 71), (64, 79), (55, 71)], STEEL_LIGHT)
    c.ellipse(64, 69, 3, 3, (0x16, 0x18, 0x1E))
    c.shade()
    c.outline(thickness=1)
    c.rect(63, 65, 65, 70, AMBER)
    return c


def draw_lore_tablet() -> Canvas:
    """Tilted rune slab on rubble; teal carving carries the read in unlit rooms (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Rubble base.
    c.ellipse(64, 104, 30, 10, STONE_DARK)
    c.ellipse(64, 104, 26, 7, STONE)
    # Slab, leaning right with a snapped top corner so it never reads as a box.
    c.poly([(42, 26), (74, 18), (86, 42), (82, 96), (38, 96)], STONE_DARK)
    c.poly([(46, 30), (72, 23), (81, 44), (78, 92), (42, 92)], STONE)
    c.poly([(46, 30), (72, 23), (74, 28), (47, 35)], STONE_LIGHT)
    # Carved runes.
    c.rect(62, 38, 66, 82, TEAL_DARK)

    for y in range(40, 84, 8):
        c.rect(56, y, 70, y + 2, TEAL_DARK)
        c.rect(58, y, 68, y, TEAL)

    # Moss in the cracks.
    c.rect(46, 60, 50, 64, MOSS_DARK)
    c.rect(80, 74, 84, 78, MOSS_DARK)
    c.shade()
    c.outline(thickness=1)
    c.rect(60, 40, 65, 42, TEAL_LIGHT)
    return c


def draw_corpse_clue() -> Canvas:
    """Shrouded corpse lying across the tile, hooded skull left, dropped blade right (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Stain under the body.
    c.ellipse(62, 84, 38, 13, (0x26, 0x12, 0x14))
    # Torso under a torn shroud, lying across the tile.
    c.poly([(36, 70), (78, 60), (102, 74), (98, 94), (48, 96)], GHOUL_DARK)
    c.poly([(42, 74), (78, 65), (96, 77), (92, 88), (52, 91)], GHOUL)
    # Shroud folds.
    c.line(56, 90, 76, 70, GHOUL_DARK, 2)
    c.line(72, 92, 90, 78, GHOUL_DARK, 2)
    # Hood and skull at the left end.
    c.ellipse(42, 70, 13, 12, MOSS_DARK)
    c.ellipse(44, 71, 10, 10, BONE_DARK)
    c.ellipse(45, 71, 8, 8, BONE)
    c.rect(40, 68, 43, 71, DARK)
    c.rect(47, 68, 50, 71, DARK)
    c.rect(41, 75, 51, 77, BONE_DARK)
    # Skeletal hand reaching left.
    c.rect(22, 82, 34, 85, BONE_DARK)

    for x in (20, 25, 30):
        c.rect(x, 86, x + 1, 89, BONE_DARK)

    # Dropped rusted blade.
    c.line(78, 104, 100, 88, STEEL_DARK, 3)
    c.line(78, 104, 100, 88, STEEL, 1)
    c.rect(72, 101, 79, 107, WOOD_DARK)
    c.shade()
    c.outline(thickness=1)
    c.rect(40, 68, 42, 70, (0x18, 0x2A, 0x2C))
    return c


def draw_lore_altar() -> Canvas:
    """Stepped stone altar with bone relics; the candle flame survives ambient darkness (T13.3)."""
    c = Canvas(STANDARD_SIZE)
    # Stepped base.
    c.rect(30, 92, 98, 108, STONE_DARK)
    c.rect(34, 96, 94, 106, STONE)
    # Altar block.
    c.rect(38, 60, 90, 94, STONE_DARK)
    c.rect(42, 64, 86, 92, STONE)
    c.rect(42, 64, 86, 68, STONE_LIGHT)
    c.rect(42, 88, 86, 92, STONE_DARK)
    # Relics.
    c.poly([(52, 58), (58, 50), (64, 58), (58, 66)], BONE_DARK)
    c.rect(70, 46, 74, 62, BONE_DARK)
    c.rect(72, 48, 73, 60, BONE)
    # Runes on the front face.
    for x in range(48, 84, 8):
        c.rect(x, 74, x + 3, 77, TEAL_DARK)

    c.shade()
    c.outline(thickness=1)
    # Emissive accents drawn after the outline so they read when unlit.
    c.ellipse(72, 43, 3, 6, FLAME_ORANGE)
    c.ellipse(72, 44, 2, 4, AMBER_LIGHT)
    c.rect(71, 45, 73, 47, EMBER_CORE)
    c.rect(56, 52, 60, 56, TEAL_LIGHT)
    return c


def draw_prop_dread_totem() -> Canvas:
    """Skull-crowned hex totem: a dark pole, bone horns and a teal hex core (T17.3)."""
    c = Canvas(STANDARD_SIZE)
    # Broken stone footing and crossed pole.
    c.rect(44, 112, 84, 118, STONE_DARK)
    c.rect(48, 108, 80, 114, STONE)
    c.rect(60, 40, 68, 112, WOOD_DARK)
    c.rect(62, 42, 66, 110, WOOD)
    # Crossbar with hanging bone charms.
    c.rect(30, 78, 98, 84, WOOD_DARK)
    c.rect(32, 79, 96, 82, WOOD_LIGHT)
    for x in (34, 44, 84, 94):
        c.rect(x, 84, x + 2, 96, BONE_DARK)
        c.rect(x - 1, 95, x + 3, 99, BONE)
    # Skull mass.
    c.ellipse(64, 52, 24, 22, BONE_DARK)
    c.ellipse(64, 54, 19, 18, BONE)
    c.rect(50, 58, 78, 70, BONE_DARK)
    c.rect(54, 62, 74, 70, BONE)
    # Eye sockets and jaw.
    c.ellipse(55, 53, 6, 6, DARK)
    c.ellipse(73, 53, 6, 6, DARK)
    c.rect(58, 64, 70, 66, DARK)
    c.rect(60, 68, 68, 71, ASH_DARK)
    # Curved horns.
    c.poly([(44, 42), (18, 20), (30, 46), (14, 32), (40, 52)], BONE_DARK)
    c.poly([(84, 42), (110, 20), (98, 46), (114, 32), (88, 52)], BONE_DARK)
    # Skull crown spikes.
    for x in (52, 64, 76):
        c.poly([(x - 4, 36), (x, 20), (x + 4, 36)], BONE_DARK)
    # Hex rune carved into the pole.
    c.poly([(64, 88), (72, 94), (72, 104), (64, 110), (56, 104), (56, 94)], TEAL_DARK)
    c.shade()
    c.outline(thickness=1)
    # Teal gaze and rune core survive the outline.
    c.ellipse(55, 53, 3, 3, TEAL_LIGHT)
    c.ellipse(73, 53, 3, 3, TEAL_LIGHT)
    c.poly([(64, 92), (69, 95), (69, 102), (64, 106), (59, 102), (59, 95)], TEAL)
    c.ellipse(64, 99, 2, 3, TEAL_LIGHT)
    return c


def draw_marker() -> Canvas:
    c = Canvas(STANDARD_SIZE)
    c.poly([(64, 16), (84, 40), (64, 64), (44, 40)], (0xC8, 0x8A, 0x2E))
    c.rect(60, 28, 68, 48, AMBER_LIGHT)
    c.rect(60, 54, 68, 62, AMBER_LIGHT)
    c.rect(62, 68, 66, 92, (0x8A, 0x5E, 0x2A))
    c.shade()
    c.outline(thickness=1)
    c.rect(62, 32, 65, 36, EMBER_CORE)
    return c


# ---------------------------------------------------------------------------
# Seamless 128x128 ground and wall tiles
# ---------------------------------------------------------------------------


def _periodic_noise(x: int, y: int, size: int, seed: int) -> float:
    """Smooth, tileable periodic value noise across [0, size)."""
    value = 0.0

    for kx, ky, amplitude in ((1, 1, 0.42), (2, 3, 0.24), (3, 2, 0.18), (5, 4, 0.10), (7, 6, 0.06)):
        phase = ((seed * 37 + kx * 11 + ky * 7) % 360) * math.pi / 180.0
        value += math.sin((2.0 * math.pi * kx * x / size) + phase) * math.cos(
            (2.0 * math.pi * ky * y / size) + phase * 0.5
        ) * amplitude

    return value


# Shared floor grain phase: every biome floor uses the same wrapped grain grid, so the three
# ground tiles read at one pixel density and one pixel language (T13.3).
GROUND_GRAIN_SEED = 0x6A1E
GROUND_GRAIN_STEPS = 72


def _ground_feature(
    c: Canvas,
    cx: float,
    cy: float,
    rx: float,
    ry: float,
    fill: tuple[int, int, int],
    rim: tuple[int, int, int],
    light: tuple[int, int, int] | None = None,
) -> None:
    """Shared wrapped feature language: a flat mass over a 1 px darker rim (T13.3)."""
    c.ellipse_wrap(cx, cy + 1, rx + 1, ry + 1, rim)
    c.ellipse_wrap(cx, cy, rx, ry, fill)

    if light is not None:
        c.ellipse_wrap(cx - (rx * 0.2), cy - (ry * 0.3), max(1.0, rx - 3), max(1.0, ry - 2), light)


def draw_ground(
    base: tuple[int, int, int],
    *,
    seed: int,
    amplitude: float,
    speckle: tuple[int, int, int],
    speckle_count: int,
    feature: str = "",
) -> Canvas:
    size = STANDARD_SIZE
    c = Canvas(size)

    for y in range(size):
        for x in range(size):
            noise = _periodic_noise(x, y, size, seed) * amplitude
            detail = (_hash01(x % size, y % size, GROUND_GRAIN_SEED) - 0.5) * amplitude * 0.22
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

    # Toroidally wrapped micro-speckles so no edges clip or form seams.
    for _ in range(speckle_count):
        x = rng.randrange(0, size)
        y = rng.randrange(0, size)
        length = rng.randrange(1, 4)
        c.rect_wrap(x, y, x + length, y, speckle)

    # Shared wrapped grain: identical stride language on every floor (T13.3).
    grain_rng = random.Random(GROUND_GRAIN_SEED)

    for _ in range(GROUND_GRAIN_STEPS):
        x = grain_rng.randrange(0, size)
        y = grain_rng.randrange(0, size)
        c.put_wrap(x, y, speckle)
        c.put_wrap(x + 1, y, speckle)

    if feature == "camp":
        for cx, cy in ((28, 36), (94, 82), (60, 108), (112, 20), (4, 68)):
            _ground_feature(c, cx, cy, 5, 3, (0x4A, 0x47, 0x3E), base, (0x5A, 0x57, 0x4C))
        for x, y in ((16, 88), (22, 84), (110, 48), (114, 54)):
            c.put_wrap(x, y, MOSS_DARK)
            c.put_wrap(x + 1, y - 1, MOSS_DARK)
    elif feature == "woods":
        for points in (
            [(8, 100), (28, 94), (42, 102), (58, 96)],
            [(72, 20), (88, 28), (104, 22), (124, 30)],
        ):
            for i in range(len(points) - 1):
                c.line(points[i][0], points[i][1], points[i + 1][0], points[i + 1][1], LEATHER, 2, wrap=True)
        for cx, cy in ((24, 40), (92, 76), (60, 12)):
            _ground_feature(c, cx, cy, 6, 4, MOSS_DARK, base, MOSS)
    elif feature == "swamp":
        for cx, cy, rx, ry in ((36, 40, 13, 6), (92, 88, 15, 7), (68, 14, 10, 4)):
            _ground_feature(c, cx, cy, rx, ry, (0x33, 0x45, 0x40), (0x2C, 0x33, 0x2D), (0x3B, 0x55, 0x4C))
            c.put_wrap(cx - 3, cy - 1, TEAL_DARK)
        for x, y in ((20, 76), (104, 32), (52, 112)):
            c.rect_wrap(x, y, x + 2, y + 2, (0x5E, 0x5A, 0x50))

    return c


# Shared masonry language: 1 px ink mortar, lit top bevel and shaded bottom bevel (T13.3).
def _wall_blocks(
    c: Canvas,
    *,
    mortar: tuple[int, int, int],
    stone: tuple[int, int, int],
    highlight: tuple[int, int, int],
    shadow: tuple[int, int, int],
    block_w: int = 32,
    block_h: int = 32,
) -> None:
    size = c.size
    c.rect(0, 0, size - 1, size - 1, DARK)

    for row in range(size // block_h):
        offset = 0 if row % 2 == 0 else block_w // 2

        for col in range(size // block_w):
            x0 = (col * block_w) + offset
            y0 = row * block_h
            c.rect_wrap(x0 + 1, y0 + 1, x0 + block_w - 2, y0 + block_h - 2, mortar)
            c.rect_wrap(x0 + 2, y0 + 2, x0 + block_w - 3, y0 + block_h - 3, stone)
            c.rect_wrap(x0 + 2, y0 + 2, x0 + block_w - 3, y0 + 4, highlight)
            c.rect_wrap(x0 + 2, y0 + block_h - 5, x0 + block_w - 3, y0 + block_h - 3, shadow)


def draw_wall(kind: str) -> Canvas:
    size = STANDARD_SIZE
    c = Canvas(size)

    if kind == "world":
        _wall_blocks(c, mortar=STONE_DARK, stone=STONE, highlight=STONE_LIGHT, shadow=STONE_DARK)
        c.line(18, 12, 34, 46, STONE_DARK, 2, wrap=True)
        c.line(34, 46, 26, 78, STONE_DARK, 2, wrap=True)
        c.line(96, 20, 82, 52, STONE_DARK, 2, wrap=True)
        c.line(82, 52, 98, 86, STONE_DARK, 2, wrap=True)
    elif kind == "camp":
        c.rect(0, 0, size - 1, size - 1, DARK)

        for index in range(8):
            x = index * 16
            c.rect(x + 1, 0, x + 14, size - 1, WOOD if index % 2 == 0 else WOOD_LIGHT)
            c.rect(x + 1, 0, x + 3, size - 1, WOOD_LIGHT)
            c.rect(x + 12, 0, x + 14, size - 1, WOOD_DARK)

        for y in (26, 98):
            c.rect(0, y - 2, size - 1, y + 3, DARK)
            c.rect(0, y - 1, size - 1, y + 2, STEEL_DARK)
            c.rect(0, y - 1, size - 1, y, STEEL)

        for x in range(8, size, 16):
            c.rect(x - 1, 26, x + 1, 28, STEEL_LIGHT)
            c.rect(x - 1, 98, x + 1, 100, STEEL_LIGHT)
    elif kind == "woods":
        _wall_blocks(
            c,
            mortar=STONE_DARK,
            stone=(0x3E, 0x46, 0x40),
            highlight=(0x55, 0x5F, 0x52),
            shadow=(0x2C, 0x33, 0x2D),
        )

        for points in ([(4, 20), (28, 36), (16, 64), (40, 88), (28, 124)], [(96, 0), (84, 28), (108, 52), (92, 80)]):
            for i in range(len(points) - 1):
                c.line(points[i][0], points[i][1], points[i + 1][0], points[i + 1][1], WOOD_DARK, 2, wrap=True)

        for cx, cy in ((20, 104), (100, 16), (60, 56), (116, 108)):
            c.ellipse_wrap(cx, cy, 8, 4, MOSS_DARK)
            c.ellipse_wrap(cx - 2, cy - 2, 4, 2, MOSS)
    elif kind == "swamp":
        _wall_blocks(
            c,
            mortar=(0x28, 0x2D, 0x29),
            stone=(0x43, 0x4A, 0x44),
            highlight=(0x59, 0x63, 0x58),
            shadow=(0x35, 0x3A, 0x36),
        )
        c.line(12, 8, 40, 52, (0x28, 0x2D, 0x29), 2, wrap=True)
        c.line(40, 52, 24, 92, (0x28, 0x2D, 0x29), 2, wrap=True)
        c.line(88, 4, 76, 44, (0x28, 0x2D, 0x29), 2, wrap=True)
        c.line(76, 44, 104, 80, (0x28, 0x2D, 0x29), 2, wrap=True)

        for cx, cy in ((28, 88), (96, 104), (88, 28)):
            c.ellipse_wrap(cx, cy, 9, 4, TEAL_DARK)
            c.ellipse_wrap(cx - 2, cy - 2, 5, 2, TEAL)

        for x, y in ((20, 28), (56, 100), (108, 68), (68, 32)):
            c.rect_wrap(x, y, x + 4, y + 2, BONE_DARK)

    c.shade(wrap=True)
    return c


def validate_floor_seams(name: str, canvas: Canvas) -> None:
    """Fails fast if a floor tile introduces an edge discontinuity."""
    pixels = canvas.rows()
    size = canvas.size

    def lum(px: tuple[int, int, int, int]) -> float:
        return 0.299 * px[0] + 0.587 * px[1] + 0.114 * px[2]

    interior_h = []
    seam_h = []
    for y in range(size):
        seam_h.append(abs(lum(pixels[y][size - 1]) - lum(pixels[y][0])))
        for x in range(size - 1):
            interior_h.append(abs(lum(pixels[y][x]) - lum(pixels[y][x + 1])))

    interior_v = []
    seam_v = []
    for x in range(size):
        seam_v.append(abs(lum(pixels[size - 1][x]) - lum(pixels[0][x])))
        for y in range(size - 1):
            interior_v.append(abs(lum(pixels[y][x]) - lum(pixels[y + 1][x])))

    avg_int_h = sum(interior_h) / len(interior_h)
    avg_seam_h = sum(seam_h) / len(seam_h)
    avg_int_v = sum(interior_v) / len(interior_v)
    avg_seam_v = sum(seam_v) / len(seam_v)

    if avg_seam_h > max(avg_int_h * 2.0, 8.0) or avg_seam_v > max(avg_int_v * 2.0, 8.0):
        raise RuntimeError(
            f"Seamless edge validation failed for '{name}': "
            f"h_seam={avg_seam_h:.2f} (int={avg_int_h:.2f}), "
            f"v_seam={avg_seam_v:.2f} (int={avg_int_v:.2f})"
        )


# ---------------------------------------------------------------------------
# Sprite registry
# ---------------------------------------------------------------------------


class SpriteSheet:
    """Horizontal strip of equally sized square frames (T15.2)."""

    def __init__(self, cells: list[Canvas]) -> None:
        if not cells:
            raise ValueError("SpriteSheet needs at least one cell")
        self.cells = cells
        self.height = cells[0].size
        self.width = sum(cell.size for cell in cells)
        self.size = self.height

    def rows(self) -> list[list[tuple[int, int, int, int]]]:
        cell_rows = [cell.rows() for cell in self.cells]

        for cell in self.cells:
            if cell.size != self.height:
                raise ValueError("SpriteSheet cells must share one height")

        result: list[list[tuple[int, int, int, int]]] = []

        for y in range(self.height):
            row: list[tuple[int, int, int, int]] = []

            for cell in cell_rows:
                row.extend(cell[y])

            result.append(row)

        return result

    def bbox(self) -> tuple[int, int, int, int] | None:
        xs: list[int] = []
        ys: list[int] = []

        for cell_index, cell in enumerate(self.cells):
            box = cell.bbox()

            if box is None:
                continue

            left, top, right, bottom = box
            offset = cell_index * cell.size
            xs.extend((left + offset, right + offset))
            ys.extend((top, bottom))

        if not xs:
            return None

        return min(xs), min(ys), max(xs), max(ys)


def _normalize_sprite_canvas(
    canvas: Canvas,
    target_height: int,
    foot_y: int,
    center_x: float | None = None,
) -> Canvas:
    """Normalizes a sprite cell to HD proportions while preserving nearest-neighbour palette/alpha.

    The opaque body height becomes ``target_height`` px, the feet land on ``foot_y - 1`` and the
    pixel centroid is centered on ``center_x`` (defaults to half the canvas width). Shared by the
    128 px character sheets and 256 px boss sheets (T15.2 / T15.3).
    """
    box = canvas.bbox()

    if box is None:
        return canvas

    left, top, right, bottom = box
    width = right - left + 1
    height = bottom - top + 1
    new_width = max(1, min(canvas.size - 2, int(round(width * (target_height / height)))))
    new_height = target_height
    placed: list[tuple[int, int, tuple[int, int, int, int]]] = []
    sum_x = 0

    for ny in range(new_height):
        sy = top + min(height - 1, int((ny + 0.5) * height / new_height))
        for nx in range(new_width):
            sx = left + min(width - 1, int((nx + 0.5) * width / new_width))
            pixel = canvas.px[sy][sx]

            if pixel is not None and pixel[3] > 0:
                placed.append((nx, ny, pixel))
                sum_x += nx

    if not placed:
        return canvas

    centroid_x = sum_x / len(placed)
    min_nx = min(p[0] for p in placed)
    max_nx = max(p[0] for p in placed)
    target_center = canvas.size / 2 if center_x is None else center_x
    offset_x = int(round(target_center - centroid_x))
    offset_x = max(-min_nx, min(canvas.size - 1 - max_nx, offset_x))
    offset_y = max(0, foot_y - new_height)
    result = Canvas(canvas.size)

    for nx, ny, pixel in placed:
        result.px[ny + offset_y][nx + offset_x] = pixel

    return result


def normalize_character_canvas(canvas: Canvas, target_height: int = 90) -> Canvas:
    """Normalizes a directional character variant to the HD proportions (T10.5).

    Nearest-neighbour rescaling only, so palette values and strict binary alpha are preserved.
    The body height becomes ``target_height`` px, feet land on y≈108 and the pixel centroid
    is centered on x≈64, matching ``AssetIntegrityTests``.
    """
    return _normalize_sprite_canvas(canvas, target_height, 108)


def _apply_player_pose(canvas: Canvas, frame: int, direction: str) -> Canvas:
    """Poses a player frame for the 8-cell strip: 0 Idle, 1-4 Walk, 5 Windup, 6 Strike, 7 Stagger (T15.2)."""
    if frame == 0:
        return canvas

    result = Canvas(canvas.size)

    for y in range(canvas.size):
        for x in range(canvas.size):
            pixel = canvas.px[y][x]

            if pixel is None or pixel[3] == 0:
                continue

            lower = y >= 80
            dx = 0
            dy = 0

            if frame in (1, 3):
                upper_dy = -1

                if not lower:
                    dy = upper_dy
                else:
                    side = 1 if x >= 64 else -1
                    dx = side * (2 if frame == 1 else -2)
            elif frame in (2, 4):
                upper_dy = -2

                if not lower:
                    dy = upper_dy
                elif frame == 2:
                    if x < 64:
                        dx, dy = -1, -2
                    else:
                        dx = 1
                else:
                    if x < 64:
                        dx = -1
                    else:
                        dx, dy = 1, -2
            elif frame == 5:
                if lower:
                    dx = 1
                else:
                    dx = -3 if direction == "side" else -2
                    dy = 1
            elif frame == 6:
                if lower:
                    dx = -1
                else:
                    dx = 5 if direction == "side" else 2
                    dy = 1 if direction == "side" else 2
            elif frame == 7:
                if lower:
                    dx = 2
                else:
                    dx = -4
                    dy = 2

            nx = x + dx
            ny = y + dy

            if 0 <= nx < canvas.size and 0 <= ny < canvas.size:
                result.px[ny][nx] = pixel

    result.outline(thickness=1)
    return result


def build_player_sheet(draw_direction, direction: str) -> SpriteSheet:
    """Builds the 8-frame horizontal player strip with normalized 128x128 cells (T15.2)."""
    cells: list[Canvas] = []
    base = draw_direction()

    for frame in range(8):
        posed = base if frame == 0 else _apply_player_pose(base, frame, direction)
        cells.append(normalize_character_canvas(posed, target_height=90))

    return SpriteSheet(cells)


# ---------------------------------------------------------------------------
# Enemy & boss sprite sheets (T15.3)
# ---------------------------------------------------------------------------

ENEMY_SHEET_STYLES = {
    "enemy_direwolf": "quadruped",
    "enemy_cursedstag": "quadruped",
    "enemy_mireghoul": "shambling",
    "enemy_swamplurker": "shambling",
    "enemy_boneshieldbearer": "armed",
    "enemy_shadowstalker": "shambling",
    "enemy_deserterbandit": "armed",
    "enemy_banditarcher": "armed",
    "enemy_cultistacolyte": "armed",
}


def _transform_pixels(canvas: Canvas, offset_for) -> Canvas:
    """Shifts each opaque pixel by ``offset_for(x, y)`` into a fresh same-size canvas."""
    result = Canvas(canvas.size)

    for y in range(canvas.size):
        row = canvas.px[y]

        for x in range(canvas.size):
            pixel = row[x]

            if pixel is None or pixel[3] == 0:
                continue

            dx, dy = offset_for(x, y)
            nx = x + dx
            ny = y + dy

            if 0 <= nx < canvas.size and 0 <= ny < canvas.size:
                result.px[ny][nx] = pixel

    return result


def _apply_enemy_pose(canvas: Canvas, frame: int, direction: str, style: str) -> Canvas:
    """Poses an enemy frame for the 6-cell strip: 0 Idle, 1-3 Walk/Prowl, 4 Windup, 5 Strike (T15.3)."""
    if frame == 0:
        return canvas

    lower_cut = {"quadruped": 72, "shambling": 84, "armed": 80}.get(style, 80)

    def offset(x: int, y: int) -> tuple[int, int]:
        lower = y >= lower_cut
        dx = 0
        dy = 0

        if frame in (1, 2, 3):
            if style == "quadruped":
                # Galloping stride: front/back legs alternate while the spine bobs.
                if frame == 1:
                    if lower:
                        if x < 64:
                            dx = -3
                        else:
                            dx = 3
                            dy = -1
                    elif y < lower_cut - 16:
                        dy = -2
                elif frame == 2:
                    if lower:
                        dx = 2 if x < 64 else -2
                        dy = -2
                    elif y < lower_cut - 16:
                        dy = -1
                else:
                    if lower:
                        if x < 64:
                            dx = 3
                            dy = -1
                        else:
                            dx = -3
                    elif y < lower_cut - 16:
                        dy = -2
            elif style == "shambling":
                # Uneven dragging gait: one leg lags while the hunched torso sways.
                if lower:
                    if frame == 1:
                        dx = 2 if x < 64 else 1
                    elif frame == 2:
                        dx = -1 if x < 64 else -2
                        dy = -1 if x < 64 else 0
                    else:
                        dx = 1 if x < 64 else 2
                        dy = -1
                elif frame == 1:
                    dx = -1
                    dy = -1
                elif frame == 2:
                    dx = 1
                else:
                    dy = -1
            else:
                # Armed march: crisp alternating step with a slight upper-body bob.
                if lower:
                    if frame == 1:
                        dx = -2 if x < 64 else 2
                    elif frame == 2:
                        dx = 2 if x < 64 else -2
                        dy = -1
                    else:
                        dx = 2 if x < 64 else -2
                elif frame in (1, 3):
                    dy = -1
        elif frame == 4:
            # Readable telegraph: rear/pull back and brace the legs.
            if lower:
                dx = 1
            elif direction == "side":
                dx = -4
                dy = -2

                if style == "quadruped" and y < lower_cut - 20:
                    dx -= 2
            elif direction == "up":
                dy = -3
            else:
                dx = -1
                dy = -3
        else:
            # Strike follow-through: lunge along the facing direction.
            if direction == "side":
                if lower:
                    dx = -2
                else:
                    dx = 6
                    dy = 1

                    if style == "quadruped" and y < lower_cut - 20:
                        dx += 3
            elif direction == "up":
                if lower:
                    dy = 1
                else:
                    dy = -4
            elif lower:
                dy = -1
            else:
                dy = 4

        return dx, dy

    result = _transform_pixels(canvas, offset)
    result.outline(thickness=1)
    return result


def build_enemy_sheet(draw_direction, direction: str, style: str) -> SpriteSheet:
    """Builds the 6-frame horizontal enemy strip with normalized 128x128 cells (T15.3)."""
    cells: list[Canvas] = []
    base = draw_direction()

    for frame in range(6):
        posed = base if frame == 0 else _apply_enemy_pose(base, frame, direction, style)
        cells.append(normalize_character_canvas(posed, target_height=90))

    return SpriteSheet(cells)


def _apply_boss_pose(canvas: Canvas, frame: int) -> Canvas:
    """Poses a boss frame: 0 Idle, 1-2 Advance, 3 Windup, 4 Strike, 5 Roar/Exposed (T15.3)."""
    if frame == 0:
        return canvas

    def offset(x: int, y: int) -> tuple[int, int]:
        dx = 0
        dy = 0
        head = y < 96
        arms = (x < 84 or x > 172) and 80 <= y <= 212
        legs = y >= 190

        if frame == 1:
            if head:
                dx = -2
                dy = -1
            elif arms:
                dx = -4 if x < 128 else 4
            elif legs:
                dx = -3 if x < 128 else 3
            else:
                dx = -1
                dy = -1
        elif frame == 2:
            if head:
                dx = 2
                dy = -1
            elif arms:
                dx = 4 if x < 128 else -4
                dy = 1
            elif legs:
                dx = 3 if x < 128 else -3
            else:
                dx = 1
        elif frame == 3:
            if head:
                dx = -3
                dy = -2
            elif arms:
                dx = -5 if x < 128 else 5
                dy = -4
            elif legs:
                dx = 2 if x < 128 else -2
            else:
                dx = -2
                dy = 1
        elif frame == 4:
            if head:
                dx = 5
                dy = 2
            elif arms:
                dx = 6 if x < 128 else 8
                dy = 2 if x < 128 else 1
            elif legs:
                dx = -2 if x < 128 else -1
            else:
                dx = 3
                dy = 2
        else:
            if head:
                dy = -4
            elif arms:
                dx = -8 if x < 128 else 8
                dy = -2
            elif legs:
                dx = -2 if x < 128 else 2
            else:
                dy = 1

        return dx, dy

    result = _transform_pixels(canvas, offset)
    result.outline(thickness=2)

    if frame == 5:
        # Snuffing roar: the chest weak-point flares open and teal light spills through the ribs.
        result.ellipse(128, 128, 16, 20, TEAL_DARK)
        result.ellipse(128, 128, 11, 14, TEAL)
        result.ellipse(128, 128, 5, 8, TEAL_LIGHT)

    return result


def build_boss_sheet(draw_base) -> SpriteSheet:
    """Builds the 6-frame horizontal boss strip with normalized 256x256 cells (T15.3)."""
    cells: list[Canvas] = []
    base = draw_base()

    for frame in range(6):
        posed = base if frame == 0 else _apply_boss_pose(base, frame)
        cells.append(_normalize_sprite_canvas(posed, target_height=184, foot_y=216, center_x=128.0))

    return SpriteSheet(cells)


def build_sprites() -> dict[str, Canvas | SpriteSheet]:
    sprites: dict[str, Canvas | SpriteSheet] = {}

    def add_character(key: str, draw) -> None:
        if key.startswith("player_"):
            sprites[key] = build_player_sheet(lambda: draw("down"), "down")

            for direction in ("down", "up", "side"):
                sprites[f"{key}_{direction}"] = build_player_sheet(
                    lambda direction=direction: draw(direction),
                    direction,
                )
            return

        if key.startswith("enemy_"):
            style = ENEMY_SHEET_STYLES.get(key, "armed")
            sprites[key] = build_enemy_sheet(lambda: draw("down"), "down", style)

            for direction in ("down", "up", "side"):
                sprites[f"{key}_{direction}"] = build_enemy_sheet(
                    lambda direction=direction: draw(direction),
                    direction,
                    style,
                )
            return

        sprites[key] = draw("down")

        for direction in ("down", "up", "side"):
            sprites[f"{key}_{direction}"] = normalize_character_canvas(draw(direction))

    def add_humanoid(key: str, **kwargs) -> None:
        add_character(key, lambda direction: draw_humanoid(direction=direction, **kwargs))

    add_humanoid(
        "player_vanguard",
        cloak=CRIMSON_DARK,
        body=STEEL,
        trim=CRIMSON,
        leg=STEEL_DARK,
        boot=(0x26, 0x2A, 0x30),
        head=STEEL_LIGHT,
        helmet=True,
        shield=True,
    )
    add_humanoid(
        "player_stalker",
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
    add_humanoid(
        "player_witchhunter",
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

    # Gendered player sprites with eight appearance presets per class (T12.2).
    profile_palettes = {
        "vanguard": (
            (CRIMSON_DARK, CRIMSON, ASH),
            (SLATE, CRIMSON, BONE_DARK),
            (CRIMSON_DARK, AMBER, LEATHER),
            (SLATE, AMBER, ASH_DARK),
            (CRIMSON_DARK, BONE, LEATHER_LIGHT),
            (SLATE, CRIMSON_DARK, ASH),
            (CRIMSON, AMBER, BONE),
            (SLATE, BONE_DARK, LEATHER),
        ),
        "stalker": (
            (MOSS_DARK, CRIMSON_DARK, ASH_DARK),
            (SLATE, MOSS, BONE_DARK),
            (MOSS_DARK, LEATHER_LIGHT, ASH),
            (SLATE, LEATHER, BONE),
            (MOSS_DARK, AMBER, ASH_DARK),
            (SLATE, CRIMSON, LEATHER_LIGHT),
            (MOSS, BONE_DARK, ASH),
            (SLATE, MOSS_DARK, LEATHER),
        ),
        "witchhunter": (
            ((0x3A, 0x33, 0x39), CRIMSON, ASH_DARK),
            ((0x3A, 0x33, 0x39), AMBER, BONE_DARK),
            (SLATE, CRIMSON, ASH),
            ((0x3A, 0x33, 0x39), BONE, LEATHER_LIGHT),
            (SLATE, AMBER, ASH_DARK),
            ((0x3A, 0x33, 0x39), LEATHER, BONE),
            (SLATE, CRIMSON_DARK, ASH),
            ((0x3A, 0x33, 0x39), BONE_DARK, LEATHER),
        ),
    }

    variant_skins = (
        SKIN,
        SKIN_DARK,
        WITCH_PALE,
        ASH_LIGHT,
        SKIN_DARK,
        SKIN,
        WITCH_PALE,
        SKIN,
    )

    for class_name in ("vanguard", "stalker", "witchhunter"):
        for gender_name, is_female in (("male", False), ("female", True)):
            for variant_index in range(8):
                variant_num = variant_index + 1
                cloak_color, trim_color, hair_color = profile_palettes[class_name][variant_index]
                face_color = variant_skins[variant_index]

                if class_name == "vanguard":
                    add_humanoid(
                        f"player_{class_name}_{gender_name}_{variant_num}",
                        cloak=cloak_color,
                        body=STEEL,
                        trim=trim_color,
                        leg=STEEL_DARK,
                        boot=(0x26, 0x2A, 0x30),
                        head=STEEL_LIGHT,
                        helmet=True,
                        shield=True,
                        face=face_color,
                        female=is_female,
                        hair=hair_color,
                        variant=variant_index,
                        appearance_preset=True,
                    )
                elif class_name == "stalker":
                    add_humanoid(
                        f"player_{class_name}_{gender_name}_{variant_num}",
                        cloak=cloak_color,
                        body=LEATHER,
                        trim=trim_color,
                        leg=(0x2B, 0x2A, 0x26),
                        boot=(0x20, 0x1E, 0x1B),
                        head=MOSS,
                        hood=True,
                        weapon="dagger",
                        face=face_color,
                        female=is_female,
                        hair=hair_color,
                        variant=variant_index,
                        appearance_preset=True,
                    )
                else:
                    add_humanoid(
                        f"player_{class_name}_{gender_name}_{variant_num}",
                        cloak=cloak_color,
                        body=(0x4B, 0x40, 0x42),
                        trim=trim_color,
                        leg=(0x2C, 0x27, 0x2A),
                        boot=(0x1F, 0x1C, 0x21),
                        head=(0x2C, 0x2A, 0x33),
                        hat=(0x2C, 0x2A, 0x33),  # type: ignore[arg-type]
                        weapon="crossbow",
                        face=face_color,
                        female=is_female,
                        hair=hair_color,
                        variant=variant_index,
                        appearance_preset=True,
                    )
    add_character("enemy_direwolf", draw_direwolf)
    add_humanoid(
        "enemy_deserterbandit",
        cloak=RUST_DARK,
        body=RUST,
        trim=LEATHER,
        leg=(0x33, 0x2B, 0x25),
        boot=(0x24, 0x1F, 0x1A),
        head=(0x4A, 0x39, 0x2C),
        hood=True,
        face=SKIN_DARK,
    )
    add_humanoid(
        "enemy_banditarcher",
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
    add_character("enemy_mireghoul", draw_mireghoul)
    add_character("enemy_shadowstalker", draw_shadowstalker)
    add_character("enemy_cursedstag", draw_cursedstag)
    add_humanoid(
        "enemy_cultistacolyte",
        cloak=(0x2E, 0x24, 0x3A),
        body=(0x3E, 0x30, 0x4E),
        trim=CRIMSON,
        leg=(0x24, 0x1E, 0x2C),
        boot=(0x1A, 0x16, 0x22),
        head=(0x2E, 0x24, 0x3A),
        hood=True,
        staff=True,
        accent=TEAL_LIGHT,
        face=GHOUL,
    )
    add_character("enemy_swamplurker", draw_swamplurker)
    add_humanoid(
        "enemy_boneshieldbearer",
        cloak=ASH_DARK,
        body=BONE_DARK,
        trim=BONE,
        leg=ASH_DARK,
        boot=(0x1F, 0x1C, 0x21),
        head=BONE,
        helmet=True,
        shield=True,
        weapon="mace",
        face=BONE_DARK,
        accent=AMBER,
    )
    sprites["boss_mire_sovereign"] = build_boss_sheet(draw_boss_mire_sovereign)
    sprites["boss_ashen_inquisitor"] = build_boss_sheet(draw_boss_ashen_inquisitor)
    sprites["boss_void_shepherd"] = build_boss_sheet(draw_boss_void_shepherd)
    sprites["boss_crypt_warden"] = build_boss_sheet(draw_boss_crypt_warden)
    add_humanoid(
        "npc_warden",
        cloak=SLATE,
        body=(0x3F, 0x5A, 0x7A),
        trim=(0xB0, 0x8A, 0x3E),
        leg=(0x2E, 0x35, 0x40),
        boot=(0x25, 0x29, 0x30),
        head=STEEL_LIGHT,
        helmet=True,
        shield=True,
    )
    add_humanoid(
        "npc_quartermaster",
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
    add_humanoid(
        "npc_mosswitch",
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
        female=True,
        hair=ASH,
    )
    add_humanoid(
        "npc_campscout",
        cloak=(0x30, 0x3B, 0x2E),
        body=LEATHER_LIGHT,
        trim=MOSS_LIGHT,
        leg=(0x2E, 0x33, 0x28),
        boot=(0x26, 0x2A, 0x22),
        head=ASH_DARK,
        hood=True,
        weapon="bow",
        face=SKIN,
        female=True,
        hair=BONE_DARK,
        variant=1,
    )
    add_humanoid(
        "npc_camphealer",
        cloak=SLATE,
        body=BONE_DARK,
        trim=TEAL,
        leg=(0x2E, 0x35, 0x40),
        boot=(0x25, 0x29, 0x30),
        head=BONE_DARK,
        staff=True,
        accent=TEAL_LIGHT,
        face=SKIN,
        female=True,
        hair=CRIMSON_DARK,
        variant=2,
    )

    # Detached weapon & shield overlays (64x64).
    sprites["wpn_sword"] = draw_wpn_sword()
    sprites["wpn_vanguard_sword"] = draw_wpn_vanguard_sword()
    sprites["wpn_dagger"] = draw_wpn_dagger()
    sprites["wpn_shadowfang_kris"] = draw_wpn_shadowfang_kris()
    sprites["wpn_bow"] = draw_wpn_bow()
    sprites["wpn_crossbow"] = draw_wpn_crossbow()
    sprites["wpn_blessed_repeater"] = draw_wpn_blessed_repeater()
    sprites["wpn_halberd"] = draw_wpn_halberd()
    sprites["wpn_staff"] = draw_wpn_staff()
    sprites["wpn_lantern"] = draw_wpn_lantern()
    sprites["wpn_cinder_censer"] = draw_wpn_cinder_censer()
    sprites["wpn_void_idol"] = draw_wpn_void_idol()
    sprites["wpn_blood_chalice"] = draw_wpn_blood_chalice()
    sprites["shd_iron"] = draw_shd_iron()

    # Modular armor overlays (64x64, T15.1).
    sprites["armor_ragged_cloak"] = draw_armor_ragged_cloak()
    sprites["armor_vanguard_cuirass"] = draw_armor_vanguard_cuirass()
    sprites["armor_warden_chainmail"] = draw_armor_warden_chainmail()
    sprites["armor_bogwalker_boots"] = draw_armor_bogwalker_boots()

    # Unique 64x64 item and relic icons (T15.1).
    sprites["icon_lantern_oil"] = draw_icon_lantern_oil()
    sprites["icon_sedative_tincture"] = draw_icon_sedative_tincture()
    sprites["icon_whetstone"] = draw_icon_whetstone()
    sprites["icon_silver_bolt"] = draw_icon_silver_bolt()
    sprites["icon_fire_oil_flask"] = draw_icon_fire_oil_flask()
    sprites["icon_healing_draught"] = draw_icon_healing_draught()
    sprites["icon_stamina_tonic"] = draw_icon_stamina_tonic()
    sprites["icon_grave_moss"] = draw_icon_grave_moss()
    sprites["icon_wolf_pelt"] = draw_icon_wolf_pelt()
    sprites["icon_corrupted_iron"] = draw_icon_corrupted_iron()
    sprites["icon_beast_hide"] = draw_icon_beast_hide()
    sprites["icon_wolf_fang"] = draw_icon_wolf_fang()
    sprites["icon_bandit_coin"] = draw_icon_bandit_coin()
    sprites["icon_archer_arrow"] = draw_icon_archer_arrow()
    sprites["icon_ghoul_essence"] = draw_icon_ghoul_essence()
    sprites["icon_swamp_heart"] = draw_icon_swamp_heart()
    sprites["icon_mireheart_relic"] = draw_icon_mireheart_relic()
    sprites["icon_bandit_ledger"] = draw_icon_bandit_ledger()
    sprites["icon_lantern_of_dawn"] = draw_icon_lantern_of_dawn()
    sprites["icon_brazier_wick"] = draw_icon_brazier_wick()
    sprites["icon_abbey_seal"] = draw_icon_abbey_seal()
    sprites["icon_gold"] = draw_icon_gold()
    sprites["icon_shattered_navigators_compass"] = draw_icon_shattered_navigators_compass()
    sprites["icon_blackwood_wolf_fang"] = draw_icon_blackwood_wolf_fang()
    sprites["icon_jar_of_mire_willo_the_wisp"] = draw_icon_jar_of_mire_willo_the_wisp()
    sprites["icon_executioners_iron_brand"] = draw_icon_executioners_iron_brand()

    # World props (128x128).
    sprites["world_campfire"] = draw_campfire()
    sprites["world_portal"] = draw_portal()
    sprites["loot_drop"] = draw_loot()
    sprites["npc_marker"] = draw_marker()

    # World hazards and interactables (128x128); the ZoneLoaderService keys resolve to real art (T13.3).
    sprites["prop_bear_trap"] = draw_bear_trap()
    sprites["prop_oil_barrel"] = draw_oil_barrel()
    sprites["prop_one_way_gate"] = draw_one_way_gate()
    sprites["prop_lore_tablet"] = draw_lore_tablet()
    sprites["prop_corpse_clue"] = draw_corpse_clue()
    sprites["prop_lore_altar"] = draw_lore_altar()
    sprites["prop_dread_totem"] = draw_prop_dread_totem()
    sprites["prop_merchant_stall"] = draw_merchant_stall()
    sprites["prop_alchemy_table"] = draw_alchemy_table()
    sprites["prop_guard_post"] = draw_guard_post()

    # Ground scatter and tactical cover props (T15.5).
    sprites["decor_camp_cobbles"] = draw_decor_camp_cobbles()
    sprites["decor_woods_roots"] = draw_decor_woods_roots()
    sprites["decor_swamp_bones"] = draw_decor_swamp_bones()
    sprites["prop_supply_crates"] = draw_prop_supply_crates()
    sprites["prop_gnarled_tree"] = draw_prop_gnarled_tree()
    sprites["prop_ruined_pillar"] = draw_prop_ruined_pillar()

    # Walls (128x128).
    sprites["world_wall"] = draw_wall("world")
    sprites["wall_camp"] = draw_wall("camp")
    sprites["wall_woods"] = draw_wall("woods")
    sprites["wall_swamp"] = draw_wall("swamp")

    # Seamless muted low-contrast floor tiles (128x128).
    sprites["zone_camp_ground"] = draw_ground(
        (0x3F, 0x3C, 0x32), seed=11, amplitude=0.11, speckle=(0x4C, 0x48, 0x3C), speckle_count=56, feature="camp"
    )
    sprites["zone_woods_ground"] = draw_ground(
        (0x2C, 0x37, 0x2D), seed=23, amplitude=0.10, speckle=(0x3B, 0x47, 0x37), speckle_count=64, feature="woods"
    )
    sprites["zone_swamp_ground"] = draw_ground(
        (0x2E, 0x38, 0x33), seed=37, amplitude=0.11, speckle=(0x3B, 0x48, 0x42), speckle_count=70, feature="swamp"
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


def _bgm_explore(length: int) -> list[float]:
    """Explore music layer (T24.2): a slow D-minor wandering fifth motif over a warm hollow camp drone."""
    rng = random.Random(0xE701)
    buffer = [0.0] * length
    motif = (73, 98, 87, 65)  # D2, A2, F2, C2: one recognizable open-fifth turn
    note_span = AMBIENT_SECONDS / 16.0

    for index in range(length):
        time = index / AMBIENT_RATE
        drone = (
            math.sin(TAU * 36.0 * time) * 0.05
            + math.sin(TAU * 55.0 * time + 0.5) * 0.04
            + math.sin(TAU * 73.0 * time + 1.4) * 0.02
        ) * (0.75 + 0.25 * math.sin(TAU * (2.0 / AMBIENT_SECONDS) * time))
        step = int(time / note_span) % len(motif)
        progress = (time / note_span) % 1.0
        note = math.sin(TAU * motif[step] * time) * math.sin(math.pi * progress) ** 1.4 * 0.06
        breath = math.sin(TAU * (3.0 / AMBIENT_SECONDS) * time + 0.8) * 0.008
        buffer[index] = drone + note + breath

    # Distant embers so the loop still breathes when the motif rests.
    for _ in range(10):
        start = rng.randrange(0, length)
        _add_burst(
            buffer,
            start,
            _crackle(rng.randrange(260, 620), rng, 420.0, 1400.0, rng.uniform(0.02, 0.05)),
            wrap=True,
        )

    return buffer


def _bgm_combat(length: int) -> list[float]:
    """Combat music layer (T24.2): a driving low A1 ostinato with a muffled war-drum pulse."""
    buffer = [0.0] * length
    motif = (55, 55, 65, 55, 49, 55, 73, 65)  # A1 A1 C2 A1 G1 A1 D2 C2
    step_span = AMBIENT_SECONDS / 32.0
    beat_span = AMBIENT_SECONDS / 16.0

    for index in range(length):
        time = index / AMBIENT_RATE
        step = int(time / step_span) % len(motif)
        progress = (time / step_span) % 1.0
        ostinato = math.sin(TAU * motif[step] * time) * (0.35 + 0.65 * math.sin(math.pi * progress) ** 0.7) * 0.07
        ostinato += math.sin(TAU * motif[step] * 2.0 * time) * math.sin(math.pi * progress) ** 2.0 * 0.018
        beat = (time / beat_span) % 1.0
        thump = math.sin(TAU * 41.0 * time) * math.sin(math.pi * beat) ** 2.0 * 0.09
        drone = math.sin(TAU * 41.0 * time + 0.3) * 0.035 + math.sin(TAU * 82.0 * time + 1.1) * 0.015
        buffer[index] = ostinato + thump + drone

    return buffer


def _bgm_dread(length: int) -> list[float]:
    """Dread music layer (T24.2): slow tritone and semitone rub over a sinking low drone."""
    buffer = [0.0] * length
    motif = (49, 52, 46, 55, 49, 51, 44, 52)  # G1/Eb1/Bb1 rub, flat ninth ache
    note_span = AMBIENT_SECONDS / 8.0

    for index in range(length):
        time = index / AMBIENT_RATE
        drone = (
            math.sin(TAU * 37.0 * time) * 0.06
            + math.sin(TAU * 39.0 * time + 0.9) * 0.03
            + math.sin(TAU * 74.0 * time + 2.2) * 0.015
        ) * (0.7 + 0.3 * math.sin(TAU * (1.0 / AMBIENT_SECONDS) * time))
        step = int(time / note_span) % len(motif)
        progress = (time / note_span) % 1.0
        frequency = motif[step]
        swell = math.sin(math.pi * progress) ** 1.2 * 0.065
        note = (math.sin(TAU * frequency * time) + 0.4 * math.sin(TAU * (frequency + 1.0) * time)) * swell
        whisper = math.sin(TAU * 147.0 * time + 0.4) * 0.006 * (0.5 + 0.5 * math.sin(TAU * (4.0 / AMBIENT_SECONDS) * time))
        buffer[index] = drone + note + whisper

    return buffer


def _bgm_boss(length: int) -> list[float]:
    """Boss music layer (T24.2): a heavy low E1 stamp with a rising bell-tone answer."""
    buffer = [0.0] * length
    motif = (41, 41, 49, 41, 55, 41, 62, 37)  # E1 E1 G1 E1 A1 E1 B1 C#1
    step_span = AMBIENT_SECONDS / 16.0
    beat_span = AMBIENT_SECONDS / 8.0

    for index in range(length):
        time = index / AMBIENT_RATE
        step = int(time / step_span) % len(motif)
        progress = (time / step_span) % 1.0
        frequency = motif[step]
        stamp = math.sin(TAU * frequency * time) * (0.25 + 0.75 * math.sin(math.pi * progress) ** 0.5) * 0.085
        stamp += math.sin(TAU * frequency * 2.0 * time) * math.sin(math.pi * progress) ** 2.2 * 0.022
        beat = (time / beat_span) % 1.0
        pound = math.sin(TAU * 37.0 * time) * math.sin(math.pi * beat) ** 2.5 * 0.11
        drone = math.sin(TAU * 41.0 * time + 0.2) * 0.035 + math.sin(TAU * 61.5 * time + 1.7) * 0.012
        buffer[index] = stamp + pound + drone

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


def _sfx_lore_discover() -> list[float]:
    """Warm rising chime of a discovered bestiary clue or lore altar (T8.4)."""
    length = int(0.55 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        value = 0.0

        for partial, decay, offset in ((392.0, 4.5, 0.0), (587.0, 5.5, 0.06), (784.0, 6.5, 0.12), (1175.0, 8.0, 0.18)):
            local = time - offset

            if local > 0.0:
                value += math.sin(TAU * partial * local) * math.exp(-decay * local) * 0.14

        air = math.sin(TAU * 196.0 * time) * math.exp(-3.0 * time) * 0.05
        samples.append((value + air) * min(1.0, progress * 120.0))

    return samples


def _sfx_guard_clank() -> list[float]:
    """Metallic clank of a strike that hit a raised guard (T7.1b): short, bright and dry."""
    rng = random.Random(0xC1A4)
    length = int(0.30 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        value = 0.0

        for partial, decay in ((742.0, 26.0), (1493.0, 34.0), (2311.0, 42.0), (3187.0, 55.0)):
            value += math.sin(TAU * partial * time) * math.exp(-decay * time) * 0.14

        scrape = (rng.random() * 2.0 - 1.0) * math.exp(-90.0 * time) * 0.45
        body = math.sin(TAU * 148.0 * time) * math.exp(-30.0 * time) * 0.12
        samples.append((value + scrape + body) * min(1.0, progress * 1200.0))

    return samples


def _sfx_guard_break() -> list[float]:
    """Heavier shatter of a guard that broke open (T7.2): a low crack followed by a falling metallic ring."""
    rng = random.Random(0xB4EA)
    length = int(0.42 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        value = 0.0

        for partial, decay in ((318.0, 14.0), (587.0, 18.0), (941.0, 24.0), (1693.0, 30.0), (2741.0, 38.0)):
            value += math.sin(TAU * partial * time) * math.exp(-decay * time) * 0.16

        crack = (rng.random() * 2.0 - 1.0) * math.exp(-130.0 * time) * 0.7
        thud = math.sin(TAU * 96.0 * time) * math.exp(-22.0 * time) * 0.22
        samples.append((value + crack + thud) * min(1.0, progress * 1600.0))

    return samples


def _sfx_backstep() -> list[float]:
    """Crisp boot scrape of the grounded quick backstep (T7.2): a short dry shuffle."""
    rng = random.Random(0xB57E)
    length = int(0.22 * AUDIO_RATE)
    samples = []
    noise = 0.0

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        noise += 0.32 * ((rng.random() * 2.0 - 1.0) - noise)
        scrape = noise * math.exp(-32.0 * time) * math.sin(math.pi * progress) ** 0.5
        thump = math.sin(TAU * (168.0 - 60.0 * progress) * time) * math.exp(-42.0 * time) * 0.35
        samples.append((scrape * 1.6) + thump)

    return samples


def _sfx_telegraph_glint() -> list[float]:
    """Bright ping of the one-frame windup glint (T7.2): a clean high chime that fades in 0.15 s."""
    length = int(0.16 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        value = (
            math.sin(TAU * 2093.0 * time) * math.exp(-26.0 * time) * 0.3
            + math.sin(TAU * 3136.0 * time) * math.exp(-34.0 * time) * 0.18
            + math.sin(TAU * 4186.0 * time) * math.exp(-48.0 * time) * 0.1
        )
        samples.append(value)

    return samples


def _sfx_hit_light() -> list[float]:
    """Short dry impact of a light strike (T11.2)."""
    rng = random.Random(0x1A17)
    length = int(0.16 * AUDIO_RATE)
    samples = []
    noise = 0.0

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        noise += 0.45 * ((rng.random() * 2.0 - 1.0) - noise)
        crack = noise * math.exp(-48.0 * time) * 0.65
        body = math.sin(TAU * 164.0 * time) * math.exp(-36.0 * time) * 0.42
        click = math.sin(TAU * 1180.0 * time) * math.exp(-85.0 * time) * 0.2
        samples.append((crack + body + click) * min(1.0, progress * 1800.0))

    return samples


def _sfx_hit_heavy() -> list[float]:
    """Low, weighty impact of a heavy or critical strike (T11.2)."""
    rng = random.Random(0x4EAF)
    length = int(0.28 * AUDIO_RATE)
    samples = []
    noise = 0.0

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        noise += 0.24 * ((rng.random() * 2.0 - 1.0) - noise)
        crack = noise * math.exp(-30.0 * time) * 0.7
        body = math.sin(TAU * (92.0 - 26.0 * progress) * time) * math.exp(-20.0 * time) * 0.75
        ring = math.sin(TAU * 246.0 * time) * math.exp(-26.0 * time) * 0.22
        samples.append((crack + body + ring) * min(1.0, progress * 1400.0))

    return samples


def _sfx_block_thud() -> list[float]:
    """Dull wooden/heavy thud of a strike caught by a raised block (T11.2)."""
    rng = random.Random(0xB10C)
    length = int(0.2 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        thud = math.sin(TAU * (132.0 - 34.0 * progress) * time) * math.exp(-28.0 * time) * 0.7
        knock = (rng.random() * 2.0 - 1.0) * math.exp(-110.0 * time) * 0.35
        scrape = math.sin(TAU * 388.0 * time) * math.exp(-52.0 * time) * 0.12
        samples.append((thud + knock + scrape) * min(1.0, progress * 1200.0))

    return samples


def _sfx_backstab_critical() -> list[float]:
    """Sharp metallic sting with a low punch for backstab and critical hits (T11.2)."""
    rng = random.Random(0xC817)
    length = int(0.34 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        punch = math.sin(TAU * (104.0 - 32.0 * progress) * time) * math.exp(-22.0 * time) * 0.55
        sting = 0.0

        for partial, decay in ((784.0, 18.0), (1175.0, 22.0), (1760.0, 28.0), (2637.0, 36.0)):
            sting += math.sin(TAU * partial * time) * math.exp(-decay * time) * 0.12

        slit = (rng.random() * 2.0 - 1.0) * math.exp(-95.0 * time) * 0.42
        samples.append((punch + sting + slit) * min(1.0, progress * 1500.0))

    return samples


def _sfx_dodge() -> list[float]:
    """Quick cloth-and-boot swish of a class dodge (T11.2)."""
    rng = random.Random(0xD06E)
    length = int(0.2 * AUDIO_RATE)
    samples = []
    low = 0.0

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        cutoff = 0.08 + 0.42 * math.sin(math.pi * progress)
        low += cutoff * ((rng.random() * 2.0 - 1.0) - low)
        swish = low * math.sin(math.pi * progress) ** 1.2
        step = math.sin(TAU * (150.0 - 45.0 * progress) * time) * math.exp(-36.0 * time) * 0.24
        samples.append((swish * 1.35 + step) * min(1.0, progress * 900.0))

    return samples


def _sfx_enemy_attack_windup() -> list[float]:
    """Rising low warning growl of an enemy attack windup (T11.2)."""
    length = int(0.3 * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        swell = progress ** 1.6 * (1.0 - progress ** 6.0)
        growl = (
            math.sin(TAU * (78.0 + 42.0 * progress) * time) * 0.42
            + math.sin(TAU * (156.0 + 84.0 * progress) * time) * 0.18
            + math.sin(TAU * (234.0 + 126.0 * progress) * time) * 0.08
        )
        samples.append(growl * swell)

    return samples


def _soft_footstep_noise(rng: random.Random, length: int, cutoff: float, brown_mix: float) -> list[float]:
    """Low-pass filtered brown/pink noise bed for soft organic footsteps (T10.3)."""
    white = []
    brown = []
    integrator = 0.0

    for _ in range(length):
        sample = (rng.random() * 2.0) - 1.0
        white.append(sample)
        integrator = (integrator * 0.996) + (sample * 0.08)
        brown.append(integrator * 0.35)

    alpha = 1.0 - math.exp(-TAU * cutoff / AUDIO_RATE)
    filtered = []
    low_a = 0.0
    low_b = 0.0

    for index in range(length):
        mixed = (white[index] * (1.0 - brown_mix)) + (brown[index] * brown_mix)
        low_a += alpha * (mixed - low_a)
        low_b += alpha * (low_a - low_b)
        filtered.append(low_b)

    peak = max(1e-9, max(abs(value) for value in filtered))
    return [value / peak for value in filtered]


def _soft_footstep_envelope(time: float, length_seconds: float, attack: float, decay: float) -> float:
    attack_gain = min(1.0, time / attack)
    release = min(1.0, (length_seconds - time) / 0.012)
    return attack_gain * math.exp(-decay * time) * max(0.0, release)


def _sfx_step_camp() -> list[float]:
    """Soft packed-dirt thud on the camp ground (T10.3): low filtered noise, no metallic ping."""
    rng = random.Random(0x57C0)
    length = int(0.095 * AUDIO_RATE)
    duration = length / AUDIO_RATE
    texture = _soft_footstep_noise(rng, length, cutoff=320.0, brown_mix=0.72)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        envelope = _soft_footstep_envelope(time, duration, attack=0.006, decay=30.0)
        body = math.sin(TAU * (92.0 - 24.0 * progress) * time) * math.exp(-44.0 * time) * 0.34
        samples.append(((texture[index] * 0.72) + body) * envelope)

    return samples


def _sfx_step_woods() -> list[float]:
    """Dry leaf crunch on the forest floor (T10.3): soft low rustle with a muted body."""
    rng = random.Random(0x570D)
    length = int(0.105 * AUDIO_RATE)
    duration = length / AUDIO_RATE
    texture = _soft_footstep_noise(rng, length, cutoff=400.0, brown_mix=0.55)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        envelope = _soft_footstep_envelope(time, duration, attack=0.005, decay=32.0)
        flutter = 0.78 + (0.22 * math.sin(TAU * 86.0 * time + 0.7))
        body = math.sin(TAU * 68.0 * time) * math.exp(-38.0 * time) * 0.30
        samples.append(((texture[index] * flutter * 0.68) + body) * envelope)

    return samples


def _sfx_step_swamp() -> list[float]:
    """Wet mud squelch in the mire (T10.3): slow low squelch with no rising bubble tone."""
    rng = random.Random(0x57A5)
    length = int(0.110 * AUDIO_RATE)
    duration = length / AUDIO_RATE
    texture = _soft_footstep_noise(rng, length, cutoff=280.0, brown_mix=0.82)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        envelope = _soft_footstep_envelope(time, duration, attack=0.008, decay=26.0)
        squelch = 0.70 + (0.30 * math.sin(TAU * (104.0 - 38.0 * progress) * time))
        body = math.sin(TAU * (58.0 + 10.0 * progress) * time) * math.exp(-34.0 * time) * 0.26
        samples.append(((texture[index] * squelch * 0.74) + body) * envelope)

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


def _sfx_dread_pulse() -> list[float]:
    """Seamless 0.95 s heartbeat + whisper loop layered under high Dread (T21.2).

    Every layer repeats exactly once per loop (or uses whole cycles over the loop), so the
    wrap from the last sample back to the first is continuous with no click. The first
    thump starts at sample 0 so the loop begins with sound.
    """
    duration = 0.95
    length = int(duration * AUDIO_RATE)
    samples = []

    for index in range(length):
        time = index / AUDIO_RATE
        beat = time % duration
        thump = 0.0

        for center, freq, amp, decay in (
            (0.0, 64.0, 0.80, 16.0),
            (0.19, 51.0, 0.55, 18.0),
        ):
            dt = beat - center

            if dt >= 0.0:
                thump += (
                    math.sin(TAU * freq * dt) * math.exp(-decay * dt) * amp
                    + math.sin(TAU * freq * 2.0 * dt) * math.exp(-decay * 1.6 * dt) * amp * 0.2
                )

        whisper_env = 0.5 - (0.5 * math.cos(TAU * time / duration))
        whisper = (
            math.sin(TAU * (108.0 / duration) * time) * 0.05
            + math.sin(TAU * (161.0 / duration) * time + 0.7) * 0.035
            + math.sin(TAU * (216.0 / duration) * time) * 0.02
        ) * whisper_env
        samples.append(thump + whisper)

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


def _sfx_phantom_whisper() -> list[float]:
    length = int(0.9 * AUDIO_RATE)
    samples = []
    rng = random.Random(0x7A11)

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        vibrato = 1.0 + (0.03 * math.sin(TAU * 5.5 * time))
        whisper = (
            math.sin(TAU * 320.0 * time * vibrato) * 0.18
            + math.sin(TAU * 487.0 * time) * 0.10
            + math.sin(TAU * 641.0 * time) * 0.05
        )
        breath = (rng.random() * 2.0 - 1.0) * 0.12
        envelope = min(1.0, progress * 8.0) * (1.0 - progress) ** 1.4
        samples.append((whisper + breath) * envelope)

    return samples


def _sfx_phantom_footstep() -> list[float]:
    length = int(0.42 * AUDIO_RATE)
    samples = []
    rng = random.Random(0xF007)

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        thud = math.sin(TAU * 96.0 * time) * math.exp(-9.0 * time) * 0.5
        scrape = (rng.random() * 2.0 - 1.0) * math.exp(-14.0 * time) * 0.18
        envelope = min(1.0, progress * 60.0)
        samples.append((thud + scrape) * envelope)

    return samples


def _sfx_phantom_breath() -> list[float]:
    length = int(0.75 * AUDIO_RATE)
    samples = []
    rng = random.Random(0xB4EA)

    for index in range(length):
        time = index / AUDIO_RATE
        progress = index / length
        rasp = (rng.random() * 2.0 - 1.0) * (0.16 + (0.10 * math.sin(TAU * 3.0 * time)))
        tone = math.sin(TAU * 148.0 * time) * 0.10
        envelope = min(1.0, progress * 6.0) * (1.0 - progress) ** 0.8
        samples.append((rasp + tone) * envelope)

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
        "sfx_hit_light": _sfx_hit_light,
        "sfx_hit_heavy": _sfx_hit_heavy,
        "sfx_block_thud": _sfx_block_thud,
        "sfx_backstab_critical": _sfx_backstab_critical,
        "sfx_dodge": _sfx_dodge,
        "sfx_enemy_attack_windup": _sfx_enemy_attack_windup,
        "sfx_guard_clank": _sfx_guard_clank,
        "sfx_guard_break": _sfx_guard_break,
        "sfx_backstep": _sfx_backstep,
        "sfx_telegraph_glint": _sfx_telegraph_glint,
        "sfx_step_camp": _sfx_step_camp,
        "sfx_step_woods": _sfx_step_woods,
        "sfx_step_swamp": _sfx_step_swamp,
        "sfx_entity_die": _sfx_entity_die,
        "sfx_item_pickup": _sfx_item_pickup,
        "sfx_bow_shoot": _sfx_bow_shoot,
        "sfx_lantern_toggle": _sfx_lantern_toggle,
        "sfx_portal_enter": _sfx_portal_enter,
        "sfx_dread_pulse": _sfx_dread_pulse,
        "sfx_dread_rattled": _sfx_dread_rattled,
        "sfx_dread_terrified": _sfx_dread_terrified,
        "sfx_phantom_whisper": _sfx_phantom_whisper,
        "sfx_phantom_footstep": _sfx_phantom_footstep,
        "sfx_phantom_breath": _sfx_phantom_breath,
        "sfx_lore_discover": _sfx_lore_discover,
    }

    for name, factory in effects.items():
        # Footsteps sit subtly beneath ambience at -14 dBFS instead of competing with combat cues (T10.3).
        # _write_wav normalizes its reference peak to 0.89 (about -1 dBFS), so -13 dB of extra gain lands at -14 dBFS.
        gain_db = -13.0 if name.startswith("sfx_step_") else (-6.0 if name == "sfx_dread_pulse" else 0.0)
        _write_wav(AUDIO_DIR / f"{name}.wav", factory(), AUDIO_RATE, gain_db=gain_db)

    length = int(AMBIENT_SECONDS * AMBIENT_RATE)

    with tempfile.TemporaryDirectory(prefix="vaelmoor-audio-") as directory:
        work = Path(directory)
        _encode_ambient("ambient_camp", _ambient_camp(length), work)
        _encode_ambient("ambient_woods", _ambient_woods(length), work)
        _encode_ambient("ambient_swamp", _ambient_swamp(length), work)
        _encode_ambient("bgm_ash_swamp", _ambient_bgm_swamp(length), work)
        _encode_ambient("bgm_explore", _bgm_explore(length), work)
        _encode_ambient("bgm_combat", _bgm_combat(length), work)
        _encode_ambient("bgm_dread", _bgm_dread(length), work)
        _encode_ambient("bgm_boss", _bgm_boss(length), work)


# ---------------------------------------------------------------------------
# Color-coded zone layout maps
# ---------------------------------------------------------------------------

_CHARRED_ABBEY_ASCII = (
    "######################################",
    "#....................................#",
    "#..#..............................#..#",
    "#..#..............................#..#",
    "#..#........r.......r.............#..#",
    "#..#..............................#..#",
    "#.....##.....##.....##.....##........#",
    "#.....##.....##.....##.....##........#",
    "#........................r...........#",
    "#..............o......o..............#",
    "#......r......................r......#",
    "#.................r..................#",
    "#.........##.............##..........#",
    "#.......o.##.............##..o.......#",
    "#................................w..p#",
    "#..........r..............r..........#",
    "#....................................#",
    "#.........##....o....o...##..........#",
    "#.........##.............##..........#",
    "#..................r.................#",
    "#.......r....................r.......#",
    "#....................................#",
    "#.....##.....##.....##.....##........#",
    "#.....##.....##.....##.....##........#",
    "#..#............o.....o...........#..#",
    "#..#..........r.........r.........#..#",
    "#..#..............................#..#",
    "#..#...............b..............#..#",
    "#..................p.................#",
    "######################################",
)


def build_charred_abbey_map() -> list[list[tuple[int, int, int, int]]]:
    """Builds the 38x30 Charred Abbey layout PNG (T19.1) from the authored marker grid."""
    colors = {
        "#": (0, 0, 0, 255),
        ".": (88, 74, 70, 255),
        "r": (220, 32, 32, 255),
        "b": (40, 80, 255, 255),
        "p": (0, 220, 220, 255),
        "o": (230, 128, 48, 255),
        "w": (255, 255, 255, 255),
    }
    return [[colors[cell] for cell in row] for row in _CHARRED_ABBEY_ASCII]


_BLACKMIRE_BASTION_ASCII = (
    "########################################",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#.............r.....r....r.............#",
    "#.....###......................###.....#",
    "#.....###......................###.....#",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#.....r........##...r..##........r.....#",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#.........##................##.........#",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#......................................#",
    "#.........r..................r.........#",
    "#..............##......##..............#",
    "#...................r..................#",
    "#......................................#",
    "#.....###......................###.....#",
    "#.....###......................###.....#",
    "#......................................#",
    "#......................................#",
    "#.....r..........................r.....#",
    "#...................b..................#",
    "#...................p..................#",
    "########################################",
)


_TRIAL_ARENA_ASCII = (
    "########################",
    "#......................#",
    "#......................#",
    "#....##..........##....#",
    "#....##..........##....#",
    "#......................#",
    "#......................#",
    "#......................#",
    "#......................#",
    "#......................#",
    "#......................#",
    "#......................#",
    "#....##..........##....#",
    "#....##..........##....#",
    "#......................#",
    "#..........b...........#",
    "#......................#",
    "########################",
)


def build_trial_arena_map() -> list[list[tuple[int, int, int, int]]]:
    """Builds the 24x18 Trial of Ash arena layout PNG (T21.3): one ring, four pillars, no portals."""
    colors = {
        "#": (0, 0, 0, 255),
        ".": (72, 66, 58, 255),
        "b": (40, 80, 255, 255),
    }
    return [[colors[cell] for cell in row] for row in _TRIAL_ARENA_ASCII]


def build_blackmire_bastion_map() -> list[list[tuple[int, int, int, int]]]:
    """Builds the 40x32 Blackmire Bastion final fortress layout PNG (T19.2)."""
    colors = {
        "#": (0, 0, 0, 255),
        ".": (66, 72, 64, 255),
        "r": (220, 32, 32, 255),
        "b": (40, 80, 255, 255),
        "p": (0, 220, 220, 255),
        "o": (230, 128, 48, 255),
        "w": (255, 255, 255, 255),
    }
    return [[colors[cell] for cell in row] for row in _BLACKMIRE_BASTION_ASCII]


# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------


def main() -> int:
    output_dir = SPRITE_DIR
    if "--sprites-dir" in sys.argv:
        index = sys.argv.index("--sprites-dir")
        if index + 1 >= len(sys.argv):
            print("--sprites-dir requires a path argument", file=sys.stderr)
            return 2
        output_dir = Path(sys.argv[index + 1]).resolve()

    output_dir.mkdir(parents=True, exist_ok=True)
    write_png(MAP_DIR / "charred_abbey.png", build_charred_abbey_map())
    write_png(MAP_DIR / "blackmire_bastion.png", build_blackmire_bastion_map())
    write_png(MAP_DIR / "trial_arena.png", build_trial_arena_map())
    sprites = build_sprites()

    for name, canvas in sprites.items():
        if name.startswith("floor_") or name.endswith("_ground"):
            validate_floor_seams(name, canvas)

        write_png(output_dir / f"{name}.png", canvas.rows())

        box = canvas.bbox()

        if box is not None:
            left, top, right, bottom = box
            print(f"{name:24s} {canvas.width}x{canvas.height} bbox x{left}-{right} y{top}-{bottom}")

    # Optional human-readable contact sheet for quick art review.
    if "--contact-sheet" in sys.argv:
        cell = STANDARD_SIZE
        columns = 5
        rows = (len(sprites) + columns - 1) // columns
        sheet = [[(0x14, 0x12, 0x18, 255)] * (columns * cell) for _ in range(rows * cell)]

        for index, canvas in enumerate(sprites.values()):
            origin_x = (index % columns) * cell
            origin_y = (index // columns) * cell
            pixels = canvas.rows()
            step = max(1, canvas.size // cell)
            draw_dim = min(cell, canvas.size)
            pad = (cell - draw_dim) // 2

            for y in range(draw_dim):
                for x in range(draw_dim):
                    pixel = pixels[y * step][x * step]

                    if pixel[3] > 0:
                        sheet[origin_y + pad + y][origin_x + pad + x] = pixel

        write_png(REPO_ROOT / "art_contact_sheet.png", sheet)
        print("wrote art_contact_sheet.png")

    if "--skip-audio" not in sys.argv:
        if shutil.which("ffmpeg") is None:
            print("ffmpeg is required to encode Ogg Vorbis ambience", file=sys.stderr)
            return 1

        build_audio()

    print(f"Generated {len(sprites)} sprites and 35 audio assets.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
