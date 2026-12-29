/* ================================================ INTERNET STATUS */
/* ================================================ PRESENTATION MODE */
const DEMO = {
  playing:false, recording:false, radar:false, st:null, list:[],
  async load(){ try { const r = await api('/api/demo'); this.list = r.list || []; this.set(r.state); } catch(e){ QUIET(e); } },
  set(st){
    if (!st) return;
    const was = this.playing, wasRadar = this.radar;
    this.st = st; this.playing = !!st.playing; this.recording = !!st.recording; this.radar = !!(st.playing && st.radar);
    document.body.classList.toggle('demo', this.playing);
    if (!this.playing) document.body.classList.remove('demomsgs');
    $('#demoBar').hidden = !this.playing; NAVM.demo(!!APPSET.showDemo);
    this.sim = this.playing && !!st.sim; this.tod = this.sim ? st.tod || 'real' : 'real';
    if (this.playing) { $('#demoBarSpeed').value = String(st.speed || 1); $('#demoBarText').textContent = this.sim ? 'running the simulation. None of this traffic is real, and nothing is transmitted.' : 'replaying the recording from ' + this.when(st.name) + '. Nothing is transmitted.'; }
    $('#demoCapsBox').hidden = !this.sim; $('#demoNote').textContent = this.sim ? (st.simNote || '') : '';
    if (!this.sim && this.capEl) this.capEl.hidden = true;
    if (this.sim) { this.simView(); setTimeout(() => this.sim && this.simView(), 3000); }
    if (was && !this.playing) { toast('Demo Mode ended. Reloading to clear the replayed traffic.'); setTimeout(() => location.reload(), 900); return; }
    if (!was && this.playing) DRONES.clear();   // a real drone and its pilot don't belong in a presentation
    if (wasRadar !== this.radar) try { if (WX.live) { MAP.map.removeLayer(WX.live); WX.live = null; } WX.apply(); } catch(e){ QUIET(e); }
    this.render();
  },
  when(name){ const m = /^(\d{4})-(\d\d)-(\d\d)_(\d\d)(\d\d)/.exec(name||''); if (!m) return name||''; const d = new Date(+m[1], m[2]-1, +m[3], +m[4], +m[5]); return d.toLocaleDateString([], {month:'short', day:'numeric'}) + ', ' + d.toLocaleTimeString([], {hour:'numeric', minute:'2-digit'}); },
  dur(ms){ const s = Math.round((ms||0)/1000); return s >= 3600 ? Math.floor(s/3600)+' h '+Math.round(s%3600/60)+' min' : Math.floor(s/60)+' min '+String(s%60).padStart(2,'0')+' s'; },
  size(b){ return b > 1048576 ? (b/1048576).toFixed(1)+' MB' : Math.max(1, Math.round((b||0)/1024))+' KB'; },
  render(){
    const st = this.st || {};
    const rb = $('#demoRec'); rb.textContent = this.recording ? 'Stop recording' : 'Start recording'; rb.disabled = this.playing;
    $('#demoLen').disabled = $('#demoRadar').disabled = this.recording || this.playing;
    $('#demoRecState').className = 'state' + (this.recording ? ' ok' : '');
    $('#demoRecState').textContent = this.recording ? `Recording: ${this.dur(st.elapsed)} of ${st.minutes} min, ${(st.events||0).toLocaleString()} updates, ${this.size(st.bytes)}${st.radar ? ', ' + st.snaps + ' radar snapshot' + (st.snaps===1?'':'s') : ''}. It stops on its own at ${st.minutes} minutes.`
      : this.playing ? 'A recording is playing. Exit Demo Mode to record.' : '';
    $('#demoList').innerHTML = this.list.length ? this.list.map(r => `<tr><td>${esc(this.when(r.name))}</td><td>${this.dur(r.ms)}</td><td>${this.size(r.bytes)}</td><td>${r.radar ? 'Yes' : '—'}</td>
      <td style="text-align:right;white-space:nowrap">${this.playing && st.name === r.name ? '<span class="netst ok">Playing</span>' : `<button class="btn sm primary" data-demoplay="${esc(r.name)}" type="button"${this.recording?' disabled':''}>Play</button>`}
      <button class="btn sm" data-demodel="${esc(r.name)}" type="button" aria-label="Delete the recording from ${esc(this.when(r.name))}"${this.playing && st.name === r.name ? ' disabled' : ''}>Delete</button></td></tr>`).join('')
      : `<tr><td colspan="5" class="muted">No recordings yet. Record a few minutes above to try it.</td></tr>`;
  },
  // While the simulation runs, show its aircraft, ships and buoys (and at night every light) without changing your saved settings.
  caption(ev){
    if (!MAP.map) return;
    let el = this.capEl;
    if (!el || !el.isConnected) { el = this.capEl = document.createElement('div'); el.className = 'simcap'; el.setAttribute('aria-live', 'polite'); MAP.map.getContainer().appendChild(el); }
    el.innerHTML = `<b>Scene ${ev.scene} of ${ev.of} · ${esc(ev.title)}</b><span>${esc(ev.text)}</span>`;
    el.hidden = !$('#demoCaps').checked;
    const m = ev.focus && MAP.marks[ev.focus], me = m && m.getElement && m.getElement();
    if (me) { me.classList.remove('simfocus'); void me.offsetWidth; me.classList.add('simfocus'); setTimeout(() => me.classList.remove('simfocus'), 5000); }
  },
  simView(){
    ['#mapAc','#mapDrones','#mapPilots','#mapShips','#mapAton','#mapAtonFlash','#mapLights','#mapAcNav','#mapContrails','#mapNightLights'].forEach(id => { const el = $(id); if (el) el.checked = true; });
    if (this.tod === 'night') $('#mapNavLights').checked = true;
    try { MAP.applyView(); MAP.redrawAll(); if (!this.zoomed && MAP.map && MY.lat != null) { MAP.map.setView([MY.lat, MY.lon], 11); this.zoomed = true; } } catch(e){ QUIET(e); }
  },
  async act(body){ try { const r = await api('/api/demo', body); this.list = r.list || []; this.set(r.state); return true; } catch(e){ toast(e.message, true); return false; } }
};
$('#demoRec').onclick = () => DEMO.recording ? DEMO.act({action:'stop'}).then(ok => ok && toast('Recording saved.')) : DEMO.act({action:'record', minutes:+$('#demoLen').value, radar:$('#demoRadar').checked}).then(ok => ok && toast('Recording.'));
$('#demoList').addEventListener('click', async e => {
  const p = e.target.closest('[data-demoplay]'), d = e.target.closest('[data-demodel]');
  if (p) { if (await DEMO.act({action:'play', name:p.dataset.demoplay, speed:+$('#demoSpeed').value})) { toast('Demo Mode: replaying. Nothing will be transmitted.'); go('map'); } }
  if (d && await ASK.yes('Delete the recording from ' + DEMO.when(d.dataset.demodel) + '? This can\'t be undone.')) DEMO.act({action:'delete', name:d.dataset.demodel});
});
$('#simRun').onclick = async () => { if (await DEMO.act({action:'sim', speed:+$('#demoSpeed').value, tod:$('#simTod').value, emergency:$('#simEmerg').checked})) { toast('Demo Mode: simulation running. Nothing will be transmitted.'); go('map'); } };
$('#demoBarSpeed').onchange = () => DEMO.act({action:'speed', speed:+$('#demoBarSpeed').value});
try { const v = localStorage.getItem('dws.demoCaps'); if (v != null) $('#demoCaps').checked = v === '1'; } catch(e){ QUIET(e); }
$('#demoCaps').onchange = () => { try { localStorage.setItem('dws.demoCaps', $('#demoCaps').checked ? '1' : '0'); } catch(e){ QUIET(e); } if (DEMO.capEl) DEMO.capEl.hidden = !$('#demoCaps').checked; };
$('#demoBarExit').onclick = () => DEMO.act({action:'exit'});
$('#demoShowMsgs').onclick = () => document.body.classList.add('demomsgs');
setInterval(() => { if (DEMO.recording && $('section[data-page="demo"]').classList.contains('on')) DEMO.load(); }, 5000);
setTimeout(() => DEMO.load(), 1000);

const NET = {
  online:true, offline:false, st:null,
  set(on, off){
    this.online = on; if (off != null) this.offline = off;
    const c = $('#chipNet');
    c.className = 'chip netpill ' + (this.offline ? 'offline' : on ? 'ok' : 'warn');
    const vh = !on && !this.offline && this.viaHost;
    c.className = 'chip netpill ' + (this.offline ? 'offline' : on ? 'ok' : vh ? 'ok' : 'warn');
    c.querySelector('span').textContent = this.offline ? 'Offline (your choice)' : on ? 'Online' : vh ? 'Internet through ' + this.viaHost : 'No internet · using saved data';
    c.title = this.offline ? 'You chose to work offline. Click to go back online.' : on ? 'Internet: working. Click to work offline.' : 'The internet isn\'t reachable. Radio, maps you\'ve viewed and saved data still work. Click to work offline.';
    const sw = $('#offSwitch'); sw.setAttribute('aria-checked', this.offline ? 'true' : 'false'); $('#offCard').classList.toggle('on', this.offline);
    $('#offText').innerHTML = this.offline ? '<b style="color:var(--warn)">⚠ CommsUnit is offline because you chose it.</b> Nothing goes to or comes from the internet. Messages and objects set to go by internet wait here and go out when you turn this off.'
      : 'Turn this on and CommsUnit makes no internet connections until you turn it off. Your radio, your Pi\'s aircraft and ship feeds, and saved maps keep working. CommsUnit remembers this setting after a restart.';
    if ($('section[data-page="net"]').classList.contains('on')) this.render();
  },
  async load(){ try { this.st = await api('/api/net'); this.viaHost = this.st.viaHost || ''; this.set(this.st.online, this.st.offline); this.local(); this.render(); } catch(e){ QUIET(e); } },
  // The Local pill: green when every local source is delivering, amber when one is quiet, red when one can't be reached.
  local(){
    const rows = (this.st && this.st.local || []).filter(r => r.state !== 'unused' && r.key !== 'tnc'), c = $('#chipLocal');
    if (!rows.length) { c.hidden = true; return; }
    c.hidden = false;
    const bad = rows.filter(r => r.state === 'down'), quiet = rows.filter(r => r.state === 'quiet' || r.state === 'idle');
    const short = r => r.label.replace(/^Aircraft \(978\).*/, '978 feed').replace(/^Aircraft:.*/, 'aircraft feed').replace(/^Ships.*/, 'ship feed');
    c.className = 'chip netpill ' + (bad.length ? 'bad' : quiet.length ? 'warn' : 'ok');
    c.querySelector('span').textContent = bad.length ? 'Local: ' + short(bad[0]) + ' down' : quiet.length ? 'Local: ' + short(quiet[0]) + ' quiet' : 'Local';
    c.title = bad.length || quiet.length ? 'Local network: ' + [...bad, ...quiet].map(r => r.label + ' (' + (r.detail || r.state) + ')').join('; ') + '. Click for details.' : 'Local network: every local source is delivering. Click for details.';
  },
  render(){
    const st = this.st; if (!st) return;
    const word = {ok:'Working', idle:'Not used yet', down:'Not reachable', unused:'Off', paused:'Paused (offline)', quiet:'Quiet', copying:'Copying'}, ago = t => { if (!t) return '—'; const m = Math.round((Date.now()-t)/60000); return m < 1 ? 'just now' : m < 60 ? m+' min ago' : m < 2880 ? Math.round(m/60)+' h ago' : new Date(t).toLocaleDateString(); };
    const act = {aprsis:'Reconnect', radar:'Refresh', alerts:'Refresh', tiles:'Refresh', igate:'Reconnect', faa:'Check now', lightlist:'Check now'};
    const tip = {aprsis:'Disconnect and connect again', radar:'Get the latest radar now', alerts:'Get the latest warnings now', tiles:'Download the map again for the area in view', igate:'Restart Dire Wolf to reconnect its igate', faa:'Download the registry only if a newer one is out', lightlist:'Download the Light List only if a newer one is out'};
    const btn = (k, label, t, dis) => `<button class="btn sm" data-netact="${esc(k)}" title="${esc(dis ? 'Not available while offline' : t)}" aria-label="${esc(label)}"${dis ? ' disabled' : ''}>${esc(label.split(':')[0])}</button>`;
    $('#netSummary').style.display = st.offline ? 'none' : '';
    $('#netSummary').innerHTML = st.online ? '<b>Internet is working.</b> Everything below that uses it is available.' : `<b>The internet isn't reachable</b> (since ${new Date(st.since).toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'})}). CommsUnit keeps using saved data, and tries again on its own.`;
    $('#netRows').innerHTML = st.services.map(r => `<tr><td><b>${esc(r.label)}</b>${r.detail ? `<div class="small muted">${esc(r.detail)}</div>` : ''}</td><td><span class="netst ${r.state}">${word[r.state]||r.state}</span>${r.state==='down' && r.err ? `<div class="small muted">${esc(r.err)}</div>` : ''}</td><td class="small">${ago(r.ok)}</td><td class="small">${esc(r.saved||'')}</td>`
      + `<td style="text-align:right">${act[r.name] && r.state !== 'unused' ? btn(r.name, act[r.name] + ': ' + r.label, tip[r.name], st.offline) : ''}</td></tr>`).join('');
    $('#netLocal').innerHTML = (st.local||[]).map(r => `<tr><td><b>${esc(r.label)}</b></td><td><span class="netst ${r.state}${r.state==='down'?' bad':''}">${r.key==='tnc' ? (r.state==='ok'?'Running':'Stopped') : word[r.state]||r.state}</span></td><td class="small">${r.last ? ago(r.last) : '—'}</td><td class="small muted">${esc(r.detail||'')}</td>`
      + `<td style="text-align:right">${r.act && (r.state !== 'unused' || r.key === 'tnc') ? btn(r.act, (r.key==='tnc' ? (r.state==='ok'?'Restart':'Start') : 'Reconnect') + ': ' + r.label, r.key==='tnc' ? (r.state==='ok'?'Stop the TNC and start it again':'Start the TNC') : 'Disconnect and connect again', false) : ''}</td></tr>`).join('')
      || '<tr><td colspan="5" class="muted">No local sources set up.</td></tr>';
  },
  async act(k, b){
    if (b) b.disabled = true;
    try {
      const r = await api('/api/net', {act:k}); this.st = r; this.set(r.online, r.offline); this.local(); this.render(); toast(r.message + '.');
      if (k === 'radar' || k === 'alerts') setTimeout(() => { try { WX.stamp = -1; WX.refresh(); WX.alerts(); } catch(e){ QUIET(e); } }, 1500);
      if (k === 'tiles' && MAP.tiles) MAP.tiles.setUrl('/tile/{z}/{x}/{y}.png?t='+TOKEN+'&fresh='+Date.now());
      setTimeout(() => this.load(), 4000);
    } catch(e){ toast(e.message, true); if (b) b.disabled = false; }
  },
  // 3.74.0: everything that comes from the internet, with one click
  async all(){
    const b = $('#netAll'), out = $('#netAllOut'), done = [], bad = []; if (b.disabled) return;
    if (this.offline) { out.textContent = 'CommsUnit is working offline because you chose it. Turn that off first.'; return; }
    b.disabled = true; b.textContent = 'Updating…';
    const step = async (name, f) => { out.textContent = name + '…'; try { await f(); done.push(name); } catch(e){ bad.push(name + ' (' + e.message + ')'); } };
    try {
      await this.load(); const use = k => ((this.st || {}).services || []).some(r => r.name === k && r.state !== 'unused'), act = k => () => api('/api/net', {act:k});
      if (use('radar') || use('alerts')) await step('Weather', act('radar'));
      if (use('tiles')) await step('Map', async () => { await act('tiles')(); if (MAP.tiles) MAP.tiles.setUrl('/tile/{z}/{x}/{y}.png?t=' + TOKEN + '&fresh=' + Date.now()); });
      if (use('faa')) await step('Aircraft registry', act('faa'));
      if (use('lightlist')) await step('Light List', act('lightlist'));
      if (WLM.st && !WLM.st.remote && (WLM.st.hasPassword || WLM.st.pat) && !WLM.st.ownPat) await step('Pat, for Winlink', async () => { WLM.st = await api('/api/winlink', {action:'updatePat'}); WLM.renderStat(); });
      if (WLM.st && WLM.st.pat && !WLM.st.remote) await step('Winlink gateways', async () => { const r = await WLM.call('gateways', {refresh:true}); if (r.error) throw new Error(r.error); });
      await step('CommsUnit version', async () => { UPD.st = await api('/api/update', {action:'check'}); UPD.render(); if (UPD.st.error) throw new Error(UPD.st.error); });
      setTimeout(() => { try { WX.stamp = -1; WX.refresh(); WX.alerts(); } catch(e){ QUIET(e); } }, 1500);
      const say = l => l.length < 2 ? l.join('') : l.slice(0, -1).join(', ') + ' and ' + l[l.length - 1];
      out.textContent = (done.length ? 'Asked for the newest at ' + T24.at(new Date()) + ': ' + say(done) + '. Large ones finish in the background.' : '') + (bad.length ? ' Didn\'t work: ' + bad.join('; ') + '.' : '') + (UPD.st && UPD.st.available ? ' CommsUnit ' + UPD.st.available + ' is ready to install.' : '');
    } finally { b.disabled = false; b.textContent = 'Update everything'; setTimeout(() => this.load(), 4000); }
  },
  // Going offline asks first when it would restart Dire Wolf (its igate), and always from the top-bar pill.
  async toggle(fromPill){
    const off = !this.offline;
    if (off) {
      if (!this.st) await this.load();
      const igate = this.st && this.st.igate && this.st.tnc;
      if (igate || fromPill) {
        $('#offDlgP').textContent = 'CommsUnit will disconnect from APRS-IS and stop all internet use.' + (igate ? ' Dire Wolf is running with its igate on, so it restarts for a few seconds without it.' : '') + ' Your radio keeps working.';
        $('#offDlgP2').textContent = igate ? 'Turning Offline back off restores the igate the same way.' : 'Turn it back on from this pill or the Network page.';
        const dlg = $('#offDlg'); dlg.showModal();
        const ok = await new Promise(res => { $('#offDlgYes').onclick = () => { dlg.close(); res(true); }; $('#offDlgNo').onclick = () => { dlg.close(); res(false); }; dlg.oncancel = () => res(false); });
        if (!ok) return;
      }
    }
    try { const r = await api('/api/net', {offline:off}); this.st = r; this.set(r.online, r.offline); this.local(); this.render(); toast(off ? 'Working offline.' : 'Back online.'); }
    catch(e){ toast(e.message, true); }
  }
};
setInterval(() => NET.load(), 15e3); setTimeout(() => NET.load(), 1500);
$('#chipNet').onclick = () => NET.toggle(true);
$('#chipLocal').onclick = () => go('net');
$('#offSwitch').onclick = () => NET.toggle(false);
document.addEventListener('click', e => { const b = e.target.closest('[data-netact]'); if (b) NET.act(b.dataset.netact, b); });

/* ================================================ CONNECTIONS */
// APRS keeps its own radio (the panels below). Data radios are kept by the host ("connections" setting); packet on a data
// radio is another Dire Wolf channel, written as a marked section at the end of direwolf.conf.
/* ---- 3.39: radio profiles for the guided connection flow. Each radio lists the interfaces it can use, how it shows up in
   Windows, how CommsUnit tunes it, and what to set on the radio. Older connections keep their radio ids (the RADIOS list). */
const IFX = {
  'usb':          {name:'The radio\'s own USB port', desc:'One USB cable: the radio\'s sound card, push to talk and tuning.', iface:'direct', ptt:'cat', audio:true, port:true},
  'digirig-cat':  {name:'Digirig with a CAT cable', desc:'The Digirig\'s sound card; push to talk and tuning by CAT over its serial port.', iface:'sound', ptt:'cat', audio:true, port:true, digirig:true},
  'digirig':      {name:'Digirig', desc:'Sound, and push to talk on the Digirig\'s serial port (RTS). CommsUnit can\'t tune the radio.', iface:'sound', ptt:'rts', audio:true, port:true, digirig:true},
  'signalink':    {name:'SignaLink USB', desc:'Keys the radio by itself when it hears sound. CommsUnit can\'t tune the radio.', iface:'sound', ptt:'vox', audio:true, signalink:true},
  'serial':       {name:'Sound card and a serial PTT cable', desc:'Any sound card, and RTS on a COM port for push to talk.', iface:'sound', ptt:'rts', audio:true, port:true},
  'vox':          {name:'Sound card, radio on VOX', desc:'Any sound card; the radio keys itself on the sound.', iface:'sound', ptt:'vox', audio:true},
  'tnc-usb':      {name:'The radio\'s built-in TNC, over USB', desc:'Packet only: the radio does the modem. No sound card needed.', iface:'tnc', tnc:'usb'},
  'tnc-bt':       {name:'The radio\'s built-in TNC, over Bluetooth', desc:'Packet only, no cable: the radio does the modem.', iface:'tnc', tnc:'bt'},
  'mobilinkd-bt': {name:'Mobilinkd TNC4, over Bluetooth', desc:'Packet only: the TNC4 does the modem, cabled to the radio\'s mic or data jack.', iface:'tnc', tnc:'bt', mobilinkd:true},
  'mobilinkd-usb':{name:'Mobilinkd TNC4, over USB', desc:'Packet only: the TNC4 does the modem, on a USB-C cable to this computer.', iface:'tnc', tnc:'usb', mobilinkd:true},
  'tnc-other':    {name:'Another KISS TNC (TinyTrak, Kantronics, TNC-Pi…)', desc:'Packet only: a hardware TNC on a COM port, USB or Bluetooth.', iface:'tnc', tnc:'any'},
  // APRS only (Dire Wolf keys these with the sound chip's GPIO pin)
  'aioc':         {name:'AIOC (All-In-One Cable)', desc:'Sound, and push to talk on the cable\'s GPIO pin.', iface:'sound', ptt:'cm108', audio:true, aprsOnly:true, aRe:/AllInOneCable|All-In-One|AIOC/i},
  'dra':          {name:'Masters Communications DRA', desc:'Sound, and push to talk on the board\'s GPIO pin.', iface:'sound', ptt:'cm108', audio:true, aprsOnly:true, aRe:/USB PnP Sound|USB Audio Device|C-Media/i},
  'cm108':        {name:'USB sound adapter with a PTT pin (CM108/CM119)', desc:'Sound, and push to talk on the adapter\'s GPIO pin.', iface:'sound', ptt:'cm108', audio:true, aprsOnly:true, aRe:/USB PnP Sound|USB Audio Device|C-Media/i},
  'scu17':        {name:'Yaesu SCU-17', desc:'Sound, and push to talk on its Standard COM port (RTS).', iface:'sound', ptt:'rts', audio:true, port:true, aRe:/USB Audio CODEC/i, pRe:/Standard COM/i}
};
const IFX_STEPS = {
  'digirig': ['Use the Digirig cable made for your radio.', 'CommsUnit keys the radio with RTS on the Digirig\'s serial port.'],
  'digirig-cat': ['Use the Digirig CAT cable made for your radio: it carries sound, push to talk and tuning.'],
  'signalink': ['Use the SignaLink jumper module or cable for your radio.', 'Set the SignaLink\'s DLY knob fairly low (about 9 o\'clock).', 'Set its TX knob near the middle to start; the receive and transmit levels can be adjusted after.'],
  'serial': ['Most serial PTT cables use RTS. If yours uses DTR, change it under Change by hand on the next step.'],
  'vox': ['Turn on VOX on the radio or the interface, with the shortest delay.'],
  'tnc-other': ['Put the TNC in KISS mode (a TinyTrak4: <b>AMODE KISS</b>). Some TNCs need commands to switch; those go under the APRS TNC\'s Start-up commands.'],
  'aioc': ['Turn VOX off on the radio.', 'Dire Wolf keys the radio with the AIOC\'s GPIO pin, so no COM port is needed.'],
  'dra': ['Dire Wolf keys the radio with the board\'s GPIO pin, so no COM port is needed.'],
  'cm108': ['Dire Wolf keys the radio with the adapter\'s GPIO pin (pin 3 unless you change it by hand).'],
  'scu17': ['Install Yaesu\'s SCU-17 driver first.', 'Push to talk uses the Standard COM port; the Enhanced one is for CAT.'],
  'mobilinkd-bt': ['Charge the TNC4 and turn it on.', 'Pair it with this computer: <b>Settings › Bluetooth &amp; devices › Add device</b> in Windows. It shows as <b>Mobilinkd TNC4</b>.', 'Connect it to the radio with the Mobilinkd cable for that radio. Leave the radio\'s squelch open.'],
  'mobilinkd-usb': ['Turn the TNC4 on, and connect it to this computer with a USB-C data cable (not a charge-only one).', 'Connect it to the radio with the Mobilinkd cable for that radio. Leave the radio\'s squelch open.']
};
const D7X_KISS = (n, via) => [
  `<b>Menu 983</b> (KISS interface): <b>${via === 'bt' ? 'Bluetooth' : 'USB'}</b>.`,
  via === 'bt' ? `<b>Menu 930</b> (Bluetooth): <b>On</b>. Pair the ${n} with this computer: <b>Menu 934</b> (Pairing Mode) on the radio, and <b>Settings › Bluetooth &amp; devices › Add device</b> in Windows.` : `Install Kenwood's virtual COM port driver for the ${n} before plugging it in, then connect the USB-C cable.`,
  '<b>Menu 505</b> (Data Speed): <b>1200</b> for most gateways and nodes. <b>Menu 506</b> (Data Band): <b>A</b>.',
  'Put <b>band A</b> in <b>VFO mode</b>, not a memory channel, so CommsUnit can tune it.',
  'Turn on KISS: press <b>[F] [5]</b> twice (the first press is APRS, the second KISS). The display shows <b>KISS12</b> (1200 baud); <b>KISS96</b> means Menu 505 is on 9600.'
];
const PROFILES = [
  // VHF/UHF radios
  {id:'d578', name:'AnyTone AT-D578UV (Plus, Pro, III)', short:'D578', type:'mobile', vhf:true, cat:{proto:'anytone'}, ifaces:['digirig-cat', 'digirig', 'signalink', 'mobilinkd-bt', 'mobilinkd-usb', 'serial'], rec:'digirig-cat',
    steps:{'digirig-cat':['Use the Digirig <b>AT-D578 cable with CAT</b>, and set the Digirig\'s jumpers for <b>logic levels</b> (the cable\'s instructions show how).',
      'On the radio: <b>Menu › Settings › Radio Set › Speaker Mode › Mic Spk</b>. Receive sound goes to the Digirig only in this mode.',
      '<b>Menu › Settings › Radio Set › Ana Sq Level › An SQ OFF</b>. This keeps the squelch open, so the start of each packet isn\'t cut off.',
      '<b>Menu › Settings › Radio Set › Hand Type › Uart-Det</b> (the default). If there\'s no sound, also check <b>Mic Spk Set</b>: it should be on channel <b>A</b>. Menu numbers differ between firmware versions, so go by the names.', 'Use side <b>A</b> in <b>VFO mode</b>, on <b>analog FM</b>, <b>simplex</b> (no repeater shift).', 'Turn the radio\'s own APRS off on that side.'],
           '*':['Use an analog FM channel or VFO, and turn the radio\'s own APRS off on that side.']}},
  {id:'d878', name:'AnyTone AT-D878UV', short:'878', type:'ht', vhf:true, ifaces:['digirig', 'mobilinkd-usb', 'mobilinkd-bt', 'signalink', 'vox'], rec:'digirig',
    steps:{'*':['<b class="warnstep">Set the radio\'s volume to only 1 bar.</b> This radio is very loud into an interface.',
      '<b class="warnstep">Turn the squelch off:</b> <b>Menu › Settings › Radio Set › AnaSqLevel › Off</b> (or 0). Menu names differ a little between firmware versions.',
      'Use an <b>analog FM</b>, <b>simplex</b> channel or VFO, with no tone.', 'Turn <b>VOX</b> off, and turn the radio\'s own <b>APRS</b> off.', 'The cable is the two-pin kind made for Baofeng and Kenwood handhelds.']}},
  {id:'thd75', name:'Kenwood TH-D75', short:'TH-D75', type:'ht', vhf:true, bt:/TH-?D75/i, usbVid:'2166', usbName:/TH-?D75|JVC|KENWOOD/i, ifaces:['tnc-usb', 'tnc-bt', 'digirig', 'mobilinkd-bt'], rec:'tnc-usb', tune:'thd75',
    steps:{'tnc-usb':D7X_KISS('TH-D75', 'usb').concat(['Optional: turn on Bluetooth too (<b>Menu 930</b>) and pair the radio, so CommsUnit can tune it over Bluetooth while KISS uses the cable.']), 'tnc-bt':D7X_KISS('TH-D75', 'bt').concat(['Optional: connect the USB-C cable too, so CommsUnit can tune the radio over USB while KISS uses Bluetooth.'])},
    quirks:['Over Bluetooth the radio can miss the first command after a quiet spell; CommsUnit wakes it and tries again.']},
  {id:'thd74', name:'Kenwood TH-D74', short:'TH-D74', type:'ht', vhf:true, bt:/TH-?D74/i, usbVid:'2166', usbName:/TH-?D74|JVC|KENWOOD/i, ifaces:['tnc-usb', 'tnc-bt', 'digirig', 'mobilinkd-bt'], rec:'tnc-usb', tune:'thd75',
    steps:{'tnc-usb':D7X_KISS('TH-D74', 'usb'), 'tnc-bt':D7X_KISS('TH-D74', 'bt')}},
  {id:'uvpro', name:'BTECH UV-PRO', short:'UV-PRO', type:'ht', vhf:true, bt:/UV-?PRO|UV Pro/i, ifaces:['tnc-bt'], rec:'tnc-bt',
    steps:{'tnc-bt':['Pair the radio with this computer: <b>Settings › Bluetooth &amp; devices › Add device</b> in Windows. It shows as <b>UV-PRO</b>.', 'Turn on the radio\'s <b>KISS TNC</b> (in the radio\'s settings, or in the BTECH app).', 'Close the BTECH app on your phone while CommsUnit uses the radio: the app\'s Bluetooth connection and the COM port can\'t both be used.', 'Tune the radio to the frequency yourself: CommsUnit can\'t tune the UV-PRO yet.']},
    quirks:['Windows gives the UV-PRO two Bluetooth COM ports; CommsUnit uses the outgoing one.']},
  {id:'vrn76', name:'VGC VR-N76', short:'VR-N76', type:'ht', vhf:true, bt:/VR-?N76/i, ifaces:['tnc-bt'], rec:'tnc-bt',
    steps:{'tnc-bt':['Pair the radio with this computer in Windows\' Bluetooth settings.', 'Turn on the radio\'s <b>KISS TNC</b> (in its settings or the VGC app), and close the app.', 'Tune the radio to the frequency yourself.']}},
  {id:'vrn7500', name:'VGC VR-N7500', short:'VR-N7500', type:'mobile', vhf:true, bt:/VR-?N7500/i, ifaces:['tnc-bt'], rec:'tnc-bt',
    steps:{'tnc-bt':['Pair the radio with this computer in Windows\' Bluetooth settings.', 'Turn on the radio\'s <b>KISS TNC</b> (in its settings or the VGC app), and close the app.', 'Tune the radio to the frequency yourself.']}},
  {id:'tmv71', name:'Kenwood TM-V71 / TM-D710', short:'TM-V71', type:'mobile', vhf:true, ifaces:['digirig', 'signalink', 'mobilinkd-bt', 'mobilinkd-usb'], rec:'digirig',
    steps:{'*':['Connect the interface to the radio\'s 6-pin <b>DATA</b> jack.', 'In the radio\'s menu set the <b>data band</b> to the side you use and the <b>data speed</b> to <b>1200</b>.']}, quirks:['The TM-D710\'s own TNC isn\'t used for Winlink or Packet connections; use its DATA jack.']},
  {id:'ftm', name:'Yaesu FTM-400 / FTM-500 / FTM-300 / FTM-6000', short:'Yaesu FTM', type:'mobile', vhf:true, ifaces:['digirig', 'signalink', 'mobilinkd-bt', 'mobilinkd-usb'], rec:'digirig',
    steps:{'*':['Connect the interface to the radio\'s <b>DATA</b> jack.', 'In the radio\'s DATA settings, set the data speed to <b>1200</b> and the data band to the side you use.']}},
  {id:'mobile', name:'Other mobile with a 6-pin data jack', short:'Mobile', type:'mobile', vhf:true, ifaces:['digirig', 'signalink', 'mobilinkd-bt', 'mobilinkd-usb', 'serial', 'vox'], rec:'digirig',
    steps:{'*':['Connect the interface to the radio\'s 6-pin mini-DIN <b>DATA</b> jack with a 1200 baud cable.']}},
  {id:'ht', name:'Other handheld (Baofeng, BTECH, Yaesu FT-60R and others)', short:'Handheld', type:'ht', vhf:true, ifaces:['digirig', 'mobilinkd-bt', 'mobilinkd-usb', 'signalink', 'vox'], rec:'digirig',
    steps:{'*':['Handhelds connect through the speaker/mic plug: use the cable made for your radio.', 'Turn VOX off on the radio (unless you chose VOX), and leave the squelch open.']}},
  // HF and all-band radios
  {id:'ic7300', name:'Icom IC-7300 (original)', short:'IC-7300', type:'hf', hf:true, vhf:true, cat:{proto:'icom', civ:'94', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ic7300mk2', name:'Icom IC-7300MK2', short:'IC-7300MK2', type:'hf', hf:true, vhf:true, cat:{proto:'icom', civ:'B6', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ic705', name:'Icom IC-705', short:'IC-705', type:'hf', hf:true, vhf:true, cat:{proto:'icom', civ:'A4', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ic9700', name:'Icom IC-9700', short:'IC-9700', type:'base', vhf:true, cat:{proto:'icom', civ:'A2', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ic7100', name:'Icom IC-7100', short:'IC-7100', type:'hf', hf:true, vhf:true, cat:{proto:'icom', civ:'88', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ic7610', name:'Icom IC-7610 / IC-7851', short:'IC-7610', type:'hf', hf:true, cat:{proto:'icom', civ:'98', baud:'19200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb'},
  {id:'ft991', name:'Yaesu FT-991 / FT-991A', short:'FT-991A', type:'hf', hf:true, vhf:true, cat:{proto:'yaesu', baud:'4800', port:/Enhanced/i}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb',
    steps:{'usb':['Install Yaesu\'s virtual COM port driver before plugging the radio in.', '<b>Menu 031</b> (CAT RATE): <b>4800</b> (the default; CommsUnit uses the same).', '<b>Menu 072</b> (DATA PORT SELECT): <b>USB</b>.', 'Operate in <b>DATA-FM</b> for VHF/UHF packet and VARA FM, or <b>DATA-USB</b> on HF.', 'CommsUnit uses the <b>Enhanced</b> COM port for tuning and push to talk.']}},
  {id:'ftdx', name:'Yaesu FTDX10 / FTDX101 / FT-710', short:'Yaesu FTDX', type:'hf', hf:true, cat:{proto:'yaesu', baud:'4800', port:/Enhanced/i}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb',
    steps:{'usb':['Install Yaesu\'s virtual COM port driver before plugging the radio in.', 'In the radio\'s CAT settings, set <b>CAT RATE</b> to <b>4800</b> (CommsUnit\'s setting; change either to match).', 'Set the data input to <b>USB</b> in the radio\'s data settings (the menu names vary by model, so check the manual).', 'Operate in a <b>DATA</b> mode. CommsUnit uses the <b>Enhanced</b> COM port.']}},
  {id:'ft891', name:'Yaesu FT-891', short:'FT-891', type:'hf', hf:true, vhf:false, cat:{proto:'yaesu', baud:'4800'}, ifaces:['digirig-cat', 'digirig', 'signalink'], rec:'digirig-cat',
    steps:{'digirig-cat':['Use the Digirig cable for the FT-891: audio on the DATA jack, CAT on the CAT jack.', '<b>Menu 05-06</b> (CAT RATE): <b>4800</b> (the default; CommsUnit uses the same).', 'Operate in <b>DATA-U</b> on HF.']}},
  {id:'ts590', name:'Kenwood TS-590S / TS-590SG', short:'TS-590', type:'hf', hf:true, cat:{proto:'kenwood', baud:'115200'}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb',
    steps:{'usb':['Install Kenwood\'s virtual COM port driver (Silicon Labs CP210x) before plugging the radio in.', 'In the radio\'s menu, set the <b>USB baud rate</b> to <b>115200</b> to match CommsUnit, or change CommsUnit\'s CAT speed under Change by hand.', 'Set the data audio input to <b>USB</b>, and operate in a <b>DATA</b> mode.']}},
  {id:'ts890', name:'Kenwood TS-890S / TS-990S', short:'TS-890', type:'hf', hf:true, cat:{proto:'kenwood', baud:'115200', port:/Standard/i}, ifaces:['usb', 'digirig', 'signalink'], rec:'usb',
    steps:{'usb':['Install Kenwood\'s virtual COM port driver before plugging the radio in.', 'CommsUnit tunes and keys the radio on the <b>Virtual Standard COM</b> port.', 'Set the data audio source to <b>USB</b>.']}},
  {id:'elecraft', name:'Elecraft K3 / KX3 / KX2', short:'Elecraft', type:'hf', hf:true, ifaces:['digirig', 'signalink'], rec:'signalink',
    steps:{'*':['Connect the interface to the radio\'s audio and PTT jacks with the Elecraft cable for your interface.']}},
  {id:'other', name:'Other radio', short:'Radio', type:'other', hf:true, vhf:true, ifaces:['digirig', 'signalink', 'serial', 'vox', 'mobilinkd-bt', 'mobilinkd-usb'], rec:'digirig'}
];
PROFILES.forEach(p => { const r = RADIOS.find(x => x.id === p.id); if (r && r.usb && !(p.steps && p.steps.usb)) { p.steps = Object.assign({}, p.steps, {usb:r.usb.steps.concat(p.cat && p.cat.proto === 'icom' ? ['CommsUnit tunes and keys the radio over CI-V (address <b>' + p.cat.civ + '</b>) on the same USB cable. Leave <b>CI-V USB Port</b> at <b>Unlink from [REMOTE]</b> and <b>CI-V USB Baud Rate</b> at <b>Auto</b>.'] : [])}); } if (r && r.usb) p.usb = r.usb; });
const PROFILE = id => PROFILES.find(p => p.id === id) || null;
const radioName = id => { const p = PROFILE(id); if (p) return p.name; const r = RADIOS.find(x => x.id === id); return r ? r.name : ''; };

// 3.41.4: a map tile that didn't load is asked for again (twice, a few seconds apart) rather than left blank.
function tileRetry(layer){ layer.on('tileerror', e => { const t = e.tile, n = +(t.dataset.retry || 0); if (n >= 2) return; t.dataset.retry = n + 1; setTimeout(() => { t.src = t.src.replace(/[&?]r=\d+$/, '') + (t.src.includes('?') ? '&' : '?') + 'r=' + (n + 1); }, 2000 * (n + 1)); }); return layer; }

$('#netAll').onclick = () => NET.all();
