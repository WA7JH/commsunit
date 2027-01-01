// 3.94.0: My maps. Gets a map of an area with one button, keeps it up to date, and shares maps with linked CommsUnits.
const MYM = {
  d:null, tab:'', area:'county', box:null, name:'', sizes:{}, draw:false,
  mb(b){ return b >= 1e9 ? (b / 1e9).toFixed(1) + ' GB' : Math.max(1, Math.round(b / 1e6)) + ' MB'; },
  age(n){ return n < 0 ? 'of unknown age' : n === 0 ? 'from today' : n + ' day' + (n === 1 ? '' : 's') + ' old'; },
  async load(){ try { this.set(await api('/api/mymaps')); } catch(e){ QUIET(e); } },
  set(d){ this.d = d; this.render(); this.offer(); },
  async act(b, ok){ try { this.set(await api('/api/mymaps', b)); if (ok) toast(ok); return true; } catch(e){ toast(e.message, true); return false; } },
  onEvent(ev){ if (this.d) { const was = this.d.now; this.d.now = ev.now; if (!ev.now || !was || was.id !== ev.now.id) { clearTimeout(this.t); this.t = setTimeout(() => this.load(), 200); } this.prog(); this.offer(); } },
  // Goes to the panel, also the first time Configuration opens, when it's still filling in
  async open(tab){ if (tab) this.tab = tab; go('setup'); for (let i = 0; i < 40 && !CF.loaded; i++) await new Promise(r => setTimeout(r, 100)); await new Promise(r => setTimeout(r, 60)); CFM.openSection('Map pack'); this.render(); },
  show(){ if (!this.d) this.load(); if (!this.tab) this.tab = this.d && this.d.mine.length ? 'mine' : 'get'; this.render(); },
  // ---- progress, in the panel and on the Map page's offer
  bar(n){ return `<div class="mymbar"><div style="width:${n.pct}%"></div></div><div class="row" style="gap:10px;align-items:center;margin-top:6px"><span style="flex:1"><b>${esc(n.step)}${n.pct > 0 && n.pct < 99 ? ', ' + n.pct + '%' : ''}</b>${n.sub ? `<span class="hint" style="display:block">${esc(n.sub)}</span>` : ''}</span><button class="btn sm stop" type="button" data-mym="stop">Stop</button></div>`; },
  prog(){ const n = this.d && this.d.now, el = $('#mymNow'); if (!el) return; el.hidden = !n && !(this.d && this.d.err); el.innerHTML = n ? `<b>${esc(n.name)}</b>${this.bar(n)}` : this.d && this.d.err ? `<span class="bad">⚠ ${esc(this.d.err)}</span>` : ''; const g = $('#mymGet'); if (g) g.disabled = !!n; },
  render(){
    const d = this.d, el = $('#mymBody'); if (!d || !el) return; if (!this.tab) this.tab = d.mine.length ? 'mine' : 'get';
    $$('[data-mymtab]').forEach(b => { b.classList.toggle('on', b.dataset.mymtab === this.tab); b.setAttribute('aria-selected', b.dataset.mymtab === this.tab); }); $('#mymMine').hidden = this.tab !== 'mine'; $('#mymGetTab').hidden = this.tab !== 'get'; this.prog();
    const btn = (a, id, l, c, x) => `<button class="btn sm ${c || ''}" type="button" data-mym="${a}" data-id="${esc(id)}"${x || ''}>${l}</button>`, ck = (k, id, on, l) => `<label class="check small"><input type="checkbox" data-mymck="${k}" data-id="${esc(id)}"${on ? ' checked' : ''} data-nosave> ${l}</label>`;
    const next = m => m.wait === 'metered' ? '<b class="mymw">Update waiting: this connection is metered</b>' : !m.auto ? 'Not updated by itself' : m.age >= d.days ? 'A new one is on its way' : m.age < 0 ? '' : 'New one in ' + (d.days - m.age) + ' day' + (d.days - m.age === 1 ? '' : 's');
    $('#mymList').innerHTML = d.mine.length ? d.mine.map(m => `<div class="mymrow"><div><b>${esc(m.name)}</b><span class="hint">${m.there ? `${this.mb(m.bytes)}, ${this.age(m.age)}${m.from ? ', copied from ' + esc(m.from) : ''}. ${next(m)}` : '<span class="bad">The file is gone. Press Update now to get it again.</span>'}</span><div class="row" style="gap:14px;flex-wrap:wrap;margin-top:4px">${ck('auto', m.id, m.auto, 'Keep it up to date')}${ck('offer', m.id, m.offer, 'Offer it to linked CommsUnits')}</div></div><div class="row" style="gap:6px;flex-wrap:wrap">${btn('see', m.id, 'Show on the map', 'ghost')}${btn('update', m.id, 'Update now', '', d.now ? ' disabled' : '')}${btn('remove', m.id, 'Remove', 'ghost')}</div></div>`).join('') : '<p class="hint" style="margin:4px 0">No maps yet. <b>Get a map</b> downloads one for your area.</p>';
    const linked = ((HOSTCHIP.d || {}).peers || []).length > 0; $('#mymFarBox').hidden = !linked && !d.far.length;
    $('#mymFar').innerHTML = d.far.length ? d.far.map(m => `<div class="mymrow"><div><b>${esc(m.name)}</b><span class="hint">${this.mb(m.bytes)}, ${this.age(m.age)}. ${esc(m.who.join(' and '))} ${m.who.length > 1 ? 'have' : 'has'} it${m.net === 'amateur' ? ', over an amateur data network' : ''}</span><span class="hint${/slow/i.test(m.time) ? ' mymw' : ''}">${esc(m.time)}</span></div>${btn('copy', m.id, m.part ? 'Go on with the copy' : 'Keep a copy', 'primary', d.now ? ' disabled' : '')}</div>`).join('') : '<p class="hint" style="margin:4px 0">You have every map the others have.</p>';
    $('#mymOffer').checked = d.offer; $('#mymTell').checked = d.tell; $$('[name=packMode]').forEach(r => r.checked = r.value === d.mode); if (this.tab === 'get') this.area_(); try { CFM.roll(); } catch(e){ QUIET(e); }
  },
  // ---- Get a map
  areaOf(k){
    const la = MY.lat, lo = MY.lon;
    if (k === 'county') return this.county ? {name:this.county.name, bbox:this.county.bbox} : null;
    if (k === 'around') { if (la == null) return null; const dy = 80.467 / 111.2, dx = dy / Math.cos(la * Math.PI / 180); return {name:'50 miles around ' + (MY.call || 'my station'), bbox:[+lo - dx, +la - dy, +lo + dx, +la + dy].map(v => v.toFixed(4)).join(',')}; }
    if (k === 'seen') return PACK.seen ? {name:'The area on the map', bbox:PACK.seen.map(v => Math.max(-180, Math.min(180, v)).toFixed(4)).join(',')} : null;
    return this.box ? {name:'The box you drew', bbox:this.box.map(v => v.toFixed(4)).join(',')} : null;
  },
  async area_(){
    const d = this.d, A = [['county', 'My county', this.county ? this.county.name + ', from your station\'s location' : this.cErr || 'From your station\'s location'], ['around', 'Around my station', MY.lat == null ? 'Set where you are first' : '50 miles in every direction'], ['seen', 'What the map shows now', PACK.seen ? 'Move the Map page first to choose it' : 'Open the Map page first'], ['draw', 'Draw a box', this.box ? 'Drag on the map for another' : 'Drag on the map']];
    $('#mymAreas').innerHTML = A.map(([k, t, s]) => `<button type="button" class="mymarea${this.area === k ? ' on' : ''}" aria-pressed="${this.area === k}" data-mymarea="${k}"><b>${t}</b><span>${esc(s)}</span></button>`).join('');
    if (this.area === 'county' && !this.county && !this.cErr && !this.cOn && d.net) { this.cOn = true; try { this.county = await api('/api/mymaps', {action:'county'}); } catch(e){ this.cErr = e.message; } this.cOn = false; this.area_(); return; }
    const a = this.areaOf(this.area); this.map_(a);
    $('#mymCap').textContent = a ? a.name + '. Streets, water, place names, hospitals, fire and police stations, ferries and airports.' : this.area === 'draw' ? 'Drag on the map to draw a box.' : this.area === 'county' && this.cOn ? 'Finding your county…' : 'Pick an area.';
    $('#mymName').value = this.nameSet || (a ? a.name : ''); const g = $('#mymGet'), z = $('#mymSize'); g.disabled = !a || !!d.now || !d.net; z.className = 'hint'; if (!d.net) { z.textContent = 'There\'s no internet right now.'; return; } if (!a) { z.textContent = ''; return; }
    const have = this.sizes[a.bbox]; if (have) { z.textContent = have.bytes ? 'About ' + this.mb(have.bytes) + (d.metered ? '. This connection is metered, so it may cost money.' : '') : have.err; return; }
    if (d.metered) { z.innerHTML = 'This connection is metered, so it may cost money. <button class="btn sm" type="button" data-mym="size">Check the size</button>'; return; } this.size(a);
  },
  async size(a){ const z = $('#mymSize'); if (this.sizing === a.bbox) return; this.sizing = a.bbox; z.textContent = this.d.tool ? 'Checking the size…' : 'Getting the download tool (first time only), then checking the size…'; clearTimeout(this.st);
    this.st = setTimeout(async () => { try { this.sizes[a.bbox] = await api('/api/mymaps', {action:'size', bbox:a.bbox}); } catch(e){ this.sizes[a.bbox] = {err:e.message}; setTimeout(() => delete this.sizes[a.bbox], 20000); } if (this.sizing === a.bbox) this.sizing = ''; if (this.tab === 'get') this.area_(); }, 400); },
  async map_(a){
    const el = $('#mymMap'); if (!el || !el.offsetWidth) return; if (!window.L) { try { await MAP.load(); } catch(e){ return; } a = this.areaOf(this.area); }
    if (!this.map) {
      this.map = L.map(el, {attributionControl:true, zoomControl:true}).setView(MY.lat != null ? [+MY.lat, +MY.lon] : [47.6, -122.6], 8); tileRetry(L.tileLayer('/tile/{z}/{x}/{y}.png?t=' + TOKEN, {maxZoom:18, attribution:'© OpenStreetMap contributors'})).addTo(this.map); let from = null, r = null;
      const end = e => { if (!from) return; const b = L.latLngBounds(from, e.latlng || from); from = null; this.map.dragging.enable(); if (r) { r.remove(); r = null; } if (Math.abs(b.getNorth() - b.getSouth()) < .01) return; this.box = [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()]; this.area_(); };
      this.map.on('mousedown', e => { if (this.area !== 'draw') return; from = e.latlng; this.map.dragging.disable(); }); this.map.on('mousemove', e => { if (!from) return; if (r) r.remove(); r = L.rectangle(L.latLngBounds(from, e.latlng), {color:'#69BE28', weight:2}).addTo(this.map); }); this.map.on('mouseup', end);
    }
    this.map.invalidateSize(); el.style.cursor = this.area === 'draw' ? 'crosshair' : ''; if (this.rect) { this.rect.remove(); this.rect = null; } if (a) { const b = a.bbox.split(',').map(Number), q = [[b[1], b[0]], [b[3], b[2]]]; this.rect = L.rectangle(q, {color:'#69BE28', weight:3, fillOpacity:.12, interactive:false}).addTo(this.map); if (this.fit !== a.bbox) { this.fit = a.bbox; this.map.fitBounds(q, {padding:[24, 24], animate:false}); } }
    else if (this.area === 'draw') this.map.dragging.disable(); if (this.area !== 'draw') this.map.dragging.enable();
  },
  // ---- the offer on the Map page: once for each map
  offer(){
    const el = $('#mymAsk'), d = this.d; if (!el || !d) return; const n = d.now && this.taking === d.now.id ? d.now : null, m = d.far.find(x => x.ask); let h = '';
    if (n) h = `<b>${esc(n.name)}</b>${this.bar(n)}`;
    else if (this.taking && d.mine.some(x => x.id === this.taking)) h = `<b>${esc(d.mine.find(x => x.id === this.taking).name)} is on this computer.</b> The map works there without internet now.<div class="row" style="gap:8px;margin-top:8px"><button class="btn sm" type="button" data-mym="mine">Open My maps</button><button class="btn sm ghost" type="button" data-mym="shut">Close</button></div>`;
    else if (this.taking && d.err) h = `<span class="bad">⚠ ${esc(d.err)}</span><div class="row" style="gap:8px;margin-top:8px"><button class="btn sm" type="button" data-mym="mine">Open My maps</button><button class="btn sm ghost" type="button" data-mym="shut">Close</button></div>`;
    else if (m && !d.now) h = `<b>${esc(m.who[0])} has a map you don't: ${esc(m.name)}</b><br>${this.mb(m.bytes)}, ${this.age(m.age)}.${m.time ? ' ' + esc(m.time.replace(/: slow link/, '')) + ' over your network' + (/slow/i.test(m.time) ? ' <span class="mymw">(slow link)</span>' : '') + '.' : ''}<div class="row" style="gap:8px;margin-top:8px"><button class="btn sm primary" type="button" data-mym="copy" data-id="${esc(m.id)}">Keep a copy</button><button class="btn sm ghost" type="button" data-mym="notNow" data-id="${esc(m.id)}">Not now</button></div>`;
    el.hidden = !h || PAGE_NOW() !== 'map'; if (el.dataset.h !== h) { el.dataset.h = h; el.innerHTML = h; }
  }
};
const PAGE_NOW = () => ($('section[data-page].on') || {dataset:{}}).dataset.page;
document.addEventListener('click', async e => {
  const t = e.target.closest('[data-mymtab],[data-mymarea],[data-mym]'); if (!t) return;
  if (t.dataset.mymtab) { MYM.tab = t.dataset.mymtab; MYM.render(); return; }
  if (t.dataset.mymarea) { MYM.area = t.dataset.mymarea; MYM.nameSet = ''; if (MYM.area === 'county') MYM.cErr = ''; MYM.area_(); return; }
  const a = t.dataset.mym, id = t.dataset.id, m = ((MYM.d || {}).mine || []).find(x => x.id === id);
  if (a === 'size') { const x = MYM.areaOf(MYM.area); if (x) MYM.size(x); }
  else if (a === 'see') { const b = m.bbox.split(',').map(Number); go('map'); setTimeout(() => MAP.map && MAP.map.fitBounds([[b[1], b[0]], [b[3], b[2]]]), 150); }
  else if (a === 'remove') { if (await ASK.yes(`Remove ${m.name}? Its file is deleted from this computer. You can get it again.`)) MYM.act({action:'remove', id}); }
  else if (a === 'copy') { MYM.taking = id; MYM.act({action:'copy', id}); }
  else if (a === 'mine') { MYM.taking = ''; MYM.tab = 'mine'; MYM.offer(); MYM.open(); }
  else if (a === 'shut') { MYM.taking = ''; MYM.offer(); }
  else MYM.act({action:a, id});
});
document.addEventListener('change', e => {
  const t = e.target; if (t.dataset.mymck) MYM.act({action:'set', id:t.dataset.id, [t.dataset.mymck]:t.checked}); else if (t.id === 'mymOffer') MYM.act({action:'options', offer:t.checked}); else if (t.id === 'mymTell') MYM.act({action:'options', tell:t.checked}); else if (t.id === 'mymName') MYM.nameSet = t.value.trim(); else if (t.name === 'packMode') MYM.act({action:'options', mode:t.value}, 'Saved.');
});
$('#mymGet').onclick = async () => { const a = MYM.areaOf(MYM.area); if (!a) return; if (await MYM.act({action:'get', bbox:a.bbox, name:$('#mymName').value.trim() || a.name, auto:$('#mymAuto').checked, offer:$('#mymGive').checked})) { MYM.nameSet = ''; MYM.tab = 'mine'; MYM.render(); } };
setInterval(() => { if (MYM.d && (MYM.tab && $('#packPanel').offsetHeight || PAGE_NOW() === 'map')) MYM.load(); }, 20000); setTimeout(() => { if (!MYM.d) MYM.load(); }, 9000);   // after the window has opened
new ResizeObserver(() => { const w = $('#mymMap').offsetWidth; if (w && !MYM.wide && MYM.tab === 'get' && MYM.d) setTimeout(() => MYM.area_(), 0); MYM.wide = w; if (w && MYM.map) MYM.map.invalidateSize(); }).observe($('#mymMap'));
