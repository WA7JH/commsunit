#!/usr/bin/env python3
"""Joins the pieces in src/ui, in name order, into src/ui.html, the page inside CommsUnit.exe.

Edit the pieces, not src/ui.html. build.sh runs this first. The release build stops if the two don't match.

Usage:  python tools/build_ui.py            write src/ui.html
        python tools/build_ui.py --check    only say whether it's up to date
"""
import pathlib, sys

src = pathlib.Path(__file__).resolve().parent.parent / 'src'
page = b''.join(p.read_bytes().replace(b'\r\n', b'\n') for p in sorted((src / 'ui').iterdir()))
out = src / 'ui.html'
same = out.exists() and out.read_bytes().replace(b'\r\n', b'\n') == page
if '--check' in sys.argv:
    if not same: sys.exit('src/ui.html is out of date. Edit the pieces in src/ui, then run: python tools/build_ui.py')
elif not same:
    out.write_bytes(page); print('Wrote src/ui.html')
