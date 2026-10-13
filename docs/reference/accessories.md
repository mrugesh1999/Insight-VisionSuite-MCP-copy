---
id: accessories
title: Accessories - power, I/O wiring, cables, mounts, filters and enclosures
covers: CPS-AC-POE1A-xx, ACC-QUINT-PS, Single IO Box, CKR-200-CBL-EXT, CCB-PWRIO-xx, CCB-PWRIO-xxR, CCB-PWRIOM8-S-xx, CCB-M8CONVTR, CCB-M8IO-8-05, CCB-M8IO-8-15, CCB-84901-2001, CCB-84901-2RBT, CCB-84901-2002, CCB-M12-12P5P, CCB-Y-AS-1, CCB-Y-AS-2, IVSL-5PM12-Jxxx, IVSL-M12-NSB, CCB-M12LTF, CCB-M12-5P, BKT-INS-01, ISB-7000-7K, ISB-7000-5K, DMBK-PVT-HPIT-380, BKT-IS8K-01, BKT-IS8K-02, DM100-UBRK-000, DM100-PIVOTM-01, DMBK-DMPIVOT-00, 280-BKT-ADAPT, BKT-RING-01-S, ENC-3800-TORCH-01, 42S-BQ, C2-BQ, 30S-AD, L7, 38S-PT1, TSE wiring guide, NPN/PNP wiring
sources: CPS-AC-POE1A-xx Datasheet (Phihong rev 2020-01-13); IOBox_Quick_Reference_v2 (2013); TSE Wiring Guide.docx (2024-10); RA Cables (CCB-PWRIO spec sheet); RA Power (CCB-PWRIO-05R drawing 185-1197R, 2013); RA Ethernet (drawing 300-10046-1R, 2017); M8 IO cable Straight-IP67 (CCB-M8IO-8, 2024-04); IVSL-5PM12-5 / J300 (SVL, 2007); BKT-RING-01-S 2D Drawing (rev 03, 2024-12); DM100-PIVOTM-01 (rev 04, 2019); pivot_mount_dimensions (rev 04, 2020); DM100-UBRK-000 (370-4003R, 2006); DMBK-DMPIVOT-00 (rev 04, 2021); ENC-3800-TORCH-01 (APG, 2023-06); 42S-BQ (APG, 2022-04); APG Enclosures folder (C2-BQ 2022-06, 30S-AD, L7-AX, 38S-PT1 2012); IS3900 Reference Manual (2026-04-23); IS3800 Reference Manual (2024-06-10); IS3800 Line Scan Reference Manual (2025-02-13); IS8900 Reference Manual (2025-05-08); IS6900 Reference Manual (2026-04-23); IS2800 Reference Manual (2023-10-10); datasheets IS3800 (07-2024), IS3900 (05-2026), IS8900 (02-2025), IS2800 (09-2023), IS6900 (05-2026)
---
# Accessories: power, I/O wiring, cables, mounts, filters and enclosures

Part numbers and wiring facts an engineer needs to power, wire, cable, mount and protect an In-Sight installation:
PoE injector and 24 V supplies, the legacy Single IO Box, breakout and Ethernet cables with pinouts and bend radii,
brackets and pivot mounts, and APG Vision enclosures. Lights, lenses and filters are in the lighting and lenses cards.

## Power

- In-Sight 3800 / 3900 / 8900 draw 24 V DC ±10 %, 2.0 A maximum; the 3800 / 3900 light port can add up to 1 A for an
  external light (camera cards, lighting card). With the 15 m breakout cable, full 24 V must be present at the cable
  leads while the camera runs (IS3800 and IS3900 manuals).
- ACC-QUINT-PS: power supply 100-240 V AC in, 24 V DC / 5 A out, DIN rail (IS6900 documents).
- PoE: IS8900 accepts Class III PoE (or 24 V, or USB-C 1.5 A); IS2800 Mini configurations accept PoE, the Multi Torch
  configuration does not (IS2800 manual 2023-10).
- CPS-AC-POE1A-xx = Phihong POE29U-1AT(PL)D-R, 30 W single-port IEEE 802.3at midspan injector, gigabit: AC 100-240 V
  (90-264 V, 47-63 Hz), 0.8 A max at 120 V / 0.55 A at 240 V, IEC 320 C14 inlet; output 54-57 V, 10-536 mA, 30 W on pins
  3,6 (+) and 1,2 (-); OCP 750 mA, latching OVP, short-circuit proof; -20 to +50 °C; 140 x 65 x 36 mm, 0.22 kg, shielded
  RJ45. LED: solid green = 802.3at/af device detected, blinking green = ready, fast amber/green = invalid load, slow
  amber/green = fault.
- TSE wiring guide (internal, 2024-10), power steps: measure 24 V at the supply first; switch off before wiring; check
  the terminal blocks for jumper bars (bridged sections) so +24 V and 0 V land on separate sections; camera cable red =
  +24 V, black = GND.

## I/O expansion and wiring

Single IO Box (quick reference v2, 2013): one IP65 wiring and power point for DataMan 300 / 302 / 303 / 503, Checker 4G
and In-Sight 7000 (the only In-Sight model listed; current In-Sight models are not listed). AC 88-264 V in (1.3 A at
115 V, 0.8 A at 230 V), 24 V DC out 1.75 A typical (42 W), 2.2 A max, short and overload protected; each 24 V terminal
has a 0.20 A self-resetting fuse. Inside: M12 reader connection selected by moving a header (pin remap for DM30x, DM503,
Checker, In-Sight 7000), input, output and encoder terminals, earth terminals, input-common jumper (must match the
trigger wiring style); outside: M12, RS-232 DB9 (DM30x only), AC inlet, four cable glands. Trigger wiring: red 24 V,
white IN 0 trigger, black ground, grey earth. Use CKR-200-CBL-EXT to wire a DM302 or DM503 to the M12. 1 kg, 0-40 °C,
IP65 only with every connector capped and the cover fitted. Hole pattern 206 x 82.3 mm, body 112 mm high, 77.5 mm deep,
132.3 mm including glands; mount flat on all four holes with glands pointing down.

Breakout cable CCB-PWRIO (M12-12 to flying leads; In-Sight 3800 / 3900 signal names, manuals 2024-06 and 2026-04):

| Pin | Signal | Wire | Pin | Signal | Wire |
|---|---|---|---|---|---|
| 1 | IN2 / HSOUT2 | yellow | 7 | +24 V DC | red |
| 2 | RS-232 TX | white/yellow | 8 | GND | black |
| 3 | RS-232 RX | brown | 9 | COMMON OUT | green |
| 4 | IN3 / HSOUT3 | white/brown | 10 | TRIGGER | orange |
| 5 | IN1 | violet | 11 | HSOUT0 | blue |
| 6 | COMMON IN | white/violet | 12 | HSOUT1 | grey |

IS8900 breakout CCB-PWRIOM8-S-xx (M8-8, 5 / 10 / 15 m): 1 HSOUT1 grey, 2 HSOUT0 blue, 3 GND black, 4 +24 V red, 5 COMMON
IN white/purple, 6 reserved purple, 7 IN0 orange, 8 COMMON OUT green. CCB-M8CONVTR converts M8-5 to M8-8.

NPN / PNP commons (TSE wiring guide, wire colours as above):
- PNP (sourcing) device: COMMON IN (white/violet) to 0 V, COMMON OUT (green) to +24 V.
- NPN (sinking) device: COMMON IN to +24 V, COMMON OUT to 0 V.
- Push button or photo eye (normally open): trigger (orange) to one contact, +24 V to the other.
- Indicator lamp (polarity matters): + to HSOUT0 (blue), - to 0 V (the guide uses the COMMON IN node, which is at 0 V in
  the PNP setup); in Vision Suite set HSOUT 0 to Programmed and drive it from Job.Pass.
- No output while triggering: check the camera is Online, that the device type (PNP or NPN) matches the common wiring,
  and where the common wires actually land (a frequent mistake).

## Cables

| Part | Description |
|---|---|
| CCB-PWRIO-05 / -10 / -15, -05R / -10R / -15R | M12-12 to flying leads, straight or right-angle, 5 / 10 / 15 m (IS2800, IS3800, IS3900) |
| CCB-PWRIOM8-S-xx, CCB-M8CONVTR | IS8900 breakout and M8-5 to M8-8 converter |
| CCB-84901-2001-xx | Ethernet X-coded M12-8 to RJ45, straight, 2 / 5 / 10 / 15 / 30 m |
| CCB-84901-2RBT-xx | same, high-flex, 2 / 5 / 10 m (bend radius 50.8 mm, IS3900 manual) |
| CCB-84901-2002-xx | same, right-angle, 2 / 5 / 10 m |
| CCB-M8IO-8-05 / -15 | M8 8-pin A-coded male to flying leads, 5 m / 15 m, 24 AWG, OD 5.5 mm, IPX7 mated; colours 1 red, 2 brown, 3 orange, 4 purple, 5 black, 6 blue, 7 yellow, 8 green (preliminary drawing 2024-04; target device not stated) |
| CCB-M12-12P5P-xx, CCB-Y-AS-1 / -2, CCB-M12-5P-1 / -5, CGE-CBL-FLEX-H-xx | IS6900 camera IO cable 5 / 10 / 20 m, area-scan Y-cables (M8 6-pin / Hirose HR10A 12-pin), light extension 1 / 5 m, RJ45 Ethernet |
| IVSL-5PM12-Jxxx, IVSL-M12-NSB-xxx, CCB-M12LTF-xx, ICQ-CB-0.5-IFL-M12, M-M12-xM-M12-1W-TR | light and trigger cables (lighting card) |
| CKR-200-CBL-EXT | Checker extension cable, used to wire DM302 / DM503 to the IO Box |

CCB-PWRIO details: spec sheet: black PVC jacket, IP67, 3 twisted pairs, copper, flame retardant, oil resistant,
silicone free, more than 2 million bend cycles, bend radius 5 x max cable diameter, -40 to 105 °C (the sheet describes it
for the In-Sight 7000). Right-angle drawing CCB-PWRIO-05R (185-1197R): 12 x 24 AWG (3 unshielded twisted pairs: brown +
white/brown, violet + white/violet, yellow + white/yellow; 6 singles), foil and tinned-copper braid (65 % minimum) with
26 AWG drain tied to the coupling nut, 2.0 A, 60 V AC / 75 V DC, OD 7.9 mm, gold-plated contacts.
Right-angle Ethernet drawing 300-10046-1R (2017): X-coded M12-8 to shielded RJ45, 5 m, CAT 5E 26 AWG 4-pair, shield to
coupling nut. Manuals: the M12 Ethernet wiring follows industrial M12 practice and differs from 568B; ground the cable
shield at the far end (switch with a grounded port, or add a ground wire).
Bend radius: IS3800 datasheet drawing and IS6900 manual: at least 10 x cable diameter (power 7.1 mm, Ethernet 7.1 mm,
light 7.5 mm on the 3800), bends starting at least 6 in from the connector (IS6900); the CCB-PWRIO sheet says 5 x.
Use the larger value.

## Mounts

| Part | For | Notes |
|---|---|---|
| BKT-INS-01 | IS3800, IS3900 | Bracket with M3, M4 and 1/4-20 holes; M3 screws max 0.90 N m (8 in-lb) |
| ISB-7000-7K / ISB-7000-5K | IS3800, IS3900 | Converter brackets (M3 socket head with wrench / Phillips flat head M3 and M4 screws) |
| DMBK-PVT-HPIT-380 | IS3800, IS3900 with Torch-HR | U-shaped bracket, M6 holes |
| BKT-IS8K-01 / BKT-IS8K-02 | IS8900 | 1/4-20 bracket / thermal cooling bracket with 1/4-20 holes |
| DM100-UBRK-000 | IS2800 (DataMan 100 bracket) | Universal bracket, St 37 steel galvanized (drawing 370-4003R, 2006) |
| DM100-PIVOTM-01 | IS2800 | Pivot bracket kit: pivot sub-kit + 2 x M3x6, 2 x M4x8, 2 x 1/4-20 x 3/8 socket head screws; base AISI 304 stainless, 3 mm, upright 58 ±1 deg, 25.4 ±1 mm hole spacing. Drawing label reads DM100-PIVOTM-00 |
| 280-BKT-ADAPT | IS2800 Multi Torch | Flat surface mounting plate adapter |
| DMBK-DMPIVOT-00 | DataMan (camera fit not stated) | "Assy kit DM": pivot with 0 / 15 / 45 / 90 deg marks, conductive slot nuts (rev 03), extra M3x12 screws with washers (rev 04, 2021) |
| BKT-RING-01-S | Moritex ring lights | "Moritex light bracket assy 36-70" (820-30073-002 rev 03, 2024): 130 x 90 mm plate, slotted adjustable arms, ring holder with 28 mm through hole and radial slots, M5 threads; kit adds 4 each M5x10 + M5 split washers, M3x8, M4x8, M5x8 socket head, M3x8 and M4x8 flat head screws (stainless) |
| 38S-PT1 | APG enclosures ("mount for 2800 ENC" by file name) | 316 stainless bracket, 30 deg adjustment slot (APG drawing 2012) |

Grounding (IS3800 / IS3900 manuals): ground the camera through a grounded fixture or a wire from the fixture to
frame / earth ground, attached to a bottom-plate mounting point, not to the front mounting points.

## Filters

Lens filters (Moritex IMxF series, MidOpt kit IM00-FILTRKIT) and integrated-torch filters (380-TORCH-BP450 / BP635,
280-TORCH-BP450 / BP635, DM150-BP470 / BP635) are listed with pass bands and lens thread sizes in the lighting card.
Covers: 380-TORCH-COVDIF / COVPOL / COVCLR / DOME, 380-TORCH-HR-COVDF / COVPL / COVCL, 280-TORCH-COVPOL / COVCLR / COVDIF /
DOME, C-mount lens covers COV-380-CMNT-15 / 45 / 60 / 75 and COV-7000-CMNT-LGX (30 mm extender).

## Enclosures (APG Vision drawings)

| Part | Rating | Construction and notes |
|---|---|---|
| ENC-3800-TORCH-01 (APG LD-GI) | IP69K, FDA washdown | For In-Sight 3800 with integrated light, air cooled: 316 SS body, acrylic window (ABR2 flow coat), silicone gasket, 6061 Al adapter, 2 x PG29 cord grips, 2 x 1/4 NPT air fittings, about 254 mm long, about 5.1 lb (2023-06) |
| 42S-BQ | IP68 | Sealed enclosure, 316 SS body and base, acrylic viewport, silicone gaskets, 5052 Al arm (37 mm on-centre), PG36 cord grip, internal 74.7 mm, about 7.0 lb (2022-04; filed with IS2800 documents) |
| C2-BQ | UL/cUL Class I Div 1 Group B, NEMA 4X/7/9, ATEX, IP68 | Explosion-proof housing: cast aluminium, glass viewport 83.9 mm, Buna-N gasket, 304 SS slotted 37 mm arm, 2 x 3/4 NPT, 112.2 mm internal diameter, about 7.0 lb (2022-06); camera fit not stated |
| 30S-AD | not stated | 316 SS body, polycarbonate viewport 58.4 mm, cord grip, 190.5 x 76.2 x 120.8 mm, 33 mm camera adjustment (2006); camera fit not stated |
| L7 | IP66 (configuration dependent) | For In-Sight 7000: 316 SS, glass or polycarbonate viewport, lens length 30 mm (spacers to bring the lens to the window), ring lights up to 65 mm lit diameter, split-insert gland passes the I/O, power and Ethernet cables with connectors, air cooling and air-curtain options |

IP ratings of the enclosures depend on correctly installed cord grips (APG notes); the ratings may change if the
installer machines the cable gland outside tolerance.

## Job design notes

- Power budget per camera: 24 V at 2 A plus up to 1 A for a light on the port; add heavier lights separately. Size the
  supply (for example ACC-QUINT-PS 5 A) for all cameras and lights, and check voltage at the end of long breakouts.
- PoE only where the model supports it (IS8900 Class III, IS2800 Mini); the 30 W 802.3at injector covers either.
- Wiring: decide NPN or PNP for each sensor and PLC input first, then set COMMON IN / COMMON OUT accordingly; trigger on
  the orange wire (TRIGGER / IN0). State the pin and wire colour in the feasibility.
- The Single IO Box is a legacy accessory (In-Sight 7000 era); for current cameras wire the breakout to terminals or
  use the PLC I/O.
- Cable runs: respect 10 x diameter bend radius, use high-flex (2RBT) Ethernet on moving parts, ground the shield at
  the switch end, keep cables away from high-current wiring.
- Mounting: rigid bracket for gauging; pivot mounts (DM100-PIVOTM-01, DMBK-DMPIVOT-00) for setting angle; BKT-RING-01-S
  to hold a Moritex ring light in front of the lens.
- Washdown or hazardous areas: APG enclosures (IP69K LD series for IS3800 with torch; C2 explosion-proof); confirm the
  window does not reflect the integrated light into the lens and that the lens fits the enclosure length.

## Sources
- Accessories__CPS-AC-POE1A-xx Datasheet.txt - Phihong POE29U-1AT(PL)D-R datasheet, rev 2020-01-13 - PoE injector specs.
- Accessories__IOBox_Quick_Reference_v2.txt - Cognex Single IO Box Quick Reference Guide, 2013 (dimension and layout pages read from the rendered PDF) - IO Box.
- Accessories/TSE Wiring Guide.docx - internal TSE wiring guide, 2024-10-02 (text extracted from the docx) - power and NPN/PNP wiring steps.
- IS3800__RA Cables.txt - CCB-PWRIO cable spec sheet (no date); Accessories__RA Power.txt - CCB-PWRIO-05R drawing 185-1197R rev B, 2013-04-11; Accessories__RA Ethernet.txt - drawing 300-10046-1R, 2017-05 (drawings read from rendered PDFs).
- Accessories__M8 IO cable Straight-IP67.txt - Sinbon drawing for Cognex CCB-M8IO-8-05 / -15, preliminary, 2024-04-08.
- Accessories__BKT-RING-01-S 2D Drawing.txt (820-30073-002 rev 03, 2024-12), Accessories__DM100-PIVOTM-01 .txt (1000002902 rev 04, 2019-07), Accessories__pivot_mount_dimensions.txt (1000002862 rev 04, 2020-03), Accessories__DM100-UBRK-000.txt / _Dimensions.txt (370-4003R rev A, 2006), Accessories__DMBK-DMPIVOT-00 PDF.txt (1000004415 rev 04, 2021-06) - brackets.
- IS3800__ENC-3800-TORCH-01 drawing.txt (APG, 2023-06), IS2800__42S-BQ.txt (APG, 2022-04); Helpful Resources/APG Enclosures PDFs C2-BQ (2022-06), ENC-30S-AD (2006), L7-AX, 38S-PT1 (2012), read as rendered pages - enclosures.
- IS3900__167857b97ec54baba5cc327d946085a1.txt (IS3900 Reference Manual 2026-04-23), IS3800__IS3800_Reference_Manual.txt (2024-06-10), IS3800__IS3800_Linescan_Reference_Manual.txt (2025-02-13), IS8900__IS8900_Reference_Manual.txt (2025-05-08), IS6900__IS6900_Reference_Manual.txt (2026-04-23), IS2800__IS2800_Reference_Manual.txt (2023-10-10) - breakout pinouts, grounding, bend radius, PoE, cables.
- Datasheets IS3800 (IS3800DS-07-2024), IS3900 (DSIS3900-EN-05-2026), IS8900 (IS8900DS-EN-02-2025), IS2800 (IS2800DS-09-2023), IS6900 (ISVCDS-EN-05-2026) - accessory part numbers and fits.
