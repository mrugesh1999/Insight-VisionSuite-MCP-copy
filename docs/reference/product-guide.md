---
id: product-guide
title: Cognex vision portfolio - choosing an In-Sight family
covers: IS2800M, IS2801M, IS2801C, IS2802M, IS2802C, IS3801M-IS3816C, IS3802L, IS3804L, IS3901M-IS3925C, IS6900X-2, CIC-A023 to CIC-A65 cameras, IS8900M-IS8912C, ISL38-33, ISL38-50, ISL38-100, ISL38-300, ISL38-500, ADV182M, ADV182C, In-Sight 2000, In-Sight SnAPP, In-Sight 7000, In-Sight 8000, In-Sight 9000, In-Sight D900, In-Sight 3D-L4000, 3D-A5000, VisionPro, VisionView, OneVision, DataMan
sources: Vision Product Guide.pdf (PGV-09-2023-EN); Cognex Product Guide.pdf (CPG-EN-09-2023); In-Sight-2800-Data-Sheet.pdf (IS2800DS-09-2023); Datasheet_IS3800_7-26-24.pdf (IS3800DS-07-2024); Datasheet_IS3800-LineScan_01-2025 2.pdf (IS3800LSDS-EN-02-2025); Datasheet_IS3900_EN.pdf (DSIS3900-EN-05-2026); Datasheet_IS6900_EN.pdf (ISVCDS-EN-05-2026); Datasheet_IS8900_01-2025.pdf (IS8900DS-EN-02-2025); In-Sight-L38-Datasheet.pdf (L38DS-02-2025); RelNotes_ISDK_EN.pdf (2023-05-23); In-Sight Emulator 26.2.0 camera model list; cognex.com Advantage 182 press release (2023-05-31, via web search)
---
# Cognex vision portfolio - choosing an In-Sight family

A map of the Cognex machine vision range for picking the camera in a feasibility: which In-Sight family fits which
application (resolution, speed, colour, AI, 3D, line scan), the model ranges with the codes the 26.2 emulator uses, and
which families the connector can build spreadsheet jobs for. The two product guides date from September 2023 and miss the
newer families, so model data below comes from the newest local datasheets (dates in the Sources).

## Quick chooser

| Application need | First choice | Why / alternative |
|---|---|---|
| Simple error proofing, presence/absence, sorting, text with built-in light and autofocus; EasyBuilder users | In-Sight 2800 | Up to 2 MP, 45 Hz, Edge AI; only the IS2802 runs spreadsheet jobs |
| General 2D inspection, gauging, OCR, codes at speed, integrated multi-colour light | In-Sight 3800 | 1.6-16 MP, up to 125 fps, HDR+, Edge AI, IP67 |
| Many tools per trigger, highest embedded speed, 25 MP, Advanced AI, EtherCAT, fast image offload | In-Sight 3900 | 1.6-25 MP, up to 125 fps (250 binned), 8 GB job memory, 2.5 GbE |
| Very large FOV or fine detail (up to 65 MP), remote camera heads, GPU AI | In-Sight 6900 controller with Cognex Industrial Cameras | 2.3-65 MP, 16 GB, NVIDIA GPU, IP40 controller |
| Smallest footprint, machine builders, regulated (21 CFR Part 11), PoE | In-Sight 8900 | 0.5-12 MP, 205 g, IP40, PoE or 24 V |
| Continuous webs, unwrapping cylinders, very long or moving parts, encoder sync | In-Sight 3800 Line Scan | 1K/2K/4K modes, up to 169 kHz, mono |
| Height, volume, flatness, 3D bead width and height | In-Sight L38 (laser 3D) | 33-1082 mm FOV, 2D and 3D Edge AI |
| Embedded vision in life-science OEM equipment | Advantage 182 | Edge learning and rule-based tools; EasyBuilder only for the connector |
| Code reading only | DataMan barcode readers | Not a vision system (one line below) |

Colour: every area-scan family above has M (mono) and C (colour) models; on the IS3800 and IS8900 the colour model runs
at a lower frame rate, on the IS3900 at the same rate.

## Current In-Sight Vision Suite families

Codes are those of the In-Sight Emulator 26.2.0. Frame rates are maximum at full resolution.

| Family | Models: resolution, max fps mono/colour | Sensor | Optics and light | AI | Spreadsheet | Protection |
|---|---|---|---|---|---|---|
| In-Sight 2800 (2023) | IS2800M 720x540 (SVGA, mono only); IS2801M/C 1440x1080; IS2802M/C 1920x1080; up to 45 Hz | 1/2.8" CMOS, 2.8 um | Multi Torch RGBW light with 8/12/16 mm (IS2802: 12/16 mm) autofocus HSLL or manual lens; IS2800/2801 Mini with 6.2 mm HSLL (R/B/W/IR light) or 16 mm HSLL (high-power R/W) | ViDi EL (-SA all, -SC Classify only) | IS2802 only | IP67 |
| In-Sight 3800 (2024) | IS3801 1440x1080 125/52; IS3803 2048x1536 47/30; IS3805 2448x2048 32/21; IS3808 2840x2840 24/12; IS3812 4096x3000 22/11; IS3816 5320x3032 18/8 | Global shutter; 3.45 um (01-05), 2.74 um (08-16); 1/2.3" to 1.1" | C-mount, HSLL autofocus or manual; Multi Torch RGBW + IR, Torch-HR red or white for long range; HDR+ | ViDi EL Classify, Segment, Read | yes | IP67 |
| In-Sight 3800 Line Scan (2025) | IS3802L (2K), IS3804L (4K); modes 1K 14 um 87 kHz, 2K 7 um 169 kHz, 4K 3.45 um 84 kHz; up to 16376 lines per image | 1" CMOS, mono | C-mount only, external light; 2 encoder inputs (10-30 V, 500 kHz) | -SA all tools, -SR rule-based | yes | IP67 |
| In-Sight 3900 (2026) | IS3901 1440x1080 125 (250 binned to 720x540); IS3905 2448x2048 32 (3 MP and 1.6 MP modes); IS3916 5320x3032 28; IS3925 5320x4600 21; colour same fps | Global shutter; 3.45 um (01, 05), 2.74 um (16, 25); up to 1.2" | C-mount, HSLL or manual; integrated RGBW + IR; HDR+, SurfaceFX | Edge AI; Advanced AI on OneVision-enabled models | yes | IP67 |
| In-Sight 6900 Vision Controller (2026) | IS6900X-2 with CIC cameras: 1920x1200 (2.3 MP), 2448x2048 (5 MP), 4096x3000 (12.3 MP), 4504x4504 (20.2 MP), 5328x4608 (24.4 MP), 9344x7000 (65 MP); mono or colour; camera frame rates not stated in the datasheet | Global shutter, 5GigE; 3.45 / 2.74 / 3.2 um | C-mount (65 MP: M58), external CEL lights and smart lighting | Edge AI, Advanced AI; GPU (NVIDIA Jetson); EdgeAISegment GPU from 26.2 | yes | IP40, 0-30 C (40 C with airflow) |
| In-Sight 8900 (2025) | IS8900 800x600 142/100; IS8902 1920x1200 86/49; IS8905 2448x2048 47/29; IS8912 4096x3000 21/10 | Global shutter, 2.74 um | C-mount or HSLL; no integrated light listed | -SA all tools, -SR rule-based | yes | IP40 |
| In-Sight L38 3D (2025) | ISL38-33, -50, -100, -300, -500; 1920 points per profile; up to 7 kHz (10 kHz binned, windowed) | Laser line, blue 450 nm or red 640 nm (-33 blue only), class 2M | Near to far FOV 33-39, 55-90, 75-180, 95-460, 405-1082 mm | 2D and 3D Edge AI (-SA), rule-based (-SR); 3D BeadInspect | yes | IP65 |
| Advantage 182 | ADV182M, ADV182C | not in local documents | modular hardware | edge learning, 5-10 training images | no (EasyBuilder) | not stated |

Other datasheet facts for comparisons:

- **Processing and memory:** IS3800 4 GB, 7.2 GB flash; IS3800 LS 1 GB image memory; IS3900 8 GB job memory, 128 GB
  flash, "4X faster" than previous generation; IS6900 16 GB, 256 GB (about 50,000 5 MP images); IS8900 7.5 GB job memory;
  L38 8 GB RAM, 32 GB storage.
- **Ethernet:** IS3800 and IS3800 LS 2 x GbE; IS3900 1 GbE industrial port (PROFINET, EtherNet/IP, EtherCAT, SLMP,
  Modbus TCP) plus 2.5 GbE data port; IS6900 2 x 5 GbE ports plus one 1 GbE data/configuration port and one 1 GbE industrial
  Ethernet port (also EtherCAT); IS8900 and L38 1 x GbE;
  IS2800 Ethernet with PROFINET, EtherNet/IP, SLMP, OPC UA.
- **I/O:** IS3800/IS3900 1 trigger, up to 3 inputs and 4 outputs with the breakout cable; IS6900 2 triggers, 4 inputs,
  4 high-speed and 4 low-speed outputs; IS8900 1 input, 2 outputs; IS2800 2 in, 2 out, 2 configurable.
- **Power:** 24 V DC +/- 10 % on all; IS8900 also PoE Class III or USB-C; IS3800/IS3900 supply 24 V 1 A to an external
  light; IS6900 6 A max.
- **IS3800 part numbers** carry a tier letter after M/C (P performance, S standard, X max); the datasheet does not
  quantify the difference.
- **Part 11:** the IS8900 datasheet lists 2800, 3800, L38 and 8900 as 21 CFR Part 11 ready.

## Older In-Sight families (2023 product guides)

Not in the 26.2 emulator list, so the connector cannot build or test spreadsheet jobs for them. The SDK notes place
In-Sight 7000 Gen2, 8000 and 9000 on In-Sight Explorer firmware 6.3.2.

| Family | Resolution | Max acquisition | Lenses | Lighting | AI | Protection |
|---|---|---|---|---|---|---|
| In-Sight 2000 vision sensor | up to 1.2 MP (1280x960) | 75 fps | S-mount, autofocus | integrated | rule-based only | IP65 |
| In-Sight SnAPP sensor | up to 1.6 MP (1440x1080) | 45 fps | S-mount, autofocus | integrated | pre-trained AI (ViDi EL) | IP67, PoE |
| In-Sight 7000 | up to 5 MP (2448x2048) | up to 217 fps | C-mount, S-mount, autofocus | integrated, external via light connector | no | IP67 |
| In-Sight 8000 | up to 5 MP (2448x2048) | up to 217 fps | C-mount | none | no | IP40, PoE, 75.5 x 35 x 32 mm |
| In-Sight 9000 | 12 MP (4096x3000) area; line scan 2048 x up to 16,384 lines (32 MP) | 14 fps; 66K lines/s | C-mount | external via light connector (area scan) | no | IP67 |
| In-Sight D900 | up to 5 MP (2592x1944) | up to 51 fps | C-mount, S-mount, autofocus | integrated, external | deep learning and ViDi EL | IP67 |

## 3D systems

| System | Models | Clearance (mm) | Measurement range (mm) | FOV near / far (mm) | X / Z resolution (um) | Rate | Software |
|---|---|---|---|---|---|---|---|
| In-Sight L38 | -33 / -50 / -100 / -300 / -500 | 93 / 92 / 130 / 180 / 600 | 44 / 106 / 235 / 745 / 1100 | 33-39 / 55-90 / 75-180 / 95-460 / 405-1082 | X 17.2-20.3 / 28.6-46.9 / 39.1-93.8 / 49.5-239.6 / 213-574; Z 1.7-2.7 / 2.5-6.9 / 4.4-25.9 / 6.9-147.5 / 42-302 | 7 kHz (10 kHz) | Vision Suite |
| In-Sight 3D-L4000 | IS3D-L4050 / L4100 / L4300 | 92 / 130 / 180 | 106 / 235 / 745 | 55-90 / 75-180 / 95-460 | as L38 -50 / -100 / -300 | 4 kHz (6 kHz) | Vision Suite |
| 3D-L4000 with VisionPro | VP 3D-L4033 / 4050 / 4100 / 4300 | 93 / 92 / 130 / 180 | 44 / 106 / 235 / 745 | 33-39 to 95-460 | as above | 4 kHz (6 kHz) | VisionPro, Cognex Designer |
| 3D-A5000 area scan | 3D-A5120 / 5060 / 5030 / 5005 | 1000 / 1400 / 1465 / 299.3 | 1000 / 400 / 80 / 12 | 900x675-1760x1320 / 520x390-645x490 / 280x210-285x216 / 60x44-65x46 | X 626-1223 / 361-454 / 195-200 / 42-44; Z 414-1656 / 338-690 / 178-213 / 7-8 | 200 ms per 3D image, 1.5 million points | VisionPro, Cognex Designer |

The L38 -33 to -300 geometry and resolution match the 3D-L4000 equivalents; the L38 has 1920 points per profile (the
2023 guide gives 2000 points for the 3D-L4000) and a higher scan rate. All 3D units are IP65.

## Software and AI tiers

- **In-Sight Vision Suite:** EasyBuilder (point-and-click) and Spreadsheet (cell-based, advanced) in one tool; VisionView
  Web is the HMI panel.
- **Edge learning / Edge AI:** pre-trained networks running on the camera; trained with 5-10 images per class in seconds
  to minutes. Tools: Classify, Segment, Read, Anomaly Detect.
- **Advanced AI (OneVision):** cloud or central training and model management, deployed to OneVision-enabled IS3900 and
  to the IS6900 (few-sample classification with 10-20 images).
- **Deep learning:** VisionPro Deep Learning (PC) and In-Sight D900; hundreds to thousands of images.
- **VisionPro:** PC-based library with rule-based, deep learning and edge learning tools.
- Rule-based tool families named in the guides: PatMax and PatMax RedLine, bead, edge, histogram, measurement, colour,
  ID (IDMax, PowerGrid, Hotbars), OCR; imaging: HDR+ and SurfaceFX.

**Barcode readers:** DataMan fixed-mount (80, 280, 370, 380, 580), handheld (8700 series) and verifiers (475V, 475VS,
8072V, In-Sight 7905V) handle code reading and grading; use them when no inspection is needed.

## Job design notes

- **Resolution:** mm per pixel = FOV width / horizontal pixels (for example 100 mm on an IS3805 = 0.041 mm/px). Check the
  smallest defect against it before choosing between 1.6, 5, 12 or 25 MP.
- **Match the emulator to the customer images** by image size: 720x540 IS2800M; 1440x1080 IS2801, IS3801, IS3901;
  1920x1080 IS2802; 1920x1200 IS8902; 800x600 IS8900; 2048x1536 IS3803 (or IS3905 3 MP mode); 2448x2048 IS3805, IS3905,
  IS8905; 2840x2840 IS3808; 4096x3000 IS3812, IS8912; 5320x3032 IS3816, IS3916; 5320x4600 IS3925. Use C models for
  colour images.
- **Speed:** the full-resolution frame rate caps the trigger rate; job time usually dominates. Colour IS3800 and IS8900
  models acquire slower than mono.
- **AI licence:** quote -SA (all tools) when the job uses Edge AI; -SR is rule-based only; IS2802 -SC has EL Classify only.
- **Spreadsheet:** only IS2802 in the 2800 family; Advantage 182 and the older families are not spreadsheet targets for
  the connector.
- **Environment:** IP40 units (IS8900, IS6900 controller) need protection in washdown or dusty areas; IS2800, IS3800,
  IS3900 are IP67 with the right cover, L38 IP65.
- **Conflict:** the 2023 guides list the IS3800 at "up to 5 MP, up to 200 fps"; the July 2024 datasheet gives 1.6-16 MP
  and 125 fps maximum at full resolution (IS3801M). Use the datasheet; 200 fps was probably a reduced image area (not
  stated).

## Sources

- General/Vision Product Guide.pdf - Machine Vision product guide, PGV-09-2023-EN (Sept 2023) - family overview, 2D specification table (rendered pages 11-12 checked), 3D specification tables, software and AI definitions.
- General/Cognex Product Guide.pdf - Cognex product guide, CPG-EN-09-2023 - portfolio, AI definitions, barcode reader line.
- IS2800/In-Sight-2800-Data-Sheet.pdf - IS2800DS-09-2023 - IS2800 models, sensor, lenses, lights, I/O, product IDs.
- IS3800/Datasheet_IS3800_7-26-24.pdf - IS3800DS-07-2024 - IS3800 model table (rendered page 15 checked), memory, I/O, tiers.
- IS3800/Datasheet_IS3800-LineScan_01-2025 2.pdf - IS3800LSDS-EN-02-2025 - line scan modes, line rates, encoder, product IDs.
- IS3900/Datasheet_IS3900_EN.pdf - DSIS3900-EN-05-2026 - IS3900 models, frame rates, memory, Ethernet, AI tiers.
- IS6900/Datasheet_IS6900_EN.pdf - ISVCDS-EN-05-2026 - controller specs, CIC camera table, Advanced AI.
- IS8900/Datasheet_IS8900_01-2025.pdf - IS8900DS-EN-02-2025 - IS8900 models, frame rates, power, Part 11 list.
- L38/In-Sight-L38-Datasheet.pdf - L38DS-02-2025 - L38 specifications and product IDs.
- IS2800/RelNotes_ISDK_EN.pdf - In-Sight SDK 6.1.1 release notes, 2023-05-23 - firmware 6.3.2 for 7000 Gen2, 8000, 9000.
- In-Sight Emulator 26.2.0 (Cognex.InSight.Liger.Emulator.dll camera model constants) - model codes, including IS6900X-2 and ADV182M/C.
- cognex.com Advantage 182 press release, 2023-05-31 (read through a web search summary; cognex.com pages returned HTTP 403 to the fetch tool) - purpose and 5-10 training images. Gaps: Advantage 182 resolution and frame rate; current status of the older families was not confirmed online.
