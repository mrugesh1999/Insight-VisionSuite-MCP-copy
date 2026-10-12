# In-Sight Vision Suite MCP — Design system

Version 1.0 · 12 October 2026 · Implementation specification

## 1. Product and scope

A precise, industrial interface for preparing a local In-Sight workspace and reading inspection reports inside Claude. The UI should feel as clear as a native utility and as credible as an engineering instrument. **One obvious next action, evidence first, technical depth on demand.**

This system governs `ui/quick-start.html`, `ui/job-report.html`, generated HTML reports, the extension icon, and documentation screenshots. It does **not** govern the imported In-Sight spreadsheet, its section colors, cell styles, formulas, inspection regions, or signing/automation behavior. Keep `JobLayout`, `SheetPreview`, `JobBuilder`, import logic, and Cognex spreadsheet conventions intact.

The existing Windows/.NET Framework application remains dependency-free at runtime. These are HTML/CSS/JavaScript widgets, inspired by Apple/SwiftUI interaction patterns; they do not require Swift, an Apple runtime, a web service, or a frontend framework.

## 2. Visual references and decisions

![Latest user-provided design mockup](docs/design/reference-mockup.png)

The supplied mockup is the visual reference: `image(20261012-214806).png`, retained as `docs/design/reference-mockup.png`. It develops the earlier yellow/black icon and website explorations: white space, large technical headings, black product bands, signal-yellow actions, fine rules, and rectangular cards. The earlier overlapping-frame app icon was superseded by the industrial aperture mark after review. Only the supplied latest mockup is archived here; earlier images were discussed but were not supplied as separate assets for this change.

| Reference | Adopt | Adapt for this product |
|---|---|---|
| [Cognex](https://www.cognex.com/) | Actual corporate wordmark, yellow/black product identity, machine-vision context | Compact control panels and offline customer reports, not a marketing home page |
| [Figure AI / Figure](https://www.figure.ai/figure) | Technical visual rhythm, restrained type, confident scale, space around information | Space Grotesk is our selected open font; it is not represented as Figure's proprietary font |
| [Apple Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/) | Clear hierarchy, familiar controls, disclosures, accessible focus, predictable feedback | Squarer 6–10px corners, industrial palette, compact workstation density; avoid excessive glass or pill shapes |
| Latest generated mockup | White/black section contrast, signal-yellow action, sparse section labels | Keep real controls and report evidence functional; mockup code, metrics, and product claims are illustrative |

References reviewed 12 October 2026. These are creative references, not claims that either company has adopted this design system.

## 3. Brand identity and assets

### Corporate logo

Use the actual Cognex logo, stored at `ui/assets/cognex-logo.png`. It was retrieved unchanged from the corporate navigation asset exposed on [Cognex Support](https://support.cognex.com/):

[Official Cognex navigation image](https://edge.sitecorecloud.io/cognexcorpod723-cognex6e20-prod94a4-189e/media/project/cognex/shared/navigation/cognex-logo.png?h=36&iar=0&w=293).

The source is 293 × 36 pixels. Display at 116px wide in panels and report headers, or 98px in report footers. Preserve its intrinsic ratio and use a white plate in dark widgets. Never typeset an imitation, stretch it, add a glow, recolor the bitmap, or merge it into the product glyph. Reserve at least one logo-height of clear space on each side. Include a brief trademark attribution in report footers; do not invent corporate approval or certification.

### Product mark

![Industrial aperture product mark](docs/branding/insight-industrial-logo.png)

The new product mark uses a yellow optical aperture, four targeting brackets, and a black chamfered plate. It is the connector's identity, separate from the Cognex corporate wordmark. The user approved this industrial direction after rejecting the softer overlapping rectangles.

| Asset | Purpose |
|---|---|
| `docs/branding/insight-industrial-logo.png` | Original generated master, transparent surround |
| `ui/assets/insight-mark.png` | 256px optimized export for embedded widgets/reports |
| `packaging/icon.png` | Same product mark for the Claude extension |
| `ui/assets/cognex-logo.png` | Unmodified official corporate logo |

Use the product mark at 52–84 CSS pixels, with no added container or clipping. Treat it as decorative when the product name is adjacent (`alt=""`); use “In-Sight Vision Suite MCP” if the mark identifies the product alone. Do not shrink the detailed master below 24px in a future favicon without a separately reviewed simplified export.

## 4. Color system

Canonical tokens live in [`ui/assets/design-tokens.css`](ui/assets/design-tokens.css). `#FFCC00` continues the repository's established Cognex-style yellow. It is an implementation choice consistent with this product's existing presentation, not a newly asserted corporate brand standard. Do not propagate these tokens into the imported spreadsheet.

| Token | Light | Dark | Role |
|---|---|---|---|
| `--yellow` / `--accent` | `#FFCC00` | `#FFCC00` | Primary action, thin section accent |
| `--yellow-hover` | `#E6B800` | `#E6B800` | Primary hover |
| `--black` | `#111214` | `#111214` | Report cover, primary button text |
| `--bg` | `#F5F5F2` | `#161719` | Widget canvas |
| `--card` | `#FFFFFF` | `#202225` | Panel/control surface |
| `--fg` | `#18191B` | `#F5F5F2` | Primary text |
| `--muted` | `#62656A` | `#B1B4B8` | Secondary text |
| `--line` | `#DEDFDB` | `#383A3D` | Decorative separators |
| `--hover` | `#EDEDEA` | `#2C2F33` | Neutral hover surface |
| `--ok` / `--ok-bg` | `#176C46` / `#E8F3ED` | `#75D5A3` / `#17372A` | Passed / ready |
| `--warn` / `--warn-bg` | `#885A00` / `#FFF4CF` | `#FFD56C` / `#3E3218` | Attention / unreported |
| `--fail` / `--fail-bg` | `#B33030` / `#FCEEEE` | `#FF9797` / `#43272A` | Failed / blocked |
| `--focus` | `#1264B7` | `#89BEFF` | Keyboard outline |

Yellow is an action and brand color; never use white text on yellow. Keep semantic green/red distinct from the brand accent. Status always includes text or an accessible label. A missing result is “Not reported,” never an inferred failure. Borders can be subtle because labels, fill, and focus also establish hierarchy. Avoid relying on a low-contrast border as the only sign that a field is interactive.

Reports stay paper-white even inside a dark host to preserve customer/print consistency. The surrounding report toolbar follows the host theme. Quick Start follows `ui/notifications/host-context-changed`; do not add an unrelated theme toggle.

## 5. Typography

**Display:** Space Grotesk variable, locally bundled as WOFF2, with the SIL Open Font License included at `ui/assets/Space-Grotesk-OFL.txt`. Use weight 400 for large headings and 500 for section titles. Its geometric forms add a technical identity without a generic Arial headline.

**Body:** `-apple-system, BlinkMacSystemFont, 'Segoe UI Variable Text', 'Segoe UI', sans-serif`. This uses the user's platform text face and never downloads Apple fonts. **Code:** `'SFMono-Regular', Consolas, 'Liberation Mono', monospace`. Measurements and tabular values use `font-variant-numeric: tabular-nums`.

| Style | Size / line height | Weight / tracking | Usage |
|---|---|---|---|
| Widget hero | `clamp(28px, 5vw, 40px)` / 1.06 | 400 / −.045em | “Ready for vision.” |
| Report title | `clamp(30px, 5vw, 48px)` / 1.08 | 400 / −.045em | Job title, wraps without clipping |
| Report section | 23px / 1.2 | 500 / −.03em | Summary, evidence, maintenance |
| Disclosure title | 18px / 1.3 | 500 | Report technical sections |
| Widget section / label | 12px / 1.5 | 600 | Camera, project, workspace checks |
| Body | 14px / 1.5 | 400 | Functional copy |
| Metric | 30px desktop, 26px compact / 1.2 | 400 / −.04em | Counts and timings |
| Metadata / hint | 11–12px / 1.5 | 400 | File information, supporting text |
| Eyebrow | 11px / 1.4 | 500 / +.03em | Short context in sentence case |
| Code | 11–12px / 1.5 | 400 | Names, paths, technical references |

Never uppercase body paragraphs. Limit tracking to short labels. Keep readable prose under roughly 78 characters per line. Allow long paths, camera models and titles to wrap; tooltips may supplement a path but must not be its only access route.

### Interface copy

Use sentence case for headings, controls, hints and report status labels. Preserve official product names and acronyms such as Cognex, In-Sight, MCP, PLC and HMI. Write short sentences with normal punctuation. Do not use em dashes, semicolons or dot separators in interface copy. Separate metadata with spacing or distinct lines. Use clean list rows instead of inline bullet symbols. Missing data reads "Not reported". Keep source job labels, file paths and user-supplied report content unchanged.

## 6. Geometry, spacing, and elevation

Use a 4px base scale: 4, 8, 12, 16, 20, 24, 32, 48, 64. Widget gutters are 24px desktop / 16px compact. Report gutters are 40px desktop / 20px compact. Panels use 16–20px interior padding. Controls are at least 44px tall. Smaller secondary footer controls are 32px; they are not the primary workflow.

| Token | Value | Application |
|---|---|---|
| `--radius-control` | 6px | Buttons, fields, tables |
| `--radius-panel` | 10px | Workspace and check groups |
| `--radius-small` | 3px | Status labels and code |
| `--shadow-panel` | `0 2px 8px #11121406` | Very slight surface separation |
| `--shadow-popover` | `0 12px 32px #11121414` | Report's More disclosure |
| `--content-max` | 1120px | Standalone report content |
| Widget shell | 920px maximum | Expanded Quick Start |
| `--motion-fast` | 120ms | Hover and pressed feedback |
| `--motion-standard` | 180ms | Future panel transitions |
| `--ease-standard` | `cubic-bezier(.2,.8,.2,1)` | Short controlled easing |

Use 1px rules. No colored card outlines for decoration, giant rounded tiles, floating gradients, or large drop shadows. Rounded corners support the rectangle, not the other way around. Reduce-motion preferences remove animations and transitions, including spinners; status text continues to describe progress.

## 7. Quick Start: one path

The step indicator is a status indicator, not another set of navigation buttons. The primary action changes with the latest connector state. It must never claim readiness based on the UI's own assumptions.

| State | Primary action | Supporting UI |
|---|---|---|
| Initial check | “Checking…” disabled | Status region explains progress |
| No project folder | “Choose project folder →” | Camera selection remains visible |
| Folder browser open | “Use folder” | Main continuation is hidden; Cancel returns focus |
| Project selected, not ready | “Prepare workspace →” | Existing `quick_start` ready action handles setup |
| Working | Disabled progress action | No duplicate calls; live status remains visible |
| Connector returns ready | “Start working →” | Sends the existing context to the chat |
| Error | Same next action available for retry | Plain error; Details automatically available |

Always show camera and chosen project. Keep **Job and test images** in a native disclosure; preserve automatic selection and allow overrides there. Keep completed checks collapsed behind “All N checks passed.” Warn/fail checks open automatically so setup blockers cannot disappear into a closed group. Routine per-check Start/Connect/Open buttons are removed from the main view; the batch prepare action is the ordinary path. The exceptional “Stop leftover emulators” recovery stays inside checks. “Check again” is secondary and lives in that group.

Folder navigation uses real buttons, a consistent line icon, keyboard focus and text names. Disable “Use folder” while navigating; accept only the newest response. Cancel invalidates an in-flight response and returns focus to the continuation action. Do not use emoji folders or clickable non-focusable list rows.

## 8. Component contracts

| Component | Specification | States / behavior |
|---|---|---|
| Primary button | Yellow fill, black 600 text, 6px radius, 44px minimum | Hover darkens yellow; disabled cannot dispatch; visible 2px focus ring |
| Secondary action | Neutral surface or understated underlined text | Used for Change, Cancel, Check again; never matches primary prominence |
| Select | Native select, consistent small chevron, visible label | Camera grouped by series; unavailable image folder disabled |
| Disclosure | Native `details/summary`, chevron, generous hit area | Enter/Space work natively; state stays available to assistive tech |
| Status | Small indicator + text | Green Ready, amber Setup needed; never color alone |
| Check row | Simple glyph, label, detail, optional recovery | Full failure instruction retained; no ornamental circles |
| Progress | Existing task status + small spinner | No invented percentage; task polling remains the existing bridge |
| Error details | Plain status plus expandable diagnostic text | Preserve useful technical detail without filling the default screen |
| Report menu | “More” disclosure beside one Open report button | Escape and outside click close; focus remains discoverable |
| Metrics | Shared horizontal surface, tabular numeric values | Unknown is explicit; no fake success percentages |
| Data table | Subtle header, row rules, aligned numeric columns | Scroll container is focusable; table headers remain semantic |
| Evidence image | Original aspect ratio, thin rule, caption | No crop, recolor or decorative annotations on inspection evidence |

Icons use a single 24-unit stroke language (approximately 1.5px at 24px) for controls. Real logo artwork is exempt. Use icons only when they clarify a known action. A missing icon does not reserve an empty badge or circle.

## 9. Report hierarchy and integrity

1. Corporate brand strip and black report cover: title, job filename, saved timestamp including offset, signature presence, image width when supplied.
2. Inspection summary: test image count, pass/fail/not-reported counts, short overview.
3. Image results and timing metrics: real recorded outcomes; tabular values; explicit units.
4. Collapsible timing breakdown, walkthrough, settings, named outputs, and function reference.
5. Inspection evidence and maintenance, visible by default.
6. Package paths in a disclosure; corporate attribution and generation timestamp in the footer.

Use **Open report** as the one primary action in the chat viewer. Move Show package, Refresh report, and Expand to More. Handle tool errors visibly. Refresh follows asynchronous tasks before loading the completed report. The report body is isolated in a shadow root so report CSS cannot override the chat toolbar.

Reports never alter inspection results, definitions, settings or saved jobs. Only exact recorded `Result_Pass` values `1` and `0` become Pass and Fail. Missing/unrecognized values remain unreported. A result on a test image is not a claim of deployment accuracy, validation, customer acceptance or production qualification. Timing summaries exclude invalid/non-finite entries; no-data states never display fabricated zero timings. Named outputs identify values from the saved image rather than claiming a live connection. The signature label reports presence, not cryptographic verification.

User-controlled titles, paths, names, help summaries and prose are HTML-escaped. Example report values are clearly labelled synthetic/illustrative; screenshots in documentation contain no customer data.

## 10. Responsive behavior

| Width | Quick Start | Report |
|---|---|---|
| 320–480px | 16px gutters, stacked overrides, full-width next action, folder controls wrap | 20px gutters, 2-column metrics, technical tables scroll internally |
| 481–640px | Two-column overrides where space permits, 24px gutters | Compact title/mark, 2-column metrics |
| 641–920px | Comfortable embedded card, horizontal action row | Full tables where possible, 40px gutters |
| Above 920px | Shell centered at 920px | Content centered at 1120px; no stretched text |

No horizontal page scroll at 320px. Preserve inspection-image proportions at every width. Avoid fixed card heights. The embedded report has its own maximum-height scroll area; fullscreen removes that cap. Host size notifications follow render and disclosure changes. Do not stretch a chat widget into a marketing-style dashboard.

## 11. Accessibility and keyboard behavior

Target WCAG 2.2 AA: 4.5:1 ordinary text, 3:1 large text and meaningful graphical boundaries, visible keyboard focus, and a logical source order. Primary yellow/black and semantic status text combinations are selected for contrast; recheck any new color pair. Reduced-motion and forced-colors media rules are included. Test at 200% zoom and 320px width.

Use one page heading, actual buttons and labels, semantic tables with `thead`, named table regions, `aria-current="step"`, a polite atomic live status region, and `aria-busy` during commands. Place decorative icons behind `aria-hidden` or empty alternative text. Describe status with words. Avoid hover-only explanations and auto-dismissed failures.

## 12. Offline delivery and print

`src/Presentation.cs` embeds the same font, palette, report stylesheet and logos used by the widgets. `build.ps1` embeds those assets in the executable. Reports include data URIs and inline styles; they make no CDN or font requests. `scripts/sync-ui-assets.py` refreshes committed inline assets in the two standalone widgets; Python is a contributor tool, not an end-user dependency.

Report exports support browser Print → Save as PDF. The print layout removes the black cover fill, preserves black text and a strong divider, allows long tables to span pages with repeated headers, and keeps individual rows/images together where possible. `beforeprint` opens technical disclosures; `afterprint` restores the prior view. CSS also exposes disclosure content in supporting print engines. Do not mark entire long tables unbreakable.

## 13. Implementation map and maintenance

| File | Responsibility |
|---|---|
| `ui/assets/design-tokens.css` | Shared color, type stacks, geometry, base controls |
| `ui/assets/quick-start.css` | Quick Start composition and responsive rules |
| `ui/assets/report-viewer.css` | In-chat report toolbar and scroll region |
| `ui/assets/report.css` | Generated customer report and print rules |
| `scripts/sync-ui-assets.py` | Deterministic embedding; `--check` detects drift |
| `src/Presentation.cs` | Read embedded assets and produce report styles/brand elements |
| `src/JobDocument.cs` | Report markup and display formatting only |
| `tests/presentation/` | Synthetic report fixture and browser interaction checks |

Workflow for styling changes: edit the canonical stylesheet → run `python scripts/sync-ui-assets.py` → run presentation checks → capture the actual UI → update README screenshots → review/push. Do not edit the generated asset block inside the widgets by hand.

## 14. Acceptance checklist

- Exactly one primary setup action in every state; choosing a folder and preparing the workspace use existing tool arguments.
- Job/image overrides remain available; blockers are visible; busy clicks cannot duplicate work.
- Both widgets render at 320, 390, 760 and 1280px; light/dark host context works.
- Logos and fonts resolve with networking disabled; no missing images or page overflow.
- Reports cover complete, missing-result and zero-run data without inventing outcomes.
- Full technical content appears in print, and folding restores afterward.
- Windows build still uses C# 5/.NET Framework and no added runtime packages.
- Imported spreadsheet appearance, formulas, regions, job signing and automation code are unchanged.
- README screenshots come from current HTML and clearly identified synthetic report data.
