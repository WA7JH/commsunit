#!/usr/bin/env python3
"""Makes a small map pack of each kind, has CommsUnit draw a tile from each, and checks what comes out.

Usage: python tools/check_map_packs.py build/CommsUnit.exe      (on Linux: put "mono" before the path, in quotes)
"""
import gzip, json, os, shutil, sqlite3, struct, subprocess, sys, tempfile, zlib


def png(rgb, size=256):
    row = b'\0' + bytes(rgb) * size
    chunk = lambda k, d: struct.pack('>I', len(d)) + k + d + struct.pack('>I', zlib.crc32(k + d))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(row * size)) + chunk(b'IEND', b'')


def pixel(data, x, y):
    """The color of one pixel of an 8-bit RGB or RGBA picture."""
    i, idat = 8, b''
    while i < len(data):
        n, k = struct.unpack('>I4s', data[i:i + 8])
        if k == b'IHDR':
            w, h, depth, kind = struct.unpack('>IIBB', data[i + 8:i + 18])
        elif k == b'IDAT':
            idat += data[i + 8:i + 8 + n]
        i += 12 + n
    assert depth == 8 and kind in (2, 6), 'unexpected PNG'
    b, raw, prev = 3 if kind == 2 else 4, zlib.decompress(idat), None
    for r in range(y + 1):
        f, line = raw[r * (w * b + 1)], bytearray(raw[r * (w * b + 1) + 1:(r + 1) * (w * b + 1)])
        prev = prev or bytearray(w * b)
        for c in range(w * b):
            left, up, ul = line[c - b] if c >= b else 0, prev[c], prev[c - b] if c >= b else 0
            if f == 4:
                p = left + up - ul
                near = min((abs(p - left), 0, left), (abs(p - up), 1, up), (abs(p - ul), 2, ul))[2]
            line[c] = (line[c] + (0, left, up, (left + up) // 2, near if f == 4 else 0)[f]) & 255
        prev = line
    return tuple(prev[x * b:x * b + 3])


def varint(n):
    out = b''
    while n > 127:
        out, n = out + bytes([n & 127 | 128]), n >> 7
    return out + bytes([n])


def field(n, v):
    return varint(n << 3) + varint(v) if isinstance(v, int) else varint(n << 3 | 2) + varint(len(v)) + v


def layer(name, feats):
    keys, vals, body = [], [], b''
    for kind, pts, props in feats:
        tags = b''
        for k, v in props.items():
            if k not in keys: keys.append(k)
            if v not in vals: vals.append(v)
            tags += varint(keys.index(k)) + varint(vals.index(v))
        zig = lambda d: varint(d << 1 if d >= 0 else -d * 2 - 1)
        geo, x, y = b'', 0, 0
        for i, (px, py) in enumerate(pts):
            geo += varint(9) if i == 0 else varint((len(pts) - 1) << 3 | 2) if i == 1 else b''
            geo += zig(px - x) + zig(py - y)
            x, y = px, py
        body += field(2, field(2, tags) + field(3, kind) + field(4, geo + (varint(15) if kind == 3 else b'')))
    return field(3, field(15, 2) + field(1, name.encode()) + body + b''.join(field(3, k.encode()) for k in keys) + b''.join(field(4, field(1, v.encode())) for v in vals) + field(5, 4096))


def vector_pack(path):
    """One tile (0/0/0) with land, a lake, a road and a town."""
    tile = gzip.compress(layer('earth', [(3, [(0, 0), (4096, 0), (4096, 4096), (0, 4096)], {'kind': 'earth'})])
                         + layer('water', [(3, [(0, 0), (2048, 0), (2048, 2048), (0, 2048)], {'kind': 'lake'})])
                         + layer('roads', [(2, [(0, 3000), (4096, 3000)], {'kind': 'highway', 'kind_detail': 'motorway', 'name': 'Test Highway'})])
                         + layer('places', [(1, [(3000, 1000)], {'kind': 'country', 'name': 'Testland'})]))
    root = gzip.compress(varint(1) + varint(0) + varint(1) + varint(len(tile)) + varint(1))
    meta = gzip.compress(json.dumps({'name': 'Test', 'vector_layers': [{'id': 'roads'}]}).encode())
    at = 127
    head = b'PMTiles\x03' + struct.pack('<8Q', at, len(root), at + len(root), len(meta), 0, 0, at + len(root) + len(meta), len(tile)) + struct.pack('<3Q', 1, 1, 1)
    head += bytes([1, 2, 2, 1, 0, 0]) + struct.pack('<4i', -1800000000, -850000000, 1800000000, 850000000) + bytes([0]) + struct.pack('<2i', 0, 0)
    assert len(head) == 127
    open(path, 'wb').write(head + root + meta + tile)


def picture_pack(path):
    """Two tiles at zoom 1, so counting rows from the wrong end shows."""
    db = sqlite3.connect(path)
    db.execute('CREATE TABLE metadata (name text, value text)')
    db.execute('CREATE TABLE tiles (zoom_level integer, tile_column integer, tile_row integer, tile_data blob)')
    db.executemany('INSERT INTO metadata VALUES (?,?)', [('name', 'Test'), ('format', 'png'), ('minzoom', '1'), ('maxzoom', '1')])
    db.executemany('INSERT INTO tiles VALUES (1,0,?,?)', [(1, png((200, 30, 40))), (0, png((20, 90, 200)))])
    db.commit()
    db.close()


def main():
    exe = sys.argv[1].split()
    exe[-1] = os.path.abspath(exe[-1])
    folder = tempfile.mkdtemp(prefix='map packs ')
    try:
        vec, pic, out = (os.path.join(folder, n) for n in ('véctor.pmtiles', 'píctures.mbtiles', 'out.png'))
        vector_pack(vec)
        picture_pack(pic)
        blue = (170, 211, 223)
        for pack, z, x, y, at, want in ((pic, 1, 0, 0, (99, 99), (200, 30, 40)), (pic, 1, 0, 1, (99, 99), (20, 90, 200)), (pic, 3, 0, 0, (99, 99), (200, 30, 40)),
                                        (vec, 0, 0, 0, (40, 40), blue), (vec, 0, 0, 0, (200, 220), (242, 239, 233)), (vec, 2, 0, 0, (128, 128), blue)):
            if os.path.exists(out): os.remove(out)
            code = subprocess.run(exe + ['--check-map', pack, str(z), str(x), str(y), out], timeout=120).returncode
            if code: sys.exit('%s %d/%d/%d: failed (%d)\n%s' % (os.path.basename(pack), z, x, y, code, open(out + '.txt', encoding='utf-8').read()))
            data = open(out, 'rb').read()
            got = pixel(data, *at)
            if max(abs(a - b) for a, b in zip(got, want)) > 3: sys.exit('%s %d/%d/%d: %s should be %s' % (os.path.basename(pack), z, x, y, got, want))
        print('Map packs: both kinds read and drawn correctly')
    finally:
        shutil.rmtree(folder, ignore_errors=True)


main()
