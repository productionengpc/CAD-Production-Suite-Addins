"""Pure-Python 32-bit RGBA PNG icon generator for Autodesk Fusion ribbon buttons (zero external dependencies)."""
from __future__ import annotations
import os
import struct
import zlib
from typing import Dict, Tuple


def _png_chunk(chunk_type: bytes, data: bytes) -> bytes:
    crc = zlib.crc32(chunk_type + data) & 0xFFFFFFFF
    return struct.pack(">I", len(data)) + chunk_type + data + struct.pack(">I", crc)


def _write_rgba_png(path: str, width: int, height: int, pixels: bytearray) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)
        raw.extend(pixels[y * stride : (y + 1) * stride])
    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + _png_chunk(b"IHDR", ihdr) + _png_chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + _png_chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def _make_badge_png(path: str, size: int, bg: Tuple[int, int, int], accent: Tuple[int, int, int], glyph: str) -> None:
    px = bytearray(size * size * 4)
    r_corner = max(2, size // 6)
    pad = max(1, size // 16)

    for y in range(size):
        for x in range(size):
            inside = pad <= x < size - pad and pad <= y < size - pad
            if inside:
                # Rounded corners
                lx = x - pad
                rx = (size - pad - 1) - x
                ty = y - pad
                by = (size - pad - 1) - y
                cx = min(lx, rx)
                cy = min(ty, by)
                if cx < r_corner and cy < r_corner:
                    dx = r_corner - cx
                    dy = r_corner - cy
                    if dx * dx + dy * dy > r_corner * r_corner:
                        inside = False
            if not inside:
                continue

            is_border = (x == pad or x == size - pad - 1 or y == pad or y == size - pad - 1)
            is_top_bar = y < pad + max(3, size // 4)
            col = (15, 23, 42) if is_border else (accent if is_top_bar else bg)

            # Simple crisp center emblem stripes / crosshair / box
            nx = (x - size / 2.0) / (size / 2.0)
            ny = (y - size / 2.0) / (size / 2.0)
            emblem = False
            if glyph == "dxf":
                emblem = (abs(nx) < 0.08 and abs(ny) < 0.55) or (abs(ny) < 0.08 and abs(nx) < 0.45)
            elif glyph == "check":
                emblem = (-0.42 <= nx <= -0.05 and abs((ny - 0.1) - (nx + 0.25)) < 0.13) or (
                    -0.05 <= nx <= 0.48 and abs((ny + 0.05) + (nx - 0.2) * 0.9) < 0.13
                )
            elif glyph == "wheel":
                d2 = nx * nx + ny * ny
                emblem = (0.14 < d2 < 0.36) and (abs(nx) < 0.09 or abs(ny) < 0.09 or abs(abs(nx) - abs(ny)) < 0.09)
            elif glyph == "grid":
                emblem = (abs(nx) < 0.55 and abs(ny) < 0.48) and (abs(nx) < 0.07 or abs(ny) < 0.07 or abs(abs(ny) - 0.32) < 0.06)
            else:
                emblem = abs(nx) < 0.42 and abs(ny - 0.12) < 0.12

            if emblem and not is_border and not is_top_bar:
                col = (255, 255, 255)

            idx = (y * size + x) * 4
            px[idx] = col[0]
            px[idx + 1] = col[1]
            px[idx + 2] = col[2]
            px[idx + 3] = 255

    _write_rgba_png(path, size, size, px)


ICON_SPECS: Dict[str, Tuple[Tuple[int, int, int], Tuple[int, int, int], str]] = {
    "dxf":        ((37, 99, 235),   (29, 78, 216),   "dxf"),
    "batch_dxf":  ((16, 185, 129),  (5, 150, 105),   "dxf"),
    "etch":       ((71, 85, 105),   (220, 38, 38),   "dxf"),
    "bend":       ((234, 88, 12),   (194, 65, 12),   "box"),
    "dfm":        ((22, 163, 74),   (21, 128, 61),   "check"),
    "pem":        ((14, 165, 233),  (3, 105, 161),   "wheel"),
    "props":      ((59, 130, 246),  (30, 64, 175),   "grid"),
    "eco":        ((245, 158, 11),  (180, 83, 9),    "check"),
    "bom":        ((13, 148, 136),  (15, 118, 110),  "grid"),
    "nest":       ((139, 92, 246),  (109, 40, 217),  "grid"),
    "kit":        ((100, 116, 139), (234, 88, 12),   "box"),
    "brake":      ((217, 119, 6),   (146, 64, 14),   "box"),
    "traveler":   ((37, 99, 235),   (30, 58, 138),   "grid"),
    "packing":    ((180, 120, 48),  (120, 74, 22),   "wheel"),
    "release":    ((21, 128, 61),   (27, 54, 93),    "check"),
    "gestures":   ((2, 132, 199),   (15, 23, 42),    "wheel"),
    "group_thk":  ((8, 145, 178),   (14, 116, 144),  "grid"),
    "step":       ((37, 99, 235),   (30, 64, 175),   "box"),
    "settings":   ((71, 85, 105),   (30, 41, 59),    "wheel"),
}


def ensure_all_icons(resources_root: str) -> None:
    """Generates 16x16.png and 32x32.png folders required by Fusion CommandDefinitions."""
    for name, (bg, accent, glyph) in ICON_SPECS.items():
        folder = os.path.join(resources_root, name)
        p16 = os.path.join(folder, "16x16.png")
        p32 = os.path.join(folder, "32x32.png")
        if not os.path.exists(p16):
            _make_badge_png(p16, 16, bg, accent, glyph)
        if not os.path.exists(p32):
            _make_badge_png(p32, 32, bg, accent, glyph)
