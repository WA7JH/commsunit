const CFM = {
  // 3.91.0: Basics first, and each setting in one place. In each group the sections stand in the order given here;
  // the ones after "more" wait behind Show more settings until they're in use.
  groups:[
    {id:'basics', name:'Basics', title:'The basics', about:'Your callsign and where you are. Everything else is optional.', h:['Your station']},
    {id:'radio', name:'Radios and feeds', about:'What is plugged in, and what arrives over the network.', h:['Connections','Internet (APRS-IS)','Aircraft (ADS-B)','Ships (AIS)','Drones (Remote ID)','GPS','SDR receivers','APRS from an SDR','Ports for other programs']},
    {id:'link', name:'Other CommsUnits', about:'Share the map, messages and radios with your other stations.', h:['Other CommsUnits']},
    {id:'aprs', name:'APRS and Winlink', about:'How your station announces itself and sends mail.', h:['Beacon','Winlink','Digipeater','Internet gateway','Answering queries','Tactical names']},
    {id:'tags', name:'Tags and names', about:'Your own names and marks for what is on the map.', h:['Tags and names']},   // 3.82.0: always shown, so a station with no aircraft or ships of its own sees them too
    {id:'pc', name:'This computer', about:'Updates, backups, how CommsUnit behaves, and going portable.', h:['Updates','App behavior','Windows service','Share the map','Backup and restore','Go-kit','Map pack','Address search','First-time setup']},
    {id:'adv', name:'Advanced', about:'For people who know Dire Wolf, the program behind APRS by radio. Most stations never need these.', h:['TNC','Radio and interface','USB sound adapters','Sound card','Push to talk','Modem speed','Transmit level calibration','Client ports','Dire Wolf folder','direwolf.conf']}
  ],
  ALIAS:{station:'basics', air:'radio', wl:'aprs', addr:'pc'},   // names from before 3.91.0
  cur:null, panels:{}, dirty:new Set(), selfSaved:['isTxPanel','acPanel','shPanel','tagPanel','dronePanel','wlPanel'],
  init(){
    if (this.ready) return; this.ready = true;
    $$('#cfForm .panel').forEach(p => { const h = p.querySelector('h2'); if (!h) return; const t = h.textContent.trim();
      const g = this.groups.find(g => g.h.some(x => t.startsWith(x))); if (g) { p.dataset.cfg = g.id; (this.panels[g.id] = this.panels[g.id] || []).push(p); } });
    const box = $('#cfForm'), at = (g, p) => g.h.findIndex(x => this.key(p).startsWith(x)), moved = new Set();
    this.groups.forEach(g => (this.panels[g.id] || []).sort((a, b) => at(g, a) - at(g, b)).forEach(p => { const fold = p.closest('#advAudio'), e = fold || p; if (!moved.has(e)) { moved.add(e); box.appendChild(e); } }));
    box.insertAdjacentHTML('afterbegin', '<div id="cfgHead"><div class="cfgt" id="cfgTitle"></div><p id="cfgAbout"></p></div>'); $('#cfgHead').appendChild($('#cfBar')); box.insertAdjacentHTML('beforeend', '<button class="btn sm ghost" type="button" id="cfgMore" hidden></button>');
    $('#cfgMore').onclick = () => { if (this.more.has(this.cur)) this.more.delete(this.cur); else this.more.add(this.cur); this.roll(); };
    const wrap = document.createElement('div'); wrap.className = 'cfgwrap'; const nav = document.createElement('nav'); nav.className = 'cfgnav'; nav.id = 'cfgNav'; nav.setAttribute('aria-label', 'Configuration sections');
    const form = $('#cfForm'); form.parentNode.insertBefore(wrap, form); wrap.appendChild(nav); wrap.appendChild(form);
    nav.innerHTML = `<label class="l" for="cfgFind">Find any setting</label><input id="cfgFind" type="text" autocomplete="off" placeholder="Such as beacon or backup">` + this.groups.map(g => `<button class="cfgitem" type="button" data-cfg="${g.id}"><b>${g.name}</b><span id="cfgSt_${g.id}"></span></button>`).join('') + '<div class="small muted" id="cfgFindNote" style="padding:4px 12px"></div>';
    nav.addEventListener('click', e => { const b = e.target.closest('.cfgitem'); if (b) { $('#cfgFind').value = ''; this.q = ''; this.show(b.dataset.cfg); } });
    $('#cfgFind').addEventListener('input', () => this.find($('#cfgFind').value));
    $('#cfgFind').addEventListener('keydown', e => { if (e.key === 'Enter') this.find($('#cfgFind').value, true); });
    this.selfSaved.forEach(id => { const p = document.getElementById(id); if (!p) return;
      p.addEventListener('input', e => { if (e.target.matches('input,select,textarea')) this.dirty.add(id); });
      p.addEventListener('change', e => { if (e.target.matches('input[type=checkbox]') && e.target.closest('label.check')) return; if (e.target.matches('input,select,textarea')) this.dirty.add(id); });
      p.addEventListener('click', e => { if (e.target.closest('button')) setTimeout(() => this.dirty.delete(id), 50); });
    });
    BASICS.init(); this.show('basics', true);
  },
  more:new Set(), q:'', CARDS:['Internet (APRS-IS)', 'Aircraft (ADS-B)', 'Ships (AIS)', 'Drones (Remote ID)', 'GPS', 'APRS from an SDR'],   // each has its card under Connections, which opens it
  show(id, quiet){
    id = this.ALIAS[id] || id; if (!this.groups.some(g => g.id === id)) id = 'basics'; if (!this.ready) this.init();
    if (this.cur && this.cur !== id && !quiet) {
      const open = [...this.dirty].filter(pid => (this.panels[this.cur]||[]).some(p => p.id === pid));
      if (open.length) { ASK.yes('You changed settings in ' + open.map(pid => document.getElementById(pid).querySelector('h2').firstChild.textContent.trim()).join(' and ') + ' without saving them. Leave this section and discard those changes?', 'Discard the changes').then(y => { if (!y) return; open.forEach(pid => this.dirty.delete(pid)); this.show(id); }); return false; }
    }
    this.cur = id; if (this.q) { this.q = ''; $('#cfgFind').value = ''; } const g = this.groups.find(x => x.id === id); $('#cfgTitle').textContent = g.title || g.name; $('#cfBar').classList.toggle('need', ['basics', 'aprs', 'adv'].includes(id)); $('#cfgAbout').textContent = g.about; $('#cfgFindNote').textContent = '';
    if (id === 'radio' || id === 'link') setTimeout(() => { CONN.load(); LINK.load(); if (id === 'radio') SDRUI.load(); }, 0);
    if (id === 'aprs') setTimeout(() => { DG.load(); WLM.settings(); }, 0); if (id === 'tags') setTimeout(() => { TAGS.load(); acRegLoad(); }, 0);
    if ($('#cfgHits')) $('#cfgHits').hidden = true;
    $$('#cfForm .panel').forEach(p => { if (p.dataset.cfg) p.style.display = p.dataset.cfg === id ? '' : 'none'; });
    $$('#cfForm details').forEach(d => { const ps = [...d.querySelectorAll('.panel[data-cfg]')]; if (ps.length) d.style.display = ps.some(p => p.dataset.cfg === id) ? '' : 'none'; });   // the "by hand" fold-out belongs to Radio
    $$('#cfForm > .grid').forEach(g => { g.style.display = 'none'; });   // what was in them stands by itself now
    $$('#cfgNav .cfgitem').forEach(b => b.classList.toggle('on', b.dataset.cfg === id));
    this.status(); this.roll(); return true;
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
      'Your station':{show:true, set:true, noroll:true},
      'App behavior':{show:true, set:true, sum:() => ($('#setAuto').checked ? 'APRS starts by itself' : 'APRS starts when you start it') + ' · ' + ($('#setClose').value === 'keep' ? 'keeps running when the window closes' : 'stops when the window closes') + ' · ' + ($('#setUnits').value === 'km' ? 'kilometers' : 'miles')},
      'First-time setup':{show:true, set:true, btn:'Open', sum:() => 'Go through the setup questions again'},
      'Address search':{show:true, set:true, btn:'Open', sum:() => 'Find an address on the map without internet'},
      'Tags and names':{show:true, set:true, noroll:true},
      'Modem speed':{show:true, set:true, sum:() => (getDirective(t, 'MODEM') || '1200') + (/^\d+$/.test(getDirective(t, 'MODEM') || '1200') ? ' baud' : '')},
      'Dire Wolf folder':{show:true, set:true, sum:() => INFO.toolDir || 'Not found'},
      'direwolf.conf':{show:true, set:true, btn:'Open', sum:() => 'The file itself' + (CF.file ? ': ' + CF.file : '')},
      'Client ports':{opt:true, set:act('AGWPORT') || act('KISSPORT'), sum:() => 'AGW ' + (getDirective(t, 'AGWPORT') || '8000') + ' · KISS ' + (getDirective(t, 'KISSPORT') || '8001'), add:'Client ports for other programs'},
      'Backup and restore':{show:true, set:true, btn:'Open', sum:() => 'Download a backup, restore one, or open the daily copies'},
      'Go-kit':{show:true, set:true, btn:'Open', sum:() => { const g = (typeof GOKIT !== 'undefined' && GOKIT.st) || {}; return g.dir ? 'Kit in ' + g.dir + ((g.items || []).length ? '' : ' · not built yet') : 'Not set up: choose where the kit goes'; }},
      'Map pack':{show:true, set:true, btn:'Open', sum:() => { const p = (typeof PACK !== 'undefined' && PACK.st) || {}; const q = (typeof MYM !== 'undefined' && MYM.d) || {mine:[]}; if (q.now) return q.now.name + ': ' + q.now.step.toLowerCase(); if (q.mine.length) return q.mine.map(m => m.name).join(', ') + (q.mine.some(m => m.wait) ? ' · update waiting' : '') + ' · ' + (q.mode === 'always' ? 'always used' : 'used without internet'); return p.ok ? (p.name || p.path.split(/[\\/]/).pop()) + ' · ' + (p.mode === 'always' ? 'always used' : 'used without internet') : p.path ? 'Can\'t be read: ' + (p.error || 'file not found') : 'None: the map works offline only where you\'ve looked before'; }},
      'Windows service':{show:true, set:true, sum:() => { const w = (typeof WSVC !== 'undefined' && WSVC.st) || {}; return !w.windows ? 'Available on Windows' : !w.installed ? 'Not installed' : (w.state === 'running' ? 'Running as a service' : 'Installed') + (w.unattended ? ' · unattended' : '') + (w.tray ? ' · tray icon' : ''); }},
      'Share the map':{show:true, set:true, sum:() => { const h = (typeof SHARE !== 'undefined' && SHARE.st) || {}; return h.on ? 'Sharing on port ' + (h.port || 8750) + ((h.saver || {}).on ? ' · screen saver on' : '') + (h.roku ? ' · Roku ' + h.roku : '') : 'Off'; }},
      'Updates':{show:true, set:true, btn:'Open', sum:() => { const u = (typeof UPD !== 'undefined' && UPD.st) || {}; return 'CommsUnit ' + (u.current || '') + (u.available ? ' · ' + u.available + ' ready to install' : ' · up to date') + (u.autoInstall ? ' · installs automatically' : ''); }},
      'Winlink':{show:true, set:true, ttl:'Winlink account and mail', sum:() => { const w = (typeof WLM !== 'undefined' && WLM.st) || {}; return w.remote ? 'Through the Control Station' : [w.call || 'No account', w.hasPassword ? 'password saved' : 'no password', w.pat ? 'Pat ready' : 'no Pat'].join(' · '); }},
      'Connections':{show:true, set:true, noroll:true, sum:() => { const el = document.getElementById('cfgSt_radio'), t = el ? el.textContent : ''; return t && !/^Nothing/.test(t) ? t : 'Your radios, feeds and links'; }},
      'Ports for other programs':{show:true, set:true, sum:() => 'KISS, AGW and the other ports programs on this computer can use'},
      'Other CommsUnits':{show:true, set:true, sum:() => { const d = (typeof LINK !== 'undefined' && LINK.d) || {}; return d.on ? 'Linking on' + ((d.peers || []).length ? ' · ' + d.peers.length + ' station' + (d.peers.length > 1 ? 's' : '') : '') : 'Off: this station doesn\'t link with other CommsUnits'; }},
      'Internet (APRS-IS)':{opt:true, set:typeof ISTX !== 'undefined' && ISTX.st && ISTX.st.tx, sum:() => ISTX.ready() ? 'Sending, logged in and verified' : 'Sending is on, not verified yet', add:'Internet (APRS-IS) sending'},
      'TNC':{show:true, set:true, sum:() => dw ? 'Dire Wolf with a sound card' : 'KISS TNC on ' + ((KTNC.cfg && KTNC.cfg.com) || 'a COM port')},
      'Radio and interface':{show:chosen && dw, set:this.aprsSet(), sum:() => ($('#rsRadio') && $('#rsRadio').selectedOptions[0] ? $('#rsRadio').selectedOptions[0].textContent : 'Radio') + ($('#rsIface') && $('#rsIface').selectedOptions[0] ? ' · ' + $('#rsIface').selectedOptions[0].textContent : '')},
      'Sound card':{show:chosen && dw, set:!!ad.length, sum:() => ad.length ? ad.join(' / ') : ''},
      'Push to talk':{show:chosen && dw, set:act('PTT') || /CAT PTT/.test(t), sum:() => /CAT PTT/.test(t) ? 'CAT command' : getDirective(t, 'PTT') || ''},
      'USB sound adapters':{show:chosen && dw, set:true, btn:'Open', sum:() => 'What Windows and Dire Wolf see'},
      'Transmit level calibration':{hideIf:rx, show:chosen && dw, set:true, sum:() => 'A steady tone for setting deviation, with APRS stopped'},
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
      const wait = !!r.opt && !r.set && !this.opened.has(k) && !r.hideIf; if (wait && this.cur !== 'radio') adds.push(k);   // the radios and feeds are added under Connections
      const visible = r.hideIf ? false : this.CARDS.some(x => k.startsWith(x)) && this.cur === 'radio' ? this.opened.has(k) : r.opt ? (r.set || this.opened.has(k) || (wait && this.cur !== 'radio' && this.more.has(this.cur))) : (r.show !== false);
      p.style.display = visible ? '' : 'none';
      const rolled = visible && !r.noroll && (wait || (r.set ? !this.opened.has(k) : this.closed.has(k)));   // set up: rolled until opened; being set up: open until closed
      p.classList.toggle('cfg-rolled', rolled);
      let ob = p.querySelector(':scope > .cfg-open'); if (!r.noroll) { if (!ob) { ob = document.createElement('button'); ob.type = 'button'; ob.className = 'btn sm cfg-open'; ob.dataset.cfgopen = ''; p.appendChild(ob); } ob.hidden = !visible; ob.textContent = !rolled ? 'Close' : wait ? 'Set up' : r.btn || 'Change'; ob.setAttribute('aria-label', ob.textContent + ': ' + k); ob.setAttribute('aria-expanded', String(!rolled)); }
      let sm = p.querySelector(':scope > .cfg-sum'); if (!sm) { sm = document.createElement('div'); sm.className = 'cfg-sum'; p.querySelector('h2').after(sm); }
      let sumText = ''; try { sumText = rolled ? wait ? 'Off' : r.sum ? r.sum() : '' : ''; } catch(e){ QUIET(e); }
      sm.textContent = sumText; sm.hidden = !rolled;
      const h = p.querySelector('h2'); h.classList.toggle('cfg-tog', !r.noroll);
      // A section being added and not set up yet gets a Remove button to put it back behind Add.
      let cx = h.querySelector(':scope > .cfg-cancel'); const adding = visible && r.opt && (!r.set || r.rm);
      if (adding && !cx) { cx = document.createElement('button'); cx.type = 'button'; cx.className = 'btn sm ghost cfg-cancel'; cx.textContent = 'Remove'; cx.title = 'Take this section away; add it again any time'; cx.dataset.cfgcancel = k; h.appendChild(cx); }
      if (cx) { cx.hidden = !adding; cx.dataset.on = r.set ? '1' : ''; if (r.rm) cx.title = r.set ? 'Stop this feed and take it away; add it again any time' : 'Take this section away; add it again any time'; }
    });
    // the "by hand" fold-out follows the Dire Wolf radio panels
    $$('#cfForm details').forEach(d => { const ps = [...d.querySelectorAll('.panel[data-cfg]')]; if (ps.length && ps.some(p => p.dataset.cfg === this.cur)) { d.style.display = (R['Radio and interface'] || {}).show ? '' : 'none'; d.open = true; } });
    $$('#cfForm > .grid').forEach(g => { const ps = [...g.children].filter(c => c.classList.contains('panel')); if (ps.length) g.style.display = ps.some(p => p.style.display !== 'none') ? '' : 'none'; });
    const mb = $('#cfgMore'); if (mb) { mb.hidden = !adds.length; mb.textContent = this.more.has(this.cur) ? 'Show fewer' : 'Show ' + adds.length + ' more setting' + (adds.length === 1 ? '' : 's') + ': ' + adds.map(x => x.replace(/ \(.*/, '').toLowerCase()).join(', '); }
  },
  // Opens a section wherever it is, and goes there.
  openSection(k){ const g = this.groups.find(g => (this.panels[g.id] || []).some(p => this.key(p).startsWith(k))); if (g && g.id !== this.cur) this.show(g.id, true); const full = (this.panels[this.cur] || []).map(p => this.key(p)).find(x => x.startsWith(k)); this.opened.add(full || k); this.closed.delete(full || k); this.roll(); const p = (this.panels[this.cur] || []).find(x => this.key(x) === k || this.key(x).startsWith(k)); if (p) { p.scrollIntoView({block:'start', behavior:'smooth'}); p.classList.add('cfghit'); setTimeout(() => p.classList.remove('cfghit'), 1400); } },
  // Open the group holding an element (used by links elsewhere that point at a setting).
  reveal(el){ if (this.still) return; const pp = el && el.closest && el.closest('#cfForm .panel'); if (pp) { const k = this.key(pp); if (k && !this.opened.has(k)) { this.opened.add(k); setTimeout(() => this.roll(), 0); } }
    const p = el && el.closest && el.closest('#cfForm .panel'); if (p && p.dataset.cfg && p.dataset.cfg !== this.cur) this.show(p.dataset.cfg, true); const d = el && el.closest && el.closest('#cfForm details'); if (d && !d.open) d.open = true; },
  // Everything that matches, from every group, as rows; Enter opens the first one.
  find(q, go2){
    q = (q || '').trim().toLowerCase(); $('#cfgFindNote').textContent = '';
    if (q.length < 2) { if (this.q) { this.q = ''; this.show(this.cur, true); } return; }
    this.q = q; let R = {}; try { R = this.ROLL(); } catch(e){ QUIET(e); } const hits = [];
    this.groups.forEach(g => (this.panels[g.id] || []).forEach(p => {
      const k = this.key(p), r = this.rollFor(k), head = (k + ' ' + (r.add || '')).toLowerCase().includes(q), ok = !r.hideIf && (r.opt || r.show !== false) && (g.id !== 'link' || this.linked());
      const at = !ok ? null : head ? p : [...p.querySelectorAll('label, .l, h3, .hint, option, summary')].find(e => !e.closest('[hidden]') && e.textContent.toLowerCase().includes(q)); if (at) hits.push([head ? 0 : at.matches('label, .l, h3') ? 1 : 2, g, p, at, k, r]); }));
    hits.sort((a, b) => a[0] - b[0]); const show = hits.filter(h => h[0] < 2).length ? hits.filter(h => h[0] < 2) : hits;
    $('#cfgTitle').textContent = 'Settings that match'; $('#cfgAbout').textContent = show.length ? 'From every section.' : 'No setting matches. Try another word.'; $$('#cfgNav .cfgitem').forEach(b => b.classList.remove('on')); $('#cfgMore').hidden = true;
    let box = $('#cfgHits'); if (!box) { box = document.createElement('div'); box.id = 'cfgHits'; $('#cfgHead').after(box); }
    $$('#cfForm .panel, #cfForm details').forEach(p => { if (p.dataset.cfg || p.id === 'advAudio') p.style.display = 'none'; }); box.hidden = false;
    const name = h => { const l = h[3] === h[2] ? '' : (h[3].textContent || '').trim().replace(/\s+/g, ' ').slice(0, 90); return l; };
    box.innerHTML = show.slice(0, 20).map((h, i) => `<div class="panel cfg-rolled"><h2>${esc(h[4])}</h2><div class="cfg-sum">${esc(h[1].name)}${name(h) ? ': ' + esc(name(h)) : ''}</div><button class="btn sm cfg-open" type="button" data-cfghit="${i}">Open</button></div>`).join('');
    this.hits = show; if (go2 && show.length) this.openHit(0);
  },
  openHit(i){ const h = this.hits[i]; if (!h) return; this.q = ''; $('#cfgFind').value = ''; this.show(h[1].id, true); this.openSection(h[4]); if (h[3] !== h[2]) setTimeout(() => { if (this.q || this.cur !== h[1].id) return; h[3].scrollIntoView({block:'center'}); h[3].classList.add('cfghit'); setTimeout(() => h[3].classList.remove('cfghit'), 1600); }, 50); },
  // Other CommsUnits is in the list only once linking is on, a station is paired, or one is being added.
  linked(){ const d = (typeof LINK !== 'undefined' && LINK.d) || {}; return !!(d.on || (d.peers || []).length || d.signedOff || (typeof LINK !== 'undefined' && LINK.want)); },
  status(){
    const t = (typeof CF !== 'undefined' && CF.text) || '', has = re => re.test(t);
    const ptt = /^\s*PTT\s+(.+)$/mi.exec(t), cat = /^# (?:CommsUnit|Dire Wolf Studio) CAT PTT/m.test(t), pb = /^\s*PBEACON\b.*every=(\d+)/mi.exec(t);
    const st = {
      basics:[MY.call || 'No callsign set yet', MY.lat == null ? 'no place' : ''].filter(Boolean).join(' · '), pc:'CommsUnit ' + (INFO.studioVersion || ''), adv:'',
      wl:(typeof WLM !== 'undefined' && WLM.st) ? (WLM.st.remote ? 'Through the Control Station' : [WLM.st.call || 'No account', WLM.st.hasPassword ? '' : 'no password', WLM.st.pat ? '' : 'no Pat'].filter(Boolean).join(' · ')) : '',
      radio:[sdrRxOnly() ? 'APRS from an SDR (receive only)' : CFM.aprsOn() ? 'APRS' + (typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss' && KTNC.cfg.com ? ' (TNC on ' + KTNC.cfg.com + ')' : cat ? ' (PTT by CAT)' : ptt ? '' : ', not set up') : '', (typeof ISTX !== 'undefined' && ISTX.st && ISTX.st.rxConn && !ISTX.st.tx) ? 'internet (receive only)' : '', (typeof CONN !== 'undefined' && CONN.list.length) ? CONN.list.length + ' data radio' + (CONN.list.length === 1 ? '' : 's') : '', (typeof ISTX !== 'undefined' && ISTX.ready()) ? 'internet' : '', (typeof LINK !== 'undefined' && LINK.d && LINK.d.peers.length) ? LINK.d.peers.length + ' CommsUnit link' + (LINK.d.peers.length === 1 ? '' : 's') : ''].filter(Boolean).join(' · ') || 'Nothing set up yet',
      aprs:[pb ? 'Beacon every ' + pb[1] + ' min' : has(/^\s*PBEACON\b/mi) ? 'Beacon on' : 'No beacon', (typeof DG !== 'undefined' && DG.d && DG.d.digiMode) || has(/^\s*DIGIPEAT\b/mi) ? 'digi on' : 'digi off', (typeof DG !== 'undefined' && DG.d && DG.d.igOn) || has(/^\s*IGSERVER\b/mi) ? 'IGate on' : 'IGate off', (typeof WLM !== 'undefined' && WLM.st && WLM.st.call) ? 'Winlink' : ''].filter(Boolean).join(' · '),
      internet:'Sending to APRS-IS: ' + (typeof ISTX !== 'undefined' && ISTX.ready() ? 'on' : 'off') + ' · answers ' + ((typeof GRP !== 'undefined' && GRP.st.autoAnswer) ? 'on' : 'off'),
      tags:(() => { try { const m = Object.keys(TAGS.mine('ac')).length + Object.keys(TAGS.mine('sh')).length + Object.keys(TAGS.mine('shi')).length, o = ['ac', 'sh', 'shi'].reduce((n, k) => n + TAGS.others(k).length, 0); return m + ' of yours' + (o ? ' · ' + o + ' from linked stations' : ''); } catch(e){ return ''; } })(),
      link:(() => { const d = (typeof LINK !== 'undefined' && LINK.d) || {}; return d.on ? 'Linking on' + ((d.peers || []).length ? ' · ' + d.peers.length + ' station' + (d.peers.length > 1 ? 's' : '') : '') : 'Off'; })(),
      air:(() => { try { const n = (ADSB.cfg && ADSB.cfg.on ? 1 : 0) + ((ADSB.cfg && ADSB.cfg.feeds) || []).length; return (n ? n + ' aircraft source' + (n===1?'':'s') : 'No aircraft') + ' · ' + (SHIPS.cfg && (SHIPS.cfg.on || (SHIPS.cfg.source && SHIPS.cfg.source !== 'off')) ? 'ships on' : 'ships off'); } catch(e){ return ''; } })()
    };
    this.groups.forEach(g => { const el = document.getElementById('cfgSt_'+g.id); if (el) el.textContent = st[g.id] || ''; }); const lb = $('#cfgNav [data-cfg=link]'); if (lb) lb.hidden = !this.linked() && this.cur !== 'link';
  }
};
// Basics: the callsign and its SSID in two boxes, kept in one setting (MYCALL).
const BASICS = {
  N:[['', 'None: home or main station', 'The usual choice for a home station.'], [7, 'handheld radio', 'The usual choice for a handheld radio.'], [9, 'your car', 'The usual choice for the radio in your car.'], [10, 'internet gateway or Winlink', 'The usual choice for a station that passes traffic to the internet, or for Winlink.'], [13, 'weather station', 'The usual choice for a weather station.'],
    [1, 'another station'], [2, 'another station'], [3, 'another station'], [4, 'another station'], [5, 'phone or other network', 'For phone apps and other networks, such as D-STAR.'], [6, 'special event, satellite, camping', 'For special events, satellite work or camping.'], [8, 'boat, RV or second vehicle', 'For a boat, an RV or your second vehicle.'], [11, 'balloon or aircraft', 'For balloons and aircraft.'], [12, 'one-way tracker', 'For trackers that only transmit.'], [14, 'truck or full-time driver', 'For truckers and full-time drivers.'], [15, 'another station']],
  init(){
    const s = $('#bzSsid'); s.innerHTML = this.N.map(([n, t]) => `<option value="${n}">${n === '' ? t : '-' + n + ': ' + t}</option>`).join('');
    $('#bzCall').addEventListener('input', () => { const m = /^([^-\s]+)-(\w{1,2})$/.exec($('#bzCall').value.trim()); if (m) { this.pick(m[2] === '0' ? '' : m[2].toUpperCase()); const at = m[1]; $('#bzCall').value = at; } this.put(); });   // typed with its SSID, as in W7ABC-9: the number moves to the other box
    s.addEventListener('change', () => this.put()); this.fill();
  },
  pick(v){ const s = $('#bzSsid'); if (![...s.options].some(o => o.value === v)) s.add(new Option('-' + v, v)); s.value = v; },
  put(){ const c = $('#bzCall').value.trim().toUpperCase(), n = $('#bzSsid').value; $('#cMYCALL').value = c ? c + (n ? '-' + n : '') : ''; this.say(); formToText(); if (CF.text !== CF.saved) SAVE.check($('#cfSave')); else SAVE.dirty($('#cfSave'), false); },
  fill(){ if (!$('#bzSsid').options.length) return; const m = /^([^-\s]+)(?:-(\w{1,2}))?$/.exec(($('#cMYCALL').value || '').trim().toUpperCase()); $('#bzCall').value = m && m[1] !== 'N0CALL' ? m[1] : ''; this.pick(m && m[2] && m[2] !== '0' ? m[2] : ''); this.say(); $('#bzMore').open = $('#bMode').value === 'gps'; },
  say(){ const c = $('#cMYCALL').value, n = $('#bzSsid').value, r = this.N.find(x => String(x[0]) === n); $('#bzAir').textContent = c || 'not set up yet'; $('#bzTip').textContent = (r && r[2]) || (r ? 'A general number, for one more station of any kind.' : 'Radio has no room for this SSID: pick one from 1 to 15.'); }
};
document.addEventListener('click', e => {
  const h = e.target.closest('[data-cfghit]'); if (h) { CFM.openHit(+h.dataset.cfghit); return; }
  const b = e.target.closest('[data-cfgopen]'); if (!b) return; const p = b.parentElement, k = CFM.key(p), r = CFM.rollFor(k), rolled = p.classList.contains('cfg-rolled');
  if (rolled) { CFM.opened.add(k); CFM.closed.delete(k); } else { CFM.opened.delete(k); if (!r.set && !r.opt) CFM.closed.add(k); } CFM.roll(); CFM.still = true;
  const nb = p.querySelector(':scope > .cfg-open'); if (nb && nb.offsetParent) nb.focus({preventScroll:true}); if (!rolled) p.scrollIntoView({block:'nearest'}); CFM.still = false;
});
$('#cfEdit').onclick = () => { $$('.tab[data-cftab]').find(b => b.dataset.cftab === 'raw').click(); };
SAVE.rule('#cfSave', () => { const c = $('#bzCall'); if (!c || !c.offsetParent) return ''; const v = c.value.trim(); return !v ? 'Enter a callsign, such as W7ABC.' : !/^[A-Z0-9]{3,9}$/i.test(v) ? 'A callsign has only letters and numbers.' : ''; });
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
