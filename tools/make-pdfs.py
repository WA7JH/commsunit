#!/usr/bin/env python3
"""Makes the PDF copies of the guides in docs/ from their Markdown.

Needs: pip install markdown playwright, Google Chrome, and the Inter font.
Usage: python3 tools/make-pdfs.py [guide] [quick]      (both when neither is named)
"""
import re, sys, pathlib, markdown
from playwright.sync_api import sync_playwright

ROOT = pathlib.Path(__file__).resolve().parent.parent
DOCS = ROOT / 'docs'
JOBS = {'guide': ('USER-GUIDE.md', 'CommsUnit-User-Guide.pdf', 'User guide'),
        'quick': ('QUICK-START.md', 'CommsUnit-Quick-Start-Guides.pdf', 'Quick start guides')}
CSS = """
body{font:10.5pt/1.5 Inter,'Segoe UI',Arial,sans-serif;color:#1b242b;margin:0}
h1{font-size:21pt;margin:0 0 10pt}h2{font-size:15pt;border-bottom:1.5px solid #F0B03C;padding-bottom:5pt;margin:22pt 0 9pt}
h3{font-size:11.5pt;margin:14pt 0 5pt}h4{font-size:10.5pt;margin:10pt 0 4pt}h1,h2,h3,h4{break-after:avoid}
h2.newpage{break-before:page}a{color:#0b63b0;text-decoration:none}img{max-width:100%}
hr{display:none}p>img:only-child{display:block;margin:6pt auto;border-radius:6px;max-height:330px}img[src*=icon],img[src*=logo]{max-height:56px}
code{font:9pt 'DejaVu Sans Mono',Consolas,monospace;background:#eef1f3;border-radius:3px;padding:1px 4px}
pre{background:#eef1f3;border-radius:6px;padding:8pt;white-space:pre-wrap}pre code{background:none;padding:0}
li{margin:1.5pt 0}table{border-collapse:collapse;width:100%;font-size:9pt;margin:8pt 0}tr{break-inside:avoid}
th,td{border:1px solid #cfd6db;padding:4pt 6pt;text-align:left;vertical-align:top}th{background:#eef1f3}
blockquote{border-left:3px solid #F0B03C;margin:8pt 0;padding:2pt 10pt;color:#44515a}
"""

def lists(text):
    # GitHub starts a list right after a paragraph and nests by 2 or 3 spaces; Python-Markdown wants a blank line and 4.
    out, code = [], False
    for line in text.split('\n'):
        if line.lstrip().startswith('```'): code = not code
        m = None if code else re.match(r'^( *)([-*]|\d+\.) ', line)
        if not code:
            n = len(line) - len(line.lstrip(' '))
            if 2 <= n <= 3: line = '    ' + line.lstrip(' ')
            if m and n < 2 and out and out[-1].strip() and not re.match(r'^ *([-*]|\d+\.) ', out[-1]) and not out[-1].startswith('    '): out.append('')
        out.append(line)
    return '\n'.join(out)

def main(which):
    with sync_playwright() as p:
        b = p.chromium.launch(channel='chrome', args=['--no-sandbox'])
        for k in which:
            src, dst, label = JOBS[k]
            html = markdown.markdown(lists((DOCS / src).read_text('utf-8')), extensions=['tables', 'fenced_code', 'toc', 'sane_lists', 'md_in_html'])
            n = [0]
            def brk(m):   # Contents starts a page, and so does what follows it
                n[0] = 2 if 'Contents' in m.group(2) else n[0] - 1 if n[0] else 0
                return f'<h2 class="newpage"{m.group(1)}>{m.group(2)}</h2>' if n[0] else m.group(0)
            html = re.sub(r'<h2([^>]*)>(.*?)</h2>', brk, html)
            tmp = DOCS / (src[:-3] + '.tmp.html')
            tmp.write_text(f'<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>CommsUnit: {label}</title><style>{CSS}</style></head><body>{html}</body></html>', 'utf-8')
            try:
                pg = b.new_page(); pg.goto(tmp.as_uri()); pg.wait_for_load_state('load')
                foot = f'<div style="width:100%;font:7px Inter,Arial;color:#44515a;padding:0 14mm;display:flex;justify-content:space-between"><span>CommsUnit · Imagined by WA7JH · Built by Claude</span><span>{label} · Page <span class="pageNumber"></span> of <span class="totalPages"></span></span></div>'
                pg.pdf(path=str(DOCS / dst), format='Letter', margin={'top': '16mm', 'bottom': '18mm', 'left': '16mm', 'right': '16mm'}, display_header_footer=True, header_template='<span></span>', footer_template=foot, print_background=True)
                print('Made', dst)
            finally: tmp.unlink()
        b.close()

main([a for a in sys.argv[1:] if a in JOBS] or list(JOBS))
