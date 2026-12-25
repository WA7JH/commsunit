const SDRUI = {
  st:null,
  async load(){ try { this.st = await api('/api/sdr'); } catch(e){ return; } this.renderList(); this.renderAll(); this.renderBox('adsb'); this.renderBox('ais'); this.renderAprs(); try { CFM.roll(); CFM.status(); CONN.render(); } catch(e){ QUIET(e); } },
  rxOnly(){ return !!(this.st && this.st.aprs && this.st.aprs.on); },
  // 3.48.0: APRS, receive only, from an RTL-SDR (rtl_fm into Dire Wolf)
  renderAprs(){
    const box = $('#apSdrBox'); if (!box || !this.st || !this.st.aprs) return;
    if (box.contains(document.activeElement) && document.activeElement.matches('input,select')) return;   // don't redraw under the cursor
    const a = this.st.aprs, tool = a.tool || 'missing', rtl = this.st.devices.filter(d => d.kind === 'rtlsdr');
    const busy = i => [['adsb','aircraft'],['ais','ships']].filter(([w]) => this.st.running[w] && this.st.index[w] === i).map(x => x[1])[0];
    const opts = (a.missing ? `<option value="-1" selected>Serial ${esc(a.missing)}: not plugged in</option>` : '') + rtl.map((d, i) => `<option value="${i}" ${!a.missing && i === a.index ? 'selected' : ''}>${esc(d.model)} ${i + 1}${d.serial ? ' (serial ' + esc(d.serial) + ')' : ''}${d.ok ? '' : ' (needs driver)'}${busy(i) ? ' (receiving ' + busy(i) + ')' : ''}</option>`).join('');
    const toolLine = tool === 'ready' ? 'rtl_fm is installed.' : tool === 'missing' ? 'rtl_fm isn\'t downloaded yet.' : tool.startsWith('downloading') ? 'Downloading rtl_fm…' : 'Download failed: ' + esc(tool.replace(/^error: /, ''));
    box.innerHTML = `
      <label class="check" style="margin:4px 0 10px"><input type="checkbox" id="apsOn" ${a.on ? 'checked' : ''}> Receive APRS with an SDR (this station doesn't transmit by radio)</label>
      <div class="fields" style="grid-template-columns:2fr 1fr 1fr 1fr;align-items:end">
        <div class="field"><label class="l" for="apsDev">Which SDR</label><select id="apsDev">${opts || '<option value="0">No RTL-SDR found. Plug one in, then press Look again under SDR receivers.</option>'}</select></div>
        <div class="field"><label class="l" for="apsFreq">Frequency (MHz)</label><input id="apsFreq" class="mono" value="${esc(a.freq)}" inputmode="decimal"></div>
        <div class="field"><label class="l" for="apsGain">Gain (dB)</label><input id="apsGain" class="mono" value="${esc(a.gain)}" placeholder="Automatic"></div>
        <div class="field"><label class="l" for="apsPpm">Correction (ppm)</label><input id="apsPpm" class="mono" value="${a.ppm || 0}" inputmode="numeric"></div>
      </div>
      <span class="hint">144.390 MHz in North America; 144.800 in Europe, Africa and Russia; 145.175 in Australia; 144.640 in China. Leave the gain empty for automatic.</span>
      <div class="row" style="gap:8px;margin-top:10px;align-items:center"><button class="btn primary save" id="apsSave" type="button">Save</button>${tool === 'ready' ? '' : `<button class="btn" id="apsGet" type="button" ${tool.startsWith('downloading') ? 'disabled' : ''}>Download rtl_fm</button>`}<span class="small">${toolLine} ${a.on ? (a.running ? '<b style="color:var(--green)">Listening.</b>' : 'Start the TNC to listen.') : ''}</span></div>
      <div class="small muted" style="margin-top:4px">rtl_fm comes from rtlsdrblog/rtl-sdr-blog on GitHub, which also runs the RTL-SDR Blog V4. RTL-SDRs only; the SDR needs the WinUSB driver (Install driver under SDR receivers). The TNC restarts to use a change.</div>
      <details style="margin-top:8px"><summary class="small muted">rtl_fm output</summary><div class="sdrlog" style="display:block">${esc((this.st.tail.aprs || []).join('\n')) || 'Nothing yet.'}</div><div class="small muted mono" style="margin-top:4px">rtl_fm ${esc(a.args)}</div></details>`;
    $('#apsSave').onclick = async () => {
      const f = parseFloat($('#apsFreq').value), g = $('#apsGain').value.trim(), ppm = parseInt($('#apsPpm').value || '0', 10);
      if (!(f >= 24 && f <= 1700)) { toast('Type the frequency in MHz, for example 144.390.', true); return; }
      if (g && !(+g >= 0 && +g <= 60)) { toast('Gain is 0 to 60 dB, or empty for automatic.', true); return; }
      if (isNaN(ppm) || Math.abs(ppm) >= 200) { toast('Correction is a whole number of ppm, usually between -100 and 100.', true); return; }
      const on = $('#apsOn').checked, d = rtl[+$('#apsDev').value];
      if (on && d && !d.ok) { toast('That SDR needs its driver first: Install driver under SDR receivers on this computer.', true); return; }
      try {
        await api('/api/sdr', {action:'setAprs', ...(+$('#apsDev').value >= 0 ? {index:+$('#apsDev').value} : {}), freq:f.toFixed(3), gain:g, ppm, on});
        toast(on ? 'Saved. The TNC now listens with the SDR (start or restart it to use the change).' : 'Saved. APRS from an SDR is off.');
      } catch(e){ toast(e.message, true); }
      this.load();
    };
    const g = $('#apsGet'); if (g) g.onclick = async () => { await api('/api/sdr', {action:'install', tool:'rtlfm'}); this.poll(); };
  },
  renderAll(){
    const a = this.st.all || {}, names = {zadig:'Zadig', ais:'AIS-catcher', 'ais-sdrplay':'AIS-catcher for SDRplay', adsb:'dump1090', rtlfm:'rtl_fm'}, ks = Object.keys(names);
    const ready = ks.filter(k => a[k]==='ready'), busy = ks.filter(k => (a[k]||'').startsWith('downloading')), bad = ks.filter(k => (a[k]||'').startsWith('error'));
    const b = $('#sdrGetAll'), n = $('#sdrAllNote'); if (!b) return;
    b.disabled = busy.length > 0 || ready.length === ks.length;
    b.textContent = ready.length === ks.length ? 'SDR tools ready for offline use' : 'Download SDR tools for offline use';
    n.textContent = busy.length ? 'Downloading ' + busy.map(k => names[k]).join(', ') + '…'
      : bad.length ? 'Couldn\'t download ' + bad.map(k => names[k]).join(', ') + ': ' + a[bad[0]].replace(/^error: /,'') + '. Check the internet and try again.'
      : ready.length === ks.length ? 'Zadig, AIS-catcher, dump1090 and rtl_fm are on this computer. Driver installs and decoders work without the internet.'
      : ready.length ? 'Have ' + ready.map(k => names[k]).join(', ') + '. Download the rest before going offline.' : 'Get the driver tool and decoders now, while you have the internet.';
  },
  rtlIndex(d){ return this.st.devices.filter(x => x.kind===d.kind).indexOf(d); },
  renderList(){
    const devs = this.st.devices;
    if (!devs.length) { $('#sdrList').innerHTML = '<div class="empty">No SDR receivers found. Plug one in and press Look again.</div>'; $('#sdrNote').textContent = ''; return; }
    $('#sdrList').innerHTML = devs.map((d, i) => `<div class="sdrdev"><span class="nm">${esc(d.model)}</span><span class="meta">${d.serial?'Serial '+esc(d.serial)+' · ':''}USB ${esc(d.vidpid)} · <span style="color:${d.ok?'var(--green)':'var(--amber)'}">${esc(d.note)}</span></span>${!d.ok && d.kind!=='sdrplay' ? `<button class="btn sm" data-fixdrv="${i}">Install driver</button>` : ''}${!d.ok && d.kind==='sdrplay' ? `<button class="btn sm" data-url="https://www.sdrplay.com/downloads/">Get SDRplay's driver</button>` : ''}</div>`).join('');
    const rtl = devs.filter(d => d.kind==='rtlsdr'), dup = rtl.length > 1 && new Set(rtl.map(d => d.serial)).size < rtl.length;
    $('#sdrNote').textContent = dup ? 'Two or more RTL-SDRs share a serial number, so they\'re told apart by the order Windows lists them. Keep them in the same USB ports, or give each its own serial number (rtl_eeprom, or Sky Harbor\'s Radio setup page).' : rtl.length && rtl.every(d => d.serial) ? 'Each RTL-SDR is remembered by its serial number, so it can go in any USB port.' : '';
    $$('[data-fixdrv]').forEach(b => b.onclick = () => this.fixDriver(devs[+b.dataset.fixdrv]));
  },
  async fixDriver(d){
    try {
      if (this.st.tools.zadig !== 'ready') {
        toast('Downloading Zadig, the standard driver tool…');
        await api('/api/sdr', {action:'install', tool:'zadig'});
        for (let i = 0; i < 60; i++) { await new Promise(r => setTimeout(r, 1000)); this.st = await api('/api/sdr'); if (this.st.tools.zadig === 'ready' || this.st.tools.zadig.startsWith('error')) break; }
        if (this.st.tools.zadig !== 'ready') { toast('Couldn\'t download Zadig: '+this.st.tools.zadig.replace(/^error: /,''), true); return; }
      }
      const [vid, pid] = d.vidpid.split(':');
      $('#zadUsb').textContent = vid+' '+pid+' 00';
      $('#zadPick').textContent = d.kind==='rtlsdr' ? 'Bulk-In, Interface (Interface 0)' : d.model;
      await api('/api/sdr', {action:'zadig'});
      $('#zadDlg').classList.add('show');
    } catch(e){ toast(e.message, true); }
  },
  renderBox(w){
    const box = w==='adsb' ? $('#acSdrBox') : $('#shSdrBox'); if (!box || !this.st) return;
    const devs = this.st.devices, tool = this.st.tools[w], run = this.st.running[w], idx = this.st.index[w], kd = (this.st.kinds || {})[w], miss = (this.st.missing || {})[w], retry = (this.st.retry || {})[w];
    const name = w==='adsb' ? 'dump1090' : 'AIS-catcher';
    const usable = devs.filter(d => w==='adsb' ? (d.kind==='rtlsdr' || d.kind==='sdrplay') : d.kind!=='hackrf' || true);
    const opts = (miss ? `<option value="" selected>Serial ${esc(miss)}: not plugged in</option>` : '') + usable.map(d => { const k = this.rtlIndex(d); return `<option value="${d.kind}:${k}" ${!miss && k===idx && (d.kind===kd || !devs.some(x => x.kind===kd))?'selected':''}>${esc(d.model)} ${k+1}${d.serial?' (serial '+esc(d.serial)+')':''}${d.ok?'':' (needs driver)'}</option>`; }).join('');
    const toolLine = tool==='ready' ? `${name} is installed.` : tool==='missing' ? `${name} isn't downloaded yet.` : tool.startsWith('downloading') ? 'Downloading '+esc(tool.replace(/^downloading ?/,'')||name)+'…' : 'Download failed: '+esc(tool.replace(/^error: /,''));
    box.innerHTML = `
      <div class="fields" style="grid-template-columns:2fr auto;align-items:end">
        <div class="field"><label class="l">Which SDR</label><select aria-label="Which SDR" data-sdrdev="${w}">${opts || '<option value="">No SDR found. Plug one in, then press Look again below.</option>'}</select></div>
        <div class="field">${tool==='ready' ? (run || retry ? `<button class="btn" data-sdrstop="${w}">Stop decoder</button>` : `<button class="btn primary" data-sdrstart="${w}">Start decoder</button>`) : `<button class="btn primary" data-sdrget="${w}" ${tool.startsWith('downloading')?'disabled':''}>Download ${name}</button>`}</div>
      </div>
      <div class="small" style="margin-top:6px">${toolLine} ${run ? '<b style="color:var(--green)">Running.</b> Other programs can use it on this computer\'s port '+(w==='adsb'?'30003 (and 30002 raw)':'10110')+'.' : retry ? '<b style="color:var(--amber)">Not running: ' + esc(retry) + '.</b> Trying again by itself.' : tool==='ready' ? 'Not running.' : ''}</div>
      <div class="small muted" style="margin-top:4px">${w==='adsb' ? 'Downloaded from gvanem/Dump1090 on GitHub. Works with RTL-SDR and SDRplay.' : 'Downloaded from jvde-github/AIS-catcher on GitHub. Includes the RTL-SDR Blog V4 driver file.'} Needs an antenna for ${w==='adsb'?'1090 MHz':'162 MHz'}.</div>
      <details style="margin-top:8px"><summary class="small muted">Decoder options</summary>
        <div class="field" style="margin-top:6px"><input class="mono" aria-label="Extra options for the decoder" data-sdrargs="${w}" value="${esc(this.st.args[w])}" placeholder="${esc(this.st.defaults[w])}"><span class="hint">Leave empty for the standard options shown. Changes apply the next time the decoder starts.</span></div>
        <button class="btn primary save" data-sdrargsave="${w}">Save</button> <button class="btn sm ghost" data-sdrlog="${w}">Show decoder output</button>
        <div class="sdrlog" data-sdrlogbox="${w}">${esc((this.st.tail[w]||[]).join('\n')) || 'Nothing yet.'}</div>
      </details>`;
    const sel = box.querySelector('[data-sdrdev]');
    if (sel) sel.onchange = async () => { if (!sel.value) return; const [kind, k] = sel.value.split(':'); await api('/api/sdr', {action:'set', which:w, index:+k, kind}); if (this.st.running[w] || (this.st.retry || {})[w]) { try { await api('/api/sdr', {action:'start', which:w}); } catch(e){ toast(e.message, true); } } this.load(); };
    const g = box.querySelector('[data-sdrget]'); if (g) g.onclick = async () => { await api('/api/sdr', {action:'install', tool: w==='ais' && sel && sel.value.startsWith('sdrplay') ? 'ais-sdrplay' : w}); this.poll(); };
    const st = box.querySelector('[data-sdrstart]'); if (st) st.onclick = () => this.start(w);
    const sp = box.querySelector('[data-sdrstop]'); if (sp) sp.onclick = async () => { await api('/api/sdr', {action:'stop', which:w}); setTimeout(() => this.load(), 400); };
    box.querySelector('[data-sdrargsave]').onclick = async () => { await api('/api/sdr', {action:'set', which:w, args: box.querySelector('[data-sdrargs]').value.trim()}); toast('Saved.'); };
    box.querySelector('[data-sdrlog]').onclick = () => { const l = box.querySelector('[data-sdrlogbox]'); l.style.display = l.style.display==='block' ? 'none' : 'block'; };
  },
  async start(w){
    const sel = (w==='adsb' ? $('#acSdrBox') : $('#shSdrBox')).querySelector('[data-sdrdev]');
    if (!sel || !sel.value) { toast((this.st.missing || {})[w] ? 'Plug in the SDR with serial number ' + this.st.missing[w] + ', or choose another one.' : 'Plug in an SDR first.', true); return; }
    const [kind, k] = sel.value.split(':'), d = this.st.devices.filter(x => x.kind===kind)[+k];
    if (d && !d.ok) { toast('That SDR needs its driver first. Use Install driver under "SDR receivers on this computer".', true); return; }
    try { await api('/api/sdr', {action:'set', which:w, index:+k, kind}); await api('/api/sdr', {action:'start', which:w}); } catch(e){ toast(e.message, true); }
    setTimeout(() => this.load(), 600);
  },
  async autoStart(w){ await this.load(); if (this.st && this.st.tools[w]==='ready' && !this.st.running[w] && this.st.devices.some(d => d.ok)) this.start(w); },
  poll(){ clearTimeout(this.pt); this.pt = setTimeout(async () => { await this.load(); if (['adsb','ais','zadig'].some(t => (this.st.tools[t]||'').startsWith('downloading')) || ((this.st.aprs || {}).tool || '').startsWith('downloading') || Object.values(this.st.all||{}).some(t => (t||'').startsWith('downloading'))) this.poll(); }, 1200); }
};
$('#sdrScan').onclick = () => SDRUI.load();
$('#sdrGetAll').onclick = async () => { try { await api('/api/sdr', {action:'installAll'}); SDRUI.poll(); } catch(e){ toast(e.message, true); } };
$('#zadClose').onclick = () => { $('#zadDlg').classList.remove('show'); SDRUI.load(); };


/* ---- hide objects by the station that sends them */
const OBJHIDE = new Set((() => { try { return JSON.parse(localStorage.getItem('dws.objHide')||'[]'); } catch(e){ return []; } })());
function objHideSet(call, hide){
  if (hide) OBJHIDE.add(call); else OBJHIDE.delete(call);
  try { localStorage.setItem('dws.objHide', JSON.stringify([...OBJHIDE])); } catch(e){ QUIET(e); }
  if (MAP.map) { MAP.map.closePopup(); MAP.redrawAll(); }
  objHideNote(); if ($('section[data-page="heard"]').classList.contains('on')) renderHeard();
}
function objCount(call){ let n = 0; for (const e of Object.values(MAP.ents)) if (e.obj && e.by === call) n++; return n; }
function objHideNote(){
  const n = OBJHIDE.size, el = $('#mapObjHide');
  el.style.display = n ? '' : 'none';
  el.innerHTML = n ? `Hidden from the map, with their objects: ${[...OBJHIDE].map(c => `<b>${esc(c)}</b> <a href="#" data-objshow="${esc(c)}">show</a>`).join(', ')}${n>1?' &nbsp;<a href="#" data-objshowall>Show all</a>':''}` : '';
}
document.addEventListener('click', e => {
  const h = e.target.closest('[data-objhide]'); if (h) { e.preventDefault(); objHideSet(h.dataset.objhide, true); toast('Hiding '+h.dataset.objhide+' and its objects on the map.'); return; }
  const s = e.target.closest('[data-objshow]'); if (s) { e.preventDefault(); objHideSet(s.dataset.objshow, false); return; }
  if (e.target.closest('[data-objshowall]')) { e.preventDefault(); OBJHIDE.clear(); objHideSet('', false); }
});
objHideNote();

/* ---- fade, then remove, stations and objects not heard for a while */
function staleSweep(){
  const mins = +$('#mapStale').value; if (!mins) { Object.values(MAP.ents).forEach(e => { if (e.stale) { e.stale = false; MAP.draw(e); } }); return; }
  const now = Date.now(), gone = now - mins*60000, fade = now - mins*30000;
  Object.values(MAP.ents).forEach(e => {
    if (e.ac || e.ship || e.aton || e.drone) return;
    if (e.last < gone) { MAP.unmark(e.key); const l = MAP.lines[e.key]; if (l) { l.remove(); delete MAP.lines[e.key]; } delete MAP.ents[e.key]; if (MAP.follow===e.key) MAP.setFollow(e.key); return; }
    const st = e.last < fade; if (st !== !!e.stale) { e.stale = st; MAP.draw(e); }
  });
}
setInterval(staleSweep, 60000);
// Re-check APRS objects against the aircraft and ships we hear directly: hide copies, bring them back when our own track drops.
setInterval(() => { try { Object.values(MAP.ents).forEach(e => { if (!e.obj) return; const h = !!MAP.directOf(e); if (h !== !!e._dup) { e._dup = h; MAP.draw(e); } }); } catch(err){ QUIET(err); } }, 5000);
$('#mapStale').onchange = () => { saveMapPrefs(); staleSweep(); };
$('#mapCluster').onchange = () => { saveMapPrefs(); MAP.makeCluster(); };

/* ---- bring back APRS-IS stations and objects saved by the host */
/* ---- stations heard on the radio before this window opened (the pop-out map, or after a restart) */
async function loadRfCache(){
  try {
    const mins = +$('#mapStale').value || 0;
    const r = await api('/api/rfcache?minutes='+(mins || 2880));
    (r.items||[]).forEach(it => { const ap = aprsParse(it.line); if (ap && ap.lat!=null) MAP.feed(ap, 'rf', {ts:it.ts}); });
  } catch(e){ QUIET(e); }
}
// A window opened while the TNC is already running (the pop-out map, or a reload) attaches to it,
// even when the moment it started is no longer in the recent-events history.
async function adoptRunningJobs(){
  try {
    const list = await api('/api/jobs');
    (list||[]).forEach(x => { if (x.tool !== 'direwolf' || x.calib || jobs[x.job]) return; const j = jobRec(x.job, 'direwolf'); j.cmd = x.cmd; j.ts = x.ts; startHooks.forEach(f => f(j)); });
  } catch(e){ QUIET(e); }
}
async function loadIsCache(){
  try {
    const mins = +$('#mapStale').value || 0;
    const r = await api('/api/iscache?minutes='+(mins || 2880));
    (r.items||[]).forEach(it => { const ap = aprsParse(it.line); if (ap && ap.lat!=null) MAP.feed(ap, 'is', {ts:it.ts}); });
  } catch(e){ QUIET(e); }
}


/* ---- sending to APRS-IS */
// An amateur callsign: a 1-2 character prefix, a digit, then a 1-4 letter suffix (any -SSID is ignored).
function hamCall(c){ c = String(c || '').trim().toUpperCase().split('-')[0]; return !/^(N0CALL|NOCALL|MYCALL)$/.test(c) && /^(?:[A-Z]{1,2}|[A-Z][0-9]|[0-9][A-Z])[0-9][A-Z]{1,4}$/.test(c); }
const ISTX = {
  st:null,
  ready(){ return !!(this.st && this.st.tx && this.st.verified && !this.st.licBlock); },
  bcnSpec(){
    const v = $('#isBcn').value, every = v === 'same' ? (+$('#bEvery').value || 10) : +v;
    return {every, mode:v, call:MY.call||'', lat:MY.lat, lon:MY.lon, sym:($('#bSym').value||'/-'), comment:($('#bComment').value||'').slice(0,43)};
  },
  // A beacon in Dire Wolf's file with sendto=IG only reaches APRS-IS when Dire Wolf is the TNC and is itself logged in
  // to APRS-IS (IGSERVER and IGLOGIN). Only then does CommsUnit hold its own internet beacon back; otherwise it offers to take it over.
  igNote(){
    const t = CF.text || '', el = $('#isIgNote');
    const m = /^\s*PBEACON\b.*sendto\s*=\s*IG.*$/mi.exec(t);
    const dw = !(typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss');
    const dwLogin = /^\s*IGSERVER\s+\S/mi.test(t) && /^\s*IGLOGIN\s+\S/mi.test(t);
    const real = !!m && dw && dwLogin;
    el.style.display = m ? '' : 'none';
    $('#isBcn').disabled = real;
    if (!m) { el.textContent = ''; return; }
    if ((this.st || {}).beaconByAprs) { $('#isBcn').disabled = false; el.textContent = 'Your beacon under APRS already goes to the internet (Send to: Internet or Both), so this one isn\'t sent as well.'; return; }
    if (real) { el.textContent = 'Dire Wolf\'s IGate already sends a beacon to APRS-IS (a beacon with "sendto=IG" in Configuration), so CommsUnit won\'t send a second one. Choose Off here, or remove that beacon.'; $('#isBcn').value = '0'; return; }
    const ev = /every\s*=\s*(\d+)/i.exec(m[0]), every = ev ? +ev[1] : 0;
    el.innerHTML = 'Your Dire Wolf settings have a beacon meant for APRS-IS ("sendto=IG"), but it never gets there: ' + (dw ? 'Dire Wolf isn\'t logged in to APRS-IS (CommsUnit runs the IGate itself).' : 'with a KISS TNC, Dire Wolf doesn\'t run.')
      + ' <button class="btn sm" type="button" id="isIgMove">Use CommsUnit\'s internet beacon instead</button>';
    $('#isIgMove').onclick = async () => {
      CF.text = CF.text.replace(m[0], '# Moved to CommsUnit\'s internet beacon: ' + m[0].trim());
      try { $('#cfText').value = CF.text; } catch(e){ QUIET(e); }
      try { await CF.saveFile(); } catch(e){ toast(e.message, true); return; }
      const opt = [...$('#isBcn').options].map(o => o.value).includes(String(every)) ? String(every) : every ? 'same' : '10';
      $('#isBcn').disabled = false; $('#isBcn').value = opt;
      if (this.st && this.st.tx) await this.save(); else toast('Moved. Tick Transmit to APRS-IS and Save to start the internet beacon.');
      this.igNote();
    };
  },
  show(){
    const s = this.st || {}, el = $('#isTxState');
    $('#isTx').checked = !!s.tx;
    const ham = hamCall(MY.call);
    $('#isGen').hidden = !ham; $('#isGenHint').textContent = ham ? 'For your own licensed callsign only (Station callsign in Configuration).' : 'A passcode can be made once your Station callsign is an amateur callsign.';
    el.className = 'state' + (s.tx && s.verified ? ' ok' : s.tx ? ' bad' : '');
    el.textContent = !s.tx ? 'Off. Nothing is sent to APRS-IS.' : s.licBlock ? 'Receiving only: ' + s.licBlock + '.' : s.verified ? 'Connected and verified with '+s.server+'. Ready to send.' + (s.lic ? ' ' + s.lic + '.' : '') : s.state === 'connected' ? 'Connected, but APRS-IS didn\'t accept the passcode for '+(MY.call||'your callsign')+'.' : 'Connecting to APRS-IS…';
    const al = s.also || {}, ae = $('#isAlsoState');
    if (document.activeElement !== $('#isAlsoCall') && !this.alsoEditing) $('#isAlsoCall').value = al.call || '';
    $('#isAlsoPass').placeholder = al.hasPass ? 'Saved' : '12345'; $('#isAlsoRemove').hidden = !al.call;
    ae.className = 'state' + (al.state === 'connected' ? ' ok' : al.state === 'error' || al.state === 'blocked' || al.state === 'nopass' ? ' bad' : '');
    ae.textContent = !al.call ? 'Objects go to APRS-IS only under your own call.'
      : al.state === 'nopass' ? 'APRS-IS needs ' + al.call + '\'s passcode before objects under it can go out there. By radio they go out fine.'
      : al.licBlock ? 'Not sending as ' + al.call + ': ' + al.licBlock + '.'
      : al.state === 'connected' ? 'Logged in as ' + al.call + '. Objects under ' + al.call + ' go to APRS-IS.' + (al.lic ? ' ' + al.lic + '.' : '')
      : al.state === 'error' ? al.detail + '.' : 'Ready: CommsUnit logs in as ' + al.call + ' when an object under it goes out.' + (al.lic ? ' ' + al.lic + '.' : '');
    if (document.activeElement !== $('#isBcn')) { const e = +s.beaconEvery || 0; const sameV = +$('#bEvery').value || 10; const cur = localStorage.getItem('dws.isBcnMode'); $('#isBcn').value = cur === 'same' && e ? 'same' : ['10','20','30','60'].includes(String(e)) ? String(e) : e ? 'same' : '0'; }
    this.igNote();
  },
  async load(){ try { this.st = await api('/api/istx'); this.show(); } catch(e){ QUIET(e); } },
  async save(){
    const pass = $('#isPass').value.trim();
    if ($('#isTx').checked && !pass && !(this.st && this.st.hasPass)) { $('#isTxState').className = 'state bad'; $('#isTxState').textContent = 'Enter your APRS-IS passcode, or press Generate from my callsign.'; return; }
    if ($('#isTx').checked && !MY.call) { $('#isTxState').className = 'state bad'; $('#isTxState').textContent = 'Set your callsign (MYCALL) in Configuration first.'; return; }
    if ($('#isTx').checked && !hamCall(MY.call)) { $('#isTxState').className = 'state bad'; $('#isTxState').textContent = 'Sending to APRS-IS needs an amateur callsign. ' + MY.call + ' isn\'t one.'; return; }
    if ($('#isTx').checked && MY.lat == null) { $('#isTxState').className = 'state bad'; $('#isTxState').textContent = 'Set your station\'s location under Beacon first.'; return; }
    try { localStorage.setItem('dws.isBcnMode', $('#isBcn').value); } catch(e){ QUIET(e); }
    const body = {tx:$('#isTx').checked, beacon:this.bcnSpec()}; if (pass) body.pass = pass;
    try { this.st = await api('/api/istx', body); $('#isPass').value = ''; $('#isPass').placeholder = this.st.hasPass ? 'Saved' : '12345'; await ISF.apply(); this.show(); setTimeout(() => this.load(), 3000); toast('Saved.'); }
    catch(e){ $('#isTxState').className = 'state bad'; $('#isTxState').textContent = e.message; }
  }
};
$('#isAlsoGen').onclick = () => { const c = $('#isAlsoCall').value.trim().toUpperCase().split('-')[0]; if (!c) { toast('Enter the club or group callsign first.', true); return; } if (!hamCall(c)) { toast(c + ' isn\'t an amateur callsign.', true); return; } $('#isAlsoPass').value = passcode(c); };
$('#isAlsoCall').addEventListener('input', () => { ISTX.alsoEditing = true; });
$('#isAlsoSave').onclick = async () => {
  const c = $('#isAlsoCall').value.trim().toUpperCase().split('-')[0], p = $('#isAlsoPass').value.trim();
  if (c && !hamCall(c)) { toast(c + ' isn\'t an amateur callsign.', true); return; }
  if (c && !p && !(ISTX.st && ISTX.st.also && ISTX.st.also.call === c && ISTX.st.also.hasPass)) { toast('Enter ' + c + '\'s passcode, or press Generate passcode.', true); return; }
  try { ISTX.st = await api('/api/istx', {alsoCall:c, alsoPass:p || (ISTX.st && ISTX.st.also && ISTX.st.also.call === c ? '__keep' : '')}); ISTX.alsoEditing = false; $('#isAlsoPass').value = ''; ISTX.show(); toast(c ? 'Saved. Checking ' + c + '\'s license and logging in…' : 'Removed.'); setTimeout(() => ISTX.load(), 4000); }
  catch(e){ toast(e.message, true); }
};
$('#isAlsoRemove').onclick = async () => { try { ISTX.st = await api('/api/istx', {alsoCall:'', alsoPass:''}); ISTX.alsoEditing = false; $('#isAlsoCall').value = ''; $('#isAlsoPass').value = ''; ISTX.show(); toast('Removed. Objects go to APRS-IS only under your own call.'); } catch(e){ toast(e.message, true); } };
$('#isTxSave').onclick = () => ISTX.save();
$('#isGen').onclick = async () => {
  if (!MY.call) { toast('Set your callsign (MYCALL) in Configuration first.', true); return; }
  if (!hamCall(MY.call)) { toast(MY.call + ' isn\'t an amateur callsign, so it has no passcode.', true); return; }
  try { const r = await api('/api/istx', {gen:MY.call}); $('#isPass').value = r.pass; toast('Passcode for '+MY.call.split('-')[0]+' filled in. Press Save to use it.'); } catch(e){ toast(e.message, true); }
};
$('#isBcnNow').onclick = async () => { try { await api('/api/istx', {beacon:ISTX.bcnSpec()}); await api('/api/istx', {beaconNow:true}); toast('Beacon sent to APRS-IS.'); } catch(e){ toast(e.message, true); } };

/* ---- APRS-IS feed (the host keeps a receive-only connection; lines arrive as events) */
const ISF = {
  state:'off', detail:'', count:0,
  want(){ return $('#mapSrc').value !== 'rf'; },
  conn(){ return !!(ISTX.st && ISTX.st.rxConn); },
  // the feed runs for an internet connection on the Connections page (receive only, sending, or the IGate)
  needed(conn){ return (conn !== undefined ? conn : this.conn()) || $('#isTx').checked || !!(ISTX.st && ISTX.st.igOn) || !!(typeof DG !== 'undefined' && DG.d && DG.d.igOn); },
  async apply(conn){
    if (!ISTX.st) await ISTX.load();
    if (!ISTX.st) return;   // the host isn't answering; don't change anything
    const on = this.needed(conn);
    if (on && MY.lat==null) { this.state = 'noloc'; if (this.want()) MAP.note(); return; }
    const body = {on, call:MY.call||'', lat:MY.lat||0, lon:MY.lon||0, km:0}; if (conn !== undefined) body.conn = conn;
    try { const r = await api('/api/aprsis', Object.assign(body, {km:(+$('#mapIsKm').value || (()=>{ try { return +JSON.parse(localStorage.getItem('dws.map')||'{}').km; } catch(e){ return 0; } })() || 48)})); if (ISTX.st) ISTX.st.rxConn = !!r.conn; } catch(e){ toast(e.message, true); }
    if (typeof CONN !== 'undefined') CONN.render(); MAP.note();
  },
  onLine(line, ts){
    this.count++;
    const ap = aprsParse(line); if (!ap) return;
    if (ap.info && ap.info[0] === ':' && ap.info[10] === ':') { try { MSG.onPacket({info:ap.info, src:ap.src, ts:ts||Date.now(), dir:'rx', viaIs:true}); } catch(e){ QUIET(e); } return; }
    if (ap.lat==null) return;
    MAP.feed(ap, 'is', {ts});
  },
  onStatus(ev){ this.state = ev.state; this.detail = ev.detail; if (ISTX.st) { ISTX.st.verified = !!ev.verified; ISTX.st.state = ev.state; ISTX.st.server = ev.detail; ISTX.st.lic = ev.lic || ''; ISTX.st.licBlock = ev.licBlock || ''; ISTX.show(); } if (typeof CONN !== 'undefined') CONN.render(); if (!MAP.placing) MAP.note(); },
  noteText(){
    if (!this.want()) return '';
    if (!this.needed()) return 'APRS-IS isn\'t set up. To see it on the map, add an Internet connection in Configuration, Connections.';
    return this.state==='connected' ? 'APRS-IS: receiving from server '+this.detail+'.' : this.state==='connecting' ? 'APRS-IS: connecting…' : this.state==='error' ? 'APRS-IS: '+this.detail+'. Trying again shortly.' : this.state==='noloc' ? 'APRS-IS needs your station\'s location. Set it under Beacon in Configuration.' : '';
  }
};

