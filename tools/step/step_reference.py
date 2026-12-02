"""[d10-11] An independent STEP reader and writer for RobotWin's STEP checks (RealStepTests): gmsh's own Open CASCADE
kernel (pip install gmsh), not RobotWin's bridge.

  step_reference.py make OUTDIR    writes shapes as STEP files (millimetres) and OUTDIR/reference.json: for each, the
                                   volume (m^3), area (m^2) and bounding box (m) gmsh's kernel gives
  step_reference.py read OUT FILE...  writes OUT (JSON): for each file its solids, volume (m^3), area (m^2) and bounding box (m)
"""
import json
import math
import os
import sys

import gmsh


def measure():
    """The model's solids, volume and area (gmsh's kernel, in the file's units) and a tight bounding box."""
    gmsh.model.occ.synchronize()
    solids = gmsh.model.getEntities(3)
    volume = sum(gmsh.model.occ.getMass(d, t) for d, t in solids)
    area = sum(gmsh.model.occ.getMass(d, t) for d, t in gmsh.model.getEntities(2))
    box = gmsh.model.getBoundingBox(-1, -1)
    return len(solids), volume, area, list(box)


def make(out):
    os.makedirs(out, exist_ok=True)
    occ = gmsh.model.occ

    def box():
        occ.addBox(0, 0, 0, 40, 20, 10)

    def cylinder():
        occ.addCylinder(0, 0, 0, 0, 0, 30, 10)

    def sphere():
        occ.addSphere(0, 0, 0, 12)

    def plate_with_hole():
        plate = occ.addBox(-20, -20, 0, 40, 40, 20)
        hole = occ.addCylinder(0, 0, -1, 0, 0, 22, 8)
        occ.cut([(3, plate)], [(3, hole)])

    def rounded_block():
        b = occ.addBox(0, 0, 0, 30, 20, 15)
        occ.synchronize()
        faces = gmsh.model.getBoundary([(3, b)], combined=False, oriented=False)
        edges = sorted({t for _, t in gmsh.model.getBoundary(faces, combined=False, oriented=False)})
        occ.fillet([b], edges, [3.0])

    exact = {
        "box": (40 * 20 * 10, [0, 0, 0, 40, 20, 10]),
        "cylinder": (math.pi * 100 * 30, [-10, -10, 0, 10, 10, 30]),
        "sphere": (4 / 3 * math.pi * 12 ** 3, [-12, -12, -12, 12, 12, 12]),
        "plate_with_hole": (40 * 40 * 20 - math.pi * 64 * 20, [-20, -20, 0, 20, 20, 20]),
        "rounded_block": (None, [0, 0, 0, 30, 20, 15]),
    }
    shapes = {"box": box, "cylinder": cylinder, "sphere": sphere, "plate_with_hole": plate_with_hole, "rounded_block": rounded_block}
    reference = []
    for name, build in shapes.items():
        gmsh.clear()
        gmsh.model.add(name)
        build()
        solids, volume, area, _ = measure()
        want, box_mm = exact[name]
        if want is not None:
            assert abs(volume - want) < 1e-6 * want, (name, volume, want)   # the kernel agrees with the formula
        path = os.path.join(out, name + ".step")
        gmsh.write(path)
        reference.append({"name": name, "file": name + ".step", "solids": solids, "volume": volume * 1e-9, "area": area * 1e-6,
                          "bbox": [v * 1e-3 for v in box_mm]})
    with open(os.path.join(out, "reference.json"), "w", encoding="utf-8") as f:
        json.dump({"gmsh": gmsh.__version__, "shapes": reference}, f, indent=1)


def read(out, files):
    gmsh.option.setNumber("Geometry.OCCBoundsUseStl", 1)   # a box from the surfaces, not from their control points
    gmsh.option.setNumber("Mesh.MeshSizeFactor", 0.05)
    found = []
    for path in files:
        gmsh.clear()
        gmsh.model.add(os.path.basename(path))
        gmsh.model.occ.importShapes(path)
        solids, volume, area, box = measure()
        found.append({"file": os.path.basename(path), "solids": solids, "volume": volume * 1e-9, "area": area * 1e-6,
                      "bbox": [v * 1e-3 for v in box]})
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"gmsh": gmsh.__version__, "files": found}, f, indent=1)


def main():
    gmsh.initialize(["-noenv"], readConfigFiles=False)
    gmsh.option.setNumber("General.Terminal", 0)
    gmsh.option.setString("Geometry.OCCTargetUnit", "MM")   # millimetres in and out, whatever the file says
    try:
        if sys.argv[1] == "make":
            make(sys.argv[2])
        elif sys.argv[1] == "read":
            read(sys.argv[2], sys.argv[3:])
        else:
            raise SystemExit(__doc__)
    finally:
        gmsh.finalize()


if __name__ == "__main__":
    main()
