---
id: lenses-optics
title: Lenses and optics math (Moritex SR, UR, HR, ZR, FF, MML telecentric)
covers: LMC-ML-U0817SR, ML-U0618SR, ML-U1217SR, ML-U1615SR, ML-U2515SR, ML-U3518SR, ML-U5022SR, ML-M0420UR, ML-M0625UR, ML-M0822UR, ML-M1218UR, ML-M1616UR, ML-M2516UR, ML-M3520UR, ML-M5025UR, ML-M7528UR, ML-U10028UR-18C, ML-M0818HR, ML-M1218HR, ML-M1618HR, ML-M2518HR, ML-M3520HR, ML-M5025HR, ML-Uxx28ZR-19C, LMF-ML FF series, MML telecentric (MML-HR, MML-SR, MML-HR-5M, MML03-HR110D-5M), lens filters, LDS spacers, LNC-XKIT, LMF-ML-TUBE-F, COV-380-CMNT lens covers, magnification, field of view, focal length, working distance, minimum object distance, extension tubes, depth of field, pixels per feature, motion blur
sources: Catalog_Standard_Lenses_5-2024 (MTXCAT-10-2023); Telecentric Lenses (Moritex MML-HR/SR brochure, 2018-11); LMC-ML-M0822UR Datasheet (2023); LMC-ML-M0625UR Drawing (2023-11); drawing ml-m0822ur; MML03-HR110D-5M_HR110-5M (Moritex datasheet 0007, 2016-04-19); Datasheet_IS3800_7-26-24 (IS3800DS-07-2024); Datasheet_IS3900_EN (DSIS3900-EN-05-2026); Datasheet_IS8900_01-2025 (IS8900DS-EN-02-2025); Datasheet_IS6900_EN (ISVCDS-EN-05-2026); IS6900 Reference Manual (2026-04-23); In-Sight help 26.2 (ReadIDMax, CalibrateGrid); Camera Resolution Advisor V1.1.xlsx (2025-06)
---
# Lenses and optics math

Moritex (a Cognex company since 2023) C-mount lenses used on In-Sight 3800, 3900, 8900 and 6900 cameras, the MML
telecentric lenses, lens accessories, and the working-distance / field-of-view / resolution math an engineer uses to
pick a lens and prove a feasibility. Integrated Cognex HSLL autofocus and CLN- manual lenses are in the camera cards.

## Lens families (Moritex Standard Lens Portfolio, MTXCAT-10-2023)

All C-mount, AR coated, 400-1000 nm. Columns: focal, F range, min WD (mm), magnification at min WD, angle of view
H x V, TV distortion at 500 mm, filter thread, O.D. x length (mm), weight (g).

SR series: up to 1.1" (17.6 mm), designed for 2.74 µm pixels, 150 lp/mm.

| Part | f | F | Min WD | m at MOD | AoV | Dist. | Filter | Size | g |
|---|---|---|---|---|---|---|---|---|---|
| LMC-ML-U0817SR | 8 | 1.7-16 | 100 | 0.067 | 86.4 x 69.5 | <1.8 % | M55 x 0.75 | 58 x 77 | 244 |
| LMC-ML-U1217SR | 12 | 1.7-16 | 100 | 0.11 | 58.8 x 45.1 | <2.1 % | M35.5 x 0.5 | 39.5 x 65.5 | 200 |
| LMC-ML-U1615SR | 16 | 1.5-16 | 100 | 0.142 | 45.1 x 34.7 | <0.8 % | M35.5 x 0.5 | 39.5 x 67 | 182 |
| LMC-ML-U2515SR | 25 | 1.5-16 | 100 | 0.215 | 31.3 x 23.6 | <0.05 % | M37 x 0.75 | 42 x 67 | 211 |
| LMC-ML-U3518SR | 35 | 1.8-16 | 195 | 0.190 | 18.4 x 14 | <0.1 % | M35.5 x 0.5 | 39.5 x 54.5 | 120 |
| LMC-ML-U5022SR | 50 | 2.2-16 | 300 | 0.194 | 12 x 9 | <0.1 % | M35.5 x 0.5 | 39.5 x 58.5 | 140 |

UR series: up to 2/3" (11 mm), designed for 2.2 µm pixels, 200 lp/mm. Filter M25.5 x 0.5 (6 mm: none), O.D. 29.5 mm.

| Part | f | F | Min WD | m at MOD | AoV | Dist. | Length | g |
|---|---|---|---|---|---|---|---|---|
| LMC-ML-M0625UR | 6 | 2.5-16 | 100 | 0.053 | 75.7 x 62.7 | <2.8 % | 50 | 70 |
| LMC-ML-M0822UR | 8 | 2.2-16 | 100 | 0.071 | 59.1 x 45.5 | <1.9 % | 37.8 | 60 |
| LMC-ML-M1218UR | 12 | 1.8-16 | 150 | 0.075 | 39.4 x 30 | <1.2 % | 40.1 | 60 |
| LMC-ML-M1616UR | 16 | 1.6-16 | 150 | 0.095 | 29.2 x 22.4 | <0.5 % | 37 | 50 |
| LMC-ML-M2516UR | 25 | 1.6-16 | 150 | 0.152 | 18 x 13 | <0.07 % | 38.5 | 50 |
| LMC-ML-M3520UR | 35 | 2.0-16 | 200 | 0.167 | 12.6 x 9.76 | <0.1 % | 38.2 | 50 |
| LMC-ML-M5025UR | 50 | 2.5-16 | 300 | 0.194 | 7.9 x 5.9 | <0.1 % | 59.4 | 70 |

HR series: up to 2/3" (11 mm), designed for 4.5 µm pixels, 130 lp/mm, filter M25.5 x 0.5, O.D. 29.5 mm.

| Part | f | F | Min WD | m at MOD | AoV | Dist. | Length | g |
|---|---|---|---|---|---|---|---|---|
| LMC-ML-M0818HR | 8 | 1.8-16 | 100 | 0.071 | 58.2 x 44.7 | <1.2 % | 36 | 60 |
| LMC-ML-M1218HR | 12 | 1.8-16 | 150 | 0.071 | 40.3 x 30.7 | <0.8 % | 34 | 50 |
| LMC-ML-M1618HR | 16 | 1.8-16 | 200 | 0.079 | 30.8 x 23.3 | <0.2 % | 33 | 50 |
| LMC-ML-M2518HR | 25 | 1.8-16 | 200 | 0.113 | 20.0 x 15.0 | <0.1 % | 33 | 50 |
| LMC-ML-M3520HR | 35 | 2.0-16 | 200 | 0.160 | 14.4 x 10.8 | <0.1 % | 35.8 | 40 |
| LMC-ML-M5025HR | 50 | 2.5-16 | 300 | 0.160 | 10.1 x 7.5 | <0.8 % | 51.7 | 50 |

FF series (large format area and line scan, mounts M39 / M35, F-mount via LMF-ML-TUBE-F): LMF-ML-2828-35M39 (28 mm,
f/2.8, 35 mm image, MOD 200 mm), LMF-ML-3528-43M39 (35 mm, 43 mm, MOD 1000), LMF-ML-5540-62M35 (55 mm, f/4, 62 mm,
MOD 216, m 0.3), LMF-ML-6540-62M39 (65 mm, MOD 300, m 0.4), LMF-ML-8040-62M39 (80 mm, MOD 1000), LMF-ML-10040-82M39
(100 mm, 82 mm image, up to 16k / 5 µm line sensors, MOD 300, m 0.4).

Part numbers: newer Cognex documents drop the LMC- prefix (IS3900 datasheet 05-2026 and IS8900 datasheet 02-2025 write
ML-M0822UR; IS3800 datasheet 07-2024 and the lens catalog write LMC-ML-M0822UR). The digits are focal length and
maximum aperture (M0822 = 8 mm f/2.2, U1615 = 16 mm f/1.5).

Lenses in camera datasheets but not in the local catalog (no specs here): ML-M0420UR (4 mm), ML-M7528UR (75 mm),
ML-U10028UR-18C (100 mm), ML-U0618SR (6 mm SR; the catalog has U0817SR 8 mm instead), ZR series ML-U0828ZR-19C,
U1228ZR, U1628ZR, U2528ZR, U3528ZR, U5028ZR (8-50 mm; the code suggests f/2.8). Online check (2026-10): no cognex.com
specs found.

## Which lens series fits which camera (camera datasheets)

| Series | In-Sight 3800 (07-2024) | In-Sight 3900 (05-2026) | In-Sight 8900 (02-2025) | In-Sight 6900 (05-2026) |
|---|---|---|---|---|
| HR | IS3801 | IS3901 | not listed | CIC-A023 (2.3 MP) |
| UR 6-50 mm | IS3801, IS3803, IS3805 | IS3901, IS3905 (3 MP mode), IS3905 | IS8900, IS8902, IS8905 | CIC-A05 (5 MP) |
| UR 4, 75, 100 mm | not listed | IS3901, IS3905 (3 MP mode), IS3905 | not listed | not listed |
| SR (6-50 mm) | IS3808, IS3812, IS3816 | IS3916 (8, 12 and 16 MP modes) | IS8912 (ML-U...SR-18C) | CIC-A12 (12 MP) |
| ZR | not listed | IS3925 | not listed | CIC-A20, CIC-A25 |
| FF | not listed | not listed | not listed | CIC-A65 with ML-TUBE-M58 or ML-EXR-M35M39 |

IS3900 lens covers (COV-380-CMNT-15/45/60/75): HR 8 mm 45; HR 12-35 mm 45/60/75; HR 50 mm 60/75; UR 4 and 6 mm none;
UR 8 mm 45; UR 12-35 mm 45/60/75; UR 50 mm 60/75; UR 75 and 100 mm 75; SR 6 mm none; SR 12-25 mm 75; SR 35-50 mm 60/75;
ZR 8 mm none; ZR 12-50 mm 75. COV-7000-CMNT-LGX adds 30 mm.

## Telecentric lenses (Moritex MML)

Object-side telecentric: fixed magnification at a fixed WD, so FOV = sensor size / magnification and the size of a part
does not change with small height changes. Name code: MML<mag>-HR/SR<WD>, D = coaxial illumination port, VI = variable
iris, suffix = image format and mount (-16C = 16.5 mm C-mount, -28F = 28.5 mm F-mount, -5M = 2/3" 5 MP series).
HR designs target 5.5 µm pixels, SR and HR-5M 3.5 µm.

| Model | Mag | WD | F | Image | FOV on 2/3" (8.8 x 6.6) | FOV on 1.1" (14.1 x 10.3) |
|---|---|---|---|---|---|---|
| MML1-HR110DVI-16C | 1.0 | 110 | 10.5-22 | 16.5 C | 9 x 7 | n/a (1" max: 13 x 10) |
| MML1.5-HR110DVI-16C | 1.5 | 110 | 10-22 | 16.5 C | 6 x 4 | n/a |
| MML037-HR220DVI-28F | 0.37 | 220 | 7.6-22 | 28.5 F | 24 x 18 | 38 x 28 |
| MML055-HR220DVI-28F | 0.55 | 220 | 8-22 | 28.5 F | 16 x 12 | 26 x 19 |
| MML1-HR130VI-35F | 1.0 | 130 | 6.5-22 | 35 F | 9 x 7 | 14 x 10 |
| MML1.5-HR110VI-35F | 1.5 | 110 | 6.4-22 | 35 F | 6 x 4 | 9 x 7 |
| MML2-HR110DVI-43F | 2.0 | 110 | 8-22 | 43.5 F | 4 x 3 | 7 x 5 |
| MML3-HR110DVI-43F | 3.0 | 110 | 15-22 | 43.5 F | 3 x 2 | 5 x 3 |
| MML0275-SR130VI-18C | 0.275 | 130 | 8-22 | 18.5 C | 32 x 24 | 51 x 37 |
| MML1-SR65DVI-18C | 1.0 | 65 | 7-22 | 18.5 C | 9 x 7 | 14 x 10 |
| MML2-SR65DVI-18C | 2.0 | 65 | 8-22 | 18.5 C | 4 x 3 | 7 x 5 |

MML-HR-5M (2/3", C-mount, D and non-D versions): MML03-HR65(D)-5M 0.3x WD 65.1 F7; MML05 / 1 / 2 / 3 / 4-HR65(D)VI-5M
0.5-4x WD 65; MML014-HR110D-5M 0.14x WD 110 F4; MML03-HR110(D)-5M 0.3x WD 110 F7. MML-HR (1M, 5.5 µm): 0.5-6x at
WD 65, 0.5-6x at WD 110, 0.8x WD 255.7, 1x WD 244, 2-8x WD 220.

MML03-HR110D-5M / MML03-HR110-5M datasheet (2016): m 0.30, WD 110 (object distance 112), effective F 7.0, NA 0.021,
object-to-image 269.9 mm, tube 142.4 mm, front diameter 48 mm, DOF 6.2 mm (PCoC 0.04 mm), resolution 15.7 µm at
520 nm, telecentricity 0.110-0.126 deg, distortion 0.011-0.043 %, image circle 11 mm (2/3"), 212 / 209 g; the D
version has a light-guide port for coaxial light (MCEP / MCEL / MCEC, CV-CE). On a 2448 x 2048, 3.45 µm sensor
(8.45 x 7.07 mm): FOV 28.2 x 23.6 mm, 11.5 µm per pixel, so the optics (15.7 µm) limit resolution, not the sensor.
Brochure naming conflicts: the FOV table lists MML2-HR65DVI-18C and MML1-HR130VI-35F at WD 130, the spec tables
MML2-SR65DVI-18C and WD 132.

## Lens accessories

- Filters (M25.5 for UR/HR, M35.5 / M37.5 for SR/UR): bandpass BP470, BP525, BP635, BP660, BP850, BP880, BP940,
  polarizer PR032, shortpass SP700, longpass 830 and 6425, clear LP415. Bands and the IM00-FILTRKIT are in the lighting card.
- Spacers (close-up rings): LDS-0.5, LDS-1, LDS-20 (0.5, 1, 20 mm); LNC-XKIT set of 0.5, 1, 5, 10, 20, 40 mm.
- Adapters: LMF-ML-TUBE-F (F-mount with focus), LMF-ML-EXR-M35M39 (M35 to M39 for ML-5540-62M35); IS6900 uses
  ML-TUBE-M58 for the 65 MP camera.

## Optics math with worked examples

Symbols: s = sensor width (or height) in mm, FOV = field of view in the same direction, m = magnification, f = focal
length, WD = working distance from the lens front to the part, N = F-number, p = pixel size.

1. Magnification and FOV: m = s / FOV. Take the smaller m of the two axes so both fit. Sensor size = pixels x pixel
   size (2448 x 3.45 µm = 8.45 mm; 2048 x 3.45 µm = 7.07 mm). Telecentric: FOV = s / m at the lens WD.
2. Focal length: thin lens f = u x m / (1 + m) = u x s / (FOV + s), with u = object distance to the lens front
   principal plane (u = WD + an offset inside the lens). Pinhole shortcut: FOV = s x WD / f. Pick the nearest shorter
   standard focal length, then check FOV at the real WD with the lens datasheet or the camera FOV table.
   - Check against the LMC-ML-M0822UR datasheet: at WD 500 mm m = 0.016 (pinhole 8.8 x 500 / 8 = 550 mm FOV on 2/3",
     datasheet 8.8 / 0.016 = 550 mm). At WD 100 mm m = 0.071, FOV 124 x 93 mm, while the pinhole shortcut gives 110 mm:
     the front principal plane sits 16 mm inside this lens, so the shortcut is 10-15 % off at short WD.
3. Example: FOV 100 x 80 mm, about 300 mm WD, 2448 x 2048 x 3.45 µm sensor. m = min(8.45/100, 7.07/80) = 0.0845, so
   FOV 100 x 83.7 mm, 0.041 mm per pixel (24.5 px/mm). f = 300 x 0.0845 / 1.0845 = 23.4 mm: choose 25 mm (UR M2516UR
   on 2/3" sensors), object distance u = f (1 + 1/m) = 321 mm from the principal plane.
4. Minimum object distance (MOD): the catalog Min WD; closer focus needs a spacer. Thin lens: extension beyond
   infinity focus = f x m; with spacer t the range is about m = t/f to t/f + m_MOD. Example: M2516UR (f 25, m_MOD
   0.152) for m = 0.3 (FOV 28 x 24 mm on the 5 MP sensor) needs t of at least 25 x (0.3 - 0.152) = 3.7 mm; a 5 mm
   LNC-XKIT ring gives m about 0.20-0.35, u = 25 x (1 + 1/0.3) = 108 mm. With a spacer the lens no longer focuses to
   infinity; the catalog gives no image-quality data for spacers, so for high magnification consider a telecentric.
5. Depth of field: DOF = 2 N c (1 + m) / m^2 (c = allowed blur on the sensor; use the effective F-number without
   (1 + m) when a datasheet quotes "effective F"). Moritex datasheets use c = 0.04 mm: MML03-HR110 2 x 7 x 0.04 / 0.09
   = 6.2 mm (datasheet 6.200); M0822UR at MOD 2 x 2.2 x 0.04 x 1.071 / 0.071^2 = 37 mm (datasheet 36.5, consistent with
   f/2.2). For machine vision use c = 1-2 pixels: c = 2 x 3.45 µm = 0.0069 mm, so divide the datasheet DOF by about 6.
   Example 3 at f/4: 8.4 mm, at f/8: 16.8 mm. Stopping down 2 stops costs 4x light (longer exposure or brighter light).
6. Optical resolution: sensor Nyquist (lp/mm) = 1000 / (2 x p in µm): 2.2 µm 227, 2.74 µm 182, 3.45 µm 145, 4.5 µm 111,
   5.5 µm 91. Catalog resolving power: UR 200, SR 150, HR 130 lp/mm. Object-side limit of a telecentric about
   0.61 x wavelength / NA (MML03: 0.61 x 0.52 / 0.021 = 15.1 µm, datasheet 15.7 µm).

### Pixels per feature (resolution needed)

| Task | Rule | Source | Example on 2448 px width |
|---|---|---|---|
| Measurement / gauging | 10 pixels per required precision | Camera Resolution Advisor V1.1 ("factor 10") | precision 0.1 mm: 100 px/mm, FOV 24.5 mm |
| Defect / presence | 5 pixels across the smallest defect | Resolution Advisor ("factor 5") | 0.5 mm defect: 10 px/mm, FOV 245 mm |
| Guidance / location | 2 pixels per required precision | Resolution Advisor ("factor 2") | 1 mm: 2 px/mm, FOV 1224 mm |
| OCR | 20 pixels per character height | Resolution Advisor (OCR row) | 3 mm characters: 6.7 px/mm, FOV 367 mm |
| 1D barcode | symbol over 50 px long; recommended module "up to 1.6 pixels" wide and 50 px high (wording as printed); modules over 10 px slow decoding; contrast at least 32 grey levels; pixel aspect at most 1.35; quiet zone per symbology | In-Sight help ReadIDMax | 0.33 mm module at 1.6 px: 4.8 px/mm, FOV 505 mm |
| 2D code (DataMatrix, QR) | quiet zone of 1 module; Resolution Advisor example uses 6 pixels per module (an input, not a stated minimum) | ReadIDMax; Advisor | 48 x 48 code, 15 mm, 6 ppm: 288 px, 19.2 px/mm |
| Grid calibration | checkerboard squares at least 15 px; dots 15-30 px (found from 6 to 50 px; no-fiducial dots at least 10 px) | In-Sight help CalibrateGrid | 5 mm squares need at least 3 px/mm |

Motion blur (Resolution Advisor): max exposure = 2 pixels of travel, capped at 8 ms: t = 2 x (mm per px) / speed.
Example 3 at 30 m/min (500 mm/s): 2 x 0.041 / 500 = 0.16 ms. The Advisor also counts images needed to cover a large
FOV: images = roundup(required pixels / sensor pixels) per axis.

## Job design notes

- Start from the smallest feature and the tolerance, apply the pixels-per-feature rule, get px/mm, then FOV = sensor
  pixels / (px/mm); if FOV is smaller than the part, use a higher-resolution camera or several images.
- Then pick the lens: m = sensor / FOV, f from the WD (step 2); check Min WD, the lens image circle (2/3" lenses on
  2/3" sensors; SR or ZR for 1.1" and larger) and the camera fit table above.
- Keep a margin: lens catalog Min WD is the closest focus; FOV tables in camera cards are at given WDs; verify on the
  emulator with real images when possible (view_image / analyze_image).
- DOF: use c = 1-2 pixels, not the 0.04 mm datasheet value; if height varies, stop down and add light, or use a
  telecentric lens.
- Telecentric lenses for gauging of parts with height variation; pair with CV-NFL / MCBP collimated back lights or
  coaxial lights through the D port.
- State in the feasibility: camera, lens part number, WD, FOV, px/mm, the rule used, DOF at the chosen F-number, and
  exposure versus speed.

## Sources
- Accessories__Catalog_Standard_Lenses_5-2024.txt - Moritex Standard Lens Portfolio, Lit. MTXCAT-10-2023 (file name 5-2024; tables checked on rendered pages) - SR, UR, HR, FF tables, filters, spacers, adapters.
- Accessories__Telecentric Lenses.txt - Moritex MML-HR / MML-SR telecentric brochure, printed 2018-11 (FOV table read from a rendered page) - MML models, FOV, naming.
- Accessories__MML03-HR110D-5M_HR110-5M.txt - Moritex datasheet 0007, 2016-04-19 (PDF 2023-12) - MML03-HR110 optical data.
- Accessories__LMC-ML-M0822UR Datasheet.txt (2023), Accessories__drawing ml-m0822ur.txt, Accessories__LMC-ML-M0625UR Drawing.txt (2023-11) - M0822UR optical data, filter thread, dimensions.
- IS3800__Datasheet_IS3800_7-26-24.txt (IS3800DS-07-2024), IS3900__Datasheet_IS3900_EN.txt (DSIS3900-EN-05-2026), IS8900__Datasheet_IS8900_01-2025.txt (IS8900DS-EN-02-2025), IS6900__Datasheet_IS6900_EN.txt (ISVCDS-EN-05-2026), IS6900__IS6900_Reference_Manual.txt (2026-04-23) - lens to camera fits, lens covers, extra lens part numbers.
- In-Sight Vision Suite 26.2 help (ReadIDMax, CalibrateGrid topics, read through the connector) - barcode and calibration pixel requirements.
- Helpful Resources/Resolution Advisor/Camera Resolution Advisor V1.1.xlsx (Cognex tool, 2025-06) - factors 10 / 5 / 2, OCR 20 px, 2-pixel blur, 8 ms cap.
- Online check 2026-10 (web search of cognex.com): no published specs found for the ZR series or ML-U0618SR; cognex.com fetches were rate-limited.
