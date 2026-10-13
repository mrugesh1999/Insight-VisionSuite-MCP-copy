---
id: lighting
title: Machine vision lighting, filters and light control
covers: lighting techniques (bright field, dark field, back light, dome, coaxial, diffuse, polarized, IR, UV), CEL-BA, CEL-BL, CEL-CX, CEL-DM3, CEL-DQH, CEL-DRW, CEL-RH, CEL-RL, ICELB, ICELBC, ICELR, ICELF, CV-R, CV-HR, CV-RLA, CV-DR, CV-FR, CV-BA, CV-CX, CV-CE, CV-FL, CV-NFL, IMC-, MG-Wave, MLEF-A015G2DT, MLEK-A230W, QBR3, QRL3, QBL3, IVSL-L300, light cables, IM00-FILTRKIT, bandpass filters, In-Sight light port, strobe, overdrive, HR94SC mirror
sources: Catalog_Cognex_Lighting_EN (PDF 2026-05-13); Catalog_Lighting_EN_04-2024_Rev02 (Moritex 04-2024 Rev02); Moritex_Ring-Lights_Datasheet_10-2024 (RingLights-DS-9-2024); Moritex_Standard-Back-Lights_Datasheet_10-2024 (BackLights-DS-9-2024); ICELF-200X200x-00 / 400X400x-00 Datasheet (Effilux, 2019-09); IM00-FILTRKIT Datasheet (MidOpt FK100-27); QBR3 / QRL3 / QBL3 drawings (CCS, 2017); IVSL-5PM12 and IVSL-L300 (SVL, 2007); IMC- drawings (2024-04); Front-Surface-Mirrors-Specification-Sheet (03/13); Catalog_Standard_Lenses_5-2024 (MTXCAT-10-2023); IS3900 Reference Manual (2026-04-23); IS3800 Reference Manual (2024-06-10); Datasheet_IS3800 (IS3800DS-07-2024); IS3800 Line Scan Reference Manual (2025-02-13); In-Sight3800L Installation Guide v1.1 (2025-05-01); IS6900 Reference Manual (2026-04-23); Datasheet_IS3900 (DSIS3900-EN-05-2026); IS2800 Data Sheet (IS2800DS-09-2023); IS8900 Reference Manual (2025-05-08); Camera Resolution Advisor V1.1.xlsx (2025-06)
---
# Machine vision lighting, filters and light control

Choosing the lighting technique, the light (Cognex CEL smart lights, Cognex ICEL industrial lights, Moritex CompaVis
24 V and MG-Wave constant-current lights), colour and lens filter, and how the light is powered and strobed from an
In-Sight camera. Use it for the lighting part of a feasibility and whenever a job needs an external light.

## Technique selection guide

| Technique | Geometry and effect | Use for (per sources) | Watch out (general practice) | Part families |
|---|---|---|---|---|
| Bright field, direct | Light near the lens axis; defects show dark on a bright surface | Non-reflective parts, general purpose (Moritex: "when in doubt, start with bright-field") | Hot spots on shiny parts | CEL-RH, CV-R, MDRL, MDRL-NS, ICELR, QRL3, integrated Multi Torch / Torch-HR |
| Diffuse / shadowless bright field | Built-in diffuser or flat emitting ring; soft, even light | Shiny metals and plastics prone to hot spots; OCR on brushed metal, caps, battery surfaces | Lower contrast on matte texture | CEL-DRW, CEL-DQH, CV-HR, CV-FR, MSRL, diffuser plates (CV-DF, MDF) |
| Dark field / low angle | Glancing light (0, 15 or 30 degrees); flat areas stay dark, edges and relief light up | Embossing, scratches, surface flaws, chamfers, particles on shiny surfaces | Must sit close to the part (catalog: used at a short WD) | CEL-RL, CV-RLA (30, 15 deg), CV-RLA-00 (0 deg), CV-DR (diffuse low angle), MLRL, MSLL, bar lights at a low angle |
| Bar / oblique | Directional bar at any angle, bright or dark field | IC marking, solder, connector pitch, flexible print, large areas | Shadows from one side | CEL-BA, ICELB, CV-BA, MBRL, MHBC (WD 300-1000 mm curves), MBRC, QBR3, IVSL-L300 |
| Dome | Fully diffuse light from a hemisphere | Curved or glossy parts; MSDC "uniform illumination without glare" | Size grows with the part (CEL-DM3 up to 300 mm) | CEL-DM3, MSDC, 380-TORCH-DOME / 280-TORCH-DOME attachments |
| Coaxial (on-axis) | Light through a beam splitter along the lens axis | Highly reflective flat parts: wafers, glass panels, LCD alignment marks, characters on wafers | Tilted or curved surfaces go dark | CEL-CX, CV-CE (for MML telecentric), MCEC / MCEL / MCEP (via MML coaxial port) |
| Simulated coaxial | Diffuse on-axis box with glass panel | QFP/SOP leads, metal plate surface, ceramic packages | Glass adds optical path: MSCL-xx24 adds 6.8 mm, other MSCL 1.2 mm | CV-CX, MSCL (+ MLM light control film) |
| Back light | Part between light and lens; silhouette | Presence/absence of features and voids, silhouette gauging, liquid level in bottles, IC pins | Only the outline is visible | CEL-BL, CV-FL, ICELF, MDBC, MDBL, MEBL, QBL3 |
| Collimated / narrow-angle back light | All light within 15 degrees off-axis (CV-NFL) or collimated (MCBP) | Metrology and high-accuracy silhouette gauging, "often paired with telecentric lenses" | Needs alignment with the optical axis | CV-NFL, MCBP, CV-LC-FL light control film on CV-FL |
| Polarized | Polarizer on the light, analyzer on the lens, rotated to cut glare | Glare from glass, metal or liquid | Costs light | 380-TORCH-COVPOL, 380-TORCH-HR-COVPL, 280-TORCH-COVPOL, CV-PL, MPL + ML-PL, IMPF-PR032 |
| Line light | Tightly focused line, high intensity | Line scan (one line, microsecond exposures) | Must align with the sensor line | MLNC 100-300 mm (white/red), Moritex CV-LN 50-150 mm (white), EffiLux EL 200-300 mm (ICELB-CL-x00-KIT converts the bar), EffiLux Effiline3 up to 3,000 mm (3800L guide v1.1) |
| Structured light | Projected pattern or laser line | 3D height | Not covered by the local lighting sources; 3D laser profiling is the In-Sight L38 (see the L38 card) | none listed |

## Colours, wavelengths and matching filters

| Colour | Wavelength in the sources | Notes from sources | Matching lens filter (catalog band) |
|---|---|---|---|
| Red | CEL 620-630 nm; ICEL 625 nm; MCEP red dominant 620.5-645 nm (peak 636.9, dominant 625.6) | Moritex ML-R64-27 sharp-cut filter (M27 lens thread) "effective in preventing ambient light" with red lighting | IMRF-BP635 (615-645 nm), IMRF-BP660 (640-680 nm), 380-TORCH-BP635, 280-TORCH-BP635, DM150-BP635 (Mini 6.2 mm lens), MidOpt BP635/BP660 |
| Blue | CEL 460-475 nm; ICEL 465 nm; MCEP 460-490 nm (peak 459.0, dominant 463.6) | | IMBF-BP470 (425-495 nm), 380-TORCH-BP450, 280-TORCH-BP450 (450 nm), DM150-BP470, MidOpt BP470 |
| Green | MG-Wave 520-550 nm (no CEL or ICEL green; CV-NFL has green) | Multi Torch (IS2800) has green | IMGF-BP525 (500-555 nm), MidOpt BP525 / BP550 |
| White | CEL 5300-8500 K by series; ICEL 5500 K; MCEP 4500-10000 K | Use with colour cameras | No bandpass. IMGF-SP700-25.5 shortpass passes 405-690 nm (blocks NIR) |
| IR | 850 nm (ICELBC-100IR, ICELB-300IR-00, ICELR-100IR-00, MDRL-CIR16/31, MSRL-CIR20, MDBL-CIR70, CV-BA-42X15IR, CV-FL-100X100 IR, CV-FR-102X33 IR, CV-R-50x28-75 IR); 940 nm (MCEL-CIR8-940) | Moritex: high contrast for items hard to see in visible light; works through materials that transmit IR; prints can become invisible (only the substrate pattern remains); gold reflects about 1.7x more at 850 nm than at 500 nm; best with an IR-capable lens and camera | IMIF-BP850 (820-910), IMIF-BP880 (845-930), IMBF-BP940 (928-955), IMIF-83025.5 longpass (845-1100), MidOpt BP850 |
| UV | 365 nm (ICELB-100PUV-365), 405 nm (MCEL-CUV8-405) | Moritex: fluorescence, dirt on glass substrates, dust; prints invisible under IR can be visible under UV; use a camera that responds to UV | not stated |

General practice (not from the listed documents; verify on samples): with a mono camera, features the colour of the
light look bright and complementary colours dark; a bandpass filter matched to the light rejects most ambient light.
Check the camera spectral response (camera card) before choosing IR or UV.

Filter hardware:
- Moritex lens filters (MTXCAT-10-2023): M25.5 (UR, HR) and M35.5 / M37.5 (UR, SR); also ICRF-6425 longpass 640-680 nm,
  IMPF-LP415-25.5 clear 415-1100 nm, IMPF-PL032-25.5/RS polarizer. IMCF-BP550 is printed as "Visible 405-690 nm".
- IM00-FILTRKIT = MidOpt FK100-27 kit: BP324, BP470, BP525, BP550, BP590, BP635, BP660, BP850, PR032, LA120, a 115 mm
  square polarizing sheet for the light, and step rings for M25.5, M27 and M30.5 filter threads. Fits UR and HR lenses
  (M25.5); not SR lenses (M35.5 / M37 / M55). Pass bands of the kit filters are not stated in the local datasheet.
- Integrated torches: 380-TORCH-BP450 / BP635 (IS3800 datasheet 07-2024 and IS3900 datasheet 05-2026; the IS3800
  manual 2024-06 names the blue one 380-TORCH-BP470), 280-TORCH-BP450 / BP635 (IS2800), DM150-BP470 / BP635 (IS2800 Mini,
  6.2 mm lens only).

## Cognex CEL smart lights (Cognex Lighting catalog, 2026-05)

All: 24 V, M12 5-pin, 0-40 °C; blue 460-475 nm, red 620-630 nm, white CCT per series. Plug and play on the In-Sight
light port with automatic discovery in Vision Suite, intensity set in software, overdrive up to 3x. "Rated power" has no
printed unit (values consistent with W). Listed in the IS3900 and IS6900 documents ("over 90 smart lights").

| Series (type) | Size code: light area (mm), rated power B / R / W | Modes |
|---|---|---|
| CEL-BA (bar, 5800-7300 K) | 41X16: 41x16, 1.7/1.3/1.7; 80X16: 80x16, 3.4/2.7/3.4; 119X16: 119x16, 5.1/4/5.1; 122X30W (white only): 122x30, 6.6; 242X30: 242x30, 15.5/9/15.5 | All continuous + overdrive, except 242X30B and 242X30R overdrive only |
| CEL-BL (back light, 5500-7000 K) | 27X27: 2.8/1.1/2.8; 51X51: 4.4/4.2/4.4; 83X75: 5.2/5.5/5.2; 160X120: 17.4/16.6/17.4; 224X170: 33.7/30.2/33.7 | 160X120 and 224X170 overdrive only |
| CEL-CX (coaxial, 5500-7000 K) | 20: 20x20, 2.1/2.2/2.1; 50: 50x48, 10.5 | 50B, 50R overdrive only; 50W continuous + overdrive |
| CEL-DM3 (dome, 6500-8000 K) | 80: 8 W, 95x80x46 mm; 150: 24 W, 166x150x80.8 mm; 285: 48 W, 300x285x140.5 mm (light area printed 45x20, 116x35, 250x55) | 150 and 285 overdrive only |
| CEL-DQH (diffuse square, 5500-7000 K) | 48: 42x42, 6.2; 120: 114x114, 16.8 | 120 overdrive only |
| CEL-RH (ring, 6500-8500 K), OD x ID | 42-65: 42x18, 2.3/1.8/1.9; 50-75: 50x28, 2.6/1.8/2.6; 50-90: 50x25, 2.9/1.8/2.6; 74-60: 74x35, 5.4/5.2/5.4; 90-70: 90x50, 6.3; 120-90: 120x50, 11.3/11/11.3; 210-60: 210x145, 28.8 | 210-60 overdrive only |
| CEL-DRW (diffuse ring, 5300-6800 K) | 150: 166x116, 19.2 | overdrive only |
| CEL-RL (low-angle ring, 6500-8500 K) | 75-00: 75x39, 2.4/1.3/3.3; 100-30: 100x66, 9.5/7.7/9.5; 120-00: 120x86, 4.4/2.6/5.7 | continuous + overdrive |

Part number = series-size + colour letter, for example CEL-RH-74-60R, CEL-BL-51X51W.

## Cognex ICEL industrial lights (same catalog)

| Part numbers | Type | Light area (mm) | Rated power | Other |
|---|---|---|---|---|
| ICELBC-100BL / -100IR / -100RD / -100SW, ICELB-100PUV-365 | bar | 100x45 | 20 | 465 / 850 / 625 nm / 5500 K / UV 365 nm; 135x49x51 mm, 360 g |
| ICELB-200R-00, ICELB-200W-00 | bar | 200x45 | 40 | 660 g |
| ICELB-300B-00 / IR-00 / R-00 / W-00 | bar | 300x45 | 60 | 960 g |
| ICELR-100B-00 / IR-00 / R-00 / W-00 | ring | OD 104 x ID 72 | 72 | 151x119x41 mm, 400 g, IP65 (IP50 with polarizer) |
| ICELF-200X200R-00 / R-C39 / W-00 / W-C39 | back light | 200x200 | 30 | 239x239x43.2 mm, 1900 g |
| ICELF-300X300R-00 / R-C39 / W-00 / W-C39 | back light | 300x300 | 65 | 3500 g |
| ICELF-400X400W-00 / W-C39 | back light | 400x400 | 110 | 5000 g, two M12 connectors |

ICELB/ICELR: 24 V, M12 4-pin, IP50 (bar), 0-40 °C. ICELF: IP5X (catalog) / IP50 (ELF datasheet), 0-50 °C, continuous or
overdrive. The catalog says models drawing less than 24 W are plug and play on the In-Sight light port; by that rule only
the 20 W ICELBC-100xx and ICELB-100PUV-365 qualify, all others need an external 24 V supply. The -C39 suffix is not
explained in the sources.

ICELF (Effilux ELF datasheet, 2019-09): homogeneity above 90 %, integrated controller, T-nut slots, 500 mm cable. M12:
1 brown +24 V, 2 white n/a, 3 blue GND, 4 black AIC (analog dimming 0-24 V, 0.3-10 mA; must be connected; on 400x400 it is
on the connector nearest the edge). The datasheet also lists blue and IR; the Cognex catalog only red and white.

## Moritex CompaVis (CV-, 24 V constant voltage)

Cognex part numbers are IMC- plus the CV size and -M for the M12 version (drawings: IMC-FL-100X100#-M = CV-FL-100X100#-M12,
IMC-NFL-83X75#-M, IMC-HR-116X66#-M, IMC-RLA-100X70-#-M, IMC-R-90X50-70#-M, IMC-BA-389X36#-D-M = CV-BA-389X36#-DF-M12).
Connector JST SMR-03V-B or M12 male; M12 pinout: 1 +V (red/brown), 2 NC, 3 -V (black/blue), 4 NC, so there is no strobe or
intensity pin: dim or strobe by switching the supply (MLEF controller or a trigger cable). 0-45 °C. Power in W for R / B / W
(2024 datasheets where they exist, otherwise the catalog).

| Series | Sizes and power R/B/W (W) |
|---|---|
| CV-R high-angle ring (OD x ID - angle) | 32x10-70: 0.9/1.7/1.7; 42x18-65: 1.5/2.7/2.7 (catalog only); 50x28-75: 0.7/2.6/2.8 (IR 2.8); 70x35-90: 1.5/5.5/5.5; 90x30-75: 5.3/9.3/10.3; 90x50-70: 3.5/6.2/6.4; 120x58-52: 3.1/13.1/13.5 |
| CV-HR high-power diffuse ring, IP67 | 166X116: 22/23/23 (RGBW 24); 116X66: 13/15/15 (RGBW 16) |
| CV-SQ square ring | 56X56X30: 1.0/2.5/2.6 (catalog) |
| CV-RLA low angle 30 or 15 deg | 74X48-30: 2.2/5.6/5.3; 100X70-30: 1.8/8.7/8.4; 132X96-15: 2.5/7.1/7.2 |
| CV-RLA-00 zero angle | 75X46: 0.5/2.5/2.8; 96X60: 0.7/3.1/3.5; 200X170: 2.0/5.9/6.1 |
| CV-DR diffuse low angle (40 mm high) | 100X73: 1.7/5.0/5.8; 136X109: 1.7/8.6/8.4; 180X153: 2.3/10.3/11.6 |
| CV-FR flat ring | 102X33: 1.2/3.3/3.2 (IR 1.3); 125X44: 2.3/3.8/4.0 |
| CV-BA bar | 42X15: 0.8/1.4/1.5 (IR 0.9); 74X27: 1.8/3.9/3.8; 82X15: 0.7/2.8/2.7; 130X15: 1.0/4.5/4.4; 200X15: 1.7/6.8/7.2 |
| CV-CX simulated coaxial (FOV) | 75X46X40 (26x28 mm): 1.5/2.2/2.1; 94X60X58 (32x36): 1.1/6.4/6.2; 120X84X79 (50x50): 4.9/5.8/6.1 |
| CV-CE coaxial for MML lenses | 14X8: 0.4/0.8/0.8, tip ø8, lit area ø6, L-shaped cable |
| CV-FL back light, 15 mm thick | 27X27: 0.6/1.4/1.5; 51X51: 4.5/5.9/6.3; 63X60: 1.2/3.4/3.2 (catalog); 83X75: 4.7/7.2/6.9; 100X100: 3.5/10.4/9.9 (IR 8.6); 230X230: 25.0/24.0/24.2 |
| CV-NFL narrow-angle back light (R/B/W/G) | 27X27: 0.7, B/W/G 1.7; 51X51: 1.0 / 2.9; 63X60: 1.2 / 3.4; 83X75: 4.7 / 5.8; 100X96: 8.0 / 9.9; 150X146: 17.4 / 21.7; 230X230: 19.5 / 24.4 |

Accessories: CV-AD adapter, CV-DF diffuser, CV-PL polarizer (with a polarizer on the lens), CV-LC-FL light control film
(collimates a CV-FL for sharper edges). Cables: JST or M12 extensions 1-5 m (M- = robot cable), 2-way and 4-way branch
cables, strobe trigger cable M-M12-*M-M12-1W-TR. Controllers: CV-DPS-DD-72-1 (1 channel, no specs in sources),
MLEF-A015G2DT (2 channel).
Naming conflicts: the 2024 ring datasheet writes CV-R-90x30-75 and CV-R-120x58-52, the catalog CV-R-90X30-80 and
CV-R-120X58-50 (same power values); prefer the 2024 datasheet.

## Moritex MG-Wave (constant current, AC controller)

Driven by an MLEK-A230W controller, not by the camera light port; rated current 0.03-2.3 A per light. Series: MDRL direct
ring (ID 10-50 mm; MDRL-C35 long-WD version needs 65 mm or more, about 200 mm on reflective parts), MLRL low-angle ring,
MSRL / MSLL shadowless rings, MDQL square bar, MBRL bar, MHBC high-power bar (42x150, 42x300 white), MSDC dome (OD 156),
MSCL simulated coaxial, MCBP collimated back light, MDBC / MDBL / MEBL back lights, MBRC chip bar, MLNC line light, MCEP
spot, MCEC / MCEL coaxial for MML lenses, IR and UV versions. Rules: the sum of rated currents on one controller must not
exceed its capacity (MLEK-A230: 2.3 A; example MDRL-CR31 0.36 A + MDRL-CW28 0.31 A = 0.67 A); no branch cables; MLEK does
not drive MCEP.

## Other lights in the library

- CCS drawings (2017): QBR3-200030x-00 bar (body 213x34 mm), 24 V, 13 W (R, G, B, IR) / 17 W (W); QRL3-090050x-00 ring
  (90 OD, 50 ID, 20 high), 11 W / 13 W (W); QBL3-030030x-00 back light (emitting area 28x31 mm), 1.6 W. All 500 mm cable,
  M12: 1 brown +, 2 NC, 3 blue -, 4 NC.
- Smart Vision Lights: IVSL-L300 linear light (2007 drawing: 306 x 76.5 x 33.2 mm, two M12). SVL 5-pin M12: 1 brown
  +24 V, 2 white NPN strobe (GND = on), 3 blue GND, 4 black PNP strobe (5 V or more = on), 5 gray 0-10 V intensity; if
  unused tie gray to brown. Light output follows the strobe pulse width; strobe held on = continuous.

## Light control, power and wiring

### In-Sight light port (LIGHT connector, M12 5-pin)

| Pin | Signal | Wire |
|---|---|---|
| 1 | +24 V DC | brown |
| 2 | Intensity control (analog 0-10 V) | white |
| 3 | GND | blue |
| 4 | Strobe (active low 0 V / active high +12 V, polarity set in Vision Suite) | black |
| 5 | Chassis | not connected |

- Current: IS3900 manual 2026-04: 1 A maximum, 750 mA average. IS3800 datasheet 07-2024 and IS3800 manual spec table:
  24 V at 1.0 A max; the IS3800 manual connector notes say 750 mA max. Design to 750 mA continuous, 1 A peak. The 2024
  IS3800 documents do not mention the CEL smart-light mode.
- Intensity and strobe pins are control signals only, never power. Analog lights use 0-10 V intensity; smart (CEL)
  lights use 0-24 V. Set Camera Configuration > Light Port Configuration to match the light ("Cognex Ecosystem Smart
  Light (24V Digital)" or analog); a mismatch can damage the camera or the light (IS3900 manual).
- IS3800L line scan: light port enabled by firmware 25.1.0 or later, up to 18 W (750 mA at 24 V) per the 3800L
  installation guide v1.1 (2025-05); the Feb 2025 line scan manual still says not supported. IS8900: no light
  connector; strobe a light from a breakout HSOUT. IS6900: the light connector is on the camera Y-cable (CCB-Y-AS-1 /
  -2); with CEL smart lights the IO cable may be at most 10 m, with a 20 m cable the controller cannot power CEL lights
  (external power or separate lighting).
- Cables (IS3900 manual 2026-04): IVSL-5PM12-J300 / J500 / J1000 / J2000 yellow (supports intensity control);
  IVSL-M12-NSB-300 / 1000 / 2000 black (intensity control, standard SVL lights); CCB-M12LTF-xx gray 0.5/1/2/5 m (no
  intensity control); CCB-M12-5P-1 / -5 light extension 1 m / 5 m; trigger cables ICQ-CB-0.5-IFL-M12 (black M12-M12 with
  in-line capacitor, 0.5 m; the IS3800 documents say 2 m) and Moritex M-M12-1M-M12-1W-TR / M-M12-3M-M12-1W-TR. Trigger
  cables let the camera strobe lights that have no strobe input.

### External controllers

- MLEF-A015G2DT (CompaVis): 24 V DC ±10 %, 1.8 A max input, 2 channels, DIN rail, IP20, 800 g, 0-45 °C. Modes: PWM
  continuous (100 kHz, 250 steps, 30 W total), STB strobe 1.1-10.0 ms in 0.1 ms steps (15 W per channel, 1.25 A), STBO
  strobe overdrive 10-1000 µs in 10 µs steps, up to 40 V / 4.0 A, duty cycle limit 10 %, about 2.5x the PWM brightness.
  Trigger input 5-24 V DC, response under 10 µs; control by panel, Ethernet (TCP) or 8-bit parallel; extension or branch
  cables up to 10 m.
- MLEK-A230W (MG-Wave): AC 100-240 V, 1 or 2 channels, 2.3 A total; 1LR / 2LR analog 0-5 V, 1LRD / 2LRDB 8-bit digital;
  opto-isolated ON/OFF input and error output.

## Integrated lighting (details in the camera cards)

IS2800: Multi Torch RGBW, Mini (R, B, W, IR), Mini HPIL (R, W); exposure up to 10 ms internal light, 200 ms external.
IS3800 / IS3900: Multi Torch RGBW-IR, Torch-HR red or white; diffused, clear, cross-polarized covers and a dome.

## Front-surface mirror (fold the optical path)

HR94SC spec (03/13): thin-film mirror on 3-6 mm glass, flatness 12/12/2" (fringes power / irregularity per 2"), minimum
reflectance at 45 deg 91.5 % at 400 nm, 94.0 % at 450-500 nm, 93.5 % at 550, 91.5 % at 600, 89.0 % at 650, 85.0 % at
700 nm; NIR not stated. Size ±1.0 mm; 10 mm border outside the clear aperture.

## Job design notes

- Pick geometry first, then colour and filter, then size: the light must cover the FOV evenly at its working distance
  (datasheets give distribution curves per WD; low-angle lights only work close to the part).
- In a feasibility, state light family, size, colour, light WD, accessories and power: camera light port (CEL; ICEL
  under 24 W; small CV- lights with a trigger cable) or external 24 V supply plus controller.
- Port budget 1 A peak / 750 mA average at 24 V; larger lights (ICELF, ICELB-200/300, ICELR, CV-HR, MG-Wave) need their
  own supply, triggered from the strobe pin or a high-speed output. Overdrive-only CEL lights must be strobed.
- Motion: the Cognex Camera Resolution Advisor limits blur to 2 pixels: max exposure = 2 x (mm per pixel) / speed, capped
  at 8 ms. Example: 0.041 mm/px at 30 m/min (500 mm/s) gives 0.16 ms, so plan strobe or overdrive light.
- Ambient light: bandpass filter matched to the light (IMRF-BP635 for 625 nm, IMIF-BP850 for 850 nm), short exposure.
- Glare: diffuse (dome, CV-HR, CEL-DRW), coaxial for flat specular parts, or crossed polarizers.
- Edge Learning / AI tools are sensitive to lighting changes: keep light, distance and exposure fixed between training
  and run time.

## Sources
- Accessories__Catalog_Cognex_Lighting_EN.txt - Cognex Lighting catalog, PDF 2026-05-13 (newest, no lit. number) - CEL and ICEL data, plug and play, 3x overdrive, under-24 W rule.
- Accessories__Catalog_Lighting_EN_04-2024_Rev02.txt - Moritex lighting catalog 04-2024 Rev02 (fine print "as of July 2019") - MG-Wave, CompaVis, techniques, IR/UV, MLEK, MLEF, cables.
- Moritex__Moritex_Ring-Lights_Datasheet_10-2024.txt (RingLights-DS-9-2024), Moritex__Moritex_Standard-Back-Lights_Datasheet_10-2024.txt (BackLights-DS-9-2024) - CV- power values, bright/dark field, pinout, IMC- names.
- Accessories__ICELF-200X200x-00 Datasheet.txt, Accessories__ICELF-400X400x-00 Datasheet.txt (identical Effilux datasheet, 2019-09), ICELF-200X200R-00 drawing (2019-01) - ICELF pinout and AIC.
- Accessories__IM00-FILTRKIT Datasheet.txt (MidOpt FK100-27); Accessories__Catalog_Standard_Lenses_5-2024.txt (MTXCAT-10-2023) - filters.
- Accessories__QBR3-200030x-00.txt, Accessories__QRL3-090050x-00.txt, Accessories__backlight_dimensions.txt (CCS, 2017); Accessories__IVSL-5PM12-5.txt / IVSL-5PM12-J300.txt and Accessories__IVSL-L300-xxx Drawing.txt (SVL, 2007); IMC- drawings (2024-04).
- Accessories__Front-Surface-Mirrors-Specification-Sheet.txt - HR94SC 03/13 (tables read from the rendered PDF).
- IS3900__167857b97ec54baba5cc327d946085a1.txt - In-Sight 3900 Reference Manual 2026-04-23 - light connector, 1 A / 750 mA, smart vs analog mode, light and trigger cables.
- IS3800__IS3800_Reference_Manual.txt (2024-06-10), IS3800__Datasheet_IS3800_7-26-24.txt (IS3800DS-07-2024), IS3800__IS3800_Linescan_Reference_Manual.txt (2025-02-13), IS3800__In-Sight3800L_InstallationGuide_v1.1.txt (2025-05-01) - IS3800 light port, 3800L light port (18 W), line light suggestions.
- IS6900__IS6900_Reference_Manual.txt (2026-04-23), IS6900__Datasheet_IS6900_EN.txt (ISVCDS-EN-05-2026) - CEL on IS6900, 10 m IO cable limit.
- IS3900__Datasheet_IS3900_EN.txt (DSIS3900-EN-05-2026), IS2800__In-Sight-2800-Data-Sheet.txt (IS2800DS-09-2023), IS8900__IS8900_Reference_Manual.txt (2025-05-08) - integrated lights, filters.
- Helpful Resources/Resolution Advisor/Camera Resolution Advisor V1.1.xlsx (Cognex tool, 2025-06) - 2-pixel blur rule, 8 ms cap.
