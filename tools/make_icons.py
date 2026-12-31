# Renders CommsUnit's own map icons (from the page's own drawing code) to PNG, for the shared map and the Roku channel.
# Run with CommsUnit's page answering on 127.0.0.1:8765 (token testtoken). Writes src/icons/*.png and src/icons/ships.json,
# zipped into src/icons.zip (one resource).
import hashlib, json, os, sys, zipfile, io
from playwright.sync_api import sync_playwright
OUT = os.path.join(os.path.dirname(__file__), '..', 'src', 'icons'); os.makedirs(OUT, exist_ok=True)
Z, BOX = 48, 72
ROLES = {'amber':{}, 'white':{'label':'N1'}, 'cg':{'role':'cg'}, 'red':{'role':'law'}, 'med':{'role':'med'}, 'gray':{'role':'mil'}, 'emg':{'em':'general', 'sq':'7700'}}
with sync_playwright() as pw:
    b = pw.chromium.launch(executable_path='/usr/bin/google-chrome'); pg = b.new_page(viewport={'width':400, 'height':400})
    pg.add_init_script("localStorage.setItem('dws.setupDone','1')")
    pg.goto('http://127.0.0.1:8765/?t=testtoken'); pg.wait_for_timeout(4000)
    pg.evaluate("go('map')"); pg.wait_for_timeout(1500)
    pg.evaluate("document.querySelector('#mapNightLights').checked = false")   # the pictures are of the day, whenever this runs
    # a stage: transparent page, one icon at a time, animations stopped
    pg.evaluate(f"""() => {{ const st = document.createElement('div'); st.id = 'stage'; st.style.cssText = 'position:fixed;left:0;top:0;width:{BOX}px;height:{BOX}px;display:flex;align-items:center;justify-content:center;z-index:999999;background:transparent';
      document.body.appendChild(st); const css = document.createElement('style'); css.textContent = '#stage *{{animation:none !important;transition:none !important}} #stage .lab,#stage .rolering{{display:none !important}} html,body{{background:transparent !important}}'
        + ' #stage.base .lt{{display:none !important}} #stage.base .lt.nv{{display:inline !important}} #stage.base .ctr{{display:none !important}}'
        + ' #stage.only svg *{{visibility:hidden}} #stage.only .lt{{display:inline !important}} #stage.only .show,#stage.only .show *{{visibility:visible !important}} #stage.only .show{{opacity:1 !important;display:inline !important}} #stage.only .noshow,#stage.only .noshow *{{visibility:hidden !important}}'
        + ' #stage.base .tico .fr,#stage.base .tico .fw{{display:none !important}} #stage.only .tico .fr.show,#stage.only .tico .fw.show{{opacity:1 !important}}'
        + ' #stage.lts .lt{{display:inline !important}} #stage.plain .lt{{display:none !important}} #stage.plain .hb,#stage.lts .hb{{display:none !important}}';
      document.head.appendChild(css); document.querySelectorAll('body > *:not(#stage)').forEach(e => e.style.visibility = 'hidden'); }}""")
    def shot(html, name, mode='base', show=None, hide=None):
        # mode base: the picture with steady lights (nav lights); only: just the elements matching show (minus hide)
        pg.evaluate("([h, m, sh, hd]) => { const st = document.getElementById('stage'); st.className = m; st.innerHTML = h; if (sh) { const [q, i] = sh.split('@'); const all = [...st.querySelectorAll(q)]; (i != null ? [all[+i]] : all).forEach(x => x && x.classList.add('show')); } if (hd) st.querySelectorAll(hd).forEach(x => x.classList.add('noshow')); }", [html, mode, show, hide])
        pg.locator('#stage').screenshot(path=os.path.join(OUT, name + '.png'), omit_background=True)
    n = 0
    for t in ['/', '\\']:
        for c in range(33, 127):
            ch = chr(c)
            html = pg.evaluate("([t, c, z]) => MAP.symPic({key:'icon', symT:t, symC:c, lat:47.6, lon:-122.6, rf:true, course:0, label:''}, z)", [t, ch, Z])
            shot(html, 'sym-%02x-%02x' % (ord(t), c)); n += 1
    # the repeater tower's flashing lights, for the Roku: the white strobe by day, the red beacons at night
    for when, cls in [('day', '.fw'), ('night', '.fr')]:
        html = pg.evaluate("([w, z]) => `<svg class=\"tico\" viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px;overflow:visible\">${TOWER.body}${TOWER[w]}</svg>`", [when, Z])
        shot(html, 'twr-' + when, 'only', cls); n += 1
    fams = pg.evaluate("Object.keys(AC_SHAPES)")
    for f in fams:
        for rn, extra in ROLES.items():
            e = dict({'ac':True, 'fam':f, 'kind':f, 'hex':'a1b2c3', 'label':'', 'alt':None, 'course':0, 'key':'ac:icon', 'role':'', 'em':'', 'sq':''}, **extra)
            html = pg.evaluate("([e, z]) => { MAP.sz = () => z; const ic = MAP.icon(e); const d = document.createElement('div'); d.innerHTML = ic.options.html; const s = d.querySelector('svg'); s.style.transform = ''; return s.outerHTML; }", [e, Z])
            shot(html, 'ac-%s-%s' % (f, rn)); n += 1
        # the light layers the Roku flashes: strobes, the red beacon, landing lights by what the aircraft is doing, wig-wags
        base = {'ac':True, 'fam':f, 'kind':f, 'hex':'a1b2c3', 'label':'', 'alt':None, 'course':0, 'key':'ac:icon', 'role':'', 'em':'', 'sq':''}
        def acsvg(extra):
            return pg.evaluate("([e, z]) => { MAP.sz = () => z; const ic = MAP.icon(e); const d = document.createElement('div'); d.innerHTML = ic.options.html; const s = d.querySelector('svg'); s.style.transform = ''; return s.outerHTML; }", [dict(base, **extra), Z])
        h = acsvg({})
        if 'class="lt st"' in h: shot(h, 'acst-' + f, 'only', '.st'); n += 1
        if 'class="lt bc"' in h: shot(h, 'acbc-' + f, 'only', '.bc'); n += 1
        for mode, extra in [('taxi', {'gnd':True, 'speed':10}), ('on', {'alt':5000, 'vr':0, 'speed':200}), ('final', {'alt':1500, 'vr':-800, 'speed':140}), ('heli', {'alt':500, 'speed':30})]:
            h = acsvg(extra)
            if 'class="lt ll"' not in h: continue
            if mode == 'heli' and 'class="rotor"' not in h: continue
            shot(h, 'acll-%s-%s' % (f, mode), 'only', '.ll', '.ww'); n += 1
            if mode == 'final' and 'class="ww"' in h:
                shot(h, 'acww-%s-a' % f, 'only', '.ww@0'); shot(h, 'acww-%s-b' % f, 'only', '.ww@1'); n += 2
    kinds = pg.evaluate("Object.keys(SHIP_ICONS)")
    for k in kinds:
        html = pg.evaluate("([k, z]) => { const v = SHIP_ICONS[k]; return `<svg viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px\">${v.b}${shipLights({status:0, type:70, sog:5}, false, v)}</svg>`; }", [k, Z])
        shot(html, 'ship-' + k, 'plain'); n += 1
        # running lights (under way) and anchor lights (stopped), for the Roku to lay over the ship
        for st, sog in [('way', 5), ('still', 0)]:
            html = pg.evaluate("([k, z, sog]) => { const v = SHIP_ICONS[k]; return `<svg viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px\">${shipLights({status:0, type:70, sog, len:100}, sog < 0.5, v)}</svg>`; }", [k, Z, sog])
            shot(html, 'shnv-%s-%s' % (k, st), 'lts'); n += 1
        if k in ('hosp', 'wig'):   # the flashing light, for the Roku to flash
            html = pg.evaluate("([k, z]) => { const v = SHIP_ICONS[k]; const l = shipLights({status:0, type:58, sog:40, len:100}, false, v); const d = document.createElement('div'); d.innerHTML = '<svg>' + l + '</svg>'; return `<svg viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px\">${d.querySelector('.hb').outerHTML}</svg>`; }", [k, Z])
            shot(html, 'shhb-' + k, 'base'); n += 1
        for side in 'ab' if pg.evaluate("k => !!SHIP_ICONS[k].bar", k) else '':   # the light bar's two sides, for the Roku to flash in turn
            html = pg.evaluate("([k, z, s]) => { const d = document.createElement('div'); d.innerHTML = '<svg>' + shipBar(SHIP_ICONS[k]) + '</svg>'; return `<svg viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px\">${d.querySelector('.sbar.' + s).innerHTML}</svg>`; }", [k, Z, side])
            shot(html, 'shlb-%s-%s' % (k, side), 'base'); n += 1
    # aids to navigation by AIS type (and the virtual ones), and the lamp the Roku flashes over them
    for t in range(32):
        for virt in (False, True):
            html = pg.evaluate("([t, z, v]) => atonSvg(atonStyle(t), Math.max(14, Math.round(z * 0.85)), v)", [t, Z, virt])
            shot(html, 'aton-%d%s' % (t, '-v' if virt else '')); n += 1
    shot('<div style="width:24px;height:24px;border-radius:50%;background:radial-gradient(circle,#fff 0,#fff 28%,rgba(255,255,255,.55) 42%,rgba(255,255,255,0) 72%)"></div>', 'lamp'); n += 1
    tables = pg.evaluate("({wsf:WSF, wsfMmsi:[...WSF_MMSI], wsfTwo:[...WSF_TWO], ktFerry:KT_FERRY, ktMmsi:KT_MMSI, cgMmsi:CG_MMSI, cgClass:CG_CLASS, vehSym:Object.keys(VEH_SYM), apacSym:Object.keys(APAC_SYM), aprsTurn:[...APRS_TURN]})")
    # which drawings these are: tests/run.py fails when the page's have changed and the Roku's haven't
    tables['drawn'] = hashlib.sha256(open(os.path.join(OUT, '..', 'ui', '26b-aprs-icons.js'), 'rb').read().replace(b'\r\n', b'\n')).hexdigest()
    json.dump(tables, open(os.path.join(OUT, 'ships.json'), 'w'))
    b.close()
z = os.path.join(OUT, '..', 'icons.zip')
with zipfile.ZipFile(z, 'w', zipfile.ZIP_DEFLATED) as zz:
    for f in sorted(os.listdir(OUT)): zz.write(os.path.join(OUT, f), f)
print('icons', n, 'zip', os.path.getsize(z))
