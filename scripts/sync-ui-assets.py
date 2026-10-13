"""Embed the canonical styles into the standalone MCP widgets. Python 3, stdlib only.

Run after editing ui/assets. Not required for Windows builds or end users.
Use --check in a review to detect stale embedded assets.
The panels use the Cognex system fonts (Arial Black / Arial) and an inline SVG wordmark, so nothing is downloaded.
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / 'ui' / 'assets'
PAGES = [('quick-start.html', 'quick-start.css'), ('job-report.html', 'report-viewer.css'), ('image-walkthrough.html', 'image-walkthrough.css')]

stale = []
for page, css in PAGES:
    path = ROOT / 'ui' / page
    text = path.read_text(encoding='utf-8')
    styles = (ASSETS / 'design-tokens.css').read_text(encoding='utf-8') + '\n' + (ASSETS / css).read_text(encoding='utf-8')
    block = '<!-- BEGIN PRESENTATION ASSETS -->\n<style>\n' + styles + '\n</style>\n<!-- END PRESENTATION ASSETS -->'
    updated, count = re.subn(r'<!-- BEGIN PRESENTATION ASSETS -->.*?<!-- END PRESENTATION ASSETS -->', lambda _: block, text, flags=re.S)
    if count != 1:
        raise SystemExit('Missing asset markers: ' + page)
    if updated != text:
        stale.append(page)
        if '--check' not in sys.argv:
            path.write_text(updated, encoding='utf-8', newline='\n')
if '--check' in sys.argv and stale:
    raise SystemExit('Regenerate embedded assets: ' + ', '.join(stale))
print('Assets current.' if not stale else 'Updated: ' + ', '.join(stale))
