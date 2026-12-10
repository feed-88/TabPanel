"""Generates the launcher icon PNGs (pure standard library). Run: python make_icon.py"""
import os
import struct
import zlib

SIZES = {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144}
BG = (11, 15, 20)
CARD = (28, 38, 52)
BARS = [((88, 166, 255), 0.45), ((63, 185, 80), 0.75), ((210, 153, 34), 0.58), ((247, 120, 186), 0.9)]
SS = 4  # supersampling


def inside_round_rect(x, y, x0, y0, x1, y1, r):
    if x < x0 or x > x1 or y < y0 or y > y1:
        return False
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def pixel(u, v):
    """u,v in 0..1 -> (r,g,b,a) of the icon design, or None for transparent."""
    if not inside_round_rect(u, v, 0.02, 0.02, 0.98, 0.98, 0.22):
        return None
    col = CARD if inside_round_rect(u, v, 0.12, 0.14, 0.88, 0.86, 0.10) else BG
    if inside_round_rect(u, v, 0.12, 0.14, 0.88, 0.86, 0.10):
        col = BG
        base, bw, gap, left = 0.78, 0.115, 0.045, 0.20
        for i, (c, h) in enumerate(BARS):
            x0 = left + i * (bw + gap)
            if inside_round_rect(u, v, x0, base - h * 0.55, x0 + bw, base, 0.03):
                return c + (255,)
        return col + (255,)
    return CARD + (255,)


def render(n):
    rows = []
    for y in range(n):
        row = bytearray([0])
        for x in range(n):
            acc = [0, 0, 0, 0]
            for sy in range(SS):
                for sx in range(SS):
                    p = pixel((x + (sx + 0.5) / SS) / n, (y + (sy + 0.5) / SS) / n)
                    if p:
                        acc[0] += p[0]; acc[1] += p[1]; acc[2] += p[2]; acc[3] += 255
            cnt = SS * SS
            a = acc[3] // cnt
            if acc[3]:
                row += bytes([acc[0] * 255 // acc[3], acc[1] * 255 // acc[3], acc[2] * 255 // acc[3], a])
            else:
                row += bytes([0, 0, 0, 0])
        rows.append(bytes(row))
    return rows


def png(n, rows):
    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", n, n, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(b"".join(rows), 9)) + chunk(b"IEND", b""))


here = os.path.dirname(os.path.abspath(__file__))
for dens, n in SIZES.items():
    d = os.path.join(here, "res", "mipmap-" + dens)
    os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, "ic_launcher.png"), "wb") as f:
        f.write(png(n, render(n)))
    print(dens, n)
