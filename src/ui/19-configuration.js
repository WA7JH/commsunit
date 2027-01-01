const CFM = {
  groups:[
    {id:'station', name:'Station', h:['Station','Client ports','Backup and restore','Go-kit','Map pack','Windows service','Share the map','Updates']},
    // 3.48.0: Connections holds radios, feeds and links (APRS-IS, aircraft, ships, SDR receivers) and ports for other
    // programs; Other CommsUnits has its own entry. The old Aircraft and ships entry is gone (its sections moved here).
    {id:'radio', name:'Connections', h:['Connections','Internet (APRS-IS)','Aircraft (ADS-B)','Ships (AIS)','Drones (Remote ID)','GPS','SDR receivers','APRS from an SDR','Ports for other programs','TNC','Radio and interface','USB sound adapters','Sound card','Push to talk','Transmit level calibration']},
    {id:'link', name:'Other CommsUnits', h:['Other CommsUnits']},
    {id:'tags', name:'Tags and names', h:['Tags and names']},   // 3.82.0: always shown, so a station with no aircraft or ships of its own sees them too
    {id:'aprs', name:'APRS', h:['Beacon','Answering queries','Tactical names','Digipeater','Internet gateway']},
    {id:'wl', name:'Winlink', h:['Winlink']},
    {id:'addr', name:'Address search', h:['Address search']}
  ],
  cur:null, panels:{}, dirty:new Set(), selfSaved:['isTxPanel','acPanel','shPanel','tagPanel','dronePanel','wlPanel'],
  init(){
    if (this.ready) return; this.ready = true;
    $$('#cfForm .panel').forEach(p => { const h = p.querySelector('h2'); if (!h) return; const t = h.textContent.trim();
      const g = this.groups.find(g => g.h.some(x => t.startsWith(x))); if (g) { p.dataset.cfg = g.id; (this.panels[g.id] = this.panels[g.id] || []).push(p); } });
    const wrap = document.createElement('div'); wrap.className = 'cfgwrap'; const nav = document.createElement('nav'); nav.className = 'cfgnav'; nav.id = 'cfgNav'; nav.setAttribute('aria-label', 'Configuration sections');
    const form = $('#cfForm'); form.parentNode.insertBefore(wrap, form); wrap.appendChild(nav); wrap.appendChild(form);
    nav.innerHTML = `<input id="cfgFind" placeholder="Find a setting" aria-label="Find a setting">` + this.groups.map(g => `<button class="cfgitem" data-cfg="${g.id}"><b>${g.name}</b><span id="cfgSt_${g.id}"></span></button>`).join('') + '<div class="small muted" id="cfgFindNote" style="padding:4px 12px"></div>';
    nav.addEventListener('click', e => { const b = e.target.closest('.cfgitem'); if (b) this.show(b.dataset.cfg); });
    $('#cfgFind').addEventListener('input', () => this.find($('#cfgFind').value));
    $('#cfgFind').addEventListener('keydown', e => { if (e.key === 'Enter') this.find($('#cfgFind').value, true); });
    this.selfSaved.forEach(id => { const p = document.getElementById(id); if (!p) return;
      p.addEventListener('input', e => { if (e.target.matches('input,select,textarea')) this.dirty.add(id); });
      p.addEventListener('change', e => { if (e.target.matches('input[type=checkbox]') && e.target.closest('label.check')) return; if (e.target.matches('input,select,textarea')) this.dirty.add(id); });
      p.addEventListener('click', e => { if (e.target.closest('button')) setTimeout(() => this.dirty.delete(id), 50); });
    });
    try { PURPOSE.all = localStorage.getItem('dws.cfgAll') === '1'; } catch(e){ QUIET(e); } PURPOSE.render();
    let last = 'station'; try { last = localStorage.getItem('dws.cfgGroup') || 'station'; } catch(e){ QUIET(e); } if (last === 'air') last = 'radio';
    this.show(this.groups.some(g => g.id===last) ? last : 'station', true);
  },
  show(id, quiet){
    if (this.cur && this.cur !== id && !quiet) {
      const open = [...this.dirty].filter(pid => (this.panels[this.cur]||[]).some(p => p.id === pid));
      if (open.length) { ASK.yes('You changed settings in ' + open.map(pid => document.getElementById(pid).querySelector('h2').firstChild.textContent.trim()).join(' and ') + ' without saving them. Leave this section and discard those changes?', 'Discard the changes').then(y => { if (!y) return; open.forEach(pid => this.dirty.delete(pid)); this.show(id); }); return false; }
    }
    this.cur = id; try { localStorage.setItem('dws.cfgGroup', id); } catch(e){ QUIET(e); }
    if (id === 'air') id = 'radio';   // saved jumps from before 3.48.0
    if (id === 'radio' || id === 'link') setTimeout(() => { CONN.load(); LINK.load(); if (id === 'radio') SDRUI.load(); }, 0);
    if (id === 'aprs') setTimeout(() => DG.load(), 0); if (id === 'tags') setTimeout(() => { TAGS.load(); acRegLoad(); }, 0);
    $$('#cfForm .panel').forEach(p => { if (p.dataset.cfg) p.style.display = p.dataset.cfg === id ? '' : 'none'; });
    $$('#cfForm details').forEach(d => { const ps = [...d.querySelectorAll('.panel[data-cfg]')]; if (ps.length) d.style.display = ps.some(p => p.dataset.cfg === id) ? '' : 'none'; });   // the "by hand" fold-out belongs to Radio
    $$('#cfForm > .grid').forEach(g => { const ps = [...g.children].filter(c => c.classList.contains('panel')); if (ps.length) g.style.display = ps.some(p => p.style.display !== 'none') ? '' : 'none'; });
    $$('#cfgNav .cfgitem').forEach(b => b.classList.toggle('on', b.dataset.cfg === id));
    PURPOSE.groups(); this.status(); this.roll(); return true;
  },
  // ---- Tidy sections: set-up ones roll up to a one-line summary; optional ones not set up wait behind Add.
  opened:new Set(['Connections']), closed:new Set(), rollFor(k){ let R = {}; try { R = this.ROLL(); } catch(e){ QUIET(e); } return R[k] || Object.keys(R).filter(x => k.startsWith(x)).map(x => R[x])[0] || {}; },
  key(p){ const h = p.querySelector('h2'); return h ? (h.firstChild ? h.firstChild.textContent : h.textContent).trim() : ''; },
  dwAprs(){ return !$$('[name=tncType]').some(r => r.checked && r.value === 'kiss'); },
  tncChosen(){ return $$('[name=tncType]').some(r => r.checked); },
  aprsOn(){ return sdrRxOnly() || this.opened.has('APRS') || this.aprsSet() || (typeof TNC !== 'undefined' && TNC.running); },
  aprsSet(){ const t = CF.text || ''; return !!(getDirective(t, 'ADEVICE') || getDirective(t, 'PTT') || /CAT PTT/.test(t)) || !this.dwAprs(); },
  ROLL(){
    const t = (typeof CF !== 'undefined' && CF.text) || '', act = k => !!getDirective(t, k);
    const dw = this.dwAprs(), aprs = this.aprsOn(), chosen = aprs && this.tncChosen();
    const adsbOn = typeof ADSB !== 'undefined' && ADSB.cfg && (ADSB.cfg.on || (ADSB.cfg.feeds || []).length), aisOn = typeof SHIPS !== 'undefined' && SHIPS.cfg && (SHIPS.cfg.on || (SHIPS.cfg.source && SHIPS.cfg.source !== 'off'));
    const pb = parseKV(getDirective(t, 'PBEACON') || ''), ad = splitQuoted(getDirective(t, 'ADEVICE') || ''), rx = sdrRxOnly();
    return {
      'Station':{show:true, set:!!MY.call, sum:() => [MY.call, MY.lat != null ? (+MY.lat).toFixed(4) + ', ' + (+MY.lon).toFixed(4) : 'no position'].filter(Boolean).join(' · ')},
      'Client ports':{opt:true, set:act('AGWPORT') || act('KISSPORT'), sum:() => 'AGW ' + (getDirective(t, 'AGWPORT') || '8000') + ' · KISS ' + (getDirective(t, 'KISSPORT') || '8001'), add:'Client ports for other programs'},
      'Backup and restore':{show:true, set:true, sum:() => 'Download a backup, restore one, or open the daily copies'},
      'Go-kit':{show:true, set:true, sum:() => { const g = (typeof GOKIT !== 'undefined' && GOKIT.st) || {}; return g.dir ? 'Kit in ' + g.dir + ((g.items || []).length ? '' : ' · not built yet') : 'Not set up: choose where the kit goes'; }},
      'Map pack':{show:true, set:true, sum:() => { const p = (typeof PACK !== 'undefined' && PACK.st) || {}; return p.ok ? (p.name || p.path.split(/[\\/]/).pop()) + ' · ' + (p.mode === 'always' ? 'always used' : 'used without internet') : p.path ? 'Can\'t be read: ' + (p.error || 'file not found') : 'None: the map works offline only where you\'ve looked before'; }},
      'Windows service':{show:true, set:true, sum:() => { const w = (typeof WSVC !== 'undefined' && WSVC.st) || {}; return !w.windows ? 'Available on Windows' : !w.installed ? 'Not installed' : (w.state === 'running' ? 'Running as a service' : 'Installed') + (w.unattended ? ' · unattended' : '') + (w.tray ? ' · tray icon' : ''); }},
      'Share the map':{show:true, set:true, sum:() => { const h = (typeof SHARE !== 'undefined' && SHARE.st) || {}; return h.on ? 'Sharing on port ' + (h.port || 8750) + ((h.saver || {}).on ? ' · screen saver on' : '') + (h.roku ? ' · Roku ' + h.roku : '') : 'Off'; }},
      'Updates':{show:true, set:true, sum:() => { const u = (typeof UPD !== 'undefined' && UPD.st) || {}; return 'CommsUnit ' + (u.current || '') + (u.available ? ' · ' + u.available + ' ready to install' : ' · up to date') + (u.autoInstall ? ' · installs automatically' : ''); }},
      'Winlink':{show:true, set:true, sum:() => { const w = (typeof WLM !== 'undefined' && WLM.st) || {}; return w.remote ? 'Through the Control Station' : [w.call || 'No account', w.hasPassword ? 'password saved' : 'no password', w.pat ? 'Pat ready' : 'no Pat'].join(' · '); }},
      'Connections':{show:true, set:true, sum:() => { const el = document.getElementById('cfgSt_radio'), t = el ? el.textContent : ''; return t && !/^Nothing/.test(t) ? t : 'Your radios, feeds and links'; }},
      'Ports for other programs':{show:true, set:true, sum:() => 'KISS, AGW and the other ports programs on this computer can use'},
      'Other CommsUnits':{show:true, set:true, sum:() => { const d = (typeof LINK !== 'undefined' && LINK.d) || {}; return d.on ? 'Linking on' + ((d.peers || []).length ? ' · ' + d.peers.length + ' station' + (d.peers.length > 1 ? 's' : '') : '') : 'Off: this station doesn\'t link with other CommsUnits'; }},
      'Internet (APRS-IS)':{opt:true, set:typeof ISTX !== 'undefined' && ISTX.st && ISTX.st.tx, sum:() => ISTX.ready() ? 'Sending, logged in and verified' : 'Sending is on, not verified yet', add:'Internet (APRS-IS) sending'},
      'TNC':{show:aprs && !!this.byHand, set:chosen && this.aprsSet(), sum:() => dw ? 'Dire Wolf with a sound card' : 'KISS TNC on ' + ((KTNC.cfg && KTNC.cfg.com) || 'a COM port')},
      'Radio and interface':{show:chosen && dw && !!this.byHand, set:this.aprsSet(), sum:() => ($('#rsRadio') && $('#rsRadio').selectedOptions[0] ? $('#rsRadio').selectedOptions[0].textContent : 'Radio') + ($('#rsIface') && $('#rsIface').selectedOptions[0] ? ' · ' + $('#rsIface').selectedOptions[0].textContent : '')},
      'Sound card':{show:chosen && dw && !!this.byHand, set:!!ad.length, sum:() => ad.length ? ad.join(' / ') : ''},
      'Push to talk':{show:chosen && dw && !!this.byHand, set:act('PTT') || /CAT PTT/.test(t), sum:() => /CAT PTT/.test(t) ? 'CAT command' : getDirective(t, 'PTT') || ''},
      'USB sound adapters':{show:chosen && dw && !!this.byHand, set:true, noroll:true},
      'Transmit level calibration':{hideIf:rx, show:chosen && dw && !!(this.byHand || this.calib), set:true, sum:() => 'A steady tone for setting deviation, with the TNC stopped'},
      'Beacon':{hideIf:rx, opt:true, set:act('PBEACON') || act('TBEACON'), sum:() => act('TBEACON') ? 'From GPS, SmartBeaconing' : 'Every ' + (pb.every || 10) + ' min' + (pb.via ? ' via ' + pb.via : '') + (getBothBeacon(t) ? ' · radio and internet' : pb.sendto ? ' · internet only' : ' · by radio'), add:'Position beacon'},
      'Answering queries':{show:true, set:true, sum:() => $('#aaOn') && $('#aaOn').checked ? 'Answers queries to your callsign' : 'Off'},
      'Tactical names':{opt:true, set:typeof TACT !== 'undefined' && !!((TACT.text || '').trim() || TAGS.others('tac').length), sum:() => (TACT.text || '').trim().split(/\r?\n/).filter(Boolean).length + ' names' + (TAGS.others('tac').length ? ' · ' + TAGS.others('tac').length + ' from linked stations' : ''), add:'Tactical names'},
      'Digipeater':{hideIf:rx, opt:true, set:typeof DG !== 'undefined' && DG.d && !!DG.d.digiMode, sum:() => (DG.d.digiMode === 'wide' ? 'Wide area' : 'Fill-in') + (DG.d.digiCount ? ' · ' + DG.d.digiCount + ' repeated' : ''), add:'Digipeater'},
      'Internet gateway (IGate)':{opt:true, set:typeof DG !== 'undefined' && DG.d && DG.d.igOn, sum:() => 'Gating' + (DG.d.igUp ? ' · ' + DG.d.igUp + ' up' : '') + (DG.d.igTx ? ' · messages to radio on' : ''), add:'Internet gateway (IGate)'},
      'Aircraft (ADS-B)':{opt:true, rm:true, set:!!adsbOn, sum:() => ADSB.cfg.source === 'off' && !(ADSB.cfg.feeds || []).length ? 'Off' : ADSB.cfg.source === 'sdr' ? 'From an SDR on this computer' : 'From ' + (ADSB.cfg.host || 'the network') + ((ADSB.cfg.feeds || []).length ? ' + ' + ADSB.cfg.feeds.length + ' more' : ''), add:'Aircraft (ADS-B)'},
      'Ships (AIS)':{opt:true, rm:true, set:!!aisOn, sum:() => SHIPS.cfg.source === 'off' ? 'Off' : SHIPS.cfg.source === 'sdr' ? 'From an SDR on this computer' : 'From ' + (SHIPS.cfg.host || 'the network'), add:'Ships (AIS)'},
      'Drones (Remote ID)':{opt:true, set:typeof DRONES !== 'undefined' && !!(DRONES.cfg && DRONES.cfg.on), sum:() => DRONES.sources(), add:'Drones (Remote ID)'},
      'GPS':{opt:true, set:typeof GPSF !== 'undefined' && (GPSF.on() || GPSF.piOn()), sum:() => (GPSF.on() ? GPSF.status()[1] : 'Sky Harbor: ' + GPSF.piStatus()[1].replace(/^. /, '')).replace(/^. /, ''), add:'GPS receiver'},
      'APRS from an SDR':{opt:true, set:rx, sum:() => { const a = SDRUI.st.aprs; return 'Receive only · SDR ' + (a.index + 1) + ' on ' + a.freq + ' MHz' + (a.running ? ' · listening' : ''); }, add:'APRS, receive only, from an SDR'},
      'SDR receivers on this computer':{opt:true, set:!!((ADSB.cfg && ADSB.cfg.source === 'sdr') || (SHIPS.cfg && SHIPS.cfg.source === 'sdr')), sum:() => 'Feeding ' + [ADSB.cfg && ADSB.cfg.source === 'sdr' ? 'aircraft' : '', SHIPS.cfg && SHIPS.cfg.source === 'sdr' ? 'ships' : ''].filter(Boolean).join(' and '), add:'SDR receivers on this computer'}
    };
  },
  roll(){
    if (!this.ready) return;
    if (!this.tncInit && CF.loaded && typeof KTNC !== 'undefined' && KTNC.cfg) { this.tncInit = true; if (KTNC.cfg.type !== 'kiss' && !this.aprsSet()) $$('[name=tncType]').forEach(r => r.checked = false); }
    let R; try { R = this.ROLL(); } catch(e){ return; }
    const adds = [];
    (this.panels[this.cur] || []).forEach(p => {
      const k = this.key(p), r = R[k] || Object.keys(R).map(x => x).filter(x => k.startsWith(x)).map(x => R[x])[0]; if (!r) return;
      if (p.style.display === 'none' && p.dataset.cfg !== this.cur) return;
      const visible = r.hideIf ? false : r.opt ? (r.set || this.opened.has(k)) : (r.show !== false);
      p.style.display = visible ? '' : 'none';
      if (r.opt && !r.set && !this.opened.has(k) && !r.hideIf) adds.push([k, r.add || k]);
      const rolled = visible && !r.noroll && (r.set ? !this.opened.has(k) : this.closed.has(k));   // set up: rolled until opened; being set up: open until closed
      p.classList.toggle('cfg-rolled', rolled);
      let sm = p.querySelector(':scope > .cfg-sum'); if (!sm) { sm = document.createElement('div'); sm.className = 'cfg-sum'; p.querySelector('h2').after(sm); }
      let sumText = ''; try { sumText = rolled && r.sum ? r.sum() : ''; } catch(e){ QUIET(e); }
      sm.textContent = sumText; sm.hidden = !rolled;
      const h = p.querySelector('h2'); h.classList.toggle('cfg-tog', !r.noroll);
      // A section being added and not set up yet gets a Remove button to put it back behind Add.
      let cx = h.querySelector(':scope > .cfg-cancel'); const adding = visible && r.opt && (!r.set || r.rm);
      if (adding && !cx) { cx = document.createElement('button'); cx.type = 'button'; cx.className = 'btn sm ghost cfg-cancel'; cx.textContent = 'Remove'; cx.title = 'Take this section away; add it again any time'; cx.dataset.cfgcancel = k; h.appendChild(cx); }
      if (cx) { cx.hidden = !adding; cx.dataset.on = r.set ? '1' : ''; if (r.rm) cx.title = r.set ? 'Stop this feed and take it away; add it again any time' : 'Take this section away; add it again any time'; }
    });
    // the "by hand" fold-out follows the Dire Wolf radio panels
    $$('#cfForm details').forEach(d => { const ps = [...d.querySelectorAll('.panel[data-cfg]')]; if (ps.length && ps.some(p => p.dataset.cfg === this.cur)) d.style.display = (R['Radio and interface'] || {}).show ? '' : 'none'; });
    $$('#cfForm > .grid').forEach(g => { const ps = [...g.children].filter(c => c.classList.contains('panel')); if (ps.length) g.style.display = ps.some(p => p.style.display !== 'none') ? '' : 'none'; });
    let bar = $('#cfgAddBar');
    if (!bar) { bar = document.createElement('div'); bar.id = 'cfgAddBar'; bar.className = 'cfg-addbar'; $('#cfForm').prepend(bar); }
    const sel = this.cur === 'radio' ? '' : adds.length ? `<select id="cfgAdd" aria-label="Add a section"><option value="">＋ Add…</option>${adds.map(([k, n]) => `<option value="${esc(k)}">${esc(n)}</option>`).join('')}</select>` : '';
    if (bar.dataset.k !== this.cur + '|' + adds.map(a => a[0]).join(',')) { bar.innerHTML = sel; bar.dataset.k = this.cur + '|' + adds.map(a => a[0]).join(','); }
    bar.hidden = !sel;
  },
  BYHAND:['TNC', 'Radio and interface', 'USB sound adapters', 'Sound card', 'Push to talk'],
  openSection(k){ if (this.BYHAND.some(x => k.startsWith(x))) { if (!this.byHand) { this.byHand = true; try { CONN.render(); } catch(e){ QUIET(e); } } } if (k.startsWith('Transmit level')) this.calib = true; this.opened.add(k); this.roll(); const p = (this.panels[this.cur] || []).find(x => this.key(x) === k || this.key(x).startsWith(k)); if (p) { p.scrollIntoView({block:'start', behavior:'smooth'}); p.classList.add('cfghit'); setTimeout(() => p.classList.remove('cfghit'), 1400); } },
  // Open the group holding an element (used by links elsewhere that point at a setting).
  reveal(el){ const pp = el && el.closest && el.closest('#cfForm .panel'); if (pp) { const k = this.key(pp); if (k && !this.opened.has(k)) { this.opened.add(k); setTimeout(() => this.roll(), 0); } }
    const p = el && el.closest && el.closest('#cfForm .panel'); if (p && p.dataset.cfg && p.dataset.cfg !== this.cur) this.show(p.dataset.cfg, true); const d = el && el.closest && el.closest('#cfForm details'); if (d && !d.open) d.open = true; },
  find(q, go2){
    q = (q||'').trim().toLowerCase(); $('#cfgFindNote').textContent = '';
    if (q.length < 2) return;
    const els = $$('#cfForm h2, #cfForm label, #cfForm .l, #cfForm .hint, #cfForm h3');
    const hit = els.find(el => el.closest('.panel[data-cfg]') && el.textContent.toLowerCase().includes(q));
    if (!hit) { $('#cfgFindNote').textContent = 'No setting matches.'; return; }
    this.reveal(hit); $('#cfgFindNote').textContent = 'In ' + this.groups.find(g => g.id === this.cur).name;
    if (go2 || q.length >= 3) { hit.scrollIntoView({block:'center'}); hit.classList.add('cfghit'); setTimeout(() => hit.classList.remove('cfghit'), 1600); }
  },
  status(){
    const t = (typeof CF !== 'undefined' && CF.text) || '', has = re => re.test(t);
    const ptt = /^\s*PTT\s+(.+)$/mi.exec(t), cat = /^# (?:CommsUnit|Dire Wolf Studio) CAT PTT/m.test(t), pb = /^\s*PBEACON\b.*every=(\d+)/mi.exec(t);
    const st = {
      station:MY.call || 'No callsign set yet',
      wl:(typeof WLM !== 'undefined' && WLM.st) ? (WLM.st.remote ? 'Through the Control Station' : [WLM.st.call || 'No account', WLM.st.hasPassword ? '' : 'no password', WLM.st.pat ? '' : 'no Pat'].filter(Boolean).join(' · ')) : '',
      radio:[sdrRxOnly() ? 'APRS from an SDR (receive only)' : CFM.aprsOn() ? 'APRS' + (typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss' && KTNC.cfg.com ? ' (TNC on ' + KTNC.cfg.com + ')' : cat ? ' (PTT by CAT)' : ptt ? '' : ', not set up') : '', (typeof ISTX !== 'undefined' && ISTX.st && ISTX.st.rxConn && !ISTX.st.tx) ? 'internet (receive only)' : '', (typeof CONN !== 'undefined' && CONN.list.length) ? CONN.list.length + ' data radio' + (CONN.list.length === 1 ? '' : 's') : '', (typeof ISTX !== 'undefined' && ISTX.ready()) ? 'internet' : '', (typeof LINK !== 'undefined' && LINK.d && LINK.d.peers.length) ? LINK.d.peers.length + ' CommsUnit link' + (LINK.d.peers.length === 1 ? '' : 's') : ''].filter(Boolean).join(' · ') || 'Nothing set up yet',
      aprs:[pb ? 'Beacon every ' + pb[1] + ' min' : has(/^\s*PBEACON\b/mi) ? 'Beacon on' : 'No beacon', (typeof DG !== 'undefined' && DG.d && DG.d.digiMode) || has(/^\s*DIGIPEAT\b/mi) ? 'digi on' : 'digi off', (typeof DG !== 'undefined' && DG.d && DG.d.igOn) || has(/^\s*IGSERVER\b/mi) ? 'IGate on' : 'IGate off'].join(' · '),
      internet:'Sending to APRS-IS: ' + (typeof ISTX !== 'undefined' && ISTX.ready() ? 'on' : 'off') + ' · answers ' + ((typeof GRP !== 'undefined' && GRP.st.autoAnswer) ? 'on' : 'off'),
      tags:(() => { try { const m = Object.keys(TAGS.mine('ac')).length + Object.keys(TAGS.mine('sh')).length + Object.keys(TAGS.mine('shi')).length, o = ['ac', 'sh', 'shi'].reduce((n, k) => n + TAGS.others(k).length, 0); return m + ' of yours' + (o ? ' · ' + o + ' from linked stations' : ''); } catch(e){ return ''; } })(),
      link:(() => { const d = (typeof LINK !== 'undefined' && LINK.d) || {}; return d.on ? 'Linking on' + ((d.peers || []).length ? ' · ' + d.peers.length + ' station' + (d.peers.length > 1 ? 's' : '') : '') : 'Off'; })(),
      air:(() => { try { const n = (ADSB.cfg && ADSB.cfg.on ? 1 : 0) + ((ADSB.cfg && ADSB.cfg.feeds) || []).length; return (n ? n + ' aircraft source' + (n===1?'':'s') : 'No aircraft') + ' · ' + (SHIPS.cfg && (SHIPS.cfg.on || (SHIPS.cfg.source && SHIPS.cfg.source !== 'off')) ? 'ships on' : 'ships off'); } catch(e){ return ''; } })()
    };
    this.groups.forEach(g => { const el = document.getElementById('cfgSt_'+g.id); if (el) el.textContent = st[g.id] || ''; });
  }
};
// Links elsewhere that scroll to a setting open its group first.
(() => { const of = HTMLElement.prototype.focus; HTMLElement.prototype.focus = function(...a){ try { if (CFM.ready && this.closest && this.closest('#cfForm')) CFM.reveal(this); } catch(e){ QUIET(e); } return of.apply(this, a); }; })();
(() => { const orig = Element.prototype.scrollIntoView; Element.prototype.scrollIntoView = function(...a){ try { if (CFM.ready && this.closest && this.closest('#cfForm')) CFM.reveal(this); } catch(e){ QUIET(e); } return orig.apply(this, a); }; })();

$('#verLine').onclick = e => { e.preventDefault(); go('docs'); };

/* ================================================ BUOYS AND LIGHTS */
// AIS aids to navigation (message 21) plus, optionally, every lighted aid in the Coast Guard Light List.
// Lights flash their published characteristic (e.g. "Fl G 4s"); without one, the standard IALA rhythm for the mark type.
const ATON_TYPES = {0:'Aid to navigation',1:'Reference point',2:'RACON',3:'Offshore structure',4:'Spare',5:'Light',6:'Sector light',7:'Leading light, front',8:'Leading light, rear',
  9:'North cardinal beacon',10:'East cardinal beacon',11:'South cardinal beacon',12:'West cardinal beacon',13:'Port hand beacon',14:'Starboard hand beacon',15:'Preferred channel beacon (port)',16:'Preferred channel beacon (starboard)',
  17:'Isolated danger beacon',18:'Safe water beacon',19:'Special mark beacon',20:'North cardinal buoy',21:'East cardinal buoy',22:'South cardinal buoy',23:'West cardinal buoy',24:'Port hand buoy',25:'Starboard hand buoy',
  26:'Preferred channel buoy (port)',27:'Preferred channel buoy (starboard)',28:'Isolated danger buoy',29:'Safe water buoy',30:'Special mark buoy',31:'Light vessel / platform'};
// US waters (IALA Region B): port hand marks green, starboard hand red ("red right returning").
function atonStyle(t){ const st = atonStyle0(t); st.float = t >= 20 && t <= 31; return st; }   // 3.44.1: floating (buoy) or fixed (beacon)
function atonStyle0(t){
  if ([24,13].includes(t)) return {kind:'can', fill:'#1E9E54', def:'Fl G 4s'};
  if ([25,14].includes(t)) return {kind:'nun', fill:'#D6333B', def:'Fl R 4s'};
  if ([26,15].includes(t)) return {kind:'can', fill:'#1E9E54', band:'#D6333B', def:'Fl (2+1) G 6s'};
  if ([27,16].includes(t)) return {kind:'nun', fill:'#D6333B', band:'#1E9E54', def:'Fl (2+1) R 6s'};
  if ([20,9].includes(t)) return {kind:'pillar', fill:'#141414', band:'#F2C511', top:'NN', def:'VQ W'};
  if ([21,10].includes(t)) return {kind:'pillar', fill:'#141414', band:'#F2C511', top:'EE', def:'VQ (3) W 5s'};
  if ([22,11].includes(t)) return {kind:'pillar', fill:'#F2C511', band:'#141414', top:'SS', def:'VQ (6) + LFl W 10s'};
  if ([23,12].includes(t)) return {kind:'pillar', fill:'#F2C511', band:'#141414', top:'WW', def:'VQ (9) W 10s'};
  if ([28,17].includes(t)) return {kind:'pillar', fill:'#141414', band:'#D6333B', def:'Fl (2) W 5s'};
  if ([29,18].includes(t)) return {kind:'sphere', fill:'#D6333B', band:'#FFFFFF', def:'Mo (A) W 8s'};
  if ([30,19].includes(t)) return {kind:'pillar', fill:'#F2C511', def:'Fl Y 4s'};
  if ([5,6,7,8].includes(t)) return {kind:'light', fill:'#E9EDF0', def:'Fl W 4s'};
  if (t === 31) return {kind:'light', fill:'#D6333B', def:'Fl W 10s'};
  if (t === 2) return {kind:'racon', fill:'#7C8B96', def:''};
  return {kind:'dot', fill:'#7C8B96', def:''};
}
// Light List aid type/color to a style (aids that don't send AIS).
function llStyle(a){
  const c = (a.color||'').toUpperCase(), t = (a.type||'').toUpperCase(), ch = (a.char||'').toUpperCase();
  const col = /\bG\b/.test(ch) || /GREEN/.test(c) ? 'G' : /\bR\b/.test(ch) || /RED/.test(c) ? 'R' : /\bY\b/.test(ch) || /YELLOW/.test(c) ? 'Y' : 'W';
  if (/BUOY/.test(t) || /BUOY/.test((a.name||'').toUpperCase())) return col === 'G' ? {kind:'can', fill:'#1E9E54'} : col === 'R' ? {kind:'nun', fill:'#D6333B'} : col === 'Y' ? {kind:'pillar', fill:'#F2C511'} : {kind:'sphere', fill:'#D6333B', band:'#FFFFFF'};
  return {kind:'light', fill:col === 'G' ? '#1E9E54' : col === 'R' ? '#D6333B' : '#E9EDF0'};
}
