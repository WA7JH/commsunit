// Share the map (3.16): a view-only map on this network, and the Roku channel.
const SHARE = {
  st:null,
  async load(){ try { this.st = await api('/api/share'); } catch(e){ return; } this.render(); },
  render(){
    const st = this.st || {}; if (!$('#sharePanel')) return;
    clearTimeout(this.wait); if (st.on && st.state === 'starting') this.wait = setTimeout(() => this.load(), 2500);
    $('#shOn').checked = !!st.on; $('#mpPort').value = st.port || 8750; $('#shAge').value = String(st.age || 120);
    if (document.activeElement !== $('#rkIp') && !$('#rkIp').value) $('#rkIp').value = st.roku || '';
    $('#shFw').hidden = !st.windows;
    const sv = st.saver || {}; $('#shSaverRow').hidden = !sv.windows;
    $('#shSaver').checked = !!sv.on; $('#shSaver').disabled = !st.on && !sv.on;
    const mins = String(sv.minutes || 10); if (![...$('#shSaverMin').options].some(o => o.value === mins)) $('#shSaverMin').insertAdjacentHTML('beforeend', `<option value="${esc(mins)}">${esc(mins)} minutes</option>`); $('#shSaverMin').value = mins;
    $('#shSaverNote').textContent = sv.viaTray ? (!st.on ? 'Turn on Share the map above first; the screen saver shows the shared map.' : !sv.trayAlive ? 'CommsUnit runs as a Windows service here. Its tray icon sets the screen saver for the person signed in: turn on the tray icon (Configuration > This computer > Windows service) and sign in.' : sv.on ? 'On. The tray icon sets it for the person signed in, within a few seconds.' : 'The tray icon sets it for the person signed in.') : sv.policy ? 'Your organization sets the screen saver on this computer, so Windows may not use this one.' : !st.on ? 'Turn on Share the map above first; the screen saver shows the shared map.' : sv.on ? 'On. You can also see it in Windows Settings > Personalization > Lock screen > Screen saver, as "CommsUnit Map".' : '';
    document.querySelectorAll('[data-shdef]').forEach(i => i.checked = !!(st.defaults || {})[i.dataset.shdef]);
    $('#rkZip').href = '/roku-channel.zip?t=' + encodeURIComponent(TOKEN) + '&ip=' + encodeURIComponent($('#rkIp').value || '');
    const hs = $('#rkHost'), cur = st.rokuHost || '';
    hs.innerHTML = `<option value="">Automatic (same network as the Roku)</option>` + (st.nics || []).map(n => `<option value="${esc(n.ip)}">${esc(n.ip)} (${esc(n.name)})</option>`).join('');
    hs.value = cur;
    const urls = (st.urls || []);
    $('#mpState').innerHTML = !st.on ? '<span class="muted">Off. Nothing is shared.</span>'
      : st.state === 'error' ? `<span class="bad">Couldn't share: ${esc(st.detail)}</span>`
      : st.state === 'starting' ? `<span class="muted">Starting: ${esc(st.detail)} (the copy before may still be closing).</span>`
      : `Open ${urls.length ? urls.map(u => `<b class="mono">${esc(u)}</b>`).join(' or ') : 'this computer\'s address'} on another device, and enter the PIN <b class="mono" style="font-size:16px;letter-spacing:2px">${esc(st.pin)}</b>.`
        + '<div class="hint">If another device can\'t open it, allow CommsUnit through Windows Firewall for private networks (the button below), and make sure that network is set to Private in Windows.</div>';
  },
  async set(body){ try { this.st = await api('/api/share', Object.assign({action:'set'}, body)); this.render(); } catch(e){ toast(e.message, true); this.load(); } }
};
$('#shOn').onchange = e => SHARE.set({on:e.target.checked});
$('#mpPort').onchange = e => SHARE.set({port:e.target.value});
$('#shAge').onchange = e => SHARE.set({age:e.target.value});
$('#shDefaults').addEventListener('change', () => { const d = {}; document.querySelectorAll('[data-shdef]').forEach(i => d[i.dataset.shdef] = i.checked); SHARE.set({defaults:d}); });
$('#shSaver').onchange = async e => { try { SHARE.st = await api('/api/share', {action:'saver', on:e.target.checked, minutes:$('#shSaverMin').value}); SHARE.render(); toast(e.target.checked ? 'The map is now your screen saver.' : 'The map is no longer your screen saver.'); } catch(x){ toast(x.message, true); SHARE.load(); } };
$('#shSaverMin').onchange = async () => { if (!$('#shSaver').checked) return; try { SHARE.st = await api('/api/share', {action:'saver', on:true, minutes:$('#shSaverMin').value}); SHARE.render(); } catch(x){ toast(x.message, true); } };
$('#shPin').onclick = async () => { if (await ASK.yes('Make a new PIN? Screens using the old one, and the Roku channel, will need the new one.')) SHARE.set({newPin:true}); };
$('#shFw').onclick = async () => { try { SHARE.st = await api('/api/share', {action:'firewall'}); SHARE.render(); toast('Windows Firewall now allows the map on private networks.'); } catch(e){ toast(e.message, true); } };
$('#rkIp').oninput = () => SHARE.render();
// 3.96.0: the Rokus on this network, to pick from
$('#rkFind').onclick = async () => {
  const b = $('#rkFind'), el = $('#rkFound'); b.disabled = true; el.innerHTML = '<span class="small muted">Looking for Rokus, about 5 seconds…</span>';
  try {
    const l = (await api('/api/share', {action:'rokuFind'})).rokus, was = l.find(r => r.saved), old = $('#rkIp').value.trim();
    el.innerHTML = l.length ? '<div class="devlist">' + l.map((r, i) => `<button type="button" data-rk="${i}"><b>${esc(r.name || 'Roku')}</b> <span class="small">${esc([r.model, r.ip, r.dev == null ? '' : r.dev ? 'developer mode is on' : 'developer mode is off: do step 1 first'].filter(Boolean).join(' · '))}</span></button>`).join('') + '</div>'
      : '<p class="hint" style="margin:0">No Roku answered. It has to be turned on and on the same network as this computer. A guest network or a VPN can keep them apart. Its address is on the Roku under Settings, Network, About.</p>';
    const pick = async r => { $('#rkIp').value = r.ip; SHARE.st = await api('/api/share', {action:'rokuPick', ip:r.ip, id:r.id}); SHARE.render(); };
    el.querySelectorAll('[data-rk]').forEach(x => x.onclick = async () => { const r = l[+x.dataset.rk]; try { await pick(r); } catch(e){ toast(e.message, true); return; } el.innerHTML = ''; toast('Picked ' + (r.name || r.ip) + (r.dev === false ? '. Turn on its developer mode first: step 1.' : '. Type its developer password, then Install on Roku.')); $('#rkPw').focus(); });
    if (was && old && was.ip !== old) { await pick(was); toast((was.name || 'Your Roku') + ' has a new address: ' + was.ip + '. Install on Roku uses it now.'); }
  } catch(e){ el.innerHTML = ''; toast(e.message, true); } finally { b.disabled = false; }
};
$('#rkHost').onchange = async e => { try { SHARE.st = await api('/api/share', {action:'rokuHost', host:e.target.value}); SHARE.render(); toast('Install the channel on the Roku again to use this address.'); } catch(x){ toast(x.message, true); } };
$('#rkGo').onclick = async () => {
  const b = $('#rkGo'); b.disabled = true; const t = b.textContent; b.textContent = 'Installing…';
  try { const r = await api('/api/share', {action:'roku', ip:$('#rkIp').value, password:$('#rkPw').value}); SHARE.st = r; SHARE.render(); toast(r.message); }
  catch(e){ toast(e.message, true); } finally { b.disabled = false; b.textContent = t; }
};
// Geofences (3.17): zones on the map and alerts when what's watched enters, leaves or stays. Checked on the host.
const GEO = {
  st:{fences:[], linked:[], log:[], inside:[]}, cur:null, layer:null, pick:null,
  async load(){ try { this.st = await api('/api/geofences'); } catch(e){ return; } this.draw(); if ($('#geoDlg').classList.contains('show') && !this.cur) this.list(); },
  ctl(){
    MAPTOOLS.add('mapGeoCtl', 'Geofences', 'Geofences: alerts when something enters or leaves a zone', () => GEO.open()); this.load();
  },
  all(){ return (this.st.fences || []).concat(this.st.linked || []); },   // yours, and those linked CommsUnits share (3.96.0)
  unit(){ return UNITS === 'km' ? 1000 : 1609.344; },
  // the zones on the map, dashed
  draw(){
    if (!MAP.map) return; if (!this.layer) this.layer = L.layerGroup().addTo(MAP.map); this.layer.clearLayers();
    const st = {color:'#69BE28', weight:2, dashArray:'6 6', fill:true, fillOpacity:.04, interactive:false};
    this.all().forEach(f => {
      if (f.off) return;
      if (f.kind === 'circle' && f.lat != null) L.circle([f.lat, f.lon], Object.assign({radius:+f.r}, st)).addTo(this.layer);
      else if (f.kind === 'poly' && (f.pts || []).length > 2) L.polygon(f.pts, st).addTo(this.layer);
      const d = f.kind === 'drawing' && this.drawing(f.obj); if (d) this.shape(d).forEach(l => { l.setStyle(Object.assign({}, st, {color:'#F0B03C', fillColor:'#F0B03C', fill:l instanceof L.Polygon})); l.addTo(this.layer); });
      if (f.kind !== 'drawing' || d) { const c = f.kind === 'poly' ? f.pts[0] : d ? [d.lat, d.lon] : [f.lat, f.lon]; L.marker(c, {interactive:false, icon:L.divIcon({className:'', html:`<span style="font:600 11px var(--body);color:#F0B03C;text-shadow:0 0 3px #000;white-space:nowrap">${esc(f.name)}${f.byId ? ' <span style="font-weight:400">(' + esc(f.byName || 'linked') + ')</span>' : ''}</span>`, iconSize:[0, 0]})}).addTo(this.layer); }
    });
  },
  // 3.95.2: the drawing a geofence follows, yours or heard, with its shape; null when it isn't on the map
  drawing(name){
    const n = String(name || '').toLowerCase(), o = (MAP.objs || []).find(x => x.name.toLowerCase() === n);
    if (o) { const a = o.sym === '\\l' ? DRAW.parseArea(o.comment) : null, m = a ? null : DRAW.parseMulti(o.comment); if (a || m) return {lat:+o.lat, lon:+o.lon, area:a && a.area, ml:m && m.ml}; }
    return Object.values(MAP.ents || {}).find(e => e.obj && !e.dead && (e.area || e.ml) && String(e.label).toLowerCase() === n) || null;
  },
  shape(d){ return DRAW.build(d.lat, d.lon, d.area, d.ml); },
  // the drawings move, change, come and go: the outline and the list keep up
  follow(){
    const l = this.all().filter(f => f.kind === 'drawing' && !f.off); if (!MAP.map || !l.length && !this.sig) return;
    const sig = l.length ? JSON.stringify(l.map(f => { const d = this.drawing(f.obj); return [f.id, d && [d.lat, d.lon, d.area, d.ml]]; })) : ''; if (sig === this.sig) return;
    this.sig = sig; this.draw(); if ($('#geoDlg').classList.contains('show') && !this.cur) this.list();
  },
  open(){ SAVE.dirty($('#geoSave'), false); this.cur = null; this.list(); $('#geoDlg').classList.add('show'); },
  close(){ $('#geoDlg').classList.remove('show'); this.cur = null; },
  list(){
    $('#geoEdit').hidden = true; $('#geoList').hidden = false; $('#geoFootEdit').hidden = true; $('#geoFootList').hidden = false; $('#geoTitle').textContent = 'Geofences';
    const f = this.st.fences || [], far = (this.st.linked || []).filter(x => !x.off), kinds = x => [x.kinds.includes('s') && 'stations', x.kinds.includes('o') && 'objects', x.kinds.includes('a') && 'aircraft', x.kinds.includes('v') && 'ships', x.kinds.includes('d') && 'drones'].filter(Boolean).join(', ');
    const when = x => [x.onEnter && 'enters', x.onLeave && 'leaves', +x.dwell > 0 && 'stays ' + x.dwell + ' min'].filter(Boolean).join(', ');
    $('#geoList').innerHTML = (f.length ? f.map(x => `<div class="geoitem"><label class="check" title="On or off"><input type="checkbox" data-geoon="${esc(x.id)}"${x.off ? '' : ' checked'}></label><div style="flex:1"><b>${esc(x.name)}</b><span class="small">${x.kind === 'circle' ? 'Circle, ' + (x.r / this.unit()).toFixed(2) + ' ' + (UNITS === 'km' ? 'km' : 'mi') : x.kind === 'poly' ? 'Drawn area' : 'Follows the drawing ' + esc(x.obj) + (this.drawing(x.obj) ? '' : ' <b class="bad" style="display:inline">(not on the map now, so nothing is watched)</b>')} · watching ${esc(x.who ? x.who : kinds(x) || 'stations')}${+x.maxAlt > 0 && /[ad]/.test(x.kinds) ? ' below ' + (+x.maxAlt).toLocaleString() + ' ft' : ''} · alerts when it ${esc(when(x) || 'never')}${x.shared && this.st.linking ? ' · shared with linked CommsUnits' : ''}</span></div><button class="btn sm ghost" data-geoshow="${esc(x.id)}">Show</button><button class="btn sm" data-geoedit="${esc(x.id)}">Edit</button></div>`).join('')
      : '<p class="muted">No geofences yet. <b>New geofence</b> makes one: a circle, an area you draw, or one of the drawings on the map.</p>')
      + (far.length ? `<h3 style="margin:16px 0 0;font-size:14px">From linked CommsUnits</h3><p class="hint" style="margin:2px 0 0">Changed and removed where they were made. Alerts here are off until you turn them on.</p>` + far.map(x => `<div class="geoitem"><div style="flex:1"><b>${esc(x.name)}</b><span class="small">From ${esc(x.byName || 'a linked station')} · ${x.kind === 'circle' ? 'Circle, ' + (x.r / this.unit()).toFixed(2) + ' ' + (UNITS === 'km' ? 'km' : 'mi') : x.kind === 'poly' ? 'Drawn area' : 'Follows the drawing ' + esc(x.obj) + (this.drawing(x.obj) ? '' : ' (not on the map now)')} · watching ${esc(x.who || kinds(x) || 'stations')} · when it ${esc(when(x) || 'never')}</span><label class="check small" style="margin-top:4px"><input type="checkbox" data-geoalert="${esc(x.id)}"${x.alert ? ' checked' : ''}> Alert here too</label></div><button class="btn sm ghost" data-geoshow="${esc(x.id)}">Show</button></div>`).join('') : '')
      + `<h3 style="margin:16px 0 4px;font-size:14px">Recent alerts</h3><div class="geolog">${(this.st.log || []).slice(0, 50).map(a => `<div><span class="muted">${new Date(a.ts).toLocaleString([], {month:'short', day:'numeric', hour:'2-digit', minute:'2-digit'})}</span> · ${esc(a.text)}</div>`).join('') || '<span class="muted">None.</span>'}</div>`;
  },
  edit(f){
    this.cur = f ? JSON.parse(JSON.stringify(f)) : {kind:'circle', kinds:'s', onEnter:true, onLeave:true, dwell:0, sound:true, linked:false, shared:!!this.st.linking, aprs:'', who:''};
    const c = this.cur;
    $('#geoTitle').textContent = c.id ? 'Edit geofence' : 'New geofence';
    $('#geoList').hidden = true; $('#geoEdit').hidden = false; $('#geoFootList').hidden = true; $('#geoFootEdit').hidden = false; $('#geoDel').hidden = !c.id;
    $('#geoNameIn').value = c.name || ''; document.querySelector(`input[name=gKind][value=${c.kind}]`).checked = true;
    $('#gRU').textContent = UNITS === 'km' ? 'km' : 'mi'; $('#gR').value = c.r ? (c.r / this.unit()).toFixed(2) : (UNITS === 'km' ? '0.5' : '0.25');
    ['s', 'o', 'a', 'v', 'd'].forEach(k => $('#gk' + k.toUpperCase()).checked = (c.kinds || '').includes(k));
    $('#gWho').value = c.who || ''; $('#gEnter').checked = !!c.onEnter; $('#gLeave').checked = !!c.onLeave; $('#gDwellOn').checked = +c.dwell > 0; $('#gDwell').value = +c.dwell > 0 ? c.dwell : 15;
    $('#gLow').checked = +c.maxAlt > 0; $('#gMaxAlt').value = +c.maxAlt > 0 ? c.maxAlt : 3000;
    $('#gSound').checked = c.sound !== false; $('#gLinked').checked = !!c.linked; $('#gShared').checked = !!c.shared; $('#gAprs').value = c.aprs || '';
    const objs = Object.values(MAP.ents || {}).filter(e => e.obj && (e.area || e.ml)).map(e => e.label || e.obj).concat((MAP.objs || []).filter(o => o.sym === '\\l' || /\}[a-l][0-9?]/.test(o.comment || '')).map(o => o.name));
    $('#gObj').innerHTML = [...new Set(objs)].sort().map(n => `<option>${esc(n)}</option>`).join('') || '<option value="">No drawings on the map yet</option>';
    if (c.obj) $('#gObj').value = c.obj;
    this.kindUi(); this.where(); $('#geoState').textContent = '';
  },
  kindUi(){ const k = document.querySelector('input[name=gKind]:checked').value; $('#gCircle').hidden = k !== 'circle'; $('#gPoly').hidden = k !== 'poly'; $('#gDraw').hidden = k !== 'drawing'; },
  where(){ const c = this.cur; $('#gCWhere').textContent = c.lat != null ? 'Center ' + (+c.lat).toFixed(5) + ', ' + (+c.lon).toFixed(5) : 'No center yet'; $('#gPWhere').textContent = (c.pts || []).length > 2 ? c.pts.length + ' points' : 'Not drawn yet'; },
  read(){
    const c = this.cur; c.name = $('#geoNameIn').value.trim(); c.kind = document.querySelector('input[name=gKind]:checked').value;
    c.r = Math.round(parseFloat($('#gR').value) * this.unit()); c.kinds = ['s', 'o', 'a', 'v', 'd'].filter(k => $('#gk' + k.toUpperCase()).checked).join('');
    c.who = $('#gWho').value.trim(); c.onEnter = $('#gEnter').checked; c.onLeave = $('#gLeave').checked; c.dwell = $('#gDwellOn').checked ? Math.max(1, parseInt($('#gDwell').value) || 15) : 0;
    c.maxAlt = $('#gLow').checked ? Math.min(60000, Math.max(100, parseInt($('#gMaxAlt').value) || 3000)) : 0;
    c.sound = $('#gSound').checked; c.linked = $('#gLinked').checked; c.shared = $('#gShared').checked; c.aprs = $('#gAprs').value.trim().toUpperCase(); c.obj = c.kind === 'drawing' ? $('#gObj').value : '';
    return c;
  },
  problem(c){ return !c.name ? 'Give the geofence a name.' : c.kind === 'circle' && (c.lat == null || !(c.r > 0)) ? 'Pick the center on the map and set a radius.' : c.kind === 'poly' && !((c.pts || []).length > 2) ? 'Draw the area on the map (at least 3 points).' : c.kind === 'drawing' && !c.obj ? 'Choose a drawing.' : !c.kinds ? 'Tick at least one kind to watch.' : ''; },
  async save(){
    const c = this.read(), why = this.problem(c); if (why) { toast(why, true); return; }
    try { this.st = await api('/api/geofences', {action:'save', fence:c}); this.draw(); this.cur = null; this.list(); toast('Saved ' + c.name + '. What\'s inside now doesn\'t alert; changes from here on do.'); } catch(e){ toast(e.message, true); }
  },
  // picking on the map: a center, or the points of an area
  startPick(kind){
    this.read(); $('#geoDlg').classList.remove('show'); go('map');
    const box = MAP.map.getContainer(); box.classList.add('geopick');
    const bar = $('#geoPickBar'); bar.hidden = false; const pts = [], line = L.polyline([], {color:'#69BE28', weight:2, dashArray:'6 6'}).addTo(MAP.map);
    $('#geoPickText').textContent = kind === 'circle' ? 'Click the center of the zone' : 'Click the corners of the area, then Finish';
    $('#geoPickDone').hidden = kind === 'circle'; $('#geoPickUndo').hidden = kind === 'circle';
    const end = ok => { MAP.map.off('click', onClick); box.classList.remove('geopick'); bar.hidden = true; line.remove(); this.pick = null;
      if (ok && kind === 'poly') { if (pts.length < 3) { toast('An area needs at least 3 points.', true); } else { this.cur.pts = pts.slice(); this.cur.kind = 'poly'; } }
      $('#geoDlg').classList.add('show'); this.edit(this.cur.id ? Object.assign({}, this.cur) : this.cur); };
    const onClick = ev => { const p = [+ev.latlng.lat.toFixed(6), +ev.latlng.lng.toFixed(6)];
      if (kind === 'circle') { this.cur.lat = p[0]; this.cur.lon = p[1]; this.cur.kind = 'circle'; end(true); } else { pts.push(p); line.setLatLngs(pts.concat(pts.length > 2 ? [pts[0]] : [])); } };
    MAP.map.on('click', onClick);
    this.pick = {end, undo:() => { pts.pop(); line.setLatLngs(pts); }};
  },
  // 3.48.0: a soft chime of its own, so a geofence can't be mistaken for the aircraft emergency alarm. Two sine notes, each
  // with its octave, fading like a bell: enters E5 then A5, leaves A5 then E5, stays too long A5 twice. Volume follows the
  // emergency alarm's slider.
  chime(kind){
    const ctx = EMG.audio(); if (!ctx) return;
    // 3.53.0: several at once play one after another, up to three, not on top of each other
    const t0 = Math.max(ctx.currentTime + 0.02, this.nextChime || 0); if (t0 - ctx.currentTime > 3.3) return; this.nextChime = t0 + 1.6;
    const notes = {enter:[659.25, 880], leave:[880, 659.25], stay:[880, 880]}[kind] || [880, 880];
    const out = ctx.createGain(); out.gain.value = Math.max(0.02, Math.min(1, EMG.prefs().vol)) * 0.6; out.connect(ctx.destination);
    notes.forEach((f, i) => {
      const t = t0 + i * 0.28;
      [[f, 0.8, 1.1], [f * 2, 0.18, 0.6]].forEach(([fr, peak, len]) => {
        const o = ctx.createOscillator(), g = ctx.createGain(); o.type = 'sine'; o.frequency.value = fr;
        g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(peak, t + 0.01); g.gain.exponentialRampToValueAtTime(0.0001, t + len);
        o.connect(g); g.connect(out); o.start(t); o.stop(t + len + 0.05);
      });
    });
  },
  testChimes(){ ['enter', 'leave', 'stay'].forEach(k => this.chime(k)); },
  // an alert from the host
  alert(a){
    this.st.log = [a].concat(this.st.log || []).slice(0, 200);
    toast('Geofence: ' + a.text);
    if (a.sound) try { this.chime(a.what === 'entered' || a.what === 'first heard inside' ? 'enter' : a.what === 'left' ? 'leave' : 'stay'); } catch(e){ QUIET(e); }
    const n = document.createElement('div'); n.className = 'note warn'; n.innerHTML = `<b>Geofence</b> ${esc(a.text)} <a href="#" data-geogo="${esc(a.lat)},${esc(a.lon)}">Show</a> <a href="#" data-geox>Dismiss</a>`;
    document.querySelector('.notestack').appendChild(n); setTimeout(() => n.remove(), 10 * 60000);
    if ($('#geoDlg').classList.contains('show') && !this.cur) this.list();
  }
};
document.querySelectorAll('input[name=gKind]').forEach(r => r.onchange = () => GEO.kindUi());
$('#geoClose').onclick = () => GEO.close();
$('#geoNew').onclick = () => GEO.edit(null);
$('#geoBack').onclick = () => { GEO.cur = null; GEO.list(); };
$('#geoSave').onclick = () => GEO.save(); SAVE.rule('#geoSave', () => GEO.cur ? GEO.problem(GEO.read()) : '');
$('#geoDel').onclick = async () => { const gone = GEO.cur; try { GEO.st = await api('/api/geofences', {action:'delete', id:GEO.cur.id}); toastUndo('Deleted the geofence ' + gone.name + '.', async () => { try { GEO.st = await api('/api/geofences', {action:'save', fence:gone}); GEO.draw(); GEO.list(); toast('It\'s back.'); } catch(e){ toast(e.message, true); } }); GEO.draw(); GEO.cur = null; GEO.list(); } catch(e){ toast(e.message, true); } };
$('#geoClear').onclick = async () => { try { GEO.st = await api('/api/geofences', {action:'clearLog'}); GEO.list(); } catch(e){ toast(e.message, true); } };
setInterval(() => GEO.follow(), 3000);
$('#gPickC').onclick = () => GEO.startPick('circle');
$('#gPickP').onclick = () => GEO.startPick('poly');
$('#geoPickDone').onclick = () => GEO.pick && GEO.pick.end(true);
$('#geoPickUndo').onclick = () => GEO.pick && GEO.pick.undo();
$('#geoPickCancel').onclick = () => GEO.pick && GEO.pick.end(false);
$('#geoList').addEventListener('click', async e => {
  const t = e.target;
  if (t.dataset.geoedit) GEO.edit(GEO.st.fences.find(f => f.id === t.dataset.geoedit));
  else if (t.dataset.geoshow) { const f = GEO.all().find(x => x.id === t.dataset.geoshow); GEO.close(); go('map'); setTimeout(() => { if (f.kind === 'circle') MAP.map.fitBounds(L.latLng(f.lat, f.lon).toBounds(f.r * 2.4)); else if (f.kind === 'poly') MAP.map.fitBounds(L.latLngBounds(f.pts), {padding:[40, 40]}); else { const d = GEO.drawing(f.obj); if (d) MAP.map.fitBounds(L.featureGroup(GEO.shape(d)).getBounds(), {padding:[40, 40]}); else toast('The drawing ' + f.obj + ' isn\'t on the map now.', true); } }, 100); }
});
$('#geoList').addEventListener('change', async e => { const al = e.target.dataset.geoalert; if (al) { try { GEO.st = await api('/api/geofences', {action:'alertHere', id:al, on:e.target.checked}); toast(e.target.checked ? 'Alerts for it are on here. What\'s inside now doesn\'t alert.' : 'Alerts for it are off here.'); } catch(x){ toast(x.message, true); } return; } const id = e.target.dataset.geoon; if (!id) return; const f = Object.assign({}, GEO.st.fences.find(x => x.id === id), {off:!e.target.checked}); try { GEO.st = await api('/api/geofences', {action:'save', fence:f}); GEO.draw(); } catch(x){ toast(x.message, true); } });
document.addEventListener('click', e => {
  const g = e.target.closest('[data-geogo]'); if (g) { e.preventDefault(); const [la, lo] = g.dataset.geogo.split(',').map(Number); go('map'); setTimeout(() => MAP.map && MAP.map.setView([la, lo], Math.max(MAP.map.getZoom(), 14)), 100); }
  const x = e.target.closest('[data-geox]'); if (x) { e.preventDefault(); x.closest('.note').remove(); }
});
$('#gTest').onclick = () => GEO.testChimes();
