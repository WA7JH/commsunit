// Reference documents saved on this computer.
const REF = {
  docs:[], pick:null,
  async load(){ try { const r = await api('/api/ref'); this.docs = r.docs || []; this.render(); } catch(e){ QUIET(e); } },
  onEvent(ev){ if (ev.error) toast(ev.error, true); this.load(); },
  size(n){ return !n ? '' : n < 100000 ? Math.max(1, Math.round(n / 1024)) + ' KB' : (n / 1048576).toFixed(1) + ' MB'; },
  render(){
    $('#refList').innerHTML = this.docs.map(d => `<div class="refdoc${d.saved ? ' saved' : ''}"><div class="ri" aria-hidden="true">PDF</div>
      <div class="rt"><b>${esc(d.title)}</b><span>${esc(d.desc || '')}</span><span style="display:block">${d.busy ? esc(d.busy) + '…' : d.saved ? 'Saved on this computer' + (d.version ? ' · version ' + esc(d.version) : '') + ' · ' + this.size(d.size) + ' · ' + new Date(d.added).toLocaleDateString() : 'Not saved yet' + (d.preset ? ' · version ' + esc(d.version) + ' from ' + esc(d.from || 'CISA') : '')}</span></div>
      <div class="rb">${d.saved ? `<a class="btn primary sm" href="/ref/${esc(d.id)}.pdf?t=${encodeURIComponent(TOKEN)}" target="_blank" rel="noopener">Open</a>` : ''}
        ${d.preset ? `<button class="btn sm${d.saved ? ' ghost' : ' primary'}" type="button" data-refdl="${esc(d.id)}"${d.busy ? ' disabled' : ''}>${d.saved ? 'Download again' : 'Download'}</button><button class="btn sm ghost" type="button" data-refmine="${esc(d.id)}" title="Use a PDF you already have, such as a newer version">Use my copy</button>` : ''}
        ${d.saved ? `<button class="btn sm ghost" type="button" data-refdel="${esc(d.id)}">Remove</button>` : ''}</div></div>`).join('');
  },
  async act(body){ try { const r = await api('/api/ref', body); this.docs = r.docs || []; this.render(); return true; } catch(e){ toast(e.message, true); return false; } },
  file(f, id){
    if (!f) return; if (f.size > 60 * 1048576) { toast('That file is over 60 MB.', true); return; }
    const rd = new FileReader();
    rd.onload = async () => {
      const b64 = String(rd.result).split(',')[1] || '';
      let title = '', version = '';
      if (!id) { title = await ASK.text('Name for this document:', f.name.replace(/\.pdf$/i, '')); if (title === null) return; }
      else { version = await ASK.text('Version of this copy (optional, for example 2.02):', '') || ''; }
      if (await this.act({action:'import', id:id || '', title, version, name:f.name, data:b64})) toast('Saved ' + (title || 'your copy') + ' on this computer.');
    };
    rd.readAsDataURL(f);
  }
};
$('#refList').addEventListener('click', async e => {
  const t = e.target.closest('button'); if (!t) return;
  if (t.dataset.refdl) { REF.act({action:'download', id:t.dataset.refdl}); }
  else if (t.dataset.refmine) { REF.pick = t.dataset.refmine; $('#refFile').click(); }
  else if (t.dataset.refdel) { if (await ASK.yes('Remove this document from this computer?')) REF.act({action:'delete', id:t.dataset.refdel}); }
});
$('#refAdd').onclick = () => { REF.pick = null; $('#refFile').click(); };
$('#refFile').onchange = () => { const f = $('#refFile').files[0]; REF.file(f, REF.pick); $('#refFile').value = ''; };
// Shared tags (3.9): aircraft and ship tags and tactical names from linked CommsUnits. Your own lists stay "My tags".
// 3.59.0: objects sent by linked CommsUnits can be dragged on the map. It asks first; the station that sends it makes the move.
const LNKOBJ = {
  calls:new Map(), bases:new Map(),
  async load(){
    let r; try { r = await api('/api/objects?linked=1'); } catch(e){ return; }
    const was = [...this.calls.keys()].join(); this.calls = new Map((r.linked || []).map(x => [x.call, x.name])); this.bases = new Map((r.linked || []).map(x => [x.call.split('-')[0], x.name]));
    if (was !== [...this.calls.keys()].join()) Object.values(MAP.ents).forEach(e => { if (e.obj && MAP.marks[e.key]) MAP.draw(e); });
  },
  who(e){ const by = String(e.by || '').toUpperCase(); return by ? this.calls.get(by) || this.bases.get(by.split('-')[0]) || null : null; },
  can(e){ return !!(e.obj && !e.dead && !(e.layer && !ARAD.conn(e.layer)) && this.who(e) && !OBJ.byName(e.label) && !(typeof PLAY !== 'undefined' && PLAY.keys.has(e.key))); },
  ask(e, m){
    const back = () => { m._held = false; const x = e && MAP.ents[e.key]; if (x) m.setLatLng([x.lat, x.lon]); };
    if (!e || !this.can(e)) { back(); return; }
    const p = m.getLatLng().wrap(), who = this.who(e), km = distKm(e.lat, e.lon, p.lat, p.lng), f = {via:e.layer ? 'c:' + ARAD.conn(e.layer) : undefined, key:e.key, name:e.label, owner:e.by, lat:e.lat, lon:e.lon, sym:(e.symT || '/') + (e.symC || 'r'), comment:e.comment || ''};
    const d = document.createElement('div'); d.className = 'pp'; let done = false;
    d.innerHTML = `<div class="pp-h"><div class="pp-hd"><div class="pp-t">Move ${esc(e.label)} for ${esc(who)}?</div><div class="pp-s">${fmtDist(km)} ${compass(bearing(e.lat, e.lon, p.lat, p.lng))}. ${esc(who)} sends it from the new place, under its own call.</div></div></div><div class="pp-a"><a href="#" class="pp-b" role="button" data-y>Move it</a><a href="#" class="pp-b" role="button" data-n>Put it back</a></div>`;
    const pop = L.popup({closeButton:false, offset:[0, -12], maxWidth:300}).setLatLng(p).setContent(d);
    pop.on('remove', () => { if (!done) back(); });
    d.querySelector('[data-n]').onclick = ev => { ev.preventDefault(); MAP.map.closePopup(pop); };
    d.querySelector('[data-y]').onclick = async ev => { ev.preventDefault(); done = true; MAP.map.closePopup(pop); await OBJ.foreignChange('edit', f, {lat:p.lat, lon:p.lng, linkedOnly:true}); back(); };
    setTimeout(() => { pop.openOn(MAP.map); d.querySelector('[data-y]').focus(); }, 0);   // after the drag's own click
  }
};
const TAGS = {
  list:[], me:'', on:false,
  async load(){ try { const r = await api('/api/tags'); this.list = r.shared || []; this.me = r.me; this.on = r.on; } catch(e){ return; } this.apply(); this.render(); try { const c = await api('/api/ais'); if (SHIPS.cfg) Object.assign(SHIPS.cfg, {info:c.info, known:c.known, names:c.names}); SHTAG.list(); } catch(e){ QUIET(e); } },
  others(kind){ return this.list.filter(x => x.kind === kind && x.owner !== this.me); },
  get(kind, key){ const e = this.list.find(x => x.kind === kind && x.key === String(key || '').toUpperCase()); return e ? e.value : null; },
  apply(){
    TACT.shared = {}; this.list.filter(x => x.kind === 'tac').forEach(x => { const [n, sy] = String(x.value || '').split(','); if (n) TACT.shared[x.key] = {name:n, sym:(sy || '').length === 2 ? sy : '', by:x.byName}; });
    SHTAGS.shared = new Map(); this.list.filter(x => x.kind === 'sh').forEach(x => SHTAGS.shared.set(x.key, x.value)); try { SHNAME.list(); } catch(e){ QUIET(e); }
    try { MAP.redrawAll && MAP.redrawAll(); } catch(e){ QUIET(e); }
  },
  when(t){ const d = new Date(t), today = d.toDateString() === new Date().toDateString(); return (today ? '' : d.toLocaleDateString([], {month:'short', day:'numeric'}) + ' ') + d.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}); },
  // 3.82.0: what a tag says, whichever word was used for it; and who set a shared one
  norm(v){ v = String(v || '').toLowerCase(); return ({highlight:'hl', hi:'hl', ferry:'wsf', medical:'med', military:'mil', police:'law', coastguard:'cg', uscg:'cg', coast:'cg', cutter:'cg', icebreaker:'cg', tender:'cg', buoytender:'cg', rescue:'sar', fireboat:'fire'})[v] || v; },
  from(kind, ...keys){ for (const k of keys) { const e = k && this.others(kind).find(x => x.key === String(k).toUpperCase().trim()); if (e) return e; } return null; },
  by(x){ return '<b>' + esc(x.ownerName || x.byName || 'a linked station') + '</b>' + (x.byName && x.byName !== x.ownerName ? ', changed by <b>' + esc(x.byName) + '</b>' : ''); },
  copyLink(x){ return ` <a href="#" data-tagcopy="${x.kind}|${esc(x.key)}">Copy to mine</a>`; },
  has(x){ const m = this.mine(x.kind)[x.key]; return m == null ? '' : (x.kind === 'tac' ? m === String(x.value).split(',')[0].trim() : x.kind === 'shi' ? m === x.value : this.norm(m) === this.norm(x.value)) ? 'same' : 'differs'; },
  copyBtn(x){ return this.has(x) === 'same' ? '<span class="muted">In yours</span>' : `<button class="btn sm ghost" type="button" data-tagcopy="${x.kind}|${esc(x.key)}">Copy to mine</button>`; },
  copyAll(kind){ const n = kind.split(' ').flatMap(k => this.others(k)).filter(x => this.has(x) !== 'same').length; return n ? `<div class="row" style="margin-top:6px"><button class="btn sm" type="button" data-tagcopyall="${kind}">Copy all to mine (${n})</button></div>` : ''; },
  async copy(items, replace){
    const box = items.some(x => x.kind === 'tac') ? '#tactList' : '#tagPanel', p = $(box) && $(box).closest('.panel');
    if (CFM.dirty.has('tagPanel') && box === '#tagPanel' || p && p.querySelector('.btn.save.dirty')) { toast('You have unsaved changes in your own list. Save them first, then copy.', true); return; }
    let r; try { r = await api('/api/tags', {action:'copy', items, replace:!!replace}); } catch(e){ toast(e.message, true); return; }
    ACTAG.set(r.acRoles); if (SHIPS.cfg) { SHIPS.cfg.info = r.shInfo; SHIPS.cfg.roles = r.shRoles; } SHTAG.set(r.shRoles);
    TACT.parse(r.tactical); if ($('#tactList')) $('#tactList').value = TACT.text; this.list = r.shared || this.list; this.apply(); this.render(); CFM.status(); MAP.map && MAP.map.closePopup();
    const c = r.conflicts || [];
    if (c.length && !replace) {
      const y = await ASK.yes((r.copied ? r.copied + ' copied. ' : '') + (c.length === 1 ? 'Yours says something else for ' + c[0].key + '. Replace yours with theirs?' : 'Yours say something else for ' + c.length + ' of them: ' + c.slice(0, 6).map(x => x.key).join(', ') + (c.length > 6 ? ' and more' : '') + '. Replace yours with theirs?'), 'Replace mine');
      if (y) return this.copy(c.map(x => ({kind:x.kind, key:x.key})), true); if (!r.copied) return;
    }
    toast(r.copied ? (r.copied === 1 ? 'Copied to yours.' : r.copied + ' copied to yours.') : 'Already in yours.');
  },
  mine(kind){ if (kind === 'shi') { const m = {}; String((SHIPS.cfg && SHIPS.cfg.info) || '').split('\n').forEach(l => { l = l.trim().replace(/[\s,]+private\s*$/i, ''); if (l[9] === ',') m[l.slice(0, 9)] = l.slice(10); }); return m; }
    const box = {ac:'#acRoles', sh:'#shRoles', tac:'#tactList'}[kind], m = {}; String(($(box) || {}).value || '').split('\n').forEach(l => { l = l.trim().replace(/[\s,]+private\s*$/i, ''); if (!l || l[0] === '#') return; let k, v;
    if (kind === 'tac') { const f = l.split(','); k = (f[0] || '').trim().toUpperCase(); v = (f[1] || '').trim(); } else if (kind === 'ac') { const p = l.split(/[\s,]+/); k = (p[0] || '').toUpperCase(); v = (p[1] || '').toLowerCase(); } else { const i = l.search(/[\s,][^\s,]*$/); if (i < 1) return; k = l.slice(0, i).trim().replace(/,$/, '').toUpperCase(); v = l.slice(i + 1).trim().toLowerCase(); }
    if (k) m[k] = v; }); return m; },
  render(){
    ACTAG.list(); SHTAG.list();   // 3.98.0: aircraft and ships each have one list, theirs and yours together
    [['tac', '#tactList']].forEach(([kind, box]) => {
      const host = $(box); if (!host) return;
      let el = document.getElementById('shared_' + kind);
      if (!el) { el = document.createElement('div'); el.id = 'shared_' + kind; el.className = 'sharedtags'; (host.nextElementSibling || host).after(el); }
      const rows = this.others(kind), mine = this.mine(kind), what = kind === 'tac' ? 'tactical names' : 'tags';
      const val = x => kind === 'tac' ? esc(String(x.value || '').split(',')[0]) + (String(x.value || '').split(',')[1] ? ' <span class="muted mono">' + esc(String(x.value).split(',')[1]) + '</span>' : '') : esc(x.value);
      el.innerHTML = `<div class="sth"><b>Shared ${what}</b> <span class="hint">from linked CommsUnits${this.on ? '' : ' (linking is off: none arrive)'}. Yours above are shared too, unless a line ends with <span class="mono">private</span>.</span></div>`
        + (rows.length ? `<div class="tablewrap"><table class="tbl small"><thead><tr><th>${kind === 'ac' ? 'Aircraft' : kind === 'sh' ? 'Ship' : 'Call or object'}</th><th>${kind === 'tac' ? 'Tactical name' : 'Tag'}</th><th>From</th><th>Changed</th><th></th></tr></thead><tbody>`
          + rows.sort((a, b) => a.key.localeCompare(b.key)).map(x => { const m = mine[x.key], differs = this.has(x) === 'differs';
            return `<tr><td class="mono">${esc(x.key)}</td><td>${val(x)}${differs ? `<div class="hint">Yours says ${esc(m)}: yours shows on this map</div>` : ''}</td><td>${esc(x.ownerName || '')}${x.byName && x.byName !== x.ownerName ? `<div class="hint">changed by ${esc(x.byName)}</div>` : ''}</td><td>${this.when(x.ts)}</td>`
              + `<td style="text-align:right;white-space:nowrap">${this.copyBtn(x)} <button class="btn sm ghost" type="button" data-tagedit="${kind}|${esc(x.key)}">Change</button> <button class="btn sm ghost" type="button" data-tagdel="${kind}|${esc(x.key)}">Remove</button></td></tr>`; }).join('') + '</tbody></table></div>' + this.copyAll(kind)
          : `<p class="hint" style="margin:4px 0 0">No shared ${what} yet.</p>`);
    });
  },
  async edit(kind, key, remove){
    const e = this.list.find(x => x.kind === kind && x.key === key); let value = '';
    if (!remove) {
      const cur = e ? (kind === 'tac' ? String(e.value).split(',')[0] : e.value) : '';
      const v = await ASK.text(kind === 'tac' ? 'Tactical name for ' + key + ' on every linked map:' : 'Tag for ' + key + ' on every linked map (' + (kind === 'ac' ? 'law, fire, med, cg, highlight, mil or none' : 'highlight, cg, law, sar or wsf') + '):', cur);
      if (v === null || !v.trim()) return; value = kind === 'tac' ? v.trim().replace(/,/g, ' ') + ',' + (String(e ? e.value : '').split(',')[1] || '') : v.trim().toLowerCase();
    } else if (!await ASK.yes('Remove ' + key + ' from the shared ' + (kind === 'tac' ? 'tactical names' : 'tags') + ' on every linked CommsUnit?')) return;
    try { const r = await api('/api/tags', {action:remove ? 'remove' : 'set', kind, key, value}); this.list = r.shared || []; this.apply(); this.render(); toast(remove ? 'Removed everywhere.' : 'Changed everywhere.'); } catch(x){ toast(x.message, true); }
  }
};
document.addEventListener('click', e => {
  const c = e.target.closest('[data-tagcopy]'); if (c) { e.preventDefault(); const [kind, key] = c.dataset.tagcopy.split('|'); TAGS.copy([{kind, key}]); return; }
  const a = e.target.closest('[data-tagcopyall]'); if (a) { TAGS.copy(a.dataset.tagcopyall.split(' ').flatMap(k => TAGS.others(k)).map(x => ({kind:x.kind, key:x.key}))); return; }
  if (e.target.closest('[data-totags]')) { e.preventDefault(); CFM.show('tags'); $('#tagPanel').scrollIntoView({block:'start'}); }
});
document.addEventListener('click', e => { const b = e.target.closest('[data-tagedit],[data-tagdel]'); if (!b) return; const [k, key] = (b.dataset.tagedit || b.dataset.tagdel).split('|'); TAGS.edit(k, key, !!b.dataset.tagdel); });
// Find an address: address points saved on this computer, searched as you type; online (Nominatim) only when asked.
const ADDR = {
  el:null, mark:null, st:null, q:'', t:null, seq:0, last:[],
  init(){
    if (this.el || !MAP.map) return;
    const el = this.el = document.createElement('div'); el.className = 'addrbox'; el.hidden = true; el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Find an address');
    el.innerHTML = `<div class="ah"><input type="search" class="aq" placeholder="Find an address: 6962 Treemont Ln" aria-label="Address to find" autocomplete="off"><button class="btn sm ghost ax" type="button" aria-label="Close">×</button></div>
      <div class="an" aria-live="polite"></div><div class="al" role="list"></div>
      <div class="af"><button class="btn sm ao" type="button" title="Asks OpenStreetMap's Nominatim, through the services host when this station has no internet">Search online</button><span class="small muted" style="flex:1"></span><button class="btn sm ghost ac" type="button" hidden>Clear the marker</button></div>`;
    $('#mapBox').appendChild(el); L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el);
    const q = el.querySelector('.aq');
    q.addEventListener('input', () => { clearTimeout(this.t); this.t = setTimeout(() => this.local(), 180); });
    q.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); if (this.last.length) this.go(0); else this.online(); } else if (e.key === 'Escape') this.show(false); else if (e.key === 'ArrowDown') { const b = el.querySelector('.ar'); if (b) { e.preventDefault(); b.focus(); } } });
    el.querySelector('.al').addEventListener('click', e => { const b = e.target.closest('.ar'); if (b) this.go(+b.dataset.i); });
    el.querySelector('.al').addEventListener('keydown', e => { const b = e.target.closest('.ar'); if (!b) return; if (e.key === 'ArrowDown' && b.nextElementSibling) { e.preventDefault(); b.nextElementSibling.focus(); } if (e.key === 'ArrowUp') { e.preventDefault(); (b.previousElementSibling || q).focus(); } });
    el.querySelector('.ax').onclick = () => this.show(false);
    el.querySelector('.ao').onclick = () => this.online();
    el.querySelector('.ac').onclick = () => this.clear();
    MAPTOOLS.add('mapAddrCtl', 'Address', 'Find an address', () => this.show(el.hidden));
    MAPTOOLS.add('mapEmgCtl', 'Emergencies', 'Aircraft emergencies heard in the last 30 days', () => EMGLOG.open()); EVT.init(); QUAKE.init();
  },
  show(on){ if (!this.el) this.init(); if (!this.el) return; this.el.hidden = !on; if (on) { const q = this.el.querySelector('.aq'); q.focus(); q.select(); this.status(); } },
  async status(){ try { this.st = await api('/api/addr'); } catch(e){ return; } if (!this.el.querySelector('.aq').value) this.note(this.st.total > 0 ? this.st.total.toLocaleString() + ' addresses saved on this computer. Type a number and street.' : this.st.total < 0 ? 'Loading the saved addresses…' : 'No addresses saved yet: add some in Configuration, Address search. Until then, Search online works when there\'s internet.'); },
  note(t){ this.el.querySelector('.an').textContent = t; },
  render(list, head){
    this.last = list;
    this.el.querySelector('.al').innerHTML = list.map((r, i) => `<button class="ar" data-i="${i}" role="listitem"><b>${esc(r.a)}</b><span>${esc([r.city, r.zip].filter(Boolean).join(' '))}${r.src === 'online' ? ' · found online' : ''}</span></button>`).join('');
    if (head != null) this.note(head);
  },
  async local(){
    const v = this.el.querySelector('.aq').value.trim(), my = ++this.seq;
    if (!v) { this.render([]); this.status(); return; }
    try { const r = await api('/api/addr?q=' + encodeURIComponent(v)); if (my !== this.seq) return;
      this.render(r.results || [], r.loading ? 'Still loading the saved addresses…' : r.found ? r.found.toLocaleString() + ' found' + (r.found > 30 ? ', best 30 shown' : '') + ' · ' + r.ms + ' ms' : (r.total ? 'Not in the ' + r.total.toLocaleString() + ' saved addresses. Press Enter or Search online.' : 'No addresses saved here. Press Enter or Search online.')); }
    catch(e){ QUIET(e); }
  },
  async online(){
    const v = this.el.querySelector('.aq').value.trim(); if (v.length < 3) { this.note('Type more of the address first.'); return; }
    this.note('Searching online…');
    try { const r = await api('/api/addr', {action:'online', q:v}); this.render(r.results || [], r.found ? r.found + ' found online (OpenStreetMap Nominatim)' : 'Not found online either. Check the spelling, or try just the number and street.'); }
    catch(e){ this.note(e.message); }
  },
  go(i){
    const r = this.last[i]; if (!r) return;
    if (this.mark) this.mark.remove();
    this.mark = L.circleMarker([r.lat, r.lon], {radius:11, color:'#E5484D', weight:4, fillColor:'#F0B03C', fillOpacity:.85}).addTo(MAP.map)
      .bindPopup(`<div class="pp"><div class="pp-t">${esc(r.a)}</div><div class="pp-s">${esc([r.city, r.zip].filter(Boolean).join(' '))}</div><div class="pp-s">${(+r.lat).toFixed(5)}, ${(+r.lon).toFixed(5)}</div><div class="pp-a"><a href="#" class="pp-b" role="button" data-addrobj="1">Place an object here</a><a href="#" class="pp-b" role="button" data-addrclr="1">Clear</a></div></div>`, {maxWidth:320}).openPopup();
    MAP.map.setView([r.lat, r.lon], Math.max(MAP.map.getZoom(), 17));
    this.el.querySelector('.ac').hidden = false; this.cur = r;
  },
  clear(){ if (this.mark) this.mark.remove(); this.mark = null; this.cur = null; this.el.querySelector('.ac').hidden = true; }
};
document.addEventListener('click', e => {
  if (e.target.closest('[data-addrobj],[data-addrclr]')) e.preventDefault();
  if (e.target.closest('[data-addrobj]') && ADDR.cur) { const r = ADDR.cur; MAP.map.closePopup(); OBJ.open(null, +r.lat, +r.lon); $('#oComment').value = (r.a + (r.city ? ' ' + r.city : '')).slice(0, 43); }
  if (e.target.closest('[data-addrclr]')) { MAP.map.closePopup(); ADDR.clear(); }
});

// Configuration, Address search
const ADDRCFG = {
  STATES:[['AL',30.1,35.1,-88.5,-84.9],['AK',51,71.5,-180,-129],['AZ',31.3,37,-114.9,-109],['AR',33,36.5,-94.7,-89.6],['CA',32.5,42,-124.5,-114.1],['CO',37,41,-109.1,-102],['CT',40.9,42.1,-73.8,-71.8],['DE',38.4,39.9,-75.8,-75],['DC',38.8,39,-77.2,-76.9],['FL',24.4,31,-87.7,-80],['GA',30.3,35,-85.7,-80.8],['HI',18.9,22.3,-160.3,-154.8],['ID',42,49,-117.3,-111],['IL',36.9,42.5,-91.6,-87.5],['IN',37.7,41.8,-88.1,-84.8],['IA',40.3,43.6,-96.7,-90.1],['KS',36.9,40,-102.1,-94.6],['KY',36.4,39.2,-89.6,-81.9],['LA',28.9,33.1,-94.1,-88.8],['ME',43,47.5,-71.1,-66.9],['MD',37.9,39.8,-79.5,-75],['MA',41.2,42.9,-73.5,-69.9],['MI',41.7,48.3,-90.5,-82.1],['MN',43.5,49.4,-97.3,-89.5],['MS',30.1,35,-91.7,-88.1],['MO',35.9,40.7,-95.8,-89.1],['MT',44.3,49,-116.1,-104],['NE',40,43,-104.1,-95.3],['NV',35,42,-120,-114],['NH',42.7,45.3,-72.6,-70.6],['NJ',38.9,41.4,-75.6,-73.9],['NM',31.3,37,-109.1,-103],['NY',40.5,45.1,-79.8,-71.8],['NC',33.8,36.6,-84.4,-75.4],['ND',45.9,49,-104.1,-96.5],['OH',38.4,42,-84.9,-80.5],['OK',33.6,37,-103,-94.4],['OR',41.9,46.3,-124.6,-116.4],['PA',39.7,42.3,-80.6,-74.7],['RI',41.1,42.1,-71.9,-71.1],['SC',32,35.3,-83.4,-78.5],['SD',42.5,45.9,-104.1,-96.4],['TN',34.9,36.7,-90.4,-81.6],['TX',25.8,36.5,-106.7,-93.5],['UT',37,42,-114.1,-109],['VT',42.7,45.1,-73.5,-71.4],['VA',36.5,39.5,-83.7,-75.2],['WA',45.5,49,-124.8,-116.9],['WV',37.2,40.7,-82.7,-77.7],['WI',42.5,47.1,-92.9,-86.8],['WY',41,45,-111.1,-104]],
  st:null, pending:null, adding:false,
  guess(){ const p = MY.lat != null ? [MY.lat, MY.lon] : null; if (!p) return 'WA'; const c = this.STATES.filter(s => p[0] >= s[1] && p[0] <= s[2] && p[1] >= s[3] && p[1] <= s[4]).sort((a, b) => (a[2] - a[1]) * (a[4] - a[3]) - (b[2] - b[1]) * (b[4] - b[3])); return c.length ? c[0][0] : 'WA'; },
  async load(){ try { this.st = await api('/api/addr'); } catch(e){ return; } this.render(); },
  onEvent(ev){ if (ev.error) toast(ev.error, true); this.load(); if (ADDR.el && !ADDR.el.hidden) ADDR.status(); },
  when(t){ return t ? new Date(t).toLocaleDateString() : ''; },
  render(){
    if (!$('#addrPanel')) return; const st = this.st || {}, src = st.sources || [];
    if (!$('#oaState').options.length) { $('#oaState').innerHTML = this.STATES.map(s => `<option>${s[0]}</option>`).join(''); $('#oaState').value = this.guess(); }
    $('#oaKey').placeholder = st.hasKey ? 'Saved. Paste a new key to replace it.' : 'Paste your key';
    const total = src.reduce((a, s) => a + (+s.count || 0), 0), from = s => s.kind === 'oa' ? 'OpenAddresses' : s.fromHost ? 'From the services host' : 'Your file';
    $('#addrHave').innerHTML = (st.busy && st.busy.length ? `<div class="note tip small" style="margin-bottom:8px">Downloading ${esc(st.detail || st.busy.join(', '))}…</div>` : '')
      + (src.length ? `<div class="tablewrap"><table class="tbl small"><thead><tr><th>Area</th><th>Addresses</th><th>From</th><th>Saved</th><th>License</th><th></th></tr></thead><tbody>${src.map(s => `<tr><td><b>${esc(s.name)}</b></td><td>${(+s.count).toLocaleString()}</td><td>${from(s)}</td><td>${this.when(s.updated)}</td><td class="hint" style="max-width:260px">${esc(s.license || '')}</td><td style="text-align:right"><button class="btn sm ghost" type="button" data-addrdel="${esc(s.id)}">Remove</button></td></tr>`).join('')}</tbody></table></div><p class="hint" style="margin:6px 0 0">${total.toLocaleString()} addresses in all. OpenAddresses areas are checked for updates monthly.</p>`
        : '<p class="hint" style="margin:0">None saved yet. Download your area below, or add your own file. A linked station gets the services host\'s automatically.</p>')
      + (src.length && !this.adding ? '<div class="row" style="margin-top:8px"><button class="btn sm" type="button" id="addrMore">+ Add an area</button></div>' : '');
    // With areas saved, the download and file sections stay rolled up until + Add an area.
    $('#addrAddBox').hidden = !!src.length && !this.adding && !this.pending && !(st.busy && st.busy.length);
  },
  async show(){
    const state = $('#oaState').value; $('#oaList').innerHTML = '<p class="hint">Getting the list from OpenAddresses…</p>';
    try { const r = await api('/api/addr', {action:'available', state}); const l = r.sources || [];
      if (!l.length) { $('#oaList').innerHTML = '<p class="hint">OpenAddresses has nothing for ' + esc(state) + '. Add your county\'s own file instead.</p>'; return; }
      const sz = n => n ? (n < 1048576 ? Math.round(n / 1024) + ' KB' : (n / 1048576).toFixed(1) + ' MB') : '';
      $('#oaList').innerHTML = `<p class="hint" style="margin:0 0 6px">${l.some(x => x.suggested) ? 'Counties within about 40 km of your station are ticked.' : 'Tick the areas you cover.'} Cities are often inside a county file already; the whole-state file is large.</p>
        <div class="tablewrap" style="max-height:320px;overflow:auto"><table class="tbl small oatbl"><thead><tr><th></th><th>Area</th><th>Addresses</th><th>Download</th><th>Distance</th><th>OpenAddresses updated</th></tr></thead><tbody>${l.map((x, i) => `<tr><td><input type="checkbox" data-oasrc="${esc(x.source)}" aria-label="${esc(x.label)}"${x.suggested && !x.have ? ' checked' : ''}></td><td><b>${esc(x.label)}</b>${x.have ? ' <span class="chip">saved' + (x.haveJob && x.haveJob !== x.job ? ', newer available' : '') + '</span>' : ''}</td><td>${(+x.count || 0).toLocaleString()}</td><td>${sz(x.size)}</td><td>${x.km == null ? '' : x.km === 0 ? 'here' : x.km + ' km'}</td><td>${x.updated ? new Date(x.updated).toLocaleDateString() : ''}</td></tr>`).join('')}</tbody></table></div>
        <div class="row" style="margin-top:8px;gap:8px"><button class="btn sm primary" type="button" id="oaGet">Download the ticked areas</button></div>`;
    } catch(e){ $('#oaList').innerHTML = '<p class="hint bad">' + esc(e.message) + '</p>'; }
  },
  // your own file, read here (GeoJSON or CSV, .gz too), then rows "lat lon address city zip" go to CommsUnit
  async file(f){
    $('#addrFileStat').textContent = 'Reading ' + f.name + '…'; let text;
    try { const h = new Uint8Array(await f.slice(0, 2).arrayBuffer()); text = h[0] === 0x1f && h[1] === 0x8b ? await new Response(f.stream().pipeThrough(new DecompressionStream('gzip'))).text() : await f.text(); }
    catch(e){ $('#addrFileStat').textContent = 'Couldn\'t read it: ' + e.message; return; }
    let rows = [];
    try {
      if (/^\s*[\{\[]/.test(text.slice(0, 50))) {
        let feats; try { const j = JSON.parse(text); feats = j.features || (Array.isArray(j) ? j : []); } catch(e){ feats = text.split('\n').filter(l => l.trim()).map(l => JSON.parse(l.replace(/,\s*$/, ''))); }
        feats.forEach(ft => { const g = ft && ft.geometry; if (!g || !g.coordinates) return; let c = g.coordinates; while (Array.isArray(c[0])) c = c[0]; rows.push(Object.assign({}, ft.properties || {}, {__lon:+c[0], __lat:+c[1]})); });
      } else {
        const t = this.csv(text), head = t.shift().map(h => h.trim());
        const li = head.findIndex(h => /^(LAT|LATITUDE|Y|POINT_Y)$/i.test(h)), lo = head.findIndex(h => /^(LON|LONG|LNG|LONGITUDE|X|POINT_X)$/i.test(h));
        if (li < 0 || lo < 0) throw new Error('no latitude and longitude columns (looked for LAT/LON or Y/X)');
        t.forEach(r => { const o = {}; head.forEach((h, i) => o[h] = r[i]); o.__lat = +r[li]; o.__lon = +r[lo]; rows.push(o); });
      }
    } catch(e){ $('#addrFileStat').textContent = 'Couldn\'t read it: ' + e.message; return; }
    rows = rows.filter(r => isFinite(r.__lat) && isFinite(r.__lon) && Math.abs(r.__lat) <= 90 && Math.abs(r.__lon) <= 180 && !(r.__lat === 0 && r.__lon === 0));
    if (!rows.length) { $('#addrFileStat').textContent = 'No positions in that file. If it\'s in state-plane feet, export it as latitude and longitude (WGS84).'; return; }
    this.pending = {rows, name:f.name.replace(/\.(geojson|json|csv|txt)(\.gz)?$/i, '').replace(/[_-]+/g, ' ')};
    const cols = Object.keys(rows[0]).filter(k => !k.startsWith('__'));
    const pick = re => cols.find(c => re.test(c)) || '';
    const g = {full:pick(/^(FULL_?ADD|FULLADDR|SITE_?ADD|SITUS|ADDRESS$|ADDR$|FULL_ADDRESS|ADDRESS_FULL)/i), num:pick(/^(NUMBER|ADD_?NUM|HOUSE_?NUM|ST_?NUM|ADDRNUM|ADDNUM)/i), street:pick(/^(STREET|ST_?NAME|FULL_?ST|STREETNAME|ROAD_?NAME)/i), unit:pick(/^(UNIT|APT|SUITE|UNIT_?NUM)/i), city:pick(/^(CITY|POSTAL_?CITY|POST_?COMM|MUNI|PLACE|COMMUNITY|JURIS)/i), zip:pick(/^(ZIP|POSTCODE|ZIP_?CODE|POSTAL_?CODE)/i), status:pick(/^(STATUS|ADDR_?STATUS|ADD_?STATUS)$/i)};
    const sel = (k, lab) => `<div class="field"><label class="l">${lab}</label><select data-acol="${k}"><option value="">(none)</option>${cols.map(c => `<option${c === g[k] ? ' selected' : ''}>${esc(c)}</option>`).join('')}</select></div>`;
    const statuses = g.status ? [...new Set(rows.slice(0, 50000).map(r => String(r[g.status] || '')))].slice(0, 12) : [];
    $('#addrFileStat').textContent = rows.length.toLocaleString() + ' points read.';
    $('#addrMapCols').hidden = false;
    $('#addrMapCols').innerHTML = `<div class="fields" style="grid-template-columns:repeat(3,1fr)">${sel('full', 'Full address')}${sel('num', 'Or number')}${sel('street', 'and street')}${sel('unit', 'Unit')}${sel('city', 'City')}${sel('zip', 'ZIP')}</div>
      ${statuses.length > 1 ? `<div class="field" style="margin-top:8px"><label class="l">Keep only these (from ${esc(g.status)})</label><div class="row" style="gap:12px;flex-wrap:wrap">${statuses.map(v => `<label class="check small"><input type="checkbox" data-astat="${esc(v)}"${/hist|retir|inact|old|delet/i.test(v) ? '' : ' checked'}> ${esc(v || '(blank)')}</label>`).join('')}</div></div>` : ''}
      <div class="fields" style="grid-template-columns:2fr 3fr;margin-top:8px"><div class="field"><label class="l" for="addrName">Name</label><input id="addrName" value="${esc(this.pending.name)}"></div><div class="field"><label class="l" for="addrLic">Source or license (optional)</label><input id="addrLic" placeholder="For example Kitsap County GIS, public"></div></div>
      <div class="row" style="gap:8px;margin-top:8px;align-items:center"><button class="btn sm primary" type="button" id="addrAdd">Add these addresses</button><span class="small muted" id="addrPreview"></span></div>`;
    this.pending.status = g.status; this.preview();
  },
  csv(text){ const out = []; let row = [], f = '', q = false; for (let i = 0; i < text.length; i++) { const c = text[i]; if (q) { if (c === '"') { if (text[i+1] === '"') { f += '"'; i++; } else q = false; } else f += c; } else if (c === '"') q = true; else if (c === ',') { row.push(f); f = ''; } else if (c === '\n' || c === '\r') { if (c === '\r' && text[i+1] === '\n') i++; row.push(f); f = ''; if (row.length > 1 || row[0] !== '') out.push(row); row = []; } else f += c; } if (f !== '' || row.length) { row.push(f); out.push(row); } return out; },
  mapping(){ const m = {}; document.querySelectorAll('[data-acol]').forEach(s => m[s.dataset.acol] = s.value); return m; },
  addrOf(r, m){ let a = m.full ? String(r[m.full] || '').trim() : ''; if (!a) a = [m.num ? r[m.num] : '', m.street ? r[m.street] : '', m.unit && r[m.unit] ? '#' + r[m.unit] : ''].filter(x => String(x || '').trim()).join(' '); return a.replace(/\s+/g, ' ').trim(); },
  rows(){
    const m = this.mapping(), keep = [...document.querySelectorAll('[data-astat]')], ok = keep.length ? new Set(keep.filter(x => x.checked).map(x => x.dataset.astat)) : null, seen = new Set(), out = [];
    const clean = s => String(s || '').replace(/[\t\r\n]+/g, ' ').trim();
    this.pending.rows.forEach(r => { if (ok && !ok.has(String(r[this.pending.status] || ''))) return; const a = this.addrOf(r, m); if (!a) return; const city = m.city ? clean(r[m.city]) : '', k = (a + '|' + city).toUpperCase(); if (seen.has(k)) return; seen.add(k);
      out.push([r.__lat.toFixed(6), r.__lon.toFixed(6), clean(a), city, m.zip ? clean(r[m.zip]) : ''].join('\t')); });
    return out;
  },
  preview(){ const r = this.rows(); $('#addrPreview').textContent = r.length.toLocaleString() + ' addresses' + (r.length ? ', for example ' + r[0].split('\t').slice(2, 4).filter(Boolean).join(', ') : ''); }
};
$('#oaKeySave').onclick = async () => { const k = $('#oaKey').value.trim(); if (!k) { toast('Paste your OpenAddresses key first.', true); return; } try { ADDRCFG.st = await api('/api/addr', {action:'key', key:k}); $('#oaKey').value = ''; ADDRCFG.render(); toast('Key saved.'); } catch(e){ toast(e.message, true); } };
$('#oaShow').onclick = () => ADDRCFG.show();
$('#addrFileBtn').onclick = () => $('#addrFile').click();
$('#addrFile').onchange = () => { const f = $('#addrFile').files[0]; if (f) ADDRCFG.file(f); $('#addrFile').value = ''; };
$('#addrPanel').addEventListener('change', e => { if (e.target.closest('[data-acol],[data-astat]')) ADDRCFG.preview(); });
$('#addrPanel').addEventListener('click', async e => {
  const t = e.target;
  if (t.id === 'addrMore') { ADDRCFG.adding = true; ADDRCFG.render(); ADDRCFG.show(); $('#addrAddBox').scrollIntoView({block:'nearest', behavior:'smooth'}); return; }
  if (t.id === 'oaGet') { const l = [...document.querySelectorAll('[data-oasrc]:checked')].map(x => x.dataset.oasrc); if (!l.length) { toast('Tick at least one area.', true); return; } try { ADDRCFG.st = await api('/api/addr', {action:'download', sources:l}); ADDRCFG.adding = false; ADDRCFG.render(); toast('Downloading ' + l.length + ' area' + (l.length === 1 ? '' : 's') + '. You can keep working.'); } catch(x){ toast(x.message, true); } }
  if (t.id === 'addrAdd') { const rows = ADDRCFG.rows(); if (!rows.length) { toast('No addresses to add: check the columns.', true); return; } t.disabled = true;
    try { ADDRCFG.st = await api('/api/addr', {action:'import', name:$('#addrName').value, license:$('#addrLic').value, rows:rows.join('\n')}); ADDRCFG.pending = null; ADDRCFG.adding = false; $('#addrMapCols').hidden = true; $('#addrFileStat').textContent = ''; ADDRCFG.render(); toast('Added ' + rows.length.toLocaleString() + ' addresses.'); } catch(x){ toast(x.message, true); } t.disabled = false; }
  const d = t.closest('[data-addrdel]'); if (d && await ASK.yes('Remove these addresses from this computer?')) { try { ADDRCFG.st = await api('/api/addr', {action:'remove', id:d.dataset.addrdel}); ADDRCFG.render(); } catch(x){ toast(x.message, true); } }
});
// Configuration, Windows service
const WSVC = {
  st:null,
  async load(){ try { this.st = await api('/api/service'); } catch(e){ return; } this.render(); },
  render(){
    const st = this.st || {}; if (!$('#svcPanel')) return;
    const word = {running:'Installed and running', stopped:'Installed, stopped', starting:'Starting', stopping:'Stopping', other:'Installed'}[st.state] || 'Not installed';
    $('#svcState').innerHTML = !st.windows ? 'Available on Windows.' : `<b>${word}.</b> ${st.thisIsService ? 'This window is connected to the service.' : st.installed ? 'This copy was started by hand.' : ''}`;
    $('#svcInstall').hidden = !!st.installed || !st.windows; $('#svcRemove').hidden = !st.installed;
    $('#svcAudio').hidden = !st.audio; $('#svcAudio').textContent = st.audio || '';
    $('#svcSignInBox').hidden = !st.installed; $('#svcSignIn').checked = !!st.signin;
    $('#svcTrayBox').hidden = !st.installed; $('#svcTray').checked = !!st.tray; $('#svcUnatt').checked = !!st.unattended;
    const c = $('#svcChip'); if (c) c.hidden = !st.thisIsService;
    const dl = $('#updLink'); if (dl) dl.hidden = !st.windows;
  },
  async install(){
    if (!await ASK.yes('Run CommsUnit as a Windows service?\n\nWindows will ask an administrator to allow it. This copy then hands the station to the service: APRS restarts there, and a new window opens onto it in a few seconds.')) return;
    $('#svcInstall').disabled = true;
    try { this.st = await api('/api/service', {action:'install'}); this.render(); toast('Installed. Handing the station to the service; a new window opens shortly.'); }
    catch(e){ toast(e.message, true); }
    $('#svcInstall').disabled = false;
  },
  // This window was connected to the service, which is now removing itself.
  removing(err){
    UPD.waiting = true;
    if (err) { $('#restartCover').hidden = true; UPD.waiting = false; toast('Couldn\'t remove the service: ' + err, true); return; }
    $('#restartT').textContent = 'Removing the Windows service'; UPD.waiting = false; UPD.restarting('Removing the Windows service');
    $('#restartP').innerHTML = 'The station stops for a moment. With the tray icon running, CommsUnit starts again as an ordinary program and this window reconnects to it.<br><br>If it doesn\'t open within a minute, start CommsUnit from its shortcut.';
    $('#restartCover').hidden = false;
  },
  async remove(){
    if (!await ASK.yes('Stop running CommsUnit as a Windows service?\n\nThe service is stopped and removed, and the station stops for a moment. CommsUnit then starts again as an ordinary program (from the tray icon), or start it from its shortcut.')) return;
    try {
      this.st = await api('/api/service', {action:'uninstall'});
      if (this.st.removing) { this.removing(); return; }
      this.render(); toast('Removed. Start CommsUnit from its shortcut.');
    } catch(e){ toast(e.message, true); }
  }
};
$('#svcInstall').onclick = () => WSVC.install();
$('#updLink').onclick = async () => { try { WSVC.st = await api('/api/service', {action:'desktopLink'}); WSVC.render(); toast('Made a CommsUnit shortcut on your desktop.'); } catch(x){ toast(x.message, true); } };
$('#svcSignIn').onchange = async e => { const on = e.target.checked; try { WSVC.st = await api('/api/service', {action:'signin', on}); WSVC.render(); toast(on ? 'The window will open minimized when you sign in to Windows.' : 'The window won\'t open at sign-in.'); } catch(x){ e.target.checked = !on; toast(x.message, true); } };
$('#svcUnatt').onchange = async e => { const on = e.target.checked; try { WSVC.st = await api('/api/service', {action:'unattended', on}); WSVC.render(); toast(on ? 'Unattended: this station makes its own choices and logs them.' : 'Attended: notices wait for you again.'); } catch(x){ toast(x.message, true); e.target.checked = !on; } };
$('#svcTray').onchange = async e => { const on = e.target.checked; try { WSVC.st = await api('/api/service', {action:'tray', on}); WSVC.render(); toast(on ? 'The tray icon will show when you sign in to Windows.' : 'No tray icon at sign-in.'); } catch(x){ e.target.checked = !on; toast(x.message, true); } };
$('#svcChip').onclick = () => { go('setup'); try { CFM.show('pc', true); CFM.openSection('Windows service'); } catch(e){ QUIET(e); } setTimeout(() => { const p = $('#svcPanel'); if (p) p.scrollIntoView({block:'center', behavior:'smooth'}); }, 150); };
$('#svcRemove').onclick = () => WSVC.remove();
/* ================================================ MAP */
const FULL_ICON = {
  on:'<svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><path d="M2 6V2h4M10 2h4v4M14 10v4h-4M6 14H2v-4"/></svg>',
  off:'<svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"><path d="M6 2v4H2M14 6h-4V2M10 14v-4h4M2 10h4v4"/></svg>',
  win:'<svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"><rect x="1.5" y="2.5" width="13" height="11" rx="1"/><path d="M1.5 5.5h13"/></svg>' };
SAVE.rule('#oaKeySave', () => $('#oaKey').value.trim() ? '' : 'Paste your OpenAddresses key first.');
