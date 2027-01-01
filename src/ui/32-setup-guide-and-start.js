/* ================================================ FIRST-RUN SETUP */
// 3.60.0: what the station is for (setting "purpose"), picked in first-time setup or under Configuration. Empty shows everything.
const PURPOSE = {
  NAMES:{aprs:'APRS by radio', winlink:'Winlink email', map:'Map display', net:'Emergency net'},
  GROUPS:{link:['net'], aprs:['aprs'], wl:['winlink'], addr:['map', 'net']},
  PAGES:{aprs:['station', 'map', 'messages', 'heard'], winlink:['station', 'winlink', 'forms'], map:['map', 'weather'], net:['station', 'map', 'messages', 'chat', 'forms', 'winlink']},
  all:false,
  list(){ return String((APPSET && APPSET.purpose) || '').split(',').filter(x => this.NAMES[x]); },
  has(...k){ const l = this.list(); return !l.length || k.some(x => l.includes(x)); },
  shows(group){ return this.all || !this.GROUPS[group] || this.has(...this.GROUPS[group]); },
  async set(l){ try { APPSET = await api('/api/settings', {purpose:l.join(',')}); } catch(e){ toast(e.message, true); } this.render(); },
  render(){ const n = $('#cfgNav'); if (!n) return; let b = $('#cfgPurpose'); if (!b) { b = document.createElement('div'); b.id = 'cfgPurpose'; b.className = 'small muted'; b.style.padding = '10px'; n.appendChild(b); b.addEventListener('click', e => { if (e.target.closest('#cfgPurBtn')) this.ask(); }); b.addEventListener('change', e => { if (e.target.id === 'cfgAll') { this.all = e.target.checked; try { localStorage.setItem('dws.cfgAll', this.all ? '1' : '0'); } catch(x){} this.groups(); } }); }
    const l = this.list(); b.innerHTML = (l.length ? 'Set up for: ' + l.map(x => esc(this.NAMES[x])).join(', ') + '.<label class="check" style="margin:8px 0"><input type="checkbox" id="cfgAll" data-nosave' + (this.all ? ' checked' : '') + '> Show everything</label>' : '') + '<button class="btn sm ghost" type="button" id="cfgPurBtn">' + (l.length ? 'Change what it\'s for' : 'Show only what I use…') + '</button>'; this.groups(); },
  // sections that aren't for this station step aside; one you're in, or that a search or a button opens, still shows
  groups(){ $$('#cfgNav .cfgitem').forEach(b => { b.hidden = !this.shows(b.dataset.cfg) && !b.classList.contains('on'); }); },
  ask(){ WIZ.open(true); }
};
const WIZ = {
  step:0, home:null, order:[5, 0, 1, 2, 3], justPurpose:false,
  picked(){ return $$('#wPurpose input').filter(x => x.checked).map(x => x.value); },
  // the pages for what's picked: a callsign for anything that identifies you, the radio only for APRS
  plan(){ const l = this.picked(), any = !l.length, radio = any || l.includes('aprs'); this.order = this.justPurpose ? [5] : [5].concat(l.length === 1 && l[0] === 'map' ? [] : [0], radio ? [1] : [], [2], radio ? [3] : [], l.some(x => x !== 'aprs') ? [6] : []); },
  left(){
    const l = this.picked(), rows = [];
    if (l.includes('winlink')) rows.push(['Winlink', 'Your Winlink password, and the program that carries the mail.', 'wl']);
    if (l.includes('map')) rows.push(['Aircraft and ships', 'Where they come from: Sky Harbor on your network, or a receiver on this computer.', 'radio'], ['Share the map or use a Roku', 'Show this map on another screen.', 'station']);
    if (l.includes('net')) rows.push(['Other CommsUnits', 'Link this station with the others.', 'link']);
    $('#wLeft').innerHTML = rows.map(x => `<div class="conn-card" style="margin-bottom:8px;display:flex;gap:12px;align-items:center"><div style="flex:1"><b>${esc(x[0])}</b><div class="small muted">${esc(x[1])}</div></div><button class="btn sm" type="button" data-wleft="${x[2]}">Open</button></div>`).join('');
  },
  async open(justPurpose){
    this.justPurpose = justPurpose === true;
    if (!CF.loaded) await CF.load();
    const pl = PURPOSE.list(); $$('#wPurpose input').forEach(x => x.checked = pl.includes(x.value)); $('#wSkip').textContent = this.justPurpose ? 'Cancel' : 'Skip setup';
    const call = (getDirective(CF.text,'MYCALL')||'').trim().toUpperCase();
    const m = /^([A-Z0-9]+)(?:-(\d+))?$/.exec(call);
    $('#wCall').value = m && m[1] !== 'N0CALL' ? m[1] : '';
    $('#wSsid').value = m && m[2] && [...$('#wSsid').options].some(o => o.value===m[2]) ? m[2] : '';
    $('#wCallOut').textContent = WIZ.callOut() || 'N0CALL';
    if (MY.lat!=null) { $('#wLat').value = MY.lat.toFixed(5); $('#wLon').value = MY.lon.toFixed(5); }
    $('#wBeacon').checked = !!getDirective(CF.text,'PBEACON');
    const panel = $('#rsPanel'); this.home = {parent:panel.parentNode, next:panel.nextSibling}; $('#wizRadioSlot').appendChild(panel);
    loadDevices();
    // How the radio connects: from what's set up already, else asked.
    const r0 = RADIOS.find(x => x.id === $('#rsRadio').value), kissNow = KTNC.cfg && KTNC.cfg.type === 'kiss';
    const conn = kissNow ? 'tnc' : r0 ? r0.group : '';
    $$('[name=wConn]').forEach(x => x.checked = x.value === conn);
    if (KTNC.cfg) { $('#wKissBaud').value = String(KTNC.cfg.baud || 19200); }
    this.conn();
    this.plan(); this.go(5); $('#wiz').classList.add('show'); setTimeout(() => $('#wPurpose input').focus(), 50);
  },
  close(){
    if (HOLD.active) holdToggle($('#wTxMode'));
    $('#wiz').classList.remove('show');
    if (this.home) { this.home.parent.insertBefore($('#rsPanel'), this.home.next); this.home = null; rsRadioOptions(); }
    try { localStorage.setItem('dws.setupDone', '1'); } catch(e){ QUIET(e); }
  },
  callOut(){ const c = $('#wCall').value.trim().toUpperCase(), s = $('#wSsid').value; return c ? c + (s ? '-'+s : '') : ''; },
  connKind(){ return ($$('[name=wConn]').find(x => x.checked) || {}).value || ''; },
  conn(){
    const k = this.connKind();
    $('#wizRadioSlot').style.display = k === 'usb' || k === 'iface' ? '' : 'none';
    $('#wTncBox').style.display = k === 'tnc' ? '' : 'none';
    if (k === 'usb' || k === 'iface') rsRadioOptions(k);
    if (k === 'tnc' && !DEV.ports.length && !this._lp) { this._lp = true; Promise.resolve(loadDevices()).then(() => { if (this.connKind() === 'tnc') this.conn(); }); }
    if (k === 'tnc') { const sel = $('#wKissCom'), cur = sel.value || (KTNC.cfg && KTNC.cfg.com) || '';
      sel.innerHTML = '<option value="">' + (DEV.ports.length ? 'Choose the TNC\'s COM port' : 'No COM ports found: plug in the TNC') + '</option>' + DEV.ports.map(p => `<option value="${esc(p.port)}">${esc(p.port + (p.desc && p.desc !== p.port ? ': ' + p.desc.replace(/\s*\((COM\d+)\)\s*$/, '') : ''))}</option>`).join('');
      if ([...sel.options].some(o => o.value === cur)) sel.value = cur; }
  },
  go(n){
    this.step = n;
    $$('.wpage').forEach(p => p.classList.toggle('on', +p.dataset.w === n));
    const at = this.order.indexOf(n); $('#wizDots').innerHTML = this.order.map((_, i) => `<i class="${i < at ? 'done' : i === at ? 'on' : ''}"></i>`).join('');
    $('#wBack').style.visibility = at > 0 ? '' : 'hidden'; if (n === 6) this.left();
    $('#wNext').textContent = this.justPurpose ? 'Save' : at === this.order.length - 1 && n !== 2 ? 'Finish' : n===2 ? 'Save and continue' : 'Next';
    if (n===3) { $('#wHeard').textContent = ''; $('#wStart').textContent = TNC.running ? 'Restart the TNC' : 'Start the TNC'; }
  },
  async next(){
    if (this.step===5) {
      const l = this.picked(); if (!this.justPurpose && !l.length) { toast('Pick at least one.', true); return; }
      this.plan(); await PURPOSE.set(l); if (l.length && !NAVM.pins) { NAVM.pins = [...new Set(l.flatMap(x => PURPOSE.PAGES[x]).concat('setup'))]; NAVM.save(); NAVM.place(); }
      if (this.justPurpose) { this.close(); toast(l.length ? 'Configuration now shows what you use.' : 'Configuration shows everything.'); return; }
    }
    if (this.step===0) {
      const c = this.callOut();
      if (!/^[A-Z0-9]{3,6}(-\d{1,2})?$/.test(c) || !/\d/.test(c)) { toast('Enter your callsign, like N0CALL.', true); $('#wCall').focus(); return; }
      $('#cMYCALL').value = c; formToText();
    }
    if (this.step===1) {
      const k = this.connKind();
      if (!k) { toast('Choose how your radio connects.', true); return; }
      if (k === 'tnc') {
        const com = $('#wKissCom').value; if (!com) { toast('Choose the TNC\'s COM port.', true); return; }
        try { KTNC.cfg = await api('/api/kisstnc', {tncType:'kiss', kissCom:com, kissBaud:$('#wKissBaud').value}); KTNC.show(); } catch(e){ toast(e.message, true); return; }
      } else if (KTNC.cfg && KTNC.cfg.type === 'kiss') {
        try { KTNC.cfg = await api('/api/kisstnc', {tncType:'direwolf'}); KTNC.show(); } catch(e){ toast(e.message, true); return; }
      }
    }
    if (this.step===2) {
      const la = parseCoord($('#wLat').value, true), lo = parseCoord($('#wLon').value, false), has = !isNaN(la) && !isNaN(lo);
      if (($('#wLat').value || $('#wLon').value) && !has) { toast('Check the latitude and longitude, or clear them.', true); return; }
      if ($('#wBeacon').checked && !has) { toast('A beacon needs your location.', true); return; }
      if ($('#wBeacon').checked) { $('#cBcnOn').checked = true; $('#bLat').value = la.toFixed(5); $('#bLon').value = lo.toFixed(5); const sv = $('#wSym').value; if (![...$('#bSym').options].some(o=>o.value===sv)) $('#bSym').add(new Option(sv, sv)); $('#bSym').value = sv; }
      else $('#cBcnOn').checked = false;
      formToText();
      if (has) CF.text = setLocationTag(CF.text, la, lo);
      $('#cfText').value = CF.text;
      try { await api('/api/write', {path:CF.file, text:CF.text, backup:true}); CF.saved = CF.text; cfDirty(); readStation(CF.text); $('#optConf').value = CF.file; saveOpts(); if (TNC.running) CF.savedSinceStart = true; }
      catch(e){ toast(e.message, true); return; }
    }
    const nx = this.order[this.order.indexOf(this.step) + 1];
    if (nx == null) { const l = this.picked(); this.close(); go(l.length === 1 && l[0] === 'map' ? 'map' : 'station'); return; }
    this.go(nx);
  }
};
$('#wCall').oninput = $('#wSsid').onchange = () => { $('#wCallOut').textContent = WIZ.callOut() || 'N0CALL'; };
$('#wNext').onclick = () => WIZ.next();
$$('[name=wConn]').forEach(x => x.addEventListener('change', () => WIZ.conn()));
$('#wBack').onclick = () => WIZ.go(WIZ.order[Math.max(0, WIZ.order.indexOf(WIZ.step) - 1)]);
$('#wPurpose').onchange = () => { WIZ.plan(); WIZ.go(5); };
$('#wLeft').onclick = e => { const b = e.target.closest('[data-wleft]'); if (!b) return; WIZ.close(); go('setup'); setTimeout(() => CFM.show(b.dataset.wleft), 50); };
$('#wSkip').onclick = async () => { if (CF.text !== CF.saved && !await ASK.yes('Leave setup without saving?')) return; WIZ.close(); if (CF.text !== CF.saved) CF.load(); };
$('#wizAgain').onclick = () => WIZ.open();
$('#wFindGo').onclick = () => findLocation($('#wFind').value, $('#wFindOut'), (la, lo) => { $('#wLat').value = la.toFixed(5); $('#wLon').value = lo.toFixed(5); });
$('#wFind').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#wFindGo').click(); } };
$('#wStart').onclick = async () => {
  $('#wStart').disabled = true;
  if (TNC.running) await restartTnc(); else await startTnc();
  const st = await tncReady(30000);
  $('#wStart').disabled = false; $('#wStart').textContent = 'Restart the TNC';
  $('#wHeard').textContent = st === 'ready' ? 'Running. Stations heard: ' + Object.keys(TNC.heard).length : st === 'slow' ? 'Running, still opening its ports…' : 'The TNC stopped right after starting. ' + startProblem();
  $('#wErr').innerHTML = $('#errCards').innerHTML;
};
$('#wTx').onclick = () => holdToggle($('#wTxMode'));
setInterval(() => { if ($('#wiz').classList.contains('show') && WIZ.step===3 && TNC.running) $('#wHeard').textContent = 'Running. Stations heard: '+Object.keys(TNC.heard).length; }, 1500);
document.addEventListener('keydown', e => { if (e.key==='Escape' && $('#wiz').classList.contains('show')) $('#wSkip').click(); });

/* ------------------------------------------------ boot */
(async function boot(){
  try { INFO = await api('/api/info'); } catch(e){ toast(e.message, true); }
  applyInfo(); loadOpts(); renderDevices(); setRunning(false);
  // prefill callsigns from config when available
  try {
    const c = await api('/api/read?path='+encodeURIComponent($('#optConf').value||'direwolf.conf'));
    window._bootConf = c.exists ? c.text : '';
    readStation(window._bootConf);
    const call = c.exists ? (getDirective(c.text,'MYCALL')||'') : '';
    if (call && !/^N0CALL/i.test(call)) { $('#msgFrom').value = $('#stFrom').value = call; $('#rawPkt').value = call+'>'+TOCALL+',WIDE1-1:>'; TNC.mycall = call; }
    const kv = parseKV(c.exists ? getDirective(c.text,'PBEACON')||'' : '');
    if (kv.lat) { $('#stLat').value = kv.lat; $('#stLon').value = kv.long||kv.lon||''; }
  } catch(e){ QUIET(e); }
  loadMapPrefs();
  if (new URLSearchParams(location.search).get('view') === 'map') { document.body.classList.add('mapOnly'); document.title = 'Map - CommsUnit'; setTimeout(() => go('map'), 0); }
  adoptRunningJobs().finally(connectEvents);
  loadAppSettings().then(() => { loadMapPrefs(); ISF.apply(); });
  OBJ.load(); LNKOBJ.load(); ADSB.load(); ACS.load(); GRP.load(); SHIPS.load(); DRONES.load(); SDRUI.load(); loadIsCache(); loadRfCache(); MESH.loadRecent(); ARAD.load(); HL.load(); EVT.load(); QUAKE.load(); PT.load(); FORMS.load(); REF.load(); ADDRCFG.load(); WSVC.load(); UPD.load(); SHARE.load(); try { KEPT.mark(); } catch(e){ QUIET(e); } setTimeout(() => TAGS.load(), 1500); LINK.load(); CHAT.load(); OREQ.load(); ISTX.load();
  try { NIGHT.init(); } catch(e){ QUIET(e); }
  let page = 'station'; try { page = localStorage.getItem('dws.page') || 'station'; } catch(e){ QUIET(e); }
  if ($(`section[data-page="${page}"]`)) go(page); else go('station');
  let done = false; try { done = localStorage.getItem('dws.setupDone') === '1'; } catch(e){ QUIET(e); }
  if (!done && INFO.tools.direwolf && !MY.call) setTimeout(() => WIZ.open(), 400);
})();
</script>
</body>
</html>
