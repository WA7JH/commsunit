/* ---- 3.87.0: events: a name and a color for things on the map that belong together. Linked CommsUnits get the same ones; which one
   this map shows is its own choice. */
const EVT = {
  evs:[], things:{}, cur:'', el:null, rings:{}, form:null,
  norm(k){ return HL.norm(k); },
  async load(){ try { this.take(await api('/api/mapevents')); } catch(e){ QUIET(e); } },
  take(r){ this.evs = r.events || []; this.things = {}; (r.things || []).forEach(t => { this.things[t.key] = t; }); if (this.cur && !this.ev(this.cur)) this.cur = ''; this.all(); },
  ev(id){ return this.evs.find(e => e.id === id); },
  // the events a thing is in, in the list's order
  of(k){ const t = this.things[this.norm(k)]; return t ? this.evs.filter(e => t.evs.includes(e.id)) : []; },
  shows(k){ return !this.cur || this.of(k).some(e => e.id === this.cur); },
  async run(b){ try { const r = await api('/api/mapevents', b); this.take(r); return r; } catch(e){ toast(e.message, true); return null; } },
  all(){
    if (MAP.map) { MAP.redrawAll(); try { MAP.towerGroups(); } catch(e){ QUIET(e); } this.paint(); Object.entries(MAP.marks).forEach(([k, m]) => { if (m.isPopupOpen && m.isPopupOpen() && MAP.ents[k]) m.setPopupContent(MAP.popup(MAP.ents[k])); }); }
    this.render(); this.objBox(); const n = $('#evNote'); if (n) { const e = this.ev(this.cur); n.hidden = !e; const h = e ? `<span>Showing only <b>${esc(e.name)}</b></span><button class="btn sm" type="button" data-evall>Show everything</button>` : ''; if (e && n.dataset.h !== h) { n.dataset.h = h; n.innerHTML = h; }   // the button isn't replaced while it's being pressed
      try { MAPEDGE.fit(); } catch(x){ QUIET(x); } }
  },
  // ---- the circle around a thing: one color for each of its events, with a thin gap between them
  grad(l){ if (l.length < 2) return l[0]; const w = 360 / l.length; return 'conic-gradient(' + l.map((c, i) => `${c} ${i * w}deg ${(i + 1) * w - 12}deg,transparent ${(i + 1) * w - 12}deg ${(i + 1) * w}deg`).join(',') + ')'; },
  ring(k, m){
    const id = this.norm(k), l = m ? this.of(id).map(e => e.color) : [], r = this.rings[id]; if (!l.length) { if (r) { r.remove(); delete this.rings[id]; } return; }
    const o = m.options.icon.options, z = Math.round(Math.max(o.iconSize[0], o.iconSize[1]) + 14), dx = o.iconAnchor[0] - o.iconSize[0] / 2, dy = o.iconAnchor[1] - o.iconSize[1] / 2, sig = z + '|' + dx + '|' + dy + '|' + l.join();
    if (r && r._sig === sig) { r.setLatLng(m.getLatLng()); if (!MAP.map.hasLayer(r)) r.addTo(MAP.map); return; } if (r) r.remove();
    const n = this.rings[id] = L.marker(m.getLatLng(), {interactive:false, keyboard:false, zIndexOffset:-200, icon:L.divIcon({className:'evring', iconSize:[z, z], iconAnchor:[z / 2 + dx, z / 2 + dy], html:`<span style="background:${this.grad(l)}"></span>`})}); n._sig = sig; n.addTo(MAP.map);
  },
  // Your own objects have markers of their own; something in a closed cluster has no circle until it opens
  paint(){ if (!MAP.map) return; const seen = new Set(); Object.keys(this.things).forEach(k => { const own = k.startsWith('obj:') && MAP.objMarks[k.slice(4)], m = own || MAP.marks[k]; if (m && MAP.map.hasLayer(m) && (own || m.options.opacity !== 0)) { seen.add(k); this.ring(k, m); } }); Object.keys(this.rings).forEach(k => { if (!seen.has(k)) this.ring(k, null); }); },
  // ---- on a card, and in the window of your own object
  ticks(k){
    k = this.norm(k); const t = this.things[k], on = this.of(k);
    return `<div class="pp-ev" data-evkey="${esc(k)}"><b>Events</b>${this.evs.map(e => `<label><input type="checkbox" data-evt="${esc(e.id)}"${on.includes(e) ? ' checked' : ''}><i style="background:${e.color}"></i>${esc(e.name)}</label>`).join('')}<a href="#" data-evnew>New event…</a>${on.length && t.byName ? `<small>Last changed by ${esc(t.byName)} ${esc(HL.when(t))}</small>` : ''}</div>`;
  },
  objBox(){ const b = $('#objEvents'); if (!b) return; const o = OBJ.cur; b.innerHTML = o && !OBJ.foreign ? this.ticks('obj:' + o.name) : ''; },
  // ---- the window on the map
  init(){
    const el = this.el = document.createElement('div'); el.className = 'maplist evwin'; el.hidden = true; el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Events');
    el.innerHTML = '<div class="mlh" title="Drag to move"><b>Events</b><button type="button" class="mlx" title="Close" aria-label="Close events">×</button></div><div class="mlb"></div>'; $('#mapBox').appendChild(el);
    ['mousedown', 'dblclick', 'wheel', 'pointerdown', 'contextmenu'].forEach(x => el.addEventListener(x, e => e.stopPropagation()));
    const note = document.createElement('div'); note.id = 'evNote'; note.setAttribute('role', 'status'); note.hidden = true; $('#mapBox').appendChild(note); ['mousedown', 'dblclick', 'pointerdown'].forEach(x => note.addEventListener(x, e => e.stopPropagation()));
    const hd = el.querySelector('.mlh'); hd.addEventListener('pointerdown', ev => { if (ev.target.closest('button')) return; const sx = ev.clientX, sy = ev.clientY, ox = el.offsetLeft, oy = el.offsetTop; hd.setPointerCapture(ev.pointerId); const mv = e2 => MLIST.place.call(this, ox + e2.clientX - sx, oy + e2.clientY - sy), up = () => { hd.removeEventListener('pointermove', mv); hd.removeEventListener('pointerup', up); }; hd.addEventListener('pointermove', mv); hd.addEventListener('pointerup', up); ev.preventDefault(); });
    el.querySelector('.mlx').onclick = () => this.show(false); el.addEventListener('click', e => this.click(e)); el.addEventListener('keydown', e => { if (e.key === 'Escape') { e.stopPropagation(); this.show(false); } if (e.key === 'Enter' && e.target.id === 'evName') this.save(); }); el.addEventListener('input', () => this.check());
    MAPTOOLS.add('mapEvtCtl', 'Events', 'Events: what belongs together, and showing only one', () => this.show(el.hidden)); this.all();
  },
  show(on){ if (!this.el) return; this.el.hidden = !on; if (on) { if (QUAKE.el) QUAKE.show(false); this.render(); MLIST.clear.call(Object.assign(Object.create(MLIST), {el:this.el})); } },
  check(){ const b = $('#evSave'); if (b) b.disabled = !$('#evName').value.trim(); },
  async save(){ const n = $('#evName').value.trim(), f = this.form; if (!n) return; const r = await this.run({action:'event', id:f.id || '', name:n, color:f.color || ''}); if (!r) return; this.form = null; if (f.key) await this.run({action:'thing', key:f.key, event:r.id, on:true, label:HL.labelOf(f.key)}); else if (!f.id) this.cur = ''; this.all(); },
  count(id){ return Object.values(this.things).filter(t => t.evs.includes(id)).length; },
  render(){
    if (!this.el || this.el.hidden) return; const b = this.el.querySelector('.mlb'), f = this.form, e = this.ev(this.cur), typing = f && $('#evName') ? $('#evName').value : null;
    const row = (id, name, color, n) => `<button type="button" class="evrow${this.cur === id ? ' on' : ''}" data-evpick="${esc(id)}" aria-pressed="${this.cur === id}"><i style="background:${color}"></i><span>${esc(name)}</span><small>${n}</small></button>`;
    const inside = e ? Object.values(this.things).filter(t => t.evs.includes(e.id)).sort((x, y) => (x.label || x.key).localeCompare(y.label || y.key)) : [], here = k => MAP.ents[k] || (k.startsWith('obj:') && MAP.objMarks[k.slice(4)]);
    b.innerHTML = `<p class="hint" style="margin:8px 8px 6px">Pick one to see only what belongs to it, on this map. To add something, click it on the map and tick the event.</p>${row('', 'Everything', 'var(--muted)', '')}${this.evs.map(x => row(x.id, x.name, x.color, this.count(x.id))).join('')}
      ${f ? `<div class="evform"><label class="l" for="evName">${f.id ? 'Event name' : 'New event'}</label><input id="evName" maxlength="30" placeholder="Such as Harbor Run" autocomplete="off" data-nosave value="${esc(typing != null ? typing : f.name || '')}"><div class="evcols" role="group" aria-label="Color">${['#F5A623', '#4DA3FF', '#E86BD0', '#45D0B0', '#FF7A59', '#B58CFF', '#C9E265', '#FFFFFF'].map(c => `<button type="button" data-evcol="${c}" aria-pressed="${f.color === c}" aria-label="Color ${c}" style="background:${c}"></button>`).join('')}</div><div class="row" style="gap:8px"><button class="btn sm primary" type="button" id="evSave">Save</button><button class="btn sm" type="button" data-evno>Cancel</button></div></div>` : '<button class="btn sm" type="button" data-evadd style="margin:8px">New event</button>'}
      ${e && !f ? `<h4>In ${esc(e.name)}</h4>${inside.map(t => `<button type="button" class="evrow" data-evgo="${esc(t.key)}"${here(t.key) ? '' : ' disabled'}><span>${esc(t.label || t.key)}</span><small>${here(t.key) ? '' : 'not on the map now'}</small></button>`).join('') || '<p class="hint" style="margin:0 8px">Nothing yet.</p>'}<div class="row" style="gap:8px;margin:10px 8px"><button class="btn sm" type="button" data-evedit>Change</button><button class="btn sm" type="button" data-evfin>Finish this event</button></div>` : ''}`;
    if (f) { this.check(); if (typing == null) $('#evName').focus(); }
  },
  async click(ev){
    const t = ev.target.closest('button'); if (!t) return; const d = t.dataset, e = this.ev(this.cur);
    if (d.evpick != null) { this.cur = d.evpick; this.form = null; this.all(); } else if (d.evadd != null) { this.form = {}; this.render(); } else if (d.evno != null) { this.form = null; this.render(); } else if (t.id === 'evSave') this.save();
    else if (d.evcol) { this.form.color = d.evcol; this.render(); } else if (d.evedit != null && e) { this.form = {id:e.id, name:e.name, color:e.color}; this.render(); }
    else if (d.evfin != null && e) { if (await ASK.yes('Finish ' + e.name + '?\n\nIt goes away at every linked CommsUnit. What was in it stays on the map.', 'Finish')) { this.cur = ''; await this.run({action:'finish', id:e.id}); } }
    else if (d.evgo) { const own = d.evgo.startsWith('obj:') && MAP.objMarks[d.evgo.slice(4)], m = own || MAP.marks[d.evgo]; if (m) { MAP.map.panTo(m.getLatLng()); if (!own) MAP.reveal(m, () => m.openPopup()); } }
  }
};
document.addEventListener('change', e => { const c = e.target.closest && e.target.closest('[data-evt]'); if (!c) return; const k = c.closest('[data-evkey]').dataset.evkey; EVT.run({action:'thing', key:k, event:c.dataset.evt, on:c.checked, label:HL.labelOf(k)}).then(r => { if (!r) EVT.load(); }); });
document.addEventListener('click', e => {
  if (e.target.closest('[data-evall]')) { EVT.cur = ''; EVT.all(); return; }
  const a = e.target.closest('[data-evnew]'); if (!a) return; e.preventDefault(); const k = a.closest('[data-evkey]').dataset.evkey; if (a.closest('#objDlg')) { ASK.text('What is the event called?', '').then(async n => { if (!n || !n.trim()) return; const r = await EVT.run({action:'event', id:'', name:n.trim()}); if (r) EVT.run({action:'thing', key:k, event:r.id, on:true, label:HL.labelOf(k)}); }); return; }
  EVT.form = {key:k}; EVT.show(true); EVT.render();
});
