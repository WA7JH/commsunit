const LIGHTCOL = {W:'#FFF6D8', R:'#FF3B3B', G:'#2BDC5A', Y:'#FFD84A', Bu:'#4DA3FF'};
// Reads a published light characteristic such as "Fl (2+1) G 6s", "Q R", "VQ (6) + LFl W 10s", "Mo (A) W 8s".
function lightParse(s){
  s = (s||'').replace(/\(\s*/g,'(').replace(/\s*\)/g,')').trim(); if (!s) return null;
  const k = /^(Al\.?\s*)?(LFl|FFl|IVQ|IQ|UQ|VQ|Q|Fl|Iso|Oc|Mo|F|Al)(?![a-z])/i.exec(s); if (!k) return null;
  const rest = s.slice(k[0].length), grp = (/^\s*\(([^)]*)\)/.exec(rest) || [])[1] || '', plus = ((/\+\s*(LFl|Fl)\b/i.exec(rest) || [])[1] || '').toUpperCase();
  const per = (/(\d+(?:\.\d+)?)\s*s\b/i.exec(rest) || [])[1];
  const cols = (rest.replace(/\([^)]*\)/g,' ').replace(/\+\s*(LFl|Fl)\b/ig,' ').match(/\b(W|R|G|Y|Bu)\b/g) || []).map(c => c === 'Bu' ? 'Bu' : c.toUpperCase());
  return {alt:!!k[1] || /^Al$/i.test(k[2]), kind:k[2].toUpperCase(), grp, plus, per:per ? +per*1000 : 0, cols:cols.length ? cols : ['W']};
}
// -> {seq:[[ms, color|null], ...], period}
function lightChar(str){
  const p = lightParse(str); if (!p) return null;
  const seq = []; let ci = 0;
  const col = () => LIGHTCOL[p.cols[p.alt ? (ci++ % p.cols.length) : 0]];
  const on = ms => seq.push([ms, col()]), off = ms => seq.push([ms, null]);
  const fill = per => { const used = seq.reduce((a, x) => a + x[0], 0); if (per > used) off(per - used); return Math.max(per, used); };
  let period;
  // On and off times from the Coast Guard's LED buoy lantern specification (502, Change 4, section 3.2.2), in
  // seconds: on, off, on, off... Mo (A) 8s uses the standard 0.4/0.6/2.0/5.0, since the specification's own row
  // for it doesn't add up.
  const USCG = {'FL||2500':[.3,2.2], 'FL||4000':[.4,3.6], 'FL||6000':[.6,5.4], 'FL|2+1|6000':[.3,.4,.3,1.2,.3,3.5],
    'FL|2|5000':[.4,.6,.4,3.6], 'FL|2|6000':[1,1,1,3], 'ISO||6000':[3,3], 'MO|A|8000':[.4,.6,2,5]};
  const spec = p.alt ? null : USCG[p.kind + '|' + p.grp.replace(/\s/g,'').toUpperCase() + '|' + p.per];
  if (spec) { spec.forEach((t, i) => i % 2 ? off(t*1000) : on(t*1000)); return {seq, period:p.per, cols:p.cols, text:lightText(str)}; }
  if (p.kind === 'F') { on(1000); period = 1000; }
  else if (p.kind === 'ISO') { period = p.per || 4000; on(period/2); off(period/2); }
  else if (p.kind === 'OC') { period = p.per || 4000; const n = +p.grp || 1, dark = Math.min(1000, period/(n*3)); for (let i = 0; i < n; i++) { off(dark); if (i < n-1) on(dark); } on(period - seq.reduce((a,x) => a+x[0], 0)); }
  else if (p.kind === 'MO') {
    const M = {A:'.-',B:'-...',C:'-.-.',D:'-..',E:'.',F:'..-.',G:'--.',H:'....',I:'..',J:'.---',K:'-.-',L:'.-..',M:'--',N:'-.',O:'---',P:'.--.',Q:'--.-',R:'.-.',S:'...',T:'-',U:'..-',V:'...-',W:'.--',X:'-..-',Y:'-.--',Z:'--..'};
    (M[(p.grp||'A').trim().toUpperCase()] || '.-').split('').forEach((d, i) => { if (i) off(600); on(d === '.' ? 400 : 2000); });
    period = fill(p.per || 8000);
  }
  else if (['Q','VQ','UQ','IQ','IVQ'].includes(p.kind)) {
    const cyc = p.kind === 'VQ' || p.kind === 'IVQ' ? 500 : p.kind === 'UQ' ? 250 : 1000, f = cyc * 0.3, n = +p.grp || 0;   // Q is 0.3 on, 0.7 off
    if (!n && !p.per && !p.kind.startsWith('I')) { on(f); off(cyc - f); period = cyc; }
    else { const cnt = n || Math.max(3, Math.round(((p.per || 10000) * 0.6) / cyc)); for (let i = 0; i < cnt; i++) { on(f); off(cyc - f); } if (p.plus === 'LFL') { on(2000); off(500); } period = fill(p.per || (cnt*cyc + 3000)); }
  }
  else {   // Fl, LFl, FFl, Al
    const comp = p.grp.includes('+'), groups = comp ? p.grp.split('+').map(x => +x || 1) : [+p.grp || 1], single = !comp && groups[0] === 1;
    const fl = p.kind === 'LFL' ? 2000 : single ? Math.max(300, Math.min(1000, (p.per || 4000) * .1)) : comp ? 300 : 400, gap = comp ? 400 : 600;
    groups.forEach((n, gi) => { if (gi) off(1200); for (let i = 0; i < n; i++) { if (i) off(gap); on(fl); } });
    if (p.alt && p.cols.length > 1 && !p.grp) { const half = (p.per || 2000) / 2; off(Math.max(300, half - fl)); on(fl); }
    period = fill(p.per || 4000);
  }
  return {seq, period, cols:p.cols, text:lightText(str)};
}
function lightText(str){
  const p = lightParse(str); if (!p) return str;
  const CN = {W:'white',R:'red',G:'green',Y:'yellow',Bu:'blue'}, cs = p.cols.map(c => CN[c]);
  const colTxt = cs.length > 1 ? cs.slice(0,-1).join(', ') + ' and ' + cs.at(-1) : cs[0];
  const base = {F:'Steady', FL:'Flashing', LFL:'Long flashing', Q:'Quick flashing', VQ:'Very quick flashing', UQ:'Ultra quick flashing', IQ:'Interrupted quick flashing', IVQ:'Interrupted very quick flashing', ISO:'Equal on and off', OC:'Occulting (mostly on, briefly dark)', MO:'Morse code "' + p.grp + '"', FFL:'Steady with brighter flashes', AL:'Alternating'}[p.kind];
  const groupTxt = p.grp && p.kind !== 'MO' ? (p.grp.includes('+') ? ', groups of ' + p.grp.replace('+', ' then ') : ', groups of ' + p.grp) : '';
  return ((p.alt && p.kind !== 'AL' ? 'Alternating ' : '') + base + ' ' + colTxt + groupTxt + (p.plus ? ' plus a long flash' : '') + (p.per ? ', every ' + (p.per/1000) + ' seconds' : '')).replace(/^./, c => c.toUpperCase());
}
function atonSvg(st, z, virt){
  const dash = virt ? ' stroke-dasharray="2.5 2"' : '', stroke = virt ? '#E4ECF0' : '#10161B', f = virt ? 'none' : st.fill;
  const band = st.band && !virt ? st.band : null;
  let body;
  // 3.44.1: buoys look like buoys: floating on a waterline, with a light tower on top when lighted
  const water = `<ellipse cx="12" cy="20" rx="8" ry="1.7" fill="#3B6E9E" opacity="${virt ? .35 : .75}"/>`, tower = lit => lit && !virt ? `<path d="M10.6 9.5L11.3 4.6h1.4l.7 4.9" fill="none" stroke="${stroke}" stroke-width="1.1"/><path d="M10.4 4.6h3.2" stroke="${stroke}" stroke-width="1.1"/>` : '';
  if (!st.float && (st.kind === 'can' || st.kind === 'nun')) body = `<path d="M12 12v8.5M9.5 20.5h5" stroke="${virt ? '#E4ECF0' : '#8A9399'}" stroke-width="1.4"${dash}/>` + (st.kind === 'can' ? `<rect x="7.5" y="3.5" width="9" height="9" fill="${f}" stroke="${stroke}" stroke-width="1.2"${dash}/>` : `<path d="M12 3L17 12H7Z" fill="${f}" stroke="${stroke}" stroke-width="1.2" stroke-linejoin="round"${dash}/>`) + (band ? `<rect x="8" y="7" width="8" height="2.2" fill="${band}"/>` : '');   // a fixed beacon: a daymark on a post
  else if (st.kind === 'can') body = water + tower(st.lit) + `<path d="M7.5 19.5L8.3 9.5h7.4l.8 10z" fill="${f}" stroke="${stroke}" stroke-width="1.3" stroke-linejoin="round"${dash}/>` + (band ? `<rect x="8.1" y="13" width="7.8" height="2.6" fill="${band}"/>` : '');
  else if (st.kind === 'nun') body = water + tower(st.lit) + `<path d="M12 ${st.lit ? 9 : 6}L17 19.5H7Z" fill="${f}" stroke="${stroke}" stroke-width="1.3" stroke-linejoin="round"${dash}/>` + (band ? `<rect x="9.6" y="14" width="4.8" height="2.4" fill="${band}"/>` : '');
  else if (st.kind === 'pillar') body = `<path d="M9 18L10.5 7h3L15 18Z" fill="${f}" stroke="${stroke}" stroke-width="1.2"${dash}/>` + (band ? `<rect x="9.8" y="11" width="4.4" height="3" fill="${band}"/>` : '') + (st.top ? {NN:'<path d="M10 5l2-3 2 3zM10 8l2-3 2 3z" fill="#141414"/>', SS:'<path d="M10 2l2 3 2-3zM10 5l2 3 2-3z" fill="#141414"/>', EE:'<path d="M10 4.5l2-3 2 3zM10 4.5l2 3 2-3z" fill="#141414"/>', WW:'<path d="M10 1.5l2 3 2-3zM10 7.5l2-3 2 3z" fill="#141414"/>'}[st.top] || '' : '');
  else if (st.kind === 'sphere') body = `<circle cx="12" cy="13" r="5" fill="${f}" stroke="${stroke}" stroke-width="1.3"${dash}/>` + (band && !virt ? '<path d="M10.2 8.4v9.2M13.8 8.4v9.2" stroke="#fff" stroke-width="1.4"/>' : '');
  else if (st.kind === 'light') body = `<path d="M10 19h4l-.8-9h-2.4z" fill="${f === 'none' ? 'none' : '#E9EDF0'}" stroke="${stroke}" stroke-width="1.2"${dash}/><path d="M9 19h6" stroke="${stroke}" stroke-width="1.4"/>`;
  else if (st.kind === 'racon') body = `<circle cx="12" cy="12" r="5" fill="none" stroke="#C66BFF" stroke-width="1.6"${dash}/><circle cx="12" cy="12" r="1.5" fill="#C66BFF"/>`;
  else body = `<circle cx="12" cy="12" r="3.5" fill="${f}" stroke="${stroke}" stroke-width="1.2"${dash}/>`;
  return `<svg viewBox="0 0 24 24" style="width:${z}px;height:${z}px">${body}</svg>`;
}
// One clock drives every visible light (about 10 times a second), so hundreds of lights cost very little.
// Windows "Animation effects" off makes the browser ask for reduced motion, which stops every flashing symbol.
// The map says so, and "Animate anyway" turns the page's reduced-motion rules off for this computer.
const MOTION = {
  mq:window.matchMedia ? matchMedia('(prefers-reduced-motion: reduce)') : null, saved:[],
  pref(){ try { return localStorage.getItem('dws.animate') === '1'; } catch(e){ return false; } },
  apply(){
    const reduced = !!(this.mq && this.mq.matches), force = this.pref();
    const note = $('#mapAnimNote'); if (note) { note.hidden = !reduced; note.style.display = reduced ? 'flex' : 'none'; }
    if ($('#mapAnimate')) $('#mapAnimate').checked = force;
    if (force && reduced && !this.saved.length) {
      for (const sh of document.styleSheets) { let rs; try { rs = sh.cssRules; } catch(e){ continue; }
        for (let i = rs.length - 1; i >= 0; i--) { const r = rs[i]; if (r.media && /prefers-reduced-motion/.test(r.media.mediaText)) { this.saved.push([sh, r.cssText, i]); sh.deleteRule(i); } } }
    } else if ((!force || !reduced) && this.saved.length) {
      this.saved.slice().reverse().forEach(([sh, txt, i]) => { try { sh.insertRule(txt, Math.min(i, sh.cssRules.length)); } catch(e){} }); this.saved = [];
    }
    if (typeof LAMPS !== 'undefined') LAMPS.reduced = reduced && !force;
  }
};
const LAMPS = {
  list:new Map(), timer:null, reduced:window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches && localStorage.getItem('dws.animate') !== '1',
  // Each light gets its own random place in its cycle (real buoys aren't synchronized), picked once and kept.
  phase:new Map(),
  add(el, ch, id){ if (!el || !ch) return; let f = this.phase.get(id); if (f == null) { f = Math.random(); this.phase.set(id, f); } this.list.set(el, {ch, off:Math.floor(f * ch.period)}); this.start(); },
  start(){ if (!this.timer) this.timer = setInterval(() => this.tick(), 100); },
  tick(){
    const flash = $('#mapAtonFlash') && $('#mapAtonFlash').checked, now = Date.now();
    for (const [el, l] of this.list) {
      if (!el.isConnected) { this.list.delete(el); continue; }
      let c = null;
      if (!flash || this.reduced) c = l.ch.seq.find(x => x[1]) ? l.ch.seq.find(x => x[1])[1] : null;
      else { let t = (now + l.off) % l.ch.period; for (const [ms, col] of l.ch.seq) { if (t < ms) { c = col; break; } t -= ms; } }
      const br = (+(($('#mapLightBr')||{}).value) || 70) / 100, v = (c || '') + br;
      if (el._c !== v) { el._c = v; el.style.opacity = c ? (flash && !this.reduced ? 0.35 + 0.65*br : 0.2 + 0.45*br) : 0; if (c) { el.style.background = c; el.style.boxShadow = `0 0 ${Math.round(2 + 12*br)}px ${Math.round(6*br)}px ${c}`; el.style.transform = `translateX(-50%) scale(${(0.7 + 0.6*br).toFixed(2)})`; } }
    }
    if (!this.list.size) { clearInterval(this.timer); this.timer = null; }
  }
};
// 3.57.0: when an item on the map was last heard: how long ago, counting while its window is open, then the date and time.
const LH = {
  ago(ms){ const s = Math.max(0, Math.floor(ms / 1000)), d = Math.floor(s / 86400), h = Math.floor(s / 3600) % 24, m = Math.floor(s / 60) % 60; return (d ? d + ' d ' : '') + (s >= 3600 ? h + ' h ' : '') + (s >= 60 ? m + ' min ' : '') + s % 60 + ' s ago'; },
  at(ts){ return new Date(ts).toLocaleDateString([], {month:'short', day:'numeric', year:'numeric'}) + ', ' + fmtTime(ts); },
  of(ev, x){ return ev.replay ? ev.ts : x.last || ev.ts || Date.now(); },   // a recording's own times are old; the replay's are now
  late(e){ return !!e.wx && Date.now() - e.last > 2 * 3600e3; },   // an old weather report is marked
  html(e, note){ return (e.last ? `<div class="pp-lh${this.late(e) ? ' old' : ''}" data-lh="${esc(e.key)}" data-ts="${e.last}"><b>Last heard ${this.ago(Date.now() - e.last)}</b><span>${this.at(e.last)}</span></div>` : '') + (note ? `<div>${note}</div>` : ''); },
  // Only the text changes, so the buttons and the map stay put. When the item has been heard again, its readings are brought up to date too.
  // Your own objects: when each was last sent, the same way (3.58.0)
  sentAt(o){ return o.sentAt != null ? +o.sentAt : +o.step >= 1 ? +o.last : 0; },
  sent(o, how){
    const ts = this.sentAt(o), failed = o.paused !== '1' && !+o.last;   // the last try didn't go out
    return `<div class="sentln"${ts ? ` data-ts="${ts}"` : ''}><b>${ts ? 'Last sent ' + this.ago(Date.now() - ts) : 'Not sent yet'}</b>${ts ? `<span>${this.at(ts)}</span>` : ''}${how ? `<span>${how}</span>` : ''}${failed ? `<span class="wait">${+o.every ? 'Waiting to send' + (o.via === 'both' ? ' by radio' : '') : 'The last try didn\'t go out. Press Send now.'}</span>` : ''}</div>`;
  },
  tick(){
    document.querySelectorAll('.sentln[data-ts]').forEach(el => { el.firstChild.textContent = 'Last sent ' + this.ago(Date.now() - el.dataset.ts); });
    document.querySelectorAll('.pp-lh').forEach(el => {
      const e = MAP.ents[el.dataset.lh], ts = e && e.last || +el.dataset.ts;
      el.firstChild.textContent = 'Last heard ' + this.ago(Date.now() - ts);
      if (e) el.classList.toggle('old', this.late(e));
      if (ts === +el.dataset.ts) return;
      el.dataset.ts = ts; el.lastChild.textContent = this.at(ts);
      const pp = el.closest('.pp'), t = document.createElement('template'); try { t.innerHTML = MAP.popup(e); } catch(x){ return; }
      ['.pp-g', '.wxp'].forEach(q => { const a = pp.querySelector(q), b = t.content.querySelector(q); if (a && b && a.innerHTML !== b.innerHTML) a.innerHTML = b.innerHTML; });
    });
  }
};
setInterval(() => LH.tick(), 1000);
const ATON = {
  on(){ return $('#mapAton').checked; },
  onEvent(ev){
    (ev.gone||[]).forEach(m => MAP.drop('at:'+m));
    (ev.atons||[]).forEach(a => {
      const key = 'at:'+a.mmsi; let e = MAP.ents[key]; const isNew = !e;
      if (!e) e = MAP.ents[key] = {key, aton:true, track:[], rf:false, is:false};
      Object.assign(e, {label:a.name || 'Aid '+a.mmsi, name:a.name, mmsi:a.mmsi, atype:a.atype, lat:a.lat, lon:a.lon, virt:!!a.virt, off:!!a.off, ll:a.ll || null, last:LH.of(ev, a)});
      if (MAP.map) MAP.draw(e);
    });
  },
  icon(e, z){
    const st = atonStyle(e.atype), zz = Math.max(14, Math.round(z * 0.85));
    const ch = !e.virt ? lightChar((e.ll && e.ll.char) || st.def) : null; st.lit = !!ch;
    const lamp = ch ? `<span class="lamp" style="width:${Math.max(5, Math.round(zz/4))}px;height:${Math.max(5, Math.round(zz/4))}px;top:${Math.round(zz*0.08)}px"></span>` : '';
    const off = e.off ? `<span class="offpos" title="Reported off position">!</span>` : '';
    return {html:atonSvg(st, zz, e.virt) + lamp + off + MAP.lab(esc(e.label), zz), z:zz, ch};
  },
  popup(e, row, card, common, dist){
    const st = atonStyle(e.atype), ll = e.ll, ch = !e.virt ? (ll && ll.char ? ll.char : st.def) : ''; st.lit = !!ch;
    const rows = row('Type', esc(ATON_TYPES[e.atype] || 'Aid to navigation') + (e.virt ? ' <span class="pp-u">virtual: no physical aid, AIS only</span>' : ''))
      + row('Light', ch ? esc(lightText(ch)) + ` <span class="pp-u">${esc(ch)}${ll && ll.char ? '' : ', standard for this type'}</span>` : e.virt ? 'None (virtual aid)' : '')
      + row('Light List', ll ? esc(ll.llnr) + (ll.name && ll.name.toUpperCase() !== (e.name||'').toUpperCase() ? ` <span class="pp-u">${esc(ll.name)}</span>` : '') : '')
      + row('Range', ll && ll.range ? ll.range + ' nm' : '') + row('Height', ll && ll.height ? ll.height + ' ft' : '') + row('Structure', ll && ll.struct ? esc(ll.struct) : '')
      + row('Distance', dist) + row('MMSI', esc(e.mmsi));
    const badge = e.off ? ['Off position', 'emg'] : e.virt ? ['Virtual', 'hl'] : null;
    return card(atonSvg(st, 26, e.virt), esc(e.label), 'Aid to navigation (AIS)', badge, rows, LH.html(e), common);
  }
};

/* ================================================ WEATHER COLOR KEY */
// Radar reflectivity colors (NWS scale, as on the radar tiles) and the outline colors of the warnings in view.
const WXKEY = {
  ctl:null,
  // the colors the radar picture itself uses (3.59.0), 5 dBZ apart
  bands:[['#5B70A6',5],['#4568A6',10],['#5BA6CB',15],['#43D67E',20],['#0FBC15',25],['#0B840E',30],['#08620A',35],['#FFE200',40],['#FFB600',45],['#F80000',50],['#B80000',55],['#FFEAFF',60],['#FF75FF',65],['#A400F7',70]],
  snowBands:['#E4F1FF','#CFE6FF','#9FC8FF','#6E9CFF','#8A6CF0','#C058E8','#E040C0'],
  // NOHRSC's own depth colors: from this many inches up
  depth:[['#A9BFBF',.4],['#65C1C5',2],['#63A9CD',4],['#5079CA',10],['#3C3CC3',20],['#5A1EC3',39],['#7D00B9',59],['#B400B0',98],['#A01070',197]],
  update(){
    if (!MAP.map) return;
    const radar = WX.on(), depth = $('#mapSnow').checked, warns = [];
    if ($('#mapWxWarn').checked && WX.alertsLayer) {
      const seen = new Map(); WX.alertsLayer.eachLayer(l => { const ev = l.feature && l.feature.properties.event; if (ev && !seen.has(ev)) seen.set(ev, WX.color(ev)); });
      [...seen].sort((a, b) => a[0].localeCompare(b[0])).forEach(x => warns.push(x));
    }
    // Temperature key, while weather stations with a temperature are on the map.
    const temps = Object.values(MAP.ents).some(e => (symKey(e) === '/_' || symKey(e) === '\\_') && e.wx && e.wx.tf != null && MAP.marks[e.key] && MAP.visible(e));
    if (!radar && !depth && !warns.length && !temps) { if (this.ctl) { this.ctl.remove(); this.ctl = null; } return; }
    if (!this.ctl) {
      this.ctl = L.control({position:'bottomright'});
      this.ctl.onAdd = () => { const d = L.DomUtil.create('div', 'wxkey'); d.setAttribute('role', 'region'); d.setAttribute('aria-label', 'Weather color key'); L.DomEvent.disableClickPropagation(d); L.DomEvent.disableScrollPropagation(d); return d; };
      this.ctl.addTo(MAP.map);
    }
    let h = '';
    if (temps) { const km = UNITS === 'km', lab = f => km ? Math.round((f - 32) * 5 / 9) : f;
      h += `<h5>Temperature</h5><div class="bar" aria-hidden="true">${Array.from({length:14}, (_, i) => `<span style="background:${wxTempColor(10 + i * 95 / 13)}"></span>`).join('')}</div>`
        + `<div class="ticks" aria-hidden="true"><span>${lab(10)}</span><span>${lab(32)}</span><span>${lab(50)}</span><span>${lab(78)}</span><span>${lab(105)}${km ? '°C' : '°F'}</span></div>`; }
    if (radar) h += (temps ? '<div class="wsep"></div>' : '') + `<h5>Radar</h5><div class="bar" aria-hidden="true">${this.bands.map(([c, z]) => `<span style="background:${c}" title="${z} dBZ"></span>`).join('')}</div>`
      + `<div class="ticks" aria-hidden="true"><span>5</span><span>20</span><span>35</span><span>50</span><span>65+ dBZ</span></div>`
      + `<div class="words"><span>Very light</span><span>Light</span><span>Moderate</span><span>Heavy</span><span>Hail</span></div>`
      + (!WX.snowOn() ? '' : WX.noTypes ? '<div class="small" style="margin-top:5px">Rain or snow isn\'t known right now, so it\'s all in rain colors.</div>' : `<h5 class="wsep">Where it's snowing</h5><div class="bar" aria-hidden="true">${this.snowBands.map(c => `<span style="background:${c}"></span>`).join('')}</div><div class="kw3"><span>Light</span><span>Moderate</span><span>Heavy</span></div>`);
    if (depth) { const km = UNITS === 'km', d = v => km ? (v < 1 ? 1 : Math.round(v * 2.54)) : v;
      h += `<h5${radar || temps ? ' class="wsep"' : ''}>Snow on the ground, ${km ? 'cm' : 'inches'}</h5><div class="bar" aria-hidden="true">${this.depth.map(([c]) => `<span style="background:${c}"></span>`).join('')}</div><div class="kw9">${this.depth.map(([, v], i) => `<span>${d(v)}${i === 8 ? '+' : ''}</span>`).join('')}</div>`; }
    if (warns.length) h += `<h5${radar || depth || temps ? ' class="wsep"' : ''}>Warnings in view</h5>` + warns.map(([ev, c]) => `<div class="wl"><i class="${/Watch/i.test(ev) ? 'dash' : ''}" style="border-color:${c}"></i>${esc(ev)}</div>`).join('');
    let min = false; try { min = localStorage.getItem('dws.key') === '0'; } catch(e){ QUIET(e); } const kc = this.ctl.getContainer(); kc.classList.toggle('min', min);
    kc.innerHTML = min ? '<button class="kh" type="button" style="padding:0">Color key</button>' : '<button class="kh" type="button" title="Fold this away">Hide</button>' + h;
    kc.querySelector('.kh').onclick = () => { try { localStorage.setItem('dws.key', min ? '1' : '0'); } catch(e){ QUIET(e); } this.update(); };
  }
};

// Weather stations come and go without a radar change: keep the temperature key in step.
setInterval(() => { try { WXKEY.update(); } catch(e){ QUIET(e); } }, 10000);

/* ================================================ OVERLAPPING MARKERS */
// Hovering a marker that sits on top of others lists them all, so any one can be picked.
const OVL = {
  t:null, h:null, el:null, PX:18,
  hover(key){
    clearTimeout(this.h); clearTimeout(this.t);
    this.t = setTimeout(() => this.show(key), 350);
  },
  leave(){ clearTimeout(this.t); clearTimeout(this.h); this.h = setTimeout(() => this.hide(), 450); },
  near(key){
    const m0 = MAP.marks[key]; if (!m0 || !m0._icon || !MAP.map) return [];
    const p0 = MAP.map.latLngToContainerPoint(m0.getLatLng());
    return Object.entries(MAP.marks).filter(([k, m]) => m._icon && MAP.ents[k] && MAP.map.latLngToContainerPoint(m.getLatLng()).distanceTo(p0) <= this.PX).map(([k]) => k);
  },
  icon(e){
    if (e.ac) return '<span class="ovl-i">✈</span>';
    if (e.drone) return `<span class="ovl-i">${droneSvg(16, e)}</span>`;
    if (e.ship) return '<span class="ovl-i">⛴</span>';
    try { return '<span class="ovl-i">' + symHtml(e.symT || '/', e.symC || '/', 16) + '</span>'; } catch(x){ return '<span class="ovl-i">•</span>'; }
  },
  kind(e){
    if (e.ac) return 'Aircraft' + (e.alt != null ? ', ' + fmtAlt(e.alt) : '');
    if (e.drone) return 'Drone' + (e.hgt != null ? ', ' + fmtAlt(e.hgt) + ' up' : '');
    if (e.ship) return 'Ship';
    if (e.aton) return 'Aid to navigation';
    if (e.wx) return 'Weather station';
    return e.obj ? 'Object' + (e.by ? ' from ' + e.by : '') : (e.kind || 'Station');
  },
  show(key){
    const ks = this.near(key); if (ks.length < 2) { this.hide(); return; }
    const m0 = MAP.marks[key], p = MAP.map.latLngToContainerPoint(m0.getLatLng());
    if (!this.el) {
      this.el = document.createElement('div'); this.el.className = 'ovl'; MAP.map.getContainer().appendChild(this.el);
      this.el.addEventListener('mouseenter', () => clearTimeout(this.h)); this.el.addEventListener('mouseleave', () => this.leave());
      this.el.addEventListener('click', ev => { const b = ev.target.closest('[data-ovl]'); if (!b) return; ev.preventDefault(); const mk = MAP.marks[b.dataset.ovl]; this.hide(); if (mk) mk.openPopup(); });
      L.DomEvent.disableClickPropagation(this.el); L.DomEvent.disableScrollPropagation(this.el);
    }
    const sorted = ks.map(k => MAP.ents[k]).sort((a, b) => (TACT.label(a) || a.label || '').localeCompare(TACT.label(b) || b.label || ''));
    this.el.innerHTML = `<div class="ovl-h">${ks.length} here. Pick one:</div>` + sorted.slice(0, 30).map(e => `<a href="#" data-ovl="${esc(e.key)}">${this.icon(e)}<span><b>${esc(TACT.label(e) || e.label || e.key)}</b><small>${esc(this.kind(e))}</small></span></a>`).join('') + (sorted.length > 30 ? `<div class="ovl-h">and ${sorted.length - 30} more: zoom in</div>` : '');
    const W = MAP.map.getContainer().clientWidth, H = MAP.map.getContainer().clientHeight;
    this.el.style.display = 'block';
    const w = this.el.offsetWidth, h = this.el.offsetHeight;
    this.el.style.left = Math.max(6, Math.min(W - w - 6, p.x + 18)) + 'px';
    this.el.style.top = Math.max(6, Math.min(H - h - 6, p.y - 10)) + 'px';
  },
  hide(){ if (this.el) this.el.style.display = 'none'; }
};

/* ================================================ MAP LIST WINDOW */
// A movable, resizable window listing what's on the map: stations by callsign, aircraft by tail number, ships by name or MMSI.
const MLIST = {
  el:null, sig:'', prefs:{show:false, open:{st:true, ob:true, ac:true, dr:true, sh:true}},
  load(){ try { Object.assign(this.prefs, JSON.parse(localStorage.getItem('dws.mapList') || '{}')); } catch(e){ QUIET(e); } },
  save(){ try { const el = this.el; if (el) Object.assign(this.prefs, {x:el.offsetLeft, y:el.offsetTop, w:el.offsetWidth, h:el.offsetHeight}); localStorage.setItem('dws.mapList', JSON.stringify(this.prefs)); } catch(e){ QUIET(e); } },
  init(){
    if (this.el || !MAP.map) return; this.load();
    const box = $('#mapBox'), el = this.el = document.createElement('div');
    el.className = 'maplist'; el.hidden = true; el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Stations, aircraft and ships on the map');
    el.innerHTML = `<div class="mlh" title="Drag to move"><b>On the map</b><button type="button" class="mlx" aria-label="Hide the list" title="Hide">×</button></div>
      <input class="mlq" type="search" placeholder="Find a callsign, object, tail number, name or MMSI" aria-label="Find on the map">
      <label class="check small mlonly"><input type="checkbox" class="mlo"> Show only matches on the map</label>
      <div class="mlb"></div>`;
    box.appendChild(el); L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el);
    const p = this.prefs; if (p.w) { el.style.width = p.w + 'px'; el.style.height = p.h + 'px'; }
    if (p.x != null) { el.style.left = p.x + 'px'; el.style.top = p.y + 'px'; el.style.right = 'auto'; }
    // Drag by the title bar
    const hd = el.querySelector('.mlh');
    hd.addEventListener('pointerdown', ev => {
      if (ev.target.closest('button')) return;
      const sx = ev.clientX, sy = ev.clientY, ox = el.offsetLeft, oy = el.offsetTop; hd.setPointerCapture(ev.pointerId);
      const mv = e2 => { this.place(ox + e2.clientX - sx, oy + e2.clientY - sy); };
      const up = () => { hd.removeEventListener('pointermove', mv); hd.removeEventListener('pointerup', up); this.save(); };
      hd.addEventListener('pointermove', mv); hd.addEventListener('pointerup', up); ev.preventDefault();
    });
    el.querySelector('.mlx').onclick = () => this.show(false);
    el.querySelector('.mlq').addEventListener('input', () => { this.sig = ''; this.render(); this.applyOnly(); });
    el.querySelector('.mlo').addEventListener('change', () => this.applyOnly());
    el.querySelector('.mlb').addEventListener('click', ev => { const b = ev.target.closest('[data-k]'); if (b) this.go(b.dataset.k); });
    el.querySelector('.mlb').addEventListener('toggle', ev => { const d = ev.target; if (d.dataset && d.dataset.g) { this.prefs.open[d.dataset.g] = d.open; this.save(); } }, true);
    new ResizeObserver(() => { clearTimeout(this.rt); this.rt = setTimeout(() => this.save(), 300); }).observe(el);
    window.addEventListener('resize', () => { if (!el.hidden) this.place(el.offsetLeft, el.offsetTop); });
    // A List button on the map itself, so it's reachable with the controls hidden or in full screen
    const ctl = L.control({position:'topleft'});
    ctl.onAdd = () => { const d = L.DomUtil.create('div', 'leaflet-bar'); d.innerHTML = '<a href="#" role="button" title="Show or hide the list" aria-label="Show or hide the list" style="width:auto;padding:0 8px;font:600 12px/30px var(--body)">List</a>'; L.DomEvent.disableClickPropagation(d); d.firstChild.onclick = ev => { ev.preventDefault(); this.show(el.hidden); }; return d; };
    ctl.addTo(MAP.map);
    setInterval(() => { if (!el.hidden) this.render(); }, 2000);
    this.show(!!p.show, true);
  },
  // Show only matches: hide everything on the map that doesn't match the search.
  applyOnly(){
    const q = this.el.querySelector('.mlq').value.trim().toUpperCase(), on = this.el.querySelector('.mlo').checked && !!q;
    const nq = on ? q : ''; if (nq === (MAP.onlyQ || '')) return;
    MAP.onlyQ = nq; MAP.redrawAll(); try { MAP.towerGroups(); } catch(e){ QUIET(e); }
  },
  findOf(e){
    if (e.ac) return [e.n, e.label, e.call, e.hex].join(' ');
    if (e.drone) return ['drone', e.id, e.label, e.op, e.note, e.type].join(' ');
    if (e.ship) return [e.name, e.mmsi, e.call, e.label].join(' ');
    return [e.label, e.key, e.by, e.comment, typeof TACT !== 'undefined' ? TACT.label(e) : ''].join(' ');
  },
  matches(e, q){ return String(this.findOf(e)).toUpperCase().includes(q); },
  place(x, y){ const el = this.el, box = $('#mapBox'); x = Math.max(0, Math.min(x, box.clientWidth - el.offsetWidth)); y = Math.max(0, Math.min(y, box.clientHeight - el.offsetHeight));
    el.style.left = x + 'px'; el.style.top = y + 'px'; el.style.right = 'auto'; },
  show(on, quiet){
    if (!this.el) return; this.el.hidden = !on; this.prefs.show = !!on; $('#mapListBtn').setAttribute('aria-pressed', on ? 'true' : 'false');
    if (on) { this.sig = ''; this.render(); if (this.el.style.left) this.place(this.el.offsetLeft, this.el.offsetTop); if (!quiet) this.el.querySelector('.mlq').focus(); }
    if (!quiet) this.save();
  },
  ago(t){ const s = Math.max(0, (Date.now() - t) / 1000); return s < 90 ? 'now' : s < 3600 ? Math.round(s/60) + ' min' : s < 86400 ? Math.round(s/3600) + ' h' : Math.round(s/86400) + ' d'; },
  rows(){
    const st = [], ac = [], sh = [], ob = [], dr = [];
    Object.values(MAP.ents).forEach(e => {
      if (e.lat == null || e.dead || e.aton || !MAP.visible(e)) return;
      if (e.ac) {
        const name = e.n || e.label || e.call || e.hex, other = [e.label, e.call, e.hex].find(x => x && x !== name) || '';
        const c = acColor(e), em = acEmerg(e), t = this.acTag(c, em);
        ac.push({k:e.key, name, find:[e.n, e.label, e.call, e.hex, t && t.text].join(' '), meta:(e.alt != null && e.alt !== '' ? Number(e.alt).toLocaleString() + ' ft' : '') , sub:other, sw:c, tag:t, rank:t ? t.rank : 9});
      } else if (e.drone) {
        const em = e.status === 'emergency';
        dr.push({k:e.key, name:e.label, find:this.findOf(e), meta:e.lost ? 'signal lost' : e.hgt != null ? fmtAlt(e.hgt) + ' up' : '', sub:e.id.replace(/^mac:/, ''), ico:droneSvg(18, e), tag:em ? {cls:'emg', text:'Emergency', title:'The drone says it has an emergency'} : null, rank:em ? 0 : 9});
      } else if (e.ship) {
        const name = e.name || String(e.mmsi || e.label);
        const c = shipColor(e), t = this.shTag(c, isWsf(e), isKt(e));
        sh.push({k:e.key, name, find:[e.name, e.mmsi, e.call, e.label, t && t.text].join(' '), meta:e.sog == null ? '' : e.sog < 0.5 ? 'at anchor' : (Math.round(e.sog*10)/10) + ' kn', sub:e.name ? String(e.mmsi||'') : '', sw:c, ico:`<svg viewBox="0 0 24 24" width="18" height="18" style="overflow:visible">${(SHIP_ICONS[shipKind(e, SHTAGS.of(e) || c.role)] || SHIP_ICONS.other).b}</svg>`, ferry:isWsf(e), tag:t, rank:t ? t.rank : 9});
      } else if (e.obj) {
        const hlo = HL.has(e.key) ? {cls:'hl', text:'Highlighted', rank:0.5} : null;
        ob.push({k:e.key, name:e.label, tag:hlo, rank:hlo ? 0.5 : 9, find:this.findOf(e), meta:e.last ? this.ago(e.last) : '', sub:e.by ? 'by ' + e.by : '', ico:symKey(e) === '/r' ? `<svg viewBox="0 0 24 24" width="18" height="18">${TOWER.body}</svg>` : null});
      } else {
        const vk3 = VEH_SYM[symKey(e)];
        const hls = HL.has(e.key) ? {cls:'hl', text:'Highlighted', rank:0.5} : null;
        st.push({k:e.key, name:TACT.label(e), tag:hls, rank:hls ? 0.5 : 9, ico:vk3 ? `<svg viewBox="0 0 24 24" width="18" height="18" style="overflow:visible">${VEH[vk3].b}</svg>` : symKey(e) === '/r' ? `<svg viewBox="0 0 24 24" width="18" height="18">${TOWER.body}</svg>` : symHtml(symOf(e)[0], symOf(e)[1], 18), find:e.label + ' ' + TACT.label(e), meta:this.ago(e.last) + ' · ' + (e.rf && e.is ? 'radio + internet' : e.rf ? 'radio' : 'internet'), sub:''});
      }
    });
    // Tagged aircraft and ships first (emergencies at the very top), then by name.
    const by = (a, b) => (a.rank ?? 9) - (b.rank ?? 9) || a.name.localeCompare(b.name, undefined, {numeric:true});
    (MAP.objs || []).forEach(o => { if (!ob.some(x => x.name === o.name)) { const h = HL.has('obj:' + o.name) ? {cls:'hl', text:'Highlighted', rank:0.5} : null; ob.push({k:'mine:' + o.name, name:o.name, tag:h, rank:h ? 0.5 : 9, find:o.name + ' ' + (o.comment || ''), meta:'yours', sub:o.comment || ''}); } });
    return {st:st.sort(by), ob:ob.sort(by), ac:ac.sort(by), dr:dr.sort(by), sh:sh.sort(by)};
  },
  // The same tags and colors the map uses.
  acTag(c, em){
    if (em) return {cls:'emg', text:'Emergency' + (em.code ? ' ' + em.code : ''), title:em.text, rank:0};
    return {cg:{cls:'cg', text:'Coast Guard', rank:1}, law:{cls:'law', text:'Law enforcement', rank:2}, fire:{cls:'fire', text:'Firefighting', rank:2}, med:{cls:'med', text:'Medical', rank:2}, hl:{cls:'hl', text:'Highlighted', rank:0.5}}[c.role] || null;
  },
  shTag(c, ferry, kt){
    if (c.role === 'cg') return {cls:'cg', text:'Coast Guard', rank:1};
    if (c.role === 'hl') return {cls:'hl', text:'Highlighted', rank:0.5};
    if (c.role === 'law') return {cls:'law', text:'Law enforcement', rank:2};
    if (c.role === 'sar') return {cls:'sar', text:'Search and rescue', rank:2};
    if (c.role === 'med') return {cls:'med', text:'Medical', rank:2};
    if (ferry) return {cls:'wsf', text:'Ferry', rank:4};
    if (kt) return {cls:'kt', text:'Kitsap ferry', rank:4};
    return null;
  },
  swatch(x){
    if (x.ico) return `<i class="mlico" aria-hidden="true">${x.ico}</i>`;
    if (!x.sw) return '';
    const two = x.sw.role === 'cg' || x.ferry, bg = two ? `linear-gradient(90deg,${x.sw.fill} 55%,#fff 55%)` : x.sw.fill;
    return `<i class="mlsw${x.tag ? ' ' + x.tag.cls : ''}" aria-hidden="true" style="background:${bg};border-color:${x.sw.stroke}"></i>`;
  },
  render(){
    if (!this.el || this.el.hidden) return;
    const q = this.el.querySelector('.mlq').value.trim().toUpperCase(), r = this.rows();
    const f = l => q ? l.filter(x => String(x.find).toUpperCase().includes(q)) : l;
    const groups = [['st', 'Stations', f(r.st), 'No stations'], ['ob', 'Objects', f(r.ob), 'No objects'], ['ac', 'Aircraft', f(r.ac), $('#mapAc').checked ? 'No aircraft' : 'Aircraft are turned off']].concat(r.dr.length || (DRONES.cfg && DRONES.cfg.on) ? [['dr', 'Drones', f(r.dr), $('#mapDrones').checked ? 'No drones' : 'Drones are turned off']] : []).concat([['sh', 'Ships', f(r.sh), $('#mapShips').checked ? 'No ships' : 'Ships are turned off']]);
    const html = groups.map(([g, t, l, none]) => `<details data-g="${g}"${this.prefs.open[g] !== false ? ' open' : ''}><summary>${t}<span class="n">(${l.length})</span></summary>`
      + (l.length ? l.map(x => `<button type="button" class="mlr${x.sw ? ' sw' : ''}" data-k="${esc(x.k)}" title="${esc(x.tag && x.tag.title ? x.tag.title + ': show on the map' : 'Show on the map')}">${this.swatch(x)}<span class="c">${esc(x.name)}${x.tag ? ` <span class="mltag ${x.tag.cls}">${esc(x.tag.text)}</span>` : ''}${x.sub ? ` <span class="m">${esc(x.sub)}</span>` : ''}</span><span class="m">${esc(x.meta)}</span></button>`).join('') : `<div class="mle">${q ? 'No matches' : none}</div>`)
      + '</details>').join('');
    if (html === this.sig) return;
    const b = this.el.querySelector('.mlb'), top = b.scrollTop, foc = document.activeElement && document.activeElement.dataset && document.activeElement.dataset.k;
    this.sig = html; b.innerHTML = html; b.scrollTop = top;
    if (foc) { const n = b.querySelector(`[data-k="${CSS.escape(foc)}"]`); if (n) n.focus(); }
  },
  go(k){
    if (k.startsWith('mine:')) { const m = MAP.objMarks[k.slice(5)]; if (m) { MAP.map.setView(m.getLatLng(), Math.max(MAP.map.getZoom(), 12)); setTimeout(() => m.openPopup(), 250); } return; }
    const e = MAP.ents[k], m = MAP.marks[k]; if (!e || e.lat == null) return;
    MAP.map.setView([e.lat, e.lon], Math.max(MAP.map.getZoom(), 12));
    if (m) setTimeout(() => MAP.reveal(m, () => m.openPopup()), 250);
  }
};

// History playback: where stations, objects, aircraft and ships went, and how their symbol and comment changed.
const PLAY = {
  keys:new Set(), data:{}, t:0, t0:0, t1:0, playing:false, speed:10, timer:null, layer:null, marks:{}, lines:{}, el:null, range:24,
  name(k){ return k.startsWith('ac:') ? 'Aircraft ' + k.slice(3).toUpperCase() : k.startsWith('sh:') ? 'Ship ' + k.slice(3) : k.startsWith('dr:') ? droneLabel(k.slice(3)) : k.startsWith('obj:') ? k.slice(4) : k; },
  async add(k){
    if (!MAP.map) return;
    if (k.startsWith('mine:')) k = 'obj:' + k.slice(5);
    this.ui(); this.keys.add(k); MAP.redrawAll(); await this.load(); this.chips();
    if (!this.playing) this.seek(this.t1);
    MAP.map.closePopup();
  },
  remove(k){ this.keys.delete(k); delete this.data[k]; if (this.marks[k]) { this.marks[k].remove(); delete this.marks[k]; } if (this.lines[k]) { this.lines[k].remove(); delete this.lines[k]; } MAP.redrawAll(); if (!this.keys.size) this.close(); else { this.chips(); this.bounds(); this.render(); } },
  close(){ this.pause(); this.keys.clear(); this.data = {}; Object.values(this.marks).forEach(m => m.remove()); Object.values(this.lines).forEach(m => m.remove()); this.marks = {}; this.lines = {}; if (this.el) { this.el.hidden = true; this.el.style.display = 'none'; } MAP.redrawAll(); },   // .playbar sets display:flex, which beats the hidden attribute
  async load(){
    const to = Date.now(), from = to - this.range * 3600000;
    try {
      const r = await api('/api/history?keys=' + encodeURIComponent([...this.keys].join('\n')) + '&from=' + from + '&to=' + to);
      this.data = {}; [...this.keys].forEach(k => this.data[k] = []);
      (r.entries || []).forEach(([ms, k, d]) => { const p = this.parse(k, d, ms); if (p && this.data[k]) this.data[k].push(p); });
      if (r.cut) toast('That\'s a lot of history: showing the first part. Choose a shorter time range to see the rest.', true);
      this.oldest = r.oldest;
    } catch(e){ toast(e.message, true); }
    this.bounds(); 
  },
  parse(k, d, ms){
    if (d.startsWith('a ')) {
      const ap = aprsParse(d.slice(2)); if (!ap) return null;
      if (ap.lat == null && !ap.kill) return null;
      return {ms, lat:ap.lat, lon:ap.lon, symT:ap.symT, symC:ap.symC, comment:ap.comment || '', kill:!!ap.kill, by:ap.src, speed:ap.speed, course:ap.course};
    }
    if (d.startsWith('j ')) { let j; try { j = JSON.parse(d.slice(2)); } catch(e){ return null; } if (j.lat == null) return null;
      return {ms, lat:j.lat, lon:j.lon, course:j.trk != null ? j.trk : j.cog != null ? j.cog : j.hdg, speed:j.spd != null ? j.spd : j.sog, alt:j.alt, comment:k.startsWith('ac:') ? [j.n || j.call, j.alt != null ? Number(j.alt).toLocaleString() + ' ft' : '', j.spd != null ? Math.round(j.spd) + ' kn' : ''].filter(Boolean).join(' · ') : [j.name, j.sog != null ? (Math.round(j.sog*10)/10) + ' kn' : ''].filter(Boolean).join(' · ') }; }
    return null;
  },
  bounds(){
    const all = Object.values(this.data).flat();
    this.t1 = Date.now(); this.t0 = all.length ? Math.min(...all.map(p => p.ms)) : this.t1 - this.range * 3600000;
    if (this.t < this.t0 || this.t > this.t1) this.t = this.t1;
    const sl = this.el && this.el.querySelector('.ps'); if (sl) { sl.min = this.t0; sl.max = this.t1; sl.value = this.t; }
    const none = !all.length; const em = this.el && this.el.querySelector('.pe'); if (em) em.textContent = none ? 'No history stored for ' + (this.keys.size === 1 ? 'this' : 'these') + ' in the last ' + (this.range >= 24 ? this.range / 24 + ' day' + (this.range > 24 ? 's' : '') : this.range + ' hours') + '.' : '';
  },
  ui(){
    if (this.el) { this.el.hidden = false; this.el.style.display = ''; return; }
    const el = this.el = document.createElement('div'); el.className = 'playbar'; el.setAttribute('role', 'region'); el.setAttribute('aria-label', 'History playback');
    el.innerHTML = `<button class="btn sm primary pp" type="button">Play</button>
      <select class="psp sm" aria-label="Playback speed" title="Playback speed"><option value="1">1×</option><option value="5">5×</option><option value="10" selected>10×</option><option value="30">30×</option><option value="60">60×</option><option value="300">300×</option></select>
      <input class="ps" type="range" step="1000" aria-label="Time">
      <span class="pt" aria-live="off"></span>
      <select class="prg sm" aria-label="How far back" title="How far back"><option value="1">Last hour</option><option value="6">6 hours</option><option value="24" selected>24 hours</option><option value="72">3 days</option><option value="168">7 days</option></select>
      <button class="btn sm ghost pxg" type="button" title="Save this stretch as GPX">GPX</button><button class="btn sm ghost pxc" type="button" title="Save this stretch as CSV">CSV</button>
      <button class="btn sm ghost px" type="button" aria-label="Close playback" title="Close playback">Close</button>
      <div class="pk"></div><div class="pe small muted" style="width:100%"></div>`;
    $('#mapBox').appendChild(el); L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el);
    if (!this.layer) this.layer = L.layerGroup().addTo(MAP.map);
    el.querySelector('.pp').onclick = () => this.playing ? this.pause() : this.play();
    el.querySelector('.psp').onchange = e => { this.speed = +e.target.value; };
    el.querySelector('.ps').oninput = e => { this.seek(+e.target.value); };
    el.querySelector('.prg').onchange = async e => { this.range = +e.target.value; await this.load(); this.seek(this.t0); };
    el.querySelector('.px').onclick = () => this.close();
    el.querySelector('.pxg').onclick = () => this.export('gpx'); el.querySelector('.pxc').onclick = () => this.export('csv');
    el.querySelector('.pk').addEventListener('click', e => { const b = e.target.closest('[data-prm]'); if (b) this.remove(b.dataset.prm); });
  },
  chips(){ if (!this.el) return; this.el.querySelector('.pk').innerHTML = [...this.keys].map(k => `<span>${esc(this.name(k))} <small class="muted">${(this.data[k] || []).length} reports</small><button type="button" data-prm="${esc(k)}" aria-label="Remove ${esc(this.name(k))} from playback" title="Remove from playback">×</button></span>`).join('') + '<span class="muted" style="border:0">Add more with History in any station, object, aircraft or ship.</span>'; },
  play(){ if (this.t >= this.t1) this.t = this.t0; this.playing = true; this.el.querySelector('.pp').textContent = 'Pause'; let last = performance.now();
    clearInterval(this.timer); this.timer = setInterval(() => { const now = performance.now(); this.seek(this.t + (now - last) * this.speed); last = now; if (this.t >= this.t1) this.pause(); }, 100); },
  pause(){ this.playing = false; clearInterval(this.timer); this.timer = null; if (this.el) this.el.querySelector('.pp').textContent = 'Play'; },
  seek(t){ this.t = Math.max(this.t0, Math.min(this.t1, t)); const sl = this.el.querySelector('.ps'); if (document.activeElement !== sl) sl.value = this.t;
    const d = new Date(this.t); this.el.querySelector('.pt').textContent = d.toLocaleDateString(undefined, {month:'short', day:'numeric'}) + ' ' + d.toLocaleTimeString(); this.render(); },
  render(){
    if (!this.layer) return; const z = MAP.sz();
    for (const k of this.keys) {
      const l = this.data[k] || [], upto = l.filter(p => p.ms <= this.t), p = upto[upto.length - 1];
      const pts = upto.filter(x => x.lat != null).map(x => [x.lat, x.lon]);
      if (pts.length > 1) { if (!this.lines[k]) this.lines[k] = L.polyline(pts, {color:'#F0B03C', weight:3, opacity:.85, dashArray:'6 4', interactive:false}).addTo(this.layer); else this.lines[k].setLatLngs(pts); }
      else if (this.lines[k]) { this.lines[k].remove(); delete this.lines[k]; }
      if (!p || p.lat == null) { if (this.marks[k]) { this.marks[k].remove(); delete this.marks[k]; } continue; }
      const ent = Object.assign({}, MAP.ents[k] || {}, {key:'play:' + k, label:this.name(k), lat:p.lat, lon:p.lon, course:p.course, speed:p.speed}, p.symT ? {symT:p.symT, symC:p.symC} : {});
      let pic;
      try { pic = k.startsWith('ac:') ? `<svg viewBox="0 0 24 24" width="${z}" height="${z}" style="transform:rotate(${p.course || 0}deg)"><path d="M12 2l2 8 7 4v2l-7-2-1 5 3 2v1l-4-1-4 1v-1l3-2-1-5-7 2v-2l7-4z" fill="#fff" stroke="#000" stroke-width=".8"/></svg>`
        : k.startsWith('sh:') ? `<svg viewBox="0 0 24 24" width="${z}" height="${z}" style="transform:rotate(${p.course || 0}deg)"><path d="M12 2l5 10-1 10H8L7 12z" fill="#7cc4ff" stroke="#000" stroke-width=".8"/></svg>`
        : k.startsWith('dr:') ? droneSvg(z, {})
        : MAP.symPic(ent, z); } catch(e){ pic = '<span>●</span>'; }
      const ago = Math.round((this.t - p.ms) / 60000);
      const html = `<div class="playmk${p.kill ? ' dead' : ''}">${pic}<span class="pl">${esc(this.name(k))}${p.kill ? ' (removed)' : ''}<i>${esc(p.comment || '')}</i><i>${ago <= 0 ? 'reported now' : ago + ' min since its last report'}${p.by && !/^(ac|sh|dr):/.test(k) ? ' · from ' + esc(p.by) : ''}</i></span></div>`;
      const icon = L.divIcon({className:'aprs play', html, iconSize:[z, z], iconAnchor:[z/2, z/2]});
      if (!this.marks[k]) this.marks[k] = L.marker([p.lat, p.lon], {icon, interactive:false, zIndexOffset:900}).addTo(this.layer);
      else { this.marks[k].setLatLng([p.lat, p.lon]); if (this.marks[k]._h !== html) this.marks[k].setIcon(icon); }
      this.marks[k]._h = html;
    }
  },
  export(kind){
    const rows = []; for (const k of this.keys) (this.data[k] || []).forEach(p => rows.push(Object.assign({k}, p))); rows.sort((a, b) => a.ms - b.ms);
    if (!rows.length) { toast('Nothing to save in this time range.', true); return; }
    let text, name;
    if (kind === 'csv') { const q = v => '"' + String(v == null ? '' : v).replace(/"/g, '""') + '"';
      text = 'Time (UTC),Name,Latitude,Longitude,Symbol,Comment,Removed\n' + rows.map(r => [new Date(r.ms).toISOString(), this.name(r.k), r.lat, r.lon, (r.symT || '') + (r.symC || ''), r.comment, r.kill ? 'yes' : ''].map(q).join(',')).join('\n'); name = 'history.csv'; }
    else { text = '<?xml version="1.0" encoding="UTF-8"?>\n<gpx version="1.1" creator="CommsUnit" xmlns="http://www.topografix.com/GPX/1/1">\n' + [...this.keys].map(k => '<trk><name>' + esc(this.name(k)) + '</name><trkseg>\n' + (this.data[k] || []).filter(p => p.lat != null).map(p => `<trkpt lat="${p.lat}" lon="${p.lon}"><time>${new Date(p.ms).toISOString()}</time>${p.comment ? '<desc>' + esc(p.comment) + '</desc>' : ''}</trkpt>`).join('\n') + '\n</trkseg></trk>').join('\n') + '\n</gpx>\n'; name = 'history.gpx'; }
    const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([text], {type:'text/plain'})); a.download = name; document.body.appendChild(a); a.click(); a.remove(); toast('Saved ' + name + ' to your Downloads folder.');
  }
};
document.addEventListener('click', e => { const b = e.target.closest('[data-hist]'); if (!b) return; e.preventDefault(); PLAY.add(b.dataset.hist); });
// The Draw tool: pick a shape and color, click on the map, then name it in the object window, which sends it.
var DRAWTOOL = {
  active:false, el:null, pts:[], prev:null,
  KINDS:[['box','Box (two corners)',4],['fbox','Filled box',9],['circle','Circle (center, then edge)',0],['fcircle','Filled circle',5],['ellipse','Ellipse (center, then corner)',2],['fellipse','Filled ellipse',7],['tri','Triangle (top, then a bottom corner)',3],['ftri','Filled triangle',8],['line','Line (two ends)',1],['corr','Corridor: a line with a width',1],['poly','Area with up to 23 corners',-1],['path','Route with up to 23 points',-2]],
  toggle(){ this.active ? this.cancel() : this.open(); },
  open(){
    if (!this.el) {
      const el = this.el = document.createElement('div'); el.className = 'drawpanel';
      el.innerHTML = `<b>Draw on the map</b>
        <label class="small">Shape <select class="dk">${this.KINDS.map(([k, n]) => `<option value="${k}">${n}</option>`).join('')}</select></label>
        <label class="small dcol">Color <select class="dc">${DRAW.COLOR_NAMES.map((n, i) => `<option value="${i}"${i === 4 ? ' selected' : ''}>${n}</option>`).join('')}</select></label>
        <label class="small dmlc" hidden>Line <select class="dml"><option value="a">Red, solid</option><option value="b">Red, dashed</option><option value="d">Yellow, solid</option><option value="e">Yellow, dashed</option><option value="g">Blue, solid</option><option value="h">Blue, dashed</option><option value="j">Green, solid</option><option value="k">Green, dashed</option></select></label>
        <label class="small dcw" hidden>Width each side, miles <input class="dw" type="number" min="1" max="999" value="1" style="width:6em"></label>
        <span class="small muted dhelp"></span>
        <span class="row" style="gap:6px"><button type="button" class="btn sm primary dfin" hidden>Finish</button><button type="button" class="btn sm ghost dundo" hidden>Undo point</button><button type="button" class="btn sm ghost dx">Cancel</button></span>`;
      $('#mapBox').appendChild(el); L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el);
      el.querySelector('.dk').onchange = () => { this.pts = []; this.preview(); this.help(); };
      el.querySelector('.dx').onclick = () => this.cancel();
      el.querySelector('.dfin').onclick = () => this.finish();
      el.querySelector('.dundo').onclick = () => { this.pts.pop(); this.preview(); this.help(); };
      ['.dc', '.dml', '.dw'].forEach(c => el.querySelector(c).onchange = () => this.preview());
    }
    this.active = true; this.pts = []; this.el.hidden = false; this.el.style.display = '';
    MAP.placing = false; $('#mapBox').classList.add('placing', 'drawing'); MAP.map.doubleClickZoom.disable(); this.help();
  },
  kind(){ const k = this.el.querySelector('.dk').value; return this.KINDS.find(x => x[0] === k); },
  multi(){ return this.kind()[2] < 0; },
  help(){
    const k = this.kind()[0], m = this.multi(), n = this.pts.length;
    this.el.querySelector('.dcol').hidden = m; this.el.querySelector('.dmlc').hidden = !m; this.el.querySelector('.dcw').hidden = k !== 'corr';
    this.el.querySelector('.dfin').hidden = !m; this.el.querySelector('.dundo').hidden = !(m && n);
    this.el.querySelector('.dhelp').textContent = m ? (n ? n + ' point' + (n === 1 ? '' : 's') + '. Keep clicking, then Finish (up to 23).' : 'Click each point on the map.')
      : n ? 'Now click the second point.' : {box:'Click one corner.', fbox:'Click one corner.', circle:'Click the center.', fcircle:'Click the center.', ellipse:'Click the center.', fellipse:'Click the center.', tri:'Click the top point.', ftri:'Click the top point.', line:'Click one end.', corr:'Click one end.'}[k];
  },
  click(ll){
    this.pts.push([ll.lat, ll.lng]);
    if (this.multi()) { if (this.pts.length >= 23) { this.finish(); return; } this.preview(); this.help(); return; }
    if (this.pts.length >= 2) { this.finish(); return; }
    this.preview(); this.help();
  },
  // the area object for the two clicked points: position and code
  area(){
    const [k, , t0] = this.kind(), [a, b] = this.pts, col = +this.el.querySelector('.dc').value;
    let lat, lon, t = t0, yy, xx, corr = null;
    if (/box/.test(k)) { lat = Math.max(a[0], b[0]); lon = Math.min(a[1], b[1]); yy = DRAW.val(a[0] - b[0]); xx = DRAW.val(a[1] - b[1]); }
    else if (/circle/.test(k)) { lat = a[0]; lon = a[1]; const r = distKm(a[0], a[1], b[0], b[1]) / 111.32; yy = xx = DRAW.val(r); }
    else if (/ellipse|tri/.test(k)) { lat = a[0]; lon = a[1]; yy = DRAW.val(a[0] - b[0]); xx = DRAW.val(a[1] - b[1]); }
    else { const [n, s2] = a[0] >= b[0] ? [a, b] : [b, a]; lat = n[0]; lon = n[1]; yy = DRAW.val(n[0] - s2[0]); xx = DRAW.val(n[1] - s2[1]); t = s2[1] >= n[1] ? 1 : 6; if (k === 'corr') corr = Math.max(1, +this.el.querySelector('.dw').value || 1); }
    return {lat, lon, area:{t, yy, xx, color:col, corr}, code:DRAW.areaCode(t, yy, xx, col, corr)};
  },
  preview(){
    if (this.prev) { this.prev.forEach(l => l.remove()); this.prev = null; }
    if (!this.pts.length) return;
    const lay = DRAW.layer || (DRAW.layer = L.layerGroup().addTo(MAP.map));
    let ls = this.pts.map(p => L.circleMarker(p, {radius:4, color:'#fff', weight:2, fillColor:'#F0B03C', fillOpacity:1, interactive:false}));
    if (this.multi() && this.pts.length > 1) { const lt = this.el.querySelector('.dml').value; ls = ls.concat(DRAW.build(this.pts[0][0], this.pts[0][1], null, {lt, shape:this.kind()[0] === 'poly' ? '0' : '1', pts:this.pts.map(([a, b]) => [a - this.pts[0][0], -(b - this.pts[0][1])])})); }
    this.prev = ls; ls.forEach(l => l.addTo(lay));
  },
  finish(){
    let lat, lon, code, what;
    if (this.multi()) {
      if (this.pts.length < 2) { toast('Click at least two points.', true); return; }
      const lt = this.el.querySelector('.dml').value, shape = this.kind()[0] === 'poly' ? '0' : '1';
      [lat, lon] = this.pts[0]; code = DRAW.multiCode(lt, shape, this.pts);
      OBJ.open(null, lat, lon); OBJ.drawCode = {prefix:'', suffix:code, what:DRAW.describe({ml:DRAW.parseMulti(code).ml})};
    } else {
      const a = this.area(); lat = a.lat; lon = a.lon;
      if (!a.area.yy && !a.area.xx) { toast('Those two points are too close together: drag farther apart.', true); this.pts = []; this.preview(); this.help(); return; }
      OBJ.open(null, lat, lon); OBJ.drawCode = {prefix:a.code, suffix:'', what:DRAW.describe({area:a.area})};
    }
    OBJ.setSym(OBJ.drawCode.suffix ? '/.' : '\\l'); $('#oComment').value = '';   // area objects must use \l; a multiline keeps an ordinary symbol $('#oComment').maxLength = Math.max(0, (OBJ.drawCode.suffix ? 200 : 43) - OBJ.drawCode.prefix.length - OBJ.drawCode.suffix.length);
    $('#objTitle').textContent = 'Name your drawing'; $('#objWhere').textContent = 'Drawing: ' + OBJ.drawCode.what + '. It goes out as an APRS object with your callsign, like any other.';
    this.cancel(true);
  },
  cancel(keep){ this.active = false; this.pts = []; this.preview(); if (this.el) { this.el.hidden = true; this.el.style.display = 'none'; } $('#mapBox').classList.remove('placing', 'drawing'); try { MAP.map.doubleClickZoom.enable(); } catch(e){ QUIET(e); } }
};
// The weather station window: every weather station on the map in one table.
const WXLIST = {
  el:null, sig:'', prefs:{show:false, sort:'dist', dir:1, units:null},
  COLS:[['st','Station'],['dist','Distance'],['tf','Temp'],['wind','Wind'],['gust','Gust'],['hum','Humidity'],['p','Pressure'],['r1','Rain 1 h'],['r24','Rain 24 h'],['rMid','Since midnight'],['last','Heard']],
  load(){ try { Object.assign(this.prefs, JSON.parse(localStorage.getItem('dws.wxList') || '{}')); } catch(e){ QUIET(e); } },
  save(){ try { const el = this.el; if (el) Object.assign(this.prefs, {x:el.offsetLeft, y:el.offsetTop, w:el.offsetWidth, h:el.offsetHeight}); localStorage.setItem('dws.wxList', JSON.stringify(this.prefs)); } catch(e){ QUIET(e); } },
  metric(){ return (this.prefs.units || (UNITS === 'km' ? 'm' : 'i')) === 'm'; },
  init(){
    if (this.el || !MAP.map) return; this.load();
    const el = this.el = document.createElement('div'); el.className = 'wxlist'; el.hidden = true; el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Weather stations');
    el.innerHTML = `<div class="wxh" title="Drag to move"><h2>Weather stations</h2><span class="cnt"></span><span style="flex:1"></span>
      <label class="small" style="display:flex;align-items:center;gap:8px;color:var(--muted)">Units <span class="wxu"><button type="button" data-u="i">°F, mph, in</button><button type="button" data-u="m">°C, km/h, mm</button></span></label>
      <input class="wxq" type="search" placeholder="Find a station or place" aria-label="Find a weather station">
      <button type="button" class="wxx" aria-label="Close" title="Close">×</button></div>
      <div class="wxb"></div>
      <div class="wxf"><span>Click a station to show it on the map. Click a column to sort.</span>
        <span>Temperature <span class="lo"></span><span class="grad" aria-hidden="true"></span><span class="hi"></span> same colors as the map's weather station icons</span>
        <span style="flex:1"></span><span>Dimmed: no report in 2 hours</span><button type="button" class="wxcsv">Download CSV</button></div>`;
    $('#mapBox').appendChild(el); L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el);
    const stops = [10, 32, 50, 65, 78, 90, 105]; el.querySelector('.grad').style.background = 'linear-gradient(90deg,' + stops.map(f => wxTempColor(f) + ' ' + Math.round((f - 10) / 95 * 100) + '%').join(',') + ')';
    const p = this.prefs; if (p.w) { el.style.width = p.w + 'px'; el.style.height = p.h + 'px'; }
    if (p.x != null) { el.style.left = p.x + 'px'; el.style.top = p.y + 'px'; }
    const hd = el.querySelector('.wxh');
    hd.addEventListener('pointerdown', ev => {
      if (ev.target.closest('button,input,label')) return;
      const sx = ev.clientX, sy = ev.clientY, ox = el.offsetLeft, oy = el.offsetTop; hd.setPointerCapture(ev.pointerId);
      const mv = e2 => this.place(ox + e2.clientX - sx, oy + e2.clientY - sy);
      const up = () => { hd.removeEventListener('pointermove', mv); hd.removeEventListener('pointerup', up); this.save(); };
      hd.addEventListener('pointermove', mv); hd.addEventListener('pointerup', up); ev.preventDefault();
    });
    el.querySelector('.wxx').onclick = () => this.show(false);
    el.querySelector('.wxq').addEventListener('input', () => { this.sig = ''; this.render(); });
    el.querySelectorAll('.wxu button').forEach(b => b.onclick = () => { this.prefs.units = b.dataset.u; this.save(); this.sig = ''; this.render(); });
    el.querySelector('.wxcsv').onclick = () => this.csv();
    const body = el.querySelector('.wxb');
    body.addEventListener('click', ev => {
      const h = ev.target.closest('thead th[data-s]'); if (h) { const k = h.dataset.s; if (this.prefs.sort === k) this.prefs.dir = -this.prefs.dir; else { this.prefs.sort = k; this.prefs.dir = ['st', 'dist'].includes(k) ? 1 : -1; } this.save(); this.sig = ''; this.render(); return; }
      const r = ev.target.closest('tbody tr[data-k]'); if (r) MLIST.go(r.dataset.k);
    });
    body.addEventListener('keydown', ev => { const r = ev.target.closest('tbody tr[data-k]'); if (r && (ev.key === 'Enter' || ev.key === ' ')) { ev.preventDefault(); MLIST.go(r.dataset.k); } });
    new ResizeObserver(() => { clearTimeout(this.rt); this.rt = setTimeout(() => this.save(), 300); }).observe(el);
    const ctl = L.control({position:'topleft'});
    ctl.onAdd = () => { const d = L.DomUtil.create('div', 'leaflet-bar'); d.innerHTML = '<a href="#" role="button" id="mapWxCtl" title="Show or hide the weather stations" aria-label="Show or hide the weather stations" style="width:auto;padding:0 8px;font:600 12px/30px var(--body)">Weather</a>'; L.DomEvent.disableClickPropagation(d); d.firstChild.onclick = ev => { ev.preventDefault(); this.show(el.hidden); }; return d; };
    ctl.addTo(MAP.map);
    setInterval(() => { if (!el.hidden) this.render(); }, 3000);
    this.show(!!p.show, true);
  },
  place(x, y){ const el = this.el, box = $('#mapBox'); x = Math.max(0, Math.min(x, box.clientWidth - 80)); y = Math.max(0, Math.min(y, box.clientHeight - 40)); el.style.left = x + 'px'; el.style.top = y + 'px'; },
  show(on, quiet){
    if (!this.el) return; this.el.hidden = !on; this.prefs.show = !!on; const b = $('#mapWxBtn'); if (b) b.setAttribute('aria-pressed', on ? 'true' : 'false');
    if (on) { this.sig = ''; this.render(); if (!quiet) this.el.querySelector('.wxq').focus(); }
    if (!quiet) this.save();
  },
  // The place: the station's own text once the weather codes are taken off.
  placeOf(e){ return String(e.comment || '').replace(/^(?:[\d.\s]{3}\/[\d.\s]{3}|c[\d.\s]{3}s[\d.\s]{3})?(?:[gtrpPhbLlsE#]-?[\d.]{2,5})*/, '').replace(/^(?:[a-zA-Z]{1,5}\s)?/, x => /^(Dvs|wDvs|eMB|xDvs|DvsVP)\s$/.test(x) ? '' : x).trim().slice(0, 40); },
  rows(){
    const out = [], now = Date.now();
    Object.values(MAP.ents).forEach(e => {
      if (!e.wx || e.lat == null || e.dead || e.ac || e.ship) return;
      const w = e.wx, d = MY.lat != null ? distKm(MY.lat, MY.lon, e.lat, e.lon) : null;
      out.push({k:e.key, e, w, call:e.label || e.key, place:this.placeOf(e), dist:d, brg:d != null ? bearing(MY.lat, MY.lon, e.lat, e.lon) : null, old:now - (e.last || 0) > 2 * 3600e3, src:e.mineWx ? 'Your station' : e.lastSrc || (e.rf ? 'Radio' : 'APRS-IS')});
    });
    return out;
  },
  val(r, k){ const w = r.w; return {st:r.call, dist:r.dist, tf:w.tf, wind:w.spd, gust:w.gust, hum:w.hum, p:w.mb, r1:w.r1, r24:w.r24, rMid:w.rMid, last:r.e.last}[k]; },
  fmt(r){
    const m = this.metric(), w = r.w, dash = '—';
    const sp = v => v == null ? dash : String(m ? Math.round(v * 1.609) : Math.round(v));
    const rain = v => v == null ? dash : m ? (v * 25.4).toFixed(1) : v.toFixed(2);
    const dist = r.dist == null ? dash : (() => { const v = m ? r.dist : r.dist * 0.621371; return (v < 10 ? v.toFixed(1) : Math.round(v)) + (m ? ' km ' : ' mi ') + compass(r.brg); })();
    const t = w.tf == null ? dash : (m ? Math.round((w.tf - 32) * 5 / 9) : Math.round(w.tf)) + '°';
    const wind = w.spd == null ? dash : Math.round(w.spd) < 1 ? 'Calm' : (w.dir != null ? compass(w.dir) + ' ' : '') + sp(w.spd);
    return {dist, t, wind, gust:w.gust != null && w.gust > 0 ? sp(w.gust) : dash, hum:w.hum != null ? w.hum + '%' : dash, p:w.mb == null ? dash : m ? String(Math.round(w.mb)) : (w.mb * 0.02953).toFixed(2), r1:rain(w.r1), r24:rain(w.r24), rMid:rain(w.rMid), ago:MLIST.ago(r.e.last || 0)};
  },
  sorted(){
    const q = this.el.querySelector('.wxq').value.trim().toUpperCase(), k = this.prefs.sort, d = this.prefs.dir;
    return this.rows().filter(r => !q || (r.call + ' ' + r.place).toUpperCase().includes(q)).sort((a, b) => {
      const x = this.val(a, k), y = this.val(b, k);
      if (x == null && y == null) return 0; if (x == null) return 1; if (y == null) return -1;   // blanks always last
      return (typeof x === 'string' ? x.localeCompare(y, undefined, {numeric:true}) : x - y) * d;
    });
  },
  render(){
    if (!this.el || this.el.hidden) return;
    const m = this.metric(), all = this.rows(), list = this.sorted(), old = all.filter(r => r.old).length;
    this.el.querySelectorAll('.wxu button').forEach(b => b.setAttribute('aria-pressed', (b.dataset.u === 'm') === m ? 'true' : 'false'));
    this.el.querySelector('.lo').textContent = m ? '-12°' : '10°'; this.el.querySelector('.hi').textContent = m ? '41°' : '105°';
    const unit = {wind:m ? 'Wind km/h' : 'Wind mph', p:m ? 'Pressure hPa' : 'Pressure inHg', r1:m ? 'Rain 1 h mm' : 'Rain 1 h', tf:m ? 'Temp °C' : 'Temp °F'};
    const head = '<thead><tr>' + this.COLS.map(([k, t]) => { const on = this.prefs.sort === k; return `<th scope="col" data-s="${k}"${on ? ` aria-sort="${this.prefs.dir > 0 ? 'ascending' : 'descending'}"` : ''}>${esc(unit[k] || t)}${on ? (this.prefs.dir > 0 ? ' ▲' : ' ▼') : ''}</th>`; }).join('') + '</tr></thead>';
    const body = list.length ? list.map(r => { const f = this.fmt(r), w = r.w;
      const arrow = w.dir != null && Math.round(w.spd || 0) >= 1 ? `<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true" style="transform:rotate(${(w.dir + 180) % 360}deg)"><path d="M12 2 L18 12 H14 V22 H10 V12 H6 Z" fill="currentColor"/></svg>` : '';
      return `<tr data-k="${esc(r.k)}" tabindex="0" class="${r.old ? 'old' : ''}" title="Show ${esc(r.call)} on the map"><th scope="row"><div class="st"><span class="c">${esc(r.call)}</span>${r.place ? `<span class="p">${esc(r.place)}</span>` : ''}</div></th>`
        + `<td>${esc(f.dist)}</td><td>${w.tf != null ? `<span class="dot" style="background:${wxTempColor(w.tf)}" aria-hidden="true"></span>` : ''}<b>${esc(f.t)}</b></td><td><span class="wnd">${arrow}${esc(f.wind)}</span></td><td>${esc(f.gust)}</td><td>${esc(f.hum)}</td><td>${esc(f.p)}</td><td>${esc(f.r1)}</td><td>${esc(f.r24)}</td><td>${esc(f.rMid)}</td><td>${esc(f.ago)}<div class="src">${esc(r.src)}</div></td></tr>`; }).join('')
      : `<tr><td colspan="11" style="text-align:left;color:var(--muted);padding:16px">${all.length ? 'No weather station matches.' : 'No weather stations on the map yet. They show here as soon as one is heard, by radio, APRS-IS or a linked CommsUnit.'}</td></tr>`;
    const html = '<table>' + head + '<tbody>' + body + '</tbody></table>';
    this.el.querySelector('.cnt').textContent = all.length + ' on the map' + (old ? ' · ' + old + ' not heard for 2 hours' : '');
    if (html === this.sig) return;
    const b = this.el.querySelector('.wxb'), top = b.scrollTop; this.sig = html; b.innerHTML = html; b.scrollTop = top;
  },
  csv(){
    const m = this.metric(), q = v => '"' + String(v ?? '').replace(/"/g, '""') + '"', n = (v, f) => v == null ? '' : f(v);
    const r2 = v => m ? (v * 25.4).toFixed(1) : v.toFixed(2), s2 = v => Math.round(m ? v * 1.609 : v);
    const hd = ['Station', 'Place', 'Distance ' + (m ? 'km' : 'mi'), 'Bearing', 'Temp ' + (m ? 'C' : 'F'), 'Wind from', 'Wind ' + (m ? 'km/h' : 'mph'), 'Gust', 'Humidity %', 'Pressure ' + (m ? 'hPa' : 'inHg'), 'Rain 1 h ' + (m ? 'mm' : 'in'), 'Rain 24 h', 'Rain since midnight', 'Heard', 'Heard by'];
    const rows = this.sorted().map(r => { const w = r.w; return [r.call, r.place, n(r.dist, d => (m ? d : d * 0.621371).toFixed(1)), r.brg != null ? compass(r.brg) : '', n(w.tf, t => m ? Math.round((t - 32) * 5 / 9) : Math.round(t)), w.dir != null ? compass(w.dir) : '', n(w.spd, s2), n(w.gust, s2), n(w.hum, v => v), n(w.mb, v => m ? Math.round(v) : (v * 0.02953).toFixed(2)), n(w.r1, r2), n(w.r24, r2), n(w.rMid, r2), new Date(r.e.last || 0).toISOString(), r.src].map(q).join(','); });
    const blob = new Blob([[hd.map(q).join(',')].concat(rows).join('\r\n')], {type:'text/csv'}), a = document.createElement('a');
    a.href = URL.createObjectURL(blob); a.download = 'weather-stations-' + new Date().toISOString().slice(0, 16).replace(/[:T-]/g, '') + '.csv'; document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 4000);
  }
};
