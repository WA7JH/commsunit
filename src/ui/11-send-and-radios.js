/* ================================================ SEND (via kissutil) */
const KSEND = {job:null};
async function ensureSender(){
  if (KSEND.job && !jobs[KSEND.job]?.done) return KSEND.job;
  if (!TNC.running) throw new Error('Start APRS first.');
  const id = await start('kissutil', ['-h','localhost','-p',String(TNC.kissPort||8001)], {keepStdin:true});
  KSEND.job = id;
  listen(id, 'kissutil', {line: t => { if (/could not|unable|error|failed/i.test(t) && KSEND.job === id) toast('Sending: '+t, true); }, exit: () => { if (KSEND.job === id) KSEND.job = null; }});
  await new Promise(r => setTimeout(r, 800));
  if (jobs[id]?.done) { KSEND.job = null; throw new Error('Couldn\'t connect to Dire Wolf\'s KISS port ' + (TNC.kissPort||8001) + '.'); }
  return id;
}
async function sendQuiet(frame){
  let id = await ensureSender();
  try { await api('/api/input', {job:id, text:frame}); }
  catch(e){ KSEND.job = null; id = await ensureSender(); await api('/api/input', {job:id, text:frame}); }   // sender ended with the last TNC run
  const d = document.createElement('div'); d.className='l-tx'; d.textContent = fmtTime()+'  '+frame; $('#sendLog').prepend(d);
}
async function sendFrame(frame){
  frame = frame.trim(); if (!frame) return;
  if (!/^(\[\d+\]\s*)?[A-Z0-9\-]+>[A-Z0-9\-,*]+:/i.test(frame)) { toast('That doesn\'t look like a packet. Use the form CALL>DEST,PATH:text', true); return; }
  try {
    await sendQuiet(frame);
    toast('Sent to the radio');
  } catch(e){ toast(e.message, true); }
}
const TOCALL = 'APDW18';
let msgNo = Math.floor(Math.random()*90)+1;
$('#msgText').oninput = e => $('#msgCount').textContent = e.target.value.length+' / 67';
$('#msgSend').onclick = () => {
  const from = $('#msgFrom').value.trim().toUpperCase(), to = $('#msgTo').value.trim().toUpperCase(), text = $('#msgText').value.replace(/[|~{]/g,'');
  if (!from || !to || !text) { toast('Fill in from, to and the message.', true); return; }
  const path = $('#msgPath').value.trim().toUpperCase();
  const ack = $('#msgAck').checked ? '{'+(msgNo++ % 1000) : '';
  sendFrame(`${from}>${TOCALL}${path?','+path:''}::${to.padEnd(9,' ').slice(0,9)}:${text}${ack}`);
  $('#msgText').value=''; $('#msgCount').textContent='0 / 67';
};
$('#stKind').onchange = () => $$('.pos-only').forEach(e => e.style.display = $('#stKind').value==='pos' ? '' : 'none');
$('#stKind').onchange();
$('#stSend').onclick = () => {
  const from = $('#stFrom').value.trim().toUpperCase(), path=$('#stPath').value.trim().toUpperCase(), text=$('#stText').value;
  if (!from) { toast('Fill in your callsign.', true); return; }
  let info;
  if ($('#stKind').value==='status') info = '>'+text;
  else {
    const lat = parseCoord($('#stLat').value, true), lon = parseCoord($('#stLon').value, false);
    if (isNaN(lat)||isNaN(lon)) { toast('Check the latitude and longitude.', true); return; }
    const sym = $('#stSym').value; info = '!'+aprsLat(lat)+sym[0]+aprsLon(lon)+sym[1]+text;
  }
  sendFrame(`${from}>${TOCALL}${path?','+path:''}:${info}`);
};
$('#rawSend').onclick = () => sendFrame($('#rawPkt').value);
$('#rawPkt').onkeydown = e => { if (e.key==='Enter') sendFrame($('#rawPkt').value); };

/* ================================================ KISS TERMINAL */
const KT = {job:null, hist:[], hi:0};
function kLine(t, cls){ const o=$('#kOut'); const d=document.createElement('div'); d.textContent=t||' '; if(cls) d.className=cls; o.appendChild(d); o.scrollTop=o.scrollHeight; }
function kState(on){
  $('#kConnect').textContent = on ? 'Disconnect' : 'Connect';
  $('#kConnect').className = 'btn '+(on?'danger':'primary');
  $('#kIn').disabled = $('#kSend').disabled = !on; $('#dotKiss').classList.toggle('show', on);
  $('#kState').textContent = on ? 'Connected' : '';
}
$('#kConnect').onclick = async () => {
  if (KT.job) { api('/api/stop', {job:KT.job}); return; }
  const args = ['-h', $('#kHost').value.trim()||'localhost', '-p', $('#kPort').value.trim()||'8001'];
  if (!/^\d+$/.test($('#kPort').value.trim())) args.push('-s', $('#kBaud').value);
  if ($('#kTime').value) args.push('-T', $('#kTime').value);
  if ($('#kVerbose').checked) args.push('-v');
  if ($('#kTxDir').value.trim()) args.push('-f', $('#kTxDir').value.trim());
  if ($('#kRxDir').value.trim()) args.push('-o', $('#kRxDir').value.trim());
  try {
    KT.job = await start('kissutil', args, {keepStdin:true});
    kLine('— '+(jobs[KT.job]?.cmd ?? 'kissutil'), 'l-cmd'); kState(true);
    listen(KT.job, 'kissutil', {line: t => kLine(t, lineClass(t) || (/^\[\d+\]/.test(t)?'l-rx':'')), exit: code => { kLine('— Disconnected', 'l-dim'); KT.job=null; kState(false); }});
  } catch(e){ toast(e.message, true); }
};
async function kSend(text){
  if (!KT.job || !text) return;
  try { await api('/api/input', {job:KT.job, text}); kLine('» '+text, 'l-tx'); KT.hist.push(text); KT.hi = KT.hist.length; } catch(e){ toast(e.message,true); }
}
$('#kSend').onclick = () => { kSend($('#kIn').value.trim()); $('#kIn').value=''; };
$('#kIn').onkeydown = e => {
  if (e.key==='Enter') { $('#kSend').onclick(); }
  else if (e.key==='ArrowUp' && KT.hi>0) { $('#kIn').value = KT.hist[--KT.hi]; e.preventDefault(); }
  else if (e.key==='ArrowDown') { KT.hi = Math.min(KT.hist.length, KT.hi+1); $('#kIn').value = KT.hist[KT.hi]||''; }
};
$$('.kcmd').forEach(b => b.onclick = () => kSend(b.dataset.c));
$('#kClear').onclick = () => $('#kOut').innerHTML='';

/* ================================================ CONFIGURATION */
const CF = {file:'direwolf.conf', text:'', saved:'', loaded:false, savedSinceStart:false};
const keyRe = k => new RegExp('^\\s*'+k+'(\\s+|$)', 'i');
function activeLines(text){ return text.split(/\r?\n/); }
function getDirective(text, key){ const l = activeLines(text).find(l => keyRe(key).test(l)); return l == null ? null : l.trim().replace(new RegExp('^'+key+'\\s*','i'),''); }
function getAll(text, key){ return activeLines(text).filter(l => keyRe(key).test(l)).map(l => l.trim().replace(new RegExp('^'+key+'\\s*','i'),'')); }
const CHANNEL_KEYS = ['MYCALL','MODEM','PTT','DIGIPEAT','DIGIPEATER'];
// "Both": Dire Wolf sends one beacon to one place, so CommsUnit writes a second PBEACON with sendto=IG right after the
// first, under a marker line, and recognizes it when it reads the file back.
const BOTH_MARK = '# CommsUnit: the same beacon to APRS-IS (Send to: Both)';
function getBothBeacon(text){ const L = text.split(/\r?\n/); const i = L.findIndex(l => l.trim() === BOTH_MARK); return i >= 0 && L[i+1] && /^\s*PBEACON\b/i.test(L[i+1]) ? L[i+1] : null; }
function setBothBeacon(text, value){
  let L = text.split(/\r?\n/); const i = L.findIndex(l => l.trim() === BOTH_MARK);
  if (i >= 0) L.splice(i, L[i+1] && /^\s*PBEACON\b/i.test(L[i+1]) ? 2 : 1);
  if (value) { const j = L.findIndex(l => keyRe('PBEACON').test(l)); if (j >= 0) L.splice(j + 1, 0, BOTH_MARK, 'PBEACON ' + value); }
  return L.join('\n');
}
function setDirective(text, key, value){
  const lines = text.split(/\r?\n/);
  const i = lines.findIndex(l => keyRe(key).test(l));
  if (value == null || value === '') { if (i>=0) lines[i] = '#'+lines[i].replace(/^\s*/,''); return lines.join('\n'); }
  const line = key+' '+value;
  if (i >= 0) { lines[i] = line; return lines.join('\n'); }
  // put it after a commented-out example of the same keyword, else in a sensible place
  let at = -1;
  for (let j=lines.length-1;j>=0;j--) if (new RegExp('^#\\s*'+key+'\\b','i').test(lines[j])) { at = j; break; }
  if (at < 0 && CHANNEL_KEYS.includes(key)) at = lines.findIndex(l => /^\s*CHANNEL\s+0\b/i.test(l));
  if (at < 0 && key==='ADEVICE') { const c = lines.findIndex(l => /^\s*CHANNEL\s+0\b/i.test(l)); if (c>0) { lines.splice(c, 0, line, ''); return lines.join('\n'); } }
  if (at < 0) { if (lines[lines.length-1] !== '') lines.push(''); lines.push(line); return lines.join('\n'); }
  lines.splice(at+1, 0, line);
  return lines.join('\n');
}
function setAllDigi(text, lines){
  let arr = text.split(/\r?\n/).map(l => keyRe('DIGIPEAT').test(l) ? '#'+l.trim() : l);
  let t = arr.join('\n');
  // insert new rules after the last commented example
  for (const v of lines.slice().reverse()) t = setDirective(t, 'DIGIPEAT', v);
  return t;
}

/* ---- radios and interfaces: one pick fills in the sound card and push to talk */
const ICOM_USB = (send, port) => ({audio:/USB Audio CODEC/i, audioLabel:'USB Audio CODEC', port:/Icom|CP210x/i, portLabel:port,
  steps:['Install Icom\'s USB driver before plugging the radio in.', 'Set <b>'+send+'</b> to <b>RTS</b>.', 'Set <b>DATA MOD</b> to <b>USB</b> so transmit audio comes from the computer.', 'Put the radio in a data mode: FM-D for 1200 baud (VHF/UHF, 6 m, 10 m) or USB-D for 300 baud HF. Then check the receive level on the Station page.']});
const RADIOS = [
  {id:'ic7300', name:'Icom IC-7300 (original)', group:'usb', usb:ICOM_USB('Connectors > USB SEND', 'the radio\'s USB COM port')},
  // The MK2 has two USB COM ports (A and B), its own driver, and CI-V address B6 rather than the original's 94.
  {id:'ic7300mk2', name:'Icom IC-7300MK2', group:'usb', civ:'B6', usb:(u => Object.assign(u, {port:/7300\s*MK\s*2|Icom|Serial Port A/i, steps:['Install Icom\'s <b>IC-7300MK2</b> USB driver (from Icom\'s support site) before plugging the radio in. The original IC-7300\'s driver doesn\'t work with the MK2.', 'Set <b>USB SEND</b> to <b>USB (A) RTS</b>.'].concat(u.steps.slice(2), ['For CAT control, the MK2\'s CI-V address is <b>B6</b> (the original IC-7300 is 94).'])}))(ICOM_USB('Connectors > USB SEND', 'the radio\'s first USB COM port (A)'))},
  {id:'ic705', name:'Icom IC-705', group:'usb', usb:ICOM_USB('Connectors > USB SEND/Keying > USB SEND', 'the radio\'s first USB COM port (A)')},
  {id:'ic9700', name:'Icom IC-9700', group:'usb', usb:ICOM_USB('Connectors > USB SEND/Keying > USB SEND', 'the radio\'s first USB COM port (A)')},
  {id:'ic7100', name:'Icom IC-7100', group:'usb', usb:ICOM_USB('USB SEND', 'the radio\'s USB COM port')},
  {id:'ic7610', name:'Icom IC-7610 / IC-7851', group:'usb', usb:ICOM_USB('Connectors > USB SEND (USB A)', 'the radio\'s first USB COM port (A)')},
  {id:'ft991', name:'Yaesu FT-991 / FT-991A', group:'usb', usb:{audio:/USB Audio CODEC/i, audioLabel:'USB Audio CODEC', port:/Standard COM/i, portLabel:'the Standard COM port (not the Enhanced one)',
    steps:['Install Yaesu\'s virtual COM port driver before plugging the radio in.', 'Menu <b>071 DATA PTT SELECT</b>: <b>RTS</b>.', 'Menu <b>072 DATA PORT SELECT</b>: <b>USB</b>.', 'Operate in <b>DATA-FM</b>.']}},
  {id:'ftdx', name:'Yaesu FTDX10 / FTDX101 / FT-710', group:'usb', usb:{audio:/USB Audio CODEC/i, audioLabel:'USB Audio CODEC', port:/Standard COM/i, portLabel:'the Standard COM port (not the Enhanced one)',
    steps:['Install Yaesu\'s virtual COM port driver before plugging the radio in.', 'In the radio\'s data settings, set PTT to <b>RTS</b> and the data port to <b>USB</b>. Menu names vary by model, so check the manual.', 'Operate in a DATA mode.']}},
  {id:'ts890', name:'Kenwood TS-890S / TS-990S', group:'usb', usb:{audio:/USB Audio CODEC|KENWOOD/i, audioLabel:'USB Audio CODEC', port:/Standard/i, portLabel:'the Virtual Standard COM port',
    steps:['Install Kenwood\'s virtual COM port driver before plugging the radio in.', 'Advanced Menu: set <b>Virtual Standard COM Port-RTS</b> to <b>PTT</b>.', 'Set the data audio source to <b>USB</b>.']}},
  {id:'ft891', name:'Yaesu FT-891 (USB is for CAT only)', group:'iface', note:'The FT-891\'s USB port has no sound card, so it needs an interface on its DATA jack.'},
  {id:'ftm', name:'Yaesu FTM-400 / FTM-500 / FTM-300', group:'iface', note:'Connect the interface to the radio\'s DATA jack. Set the radio\'s data speed to 1200.'},
  {id:'tmv71', name:'Kenwood TM-V71 / TM-D710', group:'iface', note:'Connect the interface to the radio\'s DATA jack. Set the data band and data speed (1200) in the radio\'s menu.'},
  {id:'mobile', name:'Other mobile with a 6-pin data jack', group:'iface', note:'Most mobiles with a 6-pin mini-DIN DATA jack (Kenwood, Yaesu, Alinco and others) work with a 1200 baud cable.'},
  {id:'ht', name:'Handheld (Kenwood-style plug, Baofeng, BTECH)', group:'iface', note:'Handhelds connect through the speaker/mic plug. Use the cable made for your radio and turn VOX off on the radio.'},
  {id:'elecraft', name:'Elecraft K3 / KX3 / KX2', group:'iface', note:'Connect the interface to the radio\'s audio and PTT jacks with the Elecraft cable for your interface.'},
  {id:'other', name:'Other radio', group:'iface', note:''},
];
const IFACES = [
  {id:'usb', name:'The radio\'s own USB port', usbOnly:true},
  {id:'digirig', name:'Digirig Mobile', audio:/USB PnP Sound|USB Audio Device/i, audioLabel:'USB PnP Sound Device', ptt:{sig:'RTS', port:/CP210x/i, portLabel:'the Digirig\'s COM port (Silicon Labs CP210x)'},
    steps:['Use the Digirig cable made for your radio.', 'Dire Wolf keys the radio with the Digirig\'s serial port (RTS).', 'If your cable keys the radio with CAT commands instead (such as the AnyTone AT-D578 "with CAT" cable), choose <b>Digirig with a CAT-control cable</b> above.']},
  {id:'digirig-cat', name:'Digirig with a CAT-control cable (AnyTone AT-D578 "with CAT")', audio:/USB PnP Sound|USB Audio Device/i, audioLabel:'USB PnP Sound Device', ptt:{cat:'anytone', port:/CP210x/i, portLabel:'the Digirig\'s COM port (Silicon Labs CP210x)'},
    steps:['Leave the radio\'s <b>Hand Type</b> at <b>Uart-Det</b> (the default).', 'This cable needs the Digirig in its <b>logic levels</b> configuration.', 'CommsUnit keys the radio by sending the AnyTone hand-mic transmit command over the Digirig\'s serial port, so keep CommsUnit running while you operate (the tray is fine).', 'Use an analog FM channel and turn off the radio\'s built-in APRS.']},
  {id:'dra', name:'Masters Communications DRA series', audio:/USB PnP Sound|USB Audio Device|C-Media/i, audioLabel:'USB PnP Sound Device', ptt:{cm108:true},
    steps:['The DRA keys the radio with its sound chip\'s GPIO pin, so no COM port is needed.', 'Use USB audio & PTT to check the board is listed as able to key PTT.']},
  {id:'aioc', name:'AIOC (All-In-One Cable)', audio:/AllInOneCable|All-In-One|AIOC/i, audioLabel:'AllInOneCable', ptt:{cm108:true},
    steps:['The AIOC keys the radio the same way as a CM108 sound adapter, so no COM port is needed.', 'Turn VOX off on the radio.']},
  {id:'signalink', name:'SignaLink USB', audio:/USB Audio CODEC/i, audioLabel:'USB Audio CODEC', ptt:{none:true},
    steps:['The SignaLink keys the radio by itself when it hears audio, so Dire Wolf needs no PTT line.', 'Set the SignaLink\'s DLY knob fairly low, and use the jumper module or cable for your radio.']},
  {id:'scu17', name:'Yaesu SCU-17', audio:/USB Audio CODEC/i, audioLabel:'USB Audio CODEC', ptt:{sig:'RTS', port:/Standard COM/i, portLabel:'the SCU-17\'s Standard COM port'},
    steps:['Install Yaesu\'s SCU-17 driver first.', 'PTT uses the Standard COM port. The Enhanced port is for CAT.']},
  {id:'cm108', name:'Other USB sound adapter with GPIO PTT (CM108/CM119)', audio:/USB PnP Sound|USB Audio Device|C-Media/i, audioLabel:'USB PnP Sound Device', ptt:{cm108:true},
    steps:['Dire Wolf keys the radio with the adapter\'s GPIO pin (GPIO 3 unless you change it by hand).']},
  {id:'serial', name:'Computer sound card plus a serial PTT cable', audio:null, ptt:{sig:'RTS', port:null, portLabel:'the PTT cable\'s COM port'},
    steps:['Choose the computer\'s sound card under <i>Adjust sound card and push to talk by hand</i>.', 'Most serial PTT cables use RTS. If yours uses DTR, change it by hand.']},
  {id:'vox', name:'Computer sound card, radio on VOX', audio:null, ptt:{none:true},
    steps:['Choose the computer\'s sound card under <i>Adjust sound card and push to talk by hand</i>.', 'Turn on VOX on the radio or your interface.']},
];
const RS = {port:''};
// The radio list, optionally narrowed to radios with their own USB audio ('usb') or ones that need an interface ('iface').
function rsRadioOptions(kind){
  const sel = $('#rsRadio'), cur = sel.value;
  const grp = (g, label) => !kind || kind === g ? '<optgroup label="' + label + '">' + RADIOS.filter(r=>r.group===g).map(r=>`<option value="${r.id}">${esc(r.name)}</option>`).join('') + '</optgroup>' : '';
  sel.innerHTML = '<option value="">Choose your radio</option>' + grp('usb', 'Built-in USB audio') + grp('iface', 'Connect with an interface');
  if ([...sel.options].some(o => o.value === cur)) sel.value = cur;
}
rsRadioOptions();
function rsIfaceOptions(){
  const r = RADIOS.find(x => x.id===$('#rsRadio').value), cur = $('#rsIface').value;
  const list = IFACES.filter(f => !f.usbOnly || (r && r.usb));
  $('#rsIface').innerHTML = '<option value="">Choose how it connects</option>' + list.map(f=>`<option value="${f.id}">${esc(f.name)}</option>`).join('');
  $('#rsIface').value = r && r.usb && rsIfaceOptions.radioChanged ? 'usb' : list.some(f=>f.id===cur) ? cur : (r && r.usb ? 'usb' : '');
  rsIfaceOptions.radioChanged = false;
}
function rsProfile(){
  const r = RADIOS.find(x => x.id===$('#rsRadio').value), f = IFACES.find(x => x.id===$('#rsIface').value);
  if (!r || !f) return null;
  if (f.id==='usb') return {r, f, audio:r.usb.audio, audioLabel:r.usb.audioLabel, ptt:{sig:'RTS', port:r.usb.port, portLabel:r.usb.portLabel}, steps:r.usb.steps};
  return {r, f, audio:f.audio, audioLabel:f.audioLabel, ptt:f.ptt, steps:f.steps.concat(r.note ? [r.note] : [])};
}
function devLabel(list, v){ if (!v) return ''; const d = list.find(x => x.name===v || String(x.num)===v) || list.find(x => x.name.includes(v)); return d ? (d.full||d.name) : v; }

// Fill in the sound card and push to talk from the radio and interface.
function rsApply(){
  const P = rsProfile(); if (!P) { rsRender(); return; }
  if (P.audio) {
    const ins = DEV.inputs.filter(d => P.audio.test(d.full||d.name)), outs = DEV.outputs.filter(d => P.audio.test(d.full||d.name));
    const pick = (arr, all) => { if (!arr.length) return null; const d = arr[0]; return all.filter(x => x.name===d.name).length > 1 ? String(d.num) : d.name; };
    const i = pick(ins, DEV.inputs), o = pick(outs, DEV.outputs);
    if (i) $('#cAdevIn').value = i;
    if (o) $('#cAdevOut').value = o === i ? '' : o;
  }
  const t = P.ptt;
  if (t.none) $('#cPttType').value = '';
  else if (t.cm108) { $('#cPttType').value = 'CM108'; }
  else {
    if (t.cat) { $('#cPttType').value = 'cat'; $('#cCatProto').value = t.cat; } else $('#cPttType').value = t.sig;
    let port = RS.port;
    if (!port && t.port) { const hits = DEV.ports.filter(p => t.port.test(p.desc)); if (hits.length === 1) port = hits[0].port; }
    $('#cPttPort').value = port || '';
  }
  renderDevSelects();
  formToText();
  CF.text = setStudioTag(CF.text, P.r.id, P.f.id); $('#cfText').value = CF.text; cfDirty();
  rsRender();
}
function setStudioTag(text, radio, conn){
  const line = '# CommsUnit radio setup: radio='+radio+' connection='+conn;
  const lines = text.split('\n'); const i = lines.findIndex(l => /^# (?:CommsUnit|Dire Wolf Studio) radio setup:/.test(l));
  if (i >= 0) lines[i] = line;
  else { const at = lines.findIndex(l => /^\s*ADEVICE\b/i.test(l)); if (at >= 0) lines.splice(at, 0, line); else { const c = lines.findIndex(l => /^\s*CHANNEL\s+0\b/i.test(l)); lines.splice(c >= 0 ? c : lines.length, 0, line, ''); } }
  return lines.join('\n');
}
function getCatTag(text){
  const m = /^#\s*(?:CommsUnit|Dire Wolf Studio) CAT PTT:\s*(.*)$/m.exec(text); if (!m) return null;
  const o = {}; m[1].replace(/(\w+)=(\S+)/g, (_, k, v) => { o[k.toLowerCase()] = v; }); return o;
}
function setCatTag(text, o){
  const lines = text.split('\n'); const i = lines.findIndex(l => /^#\s*(?:CommsUnit|Dire Wolf Studio) CAT PTT:/.test(l));
  if (!o) { if (i >= 0) lines.splice(i, 1); return lines.join('\n'); }
  const line = '# CommsUnit CAT PTT: protocol='+o.protocol+' port='+o.port+' baud='+o.baud+(o.protocol==='icom' ? ' civ='+o.civ : '')+' channel=0';
  if (i >= 0) lines[i] = line;
  else { const at = lines.findIndex(l => /^\s*CHANNEL\s+0\b/i.test(l)); lines.splice(at >= 0 ? at+1 : lines.length, 0, line); }
  return lines.join('\n');
}
function getStudioTag(text){ const m = /^# (?:CommsUnit|Dire Wolf Studio) radio setup: radio=(\S+) connection=(\S+)/m.exec(text); return m ? {radio:m[1], conn:m[2]} : null; }

// Show what was found and what to do on the radio.
function rsRender(){
  const P = rsProfile();
  const portNeeded = P && (P.ptt.sig || P.ptt.cat);
  $('#rsPortF').style.display = portNeeded ? '' : 'none';
  if (portNeeded) {
    const cur = $('#cPttPort').value;
    $('#rsPort').innerHTML = '<option value="">'+(DEV.ports.length?'Choose a COM port':'No COM ports found')+'</option>' + DEV.ports.map(p => `<option value="${esc(p.port)}">${esc((p.desc && p.desc!==p.port ? p.desc.replace(/\s*\((COM\d+)\)\s*$/,'')+'  ('+p.port+')' : p.port))}</option>`).join('')
      + (cur && !DEV.ports.some(p=>p.port===cur) ? `<option value="${esc(cur)}">${esc(cur)}  (not connected now)</option>` : '');
    $('#rsPort').value = cur;
    $('#rsPort').style.borderColor = cur ? '' : 'var(--red)';
  }
  if (!P) { $('#rsStatus').innerHTML = ''; $('#rsSteps').innerHTML = ''; return; }
  const items = [];
  const ai = $('#cAdevIn').value.trim(), ao = $('#cAdevOut').value.trim();
  const found = v => !v || DEV.inputs.concat(DEV.outputs).some(d => d.name===v || String(d.num)===v || d.name.includes(v));
  if (P.audio) {
    const okIn = ai && P.audio.test(devLabel(DEV.inputs, ai)) && found(ai);
    items.push(okIn ? ['ok','Receive audio', devLabel(DEV.inputs, ai)] : ['bad','Receive audio', `No “${P.audioLabel}” recording device found. Plug in and turn on the ${P.f.id==='usb'?'radio':'interface'}, then press <i>Check devices again</i>.`]);
    const outV = ao || ai;
    const okOut = outV && P.audio.test(devLabel(DEV.outputs, ao) || devLabel(DEV.inputs, ai)) && (ao ? found(ao) : DEV.outputs.some(d => P.audio.test(d.full||d.name)));
    items.push(okOut ? ['ok','Transmit audio', ao ? devLabel(DEV.outputs, ao) : (DEV.outputs.find(d => P.audio.test(d.full||d.name))||{}).full || 'Same device as receive'] : ['bad','Transmit audio', `No “${P.audioLabel}” playback device found.`]);
  } else {
    items.push(['info','Sound card', ai ? devLabel(DEV.inputs, ai) + (ao ? ' / ' + devLabel(DEV.outputs, ao) : '') : 'Windows default devices. Change it by hand below if needed.']);
  }
  const t = P.ptt, port = $('#cPttPort').value;
  if (t.none) items.push(['ok','Push to talk', P.f.id==='vox' ? 'None. The radio\'s VOX keys the transmitter.' : 'None needed. The interface keys the radio itself.']);
  else if (t.cm108) items.push(['ok','Push to talk', 'GPIO pin on the USB sound adapter (PTT CM108)']);
  else if (port) { const d = DEV.ports.find(p => p.port===port); items.push([d ? 'ok' : 'bad','Push to talk', `${t.cat ? 'CAT transmit command ('+esc($('#cCatProto').selectedOptions[0].textContent)+')' : t.sig} on ${esc(port)}${d && d.desc!==port ? ' ('+esc(d.desc.replace(/\s*\((COM\d+)\)\s*$/,''))+')' : ''}${d ? '' : ', not connected now'}`]); }
  else items.push(['bad','Push to talk', `Choose ${esc(t.portLabel || 'the COM port')} above.`]);
  $('#rsStatus').innerHTML = '<ul class="checklist">' + items.map(i => `<li class="${i[0]}"><span class="ic">${i[0]==='ok'?'✓':i[0]==='bad'?'!':'i'}</span><span class="k">${i[1]}</span><span>${i[2]}</span></li>`).join('') + '</ul>';
  $('#rsSteps').innerHTML = P.steps && P.steps.length ? `<ol class="steps"><h3>On the radio${P.f.id==='usb'?'':' and interface'}</h3>${P.steps.map(x=>`<li>${x}</li>`).join('')}</ol>` : '';
}
$('#rsRadio').addEventListener('change', e => { e.stopPropagation(); RS.port=''; rsIfaceOptions.radioChanged = true; rsIfaceOptions(); rsApply(); });
$('#rsIface').addEventListener('change', e => { e.stopPropagation(); RS.port=''; rsApply(); });
$('#rsPort').addEventListener('change', e => { e.stopPropagation(); RS.port = $('#rsPort').value; rsApply(); });
$('#rsRefresh').onclick = async () => { await loadDevices(); if (rsProfile()) rsApply(); toast('Found '+DEV.inputs.length+' recording, '+DEV.outputs.length+' playback devices and '+DEV.ports.length+' COM ports'); };

let DEV = {inputs:[], outputs:[], ports:[]}, devLoaded = false;
// 3.34: the port lists show Bluetooth ports by radio name and leave out incoming Bluetooth ports and ports left over
// from old pairings or unplugged adapters. A port a connection already uses stays listed (marked) so nothing is lost.
function devTidy(d){
  if (!d || !d.ports) return d;
  const used = new Set([].concat((typeof CONN !== 'undefined' ? CONN.list : []).map(c => c.pttPort), [typeof KTNC !== 'undefined' && KTNC.cfg ? KTNC.cfg.com : '', typeof KTNC !== 'undefined' && KTNC.cfg ? KTNC.cfg.kissCatPort : '']).filter(Boolean));
  d.allPorts = d.ports;
  d.ports = d.ports.filter(p => !p.btIn && p.present !== false || used.has(p.port)).map(p => Object.assign({}, p, p.present === false ? {desc:(p.desc || p.port) + ' (not connected now)'} : {}));
  d.ports.sort((a, b) => (b.btName ? 1 : 0) - (a.btName ? 1 : 0) || (parseInt(a.port.replace(/\D/g, '')) || 999) - (parseInt(b.port.replace(/\D/g, '')) || 999));
  return d;
}
async function loadDevices(){
  try { DEV = devTidy(await api('/api/devices')); devLoaded = true; } catch(e){ toast(e.message, true); }
  $('#comList').innerHTML = DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.desc)}</option>`).join('');
  renderDevSelects();
  rsRender();
  DRONES.fill($('#drCom').value || (DRONES.cfg && DRONES.cfg.com) || '');
  try { refreshGps(); } catch(e){ QUIET(e); }
}
$('#devRefresh').onclick = async () => { await loadDevices(); toast('Found '+DEV.inputs.length+' recording, '+DEV.outputs.length+' playback devices and '+DEV.ports.length+' COM ports'); };

// Fill a dropdown from a device list; the hidden text box holds the real value written to the file.
function fillSelect(sel, input, items, firstLabel){
  const cur = input.value.trim();
  const full = d => d.full || d.name;
  const counts = {}; items.forEach(d => counts[d.name] = (counts[d.name]||0)+1);
  const opts = [['', firstLabel]];
  const devOpt = d => { const dup = counts[d.name] > 1; return [dup ? String(d.num) : d.name, full(d) + (dup ? '  (device '+d.num+')' : '')]; };
  const likelyOpts = items.filter(d => likelyRadio(full(d))).map(devOpt), otherOpts = items.filter(d => !likelyRadio(full(d))).map(devOpt);
  likelyOpts.forEach(o => { o.group = 'Likely radio sound cards'; opts.push(o); });
  otherOpts.forEach(o => { o.group = 'Other sound devices'; opts.push(o); });
  let known = opts.some(o => o[0] === cur);
  if (!known && cur && /^\d+$/.test(cur)) { const d = items.find(x => String(x.num) === cur); if (d) { opts.push([cur, full(d)+'  (device '+cur+')']); known = true; } }
  if (!known && cur && !/^\d+$/.test(cur)) {
    const hit = items.filter(d => d.name.includes(cur));
    if (hit.length === 1) { opts.push([cur, full(hit[0])+'  (matched by "'+cur+'")']); known = true; }
    else if (hit.length > 1) { opts.push([cur, '"'+cur+'" matches '+hit.length+' devices; Dire Wolf uses '+full(hit[0])]); known = true; }
  }
  if (!known && cur) opts.push([cur, cur + (devLoaded ? '  (not connected now)' : '')]);
  opts.push(['__other', 'Other or advanced…']);
  let html = '', grp = null;
  opts.forEach(o => {
    if (o.group !== grp) { if (grp) html += '</optgroup>'; grp = o.group; if (grp) html += `<optgroup label="${esc(grp)}">`; }
    html += `<option value="${esc(o[0])}" title="${esc(o[1])}">${esc(o[1])}</option>`;
  });
  if (grp) html += '</optgroup>';
  sel.innerHTML = html;
  sel.value = cur;
  input.style.display = 'none';
  // Say what goes in the file when it differs from what's shown.
  let note = sel.parentElement.querySelector('.writes');
  if (!note) { note = document.createElement('span'); note.className = 'hint writes'; sel.parentElement.appendChild(note); }
  const shown = sel.selectedOptions[0] ? sel.selectedOptions[0].textContent : '';
  note.textContent = cur && cur !== shown ? 'Saved in the file as: '+cur : '';
  note.style.display = note.textContent ? '' : 'none';
}
function likelyRadio(n){
  return /(usb|codec|c-media|pnp|aioc|all-?in-?one|signalink|digirig|ic-?\d|ft-?\d|ftdx|ts-?\d|tm-?\d|radio|xiegu|elecraft)/i.test(n)
    && !/(webcam|camera|c9\d\d|brio|monitor|display|hdmi|nvidia|amd high|hd audio driver|array|headset|airpods|bluetooth|hands-?free)/i.test(n);
}
// The playback device that belongs with a recording device: same USB hardware if Windows says so, else the same name.
function pairOutput(inName){
  const din = DEV.inputs.find(d => d.name===inName || String(d.num)===inName); if (!din) return '';
  const parent = h => { const m = /\\([^\\]+)$/.exec(h||''); return m ? m[1].replace(/&[^&]*$/,'').toUpperCase() : ''; };
  let hits = din.hw ? DEV.outputs.filter(o => o.hw && parent(o.hw) === parent(din.hw)) : [];
  if (hits.length !== 1) {
    const key = n => n.toLowerCase().replace(/\b(microphone|mic|speakers?|headphones?|line ?in|line ?out|input|output)\b/g,'').replace(/[^a-z0-9]/g,'');
    const ki = key(din.full||din.name);
    hits = DEV.outputs.filter(o => { const ko = key(o.full||o.name); return ko && ki && (ko.startsWith(ki) || ki.startsWith(ko)); });
  }
  if (hits.length !== 1) return '';
  const o = hits[0];
  return DEV.outputs.filter(x => x.name===o.name).length > 1 ? String(o.num) : o.name;
}
// Put a sound device (and its matching playback device) into the configuration.
function useSound(inName, outName){
  $('#cAdevIn').value = inName;
  $('#cAdevOut').value = outName != null ? outName : pairOutput(inName);
  renderDevSelects(); formToText(); rsRender();
  const label = (DEV.inputs.find(d => d.name===inName || String(d.num)===inName) || {}).full || inName;
  toast('Sound card set: ' + label + ($('#cAdevOut').value ? '' : '. Pick the transmit device by hand.'));
}
function fillPortSelect(){
  const sel = $('#cPttPortSel'), input = $('#cPttPort'), cur = input.value.trim();
  const opts = [['', DEV.ports.length ? 'Choose a COM port' : 'No COM ports found']];
  DEV.ports.forEach(p => opts.push([p.port, p.desc && p.desc !== p.port ? p.desc.replace(/\s*\((COM\d+)\)\s*$/, '')+'  ('+p.port+')' : p.port]));
  if (cur && !DEV.ports.some(p => p.port.toUpperCase() === cur.toUpperCase())) opts.push([cur, cur + (devLoaded ? '  (not connected now)' : '')]);
  opts.push(['__other', 'Type a port…']);
  sel.innerHTML = opts.map(o => `<option value="${esc(o[0])}">${esc(o[1])}</option>`).join('');
  sel.value = DEV.ports.find(p => p.port.toUpperCase() === cur.toUpperCase())?.port || cur;
  input.style.display = 'none';
}
function renderDevSelects(){
  fillSelect($('#cAdevInSel'), $('#cAdevIn'), DEV.inputs, 'Windows default recording device');
  fillSelect($('#cAdevOutSel'), $('#cAdevOut'), DEV.outputs, 'Same device as receive');
  fillPortSelect();
  pttVis();
}
function bindSelect(sel, input){
  sel.addEventListener('change', e => {
    e.stopPropagation();
    if (sel.value === '__other') { input.style.display = ''; input.value = ''; input.focus(); return; }
    input.style.display = 'none'; input.value = sel.value;
    if (input.id === 'cAdevIn' && sel.value) { const o = pairOutput(sel.value); if (o) { $('#cAdevOut').value = o; renderDevSelects(); } }
    formToText();
  });
}
bindSelect($('#cAdevInSel'), $('#cAdevIn')); bindSelect($('#cAdevOutSel'), $('#cAdevOut')); bindSelect($('#cPttPortSel'), $('#cPttPort'));


const DIGI_FILL = '0 0 ^WIDE1-1$ ^WIDE1-1$';
const DIGI_WIDE = '0 0 ^WIDE[3-7]-[1-7]$|^TEST$ ^WIDE[12]-[12]$';

async function cfListFiles(){
  const sel = $('#cfFile'); sel.innerHTML = INFO.confs.map(c => `<option>${esc(c)}</option>`).join('') || '<option>direwolf.conf</option>';
  if (INFO.confs.includes(CF.file)) sel.value = CF.file;
}
CF.load = async function(){
  CF.file = $('#cfFile').value || 'direwolf.conf';
  try {
    const r = await api('/api/read?path='+encodeURIComponent(CF.file));
    CF.text = r.exists ? r.text.replace(/\r\n/g,'\n') : '';
    CF.saved = CF.text; CF.loaded = true;
    $('#cfText').value = CF.text; $('#cfRawName').textContent = CF.file;
    cfToForm(); cfDirty();
    $('#cfState').textContent = r.exists ? '' : 'This file does not exist yet. Saving creates it.';
  } catch(e){ toast(e.message, true); }
};
function cfDirty(){ const d = CF.text !== CF.saved, p = typeof PEND !== 'undefined' && PEND.btns.size; $('#cfSave').disabled = !(d || p); $('#cfBar').classList.toggle('chg', !!(d || p)); $('#cfSave').classList.toggle('pending', !!(d || p)); if (d || p) $('#cfState').textContent = 'Unsaved changes'; }

function cfToForm(){
  const t = CF.text;
  $$('[data-key]').forEach(el => { const v = getDirective(t, el.dataset.key); el.value = v ?? ''; if (el.tagName==='SELECT' && v && ![...el.options].some(o=>o.value===v||o.text===v)) { el.add(new Option(v, v)); el.value = v; } });
  try { setTimeout(() => BASICS.fill(), 0); } catch(e){ QUIET(e); }
  const ad = getDirective(t, 'ADEVICE');
  const adParts = ad ? splitQuoted(ad) : [];
  $('#cAdevIn').value = adParts[0] || ''; $('#cAdevOut').value = adParts[1] || '';
  // PTT
  const ptt = getDirective(t, 'PTT') || '';
  let type = '', port='', gpio='';
  $('#rigNote').style.display = /^RIG\b/i.test(ptt) ? '' : 'none';
  if (!ptt) type='';
  else if (/^CM108\b/i.test(ptt)) {
    type='CM108'; let hid = '';
    ptt.split(/\s+/).slice(1).forEach(tk => { if (/^-?\d+$/.test(tk)) gpio = tk.replace('-',''); else if (tk[0]==='\\') hid = tk; else type = 'custom'; });
    $('#cPttHid').value = hid;
  }
  else if (/^(\S+)\s+(RTS|DTR)$/i.test(ptt)) {
    const m=/^(\S+)\s+(RTS|DTR)$/i.exec(ptt); port=m[1]; type=m[2].toUpperCase();
  }
  else type='custom';
  const cat = getCatTag(t);
  if (cat) { type = 'cat'; port = cat.port || ''; $('#cCatProto').value = cat.protocol || 'anytone'; $('#cCatBaud').value = cat.baud || '115200'; if (cat.civ) { const cv = cat.civ.toUpperCase(); if (![...$('#cCatCiv').options].some(o=>o.value===cv)) $('#cCatCiv').add(new Option(cv, cv)); $('#cCatCiv').value = cv; } }
  $('#cPttType').value = type; $('#cPttPort').value = port; $('#cPttGpio').value = gpio; $('#cPttCustom').value = ptt ? 'PTT '+ptt : '';
  renderDevSelects();
  const tag = getStudioTag(t);
  $('#rsRadio').value = tag && RADIOS.some(r=>r.id===tag.radio) ? tag.radio : '';
  rsIfaceOptions();
  if (tag) $('#rsIface').value = tag.conn;
  RS.port = '';
  if (!tag && (getDirective(t,'ADEVICE') || ptt)) $('#advAudio').open = true;
  rsRender();
  pttVis();
  // beacon
  const pb = getDirective(t, 'PBEACON');
  $('#cBcnOn').checked = !!pb;
  const kv = parseKV(pb || '');
  $('#bLat').value = kv.lat || kv.latitude || ''; $('#bLon').value = kv.long || kv.lon || kv.longitude || '';
  $('#bEvery').value = kv.every || ''; $('#bVia').value = kv.via || ''; $('#bComment').value = kv.comment || '';
  $('#bTo').value = (kv.sendto||'').toUpperCase()==='IG' ? 'IG' : getBothBeacon(t) ? 'BOTH' : '';
  const sym = kv.symbol ? (kv.overlay ? kv.overlay+kv.symbol.slice(-1) : kv.symbol) : '/-';
  if (![...$('#bSym').options].some(o=>o.value===sym)) $('#bSym').add(new Option(sym, sym));
  $('#bSym').value = sym;
  const gp = getDirective(t, 'GPSNMEA'), tb = getDirective(t, 'TBEACON');
  $('#bMode').value = gp ? 'gps' : 'fixed';
  if (gp) {
    const gpp = gp.split(/\s+/); $('#gGpsPort').dataset.value = gpp[0] || ''; $('#gGpsBaud').value = gpp[1] && gpp[1] !== '4800' ? gpp[1] : '';
    const tk = parseKV(tb || '');
    $('#cBcnOn').checked = !!tb;
    $('#gSmart').value = getDirective(t, 'SMARTBEACONING') != null || getDirective(t, 'SMARTBEACON') != null ? 'smart' : 'fixed';
    if (tb) {
      $('#bEvery').value = tk.every || ''; $('#bVia').value = tk.via || ''; $('#bComment').value = tk.comment || '';
      const ts = tk.symbol ? (tk.overlay ? tk.overlay+tk.symbol.slice(-1) : tk.symbol) : '/>';
      if (![...$('#bSym').options].some(o=>o.value===ts)) $('#bSym').add(new Option(ts, ts));
      $('#bSym').value = ts;
    }
  }
  if (!$('#bLat').value) { const loc = /^# (?:CommsUnit|Dire Wolf Studio) location: (\S+) (\S+)/m.exec(t); if (loc) { $('#bLat').value = loc[1]; $('#bLon').value = loc[2]; } }
  fillGpsPort(); beaconVis();
  $('#bcnFields').style.opacity = $('#cBcnOn').checked ? 1 : .5;
  { const la = parseCoord($('#bLat').value, true), lo = parseCoord($('#bLon').value, false); $('#bGrid').value = isNaN(la)||isNaN(lo) ? '' : toGrid(la, lo); }
  // digi
  const dg = getAll(t, 'DIGIPEAT');
  $('#cDigi').value = !dg.length ? '' : (dg.length===1 && dg[0]===DIGI_FILL) ? 'fill' : (dg.length===1 && dg[0]===DIGI_WIDE) ? 'wide' : 'custom';
  // igate
  const il = (getDirective(t, 'IGLOGIN')||'').split(/\s+/);
  $('#cIgCall').value = il[0]||''; $('#cIgPass').value = il[1]||'';
  $('#cIgTx').checked = !!getDirective(t, 'IGTXVIA');
  cfActiveView();
}
function splitQuoted(s){ const out=[]; const re=/"([^"]*)"|(\S+)/g; let m; while((m=re.exec(s))) out.push(m[1]??m[2]); return out; }
function quoteDev(s){ return /\s/.test(s) ? '"'+s+'"' : s; }
function parseKV(s){ const o={}; const re=/(\w+)=("([^"]*)"|(\S+))/g; let m; while((m=re.exec(s))) o[m[1].toLowerCase()] = m[3]??m[4]; return o; }

function formToText(){
  let t = CF.text;
  $$('[data-key]').forEach(el => { t = setDirective(t, el.dataset.key, el.value.trim()); });
  const ai = $('#cAdevIn').value.trim(), ao = $('#cAdevOut').value.trim();
  t = setDirective(t, 'ADEVICE', ai ? quoteDev(ai)+(ao && ao!==ai ? ' '+quoteDev(ao) : '') : '');
  // PTT
  const ty = $('#cPttType').value; let ptt = '';
  if (ty==='CM108') ptt = 'CM108' + ($('#cPttGpio').value.trim() ? ' '+$('#cPttGpio').value.trim() : '') + ($('#cPttHid').value ? ' '+$('#cPttHid').value : '');
  const port = $('#cPttPort').value.trim();
  let needPort = false;
  if (ty==='RTS'||ty==='DTR') { if (port) ptt = port+' '+ty; else needPort = true; }
  if (ty==='cat' && !port) needPort = true;
  if (!needPort) t = setCatTag(t, ty==='cat' ? {protocol:$('#cCatProto').value, port, baud:$('#cCatProto').value==='anytone' ? '115200' : $('#cCatBaud').value, civ:$('#cCatCiv').value} : null);
  if (ty==='custom') ptt = $('#cPttCustom').value.trim().replace(/^PTT\s+/i,'');
  $('#cPttPortSel').style.borderColor = needPort ? 'var(--red)' : '';
  $('#portNeeded').style.display = needPort ? '' : 'none';
  if (!needPort) t = setDirective(t, 'PTT', ptt);
  setTimeout(() => { rsRender(); try { if (ADP.adapters && ADP.adapters.length) renderAdapters(); } catch(e){ QUIET(e); } }, 0);
  // beacon
  const symParam = () => { const sym = $('#bSym').value; return (sym[0]==='/' || sym[0]==='\\') ? `symbol="${sym}"` : `overlay=${sym[0]} symbol="\\${sym[1]}"`; };
  const gpsMode = $('#bMode').value === 'gps';
  if (gpsMode) {
    t = setDirective(t, 'PBEACON', '');
    const port = $('#gGpsPort').value;
    if (port) t = setDirective(t, 'GPSNMEA', port + ($('#gGpsBaud').value ? ' '+$('#gGpsBaud').value : ''));
    if (!port) { /* wait for a GPS port before writing tracker beacons */ }
    else if ($('#cBcnOn').checked) {
      const parts = ['delay=0:30'];
      if ($('#gSmart').value !== 'smart' && $('#bEvery').value.trim()) parts.push('every='+$('#bEvery').value.trim()); else if ($('#gSmart').value !== 'smart') parts.push('every=10');
      if ($('#bVia').value.trim()) parts.push('via='+$('#bVia').value.trim().toUpperCase());
      parts.push(symParam());
      if ($('#bComment').value.trim()) parts.push(`comment="${$('#bComment').value.trim().replace(/"/g,"'")}"`);
      t = setDirective(t, 'TBEACON', parts.join(' '));
      t = setDirective(t, 'SMARTBEACONING', $('#gSmart').value === 'smart' ? '60 1:30 2 15:00 0:15 30 255' : '');
    } else { t = setDirective(t, 'TBEACON', ''); t = setDirective(t, 'SMARTBEACONING', ''); }
  } else {
    t = setDirective(t, 'GPSNMEA', ''); t = setDirective(t, 'TBEACON', ''); t = setDirective(t, 'SMARTBEACONING', '');
  }
  const fixLat = parseCoord($('#bLat').value, true), fixLon = parseCoord($('#bLon').value, false);
  const needLoc = !gpsMode && $('#cBcnOn').checked && (isNaN(fixLat) || isNaN(fixLon));
  $('#bLat').style.borderColor = $('#bLon').style.borderColor = needLoc ? 'var(--red)' : '';
  if (!gpsMode && $('#cBcnOn').checked && !needLoc) {
    const lat = fixLat, lon = fixLon;
    const parts = [];
    if ($('#bTo').value === 'IG') parts.push('sendto=IG');
    if ($('#bEvery').value.trim()) parts.push('every='+$('#bEvery').value.trim());
    if ($('#bVia').value.trim()) parts.push('via='+$('#bVia').value.trim().toUpperCase());
    parts.push(symParam());
    parts.push('lat='+(isNaN(lat)?$('#bLat').value.trim():lat.toFixed(5)), 'long='+(isNaN(lon)?$('#bLon').value.trim():lon.toFixed(5)));
    if ($('#bComment').value.trim()) parts.push(`comment="${$('#bComment').value.trim().replace(/"/g,"'")}"`);
    t = setDirective(t, 'PBEACON', parts.join(' '));
    t = setBothBeacon(t, $('#bTo').value === 'BOTH' ? ['sendto=IG'].concat(parts.filter(x => !/^via=/.test(x))).join(' ') : '');
  } else if (!gpsMode && !needLoc) { t = setDirective(t, 'PBEACON', ''); t = setBothBeacon(t, ''); }
  if (gpsMode) t = setBothBeacon(t, '');
  { const ig = !!getDirective(t, 'IGSERVER'), v = $('#bTo').value;
    $('#bToHint').textContent = v && !ig ? 'Needs the Internet gateway (IGate) below to be set up, with its login and passcode.' : v === 'BOTH' ? 'One beacon by radio and the same one straight to APRS-IS.' : ''; }
  beaconVis();
  $('#bcnFields').style.opacity = $('#cBcnOn').checked ? 1 : .5;
  { const la = parseCoord($('#bLat').value, true), lo = parseCoord($('#bLon').value, false); $('#bGrid').value = isNaN(la)||isNaN(lo) ? '' : toGrid(la, lo); }
  // digi
  const dg = $('#cDigi').value;
  if (dg==='') t = setAllDigi(t, []);
  else if (dg==='fill') t = setAllDigi(t, [DIGI_FILL]);
  else if (dg==='wide') t = setAllDigi(t, [DIGI_WIDE]);
  // igate
  const call = $('#cIgCall').value.trim().toUpperCase();
  t = setDirective(t, 'IGLOGIN', call ? call+' '+$('#cIgPass').value.trim() : '');
  t = setDirective(t, 'IGTXVIA', $('#cIgTx').checked ? (getDirective(CF.text,'IGTXVIA') || '0 WIDE1-1,WIDE2-1') : '');
  CF.text = t; $('#cfText').value = t; cfDirty(); cfActiveView();
}
function pttVis(){
  const ty = $('#cPttType').value;
  $$('.ptt-com').forEach(e=>e.style.display = ty==='RTS'||ty==='DTR'||ty==='cat' ? '' : 'none');
  $$('.ptt-cat').forEach(e=>e.style.display = ty==='cat' ? '' : 'none');
  $$('.ptt-baud').forEach(e=>e.style.display = ty==='cat' && $('#cCatProto').value!=='anytone' ? '' : 'none');
  $$('.ptt-civ').forEach(e=>e.style.display = ty==='cat' && $('#cCatProto').value==='icom' ? '' : 'none');
  $$('.ptt-cm').forEach(e=>e.style.display = ty==='CM108' ? '' : 'none');
  try { adapterLabelForHid(); } catch(e){ QUIET(e); }
  $$('.ptt-custom').forEach(e=>e.style.display = ty==='custom' ? '' : 'none');
}
$('#cfForm').addEventListener('input', e => { if (e.target.id==='cPttType' || e.target.id==='cCatProto') pttVis(); formToText(); });
$('#cfForm').addEventListener('change', e => { if (e.target.id==='cPttType' || e.target.id==='cCatProto') pttVis(); formToText(); });
$('#cIgGen').onclick = e => { e.preventDefault(); const c=$('#cIgCall').value.trim() || $('#cMYCALL').value.trim(); if (!c) { toast('Enter the login callsign first.', true); return; } if (!$('#cIgCall').value.trim()) $('#cIgCall').value = c.toUpperCase(); $('#cIgPass').value = passcode(c); formToText(); };
$('#cfText').addEventListener('input', () => { CF.text = $('#cfText').value; cfDirty(); });
$$('.tab[data-cftab]').forEach(b => b.onclick = () => {
  $$('.tab[data-cftab]').forEach(x => x.classList.toggle('on', x===b));
  const raw = b.dataset.cftab==='raw';
  if (!raw) cfToForm();
  const w = $('#cfForm').closest('.cfgwrap') || $('#cfForm'); w.style.display = raw ? 'none' : ''; $('#cfTabs').classList.toggle('on', raw); if ($('#cfgHead')) { if (raw) $('#cfTabs').after($('#cfBar')); else $('#cfgHead').appendChild($('#cfBar')); } $('#cfBar').classList.toggle('need', raw || ['basics', 'aprs', 'adv'].includes(CFM.cur)); $('#cfRaw').style.display = raw ? '' : 'none';
});
function cfActiveView(){
  const only = $('#cfHideComments').checked;
  $('#cfText').style.display = only ? 'none' : ''; $('#cfActive').style.display = only ? '' : 'none';
  if (only) $('#cfActive').textContent = CF.text.split('\n').filter(l => l.trim() && !/^\s*#/.test(l)).join('\n');
}
$('#cfHideComments').onchange = cfActiveView;
$('#cfReload').onclick = async () => { if (CF.text!==CF.saved && !(await ASK.yes('Discard unsaved changes?'))) return; CF.load(); };
$('#cfFile').onchange = async () => { if (CF.text!==CF.saved && !await ASK.yes('Discard unsaved changes?')) { $('#cfFile').value = CF.file; return; } CF.load(); };
