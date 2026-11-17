"""Makes the synthetic measurement demo images: a machined steel bracket on a backlight, seen from above.

    python make_images.py [output folder] [file ...]      (default: ./images, every file)

The part is drawn from exact geometry with anti-aliased, sub-pixel edges, so every dimension in an image is known to
better than 0.01 mm. ground_truth.csv (written next to the images) lists the true value of every dimension per image.

Scale: 0.050 mm per pixel (20 px/mm), 1600 x 1200 pixels, 8-bit grey BMP: an 80 x 60 mm field of view.

Nominal part (drawing values, mm)          tolerance
  overall length   L   60.00               +/- 0.10
  overall height   H   30.00               +/- 0.10
  hole A, B dia    D    8.00               +/- 0.05
  hole pitch       P   40.00               +/- 0.08
  slot width       S    6.00               +/- 0.08
  slot length          16.00 (end to end)  reference only, slot centred between the holes
  corner radius         3.00               reference only

cal_01_dot_grid.bmp       calibration target: 1.000 mm dots on a 5.000 mm grid
meas_01_good.bmp ...      see SETS below and the README for what each image is and the expected result
"""
import csv
import os
import sys

import numpy as np
from PIL import Image

W, H = 1600, 1200
MM_PER_PX = 0.05
PX = 1.0 / MM_PER_PX                    # 20 px per mm

NOMINAL = dict(L=60.0, H=30.0, D_A=8.0, D_B=8.0, P=40.0, S=6.0, SLOT_LEN=16.0, R=3.0)
TOL = dict(L=0.10, H=0.10, D_A=0.05, D_B=0.05, P=0.08, S=0.08)

BACKLIGHT, PART = 228.0, 22.0


def sd_round_rect(x, y, hw, hh, r):
    qx, qy = np.abs(x) - (hw - r), np.abs(y) - (hh - r)
    outside = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
    return outside + np.minimum(np.maximum(qx, qy), 0) - r


def sd_circle(x, y, cx, cy, r):
    return np.hypot(x - cx, y - cy) - r


def sd_capsule(x, y, cx, cy, half_len, r):
    # horizontal slot: straight part from cx-half_len to cx+half_len, radius r
    px = np.clip(x - cx, -half_len, half_len)
    return np.hypot(x - cx - px, y - cy) - r


def bracket(L=60.0, Hh=30.0, D_A=8.0, D_B=8.0, P=40.0, S=6.0, SLOT_LEN=16.0, R=3.0,
            center=(0.0, 0.0), angle=0.0, gain=1.0, missing_hole=False, burr=None,
            noise=2.0, seed=0, gradient=0.10):
    """Renders one image. Geometry in mm, part coordinates centred on the plate; center is the offset of the plate
    centre from the image centre in mm, angle in degrees (counter-clockwise on screen)."""
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float64)
    # image -> mm, y up
    X = (xx + 0.5 - W / 2) * MM_PER_PX - center[0]
    Y = -((yy + 0.5 - H / 2) * MM_PER_PX) - center[1]
    a = np.radians(angle)
    u = X * np.cos(a) + Y * np.sin(a)
    v = -X * np.sin(a) + Y * np.cos(a)

    hole_y = 0.0                       # holes and slot all on the centre line: hole A, slot, hole B
    d = sd_round_rect(u, v, L / 2, Hh / 2, R)
    if burr is not None:               # a raised lump on an edge: (u position mm, height mm, width mm), on top edge
        bu, bh, bw = burr
        d = np.minimum(d, sd_round_rect(u - bu, v - (Hh / 2), bw / 2, bh, min(bh, bw / 2) * 0.9))
    d = np.maximum(d, -sd_circle(u, v, -P / 2, hole_y, D_A / 2))
    if not missing_hole:
        d = np.maximum(d, -sd_circle(u, v, P / 2, hole_y, D_B / 2))
    d = np.maximum(d, -sd_capsule(u, v, 0.0, 0.0, (SLOT_LEN - S) / 2, S / 2))

    coverage = np.clip(0.5 - d * PX, 0.0, 1.0)          # exact area coverage for a straight edge, ~1 px wide
    # backlight: brighter in the middle, falling off left to right a little
    light = BACKLIGHT * (1.0 - gradient * (xx / W)) * (1.0 - 0.06 * ((yy - H / 2) / (H / 2)) ** 2)
    img = light * (1.0 - coverage) + PART * coverage
    # lens blur ~ 1.2 px, as a real backlit edge has
    img = blur(img, 1.2)
    img *= gain
    rng = np.random.default_rng(seed)
    img += rng.normal(0.0, noise, img.shape)
    return Image.fromarray(np.clip(np.rint(img), 0, 255).astype(np.uint8), mode="L")


def blur(img, sigma):
    k = int(3 * sigma + 1)
    t = np.arange(-k, k + 1)
    g = np.exp(-(t * t) / (2 * sigma * sigma))
    g /= g.sum()
    img = np.apply_along_axis(lambda r: np.convolve(np.pad(r, k, mode="edge"), g, "valid"), 1, img)
    return np.apply_along_axis(lambda c: np.convolve(np.pad(c, k, mode="edge"), g, "valid"), 0, img)


def dot_grid(pitch=5.0, dot=1.0):
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float64)
    X = (xx + 0.5 - W / 2) * MM_PER_PX
    Y = (yy + 0.5 - H / 2) * MM_PER_PX
    gx = X - np.round(X / pitch) * pitch
    gy = Y - np.round(Y / pitch) * pitch
    d = np.hypot(gx, gy) - dot / 2
    coverage = np.clip(0.5 - d * PX, 0.0, 1.0)
    img = blur(BACKLIGHT * (1.0 - coverage) + PART * coverage, 1.2)
    img += np.random.default_rng(99).normal(0.0, 2.0, img.shape)
    return Image.fromarray(np.clip(np.rint(img), 0, 255).astype(np.uint8), mode="L")


# name: (what, geometry/pose changes, expected result, failing features)
SETS = {
    "meas_01_good.bmp":          ("nominal part, centred",                       {}, "PASS", ""),
    "meas_02_good_shifted.bmp":  ("nominal part, shifted 6 mm right, 4 mm up",   dict(center=(6.0, 4.0), seed=2), "PASS", ""),
    "meas_03_good_rotated.bmp":  ("nominal part, rotated 7 degrees",             dict(angle=7.0, seed=3), "PASS", ""),
    "meas_04_good_dim.bmp":      ("nominal part, backlight 35 % dimmer",         dict(gain=0.65, seed=4), "PASS", ""),
    "meas_05_good_limits.bmp":   ("in tolerance but near the limits",            dict(L=60.08, D_A=7.96, D_B=8.04, P=40.06, S=5.94, seed=5), "PASS", ""),
    "meas_06_hole_oversize.bmp": ("hole B drilled oversize, 8.20 mm",            dict(D_B=8.20, seed=6), "FAIL", "D_B"),
    "meas_07_pitch_long.bmp":    ("hole pitch 40.25 mm",                         dict(P=40.25, seed=7), "FAIL", "P"),
    "meas_08_length_short.bmp":  ("cut short: 59.70 mm long",                    dict(L=59.70, seed=8), "FAIL", "L"),
    "meas_09_slot_narrow.bmp":   ("slot milled narrow, 5.80 mm",                 dict(S=5.80, seed=9), "FAIL", "S"),
    "meas_10_hole_missing.bmp":  ("hole B not drilled",                          dict(missing_hole=True, seed=10), "FAIL", "D_B,P"),
    "meas_11_burr.bmp":          ("0.35 mm burr on the top edge",                dict(burr=(12.0, 0.35, 1.2), seed=11), "FAIL", "H"),
    "meas_12_height_rotated.bmp": ("30.18 mm tall, rotated -5 degrees, shifted", dict(Hh=30.18, angle=-5.0, center=(-5.0, -3.0), seed=12), "FAIL", "H"),
}


def truth_row(name, what, kw, expected, failing):
    g = {k: kw.get(k, v) for k, v in NOMINAL.items()}
    if "Hh" in kw:
        g["H"] = kw["Hh"]
    row = {"image": name, "description": what, "expected": expected, "failing": failing,
           "center_x_mm": kw.get("center", (0, 0))[0], "center_y_mm": kw.get("center", (0, 0))[1],
           "angle_deg": kw.get("angle", 0.0)}
    for k in ("L", "H", "D_A", "D_B", "P", "S"):
        row[k + "_mm"] = g[k]
    if kw.get("missing_hole"):
        row["D_B_mm"], row["P_mm"] = "", ""
    if "burr" in kw:
        row["H_mm"] = f"{g['H']} (+{kw['burr'][1]} burr)"
    return row


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "images")
    os.makedirs(out, exist_ok=True)
    only = set(sys.argv[2:])
    jobs = {"cal_01_dot_grid.bmp": dot_grid}
    for name, (what, kw, exp, fail) in SETS.items():
        args = dict(kw)
        if "H" in args:
            args["Hh"] = args.pop("H")
        jobs[name] = (lambda a=args: bracket(**a))
    for name, make in jobs.items():
        if only and name not in only:
            continue
        p = os.path.join(out, name)
        make().save(p)
        print(p, os.path.getsize(p) // 1024, "KB")

    with open(os.path.join(out, "ground_truth.csv"), "w", newline="") as f:
        rows = [truth_row(n, *v) for n, v in SETS.items()]
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)


if __name__ == "__main__":
    main()
