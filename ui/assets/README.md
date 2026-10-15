# Presentation assets

See the root [design.md](../../design.md) for the design system: the Cognex palette, type, components and how the
panels and the report use them.

- `cognex-wordmark.svg`: the Cognex wordmark from the Cognex Design System (`assets/logo/cognex-wordmark-*.svg`),
  with its fill set to `currentColor` so the same file prints yellow on black or black on yellow. Cognex's trademark
  remains Cognex's; the outlines are unchanged.
- `design-tokens.css`: colours, type stacks (Arial Black / Arial, system fonts, nothing downloaded), spacing and the
  shared controls of the in-chat panels, with light and dark values.
- `quick-start.css`: the in-chat panel and live dashboard (also the side-pane dashboard, `html.pane`).
- `report.css`: the job and application report (16:9 pages, printed to PDF). It uses fixed paper colours.

Run `python scripts/sync-ui-assets.py` after changing a stylesheet: it embeds the tokens and the panel's stylesheet
into `ui/*.html`. The panels and reports make no network requests.
