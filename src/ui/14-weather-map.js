/* ================================================ WEATHER ON THE MAP */
// Live NWS radar (refreshes every 5 minutes, saved for offline), a Play button that loops the last 50 minutes,
// NWS warnings outlined on the map, warnings at your station, and temperature/wind labels on APRS weather stations.
const WX = {
  live:null, frames:[], timer:null, playing:false, stamp:0, valid:null, alertsLayer:null, atStation:[], playLoops:0,
  snowOn(){ return $('#mapWxSnow').checked && !DEMO.radar; },   // a recording has no rain-or-snow data
  url(layer){ return (this.snowOn() ? '/wxs/' : '/wx/')+layer+'/{z}/{x}/{y}.png?t='+TOKEN+'&v='+this.stamp; },
  opts(){ return {maxNativeZoom:DEMO.radar ? 9 : 11, maxZoom:18, opacity:(+$('#mapWxOp').value||70)/100, zIndex:350, pane:'wxPane', attribution:'Radar and warnings: National Weather Service (radar via Iowa Environmental Mesonet)'}; },
  on(){ return $('#mapWx').checked; },
  // 3.59.0: the weather has its own layer above the map picture, so the dark map's filter no longer changes its colors.
  // Above it goes the map's writing alone (CommsUnit lifts it off each tile), so town names stay readable.
  panes(){
    const p = (n, z) => { if (!MAP.map.getPane(n)) { const el = MAP.map.createPane(n); el.style.zIndex = z; el.style.pointerEvents = 'none'; } };
    p('wxPane', 250); p('wxNames', 260);
  },
  names:null,
  namesUrl(){ return '/names/{z}/{x}/{y}.png?t=' + TOKEN + ($('#mapDark').checked ? '&dark=1' : ''); },
  applyNames(){
    const on = $('#mapWxTop').checked && (this.on() || $('#mapSnow').checked);
    if (on && !this.names) this.names = tileRetry(L.tileLayer(this.namesUrl(), {maxZoom:18, pane:'wxNames'})).addTo(MAP.map);
    else if (!on && this.names) { MAP.map.removeLayer(this.names); this.names = null; }
    if (this.names && this.names._url !== this.namesUrl()) this.names.setUrl(this.namesUrl());
  },
  // Snow on the ground: NOAA NOHRSC snow depth, below the radar. Asked for again every half hour.
  snow:null, snowStamp:0,
  snowUrl(){ return '/wxg/{z}/{x}/{y}.png?t='+TOKEN+'&v='+this.snowStamp; },
  applySnow(){
    const on = $('#mapSnow').checked;
    if (on && !this.snow) { this.snowStamp = Math.floor(Date.now()/1800e3); this.snow = L.tileLayer(this.snowUrl(), {maxNativeZoom:9, maxZoom:18, opacity:(+$('#mapSnowOp').value||70)/100, zIndex:340, pane:'wxPane', attribution:'Snow depth: NOAA NOHRSC'}).addTo(MAP.map);
      clearInterval(this.snowTimer); this.snowTimer = setInterval(() => { const st = Math.floor(Date.now()/1800e3); if (st !== this.snowStamp && this.snow) { this.snowStamp = st; this.snow.setUrl(this.snowUrl()); } }, 60e3); }
    else if (!on && this.snow) { MAP.map.removeLayer(this.snow); this.snow = null; clearInterval(this.snowTimer); }
    if (this.snow) this.snow.setOpacity((+$('#mapSnowOp').value||70)/100);
    $('#mapSnowOp').disabled = !on; $('#mapWxTop').disabled = !on && !this.on();
  },
  // Lightning: 15-minute strike density from NOAA nowCOAST, drawn above the radar, new tiles every 5 minutes.
  ltg:null, ltgStamp:0,
  ltgUrl(){ return '/wxl/{z}/{x}/{y}.png?t='+TOKEN+'&v='+this.ltgStamp; },
  applyLtg(){
    if (!MAP.map) return;
    const on = $('#mapLtg').checked;
    if (on && !this.ltg) { this.ltgStamp = Math.floor(Date.now()/300e3); this.ltg = L.tileLayer(this.ltgUrl(), {maxNativeZoom:9, maxZoom:18, opacity:(+$('#mapLtgOp').value||85)/100, zIndex:360, pane:'wxPane', className:'ltg-layer', attribution:'Lightning: NOAA/NWS nowCOAST (from Vaisala NLDN/GLD360)'}).addTo(MAP.map);
      clearInterval(this.ltgTimer); this.ltgTimer = setInterval(() => { const st = Math.floor(Date.now()/300e3); if (st !== this.ltgStamp && this.ltg) { this.ltgStamp = st; this.ltg.setUrl(this.ltgUrl()); } }, 60e3); }
    else if (!on && this.ltg) { MAP.map.removeLayer(this.ltg); this.ltg = null; clearInterval(this.ltgTimer); }
    if (this.ltg) this.ltg.setOpacity((+$('#mapLtgOp').value||85)/100);
    $('#mapLtgOp').disabled = !on; $('#mapLtgNear').disabled = !on;
    if (!this.ltgSpotsBound) { this.ltgSpotsBound = true; MAP.map.on('moveend', () => { clearTimeout(this.ltgMv); this.ltgMv = setTimeout(() => this.ltgSpots(), 700); }); setInterval(() => this.ltgSpots(), 60e3); }
    this.ltgSpots();
  },
  // Flashing bolts on the busiest lightning in view, and the distance from your station (rings, a line to the
  // nearest strike, and a note at the top of the map).
  async ltgSpots(){
    if (!MAP.map) return;
    const on = $('#mapLtg').checked, near = on && $('#mapLtgNear').checked && MY.lat != null && MY.lon != null;
    if (!this.ltgBolts) this.ltgBolts = L.layerGroup().addTo(MAP.map);
    if (!this.ltgNear) this.ltgNear = L.layerGroup().addTo(MAP.map);
    if (!on) { this.ltgBolts.clearLayers(); this.ltgNear.clearLayers(); this.ltgNote(null); return; }
    const b = MAP.map.getBounds(), q = new URLSearchParams({s:b.getSouth().toFixed(3), w:b.getWest().toFixed(3), n:b.getNorth().toFixed(3), e:b.getEast().toFixed(3)});
    if (near) { q.set('lat', MY.lat); q.set('lon', MY.lon); }
    let r; try { r = await api('/api/wx/lightning?' + q); } catch(e){ return; }
    if (!$('#mapLtg').checked) return;
    this.ltgBolts.clearLayers();
    (r.spots||[]).forEach((p, i) => this.ltgBolts.addLayer(L.marker([p.lat, p.lon], {interactive:false, keyboard:false, zIndexOffset:-500,
      icon:L.divIcon({className:'ltgbolt', iconSize:[26,26], iconAnchor:[13,13], html:`<svg viewBox="-8 -8 16 16" width="26" height="26" style="animation-delay:${-((i*700 + (p.n%5)*310) % 2400)}ms"><circle r="7" fill="#FFF6C0" opacity=".45"/><path d="M1.2 -6 L-2.6 .8 H-.4 L-1.4 6 L2.8 -1.2 H.6 Z" fill="#FFF04D" stroke="#1A1200" stroke-width=".8"/></svg>`})})));
    this.ltgNear.clearLayers();
    if (!near) { this.ltgNote(null); return; }
    const me = [MY.lat, MY.lon], hold = r.within10At && Date.now() - r.within10At < 30*60e3, red = (r.near && r.near.mi < 10) || (r.tempest && r.tempest.sure && r.tempest.mi < 10) || hold;
    [[16093, '#FF6B5A', '6 5', '10 mi'], [48280, '#F0B03C', '2 5', '30 mi']].forEach(([m, c, d, t]) => this.ltgNear.addLayer(L.circle(me, {radius:m, color:c, weight:1.6, dashArray:d, fill:false, interactive:false})));
    if (r.near && r.near.mi <= 40) this.ltgNear.addLayer(L.polyline([me, [r.near.lat, r.near.lon]], {color:'#FFE34D', weight:1.5, dashArray:'4 4', interactive:false}));
    const dir = d => ['N','NE','E','SE','S','SW','W','NW'][Math.round(d/45) % 8];
    let txt;
    const tp = r.tempest, tpMin = tp ? Math.max(1, Math.round((Date.now() - tp.at) / 60e3)) : 0;
    if (tp && !tp.sure && !(r.near && r.near.mi <= 40) && !hold) txt = `Your ${WXS.brand()} heard a strike about ${Math.max(1, Math.round(tp.mi))} mi away ${tpMin} min ago. ${r.checked == null ? 'Not checked: NOAA can\'t be reached' : 'Not confirmed by NOAA yet'}`;
    else if (tp && tp.sure && tp.mi < 10 && !(r.near && r.near.mi < tp.mi)) txt = `Lightning about ${Math.max(1, Math.round(tp.mi))} mi from your ${WXS.brand()}, ${tpMin} min ago`;
    else if (r.checked == null && tp) txt = `Lightning about ${Math.round(tp.mi)} mi from your ${WXS.brand()}, ${tpMin} min ago`;
    else if (r.checked == null) txt = 'Lightning distance: waiting for NOAA';
    else if (r.near && r.near.mi < 10) txt = `Lightning ${Math.max(1, Math.round(r.near.mi))} mi ${dir(r.near.brg)} of you (last 15 min)`;
    else if (hold) { const m = Math.round((Date.now() - r.within10At) / 60e3); txt = `Lightning was within 10 mi ${m} min ago. Wait ${Math.max(1, 30 - m)} more min` + (r.near ? ` · nearest now ${Math.round(r.near.mi)} mi ${dir(r.near.brg)}` : ''); }
    else if (r.near && r.near.mi <= 40) txt = `Nearest lightning ${Math.round(r.near.mi)} mi ${dir(r.near.brg)} of you (last 15 min)`;
    else txt = 'No lightning within 40 mi';
    this.ltgNote(txt, red);
  },
  ltgNote(txt, red){
    if (!this.ltgCtl && txt && MAP.map) { const d = this.ltgCtl = document.createElement('div'); d.className = 'ltgnear-ctl'; d.setAttribute('role', 'status'); MAP.map.getContainer().appendChild(d); }
    if (!this.ltgCtl) return;
    this.ltgCtl.style.display = txt ? '' : 'none'; if (!txt) return;
    this.ltgCtl.classList.toggle('red', !!red); this.ltgCtl.textContent = '⚡ ' + txt;
  },
  apply(){
    if (!MAP.map) return;
    this.panes(); this.applySnow(); this.applyLtg(); this.applyNames();
    if (this.on()) {
      if (!this.live) { this.stamp = Math.floor(Date.now()/300e3); this.live = L.tileLayer(this.url('nexrad-n0q-900913'), this.opts()).addTo(MAP.map); this.info(); }
      this.live.setOpacity((+$('#mapWxOp').value||70)/100);
      clearInterval(this.timer); this.timer = setInterval(() => this.refresh(), 60e3);
    } else { this.stop(); if (this.live) { MAP.map.removeLayer(this.live); this.live = null; } clearInterval(this.timer); this.timer = null; $('#mapWxTime').textContent = ''; }
    $('#mapWxPlay').disabled = !this.on(); $('#mapWxOp').disabled = !this.on(); $('#mapWxSnow').disabled = !this.on();
    this.alerts(); WXKEY.update();
  },
  // Every minute: a new 5-minute stamp means fresh tiles.
  refresh(){
    const st = Math.floor(Date.now()/300e3);
    if (st !== this.stamp) { this.stamp = st; if (this.live && !this.playing) this.live.setUrl(this.url('nexrad-n0q-900913')); this.info(); }
    else this.info(true);
    if (Math.abs(Date.now() - (this.alertsAt||0)) > 300e3) this.alerts();
  },
  async info(quiet){
    try { const r = await api('/api/wx/radar'); this.valid = r.valid ? new Date(r.valid) : null; this.offline = !r.online; const nt = this.on() && this.snowOn() && !r.types; if (nt !== this.noTypes) { this.noTypes = nt; WXKEY.update(); if (!nt && this.live && !this.playing) this.live.setUrl(this.url('nexrad-n0q-900913')); } } catch(e){ QUIET(e); }
    if (!this.playing) this.showTime(this.valid);
  },
  showTime(t, extra, looping){
    const old = !looping && t && Date.now() - t > 20*60e3;
    const off = !looping && (this.offline || old);
    $('#mapWxTime').textContent = t ? 'Radar ' + t.toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'}) + (extra||'') + (off ? ' (saved, offline)' : '') : (this.on() ? 'Radar: waiting…' : '');
    $('#mapWxTime').classList.toggle('stale', !!off);
  },
  play(){
    if (this.playing) { this.stop(); return; }
    if (!this.on() || !MAP.map) return;
    const mins = [50,45,40,35,30,25,20,15,10,5,0];
    this.frames = mins.map(m => ({m, layer:L.tileLayer(this.url(m ? 'nexrad-n0q-900913-m'+String(m).padStart(2,'0')+'m' : 'nexrad-n0q-900913'), Object.assign(this.opts(), {opacity:0})).addTo(MAP.map)}));
    this.playing = true; this.playLoops = 0; $('#mapWxPlay').textContent = '■ Stop'; $('#mapWxPlay').setAttribute('aria-pressed','true');
    if (this.live) this.live.setOpacity(0);
    let i = 0;
    this.playTimer = setInterval(() => {
      const op = (+$('#mapWxOp').value||70)/100;
      this.frames.forEach((f, j) => f.layer.setOpacity(j === i ? op : 0));
      const t = this.valid ? new Date(this.valid - mins[i]*60e3) : null;
      this.showTime(t, mins[i] ? ' (' + mins[i] + ' min ago)' : ' (now)', true);
      i = (i + 1) % this.frames.length;
      if (i === 0 && ++this.playLoops >= 5) this.stop();
    }, 600);
  },
  stop(){
    if (!this.playing) return;
    clearInterval(this.playTimer); this.playing = false;
    this.frames.forEach(f => MAP.map.removeLayer(f.layer)); this.frames = [];
    $('#mapWxPlay').textContent = '▶ Play'; $('#mapWxPlay').setAttribute('aria-pressed','false');
    if (this.live) { this.live.setUrl(this.url('nexrad-n0q-900913')); this.live.setOpacity((+$('#mapWxOp').value||70)/100); }
    this.showTime(this.valid);
  },
  color(ev){ ev = ev||'';
    return /Tornado/i.test(ev) ? '#E11D48' : /Severe Thunderstorm/i.test(ev) ? '#F97316' : /Flash Flood/i.test(ev) ? '#16A34A' : /Flood/i.test(ev) ? '#22C55E' : /Blizzard|Winter|Ice|Snow|Freez/i.test(ev) ? '#7C3AED'
      : /Wind|Gale|Storm Warning|Hurricane|Tropical/i.test(ev) ? '#B45309' : /Fire|Red Flag/i.test(ev) ? '#DC2626' : /Special Marine|Marine/i.test(ev) ? '#0EA5E9' : /Heat/i.test(ev) ? '#DB2777' : '#CA8A04'; },
  async alerts(){
    if (!MAP.map) return;
    if (!$('#mapWxWarn').checked) { if (this.alertsLayer) { MAP.map.removeLayer(this.alertsLayer); this.alertsLayer = null; } this.atStation = []; this.badge(); WXKEY.update(); return; }
    this.alertsAt = Date.now();
    const b = MAP.map.getBounds(), q = `s=${b.getSouth().toFixed(3)}&w=${b.getWest().toFixed(3)}&n=${b.getNorth().toFixed(3)}&e=${b.getEast().toFixed(3)}` + (MY.lat!=null ? `&lat=${MY.lat.toFixed(3)}&lon=${MY.lon.toFixed(3)}` : '');
    let r; try { r = await api('/api/wx/alerts?'+q); } catch(e){ return; }
    if (!$('#mapWxWarn').checked) return;
    if (this.alertsLayer) MAP.map.removeLayer(this.alertsLayer);
    const pop = a => `<div class="pp"><div class="pp-h"><div><div class="pp-t">${esc(a.event)}</div><div class="pp-s">Until ${a.expires ? new Date(a.expires).toLocaleString([], {weekday:'short', hour:'2-digit', minute:'2-digit'}) : '?'}</div></div></div><div class="pp-x">${esc(a.headline||'')}</div><p class="pp-x" style="white-space:pre-wrap">${esc(a.desc||'')}</p>${a.instr ? `<p class="pp-x"><b>What to do:</b> ${esc(a.instr)}</p>` : ''}<div class="pp-m">${esc(a.area||'')} · National Weather Service</div></div>`;
    this.alertsLayer = L.geoJSON({type:'FeatureCollection', features:(r.alerts||[]).filter(a => a.geometry).map(a => ({type:'Feature', geometry:a.geometry, properties:a}))}, {
      style:f => ({color:this.color(f.properties.event), weight:2, opacity:.95, fillOpacity:.12, dashArray:/Watch/i.test(f.properties.event) ? '6 4' : null}),
      onEachFeature:(f, l) => l.bindPopup(pop(f.properties), {maxWidth:360, ...this.popFit()})
    }).addTo(MAP.map);
    this.atStation = r.atStation || []; this.badge(pop); WXKEY.update();
  },
  // 3.62.2: a notice window fits the map, between what's along its edges, and scrolls instead of running off the bottom.
  popFit(){ MAPEDGE.fit(); const top = MAPEDGE.top || 5, bot = Math.min(MAPEDGE.bottom || 5, 90); return {maxHeight:Math.max(120, MAP.map.getSize().y - top - bot - 28), autoPanPaddingTopLeft:[5, top], autoPanPaddingBottomRight:[5, bot], className:'wxal-pop'}; },
  badge(pop){
    const n = this.atStation.length, el = $('#mapWxAlert');
    // On the map itself (top left, under List), so it shows with the controls hidden and in full screen.
    if (MAP.map && !this.alertCtl) { const d = this.alertCtl = document.createElement('div'); d.className = 'wxalert-ctl'; d.appendChild(el); L.DomEvent.disableClickPropagation(d); MAP.map.getContainer().appendChild(d); MAP.map.on('popupopen', () => document.body.classList.add('popup-open')); MAP.map.on('popupclose', () => document.body.classList.remove('popup-open')); }
    el.style.display = n ? '' : 'none';
    document.body.classList.toggle('wxalert-on', !!n);   // simulation captions move down below it
    const rank = ev => /warning/i.test(ev) ? 0 : /watch/i.test(ev) ? 1 : /advisory/i.test(ev) ? 2 : 3;
    const list = this.atStation.slice().sort((a, b) => rank(a.event) - rank(b.event)), top = list[0];   // the one the button names comes first
    el.textContent = !n ? '' : top.event + ' at your station' + (n > 1 ? ' +' + (n - 1) + ' more' : '');
    el.onclick = () => { if (!MAP.map || MY.lat==null) return; const w = L.popup({maxWidth:380, ...this.popFit()}), fit = () => { Object.assign(w.options, this.popFit()); w.update(); };
      w.on('add', () => MAP.map.on('resize', fit)).on('remove', () => MAP.map.off('resize', fit));
      w.setLatLng([MY.lat, MY.lon]).setContent(list.map(a => pop ? pop(a) : esc(a.event)).join('<hr style="border:0;border-top:1px solid var(--line);margin:8px 0">')).openOn(MAP.map);
    };
  }
};
// Weather reports from APRS weather stations: "c/s g t r p P h b" fields (wind in mph, temperature °F, pressure tenths of mb).
function aprsWx(s){
  if (!s) return null; const w = {}; let m;
  if ((m = /^(\d{3}|\.{3}|\s{3})\/(\d{3}|\.{3}|\s{3})/.exec(s))) { if (/\d/.test(m[1])) w.dir = +m[1]; if (/\d/.test(m[2])) w.spd = +m[2]; s = s.slice(7); }
  else if ((m = /^c(\d{3}|\.{3})s(\d{3}|\.{3})/.exec(s))) { if (/\d/.test(m[1])) w.dir = +m[1]; if (/\d/.test(m[2])) w.spd = +m[2]; s = s.slice(8); }
  if ((m = /g(\d{3})/.exec(s))) w.gust = +m[1];
  if ((m = /t(-?\d{2,3})/.exec(s))) w.tf = +m[1];
  if ((m = /h(\d{2})/.exec(s))) w.hum = +m[1] || 100;
  if ((m = /b(\d{5})/.exec(s))) w.mb = +m[1] / 10;
  if ((m = /r(\d{3})/.exec(s))) w.r1 = +m[1] / 100;          // rain, inches: last hour
  if ((m = /p(\d{3})/.exec(s))) w.r24 = +m[1] / 100;         // last 24 hours
  if ((m = /P(\d{3})/.exec(s))) w.rMid = +m[1] / 100;        // since midnight
  if ((m = /[Ll](\d{3})/.exec(s))) w.lum = /L/.test(m[0]) ? +m[1] : +m[1] + 1000;
  return w.tf != null || w.spd != null ? w : null;
}
// The weather station pop-out: big, plain readings with their units.
function wxTiles(e){
  const w = e.wx || {}, km = UNITS === 'km', ago = Date.now() - (e.last || 0), old = ago > 2 * 3600e3;
  const t = w.tf != null ? (km ? Math.round((w.tf - 32) * 5 / 9) + '°C' : Math.round(w.tf) + '°F') : '—';
  const spd = v => v == null ? '' : km ? Math.round(v * 1.609) + ' km/h' : Math.round(v) + ' mph';
  const wind = w.spd == null ? '—' : w.spd < 1 ? 'Calm' : (w.dir != null ? compass(w.dir) + ' ' : '') + spd(w.spd);
  const arrow = w.spd >= 1 && w.dir != null ? `<svg viewBox="0 0 24 24" width="26" height="26" style="transform:rotate(${(w.dir + 180) % 360}deg)" aria-hidden="true"><path d="M12 2 L18 12 H14 V22 H10 V12 H6 Z" fill="currentColor"/></svg>` : '';
  const pres = w.mb != null ? (km ? Math.round(w.mb) + ' hPa' : (w.mb * 0.02953).toFixed(2) + ' inHg') : null;
  const rain = v => v == null ? null : km ? (v * 25.4).toFixed(1) + ' mm' : v.toFixed(2) + ' in';
  const unit = v => String(v).replace(/(\d)\s?(°[CF]|mph|km\/h|inHg|hPa|in|mm)$/, '$1<small>$2</small>');
  const tile = (label, big, small, style) => `<div class="wxp-t"${style ? ` style="${style}"` : ''}><div class="wxp-l">${label}</div><div class="wxp-v">${unit(big)}</div>${small ? `<div class="wxp-s">${small}</div>` : ''}</div>`;
  let h = '<div class="wxp">';
  h += tile('Temperature', t, w.hum != null ? 'Humidity ' + w.hum + '%' : '', w.tf != null && !old ? `border-left:4px solid ${wxTempColor(w.tf)}` : '');
  h += tile('Wind', `<span class="wxp-w">${arrow}${unit(wind)}</span>`, w.gust != null && w.gust > (w.spd || 0) ? 'Gusts ' + spd(w.gust) : w.dir != null && w.spd >= 1 ? 'From ' + w.dir + '°' : '');
  if (pres) h += tile('Pressure', pres, km ? '' : Math.round(w.mb) + ' hPa');
  if (w.rMid != null || w.r1 != null || w.r24 != null) h += tile('Rain today', rain(w.rMid != null ? w.rMid : w.r24) || '—', [w.r1 != null ? 'Last hour ' + rain(w.r1) : '', w.r24 != null && w.rMid != null ? '24 h ' + rain(w.r24) : ''].filter(Boolean).join(' · '));
  h += '</div>';
  return h;
}
function wxLabel(w){
  if (!w) return '';
  // Always whole numbers: a Tempest or a metric station sends decimals, the label stays simple.
  const km = UNITS === 'km', t = w.tf != null ? (km ? Math.round((w.tf-32)*5/9)+'°C' : Math.round(w.tf)+'°F') : '';
  const sp = w.spd != null ? (km ? Math.round(w.spd*1.609) : Math.round(w.spd)) : null, g = w.gust ? (km ? Math.round(w.gust*1.609) : Math.round(w.gust)) : 0;
  const wind = sp != null ? (sp === 0 && !g ? 'calm' : (w.dir != null ? compass(w.dir)+' ' : '') + sp + (km ? ' km/h' : ' mph') + (g > sp ? ' g'+g : '')) : '';
  return [t, wind].filter(Boolean).join(' · ');
}

