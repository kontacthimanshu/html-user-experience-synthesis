"""Generates assets/photo.png for the desktop-mixed golden (tasks.md T057).

A deterministic, photograph-like landscape (sky gradient, sun, layered hills, value-noise texture and film grain), so
the golden has a genuinely photographic region without depending on a downloaded picture. Pure standard library: zlib
and struct write the PNG. Re-running it reproduces the committed file byte for byte.

    python tests/golden/synthetic/desktop-mixed/assets/make-photo.py
"""
import math
import os
import struct
import zlib

WIDTH, HEIGHT, SEED = 360, 240, 20261005


class Rng:
    """A 64-bit LCG: fixed constants, so every platform draws the same numbers."""

    def __init__(self, seed):
        self.state = seed & 0xFFFFFFFFFFFFFFFF

    def next(self):
        self.state = (self.state * 6364136223846793005 + 1442695040888963407) & 0xFFFFFFFFFFFFFFFF
        return (self.state >> 33) / float(1 << 31)


def value_noise(rng, cells_x, cells_y):
    """Smooth noise on a cells grid, sampled with smoothstep interpolation."""
    grid = [[rng.next() for _ in range(cells_x + 2)] for _ in range(cells_y + 2)]

    def sample(u, v):
        x, y = u * cells_x, v * cells_y
        x0, y0 = int(x), int(y)
        fx, fy = x - x0, y - y0
        sx, sy = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy)
        top = grid[y0][x0] * (1 - sx) + grid[y0][x0 + 1] * sx
        bottom = grid[y0 + 1][x0] * (1 - sx) + grid[y0 + 1][x0 + 1] * sx
        return top * (1 - sy) + bottom * sy

    return sample


def mix(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(3))


def main():
    rng = Rng(SEED)
    clouds = [value_noise(rng, 6, 3), value_noise(rng, 14, 7)]
    ridge = [value_noise(rng, 5, 1), value_noise(rng, 11, 1), value_noise(rng, 23, 1)]
    texture = value_noise(rng, 48, 32)

    rows = bytearray()
    for y in range(HEIGHT):
        rows.append(0)  # PNG filter: none
        v = y / (HEIGHT - 1)
        for x in range(WIDTH):
            u = x / (WIDTH - 1)
            # Sky: a gradient with soft clouds and a sun.
            colour = mix((70, 120, 190), (235, 205, 170), v ** 1.4)
            cloud = 0.65 * clouds[0](u, v) + 0.35 * clouds[1](u, v)
            colour = mix(colour, (250, 248, 245), max(0.0, cloud - 0.55) * 1.6)
            sun = math.hypot(u - 0.72, (v - 0.30) * HEIGHT / WIDTH)
            colour = mix(colour, (255, 236, 190), max(0.0, 1 - sun / 0.09) ** 2)
            # Three ridges of hills, nearer ones darker and greener.
            for i, (base, amp, near, far) in enumerate([
                (0.55, 0.10, (96, 112, 140), (120, 135, 160)),
                (0.66, 0.08, (60, 96, 70), (82, 118, 86)),
                (0.80, 0.06, (34, 66, 40), (52, 86, 50)),
            ]):
                h = base - amp * (0.6 * ridge[0](u, 0.5) + 0.3 * ridge[1](u, 0.5) + 0.1 * ridge[2](u, 0.5)) + 0.05 * i * u
                if v > h:
                    colour = mix(near, far, texture(u, v))
            # Film grain.
            grain = (rng.next() - 0.5) * 18
            rows.extend(max(0, min(255, int(round(c + grain)))) for c in colour)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", WIDTH, HEIGHT, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(rows), 9))
    png += chunk(b"IEND", b"")
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "photo.png")
    with open(path, "wb") as f:
        f.write(png)
    print(f"wrote {path} ({len(png)} bytes)")


if __name__ == "__main__":
    main()
