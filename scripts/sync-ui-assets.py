"""Embed canonical styles/branding into standalone MCP widgets. Python 3, stdlib only.

Run after editing ui/assets. Not required for Windows builds or end users.
Use --check in a review to detect stale embedded assets.
"""
import base64
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / 'ui' / 'assets'

def uri(name, mime):
    return 'data:' + mime + ';base64,' + base64.b64encode((ASSETS / name).read_bytes()).decode()

font = "@font-face{font-family:'Space Grotesk';font-style:normal;font-weight:300 700;font-display:swap;src:url('" + uri('space-grotesk.woff2', 'font/woff2') + "') format('woff2')}\n"
stale = []
for page, css in [('quick-start.html', 'quick-start.css'), ('job-report.html', 'report-viewer.css')]:
    path = ROOT / 'ui' / page
    text = path.read_text(encoding='utf-8')
    styles = font + (ASSETS / 'design-tokens.css').read_text() + '\n' + (ASSETS / css).read_text()
    block = '<!-- BEGIN PRESENTATION ASSETS -->\n<style>\n' + styles + '\n</style>\n<!-- END PRESENTATION ASSETS -->'
    updated, count = re.subn(r'<!-- BEGIN PRESENTATION ASSETS -->.*?<!-- END PRESENTATION ASSETS -->', lambda _: block, text, flags=re.S)
    if count != 1:
        raise SystemExit('Missing asset markers: ' + page)
    def replace_image(match):
        tag = re.sub(r'\s+src="[^"]*"', '', match.group())
        name = re.search(r'data-brand="([^"]+)"', tag).group(1)
        if name not in ('cognex-logo.png', 'insight-mark.png'):
            raise SystemExit('Unknown brand asset: ' + name)
        return tag[:-1] + ' src="' + uri(name, 'image/png') + '">'
    updated = re.sub(r'<img\b[^>]*data-brand="[^"]+"[^>]*>', replace_image, updated)
    if updated != text:
        stale.append(page)
        if '--check' not in sys.argv:
            path.write_text(updated, encoding='utf-8')
if '--check' in sys.argv and stale:
    raise SystemExit('Regenerate embedded assets: ' + ', '.join(stale))
print('Assets current.' if not stale else 'Updated: ' + ', '.join(stale))
