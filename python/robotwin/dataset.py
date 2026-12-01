"""Synthetic image datasets from a simulated world: pictures, masks and labels, standard library only.

    from robotwin import launch
    from robotwin.dataset import collect

    with launch(example="factory-cell") as server:
        sim = server.client()
        collect(sim, "dataset", samples=200, width=320, height=240, settle=0.5, orbit_deg=40)

Each sample is the world from a camera turned round the scene (and moved a little up and down), after the world has run for
``settle`` seconds; with ``randomize`` the world is reset with its own seed and those poses first (``world.reset``):

    dataset/images/0000.png      the colour picture
    dataset/masks/0000.png       the instance mask, 16-bit grey: each pixel's object number (0: floor and sky)
    dataset/classes/0000.png     the class mask, 16-bit grey (0 nothing, 1 floor, then board, component, body …)
    dataset/labels/0000.json     every object seen: number, id, name, class, its box in pixels and its pixel count
    dataset/dataset.json         the samples, the classes and the cameras, to load the rest by

Türkçe: benzetimli bir dünyadan sentetik görüntü veri seti (resimler, maskeler, etiketler).
"""

from __future__ import annotations

import json
import math
import os
import random
from typing import Any, Dict, List, Optional, Sequence

from .client import mask_ids, save_mask_png, save_png

__all__ = ["collect", "boxes"]


def boxes(mask: dict, classes: Optional[dict] = None) -> List[dict]:
    """Every object of an instance mask reading: its number, id, name, box [x0, y0, x1, y1] (pixels, inclusive) and pixel
    count; with ``classes`` (a class mask of the same view) its class too, the one most of its pixels have."""
    w = mask["width"]
    ids = mask_ids(mask)
    cls = mask_ids(classes) if classes is not None else None
    names = {i["id"]: i for i in mask.get("instances", [])}
    class_names = {c["id"]: c["name"] for c in (classes or {}).get("classes", [])}
    found: Dict[int, dict] = {}
    for k, i in enumerate(ids):
        if i == 0:
            continue
        x, y = k % w, k // w
        b = found.get(i)
        if b is None:
            meta = names.get(i, {})
            b = found[i] = {"instance": i, "object": meta.get("object"), "name": meta.get("name"), "box": [x, y, x, y], "pixels": 0, "_classes": {}}
        b["box"] = [min(b["box"][0], x), min(b["box"][1], y), max(b["box"][2], x), max(b["box"][3], y)]
        b["pixels"] += 1
        if cls is not None:
            b["_classes"][cls[k]] = b["_classes"].get(cls[k], 0) + 1
    out = []
    for b in sorted(found.values(), key=lambda v: v["instance"]):
        votes = b.pop("_classes")
        if votes:
            b["class"] = class_names.get(max(votes, key=votes.get))
        out.append(b)
    return out


def collect(sim, out_dir: str, samples: int = 100, width: int = 320, height: int = 240, fov_deg: float = 60,
            settle: float = 0.0, dt: float = 0.01, orbit_deg: float = 360, pitch_deg: Sequence[float] = (20, 50),
            target: Optional[Sequence[float]] = None, distance: Optional[float] = None, randomize: Optional[dict] = None,
            seed: int = 0, min_pixels: int = 4) -> dict:
    """Renders ``samples`` views of the loaded world into ``out_dir`` (see the module's notes) and returns dataset.json's contents.

    The camera turns round ``target`` (the scene's middle when None) over ``orbit_deg`` degrees of azimuth, at a pitch drawn
    from ``pitch_deg`` and at ``distance`` (framing the scene when None); objects with fewer than ``min_pixels`` pixels are
    left out of the labels."""
    if samples < 1:
        raise ValueError("samples must be at least 1")
    rnd = random.Random(seed)
    for sub in ("images", "masks", "classes", "labels"):
        os.makedirs(os.path.join(out_dir, sub), exist_ok=True)
    framed = sim.call("render.frame", width=8, height=8)   # where the whole scene is framed from: its middle and distance
    centre = list(target) if target is not None else framed["target"]
    if distance is None:
        distance = math.dist(framed["eye"], framed["target"])
    entries, all_classes = [], {}
    for n in range(samples):
        if randomize is not None:
            sim.call("world.reset", seed=seed + n, randomize=randomize)
        if settle > 0:
            sim.call("sim.step", dt=dt, steps=max(1, int(round(settle / dt))))
        azimuth = math.radians(-135 + (orbit_deg * n / samples if orbit_deg < 360 else 360.0 * n / samples) + rnd.uniform(-5, 5))
        pitch = math.radians(rnd.uniform(*pitch_deg))
        eye = [centre[0] + distance * math.cos(pitch) * math.cos(azimuth),
               centre[1] + distance * math.cos(pitch) * math.sin(azimuth),
               centre[2] + distance * math.sin(pitch)]
        view = {"eye": eye, "target": centre, "width": width, "height": height, "fov_deg": fov_deg}
        rgb = sim.call("render.frame", output="rgb", **view)
        inst = sim.call("render.frame", output="instance", **view)
        cls = sim.call("render.frame", output="segmentation", **view)
        name = "%04d" % n
        save_png(rgb, os.path.join(out_dir, "images", name + ".png"))
        save_mask_png(inst, os.path.join(out_dir, "masks", name + ".png"))
        save_mask_png(cls, os.path.join(out_dir, "classes", name + ".png"))
        for c in cls.get("classes", []):
            all_classes[c["id"]] = c["name"]
        labels = [b for b in boxes(inst, cls) if b["pixels"] >= min_pixels]
        with open(os.path.join(out_dir, "labels", name + ".json"), "w", encoding="utf-8") as f:
            json.dump({"image": "images/%s.png" % name, "time": rgb.get("time"), "eye": eye, "target": centre, "objects": labels}, f, indent=1)
        entries.append({"image": "images/%s.png" % name, "mask": "masks/%s.png" % name, "classes": "classes/%s.png" % name,
                        "labels": "labels/%s.json" % name, "objects": len(labels)})
    info: Dict[str, Any] = {"samples": entries, "width": width, "height": height, "fov_deg": fov_deg,
                            "fx": rgb["fx"], "fy": rgb["fy"], "cx": rgb["cx"], "cy": rgb["cy"],
                            "classes": {str(k): v for k, v in sorted(all_classes.items())},
                            "made_with": getattr(sim, "info", {}).get("version")}
    with open(os.path.join(out_dir, "dataset.json"), "w", encoding="utf-8") as f:
        json.dump(info, f, indent=1)
    return info
