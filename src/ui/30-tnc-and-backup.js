/* ================================================ GPS */
const GPSW = [];
function gpsSources(){
  return [['windows', 'Windows location (built-in GPS or Wi-Fi)']].concat(DEV.ports.map(p => [p.port, 'GPS on '+p.port+(p.desc && p.desc!==p.port ? ': '+p.desc.replace(/\s*\((COM\d+)\)\s*$/,'') : '')]));
}
function fmtFix(r){
  const bits = [];
  if (r.sats > 0) bits.push(r.sats+' satellites');
  if (r.accuracy != null) bits.push('within about '+(UNITS==='km' ? r.accuracy+' m' : Math.round(r.accuracy*3.28)+' ft'));
  if (r.alt != null) bits.push('elevation '+(UNITS==='km' ? r.alt+' m' : Math.round(r.alt*3.28)+' ft'));
  return r.source + ': ' + r.lat.toFixed(5) + ', ' + r.lon.toFixed(5) + (bits.length ? ' (' + bits.join(', ') + ')' : '');
}
async function readGps(source, baud, stateEl){
  stateEl.className = 'state'; stateEl.textContent = source==='windows' ? 'Asking Windows for your position (up to 20 seconds)…' : 'Listening to '+source+' for a GPS fix (up to 15 seconds)…';
  try {
    const r = await api('/api/gps?source='+encodeURIComponent(source)+'&baud='+(baud||0));
    stateEl.className = 'state ok'; stateEl.textContent = 'Got it. ' + fmtFix(r);
    return r;
  } catch(e){ stateEl.className = 'state bad'; stateEl.textContent = e.message; return null; }
}
// A "Read from GPS" control: pick Windows location or a COM port, then fill in a position.
function gpsWidget(el, onFix){
  el.innerHTML = `<div class="row"><span class="small muted">Or read it from a GPS:</span><select class="gSrc" aria-label="GPS source"></select><select class="gBaud" aria-label="GPS speed"><option value="">Auto speed</option><option>4800</option><option>9600</option><option>38400</option><option>115200</option></select><button class="btn sm">Read position</button></div><div class="state" style="margin-top:6px"></div>`;
  const src = el.querySelector('.gSrc'), bd = el.querySelector('.gBaud'), st = el.querySelector('.state');
  // 3.96.0: the GPSes CommsUnit already reads come first (bug: only Windows and the COM ports were listed)
  const baud = () => { bd.style.display = /^COM|^\/dev|^file:/i.test(src.value) ? '' : 'none'; };
  let drawn = '';
  const fill = () => {
    const have = typeof GPSF !== 'undefined' && GPSF.d ? GPSF.known() : [], own = have.some(o => !o[0]) ? GPSF.d.cfg.com : '';
    const l = have.map(o => ['gps:' + o[0], o[1]]).concat(gpsSources().filter(o => !own || o[0] !== own)), sig = JSON.stringify(l); if (sig === drawn || src === document.activeElement && drawn) return;
    let last = ''; try { last = localStorage.getItem('dws.gpsSrc') || ''; } catch(e){ QUIET(e); }
    drawn = sig; src.innerHTML = l.map(o => `<option value="${esc(o[0])}">${esc(o[1])}</option>`).join('');
    src.value = l.some(o => o[0] === last) ? last : l[0][0]; baud();
  };
  src.onchange = e => { e.stopPropagation(); baud(); try { localStorage.setItem('dws.gpsSrc', src.value); } catch(x){ QUIET(x); } };
  bd.onchange = e => e.stopPropagation();
  el.querySelector('button').onclick = async e => {
    e.preventDefault(); const b = e.currentTarget; b.disabled = true;
    let r;
    if (src.value.startsWith('gps:')) {
      await GPSF.load(); r = GPSF.spot(src.value.slice(4)); st.className = r ? 'state ok' : 'state bad';
      st.textContent = r ? 'Got it. ' + fmtFix(r) + (r.away ? '. That\'s where that GPS is: right only if this computer is there too.' : '') : 'That GPS has no fix right now. Try again when it does.';
    } else r = await readGps(src.value, bd.value, st);
    b.disabled = false; if (r) onFix(r.lat, r.lon, r);
  };
  fill(); GPSW.push(fill); return () => { st.className = 'state'; st.textContent = ''; };
}
function refreshGps(){ GPSW.forEach(f => f()); fillGpsPort(); }

// What was read is only said while the boxes still hold it: it stayed after another place was picked, and looked wrong (3.96.0)
const GPSREAD = gpsWidget($('#bGps'), (la, lo) => {
  $('#bLat').value = la.toFixed(5); $('#bLon').value = lo.toFixed(5);
  formToText(); CF.text = setLocationTag(CF.text, la, lo); $('#cfText').value = CF.text; cfDirty();
});
['bLat', 'bLon'].forEach(i => $('#' + i).addEventListener('input', () => GPSREAD()));
gpsWidget($('#wGps'), (la, lo) => { $('#wLat').value = la.toFixed(5); $('#wLon').value = lo.toFixed(5); });
gpsWidget($('#llGps'), (la, lo) => { $('#llLat').value = la.toFixed(5); $('#llLon').value = lo.toFixed(5); $('#llRun').click(); });

// Live GPS for a mobile station: Dire Wolf reads the receiver (GPSNMEA) and sends tracker beacons (TBEACON).
// KISS TNC on a COM port, in place of Dire Wolf
const KTNC = {
  cfg:null,
  async load(){ try { this.cfg = await api('/api/kisstnc'); } catch(e){ return; } this.show(); },
  // 3.34: a KISS TNC decodes in the radio, so there's no receive audio for CommsUnit to measure
  meter(){ RAD.soon(); },
  show(){ this.meter();
    const c = this.cfg; if (!c) return;
    $$('[name=tncType]').forEach(r => r.checked = r.value === c.type);
    $('#kissBaud').value = String(c.baud); $('#kissTcp').value = c.tcp; $('#kissRemote').checked = !!c.remote;
    $('#kissTxDelay').value = c.kissTxDelay || ''; $('#kissTxTail').value = c.kissTxTail || ''; $('#kissPersist').value = c.kissPersist || ''; $('#kissSlot').value = c.kissSlot || '';
    $('#kissParams').checked = c.kissParams !== 'false'; $('#kissInit').value = c.kissInit || '';
    $('#kissCom').dataset.value = c.com; $('#kissCatPort').dataset.value = c.kissCatPort || ''; this.fillPorts(); this.vis();
    try { CONN.render(); } catch(e){ QUIET(e); }
  },
  vis(){
    const k = ($$('[name=tncType]').find(r => r.checked) || {}).value === 'kiss';
    $('#kissBox').style.display = k ? '' : 'none';
    // Digipeater and Internet gateway aren't in this list: CommsUnit runs both itself, with a KISS TNC too
    $$('#cfForm .panel').forEach(p => { const t = (p.querySelector('h2')||{}).textContent || ''; if (/^(Radio and interface|USB sound adapters|Sound card|Push to talk|Transmit level calibration)/.test(t.trim())) p.classList.toggle('dimmed', k); });
    $('#kissState').textContent = this.cfg ? (this.cfg.type === 'kiss' ? 'Using the KISS TNC on ' + this.cfg.com + '.' : 'Using Dire Wolf.') : '';
  },
  fillPorts(){
    { const t = $('#kissCatPort'), cv = t ? t.dataset.value || '' : ''; if (t) { t.innerHTML = '<option value="">None (CommsUnit can\'t tune this radio)</option>' + DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.port + (p.desc && p.desc !== p.port ? ': ' + p.desc.replace(/\s*\((COM\d+)\)\s*$/, '') : ''))}</option>`).join('') + (cv && !DEV.ports.some(p => p.port === cv) ? `<option value="${esc(cv)}">${esc(cv)} (not connected now)</option>` : ''); t.value = cv; } }
    const sel = $('#kissCom'); if (!sel) return; const cur = sel.dataset.value || '';
    sel.innerHTML = '<option value="">'+(DEV.ports.length ? 'Choose the TNC\'s COM port' : 'No COM ports found')+'</option>' +
      DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.port+(p.desc && p.desc!==p.port ? ': '+p.desc.replace(/\s*\((COM\d+)\)\s*$/,'') : ''))}</option>`).join('') +
      (cur && !DEV.ports.some(p => p.port===cur) ? `<option value="${esc(cur)}">${esc(cur)} (not connected now)</option>` : '');
    sel.value = cur;
  },
  async save(){
    const type = ($$('[name=tncType]').find(r => r.checked) || {}).value || 'direwolf', com = $('#kissCom').value;
    if (type === 'kiss' && !com) { toast('Choose the TNC\'s COM port first.', true); return; }
    const was = this.cfg && this.cfg.type;
    try {
      this.cfg = await api('/api/kisstnc', {tncType:type, kissCom:com, kissBaud:$('#kissBaud').value, kissTcp:String(+$('#kissTcp').value || 8001), kissRemote:$('#kissRemote').checked ? 'true' : 'false',
        kissTxDelay:$('#kissTxDelay').value, kissTxTail:$('#kissTxTail').value, kissPersist:$('#kissPersist').value, kissSlot:$('#kissSlot').value, kissParams:$('#kissParams').checked ? 'true' : 'false', kissInit:$('#kissInit').value, kissCatPort:$('#kissCatPort').value || ''});
      this.show();
      // Start (or restart) the TNC right away so the new settings are in use.
      if (type === 'kiss') { toast('Saved. Starting the KISS TNC on ' + com + '…'); if (TNC.running) await restartTnc(); else await startTnc(); }
      else { toast('Saved.' + (was === 'kiss' && TNC.running ? ' Restarting with Dire Wolf…' : '')); if (was === 'kiss' && TNC.running) await restartTnc(); }
    } catch(e){ toast(e.message, true); }
  }
};
$$('[name=tncType]').forEach(r => r.addEventListener('change', () => { KTNC.vis(); try { CONN.render(); } catch(e){ QUIET(e); } }));
$('#kissCom').addEventListener('change', () => { $('#kissCom').dataset.value = $('#kissCom').value; });
$('#kissSave').onclick = () => KTNC.save();
// Test a serial KISS TNC: port, KISS mode, 30 seconds of listening; transmit only when asked.
const KTEST = {
  timer:null, st:null,
  args(){ return {com:$('#kissCom').value || (KTNC.cfg && KTNC.cfg.com) || '', baud:+$('#kissBaud').value || 19200}; },
  async start(){
    const a = this.args(); if (!a.com) { toast('Choose the TNC\'s COM port first.', true); return; }
    try { this.st = await api('/api/kisstnc', Object.assign({action:'test', listen:30}, a)); } catch(e){ toast(e.message, true); return; }
    this.render(); clearInterval(this.timer); this.timer = setInterval(() => this.poll(), 1000);
  },
  async poll(){ try { this.st = await api('/api/kisstnc?test=1'); } catch(e){ return; } this.render(); if (this.st.phase !== 'running') { clearInterval(this.timer); this.timer = null; } },
  row(label, state, text){ const ic = state === 'ok' ? '<span class="ok">✓</span>' : state === 'bad' || state === 'text' || state === 'none' ? '<span class="bad">✗</span>' : state === 'wait' ? '…' : '•';
    return `<div class="kt">${ic}<b>${esc(label)}</b><span>${text}</span></div>`; },
  render(){
    const d = this.st || {}, box = $('#kissTestBox'); box.hidden = false;
    const running = d.phase === 'running';
    let h = this.row('Port', d.port || (running ? 'wait' : ''), esc(d.portDetail || 'Opening ' + (d.com || '') + '…'));
    if (d.port === 'ok') h += this.row('KISS mode', d.mode === 'skip' ? 'ok' : d.mode || 'wait', esc(d.modeDetail || 'Checking…') + (d.modeText ? `<pre class="mono">${esc(d.modeText)}</pre>` : '')
      + (d.mode === 'text' ? ` <button class="btn sm primary" type="button" data-kisson="${esc(d.fix || 'tnc2')}">Switch to KISS</button>` : ''));
    if (d.mode === 'ok' || d.mode === 'skip') h += this.row('Receive', d.listenResult || 'wait', d.listenResult ? esc(d.listenDetail) : 'Listening… ' + (d.left != null ? d.left + ' s left' : '') + (d.count ? ' · ' + d.count + ' heard' : ''))
      + ((d.heard || []).length ? `<pre class="mono">${(d.heard || []).map(esc).join('\n')}</pre>` : '');
    if (d.error) h += this.row('Error', 'bad', esc(d.error));
    if (!running && d.port === 'ok' && d.mode !== 'text') h += this.row('Transmit', d.tx === 'sent' ? 'ok' : '', d.tx === 'sent' ? esc(d.txDetail) : 'Optional: <button class="btn sm" type="button" data-kisstx>Send a test packet</button> <span class="hint">Keys your radio once with a short status packet from your callsign.</span>');
    box.innerHTML = h;
    $('#kissTest').disabled = running; $('#kissTest').textContent = running ? 'Testing…' : 'Test';
  }
};
$('#kissTest').onclick = () => KTEST.start();
// Serial terminal
var STERM = {
  open:false, next:0, timer:null,
  ports(){ const sel = $('#stCom'), cur = sel.value || (KTNC.cfg && KTNC.cfg.com) || '';
    sel.innerHTML = DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.port + (p.desc && p.desc !== p.port ? ': ' + p.desc.replace(/\s*\((COM\d+)\)\s*$/, '') : ''))}</option>`).join('') || '<option value="">No COM ports found</option>';
    if (cur && ![...sel.options].some(o => o.value === cur)) sel.add(new Option(cur, cur));
    if (cur) sel.value = cur; },
  ui(){ const o = this.open; $('#stConnect').textContent = o ? 'Disconnect' : 'Connect'; ['#stIn','#stTermSend','#stEsc'].forEach(x => $(x).disabled = !o); $$('.stcmd').forEach(b => b.disabled = !o); $('#stCom').disabled = $('#stBaud').disabled = o; },
  async poll(){
    let r; try { r = await api('/api/serterm?since=' + this.next); } catch(e){ return; }
    if (r.text) { const out = $('#stOut'); const atEnd = out.scrollTop + out.clientHeight >= out.scrollHeight - 30; out.textContent += r.text.replace(/\r\n?/g, '\n'); if (atEnd) out.scrollTop = out.scrollHeight; }
    this.next = r.next; if (this.open !== r.open) { this.open = r.open; this.ui(); if (!r.open) this.stop(); }
  },
  start(){ clearInterval(this.timer); this.timer = setInterval(() => this.poll(), 400); },
  stop(){ clearInterval(this.timer); this.timer = null; },
  async connect(){
    if (this.open) { try { await api('/api/serterm', {action:'disconnect'}); } catch(e){ QUIET(e); } await this.poll(); this.open = false; this.ui(); this.stop(); return; }
    const com = $('#stCom').value; if (!com) { toast('Choose the COM port first.', true); return; }
    try { const r = await api('/api/serterm', {action:'connect', com, baud:+$('#stBaud').value}); this.open = true; this.ui(); this.start(); this.poll(); setTimeout(() => $('#stIn').focus(), 50); }
    catch(e){ toast(e.message, true); }
  },
  async send(line){ try { await api('/api/serterm', {action:'send', line}); } catch(e){ toast(e.message, true); } }
};
$('#stConnect').onclick = () => STERM.connect();
$('#stTermSend').onclick = () => { const v = $('#stIn').value; STERM.send(v); $('#stIn').value = ''; $('#stIn').focus(); };
$('#stIn').onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); $('#stTermSend').click(); } };
$('#stEsc').onclick = async () => { try { await api('/api/serterm', {action:'esc'}); } catch(e){ toast(e.message, true); } };
$$('.stcmd').forEach(b => b.onclick = async () => { for (const c of b.dataset.c.split('|')) { await STERM.send(c); await new Promise(r => setTimeout(r, 600)); } });
$('#stClear').onclick = () => { $('#stOut').textContent = ''; };
$('#stSave').onclick = () => { const blob = new Blob([$('#stOut').textContent], {type:'text/plain'}), a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'tnc-terminal.txt'; document.body.appendChild(a); a.click(); a.remove(); toast('Saved tnc-terminal.txt to your Downloads folder.'); };
$('#kissTerm').onclick = () => { go('kiss'); STERM.ports(); const c = $('#kissCom').value || (KTNC.cfg && KTNC.cfg.com); if (c) { if (![...$('#stCom').options].some(o => o.value === c)) $('#stCom').add(new Option(c, c)); $('#stCom').value = c; } $('#stBaud').value = $('#kissBaud').value || '19200'; setTimeout(() => $('#stPanel').scrollIntoView({block:'start'}), 50); };
document.addEventListener('click', e => { if (e.target.closest('[data-go="kiss"]')) setTimeout(() => { if (!STERM.open) STERM.ports(); }, 50); });
setTimeout(async () => { try { const r = await api('/api/serterm'); STERM.next = r.next; if (r.open) { STERM.open = true; STERM.ui(); STERM.start(); } } catch(e){ QUIET(e); } }, 2000);
document.addEventListener('click', async e => {
  const k = e.target.closest('[data-kisson]');
  if (k) { const kind = k.dataset.kisson, cmds = kind === 'tt4' ? 'AMODE KISS' : kind === 'kantronics' ? 'INTFACE KISS, then RESET' : 'KISS ON, then RESTART';
    if (!await ASK.yes('Send ' + cmds + ' to the TNC on ' + KTEST.args().com + '?')) return;
    try { KTEST.st = await api('/api/kisstnc', Object.assign({action:'kisson', kind}, KTEST.args())); KTEST.render(); toast('Sent. Test again to check it\'s in KISS mode.'); } catch(err){ toast(err.message, true); } return; }
  if (e.target.closest('[data-kisstx]')) {
    if (!await ASK.yes('Send a test packet? This keys your radio once.')) return;
    try { KTEST.st = await api('/api/kisstnc', Object.assign({action:'tx'}, KTEST.args())); KTEST.render(); } catch(err){ toast(err.message, true); }
  }
});
setTimeout(() => KTNC.load(), 1500);
// Backup and restore
const BK = {
  dir:'',
  async list(){
    let r; try { r = await api('/api/backup'); } catch(e){ return; }
    this.dir = r.dir; SECB.render(r);
    $('#bkList').innerHTML = r.list.length ? '<div class="muted" style="margin-bottom:4px">Saved copies</div>' + r.list.slice(0, 16).map(b => `<div class="row" style="gap:8px;padding:2px 0"><span class="mono">${esc(b.when)}</span><span class="muted">${esc(b.kind)}</span><button class="btn sm ghost" data-bkrestore="${esc(b.name)}" type="button">Restore</button></div>`).join('') : '<span class="muted">No saved copies yet. The first daily copy is made a minute after CommsUnit starts.</span>';
  },
  ui(){ const o = {}; try { for (let i = 0; i < localStorage.length; i++) { const k = localStorage.key(i); if (k.startsWith('dws.')) o[k] = localStorage.getItem(k); } } catch(e){ QUIET(e); } return o; },
  async save(){
    try {
      const b = await api('/api/backup?make=1'); b.ui = this.ui();
      const blob = new Blob([JSON.stringify(b, null, 1)], {type:'application/json'}), a = document.createElement('a');
      a.href = URL.createObjectURL(blob); a.download = 'CommsUnit-backup-' + new Date().toISOString().slice(0,10) + '.json'; document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(a.href), 5000);
      toast('Backup saved to your Downloads folder.');
    } catch(e){ toast(e.message, true); }
  },
  async restore(file, name){
    const when = file ? (file.made || 'an unknown date') : name;
    if (!await ASK.yes('Restore the backup from ' + when + '? This replaces all of CommsUnit\'s settings and your Dire Wolf configuration. Your current settings are saved first, so you can go back.')) return;
    try {
      let ui = file && file.ui;
      if (!file) { const b = await api('/api/backup', {action:'get', name}); ui = b.ui; }
      await api('/api/backup', file ? {action:'restore', file} : {action:'restore', name});
      if (ui) try { Object.keys(ui).forEach(k => { if (k.startsWith('dws.')) localStorage.setItem(k, ui[k]); }); } catch(e){ QUIET(e); }
      toast('Restored. Reloading…'); setTimeout(() => location.reload(), 1200);
    } catch(e){ toast(e.message, true); }
  }
};
// 3.46.0: a password dialog. Returns the password, or null if cancelled. confirm: ask twice (for a new password).
const PWD = {
  ask(title, text, opts){
    opts = opts || {};
    return new Promise(res => {
      const d = $('#pwDlg'); $('#pwDlgT').textContent = title; $('#pwDlgP').textContent = text || '';
      $('#pwDlg1').value = ''; $('#pwDlg2').value = ''; $('#pwDlgE').textContent = '';
      $('#pwDlgC').hidden = !opts.confirm; $('#pwDlgW').hidden = !opts.confirm; $('#pwDlgYes').textContent = opts.ok || 'OK'; $('#pwDlgK').hidden = !opts.kit; $('#pwDlgS').hidden = !opts.shares;
      const done = v => { d.close(); $('#pwForm').onsubmit = null; $('#pwDlgNo').onclick = null; d.oncancel = null; res(v); };
      $('#pwForm').onsubmit = e => {
        e.preventDefault(); const a = $('#pwDlg1').value;
        if (opts.confirm && a.length < 8) { $('#pwDlgE').textContent = 'Use at least 8 characters.'; return; }
        if (opts.shares && $('#gmShares').checked && a.length < 12) { $('#pwDlgE').textContent = 'Use at least 12 characters when SHARES is in the file.'; return; }
        if (!a) { $('#pwDlgE').textContent = 'Type the password.'; return; }
        if (opts.confirm && a !== $('#pwDlg2').value) { $('#pwDlgE').textContent = 'The two passwords don\'t match.'; return; }
        if (opts.kit && $('#gmKit').checked && !$('#gmKitDir').value.trim()) { $('#pwDlgE').textContent = 'Choose where the kit goes, or untick the Go-kit.'; return; }
        done(a);
      };
      $('#pwDlg1').oninput = $('#pwDlg2').oninput = () => { $('#pwDlgE').textContent = ''; };
      $('#pwDlgNo').onclick = () => done(null); d.oncancel = e => { e.preventDefault(); done(null); };
      d.showModal(); setTimeout(() => $('#pwDlg1').focus(), 30);
    });
  }
};
// Full backups and Go Mobile (password-protected)
const SECB = {
  remembered:false,
  render(r){
    this.remembered = !!r.remembered;
    $('#bkPwState').innerHTML = this.remembered
      ? '✓ A backup password is saved on this PC, so the daily copies are full backups. <button class="btn sm ghost" type="button" id="bkPwChange">Change it…</button> <button class="btn sm ghost" type="button" id="bkPwOff">Stop full daily copies</button>'
      : 'Daily copies have settings only. <button class="btn sm" type="button" id="bkPwSet">Set a backup password…</button> <span class="muted">to make them full backups. The password is saved on this PC so they run on their own.</span>';
  },
  async setPw(){
    const pw = await PWD.ask('Backup password', 'Full daily copies are locked with this password. It\'s saved on this PC (protected by Windows) so the copies run on their own. To restore one on another PC, you type it.', {confirm:true, ok:'Save password'});
    if (pw == null) return;
    try { await api('/api/backup', {action:'remember', password:pw}); toast('Backup password saved. Today\'s full copy is being made.'); setTimeout(() => BK.list(), 4000); BK.list(); } catch(e){ toast(e.message, true); }
  },
  async off(){
    if (!await ASK.yes('Stop full daily copies? The saved password is removed from this PC, and daily copies go back to settings only. Full copies already made stay, and open with the password.')) return;
    try { await api('/api/backup', {action:'remember', password:''}); BK.list(); } catch(e){ toast(e.message, true); }
  },
  download(b64, name){
    const bin = atob(b64), u = new Uint8Array(bin.length); for (let i = 0; i < bin.length; i++) u[i] = bin.charCodeAt(i);
    const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([u], {type:'application/octet-stream'})); a.download = name; document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
  },
  async full(){
    const pw = await PWD.ask('Download a full backup', 'Choose a password to lock this backup. You need it to restore.', {confirm:true, ok:'Download'});
    if (pw == null) return;
    try { toast('Making the backup…'); const r = await api('/api/backup', {action:'sealed', password:pw, ui:BK.ui()}); this.download(r.data, 'CommsUnit-full-backup-' + new Date().toISOString().slice(0,10) + '.cubackup'); toast('Full backup saved to your Downloads folder.'); } catch(e){ toast(e.message, true); }
  },
  async mobile(){
    if (this.making) { toast('A Go Mobile file is already being made.'); return; }
    // 3.49.0: the Go-kit in the same step
    await GOKIT.load(); const k = GOKIT.st || {}, built = (k.items || []).length > 0;
    $('#gmKit').checked = !!k.dir; $('#gmKitDir').value = k.dir || ''; $('#gmKitWhere').hidden = !!k.dir;
    $('#gmKitT').textContent = k.dir ? (built ? 'Also update the Go-kit in ' : 'Also build the Go-kit in ') + k.dir : 'Also build a Go-kit';
    $('#gmKit').onchange = () => { $('#gmKitWhere').hidden = !!k.dir || !$('#gmKit').checked; };
    let sh = {}; try { sh = await api('/api/shares'); } catch(e){ QUIET(e); } $('#gmShares').checked = !!sh.open; $('#gmShares').disabled = !sh.open; $('#gmSharesH').textContent = sh.open ? 'For Official Use Only: use a password of 12 characters or more, and keep the file with someone authorized. On the other PC it stays closed until the call sign is entered.' : 'SHARES is closed. Enter its call sign on the SHARES page first, then come back.';
    const pw = await PWD.ask('Go Mobile', 'Choose a password to lock the Go Mobile file. You type it when you import the file on the other PC.', {confirm:true, ok:'Make the file', kit:true, shares:!!sh.set});
    if (pw == null) return; const withSh = !!sh.open && $('#gmShares').checked;
    this.making = true; $('#gmMake').disabled = true;
    try { const note = $('#gmKit').checked ? await this.kitFirst($('#gmKitDir').value.trim(), k.dir || '') : ''; await this.mobileFile(pw, note, withSh); }
    finally { this.making = false; $('#gmMake').disabled = false; }
  },
  // Builds or updates the kit and waits for it. Returns what went wrong, or ''. The Go Mobile file is made either way.
  async kitFirst(dir, had){
    try {
      if (dir !== had) await api('/api/gokit', {action:'set', dir});
      let st = GOKIT.st && GOKIT.st.busy ? GOKIT.st : await api('/api/gokit', {action:'build'});
      while (st.busy) { GOKIT.render(st); $('#gmStep').textContent = 'Go-kit: ' + (st.step || 'working') + '…'; await new Promise(r => setTimeout(r, 1000)); st = await api('/api/gokit'); }
      GOKIT.render(st);
      if (st.error) return 'The Go-kit wasn\'t finished: ' + st.error;
      const bad = (st.items || []).filter(i => /^(failed|missing|blocked)$/.test(i.state)).map(i => i.name);
      return bad.length ? 'Not everything in the Go-kit could be updated (' + bad.join(', ') + '). The list above says why.' : '';
    } catch(e){ return 'The Go-kit wasn\'t finished: ' + e.message; }
  },
  async mobileFile(pw, note, shares){
    $('#gmStep').textContent = 'Making the file…';
    try { const r = await api('/api/backup', {action:'mobile', password:pw, shares:!!shares, ui:BK.ui()}); $('#gmStep').textContent = '✓ Saved ' + r.path + (note ? ' ⚠ ' + note : ''); if (note) toast(note, true); else  toast(r.inKit ? 'Go Mobile file saved in the kit.' : 'Go Mobile file saved to Downloads.'); openThing(r.dir); }
    catch(e){ $('#gmStep').textContent = note ? '⚠ ' + note : ''; toast(e.message, true); }
  },
  // A sealed file (from disk or from the backups folder). Checks the password and shows what it is before restoring.
  async open(req){
    let info;
    try { info = await api('/api/backup', Object.assign({action: req.data ? 'openFile' : 'openName'}, req)); } catch(e){ toast(e.message, true); return; }
    let pw = req.password;
    while (info.needPassword || info.error) {
      pw = await PWD.ask('Open the backup', 'Type the password this file was locked with.', {ok:'Open'}); if (pw == null) return;
      try { info = await api('/api/backup', Object.assign({action: req.data ? 'openFile' : 'openName', password:pw}, req, {password:pw})); }
      catch(e){ toast(e.message, true); info = {needPassword:true}; }
    }
    const what = (info.kind || 'Backup') + ' made ' + (info.made || '?') + (info.computer ? ' on ' + info.computer : '');
    if (!await ASK.yes('Restore the ' + what + '? This replaces CommsUnit\'s settings, Dire Wolf configuration, mail and objects, and sets the Winlink password and VARA registration from the file. Your current settings are saved first.')) return;
    try {
      const r = await api('/api/backup', Object.assign({action: req.data ? 'openFile' : 'openName', apply:true}, req, {password:pw}));
      if (r.ui) try { Object.keys(r.ui).forEach(k => { if (k.startsWith('dws.')) localStorage.setItem(k, r.ui[k]); }); } catch(e){ QUIET(e); }
      await ASK.tell('Restored: ' + (r.notes || []).join('; ') + '.\n\nCommsUnit reloads now.'); location.reload();
    } catch(e){ toast(e.message, true); }
  }
};
$('#bkFull').onclick = () => SECB.full();
$('#gmMake').onclick = () => SECB.mobile();
$('#gmImport').onclick = () => $('#bkFile').click();
document.addEventListener('click', e => { if (e.target.id === 'bkPwSet' || e.target.id === 'bkPwChange') SECB.setPw(); else if (e.target.id === 'bkPwOff') SECB.off(); });
$('#bkSave').onclick = () => BK.save();
$('#bkLoad').onclick = () => $('#bkFile').click();
$('#bkFile').onchange = async () => {
  const f = $('#bkFile').files[0]; $('#bkFile').value = ''; if (!f) return;
  const head = new Uint8Array(await f.slice(0, 6).arrayBuffer());
  if (String.fromCharCode(...head) === 'CUSEC1') {
    const buf = new Uint8Array(await f.arrayBuffer()); let bin = ''; for (let i = 0; i < buf.length; i += 0x8000) bin += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
    SECB.open({data:btoa(bin)}); return;
  }
  let d; try { d = JSON.parse(await f.text()); } catch(e){ toast('That file isn\'t a CommsUnit backup.', true); return; }
  if (!d || !d.settings) { toast('That file isn\'t a CommsUnit backup.', true); return; }
  BK.restore(d);
};
$('#bkFolder').onclick = () => BK.dir && openThing(BK.dir);
document.addEventListener('click', e => { const b = e.target.closest('[data-bkrestore]'); if (b) { const n = b.dataset.bkrestore; if (/\.cubackup$/.test(n)) SECB.open({name:n}); else BK.restore(null, n); } });
setTimeout(() => BK.list(), 2500);
$('#objExport').onclick = () => OBJ.exportCsv();
$('#objImport').onclick = () => $('#objFile').click();
$('#objFile').onchange = async () => { const f = $('#objFile').files[0]; $('#objFile').value = ''; if (f) OBJ.importCsv(await f.text()); };
