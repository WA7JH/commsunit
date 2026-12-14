# Renders CommsUnit's own map icons (from the page's own drawing code) to PNG, for the shared map and the Roku channel.
# Run with CommsUnit's page answering on 127.0.0.1:8765 (token testtoken). Writes src/icons/*.png and src/icons/ships.json,
# zipped into src/icons.zip (one resource).
import json, os, sys, zipfile, io
from playwright.sync_api import sync_playwright
OUT = os.path.join(os.path.dirname(__file__), '..', 'src', 'icons'); os.makedirs(OUT, exist_ok=True)
Z, BOX = 48, 72
ROLES = {'amber':{}, 'white':{'label':'N1'}, 'cg':{'role':'cg'}, 'red':{'role':'law'}, 'med':{'role':'med'}, 'gray':{'role':'mil'}, 'emg':{'em':'general', 'sq':'7700'}}
with sync_playwright() as pw:
    b = pw.chromium.launch(executable_path='/usr/bin/google-chrome'); pg = b.new_page(viewport={'width':400, 'height':400})
    pg.add_init_script("localStorage.setItem('dws.setupDone','1')")
    pg.goto('http://127.0.0.1:8765/?t=testtoken'); pg.wait_for_timeout(4000)
    pg.evaluate("go('map')"); pg.wait_for_timeout(1500)
    # a stage: transparent page, one icon at a time, animations stopped
    pg.evaluate(f"""() => {{ const st = document.createElement('div'); st.id = 'stage'; st.style.cssText = 'position:fixed;left:0;top:0;width:{BOX}px;height:{BOX}px;display:flex;align-items:center;justify-content:center;z-index:999999;background:transparent';
      document.body.appendChild(st); const css = document.createElement('style'); css.textContent = '#stage *{{animation:none !important;transition:none !important}} #stage .lab,#stage .rolering{{display:none !important}} html,body{{background:transparent !important}}';
      document.head.appendChild(css); document.querySelectorAll('body > *:not(#stage)').forEach(e => e.style.visibility = 'hidden'); }}""")
    def shot(html, name):
        pg.evaluate("h => { document.getElementById('stage').innerHTML = h; }", html)
        pg.locator('#stage').screenshot(path=os.path.join(OUT, name + '.png'), omit_background=True)
    n = 0
    for t in ['/', '\\']:
        for c in range(33, 127):
            ch = chr(c)
            html = pg.evaluate("([t, c, z]) => MAP.symPic({key:'icon', symT:t, symC:c, lat:47.6, lon:-122.6, rf:true, course:0, label:''}, z)", [t, ch, Z])
            shot(html, 'sym-%02x-%02x' % (ord(t), c)); n += 1
    fams = pg.evaluate("Object.keys(AC_SHAPES)")
    for f in fams:
        for rn, extra in ROLES.items():
            e = dict({'ac':True, 'fam':f, 'kind':f, 'hex':'a1b2c3', 'label':'', 'alt':None, 'course':0, 'key':'ac:icon', 'role':'', 'em':'', 'sq':''}, **extra)
            html = pg.evaluate("([e, z]) => { MAP.sz = () => z; const ic = MAP.icon(e); const d = document.createElement('div'); d.innerHTML = ic.options.html; const s = d.querySelector('svg'); s.style.transform = ''; return s.outerHTML; }", [e, Z])
            shot(html, 'ac-%s-%s' % (f, rn)); n += 1
    kinds = pg.evaluate("Object.keys(SHIP_ICONS)")
    for k in kinds:
        html = pg.evaluate("([k, z]) => { const v = SHIP_ICONS[k]; return `<svg viewBox=\"0 0 24 24\" style=\"width:${z}px;height:${z}px\">${v.b}${shipLights({status:0, type:70, sog:5}, false, v)}</svg>`; }", [k, Z])
        shot(html, 'ship-' + k); n += 1
    tables = pg.evaluate("({wsf:WSF, wsfMmsi:[...WSF_MMSI], wsfTwo:[...WSF_TWO], ktFerry:KT_FERRY, ktMmsi:KT_MMSI, vehSym:Object.keys(VEH_SYM), apacSym:Object.keys(APAC_SYM)})")
    json.dump(tables, open(os.path.join(OUT, 'ships.json'), 'w'))
    b.close()
z = os.path.join(OUT, '..', 'icons.zip')
with zipfile.ZipFile(z, 'w', zipfile.ZIP_DEFLATED) as zz:
    for f in sorted(os.listdir(OUT)): zz.write(os.path.join(OUT, f), f)
print('icons', n, 'zip', os.path.getsize(z))
