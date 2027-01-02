/* ================================================ GPS FEED (3.65.0) */
// A GPS receiver on this computer: where the station is, the satellites, the time, the track, and sharing with linked CommsUnits.
// The host does the work (src/host/GpsFeed.cs), so it goes on with the window closed; this shows it.
const GPSF = {
  d:null, warned:false, t:null, layer:null, marks:{}, dragged:0, isLat:null,
  SYS:{G:['GPS', '#69BE28'], R:['GLONASS', '#F0B03C'], E:['Galileo', '#62C6D3'], C:['BeiDou', '#C39BFF'], J:['QZSS', '#FF8FB1'], S:['SBAS', '#A3B5CE']},
  on(){ return !!(this.d && this.d.cfg.com); }, piOn(){ return !!(this.d && this.d.pi); },
  shown(){ const p = $('#gpsPanel'); return !!(p && p.offsetParent); },
  peersWith(){ return ((this.d || {}).peers || []).filter(p => p.gps && p.gps.has && !p.gone && p.age < 150000); },
  async load(){ let r; try { r = await api('/api/gpsfeed' + (this.shown() && !document.hidden ? '?watch=1' : '')); } catch(e){ return; } this.take(r); },
  take(r){
    (r.peers || []).forEach(p => { if (p.gps && p.gps.pi) { p.unit = p.name || p.call; p.name = 'Sky Harbor at ' + p.unit; } });   // 3.96.0: not its own GPS: one on a Pi it reads, passed on
    const was = this.said, now = JSON.stringify([this.status.call({d:r}), r.hint, r.pi && this.piStatus(r.pi)]); this.d = r; this.said = now; this.apply(); if (this.shown()) this.render();
    this.mini(); GPSW.forEach(f => f());
    if (was && was !== now && $('#connPanel') && $('#connPanel').offsetParent) this.recard();
    const c = r.clock, big = c.off != null && Math.abs(c.off) > 10000, bad = !big && c.off != null && Math.abs(c.off) > 1000 && r.cfg.clock === 'warn' && (this.on() || this.peersWith().length > 0); CLKN.show();
    if (bad && !this.warned) { this.warned = true; toast('This computer\'s clock is ' + this.offText(c.off) + ', by ' + this.byText(c.src) + '. See Configuration, Radios and feeds, GPS.', true); } if (!bad) this.warned = false;
  },
  async set(o){ try { this.take(await api('/api/gpsfeed', o)); if ('com' in o || 'pi' in o) { CONN.render(); CFM.roll(); } return true; } catch(e){ toast(e.message, true); await this.load(); return false; } },
  // How often: every second while its window is open, every 2 seconds with a GPS, 5 with one on a Pi, else every 15 (a linked one may show up)
  loop(){ clearTimeout(this.t); this.t = setTimeout(async () => { if (!document.hidden || this.on()) await this.load(); this.loop(); }, this.shown() ? 1000 : this.on() ? 2000 : this.piOn() ? 5000 : 15000); },
  byText(s){ return s === 'this GPS' || s === 'internet time' || s === 'the Pi\'s GPS' ? s : 'the time at ' + s; },
  offText(ms){ const s = Math.abs(ms) / 1000; return s < .3 ? 'right on' : (s < 10 ? s.toFixed(1) + ' s' : s < 120 ? Math.round(s) + ' s' : s < 7200 ? Math.round(s / 60) + ' min' : Math.round(s / 3600) + ' h') + (ms > 0 ? ' slow' : ' fast'); },
  // 3.96.0: every GPS CommsUnit knows, for the lists that read a position once: this computer's, a Pi's, and linked CommsUnits'
  known(){ return this.sources().filter(p => !this.old(p)).map(p => [p.id, (p.id ? p.name || p.call : 'GPS on this computer') + (p.gps.fix ? '' : ' (no fix now)')]); },
  spot(id){ const p = this.sources().find(q => q.id === id); if (!p) return null; const g = p.id ? this.far(p) : this.d; return g.fix && g.lat != null ? {lat:+g.lat, lon:+g.lon, alt:g.alt != null ? +g.alt : null, sats:p.id ? g.inUse : this.d.inUse, source:p.id ? p.name || p.call : 'GPS on this computer', away:!!p.id} : null; },
  // ---- the station's place, and linked CommsUnits that share theirs
  apply(){
    const d = this.d, src = d.cfg.com && d.cfg.follow ? d : d.cfg.posFrom === 'pi' ? (d.pi && d.pi.pos) : d.cfg.posFrom ? ((d.peers.find(p => p.id === d.cfg.posFrom) || {}).gps || {}) : null;
    if (src && src.lat != null && !(typeof DEMO !== 'undefined' && DEMO.playing) && (MY.lat !== src.lat || MY.lon !== src.lon)) {
      MY.lat = src.lat; MY.lon = src.lon; try { MAP.mine(); } catch(e){ QUIET(e); }
      if (this.isLat == null) this.isLat = [MY.lat, MY.lon]; else if (distKm(this.isLat[0], this.isLat[1], MY.lat, MY.lon) > 15) { this.isLat = [MY.lat, MY.lon]; if (ISTX.st && ISTX.st.rxConn) ISF.apply(true).catch(QUIET); }   // APRS-IS sends what's around here
      if (d.fix && d.spd > 0 && MAP.map && !MAP.follow && Date.now() - this.dragged > 60000 && $('#mapBox').offsetParent && !MAP.map.getBounds().pad(-.15).contains([MY.lat, MY.lon])) MAP.map.panTo([MY.lat, MY.lon]);   // keep yourself in view
    }
    this.drawPeers();
  },
  drawPeers(){
    if (!MAP.map || typeof L === 'undefined') return;
    if (!this.layer) { this.layer = L.layerGroup().addTo(MAP.map); MAP.map.on('dragstart', () => { this.dragged = Date.now(); }); }
    const want = {}; if ($('#mapAprs').checked) this.peersWith().forEach(p => { if (p.gps.lat != null && (!p.gps.pi || p.gps.here) && p.id !== this.d.cfg.posFrom) want[p.id] = p; });
    Object.keys(this.marks).forEach(k => { if (!want[k]) { this.layer.removeLayer(this.marks[k]); delete this.marks[k]; } });
    Object.values(want).forEach(p => {
      const g = p.gps, mv = g.spd > 0, z = 22, html = `<span class="gpsunit"><svg width="${z}" height="${z}" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10.5" fill="#0E1A2B" stroke="${g.fix ? '#69BE28' : '#A3B5CE'}" stroke-width="2"/>${mv ? `<path d="M12 4L17 18L12 15L7 18Z" fill="#fff" transform="rotate(${+g.crs} 12 12)"/>` : '<circle cx="12" cy="12" r="4" fill="#fff"/>'}</svg></span>` + MAP.lab('<span class="nm">' + esc(p.unit || p.name) + '</span>', z);
      const icon = L.divIcon({className:'aprs commsunit', html, iconSize:[z, z], iconAnchor:[z / 2, z / 2]}), at = [g.lat, g.lon];
      if (this.marks[p.id]) { this.marks[p.id].setLatLng(at); if (this.marks[p.id]._h !== html) this.marks[p.id].setIcon(icon); } else this.marks[p.id] = L.marker(at, {icon, zIndexOffset:1200, title:(p.unit || p.name) + ' (linked CommsUnit)'}).bindPopup('').addTo(this.layer);
      this.marks[p.id]._h = html; this.marks[p.id].setPopupContent(`<b>${esc(p.unit || p.name)}</b><br>${esc(p.call || '')}<br>Linked CommsUnit, by ${p.unit ? 'the GPS on its Pi' : 'its own GPS'}<br>${esc(this.peerLine(p))}<br>${g.lat.toFixed(5)}, ${g.lon.toFixed(5)}`);
    });
  },
  spdText(kn){ return UNITS === 'km' ? Math.round(kn * 1.852) + ' km/h' : Math.round(kn * 1.151) + ' mph'; },
  peerLine(p){ const g = p.gps || {}; return !g.has ? 'No GPS of its own' : !g.fix ? 'No fix right now' : (g.mode === 3 ? '3D fix, ' : 'Fix, ') + g.sats + ' satellites, ' + (g.spd > 0 ? 'moving ' + compass(g.crs) + ', ' + this.spdText(g.spd) : 'stopped'); },
  // ---- the card under Feeds and links
  status(){
    const d = this.d; if (!d) return ['', '']; if (d.state === 'lost') return ['bad', '● Unplugged (' + d.cfg.com + ')']; if (d.state === 'error' || d.state === 'quiet') return ['bad', '● ' + d.detail.charAt(0).toUpperCase() + d.detail.slice(1)];
    if (d.state !== 'ok') return ['', '○ Starting…']; return d.fix ? ['ok', '● ' + (d.mode === 3 ? '3D fix' : 'Fix') + ', ' + d.inUse + ' satellites in use'] : ['bad', '● No fix yet, ' + d.sats.length + ' satellites in view'];
  },
  // Its card keeps up without drawing the others again, unless it now works or no longer does
  recard(){
    for (const [on, name, [k, t], hint] of [[this.on(), 'GPS', this.status(), this.d.hint || ''], [this.piOn(), 'GPS on Sky Harbor', this.piStatus(), '']]) {
      if (!on) continue; const c = $(`[data-conn="feed:${name}"]`), s = c && c.querySelector('.cc-st > span');
      if (!s || s.className !== k || s.dataset.hint !== hint) { CONN.render(); return; } s.textContent = t; const m = c.querySelector('.cc-sum span'); if (m) m.textContent = t;
    }
  },
  // ---- 3.83.0: a GPS on a Pi SkyHarbor Feeder, read over the network (src/host/PiGps.cs). Shown like a linked station's.
  PI:{lost:'Unplugged', quiet:'Not sending', error:'Not working', stopped:'Reader stopped', starting:'Starting'},
  piStatus(q = (this.d || {}).pi){
    if (!q) return ['', '']; const why = q.detail ? ': ' + q.detail : ''; if (q.state === 'connecting') return ['', '○ Connecting…']; if (q.state === 'none') return ['bad', '● ' + q.detail]; if (q.state === 'away') return ['bad', '● The Pi isn\'t answering' + why];
    if (q.state !== 'ok') return [q.state === 'starting' ? '' : 'bad', (q.state === 'starting' ? '○ ' : '● ') + {lost:'Its GPS is unplugged', quiet:'Nothing comes from its GPS', error:'Its GPS isn\'t working' + why, stopped:'Its GPS reader isn\'t running', starting:'Its GPS is starting'}[q.state]];
    return q.fix ? ['ok', '● ' + (q.mode === 3 ? '3D fix' : q.mode === 2 ? '2D fix' : 'Fix') + ', ' + q.inUse + ' satellites in use'] : ['bad', '● No fix, ' + q.sats.length + ' satellites in view'];
  },
  piSrc(){ const q = this.d.pi; return q && q.age != null && q.state !== 'none' ? {id:'pi', name:'Sky Harbor', pi:q, gone:q.state === 'away' && q.age > 30000, age:q.age, gps:{has:true, fix:q.fix, mode:q.mode, sats:q.inUse, spd:q.spd, crs:q.crs}} : null; },
  piRender(){
    const q = this.d.pi, i = $('#gpsPi'), c = $('#gpsPiPos'), own = this.on() && this.d.cfg.follow, [k, t] = this.piStatus(); if (!i.dataset.touched && i !== document.activeElement) i.value = q ? q.host : '';
    $('#gpsPiRemove').hidden = !q; $('#gpsPiPosBox').hidden = !q; $('#gpsPiState').hidden = !q; $('#gpsPiState').className = 'state ' + k; const say = t + (q && q.state === 'ok' && q.name ? '. Receiver: ' + q.name : ''); if ($('#gpsPiState').textContent !== say) $('#gpsPiState').textContent = say;
    c.checked = this.d.cfg.posFrom === 'pi'; c.disabled = own; $('#gpsPiPosS').textContent = own ? 'This computer\'s own GPS sets it now, with Follow me on the map.' : 'Only when both are at the same place: it\'s where the Pi is, not where this computer is.' + (c.checked && q && !q.pos ? ' Waiting for its first fix.' : '');
  },
  addPi(){ CFM.show('radio'); CFM.openSection('GPS'); this.load().then(() => { this.render(); $('#gpsPiBox').scrollIntoView({block:'center'}); $('#gpsPi').focus(); }); },
  useBtn(h){ return h ? `<span>The same kind of device is on ${esc(h)}.</span><button class="btn sm" type="button" data-gpsuse="${esc(h)}">Use ${esc(h)}</button>` : ''; },
  card(card){
    const d = this.d; if (!d) return ''; const out = [];
    if (this.on()) { const [k, t] = this.status(); out.push(card('GPS', 'Position and time', 'Receiver on ' + esc(d.cfg.com), 'radio:GPS', `<span class="${k}" data-hint="${esc(d.hint || '')}">${esc(t)}</span>${this.useBtn(d.hint)}`, d.state !== 'ok')); }
    if (this.piOn()) { const [k, t] = this.piStatus(); out.push(card('GPS on Sky Harbor', 'Satellites', 'From ' + esc(d.pi.host), 'radio:GPS', `<span class="${k}" data-hint="">${esc(t)}</span>`, k === 'bad')); }
    else if (!this.on()) this.peersWith().slice(0, 1).forEach(p => out.push(card('GPS from ' + esc(p.name), 'Position and time', 'Shared by a linked CommsUnit', 'radio:GPS', `<span class="${p.gps.fix ? 'ok' : 'bad'}">● ${esc(this.peerLine(p))}</span>`, !p.gps.fix)));
    return out.join('');
  },
  // ---- 3.76.0: whose sky it is. Every linked CommsUnit that shares its GPS can be looked at; it's only looking, this station stays where it is.
  pickSrc:(() => { try { return localStorage.getItem('dws.skyFrom') || ''; } catch(e){ return ''; } })(), away:false,
  sources(){
    const d = this.d; if (!d) return []; const own = this.on() ? [{id:'', name:'This computer', gps:{has:true, fix:d.state === 'ok' && d.fix, mode:d.mode, sats:d.inUse, spd:d.spd, crs:d.crs}}] : [];
    const pi = this.piSrc(), q = d.pi;   // the Pi read here, passed on by another one that reads it too, is listed once
    return own.concat(pi ? [pi] : [], d.peers.filter(p => p.gps && p.gps.has && !(p.gps.pi && pi && q.lat != null && p.gps.lat != null && distKm(q.lat, q.lon, p.gps.lat, p.gps.lon) < .1)));
  },
  old(p){ return !!p.id && (p.gone || p.age > 150000); },
  src(){ const l = this.sources(); return l.find(p => p.id === this.pickSrc) || l.find(p => !p.id) || l.find(p => !this.old(p)) || l[0] || null; },
  setSrc(id){ this.pickSrc = id; try { localStorage.setItem('dws.skyFrom', id); } catch(e){ QUIET(e); } this.render(); this.mini(); },
  ago(ms){ const m = Math.max(1, Math.round(ms / 60000)); return m < 60 ? m + ' min ago' : Math.round(m / 60) + ' h ago'; },
  // A linked GPS the way this computer's own is described
  far(p){
    if (p.pi) { const q = p.pi, old = this.old(p), dead = q.state !== 'ok' && q.state !== 'away'; return {far:'pi', name:p.name, state:dead ? q.state : 'ok', bad:old ? '' : this.PI[q.state] || '', fix:q.fix, mode:q.mode, sats:q.sats, inUse:q.inUse, spd:q.spd, crs:q.crs, lat:q.lat, lon:q.lon, old, age:q.age, noSky:false}; }
    const g = p.gps, sats = (g.sky || '').split(';').filter(Boolean).map(x => { const [k, el, az, db, use] = x.split(' '); return {s:k[0], n:+k.slice(1), el:+el, az:+az, db:+db, use:use === '1'}; });
    return {far:p.id, name:p.name || p.call || 'A linked CommsUnit', state:'ok', fix:!!g.fix, mode:g.mode, sats, inUse:g.sats, spd:g.spd || 0, crs:g.crs || 0, lat:g.lat, lon:g.lon, old:this.old(p), age:p.age, noSky:g.sky == null};
  },
  srcLine(p){ return !p.id && this.d.state !== 'ok' ? this.status()[1].replace(/^\S /, '') : p.pi && !this.old(p) && p.pi.state !== 'ok' ? this.piStatus()[1].replace(/^\S /, '') : this.old(p) ? 'Last heard ' + this.ago(p.age) : this.peerLine(p); },
  // ---- 3.69.0: the small sky view in the top bar, left of the clock: this computer's GPS, else the linked one picked. Drawn like the view picked in the GPS window (3.76.0).
  mini(){
    const b = $('#chipSky'), me = this.d; if (!b || !me) return; const p = this.on() ? null : this.src(); if (!this.on() && !p) { if (!b.hidden) { b.hidden = true; this.fit(); } return; }
    const d = p ? this.far(p) : me, ok = d.state === 'ok', sats = ok ? d.sats.filter(s => s.el >= 0 && s.az >= 0) : [], n = d.sats.length, use = d.sats.filter(s => s.use).length, kind = d.mode === 3 ? '3D fix' : d.mode === 2 ? '2D fix' : 'Fix';
    const [k, a, t] = p ? (d.old ? ['warn', '⚠ ' + this.ago(d.age), d.name] : d.bad ? ['bad', '⚠ ' + d.bad, d.name] : !d.fix ? ['warn', '⚠ No fix', d.name] : ['', kind, d.name]) : d.state === 'lost' ? ['bad', '⚠ Unplugged', d.cfg.com] : d.state === 'starting' ? ['', 'GPS', 'Starting…'] : !ok ? ['bad', '⚠ GPS', 'Not working'] : !d.fix ? ['warn', '⚠ No fix', n + ' in view'] : ['', kind, use + ' of ' + n];
    const tip = p ? 'GPS at ' + d.name + ': ' + (d.old ? 'last heard ' + this.ago(d.age) : d.bad ? d.bad.toLowerCase() : !d.fix ? 'no fix, ' + n + ' satellites in view' : kind + ', ' + (d.noSky ? d.inUse + ' satellites in use' : use + ' of ' + n + ' satellites in use')) + '. Click for the GPS window.'
      : 'GPS: ' + (d.state === 'lost' ? 'unplugged (' + d.cfg.com + ')' : d.state === 'starting' ? 'starting' : !ok ? d.detail : !d.fix ? 'no fix, ' + n + ' satellites in view' : a + ', ' + use + ' of ' + n + ' satellites in use') + '. Click for the GPS window.';
    const h = SKY.small(sats, k, d.fix && !d.old, p ? d : {lat:MY.lat != null ? MY.lat : d.lat, lon:MY.lon != null ? MY.lon : d.lon}) + `<span><b>${esc(a)}</b><br><small>${esc(t)}</small></span>`;
    if (b.dataset.h !== h) { b.dataset.h = h; b.innerHTML = h; b.className = 'skyb ' + k; } if (b.title !== tip) { b.title = tip; b.setAttribute('aria-label', tip); }
    const w = a + (p ? t : t.length); if (b.hidden || this.fitW !== w) { b.hidden = false; this.fitW = w; this.away = !!p; this.fit(); }
  },
  // The top bar stays as tall as it is without the sky view: its words go first, then the line under the page's name is shortened.
  // With a linked GPS the words say which station, so that line gives way first.
  fit(){
    const b = $('#chipSky'), e = $('.top'), sub = $('#pageSub'); if (!b || !e.offsetHeight) return; const step = i => { [1, 2, 3, 4, 5].forEach(j => e.classList.toggle('sky' + j, j === i)); };
    step(0); sub.title = ''; if (b.hidden) return; b.hidden = true; const tall = e.offsetHeight; b.hidden = false;
    for (const i of this.away ? [0, 4, 5, 1, 2, 3] : [0, 1, 2, 3]) { step(i); if (e.offsetHeight <= tall) break; } if (sub.scrollHeight > sub.clientHeight + 2) sub.title = sub.textContent;
  },
  // ---- its window
  ports(){
    const s = $('#gpsCom'), cur = this.d.cfg.com, like = p => /GPS|GNSS|u-?blox/i.test(p.desc || '') || /^1546:/.test(p.usb || '');
    const l = DEV.ports.filter(p => p.present !== false && !p.bt).sort((a, b) => like(b) - like(a)), was = s.dataset.touched ? s.value : cur;
    const h = '<option value="">Pick its COM port</option>' + l.map(p => `<option value="${esc(p.port)}">${esc(p.desc || p.port)}${like(p) ? ' (looks like a GPS)' : ''}</option>`).join('') + (cur && !l.some(p => p.port === cur) ? `<option value="${esc(cur)}">${esc(cur)}${this.d.state === 'lost' ? ' (not connected now)' : ''}</option>` : ''); if (s === document.activeElement && s.dataset.h === h) return; if (s.dataset.h !== h) { s.dataset.h = h; s.innerHTML = h; }   // open or not, it shows what's plugged in now
    s.value = was || (l[0] && like(l[0]) ? l[0].port : ''); if (!s.dataset.touched) $('#gpsBaud').value = String(this.d.cfg.baud || 0);
  },
  render(){
    const d = this.d; if (!d || !$('#gpsPanel')) return; try { beaconVis(); } catch(e){ QUIET(e); } const on = this.on(), shared = this.peersWith(), c = d.clock, own = on && d.state === 'ok', from = this.sources(), p = this.src(), x = p && p.id ? this.far(p) : null;
    if (!devLoaded && !this.dl) { this.dl = true; loadDevices().then(() => { this.dl = false; this.ports(); }); } else this.ports();
    $('#gpsRemove').hidden = !on; $('#gpsLive').hidden = !on || !!x; $('#sky3').hidden = !p; if (on) this.adding = false; $('#gpsPick').hidden = !on && !!p && !this.adding;
    const sb = $('#gpsFrom3'), sh = !p || (on && from.length < 2) ? '' : from.map(q => `<button type="button" data-skyfrom="${esc(q.id)}" aria-pressed="${q === p}"><i class="${this.old(q) ? 'old' : q.gps.fix ? '' : 'nofix'}"></i><b>${esc(q.name || q.call)}</b><small>${esc(this.srcLine(q))}</small></button>`).join('') + (on || this.adding ? '' : '<button type="button" class="add" data-skyadd><b>Add a GPS here</b><small>To this computer</small></button>');
    sb.hidden = !sh; if (sb._h !== sh) { const f = sb.contains(document.activeElement) ? document.activeElement.dataset : null; sb._h = sh; sb.innerHTML = sh; if (f) { const e = f.skyfrom != null ? [...sb.children].find(q => q.dataset.skyfrom === f.skyfrom) : sb.querySelector('[data-skyadd]'); if (e) e.focus(); } }
    const say = !p || !sh ? '' : x ? 'From ' + x.name + (x.old ? ', ' + this.ago(x.age) : '') : 'From this computer'; if ($('#skyFrom').textContent !== say) $('#skyFrom').textContent = say; $('#gpsBoth').hidden = !on && !shared.length && !this.piOn(); $('#gpsShareBox').hidden = !on && !this.piOn();
    this.piRender(); $('#gpsClockBox').hidden = !on && !shared.some(q => !q.gps.pi);
    $('#gpsSrc').textContent = x && x.far === 'pi' ? 'You\'re seeing the sky over the Pi at ' + d.pi.host + ', from its GPS.' + (on ? ' This computer\'s own GPS keeps running.' : d.cfg.posFrom === 'pi' ? ' This station uses its position.' : ' This station stays where it is.') : x ? (on ? 'You\'re seeing the sky over ' + x.name + ', from its GPS. This computer\'s own GPS keeps running.' : 'This station has no GPS of its own. You\'re seeing the sky over ' + x.name + ', from its GPS.') : own ? `Receiver on ${d.cfg.com}, ${d.baud} baud. Updated every second.` : 'A USB GPS receiver gives CommsUnit your position and the exact time, with no internet needed.';
    const st = this.status(), note = x ? (x.old ? 'Nothing heard from ' + x.name + ' since ' + this.ago(x.age) + '. This is the last it sent.' : x.bad ? x.name + ': ' + this.piStatus()[1].replace(/^\S /, '') + '.' : x.noSky ? x.name + ' runs an older CommsUnit. Update it to 3.76.0 or newer to see its satellites.' : '') : on && st[0] === 'bad' ? (d.state === 'lost' ? d.cfg.com + ' isn\'t there. ' + (d.hint ? 'The same kind of device is on ' + d.hint + '. If that\'s the GPS, pick it below and press Save.' : 'Plug the receiver in and it starts by itself, on another COM port too if Windows can tell it\'s a GPS.') : d.state === 'ok' ? 'The GPS has no fix right now. Give the receiver a clear view of the sky; the first fix can take a few minutes.' : d.detail.charAt(0).toUpperCase() + d.detail.slice(1) + '.') + (d.lat != null && d.cfg.follow ? ' Your position stays at the last good one.' : '') : c.note;
    $('#gpsNote').hidden = !note; $('#gpsNote').textContent = note || '';
    $$('[data-gps]').forEach(i => { if (i !== document.activeElement || !i.dataset.busy) i.checked = !!d.cfg[i.dataset.gps]; }); $('[data-gps=shareTime]').disabled = !d.cfg.share; $('[data-gps=shareTime]').closest('label').hidden = !on; $$('[name=gpsClock]').forEach(i => i.checked = i.value === d.cfg.clock);
    if (x) SKY.live(x); else if (on) this.live(d);
    $('#gpsClk').textContent = c.off == null ? 'Nothing to go by yet: no GPS or internet time.' : 'Now ' + this.offText(c.off) + ', by ' + this.byText(c.src) + '.' + (c.set && Date.now() - c.set < 864e5 ? ' Last set at ' + fmtTime(c.set) + '.' : '');
    $('#gpsSetT').textContent = on ? 'Set it from the GPS' : 'Set it from the shared GPS';
    $('#gpsClkSet').innerHTML = c.admin && d.cfg.clock === 'set' ? '<span style="color:var(--warn)">Windows didn\'t allow it: that takes administrator rights. CommsUnit has them when it runs as a Windows service. Otherwise, press Set the clock now and Windows asks you.</span>' : 'By itself, when it\'s more than half a second off. Needs administrator rights, which CommsUnit has as a Windows service.';
    $('#gpsSetNow').disabled = c.off == null;
    $('#gpsShS').textContent = !on ? (d.cfg.share ? 'They see the satellites and the position of the GPS on your Pi.' : 'Off: the GPS on your Pi stays with this CommsUnit.') : d.cfg.share ? 'They see where you are, live, with your speed and fix.' : 'Off: linked CommsUnits see only the place set under Basics.';
    const near = d.peers.filter(q => !q.gone); $('#gpsPeers').innerHTML = near.length ? near.map(p => { const g = p.gps, k = g && g.clk; return `<div class="gpeer"><b>${esc(p.unit || p.name || p.call)}</b><span class="${k != null && Math.abs(k) > 1000 ? 'bad' : ''}">${k == null ? '' : 'Clock ' + this.offText(k)}</span><span>${g ? (g.pi ? 'On its Pi: ' : '') + esc(this.peerLine(p)) : 'Runs an older CommsUnit'}</span><span>${g && k != null ? (g.clkSrc === 'own' ? 'By its own GPS' : 'By ' + esc(this.byText(g.clkSrc))) : ''}</span></div>`; }).join('') : '<p class="hint" style="margin:6px 0 0">No linked CommsUnits right now.</p>';
    const f = $('#gpsFrom'), pos = d.cfg.posFrom === 'pi' ? '' : d.cfg.posFrom; $('#gpsFromBox').hidden = (on && d.cfg.follow) || (!shared.length && !pos); if (f !== document.activeElement) { f.innerHTML = '<option value="">No, use the place set under Basics</option>' + (d.cfg.posFrom === 'pi' ? [{id:'pi', name:'No, use the Pi\'s position (set below)'}] : []).concat(shared, pos && !shared.some(p => p.id === d.cfg.posFrom) ? [{id:d.cfg.posFrom, name:(d.peers.find(p => p.id === d.cfg.posFrom) || {}).name || 'A CommsUnit that isn\'t linked now'}] : []).map(p => `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join(''); f.value = d.cfg.posFrom; }
  },
  live(d){
    const mv = d.fix && d.spd > 0; SKY.live(d);
    const c = d.clock, km = UNITS === 'km';
    $('#gpsKv').innerHTML = [['Position' + (d.fix ? '' : ' (last good)'), d.lat != null ? d.lat.toFixed(5) + ', ' + d.lon.toFixed(5) : '--', 1], ['Grid square', d.lat != null ? toGrid(d.lat, d.lon) : '--'], ['Altitude', d.alt != null ? (km ? Math.round(d.alt) + ' m' : Math.round(d.alt * 3.28084) + ' ft') : '--'], ['Speed', d.fix ? this.spdText(d.spd) : '--'], ['Direction', mv ? compass(d.crs) + ' ' + d.crs + '°' : d.fix ? 'Stopped' : '--'], ['Accuracy, about', d.acc != null ? '± ' + (km ? d.acc + ' m' : Math.round(d.acc * 3.28) + ' ft') : '--'], ['Satellites', d.sats.filter(s => s.use).length + ' of ' + d.sats.length + ' in use'], ['GPS time (UTC)', d.utc ? d.utc.slice(11, 19) : '--'], ['This PC\'s clock', c.off == null ? '--' : this.offText(c.off).replace(/^r/, 'R')]].map(q => `<div class="${q[2] ? 'wide' : ''}"><span>${esc(q[0])}</span><b>${esc(q[1])}</b></div>`).join('');
    $('#gpsBcn').textContent = !d.cfg.follow ? 'Needs Follow me on the map.' : !d.cfg.smart ? 'Off: beacons go out on the usual schedule, from where you are.' : (mv ? 'Moving: every 1½ to 10 minutes by speed, and at each turn.' : 'Parked: every 30 minutes. More often once you move.') + ' It uses your position beacon under APRS, so that has to be on.';
    $('#gpsTrk').textContent = (d.cfg.track ? 'Recording' : 'Off') + (d.track.pts ? ': ' + fmtDist(d.track.km) + ', ' + d.track.pts + (d.track.pts === 1 ? ' point' : ' points') + ' today.' : '.') + ' Kept on this computer for 30 days.';
  },
  piMoved(was){ if (was === 'pi' && this.d.cfg.posFrom !== 'pi') try { readStation(CF.text || ''); } catch(e){ QUIET(e); } },   // back to the place set under Basics
  add(port){ this.adding = true; CFM.show('radio'); CFM.openSection('GPS'); this.load().then(() => { this.render(); const s = $('#gpsCom'); if (port && [...s.options].some(o => o.value === port)) { s.value = port; s.dataset.touched = '1'; } s.focus(); }); }
};
$('#gpsCom').addEventListener('change', e => { e.target.dataset.touched = '1'; }); $('#gpsBaud').addEventListener('change', () => { $('#gpsCom').dataset.touched = '1'; });
$('#gpsSave').onclick = async () => { const com = $('#gpsCom').value; if (!com) { toast('Pick the GPS\'s COM port first.', true); return; } if (await GPSF.set({com, baud:$('#gpsBaud').value})) { delete $('#gpsCom').dataset.touched; toast('GPS saved. The first fix can take a few minutes.'); GPSF.loop(); } };
$('#gpsRemove').onclick = async () => { if (!await ASK.yes('Remove the GPS? The station goes back to the place set under Basics. Your recorded tracks stay.')) return; if (await GPSF.set({com:''})) { delete $('#gpsCom').dataset.touched; try { readStation(CF.text || ''); } catch(e){ QUIET(e); } toast('GPS removed.'); } };
$('#gpsPanel').addEventListener('change', async e => {
  const k = e.target.dataset.gps; if (k) { const on = e.target.checked; await GPSF.set({[k]:on}); if (k === 'follow' && !on) try { readStation(CF.text || ''); } catch(x){ QUIET(x); } }
  else if (e.target.name === 'gpsClock') await GPSF.set({clock:e.target.value});
  else if (e.target.id === 'gpsFrom') { const v = e.target.value; e.target.blur(); await GPSF.set({posFrom:v}); if (!v) try { readStation(CF.text || ''); } catch(x){ QUIET(x); } }
});
// 3.83.0: found the way the Feeder's drone list is: at the address typed, and at the receivers already in use
$('#gpsPi').oninput = e => { e.target.dataset.touched = '1'; $('#gpsPiNote').textContent = ''; };
$('#gpsPi').onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); $('#gpsPiSave').click(); } };
$('#gpsPiFind').onclick = async () => {
  const n = $('#gpsPiNote'), b = $('#gpsPiFind'); b.disabled = true; n.textContent = 'Looking…';
  try {
    const r = await api('/api/gpsfeed', {action:'findPi', url:$('#gpsPi').value.trim()});
    if (!r.host) n.textContent = 'No Sky Harbor answered at ' + r.tried + '. Type the Pi\'s address in the box and try again.';
    else if (!r.on) n.textContent = 'Found Sky Harbor at ' + r.host + ', but it has no GPS set up, or it\'s older than 2.16.0.';
    else { $('#gpsPi').value = r.host; $('#gpsPi').dataset.touched = '1'; n.textContent = 'Found a GPS at ' + r.host + '. Press Use this Pi.'; }
  } catch(e){ n.textContent = e.message; }
  b.disabled = false;
};
$('#gpsPiSave').onclick = async () => { const v = $('#gpsPi').value.trim(); if (!v) { toast('Type the Pi\'s address first, or press Find Sky Harbor.', true); return; } const was = GPSF.d && GPSF.d.cfg.posFrom; if (await GPSF.set({pi:v})) { delete $('#gpsPi').dataset.touched; $('#gpsPiNote').textContent = ''; GPSF.piMoved(was); GPSF.loop(); } };
$('#gpsPiRemove').onclick = async () => { const was = GPSF.d.cfg.posFrom; if (await GPSF.set({pi:''})) { delete $('#gpsPi').dataset.touched; $('#gpsPi').value = ''; GPSF.render(); GPSF.piMoved(was); toast('Removed. Nothing changed on the Pi.'); } };
$('#gpsPiPos').onchange = async e => { const on = e.target.checked; await GPSF.set({posFrom:on ? 'pi' : ''}); if (!on) GPSF.piMoved('pi'); };
// 3.90.0: a wrong clock makes times wrong in logs, chat and forms, here and at linked CommsUnits. Says so, and offers the fix; never fixes it by itself.
const CLKN = {
  show(){
    const el = $('#clkNote'), c = GPSF.d && GPSF.d.clock; if (!el || !c) return;
    const off = c.off, wrong = off != null && Math.abs(off) > 10000, odd = off == null ? ((HOSTCHIP.d || {}).peers || []).filter(p => p.state === 'connected' && Math.abs(p.skew || 0) > 10000) : [];
    const k = wrong ? 'me' : odd.length ? 'odd' : ''; if (!k) this.gone = ''; el.hidden = !k || this.gone === k; if (el.hidden) return;
    const h = wrong ? `<b>This computer's clock is ${esc(GPSF.offText(off))}</b>, by ${esc(GPSF.byText(c.src))}. Times in logs, chat and forms are wrong until it's fixed, and digital modes like FT8 won't work. Windows may ask for an administrator. <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm primary" data-clkfix>Fix the clock</button><button class="btn sm ghost" data-clkno>Not now</button></span>`
      : `<b>This computer's clock and ${esc(odd[0].name || odd[0].call)}'s are ${esc(GPSF.offText(odd[0].skew).replace(/ (slow|fast)$/, ''))} apart.</b> CommsUnit can't tell which is right: there's no internet time or GPS here. Check both clocks. <span class="row" style="display:inline-flex;gap:8px;margin-left:8px"><button class="btn sm ghost" data-clkno>OK</button></span>`;
    if (el.dataset.h !== h) { el.dataset.h = h; el.innerHTML = h; } this.k = k;
  },
  // For a linked CommsUnit's card: its clock, when this one's is known to be right.
  peer(p){ const c = GPSF.d && GPSF.d.clock; if (!p.skew || !c || c.off == null || p.state !== 'connected') return ''; const off = c.off - p.skew; return Math.abs(off) > 10000 ? `<div class="small" style="color:var(--warn);margin-top:6px">⚠ Its clock is ${esc(GPSF.offText(off))}. The link still works. Fix the clock on that computer.</div>` : ''; }
};
$('#clkNote').onclick = async e => { const b = e.target.closest('button'); if (!b) return; if ('clkno' in b.dataset) { CLKN.gone = CLKN.k; CLKN.show(); return; } b.disabled = true; if (await GPSF.set({action:'setClock'})) { toast('The clock is fixed.'); try { HOSTCHIP.show(await api('/api/links')); } catch(x){ QUIET(x); } CLKN.show(); } b.disabled = false; };
$('#gpsSetNow').onclick = async () => { if (await GPSF.set({action:'setClock'})) toast('The clock is set.'); };
$('#gpsNew').onclick = async () => { if (await ASK.yes('Start a new track? Today\'s track so far is put aside on this computer. Save it as a GPX file first if you want it.')) await GPSF.set({action:'newTrack'}); };
$('#gpsGpx').onclick = async () => {
  try {
    const t = await api('/api/gpsfeed', {action:'gpx'}), r = await api('/api/pick', {kind:'save', filter:'GPX track (*.gpx)|*.gpx', initial:'track-' + new Date().toISOString().slice(0, 10) + '.gpx'});
    const path = r.unsupported ? 'track.gpx' : r.path; if (!path) return; await api('/api/write', {path, text:t.text}); toast('Saved ' + path);
  } catch(e){ toast(e.message, true); }
};
$('#gpsFrom3').onclick = e => { const b = e.target.closest('button'); if (!b) return; if ('skyadd' in b.dataset) GPSF.add(); else GPSF.setSrc(b.dataset.skyfrom); };
$('#chipSky').onclick = () => { go('setup'); CFM.show('radio'); CFM.openSection('GPS'); GPSF.load(); };
new MutationObserver(() => GPSF.fit()).observe($('#pageSub'), {childList:true, characterData:true, subtree:true});
{ let w = ''; new ResizeObserver(() => { const n = [$('.top'), $('#topChips'), $('#chipClock')].map(e => e.offsetWidth).join(); if (n !== w) { w = n; GPSF.fit(); } }).observe($('.top')); new ResizeObserver(() => GPSF.fit()).observe($('#chipClock')); }
setTimeout(() => { GPSF.load().then(() => { try { if ($('#connPanel').offsetParent) CONN.render(); } catch(e){ QUIET(e); } GPSF.loop(); }); }, 1800);
SAVE.rule('#gpsSave', () => $('#gpsCom').value ? '' : 'Pick the GPS\'s COM port first.');
