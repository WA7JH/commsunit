const ADSB = {
  cfg:null,
  async load(){
    try { this.cfg = await api('/api/adsb'); } catch(e){ return; }
    $('#acHost').value = this.cfg.host; $('#acMode').value = this.cfg.mode; $('#acPort').value = this.cfg.port;
    $('#acPortSel').value = +this.cfg.port === stdPort() ? 'std' : 'custom'; acPortUi(); acRegLoad();
    this.status(this.cfg); AIRSRC.show();
    // 2.7.3: the map switch only shows and hides. Turn collection back on where a source is set up, and keep the map as it was.
    try { if (!localStorage.getItem('dws.acView')) { localStorage.setItem('dws.acView', '1'); if (!this.cfg.on && this.cfg.source && this.cfg.source !== 'off') { $('#mapAc').checked = false; saveMapPrefs(); this.save(true); } } } catch(e){ QUIET(e); }
    this.feeds = (this.cfg.feeds || []).map(f => Object.assign({}, f)); this.renderFeeds(); this.feedStatus(this.cfg.feeds || []);
  },
  feeds:[],
  feedAddr(f){ return f.type==='json' ? (f.url||'') : f.host ? f.host + (f.port ? ':'+f.port : '') : ''; },
  renderFeeds(){
    const types = [['json','Decoded aircraft list (aircraft.json over HTTP)'],['uat978','978 decoded JSON (dump978-fa, usually port 30979)'],['sbs','Decoded positions (BaseStation)'],['raw','Raw messages']];
    $('#acFeeds').innerHTML = this.feeds.length ? this.feeds.map((f, i) => `<div class="feedrow" data-i="${i}">
      <select aria-label="Source type" data-k="type">${types.map(([v,t]) => `<option value="${v}"${f.type===v?' selected':''}>${t}</option>`).join('')}</select>
      <input class="mono" data-k="addr" aria-label="Address" value="${esc(this.feedAddr(f))}" placeholder="${f.type==='json' ? 'http://192.168.1.20/skyaware978/data/aircraft.json' : f.type==='raw' ? '192.168.1.20:30002' : f.type==='uat978' ? '192.168.1.20:30979' : '192.168.1.20:30003'}">
      <label class="check small" title="Tick for a 978 MHz UAT receiver, so its aircraft get a UAT tag"><input type="checkbox" data-k="uat"${f.uat?' checked':''}> 978 MHz UAT</label>
      <button class="btn sm ghost" data-feeddel="${i}">Remove</button>
      <div class="state" data-feedst="${esc(f.id||'')}">${f.hint ? esc(f.hint) : ''}</div><div class="small" data-feedfix="${i}"></div></div>`).join('') : '<p class="small muted" style="margin:0">None yet.</p>';
    $$('#acFeeds .feedrow').forEach(row => {
      const f = this.feeds[+row.dataset.i];
      row.querySelector('[data-k=type]').onchange = e => { this.readFeeds(); f.type = e.target.value; if (f.type === 'uat978') f.uat = true; this.renderFeeds(); };
      row.querySelector('[data-k=addr]').oninput = e => { if (f.type==='json' && /978/.test(e.target.value) && !f.uatTouched) { f.uat = true; row.querySelector('[data-k=uat]').checked = true; } };
      row.querySelector('[data-k=uat]').onchange = e => { f.uat = e.target.checked; f.uatTouched = true; };
      row.querySelector('[data-feeddel]').onclick = () => { this.readFeeds(); this.feeds.splice(+row.dataset.i, 1); this.renderFeeds(); };
    });
  },
  readFeeds(){
    $$('#acFeeds .feedrow').forEach(row => {
      const f = this.feeds[+row.dataset.i], a = row.querySelector('[data-k=addr]').value.trim();
      f.type = row.querySelector('[data-k=type]').value; f.uat = row.querySelector('[data-k=uat]').checked;
      if (f.type === 'json') { f.url = a; f.host = ''; f.port = 0; }
      else { const m = a.replace(/^[a-z]+:\/\//i,'').match(/^(.+?)(?::(\d+))?$/); f.url = ''; f.host = m ? m[1] : ''; f.port = m && m[2] ? +m[2] : 0; }
    });
    return this.feeds;
  },
  feedStatus(list){
    (list||[]).forEach(f => {
      const el = document.querySelector(`[data-feedst="${CSS.escape(f.id)}"]`); if (!el) return;
      el.className = 'state' + (f.state==='connected' ? ' ok' : f.state==='error' || f.state==='stale' ? ' bad' : '');
      el.textContent = f.state==='connected' ? `Receiving: ${f.count} aircraft with positions${f.uat ? ' on 978 MHz' : ''}.`
        : f.state==='connecting' ? 'Connecting…' : f.state==='stale' ? f.detail : f.state==='error' ? 'Can\'t read it: '+f.detail+'. Trying again.' : 'Off. Tick Aircraft on the Map page to start.';
      if (f.state === 'error' && f.type === 'json' && /\b404\b/.test(f.detail || '')) this.offerFix(f);
    });
  },
  // A source that answers 404 (usually a typo in the path): look on the same host for the real list and offer it.
  fixed:{},
  async offerFix(f){
    const i = this.feeds.findIndex(x => x.id === f.id); if (i < 0) return;
    const show = () => { const el = document.querySelector(`[data-feedfix="${i}"]`), r = this.fixed[f.url]; if (!el || !r || !r.found) return;
      const fnd = r.found, addr = fnd.type === 'json' ? fnd.url : fnd.host + ':' + fnd.port;
      el.innerHTML = `Found an aircraft list at <span class="mono">${esc(addr)}</span>. <button class="btn sm" type="button" data-feeduse="${i}">Use this</button>`;
      el.querySelector('[data-feeduse]').onclick = () => { this.readFeeds(); const t = this.feeds[i]; t.type = fnd.type; t.url = fnd.url || ''; t.host = fnd.host || ''; t.port = fnd.port || 0; t.uat = !!fnd.uat; this.renderFeeds(); this.saveFeeds(); }; };
    if (this.fixed[f.url] !== undefined) { show(); return; }
    this.fixed[f.url] = null;
    try { this.fixed[f.url] = await api('/api/adsb', {action:'probe', host:f.url, skip:f.url, main:(this.cfg && this.cfg.host) || ''}); } catch(e){ return; }
    show();
  },
  // Add a source: start from the main receiver's address and look for its 978 (or other) aircraft list.
  async addSource(){
    this.readFeeds();
    const host = (this.cfg && this.cfg.source !== 'sdr' && this.cfg.host) || (this.feeds.find(f => f.url || f.host) || {}).url || (this.feeds.find(f => f.host) || {}).host || '';
    const f = {type:'json', url:'', uat:false, hint:''}; this.feeds.push(f);
    const h = String(host).replace(/^[a-z]+:\/\//i, '').split(/[\/:]/)[0];
    if (!h) { this.renderFeeds(); const r = $$('#acFeeds .feedrow').at(-1); r && r.querySelector('[data-k=addr]').focus(); return; }
    f.url = 'http://' + h + '/'; f.hint = 'Looking for an aircraft list on ' + h + '…'; this.renderFeeds();
    const skip = this.feeds.filter(x => x !== f).map(x => x.type === 'json' ? x.url : x.host + ':' + (x.port || '')).join('\n');
    let r = null; try { r = await api('/api/adsb', {action:'probe', host:h, skip, main:(this.cfg && this.cfg.host) || ''}); } catch(e){ QUIET(e); }
    this.readFeeds();
    if (r && r.found) { const fnd = r.found; f.type = fnd.type; f.url = fnd.url || ''; f.host = fnd.host || ''; f.port = fnd.port || 0; f.uat = !!fnd.uat; f.hint = 'Found at ' + (fnd.url || fnd.host + ':' + fnd.port) + '. Save sources to start reading it.'; }
    else f.hint = 'No aircraft list found on ' + h + '. Finish the address, for example http://' + h + '/skyaware978/data/aircraft.json.';
    this.renderFeeds();
    const row = $$('#acFeeds .feedrow').at(-1), inp = row && row.querySelector('[data-k=addr]'); if (inp && !(r && r.found)) { inp.focus(); inp.setSelectionRange(inp.value.length, inp.value.length); }
  },
  async saveFeeds(){
    const feeds = this.readFeeds().filter(f => (f.type==='json' ? f.url : f.host));
    const bad = feeds.find(f => f.type==='json' && !/^https?:\/\//i.test(f.url) && /^[a-z]+:/i.test(f.url));
    if (bad) { toast('An aircraft list address starts with http:// or https://.', true); return; }
    const src = ($$('[name=acSrc]').find(r => r.checked) || {}).value || 'remote';
    const on = feeds.length > 0 || src !== 'off';
    const port = $('#acPortSel').value==='custom' ? (+$('#acPort').value || stdPort()) : stdPort();
    try {
      this.cfg = await api('/api/adsb', {on, source:src, host:$('#acHost').value.trim() || '127.0.0.1', port, mode:$('#acMode').value, feeds:feeds.map(f => ({id:f.id||'', type:f.type, url:f.url, host:f.host, port:f.port, uat:!!f.uat, on:true}))});
      this.feeds = (this.cfg.feeds||[]).map(f => Object.assign({}, f)); this.renderFeeds(); this.feedStatus(this.cfg.feeds); this.status(this.cfg); AIRSRC.show();
      MAP.applyView(); MAP.redrawAll();
      toast(feeds.length ? 'Saved. Reading ' + feeds.length + ' extra source' + (feeds.length>1?'s':'') + '.' : 'Saved.');
    } catch(e){ toast(e.message, true); }
  },
  async save(on){
    const port = $('#acPortSel').value==='custom' ? (+$('#acPort').value || stdPort()) : stdPort();
    try { this.cfg = await api('/api/adsb', {on, source:($$('[name=acSrc]').find(r => r.checked) || {}).value || 'remote', host:$('#acHost').value.trim() || '127.0.0.1', port, mode:$('#acMode').value}); this.status(this.cfg); AIRSRC.show(); }
    catch(e){ toast(e.message, true); }
    if (!on) { Object.keys(MAP.ents).filter(k => k.startsWith('ac:')).forEach(k => this.drop(k)); }   // collection stopped in Configuration
  },
  status(ev){
    if (this.cfg && this.cfg.source === 'off' && ev.state !== 'off') ev = {state:'off'};   // a reader that was still trying when it was turned off
    const st = $('#acState');
    st.className = 'state' + (ev.state==='connected' ? ' ok' : ev.state==='error' ? ' bad' : '');
    st.textContent = ev.state==='connected' ? 'Receiving from '+ev.detail+'.' : ev.state==='connecting' ? 'Connecting to '+ev.detail+'…' : ev.state==='error' ? 'Can\'t reach the receiver: '+ev.detail+'. Trying again.' : this.cfg && this.cfg.source === 'off' ? 'Off.' : 'Off. Press Connect.';
    $('#acSave').textContent = ev.state==='off' ? 'Connect' : 'Reconnect';
  },
  drop(key){ MAP.unmark(key); const l = MAP.lines[key]; if (l) { l.remove(); delete MAP.lines[key]; } delete MAP.ents[key]; if (MAP.follow===key) MAP.setFollow(key); },
  onEvent(ev){
    clearTimeout(this.kt); this.kt = setTimeout(() => ACF.render(), 800);
    (ev.gone||[]).forEach(h => this.drop('ac:'+h));
    clearTimeout(this.et); this.et = setTimeout(() => EMG.check(), 300);
    (ev.planes||[]).forEach(a => {
      const key = 'ac:'+a.hex;
      let e = MAP.ents[key];
      if (!e) e = MAP.ents[key] = {key, ac:true, hex:a.hex, track:[]};
      Object.assign(e, {at:Date.now(), label:a.call || a.n || a.hex.replace(/^~/,''), lat:a.lat, lon:a.lon, alt:a.alt, speed:a.spd, course:a.trk, last:LH.of(ev, a), n:a.n, owner:a.owner, model:a.model, role:a.role||'', why:a.why||'', bands:a.bands||[], rb:!!a.rb, sq:a.sq||'', em:a.em||'', kind:a.kind||'', fam:a.fam||'', bl:a.bl||0, vr:a.vr, gnd:a.gnd, t:a.t||'', tdesc:a.tdesc||'', cat:a.cat||''});
      const t = e.track, p = t[t.length-1];
      if (!p || distKm(p[0], p[1], a.lat, a.lon) > 0.05) { t.push([a.lat, a.lon, e.last]); if (t.length > 500) t.shift(); }
      MAP.draw(e);
      if (MAP.follow === key) MAP.trackInfo();
    });
  }
};
$('#acFeedAdd').onclick = () => ADSB.addSource();
$('#acFeedSave').onclick = () => ADSB.saveFeeds();
$('#mapAc').onchange = () => { if ($('#mapAc').checked && ADSB.cfg && ADSB.cfg.source === 'off' && !(ADSB.cfg.feeds||[]).length) toast('Aircraft aren\'t set up yet. Choose where they come from on the Configuration page.'); saveMapPrefs(); MAP.applyView(); MAP.redrawAll(); };   // show or hide only: collection keeps running
$('#acSave').onclick = () => { $('#mapAc').checked = true; saveMapPrefs(); $$('[name=acSrc]').forEach(r => r.checked = r.value==='remote'); srcVis(); ADSB.save(true); };
$('#acMode').onchange = () => acPortUi();


/* ---- map view: names, dark, size, pop out, full screen */
$('#mapNames').addEventListener('change', () => NAMES.set($('#mapNames').checked));
[...Object.values(NAMES.of).map(id => '#' + id),'#mapDark','#mapLights','#mapNavLights','#mapAcNav','#mapContrails'].forEach(id => $(id).addEventListener('change', () => { saveMapPrefs(); MAP.applyView(); }));
$('#mapAnimate').addEventListener('change', () => { try { localStorage.setItem('dws.animate', $('#mapAnimate').checked ? '1' : '0'); } catch(e){ QUIET(e); } MOTION.apply(); MAP.redrawAll && MAP.redrawAll(); });
if (MOTION.mq) { const f = () => MOTION.apply(); MOTION.mq.addEventListener ? MOTION.mq.addEventListener('change', f) : MOTION.mq.addListener(f); }
MOTION.apply();
$('#mapNightLights').addEventListener('change', () => { saveMapPrefs(); MAP.redrawAll(); });
['#mapSize','#mapScale'].forEach(id => $(id).addEventListener('input', () => { clearTimeout(MAP.st); MAP.st = setTimeout(() => { saveMapPrefs(); MAP.redrawAll(); }, 80); }));
$('#mapMyLabel').addEventListener('change', () => { NAMES.apply(); saveMapPrefs(); MAP.mine(); });
$('#mapMe').addEventListener('change', () => { saveMapPrefs(); MAP.redrawAll(); });
$('#mapFade').addEventListener('input', () => { if (MAP.base) MAP.base.setOpacity(+$('#mapFade').value/100); saveMapPrefs(); });
$('#mapWx').addEventListener('change', () => { saveMapPrefs(); WX.apply(); });
$('#mapWxOp').addEventListener('input', () => { saveMapPrefs(); if (WX.live && !WX.playing) WX.live.setOpacity(+$('#mapWxOp').value/100); });
$('#mapWxSnow').addEventListener('change', () => { saveMapPrefs(); WX.stop(); if (WX.live) WX.live.setUrl(WX.url('nexrad-n0q-900913')); WX.noTypes = false; WXKEY.update(); setTimeout(() => WX.info(true), 4000); });
['#mapSnow', '#mapWxTop'].forEach(id => $(id).addEventListener('change', () => { saveMapPrefs(); WX.apply(); }));
$('#mapSnowOp').addEventListener('input', () => { saveMapPrefs(); if (WX.snow) WX.snow.setOpacity(+$('#mapSnowOp').value/100); });
$('#mapWxWarn').addEventListener('change', () => { saveMapPrefs(); WX.alerts(); });
$('#mapWxLab').addEventListener('change', () => { saveMapPrefs(); MAP.redrawAll(); });
$('#mapLtg').addEventListener('change', () => { saveMapPrefs(); WX.applyLtg(); });
$('#mapLtgOp').addEventListener('input', () => { saveMapPrefs(); if (WX.ltg) WX.ltg.setOpacity(+$('#mapLtgOp').value/100); });
$('#mapLtgNear').addEventListener('change', () => { saveMapPrefs(); WX.ltgSpots(); });
$('#mapWxPlay').onclick = () => WX.play();
$('#mapAton').addEventListener('change', () => { saveMapPrefs(); MAP.applyView(); MAP.redrawAll(); });
$('#mapAprs').addEventListener('change', () => { saveMapPrefs(); if (MAP.map) MAP.map.closePopup(); MAP.redrawAll(); MAP.towerGroups(); });
$('#mapAtonFlash').addEventListener('change', () => saveMapPrefs());
$('#mapLightBr').addEventListener('input', () => { saveMapPrefs(); LAMPS.tick(); });
[['#mapAcLightBr','--acb'],['#mapApLightBr','--apb']].forEach(([id, v]) => $(id).addEventListener('input', () => { $('#mapBox').style.setProperty(v, +$(id).value/100); saveMapPrefs(); }));
$('#mapPop').onclick = async () => { try { await api('/api/popout', {}); toast('Opened the map in its own window.'); } catch(e){ toast(e.message, true); } };
// Full screen shows only the map, so dialogs, toasts and notes move into it while it's full screen, and back after.
const FSMOVE = { home:new Map(),
  sync(){
    const fs = document.fullscreenElement, els = [...document.querySelectorAll('.overlay'), $('#toast'), $('#clockMenu'), document.querySelector('.notestack')].filter(Boolean);
    els.forEach(el => {
      if (fs) { if (!this.home.has(el)) this.home.set(el, {p:el.parentNode, n:el.nextSibling}); if (el.parentNode !== fs && !el.contains(fs)) { fs.appendChild(el); if (!el._fsStop && window.L) { L.DomEvent.disableClickPropagation(el); L.DomEvent.disableScrollPropagation(el); ['pointerdown','keydown','dblclick','contextmenu'].forEach(t => el.addEventListener(t, ev => ev.stopPropagation())); el._fsStop = true; } } }
      else { const h = this.home.get(el); if (h && el.parentNode !== h.p) h.p.insertBefore(el, h.n && h.n.parentNode === h.p ? h.n : null); }
    });
    if (!fs) this.home.clear();
  }
};
document.addEventListener('fullscreenchange', () => FSMOVE.sync());
document.addEventListener('fullscreenchange', () => { const fc = $('#mapFullCtl'); if (fc) { const on = document.fullscreenElement === $('#mapBox'); fc.innerHTML = on ? FULL_ICON.off : FULL_ICON.on; fc.title = on ? 'Exit full screen (Esc)' : 'Full screen map (Esc to exit)'; fc.setAttribute('aria-label', fc.title); } setTimeout(() => MAP.map && MAP.map.invalidateSize(), 150); });

/* ---- aircraft colors: role first, then military, then airline, then private */
const AIRLINES = {
  ASA:['Alaska Airlines','#01426A'], QXE:['Horizon Air','#01426A'], SKW:['SkyWest','#22355E'], DAL:['Delta','#C01933'], UAL:['United','#005DAA'], AAL:['American','#0078D2'],
  SWA:['Southwest','#304CB2'], JBU:['JetBlue','#0033A0'], FFT:['Frontier','#248168'], NKS:['Spirit','#E6C700'], HAL:['Hawaiian','#5B2C86'], SCX:['Sun Country','#F7941D'],
  AAY:['Allegiant','#F5A623'], ACA:['Air Canada','#D22630'], JZA:['Air Canada Jazz','#D22630'], WJA:['WestJet','#00A3AD'], ENY:['Envoy','#0078D2'], RPA:['Republic','#4A6FA5'],
  CPZ:['Compass','#C01933'], EDV:['Endeavor','#C01933'], ASH:['Mesa','#005DAA'], PDT:['Piedmont','#0078D2'], KAP:['Cape Air','#2E7D32'], KEN:['Kenmore Air','#1F6F8B'],
  FDX:['FedEx','#4D148C'], UPS:['UPS','#5C3B1E'], GTI:['Atlas Air','#1F4E9D'], ABX:['ABX Air','#C8102E'], ATN:['Air Transport International','#455A64'], AMF:['Ameriflight','#B71C1C'], CKS:['Kalitta','#B8860B'], PAC:['Polar Air Cargo','#1F4E9D'],
  BAW:['British Airways','#075AAA'], DLH:['Lufthansa','#05164D'], AFR:['Air France','#002157'], KLM:['KLM','#00A1DE'], ICE:['Icelandair','#1D3E80'], VIR:['Virgin Atlantic','#DA0530'], CFG:['Condor','#F2B705'],
  KAL:['Korean Air','#00A1DE'], ANA:['ANA','#13448F'], JAL:['Japan Airlines','#CC0000'], EVA:['EVA Air','#00704A'], CAL:['China Airlines','#D4237A'], CPA:['Cathay Pacific','#006564'],
  SIA:['Singapore Airlines','#1D3E80'], CCA:['Air China','#E30613'], CES:['China Eastern','#1A4F9C'], CSN:['China Southern','#0B6BB3'], HVN:['Vietnam Airlines','#00808F'],
  QFA:['Qantas','#E40000'], ANZ:['Air New Zealand','#222222'], UAE:['Emirates','#D71921'], QTR:['Qatar Airways','#5C0632'], ETD:['Etihad','#BD8B13'], THY:['Turkish Airlines','#C70A0C'],
  AMX:['Aeromexico','#0B2343'], VOI:['Volaris','#A1067E'], VIV:['Viva Aerobus','#00A94F'], PAL:['Philippine Airlines','#0038A8'], AAR:['Asiana','#B22234'], FIN:['Finnair','#0B1560'], SAS:['SAS','#000F6E'], EIN:['Aer Lingus','#007A53'], IBE:['Iberia','#D7192D']
};
const ROLECOL = {law:'#E5484D', fire:'#E5484D', med:'#3B82F6', mil:'#8A9399'};
function acAirline(e){ const m = /^([A-Z]{3})\d/.exec(e.label||''); return m && AIRLINES[m[1]] ? AIRLINES[m[1]][0] : ''; }
const AC_SPECIAL = ['emg','law','fire','med','cg','hl'];
const SQ_MEAN = {'7500':'Hijack','7600':'Radio failure','7700':'Emergency'};
const EM_MEAN = {general:['7700','Emergency'], unlawful:['7500','Hijack'], nordo:['7600','Radio failure'], lifeguard:['','Medical emergency'], minfuel:['','Minimum fuel'], downed:['','Downed aircraft']};
// The emergency an aircraft is declaring, as {code, text}, or null.
function acEmerg(e){
  if (!e || !e.ac) return null;
  if (SQ_MEAN[e.sq]) return {code:e.sq, text:SQ_MEAN[e.sq]};
  const m = EM_MEAN[e.em]; return m ? {code:m[0], text:m[1]} : null;
}
function acColor(e){
  if (acEmerg(e)) return {role:'emg', fill:'#FF2D2D', stroke:'#FFFFFF'};
  if (!e._nohl && HL.has(e.key)) return Object.assign(acColor(Object.assign({}, e, {_nohl:true, role:e.role === 'hl' ? '' : e.role})), {role:'hl'});   // shared highlight: its own color, yellow rings
  if (e.role === 'hl') return Object.assign(acColor(Object.assign({}, e, {role:''})), {role:'hl'});   // highlight keeps its normal color, rings go yellow
  if (e.role === 'cg') return {role:'cg', fill:'#F97316', stroke:'#10161B'};
  if (e.role === 'law' || e.role === 'fire' || e.role === 'med') return {role:e.role, fill:ROLECOL[e.role], stroke:'#10161B'};
  if (e.role === 'mil') return {role:'', fill:'#8A9399', stroke:'#10161B'};
  const m = /^([A-Z]{3})\d/.exec(e.label||'');
  if (m && AIRLINES[m[1]]) return {role:'', fill:AIRLINES[m[1]][1], stroke:'#E4ECF0'};
  if (/^N\d/.test(e.label||'') || (e.n && !(e.label||'').match(/^[A-Z]{3}\d/))) return {role:'', fill:'#E4ECF0', stroke:'#10161B'};
  return {role:'', fill:'#F0B03C', stroke:'#10161B'};
}


/* ---- aircraft filter: categories and airlines currently on the map */
function titleCase(t){ return String(t).split(/(\s+)/).map(w => /\d/.test(w) || /^(LLC|INC|CO|II|III|USA|US|FAA|DNR|WA)$/.test(w) ? w : w.toLowerCase().replace(/(^|[-'(\/])([a-z])/g, (m, a, b) => a + b.toUpperCase())).join(''); }
// Aircraft shapes (24x24, nose up). Light positions: nav [red, green], strobes, beacon.
// rotors: [cx, cy, r, reverse] spinning discs (helicopters, tiltrotor, drone).
const AC_SHAPES = {
  // generic airliner (also used when only "large" is known)
  large:{turn:true, d:'M12 2c.8 0 1.3.7 1.3 1.6V9l7.7 4.4v2l-7.7-2.3v4.8l2.3 1.7V21L12 20.1 8.4 21v-1.4l2.3-1.7v-4.8L3 15.4v-2L10.7 9V3.6C10.7 2.7 11.2 2 12 2z',
    lights:{nav:[[3.2,14.4],[20.8,14.4]], st:[[3.2,14.4],[20.8,14.4]], bc:[12,11.6]}},
  // narrow-body twin jet (737, A320, E175, P-8)
  narrow:{turn:true, d:'M12 1.4c.75 0 1.2.75 1.2 1.7v5.5l8.6 5v1.7l-8.6-2.6v6.1l2.7 1.9v1.4l-3.9-1-3.9 1v-1.4l2.7-1.9v-6.1l-8.6 2.6v-1.7l8.6-5V3.1c0-.95.45-1.7 1.2-1.7zM6.6 11.4v2.6h1.5v-2.6zM15.9 11.4v2.6h1.5v-2.6z',
    lights:{nav:[[2.4,14.6],[21.6,14.6]], st:[[2.4,14.6],[21.6,14.6]], bc:[12,11]}},
  // wide-body twin (777, 787, A330, A350)
  wide:{turn:true, d:'M12 .8c1 0 1.6.9 1.6 2.1v5.6l9.2 5.3v1.9l-9.2-2.6v6.2l3 2v1.5l-4.6-1-4.6 1v-1.5l3-2v-6.2l-9.2 2.6v-1.9l9.2-5.3V2.9C10.4 1.7 11 .8 12 .8zM5.6 11.6v3.2h2.1v-3.2zM16.3 11.6v3.2h2.1v-3.2z',
    lights:{nav:[[1.5,15],[22.5,15]], st:[[1.5,15],[22.5,15]], bc:[12,11]}},
  // four engines (747, KC-135, C-17, E-3)
  quad:{turn:true, d:'M12 .8c1 0 1.6.9 1.6 2.1v5.6l9.2 5.3v1.9l-9.2-2.6v6.2l3 2v1.5l-4.6-1-4.6 1v-1.5l3-2v-6.2l-9.2 2.6v-1.9l9.2-5.3V2.9C10.4 1.7 11 .8 12 .8zM7.4 10.6v2.8h1.7v-2.8zM14.9 10.6v2.8h1.7v-2.8zM3.9 12.7v2.6h1.6v-2.6zM18.5 12.7v2.6h1.6v-2.6z',
    lights:{nav:[[1.5,15],[22.5,15]], st:[[1.5,15],[22.5,15]], bc:[12,11]}},
  // regional jet with engines on the tail and a T-tail (E145, E135, CRJ)
  rj:{turn:true, d:'M12 1.2c.7 0 1.1.7 1.1 1.6v6.6l8.4 3.4v1.5l-8.4-1.6v2.4h1.1v3.2h-1.1v.9l3.2 1.3v1.3L12 20.9l-4.3 1v-1.3l3.2-1.3v-.9H9.8v-3.2h1.1v-2.4l-8.4 1.6v-1.5l8.4-3.4V2.8c0-.9.4-1.6 1.1-1.6z',
    lights:{nav:[[2.8,13.6],[21.2,13.6]], st:[[2.8,13.6],[21.2,13.6]], bc:[12,9.8]}},
  // business jet: shorter, engines on the tail
  bizjet:{turn:true, d:'M12 3c.65 0 1 .65 1 1.5v5.6l7.1 3v1.4l-7.1-1.4v1.8h1v2.9h-1v.7l2.8 1.2v1.2L12 19.6l-3.8.9v-1.2L11 18.1v-.7h-1v-2.9h1v-1.8l-7.1 1.4v-1.4l7.1-3V4.5C11 3.65 11.35 3 12 3z',
    lights:{nav:[[4.2,13.2],[19.8,13.2]], st:[[4.2,13.2],[19.8,13.2]], bc:[12,10.6]}},
  // regional turboprop, high straight wing, T-tail (Q400, ATR, C-27J, Twin Otter)
  tprop:{turn:true, d:'M12 1.6c.7 0 1.1.7 1.1 1.6V7.6h9.3v2.3h-9.3v8.3h.2l3.1 1.4v1.3L12 21.4l-4.4-.9v-1.3l3.1-1.4h.2V9.9H1.6V7.6h9.3V3.2c0-.9.4-1.6 1.1-1.6zM6.4 5.6v6.6h1.6v-6.6zM16 5.6v6.6h1.6v-6.6zM5.2 5.2v0.7h4v-0.7zM14.8 5.2v0.7h4v-0.7z',
    lights:{nav:[[1.9,8.75],[22.1,8.75]], st:[[1.9,8.75],[22.1,8.75]], bc:[12,12.5]}},
  // four-engine turboprop (C-130, HC-130, P-3)
  c130:{turn:true, d:'M12 1.4c.9 0 1.4.8 1.4 1.8v4.4h9.4v2.4h-9.4v8.2l3.6 1.3v1.6L12 22.2l-4.9-1.1v-1.6l3.6-1.3v-8.2H1.3V7.6h9.3V3.2c0-1 .5-1.8 1.4-1.8zM7.3 5.6v5.8h1.4v-5.8zM3.9 5.6v5.8h1.4v-5.8zM15.3 5.6v5.8h1.4v-5.8zM18.7 5.6v5.8h1.4v-5.8zM2.9 5.1v0.6h3.4v-0.6zM6.3 5.1v0.6h3.4v-0.6zM14.3 5.1v0.6h3.4v-0.6zM17.7 5.1v0.6h3.4v-0.6z',
    lights:{nav:[[1.6,8.8],[22.4,8.8]], st:[[1.6,8.8],[22.4,8.8]], bc:[12,12.6]}},
  // twin turboprop or piston twin, low wing (King Air, Baron, Seneca)
  twin:{turn:true, d:'M12 2.4c.65 0 1 .6 1 1.4V8.4h8.6c.3 0 .5.2.5.5v1.4c0 .3-.2.5-.5.5H13v7.1h3.2v1.7H13v1.6h-2v-1.6H7.8v-1.7H11v-7.1H2.4c-.3 0-.5-.2-.5-.5V8.9c0-.3.2-.5.5-.5H11V3.8c0-.8.35-1.4 1-1.4zM6.6 6.6v5.6h1.4v-5.6zM16 6.6v5.6h1.4v-5.6zM5.4 6.2v0.6h3.8v-0.6zM14.8 6.2v0.6h3.8v-0.6z',
    lights:{nav:[[2.3,9.6],[21.7,9.6]], st:[[2.3,9.6],[21.7,9.6]], bc:[12,13]}},
  // single engine, high wing (Cessna 172, 182, Caravan)
  small:{turn:true, d:'M12 1.8c.9 0 1.5.9 1.5 2.2v3.5h9V10h-9v3.2l-.6 4.4h3.6v2h-3.7L12 20.4l-.8-.8H7.5v-2h3.6l-.6-4.4V10h-9V7.5h9V4c0-1.3.6-2.2 1.5-2.2z',
    lights:{nav:[[2,8.75],[22,8.75]], st:[[2,8.75],[22,8.75]], bc:[12,12.5]}},
  // single engine, low tapered wing (Piper, Cirrus, Bonanza)
  smalllo:{turn:true, d:'M12 1.8c.9 0 1.5.9 1.5 2.2v4.5l8.4.4c.4 0 .6.3.6.6v.9c0 .3-.2.6-.6.6l-8.4.8v1.7l-.6 4.2 3 .4v1.7l-3.1-.1L12 20.5l-.8-.8-3.1.1v-1.7l3-.4-.6-4.2v-1.7l-8.4-.8c-.4 0-.6-.3-.6-.6v-.9c0-.3.2-.6.6-.6l8.4-.4V4c0-1.3.6-2.2 1.5-2.2z',
    lights:{nav:[[2,9.6],[22,9.6]], st:[[2,9.6],[22,9.6]], bc:[12,13]}},
  // Pilatus PC-12
  pc12:{turn:true, d:'M12 .8c.8 0 1.6 1.5 1.6 3.6v4l8.3.8c.4 0 .6.3.6.6v.7c0 .3-.2.6-.6.6l-8.3 1v2.4l-.7 3.9h3c.4 0 .6.2.6.5v1.2c0 .3-.2.5-.6.5h-3.1L12 21.2l-.8-.6H8.1c-.4 0-.6-.2-.6-.5v-1.2c0-.3.2-.5.6-.5h3l-.7-3.9v-2.4l-8.3-1c-.4 0-.6-.3-.6-.6v-.7c0-.3.2-.6.6-.6l8.3-.8v-4C10.4 2.3 11.2.8 12 .8z',
    lights:{nav:[[2,9.9],[22,9.9]], st:[[2,9.9],[22,9.9]], bc:[12,13]}},
  // fighter (F/A-18, EA-18G Growler, F-35, F-16)
  fighter:{turn:true, d:'M12 1c.5 0 .9.9 1.1 2.4l.6 4.3 6.6 6.4v1.8l-6.2-2.2v3.6l3.4 3.2v1.6l-3.7-1.4-.6 1.3h-2.4l-.6-1.3-3.7 1.4v-1.6l3.4-3.2v-3.6l-6.2 2.2v-1.8l6.6-6.4.6-4.3C11.1 1.9 11.5 1 12 1z',
    lights:{nav:[[4,15.2],[20,15.2]], st:[[4,15.2],[20,15.2]], bc:[12,10.5]}},
  // helicopter, generic body; the rotor gets the blade count for its type (Host BladesOf), two when unknown
  heli:{turn:true, radial:true, rotors:[[12,8.6,10.6,0]], d:'M12 2.8c2.09 0 3.31 2.4 3.31 5.6 0 3-1.15 5.3-2.59 6.1V19h1.87v1.8H12.72v1.4h-1.44v-1.4H9.41V19H11.28v-4.5c-1.44-0.8-2.59-3.1-2.59-6.1 0-3.2 1.22-5.6 3.31-5.6z',
    lights:{nav:[[8.9,9.2],[15.1,9.2]], st:[[12,21.6]], bc:[12,16]}},
  // shrouded tail rotor (fenestron): MH-65 Dolphin, EC120/130/135/145 T2/155, H160
  h65:{turn:true, radial:true, blades:4, rotors:[[12,8,10.6,0]], d:'M12 2.4c1.73 0 2.81 2.4 2.81 5.6 0 2.7-0.86 4.8-1.94 5.7V18.3c0.86 0.3 1.44 1.3 1.44 2.5 0 1.5-1.01 2.6-2.3 2.6s-2.3-1.1-2.3-2.6c0-1.2 0.58-2.2 1.44-2.5V13.7c-1.08-0.9-1.94-3-1.94-5.7 0-3.2 1.08-5.6 2.81-5.6zM12 19.4c-0.58 0-1.01 0.6-1.01 1.4s0.43 1.4 1.01 1.4 1.01-0.6 1.01-1.4-0.43-1.4-1.01-1.4z',
    lights:{nav:[[9.4,9],[14.6,9]], st:[[12,23]], bc:[12,15.5]}},
  // MH-60 Jayhawk / Black Hawk: wide body, four-blade rotor, tail rotor and stabilator
  h60:{turn:true, radial:true, rotors:[[12,8.4,10.6,0]], blades:4, d:'M12 2.2c2.23 0 3.6 2.3 3.6 5.6 0 3.2-1.15 5.6-2.74 6.6V19h2.45v1.8h-2.45v1.6h-1.73v-1.6H8.69V19h2.45v-4.6C9.55 13.4 8.4 11 8.4 7.8c0-3.3 1.37-5.6 3.6-5.6zM12.86 15.8v0.9h1.87v-0.9z',
    lights:{nav:[[8.5,8.4],[15.5,8.4]], st:[[12,22.2]], bc:[12,16.8]}},
  // tandem rotor (CH-47 Chinook): long body, rotors front and back turning opposite ways
  h47:{turn:true, radial:true, blades:3, rotors:[[12,5.6,7.6,0],[12,17.6,7.6,1]], d:'M9.2 4.6c0-1.5 1.2-2.6 2.8-2.6s2.8 1.1 2.8 2.6V20c0 .6-.4 1-1 1h-3.6c-.6 0-1-.4-1-1z',
    lights:{nav:[[9.6,10.5],[14.4,10.5]], st:[[12,20.4]], bc:[12,12.6]}},
  // tiltrotor (V-22 Osprey): wing with a big proprotor at each tip
  v22:{turn:true, rotors:[[3.2,9.4,4.6,0],[20.8,9.4,4.6,1]], d:'M12 2c.8 0 1.4.8 1.4 2v4.2h6.4v2.4h-6.4v7.2l3.6.6v1.8h-3.6v1.4h-2.8v-1.4H7v-1.8l3.6-.6v-7.2H4.2V8.2h6.4V4c0-1.2.6-2 1.4-2zM18.4 7.4v4.2h2.8v-4.2zM2.8 7.4v4.2h2.8v-4.2z',
    lights:{nav:[[4.2,9.4],[19.8,9.4]], st:[[12,19.6]], bc:[12,14.2]}},
  // drone / UAV: four rotors
  drone:{turn:true, rotors:[[5.6,5.6,3.6,0],[18.4,5.6,3.6,1],[5.6,18.4,3.6,1],[18.4,18.4,3.6,0]], d:'M10 9.4h4l3.4-3.4 1 1-3.4 3.4v3.2l3.4 3.4-1 1-3.4-3.4h-4l-3.4 3.4-1-1 3.4-3.4v-3.2L5.6 7l1-1z', lights:null},
  glider:{turn:true, d:'M12 2c.5 0 .8.4.8 1V8l10.7.6v1.2l-10.7.8v8.8h2.9v1.4h-2.9v.7h-1.6v-.7H8.3v-1.4h2.9v-8.8L.5 9.8V8.6L11.2 8V3c0-.6.3-1 .8-1z', lights:null},
  balloon:{turn:false, d:'M12 1.5a7.5 7.5 0 0 1 5.6 12.5l-4 4.5h-3.2l-4-4.5A7.5 7.5 0 0 1 12 1.5zM10.4 19.3v2.7h3.2v-2.7z', lights:null}
};

const AC_KIND_NAMES = {heli:'Helicopter', small:'Small airplane', large:'Airplane', glider:'Glider', balloon:'Balloon'};

/* ---- APRS vehicles drawn from above, night lights, light bars (1.36) */
const VEH = {"car":{"n":"Car","b":"<rect x=\"8.3\" y=\"4\" width=\"7.4\" height=\"16.4\" rx=\"2.6\" fill=\"#4FA3E0\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.3\" y=\"8\" width=\"5.4\" height=\"2.6\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"9.5\" y=\"16\" width=\"5\" height=\"1.8\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/>","fy":4.4,"ry":20,"hw":3.7,"h":"","m":true,"r":"","fl":""},"police":{"n":"Police car","b":"<rect x=\"8.3\" y=\"4\" width=\"7.4\" height=\"16.4\" rx=\"2.6\" fill=\"#1E2328\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9\" y=\"8.6\" width=\"6\" height=\"7\" rx=\"1\" fill=\"#F2F4F6\"/><rect x=\"9.3\" y=\"7.6\" width=\"5.4\" height=\"1.6\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"8.4\" y=\"11.299999999999999\" width=\"7.2\" height=\"1.8\" rx=\".7\" fill=\"#10161B\"/><g class=\"fa\"><circle cx=\"10.3\" cy=\"12.2\" r=\"6\" fill=\"#E5484D\" opacity=\".3\"/><circle cx=\"10.3\" cy=\"12.2\" r=\"3.4\" fill=\"#E5484D\" opacity=\".55\"/><rect x=\"8.700000000000001\" y=\"11.5\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#E5484D\"/></g><g class=\"fb\"><circle cx=\"13.7\" cy=\"12.2\" r=\"6\" fill=\"#3B82F6\" opacity=\".3\"/><circle cx=\"13.7\" cy=\"12.2\" r=\"3.4\" fill=\"#3B82F6\" opacity=\".55\"/><rect x=\"12.1\" y=\"11.5\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#3B82F6\"/></g>","fy":4.4,"ry":20,"hw":3.7,"h":"","m":true,"r":"","fl":"bar"},"ambulance":{"n":"Ambulance","b":"<rect x=\"8\" y=\"3.6\" width=\"8\" height=\"17.6\" rx=\"1.4\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8\" y=\"11\" width=\"8\" height=\"1.4\" rx=\"0\" fill=\"#E5484D\"/><rect x=\"9\" y=\"5.6\" width=\"6\" height=\"2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"8.4\" y=\"8.299999999999999\" width=\"7.2\" height=\"1.8\" rx=\".7\" fill=\"#10161B\"/><g class=\"fa\"><circle cx=\"10.3\" cy=\"9.2\" r=\"6\" fill=\"#E5484D\" opacity=\".3\"/><circle cx=\"10.3\" cy=\"9.2\" r=\"3.4\" fill=\"#E5484D\" opacity=\".55\"/><rect x=\"8.700000000000001\" y=\"8.5\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#E5484D\"/></g><g class=\"fb\"><circle cx=\"13.7\" cy=\"9.2\" r=\"6\" fill=\"#E5484D\" opacity=\".3\"/><circle cx=\"13.7\" cy=\"9.2\" r=\"3.4\" fill=\"#E5484D\" opacity=\".55\"/><rect x=\"12.1\" y=\"8.5\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#E5484D\"/></g>","fy":4.0,"ry":20.8,"hw":4,"h":"","m":true,"r":"","fl":"bar"},"fire":{"n":"Fire truck","b":"<rect x=\"7.9\" y=\"2.6\" width=\"8.2\" height=\"19.6\" rx=\"1.2\" fill=\"#D9342B\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8.9\" y=\"4.4\" width=\"6.2\" height=\"2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"11.2\" y=\"9\" width=\"1.6\" height=\"11.4\" rx=\"0.3\" fill=\"#E4ECF0\" opacity=\"0.8\"/><rect x=\"8.4\" y=\"6.9\" width=\"7.2\" height=\"1.8\" rx=\".7\" fill=\"#10161B\"/><g class=\"fa\"><circle cx=\"10.3\" cy=\"7.8\" r=\"6\" fill=\"#E5484D\" opacity=\".3\"/><circle cx=\"10.3\" cy=\"7.8\" r=\"3.4\" fill=\"#E5484D\" opacity=\".55\"/><rect x=\"8.700000000000001\" y=\"7.1000000000000005\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#E5484D\"/></g><g class=\"fb\"><circle cx=\"13.7\" cy=\"7.8\" r=\"6\" fill=\"#FFFFFF\" opacity=\".3\"/><circle cx=\"13.7\" cy=\"7.8\" r=\"3.4\" fill=\"#FFFFFF\" opacity=\".55\"/><rect x=\"12.1\" y=\"7.1000000000000005\" width=\"3.2\" height=\"1.4\" rx=\".5\" fill=\"#FFFFFF\"/></g>","fy":3.0,"ry":21.8,"hw":4.1,"h":"","m":true,"r":"","fl":"bar"},"jeep":{"n":"Jeep","b":"<rect x=\"8.4\" y=\"5.4\" width=\"7.2\" height=\"13.4\" rx=\"1.4\" fill=\"#6B8E4E\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.3\" y=\"8.6\" width=\"5.4\" height=\"1.8\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><circle cx=\"12\" cy=\"19.6\" r=\"1.6\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".6\"/>","fy":5.8,"ry":18.4,"hw":3.6,"h":"","m":true,"r":"","fl":""},"pickup":{"n":"Pickup truck","b":"<rect x=\"8.3\" y=\"3.8\" width=\"7.4\" height=\"16.8\" rx=\"2\" fill=\"#8A9BA8\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.3\" y=\"7.4\" width=\"5.4\" height=\"2.4\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"9.1\" y=\"12.6\" width=\"5.8\" height=\"7\" rx=\"0.6\" fill=\"#5D6C77\"/>","fy":4.2,"ry":20.2,"hw":3.7,"h":"","m":true,"r":"","fl":""},"suv":{"n":"SUV","b":"<rect x=\"8.2\" y=\"3.6\" width=\"7.6\" height=\"17.2\" rx=\"2.2\" fill=\"#3E4A55\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.2\" y=\"7.2\" width=\"5.6\" height=\"2.4\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"9.4\" y=\"17.4\" width=\"5.2\" height=\"1.8\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"9.6\" y=\"10.4\" width=\"4.8\" height=\"6\" rx=\"0.6\" fill=\"#2E3841\"/>","fy":4.0,"ry":20.4,"hw":3.8,"h":"","m":true,"r":"","fl":""},"van":{"n":"Van","b":"<rect x=\"8.1\" y=\"3.4\" width=\"7.8\" height=\"17.6\" rx=\"1.8\" fill=\"#F2F4F6\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.1\" y=\"5.4\" width=\"5.8\" height=\"2.2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/>","fy":3.8,"ry":20.6,"hw":3.9,"h":"","m":true,"r":"","fl":""},"bus":{"n":"Bus","b":"<rect x=\"7.9\" y=\"1.6\" width=\"8.2\" height=\"21\" rx=\"1.4\" fill=\"#F2C230\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8.9\" y=\"2.8\" width=\"6.2\" height=\"1.6\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"8.5\" y=\"6.0\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/><rect x=\"8.5\" y=\"8.6\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/><rect x=\"8.5\" y=\"11.2\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/><rect x=\"8.5\" y=\"13.8\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/><rect x=\"8.5\" y=\"16.4\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/><rect x=\"8.5\" y=\"19.0\" width=\"7\" height=\"1.4\" rx=\"0.4\" fill=\"#10161B\" opacity=\"0.25\"/>","fy":2.0,"ry":22.2,"hw":4.1,"h":"","m":true,"r":"","fl":"bus"},"rv":{"n":"RV","b":"<rect x=\"7.9\" y=\"2.4\" width=\"8.2\" height=\"19.6\" rx=\"2.2\" fill=\"#E8DCC2\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9\" y=\"4\" width=\"6\" height=\"2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"7.9\" y=\"12\" width=\"8.2\" height=\"1.4\" rx=\"0\" fill=\"#8C6B47\"/>","fy":2.8,"ry":21.6,"hw":4.1,"h":"","m":true,"r":"","fl":""},"semi":{"n":"Semi truck","b":"<rect x=\"8.1\" y=\"10.8\" width=\"7.8\" height=\"12\" rx=\"0.6\" fill=\"#C9D5DC\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8.5\" y=\"2.4\" width=\"7\" height=\"7.8\" rx=\"1.8\" fill=\"#4FA3E0\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.4\" y=\"4.6\" width=\"5.2\" height=\"2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/>","fy":2.8,"ry":22.4,"hw":3.9,"h":"","m":true,"r":"","fl":""},"work":{"n":"Work vehicle","b":"<rect x=\"8.2\" y=\"3.8\" width=\"7.6\" height=\"16.8\" rx=\"1.6\" fill=\"#F0892E\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.2\" y=\"6.4\" width=\"5.6\" height=\"2.2\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/><rect x=\"9.2\" y=\"12.4\" width=\"5.6\" height=\"7\" rx=\"0.6\" fill=\"#C46A1E\"/><g class=\"fbeacon\"><circle cx=\"12\" cy=\"10.4\" r=\"6.4\" fill=\"#FFB020\" opacity=\".3\"/><circle cx=\"12\" cy=\"10.4\" r=\"3.6\" fill=\"#FFB020\" opacity=\".55\"/><circle cx=\"12\" cy=\"10.4\" r=\"1.1\" fill=\"#FFD27A\"/></g>","fy":4.2,"ry":20.2,"hw":3.8,"h":"","m":true,"r":"","fl":"beacon"},"tractor":{"n":"Farm tractor","b":"<rect x=\"7.2\" y=\"14\" width=\"2.2\" height=\"5.6\" rx=\"0.6\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"14.6\" y=\"14\" width=\"2.2\" height=\"5.6\" rx=\"0.6\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8.2\" y=\"5\" width=\"1.4\" height=\"3.4\" rx=\"0.4\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"14.4\" y=\"5\" width=\"1.4\" height=\"3.4\" rx=\"0.4\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"9.4\" y=\"4.2\" width=\"5.2\" height=\"15.6\" rx=\"1.4\" fill=\"#3E9A4A\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"10.2\" y=\"13\" width=\"3.6\" height=\"3\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/>","fy":4.6,"ry":19.4,"hw":2.6,"h":"","m":true,"r":"","fl":""},"moto":{"n":"Motorcycle","b":"<rect x=\"10.4\" y=\"4.2\" width=\"3.2\" height=\"16\" rx=\"1.6\" fill=\"#C9D5DC\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"7.4\" y=\"7.6\" width=\"9.2\" height=\"1.4\" rx=\"0.7\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><circle cx=\"12\" cy=\"11.6\" r=\"2.4\" fill=\"#F0B03C\" stroke=\"#10161B\" stroke-width=\".8\"/>","fy":4.4,"ry":20,"hw":1.6,"h":"one","m":false,"r":"","fl":""},"bike":{"n":"Bicycle","b":"<rect x=\"10.9\" y=\"4.4\" width=\"2.2\" height=\"15.4\" rx=\"1.1\" fill=\"#A9B6BF\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"7.8\" y=\"7.4\" width=\"8.4\" height=\"1.2\" rx=\"0.6\" fill=\"#22282C\" stroke=\"#10161B\" stroke-width=\".8\"/><circle cx=\"12\" cy=\"11.8\" r=\"2.2\" fill=\"#4FA3E0\" stroke=\"#10161B\" stroke-width=\".8\"/>","fy":4.6,"ry":19.8,"hw":1.1,"h":"one","m":false,"r":"reflector","fl":""},"train":{"n":"Train engine","b":"<rect x=\"8.2\" y=\"1\" width=\"7.6\" height=\"22\" rx=\"1.6\" fill=\"#2E3841\" stroke=\"#10161B\" stroke-width=\".8\"/><rect x=\"8.2\" y=\"1\" width=\"7.6\" height=\"3\" rx=\"1.6\" fill=\"#F0B03C\"/><rect x=\"9.2\" y=\"4.4\" width=\"5.6\" height=\"1.8\" rx=\"0.7\" fill=\"#10161B\" opacity=\"0.55\"/>","fy":1.2,"ry":22.8,"hw":3.8,"h":"train","m":true,"r":"","fl":""}};
// APRS symbol (table + code) to vehicle. Overlay symbols use the alternate table.
const TOWER = {"body":"<path d=\"M12 2.2L15.6 21.6H8.4z\" fill=\"none\" stroke=\"#C9D5DC\" stroke-width=\".9\" stroke-linejoin=\"round\"/><path d=\"M11.443298969072165 5.2H12.556701030927835\" stroke=\"#C9D5DC\" stroke-width=\".6\"/><path d=\"M11.443298969072165 5.2L13.18762886597938 8.6M12.556701030927835 5.2L10.81237113402062 8.6\" stroke=\"#C9D5DC\" stroke-width=\".4\" opacity=\".8\"/><path d=\"M10.81237113402062 8.6H13.18762886597938\" stroke=\"#C9D5DC\" stroke-width=\".6\"/><path d=\"M10.81237113402062 8.6L13.818556701030928 12M13.18762886597938 8.6L10.181443298969072 12\" stroke=\"#C9D5DC\" stroke-width=\".4\" opacity=\".8\"/><path d=\"M10.181443298969072 12H13.818556701030928\" stroke=\"#C9D5DC\" stroke-width=\".6\"/><path d=\"M10.181443298969072 12L14.449484536082474 15.4M13.818556701030928 12L9.550515463917526 15.4\" stroke=\"#C9D5DC\" stroke-width=\".4\" opacity=\".8\"/><path d=\"M9.550515463917526 15.4H14.449484536082474\" stroke=\"#C9D5DC\" stroke-width=\".6\"/><path d=\"M9.550515463917526 15.4L15.08041237113402 18.8M14.449484536082474 15.4L8.91958762886598 18.8\" stroke=\"#C9D5DC\" stroke-width=\".4\" opacity=\".8\"/><path d=\"M8.91958762886598 18.8H15.08041237113402\" stroke=\"#C9D5DC\" stroke-width=\".6\"/><path d=\"M11.55 2.2H12.45L13.006701030927834 5.2H10.993298969072166z\" fill=\"#E5484D\" opacity=\".85\"/><path d=\"M10.36237113402062 8.6H13.63762886597938L14.268556701030928 12H9.731443298969072z\" fill=\"#E5484D\" opacity=\".85\"/><path d=\"M9.100515463917526 15.4H14.899484536082474L15.53041237113402 18.8H8.46958762886598z\" fill=\"#E5484D\" opacity=\".85\"/><rect x=\"11.7\" y=\".4\" width=\".6\" height=\"2.2\" fill=\"#C9D5DC\"/><rect x=\"13.1\" y=\"6.2\" width=\".9\" height=\"2.4\" rx=\".3\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".25\"/><rect x=\"10\" y=\"9.8\" width=\".9\" height=\"2.4\" rx=\".3\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".25\"/><ellipse cx=\"14.3\" cy=\"13.4\" rx=\".7\" ry=\"1.1\" fill=\"#E4ECF0\" stroke=\"#10161B\" stroke-width=\".25\"/><path d=\"M6.4 21.8H17.6\" stroke=\"#C9D5DC\" stroke-width=\"1\" stroke-linecap=\"round\"/>","day":"<g class=\"fw\"><circle cx=\"12\" cy=\"0.6\" r=\"4.25\" fill=\"#FFFFFF\" opacity=\".22\"/><circle cx=\"12\" cy=\"0.6\" r=\"2.21\" fill=\"#FFFFFF\" opacity=\".45\"/><circle cx=\"12\" cy=\"0.6\" r=\"0.85\" fill=\"#FFFFFF\"/></g>","night":"<g class=\"fr\"><circle cx=\"12\" cy=\"0.6\" r=\"4.25\" fill=\"#FF2A2A\" opacity=\".22\"/><circle cx=\"12\" cy=\"0.6\" r=\"2.21\" fill=\"#FF2A2A\" opacity=\".45\"/><circle cx=\"12\" cy=\"0.6\" r=\"0.85\" fill=\"#FF2A2A\"/></g><g class=\"fr\"><circle cx=\"10.1\" cy=\"12\" r=\"3.0\" fill=\"#FF2A2A\" opacity=\".22\"/><circle cx=\"10.1\" cy=\"12\" r=\"1.56\" fill=\"#FF2A2A\" opacity=\".45\"/><circle cx=\"10.1\" cy=\"12\" r=\"0.6\" fill=\"#FF2A2A\"/></g><g class=\"fr\"><circle cx=\"13.9\" cy=\"12\" r=\"3.0\" fill=\"#FF2A2A\" opacity=\".22\"/><circle cx=\"13.9\" cy=\"12\" r=\"1.56\" fill=\"#FF2A2A\" opacity=\".45\"/><circle cx=\"13.9\" cy=\"12\" r=\"0.6\" fill=\"#FF2A2A\"/></g>"};
// The APRS repeater symbol (/r) as a painted, dual-lit tower: a white strobe by day (FAA L-865, 40 a minute) and the red
// beacon and side markers flashing together at night (L-864 and L-810, 30 a minute). Night is worked out at the tower.
function towerSvg(e, z){
  const n = isNight(e.lat, e.lon); e._nl = n;
  // Each tower keeps its own place in the flash cycle (from its name, tied to the clock), so towers blink out of step.
  let h = 0; for (const c of String(e.key)) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  const lights = (n ? TOWER.night : TOWER.day).replace(/class="(fr|fw)"/g, (m, c) => `class="${c}" style="animation-delay:-${(Date.now() + h) % (c === 'fr' ? 2000 : 1500)}ms"`);
  return `<svg class="tico" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;overflow:visible">${TOWER.body}${aprsGlow(lights)}</svg>`;
}
// APRS aircraft symbols drawn with the map's aircraft shapes (no landing lights: APRS has no climb or descent).
const APAC_SYM = {'/X':'heli', "/'":'small', '/^':'narrow', '\\^':'narrow', '/g':'glider', '/O':'balloon'};
// Navigation lights, strobes and red beacon. The CSS sizes the strobes and beacon (radius 1 here) by Light brightness;
// the strobes' outer glow is blue so they show on the light map, and the beacon's stays smaller so the two don't read as a light bar.
function acLights(lp, an){
  if (!lp) return '';
  const c = (p, cls, fill, x) => `<circle class="${cls}" cx="${p[0]}" cy="${p[1]}" r="1" fill="${fill}"${x||''}/>`;
  return `<circle class="lt nv" cx="${lp.nav[0][0]}" cy="${lp.nav[0][1]}" r="1.1" fill="#ff3b3b"/><circle class="lt nv" cx="${lp.nav[1][0]}" cy="${lp.nav[1][1]}" r="1.1" fill="#2bdc5a"/>`
    + `<g class="lt st" ${an}>${lp.st.map(p => c(p, 'halo g2', '#6FB4FF') + c(p, 'halo g1', '#fff') + c(p, 'g0', '#fff', ' stroke="#3D8BE0" stroke-width=".3"')).join('')}</g>`
    + `<g class="lt bc" ${an}>${c(lp.bc, 'halo b1', '#ff2a2a')}${c(lp.bc, 'b0', '#ff2a2a')}</g>`;
}
// Glows on APRS symbols (towers, light bars, headlights, porch lights) follow the APRS Light brightness: 70 is the drawn look.
function aprsGlow(svg){
  return svg.replace(/<circle ([^>]*?)\bopacity="([\d.]+)"/g, '<circle class="gl" $1style="opacity:calc($2*var(--lf,1))"').replace(/stop-opacity="([\d.]+)"/g, 'style="stop-opacity:calc($1*var(--lf,1))"');
}
function apAcSvg(e, fam, z){
  const sh = AC_SHAPES[fam], lp = sh.lights, moving = (e.speed||0) >= 3;
  if (moving && e.course != null) e.hdg = e.course;
  const ph = -((Date.now() + (String(e.key).length * 137)) % 1500) + 'ms', an = `style="animation-delay:${ph}"`;
  const lights = acLights(lp, an);
  const rotor = (sh.rotors||[]).map(([cx, cy, r, rev]) => { const nb = 2, w = 1.2;
    return `<g class="rotor"><g class="blade${rev ? ' rev' : ''}" style="transform-origin:${cx}px ${cy}px" fill="#F0B03C" fill-opacity=".8">${Array.from({length:nb}, (_, i) => `<path transform="rotate(${180*i} ${cx} ${cy})" d="M${cx-w/2} ${cy}v${-r}h${w}v${r}z"/>`).join('')}</g></g>`; }).join('');
  return `<svg class="acico apacico" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;transform:rotate(${sh.turn ? (e.hdg||0) : 0}deg)">${rotor}<path d="${sh.d}" fill="#F0B03C" stroke="#10161B" stroke-width="1"/>${lights}</svg>`;
}
const VEH_SYM = {'/>':'car', '\\>':'car', '/P':'police', '/a':'ambulance', '/f':'fire', '/j':'jeep', '/k':'pickup', '\\k':'suv', '/v':'van', '\\v':'van',
  '/U':'bus', '/R':'rv', '/u':'semi', '\\u':'semi', '\\j':'work', '/F':'tractor', '/<':'moto', '/b':'bike', '/=':'train'};
const BLD_HOUSE = new Set(['/-', '\\-', '/y']), BLD_OTHER = new Set(['/o', '/K', '/h', '/d', '/!', '/c', '/+']);
// Tactical names: "AID 3" in place of a callsign or object name, with an optional symbol. Kept as CSV lines: CALL,Name,Symbol
const TACT = {
  map:{}, text:'',
  parse(t){
    this.text = t || ''; this.map = {};
    this.text.split(/\r?\n/).forEach(l => { l = l.replace(/[\s,]+private\s*$/i, ''); const f = l.split(','); const c = (f[0]||'').trim().toUpperCase(), n = (f[1]||'').trim(), sy = (f[2]||'').trim();
      if (c && n && !/^(call|callsign)$/i.test(c)) this.map[c] = {name:n, sym:sy.length === 2 ? sy : ''}; });
  },
  shared:{},
  of(e){ if (!e || e.ac || e.ship || e.aton || e.drone) return null; const k = String(e.label||'').toUpperCase(); return this.map[k] || this.shared[k] || null; },
  label(e){ const t = this.of(e); return t ? t.name : e.label; },
  async load(){ try { const r = await api('/api/tactical'); this.parse(r.list); if ($('#tactList') && document.activeElement !== $('#tactList')) $('#tactList').value = this.text; MAP.redrawAll && MAP.redrawAll(); } catch(e){ QUIET(e); } },
  async save(text){ const r = await api('/api/tactical', {list:text}); this.parse(r.list); if ($('#tactList')) $('#tactList').value = this.text; MAP.redrawAll && MAP.redrawAll(); },
  async set(call, name){
    const lines = this.text.split(/\r?\n/).filter(l => l.trim() && (l.split(',')[0]||'').trim().toUpperCase() !== call.toUpperCase());
    const old = this.map[call.toUpperCase()];
    if (name.trim()) lines.push([call.toUpperCase(), name.trim().replace(/,/g,' '), old ? old.sym : ''].join(','));
    await this.save(lines.join('\n'));
  }
};
const symKey = e => { const t = TACT.of(e); if (t && t.sym) return (t.sym[0] === '/' ? '/' : '\\') + t.sym[1]; return ((e.symT||'/') === '/' ? '/' : '\\') + (e.symC||''); };
const symOf = e => { const t = TACT.of(e); return t && t.sym ? [t.sym[0], t.sym[1]] : [e.symT||'/', e.symC||'/']; };
// Sunrise and sunset (ms) for the solar day n days from the one containing t, at lat/lon. null = sun never sets, false = never rises.
function sunDay(lat, lon, t, k){
  const rad = Math.PI/180, J = t/86400000 + 2440587.5, n = Math.ceil(J - 2451545 + 0.0008) + k, Js = n - lon/360;
  const M = (357.5291 + 0.98560028*Js) % 360, C = 1.9148*Math.sin(M*rad) + 0.02*Math.sin(2*M*rad) + 0.0003*Math.sin(3*M*rad);
  const lam = (M + C + 180 + 102.9372) % 360, Jt = 2451545 + Js + 0.0053*Math.sin(M*rad) - 0.0069*Math.sin(2*lam*rad);
  const sd = Math.sin(lam*rad)*Math.sin(23.4397*rad), cd = Math.cos(Math.asin(sd));
  const cw = (Math.sin(-0.833*rad) - Math.sin(lat*rad)*sd) / (Math.cos(lat*rad)*cd);
  if (cw < -1) return null; if (cw > 1) return false;
  const w = Math.acos(cw)/rad/360, ms = j => (j - 2440587.5)*86400000;
  return [ms(Jt - w), ms(Jt + w)];
}
// Night at a place: from 30 minutes before sunset until 30 minutes after sunrise.
function isNight(lat, lon, t){
  if (typeof DEMO !== 'undefined' && DEMO.sim && DEMO.tod !== 'real') return DEMO.tod === 'night';
  if (lat == null || lon == null) return false; t = t || Date.now();
  for (const k of [-1, 0, 1]) { const d = sunDay(lat, lon, t, k); if (d === null) return false; if (d === false) continue; if (t >= d[0] + 1800000 && t <= d[1] - 1800000) return false; }
  const d0 = sunDay(lat, lon, t, 0); return d0 !== null;
}
const NIGHT_ON = () => !$('#mapNightLights') || $('#mapNightLights').checked;
// Flash lights: a hand setting per station (Flash lights button) wins; otherwise the comment or the APRS emergency code.
const VFLASH = { m:(() => { try { return JSON.parse(localStorage.getItem('dws.vflash')||'{}'); } catch(e){ return {}; } })(),
  auto(e){ return !!e.emerg || e.symT === '\\' && e.symC === '!' || /\b(responding|emergency|code ?3|en ?route|lights and sirens|loading|unloading|stopped for students)\b/i.test(e.comment||''); },
  on(e){ return e.key in this.m ? this.m[e.key] : this.auto(e); },
  toggle(e){ const v = !this.on(e); if (v === this.auto(e)) delete this.m[e.key]; else this.m[e.key] = v; try { localStorage.setItem('dws.vflash', JSON.stringify(this.m)); } catch(x){} return v; } };
let VUID = 0;
function vehSvg(e, v, z){
  const moving = (e.speed||0) >= 3, night = NIGHT_ON() && isNight(e.lat, e.lon), flash = v.fl && VFLASH.on(e);
  if (moving && e.course != null) e.hdg = e.course;
  const hw = v.hw, fy = v.fy, ry = v.ry, id = 'vb' + (++VUID % 1e6);
  let under = '', over = '', n = 0;
  const beam = (x, y, ln, sp, op) => { const g = id + '_' + (n++); return `<defs><linearGradient id="${g}" x1="0" y1="1" x2="0" y2="0"><stop offset="0" stop-color="#FFF7D6" stop-opacity="${op}"/><stop offset=".4" stop-color="#FFF7D6" stop-opacity="${op*.35}"/><stop offset="1" stop-color="#FFF7D6" stop-opacity="0"/></linearGradient></defs><path d="M${x-.6} ${y}L${x-sp} ${y-ln}L${x+sp} ${y-ln}L${x+.6} ${y}z" fill="url(#${g})"/>`; };
  const hl = (x, y, r) => `<circle cx="${x}" cy="${y}" r="${r*3.2}" fill="#FFF7D6" opacity=".32"/><circle cx="${x}" cy="${y}" r="${r*1.8}" fill="#FFF7D6" opacity=".55"/><circle cx="${x}" cy="${y}" r="${r}" fill="#fff"/>`;
  const lamp = (x, y, c, r) => `<circle cx="${x}" cy="${y}" r="${r*2.4}" fill="${c}" opacity=".35"/><circle cx="${x}" cy="${y}" r="${r}" fill="${c}"/>`;
  if (night && moving) {
    if (v.h === 'one') { under += beam(12, fy+.2, 11, 3, .8); over += hl(12, fy+.2, .6); }
    else if (v.h === 'train') { under += beam(12, fy+.2, 13, 3.4, .85); over += hl(12, fy+.3, .7) + lamp(9.2, fy+.5, '#fff', .45) + lamp(14.8, fy+.5, '#fff', .45); }
    else { const x1 = 12-hw+1.4, x2 = 12+hw-1.4; under += beam(x1, fy+.2, 12, 3, .8) + beam(x2, fy+.2, 12, 3, .8); over += hl(x1, fy+.2, .6) + hl(x2, fy+.2, .6); }
  }
  if (night) {
    if (v.m) over += lamp(12-hw+.1, fy+1.4, '#FFB020', .5) + lamp(12+hw-.1, fy+1.4, '#FFB020', .5) + lamp(12-hw+.1, ry-1.2, '#FF3030', .45) + lamp(12+hw-.1, ry-1.2, '#FF3030', .45);
    if (v.r === 'reflector') over += lamp(12, ry, '#FF3030', .45);
    else if (v.h === 'one' || v.h === 'train') over += lamp(12, ry, '#FF3030', .55);
    else over += lamp(12-hw+1.3, ry, '#FF3030', .55) + lamp(12+hw-1.3, ry, '#FF3030', .55);
  }
  if (flash && v.fl === 'bus') {   // school bus: amber while moving, red with the stop arm out when stopped
    const c = moving ? '#FFB020' : '#E5484D';
    const g = (x, y, cls) => `<g class="${cls}"><circle cx="${x}" cy="${y}" r="4.6" fill="${c}" opacity=".3"/><circle cx="${x}" cy="${y}" r="2.4" fill="${c}" opacity=".55"/><circle cx="${x}" cy="${y}" r=".8" fill="${c}"/></g>`;
    over += g(8.9, 2.6, 'fa') + g(15.1, 2.6, 'fb') + g(8.9, 21.6, 'fb') + g(15.1, 21.6, 'fa');
    if (!moving) over += '<rect x="5.2" y="5.6" width="2.8" height=".6" fill="#22282C"/><path d="M3.9 4.4h1.3l.9.9v1.3l-.9.9H3.9l-.9-.9V5.3z" fill="#E5484D" stroke="#fff" stroke-width=".35"/><g class="fa"><circle cx="4.55" cy="5.9" r="2.2" fill="#E5484D" opacity=".45"/></g>';
  }
  const rot = e.hdg != null ? e.hdg : 0;
  e._nl = night;
  return `<svg class="vico${flash ? ' flash' : ''}" viewBox="0 0 24 24" style="width:${z}px;height:${z}px;transform:rotate(${rot}deg)">${aprsGlow(under + v.b + over)}</svg>`;
}
// CommsUnit's own map marks for digipeaters (a mast), weather stations (an anemometer that spins with the wind,
// colored by temperature, with a wind barb) and EOCs (lit windows and door at night).
const WXSPIN_OK = !(window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches);
function wxTempColor(f){
  const st = [[10,[59,110,220]],[32,[56,170,230]],[50,[64,190,150]],[65,[150,200,70]],[78,[240,190,50]],[90,[240,120,40]],[105,[215,45,45]]];
  if (f == null || isNaN(f)) return '#8a979f';
  f = Math.max(10, Math.min(105, f));
  for (let i = 0; i < st.length - 1; i++) { const [a, ca] = st[i], [b, cb] = st[i+1]; if (f <= b) { const t = (f - a) / (b - a); return 'rgb(' + ca.map((v, j) => Math.round(v + (cb[j] - v) * t)).join(',') + ')'; } }
  return 'rgb(215,45,45)';
}
function wxBarb(dir, mph){
  // Staff points to where the wind comes from; half feather 5 kt, full 10 kt, flag 50 kt.
  let n = Math.round(mph * 0.869 / 5), y = -9, f = '';
  const parts = []; while (n >= 10) { parts.push('F'); n -= 10; } while (n >= 2) { parts.push('L'); n -= 2; } if (n === 1) parts.push('H');
  parts.forEach((p, i) => {
    if (p === 'F') { f += `<path d="M16 ${y} L22 ${y+1.5} L16 ${y+3} Z" fill="#1b2630"/>`; y += 4; }
    else if (p === 'L') { f += `<line x1="16" y1="${y}" x2="22" y2="${y-2.5}"/>`; y += 2.8; }
    else { const yy = i === 0 ? y + 2.8 : y; f += `<line x1="16" y1="${yy}" x2="19.5" y2="${yy-1.3}"/>`; y += 2.8; }
  });
  const core = `<line x1="16" y1="2.5" x2="16" y2="-9"/>${f}`;
  return `<g transform="rotate(${dir} 16 16)" stroke-linecap="round"><g stroke="#fff" stroke-width="3.6" fill="#fff">${core}</g><g stroke="#1b2630" stroke-width="1.5">${core}</g></g>`;
}
function wxStationSvg(e, z){
  // A four-cup anemometer seen from the side (Robinson style). The cups carry the temperature color and circle faster
  // with more wind; the post and arms are white on the dark map and black on the light one (currentColor, set in CSS).
  const w = e.wx || {}, old = e.stale || (Date.now() - (e.last || 0) > 2 * 3600e3);
  const col = old ? '#8a979f' : wxTempColor(w.tf), mph = old ? 0 : (w.spd || 0);
  const dur = mph >= 1 && WXSPIN_OK ? Math.max(0.35, 3.6 / Math.pow(mph, 0.75)) : 0;
  const cx = 16, cy = 10, rx = 12, ry = 2.6, F = 36, f2 = v => v.toFixed(2);
  const frames = ph => { const o = {x:[], y:[], dx:[], drx:[], irx:[], r:[]};
    for (let i = 0; i <= F; i++) { const a = (ph + i * 360 / F) * Math.PI / 180, c = Math.cos(a), sn = Math.sin(a), r = 3.3 * (1 + .15 * sn);
      o.x.push(cx + rx * c); o.y.push(cy + ry * sn); o.r.push(r); o.drx.push(r * (.55 + .45 * Math.abs(c)));
      o.dx.push(cx + rx * c - sn * (1 - Math.abs(c)) * r * .45); o.irx.push(r * .78 * Math.max(0, -c)); }
    return o; };
  const av = (att, vals, b) => dur ? `<animate attributeName="${att}" dur="${dur.toFixed(2)}s" begin="${b}" repeatCount="indefinite" values="${vals.map(f2).join(';')}"/>` : '';
  let cups = '';
  for (let k = 0; k < 4; k++) {
    const f = frames(dur ? 0 : k * 90 + 30), b = '-' + (k / 4 * (dur || 1)).toFixed(2) + 's', ir = f.r.map(r => r * .78);
    cups += `<line x1="${cx}" y1="${cy}" x2="${f2(f.x[0])}" y2="${f2(f.y[0])}" stroke="currentColor" stroke-width="1.1">${av('x2', f.x, b)}${av('y2', f.y, b)}</line>`
      + `<ellipse cx="${f2(f.dx[0])}" cy="${f2(f.y[0])}" rx="${f2(f.drx[0])}" ry="${f2(f.r[0])}" fill="${col}" stroke="#1b2630" stroke-width=".9">${av('cx', f.dx, b)}${av('cy', f.y, b)}${av('rx', f.drx, b)}${av('ry', f.r, b)}</ellipse>`
      + `<ellipse cx="${f2(f.x[0])}" cy="${f2(f.y[0])}" rx="${f2(f.irx[0])}" ry="${f2(ir[0])}" fill="#1b2630" fill-opacity=".6">${av('cx', f.x, b)}${av('cy', f.y, b)}${av('rx', f.irx, b)}${av('ry', ir, b)}</ellipse>`;
  }
  const post = '<path d="M16 10 L16 25" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/><path d="M13.2 29 L14.4 25 H17.6 L18.8 29 Z" fill="currentColor"/><rect x="11.5" y="28.6" width="9" height="1.8" rx=".9" fill="currentColor"/>';
  const dirMark = !old && w.spd >= 1 && w.dir != null ? wxBarb(w.dir, w.spd) : '';
  return `<span class="sym wxa" style="width:${z}px;height:${z}px"><svg viewBox="0 0 32 32" style="width:${z}px;height:${z}px;overflow:visible">${dirMark}${post}${cups}<rect x="15" y="8.6" width="2" height="2.6" rx=".6" fill="currentColor"/></svg></span>`;
}
// 3.44.2: a digipeater is its tower and signal, without the white disc behind it
// A digipeater as a small monopole cell tower: a plain pole with three green panel antennas at the top.
// Drawn at about two thirds of a normal symbol so digis don't crowd the map (3.45.0).
function digiSvg(e, z){
  const t = symOf(e)[0], ov = t && t !== '/' && t !== '\\' ? t : '';
  const s = Math.max(14, Math.round(z * 0.62));
  const o = ov ? `<text x="25" y="29" text-anchor="middle" font-size="11" font-weight="800" font-family="Segoe UI,sans-serif" fill="#14324A" stroke="#fff" stroke-width="3" paint-order="stroke">${esc(ov)}</text>` : '';
  const pole = 'M16 11 V28.5 M12.5 28.5 H19.5 M10.5 9.6 H21.5';
  const ant = [8.6, 14.6, 20.6].map(x => `<rect x="${x}" y="2.5" width="2.8" height="8.6" rx=".7"/>`).join('');
  return `<span class="sym" style="width:${z}px;height:${z}px;display:inline-flex;align-items:center;justify-content:center"><svg viewBox="0 0 32 32" style="width:${s}px;height:${s}px;overflow:visible"><path d="${pole}" fill="none" stroke="#0E1A2B" stroke-width="5" stroke-linecap="round"/><path d="${pole}" fill="none" stroke="#F2F5F8" stroke-width="2.4" stroke-linecap="round"/><g fill="#3FD17A" stroke="#0E1A2B" stroke-width="1.5">${ant}</g>${o}</svg></span>`;
}
function eocSvg(e, z){
  const night = NIGHT_ON() && isNight(e.lat, e.lon); e._nl = night;
  const lit = night ? '#FFD66B' : '#F3E6C4';
  const win = [[7,19,4.5,4],[20.5,19,4.5,4],[13.8,19,4.4,9]].map(([x,y,w,h]) => (night ? `<rect x="${x-.9}" y="${y-.9}" width="${w+1.8}" height="${h+1.8}" rx="1" fill="${lit}" style="opacity:calc(.55*var(--lf,1))" filter="url(#eocg)"/>` : '') + `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx=".6" fill="${lit}"/>`).join('');
  return `<span class="sym" style="width:${z}px;height:${z}px"><svg viewBox="0 0 32 32" style="width:${z}px;height:${z}px;overflow:visible"><defs><filter id="eocg"><feGaussianBlur stdDeviation=".9"/></filter></defs>${night ? aprsGlow('<circle cx="16" cy="20" r="15" fill="#FFC870" opacity=".18"/>') : ''}<path d="M4 15 L16 4 L28 15 V28 H4 Z" fill="#C8262B" stroke="#fff" stroke-width="1.4" stroke-linejoin="round"/><text x="16" y="15.5" text-anchor="middle" font-size="6.6" font-weight="800" font-family="Segoe UI,sans-serif" fill="#fff">EOC</text>${win}</svg></span>`;
}
function customSym(e, z){
  const k = symKey(e);
  if (k === '/#' || k === '\\#') return digiSvg(e, z);
  if ((k === '/_' || k === '\\_') ) return wxStationSvg(e, z);
  if (k === '/o') return eocSvg(e, z);
  return aprsIcon(e, z);
}
// Porch light on houses, lit windows on other buildings, at night.
const PORCH = {'/-':[15.0, 15.9], '\\-':[14.5, 17.6], '/y':[15.5, 15.9]};
function bldGlow(e, z){
  const k = symKey(e), house = BLD_HOUSE.has(k), other = BLD_OTHER.has(k);
  if (!house && !other) return '';
  const night = NIGHT_ON() && isNight(e.lat, e.lon); e._nl = night;
  if (!night) return '';
  const pl = PORCH[k] || PORCH['/-'];   // beside the front door, on the wall
  return aprsGlow(house
    ? `<svg class="bglow" viewBox="0 0 24 24" style="position:absolute;inset:0;width:${z}px;height:${z}px;overflow:visible;pointer-events:none"><defs><radialGradient id="pg${k.charCodeAt(0)}${k.charCodeAt(1)}"><stop offset="0" stop-color="#FFE2A0" stop-opacity=".85"/><stop offset=".45" stop-color="#FFC870" stop-opacity=".45"/><stop offset="1" stop-color="#FFC870" stop-opacity="0"/></radialGradient></defs><circle cx="${pl[0]}" cy="${pl[1]+1.2}" r="4.4" fill="url(#pg${k.charCodeAt(0)}${k.charCodeAt(1)})"/><circle cx="${pl[0]}" cy="${pl[1]}" r="1" fill="#FFF8E0" stroke="#7A5A20" stroke-width=".25"/></svg>`
    : `<svg class="bglow" viewBox="0 0 24 24" style="position:absolute;inset:0;width:${z}px;height:${z}px;overflow:visible;pointer-events:none"><circle cx="12" cy="13" r="12" fill="#FFC870" opacity=".18"/><rect x="5" y="19.6" width="3" height="2.2" fill="#FFD27A"/><rect x="10.5" y="19.6" width="3" height="2.2" fill="#FFD27A"/><rect x="16" y="19.6" width="3" height="2.2" fill="#FFD27A"/></svg>`);
}
setInterval(() => { try { MAP.towerGroups(); } catch(e){ QUIET(e); } }, 30000);
// Lights change at dusk and dawn without a new packet: check once a minute.
setInterval(() => { if (!MAP.map) return; Object.values(MAP.ents).forEach(e => { const k = symKey(e); if (!(VEH_SYM[k] || BLD_HOUSE.has(k) || BLD_OTHER.has(k) || APRS_LIT.has(k) || k === '/r')) return; const n = (k === '/r' || NIGHT_ON()) && isNight(e.lat, e.lon); if (n !== !!e._nl) MAP.draw(e); }); }, 60000);

// Where the wing landing lights sit (y, at the wing roots) for each silhouette.
// Contrails: jets only, at 26,000 ft and up. A line starts a short gap behind each engine; the lines draw together
// and spread into one soft trail about three aircraft lengths long. Dimmer at night.
const AC_ENG = {large:[[7.5,13.6],[16.5,13.6]], narrow:[[7.35,14.2],[16.65,14.2]], wide:[[6.65,15],[17.35,15]], quad:[[4.7,15.5],[8.25,13.6],[15.75,13.6],[19.3,15.5]],
  rj:[[10.35,17.7],[13.65,17.7]], bizjet:[[10.5,17.5],[13.5,17.5]], fighter:[[12,21.6]]};
function acContrail(e){
  const f = e.fam || (e.kind === 'large' || e.kind === 'heavy' ? 'large' : ''), eng = AC_ENG[f];
  if (!eng || e.alt == null || e.alt < 26000 || e.gnd === true) return '';
  const k = isNight(e.lat, e.lon) ? .45 : 1, L = 66, y0 = Math.max(...eng.map(p => p[1])) + 2.2, n = 16;
  const xs = [...new Set(eng.map(p => p[0]))], id = 'ctr' + String(e.hex||e.key||'').replace(/\W/g,'');
  const rib = x => { const l = [], r = [];
    for (let i = 0; i <= n; i++) { const t = i / n, cx = 12 + (x - 12) * Math.max(0, 1 - t / .4), w = (.55 + t * (4.5 / xs.length + .6)) / 2, y = y0 + t * L; l.push(`${(cx-w).toFixed(2)} ${y.toFixed(1)}`); r.unshift(`${(cx+w).toFixed(2)} ${y.toFixed(1)}`); }
    return `<path d="M${l.join('L')}L${r.join('L')}z" fill="url(#${id})"/>`; };
  return `<g class="ctr"><defs><linearGradient id="${id}" gradientUnits="userSpaceOnUse" x1="0" y1="${y0}" x2="0" y2="${y0+L}"><stop offset="0" stop-color="#fff" stop-opacity="${.85*k}"/><stop offset=".5" stop-color="#fff" stop-opacity="${.4*k}"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></linearGradient></defs>${xs.map(rib).join('')}</g>`;
}
// Time rings: how far an aircraft or ship gets at its current speed, as rings around it (aircraft 1, 2 and 5
// minutes; ships 5, 10 and 15 minutes). Turned on from its window; several at once, each in its own color.
// They follow it as it moves and resize when its speed changes.
const TRINGS = {
  on:{}, layers:{}, COLORS:['#FF5BD1','#4DD8FF','#FFB13B','#7CFF6B','#B48CFF','#FF7A6B','#F5F05A','#5BFFC8'],
  mins(e){ return e.key.startsWith('sh:') ? [5, 10, 15] : [1, 2, 5]; },
  kn(e){ const v = e.key.startsWith('sh:') ? e.sog : e.speed; return v == null || isNaN(v) ? null : +v; },
  toggle(key){
    const e = MAP.ents[key];
    if (this.on[key] != null) { this.clear(key); delete this.on[key]; toast('Time rings off.'); }
    else {
      const used = new Set(Object.values(this.on)); let ci = this.COLORS.findIndex((c, i) => !used.has(i)); if (ci < 0) ci = Object.keys(this.on).length % this.COLORS.length;
      this.on[key] = ci; if (e) this.update(e);
      const v = e && this.kn(e);
      toast(v == null || v < 1 ? 'Time rings on. They appear once it reports a speed.' : `Time rings on: ${this.mins(e).join(', ')} minutes at ${Math.round(v)} knots.`);
    }
    if (e) { const m = MAP.marks[key]; if (m && m.isPopupOpen()) m.setPopupContent(MAP.popup(e)); }
  },
  clear(key){ const l = this.layers[key]; if (l) { l.remove(); delete this.layers[key]; } },
  update(e){
    const key = e.key, ci = this.on[key]; if (ci == null || !MAP.map) return;
    const v = this.kn(e);
    if (e.lat == null || v == null || v < 1 || !MAP.visible(e)) { this.clear(key); return; }
    const sig = [e.lat.toFixed(5), e.lon.toFixed(5), Math.round(v)].join(); let g = this.layers[key];
    if (g && g._sig === sig) return;
    if (!g) g = this.layers[key] = L.layerGroup().addTo(MAP.map); else g.clearLayers();
    g._sig = sig; const col = this.COLORS[ci];
    this.mins(e).forEach((m, i) => {
      const r = v * 1852 * m / 60;   // metres travelled in m minutes
      g.addLayer(L.circle([e.lat, e.lon], {radius:r, color:col, weight:i === 0 ? 2 : 1.6, opacity:.9, dashArray:i === 0 ? null : '6 5', fill:false, interactive:false}));
      g.addLayer(L.marker([e.lat + r / 111320, e.lon], {interactive:false, keyboard:false, icon:L.divIcon({className:'tring-lab', iconSize:null, html:`<span style="color:${col}">${m} min</span>`})}));
    });
  },
  sweep(){ Object.keys(this.on).forEach(k => { if (!MAP.ents[k]) { this.clear(k); delete this.on[k]; } }); }
};
setInterval(() => TRINGS.sweep(), 5000);
const AC_WINGLT = {large:9.5, narrow:9.3, wide:8.6, quad:8.8, rj:10.2, bizjet:11, tprop:8.75, c130:8.8, twin:9.6, small:8.75, smalllo:9.6, pc12:9.9, fighter:9.6};
const AC_FAM_NAMES = {narrow:'Airliner', wide:'Wide-body airliner', quad:'Four-engine jet', rj:'Regional jet', bizjet:'Business jet', tprop:'Turboprop', c130:'Four-engine turboprop', twin:'Twin-engine airplane', small:'Single-engine airplane (high wing)', smalllo:'Single-engine airplane (low wing)', pc12:'Single-engine turboprop', fighter:'Military jet', heli:'Helicopter', h65:'Helicopter (shrouded tail rotor)', h60:'Helicopter (Hawk family)', h47:'Tandem-rotor helicopter', v22:'Tiltrotor', drone:'Drone', glider:'Glider', balloon:'Balloon'};
const ACCAT = {emg:['Emergency squawk','#FF2D2D'], hl:['Highlighted (yours)','#FACC15'], cg:['Coast Guard','linear-gradient(90deg,#F97316 55%,#fff 55%)'], law:['Law enforcement','linear-gradient(90deg,#E5484D 50%,#3B82F6 50%)'], fire:['Firefighting','linear-gradient(90deg,#E5484D 50%,#F5A623 50%)'], med:['Medical','linear-gradient(90deg,#3B82F6 50%,#fff 50%)'], mil:['Military','#8A9399'], private:['Private (N-number)','#E4ECF0'], other:['Other or unknown','#F0B03C']};
function acCat(e){
  if (acEmerg(e)) return 'emg';
  if (['law','fire','med','mil','cg','hl'].includes(e.role)) return e.role;
  const m = /^([A-Z]{3})\d/.exec(e.label||''); if (m && AIRLINES[m[1]]) return m[1];
  if (/^N\d/.test(e.label||'') || (e.n && !(e.label||'').match(/^[A-Z]{3}\d/))) return 'private';
  return 'other';
}
/* ---- emergency squawk alarm */
// Our own two-tone alert, made with Web Audio (not a recording): a high-low pair repeated, like a master warning.
const EMG = {
  silenced:new Set(), active:[], ctx:null, timer:null, testing:false,
  prefs(){ try { return Object.assign({sound:true, vol:0.6, skip7600:false}, JSON.parse(localStorage.getItem('dws.emg')||'{}')); } catch(e){ return {sound:true, vol:0.6, skip7600:false}; } },
  savePrefs(){ try { localStorage.setItem('dws.emg', JSON.stringify({sound:$('#emgSound').checked, vol:+$('#emgVol').value, skip7600:$('#emgSkip7600').checked})); } catch(e){ QUIET(e); } this.check(); },
  loadPrefs(){ const p = this.prefs(); $('#emgSound').checked = p.sound; $('#emgVol').value = p.vol; $('#emgSkip7600').checked = p.skip7600; },
  key(e){ const m = acEmerg(e); return e.hex + ':' + (m.code || m.text); },
  check(){
    const list = Object.values(MAP.ents).filter(e => e.ac && acEmerg(e));
    const keys = new Set(list.map(e => this.key(e)));
    [...this.silenced].forEach(k => { if (!keys.has(k)) this.silenced.delete(k); });   // code changed or aircraft gone: forget the silence
    if (!$('#mapAc').checked) list.length = 0;   // 3.54.0: with Aircraft off, no banner and no alarm either. A silenced one stays silenced.
    this.active = list;
    const p = this.prefs();
    const loud = list.filter(e => !this.silenced.has(this.key(e)) && !(p.skip7600 && acEmerg(e).code === '7600'));
    const bar = $('#emgBar');
    if (!list.length) { bar.classList.remove('on'); document.body.style.paddingTop = ''; this.sound(false); return; }
    $('#emgWho').innerHTML = list.map(e => { const m = acEmerg(e);
      const d = MY.lat!=null && e.lat!=null ? ' · ' + fmtDist(distKm(MY.lat,MY.lon,e.lat,e.lon)) + ' ' + compass(bearing(MY.lat,MY.lon,e.lat,e.lon)) : '';
      return `<span>${m.code ? 'SQUAWK ' + esc(m.code) : 'EMERGENCY'} · ${esc(m.text)} · <a href="#" data-emgshow="${esc(e.key)}">${esc(e.label)}</a>${e.alt!=null ? ' · ' + fmtAlt(e.alt) : ''}${d}</span>`; }).join('');
    bar.classList.add('on'); bar.classList.toggle('quiet', !loud.length);
    $('#emgSilence').style.display = loud.length ? '' : 'none';
    document.body.style.paddingTop = bar.offsetHeight + 'px';
    this.sound(loud.length > 0 && p.sound && !document.body.classList.contains('mapOnly'));
  },
  silence(){ this.active.forEach(e => this.silenced.add(this.key(e))); this.check(); },
  audio(){
    if (!this.ctx) { try { this.ctx = new (window.AudioContext || window.webkitAudioContext)(); } catch(e){ return null; } }
    if (this.ctx.state === 'suspended') this.ctx.resume().catch(() => {});
    return this.ctx;
  },
  // One burst: three high-low pairs of square-ish tones, about 1.3 s.
  burst(){
    const ctx = this.audio(); if (!ctx) return;
    const vol = Math.max(0.02, Math.min(1, this.prefs().vol)) * 0.35, t0 = ctx.currentTime + 0.02;
    const out = ctx.createGain(); out.gain.value = vol; out.connect(ctx.destination);
    for (let i = 0; i < 6; i++) {
      const t = t0 + i * 0.2, f = i % 2 ? 760 : 1020;
      const o = ctx.createOscillator(), g = ctx.createGain(), o2 = ctx.createOscillator();
      o.type = 'square'; o.frequency.value = f; o2.type = 'sine'; o2.frequency.value = f * 2;
      g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(1, t + 0.01); g.gain.setValueAtTime(1, t + 0.16); g.gain.linearRampToValueAtTime(0, t + 0.18);
      const g2 = ctx.createGain(); g2.gain.value = 0.25; o2.connect(g2); g2.connect(g);
      o.connect(g); g.connect(out); o.start(t); o2.start(t); o.stop(t + 0.19); o2.stop(t + 0.19);
    }
  },
  sound(on){
    if (on && !this.timer) { this.burst(); this.timer = setInterval(() => this.burst(), 2600); }
    else if (!on && this.timer && !this.testing) { clearInterval(this.timer); this.timer = null; }
  },
  test(){ this.testing = true; this.burst(); setTimeout(() => { this.testing = false; }, 1500); }
};
$('#emgSilence').onclick = () => EMG.silence();
['#emgSound','#emgVol','#emgSkip7600'].forEach(id => $(id).addEventListener('change', () => EMG.savePrefs()));
$('#emgTest').onclick = () => EMG.test();
document.addEventListener('pointerdown', () => { if (EMG.ctx && EMG.ctx.state === 'suspended') EMG.ctx.resume().catch(() => {}); }, {passive:true});
document.addEventListener('click', ev => { const a = ev.target.closest('[data-emgshow]'); if (!a) return; ev.preventDefault(); go('map'); const k = a.dataset.emgshow, e = MAP.ents[k]; if (e && MAP.map) { MAP.map.setView([e.lat, e.lon], Math.max(MAP.map.getZoom(), 10)); setTimeout(() => MAP.marks[k] && MAP.marks[k].openPopup(), 300); } });
EMG.loadPrefs();
// 3.74.0: the emergencies heard in the last 30 days, kept by the program (AcEmerg.cs), so one is still here after a restart
const EMGLOG = {
  list:[],
  async open(){ await this.load(); if (!$('#emgDlg').open) $('#emgDlg').showModal(); },
  async load(){ try { this.list = (await api('/api/acemg')).list || []; this.render(); } catch(e){ QUIET(e); } },
  name(r){ return r.call || r.hex; },
  what(r){ return SQ_MEAN[r.sq] ? r.sq + ' ' + SQ_MEAN[r.sq] : (EM_MEAN[r.em] || ['', 'Emergency'])[1]; },
  onEvent(r){
    if (!r.on && $('#mapAc').checked) toast(this.name(r) + (r.gone ? ' is out of range. It was still sending ' : ' stopped sending ') + this.what(r) + '. It\'s under Tools, Emergencies on the map.');
    this.load();
  },
  render(){
    const l = this.list, day = t => localDay(new Date(t)) === localDay(new Date()) ? '' : localDay(new Date(t)) + ' '; $('#emgPastLink').hidden = !l.length;
    const html = l.length ? `<div style="overflow-x:auto;max-height:260px;overflow-y:auto"><table class="tbl"><thead><tr><th>Aircraft</th><th>What it sent</th><th>From</th><th>To</th><th>Last place</th></tr></thead><tbody>` + l.map(r => `<tr><td><b>${esc(this.name(r))}</b></td><td>${esc(this.what(r))}</td><td>${day(r.from)}${T24.at(new Date(r.from))}</td><td>${r.on ? '<b style="color:var(--red)">Now</b>' : day(r.last) + T24.at(new Date(r.last)) + (r.gone ? '<div class="muted">then out of range</div>' : '')}</td><td>${r.lat == null ? 'Not known' : `<a href="#" data-emgat="${r.lat},${r.lon}">${MY.lat != null ? fmtDist(distKm(MY.lat, MY.lon, r.lat, r.lon)) + ' ' + compass(bearing(MY.lat, MY.lon, r.lat, r.lon)) : r.lat.toFixed(3) + ', ' + r.lon.toFixed(3)}</a>${r.alt != null ? ', ' + fmtAlt(r.alt) : ''}`}</td></tr>`).join('') + '</tbody></table></div><div class="row" style="margin-top:8px"><button class="btn sm ghost" type="button" data-emgclear>Clear the list</button><span class="muted">Kept for 30 days on this computer.</span></div>' : '<span class="muted">None heard in the last 30 days.</span>';
    $('#emgPast').innerHTML = html; $('#emgDlgB').innerHTML = html;
  }
};
document.addEventListener('click', async e => {
  const at = e.target.closest('[data-emgat]');
  if (at) { e.preventDefault(); const p = at.dataset.emgat.split(',').map(Number); if ($('#emgDlg').open) $('#emgDlg').close(); go('map'); setTimeout(() => MAP.map && MAP.map.setView(p, Math.max(MAP.map.getZoom(), 11)), 150); }
  else if (e.target.matches('[data-emgclear]')) { if (await ASK.yes('Clear the list of recent emergencies?', 'Clear')) { try { EMGLOG.list = (await api('/api/acemg', {clear:true})).list; EMGLOG.render(); } catch(x){ toast(x.message, true); } } }
  else if (e.target.id === 'emgPastLink') { e.preventDefault(); EMGLOG.open(); }
});
setTimeout(() => EMGLOG.load(), 9000); $('#emgDlgX').onclick = () => $('#emgDlg').close();

/* ---- aircraft sent to APRS as objects */
const ACS = {
  list:[], hex:null,
  get(hex){ return this.list.find(x => x.hex === hex); },
  ent(hex){ return MAP.ents[hex.startsWith('S:') ? 'sh:'+hex.slice(2) : 'ac:'+hex]; },
  set(list){
    const before = new Set(this.list.map(x => x.hex)); this.list = list || [];
    const now = new Set(this.list.map(x => x.hex));
    new Set([...before, ...now]).forEach(h => { const e = this.ent(h); if (e) MAP.draw(e); });
    this.info();
    const m = MAP.map && MAP.map._popup; if (m && m.isOpen && m.isOpen()) { const k = Object.keys(MAP.marks).find(k => MAP.marks[k].getPopup() === m); if (k && (k.startsWith('ac:') || k.startsWith('sh:')) && MAP.ents[k]) m.setContent(MAP.popup(MAP.ents[k])); }
  },
  info(){ const n = this.list.length; $('#acsNow').textContent = n ? `Sending ${n} aircraft now: ${this.list.map(x => x.name).join(', ')}.` : ''; },
  async load(){
    try { const r = await api('/api/acsend'); this.set(r.list); const a = r.auto || {};
      $('#acsAuto').checked = !!a.on; if (a.via) $('#acsAutoVia').value = a.via;
      const sa = r.shipAuto || {}; $('#shsAuto').checked = !!sa.on; if (sa.via) $('#shsVia').value = sa.via; if (sa.every) $('#shsEvery').value = String(sa.every); if (sa.path != null) $('#shsPath').value = sa.path; $('#shsShips').checked = sa.ships !== false; $('#shsWsf').checked = !!sa.wsf; if (a.every) $('#acsAutoEvery').value = String(a.every); if (a.path != null) $('#acsAutoPath').value = a.path;
    } catch(e){ QUIET(e); }
  },
  open(hex){
    const e = this.ent(hex); if (!e) return;
    $('#acsTitle').textContent = e.ship ? 'Send ship to APRS' : 'Send aircraft to APRS';
    this.hex = hex; MAP.map && MAP.map.closePopup();
    $('#acsWhat').textContent = (e.label || hex) + (e.alt!=null ? ' · ' + fmtAlt(e.alt) : '') + ' · sent as ' + (e.label||hex).toUpperCase().replace(/[^A-Z0-9-]/g,'').slice(0,9);
    $('#acsState').textContent = ''; $('#acsState').className = 'state';
    $('#acsDlg').classList.add('show'); setTimeout(() => $('#acsStart').focus(), 50);
  },
  close(){ $('#acsDlg').classList.remove('show'); },
  async start(){
    try { const r = await api('/api/acsend', {action:'start', hex:this.hex, via:$('#acsVia').value, every:+$('#acsEvery').value, path:$('#acsPath').value, from:MY.call||''}); this.set(r.list); this.close(); toast('Sending to APRS. Other stations will see it within a minute.'); }
    catch(e){ $('#acsState').className = 'state bad'; $('#acsState').textContent = e.message; }
  },
  async stop(hex){ try { const r = await api('/api/acsend', {action:'stop', hex}); this.set(r.list); toast('Stopped. A removal is being sent so other maps drop it.'); } catch(e){ toast(e.message, true); } }
};
$('#acsClose').onclick = () => ACS.close();
$('#acsStart').onclick = () => ACS.start();
$('#acsDlg').addEventListener('keydown', e => { if (e.key === 'Escape') ACS.close(); });
$('#shsSave').onclick = async () => {
  try { const r = await api('/api/acsend', {action:'autoShips', on:$('#shsAuto').checked, via:$('#shsVia').value, every:+$('#shsEvery').value, path:$('#shsPath').value, from:MY.call||'', ships:$('#shsShips').checked, wsf:$('#shsWsf').checked}); ACS.set(r.list); toast($('#shsAuto').checked ? 'Saved. Those ships will be sent automatically.' : 'Saved. Automatic ship sending is off.'); }
  catch(e){ toast(e.message, true); }
};
$('#acsAutoSave').onclick = async () => {
  try { const r = await api('/api/acsend', {action:'auto', on:$('#acsAuto').checked, via:$('#acsAutoVia').value, every:+$('#acsAutoEvery').value, path:$('#acsAutoPath').value, from:MY.call||'', planes:true}); ACS.set(r.list); toast($('#acsAuto').checked ? 'Saved. Tagged aircraft will be sent automatically.' : 'Saved. Automatic sending is off.'); }
  catch(e){ toast(e.message, true); }
};
document.addEventListener('click', async ev => {
  const tr = ev.target.closest('[data-tring]');
  if (tr) { ev.preventDefault(); TRINGS.toggle(tr.dataset.tring); return; }
  const s = ev.target.closest('[data-acsend]');
  if (s) { ev.preventDefault(); const h = s.dataset.acsend; if (ACS.get(h)) ACS.stop(h); else ACS.open(h); return; }
  const hk = ev.target.closest('[data-hlk]');
  if (hk) { ev.preventDefault(); const k = hk.dataset.hlk; HL.set(k, !HL.has(k)); return; }
  const shl = ev.target.closest('[data-shhl]');
  if (shl && !(MAP.ents['sh:'+shl.dataset.shhl] && SHTAGS.of(MAP.ents['sh:'+shl.dataset.shhl]) === 'hl')) { ev.preventDefault(); const k = 'sh:' + shl.dataset.shhl; HL.set(k, !HL.has(k)); return; }
  if (shl) {
    ev.preventDefault(); const mm = shl.dataset.shhl, e = MAP.ents['sh:'+mm], on = !(e && SHTAGS.of(e) === 'hl');   // a highlight from your own ship tags: change the tag list
    try { const r = await api('/api/ais', {tagMmsi:mm, tagRole:on ? 'hl' : ''}); SHTAGS.set(r.roles); if ($('#shRoles')) $('#shRoles').value = r.roles;
      if (e) { MAP.draw(e); const m = MAP.marks[e.key]; if (m && m.isPopupOpen()) m.setPopupContent(MAP.popup(e)); } toast(on ? 'Highlighted. It stays highlighted until you remove it.' : 'Highlight removed.'); }
    catch(err){ toast(err.message, true); }
    return;
  }
  const ut = ev.target.closest('[data-acuntag]');
  if (ut) {   // 3.73.0: your own tag, taken off from the card
    ev.preventDefault(); const h = ut.dataset.acuntag, e = MAP.ents['ac:'+h]; try {
      const keys = [h, e && e.n].filter(Boolean).map(x => x.toUpperCase()), roles = ((await api('/api/acreg')).roles || '').split('\n').filter(l => { const k = (l.trim().split(/[\s,]+/)[0]||'').toUpperCase(); return l.trim() && !keys.includes(k) && !keys.includes('N'+k); }).join('\n');
      await api('/api/acreg', {roles}); if (document.activeElement !== $('#acRoles')) $('#acRoles').value = roles; MAP.map && MAP.map.closePopup(); toast('Tag removed. The aircraft changes within a few seconds.');
    } catch(err){ toast(err.message, true); } return;
  }
  const hl = ev.target.closest('[data-achl]');
  if (hl && !(MAP.ents['ac:'+hl.dataset.achl] && MAP.ents['ac:'+hl.dataset.achl].role === 'hl')) { ev.preventDefault(); const k = 'ac:' + hl.dataset.achl; HL.set(k, !HL.has(k)); return; }
  if (hl) {   // a highlight from your own aircraft tags: change the tag list
    ev.preventDefault(); const h = hl.dataset.achl, e = MAP.ents['ac:'+h];
    try {
      const cur = (await api('/api/acreg')).roles || '';
      const keys = [h, e && e.n].filter(Boolean).map(x => x.toUpperCase());
      let lines = cur.split('\n').filter(l => { const k = (l.trim().split(/[\s,]+/)[0]||'').toUpperCase(); return !keys.includes(k) && !keys.includes('N'+k); });
      const on = !(e && e.role === 'hl');
      if (on) lines.push(h + ' highlight');
      const roles = lines.filter(l => l.trim()).join('\n');
      await api('/api/acreg', {roles}); if (document.activeElement !== $('#acRoles')) $('#acRoles').value = roles;
      MAP.map && MAP.map.closePopup();
      toast(on ? 'Highlighted. It flashes yellow within a few seconds.' : 'Highlight removed.');
    } catch(err){ toast(err.message, true); }
  }
});
const ACF = {
  hidden:new Set(), only:null,
  load(){ try { const p = JSON.parse(localStorage.getItem('dws.acFilter')||'{}'); this.hidden = new Set(p.hidden||[]); this.only = p.only||null; } catch(e){ QUIET(e); } },
  save(){ try { localStorage.setItem('dws.acFilter', JSON.stringify({hidden:[...this.hidden], only:this.only})); } catch(e){ QUIET(e); } },
  shows(e){ if (acEmerg(e)) return true; const c = acCat(e); return this.only ? c === this.only : !this.hidden.has(c); },   // an emergency is never filtered out
  render(){
    const counts = {};
    Object.values(MAP.ents).forEach(e => { if (e.ac) { const c = acCat(e); counts[c] = (counts[c]||0) + 1; } });
    if (this.only && !counts[this.only]) counts[this.only] = 0;
    this.hidden.forEach(c => { if (!(c in counts)) counts[c] = 0; });
    const cats = Object.keys(counts).sort((a,b) => (ACCAT[a]?0:1) - (ACCAT[b]?0:1) || counts[b] - counts[a] || a.localeCompare(b));
    const nm = c => ACCAT[c] ? ACCAT[c][0] : AIRLINES[c][0], col = c => ACCAT[c] ? ACCAT[c][1] : AIRLINES[c][1];
    $('#acKey').innerHTML = (cats.length ? cats.map(c => `<span><label><input type="checkbox" data-acf="${c}" ${(this.only ? this.only===c : !this.hidden.has(c)) ? 'checked' : ''}><i style="background:${col(c)}"></i>${esc(nm(c))} <span class="cnt">${counts[c]}</span></label><a href="#" class="only${this.only===c?' on':''}" data-acfonly="${c}" title="Show only ${esc(nm(c))}">${this.only===c?'showing only':'only'}</a></span>`).join('') : '<span>No aircraft on the map yet.</span>')
      + ((this.only || this.hidden.size) ? '<span><a href="#" class="only on" data-acfall>Show all</a></span>' : '')
      + '<span>Law enforcement, firefighting and medical aircraft flash.</span>';
  },
  apply(){ this.save(); this.render(); MAP.redrawAll(); }
};
ACF.load();
$('#acKey').addEventListener('change', e => {
  const c = e.target.dataset.acf; if (!c) return;
  if (ACF.only) { ACF.hidden = new Set(Object.values(MAP.ents).filter(x => x.ac).map(acCat).filter(x => x !== ACF.only)); ACF.only = null; }
  if (e.target.checked) ACF.hidden.delete(c); else ACF.hidden.add(c);
  ACF.apply();
});
$('#acKey').addEventListener('click', e => {
  const o = e.target.closest('[data-acfonly]'); if (o) { e.preventDefault(); ACF.only = ACF.only === o.dataset.acfonly ? null : o.dataset.acfonly; ACF.hidden.clear(); ACF.apply(); return; }
  if (e.target.closest('[data-acfall]')) { e.preventDefault(); ACF.only = null; ACF.hidden.clear(); ACF.apply(); }
});

/* ---- shared symbol picker (Station, Beacon, setup wizard) */
const SD = {tab:'/', code:'/-', resolve:null,
  open(code){ this.code = code && code.length===2 ? code : '/-'; $('#sdFind').value = ''; this.show(); $('#symDlg').classList.add('show'); setTimeout(() => $('#sdFind').focus(), 50); return new Promise(r => this.resolve = r); },
  close(v){ $('#symDlg').classList.remove('show'); if (this.resolve) { this.resolve(v); this.resolve = null; } },
  setTab(t){ this.tab = t; $$('[data-sdtab]').forEach(x => x.classList.toggle('on', x.dataset.sdtab===t)); const on = t===BSL || this.code[0]!=='/'; $('#sdOvl').disabled = !on; $('#sdOvlL').style.opacity = $('#sdOvl').style.opacity = on ? 1 : .4; },
  show(fromCode, fromOvl){
    const c = this.code, alt = c[0] !== '/';
    if (!fromCode) $('#sdCode').value = c;
    if (!fromOvl) $('#sdOvl').value = alt && c[0] !== BSL ? c[0] : '';
    symBoth('#sdPrev', c);
    $('#sdName').textContent = c.length===2 ? symName(c[0], c[1]) : '';
    if (!$('#sdFind').value) this.setTab(alt ? BSL : '/'); else this.setTab(this.tab);
    this.grid();
  },
  grid(){
    const q = $('#sdFind').value.trim().toLowerCase(), cur = this.code, items = [];
    (q ? ['/', BSL] : [this.tab]).forEach(t => Object.entries(SYMNAMES[t]).forEach(([c, n]) => { if (!q || n.toLowerCase().includes(q)) items.push([t, c, n]); }));
    const on = (t, c) => cur[1]===c && (t==='/' ? cur[0]==='/' : cur[0]!=='/');
    $('#sdGrid').innerHTML = items.length ? items.map(([t,c,n]) => `<button type="button" data-sd="${esc(t+c)}" title="${esc(n)}  (${esc(t+c)})" class="${on(t,c)?'on':''}">${symPair(t, c)}</button>`).join('') : '<div class="none">No symbols match.</div>';
  }
};
$('#sdGrid').onclick = e => { const b = e.target.closest('[data-sd]'); if (!b) return; const ov = $('#sdOvl').value.trim().toUpperCase(), c = b.dataset.sd; SD.code = c[0]===BSL && /^[0-9A-Z]$/.test(ov) ? ov+c[1] : c; SD.show(); };
$('#sdGrid').ondblclick = e => { if (e.target.closest('[data-sd]')) SD.close(SD.code); };
$('#sdFind').oninput = () => SD.grid();
$$('[data-sdtab]').forEach(t => t.onclick = () => { SD.setTab(t.dataset.sdtab); SD.grid(); });
$('#sdCode').oninput = () => { const v = $('#sdCode').value; if (v.length===2) { SD.code = v; SD.show(true); } };
$('#sdOvl').oninput = () => { const ov = $('#sdOvl').value.trim().toUpperCase(); if (SD.code[0]==='/') return; if (!ov || /^[0-9A-Z]$/.test(ov)) { SD.code = (ov || BSL) + SD.code[1]; SD.show(false, true); } };
$('#sdUse').onclick = () => SD.close(SD.code);
$('#symClose').onclick = () => SD.close(null);
document.addEventListener('keydown', e => { if (e.key==='Escape' && $('#symDlg').classList.contains('show')) SD.close(null); });
// Each symbol <select> gets a button showing the real symbol; the select stays as the value holder.
function symButton(sel){
  sel.style.display = 'none';
  const b = document.createElement('button'); b.type = 'button'; b.className = 'btn symbtn'; b.style.cssText = 'justify-content:flex-start;gap:8px;width:100%';
  sel.after(b);
  const paint = () => { const v = sel.value || '/-'; b.innerHTML = symArt(v[0], v[1], 22) + symHtml(v[0], v[1], 18) + `<span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${esc(symName(v[0], v[1]))}</span>`; b.dataset.v = v; };
  b.onclick = async () => {
    const v = await SD.open(sel.value);
    if (!v) return;
    if (![...sel.options].some(o => o.value===v)) sel.add(new Option(v, v));
    sel.value = v; sel.dispatchEvent(new Event('change', {bubbles:true})); paint();
  };
  paint();
  setInterval(() => { if (b.dataset.v !== (sel.value || '/-')) paint(); }, 500);   // the value is also set by code
}
setTimeout(() => ['#stSym','#bSym','#wSym'].forEach(id => { const el = $(id); if (el) symButton(el); }), 0);   // after SYMNAMES below is defined

/* ---- ADS-B port choice and registry */
const stdPort = () => $('#acMode').value==='raw' ? 30002 : 30003;
function acPortUi(){ const std = stdPort(); $('#acPortSel').options[0].textContent = std + ' (standard for this format)'; $('#acPort').style.display = $('#acPortSel').value==='custom' ? '' : 'none'; }
$('#acPortSel').onchange = () => { acPortUi(); if ($('#acPortSel').value==='custom') { if (!$('#acPort').value) $('#acPort').value = stdPort(); $('#acPort').focus(); } };
async function acRegLoad(){
  try {
    const r = await api('/api/acreg');
    $('#acRegState').textContent = r.state==='ready' ? `${r.count.toLocaleString()} aircraft, downloaded ${r.date}${r.detail?'. '+r.detail:''}` : r.state==='downloading' ? 'Downloading: '+r.detail : r.state==='loading' ? 'Loading…' : r.state==='error' ? r.detail : 'Not downloaded yet.';
    $('#acRegGet').textContent = r.state==='ready' ? 'Download again' : 'Download FAA registry';
    $('#acRegGet').disabled = r.state==='downloading' || r.state==='loading';
    if (document.activeElement !== $('#acRoles')) $('#acRoles').value = r.roles || '';
    $('#acTypeLookup').checked = r.typeLookup !== false; $('#acTypeCount').textContent = r.types ? r.types.toLocaleString() + ' aircraft types saved so far.' : ''; if (r.typePi) $('#acTypeCount').textContent += ' Sky Harbor at ' + r.typePi + ' is asked first.';
    clearTimeout(acRegLoad.t); if (r.state==='downloading' || r.state==='loading') acRegLoad.t = setTimeout(acRegLoad, 1500);
  } catch(e){ QUIET(e); }
}
$('#acRegGet').onclick = async () => { try { await api('/api/acreg', {download:true}); acRegLoad(); } catch(e){ toast(e.message, true); } };
$('#shNamesSave').onclick = async () => { try { const r = await api('/api/ais', {shNames:$('#shNames').value}); $('#shNames').value = r.names; toast('Ship names saved.'); } catch(e){ toast(e.message, true); } };
document.addEventListener('click', async ev => { const b = ev.target.closest('[data-tact]'); if (!b) return; ev.preventDefault();
  const call = b.dataset.tact, t = TACT.map[call.toUpperCase()], n = await ASK.text('Tactical name for ' + call + ', such as AID 3 or NET CONTROL (leave empty to remove it)', t ? t.name : '');
  if (n == null) return;
  try { await TACT.set(call, n); toast(n.trim() ? call + ' shows as ' + n.trim() + '.' : 'Tactical name removed.'); MAP.map && MAP.map.closePopup(); } catch(x){ toast(x.message, true); } });
$('#tactSave').onclick = async () => { try { await TACT.save($('#tactList').value); toast('Tactical names saved.'); } catch(e){ toast(e.message, true); } };
$('#tactExport').onclick = () => { const blob = new Blob(['Callsign,Tactical name,Symbol\r\n' + TACT.text.replace(/\r?\n/g, '\r\n')], {type:'text/csv'}), a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'tactical-names.csv'; document.body.appendChild(a); a.click(); a.remove(); toast('Saved tactical-names.csv to your Downloads folder.'); };
$('#tactImport').onclick = () => $('#tactFile').click();
$('#tactFile').onchange = async () => { const f = $('#tactFile').files[0]; $('#tactFile').value = ''; if (!f) return; const t = (await f.text()).split(/\r?\n/).filter(l => l.trim() && !/^\s*"?(call|callsign)/i.test(l)).map(l => l.replace(/"/g, '')).join('\n');
  $('#tactList').value = (TACT.text.trim() ? TACT.text.trim() + '\n' : '') + t; toast('Added. Check the list, then click Save.'); };
setTimeout(() => TACT.load(), 1200);
