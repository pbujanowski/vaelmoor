#!/usr/bin/env python3
"""Deterministic external-asset ingestion for Vaelmoor (T11.1).

Scans ``src/Vaelmoor/Content/Raw/Incoming`` for PNG/JPEG sprites and WAV
audio whose basenames resolve to keys in ``Data/Assets/manifest.json``,
applies the Vaelmoor palette/chroma-key/size rules and writes the processed
assets under ``src/Vaelmoor/Content/Raw``.  Only the Python standard library
and ``ffmpeg`` are required.

Run from the repository root:

    python3 tools/art_pipeline/ingest_assets.py

Use ``--repo-root`` to point the same pipeline at a fixture tree.
"""

from __future__ import annotations

import argparse
import io
import json
import math
import shutil
import struct
import subprocess
import sys
import wave
import zlib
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
CHROMA_DISTANCE = 45.0
TARGET_SIZE = 128
BOSS_SIZE = 256
GEAR_SIZE = 64
AUDIO_RATE = 44100
SILENCE_DBFS = -45.0
SFX_PEAK_DBFS = -3.0
SOFT_PEAK_DBFS = -14.0
# Full-bleed ground tiles must stay muted and low-contrast so actors read clearly (AssetIntegrityTests).
FLOOR_MAX_LUMINANCE = 81.0


class IngestError(Exception):
    """A user-facing ingestion failure."""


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


def expected_sprite_size(key: str) -> int:
    if key.startswith("boss_"):
        return BOSS_SIZE

    if key.startswith("wpn_") or key.startswith("shd_"):
        return GEAR_SIZE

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


def is_floor_key(key: str) -> bool:
    return key.startswith("floor_") or key.endswith("_ground")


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


def encode_png(size: int, pixels: list[tuple[int, int, int, int]]) -> bytes:
    raw = bytearray()

    for y in range(size):
        raw.append(0)
        row = y * size

        for x in range(size):
            r, g, b, a = pixels[row + x]
            raw.extend((r, g, b, a))

    header = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)

    return (
        b"\x89PNG\r\n\x1a\n"
        + _png_chunk(b"IHDR", header)
        + _png_chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + _png_chunk(b"IEND", b"")
    )


def process_image(
    key: str,
    source: Path,
    palette: list[tuple[int, int, int]],
) -> bytes:
    data = source.read_bytes()
    width, height = parse_image_size(source, data)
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

    key_r = float(CHROMA_KEY[0])
    key_g = float(CHROMA_KEY[1])
    key_b = float(CHROMA_KEY[2])
    active_palette = select_palette(key, palette)

    processed: list[tuple[int, int, int, int]] = []

    for offset in range(0, len(decoded), 4):
        r = decoded[offset]
        g = decoded[offset + 1]
        b = decoded[offset + 2]
        a = decoded[offset + 3]

        if a == 0:
            processed.append((0, 0, 0, 0))
            continue

        dr = r - key_r
        dg = g - key_g
        db = b - key_b

        if (dr * dr) + (dg * dg) + (db * db) <= CHROMA_DISTANCE * CHROMA_DISTANCE:
            processed.append((0, 0, 0, 0))
            continue

        mapped = nearest_palette_color((r, g, b), active_palette)
        processed.append((mapped[0], mapped[1], mapped[2], 255))

    target = expected_sprite_size(key)
    resized: list[tuple[int, int, int, int]] = [(0, 0, 0, 0)] * (target * target)

    for y in range(target):
        source_y = min(height - 1, int((y + 0.5) * height / target))
        source_row = source_y * width

        for x in range(target):
            source_x = min(width - 1, int((x + 0.5) * width / target))
            resized[(y * target) + x] = processed[source_row + source_x]

    return encode_png(target, resized)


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


def collect_inputs(
    incoming: Path,
    manifest: dict[str, str],
) -> list[tuple[Path, str, str]]:
    if not incoming.exists():
        return []

    if not incoming.is_dir():
        raise IngestError(f"Incoming path '{incoming}' is not a directory.")

    files = sorted(
        (path for path in incoming.iterdir() if path.is_file() and path.name not in IGNORED_NAMES),
        key=lambda path: path.name.lower(),
    )

    resolved: list[tuple[Path, str, str]] = []
    seen: dict[str, Path] = {}

    for path in files:
        key = resolve_key(path.name, manifest)

        if key in seen:
            raise IngestError(
                f"Ambiguous incoming assets: '{seen[key].name}' and '{path.name}' both map to manifest key '{key}'."
            )

        seen[key] = path
        resolved.append((path, key, manifest[key]))

    return resolved


def ingest(repo_root: Path) -> int:
    if shutil.which("ffmpeg") is None:
        raise IngestError("ffmpeg is required to decode incoming images and audio.")

    palette = load_palette(repo_root / PALETTE_RELATIVE)
    manifest = load_manifest(repo_root / MANIFEST_RELATIVE)
    raw_root = (repo_root / RAW_CONTENT_RELATIVE).resolve()
    incoming = repo_root / INCOMING_RELATIVE
    inputs = collect_inputs(incoming, manifest)

    if not inputs:
        print("No incoming assets to ingest.")
        return 0

    outputs: list[tuple[Path, Path, str, bytes]] = []

    for source, key, relative_target in inputs:
        target = (raw_root / relative_target).resolve()

        if raw_root not in target.parents:
            raise IngestError(f"Manifest path for '{key}' escapes the raw content directory: '{relative_target}'.")

        suffix = source.suffix.lower()

        if suffix in IMAGE_EXTENSIONS:
            payload = process_image(key, source, palette)
        else:
            payload = process_audio(key, source)

        outputs.append((source, target, key, payload))

    # Nothing is written or removed until every input has been validated and processed.
    for source, target, key, payload in outputs:
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(payload)
        print(f"Ingested {source.name} -> {key} ({target.relative_to(raw_root).as_posix()}, {len(payload)} bytes)")

    for source, _, _, _ in outputs:
        source.unlink()

    print(f"Ingested {len(outputs)} asset(s); processed inputs removed from Incoming.")
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Ingest external Vaelmoor sprites and audio.")
    parser.add_argument(
        "--repo-root",
        type=Path,
        default=REPO_ROOT,
        help="Repository root containing docs/ and src/ (defaults to this script's repository).",
    )
    args = parser.parse_args(argv)

    try:
        return ingest(args.repo_root.resolve())
    except IngestError as error:
        print(f"ingest_assets: error: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
