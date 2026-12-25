/* ================================================ MORE APRS RADIOS (3.66.0) */
// A second APRS radio on another frequency (a search and rescue channel, say) has its own map: a tab over the map, or laid
// over the main one. Its stations have a ring in the radio's color. They're kept apart by adding "@<frequency>" to their key.
const ARAD = {
  std:'', radios:[], layers:[], view:'', over:new Set(), t:null,
  PAL:['#FF8FB1', '#F0B03C', '#5AA9FF', '#E8894A'],
  layer(l){ return this.layers.find(x => x.id === l); },
  conn(l){ const x = this.layer(l); return x && x.conn ? x.conn : ''; },   // this station's own radio on that frequency ('' when only a linked one hears it)
  radio(id){ return this.radios.find(r => r.id === id); },
  name(l){ const x = this.layer(l); return x && x.name || l + ' MHz'; },
  color(l){ const c = this.conn(l); return c ? RAD.color(c) : this.PAL[Math.round(parseFloat(l) * 1000 / 5) % this.PAL.length]; },
  viaLayer(via){ const r = /^c:/.test(via || '') && this.radio(via.slice(2)); return r ? r.layer : ''; },   // the map an object sent that way belongs on
  viaName(via){ const r = this.radio(String(via).slice(2)); return r ? r.name : 'a removed radio'; },
  shows(l){ return this.view ? l === this.view : !l || this.over.has(l); },
  // Send by choices: the main radio, the internet, and every other APRS radio
  options(sel, val){
    const extra = this.radios.map(r => ['c:' + r.id, sel.dataset.radText ? sel.dataset.radText + r.name : r.name + ' (' + r.mhz + ')']);
    if (/^c:/.test(val || '') && !extra.some(x => x[0] === val)) extra.push([val, 'A removed radio']);
    sel.querySelectorAll('option[value^="c:"]').forEach(o => o.remove());
    extra.forEach(([v, t]) => { const o = document.createElement('option'); o.value = v; o.textContent = t; sel.appendChild(o); });
    if (val != null) sel.value = val;
  },
  // Which radio to use for a station that's only been heard on a second one
  viaFor(call){
    if (MAP.ents[call]) return ''; let best = null;
    this.layers.forEach(x => { const e = x.conn && MAP.ents[call + '@' + x.id]; if (e && (!best || e.last > best.e.last)) best = {e, x}; });
    return best ? 'c:' + best.x.conn : '';
  },
  soon(){ clearTimeout(this.t); this.t = setTimeout(() => this.load(), 400); },
  async load(){
    let r; try { r = await api('/api/aprsradios'); } catch(e){ QUIET(e); return; }
    const was = JSON.stringify([this.layers, this.radios.map(x => x.id + x.name + x.layer)]);
    this.std = r.std || ''; this.radios = r.radios || []; this.layers = r.layers || [];
    if (!this.loaded) { this.loaded = true; try { const p = JSON.parse(localStorage.getItem('dws.lay') || '{}'); this.over = new Set(p.over || []); this.view = p.view || ''; } catch(e){ QUIET(e); } }
    if (this.view && !this.layer(this.view)) this.view = '';
    (r.recent || []).forEach(ev => this.onPacket(ev, true));
    if (was !== JSON.stringify([this.layers, this.radios.map(x => x.id + x.name + x.layer)])) {
      // a frequency that was changed or removed takes its stations with it
      Object.values(MAP.ents).forEach(e => { if (e.layer && !this.layer(e.layer)) { MAP.unmark(e.key); const l = MAP.lines[e.key]; if (l) { l.remove(); delete MAP.lines[e.key]; } delete MAP.ents[e.key]; if (MAP.follow === e.key) MAP.setFollow(e.key); } });
      this.render(); if (MAP.map) { MAP.redrawAll(); MAP.towerGroups(); }
    }
  },
  save(){ try { localStorage.setItem('dws.lay', JSON.stringify({view:this.view, over:[...this.over]})); } catch(e){ QUIET(e); } },
  onPacket(ev, old){
    const ap = aprsParse(ev.line); if (!ap) return;
    if (ap.info && ap.info[0] === ':' && ap.info[10] === ':') { if (ev.conn && !old) try { MSG.onPacket({info:ap.info, src:ap.src, ts:ev.ts || Date.now(), dir:'rx', rad:ev.conn, radCall:ev.call}); } catch(e){ console.error(e); } return; }
    if (ev.layer && !this.layer(ev.layer)) { this.soon(); return; }   // a linked station's new radio: its map first
    MAP.feed(ap, 'rf', {ts:ev.ts || Date.now(), via:ev.via || (ev.layer ? '' : undefined), layer:ev.layer || undefined});
  },
  set(v){
    this.view = this.layer(v) ? v : ''; this.save(); this.render(); if (!MAP.map) return;
    if (MAP.focusKey) MAP.setFocus(MAP.focusKey);   // a focus belongs to the map it was set on
    MAP.map.closePopup(); MAP.redrawAll(); MAP.towerGroups(); if (Object.keys(MAP.marks).length) MAP.fit();
  },
  render(){
    const box = $('#mapBox'); let t = $('#mapTabs');
    if (!t && MAP.map) { t = document.createElement('div'); t.id = 'mapTabs'; t.setAttribute('role', 'group'); t.setAttribute('aria-label', 'Which APRS map'); box.appendChild(t); L.DomEvent.disableClickPropagation(t);
      t.addEventListener('click', e => { const b = e.target.closest('[data-lay]'); if (b) { this.set(b.dataset.lay); const n = t.querySelector('[aria-pressed="true"]'); if (n) n.focus({preventScroll:true}); } }); }
    if (t) {
      const h = !this.layers.length ? '' : [['', 'Main' + (this.std ? ' · ' + this.std : ''), RAD.color('aprs')]].concat(this.layers.map(x => [x.id, x.name + ' · ' + x.id, this.color(x.id)]))
        .map(([id, n, c]) => `<button type="button" data-lay="${esc(id)}" aria-pressed="${this.view === id}" style="--c:${c}"><i></i>${esc(n)}</button>`).join('');
      t.hidden = !h; if (t._h !== h) t.innerHTML = t._h = h;
    }
    const m = $('#mapLays'); if (m) { m.hidden = !this.layers.length; m.innerHTML = !this.layers.length ? '' : '<b class="small">Other APRS radios on the main map</b>' + this.layers.map(x => `<label class="check small" title="Lays its stations over the main map. Its own map is the tab at the top."><input type="checkbox" data-over="${esc(x.id)}"${this.over.has(x.id) ? ' checked' : ''}> <i class="laydot" style="--c:${this.color(x.id)}"></i> ${esc(x.name)} (${esc(x.id)})</label>`).join(''); }
    try { MAPEDGE.fit(); } catch(e){ QUIET(e); }
  }
};
$('#mapLays').addEventListener('change', e => { const l = e.target.dataset.over; if (!l) return; if (e.target.checked) ARAD.over.add(l); else ARAD.over.delete(l); ARAD.save(); MAP.redrawAll(); MAP.towerGroups(); });
// The ring goes on here, not in MAP.icon, because other projects copy that one.
{ const i0 = MAP.icon; MAP.icon = function(e){ const ic = i0.call(this, e), o = ic.options; if (e.layer) { o.className += ' lay'; o.html = this.layRing(e.layer, o.iconSize[0]) + this.layLab(e.layer, o.html); } return ic; }; }
{ const s0 = MAP.show; MAP.show = async function(){ await s0.call(this); ARAD.render(); }; }
