const CONN = {
  list:[], status:{}, vara:{}, wiz:null, t:null, logs:{},
  // 3.56.0: VARA FM's FM System
  FMHINT:'NARROW for a mic jack or a 1200 cable. WIDE only with a 9600 data port. A change applies the next time CommsUnit opens VARA FM.',
  fmOpts(v, now){ return `<option value=""${v ? '' : ' selected'}>As set in VARA${!v && now ? ' (' + now.toUpperCase() + ')' : ''}</option><option value="narrow"${v === 'narrow' ? ' selected' : ''}>NARROW</option><option value="wide"${v === 'wide' ? ' selected' : ''}>WIDE</option>`; },
  MODES:{packet:'Packet', varafm:'VARA FM', varahf:'VARA HF', ardop:'ARDOP'},
  MK:[['fm', 'varafm'], ['hf', 'varahf'], ['ardop', 'ardop']],   // the modems of their own: the key in status, the mode
  modem:m => /^vara/.test(m) || m === 'ardop',
  aprsName:'APRS radio',
  async load(){ const n = this.loadN = (this.loadN || 0) + 1; try { const r = await api('/api/connections'); if (n !== this.loadN) return; this.list = r.list || []; this.status = r.status || {}; this.vara = r.vara || {}; this.fmNow = r.varaFmNow || {}; this.fmBase = r.varaFmBase || ''; this.aprsName = r.aprsName || 'APRS radio'; this.aprsRadio = r.aprsRadio || ''; this.aprsIfc = r.aprsIfc || ''; this.notice = r.notice || ''; this.dw = r.dw || {}; this.ports = r.ports || {}; this.lost = r.lost || {}; this.fresh = r.fresh || []; } catch(e){ return; } this.render(); try { await WLM.status(); this.render(); } catch(e){ QUIET(e); } },
  async share(o){ try { await api('/api/winlink', Object.assign({action:'settings'}, o)); await WLM.status(); this.render(); } catch(e){ toast(e.message, true); this.render(); } },
  async refresh(){ if ($('#connPanel') && $('#connPanel').offsetParent) await this.load(); },
  FN:{aprs:'APRS', winlink:'Winlink', packet:'Packet', adsb:'ADS-B', ais:'AIS', rid:'Remote ID'},
  IFACE:{sound:'Radio sound modem', direct:'Direct to the radio', tnc:'TNC'},
  filt:'all',
  fns(c){ return (c.functions && c.functions.length) ? c.functions : []; },
  // 3.64.0: RX and TX on every connection: green when it can receive, red when it can transmit too (solid while it does).
  // A connection with a problem has neither. The opened card says why TX is missing.
  lost:{},
  noCall(){ return hamCall(MY.call) ? '' : 'Can\'t transmit: no valid callsign. Set it in Configuration, Station.'; },
  rxtx(id, k){ return `<span class="rxtx">${k.rx ? '<span class="rx" title="Can receive">RX</span>' : ''}${k.rx && k.tx ? `<span class="tx${RAD.key[id] ? ' key' : ''}" data-txof="${esc(id)}" title="${RAD.key[id] ? 'Transmitting now' : 'Can transmit'}">TX</span>` : ''}</span>`; },
  why(k){ return k.why ? `<div class="cc-why${k.info ? ' info' : ''}">${esc(k.why)}</div>` : ''; },
  capAprs(){
    if (!TNC.running) return {why:'Stopped: start APRS to receive and transmit.', info:true};
    const why = this.noCall(); return {rx:true, tx:!why, why};
  },
  cap(c){
    const l = this.lost[c.id]; if (l) return {why:`${l.port} isn't there. Plug it in and this connection starts by itself.${l.hint ? ` The same kind of device just showed up on ${l.hint}: if that's the one, press Change and pick it.` : ''}`};
    const m = c.modes || [], d = (this.dw || {})[c.id] || {}, bad = [m.includes('packet') ? d.state === 'error' : null].concat(this.MK.map(([k, md]) => m.includes(md) ? (this.status[c.id + ':' + k] || {}).state === 'error' : null)).filter(x => x != null);
    if (!bad.length || bad.every(x => x)) return {why:'Not working right now, so it can\'t receive or transmit.'};
    const why = this.noCall() || (c.iface === 'tnc' || (c.ptt && (c.adevOut || c.adevIn)) ? '' : 'Can\'t transmit: no push to talk is set. Press Change to set it.'); return {rx:true, tx:!why, why};
  },
  capIs(st, state){
    if (state !== 'connected') return {why:'Not connected, so nothing is received or sent.', info:true};
    const why = !st.tx ? 'Receives only: sending isn\'t set up.' : this.noCall() || (st.licBlock ? 'Can\'t send: ' + st.licBlock + '.' : ISTX.ready() ? '' : 'Can\'t send: APRS-IS needs the right passcode for your callsign.'); return {rx:true, tx:!why, why, info:!st.tx};
  },
  // A device was plugged in or unplugged: read the list again when it's needed next, or now if it's on screen.
  // 3.68.1: every list on screen is filled again (choices stay), and what's new is offered for setting up.
  devices(){
    devLoaded = false; clearTimeout(this.devT);
    this.devT = setTimeout(async () => {
      const was = new Set(this.fresh.map(x => x.key)); await loadDevices(); await this.load(); if (typeof GPSF !== 'undefined') await GPSF.load();
      const n = this.freshNow().filter(x => !was.has(x.key)); if (n.length && !$('#connPanel').offsetParent) toast('New device: ' + n.map(x => x.desc).join(', ') + '. Set it up in Configuration, Radios and feeds.');
      const w = this.wiz; if (!w || w.step !== 4) return;
      if (!w.c.tncCom && !w.c.pttPort) { const b = $('[data-cwfind]'); if (b) b.click(); } else { this.collect(); this.wizRender(); }
    }, 200);
  },
  fresh:[],
  // Plugged in and not in use: a port, or a sound card that no port goes with (a Digirig is listed once, by its port)
  freshNow(){
    const used = [...this.used({id:''}).keys()], g = typeof GPSF !== 'undefined' && GPSF.d, dr = typeof DRONES !== 'undefined' && DRONES.cfg && DRONES.cfg.savedCom, lost = g && g.cfg.com && g.state === 'lost';
    return this.fresh.filter(x => {
      const k = x.key.toLowerCase(); if (x.kind === 'sound') return likelyRadio(x.desc) && !used.some(u => k.startsWith(u)) && !(x.unit && DEV.ports.some(p => p.unit === x.unit && p.present !== false));
      return !used.includes(k) && !(g && g.cfg.com === x.key) && dr !== x.key && !(lost && (x.gps || g.hint === x.key));   // a GPS that was unplugged finds its own way back
    });
  },
  freshBox(){
    const b = (k, what, t) => `<button class="btn sm" type="button" data-fresh="${what}" data-key="${esc(k)}">${t}</button>`;
    const h = this.freshNow().map(x => `<div class="note fresh"><span><b>New device:</b> ${esc(x.desc)}${x.gps ? '. It looks like a GPS.' : ''}</span>${x.gps ? b(x.key, 'gps', 'Set up the GPS') : x.usb === '303A:1001' ? b(x.key, 'drone', 'Set up a drone receiver') : b(x.key, 'radio', 'Set up a radio or TNC') + (x.kind === 'port' ? b(x.key, 'gps', 'It\'s a GPS') : '')}<button class="btn sm ghost" type="button" data-fresh="no" data-key="${esc(x.key)}" aria-label="Dismiss ${esc(x.desc)}">Dismiss</button></div>`).join('');
    const e = $('#connFresh'); if (e.dataset.h !== h) { e.dataset.h = h; e.innerHTML = h; }
  },
  fnChips(fns, c){
    return fns.map(f => `<span class="chip fn-${f}">${this.FN[f] || f}${f === 'winlink' && c && (c.wlModes || c.modes || []).length ? ' <span class="muted">· ' + esc((c.wlModes || c.modes || []).map(m => this.MODES[m] || m).join(', ')) + '</span>' : ''}</span>`).join('');
  },
  aprsCard(){
    const t = CF.text || '', ad = getDirective(t, 'ADEVICE') || '', ptt = getDirective(t, 'PTT') || '', p = typeof rsProfile === 'function' ? rsProfile() : null;
    const radio = p && p.r ? p.r.name : ($('#rsRadio') && $('#rsRadio').selectedOptions[0] ? $('#rsRadio').selectedOptions[0].textContent : '');
    // What's saved decides what runs; a different choice ticked below is flagged as not saved yet.
    const savedKiss = !!(typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss'), picked = ($$('[name=tncType]').find(r => r.checked) || {}).value;
    const kiss = savedKiss, unsaved = picked && picked !== (savedKiss ? 'kiss' : 'direwolf');
    const kcom = savedKiss ? (KTNC.cfg.com || 'a COM port') : '';
    const sub = kiss ? 'KISS TNC on ' + kcom + (KTNC.cfg.baud ? ' at ' + KTNC.cfg.baud + ' baud' : '') : [radio && !/^Pick|^Other/i.test(radio) ? radio : '', ad ? 'sound card ' + splitQuoted(ad)[0] : 'no sound card chosen yet', ptt ? 'PTT ' + ptt : /CAT PTT/.test(t) ? 'PTT by CAT' : ''].filter(Boolean).join(' · ');
    const st = (TNC.running ? '<span class="ok">● ' + (kiss ? 'KISS TNC on ' + esc(kcom) + ' running' : 'Dire Wolf running') + '</span>' : '<span>○ APRS stopped</span>')
      + (unsaved ? ' <span class="bad">' + (picked === 'kiss' ? 'KISS TNC' : 'Dire Wolf') + ' chosen below, not saved yet</span>' : '');
    const kcan = kiss && !!(KTNC.cfg && KTNC.cfg.kissCatPort);   // 3.33: a TH-D74/D75 with a tuning port
    const sh = (typeof WLM !== 'undefined' && WLM.st && WLM.st.aprsShare) || {}, shared = kiss ? kcan && sh.on : (sh.on || sh.vara);
    const can = kiss ? kcan : (sh.can || !sh.tnc);
    // 3.32: a radio is shared only when CommsUnit can tune it. A TNC connection carries one function.
    let share = '';
    if (kiss && !kcan) share = `<div class="cc-share hint" style="margin-top:8px;border-top:1px solid var(--line);padding-top:8px">One function: CommsUnit can't tune this TNC's radio, so this connection carries APRS only. For Winlink, add a connection for another radio. (A Kenwood TH-D74/D75 can be tuned: set its tuning port under TNC.)</div>`;
    else if (can || shared) share = `<div class="cc-share" style="margin-top:8px;border-top:1px solid var(--line);padding-top:8px">
        <div class="small" style="margin-bottom:4px"><b>Shared radio</b> <span class="muted">(shown because CommsUnit can tune this radio)</span></div>
        <label class="check"><input type="checkbox" data-share="aprsShare"${sh.on ? ' checked' : ''}> Winlink packet borrows it</label>
        ${kiss ? '' : `<label class="check"><input type="checkbox" data-share="aprsVara"${sh.vara ? ' checked' : ''}> Winlink VARA FM borrows it (hands over the sound card)</label>`}
        ${sh.vara ? `<div class="row small" style="gap:8px;flex-wrap:wrap;align-items:center;margin:4px 0">${sh.varaReady ? '✓ VARA FM is set up. CommsUnit opens it for each session and closes it after.' : 'VARA FM isn\'t installed on this computer, or CommsUnit can\'t find it.'} <button class="btn sm" type="button" data-sharevara>${sh.varaReady ? 'Open its settings' : 'Check again'}</button>
          <label class="small" style="display:inline-flex;gap:6px;align-items:center">TCP port <input data-shareport value="${esc(String(sh.varaPort || ''))}" title="CommsUnit's own port for this copy. Leave it alone unless another program uses it." style="width:80px"></label>
          <label class="small" style="display:inline-flex;gap:6px;align-items:center;white-space:nowrap">FM System <select data-sharefm>${this.fmOpts(sh.varaFm, sh.varaFmNow)}</select></label></div>
          <div class="hint" style="margin-bottom:6px">FM System: ${this.FMHINT}</div>` : ''}
        ${shared ? `<label class="small" style="display:inline-flex;gap:6px;align-items:center">Home frequency, APRS (MHz) <input data-sharefreq value="${esc(Number(sh.freq || 144.39).toFixed(3))}" style="width:100px"></label>` : ''}
        <div class="hint">${shared ? `APRS is the home function. For each Winlink session CommsUnit pauses APRS transmitting, tunes this radio to the gateway over CAT, then puts it back on the home frequency and turns APRS on again.${sh.vara ? ' For VARA FM, Dire Wolf stops so VARA can have the sound card, and APRS receive is paused too.' : ''} If the radio can't be put back, APRS stays off until it is.` : 'For a station with one radio: let Winlink sessions borrow this radio.'}${sh.tnc && !sh.can ? ' <b>Needs CAT push to talk (Icom, Kenwood, Yaesu or AnyTone AT-D578).</b>' : ''}</div></div>`;
    else share = `<div class="cc-share hint" style="margin-top:8px;border-top:1px solid var(--line);padding-top:8px">One function. To share this radio with Winlink, set up CAT push to talk (Icom, Kenwood, Yaesu or AnyTone AT-D578) so CommsUnit can tune it.</div>`;
    const fns = ['aprs'].concat(shared ? ['winlink'] : []), cap = this.capAprs();
    return `<div class="conn-card" data-conn="aprs" data-fn="${fns.join(' ')}"><div class="cc-top">${this.rxtx('aprs', cap)}<b>${esc(this.aprsName)}</b><div class="chips">${fns.map(f => `<span class="chip fn-${f}">${this.FN[f]}</span>`).join('')}${shared ? '<span class="chip shared" title="Winlink borrows this radio, then CommsUnit tunes it back">Shared radio</span>' : ''}</div></div>
      <div class="cc-sub cc-lines">${this.aprsLines(kiss, sh)}</div><div class="cc-st">${st}</div>${this.why(cap)}<div class="cc-aprs">${this.aprsSets()}</div>${share}
      <div class="cc-acts"><button class="btn sm ghost" type="button" data-aprsedit>Change</button><button class="btn sm ghost" type="button" data-aprsren>Rename</button>${!kiss ? '<button class="btn sm ghost" type="button" data-aprscal title="A steady tone for setting the radio\'s deviation, with APRS stopped">Calibrate transmit level</button>' : ''}<button class="btn sm ghost" type="button" data-aprshand>Settings by hand</button><button class="btn sm ghost" type="button" data-aprsrm>Remove</button></div></div>`;
  },
  // 3.91.0: what this radio sends by itself, each with its setting one click away
  aprsSets(){
    let R = {}; try { R = CFM.ROLL(); } catch(e){ QUIET(e); }
    return ['Beacon', 'Digipeater', 'Internet gateway (IGate)'].filter(k => R[k] && !R[k].hideIf).map(k => { let s = 'Off'; try { if (R[k].set) s = R[k].sum(); } catch(e){ QUIET(e); } return `<div><b>${esc(k.replace('Beacon', 'Position beacon').replace(' (IGate)', ''))}</b><span>${esc(s)}</span><button class="btn sm ghost" type="button" data-cfgo="${esc(k)}" aria-label="Change: ${esc(k)}">${s === 'Off' ? 'Set up' : 'Change'}</button></div>`; }).join('');
  },
  aprsLines(kiss, sh){
    let c; try { c = this.aprsConn(); } catch(e){ c = {}; }
    const F = IFX[c.ifc], ptt = {rts:'PTT RTS on ' + c.pttPort, dtr:'PTT DTR on ' + c.pttPort, cat:'PTT and tuning by CAT on ' + c.pttPort, vox:'VOX', cm108:'PTT on the adapter\'s GPIO pin', custom:'PTT ' + (getDirective(CF.text || '', 'PTT') || '')}[c.ptt] || '';
    const ifLine = kiss ? [(F ? F.name : 'KISS TNC') + ' on ' + (c.tncCom || '?'), c.ptt === 'cat' && c.pttPort ? 'tuning on ' + c.pttPort : ''].filter(Boolean).join(' · ')
      : [F ? F.name : 'Radio sound modem', c.adevIn ? 'sound card ' + devLabel(DEV.inputs, c.adevIn) : 'no sound card chosen yet', ptt].filter(Boolean).join(' · ');
    return `<span class="ccl"><i>Radio</i>${esc(radioName(c.radio) || 'Not chosen')}${(sh.freq || !kiss) ? ' · ' + esc(Number(sh.freq || 144.39).toFixed(3)) + ' MHz' : ''}</span><span class="ccl"><i>Interface</i>${esc(ifLine)}</span><span class="ccl"><i>Functions</i>APRS${sh.on || sh.vara ? ', Winlink borrows it' : ''}</span>`;
  },
  card(c){
    const fns = this.fns(c), tun = !!c.tunable, shared = tun && fns.length > 1;
    const F = IFX[c.ifc || this.guessIfc(c)];
    const ifLine = c.iface === 'tnc' ? [(F ? F.name : 'KISS TNC') + ' on ' + (c.tncCom || '?'), c.ptt === 'cat' && c.pttPort ? 'tuning on ' + c.pttPort : ''].filter(Boolean).join(' · ')
      : [F ? F.name : this.IFACE[c.iface] || 'Radio sound modem', c.adevIn ? 'sound card ' + devLabel(DEV.inputs, c.adevIn) : 'no sound card', c.ptt === 'cat' ? 'PTT and tuning by CAT on ' + c.pttPort : c.ptt === 'vox' ? 'VOX' : c.ptt ? 'PTT ' + c.ptt.toUpperCase() + ' on ' + c.pttPort : ''].filter(Boolean).join(' · ');
    const sub = `<span class="ccl"><i>Radio</i>${esc(radioName(c.radio) || 'Not chosen')}${c.aprsFreq || c.homeFreq ? ' · ' + esc(Number(c.aprsFreq || c.homeFreq).toFixed(3)) + ' MHz' : ''}</span><span class="ccl"><i>Interface</i>${esc(ifLine)}</span><span class="ccl"><i>Functions</i>${esc(fns.map(f => this.FN[f] + (f === 'aprs' && ARAD.viaLayer('c:' + c.id) ? ' (its own map, never sent to APRS-IS)' : f === 'winlink' && (c.wlModes || []).length ? ' (' + c.wlModes.map(m => this.MODES[m] || m).join(', ') + ')' : '')).join(', ') || 'none')}${shared ? ' · shared radio, home: ' + esc(this.FN[c.homeFn || 'packet'] || '') : ''}</span>`;
    const lines = [], cap = this.cap(c);
    if (this.lost[c.id]) lines.push(`<span class="bad">● Unplugged (${esc(this.lost[c.id].port)})</span>`);
    else if ((c.modes || []).includes('packet')) { const d = (this.dw || {})[c.id] || {}; if (c.iface === 'tnc') lines.push(d.ready ? '<span class="ok">● KISS TNC on ' + esc(c.tncCom || '') + ' ready</span>' : d.state === 'error' ? `<span class="bad">● TNC: ${esc(d.detail || 'not connected')}</span>` : '<span>○ TNC: ' + esc(d.state || 'starting') + '</span>'); else lines.push(d.ready ? `<span class="ok">● ${fns.includes('aprs') ? 'APRS' : 'Packet'}: ${c.baud || 1200} baud, its own Dire Wolf${(this.ports || {}).std === c.id ? ' (on the standard ports)' : ''}</span>` : d.state === 'error' ? `<span class="bad">● ${fns.includes('aprs') ? 'APRS' : 'Packet'}: ${esc(d.detail || 'Dire Wolf stopped')}</span>` : `<span>○ ${fns.includes('aprs') ? 'APRS' : 'Packet'}: Dire Wolf ${esc(d.state || 'starting')}</span>`); }
    for (const [k, md] of this.MK) {
      if (!(c.modes || []).includes(md) || this.lost[c.id]) continue;
      const v = this.status[c.id + ':' + k] || {}, nm = this.MODES[md];
      if (v.state === 'session') lines.push(`<span class="ok">● ${esc(v.detail)}${v.since ? ', ' + Math.max(1, Math.round((Date.now() - v.since) / 60000)) + ' min' : ''}${v.bitrate ? ' · ' + esc(v.bitrate) : ''}${v.snr != null ? ' · S/N ' + v.snr + ' dB' : ''}</span>`);
      else if (v.state === 'ready') lines.push(`<span class="ok">● ${nm}: ${k === 'ardop' ? 'open' : v.listening ? 'listening' : 'not answering (packet is busy)'}${v.busy ? ' · channel busy' : ''}</span>${v.detail && /free/.test(v.detail) ? `<span class="hint">${esc(v.detail)}</span>` : ''}`);
      else if (v.state === 'error') lines.push(`<span class="bad">● ${nm}: ${esc(v.error || 'not running')}</span>`);
      else if (v.state === 'idle') lines.push(`<span title="CommsUnit opens it for a Winlink session or a call, then closes it">○ ${nm}: opens when needed</span>`);
      else lines.push(`<span>○ ${nm}: ${esc(v.detail || v.state || 'stopped')}</span>`);
    }
    const vk = this.MK.filter(x => (c.modes || []).includes(x[1])).map(x => x[0]), kn = k => k === 'ardop' ? 'ARDOP' : 'VARA ' + k.toUpperCase();
    const call = vk.length ? `<input class="mono" id="connTo_${c.id}" placeholder="Call a station" style="width:150px">` + vk.map(k => { const v = this.status[c.id + ':' + k] || {}; return v.connected ? `<button class="btn sm" data-cdisc="${c.id}:${k}">Disconnect ${k === 'ardop' ? 'ARDOP' : k.toUpperCase()}</button>` : `<button class="btn sm" data-ccall="${c.id}:${k}" title="A test: call a station by ${kn(k)}. It transmits.">Call by ${kn(k)}</button>`; }).join('') : '';
    const log = this.logs[c.id] ? `<pre class="out" style="max-height:120px;margin-top:6px">${esc(this.logs[c.id].slice(-2000))}</pre>` : '';
    const kept = c.kept && !tun && fns.length > 1 ? `<p class="hint" style="margin:6px 0 0">Kept from before 3.32: Winlink and Packet share this radio on one frequency. CommsUnit now shares a radio only when it can tune it, so if you change this connection, pick one.</p>` : '';
    return `<div class="conn-card" data-conn="${c.id}" data-fn="${fns.join(' ')}"><div class="cc-top">${this.rxtx(c.id, cap)}<b>${esc(c.name || 'Data radio')}</b><div class="chips">${this.fnChips(fns, c)}${shared ? '<span class="chip shared" title="CommsUnit tunes this radio for each function">Shared radio</span>' : ''}</div></div>
      <div class="cc-sub cc-lines">${sub}</div><div class="cc-st">${lines.join('')}</div>${this.why(cap)}${kept}
      <div class="cc-acts"><button class="btn sm ghost" data-cedit="${c.id}">Change</button><button class="btn sm ghost" data-cdel="${c.id}">Remove</button>${c.iface !== 'tnc' && c.adevIn && ['rts', 'dtr', 'cat', 'vox'].includes(c.ptt || 'rts') ? `<button class="btn sm ghost" type="button" data-ctone="${c.id}" title="A steady tone to set this radio's transmit level and check power, SWR and ALC">Transmit tone</button>` : ''}${c.iface !== 'tnc' && !fns.includes('aprs') && ['rts', 'dtr', 'cat', 'vox'].includes(c.ptt || 'rts') ? `<button class="btn sm ghost" data-cmkaprs="${c.id}" title="Move APRS to this connection. The connection APRS is on now takes this one's place as a data connection.">Use for APRS</button>` : ''}${vk.filter(k => k !== 'ardop').map(k => this.vara[k] || c[k + 'Exe'] ? `<button class="btn sm ghost" data-cvara="${c.id}:${k}">Open VARA ${k.toUpperCase()}</button>` : '').join('')}${call}</div>${log}</div>`;
  },
  droneCard(){
    const c = typeof DRONES !== 'undefined' && DRONES.cfg; if (!c || !c.com) return '';
    const st = c.usbState === 'connected' ? `<span class="ok">● Listening on ${esc(c.com)}</span><span>${DRONES.heard('USB receiver')}</span>` : c.usbState === 'error' ? `<span class="bad">● ${esc(c.usbDetail)}</span>` : '<span>○ Connecting…</span>';
    return `<div class="conn-card" data-conn="drone" data-fn="rid"><div class="cc-top">${this.rxtx('drone', {rx:c.usbState !== 'error'})}<b>Drone receiver</b><div class="chips"><span class="chip fn-rid">${this.FN.rid}</span><span class="chip lock">Receive only</span></div></div>
      <div class="cc-sub">Receiver on ${esc(c.com)}</div><div class="cc-st">${st}</div>
      <div class="cc-acts"><button class="btn sm ghost" type="button" data-feedgo="radio:Drones (Remote ID)">Change</button></div></div>`;
  },
  sdrCard(){
    const a = typeof ADSB !== 'undefined' && ADSB.cfg && ADSB.cfg.on && ADSB.cfg.source === 'sdr', s = typeof SHIPS !== 'undefined' && SHIPS.cfg && SHIPS.cfg.source === 'sdr', ap = sdrRxOnly();
    if (!a && !s && !ap) return '';
    const fns = (ap ? ['aprs'] : []).concat(a ? ['adsb'] : []).concat(s ? ['ais'] : []);
    return `<div class="conn-card" data-conn="sdr" data-fn="${fns.join(' ')}"><div class="cc-top">${this.rxtx('sdr', {rx:true})}<b>SDR receivers</b><div class="chips">${fns.map(f => `<span class="chip fn-${f}">${this.FN[f]}</span>`).join('')}<span class="chip lock">Receive only</span></div></div>
      <div class="cc-sub">SDR on this computer${ap ? ' · APRS on ' + esc(SDRUI.st.aprs.freq) + ' MHz' : ''}${a ? ' · aircraft on 1090 MHz' : ''}${s ? ' · ships on 161.975 and 162.025 MHz' : ''}</div>
      <div class="cc-acts"><button class="btn sm ghost" type="button" data-feedgo="radio:${ap && !a && !s ? 'APRS from an SDR' : 'SDR receivers'}">Change</button></div></div>`;
  },
  feedCards(){
    const out = [], card = (name, chip, sub, go, st, bad, rm) => `<div class="conn-card feed" data-conn="feed:${name}"><div class="cc-top">${this.rxtx('', {rx:!bad})}<b>${name}</b><div class="chips"><span class="chip">${chip}</span></div></div><div class="cc-sub">${sub}</div>${st ? `<div class="cc-st">${st}</div>` : ''}<div class="cc-acts"><button class="btn sm ghost" type="button" data-feedgo="${go}">Change</button>${rm ? `<button class="btn sm ghost" type="button" data-feedrm="${rm}">Remove</button>` : ''}</div></div>`;
    const is = this.isCard(); if (is) out.push(is);
    const ac = typeof ADSB !== 'undefined' && ADSB.cfg;
    if (ac && ((ac.on && ac.source !== 'sdr') || (ac.feeds || []).length)) { const n = (ac.on && ac.source !== 'sdr' ? 1 : 0) + (ac.feeds || []).length; out.push(card('Aircraft', 'ADS-B', (ac.on && ac.source !== 'sdr' ? 'From ' + esc(ac.host || 'the network') : '') + ((ac.feeds || []).length ? (ac.on && ac.source !== 'sdr' ? ' + ' : 'From ') + ac.feeds.length + ' feed' + (ac.feeds.length > 1 ? 's' : '') : '') + ' · ' + n + ' source' + (n > 1 ? 's' : ''), 'radio:Aircraft (ADS-B)', '', false, 'ac')); }
    const sh = typeof SHIPS !== 'undefined' && SHIPS.cfg;
    if (sh && (sh.on || (sh.source && sh.source !== 'off')) && sh.source !== 'sdr') out.push(card('Ships', 'AIS', 'From ' + esc((sh.host || 'the network') + (sh.port ? ':' + sh.port : '')), 'radio:Ships (AIS)', '', false, 'sh'));
    if (typeof DRONES !== 'undefined' && DRONES.cfg && DRONES.cfg.url) { const c = DRONES.cfg; out.push(card('Drones', 'Remote ID', 'From ' + esc(DRONES.listHost()), 'radio:Drones (Remote ID)', c.netState === 'error' ? `<span class="bad">● ${esc(c.netDetail)}</span>` : c.netState === 'connected' ? `<span class="ok">● Connected</span> <span>${DRONES.heard('Network list')}</span>` : '<span>○ Connecting…</span>', c.netState === 'error')); }
    if (typeof GPSF !== 'undefined') out.push(GPSF.card(card));
    if ($('#wxsOn') && $('#wxsOn').checked) out.push(card('Weather', WXS.brand(), 'Your weather station, read over your own network', 'page:weather'));
    const sr = typeof SHR !== 'undefined' && SHR.st; if (sr && sr.started) out.push(card('SHARES', 'SHARES', esc(sr.radio || 'No radio picked') + ' · ' + sr.chans.length + ' channel name' + (sr.chans.length === 1 ? '' : 's'), 'page:shares', sr.open ? '<span class="ok">● Open</span>' : '<span>○ Closed until someone enters the SHARES call sign</span>'));
    return out.join('');
  },
  render(){
    if (!$('#connList')) return;
    const aprs = CFM.aprsOn(), lk = typeof LINK !== 'undefined' && (LINK.want || (LINK.d && (LINK.d.on || LINK.d.peers.length)));
    const radios = (aprs && !sdrRxOnly() ? this.aprsCard() : '') + this.list.map(c => this.card(c)).join('') + this.sdrCard() + this.droneCard(), feeds = this.feedCards();
    $('#connIntro').hidden = !radios; this.freshBox();
    $('#connNotice').hidden = !this.notice; $('#connNotice').innerHTML = this.notice ? esc(this.notice) + ' <button class="btn sm ghost" type="button" data-cnotice>OK</button>' : '';
    $('#connList').innerHTML = radios || '<p class="hint" style="margin:2px 0 0">No radio connections yet. Use Add a connection to set one up.</p>';
    const fns = new Set(); $$('#connList .conn-card').forEach(x => (x.dataset.fn || '').split(' ').filter(Boolean).forEach(f => fns.add(f)));
    if (this.filt !== 'all' && !fns.has(this.filt)) this.filt = 'all';
    $('#connFilt').hidden = fns.size < 2;
    $('#connFilt').innerHTML = ['all'].concat(['aprs', 'winlink', 'packet', 'adsb', 'ais', 'rid'].filter(f => fns.has(f))).map(f => `<button type="button" class="chip${this.filt === f ? ' on' : ''}" data-cfilt="${f}" aria-pressed="${this.filt === f}">${f === 'all' ? 'All' : this.FN[f]}</button>`).join('');
    $$('#connList .conn-card').forEach(x => { x.hidden = this.filt !== 'all' && !(x.dataset.fn || '').split(' ').includes(this.filt); });
    $('#feedList').innerHTML = feeds || (lk ? '' : '<p class="hint" style="margin:2px 0 0">No feeds or links yet. APRS-IS, aircraft, ship and drone feeds, linked CommsUnits and the weather station show here.</p>');
    this.rollCards();
    this.portBox();
    this.addMenu();
    if (CFM.ready) CFM.status();
  },
  // 3.46.2: each radio connection is one line (name, radio, frequency, functions, status) until it's opened. One with a
  // problem opens by itself.
  cardOpen:{}, cardBad:{},
  rollCards(){
    $$('#connList .conn-card, #feedList .conn-card').forEach(x => {
      const id = x.dataset.conn, st = x.querySelector('.cc-st'), bad = !!(st && st.querySelector('.bad')); if (!id) return;
      if (bad && !this.cardBad[id]) delete this.cardOpen[id]; this.cardBad[id] = bad;
      const open = id in this.cardOpen ? this.cardOpen[id] : bad, top = x.querySelector('.cc-top'), nm = top.querySelector('b').textContent;
      const rl = x.querySelector('.ccl'), s0 = st && (st.querySelector('.bad') || st.querySelector('span')), lead = rl ? rl.textContent.replace(/^Radio/, '') : !s0 && x.querySelector('.cc-sub') ? x.querySelector('.cc-sub').textContent : '';
      x.classList.toggle('rolled', !open);
      top.insertAdjacentHTML('afterbegin', `<button type="button" class="cc-roll" data-ccroll="${esc(id)}" aria-expanded="${open}" aria-label="${open ? 'Roll up' : 'Open'} ${esc(nm)}" title="${open ? 'Roll up' : 'Show details'}">${open ? '▾' : '▸'}</button>`);
      top.querySelector('b').insertAdjacentHTML('afterend', `<span class="cc-sum">${esc(lead)}${s0 ? `<span class="${s0.className}">${esc(s0.textContent)}</span>` : ''}</span>`);
    });
  },
  // 3.33: CommsUnit's own links use private ports; one connection at a time shares the standard ones
  portBox(){
    const P = this.ports || {}, std = P.std || 'aprs', base = P.base || 47100, kiss = typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss';
    const opts = [['aprs', this.aprsName + (kiss ? ' (TNC: its own KISS port setting applies)' : '')]].concat(this.list.filter(c => (c.modes || []).includes('packet')).map(c => [c.id, c.name])).concat([['none', 'None: keep 8000 and 8001 free']]);
    if ($('#portBox').contains(document.activeElement)) return;
    this.advPorts = !!($('#portAdv') && $('#portAdv').open);
    $('#portBox').innerHTML = `<div class="row" style="gap:10px;flex-wrap:wrap;align-items:flex-end">
        <div class="field" style="min-width:260px"><label class="l" for="stdPorts">Share the standard ports (AGWPE 8000, KISS 8001) on</label><select id="stdPorts">${opts.map(([v, n]) => `<option value="${esc(v)}" ${v === std ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select></div>
        <button class="btn primary save" type="button" id="portSave">Save</button></div>
      <p class="hint" style="margin-top:6px">Programs like YAAC and Winlink Express use the standard ports. One connection at a time can share them. <b>Winlink Express says a port is in use when you open a form?</b> Its forms need port 8001 too: pick <b>None</b> here, or fill in the form on CommsUnit's Winlink forms page instead.</p>
      <details style="margin-top:8px"${$('#portHelp') && $('#portHelp').open ? ' open' : ''} id="portHelp"><summary class="small">How to use another program with CommsUnit's radio</summary>
        <p class="hint" style="margin:6px 0">CommsUnit runs the modem for the radio you share above. Another program can use that same modem, so it doesn't need the sound card, the COM port or push to talk. Start APRS first. Both hear everything, and what either one sends goes out on that radio under the callsign set in that program.</p>
        <table class="tbl small"><thead><tr><th>In the other program, choose</th><th>Host</th><th>Port</th></tr></thead><tbody>
        <tr><td><b>AGWPE</b>, or AGW Packet Engine: YAAC, Winlink Express (Packet), APRSIS32</td><td class="mono">127.0.0.1</td><td class="mono">8000</td></tr>
        <tr><td><b>KISS over TCP</b>, or network KISS: for a program without AGWPE</td><td class="mono">127.0.0.1</td><td class="mono">8001</td></tr></tbody></table>
        <p class="hint" style="margin:6px 0">127.0.0.1 means this computer. From another computer on your network, use this computer's name or address instead. Use one of the two ports, not both. VARA isn't shared this way: a program that uses VARA opens its own, and needs the radio to itself.</p></details>
      <details style="margin-top:8px"${this.advPorts ? ' open' : ''} id="portAdv"><summary class="small">Advanced: CommsUnit's own ports</summary>
        <p class="hint" style="margin:6px 0">CommsUnit uses these between its own parts, for every radio. Leave them alone unless another program on this computer already uses one.</p>
        <div class="field" style="width:190px"><label class="l" for="privBase">Dire Wolf links, from</label><input id="privBase" class="mono" value="${esc(String(base))}"></div>
        <p class="hint" style="margin-top:6px">CommsUnit's VARA copies use ${P.vara || base + 100} and up (VARA can't keep a port above 32767). The VARA you installed yourself keeps 8300 and 8301. Saving restarts the radios it affects.</p></details>`;
  },
  onData(ev){ const id = String(ev.key || '').split(':')[0]; this.logs[id] = (this.logs[id] || '') + ev.text; this.render(); },
  aprsInfo(){
    const set = CFM.aprsSet() && CFM.tncChosen();
    $('#connWiz').hidden = false;
    $('#connWiz').innerHTML = `<b>🔒 APRS radio</b><p style="margin:6px 0 10px">${set ? 'Your station has one APRS radio, and it\'s already set up: it\'s the APRS card above. It can\'t be shared with other modes. To change it, open the sections below.' : 'Your station has one APRS radio, locked to APRS. First, how does it connect?'}</p>
      ${set ? '' : `<div class="conn-for"><button type="button" data-aprstnc="dw"><b>Sound card interface</b><span>Dire Wolf turns radio audio into packets (Digirig, SignaLink, a radio's built-in USB audio).</span></button><button type="button" data-aprstnc="kiss"><b>Serial KISS TNC</b><span>A TNC on a COM port, such as a TinyTrak4, Mobilinkd or a radio's built-in TNC.</span></button></div>`}
      <div class="row"><button class="btn ghost" type="button" data-cwcancel>Close</button></div>`;
    if (set) ['TNC', 'Radio and interface', 'Sound card', 'Push to talk'].forEach(k => CFM.opened.add(k)), CFM.roll();
  },
  isCard(){
    const st = typeof ISTX !== 'undefined' && ISTX.st; if (!st || !(st.tx || st.rxConn)) return '';
    const state = ISF.state === 'noloc' ? 'noloc' : st.state, km = st.rxKm || +$('#mapIsKm').value || 0;
    const kmTxt = km ? (UNITS === 'km' ? km + ' km' : Math.round(km / 1.609344) + ' miles') : '';
    const listen = state === 'connected' ? `<span class="ok">● Receiving from ${esc(st.server || 'APRS-IS')}${kmTxt ? ', within ' + kmTxt : ''}</span>`
      : state === 'noloc' ? '<span class="bad">● Needs your station\'s location (Configuration, Basics)</span>'
      : state === 'error' ? `<span class="bad">● ${esc(ISF.detail || 'Not connected')}, trying again</span>` : state === 'offline' ? '<span>○ Paused while working offline</span>' : state === 'connecting' ? '<span>○ Connecting…</span>' : '<span>○ Not connected</span>';
    let send = '';
    if (st.tx) send = st.licBlock ? `<span class="bad">● Sending blocked: ${esc(st.licBlock)}</span>` : ISTX.ready() ? '<span class="ok">● Sending: logged in and verified</span>' : state === 'connected' ? '<span class="bad">● Sending: APRS-IS didn\'t accept the passcode</span>' : '';
    const lic = st.tx && st.lic && !st.licBlock ? `<span class="hint">${esc(st.lic)}${/US license/.test(st.lic) ? ' (callook.info, from FCC records)' : ''}</span>` : '';
    const kmSel = !st.tx ? `<label class="small">Area <select class="sm" data-iskm style="width:auto">${[...$('#mapIsKm').options].filter(o => o.value !== 'custom').map(o => `<option value="${o.value}"${+o.value === km ? ' selected' : ''}>${esc(o.textContent)}</option>`).join('')}${km && ![...$('#mapIsKm').options].some(o => +o.value === km) ? `<option value="${km}" selected>${esc(kmTxt)}</option>` : ''}</select></label>` : '';
    const cap = this.capIs(st, state);
    return `<div class="conn-card" data-conn="feed:is"><div class="cc-top">${this.rxtx('is', cap)}<b>Internet (APRS-IS)</b><div class="chips"><span class="chip">${st.tx ? 'Send and receive' : 'Receive only'}</span></div></div>
      <div class="cc-sub">${st.tx ? 'Shows APRS traffic around you, and sends your position, objects and messages over the internet' : 'Shows APRS traffic around you on the map. No license needed: nothing is sent.'}</div>
      <div class="cc-st">${listen}${send}${lic}</div>${this.why(cap)}
      <div class="cc-acts">${kmSel}${st.tx ? '<button class="btn sm ghost" type="button" data-isopen>Change</button>' : hamCall(MY.call) ? '<button class="btn sm ghost" type="button" data-isopen>Add sending</button>' : ''}<button class="btn sm ghost" type="button" data-isrm>Remove</button></div></div>`;
  },
  addMenu(){
    const st = (typeof ISTX !== 'undefined' && ISTX.st) || {}, o = k => $('#connAdd').querySelector(`option[value="${k}"]`);
    if (o('aprs')) o('aprs').hidden = CFM.aprsOn();
    if (o('isrx')) o('isrx').hidden = !!(st.rxConn || st.tx);
    if (o('internet')) { o('internet').hidden = !!st.tx; o('internet').disabled = !hamCall(MY.call); o('internet').textContent = 'Internet, send and receive (amateur license)' + (hamCall(MY.call) ? '' : ': set an amateur callsign first'); }
    if (o('link')) o('link').hidden = !!(typeof LINK !== 'undefined' && (LINK.want || (LINK.d && (LINK.d.on || LINK.d.peers.length))));
  },
  async isAdd(send){
    if (MY.lat == null) { toast('Set your station\'s location first (Configuration, Basics). APRS-IS sends you the traffic around it.', true); CFM.show('basics'); return; }
    await ISF.apply(true); toast(send ? 'Internet connection added. Now set up sending below.' : 'Internet connection added. APRS-IS traffic shows on the map.');
    if (!send && $('#mapSrc').value === 'rf') { $('#mapSrc').value = 'both'; $('#mapSrc').dispatchEvent(new Event('change')); }
    if (send) CFM.openSection('Internet (APRS-IS)');
  },
  async isRemove(){
    const st = ISTX.st || {};
    if (!await ASK.yes(st.tx ? 'Remove the internet connection? CommsUnit stops sending to APRS-IS and stops receiving from it.' : 'Remove the internet connection? APRS-IS traffic stops showing on the map.')) return;
    try { if (st.tx) { ISTX.st = await api('/api/istx', {tx:false}); $('#isTx').checked = false; } } catch(e){ toast(e.message, true); return; }
    await ISF.apply(false); CFM.opened.delete('Internet (APRS-IS)'); CFM.roll(); ISTX.show(); toast(st.igOn ? 'Removed. The IGate still uses APRS-IS while it\'s on.' : 'Internet connection removed.');
  },
  // ---- 3.39: adding or changing a connection, guided: function, radio, interface, find it, test, name and save
  STEPS:['Function', 'Radio', 'Interface', 'Find it', 'Test', 'Name and save'],
  open(c){
    const fresh = !c;
    this.wiz = {step: 1, c: JSON.parse(JSON.stringify(c || {id:'c' + Date.now().toString(36), name:'', functions:['winlink'], modes:[], baud:'1200', ptt:'rts', fmPort:'', hfPort:'', iface:'sound'})), editing: !fresh, aprsPick:false, tests:{}, found:null, rq:''};
    const w = this.wiz.c; if (!w.functions || !w.functions.length) w.functions = (w.modes || []).some(this.modem) ? ['winlink'] : ['packet'];
    if (!w.wlModes) w.wlModes = (w.modes || []).filter(m => this.modem(m) || (m === 'packet' && w.functions.includes('winlink')));
    if (!fresh && !w.ifc) w.ifc = this.guessIfc(w);
    if (!fresh && !w.radio) w.radio = 'other';
    this.wiz.fns0 = w.functions.slice().sort().join(',');
    this.wiz.ifc0 = w.ifc || ''; this.wiz.radio0 = w.radio || ''; this.wiz.start = JSON.parse(JSON.stringify(w));
    $('#connWiz').hidden = false; this.wizRender(); $('#connWiz').scrollIntoView({block:'nearest'});
  },
  // a connection saved before 3.39: which interface it most likely is
  guessIfc(c){
    const P = PROFILE(c.radio), has = id => !P || P.ifaces.includes(id);
    if (c.iface === 'tnc') { const p = (DEV.allPorts || DEV.ports).find(x => x.port === c.tncCom); return p && p.bt ? (p.btName && /mobilinkd/i.test(p.btName) ? 'mobilinkd-bt' : 'tnc-bt') : has('tnc-usb') ? 'tnc-usb' : 'mobilinkd-usb'; }
    if (c.iface === 'direct') return 'usb';
    if (c.ptt === 'cat') return 'digirig-cat';
    if (c.ptt === 'vox') return has('signalink') ? 'signalink' : 'vox';
    const p = (DEV.allPorts || DEV.ports).find(x => x.port === c.pttPort);
    return p && (p.usb === '10C4:EA60' || /CP210x/i.test(p.desc || '')) && has('digirig') ? 'digirig' : 'serial';
  },
  close(){ if (this.wiz && this.wiz.tone && this.wiz.tone.on) api('/api/tone', {action:'stop'}).catch(() => {}); this.wiz = null; $('#connWiz').hidden = true; $('#connWiz').innerHTML = ''; },
  nextPort(kind, c){ const used = this.list.filter(x => x.id !== c.id && (x.modes || []).includes('vara' + kind)).map(x => +x[kind + 'Port'] || 8300); let p = 8300; while (used.includes(p)) p += 10; return p; },
  tunable(c){ return c.ptt === 'cat'; },
  // can this radio, on this interface, be tuned by CommsUnit?
  canTune(P, ifc){ const f = IFX[ifc]; if (!f) return false; if (f.iface === 'tnc') return !!(P && P.tune && !f.mobilinkd); return f.ptt === 'cat' && !!(P && P.cat); },
  ifcList(P){
    const w = this.wiz || {}, base = (P ? P.ifaces : Object.keys(IFX)).slice(), jack = base.some(i => ['digirig', 'signalink'].includes(i));
    if (jack && !base.includes('tnc-other')) base.push('tnc-other');
    if (w.aprs && jack) base.push('aioc', 'dra', 'cm108');
    if (P && P.cat && P.cat.proto === 'yaesu' && base.includes('usb')) base.push('scu17');
    if (w.c && w.c.ifc && IFX[w.c.ifc] && !base.includes(w.c.ifc)) base.push(w.c.ifc);   // what it uses now stays listed
    return base.filter((id, i) => IFX[id] && base.indexOf(id) === i && (w.aprs || !IFX[id].aprsOnly));
  },
  stepsFor(P, ifc){ const s = (P && P.steps && (P.steps[ifc] || (IFX[ifc].iface !== 'tnc' || IFX[ifc].mobilinkd ? P.steps['*'] : null))) || []; return (IFX_STEPS[ifc] && !(P && P.steps && P.steps[ifc]) ? IFX_STEPS[ifc] : []).concat(s); },
  wizRender(){
    const w = this.wiz, c = w.c, step = w.step, P = PROFILE(c.radio), F = IFX[c.ifc];
    let h = `<div class="conn-steps">${this.STEPS.map((n, i) => `<span class="${i + 1 === step ? 'on' : i + 1 < step ? 'done' : ''}"><i>${i + 1 < step ? '✓' : i + 1}</i>${n}</span>`).join('')}</div>`;
    if (step === 1 && w.aprs) {
      h += `<div class="small" style="margin:0 0 6px"><b>What is this connection for?</b></div>
        <label class="check"><input type="checkbox" checked disabled> APRS <span class="muted">: positions, messages, objects and bulletins</span></label>
        <p class="hint" style="margin-top:8px">If CommsUnit can tune this radio, Winlink can borrow it between APRS: tick that on the card after saving.</p>`;
    } else if (step === 1) {
      h += `<div class="small" style="margin:0 0 6px"><b>What is this connection for?</b> <span class="muted">(tick one; Winlink can share only a radio CommsUnit can tune)</span></div>
        <label class="check"><input type="checkbox" name="cwFn" value="aprs"${c.functions.includes('aprs') ? ' checked' : ''}> APRS on another frequency <span class="muted">: a second APRS radio with its own map, for search and rescue or an event</span></label>
        <label class="check"><input type="checkbox" name="cwFn" value="winlink"${c.functions.includes('winlink') ? ' checked' : ''}> Winlink <span class="muted">: mail through gateways and peer-to-peer, by packet, VARA or ARDOP</span></label>
        <label class="check"><input type="checkbox" name="cwFn" value="packet"${c.functions.includes('packet') ? ' checked' : ''}> Packet <span class="muted">: the packet terminal, BBSes and nodes</span></label>
        <p class="hint" style="margin-top:8px">The main APRS radio has its own card: ${esc(this.aprsName)}. Aircraft, ships and SDR receivers are set up here too, under Feeds and links.</p>`;
    } else if (step === 2) {
      const q = (w.rq || '').toLowerCase(), groups = [['ht', 'Handhelds'], ['mobile', 'Mobiles'], ['hf', 'HF and all-band'], ['base', 'VHF/UHF base'], ['other', 'Not listed']];
      const tag = p => [p.ifaces.some(i => IFX[i].iface === 'tnc' && !IFX[i].mobilinkd) ? 'built-in TNC' : '', p.ifaces.includes('usb') ? 'USB sound and CAT' : '', p.cat || p.tune ? 'CommsUnit can tune it' : ''].filter(Boolean).join(' · ');
      h += `<div class="row" style="gap:8px;align-items:center;margin-bottom:8px"><b class="small">Which radio?</b><input id="cwRq" placeholder="Search, e.g. 7300 or Kenwood" value="${esc(w.rq || '')}" style="max-width:240px" aria-label="Search radios"></div>`;
      for (const [g, gn] of groups) {
        const list = PROFILES.filter(p => p.type === g && (!q || (p.name + ' ' + p.short).toLowerCase().includes(q)));
        if (!list.length) continue;
        h += `<div class="small muted" style="margin:8px 0 4px">${gn}</div><div class="radio-pick">${list.map(p => `<button type="button" class="rp${c.radio === p.id ? ' on' : ''}" data-cwradio="${p.id}" aria-pressed="${c.radio === p.id}"><b>${esc(p.name)}</b><span>${esc(tag(p))}</span></button>`).join('')}</div>`;
      }
    } else if (step === 3) {
      const list = this.ifcList(P);
      h += `<div class="small" style="margin:0 0 6px"><b>How does the ${esc(P ? P.short : 'radio')} connect to this computer?</b></div>`;
      h += list.map(id => { const f = IFX[id], t = this.canTune(P, id); return `<label class="check ifx"><input type="radio" name="cwIfc" value="${id}"${c.ifc === id ? ' checked' : ''}> <span><b>${esc(f.name)}</b>${P && P.rec === id ? ' <span class="chip">Recommended</span>' : ''}${t ? ' <span class="chip shared">Can tune</span>' : ''}<span class="hint" style="display:block">${esc(f.desc)}${f.iface === 'tnc' ? '' : ''}</span></span></label>`; }).join('');
      if (F && c.functions.includes('winlink') && F.iface === 'tnc') h += `<p class="hint">Winlink goes out by packet on a TNC (no VARA or ARDOP).</p>`;
      const st = F ? this.stepsFor(P, c.ifc) : [];
      if (st.length) h += `<ol class="steps" style="margin-top:10px"><h3>Set up ${esc(P ? 'the ' + P.short : 'the radio')} and ${esc(F.name.replace(/^The radio's /, 'its '))}</h3>${st.map(x => `<li>${x}</li>`).join('')}</ol>`;
      if (P && P.quirks) h += `<p class="hint" style="margin-top:6px">${P.quirks.map(esc).join(' ')}</p>`;
    } else if (step === 4) {
      h += this.findHtml(c, P, F);
    } else if (step === 5) {
      h += this.testHtml(c, P, F);
    } else {
      h += this.finalHtml(c, P, F);
    }
    const last = step === this.STEPS.length, untested = step === 5 && !Object.values(w.tests).some(t => t && t.ok != null);
    h += `<div class="row" style="margin-top:14px;gap:8px">${step > 1 ? '<button class="btn" type="button" data-cwback>Back</button>' : ''}${!last ? `<button class="btn primary" type="button" data-cwnext>${untested ? 'Skip the tests' : 'Next'}</button>` : `<button class="btn primary save${this.wizChanged() ? ' dirty' : ''}" type="button" data-cwsave>${w.editing ? 'Save' : 'Add this connection'}</button>${w.editing && this.wizChanged() ? '<span class="unsaved">Unsaved changes</span>' : ''}`}<button class="btn ghost" type="button" data-cwcancel>Cancel</button></div>`;
    $('#connWiz').innerHTML = h;
    if (w.shown && w.shown !== step) this.toSteps(); w.shown = step;
  },
  // 3.63.2: a new step starts at its top. The steps differ a lot in length, so the page used to stay below a short one.
  toSteps(){
    const e = $('#connWiz'), s = $('#scroller').getBoundingClientRect(), y = e.getBoundingClientRect().top;
    if (y < s.top || y > s.top + s.height / 2) $('#scroller').scrollTop += y - s.top - 12;
  },
  // 3.46.2: Save lights up for a new connection, and for one where anything changed at any step
  wizChanged(){
    const w = this.wiz; if (!w.editing) return true; if (!w.start) return false;
    const pick = c => JSON.stringify([c.iface === 'tnc' ? '' : (c.wlModes || []).slice().sort().join()].concat(['name', 'radio', 'ifc', 'iface', 'functions', 'aprsFreq', 'aprsSsid', 'aprsBeacon', 'aprsDigi', 'tncCom', 'tncBaud', 'ptt', 'pttPort', 'catProto', 'catBaud', 'civ', 'adevIn', 'adevOut', 'baud', 'homeFn', 'homeFreq', 'txDelay', 'txTail', 'fmPort', 'hfPort', 'fmExe', 'hfExe', 'fmSystem', 'varaKeep'].map(k => c[k] == null ? '' : Array.isArray(c[k]) ? c[k].slice().sort() : String(c[k]))));
    return pick(w.c) !== pick(w.start);
  },
  // ---- step 4: find the devices in Windows
  used(c){   // ports and sound cards other connections (and APRS) already have
    const m = new Map(), add = (k, n) => { if (k) m.set(String(k).toLowerCase(), n); };
    this.list.filter(x => x.id !== c.id).forEach(x => { add(x.adevIn, x.name); add(x.iface === 'tnc' ? x.tncCom : x.ptt !== 'vox' ? x.pttPort : '', x.name); if (x.iface === 'tnc' && x.ptt === 'cat') add(x.pttPort, x.name); });
    const aprs = splitQuoted(getDirective(CF.text || '', 'ADEVICE') || '')[0], kiss = typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss';
    if (c.id === 'aprs') return m;
    if (kiss) { add(KTNC.cfg.com, this.aprsName); add(KTNC.cfg.kissCatPort, this.aprsName); } else { add(aprs, this.aprsName); const pt = (getDirective(CF.text || '', 'PTT') || '').split(/\s+/)[0]; if (/^COM\d+$/i.test(pt)) add(pt, this.aprsName); }
    return m;
  },
  find(c, P, F){
    const r = {msgs:[]}, used = this.used(c), free = x => !used.has(String(x).toLowerCase());
    const ports = DEV.ports.filter(p => p.present !== false), ins = DEV.inputs, outs = DEV.outputs;
    if (!F) return r;
    if (F.iface === 'tnc') {
      const want = F.mobilinkd ? /mobilinkd/i : P && P.bt;
      if (F.tnc === 'any') { r.msgs.push({ok:null, t:'Pick the TNC\'s COM port below (for Bluetooth, its outgoing port).'}); return r; }
      let cand = F.tnc === 'bt' ? ports.filter(p => p.bt && !p.btIn && (want ? want.test(p.btName || p.desc || '') : true))
        : ports.filter(p => !p.bt && (F.mobilinkd ? /mobilinkd/i.test(p.desc || '') : (P && P.usbVid && String(p.usb || '').startsWith(P.usbVid)) || (P && P.usbName && P.usbName.test(p.desc || ''))));
      cand = cand.filter(p => free(p.port));
      // 3.64.0: Windows can call the TNC4 just "USB Serial Device". One free port like that is most likely it
      if (!cand.length && F.mobilinkd && F.tnc === 'usb') { const g = ports.filter(p => !p.bt && /USB Serial Device/i.test(p.desc || '') && !String(p.usb || '').startsWith('303A') && free(p.port)); if (g.length === 1) { r.tncCom = g[0].port; r.msgs.push({ok:null, t:'Found ' + g[0].desc + '. Windows doesn\'t give its name, so check that it\'s the TNC4: unplug it, and this port should go.'}); return r; } }
      if (cand.length) { r.tncCom = cand[0].port; r.msgs.push({ok:true, t:'Found ' + cand[0].desc + (cand.length > 1 ? ' (and ' + (cand.length - 1) + ' more like it: check it\'s the right one)' : '') + '.'}); }
      else r.msgs.push({ok:false, t:F.tnc === 'bt' ? 'No paired ' + (F.mobilinkd ? 'Mobilinkd' : P ? P.short : 'radio') + ' Bluetooth port found. Pair it in Windows (Settings › Bluetooth & devices), turn it on, then press Look again.' : 'No USB port for the ' + (F.mobilinkd ? 'Mobilinkd' : P ? P.short : 'radio') + ' found. Plug it in (after installing its driver, if it needs one), then press Look again.'});
      if (P && P.tune && !F.mobilinkd) {   // the other link tunes the radio
        const other = F.tnc === 'bt' ? ports.filter(p => !p.bt && ((P.usbVid && String(p.usb || '').startsWith(P.usbVid)) || (P.usbName && P.usbName.test(p.desc || ''))))
          : ports.filter(p => p.bt && !p.btIn && P.bt && P.bt.test(p.btName || p.desc || ''));
        const o = other.find(p => free(p.port) && p.port !== r.tncCom);
        if (o) { r.tunePort = o.port; r.msgs.push({ok:true, t:'Tuning: ' + o.desc + '. CommsUnit tunes the radio on this port while KISS uses the other.'}); }
        else r.msgs.push({ok:null, t:'Optional: no second link found for tuning (' + (F.tnc === 'bt' ? 'the USB cable' : 'Bluetooth') + '). Without it you tune the radio yourself, and this connection carries one function.'});
      }
      return r;
    }
    // sound card: the interface's or the radio's own
    let aRe = F.aRe ? F.aRe : F.digirig ? /USB PnP Sound|USB Audio Device|C-Media/i : F.signalink ? /USB Audio CODEC/i : F.ptt === 'cat' && c.ifc === 'usb' ? ((P && P.usb && P.usb.audio) || /USB Audio CODEC/i) : null;
    let pRe = F.pRe ? F.pRe : F.digirig ? null : c.ifc === 'usb' ? ((P && P.cat && P.cat.port) || (P && P.usb && P.usb.port) || /CP210x|Silicon Labs|USB Serial/i) : null;
    // 3.46.3: names in Windows can be changed by hand, so the USB chip (Silicon Labs CP210x) and the box count too
    const inBox = u => { const l = ports.filter(p => !p.bt && free(p.port) && p.unit === u); return l.find(p => portOk(p)) || l.find(p => p.usb === '10C4:EA60') || l[0] || null; };
    const named = p => !p.bt && free(p.port) && ((c.ifc === 'usb' && p.usb === '10C4:EA60') || (P && P.short && c.ifc === 'usb' && String(p.desc || '').toUpperCase().replace(/[^A-Z0-9]/g, '').includes(P.short.toUpperCase().replace(/[^A-Z0-9]/g, ''))));
    const portOk = p => !p.bt && free(p.port) && (F.digirig ? (p.usb === '10C4:EA60' || /CP210x/i.test(p.desc || '')) : pRe ? pRe.test(p.desc || '') : true);
    let ain = aRe ? ins.filter(d => aRe.test(d.full || d.name) && free(d.name)) : [], port = null;
    if (ain.length) {
      // a COM port in the same box as the sound card (a Digirig, or the radio itself) wins
      const withPort = ain.find(d => d.unit && ports.some(p => p.unit === d.unit && portOk(p))) || ain.find(d => d.unit && inBox(d.unit));
      const a = withPort || ain[0]; r.adevIn = a.name;
      const o = outs.find(d => (a.unit && d.unit === a.unit) || (d.full || d.name).replace(/^\w+ \(|\)$/g, '') === (a.full || a.name).replace(/^\w+ \(|\)$/g, '')) || outs.find(d => aRe.test(d.full || d.name));
      if (o) r.adevOut = o.name;
      r.msgs.push({ok:true, t:'Sound card: ' + (a.full || a.name) + (ain.length > 1 && !withPort ? ' (' + ain.length + ' alike: check it\'s the right one)' : '') + '.'});
      if (F.port) port = (a.unit && inBox(a.unit)) || null;
    } else if (aRe) r.msgs.push({ok:false, t:'No ' + (F.digirig ? 'Digirig' : F.signalink ? 'SignaLink' : F.aRe ? F.name.replace(/ \(.*$/, '') : (P ? P.short : 'radio') + ' USB') + ' sound card found. Plug it in, then press Look again.'});
    if (F.ptt === 'cm108') r.msgs.push({ok:null, t:'Push to talk: the GPIO pin on the same adapter. Dire Wolf finds it.'});
    else if (!r.adevIn) r.msgs.push({ok:null, t:'Pick the sound card below.'});
    if (F.port) {
      if (!port) { const cand = ports.filter(portOk); if (cand.length === 1 || (cand.length && (F.digirig || pRe))) port = cand[0]; else port = ports.find(named) || null; }
      if (port) { r.pttPort = port.port; r.msgs.push({ok:true, t:(F.ptt === 'cat' ? 'Tuning and push to talk' : 'Push to talk') + ': ' + port.desc + (port.unit && r.adevIn ? ', in the same box as the sound card' : '') + '.'}); }
      else r.msgs.push({ok:false, t:'No matching COM port found. ' + (F.digirig ? 'Check the Digirig is plugged in and its driver (Silicon Labs CP210x) is installed.' : 'Install the radio\'s USB driver and plug it in.') + ' Then press Look again.'});
    }
    return r;
  },
  applyFind(c, P, F, r, force){
    const set = (k, v) => { if (v && (force || !c[k])) c[k] = v; };
    if (F.iface === 'tnc') {
      set('tncCom', r.tncCom); c.adevIn = c.adevOut = '';
      if (!c.tncBaud) c.tncBaud = '9600';
      if (r.tunePort && (force || !c.pttPort)) { c.ptt = 'cat'; c.catProto = P.tune; c.pttPort = r.tunePort; }
      else if (!r.tunePort && force) { c.ptt = ''; c.pttPort = ''; }
      return;
    }
    set('adevIn', r.adevIn); set('adevOut', r.adevOut || r.adevIn); set('pttPort', r.pttPort);
    if (force || !c.ptt || c.ptt === '') c.ptt = F.ptt === 'cat' && !(P && P.cat) ? 'rts' : F.ptt;
    if (c.ptt === 'cat' && P && P.cat) { c.catProto = P.cat.proto; if (P.cat.civ) c.civ = P.cat.civ; if (P.cat.baud && (force || !c.catBaud)) c.catBaud = P.cat.baud; }
  },
  findHtml(c, P, F){
    const w = this.wiz;
    if (!w.found) { w.found = this.find(c, P, F); this.applyFind(c, P, F, w.found, !w.editing || w.ifc0 !== c.ifc || w.radio0 !== c.radio); }
    const r = w.found;
    let h = `<div class="row" style="gap:8px;align-items:center;margin-bottom:6px"><b class="small">What CommsUnit found in Windows</b><button class="btn sm" type="button" data-cwfind>Look again</button></div>
      <ul class="found">${r.msgs.map(m => `<li class="${m.ok === true ? 'ok' : m.ok === false ? 'bad' : ''}">${m.ok === true ? '✓' : m.ok === false ? '⚠' : '•'} ${esc(m.t)}</li>`).join('')}</ul>`;
    const portOpt = (cur, filt) => '<option value="">Pick one</option>' + DEV.ports.filter(filt || (() => true)).map(p => `<option value="${esc(p.port)}" ${p.port === cur ? 'selected' : ''}>${esc(p.desc)}</option>`).join('') + (cur && !DEV.ports.some(p => p.port === cur) ? `<option value="${esc(cur)}" selected>${esc(cur)} (not connected now)</option>` : '');
    if (F.iface === 'tnc') {
      h += `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l" for="cwTncCom">${F.mobilinkd ? 'The TNC4\'s' : 'The radio\'s KISS'} COM port</label><select id="cwTncCom">${portOpt(c.tncCom)}</select></div>
        <div class="field"><label class="l" for="cwTncBaud">Serial speed</label><select id="cwTncBaud">${['1200', '4800', '9600', '19200', '38400', '57600', '115200'].map(b => `<option ${String(c.tncBaud || 9600) === b ? 'selected' : ''}>${b}</option>`).join('')}</select><span class="hint">USB and Bluetooth ignore it; 9600 is fine.</span></div>
        ${P && P.tune && !F.mobilinkd ? `<div class="field"><label class="l" for="cwTune">Tuning port (optional)</label><select id="cwTune">${portOpt(c.ptt === 'cat' ? c.pttPort : '').replace('Pick one', 'None: I tune the radio myself')}</select><span class="hint">The radio's other link, ${F.tnc === 'bt' ? 'USB' : 'Bluetooth'}.</span></div>` : ''}</div>`;
    } else {
      const devOpt = (list, cur) => '<option value="">Pick one</option>' + list.map(d => `<option value="${esc(d.name)}" ${d.name === cur ? 'selected' : ''}>${esc(d.full || d.name)}</option>`).join('');
      h += `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l" for="cwIn">Receive from</label><select id="cwIn">${devOpt(DEV.inputs, c.adevIn)}</select></div>
        <div class="field"><label class="l" for="cwOut">Transmit to</label><select id="cwOut">${devOpt(DEV.outputs, c.adevOut)}</select></div>
        ${['rts', 'dtr', 'cat'].includes(c.ptt) ? `<div class="field"><label class="l" for="cwPort">${c.ptt === 'cat' ? 'CAT port (tuning and push to talk)' : 'Push to talk port'}</label><select id="cwPort">${portOpt(c.pttPort)}</select></div>` : ''}</div>
        <details style="margin-top:8px"${w.byHand ? ' open' : ''} data-cwbyhand><summary class="small">Change by hand</summary>
        <div class="fields roomy" style="margin-top:8px"><div class="field"><label class="l" for="cwPtt">Push to talk</label><select id="cwPtt">${[['rts', 'RTS on a COM port'], ['dtr', 'DTR on a COM port'], ['cat', 'CAT command (CommsUnit can also tune the radio)'], ['vox', 'VOX (the radio keys on audio)']].concat(w.aprs ? [['cm108', 'GPIO pin on the USB sound adapter (CM108)']] : []).concat(c.ptt === 'custom' ? [['custom', 'As typed in Push to talk (kept)']] : []).map(([v, n]) => `<option value="${v}" ${c.ptt === v ? 'selected' : ''}>${n}</option>`).join('')}</select></div>
        <div class="field" ${c.ptt === 'cat' ? '' : 'hidden'}><label class="l" for="cwCat">CAT commands</label><select id="cwCat">${[['icom', 'Icom CI-V'], ['yaesu', 'Yaesu'], ['kenwood', 'Kenwood / Elecraft'], ['anytone', 'AnyTone AT-D578 (UART cable)']].map(([v, n]) => `<option value="${v}" ${c.catProto === v ? 'selected' : ''}>${n}</option>`).join('')}</select></div>
        <div class="field" ${c.ptt === 'cat' && (c.catProto || 'icom') === 'icom' ? '' : 'hidden'}><label class="l" for="cwCiv">CI-V address (hex)</label><input id="cwCiv" class="mono" value="${esc(c.civ || '')}" placeholder="94"></div>
        <div class="field" ${c.ptt === 'cat' && c.catProto !== 'anytone' ? '' : 'hidden'}><label class="l" for="cwCatBaud">CAT speed</label><select id="cwCatBaud">${['4800', '9600', '19200', '38400', '115200'].map(b => `<option ${String(c.catBaud || '19200') === b ? 'selected' : ''}>${b}</option>`).join('')}</select></div></div></details>`;
    }
    const m983 = this.menu983(c, P); if (m983) h += `<div class="note tip small" id="cwMenu983" style="margin-top:10px">On the ${esc(P.short)}, set <b>Menu 983</b> (KISS) to <b>${m983}</b> to match the KISS port, and check that the display shows <b>KISS12</b>. If it doesn't, press <b>[F] [5]</b> until it does.</div>`;
    const cl = this.clash(c); if (cl) h += `<p class="bad small" style="margin-top:8px">${cl}</p>`;
    h += `<p class="small" style="margin:8px 0 0">${this.tunable(c) ? '✓ CommsUnit can tune this radio, so it can share it between functions.' : 'CommsUnit can\'t tune this radio this way, so this connection carries one function.'}</p>`;
    return h;
  },
  // 3.46.2: the TH-D74/D75 sends KISS over USB or Bluetooth, whichever Menu 983 says; it has to match the KISS port picked here
  menu983(c, P){
    if (!P || P.tune !== 'thd75' || c.iface !== 'tnc' || !c.tncCom || (IFX[c.ifc] || {}).mobilinkd) return '';
    const p = (DEV.allPorts || DEV.ports).find(x => x.port === c.tncCom); return p ? (p.bt ? 'Bluetooth' : 'USB') : IFX[c.ifc] && IFX[c.ifc].tnc === 'bt' ? 'Bluetooth' : 'USB';
  },
  // the KISS port picked by hand: the radio's other link takes over tuning, and the interface follows
  kissPicked(was){
    const c = this.wiz.c, P = PROFILE(c.radio); if (!P || P.tune !== 'thd75') return;
    if (c.tncCom && c.tncCom === c.pttPort) c.pttPort = was && was !== c.tncCom ? was : '';
    if (!c.pttPort) { c.ptt = ''; }
    const id = this.menu983(c, P) === 'Bluetooth' ? 'tnc-bt' : 'tnc-usb'; if (c.tncCom && P.ifaces.includes(id)) c.ifc = id;
    this.wiz.tests = {};
  },
  // ---- step 5: quick tests
  testsFor(c){
    if (c.iface === 'tnc') return ['kiss'].concat(c.ptt === 'cat' && c.pttPort ? ['cat'] : []);
    return ['level'].concat(c.ptt === 'cat' ? ['cat'] : []).concat(['rts', 'dtr', 'cat'].includes(c.ptt) ? ['ptt'] : []).concat(['rts', 'dtr', 'cat', 'vox'].includes(c.ptt) && (c.adevOut || c.adevIn) ? ['tone'] : []);
  },
  TESTS:{level:['Receive audio', 'Listens to the sound card for 3 seconds. Open the squelch or tune to a busy frequency first. If it\'s too loud, CommsUnit turns the Windows recording level down.'], cat:['Read the frequency', 'Asks the radio which frequency it\'s on, over CAT.'], ptt:['Push to talk', 'Keys the radio for one second.'], kiss:['TNC port', 'Opens the TNC\'s COM port and listens for packets for 10 seconds.']},
  testHtml(c){
    const w = this.wiz, list = this.testsFor(c);
    let h = `<div class="small" style="margin:0 0 6px"><b>Quick tests</b> <span class="muted">(optional, but they catch most setup problems)</span></div>${this.wiz.editing ? '<p class="hint" style="margin:0 0 6px">This connection pauses for each test, then starts again.</p>' : ''}`;
    if (c.ptt === 'cm108' || c.ptt === 'custom') h += `<p class="hint" style="margin:0 0 6px">Dire Wolf keys this radio itself, so push to talk is tested after saving: <b>Transmit level calibration</b> on the APRS card, or a beacon.</p>`;
    if (c.ptt === 'cat' && (c.catProto || 'icom') === 'icom') h += `<p class="hint" style="margin:0 0 6px">For the tests that transmit, CommsUnit puts the radio in its data mode (USB-D below 30 MHz, FM-D above), then back the way it was.</p>`;
    h += list.map(k => { if (k === 'tone') return this.toneHtml(c); const [n, d] = this.TESTS[k], r = w.tests[k];
      const res = !r ? '' : r.running ? '<span class="muted">Testing…</span>' : `<span class="${r.ok && !r.warn ? 'ok' : r.ok ? '' : 'bad'}">${r.ok && !r.warn ? '✓' : '⚠'} ${esc(r.detail || '')}</span>${r.asked && r.heard == null ? ' <button class="btn sm" type="button" data-cwheard="1">Yes, it transmitted</button><button class="btn sm ghost" type="button" data-cwheard="0">No</button>' : r.heard === false ? ' <span class="bad">Check the push to talk port and method under Find it.</span>' : ''}`;
      return `<div class="ctest"><div><b>${n}</b><span class="hint" style="display:block">${d}</span>${k === 'kiss' && r && r.ok && !r.running && !r.frames && this.menu983(c, PROFILE(c.radio)) ? `<span class="hint" id="cwKissHint" style="display:block">Nothing heard? Check the radio first: <b>Menu 983</b> on <b>${this.menu983(c, PROFILE(c.radio))}</b>, <b>KISS12</b> on the display, and no tone squelch (<b>CT</b>) showing.</span>` : ''}${k === 'ptt' ? `<label class="check small" style="margin-top:4px"><input type="checkbox" id="cwPttOk"${w.pttOk ? ' checked' : ''}> The radio is on a clear frequency, into an antenna or dummy load</label>` : ''}</div><button class="btn sm" type="button" data-cwtest="${k}"${r && r.running ? ' disabled' : ''}>Test</button><div class="ctres">${res}</div></div>`; }).join('');
    return h;
  },
  // 3.46.3: a steady tone through this connection's sound card, to set the transmit level and check power, SWR and ALC
  toneHtml(c){
    const w = this.wiz, t = w.tone = w.tone || {}, vara = (c.wlModes || c.modes || []).some(m => /^vara/.test(m)) || (!(c.modes || []).length && (c.functions || []).includes('winlink'));
    if (t.level == null && !t.asked) { t.asked = true; api('/api/tone', {action:'read', dev:c.adevOut || c.adevIn}).then(r => { t.level = r.level; this.toneShow(); }).catch(() => {}); }
    return `<div class="ctest" id="cwTone"><div><b>Transmit tone</b><span class="hint" style="display:block">Keys the radio and plays a steady 1500 Hz tone for up to 10 seconds. Move the slider until the power is right and the ALC stays low.${c.ptt === 'cat' && (c.catProto || 'icom') === 'icom' ? ' It stops by itself if SWR reaches 3.' : ' Watch SWR and ALC on the radio.'}</span>
      <label class="check small" style="margin-top:4px"><input type="checkbox" data-cwtxok${w.pttOk ? ' checked' : ''}> The radio is on a clear frequency, into an antenna or dummy load</label>
      <div class="row" style="gap:10px;align-items:center;margin-top:8px"><label class="small" for="cwLevel">Transmit level</label><input type="range" id="cwLevel" min="0" max="100" value="${t.level >= 0 ? t.level : 50}" style="flex:1;max-width:260px"><span class="mono small" id="cwLevelN">${t.level >= 0 ? t.level + '%' : ''}</span></div>
      <span class="hint" style="display:block;margin-top:4px">This is the sound card's level in Windows${vara ? '. VARA also has its own <b>Drive Level</b> in its settings, on top of this one' : ', which packet uses'}.</span></div>
      <button class="btn sm${t.on ? ' stop' : ''}" type="button" data-cwtone>${t.on ? 'Stop' : 'Start'}</button><div class="ctres" id="cwToneRes">${this.toneRes()}</div></div>`;
  },
  toneRes(){
    const t = (this.wiz || {}).tone || {}, m = [t.power != null ? 'Power ' + t.power + '%' : '', t.swr != null ? 'SWR ' + (t.swr > 3 ? 'over 3' : Number(t.swr).toFixed(1)) : '', t.alc != null ? 'ALC ' + t.alc + '%' : ''].filter(Boolean).join(' · ');
    if (t.on) return `<b>${t.left == null ? 'Getting the radio ready…' : 'Transmitting, ' + t.left + ' s left'}</b>${m ? ' · ' + esc(m) : ''}`;
    return t.detail ? `<span class="${t.ok ? 'ok' : 'bad'}">${t.ok ? '✓' : '⚠'} ${esc(t.detail)}</span>${m ? ' Last reading: ' + esc(m) + '.' : ''}` : '';
  },
  toneShow(){
    const t = (this.wiz || {}).tone, b = $('[data-cwtone]'); if (!t || !b) return;
    b.textContent = t.on ? 'Stop' : 'Start'; b.classList.toggle('stop', !!t.on); $('#cwToneRes').innerHTML = this.toneRes();
    if (t.level >= 0 && document.activeElement !== $('#cwLevel')) { $('#cwLevel').value = t.level; $('#cwLevelN').textContent = t.level + '%'; }
  },
  async toneToggle(){
    const w = this.wiz, c = w.c, t = w.tone = w.tone || {};
    if (t.on) { try { await api('/api/tone', {action:'stop'}); } catch(e){ toast('Couldn\'t stop the test tone: ' + e.message + ' If the radio is still transmitting, turn it off.', true); } return; }
    if (!w.pttOk) { toast('Tick the box first: the radio will transmit for up to 10 seconds.', true); return; }
    Object.assign(t, {on:true, left:null, power:null, swr:null, alc:null, detail:'', ok:null}); this.toneShow();
    try { await api('/api/tone', Object.assign({}, c, {action:'start', id:w.editing ? c.id : ''})); } catch(e){ Object.assign(t, {on:false, ok:false, detail:e.message}); this.toneShow(); return; }
    while (this.wiz === w) {
      await new Promise(r => setTimeout(r, 300));
      let r; try { r = await api('/api/tone', {action:'state'}); } catch(e){ break; }
      Object.assign(t, {on:!!r.on, left:r.left, power:r.power, swr:r.swr, alc:r.alc, detail:r.detail || '', ok:r.ok}); this.toneShow(); if (!r.on) return;
    }
  },
  toneLevel(v){ const t = this.wiz.tone; t.level = v; $('#cwLevelN').textContent = v + '%'; clearTimeout(t.lt); t.lt = setTimeout(() => api('/api/tone', {action:'level', dev:this.wiz ? this.wiz.c.adevOut || this.wiz.c.adevIn : '', level:v}).catch(() => {}), 60); },
  txFields(c){
    return `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l" for="cwTxd">TX delay (ms)</label><input id="cwTxd" type="number" min="0" max="2550" step="10" class="mono" value="${esc(c.txDelay == null ? '' : String(c.txDelay))}" placeholder="300"><span class="hint">Time for the radio to start transmitting before the packet begins. Raise it if stations miss your packets.</span></div>
      <div class="field"><label class="l" for="cwTxt">TX tail (ms)</label><input id="cwTxt" type="number" min="0" max="2550" step="10" class="mono" value="${esc(c.txTail == null ? '' : String(c.txTail))}" placeholder="${c.iface === 'tnc' ? 'the TNC\'s own' : '100'}"><span class="hint">Time kept transmitting after the packet ends.</span></div></div>`;
  },
  async runTest(k){
    const w = this.wiz, c = w.c;
    if (k === 'ptt' && !($('#cwPttOk') && $('#cwPttOk').checked)) { toast('Tick the box first: the radio will transmit for a second.', true); return; }
    w.pttOk = k === 'ptt' ? true : w.pttOk;
    w.tests[k] = {running:true}; this.wizRender();
    try { w.tests[k] = await api('/api/conntest', Object.assign({test:k, id:w.editing ? c.id : ''}, c)); if (w.tests[k].ranges) c.txRanges = w.tests[k].ranges; }
    catch(e){ w.tests[k] = {ok:false, detail:e.message}; }
    if (this.wiz === w) this.wizRender(); RAD.soon();
  },
  // ---- step 6: name, Winlink modes, packet speed, sharing, VARA
  finalHtml(c, P, F){
    const w = this.wiz, tun = this.tunable(c), hf = !P || P.hf, vhf = !P || P.vhf !== false;
    if (w.aprs) {
      const was = w.orig || {}, chg = [];
      if (was.iface !== c.iface) chg.push(c.iface === 'tnc' ? 'APRS moves from Dire Wolf to the KISS TNC.' : 'APRS moves from the KISS TNC to Dire Wolf.');
      return this.nameField(c, '') + this.txFields(c) + `
        <p style="margin:12px 0 8px">${esc(c.name)}: ${esc(radioName(c.radio) || 'a radio')}, ${esc(F ? F.name.replace(/^The radio's /, 'its ') : '')}, for APRS.</p>
        <p class="small muted">Saving writes ${c.iface === 'tnc' ? 'the KISS TNC settings' : 'the sound card and push to talk into ' + esc(CF.file || 'direwolf.conf') + ' (the previous version is kept as .bak)'}, and restarts APRS if it's running. ${chg.map(esc).join(' ')}</p>`;
    }
    if (!c.name) c.name = this.suggestName(c, P);
    let h = this.nameField(c, 'CommsUnit shows it everywhere: here, in Winlink, in the packet terminal, in the log and to linked stations.');
    if (c.functions.includes('winlink')) {
      const modes = c.iface === 'tnc' ? ['packet'] : ['packet'].concat(vhf ? ['varafm'] : []).concat(hf ? ['varahf', 'ardop'] : []);
      c.wlModes = (c.wlModes || []).filter(m => modes.includes(m)); if (!c.wlModes.length) c.wlModes = [P && P.type === 'hf' && modes.includes('varahf') ? 'varahf' : modes.includes('varafm') ? 'varafm' : modes.includes('varahf') ? 'varahf' : 'packet'];
      h += `<div class="small" style="margin:10px 0 4px"><b>How Winlink goes out on this radio</b></div><div class="row" style="gap:14px;flex-wrap:wrap">${modes.map(k => `<label class="check"><input type="checkbox" data-cmode="${k}" ${c.wlModes.includes(k) ? 'checked' : ''}${c.iface === 'tnc' ? ' disabled' : ''}> ${this.MODES[k]}</label>`).join('')}</div>`;
    }
    if (c.functions.includes('aprs')) h += this.aprsHtml(c);
    if (c.functions.includes('aprs') || c.functions.includes('packet') || (c.wlModes || []).includes('packet')) {
      if (c.iface === 'tnc') h += `<p class="hint" style="margin-top:8px">The packet speed is set on the ${F && F.mobilinkd ? 'TNC4 (with Mobilinkd\'s app)' : 'radio'}.</p>`;
      else h += `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l" for="cwBaud">Packet speed</label><select id="cwBaud">${['300', '1200', '9600'].map(b => `<option ${String(c.baud || 1200) === b ? 'selected' : ''}>${b}</option>`).join('')}</select><span class="hint">300 for HF, 1200 for VHF/UHF FM, 9600 needs a 9600-ready radio.</span></div></div>`;
      h += this.txFields(c);
    }
    if (tun && c.functions.length > 1 && c.functions.includes('aprs')) h += `<p class="hint" style="margin-top:10px">Winlink borrows this radio: APRS pauses, CommsUnit tunes it to the gateway, then back to the APRS frequency when the session is over.</p>`;
    else if (tun && c.functions.length > 1) h += `<div class="conn-vara" style="margin-top:10px"><b>Shared radio</b>
        <div class="fields roomy" style="margin-top:6px"><div class="field"><label class="l" for="cwHomeFn">Home function</label><select id="cwHomeFn">${c.functions.map(f => `<option value="${f}" ${(c.homeFn || 'packet') === f ? 'selected' : ''}>${this.FN[f]}</option>`).join('')}</select></div>
        <div class="field"><label class="l" for="cwHomeFreq">Home frequency (MHz)</label><input id="cwHomeFreq" class="mono" value="${esc(c.homeFreq || '')}" placeholder="145.050"></div></div>
        <p class="hint" style="margin:6px 0 0">The radio sits on the home frequency. When Winlink borrows it, CommsUnit tunes it to the gateway, then back again when the session is over.</p></div>`;
    const fn = c.functions.map(f => this.FN[f] + (f === 'winlink' ? ' (' + (c.wlModes || []).map(m => this.MODES[m]).join(', ') + ')' : '')).join(' and ');
    h += `<p style="margin:12px 0 8px">${esc(c.name || 'This connection')}: ${esc(radioName(c.radio) || 'a radio')}, ${esc(F ? F.name.replace(/^The radio's /, 'its ') : '')}, for ${esc(fn)}.</p>`;
    if ((c.modes || []).includes('packet') && c.iface !== 'tnc') h += `<p class="small muted">${c.functions.includes('aprs') ? 'APRS' : 'Packet'} runs in this connection's own Dire Wolf, which CommsUnit starts and keeps running.</p>`;
    if (c.ptt === 'cat' && (c.catProto || 'icom') === 'icom' && c.functions.includes('winlink')) h += `<p class="small muted">For each Winlink session CommsUnit puts the radio in its data mode (USB-D or FM-D) and on the gateway's frequency${c.tuner && c.functions.length === 1 ? '' : ', then puts both back the way they were'}.</p>`;
    if (ANT.fits(c, P)) h += ANT.html(c);
    if ((c.modes || []).some(m => /^vara/.test(m))) h += `<label class="check" style="margin:8px 0"><input type="checkbox" id="cwKeep"${c.varaKeep ? ' checked' : ''}> Keep VARA running so other stations can call me</label><p class="hint" style="margin:0 0 8px">Off: CommsUnit opens VARA for a Winlink session or a call and closes it after. While it's closed, nobody can reach this radio by VARA.</p>`;
    for (const k of ['fm', 'hf']) {
      if (!(c.modes || []).includes('vara' + k)) continue;
      const nm = 'VARA ' + k.toUpperCase(), own = !!c[k + 'Exe'], st = this.status[c.id + ':' + k] || {};
      h += `<div class="conn-vara"><b>${nm}</b> ${this.vara[k] ? `<span class="small muted">installed at ${esc(this.vara[k])}</span>` : `<span class="small" style="color:var(--red)">isn't installed on this computer yet. Install it from EA5HVK's site, then press Check again.</span>`}
        ${own ? `<p class="small" style="margin:6px 0 0">Uses the copy you made yourself, on TCP port <b class="mono">${esc(c[k + 'Port'] || '8300')}</b>. Set its port, callsign and sound card in its own window, and leave its PTT off.</p>`
              : `<p class="small" style="margin:6px 0 0">CommsUnit makes this connection its own copy of ${nm}, from the one you installed, with its own ports and this radio's sound card (<b>${esc(c.adevIn || 'not chosen')}</b>). Your registration and callsign carry over. VARA's own push to talk is off: CommsUnit keys the radio.</p>`}
        ${k === 'fm' && !own ? `<div class="field" style="margin-top:6px;max-width:420px"><label class="l" for="cwFm">FM System</label><select id="cwFm">${this.fmOpts(c.fmSystem, (this.fmNow || {})[c.id] || this.fmBase)}</select><span class="hint">${this.FMHINT}</span></div>` : ''}
        <details style="margin-top:6px"><summary class="small">Use a copy of ${nm} I made myself</summary><div class="row" style="margin-top:6px;gap:6px;flex-wrap:wrap"><input id="cwExe_${k}" class="mono" value="${esc(c[k + 'Exe'] || '')}" placeholder="Path to the copy's ${k === 'hf' ? 'VARA.exe' : 'VARAFM.exe'} (empty: CommsUnit makes one)" style="min-width:320px"><input id="cwPort_${k}" class="mono" value="${esc(c[k + 'Port'] || '')}" style="width:90px" placeholder="8300" title="Its TCP command port"></div></details>
        <div class="row" style="margin-top:6px;gap:6px">${st.exe ? `<button class="btn sm" type="button" data-cwopen="${k}">Open this connection's ${nm}</button>` : this.vara[k] ? '' : `<button class="btn sm" type="button" data-cwcheck>Check again</button>`}</div></div>`;
    }
    if ((c.modes || []).includes('ardop')) h += this.ardopHtml(c);
    return h;
  },
  // 3.75.0: ARDOP on this connection. Which program is used: your own path, else Winlink Express's, else ardopcf.
  ardopHtml(c){
    const exe = c.ardopExe || this.vara.ardop, cf = /ardopcf[^\\/]*$/i.test(exe || ''), get = `<button class="btn sm" type="button" data-cwardop>Download ardopcf</button>`;
    return `<div class="conn-vara"><b>ARDOP</b> ${!exe ? '<span class="small" style="color:var(--red)">There\'s no ARDOP modem on this computer yet.</span>' : `<span class="small muted">${cf ? 'ardopcf' : 'from Winlink Express'}, at ${esc(exe)}</span>`}
      <p class="small" style="margin:6px 0 0">${!exe ? 'It comes with Winlink Express: install that, then press Check again. Or download ardopcf, a free ARDOP modem that works without it.'
        : cf ? 'ardopcf does classic ARDOP. The faster ARDOP Burst comes only with Winlink Express.'
        : 'CommsUnit runs its own copy of it, so Winlink Express stays as it is. ARDOP Burst, which is faster, comes with Winlink Express from December 2026 (a beta). It\'s used by itself when both ends have it.'} CommsUnit opens it for each session, with this radio's sound card (<b>${esc(c.adevIn || 'not chosen')}</b>), and keys the radio.</p>
      <div class="fields roomy" style="margin-top:8px"><div class="field"><label class="l" for="cwArBw">Bandwidth</label><select id="cwArBw">${[['', 'The widest it can'], ['2000', '2000 Hz'], ['1000', '1000 Hz'], ['500', '500 Hz'], ['200', '200 Hz']].map(o => `<option value="${o[0]}"${(c.ardopBw || '') === o[0] ? ' selected' : ''}>${o[1]}</option>`).join('')}</select><span class="hint">Narrower gets through on a weak or crowded band, more slowly. The radio's filter has to be at least as wide.</span></div>
        <div class="field"><label class="l" for="cwArDrive">Drive level</label><input id="cwArDrive" inputmode="numeric" value="${esc(c.ardopDrive || '100')}"><span class="hint">1 to 100. Lower it if the ALC moves more than a little.</span></div></div>
      <details style="margin-top:6px"${c.ardopExe ? ' open' : ''}><summary class="small">Use another ARDOP program</summary><div class="row" style="margin-top:6px;gap:6px;flex-wrap:wrap"><input id="cwArExe" class="mono" value="${esc(c.ardopExe || '')}" placeholder="Path to ARDOP_Win.exe or ardopcf.exe (empty: found for you)" style="min-width:320px"></div></details>
      ${exe ? '' : `<div class="row" style="margin-top:6px;gap:6px;flex-wrap:wrap">${get}<button class="btn sm ghost" type="button" data-cwcheck>Check again</button></div>`}</div>`;
  },
  // 3.66.0: a second APRS radio: its frequency, callsign, beacon and digipeating
  aprsStd(c){ const s = ARAD.std, f = +c.aprsFreq; return s ? Math.abs(f - +s) < 0.0006 : false; },
  aprsWarn(c){
    const f = +c.aprsFreq, s = ARAD.std; if (!(f > 1 && f < 3000)) return '';
    if (this.aprsStd(c)) return `<p class="hint">That's the standard APRS frequency here, so its stations go on the main map, and the IGate passes them on when it's turned on.</p>`;
    const own = c.aprsOwn === f.toFixed(3);
    if (!s) return '<p class="hint">Set your position under Station and CommsUnit can tell which APRS frequency is standard where you are. Until then this one gets its own map and nothing from it goes to APRS-IS.</p>';
    return `<div class="note warn" style="margin:8px 0"><b>${f.toFixed(3)} MHz isn't the standard APRS frequency here (${esc(s)}).</b><p style="margin:4px 0 8px">On another frequency, CommsUnit keeps its stations on their own map and never sends them to APRS-IS. Replies and objects still go out on this connection.</p><div class="row" style="gap:8px;flex-wrap:wrap"><button type="button" class="btn sm" data-cwstd>Use the standard, ${esc(s)}</button>${own ? '<span class="ok">✓ Using my own frequency</span>' : '<button type="button" class="btn sm primary" data-cwown>I want to pick my own</button>'}</div></div>`;
  },
  aprsHtml(c){
    const base = (MY.call || '').split('-')[0], mine = (MY.call || '').split('-')[1] || '0', dg = c.aprsDigi || '';
    if (c.aprsBeacon == null) c.aprsBeacon = true;
    return `<div class="fields roomy" style="margin-top:10px"><div class="field"><label class="l" for="cwAprsFreq">APRS frequency (MHz)</label><input id="cwAprsFreq" class="mono" inputmode="decimal" value="${esc(c.aprsFreq || '')}" placeholder="144.990"><span class="hint">Set the radio itself to this frequency too.</span></div>
      <div class="field"><label class="l" for="cwAprsSsid">Callsign on this radio</label><select id="cwAprsSsid"><option value="">${esc(MY.call || 'The station\'s')} (the station's)</option>${Array.from({length:16}, (_, i) => String(i)).filter(i => i !== mine).map(i => `<option value="${i}"${String(c.aprsSsid || '') === i ? ' selected' : ''}>${esc(base || 'CALL')}${i === '0' ? '' : '-' + i}</option>`).join('')}</select></div></div>
      <div id="cwAprsWarn">${this.aprsWarn(c)}</div>
      <label class="check" style="margin:8px 0"><input type="checkbox" id="cwAprsBcn"${c.aprsBeacon ? ' checked' : ''}> Send my position here too <span class="muted">: the station's own position beacon, when it's on</span></label>
      <div class="fields roomy"><div class="field"><label class="l" for="cwAprsDigi">Digipeat on this radio</label><select id="cwAprsDigi"><option value="">No</option><option value="fill"${dg === 'fill' ? ' selected' : ''}>Fill-in: WIDE1-1 only</option><option value="wide"${dg === 'wide' ? ' selected' : ''}>Wide: WIDE1 and WIDE2</option></select><span class="hint">Repeats what this radio hears, on its own frequency. Nothing crosses to another radio.</span></div></div>`;
  },
  nameField(c, hint){ return `<div class="fields roomy"><div class="field"><label class="l" for="cwName">Connection name</label><input id="cwName" value="${esc(c.name || '')}" maxlength="40">${hint ? `<span class="hint">${hint}</span>` : ''}</div></div>`; },
  suggestName(c, P){
    const base = (P ? P.short : 'Radio') + ' ' + c.functions.map(f => this.FN[f]).join(' and '), key = n => n.trim().toLowerCase();
    let n = base; for (let i = 2; key(n) === key(this.aprsName) || this.list.some(x => x.id !== c.id && key(x.name) === key(n)); i++) n = base + ' ' + i;
    return n;
  },
  clash(c){
    const same = this.list.find(x => x.id !== c.id && x.adevIn && c.adevIn && x.adevIn === c.adevIn);
    const aprs = splitQuoted(getDirective(CF.text || '', 'ADEVICE') || '')[0];
    const mine = [c.iface === 'tnc' ? c.tncCom : c.ptt !== 'vox' ? c.pttPort : '', c.iface === 'tnc' && c.ptt === 'cat' ? c.pttPort : ''].filter(Boolean);
    const portsOf = x => [x.iface === 'tnc' ? x.tncCom : x.ptt !== 'vox' ? x.pttPort : '', x.iface === 'tnc' && x.ptt === 'cat' ? x.pttPort : ''].filter(Boolean);
    let port = null, which = ''; for (const p of mine) { const o = this.list.find(x => x.id !== c.id && portsOf(x).includes(p)); if (o) { port = o; which = p; break; } }
    const kissCfg = typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss' ? KTNC.cfg : null, kissP = kissCfg && mine.find(p => p === kissCfg.com || p === kissCfg.kissCatPort);
    if (same) return `⚠ ${esc(same.name)} already uses that sound card.`;
    if (port) return `⚠ ${esc(port.name)} already uses ${esc(which)}.`;
    if (kissP && c.id !== 'aprs') return `⚠ ${esc(kissP)} is ${esc(this.aprsName)}'s.`;
    if (c.id !== 'aprs' && c.iface !== 'tnc' && c.adevIn && aprs && aprs === c.adevIn && !kissCfg) return '⚠ That\'s ' + esc(this.aprsName) + '\'s sound card. APRS keeps its own.';
    return '';
  },
  collect(){
    const w = this.wiz, c = w.c, v = id => $(id) ? $(id).value.trim() : null;
    if (w.step === 1 && !w.aprs) c.functions = $$('[name=cwFn]').filter(x => x.checked).map(x => x.value);
    if (w.step === 3) { const f = $$('[name=cwIfc]').find(x => x.checked); if (f && f.value !== c.ifc) { c.ifc = f.value; w.found = null; w.tests = {}; } if (IFX[c.ifc]) c.iface = IFX[c.ifc].iface; }
    if (w.step === 4) {
      if (c.iface === 'tnc') { if ($('#cwTncCom')) c.tncCom = v('#cwTncCom'); if ($('#cwTncBaud')) c.tncBaud = v('#cwTncBaud'); if ($('#cwTune')) { const t = v('#cwTune'); if (t) { c.ptt = 'cat'; c.catProto = (PROFILE(c.radio) || {}).tune || 'thd75'; c.pttPort = t; } else { c.ptt = ''; c.pttPort = ''; } } else if (!(PROFILE(c.radio) || {}).tune) { c.ptt = ''; c.pttPort = ''; } c.adevIn = c.adevOut = ''; }
      else { if ($('#cwIn')) c.adevIn = v('#cwIn'); if ($('#cwOut')) c.adevOut = v('#cwOut'); if ($('#cwPtt')) c.ptt = v('#cwPtt'); if ($('#cwPort')) c.pttPort = v('#cwPort'); if ($('#cwCat')) c.catProto = v('#cwCat'); if ($('#cwCiv')) c.civ = (v('#cwCiv') || '').toUpperCase(); if ($('#cwCatBaud')) c.catBaud = v('#cwCatBaud'); }
      w.byHand = !!($('[data-cwbyhand]') && $('[data-cwbyhand]').open);
    }
    if (w.step === 6) {
      if ($('#cwTuner')) { const x = $('#cwTuner').value; if (x) c.tuner = x; else delete c.tuner; }
      if ($('#cwName')) c.name = v('#cwName') || '';
      if ($$('[data-cmode]').length) c.wlModes = $$('[data-cmode]').filter(x => x.checked).map(x => x.dataset.cmode);
      if ($('#cwFm')) { if ($('#cwFm').value) c.fmSystem = $('#cwFm').value; else delete c.fmSystem; }
      if ($('#cwKeep')) { if ($('#cwKeep').checked) c.varaKeep = true; else delete c.varaKeep; }
      if ($('#cwBaud')) c.baud = v('#cwBaud');
      if ($('#cwAprsFreq')) { c.aprsFreq = v('#cwAprsFreq').replace(',', '.'); c.aprsSsid = v('#cwAprsSsid'); c.aprsBeacon = $('#cwAprsBcn').checked; c.aprsDigi = v('#cwAprsDigi'); }
      if ($('#cwTxd')) { c.txDelay = v('#cwTxd'); c.txTail = v('#cwTxt'); }
      if ($('#cwHomeFn')) c.homeFn = v('#cwHomeFn');
      if ($('#cwHomeFreq')) c.homeFreq = v('#cwHomeFreq');
      if ($('#cwArBw')) { for (const [i, k] of [['#cwArBw', 'ardopBw'], ['#cwArDrive', 'ardopDrive'], ['#cwArExe', 'ardopExe']]) { if (v(i)) c[k] = v(i); else delete c[k]; } if (c.ardopDrive === '100') delete c.ardopDrive; }
      for (const k of ['fm', 'hf']) { if ($('#cwPort_' + k)) c[k + 'Port'] = v('#cwPort_' + k); if ($('#cwExe_' + k)) c[k + 'Exe'] = v('#cwExe_' + k); }
    }
    if (c.functions.slice().sort().join(',') !== w.fns0) delete c.kept;
    if (c.iface === 'tnc') c.wlModes = ['packet'];
    const wl = c.functions.includes('winlink') ? (c.wlModes || []) : [];
    c.modes = (c.functions.includes('packet') || c.functions.includes('aprs') || wl.includes('packet') ? ['packet'] : []).concat(wl.filter(m => m !== 'packet'));
    if (!(this.tunable(c) && c.functions.length > 1)) { delete c.homeFn; }
  },
  check(){
    const w = this.wiz, c = w.c, P = PROFILE(c.radio);
    if (w.step === 1 && !w.aprs && !c.functions.length) return 'Pick what this connection is for: APRS, Winlink or Packet.';
    if (w.step === 1 && !w.aprs && c.functions.includes('aprs') && c.functions.includes('packet')) return 'APRS and Packet each need the radio to stay on their own frequency, so pick one of them.';
    if (w.step === 2 && !P) return 'Pick the radio (or Other radio at the bottom).';
    if (w.step === 3) {
      if (!IFX[c.ifc] || !this.ifcList(P).includes(c.ifc)) return 'Pick how the radio connects.';
      if (c.functions.length > 1 && !this.canTune(P, c.ifc) && !c.kept) return 'This way CommsUnit can\'t tune the radio, so the connection carries one function. Pick an interface marked Can tune, or go back and pick one function.';
    }
    if (w.step === 4) {
      if (c.iface === 'tnc') { if (!c.tncCom) return 'Pick the TNC\'s COM port.'; }
      else { if (!c.adevIn) return 'Pick the sound card this radio receives from.'; if (['rts', 'dtr', 'cat'].includes(c.ptt) && !c.pttPort) return 'Pick the COM port for ' + (c.ptt === 'cat' ? 'CAT' : 'push to talk') + '.'; }
      const cl = this.clash(c); if (cl) return cl.replace(/^⚠ /, '').replace(/&#39;/g, "'").replace(/&amp;/g, '&');
      if (c.functions.length > 1 && !this.tunable(c) && !c.kept) return 'Without a way to tune the radio this connection carries one function. Go back and pick one, or choose a tuning port.';
    }
    if (w.step === 6) {
      const key = n => (n || '').trim().toLowerCase().replace(/\s+/g, ' ');
      if (!c.name.trim()) return 'Give the connection a name.';
      for (const [k, n] of [['txDelay', 'TX delay'], ['txTail', 'TX tail']]) if (c[k] && !(+c[k] >= 0 && +c[k] <= 2550)) return n + ' is in milliseconds, from 0 to 2550.';
      if ((!w.aprs && key(c.name) === key(this.aprsName)) || this.list.some(x => x.id !== c.id && key(x.name) === key(c.name))) return 'Another connection is already called ' + c.name.trim() + '.';
      if (c.ardopDrive && !(+c.ardopDrive >= 1 && +c.ardopDrive <= 100)) return 'ARDOP\'s drive level is from 1 to 100.';
      if (c.functions.includes('winlink') && !(c.wlModes || []).length) return 'Tick how Winlink goes out on this radio: packet, VARA FM, VARA HF or ARDOP.';
      if (!w.aprs && c.functions.includes('aprs')) {
        const f = +c.aprsFreq; if (!(f > 1 && f < 3000)) return 'Type the APRS frequency in MHz, for example 144.990.';
        if (ARAD.std && !this.aprsStd(c) && c.aprsOwn !== f.toFixed(3)) return f.toFixed(3) + ' isn\'t the standard APRS frequency here. Press Use the standard, or I want to pick my own.';
      }
      if (c.homeFreq && !(+c.homeFreq > 1 && +c.homeFreq < 3000)) return 'Type the home frequency in MHz, for example 145.050.';
    }
    return null;
  },
  // ---- 3.40: the APRS connection in the same editor. Its settings stay where they were (direwolf.conf, or the KISS TNC
  // settings); the editor starts from them, so nothing has to be set up again.
  aprsConn(){
    const kiss = typeof KTNC !== 'undefined' && KTNC.cfg && KTNC.cfg.type === 'kiss', t = CF.text || '', tag = getStudioTag(t);
    const c = {id:'aprs', name:this.aprsName, functions:['aprs'], modes:[], wlModes:[]};
    if (kiss) Object.assign(c, {iface:'tnc', tncCom:KTNC.cfg.com || '', tncBaud:String(KTNC.cfg.baud || 9600), ptt:KTNC.cfg.kissCatPort ? 'cat' : '', pttPort:KTNC.cfg.kissCatPort || '', catProto:'thd75'});
    else {
      const ty = $('#cPttType').value, map = {'':'vox', RTS:'rts', DTR:'dtr', cat:'cat', CM108:'cm108', custom:'custom'};
      Object.assign(c, {iface:'sound', adevIn:$('#cAdevIn').value.trim(), adevOut:$('#cAdevOut').value.trim() || $('#cAdevIn').value.trim(), ptt:map[ty] || 'vox', pttPort:$('#cPttPort').value.trim(), catProto:$('#cCatProto').value, catBaud:$('#cCatBaud').value, civ:$('#cCatCiv').value});
    }
    if (kiss) { c.txDelay = KTNC.cfg.kissTxDelay || ''; c.txTail = KTNC.cfg.kissTxTail || ''; }
    else { const ms = k => { const v = parseInt(getDirective(t, k) || '', 10); return v >= 0 ? String(v * 10) : ''; }; c.txDelay = ms('TXDELAY'); c.txTail = ms('TXTAIL'); }
    // radio and interface: as saved by the editor; else from the 3.x radio setup; else a guess
    const port = kiss ? (DEV.allPorts || DEV.ports).find(p => p.port === c.tncCom) : null;
    c.radio = PROFILE(this.aprsRadio) ? this.aprsRadio : tag && PROFILE(tag.radio) ? tag.radio : port && port.btName ? ((PROFILES.find(p => p.bt && p.bt.test(port.btName)) || {}).id || 'other') : 'other';
    const oldIfc = {usb:'usb', digirig:'digirig', 'digirig-cat':'digirig-cat', dra:'dra', aioc:'aioc', signalink:'signalink', scu17:'scu17', cm108:'cm108', serial:'serial', vox:'vox'};
    c.ifc = IFX[this.aprsIfc] && (IFX[this.aprsIfc].iface === 'tnc') === kiss ? this.aprsIfc : !kiss && tag && oldIfc[tag.conn] ? oldIfc[tag.conn]
      : kiss ? (port && port.bt ? (/mobilinkd/i.test(port.btName || '') ? 'mobilinkd-bt' : PROFILE(c.radio) && PROFILE(c.radio).bt ? 'tnc-bt' : 'tnc-other') : PROFILE(c.radio) && PROFILE(c.radio).ifaces.includes('tnc-usb') ? 'tnc-usb' : 'tnc-other')
      : this.guessIfc(c);
    if (!kiss && !c.adevIn && c.ptt === 'vox' && !tag && !PROFILE(this.aprsRadio)) { c.radio = ''; c.ifc = ''; }   // nothing set up yet: start from the radio
    return c;
  },
  // 3.76.0: take the APRS radio out. What isn't about the radio stays: callsign, beacon, digipeater and IGate settings, APRS-IS, and Winlink over the internet.
  async removeAprs(){
    if (!CF.loaded) await CF.load();
    const w = (typeof WLM !== 'undefined' && WLM.st) || {}, sh = w.aprsShare || {};
    if (sh.quiet && !sh.held) { toast('Winlink is using this radio now. Try again when the session is over.', true); return; }
    if (!await ASK.yes('Remove ' + this.aprsName + '? APRS stops, and APRS no longer goes out or comes in by radio.' + (sh.on || sh.vara ? ' Winlink can\'t borrow this radio any more.' : '')
      + '\n\nAPRS-IS, Winlink over the internet and your other connections keep working. Your callsign, beacon and digipeater settings are kept. To put a radio back, use Add a connection.')) return;
    try {
      await stopTnc();
      const r = await api('/api/connections', {action:'aprsRemoved', aprsName:'APRS radio', aprsRadio:'', aprsIfc:''}); this.aprsName = r.aprsName || 'APRS radio'; this.aprsRadio = this.aprsIfc = '';
      if (sh.on || sh.vara) await api('/api/winlink', {action:'settings', aprsShare:'0', aprsVara:'0'});
      KTNC.cfg = await api('/api/kisstnc', {tncType:'direwolf', kissCom:'', kissCatPort:''});
      let t = CF.text; for (const k of ['ADEVICE', 'PTT']) for (let i = 0; i < 20 && getDirective(t, k) != null; i++) t = setDirective(t, k, '');
      t = setCatTag(t, null).split('\n').filter(l => !/^# (?:CommsUnit|Dire Wolf Studio) radio setup:/.test(l)).join('\n');
      if (t !== CF.text) { CF.text = t; $('#cfText').value = t; await CF.saveFile(); cfToForm(); }
    } catch(e){ toast(e.message, true); return; }
    CFM.byHand = false; ['APRS', 'TNC', 'Radio and interface', 'Sound card', 'Push to talk'].forEach(k => CFM.opened.delete(k));
    KTNC.show(); $$('[name=tncType]').forEach(r => r.checked = false); KTNC.vis();
    if (typeof WLM !== 'undefined') await WLM.status(); CFM.roll(); this.render(); toast('Radio removed.');
  },
  openAprs(){
    if (!CF.loaded) { toast('Configuration is still loading direwolf.conf. Try again in a moment.', true); return; }
    const c = this.aprsConn();
    this.wiz = {step:2, aprs:true, c, orig:JSON.parse(JSON.stringify(c)), editing:true, tests:{}, found:null, rq:'', fns0:'aprs', ifc0:c.ifc, radio0:c.radio, start:JSON.parse(JSON.stringify(c))};
    $('#connWiz').hidden = false; this.wizRender(); $('#connWiz').scrollIntoView({block:'nearest'});
  },
  async saveAprs(){
    const c = this.wiz.c, o = this.wiz.orig || {}, nm = c.name.trim();
    try {
      if (nm !== this.aprsName) { const r = await api('/api/connections', {aprsName:nm}); this.aprsName = r.aprsName; }
      await api('/api/connections', {aprsRadio:c.radio, aprsIfc:c.ifc}); this.aprsRadio = c.radio; this.aprsIfc = c.ifc;
    } catch(e){ toast(e.message, true); return; }
    const pick = v => { const r = $$('[name=tncType]').find(x => x.value === v); if (r && !r.checked) { r.checked = true; r.dispatchEvent(new Event('change', {bubbles:true})); } };
    const setv = (sel, v) => { const el = $(sel); if (!el) return; if (el.tagName === 'SELECT' && v && ![...el.options].some(x => x.value === v)) el.add(new Option(v, v)); el.value = v || ''; };
    if (c.iface === 'tnc') {
      pick('kiss');
      $('#kissCom').dataset.value = c.tncCom; $('#kissCatPort').dataset.value = c.ptt === 'cat' ? c.pttPort : ''; KTNC.fillPorts();
      setv('#kissCom', c.tncCom); setv('#kissBaud', c.tncBaud || '9600'); setv('#kissCatPort', c.ptt === 'cat' ? c.pttPort : '');
      $('#kissTxDelay').value = c.txDelay || ''; $('#kissTxTail').value = c.txTail || '';
      await KTNC.save();
    } else {
      setv('#cAdevIn', c.adevIn); setv('#cAdevOut', c.adevOut || c.adevIn);
      if (c.ptt !== 'custom') {
        setv('#cPttType', {rts:'RTS', dtr:'DTR', cat:'cat', vox:'', cm108:'CM108'}[c.ptt] || ''); setv('#cPttPort', ['rts', 'dtr', 'cat'].includes(c.ptt) ? c.pttPort : '');
        if (c.ptt === 'cat') { setv('#cCatProto', c.catProto || 'icom'); setv('#cCatBaud', c.catProto === 'anytone' ? '115200' : (c.catBaud || '19200')); if (c.civ) setv('#cCatCiv', c.civ.toUpperCase()); }
        if (c.ptt === 'cm108' && (o.ptt !== 'cm108' || o.adevIn !== c.adevIn)) $('#cPttHid').value = '';   // a different adapter: Dire Wolf finds its pin
      }
      pttVis(); formToText();
      for (const [k, d] of [['txDelay', 'TXDELAY'], ['txTail', 'TXTAIL']]) if ((c[k] || '') !== (o[k] || '')) CF.text = setDirective(CF.text, d, c[k] === '' || c[k] == null ? '' : String(Math.round(+c[k] / 10)));
      CF.text = setStudioTag(CF.text, c.radio, c.ifc); $('#cfText').value = CF.text;
      const wasKiss = o.iface === 'tnc';
      await CF.saveFile();
      pick('direwolf'); if (wasKiss) await KTNC.save();
      try { cfToForm(); } catch(e){ QUIET(e); }
    }
    this.close(); CFM.roll(); this.render(); toast('Saved ' + this.aprsName + '.');
  },
  async save(){
    const c = this.wiz.c, i = this.list.findIndex(x => x.id === c.id); c.wlModes = c.functions.includes('winlink') ? c.wlModes : []; delete c.tunable;
    const list = this.list.slice(); if (i >= 0) list[i] = c; else list.push(c);
    await this.commit(list); this.close(); toast(i >= 0 ? 'Saved ' + (c.name || 'the connection') : 'Added ' + (c.name || 'the connection'));
  },
  async commit(list){
    try { const r = await api('/api/connections', {list}); this.list = r.list || []; this.status = r.status || {}; this.aprsName = r.aprsName || this.aprsName; this.dw = r.dw || {}; this.ports = r.ports || {}; } catch(e){ toast(e.message, true); return false; }
    // packet radios: Dire Wolf channels at the end of direwolf.conf
    if (CF.loaded) { const before = CF.text; CF.text = this.dwBlock(CF.text, this.list); if (CF.text !== before) { try { $('#cfText').value = CF.text; } catch(e){ QUIET(e); } await CF.saveFile(); } }
    this.render();
  },
  dwBlock(text, list){
    const B = '# CommsUnit data connections begin (managed on Configuration > Radios and feeds; edit there, not here)', E = '# CommsUnit data connections end';
    let L = text.split(/\r?\n/); const a = L.indexOf(B), b = L.indexOf(E);
    if (a >= 0 && b > a) L.splice(a, b - a + 1);
    while (L.length && L[L.length - 1].trim() === '') L.pop();
    const pk = [];   // 3.33: each packet connection runs its own Dire Wolf; the old section comes out of the file
    if (pk.length) {
      const call = (getDirective(text, 'MYCALL') || 'N0CALL').trim();
      L.push('', B);
      pk.forEach((c, n) => {
        const dev = n + 1, ch = dev * 2;
        L.push('# CommsUnit data connection: ' + (c.name || c.id), 'ADEVICE' + dev + ' ' + quoteDev(c.adevIn) + (c.adevOut && c.adevOut !== c.adevIn ? ' ' + quoteDev(c.adevOut) : ''),
               'CHANNEL ' + ch, 'MYCALL ' + call, 'MODEM ' + (c.baud || 1200), '# push to talk: CommsUnit keys this radio (shared with VARA)', '');
      });
      L.push(E);
    }
    return L.join('\n') + '\n';
  }
};
document.addEventListener('click', async e => {
  const t = e.target.closest('[data-aprstnc],[data-isopen],[data-isrm],[data-cfor],[data-cwnext],[data-cwback],[data-cwcancel],[data-cwsave],[data-cedit],[data-cdel],[data-ccall],[data-cdisc],[data-cvara],[data-cwopen],[data-cwcheck],[data-cwardop],[data-cwradio],[data-cwfind],[data-cwtest],[data-cwtone],[data-cwstd],[data-cwown],[data-ctone],[data-cwheard]');
  if (!t || !t.closest('#connPanel')) return;
  const W = CONN.wiz;
  if (t.dataset.aprstnc) { const r = $$('[name=tncType]').find(x => x.value === t.dataset.aprstnc); if (r) { r.checked = true; r.dispatchEvent(new Event('change', {bubbles:true})); } CONN.close(); CFM.openSection(t.dataset.aprstnc === 'kiss' ? 'TNC' : 'Radio and interface'); return; }
  if (t.hasAttribute('data-isopen')) { CFM.openSection('Internet (APRS-IS)'); return; }
  if (t.hasAttribute('data-isrm')) { await CONN.isRemove(); return; }
  if (t.dataset.cfor) { W.aprsPick = t.dataset.cfor === 'aprs'; CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwcancel')) { CONN.close(); return; }
  if (t.hasAttribute('data-cwback')) { CONN.collect(); W.step--; CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwnext')) { CONN.collect(); const err = CONN.check(); if (err) { toast(err, true); return; } if (!devLoaded) await loadDevices(); W.step++; CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwsave')) { CONN.collect(); const err = CONN.check(); if (err) { toast(err, true); return; } if (W.aprs) await CONN.saveAprs(); else await CONN.save(); return; }
  if (t.dataset.cwradio) { CONN.collect(); const P = PROFILE(t.dataset.cwradio); W.c.radio = t.dataset.cwradio; if (!P.ifaces.includes(W.c.ifc)) { W.c.ifc = P.rec; W.c.iface = IFX[P.rec].iface; } W.found = null; W.tests = {}; if (!W.editing) { W.c.name = ''; W.c.wlModes = []; } W.step = 3; CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwfind')) { CONN.collect(); await loadDevices(); W.found = CONN.find(W.c, PROFILE(W.c.radio), IFX[W.c.ifc]); CONN.applyFind(W.c, PROFILE(W.c.radio), IFX[W.c.ifc], W.found, true); CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwtone')) { CONN.toneToggle(); return; }
  if (t.hasAttribute('data-cwstd') || t.hasAttribute('data-cwown')) { CONN.collect(); if (t.hasAttribute('data-cwstd')) { W.c.aprsFreq = ARAD.std; delete W.c.aprsOwn; } else W.c.aprsOwn = (+W.c.aprsFreq).toFixed(3); CONN.wizRender(); $('#cwAprsFreq').focus({preventScroll:true}); return; }
  if (t.dataset.ctone) { if (!devLoaded) await loadDevices(); if (t.dataset.ctone === 'aprs') CONN.openAprs(); else CONN.open(CONN.list.find(c => c.id === t.dataset.ctone)); if (CONN.wiz) { CONN.wiz.step = 5; CONN.wizRender(); const el = $('#cwTone'); if (el) el.scrollIntoView({block:'center'}); } return; }
  if (t.dataset.cwtest) { CONN.collect(); await CONN.runTest(t.dataset.cwtest); return; }
  if (t.dataset.cwheard) { const r = W.tests.ptt; if (r) { r.heard = t.dataset.cwheard === '1'; if (!r.heard) { r.ok = false; r.detail = 'The radio didn\'t transmit.'; } } CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwardop')) { CONN.collect(); t.disabled = true; t.textContent = 'Downloading…'; try { await api('/api/connections', {action:'getArdopcf'}); toast('ardopcf is ready.'); } catch(err){ toast(err.message, true); } await CONN.load(); CONN.wizRender(); return; }
  if (t.hasAttribute('data-cwcheck')) { CONN.collect(); await api('/api/connections', {action:'reload'}).catch(QUIET); await CONN.load(); CONN.wizRender(); return; }
  if (t.dataset.cwopen) { CONN.collect(); const st = CONN.status[W.c.id + ':' + t.dataset.cwopen] || {}, exe = st.exe || W.c[t.dataset.cwopen + 'Exe'] || CONN.vara[t.dataset.cwopen]; if (exe) openThing(exe); return; }
  if (t.dataset.cedit) { if (!devLoaded) await loadDevices(); CONN.open(CONN.list.find(c => c.id === t.dataset.cedit)); return; }
  if (t.dataset.cdel) { const c = CONN.list.find(x => x.id === t.dataset.cdel); if (!c || !await ASK.yes('Remove ' + (c.name || 'this radio') + '? Its modems stop and its packet channel comes out of ' + (CF.file || 'direwolf.conf') + '.')) return; await CONN.commit(CONN.list.filter(x => x.id !== c.id)); return; }
  if (t.dataset.cvara) { const [id, k] = t.dataset.cvara.split(':'), c = CONN.list.find(x => x.id === id), st = CONN.status[id + ':' + k] || {}, exe = st.exe || (c && c[k + 'Exe']) || CONN.vara[k]; if (exe) openThing(exe); return; }
  if (t.dataset.ccall) { const [id] = t.dataset.ccall.split(':'), to = ($('#connTo_' + id) || {}).value || ''; if (!to.trim()) { toast('Type the callsign to call.', true); return; } try { await api('/api/connections', {action:'connect', key:t.dataset.ccall, to:to.trim()}); } catch(err){ toast(err.message, true); } return; }
  if (t.dataset.cdisc) { try { await api('/api/connections', {action:'disconnect', key:t.dataset.cdisc}); } catch(err){ toast(err.message, true); } return; }
});
document.addEventListener('change', e => { if (!CONN.wiz) return; if (e.target.id === 'cwTncCom') { const was = CONN.wiz.c.tncCom; CONN.collect(); CONN.kissPicked(was); CONN.wizRender(); return; } if (e.target.id === 'cwPtt' || e.target.id === 'cwCat' || e.target.name === 'cwIfc' || e.target.name === 'cwFn' || e.target.id === 'cwTune' || e.target.dataset.cmode) { CONN.collect(); CONN.wizRender(); } });
document.addEventListener('input', e => { if (e.target.id === 'cwAprsFreq' && CONN.wiz) { CONN.wiz.c.aprsFreq = e.target.value.trim().replace(',', '.'); $('#cwAprsWarn').innerHTML = CONN.aprsWarn(CONN.wiz.c); } });
document.addEventListener('input', e => { if (e.target.id === 'cwLevel' && CONN.wiz) CONN.toneLevel(+e.target.value); });
document.addEventListener('change', e => { if (CONN.wiz && (e.target.id === 'cwPttOk' || e.target.hasAttribute('data-cwtxok'))) { CONN.wiz.pttOk = e.target.checked; $$('#cwPttOk,[data-cwtxok]').forEach(x => x.checked = e.target.checked); } });
document.addEventListener('input', e => { if (e.target.id === 'cwRq' && CONN.wiz) { CONN.wiz.rq = e.target.value; const at = e.target.selectionStart; CONN.wizRender(); const q = $('#cwRq'); if (q) { q.focus(); q.setSelectionRange(at, at); } } });
$('#connPanel').addEventListener('change', e => {
  const k = e.target.closest('[data-iskm]'); if (!k) return;
  const sel = $('#mapIsKm'); if (![...sel.options].some(o => o.value === k.value)) return;
  sel.value = k.value; sel.dispatchEvent(new Event('change'));
});
$('#connAdd').onchange = async () => {
  const v = $('#connAdd').value; $('#connAdd').value = '';
  if (v === 'shares') { SHR.want = true; $('#navShares').hidden = false; go('shares'); return; }
  if (v === 'sdr' || v === 'adsb') { CFM.show('radio'); CFM.openSection(v === 'sdr' ? 'SDR receivers' : 'Aircraft (ADS-B)'); return; }
  if (v === 'aprssdr') { CFM.show('radio'); CFM.openSection('APRS from an SDR'); SDRUI.load(); return; }
  if (v === 'ais') { CFM.show('radio'); CFM.openSection('Ships (AIS)'); return; }
  if (v === 'drones' || v === 'dronesusb') { CFM.show('radio'); CFM.openSection('Drones (Remote ID)'); DRONES.add(v === 'drones' ? 'list' : 'usb'); return; }
  if (v === 'wx') { go('weather'); return; }
  if (v === 'gps') { GPSF.add(); return; }
  if (v === 'gpspi') { GPSF.addPi(); return; }
  if (v === 'data') { if (!devLoaded) await loadDevices(); CONN.open(null); return; }
  if (v === 'aprs') { CFM.opened.add('APRS'); CFM.roll(); if (!devLoaded) await loadDevices(); CONN.render(); CONN.openAprs(); return; }
  if (v === 'isrx') { await CONN.isAdd(false); return; }
  if (v === 'internet') { if (!hamCall(MY.call)) { toast('Sending to APRS-IS needs an amateur callsign. Set it in Configuration, Station.', true); return; } await CONN.isAdd(true); return; }
  if (v === 'link') { LINK.want = true; CFM.show('link'); CONN.render(); $('#lkOn').scrollIntoView({block:'center', behavior:'smooth'}); if (!$('#lkOn').checked) { $('#lkOn').checked = true; toast('Give this station a name, then Save to turn linking on.'); } return; }
};
$('#connPanel').addEventListener('click', async e => {
  const fr = e.target.closest('[data-fresh]'); if (fr) {
    const k = fr.dataset.key, what = fr.dataset.fresh;
    if (what === 'gps') { GPSF.add(k); return; } if (what === 'drone') { CFM.show('radio'); CFM.openSection('Drones (Remote ID)'); DRONES.add('usb'); return; }
    if (what === 'radio') { if (!devLoaded) await loadDevices(); CONN.open(null); return; }
    try { const r = await api('/api/connections', {action:'freshOk', key:k}); CONN.fresh = r.fresh || []; } catch(x){ toast(x.message, true); } CONN.render(); return;
  }
  const gu = e.target.closest('[data-gpsuse]'); if (gu) { if (await GPSF.set({com:gu.dataset.gpsuse, baud:String(GPSF.d.cfg.baud || 0)})) toast('The GPS is on ' + gu.dataset.gpsuse + ' now.'); return; }
  if (e.target.id === 'portSave') { try { const r = await api('/api/connections', {stdPorts:$('#stdPorts').value, privPortBase:$('#privBase').value.trim()}); CONN.ports = r.ports || {}; CONN.dw = r.dw || {}; toast('Ports saved.'); } catch(x){ toast(x.message, true); } CONN.render(); return; }
  const top = e.target.closest('#connList .cc-top, #feedList .cc-top'); if (top) { const card = top.closest('.conn-card'), id = card.dataset.conn; if (id) { CONN.cardOpen[id] = card.classList.contains('rolled'); CONN.render(); const b = $$('#connPanel .cc-roll').find(x => x.dataset.ccroll === id); if (b) b.focus(); return; } }
  const f = e.target.closest('[data-cfilt]'); if (f) { CONN.filt = f.dataset.cfilt; CONN.render(); return; }
  const rm = e.target.closest('[data-feedrm]'); if (rm) { AIRSRC.remove(rm.dataset.feedrm); return; }
  const g = e.target.closest('[data-feedgo]'); if (g) { const [where, what] = g.dataset.feedgo.split(':'); if (where === 'page') go(what); else { CFM.show(where); CFM.openSection(what); } return; }
  if (e.target.closest('[data-cnotice]')) { try { await api('/api/connections', {action:'dismiss'}); } catch(x){ QUIET(x); } CONN.notice = ''; CONN.render(); }
});
// Internet sending lives with the connections.
try { $('#connPanel').after($('#isTxPanel')); } catch(e){ QUIET(e); }

/* ================================================ DIGIPEATER AND IGATE (run by CommsUnit) */
const DG = {
  d:null,
  async load(){ try { this.d = await api('/api/digi'); } catch(e){ return; } this.render(); },
  dwDigi(){ const dg = getAll(CF.text || '', 'DIGIPEAT'); return !dg.length ? '' : (dg.length === 1 && dg[0] === DIGI_FILL) ? 'fill' : (dg.length === 1 && dg[0] === DIGI_WIDE) ? 'wide' : 'custom'; },
  render(full){
    const d = this.d; if (!d || !$('#digiPanel')) return;
    const dwd = this.dwDigi(), dwi = !!getDirective(CF.text || '', 'IGSERVER');
    if (!document.activeElement || !document.activeElement.closest('#digiPanel,#igPanel') || full) {
      $('#dgMode').value = d.digiMode || (dwd === 'fill' || dwd === 'wide' ? dwd : ''); $('#dgAlias').value = d.digiAliases || '';
      $('#igOn').checked = d.igOn || (!d.igOn && dwi); $('#igTx').checked = d.igTx || (!d.igOn && !!getDirective(CF.text || '', 'IGTXVIA')); $('#igPath').value = d.igTxPath || 'WIDE1-1';
      if (!$('#igPass').value) $('#igPass').value = (!d.hasPass && dwi) ? ($('#cIgPass').value || '') : '';
      $('#igPass').placeholder = d.hasPass ? 'Saved (type to change)' : '12345';
    }
    $('#dgMove').hidden = !dwd; $('#dgMove').textContent = dwd === 'custom' ? 'Dire Wolf has its own digipeater rules in direwolf.conf. Saving here turns them off and lets CommsUnit digipeat instead.' : 'Dire Wolf is digipeating now (direwolf.conf). Save to move it to CommsUnit: Dire Wolf\'s digipeater is turned off so nothing is repeated twice.';
    $('#igMove').hidden = !dwi; $('#igMove').textContent = 'Dire Wolf is running the IGate now (direwolf.conf). Save to move it to CommsUnit: Dire Wolf\'s IGate is turned off and CommsUnit gates through its own APRS-IS connection.';
    $('#dgSt').textContent = d.digiDetail ? d.digiDetail : d.digiMode ? 'Repeating' + (d.digiCount ? ': ' + d.digiCount + ' packets, last ' + fmtTime(d.digiLast) : '. Nothing repeated yet.') : '';
    $('#igSt').textContent = d.igDetail ? d.igDetail : d.igOn ? (d.isVerified ? 'Gating through ' + d.isServer + ': ' + d.igUp + ' up' + (d.igTx ? ', ' + d.igDown + ' messages down' : '') : 'APRS-IS: ' + (d.isState || 'off') + (d.isState === 'connected' ? ' (passcode not accepted)' : '')) : '';
  },
  async moveOff(digi, ig){
    // turn Dire Wolf's own digipeater/IGate off in direwolf.conf, through the old fields, and save the file
    if (!CF.loaded) return;
    let changed = false;
    if (digi && this.dwDigi()) { $('#cDigi').value = ''; $('#cDigi').dispatchEvent(new Event('change', {bubbles:true})); changed = true; }
    if (ig && getDirective(CF.text, 'IGSERVER')) { $('#cIGSERVER').value = ''; $('#cIGSERVER').dispatchEvent(new Event('change', {bubbles:true})); $('#cIgTx').checked = false; $('#cIgTx').dispatchEvent(new Event('change', {bubbles:true}));
      let t = CF.text; t = setDirective(t, 'IGSERVER', ''); t = setDirective(t, 'IGLOGIN', ''); t = setDirective(t, 'IGTXVIA', ''); CF.text = t; changed = true; }
    if (changed) { try { $('#cfText').value = CF.text; } catch(e){ QUIET(e); } cfDirty(); await CF.saveFile(); }
  }
};
$('#dgSave').onclick = async () => {
  const mode = $('#dgMode').value;
  try { DG.d = await api('/api/digi', {digiMode:mode, digiAliases:$('#dgAlias').value.trim().toUpperCase()}); } catch(e){ toast(e.message, true); return; }
  if (mode) await DG.moveOff(true, false);
  DG.render(true); toast(mode ? 'CommsUnit is digipeating.' : 'Digipeater off.');
};
$('#igSave').onclick = async () => {
  const on = $('#igOn').checked, pass = $('#igPass').value.trim();
  if (on && !pass && !(DG.d && DG.d.hasPass)) { toast('Enter your APRS-IS passcode (Generate works it out from your callsign).', true); return; }
  const body = {igOn:on ? 'true' : 'false', igTx:$('#igTx').checked ? 'true' : 'false', igTxPath:$('#igPath').value.trim().toUpperCase() || 'WIDE1-1'};
  if (pass) body.pass = pass;
  try { DG.d = await api('/api/digi', body); } catch(e){ toast(e.message, true); return; }
  if (on) await DG.moveOff(false, true);
  $('#igPass').value = ''; DG.render(true); toast(on ? 'CommsUnit is gating to APRS-IS.' : 'IGate off.');
  setTimeout(() => DG.load(), 4000);
};
$('#igGen').onclick = () => { const c = ($('#cMYCALL').value || TNC.mycall || '').trim(); if (!c) { toast('Set your callsign under Basics first.', true); return; } $('#igPass').value = passcode(c); };

// Configuration: open or roll up a set-up section by its title; Add opens a section that isn't set up.
document.addEventListener('click', e => {
  const h = e.target.closest('#cfForm .panel > h2.cfg-tog'); if (!h || e.target.closest('.act, button, input, select, label, a')) return;
  const p = h.parentElement, k = CFM.key(p), r = CFM.rollFor(k);
  if (r.set) { if (CFM.opened.has(k)) CFM.opened.delete(k); else CFM.opened.add(k); }
  else if (r.opt) { if (CFM.closed.has(k)) CFM.closed.delete(k); else CFM.closed.add(k); }   // being added: the caret only rolls it up; Remove takes it away
  else { if (CFM.closed.has(k)) CFM.closed.delete(k); else CFM.closed.add(k); }
  CFM.roll();
});
document.addEventListener('click', e => { const b = e.target.closest('[data-cfgo]'); if (b) CFM.openSection(b.dataset.cfgo); });
document.addEventListener('click', e => { const b = e.target.closest('[data-cfgcancel]'); if (!b) return; e.preventDefault(); const k = b.dataset.cfgcancel, air = Object.keys(AIRSRC.K).find(x => AIRSRC.K[x].panel === k);
  if (air && b.dataset.on) { AIRSRC.remove(air); return; }   // 3.76.0: a feed in use is really removed, not only hidden
  CFM.opened.delete(k); CFM.closed.delete(k); CFM.roll(); });
document.addEventListener('change', e => {
  if (e.target.name === 'tncType') { const k = 'TNC'; CFM.opened.add(k); ['Radio and interface', 'Sound card', 'Push to talk'].forEach(x => CFM.opened.add(x)); CFM.roll(); }
});
setInterval(() => { try { if (CFM.ready && $('section[data-page="setup"]').classList.contains('on')) CFM.roll(); } catch(e){ QUIET(e); } }, 2000);

/* ================================================ COMMSUNIT LINKS */
/* ---- what linked CommsUnits hear by radio: one shared picture, each item labeled with the stations that heard it */
const MESH = {
  onLine(line, ts, via, src, vid){
    const ap = aprsParse(line); if (!ap) return;
    if (ap.info && ap.info[0] === ':' && ap.info[10] === ':') {   // an APRS message heard at a linked station, or from APRS-IS through the host
      try { MSG.onPacket({info:ap.info, src:ap.src, ts:ts || Date.now(), dir:'rx', viaIs:src === 'is', route:{vid:vid || '', kind:src === 'is' ? 'is' : 'rf', name:via || ''}}); } catch(e){ console.error(e); }
      try { LMSG.add(ap, line, ts, via, src); } catch(e){ console.error(e); }
      return;
    }
    if (src === 'is') MAP.feed(ap, 'is', {ts:ts || Date.now(), isVia:via || '?'});   // APRS-IS through the mesh's gateway
    else MAP.feed(ap, 'rf', {ts:ts || Date.now(), via:via || '?'});
  },
  async loadRecent(){ try { const r = await api('/api/links?recent=1'); (r.items || []).forEach(it => this.onLine(it.line, it.ts, it.via, it.src, it.vid)); TOAPRS.onList({objs:r.objs}); } catch(e){ QUIET(e); } },
  ago(ms){ const s = Math.round(ms / 1000); return s < 60 ? 'just now' : s < 3600 ? Math.round(s / 60) + ' min ago' : Math.round(s / 3600) + ' h ago'; },
  render(d){
    const el = $('#lkMesh'); if (!el) return;
    const st = (d && d.stations) || [];
    NC.show(d); GW.show(d); HOSTCHIP.show(d);
    if (!d || !d.on || !st.length) { el.innerHTML = d && d.on ? NC.panel(d) : ''; return; }
    const row = x => {
      if (x.signedOff > 0) return `<tr class="muted"><td><b>${esc(x.name || x.call || 'CommsUnit')}</b><div class="hint">${esc(x.call || '')}${x.ver ? ' · ' + esc(x.ver) : ''}</div></td><td colspan="4">Signed off at ${LINK.hm(x.signedOff)} by ${esc(x.call || 'its operator')}. Forms and chat to it wait until it rejoins.</td></tr>`;
      const reach = x.reach == null ? '<span class="bad">Not reachable</span>' : x.reach === 1 ? 'Direct' : 'Via ' + esc(x.via || 'another station') + ' · ' + x.reach + ' hops';
      const fresh = x.age < 90000;
      const net = x.internet ? 'Internet' + (x.latency != null ? ' ' + x.latency + ' ms' : '') : 'No internet';
      const what = [x.tnc ? (x.tncType || 'TNC') + ' running' : 'APRS stopped', x.radios ? x.radios + ' data radio' + (x.radios === 1 ? '' : 's') : '', x.aircraft ? 'aircraft' : '', x.ships ? 'ships' : '', x.wx ? 'weather station' : ''].filter(Boolean).join(' · ');
      const gwTag = (d.hostChosen && d.hostChosen.id === x.id && !d.hostChosen.ok ? ' <span class="chip bad">host checks failing</span>' : '') + (d.nc && d.nc.id === x.id ? ' <span class="chip" style="border-color:#F0B03C;color:#F0B03C">Control Station</span>' : '') + (d.backup && d.backup.id === x.id ? ' <span class="chip">Backup Control Station</span>' : '') + (d.gateway && d.gateway.id === x.id ? ' <span class="chip">Services host</span>' : '');
      return `<tr><td><b>${esc(x.name || x.call || 'CommsUnit')}</b>${gwTag}<div class="hint">${esc(x.call || '')}${x.ver ? ' · ' + esc(x.ver) : ''}</div></td><td>${reach}</td><td>${fresh ? '<span class="ok">●</span> ' : '○ '}${this.ago(x.age)}</td><td>${net}</td><td>${esc(what)}</td></tr>`;
    };
    el.innerHTML = `<h3 style="margin:16px 0 6px;font-size:14px">Linked stations <span class="hint" style="font-weight:400">every CommsUnit in this mesh, including ones reached through another</span></h3>
      <div class="tablewrap"><table class="tbl small"><thead><tr><th>Station</th><th>Path</th><th>Status</th><th>Internet</th><th>Running</th></tr></thead><tbody>${st.map(row).join('')}</tbody></table></div>
      <div class="row" style="margin-top:8px;gap:10px;align-items:center;flex-wrap:wrap"><button class="btn sm" type="button" id="lkSignOff" title="For an operator leaving for somewhere off the network">Sign off…</button><span class="hint">Leaving for somewhere off the network? Sign off hands on this station's roles and tells the others.</span></div>
      <p class="hint" style="margin:6px 0 0">This station: ${d.latency != null ? 'internet ' + d.latency + ' ms' : 'no internet'}. Stations share their status every 30 seconds; what they hear by radio shows on your map, labeled with who heard it.</p>
      ${NC.panel(d)}${GW.panel(d)}`;
  }
};
// 3.80.0: the objects linked CommsUnits send, on this map too, and on every card what goes out to APRS and which unit sends it.
const TOAPRS = {
  items:[], maps:[], at:0,
  onList(ev){
    if (DEMO.playing) return;
    (ev.objs || []).forEach(o => {
      if (/^c:/.test(o.v)) return;   // on a second radio: it comes with that radio's own map
      const e = MAP.ents['obj:' + o.n], near = (a, b) => Math.abs(a - b) < 2e-4;
      if (OBJ.byName(o.n) || (e && !e.dead && near(e.lat, +o.la) && near(e.lon, +o.lo) && (e.comment || '').trim() === (o.co || '').trim())) return;   // already here
      OREQ.onPub({name:o.n, lat:o.la, lon:o.lo, sym:o.sy, comment:o.co, pts:+o.at, src:o.f, open:true, by:o.from});
    });
    (ev.gone || []).forEach(o => { const e = MAP.ents['obj:' + o.n]; if (e && !e.dead && e.by === o.f && !OBJ.byName(o.n)) MAP.killed(o.n); });
  },
  async load(){ try { const r = await api('/api/links?aprs=1'); this.items = r.items || []; this.maps = r.maps || []; this.at = performance.now(); } catch(e){ QUIET(e); } },
  // the card is up: look what's true now, and draw it again if that changes the line
  async open(key){ const was = this.row(MAP.ents[key] || {}); await this.load(); const e = MAP.ents[key], m = MAP.marks[key]; if (e && m && m.isPopupOpen() && this.row(e) !== was) m.setPopupContent(MAP.popup(e)); },
  who(o){ return o.me ? 'this station' : '<b>' + esc(o.from || 'a linked station') + '</b>'; },
  say(o, name){
    const how = /^c:/.test(o.v) ? 'by radio' : {is:'to APRS-IS', both:'by radio and to APRS-IS'}[o.v] || 'by radio';
    return (name ? 'As <b>' + esc(o.n) + '</b>, sent by ' : 'Sent by ') + this.who(o) + (o.f ? ' as ' + esc(o.f) : '') + ', ' + how + (+o.e ? ', every ' + o.e + ' min' : ', only when saved')
      + ` <span class="pp-u">${+o.sent ? 'last sent ' + fmtTime(+o.sent) : 'not sent yet'}</span>` + this.back(o);
  },
  // 3.84.0: which stations' radios sent it, and who was heard repeating it. Nothing heard isn't proof that nobody did.
  back(o){
    if (!(o.outs || []).length || o.v === 'is') return '';
    const r = o.reps || [], by = r.filter(x => x[0] !== '='), at = r.filter(x => x[0] === '=').map(x => x.slice(1)), t = fmtTime(+o.repAt);
    return `<br>Sent from: ${o.outs.map(esc).join(', ')}<br>${by.length ? 'Repeated by: ' + by.map(esc).join(', ') + ' <span class="pp-u">' + t + '</span>' : at.length ? 'Heard at: ' + at.map(esc).join(', ') + ' <span class="pp-u">' + t + '</span>, not repeated yet' : 'Repeated by: not heard back yet'}`;
  },
  onHeard(name){ const k = 'obj:' + name, m = MAP.marks && MAP.marks[k]; if (m && m.isPopupOpen()) this.open(k); },
  // what goes in the "To APRS" row; '' for no row. own: this station's own words for an aircraft or a ship it's set to send
  row(e, own){
    if (e.ac || e.ship) { const id = e.ship ? 'S:' + e.mmsi : e.hex; return [own || ''].concat(this.items.filter(o => o.h === id && !o.me).map(o => this.say(o, true))).filter(Boolean).join('<br>'); }
    if (!e.obj || e.dead) return '';
    const l = this.items.filter(o => !o.h && o.n === e.label);
    return l.length ? l.map(o => this.say(o)).join('<br>') : this.maps.includes(e.label) ? 'No, on the linked maps only' : '';
  }
};
/* ---- APRS-IS gateway: one linked CommsUnit takes in APRS-IS and shares it; chosen automatically */
/* ---- The Control Station: one linked CommsUnit coordinates; any can claim it, it changes hands by request and release */
/* ---- objects through the Control Station: requests from this station, approvals on the Control Station, the official objects */
const OREQ = {
  st:null, marks:{},
  async load(){ try { this.st = await api('/api/objects?nc=1'); } catch(e){ return; } this.render(); (this.st.official || []).forEach(p => this.onPub(p, true)); },
  onEvent(ev){
    if (ev.new) toast(ev.from + ' asks to publish ' + ev.name + '. Approve or deny it on the map.');
    if (ev.decided === 'approved') toast((ev.auto ? 'Published ' : 'The Control Station approved ') + ev.name + '.');
    if (ev.decided === 'denied') toast('The Control Station denied ' + ev.name + (ev.note ? ': ' + ev.note : '') + '. Change it and send it again.', true);
    this.load();
  },
  // the official version on every map, as an object labeled with the Control Station
  onPub(p, quiet){
    if (!p || !p.name || p.lat == null) return;
    const lat = +p.lat, lon = +p.lon, la = Math.abs(lat), lo = Math.abs(lon), d2 = (n, w) => String(Math.floor(n)).padStart(w, '0'), mm = n => ((n % 1) * 60).toFixed(2).padStart(5, '0');
    const pos = d2(la, 2) + mm(la) + (lat < 0 ? 'S' : 'N') + (p.sym || '/r')[0] + d2(lo, 3) + mm(lo) + (lon < 0 ? 'W' : 'E') + (p.sym || '/r')[1];
    const t = new Date(+p.pts || Date.now()), ts = String(t.getUTCDate()).padStart(2, '0') + String(t.getUTCHours()).padStart(2, '0') + String(t.getUTCMinutes()).padStart(2, '0') + 'z';
    const line = (p.src || 'NETCTL') + '>APDW18:;' + String(p.name).padEnd(9).slice(0, 9) + (p.kill ? '_' : '*') + ts + pos + (p.comment || '');
    const ap = aprsParse(line); if (!ap) return;
    MAP.feed(ap, 'rf', {ts:+p.pts || Date.now(), via:(p.open ? 'CommsUnit (' : 'Control Station (') + (p.by || '') + ')'});
  },
  settings(d){
    const st = this.st || {}, pol = st.policy || {}, stations = (d.stations || []);
    const rows = stations.map(x => `<div class="row" style="gap:8px;align-items:center"><span class="small" style="min-width:140px">${esc(x.name || x.call)}</span><select class="sm" data-objpol="${esc(x.id)}" style="width:auto"><option value="approve" ${pol[x.id] !== 'auto' ? 'selected' : ''}>Needs approval</option><option value="auto" ${pol[x.id] === 'auto' ? 'selected' : ''}>Publishes automatically</option></select></div>`).join('');
    return `<h4 style="margin:12px 0 4px;font-size:13px">Objects from linked stations</h4><div class="hint" style="margin-bottom:6px">Objects made at other stations come here first. Choose who needs your approval, and how published objects go out.</div>${rows || '<div class="hint">No linked stations yet.</div>'}
      <div class="row" style="gap:8px;align-items:center;margin-top:8px;flex-wrap:wrap"><label class="small" for="pubVia">Publish objects</label><select id="pubVia" class="sm" style="width:auto">${[['rf','By radio'],['is','To APRS-IS (through the services host)'],['both','Both'],['map','Only on the linked maps']].map(([k, n]) => `<option value="${k}" ${st.pubVia === k ? 'selected' : ''}>${n}</option>`).join('')}</select>
      <label class="small" for="pubTx">sent on the air by</label><select id="pubTx" class="sm" style="width:auto">${[['nearest','The station nearest the object (with its APRS running)'],['requester','The station that asked'],['nc','This station (Control Station)']].map(([k, n]) => `<option value="${k}" ${st.pubTx === k ? 'selected' : ''}>${n}</option>`).join('')}</select></div>`;
  },
  render(){
    const st = this.st; if (!st) return;
    const el = $('#objReqs'); const out = (st.reqs || []).filter(r => r.dir === 'out' && r.state !== 'cancelled').slice(-12).reverse();
    const lbl = r => r.state === 'pending' ? '<span class="chip">Waiting for the Control Station</span>' : r.state === 'approved' ? '<span class="chip ok">' + (r.auto ? 'Published' : 'Approved') + '</span>' : '<span class="chip bad">Denied</span>';
    const top = st.toNc ? `<div class="note tip small" style="margin-bottom:8px">Control Station (${esc(st.ncName || '')}) publishes objects for every linked station. Objects you add or change go to it first.</div>` : '';
    el.innerHTML = top + (out.length ? `<div style="margin-bottom:10px"><b class="small">Sent to the Control Station</b>${out.map(r => `<div class="objrow"><span class="nm">${esc(r.name)}${r.kill ? ' (remove)' : ''}</span> ${lbl(r)}<span class="meta">${r.state === 'denied' && r.note ? 'Control Station: ' + esc(r.note) : ''}</span>${r.state === 'pending' ? `<button class="btn sm ghost" data-oreqcancel="${esc(r.id)}">Cancel</button>` : r.state === 'denied' && !r.kill ? `<button class="btn sm ghost" data-oreqedit="${esc(r.id)}">Change and resend</button>` : ''}</div>`).join('')}</div>` : '');
    this.drawPending();
    if (typeof LINK !== 'undefined' && LINK.d && LINK.d.nc && LINK.d.nc.me) MESH.render(LINK.d);
  },
  // the Control Station: each request waiting for approval is a marker on the map with Approve and Deny
  drawPending(){
    if (!MAP.map) return;
    const pend = ((this.st && this.st.reqs) || []).filter(r => r.dir === 'in' && r.state === 'pending');
    Object.keys(this.marks).forEach(k => { if (!pend.some(r => r.id === k)) { this.marks[k].remove(); delete this.marks[k]; } });
    pend.forEach(r => {
      if (this.marks[r.id]) return; const o = r.obj || {}, z = MAP.sz();
      const icon = L.divIcon({className:'aprs oreq', html:`<div style="outline:3px solid #69BE28;outline-offset:2px;border-radius:50%;animation:oreqpulse 1.4s infinite">${symArt((o.sym || '/r')[0], (o.sym || '/r')[1], z)}</div>`, iconSize:[z, z], iconAnchor:[z/2, z/2], popupAnchor:[0, -z/2]});
      const m = L.marker([+o.lat, +o.lon], {icon, zIndexOffset:2000}).addTo(MAP.map);
      m.bindPopup(`<div class="pp"><div class="pp-t">${esc(r.fromName)} asks to ${r.kill ? 'remove' : 'publish'} <b>${esc(r.name)}</b></div><div class="pp-m">${esc(o.comment || '')}</div><input class="mono" data-oreqnote="${esc(r.id)}" placeholder="Note if you deny (what to change)" style="width:100%;margin:6px 0"><div class="pp-a"><a href="#" class="pp-b" data-oreqok="${esc(r.id)}">Approve</a><a href="#" class="pp-b" data-oreqno="${esc(r.id)}">Deny</a></div></div>`);
      this.marks[r.id] = m;
    });
  },
  async act(body, msg){ try { this.st = await api('/api/objects', body); this.render(); if (msg) toast(msg); MAP.map && MAP.map.closePopup(); } catch(e){ toast(e.message, true); } }
};
document.addEventListener('click', e => {
  const t = e.target.closest('[data-oreqok],[data-oreqno],[data-oreqcancel],[data-oreqedit]'); if (!t) return; e.preventDefault();
  if (t.dataset.oreqok) OREQ.act({objRequest:'approve', id:t.dataset.oreqok}, 'Approved and published.');
  else if (t.dataset.oreqno) { const n = document.querySelector(`[data-oreqnote="${t.dataset.oreqno}"]`); OREQ.act({objRequest:'deny', id:t.dataset.oreqno, note:n ? n.value : ''}, 'Denied. The station can change it and send it again.'); }
  else if (t.dataset.oreqcancel) OREQ.act({objRequest:'cancel', id:t.dataset.oreqcancel}, 'Request cancelled.');
  else { const r = ((OREQ.st && OREQ.st.reqs) || []).find(x => x.id === t.dataset.oreqedit); if (r) { const o = r.obj || {}; OBJ.open(null, +o.lat, +o.lon); setTimeout(() => { $('#oName').value = o.name || ''; $('#oComment').value = o.comment || ''; if (o.sym) OBJ.setSym(o.sym); }, 0); } }
});
document.addEventListener('change', e => {
  if (e.target.dataset && e.target.dataset.objpol) OREQ.act({objRequest:'policy', station:e.target.dataset.objpol, policy:e.target.value}, 'Saved.');
  else if (e.target.id === 'pubVia') OREQ.act({objRequest:'pubVia', value:e.target.value}, 'Saved.');
  else if (e.target.id === 'pubTx') OREQ.act({objRequest:'pubTx', value:e.target.value}, 'Saved.');
});
SAVE.rule('[data-cwsave]', () => { if (!CONN.wiz) return ''; CONN.collect(); return CONN.check() || ''; });
