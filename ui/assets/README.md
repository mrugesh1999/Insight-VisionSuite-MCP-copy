# Presentation assets

See the root [design.md](../../design.md) for usage, typography, state contracts and references.

- `cognex-logo.png`: original corporate asset from Cognex's Sitecore CDN, discovered through https://support.cognex.com/ on 2026-10-12. Source: https://edge.sitecorecloud.io/cognexcorpod723-cognex6e20-prod94a4-189e/media/project/cognex/shared/navigation/cognex-logo.png?h=36&iar=0&w=293 . Cognex's trademark remains Cognex's; the bitmap is unchanged.
- `insight-mark.png`: size-optimized export of the user-approved, generated industrial aperture product mark. Master: `docs/branding/insight-industrial-logo.png`. Kept separate from the corporate logo.
- `space-grotesk.woff2`: unmodified variable font converted from the Google Fonts TTF to WOFF2, licensed under SIL OFL. Source: https://github.com/google/fonts/tree/main/ofl/spacegrotesk . License included in `Space-Grotesk-OFL.txt`.
- CSS files: canonical widget and report presentation. Run `python scripts/sync-ui-assets.py` after changes. All assets are bundled locally; there are no runtime CDN requests.
