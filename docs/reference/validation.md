---
id: validation
title: Job validation, 21 CFR Part 11 and AI performance testing
covers: Job Validation panel, EasyBuilder Job Validation step, System Validation utility, RJV, GJV, GSV, CJV, /api/system-validation, audit logging, user access levels, 21 CFR Part 11, EU GMP Annex 11, IQ/OQ/PQ, deep learning validation, Edge AI training image counts, train/test split, confusion matrix, false reject rate, false accept rate, overkill, underkill, precision, recall, F1, cost function, Knapp test, repeatability testing, two-tier inspection
sources: In-SightVisionSuite_JobValidation_v1.0.pdf (v1.0, 2025-04-14); In-SightVisionSuite_JobValidationEZBuilder_v1.2.pdf (v1.2, 2025-08-04); Whitepaper_21-CFR-Part-11.pdf (WP-21CFRPT11-EN-04-2025); WP_DL_Validation_EN 1 1.pdf (DLVAL-EN-03-2022); WP_EdgeLearning.pdf (WPEL-EN-04-2023); In-Sight Spreadsheet 26.2.0 help (revision 26.2.0.88, 2026-08-08); In-Sight 8900 datasheet (IS8900DS-EN-02-2025); In-Sight 3800 datasheet (IS3800DS-07-2024); In-Sight 6900 datasheet (ISVCDS-EN-05-2026); In-Sight L38 datasheet (L38DS-02-2025)
---
# Job validation, 21 CFR Part 11 and AI performance testing

How In-Sight supports regulated (pharma, medical device) inspections, how to set up Job Validation and System
Validation, and how to measure an inspection honestly: which images train the job, which are held out, and which
numbers (confusion matrix, false reject and false accept rates, timing) go into a feasibility or acceptance report.

## 21 CFR Part 11 essentials

- FDA rule for electronic records and signatures. It applies when electronic records replace paper, or when both are
  kept and the electronic one is relied on for regulated activities. It does not apply to records outside FDA regulation
  or to paper records.
- "Controls for closed systems" relevant to vision systems and barcode readers:

| Paragraph | Topic | What the system must provide |
|---|---|---|
| (a), (h) | Validation | Accurate, reliable, consistent intended performance; detect invalid or altered records; check the source of data input or instructions |
| (e) | Audit trails | Secure, computer-generated, time-stamped record of operator actions that create, modify or delete records |
| (f), (g) | Operational and authority checks | Enforce permitted sequencing; only authorised people use the system |
| (k) | Control systems | Control of system documentation: operation, maintenance, revision and change control |

- Equivalents: EU GMP Annex 11, Japan PMDA electronic record / electronic signature ordinance, China NMPA rules. Part 11
  is the most explicit.
- Qualification: performance qualification (PQ) proves the system with test samples of known result; installation and
  operational qualification (IQ, OQ) are normally the manufacturer's (end user's) job, often documented with an
  integrator. The vision supplier provides the features that make PQ possible.
- Cognex states its systems are not medical devices and are not FDA cleared; AI systems ship untrained.
- The IS8900 datasheet lists In-Sight 2800, 3800, L38 and 8900 as "21 CFR Part 11 ready".

## In-Sight features that map to Part 11

| Need | In-Sight feature | Since |
|---|---|---|
| Validation | Job Validation panel (Spreadsheet) | 25.1.0 |
| Validation | Job Validation application step (EasyBuilder) | 25.2.0 |
| Validation | System Validation utility (valid / invalid flag with invalidating events) | 25.1.0 |
| Validation, remote | Native Mode RJV, GJV, GSV, CJV | 26.1.0 |
| Audit trail | Audit Logging (on by default; download, or syslog forwarding over TLS to a server) | 24.3.0, extended 24.4.0, 25.1.0, 25.3.0 (cell names) |
| Authority checks | Access levels Full, Elevated (25.1.0), Protected, Locked; Single Sign-On (24.4.0); HTTPS WebHMI (25.1.0); minimum password strength (26.2.0); Services & Ports (25.3.0) | as listed |
| Change control | Compare Jobs (25.2.0); backups; audit log of cell expressions, states, names, values, job load/save, online/offline, Edit* controls, TrainPatMaxRedLine, EdgeAI tools, utilities | as listed |

Access: downloading the audit log and enabling forwarding need Full access; System Validation needs the Admin / Full
role; Protected users can run but not configure Job Validation and cannot save jobs from the WebHMI; Locked users
only see job results and unprotected WebHMI elements.

## Job Validation (Spreadsheet panel and EasyBuilder step)

Job Validation runs the job on a stored image set with known answers and compares named result cells with expected
values. If every actual value matches, the job validates.

**Prerequisites.** Job saved as .jobx and loaded on the camera; test images on the camera file system (Cognex suggests
writing them with WriteImage the first time) or on an FTP server; ideally separate "good" and "bad" folders; a list of the
reasons each image should pass or fail.

**Set-up.**
1. Name every cell the test needs: editable settings (EditInt etc.) and results. Only named cells appear in the dialogs.
2. Job Validation tab > gear icon > Images: browse to the image folder on the device (or tick Use FTP Server and Test).
3. Variants: one per recipe or product; most jobs need a single variant.
4. Setup Actions (optional): write values to named settings before the test, in a set order.
5. Setting Tests (optional): check that named settings hold the expected value without writing them (for example that no
   tool was removed from the final pass/fail).
6. Select the images for the variant (all or some).
7. Result Tests: choose named result cells; numeric results such as a measured width can have a tolerance.
8. The dialog runs the images and shows Actual (A). Accept each value individually (or Accept All) to make it the Expected
   (E) value. Accept only values that agree with the ground truth.
9. Cleanup Actions (optional): restore settings, reset counters.
10. Save the job to the camera, then Run. States: Valid, Invalid (some A differ from E), Error (named cell or image
    missing; not the same as a #ERR cell), NotRun. Selecting a test shows a confusion matrix (JobPass or ClassLabel) with
    recall, precision and F-score. EasyBuilder can export the set (... > Export Job Validation Set) for another job or PC.

**Limits.** The RJV and CJV commands are refused while the camera is Online (-1). The Job Validation button is disabled when the
emulator is used through the WebHMI (26.2 known issue). To repair a failing test, re-accept expected values one by one.

## System Validation and remote status

- Utility options: enable; current state; manual state change; "Successful Job Validation validates system"; changes that
  invalidate the system: Spreadsheet cells, job change, acquisition settings, Online/Offline, Sensor menu, and the
  utilities Restart, Restore, Startup Settings, Network Settings, Factory Reset, Audit Logging, Serial Configuration. A
  failed Job Validation always invalidates the system.
- Web API: `http://<camera IP>/api/system-validation/state` returns JSON with 1 validated, 0 invalidated, -1 disabled;
  `/api/system-validation/config` lists the criteria. The state is also readable inside the spreadsheet.
- Native Mode (26.1.0+), note the codes differ from the web API:

| Command | Returns |
|---|---|
| RJV run job validation | 1 passed, -3 ran but failed, -1 camera Online, -4 error (no job or validation set), 0 unrecognised |
| GJV last result | 1 passed, -3 failed, -2 not run yet or still running, -4 error |
| GSV system validation | 1 valid, -1 invalid, -2 disabled, -3 error |
| CJV cancel | 1 cancelled or nothing running, -1 Online, -4 error |

## Validating AI inspections (deep learning and Edge AI)

From the Cognex deep learning validation whitepaper (2022), unless marked otherwise.

- **Phases:** planning (agreed, realistic goals: fewer escapes, less scrap, or process feedback), data collection and
  ground-truth labelling, optimisation, factory acceptance test (FAT).
- **Ground truth:** consistency matters more than precision; if people disagree, the model cannot. Manual inspection
  results are a starting point only (inconsistent, biased). A Knapp test (same known parts shown repeatedly to several
  inspectors who do not know they are tested) grades inspectors and gives a consensus label, but uses small, unrealistic
  sets and repeats shared blind spots. Best: a trusted expert who confirms that the decision can be made from the image
  alone and settles every disagreement.
- **Data:** avoid synthetic defects (they teach wrong locations); remove them once real defects exist. Keep collecting
  rare defects and keep labels current as specifications, variants, lighting and tools drift. Check each line, variant
  and defect type separately, not only the total. Cross-validate: train on different slices, test on the rest; results
  should agree, otherwise suspect labels or missing defect types.
- **Optimisation is not validation:** training sets over-represent defects on purpose (example: 500 good, 282 bad), so
  their statistics are not production performance. FAT must use the true defect distribution.
- **Testing:** statistical testing (thousands of parts over a long period, run in parallel with current inspection,
  disagreements settled by the expert) is the only truly accurate qualification. Repeatability testing (a small set run
  many times over a short period) is often the only option for a new line, but its defect mix and appearance are
  unrepresentative; follow it with a statistical test.
- **Absolute vs relative:** absolute compares with ground truth (for example a 98 % target); relative compares with
  current manual or vision inspection (96 % may be acceptable if people reach 92 %). Agree which one applies.
- **Measurements:** neural networks are not pixel-accurate; size rules (for example any defect over 10 mm2) need an
  end-to-end chain such as segmentation followed by blob, caliper or histogram tools, qualified as a whole.
- **Two-tier inspection:** parts scoring in a grey zone between thresholds go to a human, which cuts both escapes and
  scrap and builds a labelled set of hard cases.

## Metrics to report

Convention (whitepaper): a defect (NG) is the positive class. TP = NG called NG, TN = OK called OK, FP = OK called NG
(false reject, overkill, scrap), FN = NG called OK (false accept, escape, underkill).

| Metric | Formula | Notes |
|---|---|---|
| False reject rate (FRR) | FP / (TN + FP), per actual OK | independent of the test mix |
| False accept / escape rate (FAR) | FN / (TP + FN), per actual NG | independent of the test mix |
| Overkill (whitepaper) | FP / all parts | depends on the defect share in the set |
| Underkill (whitepaper) | FN / all parts | depends on the defect share |
| Accuracy / error | (TP + TN) / all; error = 1 - accuracy | misleading when NG is rare |
| Precision | TP / (TP + FP) | of parts rejected, share truly bad |
| Recall (sensitivity) | TP / (TP + FN) = 1 - FAR | share of bad parts caught |
| F1 | 2 x precision x recall / (precision + recall) | balances both; Job Validation calls it F-score |
| ROC / AUC, loss graph | | separability, and over/under-fitting during training |

Whitepaper example (actual 500 OK, 282 NG; FP 8, FN 5): overkill 8/782 = 1.0 %, underkill 5/782 = 0.6 %, accuracy
(492 + 277)/782 = 98.3 %, precision 277/285 = 97.2 %. Per class: FRR 8/500 = 1.6 %, FAR 5/282 = 1.8 %, recall
277/282 = 98.2 %, F1 = 97.7 %.

Conflicts in the whitepaper: its "recall" is TN / (TN + FN) = 492/497 = 99.0 % (that is the negative predictive value),
giving its F1 of 98.1 %; it calls F1 a geometric mean although the formula is the harmonic mean; its overkill fraction is
printed upside down (the example uses FP / total). The In-Sight Job Validation help uses the standard per-class
definitions (recall = correct class i / labelled class i, precision = correct class i / predicted class i). Report the
standard definitions above and name them.

Grey-zone example (whitepaper validation set of 200 OK and 282 NG images not used for training, three threshold
settings; average processing time 105.1 +/- 20.1 ms):

| Thresholds | OK: good / grey / bad | NG: good / grey / bad | FRR | FAR | To human | F1 |
|---|---|---|---|---|---|---|
| single threshold | 195 / 1 / 4 | 4 / 1 / 277 | 2.0 % | 1.4 % | 0.4 % | 0.98 |
| wide grey zone | 108 / 92 / 0 | 0 / 25 / 257 | 0 % | 0 % | 24.3 % | 0.78 |
| narrow grey zone | 187 / 11 / 2 | 3 / 4 / 275 | 1.0 % | 1.1 % | 3.1 % | 0.97 |

**Cost function:** unit cost = overkill x scrap cost + underkill x escape cost. Example: case A overkill 5.8 %,
underkill 0.2 % (F1 94.3 %); case B 0.9 % and 0.6 % (F1 98.5 %). With scrap 1 and escape 50 currency units, A costs
0.158 and B 0.309 per part, so the lower-F1 setting wins. Start by maximising F1, add the cost function once the system
works.

## Train and test split recipe

How many training images (sources in brackets):

| Tool | Minimum | Typical guidance |
|---|---|---|
| EdgeAIClassify | no fixed number; label until Model Health is high (help) | 5-10 per class; as few as 2 per class for simple, distinct classes (edge learning whitepaper, IS3800 datasheet) |
| EdgeAISegment | at least 5 labelled images per class; the first trained image must carry a label (help, known issue) | 5-10 per class |
| EdgeAIAnomalyDetect | at least 2 OK and 1 NG (help) | OK images that span normal variation; fixture the input image |
| EdgeAIRead, User-Trained | at least 3 images, every expected character labelled (help) | keep samples few: each sample costs memory and retraining time (23.1.1 note) |
| Advanced AI few-sample classification (IS6900 / OneVision) | | 10-20 images (IS6900 datasheet) |
| L38 3D Edge AI | | 5-10 labelled images (L38 datasheet) |
| Deep learning (VisionPro Deep Learning, D900) | | hundreds to thousands (edge learning whitepaper) |
| Rule-based job | | the images used to place regions and set thresholds are the development (training) set |

Steps for the connector (items marked GP are general statistical practice, not from a Cognex document):

1. **Label first.** Classes = OK plus each NG type (and each variant). Labels come from the customer's expert; images
   nobody can judge go to an "unknown" set used for neither training nor scoring (the whitepaper database keeps 35 such
   images apart).
2. **Group duplicates (GP).** Several images of the same physical part, or burst triggers, are one group; a group goes
   wholly to training or wholly to test, otherwise the test flatters the job.
3. **Pick the training set.** Meet the tool minimum, cover every class, line, variant and defect type, and include the
   extremes: darkest and brightest good part, position limits, the mildest real defect. Over-representing defects in
   training is normal. For rule-based jobs develop on the training images only.
4. **Hold out the rest.** Everything not used for development is test data, scored once with the final job. If the job
   is changed after looking at test failures, those images become development data (GP): say so in the report or get new
   images.
5. **Size the test honestly (GP).** With N test images of a class and zero errors, the 95 % upper bound on that error rate
   is 1 - 0.05^(1/N), roughly 3/N: 10 images about 26 %, 20 about 14 %, 30 about 10 %, 50 about 6 %, 100 about 3 %, 300 about 1 %. A small
   customer set proves feasibility, not a production rate; plan a statistical FAT for that.
6. **Report per class**, then project to production with the expected defect share p (GP): false rejects per part
   = FRR x (1 - p), escapes per part = FAR x p.
7. **Measure timing** on the test images: mean and maximum total inspection time (Speed_TotalMs) per image, on the target
   model where possible (emulator times differ). Discard the first Edge AI run after a restart. Keep the trigger interval at
   least 1.5x the job time.
8. **Validate on the target platform.** EL Segment trained on the emulator gives different results on a camera; an
   In-Sight 6900 model must be retrained on the controller to use the GPU.
9. **Hand over as Job Validation.** Copy the test images to the camera in good / bad folders, use named Result_* cells as
   result tests and Setting_* cells as setting tests, accept expected values from the labels.

Report contents: image counts per class (total, train, test, unknown), test confusion matrix (rows actual, columns
predicted, plus a grey-zone column if used), FRR and FAR as counts and percentages with the zero-error bound, precision,
recall, F1, accuracy, the training-set result shown separately as a sanity check only, timing, and the limits of the
sample.

## Job design notes

- Name every setting and result cell (Setting_*, Result_*): Job Validation and System Validation only see named cells.
- Keep a fixed validation image set on the camera and a Result_Pass cell, so RJV / GJV / GSV can be used by the PLC or
  MES at shift start or after changeovers.
- For Part 11 projects quote a Part 11 ready family (2800, 3800, L38, 8900 per Cognex), enable audit forwarding to the
  customer's syslog server, define access levels, and pick the System Validation invalidating events with the customer's
  quality team.
- Edge AI in the emulator needs the CodeMeter USB dongle or a cloud licence; without it the AI part of a job cannot be
  trained or tested on the PC.

## Sources

- ISVS Tools/Validation/In-SightVisionSuite_JobValidation_v1.0.pdf - In-Sight Vision Suite Job Validation, v1.0, 2025-04-14 - spreadsheet workflow, variants, setup/cleanup actions, System Validation states and web API, user control.
- ISVS Tools/In-SightVisionSuite_JobValidationEZBuilder_v1.2.pdf - EZBuilder Job Validation, v1.2, 2025-08-04 - EasyBuilder step (25.2.0), setting tests, tolerances, export of the validation set.
- ISVS Tools/Validation/Whitepaper_21-CFR-Part-11.pdf - Ensuring 21 CFR Part 11 Compliance, WP-21CFRPT11-EN-04-2025 - scope, closed-system controls table, international equivalents, IQ/OQ/PQ roles, disclaimer.
- General/WP_DL_Validation_EN 1 1.pdf - How to Validate a Deep Learning System in Manufacturing Environments, DLVAL-EN-03-2022 - phases, ground truth, metrics, examples, cost function, testing methods, two-tier inspection (rendered pages 11 and 16 checked).
- IS2800/WP_EdgeLearning.pdf - Edge Learning whitepaper, WPEL-EN-04-2023 - 5-10 images per class, as few as 2, deep learning needs hundreds to thousands.
- In-Sight Spreadsheet 26.2.0 help (revision 26.2.0.88): validation_panel, system-validation, RunJobValidation, GetJobValidation, GetSystemValidation, CancelJobValidation, audit-log-utility, user-access-levels, EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead, EdgeAI-6900-GPU-acc, release history, knownissues.
- Datasheets: In-Sight 8900 (IS8900DS-EN-02-2025, Part 11 ready list, SSO and audit logging); In-Sight 3800 (IS3800DS-07-2024, 5-10 training images); In-Sight 6900 (ISVCDS-EN-05-2026, 10-20 images few-sample classification); In-Sight L38 (L38DS-02-2025, 5-10 labelled images).
- Derived values (per-class FRR, FAR, standard recall and F1 for the whitepaper example, grey-zone percentages, zero-error bounds) were calculated for this card from the numbers above.
