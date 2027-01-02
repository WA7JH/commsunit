// Saved changes the running TNC needs: restart it on its own, about 3 seconds after the last save,
// never while a packet is going out or a calibration tone or other test has the radio.
const AUTORS = {
  timer:null, why:'',
  soon(why){
    this.why = why || 'Restarting APRS to use your changes…';
    clearTimeout(this.timer); this.timer = setTimeout(() => this.go(), 3000);
  },
  busy(){ return (typeof HOLD !== 'undefined' && HOLD.active) || (typeof calJob !== 'undefined' && calJob) || (typeof KTEST !== 'undefined' && KTEST.timer) || (typeof STERM !== 'undefined' && STERM.open) || (Date.now() - (TNC.lastTxAt || 0) < 2500); },
  async go(){
    this.timer = null;
    if (!TNC.running) { $('#cfRestart').style.display = 'none'; return; }
    if (this.busy()) { this.timer = setTimeout(() => this.go(), 1500); return; }
    toast(this.why);
    try { await restartTnc(); } catch(e){ toast(e.message, true); return; }
    const st = await tncReady(20000);
    if (st === 'ready') toast('APRS running with your changes.'); else if (st === 'exited') toast('APRS stopped after restarting. See Station.', true);
    $('#cfRestart').style.display = 'none';
  }
};
CF.saveFile = async () => {
  try {
    const wr = await api('/api/write', {path:CF.file, text:CF.text, backup:true});
    CF.saved = CF.text; cfDirty(); $('#cfState').textContent = 'Saved. The previous version is in '+CF.file+'.bak';
    readStation(CF.text);
    toast('Saved '+CF.file + (TNC.running && wr && wr.tncRestart === false ? '. CommsUnit sends the beacons, so the TNC keeps running.' : ''));
    if (TNC.running && !(wr && wr.tncRestart === false)) { CF.savedSinceStart = true; AUTORS.soon(); }
  } catch(e){ toast(e.message, true); }
};
// The Save at the top saves everything on the Configuration page that has unsaved changes:
// the Dire Wolf file, and any section that saves with its own button (ships, aircraft sources, linking...).
var PEND = {
  btns:new Set(),
  sel:'button[id$="Save"]:not(#cfSave):not(#bkSave), #acSave, #shSave',
  // The save button for a field: the first one after it in the same section (each part of a section has its Save below or beside it).
  buttonFor(el){
    const panel = el.closest('#cfForm .panel'); if (!panel) return null;
    return [...panel.querySelectorAll(this.sel)].find(b => el.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING) || null;
  },
  mark(el){
    if (!el || el.closest('[data-key]') || el.dataset.key || el.id === 'cfText' || el.id === 'cfgFind' || el.type === 'file' || el.type === 'search') return;
    if (el.closest('#connWiz, .conn-card, #connAdd, #connPanel .cc-acts')) return;   // 3.46.2: the connection editor and cards save themselves
    if (!el.closest('#cfForm .panel')) return;
    if (['acSrc', 'shSrc'].includes(el.name) || el.id === 'shWebOn') return;   // 3.76.0: these save themselves. Off used to wait for the Save at the top, which pressed Connect and turned the feed back on
    const b = this.buttonFor(el); if (!b) return;
    this.btns.add(b); cfDirty();
  },
  done(b){ if (this.btns.delete(b)) cfDirty(); },
  async saveAll(){
    if (CF.text !== CF.saved) await CF.saveFile();
    const list = [...this.btns]; this.btns.clear();
    for (const b of list) { try { b.click(); } catch(e){ QUIET(e); } await new Promise(r => setTimeout(r, 150)); }
    if (list.length && CF.text === CF.saved) $('#cfState').textContent = 'Saved.';
    cfDirty();
  }
};
['input', 'change'].forEach(ev => $('#cfForm').addEventListener(ev, e => { if (e.isTrusted) PEND.mark(e.target); }));
document.addEventListener('click', e => { const b = e.target.closest && e.target.closest('#cfForm button'); if (b && PEND.btns.has(b) && e.isTrusted) PEND.done(b); }, true);
$('#cfSave').onclick = () => PEND.saveAll();
$('#cfOpenFolder').onclick = () => openThing(CF.file, true);
$('#cfNew').onclick = async () => {
  const name = await ASK.text('Name for the new configuration file', CF.file.replace(/\.conf$/,'')+'-2.conf');
  if (!name) return;
  const file = /\.conf$/i.test(name) ? name : name+'.conf';
  try { await api('/api/write', {path:file, text:CF.text}); await refreshInfo(); $('#cfFile').value = file; CF.load(); toast('Created '+file); } catch(e){ toast(e.message, true); }
};
document.addEventListener('keydown', e => { if ((e.ctrlKey||e.metaKey) && e.key==='s' && $('section[data-page="setup"]').classList.contains('on')) { e.preventDefault(); if (!$('#cfSave').disabled) $('#cfSave').click(); } });
window.addEventListener('beforeunload', e => { if (CF.loaded && CF.text!==CF.saved) { e.preventDefault(); e.returnValue=''; } });

// calibration tones
let calJob = null;
$('#calStart').onclick = async () => {
  if (calJob) { api('/api/stop',{job:calJob}); return; }
  if (TNC.running) { toast('Stop APRS first. It holds the sound card.', true); return; }
  const ch = $('#calChan').value.trim();
  const args = ['-t','0','-c', $('#cfFile').value||'direwolf.conf', '-x'+$('#calMode').value+(/^\d+$/.test(ch)?ch:'')];
  try {
    calJob = await start('direwolf', args);
    $('#calStart').textContent = 'Stop tone'; $('#calState').textContent = 'Transmitting';
    listen(calJob, 'direwolf', {exit: () => { calJob=null; $('#calStart').textContent='Start tone'; $('#calState').textContent=''; }});
  } catch(e){ toast(e.message, true); }
};

/* ================================================ USB PTT (cm108) */
/* ================================================ DECODE */
$('#dcRun').onclick = async () => {
  const input = $('#dcIn').value.trim(); if (!input) { toast('Paste at least one packet.', true); return; }
  $('#dcOut').innerHTML = '<div class="empty">Decoding…</div>';
  try {
    const r = await runOnce('decode_aprs', [], input+'\n');
    const blocks = []; let cur = null;
    for (const l of r.lines) {
      if (l.trim()==='') { cur = null; continue; }
      if (!cur) { cur = {head:l, body:[]}; blocks.push(cur); } else cur.body.push(l);
    }
    $('#dcOut').innerHTML = blocks.length ? blocks.map(b => {
      const m = /^([A-Z0-9\-]+)>/.exec(b.head);
      const warn = b.body.filter(x => /obsolete|looks like|tell the sender|help to improve|for most systems/i.test(x));
      const body = b.body.filter(x => !warn.includes(x));
      return `<div class="pkt"><div class="h">${m?`<span class="call" data-call="${esc(m[1])}">${esc(m[1])}</span>`:''}<span class="kind">${esc((body[0]||'').split(',')[0])}</span></div>
        ${body.map(x=>`<div class="d">${esc(x)}</div>`).join('')}${warn.map(x=>`<div class="w">${esc(x)}</div>`).join('')}<div class="raw">${esc(b.head)}</div></div>`;
    }).join('') : '<div class="empty">No output. Check the packet format.</div>';
  } catch(e){ $('#dcOut').innerHTML=''; toast(e.message, true); }
};
$('#dcFromHeard').onclick = () => { const p = TNC.packets.slice(0,50).map(p=>p.raw.replace(/<0x0[ad]>/g,'').trimEnd()); if (!p.length) { toast('No packets heard yet.'); return; } $('#dcIn').value = p.join('\n'); };
$('#dcFile').onclick = async () => {
  try { const r = await api('/api/pick', {kind:'open', filter:'Text and logs (*.txt;*.log)|*.txt;*.log|All files (*.*)|*.*'}); if (r.unsupported||!r.path) return;
    const f = await api('/api/read?path='+encodeURIComponent(r.path)); $('#dcIn').value = f.text||''; } catch(e){ toast(e.message, true); }
};

/* ================================================ TEST SIGNALS */
const SPEEDS = [['1200','1200 baud AFSK (VHF/UHF)'],['300','300 baud AFSK (HF)'],['2400','2400 QPSK'],['4800','4800 8PSK'],['9600','9600 G3RUH'],['EAS','EAS / SAME alerts']];
$('#gSpeed').innerHTML = SPEEDS.map(s=>`<option value="${s[0]}">${s[1]}</option>`).join('');
$('#aSpeed').innerHTML = SPEEDS.concat([['AIS','AIS ship tracking']]).map(s=>`<option value="${s[0]}">${s[1]}</option>`).join('');
const gModeVis = () => { const m=$('#gMode').value; $('#gCountF').style.display = m==='noise'?'':'none'; $('#gMsgF').style.display = m==='custom'?'':'none'; };
$('#gMode').onchange = gModeVis; gModeVis();
$('#gSpeed').onchange = () => { const v=$('#gSpeed').value; const o=$('#gOut'); if (/^test_[^\\/]*\.wav$/i.test(o.value)) o.value = 'test_'+v.toLowerCase()+'.wav'; };
let lastWav = null;
$('#gRun').onclick = async () => {
  const out = $('#gOut').value.trim(); if (!out) { toast('Choose where to save the file.', true); return; }
  const args = ['-B', $('#gSpeed').value, '-a', $('#gAmp').value||'50', '-r', $('#gRate').value, ...parseArgs($('#gFec').value), '-o', out];
  let stdin = '';
  if ($('#gMode').value==='noise') args.push('-n', $('#gCount').value||'100');
  if ($('#gMode').value==='custom') { args.push('-'); stdin = $('#gMsgs').value.trim()+'\n'; }
  $('#gLog').textContent = 'Working…';
  try {
    const r = await runOnce('gen_packets', args, stdin);
    $('#gLog').innerHTML = r.lines.map(l=>`<div class="${lineClass(l)}">${esc(l)||' '}</div>`).join('');
    if (r.code === 0) {
      lastWav = out; $('#gPlay').disabled = $('#gToDecode').disabled = false; toast('Made '+out);
    } else toast('gen_packets stopped with an error. See the log under the form.', true);
  } catch(e){ $('#gLog').textContent=''; toast(e.message, true); }
};
$('#gPlay').onclick = () => lastWav && openThing(lastWav);
$('#gToDecode').onclick = () => { $('#aFile').value = lastWav; $('#aSpeed').value = $('#gSpeed').value; $('#aRun').click(); };
$('#aRun').onclick = async () => {
  const f = $('#aFile').value.trim(); if (!f) { toast('Choose a WAV file.', true); return; }
  const args = ['-B', $('#aSpeed').value, '-F', $('#aFix').value];
  if ($('#aProf').value.trim()) args.push('-P', $('#aProf').value.trim());
  if ($('#aCh').value) args.push($('#aCh').value);
  if ($('#aHex').checked) args.push('-h');
  args.push(f);
  $('#aOut').textContent = 'Decoding…'; $('#aSummary').innerHTML='';
  try {
    const r = await runOnce('atest', args);
    $('#aOut').innerHTML = r.lines.map(l=>`<div class="${/^DECODED/.test(l)?'l-dim':/^\[\d/.test(l)?'l-rx':lineClass(l)}">${esc(l)||' '}</div>`).join('');
    const sum = r.lines.find(l => /packets decoded in/.test(l));
    const m = sum && /(\d+) packets decoded in ([\d.]+) seconds\.\s*([\d.]+) x realtime/.exec(sum);
    if (m) $('#aSummary').innerHTML = `<div class="stats" style="grid-template-columns:repeat(3,1fr)"><div class="stat"><b>${m[1]}</b><span>Frames decoded</span></div><div class="stat"><b>${m[2]} s</b><span>Processing time</span></div><div class="stat"><b>${Math.round(+m[3])}×</b><span>Faster than real time</span></div></div>`;
    else if (r.code !== 0) $('#aSummary').innerHTML = '<div class="note warn">atest could not read that file. It needs a WAV recording.</div>';
  } catch(e){ $('#aOut').textContent=''; toast(e.message, true); }
};

/* ================================================ TOUCH TONE */
function ttBlocks(lines){
  // pairs of "label:" then "\"digits\"  checksum..."
  const out = []; let label = null;
  for (const l of lines) {
    const q = /^"([^"]*)"\s*(.*)$/.exec(l.trim());
    if (q) out.push({label: label||'', val:q[1], extra:q[2]}); else if (l.trim()) label = l.trim().replace(/:$/,'');
  }
  return out;
}
const ttRender = (blocks, cls) => blocks.map(b => `<div class="result-block"><div class="k">${esc(b.label.replace(/^Push buttons for /i,'').replace(/^Decoded text from /i,'').replace(/^./,c=>c.toUpperCase()))}</div>
  <div class="row"><span class="big ${cls||''}">${esc(b.val)||'<span class=muted style="font-size:14px">nothing valid</span>'}</span>${b.val?`<button class="copy" data-copy="${esc(b.val)}">Copy</button>`:''}</div>${b.extra?`<div class="hint">${esc(b.extra)}</div>`:''}</div>`).join('');
$('#ttEnc').onclick = async () => {
  const t = $('#ttText').value.trim(); if (!t) return;
  try { const r = await runOnce('text2tt', [t.toUpperCase()]); const b = ttBlocks(r.lines); $('#ttEncOut').innerHTML = b.length ? ttRender(b) : `<pre class="out">${esc(r.lines.join('\n'))}</pre>`; } catch(e){ toast(e.message,true); }
};
$('#ttDec').onclick = async () => {
  const t = $('#ttDigits').value.trim().toUpperCase(); if (!t) return;
  try { const r = await runOnce('tt2text', [t]); const notes = r.lines.filter(l => !/^"/.test(l.trim()) && !/:$/.test(l.trim()) && !/not allowed|invalid/i.test(l));
    $('#ttDecOut').innerHTML = (notes.length?`<p class="hint" style="margin-top:10px">${esc(notes.join(' '))}</p>`:'') + ttRender(ttBlocks(r.lines.filter(l=>!/not allowed|invalid/i.test(l)))); } catch(e){ toast(e.message,true); }
};
$('#ttText').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#ttEnc').click(); } };
$('#ttDigits').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#ttDec').click(); } };
$('#keypad').innerHTML = ['1','2','3','A','4','5','6','B','7','8','9','C','*','0','#','D'].map(k=>`<button data-k="${k}">${k}</button>`).join('');
$('#keypad').onclick = e => { const b=e.target.closest('button'); if (b) { $('#ttDigits').value += b.dataset.k; $('#ttDigits').focus(); } };
document.addEventListener('click', e => { const c = e.target.closest('[data-copy]'); if (c) navigator.clipboard.writeText(c.dataset.copy).then(()=>toast('Copied')); });

/* ================================================ COORDINATES */
$('#llRun').onclick = async () => {
  const lat = parseCoord($('#llLat').value, true), lon = parseCoord($('#llLon').value, false);
  if (isNaN(lat)||isNaN(lon)) { toast('Check the latitude and longitude.', true); return; }
  try {
    const r = await runOnce('ll2utm', [lat.toFixed(6), lon.toFixed(6)]);
    const rows = [];
    for (const l of r.lines) {
      let m;
      if ((m = /UTM zone = (\S+), hemisphere = (\S+), easting = (\S+), northing = (\S+)/.exec(l))) rows.push(['UTM', `${m[1]}${m[2]} ${m[3]}E ${m[4]}N`]);
      else if ((m = /^(MGRS|USNG)\s*=\s*(.*)$/.exec(l.trim()))) { const v = m[2].trim().split(/\s+/); rows.push([m[1]+' (1 m)', v[v.length-1]]); rows.push([m[1]+' (100 m)', v[2]||v[0]]); }
    }
    rows.push(['APRS format', aprsLat(lat)+' '+aprsLon(lon)]);
    rows.push(['Grid square', toGrid(lat, lon)]);
    $('#llOut').innerHTML = `<div class="result-block"><dl class="kv">${rows.map(r=>`<dt>${esc(r[0])}</dt><dd class="mono">${esc(r[1])}<button class="copy" data-copy="${esc(r[1])}">Copy</button></dd>`).join('')}</dl><div class="row" style="margin-top:8px"><button class="btn sm" data-pin="${lat},${lon}" data-label="${esc(lat.toFixed(5)+', '+lon.toFixed(5))}">Show on map</button></div></div>`;
  } catch(e){ toast(e.message,true); }
};
$('#llMine').onclick = () => { if (!CF.loaded) { CF.load().then(()=>$('#llMine').click()); return; } const kv = parseKV(getDirective(CF.text,'PBEACON')||''); if (!kv.lat) { toast('No beacon position in the configuration.', true); return; } $('#llLat').value = kv.lat; $('#llLon').value = kv.long||kv.lon||''; $('#llRun').click(); };
$('#utmRun').onclick = async () => {
  const s = $('#utmIn').value.trim(); if (!s) return;
  const g = fromGrid(s);
  if (g) {
    const la = g.lat.toFixed(5), lo = g.lon.toFixed(5);
    $('#utmOut').innerHTML = `<div class="result-block"><div class="k">Center of grid square ${esc(s.toUpperCase())}</div><div class="row"><span class="big">${la}, ${lo}</span><button class="copy" data-copy="${la}, ${lo}">Copy</button></div>
      <div class="hint">APRS format ${aprsLat(+la)} ${aprsLon(+lo)}</div><div class="row" style="margin-top:8px"><button class="btn sm" data-pin="${la},${lo}" data-label="Grid ${esc(s.toUpperCase())}">Show on map</button></div></div>`;
    return;
  }
  const args = s.replace(/[EN](\s|$)/gi,'$1').split(/\s+/).filter(Boolean);
  try {
    const r = await runOnce('utm2ll', args);
    const m = r.lines.map(l => /latitude = ([\-\d.]+), longitude = ([\-\d.]+)/.exec(l)).find(Boolean);
    $('#utmOut').innerHTML = m ? `<div class="result-block"><div class="k">Latitude, longitude</div><div class="row"><span class="big">${m[1]}, ${m[2]}</span><button class="copy" data-copy="${m[1]}, ${m[2]}">Copy</button></div>
      <div class="hint">APRS format ${aprsLat(+m[1])} ${aprsLon(+m[2])}</div><div class="row" style="margin-top:8px"><button class="btn sm" data-pin="${m[1]},${m[2]}" data-label="${esc(s)}">Show on map</button></div></div>`
      : `<div class="note warn">${esc(r.lines.filter(l=>l.trim()).join(' ')) || 'Could not convert that.'}</div>`;
  } catch(e){ toast(e.message,true); }
};
$('#utmIn').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#utmRun').click(); } };

/* ================================================ GPX */
async function gxRefresh(){
  try {
    const r = await api('/api/list?path='+encodeURIComponent($('#gxDir').value.trim()||'logs')+'&pattern=*.log');
    const files = r.files||[];
    $('#gxList').innerHTML = !r.exists ? '<div class="empty">That folder doesn\'t exist yet. Dire Wolf creates logs once logging is on.</div>' : !files.length ? '<div class="empty">No .log files in this folder yet.</div>' :
      `<table><thead><tr><th style="width:30px"><input type="checkbox" id="gxAll" checked></th><th>File</th><th>Modified</th><th>Size</th></tr></thead><tbody>${files.map(f=>`<tr><td><input type="checkbox" class="gxf" value="${esc(f.path)}" checked></td><td class="mono">${esc(f.name)}</td><td>${esc(f.modified)}</td><td class="num">${(f.size/1024).toFixed(1)} KB</td></tr>`).join('')}</tbody></table>`;
    const all = $('#gxAll'); if (all) all.onchange = () => $$('.gxf').forEach(c => c.checked = all.checked);
  } catch(e){ toast(e.message,true); }
}
$('#gxRefresh').onclick = gxRefresh; $('#gxDir').onchange = gxRefresh;
let lastGpx = null;
$('#gxRun').onclick = async () => {
  const files = $$('.gxf:checked').map(c=>c.value); if (!files.length) { toast('Select at least one log file.', true); return; }
  const out = $('#gxOut').value.trim() || 'tracks.gpx';
  $('#gxState').textContent = 'Working…';
  try {
    const r = await runOnce('log2gpx', files);
    const xml = r.lines.join('\n');
    if (!/<gpx/.test(xml)) { $('#gxState').textContent=''; toast(r.lines.filter(Boolean).join(' ') || 'No positions found in those logs.', true); return; }
    const w = await api('/api/write', {path:out, text:xml+'\n', lf:true});
    lastGpx = w.path; $('#gxOpen').disabled = false;
    const pts = (xml.match(/<trkpt/g)||[]).length, trks = (xml.match(/<trk>/g)||[]).length, wpts = (xml.match(/<wpt/g)||[]).length;
    $('#gxState').textContent = `Saved ${trks} tracks, ${pts} points and ${wpts} waypoints to ${w.path}`;
  } catch(e){ $('#gxState').textContent=''; toast(e.message,true); }
};
$('#gxOpen').onclick = () => lastGpx && openThing(lastGpx, true);

/* ================================================ COMMAND LINE */
const TOOLINFO = {
  direwolf:['The software TNC itself. Runs until stopped.','-c direwolf.conf -t 0'],
  decode_aprs:['Decodes APRS packets typed below, one per line, or from a file.',''],
  gen_packets:['Makes WAV files of packet audio.','-o test.wav'],
  atest:['Decodes packets from a WAV recording.','test.wav'],
  kissutil:['KISS client. Type frames below once it connects.','-h localhost -p 8001'],
  text2tt:['Converts text to APRStt touch tone buttons.','N0CALL'],
  tt2text:['Converts touch tone buttons to text.','5B2C79D'],
  ttcalc:['Touch tone calculator. Needs APRS running and listens on the AGW port.',''],
  ll2utm:['Latitude and longitude to UTM, MGRS and USNG.','47.565 -122.624'],
  utm2ll:['UTM, MGRS or USNG to latitude and longitude.','10T 530125 5260807'],
  log2gpx:['Converts Dire Wolf logs to GPX on the output.','logs\\2026-11-30.log'],
  cm108:['Lists USB audio adapters, or toggles PTT on one.',''],
  tnctest:['Stress test between two TNCs. Give two AGW addresses.','localhost:8000 localhost:8002'],
  aclients:['Compares packet decoding from several TNCs on the AGW port.','8000=AGW 8002=AGW'],
  appserver:['Sample connected-mode application server. Needs your callsign.','-h localhost -p 8000 N0CALL']
};
let cmdJob = null;
function cmdOut(t, cls){ const o=$('#cmdOut'); const d=document.createElement('div'); d.textContent=t||' '; if (cls) d.className=cls; o.appendChild(d); o.scrollTop=o.scrollHeight; }
$('#cmdTool').onchange = () => { const i = TOOLINFO[$('#cmdTool').value]||['','']; $('#cmdHelp').textContent = i[0]; $('#cmdArgs').placeholder = i[1] ? 'e.g. '+i[1] : 'No options needed'; };
$('#cmdRun').onclick = async () => {
  try {
    cmdJob = await start($('#cmdTool').value, parseArgs($('#cmdArgs').value), {keepStdin:true});
    const j = jobRec(cmdJob);
    cmdOut('> '+(j.cmd||$('#cmdTool').value), 'l-cmd');
    j.lines.forEach(l => cmdOut(l, lineClass(l)));
    $('#cmdStop').disabled = $('#cmdIn').disabled = $('#cmdSend').disabled = false; $('#cmdRun').disabled = true; $('#dotCmd').classList.add('show');
    listen(cmdJob, '', {line: t => cmdOut(t, lineClass(t)), exit: code => {
      cmdOut('Finished'+(code?' with exit code '+code:''), code?'l-err':'l-dim');
      cmdJob = null; $('#cmdStop').disabled = $('#cmdIn').disabled = $('#cmdSend').disabled = true; $('#cmdRun').disabled = false; $('#dotCmd').classList.remove('show');
    }});
  } catch(e){ toast(e.message,true); }
};
$('#cmdStop').onclick = () => cmdJob && api('/api/stop',{job:cmdJob});
$('#cmdClear').onclick = () => $('#cmdOut').innerHTML='';
const cmdSend = async () => { const t=$('#cmdIn').value; if (!cmdJob) return; try { await api('/api/input',{job:cmdJob, text:t}); cmdOut('» '+t,'l-tx'); $('#cmdIn').value=''; } catch(e){ toast(e.message,true); } };
$('#cmdSend').onclick = cmdSend; $('#cmdIn').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); cmdSend(); } };

/* ================================================ DOCS & folder */
const DOCNAMES = {'User-Guide.pdf':'User guide: installing, running and every setting'};
function renderDocs(){
  const docs = INFO.docs.filter(d => /\.(pdf|md)$/i.test(d));
  docs.sort((a,b) => (b==='User-Guide.pdf') - (a==='User-Guide.pdf') || a.localeCompare(b));
  $('#docList').innerHTML = docs.map(d => `<button class="doc" data-doc="${esc(d)}"><svg viewBox="0 0 24 24"><path d="M6 3h9l4 4v14H6z"/><path d="M14 3v5h5"/></svg><span><b>${esc(d.replace(/\.(pdf|md)$/i,'').replace(/-/g,' '))}</b><span>${esc(DOCNAMES[d]||d)}</span></span></button>`).join('') || '<div class="empty">No documentation folder found next to Dire Wolf.</div>';
}
document.addEventListener('click', e => { const g = e.target.closest('[data-guide]'); if (g) window.open('/api/guide?n=' + g.dataset.guide + '&t=' + TOKEN, '_blank'); });
document.addEventListener('click', e => { const d = e.target.closest('[data-doc]'); if (d) openThing(join('doc', d.dataset.doc)); });

$('#changeDir').onclick = async () => {
  try {
    let p;
    const r = await api('/api/pick', {kind:'folder', initial:INFO.toolDir, title:'Choose the folder that contains direwolf.exe'});
    if (r.unsupported) p = await ASK.text('Folder that contains direwolf', INFO.toolDir); else p = r.path;
    if (!p) return;
    INFO = await api('/api/tooldir', {path:p}); applyInfo(); toast('Using '+p);
  } catch(e){ toast(e.message, true); }
};

async function refreshInfo(){ INFO = await api('/api/info'); applyInfo(); }
function applyInfo(){ try { $('#aboutVer').textContent = INFO.studioVersion || ''; $('#verLine').textContent = 'Version ' + (INFO.studioVersion || '?') + ' · ' + (INFO.direwolfVersion ? 'Dire Wolf ' + INFO.direwolfVersion : 'Dire Wolf not found'); if (INFO.online === false) NET.set(false); } catch(e){ QUIET(e); }
  $('#toolDirLabel').textContent = INFO.toolDir;
  const cur = $('#optConf').value;
  $('#optConf').innerHTML = INFO.confs.map(c=>`<option>${esc(c)}</option>`).join('') || '<option value="">direwolf.conf (not found)</option>';
  if (INFO.confs.includes(cur)) $('#optConf').value = cur;
  else if (INFO.confs.includes('direwolf.conf')) $('#optConf').value = 'direwolf.conf';
  cfListFiles();
  $('#cmdTool').innerHTML = Object.keys(INFO.tools).filter(t => INFO.tools[t]).map(t=>`<option>${t}</option>`).join('');
  $('#cmdTool').onchange();
  const missing = !INFO.tools.direwolf;
  $('#missingTools').style.display = missing ? '' : 'none';
  $('#missingTools').innerHTML = missing ? `direwolf${INFO.windows?'.exe':''} isn't in <span class="mono">${esc(INFO.toolDir)}</span>. Use <b>Change folder</b> at the bottom left to point to your Dire Wolf folder.` : '';
  renderDocs();
  if (!TNC.running) setRunning(false);
}


/* ================================================ GEO HELPERS */
const MY = {lat:null, lon:null, call:''};
let UNITS = 'mi';
function distKm(a,b,c,d){ const R=6371, r=x=>x*Math.PI/180; const dLat=r(c-a), dLon=r(d-b); const h=Math.sin(dLat/2)**2+Math.cos(r(a))*Math.cos(r(c))*Math.sin(dLon/2)**2; return 2*R*Math.asin(Math.sqrt(h)); }
function bearing(a,b,c,d){ const r=x=>x*Math.PI/180; const y=Math.sin(r(d-b))*Math.cos(r(c)); const x=Math.cos(r(a))*Math.sin(r(c))-Math.sin(r(a))*Math.cos(r(c))*Math.cos(r(d-b)); return (Math.atan2(y,x)*180/Math.PI+360)%360; }
const compass = b => b==null ? '' : ['N','NNE','NE','ENE','E','ESE','SE','SSE','S','SSW','SW','WSW','W','WNW','NW','NNW'][Math.round(b/22.5)%16];
const fmtDist = km => { const v = UNITS==='km' ? km : km*0.621371; return (v<10 ? v.toFixed(1) : Math.round(v)) + (UNITS==='km'?' km':' mi'); };
function toGrid(lat, lon){
  let x = lon+180, y = lat+90;
  const A = String.fromCharCode(65+Math.floor(x/20)), B = String.fromCharCode(65+Math.floor(y/10));
  const C = Math.floor((x%20)/2), D = Math.floor(y%10);
  const E = String.fromCharCode(97+Math.floor((x%2)*12)), F = String.fromCharCode(97+Math.floor((y%1)*24));
  return A+B+C+D+E+F;
}
function fromGrid(g){
  g = g.trim();
  const m = /^([A-R])([A-R])(\d)(\d)(?:([A-X])([A-X]))?$/i.exec(g); if (!m) return null;
  const U = s => s.toUpperCase().charCodeAt(0)-65, Lw = s => s.toLowerCase().charCodeAt(0)-97;
  let lon = U(m[1])*20-180 + (+m[3])*2, lat = U(m[2])*10-90 + (+m[4]);
  if (m[5]) { lon += Lw(m[5])*(2/24) + 1/24; lat += Lw(m[6])*(1/24) + 1/48; } else { lon += 1; lat += .5; }
  return {lat, lon};
}
// Read callsign and position from a configuration's text.
function readStation(text){
  const call = (getDirective(text,'MYCALL')||'').trim().toUpperCase();
  MY.call = /^N0CALL/.test(call) ? '' : call; TNC.mycall = MY.call;
  let lat=null, lon=null;
  const kv = parseKV(getDirective(text,'PBEACON')||'');
  if (kv.lat) { lat = parseCoord(kv.lat, true); lon = parseCoord(kv.long||kv.lon||'', false); }
  const loc = /^# (?:CommsUnit|Dire Wolf Studio) location: (\S+) (\S+)/m.exec(text);
  if ((lat==null || isNaN(lat)) && loc) { lat = +loc[1]; lon = +loc[2]; }
  MY.lat = lat!=null && !isNaN(lat) ? lat : null; MY.lon = MY.lat!=null && !isNaN(lon) ? lon : null; if (MY.lon==null) MY.lat = null;
  if (MY.call) { ['#msgFrom','#stFrom'].forEach(s => { if (!$(s).value) $(s).value = MY.call; }); }
  try { MAP.mine(); } catch(e){ QUIET(e); }
}
function setLocationTag(text, lat, lon){
  const line = '# CommsUnit location: '+lat.toFixed(5)+' '+lon.toFixed(5);
  const lines = text.split('\n'); const i = lines.findIndex(l => /^# (?:CommsUnit|Dire Wolf Studio) location:/.test(l));
  if (i >= 0) lines[i] = line; else { const t = lines.findIndex(l => /^# (?:CommsUnit|Dire Wolf Studio) radio setup:/.test(l)); lines.splice(t >= 0 ? t+1 : 0, 0, line); }
  return lines.join('\n');
}
// Look up a grid square, coordinates, address or place. Calls back with {lat, lon}.
async function findLocation(q, outEl, pick){
  q = q.trim(); outEl.innerHTML = '';
  const g = fromGrid(q); if (g) { pick(g.lat, g.lon, 'Center of grid square '+q.toUpperCase()); return; }
  const pr = q.split(/[,\s]+/).filter(Boolean);
  if (pr.length === 2 && !isNaN(parseCoord(pr[0],true)) && !isNaN(parseCoord(pr[1],false))) { pick(parseCoord(pr[0],true), parseCoord(pr[1],false), ''); return; }
  outEl.innerHTML = '<p class="hint" style="margin-top:6px">Looking that up…</p>';
  try {
    const r = await api('/api/geocode?q='+encodeURIComponent(q));
    const list = Array.isArray(r) ? r : [];
    if (!list.length) { outEl.innerHTML = '<p class="hint" style="margin-top:6px">Nothing found. Try a grid square or a nearby town.</p>'; return; }
    outEl.innerHTML = '<div class="devlist" style="margin-top:6px">' + list.map((x,i) => `<button data-i="${i}" title="${esc(x.display_name)}">${esc(x.display_name.split(',').slice(0,3).join(','))}</button>`).join('') + '</div>';
    outEl.querySelectorAll('button').forEach(b => b.onclick = () => { const x = list[+b.dataset.i]; outEl.innerHTML=''; pick(+x.lat, +x.lon, x.display_name); });
  } catch(e){ outEl.innerHTML = `<p class="hint" style="margin-top:6px;color:var(--red)">${esc(e.message)}</p>`; }
}
$('#bFindGo').onclick = () => findLocation($('#bFind').value, $('#bFindOut'), (la, lo, label) => {
  GPSREAD(); $('#bLat').value = la.toFixed(5); $('#bLon').value = lo.toFixed(5); if (!$('#cBcnOn').checked) $('#cBcnOn').checked = true;
  formToText(); CF.text = setLocationTag(CF.text, la, lo); $('#cfText').value = CF.text; cfDirty();
  toast(label ? 'Location set: '+label.split(',').slice(0,2).join(',') : 'Location set');
});
$('#bFind').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#bFindGo').click(); } };
// 3.36: pick the station position on a map
const PICK = {
  map:null, pin:null, ll:null,
  onUse:null,
  async open(o){
    o = o || {}; this.onUse = o.onUse || null; $('#pickDlgT').textContent = o.title || 'Pick your position';
    try { await MAP.load(); } catch(e){ toast('The map couldn\'t load.', true); return; }
    const la = parseCoord(o.lat != null ? o.lat : $('#bLat').value, true), lo = parseCoord(o.lon != null ? o.lon : $('#bLon').value, false), has = !isNaN(la) && !isNaN(lo);
    const start = has ? [la, lo] : (typeof MY !== 'undefined' && MY.lat != null ? [MY.lat, MY.lon] : [47.6, -122.5]);
    $('#pickDlg').showModal();
    if (!this.map) {
      this.map = L.map('pickMap', {worldCopyJump:true, maxZoom:18});
      tileRetry(L.tileLayer('/tile/{z}/{x}/{y}.png?t='+TOKEN, {maxZoom:18, attribution:'© OpenStreetMap contributors'})).addTo(this.map);
      this.pin = L.marker(start, {draggable:true, keyboard:true, title:'Your position'}).addTo(this.map);
      this.pin.on('dragend', () => this.set(this.pin.getLatLng()));
      this.map.on('click', e => this.set(e.latlng));
    }
    this.map.setView(start, has ? 15 : 9); this.pin.setLatLng(start); this.set(L.latLng(start[0], start[1]), true);
    setTimeout(() => this.map.invalidateSize(), 60);
  },
  set(ll, quiet){
    ll = ll.wrap(); this.ll = ll; this.pin.setLatLng(ll);
    $('#pickOut').textContent = (quiet ? 'Now: ' : 'Picked: ') + ll.lat.toFixed(5) + ', ' + ll.lng.toFixed(5) + ' · grid ' + toGrid(ll.lat, ll.lng);
  },
  use(){
    if (!this.ll) return; const la = this.ll.lat, lo = this.ll.lng;
    if (this.onUse) { $('#pickDlg').close(); this.onUse(la, lo); return; }
    GPSREAD(); $('#bLat').value = la.toFixed(5); $('#bLon').value = lo.toFixed(5); if (!$('#cBcnOn').checked) $('#cBcnOn').checked = true;
    formToText(); CF.text = setLocationTag(CF.text, la, lo); $('#cfText').value = CF.text; cfDirty();
    $('#pickDlg').close(); toast('Position set: ' + la.toFixed(5) + ', ' + lo.toFixed(5) + ' (' + toGrid(la, lo) + '). Save to keep it.');
  }
};
$('#bPickMap').onclick = () => PICK.open();
// 3.38: the weather station is at the station unless you say it's somewhere else
document.addEventListener('change', e => { if (e.target.name === 'wxsAt') $('#wxsElse').hidden = e.target.value !== 'else'; });
$('#wxsPick').onclick = () => { const sp = $('#wxsStnPos').textContent; PICK.open({title:'Where the weather station is', lat:$('#wxsLat').value || $('#bLat').value, lon:$('#wxsLon').value || $('#bLon').value, onUse:(la, lo) => { $('#wxsLat').value = la.toFixed(5); $('#wxsLon').value = lo.toFixed(5); toast('Weather station position set. Save to keep it.'); }}); };
$('#wxsFindGo').onclick = () => findLocation($('#wxsFind').value, $('#wxsFindOut'), (la, lo) => { $('#wxsLat').value = la.toFixed(5); $('#wxsLon').value = lo.toFixed(5); toast('Weather station position set. Save to keep it.'); });
$('#wxsFind').onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); $('#wxsFindGo').click(); } };
$('#pickUse').onclick = () => PICK.use();
$('#pickCancel').onclick = () => $('#pickDlg').close();

/* ================================================ PLAIN-ENGLISH ERRORS */
const ERR = {
  seen: {},
  count(){ return Object.keys(this.seen).length; },
  clear(){ this.seen = {}; $('#errCards').innerHTML = ''; },
  add(id, title, body, raw, btn, action){
    if (this.seen[id]) return; this.seen[id] = 1;
    const d = document.createElement('div'); d.className = 'errcard';
    d.innerHTML = `<span class="ic">!</span><div style="flex:1"><b>${esc(title)}</b><p class="eb">${body}</p>${raw?`<div class="raw">Dire Wolf said: ${esc(raw)}</div>`:''}<div class="row">${btn?`<button class="btn sm primary">${esc(btn)}</button>`:''}<button class="btn sm" type="button" data-report>Copy a problem report</button><button class="btn sm" type="button" data-issue="problem">Report it</button><button class="btn sm ghost" data-x>Dismiss</button></div></div>`;
    if (btn) d.querySelector('.btn.primary').onclick = action;
    d.querySelector('[data-x]').onclick = () => d.remove();
    $('#errCards').appendChild(d);
    if (!$('section[data-page="station"]').classList.contains('on')) toast(title+'. See Station for the fix.', true);
    const w = $('#wErr'); if (w && $('#wiz').classList.contains('show')) w.innerHTML = $('#errCards').innerHTML;
  },
  check(t){
    let m;
    const toSetup = () => { go('setup'); setTimeout(() => $('#rsPanel').scrollIntoView({block:'start'}), 50); };
    if ((m = /^KISS TNC: couldn't open (\S+): (.*)$/i.exec(t))) {
      m[2] = m[2].replace(/\.?\s*Check the COM port.*$/, '');
      const busy = /denied|in use|busy/i.test(m[2]), gone = /does not exist|not found|cannot find|no such/i.test(m[2]);
      this.add('kissopen', 'The KISS TNC on ' + m[1] + ' didn\'t open', (gone ? m[1] + ' isn\'t on this computer right now: check the TNC is plugged in and its driver is installed, or pick another COM port.'
        : busy ? 'Another program has ' + m[1] + ' open (YAAC, a terminal program like PuTTY, or a second CommsUnit). Close it, then start APRS again.'
        : 'Windows said: ' + esc(m[2]) + '. Check the COM port and baud rate.'), '', 'Open TNC settings', () => { go('setup'); setTimeout(() => { const p = $('#tncPanel'); if (p) p.scrollIntoView({block:'start'}); }, 50); });
      return;
    }
    // Dire Wolf lists the sound devices and stars the ones it uses. A list with no star means no sound card is set,
    // so it's using the Windows default devices: usually the PC speakers and a webcam microphone.
    if (/^Available audio (input|output) devices for (receive|transmit)/i.test(t)) { this.devList = /output/i.test(t) ? 'out' : 'in'; this.devStar = this.devStar || {}; this.devStar[this.devList] = false; return; }
    if (this.devList) {
      if (/^\s*\*?\s*\d+:\s/.test(t)) { if (/^\s*\*/.test(t)) this.devStar[this.devList] = true; return; }
      const none = Object.entries(this.devStar).filter(([k, v]) => !v).map(([k]) => k); this.devList = null; this.devStar = {};
      if (none.length) this.add('audiodefault', 'No sound card is chosen, so Dire Wolf is using the Windows default', 'The configuration doesn\'t name the radio\'s sound card, so Dire Wolf ' + (none.includes('out') ? '<b>transmits to the Windows default output (usually the PC speakers), not the radio</b>' : '') + (none.length === 2 ? ', and ' : '') + (none.includes('in') ? 'listens to the Windows default input (often a webcam or headset microphone)' : '') + '. Choose the radio\'s sound card under Radio and interface, then start APRS again.', '', 'Choose the sound card', () => { go('setup'); setTimeout(() => { try { CFM.reveal($('#rsPanel')); $('#rsPanel').scrollIntoView({block:'start'}); } catch(e){ QUIET(e); } }, 80); });
    }
    if (/Terminating after audio device \d+ input failure|Timeout waiting for input from audio device|Audio output failure waiting for buffer|audio out write error/i.test(t))
      this.add('audiolost', 'Dire Wolf lost the sound card', AUDIO_LOST_WHY + (APPSET.autoRestart===false ? ' Turn on automatic restarts under App behavior to have CommsUnit start it again.' : ' CommsUnit restarts Dire Wolf automatically.'), t, 'Show Dire Wolf\'s log', openDwLog);
    else if (/does not support HAMLIB/i.test(t))
      this.add('hamlib', 'This configuration uses hamlib, which the Windows Dire Wolf doesn\'t have', 'A <span class="mono">PTT RIG</span> line stops Dire Wolf on Windows. Pick your radio under Radio and interface; most radios can be keyed through their USB COM port instead.', t, 'Choose your radio', toSetup);
    else if (/(doesn't|does not|didn't|did not) match any of the (input|output|audio)? ?devices|not found.*using (the )?default|using (the )?(windows )?default (audio|sound|input|output)/i.test(t))
      this.add('audiodefault', 'Dire Wolf couldn\'t find the radio\'s sound card, so it\'s using the Windows default', 'The sound card named in the configuration isn\'t among the devices Windows has now, so Dire Wolf fell back to the Windows default, usually the PC speakers. <b>Packets you send go to the speakers, not the radio.</b> Windows often renames a USB sound card when it\'s plugged into a different USB port (for example adding "2- " to the name). Choose the radio\'s sound card again under Sound card.', t, 'Choose the sound card', () => { go('setup'); setTimeout(() => { try { CFM.reveal($('#rsPanel')); $('#rsPanel').scrollIntoView({block:'start'}); } catch(e){ QUIET(e); } }, 80); });
    else if (/Could not open audio device|Pointless to continue without audio|audio device.*(not found|could not|can't)|(no|couldn't find|could not find).*audio device/i.test(t))
      this.add('audio', 'Dire Wolf couldn\'t open the sound card', 'The sound device in the configuration isn\'t connected, is turned off, or is being used by another program. Plug in and turn on the radio or interface, then check the sound card choice.', t, 'Check the sound card', toSetup);
    else if (/GPS/i.test(t) && (m = /(COM\d+|\/dev\/\S+)/i.exec(t)) && /could not|can't|cannot|unable|failed|error/i.test(t))
      this.seen['gps:'+m[1].replace(/\.$/,'').toUpperCase()] = 1, this.add('gps', 'Dire Wolf couldn\'t open '+m[1].replace(/\.$/,'').toUpperCase()+' for the GPS', 'The GPS isn\'t plugged in, is on a different COM port, or another program (mapping or GPS software) is using it. Tracker beacons won\'t go out until Dire Wolf can read the GPS.', t, 'Check the GPS port', () => { go('setup'); setTimeout(() => $('#bcnPanel').scrollIntoView({block:'start'}), 50); });
    else if (/GPS must be configured to use TBEACON/i.test(t)) { /* follows the GPS port error above */ }
    else if ((m = /(COM\d+)/i.exec(t)) && /could not|can't|cannot|unable|failed|error|access/i.test(t)) {
      // Dire Wolf prints a generic "could not open serial port" before saying what the port was for, so wait a moment.
      const port = m[1].toUpperCase(), line = t;
      const addPtt = () => { if (!this.seen['gps:'+port]) this.add('serial', 'Dire Wolf couldn\'t open '+port+' for push to talk', 'Another program may already be using that port, such as radio control software (Flrig, Ham Radio Deluxe, the radio maker\'s app), or the cable isn\'t plugged in. Close the other program or pick the right port.', line, 'Check push to talk', toSetup); };
      if (/PTT/i.test(t)) addPtt(); else setTimeout(addPtt, 600);
    }
    else if (/(bind|address already in use|already in use|only one usage of each socket)/i.test(t) || (/port\s+\d{3,5}/i.test(t) && /(in use|could not|can't|unable|error)/i.test(t) && !/serial|COM\d/i.test(t)))
      this.add('netport', 'A network port Dire Wolf needs is already in use', 'Another program, or another copy of Dire Wolf, is using the KISS or AGW port. Close it, or pick different ports under Client ports in Configuration.', t, 'Change the ports', () => { go('setup'); setTimeout(() => $('#cKISSPORT').scrollIntoView({block:'center'}), 50); });
    else if (/(could not|can't|cannot|unable to) open.*(config|\.conf)/i.test(t))
      this.add('conf', 'Dire Wolf couldn\'t find its configuration file', 'The file chosen in Start options isn\'t in the Dire Wolf folder. Pick another file or create one in Configuration.', t, 'Open Configuration', () => go('setup'));
    else if ((m = /^Config file line (\d+):\s*(.*)$/i.exec(t)))
      this.add('line'+m[1], 'Problem on line '+m[1]+' of the configuration', esc(m[2]) + (/hamlib/i.test(m[2]) ? '' : ' Dire Wolf may ignore the line or stop.'), '', 'Show the line', () => showConfLine(+m[1]));
    else if (/CM108|HID/i.test(t) && /could not|can't|cannot|unable|failed|error|not found/i.test(t))
      this.add('cm108', 'Dire Wolf couldn\'t use the USB sound adapter\'s PTT pin', 'Not every USB sound adapter has a PTT pin wired to the radio. Check the list of USB sound adapters in Configuration and use Test PTT.', t, 'Show USB sound adapters', showAdapters);
  }
};
function showConfLine(n){
  go('setup');
  setTimeout(() => {
    $$('.tab[data-cftab]').find(b => b.dataset.cftab==='raw').click(); $('#cfHideComments').checked = false; cfActiveView();
    const ta = $('#cfText'), lines = ta.value.split('\n'); let pos = 0; for (let i=0;i<n-1 && i<lines.length;i++) pos += lines[i].length+1;
    ta.focus(); ta.setSelectionRange(pos, pos + (lines[n-1]||'').length);
    ta.scrollTop = Math.max(0, (n-6) * 19.5);
  }, 300);
}

/* ================================================ TRANSMIT TEST */
async function txTest(stateEl){
  const say = (t, cls) => { stateEl.innerHTML = t; stateEl.style.color = cls==='bad' ? 'var(--red)' : cls==='ok' ? 'var(--green)' : ''; };
  if (!CF.loaded) await CF.load();
  const call = (getDirective(CF.text,'MYCALL')||'').trim().toUpperCase();
  if (!call || /^N0CALL/.test(call)) { say('Set your callsign first.', 'bad'); return; }
  if (CF.text !== CF.saved) { await api('/api/write', {path:CF.file, text:CF.text, backup:true}); CF.saved = CF.text; cfDirty(); readStation(CF.text); }
  $('#optConf').value = CF.file; saveOpts();
  if (TNC.running && (CF.savedSinceStart || TNC.conf !== CF.file)) { say('Restarting APRS with your settings…'); await restartTnc(); }
  else if (!TNC.running) { say('Starting APRS…'); await startTnc(); }
  const st = await tncReady(30000);
  if (st === 'exited') { say('APRS stopped right after starting. ' + esc(startProblem()), 'bad'); return; }
  if (st === 'slow') { say('Dire Wolf is running but hasn\'t opened its KISS port yet. Wait a few seconds and try again.', 'bad'); return; }
  say('Sending…');
  const frame = call+'>APDW18:>CommsUnit transmit test';
  const seen = new Promise(res => { const f = p => { if (p.dir==='tx' && /transmit test/.test(p.raw)) { TNC.txWatch.splice(TNC.txWatch.indexOf(f),1); res(true); } }; TNC.txWatch.push(f); setTimeout(() => { const i = TNC.txWatch.indexOf(f); if (i>=0) TNC.txWatch.splice(i,1); res(false); }, 8000); });
  try { await new Promise(r => setTimeout(r, 300)); await sendQuiet(frame); } catch(e){ say(esc(e.message), 'bad'); return; }
  if (await seen) say('Sent. The radio should have transmitted for about a second. If its transmit light didn\'t come on, check push to talk and the settings on the radio.', 'ok');
  else say('Dire Wolf didn\'t report sending the packet. Check the Station console.', 'bad');
}
/* ---- hold-to-test transmitter: keyed until pressed again (direwolf -x) */
const HOLD = {job:null, active:false, stopping:false, started:0, wasRunning:false, btn:null, state:null, timer:null, segStart:0, mode:'a', error:false};
const HOLD_MAX = 5*60*1000;
function holdUi(){
  const on = HOLD.active;
  [['#txTest','#txTestState'],['#wTx','#wTxState']].forEach(([b]) => { const el = $(b); el.textContent = on ? 'Stop transmitting' : 'Test transmit'; el.classList.toggle('keyed', on); });
  $$('.txmode').forEach(x => x.disabled = on);
  $('#chipTx').style.display = on ? '' : 'none';
}
function holdSay(t, cls){ [$('#txTestState'), $('#wTxState')].forEach(el => { el.innerHTML = t; el.style.color = cls==='bad' ? 'var(--red)' : cls==='ok' ? 'var(--green)' : cls==='tx' ? 'var(--red)' : ''; }); }
async function holdLaunch(){
  HOLD.segStart = performance.now(); HOLD.error = false;
  const id = await start('direwolf', ['-t','0','-c', CF.file, '-x'+HOLD.mode]);
  HOLD.job = id;
  listen(id, 'direwolf', {
    line: t => { try { ERR.check(t); } catch(e){ QUIET(e); } if (/could not|can't|cannot|unable|error|failed/i.test(t) && !/gps_sock/i.test(t)) { HOLD.error = true; HOLD.lastErr = t; } },
    exit: code => {
      if (HOLD.job !== id) return;
      HOLD.job = null;
      const ranFor = performance.now() - HOLD.segStart;
      // Dire Wolf's tone runs about a minute and then ends normally: start another so the radio stays keyed.
      if (HOLD.active && !HOLD.stopping && !HOLD.error && code === 0 && ranFor >= 5000 && performance.now() - HOLD.started < HOLD_MAX) { holdLaunch(); return; }
      const failed = HOLD.active && !HOLD.stopping && (HOLD.error || code !== 0 || ranFor < 5000);
      holdFinish(failed ? 'Dire Wolf stopped transmitting right away. ' + esc(HOLD.lastErr ? 'It said: "' + HOLD.lastErr.trim() + '"' : (jobs[id]?.lines || []).filter(l => l.trim()).slice(-1).join(' ')) : null);
    }
  });
}
async function holdFinish(problem){
  clearInterval(HOLD.timer); HOLD.active = false; HOLD.stopping = false; holdUi();
  const secs = Math.round((performance.now() - HOLD.started)/1000);
  if (problem) holdSay(problem, 'bad');
  else holdSay('Stopped after ' + secs + ' s. ' + (performance.now() - HOLD.started >= HOLD_MAX ? 'The 5-minute safety limit was reached. ' : '') + 'If the radio didn\'t key up, check push to talk and the settings on the radio.', 'ok');
  if (HOLD.wasRunning) { HOLD.wasRunning = false; await startTnc(); }
}
async function holdToggle(modeSel){
  if (HOLD.active) {   // second press: unkey
    HOLD.stopping = true; holdSay('Unkeying…');
    if (HOLD.job) await api('/api/stop', {job:HOLD.job}).catch(()=>{});
    else holdFinish(null);
    return;
  }
  if (!CF.loaded) await CF.load();
  if (CF.text !== CF.saved) { try { await api('/api/write', {path:CF.file, text:CF.text, backup:true}); CF.saved = CF.text; cfDirty(); readStation(CF.text); } catch(e){ holdSay(esc(e.message), 'bad'); return; } }
  if (!getDirective(CF.text, 'PTT') && !getCatTag(CF.text) && !await ASK.yes('This configuration has no push to talk line, so only VOX can key the radio. Transmit anyway?')) return;
  HOLD.mode = modeSel.value; HOLD.active = true; HOLD.stopping = false; HOLD.started = performance.now(); HOLD.lastErr = null; holdUi();
  HOLD.wasRunning = TNC.running;
  if (TNC.running) { holdSay('Pausing the TNC…'); await stopTnc(); await new Promise(r => setTimeout(r, 300)); }
  try { await holdLaunch(); } catch(e){ holdFinish(esc(e.message)); return; }
  HOLD.timer = setInterval(() => {
    const ms = performance.now() - HOLD.started, left = HOLD_MAX - ms;
    if (left <= 0 && !HOLD.stopping) { HOLD.stopping = true; if (HOLD.job) api('/api/stop', {job:HOLD.job}).catch(()=>{}); return; }
    const t = Math.floor(ms/60000) + ':' + String(Math.floor(ms/1000)%60).padStart(2,'0');
    if (!HOLD.stopping) holdSay('<b>Transmitting ' + t + '</b>' + (HOLD.mode==='a' ? ' with test tones' : ', push to talk only') + '. Press <b>Stop transmitting</b> to unkey.', 'tx');
  }, 500);
}
$('#txTest').onclick = e => { e.preventDefault(); holdToggle($('#txMode')); };

/* ================================================ APP SETTINGS */
let APPSET = {};
async function loadAppSettings(){
  try { APPSET = await api('/api/settings'); } catch(e){ return; }
  $('#setClose').value = APPSET.keepRunning ? 'keep' : 'stop'; $('#setAuto').checked = APPSET.autoStart; $('#setRestart').checked = APPSET.autoRestart !== false; $('#setLogin').checked = APPSET.runAtLogin;
  UNITS = APPSET.units || 'mi'; $('#setUnits').value = UNITS;
  CLOCK.fmt = APPSET.clock || '24'; CLOCK.utc = APPSET.clockUtc !== false; CLOCK.secs = APPSET.clockSecs !== false; CLOCK.load(APPSET.clocks); $('#setClock').value = CLOCK.fmt; $('#setUtc').checked = CLOCK.utc; CLOCK.tick(); PURPOSE.render();
  INC.sync(APPSET.formInc); FMPICK.sync(APPSET.formFavs); $('#setDemo').checked = !!APPSET.showDemo; NAVM.demo(!!APPSET.showDemo);
}
async function saveAppSetting(o){ try { APPSET = await api('/api/settings', o); toast('Saved'); } catch(e){ toast(e.message, true); } }
$('#setClose').onchange = () => saveAppSetting({keepRunning: $('#setClose').value==='keep'});
$('#setAuto').onchange = () => saveAppSetting({autoStart: $('#setAuto').checked});
$('#setRestart').onchange = () => saveAppSetting({autoRestart: $('#setRestart').checked});
$('#setClock').onchange = () => { CLOCK.fmt = $('#setClock').value; CLOCK.tick(); saveAppSetting({clock: CLOCK.fmt}); };
$('#setDemo').onchange = () => { NAVM.demo($('#setDemo').checked); saveAppSetting({showDemo: $('#setDemo').checked}); };
$('#setUtc').onchange = () => { CLOCK.utc = $('#setUtc').checked; CLOCK.tick(); saveAppSetting({clockUtc: CLOCK.utc}); };
// 3.48.0: a clock, local time, 24- or 12-hour (App behavior), at the top and on the map (useful in full screen)
// 3.62.0: bigger, with UTC under it and up to three more time zones next to it, chosen in the menu it opens
const CLOCK = {
  fmt:'24', utc:true, secs:true, list:[], max:3, fs:{}, btn:null,
  US:[['America/New_York','Eastern'],['America/Chicago','Central'],['America/Denver','Mountain'],['America/Phoenix','Arizona'],['America/Los_Angeles','Pacific'],['America/Anchorage','Alaska'],['Pacific/Honolulu','Hawaii'],['America/Puerto_Rico','Puerto Rico'],['Pacific/Guam','Guam']],
  WORLD:[['Europe/London','London'],['Europe/Berlin','Berlin'],['Asia/Tokyo','Tokyo'],['Australia/Sydney','Sydney'],['Pacific/Auckland','Auckland']],
  f(o){ const k = JSON.stringify(o); return this.fs[k] || (this.fs[k] = new Intl.DateTimeFormat(o.en ? 'en-US' : [], o)); },   // kept: making one each second is slow
  utcText(d, secs){ return this.utc && this.fmt !== 'off' ? d.toISOString().slice(11, secs ? 19 : 16) + ' UTC' : ''; },   // 3.49.0, always 24-hour
  text(d, secs, z){ if (this.fmt === 'off') return ''; const h = this.fmt === '12'; return this.f({hour: h ? 'numeric' : '2-digit', minute:'2-digit', second: secs ? '2-digit' : undefined, hourCycle: h ? 'h12' : 'h23', timeZone:z}).format(d); },
  date(d, z){ return this.f({weekday:'long', month:'long', day:'numeric', timeZone:z}).format(d); },
  dif(d, z){ return this.date(d, z) === this.date(d) ? '' : ' ' + this.f({weekday:'short', timeZone:z}).format(d); },   // the day, when it's another one there
  off(d, z){   // how far ahead or behind, in words
    const at = t => { const p = {}; this.f({en:1, timeZone:t, hourCycle:'h23', year:'numeric', month:'numeric', day:'numeric', hour:'numeric', minute:'numeric'}).formatToParts(d).forEach(x => p[x.type] = +x.value); return Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute); };
    const h = (at(z) - at()) / 36e5, n = Math.abs(h); return !h ? 'Same time as you' : +n.toFixed(2) + (n === 1 ? ' hour ' : ' hours ') + (h > 0 ? 'ahead of you' : 'behind you');
  },
  load(t){ let l = []; try { l = JSON.parse(t || '[]'); } catch(e){ QUIET(e); }
    this.list = (Array.isArray(l) ? l : []).filter(c => { try { return !!c && typeof c.z === 'string' && !!this.f({timeZone:c.z, hour:'numeric'}); } catch(e){ QUIET(e); return false; } }).slice(0, this.max).map(c => ({z:c.z, n:String(c.n || c.z).slice(0, 20)})); },
  tick(){
    const d = new Date(), t = this.text(d, this.secs), u = this.utcText(d, this.secs), c = $('#chipClock'), ap = x => esc(x).replace(/\s([AP]M)$/i, '<small>$1</small>');
    if (c) {
      const h = `<span class="ck"><b>${ap(t)}</b>${u ? `<span class="utc">${u + this.dif(d, 'UTC')}</span>` : ''}</span>` + this.list.map(x => `<span class="ck x"><b>${ap(this.text(d, false, x.z))}</b><span>${esc(x.n) + this.dif(d, x.z)}</span></span>`).join('') + '<span class="car" aria-hidden="true">▾</span>', tip = ['Local time · ' + this.date(d)].concat(u ? 'UTC · ' + this.date(d, 'UTC') : [], this.list.map(x => x.n + ' · ' + this.date(d, x.z)), 'Click to add or change clocks').join('\n');
      [c, document.getElementById('mapClock')].forEach(e => { if (e) { e.innerHTML = h; e.hidden = !t; e.title = tip; } }); MAPEDGE.fit();   // 3.63.0: the same clock on the map, while the top bar isn't there
      if (!t && !$('#clockMenu').hidden) this.open(false);
    }
    $$('#clockMenu [data-ckt]').forEach(e => { const z = e.dataset.ckt; e.textContent = z === 'UTC' ? d.toISOString().slice(11, 16) + this.dif(d, 'UTC') : this.text(d, false, z || undefined) + (z ? this.dif(d, z) : ''); });
  },
  async save(o){ this.tick(); this.place(); try { APPSET = await api('/api/settings', o); } catch(e){ toast(e.message, true); } },
  saveList(){ return this.save({clocks: JSON.stringify(this.list)}); },
  menu(){
    const d = new Date(), full = this.list.length >= this.max, o = l => l.map(([z, n, t]) => `<option value="${esc(z)}" data-n="${esc(n)}">${esc(t || n)}</option>`).join('');
    const every = (Intl.supportedValuesOf ? Intl.supportedValuesOf('timeZone') : []).map(z => [z, z.split('/').pop().replace(/_/g, ' '), z.replace(/_/g, ' ')]);
    $('#clockMenu').innerHTML = `<h2>Clocks</h2><div class="ckrow"><div class="n">Local<small>This computer's time</small></div><span class="t" data-ckt=""></span></div>
      <div class="ckrow"><label class="check n"><input type="checkbox" id="ckUtc"${this.utc ? ' checked' : ''}> Show UTC under local time</label><span class="t" data-ckt="UTC"></span></div>`
      + `<div class="ckrow"><label class="check n"><input type="checkbox" id="ckSecs"${this.secs ? ' checked' : ''}> Show seconds</label></div>`
      + this.list.map((c, i) => `<div class="ckrow"><div class="n"><input type="text" maxlength="20" data-ckn="${i}" value="${esc(c.n)}" aria-label="Name of clock ${i + 1}"><small>${this.off(d, c.z)}</small></div><span class="t" data-ckt="${esc(c.z)}"></span><button class="btn sm" type="button" data-ckup="${i}" title="Move it left" aria-label="Move ${esc(c.n)} left"${i ? '' : ' disabled'}>↑</button><button class="btn sm" type="button" data-ckx="${i}" title="Remove it" aria-label="Remove ${esc(c.n)}">✕</button></div>`).join('')
      + `<label class="l" for="ckAdd">Add a clock</label><select id="ckAdd"${full ? ' disabled' : ''}><option value="">${full ? 'Three is the most: remove one first' : 'Choose a time zone…'}</option><optgroup label="United States">${o(this.US)}</optgroup><optgroup label="World">${o(this.WORLD)}</optgroup><optgroup label="Every time zone">${o(every)}</optgroup></select>
      <label class="l" for="ckFmt">Time format</label><select id="ckFmt"><option value="24">24-hour (18:05)</option><option value="12">12-hour (6:05 PM)</option></select><p class="hint" style="margin:8px 0 0">UTC is always 24-hour. Daylight saving time is handled for every zone.</p>`;
    $('#ckFmt').value = this.fmt; this.tick(); this.place();
  },
  place(){ const m = $('#clockMenu'); if (m.hidden) return; const r = (this.btn || $('#chipClock')).getBoundingClientRect(), y = r.bottom + 6; m.style.top = y + 'px'; m.style.maxHeight = Math.max(160, innerHeight - y - 8) + 'px'; m.style.left = Math.max(8, Math.min(r.left + (r.width - m.offsetWidth) / 2, innerWidth - m.offsetWidth - 8)) + 'px'; },
  open(on, btn){ const m = $('#clockMenu'); this.btn = btn || this.btn || $('#chipClock'); m.hidden = !on; $$('#chipClock, #mapClock').forEach(b => b.setAttribute('aria-expanded', String(!!on && b === this.btn))); if (on) this.menu(); },
  click(btn){ this.open($('#clockMenu').hidden, btn); if (!$('#clockMenu').hidden) $('#ckUtc').focus(); }
};
// 3.63.0: keeps what sits along the map's edges apart: the clock and the notices under it at the top, the favorite switches
// between the weather button and the color key at the bottom (above them when there's no room), and info windows clear of both.
const MAPEDGE = {
  fit(){
    const box = $('#mapBox'), f = $('#mapFav'), c = $('#mapClock'); if (!box || !f || !box.offsetWidth || !MAP.map) return;
    const w = box.clientWidth, base0 = c && c.offsetHeight ? c.offsetTop + c.offsetHeight + 8 : 12, tb = $('#mapTabs'), base = tb && tb.offsetHeight ? base0 + tb.offsetHeight + 8 : base0, pb = $('#mapBox .playbar'), b = $('#mapBox .wxbadge'), k = $('#mapBox .wxkey'), o = box.getBoundingClientRect();
    box.style.setProperty('--mtabs', base0 + 'px'); box.style.setProperty('--mbar', base + 'px'); const top = pb && pb.offsetHeight ? base + pb.offsetHeight + 8 : base;
    if (b) { const kr = k && k.getBoundingClientRect(), br = b.getBoundingClientRect(), mb = kr && br.right + 8 > kr.left ? Math.round(o.bottom - kr.top) + 8 + 'px' : ''; if (b.style.marginBottom !== mb) b.style.marginBottom = mb; }   // a narrow map: the weather button goes above the color key
    const l = b ? b.getBoundingClientRect().right - o.left + 10 : 10, r = k ? o.right - k.getBoundingClientRect().left + 10 : 10, room = w - 2 * Math.max(l, r), need = [...f.children].reduce((n, x) => n + x.offsetWidth + 6, -6);
    const up = room < Math.min(need, 330), over = Math.max(b ? o.bottom - b.getBoundingClientRect().top : 0, k ? o.bottom - k.getBoundingClientRect().top : 0) + 8;
    const set = (e, p, v) => { if (e.style.getPropertyValue(p) !== v) e.style.setProperty(p, v); };
    set(f, 'max-width', (up ? w - 20 : room) + 'px'); set(f, 'bottom', (up ? over : 24) + 'px');
    const bot = f.children.length ? (up ? over : 24) + f.offsetHeight + 8 : 34; set(box, '--mtop', top + 'px'); set(box, '--mbot', bot + 'px');
    this.top = top > 12 ? top : 5; this.bottom = bot; const d = L.Popup.prototype.options; d.autoPanPaddingTopLeft = [5, this.top]; d.autoPanPaddingBottomRight = [5, Math.min(bot, 90)];
  }
};
$('#chipClock').onclick = () => CLOCK.click($('#chipClock'));
document.addEventListener('fullscreenchange', () => { CLOCK.open(false); setTimeout(() => MAPEDGE.fit(), 200); });
window.addEventListener('resize', () => MAPEDGE.fit());
// The map ends at the window's bottom edge however tall the top bar is (its chips can take two rows)
new ResizeObserver(() => { const y = Math.round($('#scroller').getBoundingClientRect().top) + 'px', s = document.documentElement.style; if (s.getPropertyValue('--toph') === y) return; s.setProperty('--toph', y); try { if (MAP.map) MAP.map.invalidateSize(); } catch(e){ QUIET(e); } }).observe($('#scroller'));
$('#clockMenu').addEventListener('input', e => { const i = e.target.dataset.ckn; if (i != null) { CLOCK.list[i].n = e.target.value; CLOCK.tick(); } });
$('#clockMenu').addEventListener('change', e => { const t = e.target;
  if (t.dataset.ckn != null) { const c = CLOCK.list[t.dataset.ckn]; if (!c.n.trim()) t.value = c.n = c.z.split('/').pop().replace(/_/g, ' ').slice(0, 20); CLOCK.saveList(); }
  else if (t.id === 'ckUtc') { CLOCK.utc = $('#setUtc').checked = t.checked; CLOCK.save({clockUtc: CLOCK.utc}); }
  else if (t.id === 'ckSecs') { CLOCK.secs = t.checked; CLOCK.save({clockSecs: CLOCK.secs}); }
  else if (t.id === 'ckFmt') { CLOCK.fmt = $('#setClock').value = t.value; CLOCK.save({clock: CLOCK.fmt}); }
  else if (t.id === 'ckAdd' && t.value) { CLOCK.list.push({z:t.value, n:t.selectedOptions[0].dataset.n.slice(0, 20)}); CLOCK.menu(); $('#clockMenu [data-ckn="' + (CLOCK.list.length - 1) + '"]').focus(); CLOCK.saveList(); } });
$('#clockMenu').addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; const l = CLOCK.list;
  if (b.dataset.ckx != null) l.splice(+b.dataset.ckx, 1); else { const i = +b.dataset.ckup; [l[i - 1], l[i]] = [l[i], l[i - 1]]; }
  CLOCK.menu(); $('#ckAdd').focus(); CLOCK.saveList(); });
document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#clockMenu').hidden) { CLOCK.open(false); CLOCK.btn.focus(); e.stopImmediatePropagation(); } }, true);
document.addEventListener('pointerdown', e => { if (!$('#clockMenu').hidden && !e.target.closest('#clockMenu,#chipClock,#mapClock')) CLOCK.open(false); }, true);
window.addEventListener('resize', () => CLOCK.place());
setInterval(() => CLOCK.tick(), 1000); CLOCK.tick();
$('#setDwLog').onclick = e => { e.preventDefault(); openDwLog(); };
// 3.33.1: CommsUnit's own log, newest at the bottom
const APPLOG = {
  text:'', path:'',
  async load(){ try { const r = await api('/api/applog'); this.text = r.text || ''; this.path = r.path || ''; } catch(e){ this.text = 'Couldn\'t read the log: ' + e.message; } this.show(); },
  show(){ const q = $('#logFind').value.trim().toLowerCase(), lines = this.text.split('\n'), out = q ? lines.filter(l => l.toLowerCase().includes(q)) : lines;
    $('#logText').textContent = out.join('\n') || (q ? 'No lines with that.' : 'The log is empty.'); $('#logPath').textContent = this.path ? 'The last part of ' + this.path + (q ? ' · ' + out.length + ' line' + (out.length === 1 ? '' : 's') + ' shown' : '') : '';
    const t = $('#logText'); t.scrollTop = t.scrollHeight; },
  open(){ $('#logDlg').showModal(); this.load(); }
};
// 3.60.0: everything useful for finding a problem, as text to look over, copy or save. Passwords and keys are left out by CommsUnit.
const REPORT = {
  async open(){ $('#repDlg').showModal(); await this.fill($('#repText')); },
  async fill(t){
    t.value = 'Putting it together…';
    try { const r = await api('/api/report'), q = QUIET.list(); t.value = r.text + '\n== Noticed in this window (' + navigator.userAgent.replace(/^.*?(Edg|Chrome|Firefox)\/(\d+).*$/, '$1 $2') + ', page ' + (($('section[data-page].on') || {dataset:{}}).dataset.page || '?') + ', ' + innerWidth + ' x ' + innerHeight + ')\n' + (q.length ? q.slice(0, 60).map(x => x.n + ' x  ' + new Date(x.t).toLocaleTimeString() + '  line ' + x.at + '  ' + x.m).join('\n') : 'Nothing') + '\n'; t.scrollTop = 0; }
    catch(e){ t.value = 'Couldn\'t make the report: ' + e.message; }
  }
};
// 3.61.0: Feedback opens CommsUnit's public GitHub page with the form filled in; the person sends it from there with their own
// account, so CommsUnit holds no GitHub key. Windows can't open a very long address, so the report goes by the clipboard.
const ISSUE = {
  HOME:'https://github.com/WA7JH/commsunit/issues/new', MAX:1900, clip:'',
  kind(){ return $('#issDlg [name=issK]:checked').value; },
  // For everyone's eyes: network addresses, email addresses and names of computers go too.
  mask(t){
    return String(t).replace(/\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b/g, (m, a, b, c, d) => [a, b, c, d].some(x => +x > 255) || a === '127' || m === '0.0.0.0' ? m : '[address]')
      .replace(/\b(?:[0-9a-f]{1,4}:){4,}:?[0-9a-f]{0,4}\b/gi, '[address]').replace(/\bfe80::[0-9a-f:%]+/gi, '[address]')
      .replace(/[\w.+-]+@[\w-]+\.[\w.-]+/g, '[email]').replace(/\b[\w-]+\.(?:local|lan|home|internal|localdomain)\b/gi, '[computer]');
  },
  async open(kind){
    if ($('#repDlg').open) $('#repDlg').close();
    $$('#issDlg [name=issK]').forEach(x => x.checked = x.value === kind); ['#issTitle', '#issWhat', '#issMore'].forEach(i => $(i).value = ''); $('#issRep').checked = true;
    $('#issForm').hidden = false; $('#issDone').hidden = true; this.words(); $('#issDlg').showModal(); $('#issTitle').focus();
    const t = $('#issRepText'); await REPORT.fill(t); t.value = this.mask(t.value);
  },
  words(){ const p = this.kind() === 'problem'; $('#issWhatL').textContent = p ? 'What happened? The exact words of any message help.' : 'What would you like CommsUnit to do?'; $('#issMoreL').textContent = p ? 'What did you expect instead?' : 'When would you use it?'; $('#issRepBox').hidden = !p; },
  text(){
    const p = this.kind() === 'problem', rep = p && $('#issRep').checked ? '\n\n' + $('#issRepText').value : '';
    return $('#issTitle').value.trim() + '\n\n' + $('#issWhatL').textContent + '\n' + $('#issWhat').value.trim() + '\n\n' + $('#issMoreL').textContent + '\n' + $('#issMore').value.trim() + '\n\nCommsUnit ' + (INFO.studioVersion || '') + rep;
  },
  // The form's address, with what's typed cut to what fits. cut says something didn't.
  url(){
    const p = this.kind() === 'problem', f = {template:p ? 'problem.yml' : 'idea.yml', title:$('#issTitle').value.trim(), version:String(INFO.studioVersion || '')}, what = $('#issWhat').value.trim(), more = $('#issMore').value.trim(), key = p ? 'expected' : 'why';
    const make = (w, m) => this.HOME + '?' + Object.entries({...f, what:w, [key]:m}).filter(x => x[1]).map(([k, v]) => k + '=' + encodeURIComponent(v)).join('&');
    let w = [...what], m = [...more]; while (make(w.join(''), m.join('')).length > this.MAX && (w.length || m.length)) { const x = m.length > w.length ? m : w; x.length = Math.max(0, x.length - 20); }
    return {url:make(w.join(''), m.join('')), cut:w.join('') !== what || m.join('') !== more};
  },
  async copy(){ try { await navigator.clipboard.writeText(this.clip); return true; } catch(e){ const t = document.createElement('textarea'); t.value = this.clip; $('#issDlg').appendChild(t); t.select(); const ok = document.execCommand('copy'); t.remove(); return ok; } },
  async send(){
    const u = this.url(), p = this.kind() === 'problem', rep = p && $('#issRep').checked;
    this.clip = u.cut ? this.text() : rep ? $('#issRepText').value : ''; const ok = !this.clip || await this.copy();
    $('#issDoneP').textContent = 'GitHub is opening in your browser; sign in if it asks. ' + (!this.clip ? '' : !ok ? 'The rest couldn\'t be copied: press Copy it again, then ' : u.cut ? 'What you wrote was too long to send along, so all of it is copied: ' : 'The problem report is copied: ')
      + (this.clip ? 'click in the box called ' + (p ? 'Problem report' : 'What would you like CommsUnit to do?') + ' and press Ctrl+V. ' : '') + 'Look it over, then press the green button to send it.';
    $('#issForm').hidden = true; $('#issDone').hidden = false; $('#issAgain').hidden = !this.clip; $('#issOk').focus();
    openThing(u.url);
  }
};
document.addEventListener('click', e => { const b = e.target.closest('[data-issue]'); if (b) { e.preventDefault(); ISSUE.open(b.dataset.issue); } });
$('#issForm').addEventListener('submit', e => { e.preventDefault(); ISSUE.send(); });
$('#issForm').addEventListener('change', e => { if (e.target.name === 'issK') ISSUE.words(); });
$('#issNo').onclick = $('#issOk').onclick = () => $('#issDlg').close();
$('#issAgain').onclick = async () => toast(await ISSUE.copy() ? 'Copied.' : 'Couldn\'t copy it. Use Save as a file instead.');
$('#issSave').onclick = () => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([ISSUE.text()], {type:'text/plain'})); a.download = 'CommsUnit feedback.txt'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000); };
document.addEventListener('click', e => { if (e.target.closest('[data-report]')) { e.preventDefault(); REPORT.open(); } });
$('#repCopy').onclick = async () => { const t = $('#repText'); try { await navigator.clipboard.writeText(t.value); } catch(e){ t.select(); document.execCommand('copy'); } $('#repCopy').textContent = 'Copied'; setTimeout(() => $('#repCopy').textContent = 'Copy', 2000); };
$('#repSave').onclick = () => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([$('#repText').value], {type:'text/plain'})); a.download = 'CommsUnit problem report.txt'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000); };
$('#setAppLog').onclick = e => { e.preventDefault(); APPLOG.open(); };
$('#logRef').onclick = () => APPLOG.load();
$('#logFind').oninput = () => APPLOG.show();
$('#logCopy').onclick = async () => { try { await navigator.clipboard.writeText($('#logText').textContent); toast('Copied.'); } catch(e){ toast('Couldn\'t copy: select the text and press Ctrl+C.', true); } };
$('#logOpen').onclick = () => { if (APPLOG.path) openThing(APPLOG.path, true); };
$('#logClose').onclick = () => $('#logDlg').close();
$('#setLogin').onchange = () => { saveAppSetting({runAtLogin: $('#setLogin').checked}); if ($('#setLogin').checked && $('#setClose').value!=='keep') { $('#setClose').value='keep'; saveAppSetting({keepRunning:true}); } };
$('#setUnits').onchange = () => { UNITS = $('#setUnits').value; saveAppSetting({units: UNITS}); loadMapPrefs(); ISF.apply(); rerenderTraffic(); renderHeard(); };

/* ================================================ CONNECT APPS */
function confPort(key, def){ const src = CF.loaded ? CF.text : (window._bootConf||''); const v = getDirective(src, key); return v && /^\d+$/.test(v.trim()) ? v.trim() : def; }
function renderApps(){
  const kiss = TNC.facts.kiss || confPort('KISSPORT','8001'), agw = TNC.facts.agw || confPort('AGWPORT','8000');
  $('#appKiss').textContent = kiss; $('#appKissCopy').dataset.copy = kiss; $('#appAgw').textContent = agw; $('#appAgwCopy').dataset.copy = agw;
  const rows = [
    ['APRSIS32', 'A KISS port over TCP/IP, host 127.0.0.1', kiss],
    ['YAAC', 'A port of type KISS over TCP/IP, host 127.0.0.1', kiss],
    ['PinPoint APRS', 'KISS over TCP, host 127.0.0.1', kiss],
    ['Winlink Express (packet sessions)', 'The KISS TNC type over TCP, host 127.0.0.1', kiss],
    ['Xastir', 'Networked KISS TNC, host 127.0.0.1', kiss],
    ['UI-View32', 'AGWPE, host 127.0.0.1', agw],
    ['Outpost PMM', 'AGWPE, host 127.0.0.1', agw],
    ['Other AGWPE programs', 'AGWPE, host 127.0.0.1', agw],
  ];
  $('#appRows').innerHTML = rows.map(r => `<tr><td><b>${esc(r[0])}</b></td><td>${esc(r[1])}</td><td class="mono">${esc(r[2])} <button class="copy" data-copy="${esc(r[2])}">Copy</button></td></tr>`).join('');
}

