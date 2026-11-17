# Demo: bracket measurement

A shareable gauging example: 12 synthetic backlit images of a machined steel bracket, plus a calibration dot grid,
for building and testing a **measurement** job (edges, calipers, circle fits, point-to-point distances, calibrated to
mm). No customer data.

The images are drawn from exact geometry with anti-aliased sub-pixel edges, a 1.2 px lens blur, a slightly uneven
backlight and sensor noise, so every true dimension is known. `images/ground_truth.csv` lists them per image; a
simple edge-crossing check on the rendered images reads them back within 0.015 mm (0.3 px).

**Camera:** 1600 x 1200 pixels, 8-bit grey, Windows BMP. **Scale:** 0.050 mm per pixel (20 px/mm), an 80 x 60 mm
field of view. The images are square-pixel and distortion-free, so a single scale factor (or the dot grid) calibrates
them.

## The part

A 60 x 30 mm plate with 3 mm corner radii, two drilled holes and a milled slot between them, all on the centre line.

| Feature | Nominal | Tolerance | Column in `ground_truth.csv` |
|---|---|---|---|
| Overall length | 60.00 mm | ±0.10 | `L_mm` |
| Overall height | 30.00 mm | ±0.10 | `H_mm` |
| Hole A diameter (left) | 8.00 mm | ±0.05 | `D_A_mm` |
| Hole B diameter (right) | 8.00 mm | ±0.05 | `D_B_mm` |
| Hole pitch, A to B centres | 40.00 mm | ±0.08 | `P_mm` |
| Slot width | 6.00 mm | ±0.08 | `S_mm` |
| Slot length, end to end | 16.00 mm | reference | |

## Images

| Image | What is in it | Expected |
|---|---|---|
| `images/cal_01_dot_grid.bmp` | calibration target: 1.00 mm dots on a 5.00 mm grid | calibration |
| `images/meas_01_good.bmp` | nominal part, centred (the training image) | PASS |
| `images/meas_02_good_shifted.bmp` | nominal part, shifted 6 mm right, 4 mm up | PASS |
| `images/meas_03_good_rotated.bmp` | nominal part, rotated 7° | PASS |
| `images/meas_04_good_dim.bmp` | nominal part, backlight 35 % dimmer | PASS |
| `images/meas_05_good_limits.bmp` | in tolerance but near the limits (L 60.08, D_A 7.96, D_B 8.04, P 40.06, S 5.94) | PASS |
| `images/meas_06_hole_oversize.bmp` | hole B drilled 8.20 mm | FAIL: hole B |
| `images/meas_07_pitch_long.bmp` | hole pitch 40.25 mm | FAIL: pitch |
| `images/meas_08_length_short.bmp` | cut short, 59.70 mm long | FAIL: length |
| `images/meas_09_slot_narrow.bmp` | slot milled 5.80 mm wide | FAIL: slot |
| `images/meas_10_hole_missing.bmp` | hole B not drilled | FAIL: hole B missing, no pitch |
| `images/meas_11_burr.bmp` | 0.35 mm burr on the top edge, 12 mm right of centre | FAIL: height (where the burr is gauged) |
| `images/meas_12_height_rotated.bmp` | 30.18 mm tall, rotated −5°, shifted | FAIL: height |

Images 02, 03 and 12 make sure the job fixtures its tools to the part (PatMax or edge-based) rather than to the image;
04 checks the edge thresholds are relative, not absolute; 05 checks the job does not reject good parts close to the
limits; 11 is caught only if the height is measured as a maximum along the edge, not at a single point.

A training set of 3 good and 3 bad parts (01, 02, 03 and 06, 07, 08) leaves the rest as held-back test images.

## Try it

1. Copy this folder somewhere in your documents, e.g. `Documents\Accounts\Demo-Bracket-Measure`.
2. In Claude, type **quick start** and choose the copied folder as the project folder.
3. Ask Claude:

   > *Design a gauging job for this bracket using the tolerances in the README. Calibrate with cal_01_dot_grid.bmp,
   > train on meas_01, and compare every measurement with ground_truth.csv.*

## Remaking the images

```
python make_images.py [output folder] [file ...]
```

Needs Python 3 with NumPy and Pillow. With no arguments it rewrites every image and `ground_truth.csv` in `./images`.
Edit `SETS` in the script to add parts with other dimensions, poses, exposures or defects.
