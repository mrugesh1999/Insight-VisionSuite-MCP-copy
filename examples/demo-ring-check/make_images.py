"""Makes the synthetic demo images: a tray of 24 bright rings (think caps or UV-coated rims) seen from above.

    python make_images.py [output folder] [file ...]      (default: ./images, every file)

demo_01_good.png          all 24 rings complete                         -> PASS
demo_02_gap.png           one ring has a gap                            -> FAIL (1)
demo_03_two_gaps.png      two rings with gaps, one ring missing         -> FAIL (2), 23 found
demo_04_dim.png           all good but a much darker exposure           -> PASS (the check is relative)
demo_05_good_shifted.png  all good, the tray shifted                    -> PASS
demo_06_good_bright.png   all good, a brighter exposure                 -> PASS
demo_07_gap.png           one ring has a gap at another place           -> FAIL (1)
demo_08_gap_bright.png    one ring has a gap, brighter exposure         -> FAIL (1)
demo_09_gap_dim.png       one ring has a gap, darker exposure           -> FAIL (1)
demo_10_good.png          all good, the tray shifted the other way      -> PASS

Ten images make a training set (3 good, 3 bad) and a held-back test set. The first four are the original demo.

4096 x 3000 pixels, 8-bit grey, like an In-Sight 3812M. No real customer images are used.
"""
import os
import sys

import numpy as np
from PIL import Image

W, H = 4096, 3000
COLS, ROWS = 6, 4
X0, DX, Y0, DY = 560, 600, 780, 480
R_IN, R_OUT = 80, 112


def tray(gaps=(), missing=(), gain=1.0, shift=(0, 0)):
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    # dark tray with a gentle lighting fall-off towards the corners
    vignette = 1.0 - 0.28 * (((xx - W / 2) / (W / 2)) ** 2 + ((yy - H / 2) / (H / 2)) ** 2) / 2
    img = 26.0 + 8.0 * (yy / H)
    for r in range(ROWS):
        for c in range(COLS):
            if (r, c) in missing:
                continue
            cx, cy = X0 + DX * c + shift[0], Y0 + DY * r + shift[1]
            x0, x1, y0, y1 = cx - 140, cx + 141, cy - 140, cy + 141
            px, py = xx[y0:y1, x0:x1] - cx, yy[y0:y1, x0:x1] - cy
            d = np.sqrt(px * px + py * py)
            ang = (np.degrees(np.arctan2(py, px)) + 360.0) % 360.0
            # soft-edged ring: 1 inside the band, falling off over ~3 px
            band = np.clip(np.minimum(d - R_IN, R_OUT - d) / 3.0 + 0.5, 0, 1)
            level = np.full_like(d, 205.0)
            # slight brightness ripple around the ring, as real coatings have
            level += 10.0 * np.sin(np.radians(ang) * 3 + r + c)
            for (gr, gc, g_ang) in gaps:
                if (gr, gc) == (r, c):
                    diff = np.abs(((ang - g_ang) + 180.0) % 360.0 - 180.0)
                    level = np.where(diff < 24.0, 48.0, level)
            cap = np.where(d < R_IN - 2, 62.0, 0.0)          # cap face inside the ring
            region = img[y0:y1, x0:x1]
            img[y0:y1, x0:x1] = np.maximum(region, np.maximum(cap, band * level))
    img = img * vignette * gain
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), mode="L")


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "images")
    os.makedirs(out, exist_ok=True)
    # each gap sits on one of the job's 8 slices (every 45 degrees): the slices do not see a gap between them
    sets = {
        "demo_01_good.png": tray(),
        "demo_02_gap.png": tray(gaps=[(1, 2, 90)]),
        "demo_03_two_gaps.png": tray(gaps=[(2, 4, 180), (0, 5, 315)], missing=[(3, 0)]),
        "demo_04_dim.png": tray(gain=0.55),
        "demo_05_good_shifted.png": tray(shift=(60, -40)),
        "demo_06_good_bright.png": tray(gain=1.15),
        "demo_07_gap.png": tray(gaps=[(3, 3, 225)]),
        "demo_08_gap_bright.png": tray(gaps=[(1, 4, 135)], gain=1.15),
        "demo_09_gap_dim.png": tray(gaps=[(0, 1, 45)], gain=0.6),
        "demo_10_good.png": tray(shift=(-50, 35)),
    }
    only = set(sys.argv[2:])   # optional: just these files (the others stay as they are)
    for name, im in sets.items():
        if only and name not in only:
            continue
        p = os.path.join(out, name)
        im.save(p, optimize=True)
        print(p, os.path.getsize(p) // 1024, "KB")


if __name__ == "__main__":
    main()
