// Full window (3.15): the map fills the CommsUnit window, leaving the screen and the taskbar alone. Remembered.
const FULLWIN = {
  on:false,
  saved(){ try { return localStorage.getItem('dws.mapFullWin') === '1'; } catch(e){ return false; } },
  label(){ const a = $('#mapWinCtl'); if (!a) return; a.title = this.on ? 'Exit full window (Esc)' : 'Full window map: fill this window (Esc to exit)'; a.setAttribute('aria-label', a.title); a.setAttribute('aria-pressed', this.on); a.classList.toggle('on', this.on); },
  set(v){
    this.on = !!v; $('#mapBox').classList.toggle('fullwin', this.on); document.body.classList.toggle('mapwin', this.on);
    try { localStorage.setItem('dws.mapFullWin', this.on ? '1' : '0'); } catch(e){ QUIET(e); }
    this.label(); CLOCK.open(false); setTimeout(() => { if (MAP.map) MAP.map.invalidateSize(); MAPEDGE.fit(); }, 60);
  }
};
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape' || !FULLWIN.on || document.fullscreenElement) return;
  if (document.querySelector('dialog[open], .overlay.show, .overlay[style*="flex"]')) return;   // Esc closes the dialog first
  FULLWIN.set(false);
});
// 3.63.0: Geofences, List, Weather and Address roll up into one Tools button on the left of the map.
// 3.82.0: who marked or named it, for its card
const TAGWHO = {
  ac(e){ const x = TAGS.from('ac', e.hex, e.n, String(e.n || '').replace(/^N/, '')); return x ? TAGS.by(x) + TAGS.copyLink(x) : 'A linked station\'s tag'; },
  ship(e, row){
    const nm = e.name ? String(e.name).toUpperCase().trim() : '', id = String(e.mmsi || ''), you = 'You, on this station'; let r = '';
    if (SHTAGS.map.has(id) || (nm && SHTAGS.map.has(nm))) r += row('Marked by', you); else { const x = TAGS.from('sh', id, nm); if (x) r += row('Marked by', TAGS.by(x) + TAGS.copyLink(x)); }
    if (e.own || e.mk) { const x = TAGS.from('shi', id), mine = TAGS.mine('shi')[id] != null; r += row(e.own ? 'Named by' : 'Type set by', mine || !x ? you : TAGS.by(x) + TAGS.copyLink(x)); }
    return r;
  }
};
const SHIP_BADGE = {law:'Law enforcement', fire:'Fire', sar:'Search and rescue', med:'Medical', cg:'Coast Guard', hl:'Highlighted'};
const MAPTOOLS = {
  btn:null, box:null,
  add(id, text, title, run){
    if (!this.btn) {
      const c = L.control({position:'topleft'});
      c.onAdd = () => {
        const d = L.DomUtil.create('div', 'maptools'); d.innerHTML = '<button type="button" class="mapctl-btn" id="mapToolsBtn" title="Geofences, list, weather stations, address search, recent emergencies, events and earthquakes" aria-expanded="false" aria-controls="mapTools">Tools <i aria-hidden="true"></i></button><div id="mapTools" role="group" aria-label="Map tools" hidden></div>';
        L.DomEvent.disableClickPropagation(d); this.btn = d.firstChild; this.box = d.lastChild; this.btn.onclick = () => this.show(this.box.hidden);
        d.addEventListener('keydown', e => { if (e.key === 'Escape' && !this.box.hidden) { e.stopPropagation(); this.show(false); this.btn.focus(); } });
        return d;
      };
      c.addTo(MAP.map); MAP.map.on('click', () => this.show(false));
    }
    const b = document.createElement('button'); b.type = 'button'; b.className = 'mapctl-btn'; b.id = id; b.textContent = text; b.title = title;
    b.onclick = () => { this.show(false); run(); }; this.box.appendChild(b);
  },
  show(on){ this.box.hidden = !on; this.btn.setAttribute('aria-expanded', String(on)); }
};
// 3.62.1: the wheel zooms one level at a time. Leaflet goes by how far the wheel says it scrolled, so one notch could jump three levels or more.
// The first movement zooms at once; the rest of that notch is ignored, and a wheel that keeps turning gets a level about every quarter second.
// The same function is in src/share.html: change them together.
function oneLevelWheel(){
  L.Map.ScrollWheelZoom.include({_onWheelScroll(e){
    L.DomEvent.stop(e);
    const d = L.DomEvent.getWheelDelta(e), now = Date.now(), m = this._map; if(!d) return;
    const dir = d > 0 ? 1 : -1, fresh = now - (this._last || 0) > 200 || dir !== this._dir; this._last = now;
    if(now - (this._step || 0) < 260 || m._animatingZoom) return;
    this._sum = fresh ? 0 : (this._sum || 0) + Math.abs(d);
    this._dir = dir; if(!fresh && this._sum < 50) return;
    this._sum = 0; this._step = now;
    const z = m._limitZoom(m.getZoom() + dir); if(z !== m.getZoom()) m.setZoomAround(m.mouseEventToContainerPoint(e), z);
  }});
}
const MAP = {
  map:null, ents:{}, marks:{}, lines:{}, me:null, loading:null, follow:null, placing:false, objs:[],
  src(){ return $('#mapSrc').value; },
  focusKey:null,
  // Symbol size in pixels: the Size slider, scaled by zoom (zoom 11 = as set), never below 12.
  sz(){
    const base = +$('#mapSize').value || 24, k = (+$('#mapScale').value || 0)/100, zm = this.map ? this.map.getZoom() : 11;
    return Math.round(Math.max(12, Math.min(64, base * Math.pow(2, (zm - 11) * k * 0.5))));
  },
  lab(text, z){ const f = Math.max(10, Math.min(14, Math.round(z*0.48))); return `<span class="lab" style="left:${z+2}px;top:${Math.round((z-f-4)/2)}px;font-size:${f}px">${text}</span>`; },
  // Stations and objects go in a cluster group when grouping is on; aircraft, ships and your own objects never do.
  cluster:null,
  makeCluster(){
    if (!this.map) return;
    const on = $('#mapCluster').checked && L.markerClusterGroup;
    const old = this.cluster;
    this.cluster = on ? L.markerClusterGroup({showCoverageOnHover:false, maxClusterRadius:45, disableClusteringAtZoom:13, spiderfyOnMaxZoom:true}) : L.layerGroup();
    this.cluster.addTo(this.map);
    if (old) { Object.entries(this.marks).forEach(([k, m]) => { if (!/^(ac|sh|dr):/.test(k)) { old.removeLayer(m); this.cluster.addLayer(m); } }); this.map.removeLayer(old); }
  },
  layerFor(key){ return /^(ac|sh|dr):/.test(key) || !this.cluster ? this.map : this.cluster; },
  // Repeater towers closer than about one symbol on screen are drawn as one tower, until you zoom in.
  towerGroups(){
    if (!this.map) return;
    if (!this.tgLayer) { this.tgLayer = L.layerGroup().addTo(this.map); this.map.on('zoomend', () => this.towerGroups()); }
    const z = this.map.getZoom(), px = Math.max(16, this.sz()), towers = Object.values(this.ents).filter(e => symKey(e) === '/r' && e.lat != null && !e.dead && !e.stale && !(e.obj && this.directOf(e)) && ($('#mapAprs').checked || e.key === this.focusKey) && !e.layer && !ARAD.view && (!this.focusKey || e.key === this.focusKey));   // Focus, and the APRS objects switch shows only the focused station: no tower groups
    const pts = towers.map(e => ({e, p:this.map.project([e.lat, e.lon], z)})), groups = [], used = new Set();
    pts.forEach(a => { if (used.has(a.e.key)) return; const g = [a]; used.add(a.e.key); pts.forEach(b => { if (!used.has(b.e.key) && a.p.distanceTo(b.p) < px) { g.push(b); used.add(b.e.key); } }); groups.push(g); });
    const want = new Set();
    groups.forEach(g => { const on = g.length > 1; g.forEach(x => { const was = !!x.e._tg; x.e._tg = on; if (on) want.add(x.e.key); if (was !== on) this.draw(x.e); }); });
    this.tgLayer.clearLayers();
    groups.filter(g => g.length > 1).forEach(g => {
      const lat = g.reduce((s, x) => s + x.e.lat, 0) / g.length, lon = g.reduce((s, x) => s + x.e.lon, 0) / g.length, zz = this.sz();
      const key = 'tg:' + g.map(x => x.e.key).sort().join(','), stand = {key, lat, lon};
      const html = towerSvg(stand, zz);
      const m = L.marker([lat, lon], {icon:L.divIcon({className:'aprs tgroup', html, iconSize:[zz, zz], iconAnchor:[zz/2, zz/2], popupAnchor:[0, -zz/2+2]}), zIndexOffset:500});
      m.bindPopup(`<div class="pp"><div class="pp-h"><span class="pp-i"><svg viewBox="0 0 24 24" width="30" height="30">${TOWER.body}</svg></span><div class="pp-hd"><div class="pp-t">${g.length} repeaters here</div><div class="pp-s">Zoom in to see them separately</div></div></div><div class="pp-a">`
        + g.map(x => `<a href="#" class="pp-b" data-tgopen="${esc(x.e.key)}">${esc(x.e.label)}</a>`).join('') + `</div></div>`);
      this.tgLayer.addLayer(m);
    });
  },
  unmark(key){ const m = this.marks[key]; if (!m) return; EVT.ring(key, null); const lay = this.layerFor(key); if (lay === this.map) m.remove(); else lay.removeLayer(m); delete this.marks[key]; },
  // Show a marker (opening clusters as needed), then run fn.
  reveal(m, fn){ if (this.cluster && this.cluster.zoomToShowLayer && this.cluster.hasLayer(m)) this.cluster.zoomToShowLayer(m, fn); else if (fn) fn(); },
  setFocus(key){
    this.focusKey = this.focusKey === key ? null : key;
    const e = this.ents[key] || (key.startsWith('obj:') && { label:key.slice(4) });
    $('#mapFocusBar').style.display = this.focusKey ? '' : 'none';
    $('#mapFocusName').textContent = e ? e.label : key;
    if (this.map) this.map.closePopup();
    this.redrawAll(); this.towerGroups(); try { WXKEY.update(); } catch(e){ QUIET(e); }
    if (this.focusKey) { const m = this.marks[key] || this.objMarks[key.slice(4)]; if (m) this.map.setView(m.getLatLng(), Math.max(this.map.getZoom(), 12)); }
  },
  load(){
    if (window.L) return Promise.resolve();
    const add = src => new Promise((res, rej) => { const s = document.createElement('script'); s.src = src+'?t='+TOKEN; s.onload = res; s.onerror = rej; document.head.appendChild(s); });
    return this.loading || (this.loading = add('/leaflet.js').then(oneLevelWheel).then(() => add('/mc.js').catch(() => {})));
  },
  async show(){
    try { await this.load(); } catch(e){ $('#mapNote').textContent = 'The map component didn\'t load.'; return; }
    if (!this.map) {
      this.map = L.map('mapBox', {worldCopyJump:true, maxZoom:18}).setView(MY.lat!=null ? [MY.lat, MY.lon] : [47.6, -122.5], MY.lat!=null ? 9 : 7);
      { const c = this.map.getContainer(), f = c.focus.bind(c); c.focus = () => f({preventScroll:true}); }   // a press on the map mustn't scroll the page under the pointer, or the click is lost
      this.applyView();
      this.makeCluster();
      const tiles = this.tiles = tileRetry(L.tileLayer('/tile/{z}/{x}/{y}.png?t='+TOKEN, {maxZoom:18, attribution:'© OpenStreetMap contributors'})).addTo(this.map);
      this.base = tiles; tiles.setOpacity((+$('#mapFade').value||100)/100);
      // Add object in the map's upper right, also when the controls are hidden or in full screen.
      const AddC = L.Control.extend({onAdd(){ const b = L.DomUtil.create('button','mapctl-btn primary'); b.type='button'; b.textContent='Add object'; b.title='Place a new APRS object on the map'; L.DomEvent.disableClickPropagation(b); L.DomEvent.on(b,'click',ev => { L.DomEvent.stop(ev); $('#mapAddObj').click(); }); L.DomEvent.disableClickPropagation(b); return b; }});
      new AddC({position:'topright'}).addTo(this.map);
      const DrawC = L.Control.extend({onAdd(){ const b = L.DomUtil.create('button','mapctl-btn'); b.type='button'; b.id='mapDrawBtn'; b.textContent='Draw'; b.title='Draw an area, line or route as an APRS object'; L.DomEvent.disableClickPropagation(b); L.DomEvent.on(b,'click',ev => { L.DomEvent.stop(ev); DRAWTOOL.toggle(); }); return b; }});
      new DrawC({position:'topright'}).addTo(this.map);
      // A small full screen button under the zoom buttons: fills the screen with just the map.
      { const c = document.createElement('button'); c.type = 'button'; c.className = 'clocks'; c.id = 'mapClock'; c.hidden = true; c.setAttribute('aria-haspopup', 'dialog'); c.setAttribute('aria-controls', 'clockMenu'); c.setAttribute('aria-expanded', 'false');
        $('#mapBox').appendChild(c); L.DomEvent.disableClickPropagation(c); c.onclick = () => CLOCK.click(c); CLOCK.tick(); }
      const FullC = L.Control.extend({onAdd(){ const w = L.DomUtil.create('div','leaflet-bar mapfull-ctl'), a = L.DomUtil.create('a','',w); a.href='#'; a.setAttribute('role','button'); a.id='mapFullCtl'; a.title='Full screen map (Esc to exit)'; a.setAttribute('aria-label', a.title); a.innerHTML = FULL_ICON.on; L.DomEvent.on(a,'click',ev => { L.DomEvent.stop(ev); if (document.fullscreenElement) document.exitFullscreen(); else $('#mapBox').requestFullscreen().catch(() => toast('Full screen isn\'t available here.', true)); }); L.DomEvent.disableClickPropagation(w); return w; }});
      new FullC({position:'topleft'}).addTo(this.map);
      { const a = L.DomUtil.create('a', '', document.querySelector('.mapfull-ctl')); a.href = '#'; a.setAttribute('role', 'button'); a.id = 'mapWinCtl'; a.innerHTML = FULL_ICON.win; L.DomEvent.on(a, 'click', ev => { L.DomEvent.stop(ev); FULLWIN.set(!FULLWIN.on); }); FULLWIN.label(); }
      if (FULLWIN.saved()) setTimeout(() => FULLWIN.set(true), 0);
      try { GEO.ctl(); } catch(e){ QUIET(e); }
      this.map.on('moveend', () => { PACK.look(); clearTimeout(this.wxt); this.wxt = setTimeout(() => { WX.alerts(); }, 800); });
      setTimeout(() => { WX.apply(); try { MLIST.init(); } catch(err){ QUIET(err); } try { WXLIST.init(); } catch(err){ console.error(err); } try { ADDR.init(); } catch(err){ console.error(err); } }, 0);
      let errs = 0; tiles.on('tileerror', () => { if (++errs === 3) this.note('Map tiles aren\'t loading. Check the internet connection. Stations still plot on a blank map.'); });
      this.map.on('click', e => { if (DRAWTOOL.active) { DRAWTOOL.click(e.latlng); return; } if (this.placing) { this.placing = false; $('#mapBox').classList.remove('placing'); this.note(''); OBJ.open(null, e.latlng.lat, e.latlng.lng); } });
      this.map.on('zoomend', () => { if (+$('#mapScale').value > 0) { clearTimeout(this.zt); this.zt = setTimeout(() => this.redrawAll(), 60); } });
      this.map.on('dragstart', () => { if (this.follow && $('#mapCenter').checked) { $('#mapCenter').checked = false; saveMapPrefs(); } });
      Object.values(this.ents).forEach(e => this.draw(e));
      this.mine(); this.drawObjs();
      if (Object.keys(this.marks).length) this.fit();
    }
    setTimeout(() => this.map.invalidateSize(), 50);
  },
  note(t){ const n = ISF.noteText(), quiet = /receiving from|connecting/.test(n); $('#mapIsNote').textContent = n; $('#mapNote').textContent = t || (quiet ? '' : n); },   // all's well: only in the panel
  applyView(){
    NAMES.apply();
    $('#mapBox').classList.toggle('dark', $('#mapDark').checked); try { if (WX.names) WX.applyNames(); } catch(e){ QUIET(e); }
    $('#mapBox').classList.toggle('aclights', $('#mapLights').checked);
    $('#mapBox').style.setProperty('--acb', +$('#mapAcLightBr').value/100); $('#mapBox').style.setProperty('--apb', +$('#mapApLightBr').value/100);
    $('#mapBox').classList.toggle('acnav', $('#mapAcNav').checked); $('#mapBox').classList.toggle('contrails', $('#mapContrails').checked); $('#mapBox').classList.toggle('shnav', $('#mapNavLights').checked);
    $('#acKeyBox').style.display = $('#mapAc').checked ? '' : 'none';
    $('#shKeyBox').style.display = $('#mapShips').checked ? '' : 'none';
    $('section[data-page="map"]').classList.toggle('ctlhidden', !!MAP.ctlHidden);
    if (this.map) {
      // One button on the map, in the same spot, that hides and shows the controls.
      if (!this.ctlBtn) { const C = L.Control.extend({onAdd(){ const b = L.DomUtil.create('button','mapctl-btn'); b.type='button'; b.id='mapCtlToggle'; L.DomEvent.disableClickPropagation(b); L.DomEvent.on(b,'click',ev => { L.DomEvent.stop(ev); setCtlHidden(!MAP.ctlHidden); }); b.setAttribute('aria-controls','layers'); return b; }}); this.ctlBtn = new C({position:'topright'}).addTo(this.map); }
      const tb = this.ctlBtn.getContainer(); tb.textContent = 'Layers'; tb.title = 'What the map shows, and how (L)'; tb.setAttribute('aria-expanded', String(!MAP.ctlHidden)); LAYERS.init(); LAYERS.sync();
      setTimeout(() => this.map.invalidateSize(), 50); }
  },
  // Record a position. key: callsign, or "obj:NAME" for objects and items. from: 'rf' or 'is'.
  regroupSoon(){ clearTimeout(this.tgT); this.tgT = setTimeout(() => this.towerGroups(), 300); },
  upd(key, d, from){
    let e = this.ents[key];
    if (e && d.ts && e.last && d.ts < e.last && e.last < Date.now() + 2000) {   // later than now: the clock was set back since
      e[from] = true; if (from === 'rf') { e.heard = e.heard || {}; e.heard[d.via || ''] = Math.max(e.heard[d.via || ''] || 0, d.ts); } return; }
    const isNew = !e;
    if (!e) e = this.ents[key] = {key, label:d.label, track:[], rf:false, is:false};
    if (d.layer) e.layer = d.layer;   // 3.66.0: heard by a radio on another frequency, on its own map
    e[from] = true; if (from === 'is') e.isVia = d.isVia || '';
    if (from === 'rf') { e.heard = e.heard || {}; e.heard[d.via || ''] = d.ts || Date.now(); }   // '' = this station's radio; otherwise the linked station that heard it
    Object.assign(e, {label:d.label, lat:d.lat, lon:d.lon, symT:d.symT||e.symT, symC:d.symC||e.symC, comment:d.comment!=null?d.comment:e.comment,
      kind:d.kind||e.kind, by:d.by||e.by, obj:!!d.obj, dead:!!d.kill, last:d.ts||Date.now(), level:d.level!=null?d.level:e.level, speed:d.speed, course:d.course, wx:d.wx||e.wx, emerg:!!d.emerg, approx:!!d.approx, near:d.near||null});
    e.area = d.area || null; e.ml = d.ml || null;
    e.lastSrc = from === 'rf' ? (d.via && d.via !== '?' ? d.via : d.via === '?' ? 'Linked station' : 'Radio') : from === 'is' ? 'APRS-IS' : from;
    if (symKey(e) === '/r') this.regroupSoon();
    const t = e.track, p = t[t.length-1];
    if (d.approx) t.length = 0;
    else if (!p || distKm(p[0], p[1], d.lat, d.lon) > 0.02) { t.push([d.lat, d.lon, e.last]); if (t.length > 1000) t.shift(); }
    if (!this.map) return;
    const wasShown = !!this.marks[key];
    this.draw(e);
    if (this.follow === key) this.trackInfo();
    if (isNew && !wasShown && this.marks[key] && $('#mapFollow').checked && !DEMO.playing && $('section[data-page="map"]').classList.contains('on') && !this.follow) this.fitSoon();
  },
  fitSoon(){ clearTimeout(this.fitT); this.fitT = setTimeout(() => this.fit(), 400); },
  // An APRS object with the same name as an aircraft or ship we receive directly, close to it, is the same thing:
  // show only our own (fresher, more detailed) one. Rebuilt at most once a second.
  directIdx(){
    if (this._di && Date.now() - this._di.t < 1000) return this._di.m;
    const m = new Map(), norm = x => String(x||'').toUpperCase().replace(/[^A-Z0-9-]/g,'').slice(0, 9);
    Object.values(this.ents).forEach(x => { if (!(x.ac || x.ship) || x.lat==null || Date.now() - x.last > 180e3) return;
      (x.ac ? [x.label, x.n, x.hex] : [x.label, x.name, x.call, x.mmsi]).forEach(n => { n = norm(n); if (n) m.set(n, x); }); });
    this._di = {t:Date.now(), m}; return m;
  },
  directOf(e){
    if (!e.obj || e.lat==null) return null;
    const d = this.directIdx().get(String(e.label||'').toUpperCase().replace(/[^A-Z0-9-]/g,'').slice(0, 9));
    return d && distKm(d.lat, d.lon, e.lat, e.lon) < (d.ac ? 40 : 8) ? d : null;
  },
  visible(e){ if (this.focusKey && e.key !== this.focusKey) return false;
    if (this.focusKey !== e.key && !EVT.shows(e.key)) return false;   // 3.87.0: showing one event only
    if (typeof PLAY !== 'undefined' && PLAY.keys.has(e.key)) return false;   // being played back: the playback marker stands in for it
    if (this.onlyQ && this.focusKey !== e.key && !MLIST.matches(e, this.onlyQ)) return false;   // Show only matches
    if (e._tg && this.focusKey !== e.key) return false;   // a repeater tower drawn as part of a group
    if (e.obj && e.dead) return false;   // a killed object is gone; a new live report brings it back
    if (e.drone) return $('#mapDrones').checked;
    if (!e.ac && !e.ship && !e.aton && this.focusKey !== e.key && !ARAD.shows(e.layer || '')) return false;   // 3.66.0: another radio's map
    if (e.layer) return this.focusKey === e.key || !(MY.call && e.label === MY.call && !$('#mapMe').checked);
    if (!e.obj && !e.ac && !e.ship && !e.aton && !$('#mapMe').checked && this.focusKey !== e.key && MY.call && e.label === MY.call) return false;   // 3.63.0: My station off hides your own beacon coming back too
    if (!e.ac && !e.ship && !e.aton && this.focusKey !== e.key && !$('#mapAprs').checked) return false;   // all of APRS turned off on the map
    if (e.obj && this.focusKey !== e.key && this.directOf(e)) return false;
    if (e.obj && this.focusKey !== e.key && typeof ACS !== 'undefined' && ACS.list.some(x => x.name === e.label)) return false; /* your own aircraft or ship copy, while CommsUnit sends it */ if (e.ac) return $('#mapAc').checked && ACF.shows(e); if (e.ship) return $('#mapShips').checked; if (e.aton) return $('#mapAton').checked; if (OBJHIDE.has(e.obj ? e.by : e.key) && this.focusKey !== e.key) return false; const s = this.src(); return (s==='rf' && e.rf) || (s==='is' && e.is) || (s==='both' && (e.rf || e.is)); },
  icon(e){
    if (e.aton) {
      const r = ATON.icon(e, this.sz());
      const ic = L.divIcon({className:'aprs aton'+(this.follow===e.key?' followed':''), html:r.html, iconSize:[r.z,r.z], iconAnchor:[r.z/2,r.z/2], popupAnchor:[0,-r.z/2+2]});
      ic._lamp = r.ch; return ic;
    }
    if (e.drone) {
      const z = this.sz(), em = e.status === 'emergency';
      return L.divIcon({className:'aprs drone' + (e.lost ? ' lost' : '') + (em ? ' emg keeplab' : '') + (this.follow === e.key ? ' followed' : ''), html:droneSvg(z, e) + this.lab('<span class="nm">' + esc(e.label) + (em ? ' · emergency' : e.lost ? ' · signal lost' : '') + '</span>', z), iconSize:[z,z], iconAnchor:[z/2,z/2], popupAnchor:[0,-z/2+2]});
    }
    if (e.ship) {
      const c = shipColor(e), special = !!c.role, z = special ? Math.round(this.sz() * 1.5) : this.sz(), still = !(e.sog > 0.5);
      const v = SHIP_ICONS[shipKind(e, SHTAGS.of(e) || c.role)] || SHIP_ICONS.other;
      if (!still) e.lastDir = e.hdg!=null ? e.hdg : e.cog!=null ? e.cog : e.lastDir;
      const rot = e.hdg!=null ? e.hdg : !still && e.cog!=null ? e.cog : e.lastDir || 0;
      const svg = `<svg class="acico shico ${c.role}" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;transform:rotate(${rot}deg)">${v.b}${shipBar(v)}${shipLights(e, still, v)}</svg>`;
      const ring = c.role === 'hl' ? [1,2].map(i => `<span class="rolering ${c.role}${i===2?' r2':''}" style="width:${Math.round(z*1.5)}px;height:${Math.round(z*1.5)}px"></span>`).join('') : '';
      const stx = ACS.get('S:'+e.mmsi);
      return L.divIcon({className:'aprs ship'+(special && (e.status !== 5 || c.role === 'hl' || this.follow === e.key) ?' keeplab':'')+(stx?' hasband':'')+(this.follow===e.key?' followed':''), html:ring+svg+this.lab('<span class="nm">'+esc(e.label)+'</span>'+(stx ? '<span class="band tx" title="Being sent to APRS">APRS</span>' : ''), z), iconSize:[z,z], iconAnchor:[z/2,z/2], popupAnchor:[0,-z/2+2]});
    }
    if (e.ac) {
      const c = acColor(e), special = AC_SPECIAL.includes(c.role);
      const z = special ? Math.round(this.sz() * 1.5) : this.sz();
      // Each aircraft keeps its own place in the 1.5 s light cycle, tied to the clock, so redrawing the icon on every
      // position update carries the flashes on instead of restarting them (which made the red beacon double flash).
      const ph = -((Date.now() + parseInt(String(e.hex||'0').slice(-3), 16)) % 1500) + 'ms', an = `style="animation-delay:${ph}"`;
      const sh = AC_SHAPES[e.fam] || AC_SHAPES[e.kind] || AC_SHAPES.large, lp = sh.lights;
      const lights = acLights(lp, an);
      // Landing lights, by what the aircraft is doing: off above 10,000 ft; on below it; brightest with wig-wag wing
      // lights on final (descending below 2,500 ft); a short taxi light when moving on the ground; helicopters on
      // below 1,000 ft under 60 kt. Needs altitude, and uses vertical rate and on-ground when the feed sends them.
      const ll = (() => {
        if (/^(drone|glider|balloon)$/.test(e.fam || e.kind || '')) return ['', ''];
        const m = /^M([\d.]+) ([\d.]+)/.exec(sh.d), nx = 12, ny = e.fam === 'h47' ? 2 : m && +m[1] === 12 ? +m[2] : 2;
        const heli = sh.radial || e.kind === 'heli', gnd = e.gnd === true || (e.gnd == null && e.alt === 0);
        // Always the full night look, day or night.
        const k = 1;
        const beam = (len, spread, op) => { len *= k; spread *= k; op = op * k + .1; const id = 'llg' + String(e.hex||'').replace(/\W/g,'') + Math.round(len*10);
          return `<defs><linearGradient id="${id}" x1="0" y1="1" x2="0" y2="0"><stop offset="0" stop-color="#FFF7D6" stop-opacity="${op}"/><stop offset=".4" stop-color="#FFF7D6" stop-opacity="${op*.35}"/><stop offset="1" stop-color="#FFF7D6" stop-opacity="0"/></linearGradient></defs><path d="M${nx-.6} ${ny+.6}L${nx-spread} ${ny-len}L${nx+spread} ${ny-len}L${nx+.6} ${ny+.6}z" fill="url(#${id})"/>`; };
        const dot = (x, y, r) => `<g><circle cx="${x}" cy="${y}" r="${r*3.2}" fill="#FFF7D6" opacity="${.35*k}"/><circle cx="${x}" cy="${y}" r="${r*1.8}" fill="#FFF7D6" opacity="${.6*k}"/><circle cx="${x}" cy="${y}" r="${r}" fill="#fff"/></g>`;
        if (gnd) return (e.speed||0) >= 3 && !heli ? [`<g class="lt ll">${beam(7, 2.4, .7)}</g>`, `<g class="lt ll">${dot(nx, ny + .6, .7)}</g>`] : ['', ''];
        if (e.alt == null || e.alt >= 10000) return ['', ''];
        if (heli) return e.alt < 1000 && (e.speed == null || e.speed < 60) ? [`<g class="lt ll">${beam(12, 3.6, .85)}</g>`, `<g class="lt ll">${dot(nx, ny + 1.4, .8)}</g>`] : ['', ''];
        const wy = AC_WINGLT[e.fam] || AC_WINGLT[e.kind] || 9.5, one = /^(small|smalllo|pc12)$/.test(AC_SHAPES[e.fam] ? e.fam : e.kind), wx = one ? 3.4 : 1.6, ph = (Date.now() % 1000);
        const w = (side) => `<g class="ww" style="animation-delay:${-((ph + (side ? 500 : 0)) % 1000)}ms">${dot(12 + (side ? wx : -wx), wy, one ? .8 : 1.2)}</g>`;
        if (e.alt < 2500 && e.vr != null && e.vr <= -300) return [`<g class="lt ll">${beam(16, 4.2, .9)}</g>`, `<g class="lt ll">${dot(nx, ny + .6, .9)}${w(0)}${w(1)}</g>`];
        return [`<g class="lt ll">${beam(13, 3.6, .85)}</g>`, `<g class="lt ll">${dot(nx, ny + .6, one ? .65 : .8)}${dot(12 - wx, wy, one ? .5 : .8)}${dot(12 + wx, wy, one ? .5 : .8)}</g>`];
      })();
      // Rotors keep spinning (each about its own hub; tandem and tiltrotor pairs turn opposite ways).
      // Helicopters: as many blades as the real type has (from the built-in table), no ring. Tiltrotor and drone keep the disc.
      const nb = sh.radial ? (e.bl || sh.blades || 2) : 0;
      const rotor = (sh.rotors||[]).map(([cx, cy, r, rev]) => { if (nb) { const w = nb >= 6 || r < 8 ? 1 : 1.2;
          const bl = Array.from({length:nb}, (_, i) => `<path transform="rotate(${(360*i/nb).toFixed(1)} ${cx} ${cy})" d="M${cx-w/2} ${cy}v${-r}h${w}v${r}z"/>`).join('');
          return `<g class="rotor"><g class="blade${rev ? ' rev' : ''}" style="transform-origin:${cx}px ${cy}px" fill="${c.fill}" fill-opacity=".8">${bl}</g></g>`; }
        const w = r < 5 ? .8 : 1.1, a = `M${cx-r+.4} ${cy-w/2}h${2*r-.8}v${w}h${-(2*r-.8)}z`, b = `M${cx-w/2} ${cy-r+.4}h${w}v${2*r-.8}h${-w}z`;
        return `<g class="rotor"><circle cx="${cx}" cy="${cy}" r="${r}" fill="none" stroke="${c.fill}" stroke-opacity=".45" stroke-width=".7"/><path class="blade${rev ? ' rev' : ''}" style="transform-origin:${cx}px ${cy}px" d="${a}${b}" fill="${c.fill}" fill-opacity=".7"/></g>`; }).join('');
      const svg = `<svg class="acico ${c.role} k-${e.fam||e.kind||'large'}" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;transform:rotate(${sh.turn ? (e.course||0) : 0}deg)">${acContrail(e)}${ll[0]}${rotor}<path d="${sh.d}" fill="${c.fill}" stroke="${c.stroke}" stroke-width="1"/>${ll[1]}${lights}</svg>`;
      // Rings only for aircraft you highlight and emergencies; other tags show by their color.
      const ring = c.role === 'hl' || c.role === 'emg' ? [1,2].map(i => `<span class="rolering ${c.role}${i===2?' r2':''}" style="width:${Math.round(z*1.5)}px;height:${Math.round(z*1.5)}px"></span>`).join('') : '';
      return L.divIcon({className:'aprs ac'+(special?' keeplab':'')+(acEmerg(e)||ACS.get(e.hex)?' hasband':'')+(this.follow===e.key?' followed':''), html:ring+svg+this.lab('<span class="nm">'+esc(e.label)+(e.alt!=null?' '+fmtAlt(e.alt):'')+'</span>'+(acEmerg(e) ? `<span class="band sq" title="${esc(acEmerg(e).text)}">${esc(acEmerg(e).code || 'EMERG')}</span>` : '')+(ACS.get(e.hex) ? '<span class="band tx" title="Being sent to APRS">APRS</span>' : ''), z), iconSize:[z,z], iconAnchor:[z/2,z/2], popupAnchor:[0,-z/2+2]});
    }
    const cls = 'aprs' + (e.approx?' approx':'') + (e.obj?' obj':'') + (e.dead?' dead':'') + (!e.rf?' is':'') + (this.follow===e.key?' followed':'') + (e.stale?' stale':'');
    const z = this.sz(), vk = VEH_SYM[symKey(e)], vv = vk && VEH[vk];
    const apf = APAC_SYM[symKey(e)];
    const symh = this.symPic(e, z);
    // 3.85.0: a weather station at your own place is drawn just below your station, not on top of it. Its position doesn't change.
    const dn = e.wx && MY.lat != null && $('#mapMe').checked && Math.abs(e.lat - MY.lat) < 2e-4 && Math.abs(e.lon - MY.lon) < 3e-4 ? z + 8 : 0;
    return L.divIcon({className:cls + (dn ? ' beside' : '') + (vv ? ' veh' : '') + (apf ? ' apac' : '') + (e.wx && $('#mapWxLab').checked ? ' keeplab' : ''), html:symh+this.lab(esc(TACT.label(e)) + (e.wx && $('#mapWxLab').checked ? `<span class="wxl">${esc(wxLabel(e.wx))}</span>` : ''), z), iconSize:[z,z], iconAnchor:[z/2,z/2 - dn], popupAnchor:[0,dn - z/2 + 2]});
  },
  // The picture for a symbol: painted vehicles, aircraft and repeater towers where we have them, else the APRS symbol.
  // Used for everything on the map, including our own objects.
  // 3.66.0: a ring in its radio's color around a station from another APRS radio (its label's underline has the same color)
  layRing(l, z){ return l ? `<span class="layring" style="--c:${ARAD.color(l)};width:${z + 10}px;height:${z + 10}px"></span>` : ''; },
  layLab(l, h){ return l ? h.replace('class="lab" style="', `class="lab" style="margin-left:6px;border-bottom:2px solid ${ARAD.color(l)};`) : h; },
  symPic(e, z){
    const vk = VEH_SYM[symKey(e)], vv = vk && VEH[vk], apf = APAC_SYM[symKey(e)];
    return vv ? vehSvg(e, vv, z) : apf ? apAcSvg(e, apf, z) : symKey(e) === '/r' ? towerSvg(e, z) : customSym(e, z) || symHtml(symOf(e)[0], symOf(e)[1], z).replace(/<\/span>$/, bldGlow(e, z) + '</span>');
  },
  draw(e){
    if (!this.map) return;
    if (e.drone) DRONES.pilot(e);
    if (TRINGS.on[e.key] != null) TRINGS.update(e);
    let m = this.marks[e.key];
    if (!this.visible(e) || e.lat==null) { if (m) this.unmark(e.key); this.drawTrack(e); return; }
    const ic = this.icon(e);
    if (!m) { m = this.marks[e.key] = L.marker([e.lat,e.lon], {icon:ic, riseOnHover:true, draggable:LNKOBJ.can(e)}); m.on('dragstart', () => { m._held = true; }); m.on('dragend', () => LNKOBJ.ask(this.ents[e.key], m)); { const k = e.key; m.on('mouseover', () => OVL.hover(k)); m.on('mouseout', () => OVL.leave()); } m._lamp = ic._lamp; if (e.aton) m.on('add', () => { const el = m.getElement(); if (el && m._lamp) LAMPS.add(el.querySelector('.lamp'), m._lamp, e.key); }); this.layerFor(e.key).addLayer(m); m.bindPopup(''); m.on('popupopen', () => { m.setPopupContent(this.popup(this.ents[e.key])); const x = this.ents[e.key]; if (x && (x.obj || x.ac || x.ship)) TOAPRS.open(e.key); }); }
    else {
      if (!m._held) m.setLatLng([e.lat,e.lon]); m._lamp = ic._lamp;
      if (e.obj) { const can = LNKOBJ.can(e); if (!!m.options.draggable !== can) { m.options.draggable = can; if (m.dragging) can ? m.dragging.enable() : m.dragging.disable(); } }
      // Same picture as before (ignoring animation timing and generated ids): leave the icon alone so animations don't restart.
      const sig = ic.options.className + '|' + String(ic.options.html||'').replace(/animation-delay:[^;"]*;?/g, '').replace(/\b(vb\d+(_\d+)?|llg\w+)/g, '');
      if (m._sig !== sig) { m.setIcon(ic); m._sig = sig; if (e.aton && m._lamp) { const el = m.getElement(); if (el) LAMPS.add(el.querySelector('.lamp'), m._lamp, e.key); } }   // 3.44.1: a redrawn aid keeps flashing
    }
    if (e.aton && ic._lamp) { const el = m.getElement(); if (el) LAMPS.add(el.querySelector('.lamp'), ic._lamp, e.key); }
    const top = (e.ac && AC_SPECIAL.includes(acColor(e).role)) || (e.ship && !!shipColor(e).role);
    m.setZIndexOffset(e.drone ? 8500 : e.ac ? (acEmerg(e) ? 9000 : top ? 8000 : 7000) : top ? 2000 : 0);   // aircraft above ships and stations
    if (EVT.things[EVT.norm(e.key)] && !(e.obj && this.objMarks[e.label])) EVT.ring(e.key, this.map.hasLayer(m) ? m : null);
    this.drawTrack(e);
    if (this.follow === e.key && $('#mapCenter').checked) this.map.panTo([e.lat,e.lon]);
  },
  tracked:(() => { try { return new Set(JSON.parse(localStorage.getItem('dws.tracked') || '[]')); } catch(e){ return new Set(); } })(),
  saveTracked(){ try { localStorage.setItem('dws.tracked', JSON.stringify([...this.tracked])); } catch(e){ QUIET(e); } $('#mapClearTracks').disabled = !this.tracked.size; },
  toggleTrack(key){
    if (this.tracked.has(key)) this.tracked.delete(key); else this.tracked.add(key);
    this.saveTracked(); const e = this.ents[key]; if (e) this.drawTrack(e);
    return this.tracked.has(key);
  },
  clearTracks(){ const keys = [...this.tracked]; this.tracked.clear(); this.saveTracked(); keys.forEach(k => { const e = this.ents[k]; if (e) this.drawTrack(e); }); },
  drawTrack(e){
    let ln = this.lines[e.key];
    // Lines only for what you've asked to track, plus the one you're following.
    const show = this.visible(e) && e.track.length > 1 && (this.follow === e.key || this.tracked.has(e.key));
    if (!show) { if (ln) { ln.remove(); delete this.lines[e.key]; } return; }
    const pts = e.track.map(p => [p[0], p[1]]), hi = this.follow === e.key;
    const style = hi ? {color:'#69BE28', weight:4, opacity:.95} : {color:'#62C6D3', weight:2.5, opacity:.85};
    if (!ln) ln = this.lines[e.key] = L.polyline(pts, style).addTo(this.map); else { ln.setLatLngs(pts); ln.setStyle(style); }
  },
  redrawAll(){ let bad = 0; Object.values(this.ents).forEach(e => { try { this.draw(e); } catch(x){ if (!bad++) console.warn('Map: could not draw ' + e.key + ': ' + x.message); } }); this.drawObjs(); this.mine(); },   // one bad entity mustn't stop the rest
  // Info window: header (symbol, name, subtitle), a grid of facts, a muted line, then action buttons.
  popup(e){
    const dist = MY.lat!=null && e.lat!=null ? fmtDist(distKm(MY.lat,MY.lon,e.lat,e.lon))+' '+compass(bearing(MY.lat,MY.lon,e.lat,e.lon)) : '';
    const row = (k, v) => v!=null && v!=='' ? `<dt>${k}</dt><dd>${v}</dd>` : '';
    const btn = (attr, text) => `<a href="#" class="pp-b" ${attr}>${text}</a>`;
    const common = btn(`data-follow="${esc(e.key)}"`, this.follow===e.key?'Stop following':'Follow') + btn(`data-focus="${esc(e.key)}"`, this.focusKey===e.key?'Show all':'Focus')
      + btn(`data-track="${esc(e.key)}" role="button" aria-pressed="${this.tracked.has(e.key)}"`, this.tracked.has(e.key)?'Hide track':'Show track')
      + (e.layer ? '' : btn(`data-hist="${esc(e.key)}" title="Play back where it went and what changed"`, PLAY.keys.has(e.key) ? 'In playback' : 'History'))
      + (e.ac || e.ship || e.drone ? '' : btn(`data-hlk="${esc(e.key)}" title="Yellow rings on this map and every linked map"`, HL.has(e.key) ? 'Remove highlight' : 'Highlight'));
    // 3.97.0 (mockup approved by Jamie): what matters on top, three buttons, then Events, Actions and Details, each rolled up
    const card = (icon, title, sub, badge, rows, muted, actions, o) => CARDS.html(e, {icon, title, sub, badge, rows, muted, actions, dist}, o || {});
    if (e.aton) return ATON.popup(e, row, card, common, dist);
    if (e.drone) return DRONES.popup(e, row, card, common, dist);
    if (e.ship) {
      const c = shipColor(e);
      const icon = `<svg viewBox="0 0 24 24" width="30" height="30" style="overflow:visible">${(SHIP_ICONS[shipKind(e, SHTAGS.of(e) || c.role)] || SHIP_ICONS.other).b}</svg>`;
      const moving = e.sog > 0.5;
      const rows = row('Status', e.status!=null && NAVSTAT[e.status] ? esc(NAVSTAT[e.status][0].toUpperCase()+NAVSTAT[e.status].slice(1)) : '')
        + row('Speed', e.sog!=null ? e.sog.toFixed(1)+' kn' : '') + row('Course', moving && e.cog!=null ? Math.round(e.cog)+'° '+compass(e.cog) : '')
        + row('Destination', e.dest ? esc(e.dest) : '') + row('Length', e.len ? e.len+' m' : '') + row('Distance', dist) + row('Callsign', e.call ? esc(e.call) : '') + row('MMSI', esc(e.mmsi));
      const stx = ACS.get('S:'+e.mmsi);
      const rows2 = rows + TAGWHO.ship(e, row) + (e.own || e.mk ? row('AIS says', esc(SHNAME.ais(e.aisName, e.aisType))) : '') + row('To APRS', TOAPRS.row(e, stx && stx.how === '' && stx.by ? '' : stx ? `As <b>${esc(stx.name)}</b> by ${{rf:'radio',is:'internet',both:'radio and internet'}[stx.how || stx.via]||'radio'}, ${ACS.rate(stx)}${stx.auto?' (automatic)':''}${stx.err ? ` <span class="pp-u">waiting: ${esc(stx.err)}</span>` : stx.lastSent ? ` <span class="pp-u">last sent ${fmtTime(stx.lastSent)}</span>` : ''}` : ''));
      return card(icon, esc(e.label===e.mmsi ? 'Unnamed vessel' : e.label), (e.mk ? 'Your type: ' : 'AIS type: ') + esc(shipTypeName(e)) + (c.role === 'cg' && !e.mk ? ' · ' + CG_KIND_NAMES[shipKind(e, SHTAGS.of(e) || c.role)] : ''), c.role && SHIP_BADGE[c.role] ? [SHIP_BADGE[c.role], c.role] : null,
        rows2, LH.html(e), common + btn(`data-acsend="S:${esc(e.mmsi)}"`, stx ? 'Stop sending to APRS' : 'Send to APRS') + btn(`data-shhl="${esc(e.mmsi)}"`, SHTAGS.of(e) === 'hl' || HL.has(e.key) ? 'Remove highlight' : 'Highlight') + btn(`data-tring="${esc(e.key)}"`, TRINGS.on[e.key] != null ? 'Hide time rings' : 'Time rings') + btn(`data-shname="${esc(e.mmsi)}"`, 'Name and type') + btn(`data-url="https://www.marinetraffic.com/en/ais/details/ships/mmsi:${esc(e.mmsi)}"`, 'MarineTraffic'),
        {say:moving ? e.sog.toFixed(1) + ' kn' + (e.cog != null ? ', heading ' + compass(e.cog) : '') : e.status != null && NAVSTAT[e.status] ? esc(NAVSTAT[e.status][0].toUpperCase() + NAVSTAT[e.status].slice(1)) : e.sog != null ? 'Not moving' : '', det:'AIS, tags, APRS'});
    }
    if (e.ac) {
      const c = acColor(e), al = acAirline(e), em = acEmerg(e), role = em ? (em.code ? em.code + ' ' : '') + em.text : {law:'Law enforcement', fire:'Firefighting', med:'Medical', mil:'Military', cg:'Coast Guard', hl:'Highlighted'}[e.role] || '', tx = ACS.get(e.hex);
      const icon = `<svg viewBox="0 0 24 24" width="26" height="26" style="transform:rotate(${e.course||0}deg)"><path d="M12 2c.8 0 1.3.7 1.3 1.6V9l7.7 4.4v2l-7.7-2.3v4.8l2.3 1.7V21L12 20.1 8.4 21v-1.4l2.3-1.7v-4.8L3 15.4v-2L10.7 9V3.6C10.7 2.7 11.2 2 12 2z" fill="${c.fill}" stroke="${c.stroke}" stroke-width="1"/></svg>`;
      const sub = al || (e.owner ? esc(titleCase(e.owner)) : /^N\d/.test(e.label||'') ? 'Private aircraft' : '');
      const spd = e.speed!=null ? (UNITS==='km' ? Math.round(e.speed*1.852)+' km/h' : Math.round(e.speed*1.151)+' mph') + ` <span class="pp-u">${e.speed} kn</span>` : '';
      const rows = row('Altitude', e.gnd === true ? 'On the ground' : e.alt!=null ? fmtAlt(e.alt) + (e.alt>=18000 ? ` <span class="pp-u">${e.alt.toLocaleString()} ft</span>` : '')
            + (e.vr != null && Math.abs(e.vr) >= 200 ? ` <span class="pp-u">${e.vr > 0 ? 'climbing' : 'descending'} ${Math.abs(e.vr).toLocaleString()} ft/min</span>` : e.vr != null ? ' <span class="pp-u">level</span>' : '') : '')
        + row('Speed', spd) + row('Heading', e.course!=null ? e.course+'° '+compass(e.course) : '') + row('Distance', dist)
        + row('Heard on', (e.bands||[]).length ? e.bands.map(b => b==='uat' ? '978 MHz UAT' : '1090 MHz').join(' and ') : e.rb ? 'Ground rebroadcast (TIS-B / ADS-R)' : '')
        + row(e.why === 'owner' ? 'Why ' + role.charAt(0).toLowerCase() + role.slice(1) : 'Marked by', !em && e.role && (e.role !== 'hl' || e.why === 'shared') && e.why ? {mine:'Your tag <a href="#" data-acuntag="' + esc(e.hex) + '">Remove</a>', shared:TAGWHO.ac(e), owner:'The owner is ' + (e.owner ? esc(titleCase(e.owner)) : 'one we know'), call:'Its callsign or address'}[e.why] || '' : '')
        + row('Airline', al && role ? esc(al) : '')
        + row('Squawk', e.sq ? esc(e.sq) + (SQ_MEAN[e.sq] ? ` <span class="pp-u">${SQ_MEAN[e.sq]}</span>` : '') : '')
        + row('Tail', e.n && e.n!==e.label ? esc(e.n) : '') + row('Aircraft', e.model ? esc(titleCase(e.model)) : '')
        + row('Type', e.t ? `<b>${esc(e.t)}</b>${e.tdesc ? ' ' + esc(titleCase(e.tdesc)) : ''}` + (AC_FAM_NAMES[e.fam] ? ` <span class="pp-u">${esc(AC_FAM_NAMES[e.fam])}${e.bl ? ', ' + e.bl + '-blade rotor' : ''}</span>` : '')
            : (AC_FAM_NAMES[e.fam] || AC_KIND_NAMES[e.kind]) ? (AC_FAM_NAMES[e.fam] || AC_KIND_NAMES[e.kind]) + (e.bl ? `, ${e.bl}-blade rotor` : '') + (e.cat ? ` <span class="pp-u">ADS-B category ${esc(e.cat)}</span>` : '') : '')
        + row('Owner', e.owner && sub !== esc(titleCase(e.owner)) ? esc(titleCase(e.owner)) : '') + row('ICAO', esc(e.hex.replace(/^~/,'')))
        + row('Also on APRS as', (() => { const o = Object.values(this.ents).filter(x => x.obj && this.directOf(x) === e).map(x => esc(x.label) + (x.by && x.by !== MY.call ? ' <span class="pp-u">from ' + esc(x.by) + '</span>' : '')); return o.join(', '); })())
        + row('To APRS', TOAPRS.row(e, tx && tx.how === '' && tx.by ? '' : tx ? `As <b>${esc(tx.name)}</b> by ${{rf:'radio',is:'internet',both:'radio and internet'}[tx.how || tx.via]||'radio'}, ${ACS.rate(tx)}${tx.auto?' (automatic)':''}${tx.err ? ` <span class="pp-u">waiting: ${esc(tx.err)}</span>` : tx.lastSent ? ` <span class="pp-u">last sent ${fmtTime(tx.lastSent)}</span>` : ''}` : ''));
      const hlOn = e.role === 'hl' || HL.has(e.key);
      const bandTag = (e.bands||[]).includes('uat') ? ' <span class="pp-band" title="Heard on 978 MHz UAT">978 UAT</span>' : e.rb ? ' <span class="pp-band rb" title="Only heard through a ground station rebroadcast">TIS-B</span>' : '';
      return card(icon, esc(e.label) + bandTag, sub, role ? [role, em ? 'emg' : e.role] : null, rows, LH.html(e),
        common + btn(`data-acsend="${esc(e.hex)}"`, tx ? 'Stop sending to APRS' : 'Send to APRS') + (e.hex ? btn(`data-achl="${esc(e.hex)}"`, hlOn ? 'Remove highlight' : 'Highlight') : '') + btn(`data-tring="${esc(e.key)}"`, TRINGS.on[e.key] != null ? 'Hide time rings' : 'Time rings')
        + btn(`data-url="https://globe.adsbexchange.com/?icao=${esc(e.hex.replace(/^~/,'').toLowerCase())}"`, 'ADS-B Exchange'),
        {say:[e.gnd === true ? 'On the ground' : e.alt != null ? fmtAlt(e.alt) + (e.vr != null && Math.abs(e.vr) >= 200 ? (e.vr > 0 ? ', climbing' : ', descending') : '') : '', e.speed != null ? (UNITS === 'km' ? Math.round(e.speed*1.852) + ' km/h' : Math.round(e.speed*1.151) + ' mph') : '', e.course != null ? 'heading ' + compass(e.course) : ''].filter(Boolean).join(', '), det:'Owner, type, squawk'});
    }
    const hb = e.heard ? Object.keys(e.heard).sort((a, b) => (a === '' ? -1 : b === '' ? 1 : a.localeCompare(b))).map(k => k === '' ? 'this station' : k) : [];
    const isTxt = e.isVia ? 'APRS-IS (through ' + esc(e.isVia) + ')' : 'APRS-IS';
    const src = hb.length && (hb.length > 1 || hb[0] !== 'this station') ? 'Heard by ' + esc(hb.join(', ')) + (e.is ? ', and ' + isTxt : '') : e.rf && e.is ? 'Radio and ' + isTxt : e.rf ? 'Heard on the radio' : 'From ' + isTxt;
    const call = e.obj ? e.by : e.label, lconn = e.layer ? ARAD.conn(e.layer) : '', fixed = e.layer && !lconn;   // fixed: only a linked station has a radio on that frequency
    const rows = (e.layer ? row('APRS radio', `<i class="laydot" style="--c:${ARAD.color(e.layer)}"></i> ${esc(ARAD.name(e.layer))}, ${esc(e.layer)} MHz`) : '') + row('Speed', e.speed ? (UNITS==='km' ? e.speed+' km/h' : Math.round(e.speed/1.609)+' mph') : '') + row('Heading', e.speed && e.course!=null ? e.course+'° '+compass(e.course) : '')
      + row('Location', e.approx ? 'Approximate: near ' + esc(e.near||'') + ', the first digipeater that heard it. It hasn\'t sent a position.' : '') + row('Distance', e.approx ? '' : dist) + row('Level', e.level!=null && e.rf ? e.level : '') + row('Positions', e.track.length > 1 ? e.track.length : '') + row('Sent by', e.obj ? esc(e.by||'') : '') + row('To APRS', TOAPRS.row(e)) + row('Drawing', e.area || e.ml ? esc(DRAW.describe(e)) : '');
    const sub = e.obj ? (e.dead ? 'Removed object' : e.kind || 'Object') : e.kind ? esc(e.kind) : '';
    const pic = symStill(e, 30);
    const ov = e.symT && e.symT !== '/' && e.symT !== '\\' ? e.symT : '', tbl = (e.symT||'/') === '/' ? '/' : '\\', sname = ((SYMNAMES[tbl] || {})[e.symC||''] || 'Unknown symbol').replace(/ \(overlay[^)]*\)$/, '');
    const symLine = `<span class="pp-sym">${symHtml(e.symT||'/', e.symC||'/', 16)} APRS symbol: ${esc(sname)} (${esc(tbl + (e.symC||''))}${ov ? ', overlay ' + esc(ov) : ''})</span>`;
    const tt = TACT.of(e);
    const face = {say:[e.pending ? '<span class="bad">' + esc(e.pending[0].toUpperCase() + e.pending.slice(1)) + ' sent to its station, not on the air yet</span>' : '', e.approx ? 'Approximate place: it hasn\'t sent a position' : '', e.speed ? (UNITS === 'km' ? e.speed + ' km/h' : Math.round(e.speed/1.609) + ' mph') + (e.course != null ? ', heading ' + compass(e.course) : '') : ''].filter(Boolean).join('<br>'), det:e.obj ? 'APRS, repeaters, symbol' : 'Path, level, symbol'}, more = rows + row('Symbol', symLine);
    const head = (tt ? esc(e.label) + ' · tactical name<br>' : '') + (sub || (e.obj ? 'Object' : 'Station')) + (e.obj && e.by ? ', sent by ' + esc(e.by) : '');
    if (e.wx) return card(pic, esc(tt ? tt.name : e.label), head, null, more, LH.html(e, src), common + btn(`data-tact="${esc(e.label)}"`, tt ? 'Change tactical name' : 'Tactical name'),
      Object.assign(face, {note:e.comment && !/^[\d.]{3}\/[\d.]{3}/.test(e.comment) ? esc(e.comment) : '', top:wxTiles(e)}));
    return card(pic, esc(tt ? tt.name : e.label), head, null, more, LH.html(e, src),
      common + btn(`data-tact="${esc(e.label)}"`, tt ? 'Change tactical name' : 'Tactical name') + (e.obj && !e.dead && !fixed && ownObj(e) ? btn(`data-objkill="${esc(e.key)}"`, 'Kill') : '') + (e.obj && !e.dead && !fixed && !OBJ.byName(e.label) && !ownObj(e) ? btn(`data-fedit="${esc(e.key)}" title="Change it everywhere"`, 'Edit') + btn(`data-fremove="${esc(e.key)}" title="Remove it from every map"`, 'Remove everywhere') : '') + (VEH[VEH_SYM[symKey(e)]]?.fl ? btn(`data-vflash="${esc(e.key)}" role="button" aria-pressed="${VFLASH.on(e)}"`, VFLASH.on(e) ? 'Stop flashing' : 'Flash lights') : '') + (call ? btn(`data-objhide="${esc(call)}"`, e.obj ? 'Hide '+esc(call)+' on map' : 'Hide on map') : '') + (!e.obj && call && !fixed ? btn(`data-msgto="${esc(call)}"`, 'Message') + btn(`data-ask="${esc(call)}"`, 'Ask…') : '') + btn(`data-url="https://aprs.fi/info/a/${encodeURIComponent(e.obj ? e.label : call||'')}"`, 'aprs.fi'), Object.assign(face, {note:e.comment ? esc(e.comment) : ''}));
  },
  setFollow(key){
    if (key !== this.follow && !this.ents[key]) return;
    const old = this.follow;
    this.follow = this.follow === key ? null : key;
    if (old && this.ents[old]) this.draw(this.ents[old]);
    if (this.follow && this.ents[this.follow]) { const e = this.ents[this.follow]; this.draw(e); if (e.track.length > 1 && !$('#mapCenter').checked) this.map.fitBounds(L.latLngBounds(e.track.map(p=>[p[0],p[1]])).pad(0.3), {maxZoom:14}); else this.map.setView([e.lat,e.lon], Math.max(this.map.getZoom(), 12)); }
    this.map.closePopup();
    $('#mapTrackBar').style.display = this.follow ? '' : 'none';
    this.trackInfo();
  },
  trackInfo(){
    const e = this.ents[this.follow]; if (!e) return;
    $('#mapTrackCall').textContent = e.label;
    $('#mapTrackInfo').textContent = '(' + e.track.length + (e.track.length===1?' position':' positions') + ', last ' + fmtTime(e.last) + (e.speed ? ', ' + (e.ac || e.drone ? (UNITS==='km' ? Math.round(e.speed*1.852)+' km/h' : Math.round(e.speed*1.151)+' mph') : UNITS==='km' ? e.speed+' km/h' : Math.round(e.speed/1.609)+' mph') : '') + ((e.ac || e.drone) && e.alt!=null ? ', '+fmtAlt(e.alt) : '') + ')';
  },
  // Your own station: a dot that follows the Size and Zoom scaling sliders; its label can be hidden.
  mine(){
    if (!this.map) return;
    if (MY.lat==null || !$('#mapMe').checked) { if (this.me) { this.map.removeLayer(this.me); this.me = null; } return; }
    const z = this.sz(), d = Math.max(10, Math.round(z * 0.75)), bw = Math.max(2, Math.round(d / 7));
    const html = `<span class="medot" style="width:${d}px;height:${d}px;border-width:${bw}px"></span>` + ($('#mapMyLabel').checked ? this.lab(esc(MY.call || 'My station'), z) : '');
    const icon = L.divIcon({className:'aprs me', html, iconSize:[z,z], iconAnchor:[z/2,z/2]});
    if (this.me) { this.me.setLatLng([MY.lat,MY.lon]); this.me.setIcon(icon); }
    else this.me = L.marker([MY.lat,MY.lon], {icon, zIndexOffset:1500, keyboard:false, title:(MY.call||'My station')+' (your station)'}).addTo(this.map);
  },
  // Objects this CommsUnit sends: draggable, drawn even before they've been heard back.
  objMarks:{},
  drawObjs(){
    if (!this.map) return;
    const shown = this.objs.filter(o => !this.onlyQ || String(o.name + ' ' + (o.comment || '')).toUpperCase().includes(this.onlyQ));
    try { DRAW.syncOwn(shown.filter(o => !(typeof PLAY !== 'undefined' && PLAY.keys.has('obj:' + o.name)) && (this.focusKey ? this.focusKey === 'obj:' + o.name : ARAD.shows(ARAD.viaLayer(o.via)) && (ARAD.viaLayer(o.via) || $('#mapAprs').checked)))); } catch(x){ console.error(x); }
    const names = new Set(shown.map(o => o.name));
    Object.keys(this.objMarks).forEach(n => { if (!names.has(n)) { this.objMarks[n].remove(); delete this.objMarks[n]; } });
    shown.forEach(o => {
      const z = this.sz(), lay = ARAD.viaLayer(o.via);
      const oe = {key:'mine:' + o.name, name:o.name, label:o.name, lat:+o.lat, lon:+o.lon, symT:o.sym[0], symC:o.sym[1], obj:true, rf:true, comment:o.comment || ''};
      const vk = VEH_SYM[symKey(oe)], apf = APAC_SYM[symKey(oe)];
      const icon = L.divIcon({className:'aprs obj mine' + (vk && VEH[vk] ? ' veh' : '') + (apf ? ' apac' : ''), html:this.layRing(lay, z)+this.symPic(oe, z)+this.layLab(lay, this.lab(esc(o.name), z)), iconSize:[z,z], iconAnchor:[z/2,z/2], popupAnchor:[0,-z/2+2]});
      const sig = icon.options.className + '|' + String(icon.options.html||'').replace(/animation-delay:[^;"]*;?/g, '').replace(/\b(vb\d+(_\d+)?|llg\w+)/g, '');
      const hidden = (this.focusKey && this.focusKey !== 'obj:'+o.name) || (!this.focusKey && !EVT.shows('obj:' + o.name)) || (!this.focusKey && !(ARAD.shows(lay) && (lay || $('#mapAprs').checked))) || (typeof PLAY !== 'undefined' && PLAY.keys.has('obj:'+o.name));   // Focus, APRS turned off, or being played back
      let m = this.objMarks[o.name];
      if (hidden) { if (m) { m.remove(); delete this.objMarks[o.name]; } return; }
      if (!m) {
        m = this.objMarks[o.name] = L.marker([o.lat,o.lon], {icon, draggable:true, zIndexOffset:500}).addTo(this.map);
        m.on('click', () => OBJ.open(OBJ.byName(o.name)));
        m.on('dragend', () => { const p = m.getLatLng(), x = OBJ.byName(o.name); if (x) OBJ.save(Object.assign({}, x, {oldName:x.name, lat:p.lat, lon:p.lng}), true); });
        m._sig = sig;
      } else { m.setLatLng([o.lat,o.lon]); if (m._sig !== sig) { m.setIcon(icon); m._sig = sig; } }   // same picture: leave it, so lights keep flashing
      // our own copy hides the one heard back from the air
      const heard = this.marks['obj:'+o.name + (lay ? '@' + lay : '')]; if (heard) heard.setOpacity(0);
    });
    EVT.paint();
  },
  fit(){
    if (!this.map) return;
    const pts = Object.entries(this.marks).filter(([k]) => !/^(ac|sh|dr):/.test(k)).map(([,m]) => m.getLatLng()).concat(Object.values(this.objMarks).map(m => m.getLatLng())); if (this.me) pts.push(this.me.getLatLng());
    if (pts.length) this.map.fitBounds(L.latLngBounds(pts).pad(0.15), {maxZoom:12});
  },
  // An object we stopped sending (kill sent): remove it from our own map too.
  killed(name, layer){ const e = this.ents['obj:' + String(name||'').trim() + (layer ? '@' + layer : '')]; if (!e) return; e.dead = true; const m = this.marks[e.key]; if (m && m.isPopupOpen && m.isPopupOpen()) this.map.closePopup(); this.draw(e); },
  // A station heard on the radio that hasn't sent a position: put it near the first digipeater that heard it
  // (one with a known position), until it reports. Also finds "stealth" digipeaters that never beacon.
  locate(p){
    const src = p.src, e0 = this.ents[src]; if (!src || (e0 && !e0.approx)) return;
    const hdr = String(p.raw||'').split(':')[0], path = hdr.split('>')[1] ? hdr.split('>')[1].split(',').slice(1) : [];
    const used = path.findIndex(x => x.endsWith('*')); if (used < 0) return;   // heard direct: no clue where it is
    const digis = path.slice(0, used + 1).map(x => x.replace(/\*$/, '')).filter(x => !/^(WIDE|TRACE|RELAY|TCPIP|QA[A-Z]|RFONLY|NOGATE)/i.test(x));
    const near = digis.map(c => this.ents[c]).find(d => d && !d.approx && d.lat != null); if (!near) return;
    let h = 0; for (const ch of src) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    const a = (h % 360) * Math.PI / 180, r = 0.012 + (h % 7) * 0.002;   // spread around the digipeater so several don't stack
    this.upd(src, {label:src, lat:near.lat + r * Math.cos(a), lon:near.lon + r * Math.sin(a) / Math.max(.2, Math.cos(near.lat * Math.PI / 180)),
      symT:'\\', symC:'.', approx:true, near:near.label, ts:p.ts, kind:'Position not reported', level:p.level}, 'rf');
  },
  // From a packet heard on the radio (after finishPacket) or a line from APRS-IS.
  feed(ap, from, extra){
    const at = extra && extra.layer ? '@' + extra.layer : '';   // 3.66.0: another radio's stations are kept apart
    if (ap && ap.wx && ap.lat==null && !ap.obj && this.ents[ap.src + at]) { this.ents[ap.src + at].wx = ap.wx; this.draw(this.ents[ap.src + at]); return; }
    if (!ap || ap.lat==null) return;
    if (ap.obj) { if (!at && !this.ents['obj:'+ap.obj] && !ap.kill && ap.src !== MY.call) QRUNOTE.object(ap.obj); this.upd('obj:'+ap.obj + at, Object.assign({label:ap.obj, obj:true, by:ap.src, kill:ap.kill, kind:ap.item?'Item':'Object'}, ap, extra), from); }
    else this.upd(ap.src + at, Object.assign({label:ap.src}, ap, extra), from);
  },
  onPacket(p){
    if (p.dir!=='tx' && p.ap && p.ap.wx && p.ap.lat==null) { this.feed(p.ap, 'rf'); return; }
    if (p.dir !== 'tx' && (!p.ap || (p.ap.lat == null && !p.ap.obj))) { this.locate(p); return; }
    if (p.dir==='tx' || !p.ap || p.ap.lat==null) return;
    this.feed(p.ap, 'rf', {ts:p.ts, level:p.level, kind:p.kind && !p.ap.obj ? p.kind : undefined});
  }
};
// Drawings follow their markers: shown, moved, hidden and removed with them.
{ const d0 = MAP.draw; MAP.draw = function(e){ const r = d0.call(this, e); try { DRAW.sync(e); } catch(x){ console.error(x); } return r; }; }
// 3.77.0: the program says once when an aircraft, ship or drone is gone. A window that missed it (the computer slept, or the
// connection dropped) kept it for good, so the window also drops what it hasn't heard about for longer than the program keeps it.
const LEFTOVER = {
  MS:{ac:90e3, ship:25*60e3, drone:3*60e3},
  sweep(now = Date.now()){
    if (typeof DEMO !== 'undefined' && DEMO.playing) return;
    Object.values(MAP.ents).forEach(e => { const k = e.ac ? 'ac' : e.ship ? 'ship' : e.drone ? 'drone' : ''; if (k && e.at && now - e.at > this.MS[k]) (k === 'ac' ? ADSB : k === 'ship' ? SHIPS : DRONES).drop(e.key); });
  }
};
setInterval(() => { try { LEFTOVER.sweep(); } catch(x){ QUIET(x); } }, 10000);
setInterval(() => { if (!document.hidden && Object.values(MAP.ents).some(e => e.ship)) SHIPS.check(); }, 120000); document.addEventListener('visibilitychange', () => { if (!document.hidden) SHIPS.check(); });
setInterval(() => { try { DRAW.sweep(); } catch(x){ QUIET(x); } }, 5000);
$('#mapFit').onclick = () => MAP.fit();
$('#mapTrackStop').onclick = () => MAP.setFollow(MAP.follow);
document.addEventListener('click', e => { const a = e.target.closest('[data-follow]'); if (a) { e.preventDefault(); MAP.setFollow(a.dataset.follow); } });
// Kill an object your station sent: CommsUnit's own object, an aircraft or ship it's sending, or (from another program) a one-off kill.
// Under your callsign, and no linked CommsUnit says it sends it: with the same callsign on several, the one that sends it has to remove it
function ownObj(e){ return isMyCall(e.by) && !TOAPRS.items.some(o => !o.me && !o.h && o.n === e.label); }
function isMyCall(c){ const b = x => String(x||'').toUpperCase().split('-')[0]; return !!c && !!MY.call && b(c) === b(MY.call); }
document.addEventListener('click', async ev => { const k = ev.target.closest('[data-objkill]'); if (!k) return; ev.preventDefault();
  const e = MAP.ents[k.dataset.objkill]; if (!e) return; const name = e.label;
  if (!await ASK.yes('Kill ' + name + '? A removal is sent so other maps drop it.')) return; let r = null;
  try {
    if (OBJ.byName(name)) { await api('/api/objects', {delete:name}); OBJ.load(); }
    else { const s = ACS.list.find(x => x.name === name);
      if (s) await ACS.stop(s.hex);
      else r = await api('/api/objects', {killName:name, lat:e.lat, lon:e.lon, sym:(e.symT||'/') + (e.symC||'/'), from:e.by, via:e.layer ? 'c:' + ARAD.conn(e.layer) : e.rf && e.is ? 'both' : e.is ? 'is' : 'rf'}); }
    if (r && r.routed) { e.pending = 'removal'; MAP.draw(e); MAP.map.closePopup(); toast('Removal of ' + name + ' sent to ' + r.routed + ', which sends it.'); return; }
    MAP.killed(name, e.layer); MAP.map.closePopup(); toast('Kill sent for ' + name + '.');
  } catch(x){ toast(x.message, true); } });
document.addEventListener('click', async ev => {
  const ed = ev.target.closest('[data-fedit]'), rm = ev.target.closest('[data-fremove]'); if (!ed && !rm) return; ev.preventDefault();
  const e = MAP.ents[(ed || rm).dataset[ed ? 'fedit' : 'fremove']]; if (!e) return; MAP.map.closePopup();
  if (ed) { OBJ.openForeign(e); return; }
  const note = await ASK.text('Remove ' + e.label + ' from every map? A last update marked CLEARED goes out, then the kill.\n\nNote for the log (optional), for example "Road cleared":', '');
  if (note === null) return;
  OBJ.foreignChange('remove', {via:e.layer ? 'c:' + ARAD.conn(e.layer) : undefined, layer:e.layer, key:e.key, name:e.label, owner:e.by || '', lat:e.lat, lon:e.lon, sym:(e.symT || '/') + (e.symC || 'r'), comment:e.comment || ''}, {note});
});
document.addEventListener('click', ev => { const a = ev.target.closest('[data-tgopen]'); if (!a) return; ev.preventDefault();
  const e = MAP.ents[a.dataset.tgopen]; if (!e) return; MAP.map.closePopup();
  MAP.map.setView([e.lat, e.lon], Math.min(18, MAP.map.getZoom() + 4)); setTimeout(() => { MAP.towerGroups(); const m = MAP.marks[e.key]; if (m) MAP.reveal(m, () => m.openPopup()); }, 600); });
document.addEventListener('click', e => { const f = e.target.closest('[data-vflash]'); if (f) { e.preventDefault(); const en = MAP.ents[f.dataset.vflash]; if (en) { const on = VFLASH.toggle(en); f.textContent = on ? 'Stop flashing' : 'Flash lights'; f.setAttribute('aria-pressed', on); MAP.draw(en); } } });
document.addEventListener('click', e => { const a = e.target.closest('[data-track]'); if (a) { e.preventDefault(); const on = MAP.toggleTrack(a.dataset.track); a.textContent = on ? 'Hide track' : 'Show track'; a.setAttribute('aria-pressed', on); } });
$('#mapClearTracks').disabled = !MAP.tracked.size;
$('#mapClearTracks').onclick = () => { const n = MAP.tracked.size; MAP.clearTracks(); toast(n === 1 ? 'Track cleared.' : `${n} tracks cleared.`); };
document.addEventListener('click', e => { const a = e.target.closest('[data-focus]'); if (a) { e.preventDefault(); MAP.setFocus(a.dataset.focus); } });
$('#mapFocusOff').onclick = () => MAP.setFocus(MAP.focusKey);
$('#mapAddObj').onclick = () => {
  if (!MAP.map) return;
  MAP.placing = !MAP.placing;
  $('#mapBox').classList.toggle('placing', MAP.placing);
  MAP.note(MAP.placing ? 'Click the map where the object goes, or press Enter to put it at the center. Click Add object again to cancel.' : '');
};
// 3.60.0: the Layers panel over the map (one tab at a time) and the favorites along its top. The switches are the same ones
// as before; a favorite is a second handle on one of them, picked with its star.
const LAYERS = {
  tab:'APRS', fav:['mapAprs', 'mapAc', 'mapShips', 'mapWx', 'mapDark'], ready:false,
  NAMES:{mapAprs:'APRS', mapAc:'Aircraft', mapWx:'Radar', mapSnow:'Snow depth', mapWxSnow:'Snow colors', mapDark:'Dark', mapWxWarn:'Warnings', mapAton:'Buoys', mapFollow:'Zoom to new', mapCluster:'Group', mapLtgNear:'Lightning distance', mapAprsNames:'APRS names', mapAcNames:'Aircraft names', mapDroneNames:'Drone names', mapShipNames:'Ship names', mapAtonNames:'Buoy names'},
  name(id){ return this.NAMES[id] || document.getElementById(id).closest('label').textContent.trim(); },
  init(){
    if (this.ready || !MAP.map) return; this.ready = true;
    const p = $('.mapctl'), box = MAP.map.getContainer(), secs = [...p.querySelectorAll('.mapsec')], tabs = [...new Set(secs.map(x => x.dataset.tab))]; p.id = 'layers'; p.setAttribute('role', 'dialog'); p.setAttribute('aria-label', 'Map layers');
    const head = document.createElement('div'); head.className = 'lyhead'; head.innerHTML = '<b>Layers</b><button class="btn sm ghost" type="button" id="lyClose" aria-label="Close the layers panel">Close</button>';
    const bar = document.createElement('div'); bar.className = 'lytabs'; bar.setAttribute('role', 'tablist'); bar.innerHTML = tabs.map(t => `<button type="button" role="tab" data-lytab="${t}">${t}</button>`).join('');
    const body = document.createElement('div'); body.className = 'lybody'; body.id = 'lyBody'; body.setAttribute('role', 'tabpanel'); secs.forEach(x => body.appendChild(x));
    const hint = document.createElement('p'); hint.className = 'lyhint'; hint.textContent = '★ keeps a switch at the bottom of the map.'; body.appendChild(hint);
    p.innerHTML = ''; p.append(head, bar, body);
    body.querySelectorAll('label.check > input[type=checkbox][id]').forEach(i => { const l = i.parentNode, w = document.createElement('div'); w.className = 'lyrow' + (i.dataset.of ? ' sub' : ''); l.before(w); w.appendChild(l);
      const b = document.createElement('button'); b.type = 'button'; b.className = 'lystar'; b.dataset.star = i.id; w.appendChild(b); });
    box.appendChild(p); box.appendChild($('#mapNote')); const f = document.createElement('div'); f.id = 'mapFav'; f.setAttribute('role', 'group'); f.setAttribute('aria-label', 'Favorite layers'); box.appendChild(f);
    [p, f].forEach(x => { L.DomEvent.disableClickPropagation(x); L.DomEvent.disableScrollPropagation(x); });
    $('#lyClose').onclick = () => setCtlHidden(true);
    bar.onclick = e => { const b = e.target.closest('[data-lytab]'); if (b) this.show(b.dataset.lytab); };
    bar.onkeydown = e => { const k = {ArrowRight:1, ArrowLeft:-1}[e.key]; if (!k) return; e.preventDefault(); e.stopPropagation(); this.show(tabs[(tabs.indexOf(this.tab) + k + tabs.length) % tabs.length]); $('.lytabs [aria-selected="true"]').focus(); };
    p.addEventListener('keydown', e => { e.stopPropagation(); if (e.key === 'Escape') setCtlHidden(true); });   // the arrows work the sliders here, not the map
    p.addEventListener('click', e => { const b = e.target.closest('[data-star]'); if (!b) return; const id = b.dataset.star; this.fav = this.fav.includes(id) ? this.fav.filter(x => x !== id) : this.fav.concat(id); saveMapPrefs(); this.sync(); });
    p.addEventListener('change', () => this.sync());
    f.addEventListener('click', e => { const b = e.target.closest('[data-fav]'); if (!b) return; document.getElementById(b.dataset.fav).click(); this.sync(); });
    // keys, while the map has the focus (its own arrows, + and - keep working)
    box.addEventListener('keydown', e => {
      if (e.target.closest('input,select,textarea,button,.leaflet-popup') || e.ctrlKey || e.altKey || e.metaKey) return; const k = e.key.toLowerCase();
      if (k === 'l') { e.preventDefault(); setCtlHidden(!MAP.ctlHidden); } else if (k === 'o') { e.preventDefault(); $('#mapAddObj').click(); }
      else if (k === 'enter' && MAP.placing && e.target === box) { e.preventDefault(); const c = MAP.map.getCenter(); $('#mapAddObj').click(); OBJ.open(null, c.lat, c.lng); }
      else if (k === 'escape' && MAP.placing) $('#mapAddObj').click();
    });
    box.setAttribute('aria-label', 'Map. Arrows move it, plus and minus zoom, L opens Layers, O adds an object, Tab goes to what\'s on it.');
    setInterval(() => { if ($('section[data-page="map"]').classList.contains('on')) this.sync(); }, 2000);   // switches also change by themselves (the simulation, Show everything)
    this.show(tabs.includes(this.tab) ? this.tab : tabs[0], true);
  },
  show(t, quiet){ this.tab = t; $$('.lytabs button').forEach(b => { const on = b.dataset.lytab === t; b.setAttribute('aria-selected', String(on)); b.tabIndex = on ? 0 : -1; }); $$('#lyBody .mapsec').forEach(x => x.hidden = x.dataset.tab !== t); if (!quiet) saveMapPrefs(); },
  sync(){
    if (!this.ready) return; NAMES.sync();
    $$('#layers [data-star]').forEach(b => { const on = this.fav.includes(b.dataset.star), t = (on ? 'Take ' : 'Keep ') + this.name(b.dataset.star) + (on ? ' off the bottom of the map' : ' at the bottom of the map'); if (b.title === t) return; b.textContent = on ? '★' : '☆'; b.setAttribute('aria-pressed', String(on)); b.title = t; b.setAttribute('aria-label', t); });
    const h = this.fav.map(id => { const i = document.getElementById(id); return i ? `<button type="button" data-fav="${id}" aria-pressed="${i.indeterminate ? 'mixed' : i.checked}"${i.disabled ? ' disabled' : ''} title="${esc(i.closest('label').title || this.name(id))}">${esc(this.name(id))}</button>` : ''; }).join('');
    const f = $('#mapFav'); if (f._h !== h) { const a = document.activeElement && document.activeElement.dataset && f.contains(document.activeElement) ? document.activeElement.dataset.fav : null; f.innerHTML = f._h = h; if (a) { const b = f.querySelector(`[data-fav="${a}"]`); if (b) b.focus(); } }
  }
};
// 3.62.0: names are switched for each source; All names, on the Map tab, turns them all on or off, your own label too.
const NAMES = {
  of:{ap:'mapAprsNames', ac:'mapAcNames', dr:'mapDroneNames', sh:'mapShipNames', bu:'mapAtonNames'},
  all(){ return Object.values(this.of).concat('mapMyLabel').map(id => document.getElementById(id)); },
  get(){ const o = {}; for (const k in this.of) o[k] = document.getElementById(this.of[k]).checked; return o; },
  load(p){   // before 3.62.0 one switch, names, covered every source and your label
    for (const k in this.of) { const v = p.nm ? p.nm[k] : p.names; if (v != null) document.getElementById(this.of[k]).checked = !!v; }
    if (p.mylabel != null) $('#mapMyLabel').checked = !!p.mylabel; if (!p.nm && p.names === false) $('#mapMyLabel').checked = false; this.sync();
  },
  set(on){ this.all().forEach(i => i.checked = on); saveMapPrefs(); this.apply(); MAP.mine(); },
  sync(){   // a hidden source hides its names, so that switch waits
    const n = this.all(), on = n.filter(i => i.checked).length, a = $('#mapNames'); a.checked = on === n.length; a.indeterminate = on > 0 && on < n.length;
    n.forEach(i => { i.disabled = !document.getElementById(i.dataset.of).checked; const r = i.closest('.lyrow'); if (r) r.classList.toggle('off', i.disabled); });
  },
  apply(){ this.sync(); const b = $('#mapBox'), a = $('#mapNames'); b.classList.toggle('nolabels', !a.checked && !a.indeterminate); for (const k in this.of) b.classList.toggle('nn-' + k, !document.getElementById(this.of[k]).checked); }
};
function saveMapPrefs(){ try { EMG.check(); } catch(e){ QUIET(e); }   // the emergency banner follows the Aircraft box
  try { let old = {}; try { old = JSON.parse(localStorage.getItem('dws.map')||'{}'); } catch(e){ QUIET(e); } const v = $('#mapIsKm').value; localStorage.setItem('dws.map', JSON.stringify({zoomNew:$('#mapFollow').checked, center:$('#mapCenter').checked, src:$('#mapSrc').value, km: v==='custom' ? old.km : +v, names:$('#mapNames').checked, nm:NAMES.get(), mylabel:$('#mapMyLabel').checked, dark:$('#mapDark').checked, lights:$('#mapLights').checked, navlights:$('#mapNavLights').checked, acnav:$('#mapAcNav').checked, ctr:$('#mapContrails').checked, nightl:$('#mapNightLights').checked, aprs:$('#mapAprs').checked, acv:$('#mapAc').checked, drv:$('#mapDrones').checked, drp:$('#mapPilots').checked, shv:$('#mapShips').checked, panel:!MAP.ctlHidden, tab:LAYERS.tab, fav:LAYERS.fav, cluster:$('#mapCluster').checked, stale:$('#mapStale').value, size:+$('#mapSize').value, scale:+$('#mapScale').value, fade:+$('#mapFade').value, me:$('#mapMe').checked, wx:$('#mapWx').checked, wxop:+$('#mapWxOp').value, wxsnow:$('#mapWxSnow').checked, snow:$('#mapSnow').checked, snowop:+$('#mapSnowOp').value, wxtop:$('#mapWxTop').checked, warn:$('#mapWxWarn').checked, ltg:$('#mapLtg').checked, ltgop:+$('#mapLtgOp').value, ltgnear:$('#mapLtgNear').checked, wxlab:$('#mapWxLab').checked, aton:$('#mapAton').checked, flash:$('#mapAtonFlash').checked, lbr:+$('#mapLightBr').value, acbr:+$('#mapAcLightBr').value, apbr:+$('#mapApLightBr').value})); } catch(e){ QUIET(e); } }
function loadMapPrefs(){
  let p = {}; try { p = JSON.parse(localStorage.getItem('dws.map') || '{}'); } catch(e){ QUIET(e); }
  const mi = UNITS !== 'km', f = mi ? 1.609344 : 1;
  const steps = mi ? [15,30,60,120,250,500,1000] : [25,50,100,200,400,800,1600];
  let opts = steps.map(v => [Math.round(v*f), 'Within '+v.toLocaleString()+(mi?' miles':' km')]);
  const km = +p.km || opts[1][0];
  if (!opts.some(o => o[0]===km)) opts.push([km, 'Within '+Math.round(km/f).toLocaleString()+(mi?' miles':' km')+' (custom)']);
  opts.sort((a,b) => a[0]-b[0]);
  $('#mapIsKm').innerHTML = opts.map(k => `<option value="${k[0]}">${k[1]}</option>`).join('') + '<option value="custom">Custom distance…</option>';
  $('#mapIsKm').value = String(km);
  $('#mapIsUnit').textContent = mi ? 'miles' : 'km';
  if (p.zoomNew != null) $('#mapFollow').checked = !!p.zoomNew;
  NAMES.load(p);
  MAP.ctlHidden = !p.panel; if (p.tab) LAYERS.tab = p.tab; if (Array.isArray(p.fav)) LAYERS.fav = p.fav.filter(id => document.getElementById(id));   // the panel is closed until it's opened (before 3.60.0 the controls sat above the map)
  if (p.cluster != null) $('#mapCluster').checked = !!p.cluster;
  if (p.stale != null) $('#mapStale').value = p.stale;
  if (p.dark != null) $('#mapDark').checked = !!p.dark;
  if (p.fade != null) $('#mapFade').value = p.fade; if (p.me != null) $('#mapMe').checked = !!p.me; if (p.aprs != null && $('#mapAprs').checked !== !!p.aprs) { $('#mapAprs').checked = !!p.aprs; if (MAP.map) setTimeout(() => { MAP.redrawAll(); MAP.towerGroups(); }, 0); }   // objects drawn before the saved choice loaded
  if (p.wx != null) $('#mapWx').checked = !!p.wx; if (p.wxop != null) $('#mapWxOp').value = p.wxop; if (p.wxsnow != null) $('#mapWxSnow').checked = !!p.wxsnow; if (p.snow != null) $('#mapSnow').checked = !!p.snow; if (p.snowop != null) $('#mapSnowOp').value = p.snowop; if (p.wxtop != null) $('#mapWxTop').checked = !!p.wxtop; if (p.warn != null) $('#mapWxWarn').checked = !!p.warn; if (p.ltg != null) $('#mapLtg').checked = !!p.ltg; if (p.ltgop != null) $('#mapLtgOp').value = p.ltgop; if (p.ltgnear != null) $('#mapLtgNear').checked = !!p.ltgnear; if (p.wxlab != null) $('#mapWxLab').checked = !!p.wxlab;
  if (p.drv != null) $('#mapDrones').checked = !!p.drv; if (p.drp != null) $('#mapPilots').checked = !!p.drp;
  if (p.acv != null) $('#mapAc').checked = !!p.acv; if (p.shv != null) $('#mapShips').checked = !!p.shv; if (p.aton != null) $('#mapAton').checked = !!p.aton; if (p.flash != null) $('#mapAtonFlash').checked = !!p.flash; if (p.lbr != null) $('#mapLightBr').value = p.lbr; if (p.acbr != null) $('#mapAcLightBr').value = p.acbr; if (p.apbr != null) $('#mapApLightBr').value = p.apbr;
  if (p.lights != null) $('#mapLights').checked = !!p.lights;
  if (p.navlights != null) $('#mapNavLights').checked = !!p.navlights;
  if (p.acnav != null) $('#mapAcNav').checked = !!p.acnav; if (p.ctr != null) $('#mapContrails').checked = !!p.ctr;
  if (p.nightl != null) $('#mapNightLights').checked = !!p.nightl;
  if (p.size) $('#mapSize').value = p.size;
  if (p.scale != null) $('#mapScale').value = p.scale;
  if (MAP.map) MAP.applyView();
  if (p.center != null) $('#mapCenter').checked = !!p.center;
  if (p.src) $('#mapSrc').value = p.src;
  $('#mapIsKm').style.display = $('#mapSrc').value==='rf' ? 'none' : '';
  $('#mapIsCustomBox').style.display = 'none';
}
$('#mapIsSet').onclick = () => {
  const f = UNITS !== 'km' ? 1.609344 : 1, v = +$('#mapIsCustom').value;
  if (!(v > 0)) { toast('Enter a distance.', true); return; }
  const km = Math.min(20000, Math.round(v*f));
  let p = {}; try { p = JSON.parse(localStorage.getItem('dws.map') || '{}'); } catch(e){ QUIET(e); }
  p.km = km; try { localStorage.setItem('dws.map', JSON.stringify(p)); } catch(e){ QUIET(e); }
  loadMapPrefs(); ISF.apply();
  if (km > 1000) toast('A large area can bring in a lot of traffic. The map may get busy.');
};
$('#mapIsCustom').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#mapIsSet').click(); } };
['#mapFollow','#mapCenter'].forEach(id => $(id).addEventListener('change', () => { saveMapPrefs(); if (id==='#mapCenter' && $('#mapCenter').checked && MAP.follow) { const e = MAP.ents[MAP.follow]; if (e) MAP.map.panTo([e.lat,e.lon]); } }));
$('#mapSrc').onchange = () => { saveMapPrefs(); $('#mapIsKm').style.display = $('#mapSrc').value==='rf' ? 'none' : ''; ISF.apply(); MAP.redrawAll(); };
$('#mapIsKm').onchange = () => {
  if ($('#mapIsKm').value === 'custom') { $('#mapIsCustomBox').style.display = ''; $('#mapIsCustom').focus(); return; }
  $('#mapIsCustomBox').style.display = 'none'; saveMapPrefs(); ISF.apply();
};


// Open the map on a station or object ("Map it").
async function mapIt(key){
  go('map'); await MAP.show();
  const hh = TNC.heard[key];
  if (!MAP.ents[key] && hh && hh.lat!=null) MAP.upd(key, {label:key, lat:hh.lat, lon:hh.lon, comment:hh.comment, kind:hh.kind, ts:hh.last}, 'rf');
  { const x = MAP.ents[key]; if (x && !x.layer && !x.ac && !x.ship && !x.aton && !x.drone && ARAD.view) ARAD.set(''); const off = (!$('#mapAprs').checked && !(x && (x.ac || x.ship || x.aton || x.drone))) ; if (off && MAP.focusKey !== key) MAP.setFocus(key); }   // turned off on the map: focus shows just this one
  const e = MAP.ents[key], own = key.startsWith('obj:') && MAP.objMarks[key.slice(4)];
  if (e && !MAP.visible(e)) { $('#mapSrc').value = 'both'; saveMapPrefs(); $('#mapIsKm').style.display=''; ISF.apply(); MAP.redrawAll(); }
  const m = own || MAP.marks[key];
  const ll = m ? m.getLatLng() : e && e.lat!=null ? L.latLng(e.lat, e.lon) : null;
  if (!ll) { toast('No position for that one yet.', true); return; }
  MAP.map.setView(ll, Math.max(MAP.map.getZoom(), 13));
  if (m && !own) setTimeout(() => MAP.reveal(m, () => m.openPopup()), 300);
}
// Drop a temporary pin (from the Coordinates page).
async function mapPin(lat, lon, label){
  go('map'); await MAP.show();
  if (MAP.pin) MAP.pin.remove();
  MAP.pin = L.circleMarker([lat, lon], {radius:9, color:'#fff', weight:3, fillColor:'#E5484D', fillOpacity:1}).addTo(MAP.map)
    .bindPopup(`<b>${esc(label)}</b><br>${lat.toFixed(5)}, ${lon.toFixed(5)}<br>${toGrid(lat, lon)}<br><a href="#" data-unpin>Remove pin</a>`);
  MAP.map.setView([lat, lon], 13); setTimeout(() => MAP.pin.openPopup(), 300);
}
document.addEventListener('click', e => {
  const t = e.target.closest('[data-msgto]');
  if (t) { e.preventDefault(); const c = t.dataset.msgto.toUpperCase(); MAP.map && MAP.map.closePopup(); go('messages'); MSG.conv(c); MSG.cur = c; MSG.render(); setTimeout(() => $('#thrText').focus(), 50); return; }
  const a = e.target.closest('[data-mapit]'); if (a) { e.preventDefault(); mapIt(a.dataset.mapit); return; }
  const p = e.target.closest('[data-pin]'); if (p) { e.preventDefault(); const [la, lo] = p.dataset.pin.split(','); mapPin(+la, +lo, p.dataset.label || 'Converted position'); return; }
  if (e.target.closest('[data-unpin]')) { e.preventDefault(); if (MAP.pin) { MAP.pin.remove(); MAP.pin = null; } }
});


/* ---- ADS-B aircraft (the host reads the receiver and sends changes every 2 seconds) */
function fmtAlt(ft){ return UNITS==='km' ? Math.round(ft*0.3048).toLocaleString()+' m' : ft >= 18000 ? 'FL'+String(Math.round(ft/100)).padStart(3,'0') : ft.toLocaleString()+' ft'; }
