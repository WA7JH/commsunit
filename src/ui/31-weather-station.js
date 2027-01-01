// ---- Weather station page (Tempest)
const WXS = {
  d:null,
  imp(){ return UNITS !== 'km'; },
  t(c){ return c == null || isNaN(c) ? '–' : this.imp() ? Math.round(c * 9/5 + 32) + '°F' : (Math.round(c * 10) / 10) + '°C'; },
  sp(ms){ return ms == null || isNaN(ms) ? '–' : this.imp() ? Math.round(ms * 2.23694) + ' mph' : Math.round(ms * 3.6) + ' km/h'; },
  rain(mm){ return mm == null || isNaN(mm) ? '–' : this.imp() ? (mm / 25.4).toFixed(2) + ' in' : mm.toFixed(1) + ' mm'; },
  pr(mb){ return mb == null || isNaN(mb) ? '–' : this.imp() ? (mb * 0.02953).toFixed(2) + ' inHg' : mb.toFixed(1) + ' hPa'; },
  dist(km){ return this.imp() ? Math.round(km * 0.6214) + ' mi' : Math.round(km) + ' km'; },
  dew(c, rh){ if (c == null || rh == null || !rh) return null; const a = 17.62, b = 243.12, g = Math.log(rh / 100) + a * c / (b + c); return b * g / (a - g); },
  feels(c, rh, ms){ if (c == null) return null; const f = c * 9/5 + 32, mph = (ms||0) * 2.23694;
    if (f <= 50 && mph >= 3) { const wc = 35.74 + .6215*f - 35.75*Math.pow(mph,.16) + .4275*f*Math.pow(mph,.16); return (wc - 32) * 5/9; }
    if (f >= 80 && rh != null) { const hi = -42.379 + 2.04901523*f + 10.14333127*rh - .22475541*f*rh - .00683783*f*f - .05481717*rh*rh + .00122874*f*f*rh + .00085282*f*rh*rh - .00000199*f*f*rh*rh; return (hi - 32) * 5/9; }
    return c; },
  async load(full){ try { this.d = await api('/api/weather'); } catch(e){ return; } this.render(full); this.badge(); this.mine(); },
  // Your own Tempest on the map as its own weather station (its callsign and location), straight away, without waiting
  // to hear the report back from a digipeater or APRS-IS.
  mine(){
    const d = this.d; if (typeof MAP === 'undefined' || !d) return;
    const o = d.obs, pos = d.pos, call = d.call;
    if (this.mineKey && (this.mineKey !== call || !d.on)) { const old = MAP.ents[this.mineKey]; if (old && old.mineWx) { if (MAP.marks[this.mineKey]) { MAP.marks[this.mineKey].remove(); delete MAP.marks[this.mineKey]; } delete MAP.ents[this.mineKey]; } this.mineKey = null; }
    if (!d.on || !o || !pos || !call || Date.now() - o.at > 15 * 60000) return;
    const r = d.rapid, ms = r && r.speed != null ? r.speed : o.wind, dir = r && r.dir != null ? r.dir : o.dir;
    const wx = {tf: o.tempC != null ? o.tempC * 9 / 5 + 32 : null, spd: ms != null ? ms * 2.23694 : 0, dir: dir};
    const had = MAP.ents[call];
    MAP.upd(call, {label:call, lat:+pos.lat, lon:+pos.lon, symT:'/', symC:'_', ts:Math.max(o.at, had && had.last || 0), wx, comment: d.wxComment || this.brand().replace(/ station$/, ''), kind:(had && had.kind)}, 'rf');
    const e = MAP.ents[call]; e.is = true; e.mineWx = true; this.mineKey = call;
    if (MAP.map) MAP.draw(e);
  },
  // 3.58.0: rain since midnight, and how hard it's raining when it is
  rainChip(o){
    if (o.rainToday == null) return '';
    const mm = o.rainMin > 0 ? o.rainMin * 60 : 0, least = this.imp() ? .127 : .05, rate = !mm ? '' : (mm < least ? (this.imp() ? 'under 0.01 in' : 'under 0.1 mm') : this.rain(mm)) + '/hr';
    if (!rate && this.rain(o.rainToday) === this.rain(0)) return '';   // 3.63.0: no rain today, so nothing about rain
    return `<span class="wxr" title="Rain since midnight${rate ? ', and how hard it is raining now' : ''}"><svg viewBox="0 0 16 16" width="12" height="12" aria-hidden="true"><path d="M8 1.2S3.4 6.6 3.4 10a4.6 4.6 0 0 0 9.2 0C12.6 6.6 8 1.2 8 1.2z" fill="currentColor"/></svg>${this.rain(o.rainToday)}${rate ? ' · ' + rate : ''}</span>`;
  },
  badge(){
    const o = this.d && this.d.obs, fresh = o && Date.now() - o.at < 5 * 60000;
    if (!MAP.map) return;
    if (!this.ctl) { const W = L.Control.extend({onAdd:() => { const b = L.DomUtil.create('button','wxbadge'); b.type = 'button'; b.title = 'Weather station: open for all the readings'; L.DomEvent.disableClickPropagation(b); L.DomEvent.on(b, 'click', ev => { L.DomEvent.stop(ev); go('weather'); }); return b; }}); this.ctl = new W({position:'bottomleft'}); }
    if (fresh && this.d.on) {
      if (!this.ctl._map) this.ctl.addTo(MAP.map);
      const r = this.d.rapid || {}, ws = r.speed != null ? r.speed : o.wind, wd = r.dir != null ? r.dir : o.dir;
      this.ctl.getContainer().innerHTML = `<svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path d="M8 1v8" stroke="currentColor" stroke-width="1.6"/><circle cx="8" cy="11.5" r="3" fill="currentColor"/></svg><b>${this.t(o.tempC)}</b><span>${ws > 0.2 ? compass(wd) + ' ' + this.sp(ws) : 'Calm'}</span>${this.rainChip(o)}`;
    } else if (this.ctl._map) this.ctl.remove();
  },
  card(title, big, rows, extra){ return `<div class="wxcard"><div class="wxct">${title}</div><div class="wxbig">${big}</div>${extra||''}<dl>${rows.filter(r => r && r[1] != null && r[1] !== '').map(r => `<dt>${r[0]}</dt><dd>${r[1]}</dd>`).join('')}</dl></div>`; },
  rose(dir, ms){ const a = dir == null ? 0 : dir; return `<svg viewBox="-50 -50 100 100" width="72" height="72" class="wxrose" aria-hidden="true"><circle r="44" fill="none" stroke="currentColor" stroke-opacity=".25" stroke-width="2"/>${['N','E','S','W'].map((t,i) => `<text x="${Math.sin(i*Math.PI/2)*36}" y="${-Math.cos(i*Math.PI/2)*36+4}" text-anchor="middle" font-size="11" fill="currentColor" fill-opacity=".6">${t}</text>`).join('')}${ms > 0.2 ? `<g transform="rotate(${a})"><path d="M0 -40 L7 -22 L2 -24 L2 30 L-2 30 L-2 -24 L-7 -22 Z" fill="#5BC0DE"/></g>` : '<circle r="5" fill="#5BC0DE"/>'}</svg>`; },
  render(full){
    const d = this.d; if (!d) return;
    $('#wxsState').className = 'state' + (d.state === 'receiving' ? ' ok' : d.state === 'error' ? ' bad' : '');
    $('#wxsState').textContent = !d.on ? 'Turn on "Use my weather station" below to start.' : d.state === 'receiving' && d.obs ? d.detail + '. Last reading ' + fmtTime(d.obs.at) + '.' : d.state === 'listening' ? d.detail + (d.kind && d.kind !== 'tempest' ? '.' : '. Waiting for the first reading (up to a minute).') : d.detail || '';
    if (full || document.activeElement.closest && !document.activeElement.closest('#wxsSetPanel')) {
      $('#wxsOn').checked = !!d.on; $('#wxsKind').value = d.kind || 'tempest'; $('#wxsAddr').value = d.addr || ''; $('#wxsUp').value = d.upPort && d.upPort !== 8098 ? d.upPort : ''; this.how(); $('#wxsElev').value = d.wxElevFt || ''; $('#wxsPort').value = d.wxPort || ''; $('#wxsVia').value = d.wxVia || 'off'; $('#wxsEvery').value = d.wxEvery || '10';
      $('#wxsCall').value = d.wxCall || ''; $('#wxsCall').placeholder = d.call || 'Your callsign with -13'; $('#wxsLat').value = d.wxLat || ''; $('#wxsLon').value = d.wxLon || ''; { const at = d.wxAtStation !== 'false'; $$('[name=wxsAt]').forEach(r => r.checked = r.value === (at ? 'station' : 'else')); $('#wxsElse').hidden = at; const sp = d.stationPos; $('#wxsStnPos').textContent = sp && sp.lat != null ? '(' + (+sp.lat).toFixed(4) + ', ' + (+sp.lon).toFixed(4) + ' · ' + toGrid(+sp.lat, +sp.lon) + ')' : '(set your position under Configuration › Station)'; } $('#wxsPath').value = d.wxPath || ''; $('#wxsComment').value = d.wxComment || '';
    }
    $('#wxsLast').textContent = d.lastSent ? 'Last report sent ' + fmtTime(d.lastSent) + '.' : '';
    $('#wxsPkt').textContent = d.lastPacket ? 'Last sent: ' + d.lastPacket : d.preview ? 'A report looks like: ' + d.preview : '';
    const o = d.obs;
    if (!o) { $('#wxsCards').innerHTML = '<div class="empty">No readings yet.</div>'; $('#wxsCharts').innerHTML = ''; return; }
    const r = d.rapid || {}, ws = r.speed != null ? r.speed : o.wind, wd = r.dir != null ? r.dir : o.dir, dp = this.dew(o.tempC, o.rh), fl = this.feels(o.tempC, o.rh, o.wind);
    const tr = o.trend3h == null ? '' : o.trend3h > 1 ? ' rising' : o.trend3h < -1 ? ' falling' : ' steady';
    const all = d.strikes || [], st = all.filter(x => x[2] === 1), no = all.filter(x => x[2] === 0).length, unk = all.filter(x => x[2] !== 1 && x[2] !== 0), last = st.length ? st[st.length-1] : null, near = st.length ? Math.min(...st.map(x => x[1])) : null;   // 3.74.0: checked against NOAA
    const rateIn = o.rainMin != null ? o.rainMin * 60 : null;
    $('#wxsCards').innerHTML =
      this.card('Temperature', this.t(o.tempC), [['Feels like', this.t(fl)], ['Dew point', this.t(dp)], ['Humidity', o.rh != null ? Math.round(o.rh) + '%' : null]]) +
      this.card('Wind', ws > 0.2 ? this.sp(ws) : 'Calm', [['From', ws > 0.2 ? Math.round(wd) + '° ' + compass(wd) : null], ['Gust', this.sp(o.gust)], ['Lull', this.sp(o.lull)], ['1-minute average', this.sp(o.wind)]], this.rose(wd, ws)) +
      this.card('Rain', this.rain(o.rainToday) + '<span class="wxsm"> today</span>', [['Rate', rateIn ? this.rain(rateIn) + ' per hour' : 'None now'], ['Last hour', this.rain(o.rain1h)], ['Last 24 hours', this.rain(o.rain24h)], ['Type', ['', 'Rain', 'Hail', 'Rain and hail'][o.precip] || '']]) +
      this.card('Pressure', this.pr(o.slpMb), [['Trend (3 hours)', o.trend3h == null ? 'Needs 3 hours of readings' : (o.trend3h > 0 ? '+' : '') + (this.imp() ? (o.trend3h * 0.02953).toFixed(2) + ' inHg' : o.trend3h.toFixed(1) + ' hPa') + tr], ['At the station', this.pr(o.stationMb)], ['Sea level correction', +(d.wxElevFt||0) ? 'For ' + d.wxElevFt + ' ft' : 'Set your height below']]) +
      this.card('Sun', o.uv != null ? 'UV ' + (+o.uv).toFixed(1) : '–', [['Solar radiation', o.solar != null ? Math.round(o.solar) + ' W/m²' : null], ['Brightness', o.lux != null ? Math.round(o.lux).toLocaleString() + ' lux' : null]]) +
      this.card('Lightning', st.length ? st.length + ' strike' + (st.length === 1 ? '' : 's') + '<span class="wxsm"> in 3 hours</span>' : all.length ? 'None confirmed' : 'None', [['Closest', near != null ? 'About ' + this.dist(near) : null], ['Last strike', last ? fmtTime(last[0]) + ', about ' + this.dist(last[1]) : null], ['Not checked yet', unk.length ? unk.length + ', closest about ' + this.dist(Math.min(...unk.map(x => x[1]))) : null], ['Not real, most likely', no ? no + ': NOAA has no lightning near you' : null],
        ['', no || unk.length ? 'Motors and switches can set it off too, so NOAA\'s map is checked. Takes 10 to 20 min.' : st.length ? 'The station gives distance only, not direction.' : 'Within about 25 miles, in the last 3 hours.']]) +
      this.card('Station', o.battery != null ? (+o.battery).toFixed(2) + ' V' : '–', [[this.brand(), o.serial], ['Hub', o.hub], ['Battery', o.battery == null ? null : o.battery >= 2.455 ? 'Good' : o.battery >= 2.39 ? 'OK, saving power' : 'Low']]);
    this.charts();
  },
  chart(title, series, fmt, opts){
    const W = 520, H = 150, P = 34, pts = series.flatMap(s => s.v.filter(p => p[1] != null && !isNaN(p[1])));
    if (pts.length < 2) return `<div class="wxchart"><div class="wxct">${title}</div><div class="muted small">Not enough history yet.</div></div>`;
    const t0 = Math.min(...pts.map(p => p[0])), t1 = Math.max(...pts.map(p => p[0]));
    let lo = Math.min(...pts.map(p => p[1])), hi = Math.max(...pts.map(p => p[1])); if (opts && opts.zero) lo = Math.min(0, lo); if (hi - lo < 1e-6) { hi += 1; lo -= opts && opts.zero ? 0 : 1; }
    const x = t => P + (W - P - 6) * (t - t0) / Math.max(1, t1 - t0), y = v => H - 18 - (H - 30) * (v - lo) / (hi - lo);
    const lines = series.map(s => `<path d="${s.v.filter(p => p[1] != null && !isNaN(p[1])).map((p,i) => (i ? 'L' : 'M') + x(p[0]).toFixed(1) + ' ' + y(p[1]).toFixed(1)).join('')}" fill="none" stroke="${s.c}" stroke-width="1.8"${s.dash ? ' stroke-dasharray="4 3"' : ''}/>`).join('');
    const fine = hi - lo < 3, fm = v => fine && !(opts && opts.fixed) ? (Math.round(v * 10) / 10).toFixed(1) : fmt(v);
    const ticks = [lo, (lo + hi) / 2, hi].map(v => `<text x="${P-4}" y="${y(v)+4}" text-anchor="end" font-size="10" fill="currentColor" fill-opacity=".6">${fm(v)}</text><line x1="${P}" x2="${W-6}" y1="${y(v)}" y2="${y(v)}" stroke="currentColor" stroke-opacity=".08"/>`).join('');
    const hrs = [t0, (t0 + t1) / 2, t1].map((t,i) => `<text x="${x(t)}" y="${H-3}" text-anchor="${['start','middle','end'][i]}" font-size="10" fill="currentColor" fill-opacity=".6">${new Date(t).toLocaleString([], t1 - t0 < 6 * 3600e3 ? {hour:'numeric', minute:'2-digit'} : {weekday:'short', hour:'numeric'})}</text>`).join('');
    const key = series.length > 1 ? `<span class="wxkey">${series.map(s => `<i style="background:${s.c}"></i>${s.n}`).join(' ')}</span>` : '';
    return `<div class="wxchart"><div class="wxct">${title} ${key}</div><svg viewBox="0 0 ${W} ${H}" width="100%" role="img" aria-label="${title} over the last 48 hours">${ticks}${lines}${hrs}</svg></div>`;
  },
  charts(){
    const h = this.d.hist || []; if (!h.length) { $('#wxsCharts').innerHTML = ''; return; }
    const T = c => this.imp() ? c * 9/5 + 32 : c, S = ms => this.imp() ? ms * 2.23694 : ms * 3.6, Pr = mb => this.imp() ? mb * 0.02953 : mb;
    let acc = 0; const rain = h.map(p => { acc += p[7] || 0; return [p[0], this.imp() ? acc / 25.4 : acc]; });
    $('#wxsCharts').innerHTML =
      this.chart('Temperature', [{n:'Temperature', c:'#F0B03C', v:h.map(p => [p[0], p[1] == null ? null : T(p[1])])}], v => Math.round(v) + '°') +
      this.chart('Wind', [{n:'Average', c:'#5BC0DE', v:h.map(p => [p[0], p[3] == null ? null : S(p[3])])}, {n:'Gust', c:'#9B8CFF', dash:1, v:h.map(p => [p[0], p[4] == null ? null : S(p[4])])}], v => Math.round(v), {zero:1}) +
      this.chart('Pressure (sea level)', [{n:'Pressure', c:'#7CD992', v:h.map(p => [p[0], p[6] == null ? null : Pr(p[6])])}], v => this.imp() ? v.toFixed(2) : Math.round(v), {fixed:1}) +
      this.chart('Rain (running total)', [{n:'Rain', c:'#4D8DFF', v:rain}], v => this.imp() ? v.toFixed(2) : v.toFixed(1), {zero:1, fixed:1});
  },
  brand(){ return (this.d && this.d.brand) || 'Tempest'; },
  // What to do for the kind of station that's picked
  how(){
    const k = $('#wxsKind').value, d = this.d || {}, ip = (d.ips || [])[0] || 'this computer\'s address', port = $('#wxsUp').value.trim() || '8098', eco = k === 'ecowitt'; $('#wxsTmp').hidden = $('#wxsPortF').hidden = k !== 'tempest'; $('#wxsAddrF').hidden = k !== 'davis'; $('#wxsUpF').hidden = k !== 'ecowitt' && k !== 'ambient';
    $('#wxsHow').innerHTML = k === 'davis' ? '<span class="hint">CommsUnit asks the WeatherLink Live once a minute over your network. Its address is in the WeatherLink app, under the device\'s network details, or in your router\'s list. Ask the router to always give it the same one. The older WeatherLink loggers don\'t work this way.</span>'
      : k === 'tempest' ? '' : `<div class="small">In ${eco ? 'Ecowitt\'s app (or WS View Plus)' : 'Ambient\'s awnet app'}, open your station and go to <b>Customized</b> (the custom server upload). Set:</div><table class="wxset"><tr><td>Customized</td><td><b>Enable</b></td></tr><tr><td>Protocol</td><td><b>Same as ${eco ? 'Ecowitt' : 'Ambient Weather'}</b></td></tr><tr><td>Server</td><td class="mono"><b>${esc(ip)}</b></td></tr><tr><td>Path</td><td class="mono"><b>/data/report/${eco ? '' : '?'}</b></td></tr><tr><td>Port</td><td class="mono"><b>${esc(port)}</b></td></tr><tr><td>Upload interval</td><td><b>60 seconds</b></td></tr></table><div class="row" style="gap:10px;margin-top:8px;flex-wrap:wrap"><button class="btn sm" type="button" id="wxsFw">Allow it in Windows Firewall</button><span class="hint">Save first. Nothing leaves your network.</span></div>`;
  },
  async save(){
    try { this.d = await api('/api/weather', {wxKind:$('#wxsKind').value, wxAddr:$('#wxsAddr').value.trim(), wxUpPort:$('#wxsUp').value.trim(), wxOn:$('#wxsOn').checked ? 'true' : 'false', wxElevFt:$('#wxsElev').value.trim(), wxPort:$('#wxsPort').value.trim(), wxVia:$('#wxsVia').value, wxEvery:$('#wxsEvery').value,
      wxCall:$('#wxsCall').value.trim().toUpperCase(), wxLat:$('#wxsLat').value.trim(), wxLon:$('#wxsLon').value.trim(), wxAtStation:(($$('[name=wxsAt]').find(r => r.checked) || {}).value === 'else' ? 'false' : 'true'), wxPath:$('#wxsPath').value.trim().toUpperCase(), wxComment:$('#wxsComment').value.trim()}); this.render(true); this.badge(); toast('Weather station settings saved.'); }
    catch(e){ toast(e.message, true); }
  }
};
$('#wxsSave').onclick = () => WXS.save();
$('#wxsKind').onchange = $('#wxsUp').oninput = () => WXS.how();
document.addEventListener('click', async e => { if (e.target.id !== 'wxsFw') return; try { await api('/api/weather', {firewall:true}); toast('Windows Firewall lets your weather station in from private networks.'); } catch(x){ toast(x.message, true); } });
$('#wxsSendNow').onclick = async () => { try { WXS.d = await api('/api/weather', {sendNow:true}); WXS.render(); toast('Weather report sent.'); } catch(e){ toast(e.message, true); } };
setTimeout(() => WXS.load(true), 2500);
setInterval(() => { if (WXS.d && WXS.d.on) WXS.load(false); }, 60000);
function fillGpsPort(){
  KTNC.fillPorts();
  const sel = $('#gGpsPort'), cur = sel.dataset.value || '';
  sel.innerHTML = '<option value="">'+(DEV.ports.length ? 'Choose the GPS COM port' : 'No COM ports found')+'</option>' +
    DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.port+(p.desc && p.desc!==p.port ? ': '+p.desc.replace(/\s*\((COM\d+)\)\s*$/,'') : ''))}</option>`).join('') +
    (cur && !DEV.ports.some(p => p.port===cur) ? `<option value="${esc(cur)}">${esc(cur)} (not connected now)</option>` : '');
  sel.value = cur;
}
$('#gGpsPort').addEventListener('change', e => { $('#gGpsPort').dataset.value = $('#gGpsPort').value; });
$('#gGpsCheck').innerHTML = '<div class="row"><button class="btn sm">Check the GPS</button><span class="small muted">Reads the port once to make sure a GPS is there and has a fix.</span></div><div class="state" style="margin-top:6px"></div>';
$('#gGpsCheck button').onclick = async e => {
  e.preventDefault();
  const port = $('#gGpsPort').value, st = $('#gGpsCheck .state');
  if (!port) { st.className='state bad'; st.textContent = 'Choose the GPS COM port first.'; return; }
  const r = await readGps(port, 0, st);
  if (r && r.baud && String(r.baud) !== ($('#gGpsBaud').value || '4800')) {
    $('#gGpsBaud').value = r.baud==4800 ? '' : String(r.baud); formToText();
    st.textContent += '. Set the GPS speed to ' + r.baud + ' to match.';
  }
  if (r) { CF.text = setLocationTag(CF.text, r.lat, r.lon); $('#cfText').value = CF.text; cfDirty(); readStationPreview(r.lat, r.lon); }
};
document.addEventListener('click', e => { if (['gGpsAdd', 'gGpsGo', 'gGpsMove'].includes(e.target.id)) { e.preventDefault(); GPSF.add($('#gGpsPort').value); } });
function readStationPreview(lat, lon){ MY.lat = lat; MY.lon = lon; try { MAP.mine(); } catch(e){ QUIET(e); } }
$('#bMode').addEventListener('change', () => {
  const v = $('#bSym').value;
  if ($('#bMode').value==='gps' && v==='/-') $('#bSym').value = '/>';
  if ($('#bMode').value==='fixed' && ['/>','/j','/k','/v'].includes(v) && !$('#bLat').value) $('#bSym').value = '/-';
}, true);
function beaconVis(){
  const gps = $('#bMode').value === 'gps';
  $$('.bm-fixed').forEach(e => e.style.display = gps ? 'none' : '');
  $$('.bm-gps').forEach(e => e.style.display = gps ? '' : 'none');
  $$('.bm-every').forEach(e => e.style.display = gps && $('#gSmart').value==='smart' ? 'none' : '');
  $('#bcnHint').textContent = gps ? 'Writes the GPSNMEA, TBEACON and SMARTBEACONING lines and turns off any fixed PBEACON.' : 'Edits the first PBEACON line. Add more beacons in File text.';
  // 3.74.0: one place to set the GPS up. This page uses the one under Connections; a port of its own shows only where one was set here before.
  const own = GPSF.on() ? GPSF.d.cfg.com : '', old = $('#gGpsPort').dataset.value || '';
  $('#gGpsHave').hidden = !own; $('#gGpsHave').innerHTML = own ? 'Uses the GPS on <b>' + esc(own) + '</b>, set up under Connections. <a href="#" id="gGpsGo">GPS settings</a>' : '';
  $('#gGpsNone').hidden = !!(own || old); $('#gGpsOld').hidden = !!own || !old;
  if (gps && own && old !== own) { $('#gGpsPort').dataset.value = own; $('#gGpsBaud').value = ''; fillGpsPort(); }
}


/* ================================================ USB SOUND ADAPTERS (cm108) */
let ADP = {adapters:[], raw:[]}, adpJob = null, adpTesting = null;
async function loadAdapters(){
  $('#adList').innerHTML = '<div class="empty">Looking for adapters…</div>';
  try { ADP = await api('/api/adapters'); } catch(e){ $('#adList').innerHTML = `<div class="note warn">${esc(e.message)}</div>`; return; }
  $('#adRaw').textContent = (ADP.raw||[]).join('\n');
  renderAdapters();
}
function adapterName(a){
  const f = (a.inputs[0] || a.outputs[0] || {}).full || '';
  const m = /\(([^)]*)\)?\s*$/.exec(f);
  return (m ? m[1].trim() : f) || a.product || 'USB sound adapter';
}
function renderAdapters(){
  const list = ADP.adapters || [];
  if (ADP.error) { $('#adList').innerHTML = `<div class="note warn">${esc(ADP.error)}</div>`; return; }
  if (!list.length) { $('#adList').innerHTML = '<div class="empty">No USB sound adapters found. Plug in the radio or interface and press Check again.</div>'; return; }
  const gpioCount = list.filter(a => a.gpio).length;
  const curIn = $('#cAdevIn').value, curHid = $('#cPttHid').value;
  $('#adList').innerHTML = list.map((a, i) => {
    const ins = a.inputs.map(d => d.full).join(', '), outs = a.outputs.map(d => d.full).join(', ');
    const inUse = a.inputs.some(d => d.name===curIn || String(d.num)===curIn);
    const pttUse = $('#cPttType').value==='CM108' && (curHid ? curHid.toLowerCase()===a.hid.toLowerCase() : (inUse && gpioCount===1));
    return `<div class="adrow">
      <div><b>${esc(adapterName(a))}</b>
        <div class="cc-sub">${ins || outs ? 'Receive: ' + esc(ins || 'none') + '<br>Transmit: ' + esc(outs || 'none') : 'Not showing up as a sound device right now'}</div>
        <div class="tags">${inUse ? '<span class="tag ig">Sound card in use</span>' : ''}${pttUse ? '<span class="tag ig">PTT in use</span>' : ''}</div></div>
      <div class="small">${esc(a.chip)}<div class="sub mono">${a.vid}:${a.pid}</div></div>
      <div class="small">${a.gpio ? '<span style="color:var(--green)">Has a PTT pin</span>' : '<span class="muted">No PTT pin</span>'}</div>
      <div class="row" style="justify-content:flex-end">
        ${a.inputs.length ? `<button class="btn sm" data-ad-sound="${i}">Use for sound</button>` : ''}
        ${a.gpio ? `<button class="btn sm" data-ad-ptt="${i}">${a.inputs.length ? 'Use for sound and PTT' : 'Use for PTT'}</button><button class="btn sm ${adpTesting===i?'keyed':'ghost'}" data-ad-test="${i}">${adpTesting===i?'Stop test':'Test PTT'}</button>` : ''}
      </div></div>`;
  }).join('');
}
function adapterSound(a){
  const dup = n => DEV.inputs.filter(d => d.name===n).length > 1;
  const di = a.inputs[0], doo = a.outputs[0];
  if (!di) return false;
  const inV = dup(di.name) ? String(di.num) : di.name;
  const outV = doo ? (DEV.outputs.filter(d => d.name===doo.name).length > 1 ? String(doo.num) : doo.name) : null;
  useSound(inV, outV);
  return true;
}
document.addEventListener('click', async e => {
  const s1 = e.target.closest('[data-ad-sound]'), s2 = e.target.closest('[data-ad-ptt]'), s3 = e.target.closest('[data-ad-test]');
  if (s1) { e.preventDefault(); adapterSound(ADP.adapters[+s1.dataset.adSound]); renderAdapters(); }
  if (s2) {
    e.preventDefault(); const a = ADP.adapters[+s2.dataset.adPtt];
    adapterSound(a);
    $('#cPttType').value = 'CM108';
    $('#cPttHid').value = ADP.adapters.filter(x => x.gpio).length > 1 ? a.hid : '';   // name it when Dire Wolf would otherwise have to guess
    pttVis(); formToText(); rsRender(); renderAdapters();
    toast('Push to talk set to this adapter\'s PTT pin');
  }
  if (s3) {
    e.preventDefault(); const i = +s3.dataset.adTest, a = ADP.adapters[i];
    if (adpJob) { const was = adpTesting; await api('/api/stop', {job:adpJob}).catch(()=>{}); if (was === i) return; }
    if (TNC.running && !await ASK.yes('The TNC is running. Testing PTT while it runs can interfere with it. Test anyway?')) return;
    try {
      adpJob = await start('cm108', [a.hid].concat($('#cPttGpio').value.trim() ? [$('#cPttGpio').value.trim()] : []));
      adpTesting = i; renderAdapters();
      listen(adpJob, 'cm108', {exit: () => { adpJob = null; adpTesting = null; renderAdapters(); }});
      setTimeout(() => { if (adpTesting === i && adpJob) api('/api/stop', {job:adpJob}).catch(()=>{}); }, 20000);   // stop by itself after 20 s
      toast('Keying once a second for up to 20 seconds');
    } catch(err){ toast(err.message, true); }
  }
});
$('#adRefresh').onclick = e => { e.preventDefault(); loadDevices().then(loadAdapters); };
function showAdapters(){ go('setup'); $('#advAudio').open = true; loadAdapters(); setTimeout(() => $('#adPanel').scrollIntoView({block:'start'}), 100); }
function adapterLabelForHid(){
  const h = $('#cPttHid').value; const a = h && (ADP.adapters||[]).find(x => x.hid.toLowerCase()===h.toLowerCase());
  $('#cPttHidLabel').textContent = h ? 'Adapter: ' + (a ? adapterName(a) : 'chosen in the list above') : '';
}

/* ================================================ FIND MY SOUND CARD */
const FD = {list0:null, before:null, poll:null, lvl:null, peaks:{}};
const devNames = r => r.inputs.map(d => 'i:'+(d.full||d.name)).concat(r.outputs.map(d => 'o:'+(d.full||d.name)));
function finderOpen(){
  $('#finder').classList.add('show'); finderTab('plug');
  $('#fdPlugState').textContent = ''; $('#fdPlugResult').innerHTML = ''; $('#fdUnplugged').disabled = false; $('#fdUnplugged').textContent = "It's unplugged";
  api('/api/devices').then(r => { FD.list0 = r; }).catch(()=>{});
}
function finderClose(){ $('#finder').classList.remove('show'); clearInterval(FD.poll); clearInterval(FD.lvl); FD.poll = FD.lvl = null; }
function finderTab(t){
  $$('[data-fd]').forEach(b => b.classList.toggle('on', b.dataset.fd===t));
  $('#fdPlug').style.display = t==='plug' ? '' : 'none'; $('#fdListen').style.display = t==='listen' ? '' : 'none';
  clearInterval(FD.lvl); FD.lvl = null;
  if (t==='listen') { FD.peaks = {}; listenTick(); FD.lvl = setInterval(listenTick, 900); }
}
$$('[data-fd]').forEach(b => b.onclick = () => finderTab(b.dataset.fd));
document.addEventListener('click', e => { if (e.target.closest('[data-finder]')) { e.preventDefault(); finderOpen(); } });
$('#fdClose').onclick = finderClose;
document.addEventListener('keydown', e => { if (e.key==='Escape' && $('#finder').classList.contains('show')) finderClose(); });
$('#fdUnplugged').onclick = async () => {
  let now; try { now = await api('/api/devices'); } catch(e){ toast(e.message, true); return; }
  if (FD.list0 && devNames(now).length >= devNames(FD.list0).length && !FD.retry) {
    FD.retry = true; FD.list0 = now;
    $('#fdPlugState').innerHTML = '<span style="color:var(--red)">No sound device disappeared yet. Make sure the USB cable is out (or the radio is off), wait a few seconds, then press the button again.</span>';
    return;
  }
  FD.retry = false; FD.before = now;
  $('#fdUnplugged').disabled = true; $('#fdUnplugged').textContent = 'Waiting…';
  $('#fdPlugState').textContent = 'Now plug it back in (or turn the radio on). Watching for a new sound device…';
  const t0 = Date.now(); clearInterval(FD.poll);
  FD.poll = setInterval(async () => {
    let r; try { r = await api('/api/devices'); } catch(e){ return; }
    const was = new Set(devNames(FD.before));
    const newIn = r.inputs.filter(d => !was.has('i:'+(d.full||d.name))), newOut = r.outputs.filter(d => !was.has('o:'+(d.full||d.name)));
    if (newIn.length || newOut.length) {
      await new Promise(res => setTimeout(res, 1500));   // Windows adds recording and playback a moment apart
      try { r = await api('/api/devices'); } catch(e){ QUIET(e); }
      const ni = r.inputs.filter(d => !was.has('i:'+(d.full||d.name))), no = r.outputs.filter(d => !was.has('o:'+(d.full||d.name)));
      clearInterval(FD.poll); FD.poll = null; DEV = devTidy(r); devLoaded = true;
      $('#fdUnplugged').disabled = false; $('#fdUnplugged').textContent = "It's unplugged";
      $('#fdPlugState').textContent = '';
      const dup = (arr, d) => arr.filter(x => x.name===d.name).length > 1 ? String(d.num) : d.name;
      const inV = ni[0] ? dup(r.inputs, ni[0]) : '', outV = no[0] ? dup(r.outputs, no[0]) : '';
      $('#fdPlugResult').innerHTML = `<div class="result-block"><div class="k">Found it</div>
        <dl class="kv" style="margin-top:6px"><dt>Receive from</dt><dd>${esc(ni.map(d=>d.full).join(', ') || 'no new recording device')}</dd><dt>Transmit to</dt><dd>${esc(no.map(d=>d.full).join(', ') || 'no new playback device')}</dd></dl>
        <div class="row" style="margin-top:10px">${inV ? '<button class="btn primary" id="fdUse">Use this sound card</button>' : ''}</div></div>`;
      if (inV) $('#fdUse').onclick = () => { useSound(inV, outV || null); finderClose(); loadAdapters(); };
      return;
    }
    if (Date.now() - t0 > 45000) {
      clearInterval(FD.poll); FD.poll = null; $('#fdUnplugged').disabled = false; $('#fdUnplugged').textContent = "It's unplugged";
      $('#fdPlugState').innerHTML = '<span style="color:var(--red)">No new sound device appeared. Check the USB cable and try again, or use Listen for it.</span>';
    }
  }, 1000);
};
async function listenTick(){
  let r; try { r = await api('/api/levels'); } catch(e){ return; }
  if (!$('#finder').classList.contains('show') || $('#fdListen').style.display==='none') return;
  r.inputs.forEach(d => { const k = d.full||d.name; FD.peaks[k] = Math.max((FD.peaks[k]||0) * 0.85, d.level > 0 ? d.level : 0); });
  const best = Object.entries(FD.peaks).sort((a,b) => b[1]-a[1])[0];
  const dup = d => r.inputs.filter(x => x.name===d.name).length > 1 ? String(d.num) : d.name;
  $('#fdLevels').innerHTML = r.inputs.map(d => {
    const k = d.full||d.name, hot = best && best[0]===k && best[1] >= 8;
    return `<div class="lvrow${hot?' hot':''}"><div class="nm" title="${esc(k)}">${esc(k)}${d.error ? ' <span class="muted small">(' + esc(d.error) + ')</span>' : ''}</div>
      <div class="bar"><i style="width:${Math.max(0, d.level)}%"></i></div>
      <button class="btn sm${hot?' primary':''}" data-lv="${esc(dup(d))}">Use this one</button></div>`;
  }).join('') || '<div class="empty">No recording devices found.</div>';
  $$('[data-lv]').forEach(b => b.onclick = () => { useSound(b.dataset.lv, null); finderClose(); loadAdapters(); });
}

