/* ================================================ GPS FEED (3.65.0) */
// A GPS receiver on this computer: where the station is, the satellites, the time, the track, and sharing with linked CommsUnits.
// The host does the work (src/host/GpsFeed.cs), so it goes on with the window closed; this shows it.
const GPSF = {
  d:null, pick:null, warned:false, t:null, layer:null, marks:{}, dragged:0, isLat:null,
  SYS:{G:['GPS', '#69BE28'], R:['GLONASS', '#F0B03C'], E:['Galileo', '#62C6D3'], C:['BeiDou', '#C39BFF'], J:['QZSS', '#FF8FB1'], S:['SBAS', '#A3B5CE']},
  on(){ return !!(this.d && this.d.cfg.com); },
  shown(){ const p = $('#gpsPanel'); return !!(p && p.offsetParent); },
  peersWith(){ return ((this.d || {}).peers || []).filter(p => p.gps && p.gps.has && p.age < 150000); },
  async load(){ let r; try { r = await api('/api/gpsfeed'); } catch(e){ return; } this.take(r); },
  take(r){
    const was = this.said, now = JSON.stringify([this.status.call({d:r}), r.hint]); this.d = r; this.said = now; this.apply(); if (this.shown()) this.render();
    this.mini();
    if (was && was !== now && $('#connPanel') && $('#connPanel').offsetParent) this.recard();
    const c = r.clock, bad = c.off != null && Math.abs(c.off) > 1000 && r.cfg.clock === 'warn';
    if (bad && !this.warned) { this.warned = true; toast('This computer\'s clock is ' + this.offText(c.off) + ', by ' + (c.src === 'this GPS' ? 'the GPS' : 'the GPS at ' + c.src) + '. See Configuration, Connections, GPS.', true); } if (!bad) this.warned = false;
  },
  async set(o){ try { this.take(await api('/api/gpsfeed', o)); if ('com' in o) { CONN.render(); CFM.roll(); } return true; } catch(e){ toast(e.message, true); await this.load(); return false; } },
  // How often: every second while its window is open, every 2 seconds with a GPS, else every 15 (a linked one may show up)
  loop(){ clearTimeout(this.t); this.t = setTimeout(async () => { if (!document.hidden || this.on()) await this.load(); this.loop(); }, this.shown() ? 1000 : this.on() ? 2000 : 15000); },
  offText(ms){ const s = Math.abs(ms) / 1000; return s < .3 ? 'right on' : (s < 10 ? s.toFixed(1) + ' s' : s < 120 ? Math.round(s) + ' s' : s < 7200 ? Math.round(s / 60) + ' min' : Math.round(s / 3600) + ' h') + (ms > 0 ? ' slow' : ' fast'); },
  // ---- the station's place, and linked CommsUnits that share theirs
  apply(){
    const d = this.d, src = d.cfg.com && d.cfg.follow ? d : d.cfg.posFrom ? ((d.peers.find(p => p.id === d.cfg.posFrom) || {}).gps || {}) : null;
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
    const want = {}; if ($('#mapAprs').checked) this.peersWith().forEach(p => { if (p.gps.lat != null && p.id !== this.d.cfg.posFrom) want[p.id] = p; });
    Object.keys(this.marks).forEach(k => { if (!want[k]) { this.layer.removeLayer(this.marks[k]); delete this.marks[k]; } });
    Object.values(want).forEach(p => {
      const g = p.gps, mv = g.spd > 0, z = 22, html = `<span class="gpsunit"><svg width="${z}" height="${z}" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10.5" fill="#0E1A2B" stroke="${g.fix ? '#69BE28' : '#A3B5CE'}" stroke-width="2"/>${mv ? `<path d="M12 4L17 18L12 15L7 18Z" fill="#fff" transform="rotate(${+g.crs} 12 12)"/>` : '<circle cx="12" cy="12" r="4" fill="#fff"/>'}</svg></span>` + MAP.lab('<span class="nm">' + esc(p.name) + '</span>', z);
      const icon = L.divIcon({className:'aprs commsunit', html, iconSize:[z, z], iconAnchor:[z / 2, z / 2]}), at = [g.lat, g.lon];
      if (this.marks[p.id]) { this.marks[p.id].setLatLng(at); if (this.marks[p.id]._h !== html) this.marks[p.id].setIcon(icon); } else this.marks[p.id] = L.marker(at, {icon, zIndexOffset:1200, title:p.name + ' (linked CommsUnit)'}).bindPopup('').addTo(this.layer);
      this.marks[p.id]._h = html; this.marks[p.id].setPopupContent(`<b>${esc(p.name)}</b><br>${esc(p.call || '')}<br>Linked CommsUnit, by its own GPS<br>${esc(this.peerLine(p))}<br>${g.lat.toFixed(5)}, ${g.lon.toFixed(5)}`);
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
    const c = $(`[data-conn="feed:GPS"]`), [k, t] = this.status(), s = c && c.querySelector('.cc-st > span'); if (!this.on()) return;
    if (!s || s.className !== k || s.dataset.hint !== (this.d.hint || '')) CONN.render(); else { s.textContent = t; const m = c.querySelector('.cc-sum span'); if (m) m.textContent = t; }
  },
  useBtn(h){ return h ? `<span>The same kind of device is on ${esc(h)}.</span><button class="btn sm" type="button" data-gpsuse="${esc(h)}">Use ${esc(h)}</button>` : ''; },
  card(card){
    const d = this.d; if (!d) return ''; const out = [];
    if (this.on()) { const [k, t] = this.status(); out.push(card('GPS', 'Position and time', 'Receiver on ' + esc(d.cfg.com), 'radio:GPS', `<span class="${k}" data-hint="${esc(d.hint || '')}">${esc(t)}</span>${this.useBtn(d.hint)}`, d.state !== 'ok')); }
    else this.peersWith().slice(0, 1).forEach(p => out.push(card('GPS from ' + esc(p.name), 'Position and time', 'Shared by a linked CommsUnit', 'radio:GPS', `<span class="${p.gps.fix ? 'ok' : 'bad'}">● ${esc(this.peerLine(p))}</span>`, !p.gps.fix)));
    return out.join('');
  },
  // ---- 3.69.0: the small sky view in the top bar, left of the clock. Only for a GPS on this computer: a linked one doesn't send its satellites.
  mini(){
    const b = $('#chipSky'), d = this.d; if (!b) return; if (!this.on()) { if (!b.hidden) { b.hidden = true; this.fit(); } return; }
    const ok = d.state === 'ok', sats = ok ? d.sats.filter(s => s.el >= 0 && s.az >= 0) : [], n = d.sats.length, use = d.sats.filter(s => s.use).length;
    const [k, a, t] = d.state === 'lost' ? ['bad', '⚠ Unplugged', d.cfg.com] : d.state === 'starting' ? ['', 'GPS', 'Starting…'] : !ok ? ['bad', '⚠ GPS', 'Not working'] : !d.fix ? ['warn', '⚠ No fix', n + ' in view'] : ['', d.mode === 3 ? '3D fix' : d.mode === 2 ? '2D fix' : 'Fix', use + ' of ' + n];
    const tip = 'GPS: ' + (d.state === 'lost' ? 'unplugged (' + d.cfg.com + ')' : d.state === 'starting' ? 'starting' : !ok ? d.detail : !d.fix ? 'no fix, ' + n + ' satellites in view' : a + ', ' + use + ' of ' + n + ' satellites in use') + '. Click for the GPS window.';
    const h = `<svg width="46" height="46" viewBox="0 0 46 46" aria-hidden="true"><circle cx="23" cy="23" r="${k ? 21.5 : 22}" fill="#0E2036" stroke="${k === 'bad' ? '#F26B5B' : k ? '#F0B03C' : '#4A6C99'}" stroke-width="${k ? 2 : 1}"/><circle cx="23" cy="23" r="11" fill="none" stroke="#2E4A6F"/><path d="M23 1V45M1 23H45" stroke="#2E4A6F"/>`
      + sats.map(s => { const r = 19.5 * (90 - s.el) / 90, z = s.az * Math.PI / 180, c = (this.SYS[s.s] || [0, '#A3B5CE'])[1]; return `<circle cx="${(23 + r * Math.sin(z)).toFixed(1)}" cy="${(23 - r * Math.cos(z)).toFixed(1)}" r="2.6" fill="${s.use && d.fix ? c : '#0E2036'}" stroke="${c}"/>`; }).join('') + `</svg><span><b>${esc(a)}</b><br><small>${esc(t)}</small></span>`;
    if (b.dataset.h !== h) { b.dataset.h = h; b.innerHTML = h; b.className = 'skyb ' + k; } if (b.title !== tip) { b.title = tip; b.setAttribute('aria-label', tip); }
    const w = a + t.length; if (b.hidden || this.fitW !== w) { b.hidden = false; this.fitW = w; this.fit(); }
  },
  // The top bar stays as tall as it is without the sky view: its words go first, then the line under the page's name is shortened
  fit(){
    const b = $('#chipSky'), e = $('.top'), sub = $('#pageSub'); if (!b || !e.offsetHeight) return; const step = i => { [1, 2, 3].forEach(j => e.classList.toggle('sky' + j, j === i)); };
    step(0); sub.title = ''; if (b.hidden) return; b.hidden = true; const tall = e.offsetHeight; b.hidden = false;
    for (let i = 0; i < 4; i++) { step(i); if (e.offsetHeight <= tall) break; } if (sub.scrollHeight > sub.clientHeight + 2) sub.title = sub.textContent;
  },
  // ---- its window
  ports(){
    const s = $('#gpsCom'), cur = this.d.cfg.com, like = p => /GPS|GNSS|u-?blox/i.test(p.desc || '') || /^1546:/.test(p.usb || '');
    const l = DEV.ports.filter(p => p.present !== false && !p.bt).sort((a, b) => like(b) - like(a)), was = s.dataset.touched ? s.value : cur;
    const h = '<option value="">Pick its COM port</option>' + l.map(p => `<option value="${esc(p.port)}">${esc(p.desc || p.port)}${like(p) ? ' (looks like a GPS)' : ''}</option>`).join('') + (cur && !l.some(p => p.port === cur) ? `<option value="${esc(cur)}">${esc(cur)}${this.d.state === 'lost' ? ' (not connected now)' : ''}</option>` : ''); if (s === document.activeElement && s.dataset.h === h) return; if (s.dataset.h !== h) { s.dataset.h = h; s.innerHTML = h; }   // open or not, it shows what's plugged in now
    s.value = was || (l[0] && like(l[0]) ? l[0].port : ''); if (!s.dataset.touched) $('#gpsBaud').value = String(this.d.cfg.baud || 0);
  },
  render(){
    const d = this.d; if (!d || !$('#gpsPanel')) return; const on = this.on(), shared = this.peersWith(), c = d.clock, own = on && d.state === 'ok';
    if (!devLoaded && !this.dl) { this.dl = true; loadDevices().then(() => { this.dl = false; this.ports(); }); } else this.ports();
    $('#gpsRemove').hidden = !on; $('#gpsLive').hidden = !on; $('#gpsBoth').hidden = !on && !shared.length; $('#gpsShareBox').hidden = !on;
    $('#gpsSrc').textContent = own ? `Receiver on ${d.cfg.com}, ${d.baud} baud. Updated every second.` : 'A USB GPS receiver gives CommsUnit your position and the exact time, with no internet needed.';
    const st = this.status(), note = on && st[0] === 'bad' ? (d.state === 'lost' ? d.cfg.com + ' isn\'t there. ' + (d.hint ? 'The same kind of device is on ' + d.hint + '. If that\'s the GPS, pick it below and press Save.' : 'Plug the receiver in and it starts by itself, on another COM port too if Windows can tell it\'s a GPS.') : d.state === 'ok' ? 'The GPS has no fix right now. Give the receiver a clear view of the sky; the first fix can take a few minutes.' : d.detail.charAt(0).toUpperCase() + d.detail.slice(1) + '.') + (d.lat != null && d.cfg.follow ? ' Your position stays at the last good one.' : '') : c.note;
    $('#gpsNote').hidden = !note; $('#gpsNote').textContent = note || '';
    $$('[data-gps]').forEach(i => { if (i !== document.activeElement || !i.dataset.busy) i.checked = !!d.cfg[i.dataset.gps]; }); $('[data-gps=shareTime]').disabled = !d.cfg.share; $$('[name=gpsClock]').forEach(i => i.checked = i.value === d.cfg.clock);
    if (on) this.live(d);
    $('#gpsClk').textContent = c.off == null ? 'No GPS time to go by yet.' : 'Now ' + this.offText(c.off) + ', by ' + (c.src === 'this GPS' ? 'this GPS' : 'the GPS at ' + c.src) + '.' + (c.set && Date.now() - c.set < 864e5 ? ' Last set at ' + fmtTime(c.set) + '.' : '');
    $('#gpsSetT').textContent = on ? 'Set it from the GPS' : 'Set it from the shared GPS';
    $('#gpsClkSet').innerHTML = c.admin && d.cfg.clock === 'set' ? '<span style="color:var(--warn)">Windows didn\'t allow it: that takes administrator rights. CommsUnit has them when it runs as a Windows service. Otherwise, press Set the clock now and Windows asks you.</span>' : 'By itself, when it\'s more than half a second off. Needs administrator rights, which CommsUnit has as a Windows service.';
    $('#gpsSetNow').disabled = c.off == null;
    $('#gpsShS').textContent = d.cfg.share ? 'They see where you are, live, with your speed and fix.' : 'Off: linked CommsUnits see only the place set under Station.';
    $('#gpsPeers').innerHTML = d.peers.length ? d.peers.map(p => { const g = p.gps, k = g && g.clk; return `<div class="gpeer"><b>${esc(p.name || p.call)}</b><span class="${k != null && Math.abs(k) > 1000 ? 'bad' : ''}">${k == null ? '' : 'Clock ' + this.offText(k)}</span><span>${g ? esc(this.peerLine(p)) : 'Runs an older CommsUnit'}</span><span>${g && k != null ? (g.clkSrc === 'own' ? 'By its own GPS' : 'By the GPS at ' + esc(g.clkSrc)) : ''}</span></div>`; }).join('') : '<p class="hint" style="margin:6px 0 0">No linked CommsUnits right now.</p>';
    const f = $('#gpsFrom'); $('#gpsFromBox').hidden = (on && d.cfg.follow) || (!shared.length && !d.cfg.posFrom); if (f !== document.activeElement) { f.innerHTML = '<option value="">No, use the place set under Station</option>' + shared.concat(d.cfg.posFrom && !shared.some(p => p.id === d.cfg.posFrom) ? [{id:d.cfg.posFrom, name:(d.peers.find(p => p.id === d.cfg.posFrom) || {}).name || 'A CommsUnit that isn\'t linked now'}] : []).map(p => `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join(''); f.value = d.cfg.posFrom; }
  },
  live(d){
    const mv = d.fix && d.spd > 0, all = d.sats.filter(s => s.el >= 0 && s.az >= 0), foc = document.activeElement && document.activeElement.dataset && document.activeElement.dataset.sat;
    const xy = s => { const r = 140 * (90 - s.el) / 90, a = s.az * Math.PI / 180; return [160 + r * Math.sin(a), 160 - r * Math.cos(a)]; };
    $('#gpsSky').innerHTML = '<circle cx="160" cy="160" r="140" fill="#0E2036" stroke="#2E4A6F"/><circle cx="160" cy="160" r="93" fill="none" stroke="#233957"/><circle cx="160" cy="160" r="47" fill="none" stroke="#233957"/><path d="M160 20V300M20 160H300" stroke="#233957"/>' + [['N', 160, 14], ['E', 311, 164], ['S', 160, 316], ['W', 9, 164]].map(q => `<text x="${q[1]}" y="${q[2]}">${q[0]}</text>`).join('') + (mv ? `<path d="M160 146L169 172L160 166L151 172Z" fill="#fff" transform="rotate(${+d.crs} 160 160)"/>` : '')
      + all.map(s => { const [x, y] = xy(s), k = s.s + s.n, [n, col] = this.SYS[s.s] || ['Satellite', '#A3B5CE']; return `<g class="sat ${s.use ? '' : 'off'}" data-sat="${k}" role="button" tabindex="0" aria-label="${n} ${s.n}${s.use ? ', in use' : ''}"><circle cx="${x}" cy="${y}" r="17" fill="transparent"/><circle cx="${x}" cy="${y}" r="11.5" fill="${s.use ? col : '#0E2036'}" stroke="${this.pick === k ? '#fff' : col}" stroke-width="${this.pick === k ? 3 : 2}"/><text x="${x}" y="${y + 4}">${s.n}</text></g>`; }).join('');
    if (foc) { const e = $(`[data-sat="${foc}"]`); if (e) e.focus({preventScroll:true}); }
    $('#gpsLeg').innerHTML = [...new Set(d.sats.map(s => s.s))].map(k => `<span><i style="background:${(this.SYS[k] || [])[1]}"></i>${(this.SYS[k] || [k])[0]}</span>`).join('') + '<span><i style="border:2px solid var(--muted)"></i>Seen, not used</span>';
    const p = d.sats.find(s => s.s + s.n === this.pick);
    $('#gpsInfo').textContent = p ? `${this.SYS[p.s][0]} ${p.n}: ${p.el}° above the horizon, toward the ${compass(p.az)}. ${p.db ? 'Signal ' + p.db + ' dB, ' : 'No signal, '}${p.use ? 'in use' : 'not used'}.` : d.sats.length ? 'The middle is straight up; the edge is the horizon. Click a satellite.' : 'No satellites yet.';
    $('#gpsBars').innerHTML = d.sats.filter(s => s.db > 0).slice(0, 28).map(s => `<div title="${this.SYS[s.s][0]} ${s.n}"><span>${s.db}</span><i style="height:${Math.min(66, s.db * 1.25)}px;background:${s.use ? this.SYS[s.s][1] : '#33495f'}"></i>${s.n}</div>`).join('') || '<span class="hint">No signals yet.</span>';
    const c = d.clock, km = UNITS === 'km';
    $('#gpsKv').innerHTML = [['Position' + (d.fix ? '' : ' (last good)'), d.lat != null ? d.lat.toFixed(5) + ', ' + d.lon.toFixed(5) : '--', 1], ['Grid square', d.lat != null ? toGrid(d.lat, d.lon) : '--'], ['Altitude', d.alt != null ? (km ? Math.round(d.alt) + ' m' : Math.round(d.alt * 3.28084) + ' ft') : '--'], ['Speed', d.fix ? this.spdText(d.spd) : '--'], ['Direction', mv ? compass(d.crs) + ' ' + d.crs + '°' : d.fix ? 'Stopped' : '--'], ['Accuracy, about', d.acc != null ? '± ' + (km ? d.acc + ' m' : Math.round(d.acc * 3.28) + ' ft') : '--'], ['Satellites', d.sats.filter(s => s.use).length + ' of ' + d.sats.length + ' in use'], ['GPS time (UTC)', d.utc ? d.utc.slice(11, 19) : '--'], ['This PC\'s clock', c.off == null ? '--' : this.offText(c.off).replace(/^r/, 'R')]].map(q => `<div class="${q[2] ? 'wide' : ''}"><span>${esc(q[0])}</span><b>${esc(q[1])}</b></div>`).join('');
    $('#gpsBcn').textContent = !d.cfg.follow ? 'Needs Follow me on the map.' : !d.cfg.smart ? 'Off: beacons go out on the usual schedule, from where you are.' : (mv ? 'Moving: every 1½ to 10 minutes by speed, and at each turn.' : 'Parked: every 30 minutes. More often once you move.') + ' It uses your position beacon under APRS, so that has to be on.';
    $('#gpsTrk').textContent = (d.cfg.track ? 'Recording' : 'Off') + (d.track.pts ? ': ' + fmtDist(d.track.km) + ', ' + d.track.pts + (d.track.pts === 1 ? ' point' : ' points') + ' today.' : '.') + ' Kept on this computer for 30 days.';
  },
  add(port){ CFM.show('radio'); CFM.openSection('GPS'); this.load().then(() => { this.render(); const s = $('#gpsCom'); if (port && [...s.options].some(o => o.value === port)) { s.value = port; s.dataset.touched = '1'; } s.focus(); }); }
};
$('#gpsCom').addEventListener('change', e => { e.target.dataset.touched = '1'; }); $('#gpsBaud').addEventListener('change', () => { $('#gpsCom').dataset.touched = '1'; });
$('#gpsSave').onclick = async () => { const com = $('#gpsCom').value; if (!com) { toast('Pick the GPS\'s COM port first.', true); return; } if (await GPSF.set({com, baud:$('#gpsBaud').value})) { delete $('#gpsCom').dataset.touched; toast('GPS saved. The first fix can take a few minutes.'); GPSF.loop(); } };
$('#gpsRemove').onclick = async () => { if (!await ASK.yes('Remove the GPS? The station goes back to the place set under Station. Your recorded tracks stay.')) return; if (await GPSF.set({com:''})) { delete $('#gpsCom').dataset.touched; try { readStation(CF.text || ''); } catch(e){ QUIET(e); } toast('GPS removed.'); } };
$('#gpsPanel').addEventListener('change', async e => {
  const k = e.target.dataset.gps; if (k) { const on = e.target.checked; await GPSF.set({[k]:on}); if (k === 'follow' && !on) try { readStation(CF.text || ''); } catch(x){ QUIET(x); } }
  else if (e.target.name === 'gpsClock') await GPSF.set({clock:e.target.value});
  else if (e.target.id === 'gpsFrom') { const v = e.target.value; e.target.blur(); await GPSF.set({posFrom:v}); if (!v) try { readStation(CF.text || ''); } catch(x){ QUIET(x); } }
});
const gpsSat = e => { const s = e.target.closest('[data-sat]'); if (!s) return; GPSF.pick = GPSF.pick === s.dataset.sat ? null : s.dataset.sat; GPSF.live(GPSF.d); };
$('#gpsSky').addEventListener('click', gpsSat); $('#gpsSky').addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); gpsSat(e); } });
$('#gpsSetNow').onclick = async () => { if (await GPSF.set({action:'setClock'})) toast('The clock is set.'); };
$('#gpsNew').onclick = async () => { if (await ASK.yes('Start a new track? Today\'s track so far is put aside on this computer. Save it as a GPX file first if you want it.')) await GPSF.set({action:'newTrack'}); };
$('#gpsGpx').onclick = async () => {
  try {
    const t = await api('/api/gpsfeed', {action:'gpx'}), r = await api('/api/pick', {kind:'save', filter:'GPX track (*.gpx)|*.gpx', initial:'track-' + new Date().toISOString().slice(0, 10) + '.gpx'});
    const path = r.unsupported ? 'track.gpx' : r.path; if (!path) return; await api('/api/write', {path, text:t.text}); toast('Saved ' + path);
  } catch(e){ toast(e.message, true); }
};
$('#chipSky').onclick = () => { go('setup'); CFM.show('radio'); CFM.openSection('GPS'); GPSF.load(); };
new MutationObserver(() => GPSF.fit()).observe($('#pageSub'), {childList:true, characterData:true, subtree:true});
{ let w = ''; new ResizeObserver(() => { const n = [$('.top'), $('#topChips'), $('#chipClock')].map(e => e.offsetWidth).join(); if (n !== w) { w = n; GPSF.fit(); } }).observe($('.top')); new ResizeObserver(() => GPSF.fit()).observe($('#chipClock')); }
setTimeout(() => { GPSF.load().then(() => { try { if ($('#connPanel').offsetParent) CONN.render(); } catch(e){ QUIET(e); } GPSF.loop(); }); }, 1800);

