"""Line charts as PNG with the standard library only: the analysis' channels as a picture an AI model (or a person) reads.

    from robotwin.plot import chart_png
    png = chart_png([(times, heights), (times, speeds)], width=640, height=360)

The picture carries no text (no font without dependencies): the colours are COLOURS in order, and whoever shows the chart
says what each one is and the axes' ranges (the MCP server does, beside the picture). Each series has its own vertical scale
when ``shared_y`` is False.
"""

from __future__ import annotations

import math
from typing import List, Optional, Sequence, Tuple

from .client import png_bytes

__all__ = ["chart_png", "COLOURS", "COLOUR_NAMES"]

COLOURS = [(37, 99, 235), (220, 38, 38), (22, 163, 74), (217, 119, 6), (147, 51, 234), (8, 145, 178), (190, 24, 93), (77, 77, 77)]
COLOUR_NAMES = ["blue", "red", "green", "orange", "purple", "teal", "pink", "grey"]


def _range(values: Sequence[float]) -> Tuple[float, float]:
    finite = [v for v in values if v is not None and math.isfinite(v)]
    if not finite:
        return 0.0, 1.0
    lo, hi = min(finite), max(finite)
    if hi - lo < 1e-12:
        pad = max(abs(lo) * 0.05, 1e-6)
        return lo - pad, hi + pad
    pad = (hi - lo) * 0.06
    return lo - pad, hi + pad


def chart_png(series: Sequence[Tuple[Sequence[float], Sequence[float]]], width: int = 640, height: int = 360,
              shared_y: bool = True, x_range: Optional[Tuple[float, float]] = None) -> bytes:
    """Draws each (x, y) series as a line on a white canvas with a light grid; returns PNG bytes."""
    w, h = max(64, int(width)), max(48, int(height))
    left, right, top, bottom = 8, w - 8, 8, h - 8
    pixels = bytearray(b"\xff" * (w * h * 3))

    def put(x: int, y: int, c: Tuple[int, int, int]) -> None:
        if 0 <= x < w and 0 <= y < h:
            k = (y * w + x) * 3
            pixels[k:k + 3] = bytes(c)

    def line(x0: int, y0: int, x1: int, y1: int, c: Tuple[int, int, int], thick: int = 1) -> None:
        dx, dy = abs(x1 - x0), -abs(y1 - y0)
        sx, sy = (1 if x0 < x1 else -1), (1 if y0 < y1 else -1)
        err = dx + dy
        while True:
            for ox in range(thick):
                for oy in range(thick):
                    put(x0 + ox, y0 + oy, c)
            if x0 == x1 and y0 == y1:
                break
            e2 = 2 * err
            if e2 >= dy:
                err += dy
                x0 += sx
            if e2 <= dx:
                err += dx
                y0 += sy

    grid = (226, 228, 232)
    for i in range(11):
        x = left + (right - left) * i // 10
        line(x, top, x, bottom, grid)
    for i in range(7):
        y = top + (bottom - top) * i // 6
        line(left, y, right, y, grid)
    line(left, bottom, right, bottom, (120, 120, 128))
    line(left, top, left, bottom, (120, 120, 128))

    xs = [v for xs_, _ in series for v in xs_ if v is not None and math.isfinite(v)]
    x0, x1 = x_range if x_range else ((min(xs), max(xs)) if xs else (0.0, 1.0))
    if x1 - x0 < 1e-12:
        x1 = x0 + 1
    shared = _range([v for _, ys in series for v in ys]) if shared_y else None
    for n, (sx_, sy_) in enumerate(series):
        lo, hi = shared or _range(sy_)
        colour = COLOURS[n % len(COLOURS)]
        last = None
        for xv, yv in zip(sx_, sy_):
            if xv is None or yv is None or not (math.isfinite(xv) and math.isfinite(yv)):
                last = None
                continue
            px = left + int(round((xv - x0) / (x1 - x0) * (right - left)))
            py = bottom - int(round((yv - lo) / (hi - lo) * (bottom - top)))
            if last is not None:
                line(last[0], last[1], px, py, colour, 2)
            last = (px, py)
    return png_bytes(w, h, bytes(pixels))
