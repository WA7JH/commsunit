/* ================================================ MESSAGES */
// 3.77.0: an APRS radio is on the air, here or at a linked CommsUnit that shares it
function RFON(){ return TNC.running || (typeof LINK !== 'undefined' && !!LINK.d && (LINK.d.stations || []).some(s => s.reach != null && s.one && s.one.radio)); }
const MSG = {
  convs:{}, cur:null, nextNo:1, lastAck:{},
  load(){ try { const o = JSON.parse(localStorage.getItem('dws.msgs')||'{}'); this.convs = o.convs||{}; this.nextNo = o.nextNo||1; } catch(e){ QUIET(e); } this.badge(); },
  save(){ try { const keep = {}; Object.values(this.convs).forEach(c => { c.items = c.items.slice(-200); keep[c.call] = c; }); localStorage.setItem('dws.msgs', JSON.stringify({convs:keep, nextNo:this.nextNo})); } catch(e){ QUIET(e); } },
  conv(call){ return this.convs[call] || (this.convs[call] = {call, items:[], unread:0}); },
  badge(){ const n = Object.values(this.convs).reduce((a,c) => a+(c.unread||0), 0) + (() => { try { return (GRP.st.groups||[]).reduce((a,g) => a + GRP.unread(g.name), 0); } catch(e){ return 0; } })(); $('#msgBadge').textContent = n; $('#msgBadge').classList.toggle('show', n>0); },
  onPacket(p){
    if (DEMO.playing) return;   // presentation mode: replayed messages aren't added to your conversations
    const info = p.info || ''; if (info[0] !== ':' || info[10] !== ':') return;
    const to = info.slice(1,10).trim().toUpperCase(), body = info.slice(11), from = p.src.toUpperCase();
    if (!MY.call || to !== (p.radCall || MY.call) || p.dir==='tx' || from === MY.call || from === p.radCall) return;
    if (!p.rad && !/^(ack|rej)/i.test(body) && GRP.isReply(from)) return;   // a member answering a group relay: CommsUnit handles it as group traffic
    const isQuery = /^\?(APRSP|APRST|PING\??|APRS\?|VER|APRSV|ABOUT)\b/i.test(body) && GRP.st.autoAnswer;
    const c = this.conv(from);
    let m;
    if ((m = /^(ack|rej)([A-Za-z0-9]{1,5})/i.exec(body))) {
      const it = c.items.find(x => x.dir==='out' && x.no===m[2] && x.status!=='ok');
      if (it) { it.status = m[1].toLowerCase()==='ack' ? 'ok' : 'fail'; it.note = m[1].toLowerCase()==='rej' ? 'Rejected by the other station' : ''; this.save(); this.render(); }
      return;
    }
    m = /^(.*?)\{([A-Za-z0-9]{1,5})(\}.*)?$/.exec(body);
    const text = (m ? m[1] : body).trim(), no = m ? m[2] : '';
    const fresh = Date.now() - p.ts < 60000;
    if (no && fresh && !isQuery) {   // acknowledge every fresh copy, at most every 10 seconds (queries: CommsUnit acknowledges)
      const k = from+'|'+no;
      if (!this.lastAck[k] || Math.abs(Date.now()-this.lastAck[k]) > 10000) {
        this.lastAck[k] = Date.now(); const ack = `:${from.padEnd(9,' ')}:ack${no}`;
        if (p.rad) api('/api/aprsradios', {conn:p.rad, info:ack}).catch(()=>{});   // on the radio it came in on
        else if (p.route) api('/api/links', {action:'msgVia', vid:p.route.vid, route:p.route.kind, to:from, info:ack}).then(r => { if (r && !r.ok) console.warn('Ack through ' + p.route.name + ': ' + r.error); }).catch(()=>{});   // back the way it came
        else if (p.viaIs) api('/api/istx', {src:MY.call, send:ack, what:'ack to '+from}).catch(()=>{});
        else sendQuiet(`${MY.call}>${TOCALL},WIDE1-1,WIDE2-1:${ack}`).catch(()=>{});
      }
    }
    if (fresh && (from === 'ANSRVR' || from === 'CQSRVR')) GROUPS.onReply(from, text);
    const gm = GROUPS.groupOf(text);
    if (gm) {   // a message from a group you joined: into that group's chat
      const gc = this.conv('ans:'+gm.group);
      if (!gc.items.some(x => x.dir==='in' && x.from===from && x.text===gm.text && Math.abs(x.ts-p.ts) < 600e3)) {
        gc.items.push({dir:'in', from, text:gm.text, ts:p.ts, viaIs:!!p.viaIs});
        if (!(this.cur==='ans:'+gm.group && $('section[data-page="messages"]').classList.contains('on'))) gc.unread = (gc.unread||0)+1;
        this.save(); this.badge(); this.render(); if (fresh) toast('['+gm.group+'] '+from+': '+gm.text);
      }
      return;
    }
    const dup = c.items.some(x => x.dir==='in' && (no ? x.no===no && Math.abs(x.ts-p.ts) < 6*3600e3 : x.text===text && Math.abs(x.ts-p.ts) < 600e3));
    if (dup) return;
    c.items.push(isQuery ? {dir:'in', text, no, ts:p.ts, viaIs:!!p.viaIs, note:'Answered automatically'} : {dir:'in', text, no, ts:p.ts, viaIs:!!p.viaIs});
    if (isQuery) { if (!(this.cur===from && $('section[data-page="messages"]').classList.contains('on'))) c.unread = (c.unread||0)+1; this.save(); this.badge(); this.render(); return; }
    if (p.route) c.route = p.route; else c.route = null;   // replies go back the way the last message came
    // 3.66.0: replies go out on the radio the station was last heard on
    if (p.rad) c.via = 'c:' + p.rad; else if (/^c:/.test(c.via || '')) c.via = p.viaIs && ISTX.ready() ? 'is' : p.viaIs ? c.via : p.route ? '' : 'rf';
    if (p.viaIs && !p.route && !c.via && ISTX.ready()) c.via = 'is';   // reply the way it came
    if (!(this.cur===from && $('section[data-page="messages"]').classList.contains('on'))) c.unread = (c.unread||0)+1;
    if (fresh && from === 'WLNK-1') WL.onIncoming(c, text);
    this.save(); this.badge(); try { this.render(); } catch(e){ console.error(e); }
    if (fresh) toast('Message from '+from+': '+text);
  },
  isNet(v){ return v === 'is' || v === 'both'; },
  via(to){ const c = this.convs[to]; if (c && c.via) return c.via; if (!c || !c.items.some(x => x.dir === 'in')) { const v = ARAD.viaFor(to); if (v) return v; } const lastIn = c && [...c.items].reverse().find(x => x.dir==='in'); return lastIn && lastIn.viaIs && ISTX.ready() ? 'is' : 'rf'; },
  st_txOn(){ return !!(ISTX.st && ISTX.st.tx); },
  async send(to, text){
    to = to.toUpperCase().trim(); text = text.replace(/[|~{]/g,'').slice(0,67);
    if (!MY.call) { toast('Set your callsign in Configuration first.', true); return; }
    const via = this.via(to);
    if (via === 'rf' && !RFON()) { toast('No APRS radio is running here or at a linked CommsUnit. Start APRS, or choose Send by internet.', true); return; }
    const queueForNet = this.isNet(via) && !NET.online && this.st_txOn();   // set up for the internet, but it's down: queue it
    if (this.isNet(via) && !ISTX.ready() && !queueForNet) { toast('Turn on Transmit to APRS-IS in Configuration first.', true); if (via === 'is') return; }
    const no = String(this.nextNo++ % 1000 || this.nextNo++);
    const it = {dir:'out', text, no, ts:Date.now(), status:'sending', tries:0, last:0};
    if (to === 'QRU') QRUNOTE.asked();
    this.conv(to).items.push(it); this.cur = to; this.save(); this.render();
    await this.transmit(to, it);
  },
  // To everyone in a group you joined: "CQ GROUP text" through its server; shown in the group's chat too.
  async sendGroup(g, text){
    const srv = (GROUPS.mine()[g]||{}).server; if (!srv) return;
    const t = ('CQ '+g+' '+text).slice(0, 67); this.conv(srv).via = GROUPS.via();
    const keep = this.cur; await this.send(srv, t); const it = this.conv(srv).items.at(-1);
    const gc = this.conv('ans:'+g); gc.items.push(it); it.groupText = text; this.cur = keep; this.save(); this.render();
  },
  // Several messages in order, each after the previous one is acknowledged (for multi-part services).
  async sendChain(to, texts){
    const wl = to === 'WLNK-1', run = {texts, stop:false}; if (wl) WL.chain = run;
    try {
      for (let i = 0; i < texts.length; i++) {
        if (wl) { const until = performance.now() + 3*60e3; while (WL.hold && !run.stop && performance.now() < until) await new Promise(r => setTimeout(r, 500)); if (run.stop) return; }
        await this.send(to, texts[i]); const it = this.conv(to).items.at(-1);
        const end = performance.now() + 6*60e3;
        while (it.status !== 'ok' && it.status !== 'fail' && performance.now() < end) await new Promise(r => setTimeout(r, 1000));
        if (it.status !== 'ok') { toast('Stopped: part of the message to '+to+' wasn\'t delivered.', true); return; }
        // WLNK-1 may answer the first line with a login challenge: give it a moment before the next line, so a line of the message is never taken as the login answer
        if (wl && i === 0 && texts.length > 1) { const until = performance.now() + 6000; while (!WL.hold && !run.stop && performance.now() < until) await new Promise(r => setTimeout(r, 250)); }
        if (run.stop) return;
      }
    } finally { if (wl && WL.chain === run) WL.chain = null; }
  },
  async transmit(to, it){
    it.tries++; it.last = Date.now();
    let via = this.via(to); const info = `:${to.padEnd(9,' ')}:${it.text}{${it.no}`; let sent = 0, err = '';
    if (via === 'is' && !NET.online) {   // internet down: by radio if we can, otherwise wait for it (up to 30 minutes)
      if (RFON()) { via = 'rf'; it.note = 'Internet down: sent by radio'; }
      else { it.tries--; it.status = 'wait'; it.note = 'Waiting for the internet'; it.waitSince = it.waitSince || Date.now(); this.save(); this.render(); return; }
    }
    if (via === 'both' && !NET.online) via = 'rf';
    const c0 = this.convs[to];
    if (c0 && c0.route && !c0.via) {   // the conversation came in through a linked station: answer through it
      try { const r = await api('/api/links', {action:'msgVia', vid:c0.route.vid, route:c0.route.kind, to, info}); if (r.ok) { it.note = 'Sent through ' + (c0.route.kind === 'is' ? 'the services host (APRS-IS)' : c0.route.name); this.save(); this.render(); return; } err = r.error; } catch(e){ err = e.message; }
      c0.route = null;   // that route is gone: fall back to this station's own radio, then APRS-IS
    }
    if (/^c:/.test(via)) { try { await api('/api/aprsradios', {conn:via.slice(2), info}); sent++; } catch(e){ err = e.message; } }
    else if (via !== 'is' && RFON()) { try { const r = await api('/api/aprsnet', {info}), far = r.sent.filter(x => x); if (far.length) it.note = 'Sent through ' + (r.sent.length > far.length ? 'this radio and ' : '') + far.join(', '); sent++; } catch(e){ err = e.message; } }
    if (this.isNet(via)) { try { await api('/api/istx', {src:MY.call, send:info, what:'message to '+to}); sent++; } catch(e){ err = e.message; } }
    if (!sent) { it.status = 'fail'; it.note = err || 'Nothing to send it with'; }
    this.save(); this.render();
  },
  tick(){   // resend until acknowledged: after 30 s, 60 s and 120 s
    const waits = [30e3, 60e3, 120e3];
    Object.values(this.convs).forEach(c => c.items.forEach(it => {
      if (it.dir!=='out' || it.status==='ok' || it.status==='fail') return;
      if (it.status === 'wait') { if (Math.abs(Date.now() - it.waitSince) > 30*60e3) { it.status = 'fail'; it.note = 'The internet didn\'t come back within 30 minutes'; this.save(); this.render(); return; } if (NET.online || RFON()) { it.status = 'retry'; it.note = ''; this.transmit(c.call, it); } return; }
      if (Date.now() >= it.last && Date.now()-it.last < waits[Math.min(Math.max(it.tries,1)-1, 2)]) return;
      const v = this.via(c.call);
      if (it.tries >= 4 || (v === 'rf' && !RFON())) { it.status = 'fail'; it.note = it.tries >= 4 ? 'No acknowledgement after 4 tries' : 'No APRS radio is running'; this.save(); this.render(); return; }
      it.status = 'retry'; this.transmit(c.call, it);
    }));
  },
  render(){
    if (!$('section[data-page="messages"]').classList.contains('on')) return;
    $('#msgOff').style.display = RFON() || ISTX.ready() || ARAD.radios.length ? 'none' : '';
    const list = Object.values(this.convs).filter(c => c.items.length || (c.call.startsWith('ans:') && GROUPS.mine()[c.call.slice(4)])).sort((a,b) => (b.items.at(-1)?.ts||0) - (a.items.at(-1)?.ts||0));
    const noLast = {text:'No messages yet', dir:''};
    $('#convList').innerHTML = GRP.convItems() + (list.map(c => { const last = c.items.at(-1) || noLast; const isG = c.call.startsWith('ans:'); return `<button class="conv${c.call===this.cur?' on':''}" data-conv="${esc(c.call)}"><b>${esc(isG ? c.call.slice(4) : c.call)}${isG ? ` <span class="tag">group · ${esc((GROUPS.mine()[c.call.slice(4)]||{}).server||'left')}</span>` : ''}${c.unread?`<i class="badge">${c.unread}</i>`:''}</b>${SVC_NAMES[c.call]?`<span class="svcname">${esc(SVC_NAMES[c.call])}</span>`:''}<span>${last.dir==='out'?'You: ':last.from?esc(last.from)+': ':''}${esc(last.text)}</span></button>`; }).join('') || '<p class="hint" style="padding:14px">No messages yet. Services (above) can text a phone, look up a callsign, get airport weather and more.</p>');
    $('#thrText').placeholder = 'Message (up to 67 characters)'; $('#thrDelete').textContent = 'Delete conversation'; $('#thrText').disabled = $('#thrSend').disabled = false; $('#thrVia').style.display = '';
    if (this.cur && this.cur.startsWith('grp:')) { GRP.renderThread(this.cur.slice(4)); return; }
    const c = this.cur && this.convs[this.cur];
    $('#thrText').disabled = $('#thrSend').disabled = !c;
    $('#thrVia').style.display = c ? '' : 'none'; if (c) ARAD.options($('#thrVia'), this.via(c.call));
    $('#thrDelete').style.display = c ? '' : 'none';
    if (!c) { CMD.render(null); $('#thrCall').textContent = 'No conversation selected'; $('#thrInfo').textContent = MY.call ? 'Your callsign: '+MY.call : 'Set your callsign in Configuration'; return; }
    c.unread = 0; this.badge(); this.save();
    const isG = c.call.startsWith('ans:'), gName = c.call.slice(4), gSrv = (GROUPS.mine()[gName]||{}).server;
    if (isG) { $('#thrText').placeholder = gSrv ? 'Message to everyone in '+gName+' (through '+gSrv+')' : 'You\'ve left this group'; $('#thrText').disabled = $('#thrSend').disabled = !gSrv; }
    $('#thrCall').textContent = isG ? gName : c.call; $('#thrInfo').innerHTML = isG ? esc('Group · '+(gSrv ? 'through '+gSrv+' · ' : 'left · ')+'messages from its members show here') : SVC_NAMES[c.call] ? esc(SVC_NAMES[c.call]) : `<button class="copy" data-call="${esc(c.call)}">aprs.fi</button> <button class="copy" data-ask="${esc(c.call)}">Ask…</button>`;
    const st = it => it.dir!=='out' ? '' : it.status==='ok' ? '<small class="ok">Delivered</small>' : it.status==='fail' ? `<small class="bad">Not delivered${it.note?': '+esc(it.note):''}</small>` : it.status==='wait' ? '<small>Waiting for the internet (goes out when it\'s back)</small>' : `<small>${it.note ? esc(it.note)+' · ' : ''}${it.tries>1?'Trying again ('+it.tries+' of 4)':'Sent, waiting for acknowledgement'}</small>`;
    $('#bubbles').innerHTML = (isG && !c.items.length ? '<div class="empty">Messages from '+esc(gName)+' show here. Type below to send to everyone in it.</div>' : '') + c.items.map(it => `<div class="bub${it.dir==='out'?' me':''}">${it.from ? `<b class="who">${esc(it.from)}</b> ` : ''}${esc(isG && it.groupText ? it.groupText : it.login ? '•••••• (login answer, sent automatically)' : it.text)}${it.dir==='in' && c.call==='WXBOT' && metarPlain(it.text) ? `<span class="dec">${esc(metarPlain(it.text))}</span>` : ''}${it.note && it.dir==='in' ? `<span class="dec">${esc(it.note)}</span>` : ''}<small>${it.viaIs?'Internet · ':''}${new Date(it.ts).toLocaleString([], {month:'short', day:'numeric', hour:'2-digit', minute:'2-digit'})}</small>${st(it)}</div>`).join('');
    $('#bubbles').scrollTop = 1e9;
    CMD.render(c);
  }
};
MSG.load(); setInterval(() => MSG.tick(), 5000);
document.addEventListener('click', e => { const b = e.target.closest('[data-conv]'); if (b) { MSG.cur = b.dataset.conv; MSG.render(); $('#thrText').focus(); } });
$('#msgNew').onclick = () => { const c = $('#msgNewTo').value.trim().toUpperCase(); if (!/^[A-Z0-9]{3,6}(-\d{1,2})?$/.test(c)) { toast('That doesn\'t look like a callsign.', true); return; } MSG.conv(c); MSG.cur = c; $('#msgNewTo').value=''; MSG.render(); $('#thrText').focus(); };
$('#msgNewTo').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); $('#msgNew').click(); } };
const thrSend = () => { const t = $('#thrText').value.trim(); if (!t || !MSG.cur) return; if (MSG.cur.startsWith('grp:')) GRP.post(MSG.cur.slice(4), t); else if (MSG.cur.startsWith('ans:')) MSG.sendGroup(MSG.cur.slice(4), t); else MSG.send(MSG.cur, t); $('#thrText').value=''; };
$('#thrSend').onclick = thrSend; $('#thrText').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); thrSend(); } };
$('#thrVia').onchange = () => { if (!MSG.cur) return; MSG.conv(MSG.cur).via = $('#thrVia').value; MSG.save(); if (MSG.isNet($('#thrVia').value) && !ISTX.ready()) toast('Turn on Transmit to APRS-IS in Configuration to send by internet.', true); };
$('#thrDelete').onclick = () => { if (MSG.cur && MSG.cur.startsWith('grp:')) { GRP.manage(MSG.cur.slice(4)); return; } if (!MSG.cur) return; const who = MSG.cur, was = MSG.convs[who]; delete MSG.convs[who]; MSG.cur = null; MSG.save(); MSG.render(); toastUndo('Deleted the conversation with ' + who + '.', () => { MSG.convs[who] = was; MSG.cur = who; MSG.save(); MSG.render(); }); };

/* ================================================ APRS SERVICES */
// Friendly forms for the common APRS message services. Each builds the exact message, sends it with the normal
// messaging (acknowledgements and retries), and the answer arrives in that service's conversation.
const SVC_NAMES = {'SMS':'Text messages to phones', 'SMSGTE':'Text messages (old SMSGTE gateway)', 'WLNK-1':'Winlink email (APRSLink)', 'ANSRVR':'Groups (ANSRVR)', 'WHO-IS':'Callsign lookup', 'WHERE':'Where is a station (offline)', 'WXBOT':'Weather (WXBOT)', 'AVRS':'Voice node finder (offline)', 'QRU':'Nearby places'};
const QRU_CATS = [['INFO','What kinds of places are near me?'],['HOSP','Hospitals'],['POLI','Police'],['FIRE','Fire stations'],['AMBU','Ambulance'],['FUEL','Fuel'],['FOOD','Food'],['AIRP','Airports'],['HELI','Helipads'],['RP2M','2 m repeaters'],['RP70','70 cm repeaters'],['RP6M','6 m repeaters'],['ECHO','EchoLink nodes'],['CLUB','Radio clubs'],['SHOP','Radio shops'],['CIVD','Civil defense'],['VETE','Veterinarians']];
// 3.34: "How to use" guides with examples on the APRS services, Groups and Bulletins pages
const HOWTO = {
  svc:`<h3>How APRS services work</h3>
    <p>A service is a station that answers messages: you message its callsign, it messages you back. Pick a service on the left and fill in the form; CommsUnit writes the message (APRS messages are 67 characters at most) and the answer arrives in <b>Messages</b>. Services marked as needing the internet only answer if your message reaches an IGate, a station that passes APRS traffic to the internet.</p>
    <table class="tbl small"><thead><tr><th>To</th><th>You send</th><th>What happens</th></tr></thead><tbody>
      <tr><td class="mono">SMS</td><td class="mono">@3605551234 On my way, there by 1900</td><td>Texts the phone. Its owner signs up once (the SMS Gateway page at aprs.wiki); replies come back from SMS. <span class="mono">APRSM</span> gets texts you missed.</td></tr>
      <tr><td class="mono">WLNK-1</td><td class="mono">SMS name@example.com Arrived at the EOC</td><td>A one-line email from your Winlink account. <span class="mono">L</span> lists your newest mail, <span class="mono">R1</span> reads message 1, <span class="mono">SP address subject</span> then lines then <span class="mono">/EX</span> sends a longer one.</td></tr>
      <tr><td class="mono">WXBOT</td><td class="mono">Bremerton,WA</td><td>The forecast for a place. A ZIP code like <span class="mono">98312</span> works too; an airport code like <span class="mono">KPWT</span> gets its current conditions.</td></tr>
      <tr><td class="mono">WHO-IS</td><td class="mono">KF7ZYF</td><td>The name and location on that callsign's license.</td></tr>
      <tr><td class="mono">ANSRVR</td><td class="mono">J KARS</td><td>Joins a group. See Groups for the rest.</td></tr>
      <tr><td><i>a station</i></td><td class="mono">?APRSP</td><td>Asks that station to send its position now. <span class="mono">?APRSD</span> asks who it hears directly.</td></tr>
    </tbody></table>
    <p class="muted">Every service message counts toward the transmit limits, like any message. If no answer comes within a few minutes, your message probably didn't reach an IGate: check the path, or try again from higher ground.</p>`,
  groups:`<h3>How APRS groups work</h3>
    <p>A group lets one message reach everyone in it. There are two kinds:</p>
    <p><b>Worldwide groups, through ANSRVR</b> (needs an IGate). Send these to <span class="mono">ANSRVR</span>:</p>
    <table class="tbl small"><thead><tr><th>You send</th><th>What it does</th></tr></thead><tbody>
      <tr><td class="mono">J KARS</td><td>Join KARS. Membership lapses after 12 hours; CommsUnit renews it for you while you're in the group.</td></tr>
      <tr><td class="mono">CQ KARS Net starts 1900 on V01</td><td>Sends to everyone in KARS.</td></tr>
      <tr><td class="mono">U KARS</td><td>Leave KARS.</td></tr>
      <tr><td class="mono">L</td><td>Which groups am I in?</td></tr>
      <tr><td class="mono">D KARS</td><td>Describe the group.</td></tr>
    </tbody></table>
    <p>ANSRVR answers with a note like <span class="mono">N:KARS 0 Messages Sent</span> after a CQ: the number is how many members it reached.</p>
    <p><b>Groups you host from this station</b> work over the radio, with no internet: members message your group's name and this station passes it on to everyone in it. Useful for a local net or a SAR team when the internet is down. Set them up under <b>Host groups</b>.</p>`,
  bln:`<h3>How bulletins work</h3>
    <p>A bulletin is a short announcement to everyone, shown on their bulletin board instead of as a message to them. Each line is up to 67 characters.</p>
    <table class="tbl small"><thead><tr><th>Line</th><th>Use it for</th><th>Example</th></tr></thead><tbody>
      <tr><td class="mono">BLN0–BLN9</td><td>General bulletins. A longer notice uses several lines in order: BLN1, BLN2…</td><td class="mono">BLN1 ARES net tonight 1900 on the 146.62 repeater</td></tr>
      <tr><td class="mono">BLNA–BLNZ</td><td>Announcements of events, usually kept up for days.</td><td class="mono">BLNA Field Day June 27-28 at the fairgrounds</td></tr>
      <tr><td class="mono">BLN1KARS</td><td>A group bulletin: the line number plus the group's name (up to 5 characters). Stations can show only their groups' bulletins.</td><td class="mono">BLN1KARS This is an exercise - KARS members switch to V01</td></tr>
    </tbody></table>
    <p>CommsUnit sends a bulletin now, twice more 5 minutes apart, then on the schedule you pick, for as long as you pick. Sending again on the same line replaces it; stop one from the list of yours under the form. Bulletins you hear stay for 48 hours.</p>
    <p class="muted">Keep the schedule gentle: every 30 minutes is plenty for most bulletins, and the channel is shared.</p>`,
  toggle(key, btn){
    const box = document.getElementById('howto-' + key); if (!box) return;
    const show = box.hidden; box.hidden = !show; if (show && !box.innerHTML) box.innerHTML = this[key];
    btn.setAttribute('aria-expanded', String(show)); btn.textContent = show ? 'Hide how to use' : 'How to use';
  }
};
document.addEventListener('click', e => { const b = e.target.closest('[data-howto]'); if (b) HOWTO.toggle(b.dataset.howto, b); });

const SVC = {
  cur:null, preset:{},
  phones(){ try { return JSON.parse(localStorage.getItem('dws.phones')||'[]'); } catch(e){ return []; } },
  savePhones(l){ try { localStorage.setItem('dws.phones', JSON.stringify(l)); } catch(e){ QUIET(e); } },
  defs:[
    {id:'ask', cat:'Ask a station', name:'Ask a station', inet:false,
     blurb:'Ask another station something. Not every station answers every question; most APRS software answers position and path.',
     fields:[{k:'call', label:'Station', ph:'N7ABC-9', up:true}, {k:'q', label:'Ask', opts:[['APRSP','Send your position now'],['APRSD','Who do you hear directly?'],['APRST','What path reaches you? (path to the internet)'],['APRSO','Resend your objects'],['APRS?','What can you answer?'],['VER','What software are you running?']]}],
     build:v => { if (!/^[A-Z0-9]{3,6}(-\d{1,2})?$/.test(v.call)) return 'Enter the station\'s callsign.'; return {to:v.call, texts:['?'+v.q]}; }},
    {id:'sms', cat:'Text and email', name:'Text a phone', inet:true, to:'SMS',
     blurb:'Sends a text message to a phone through the APRS SMS gateway (callsign SMS), in the US, Puerto Rico, Canada, Australia and the UK. The phone\'s owner signs up once at aprs.wiki (the SMS Gateway page) before texts get through. The phone can text back: replies come from SMS, starting with the phone number.',
     fields:[{k:'act', label:'What to do', opts:[['send','Send a text'],['missed','Get texts I missed']]}, {k:'contact', label:'Phone book', opts:() => [['','Type a number below']].concat(SVC.phones().map((p,i) => [String(i), p.name+' ('+p.number+')']))}, {k:'number', label:'Phone number', ph:'3605551234'}, {k:'savename', label:'Save to phone book as (optional)', ph:'Jamie cell'}, {k:'text', label:'Message', ph:'On my way, ETA 20 min', long:true}].map(f => f.k === 'act' ? f : Object.assign(f, {when:v => v.act !== 'missed'})),
     build:v => { if (v.act === 'missed') return {to:'SMS', texts:['APRSM']};
       const pb = SVC.phones(); let num = (v.contact!=='' && pb[+v.contact] ? pb[+v.contact].number : v.number).replace(/[^\d]/g,'');
       if (num.length === 11 && num[0] === '1') num = num.slice(1);   // US and Canada: 10 digits, no leading 1
       if (num.length < 10 || num.length > 12) return 'Enter the phone number: 10 digits in the US and Canada, 11 in Australia, 12 in the UK (with 44). Or pick one from the phone book.'; if (!v.text) return 'Type the message.';
       const t = '@'+num+' '+v.text; if (t.length > 67) return 'That\'s '+(t.length-67)+' characters too long. The number and message share 67 characters.';
       return {to:'SMS', texts:[t], after:() => { if (v.savename && !pb.some(p => p.number===num)) { pb.push({name:v.savename, number:num}); SVC.savePhones(pb); } }}; }},
    {id:'email', cat:'Text and email', name:'Email (Winlink)', inet:true, to:'WLNK-1',
     blurb:'Winlink\'s APRSLink: check, read and send short emails with your Winlink account (your callsign). Long messages are sent in parts, one after another.',
     fields:[{k:'act', label:'What to do', opts:[['L','List my newest messages'],['R','Read a message'],['Y','Reply to a message'],['F','Forward a message'],['K','Delete a message'],['SMS','Quick one-line email'],['SP','Send a new email'],['AL','List my aliases'],['G','Nearest Winlink packet gateway'],['H','Help'],['B','Log off']]},
             {k:'n', label:'Message number', ph:'1', when:v => 'RYFK'.includes(v.act) && v.act.length===1},
             {k:'addr', label:'To (email address, callsign or alias)', ph:'name@example.com', when:v => v.act==='SP' || v.act==='F' || v.act==='SMS'}, {k:'subj', label:'Subject', ph:'Status', when:v => v.act==='SP'},
             {k:'body', label:'Text', long:true, ph:'Up to a few short lines', when:v => v.act==='SP' || v.act==='Y' || v.act==='SMS'}],
     build:v => {
       if ('RYFK'.includes(v.act) && v.act.length===1 && !/^\d+$/.test(v.n)) return 'Enter the message number from the list.';
       const chunks = s => (s.match(/.{1,67}(\s|$)|\S+?(\s|$)/g)||[]).map(x => x.trim()).filter(Boolean);
       if (v.act==='SP') { if (!v.addr) return 'Enter who it\'s to.'; if (!v.body) return 'Type the message.'; return {to:'WLNK-1', texts:[('SP '+v.addr+' '+(v.subj||'')).trim().slice(0,67)].concat(chunks(v.body)).concat(['/EX'])}; }
       if (v.act==='Y') { if (!v.body) return 'Type your reply.'; return {to:'WLNK-1', texts:['Y'+v.n].concat(chunks(v.body)).concat(['/EX'])}; }
       if (v.act==='F') { if (!v.addr) return 'Enter who to forward it to.'; return {to:'WLNK-1', texts:['F'+v.n+' '+v.addr]}; }
       if (v.act==='SMS') { if (!v.addr) return 'Enter who it\'s to.'; if (!v.body) return 'Type the message.'; const t = 'SMS '+v.addr+' '+v.body; if (t.length > 67) return 'That\'s '+(t.length-67)+' characters too long for one line. Use Send a new email instead.'; return {to:'WLNK-1', texts:[t]}; }
       return {to:'WLNK-1', texts:[v.act.length===1 && 'RK'.includes(v.act) ? v.act+v.n : v.act]}; }},
    {id:'groups', cat:'Groups', name:'Find and join groups', blurb:'', open:() => { SVC.close(); GROUPS.open(); }},
    {id:'ans', cat:'Groups', name:'ANSRVR commands', inet:true, to:'ANSRVR',
     blurb:'ANSRVR is the worldwide APRS group server. Join a group to get its messages; send to everyone in it. While you\'re in a group CommsUnit renews your membership for you, so it doesn\'t lapse after 12 hours.',
     fields:[{k:'act', label:'What to do', opts:[['J','Join a group'],['CQ','Send to a group'],['U','Leave a group'],['L','Which groups am I in?'],['?','List all groups'],['D','Describe a group']]},
             {k:'g', label:'Group name', ph:'APRSIS32', up:true, when:v => !['L','?'].includes(v.act)}, {k:'text', label:'Message', long:true, when:v => v.act==='CQ'}],
     build:v => { if (!['L','?'].includes(v.act) && !v.g) return 'Enter the group name.'; if (v.act==='CQ' && !v.text) return 'Type the message.';
       const t = v.act==='CQ' ? 'CQ '+v.g+' '+v.text : ['L','?'].includes(v.act) ? v.act : v.act+' '+v.g; if (t.length > 67) return 'That\'s '+(t.length-67)+' characters too long.';
       return {to:'ANSRVR', texts:[t], after:() => SVC.ansTrack(v.act, v.g)}; }},
    {id:'host', cat:'Groups', name:'Host groups', inet:false, blurb:'Run your own group from this station, like KITSAPDEM.', open:() => { SVC.close(); GRP.manage(); }},
    {id:'whois', cat:'Lookups', name:'Who is a callsign', inet:true, to:'WHO-IS',
     blurb:'Looks up a callsign: name, license class and country.', fields:[{k:'call', label:'Callsign', ph:'WA7JH', up:true}],
     build:v => v.call ? {to:'WHO-IS', texts:[v.call]} : 'Enter a callsign.'},
    {id:'wx', cat:'Lookups', name:'Weather (WXBOT)', inet:true, to:'WXBOT',
     blurb:'Airport weather (METAR) and National Weather Service forecasts. CommsUnit translates airport weather into plain English under the message. Forecasts are for the US; airport weather works anywhere.',
     fields:[{k:'act', label:'What', opts:[['metar','Airport weather'],['brief','Forecast for my location'],['full','Full forecast for my location'],['place','Forecast for a city or ZIP code'],['nmetar','Airport weather nearest me'],['cwop','Weather station nearest me']]},
             {k:'apt', label:'Airport', opts:() => [['','Type a code below']].concat((SVC.airports||[]).map(a => [a.id, a.id+' '+a.name+' ('+fmtDist(a.km)+')'])), when:v => v.act==='metar'},
             {k:'icao', label:'Airport code (4 letters)', ph:'KPWT', up:true, when:v => v.act==='metar' && !v.apt},
             {k:'place', label:'City, state or ZIP', ph:'Bremerton,WA or 98310', when:v => v.act==='place'}],
     build:v => {
       if (v.act==='metar') { const c = v.apt || v.icao; return /^[A-Z0-9]{4}$/.test(c) ? {to:'WXBOT', texts:[c]} : 'Pick an airport, or type a 4-letter code like KPWT (Bremerton) or KSEA.'; }
       if (v.act==='place') { const p = (v.place||'').replace(/\s*,\s*/,',').trim(); return /^\d{5}$/.test(p) || /^[A-Za-z .'-]+,[A-Za-z]{2}$/.test(p) ? {to:'WXBOT', texts:[p]} : 'Type a city and state with a comma, like Bremerton,WA, or a 5-digit ZIP code.'; }
       return {to:'WXBOT', texts:[{brief:'brief', full:'full', nmetar:'metar', cwop:'cwop'}[v.act]]}; }},
    {id:'qru', cat:'Lookups', name:'Nearby places', inet:true, to:'QRU',
     blurb:'Hospitals, police, fuel, repeaters and more near your position. The places arrive as objects and show on the map (choose "From APRS-IS" or "Both" on the Map page).',
     fields:[{k:'cat', label:'Looking for', opts:QRU_CATS}, {k:'r', label:'Radius (the server\'s units, usually km)', ph:'50'}],
     build:v => ({to:'QRU', texts:[(v.cat + (+v.r > 0 ? ' '+Math.round(+v.r) : '')).trim()]})}
  ],
  open(id, preset){
    this.preset = preset || {};
    $('#svcNav').innerHTML = [...new Set(this.defs.map(d => d.cat))].map(c => `<div class="svccat">${esc(c)}</div>` + this.defs.filter(d => d.cat===c).map(d => `<button class="svcitem" data-svc="${d.id}">${esc(d.name)}</button>`).join('')).join('');
    $('#svcDlg').classList.add('show');
    this.pick(id || 'ask');
  },
  close(){ $('#svcDlg').classList.remove('show'); },
  vals(){ const v = {}; $$('#svcForm [data-k]').forEach(el => { v[el.dataset.k] = el.dataset.up ? el.value.trim().toUpperCase() : el.value.trim(); }); return v; },
  pick(id){
    const d = this.defs.find(x => x.id===id); if (!d) return;
    if (d.open) { d.open(); return; }
    // A service with its own callsign: its commands live in its conversation (3.22)
    if (d.to && !this.inline) { const pre = this.preset; this.preset = {}; this.close(); go('messages'); MSG.conv(d.to); MSG.cur = d.to; MSG.render(); CMD.openForm(id, pre); return; }
    if (!this.inline) CMD.closeForm();
    this.cur = id; $$('#svcNav .svcitem').forEach(b => b.classList.toggle('on', b.dataset.svc===id));
    const v0 = Object.assign({}, this.preset); this.preset = {};
    const field = f => { const opts = typeof f.opts === 'function' ? f.opts() : f.opts;
      return `<div class="field${f.long?' wide':''}" data-f="${f.k}"><label class="l" for="svc_${f.k}">${esc(f.label)}</label>` + (opts ? `<select id="svc_${f.k}" data-k="${f.k}">${opts.map(([val,t]) => `<option value="${esc(val)}"${v0[f.k]===val?' selected':''}>${esc(t)}</option>`).join('')}</select>`
        : `<input id="svc_${f.k}" data-k="${f.k}"${f.up?' data-up="1" style="text-transform:uppercase"':''} placeholder="${esc(f.ph||'')}" value="${esc(v0[f.k]||'')}" maxlength="${f.long?200:60}">`) + '</div>'; };
    const viaDef = d.inet ? (ISTX.ready() ? 'is' : 'rf') : (v0.call && TNC.heard[v0.call] ? 'rf' : ISTX.ready() && !RFON() ? 'is' : 'rf');
    $('#svcForm').innerHTML = `<h2 style="margin:0 0 4px;font-size:17px">${esc(d.name)}</h2><p class="hint" style="margin:0 0 12px">${esc(d.blurb)}</p><div class="fields">${d.fields.map(field).join('')}
      <div class="field"><label class="l" for="svc_via">Send by</label><select id="svc_via"><option value="is"${viaDef==='is'?' selected':''}>Internet (APRS-IS)</option><option value="rf"${viaDef==='rf'?' selected':''}>Radio</option><option value="both">Both</option></select></div></div>
      <p class="small muted" id="svcViaNote" style="margin:6px 0 0"></p><div class="svcsends" id="svcSends"></div><div class="state" id="svcFormState"></div>`;
    $$('#svcForm [data-k], #svc_via').forEach(el => { el.addEventListener('input', () => this.preview()); el.addEventListener('change', () => this.preview()); });
    this.preview();
    const first = $('#svcForm input'); if (first && !first.value) setTimeout(() => first.focus(), 30);
  },
  preview(){
    const d = this.defs.find(x => x.id===this.cur); if (!d) return; const v = this.vals();
    d.fields.forEach(f => { const el = document.querySelector(`#svcForm [data-f="${f.k}"]`); if (el) el.style.display = !f.when || f.when(v) ? '' : 'none'; });
    const via = $('#svc_via').value;
    $('#svcViaNote').textContent = d.inet && via==='rf' ? 'This service lives on the internet side of APRS. By radio it only works if a nearby IGate passes messages both ways.' : via!=='rf' && !ISTX.ready() ? 'Internet sending isn\'t set up: turn on Transmit to APRS-IS in Configuration.' : via!=='is' && !RFON() ? 'APRS isn\'t running; start it from Station to send by radio.' : '';
    const r = d.build(v);
    $('#svcSends').innerHTML = typeof r === 'string' ? '' : `Sends to <b class="mono">${esc(r.to)}</b>: ${r.texts.map(t => `<span class="mono">${esc(t)}</span>`).join(' → ')}`;
    $('#svcFormState').className = 'state'; $('#svcFormState').textContent = typeof r === 'string' && Object.values(v).some(x => x) ? r : '';
  },
  async send(){
    const d = this.defs.find(x => x.id===this.cur); if (!d) return;
    const r = d.build(this.vals()); if (typeof r === 'string') { $('#svcFormState').className = 'state bad'; $('#svcFormState').textContent = r; return; }
    const via = $('#svc_via').value;
    if (via==='is' && !ISTX.ready()) { $('#svcFormState').className = 'state bad'; $('#svcFormState').textContent = 'Turn on Transmit to APRS-IS in Configuration first, or choose Radio.'; return; }
    if (via==='rf' && !RFON()) { $('#svcFormState').className = 'state bad'; $('#svcFormState').textContent = 'No APRS radio is running here or at a linked CommsUnit. Start APRS, or choose Internet.'; return; }
    MSG.conv(r.to).via = via; MSG.save();
    this.close(); CMD.closeForm(); go('messages'); MSG.cur = r.to; MSG.render();
    if (r.after) try { r.after(); } catch(e){ QUIET(e); }
    if (r.texts.length === 1) await MSG.send(r.to, r.texts[0]); else MSG.sendChain(r.to, r.texts);
  },
  // ANSRVR memberships lapse after 12 hours: renew the ones you joined here every 11 hours.
  ansTrack(act, g){ const j = GROUPS.mine(); if (act==='J' || act==='CQ') j[g] = {server:'ANSRVR', last:Date.now()}; if (act==='U') delete j[g]; GROUPS.saveMine(j); },
  ansRenew(){ const j = GROUPS.mine();
    Object.entries(j).forEach(([g, x]) => { if (Math.abs(Date.now() - x.last) > 11*3600e3 && (RFON() || ISTX.ready())) { x.last = Date.now(); GROUPS.saveMine(j); GROUPS.ask(x.server, 'J '+g); } }); }
};
document.addEventListener('click', e => { const b = e.target.closest('[data-svc]'); if (b) { e.preventDefault(); SVC.pick(b.dataset.svc); } });
document.addEventListener('click', e => { const b = e.target.closest('[data-ask]'); if (b) { e.preventDefault(); MAP.map && MAP.map.closePopup(); SVC.open('ask', {call:b.dataset.ask}); } });
$('#svcOpen').onclick = () => SVC.open();
$('#svcClose').onclick = () => SVC.close();
$('#svcSend').onclick = () => SVC.send();
$('#svcDlg').addEventListener('keydown', e => { if (e.key==='Escape') SVC.close(); if (e.key==='Enter' && e.target.tagName==='INPUT') { e.preventDefault(); SVC.send(); } });
setInterval(() => SVC.ansRenew(), 10*60e3);

// Each service's commands, as buttons above the message box in its conversation (3.22). A button either sends its command
// right away or opens the service's form in the conversation. Some follow the conversation: after Winlink lists your mail,
// a Read button for each message; after reading one, Reply, Forward and Delete; while writing an email, Read it back and Send.
const CMD = {
  list:[],
  bars:{
    'SMS': () => [['Send a text', {form:'sms', preset:{act:'send'}}], ['Get texts I missed', 'APRSM']],
    'WLNK-1': c => CMD.wlnk(c),
    'ANSRVR': () => [['Join a group', {form:'ans', preset:{act:'J'}}], ['Send to a group', {form:'ans', preset:{act:'CQ'}}], ['Leave a group', {form:'ans', preset:{act:'U'}}], ['My groups', 'L'], ['All groups', '?'], ['Describe a group', {form:'ans', preset:{act:'D'}}]],
    'WHO-IS': () => [['Look up a callsign', {form:'whois'}]],
    'WXBOT': () => [['Airport weather', {form:'wx', preset:{act:'metar'}}], ['Forecast here', 'brief'], ['Full forecast here', 'full'], ['Forecast for a place', {form:'wx', preset:{act:'place'}}], ['Nearest airport weather', 'metar'], ['Nearest weather station', 'cwop']],
    'QRU': () => [["What's near me?", 'INFO 50'], ['Find places', {form:'qru'}]]
  },
  station: () => [['Ask for its position', '?APRSP'], ['Ask its path', '?APRST'], ['Who does it hear?', '?APRSD'], ['Ask its software', '?VER']],
  wlnk(c){
    const recent = c.items.filter(x => Date.now() - x.ts < 30*60e3), out = recent.filter(x => x.dir==='out' && !x.login), ctx = [];
    const iSP = out.map(x => /^SP\s/i.test(x.text)).lastIndexOf(true);
    if (iSP >= 0 && !out.slice(iSP+1).some(x => /^(\/EX|B|BYE)$/i.test(x.text.trim()))) ctx.push(['Read it back', 'P', 1], ['Send it', '/EX', 1], ['Start over', {form:'email', preset:{act:'SP'}}, 1]);
    else {
      const iL = out.map(x => /^L$/i.test(x.text.trim())).lastIndexOf(true);
      if (iL >= 0) { const after = recent.filter(x => x.dir==='in' && x.ts >= out[iL].ts), nums = [];
        after.forEach(x => String(x.text).split(/\n/).forEach(line => { const m = /^\s*#?(\d{1,2})[\s.):-]/.exec(line); if (m && !nums.includes(m[1])) nums.push(m[1]); }));
        nums.slice(0, 5).forEach(n => ctx.push(['Read '+n, 'R'+n, 1])); }
      const rd = [...out].reverse().find(x => /^R\d+$/i.test(x.text.trim()));
      if (rd) { const n = rd.text.trim().slice(1); ctx.push(['Reply to '+n, {form:'email', preset:{act:'Y', n}}, 1], ['Forward '+n, {form:'email', preset:{act:'F', n}}, 1], ['Delete '+n, 'K'+n, 1]); }
    }
    const base = [['List my mail', 'L'], ['Quick email', {form:'email', preset:{act:'SMS'}}], ['New email', {form:'email', preset:{act:'SP'}}], ['My aliases', 'AL'], ['Nearest gateway', 'G'], ['Help', 'H'], ['Log off', 'B'], [WL.has ? 'Password saved' : 'Save my password', () => WL.form()]];
    return ctx.length ? ctx.concat([['', null]]).concat(base) : base;
  },
  isStation(call){ return /^[A-Z0-9]{3,6}(-\d{1,2})?$/.test(call) && /\d/.test(call) && !SVC_NAMES[call]; },
  render(c){
    const bar = $('#thrCmds'); if (!bar) return;
    const call = c && c.call, f = call && (this.bars[call] || (this.isStation(call) ? this.station : null));
    this.list = f ? f(c) : [];
    bar.hidden = !this.list.length;
    bar.innerHTML = this.list.map(([label, what, ctx], i) => what === null ? '<span class="sep"></span>' : `<button class="btn sm${ctx ? ' ctx' : ' ghost'}" type="button" data-cmd="${i}" title="${esc(typeof what === 'string' ? 'Sends: '+what : label)}">${esc(label)}</button>`).join('');
    if (!f) { this.closeForm(); $('#thrPass').hidden = true; }
  },
  async run(i){
    const x = this.list[i]; if (!x || !MSG.cur) return; const what = x[1];
    if (typeof what === 'function') return what();
    if (typeof what === 'string') { this.closeForm(); await MSG.send(MSG.cur, what); return; }
    this.openForm(what.form, what.preset);
  },
  // The service's form, in the conversation: the same form the services list used to show.
  async openForm(id, preset){
    $('#thrPass').hidden = true;
    if (id === 'wx' && !SVC.airports && MY.lat != null) { try { SVC.airports = (await api('/api/airports?lat='+MY.lat+'&lon='+MY.lon)).airports || []; } catch(e){ SVC.airports = []; } }
    const host = $('#thrFormHost'), form = $('#svcForm'); if (form.parentNode !== host) { this.home = this.home || form.parentNode; host.appendChild(form); }
    SVC.inline = true; SVC.preset = Object.assign({}, preset || {}); try { SVC.pick(id); } finally { SVC.inline = false; }
    $('#thrForm').hidden = false; const first = $('#svcForm input:not([type=hidden])'); if (first && !first.value && first.offsetParent) setTimeout(() => first.focus(), 30);
  },
  closeForm(){ const form = $('#svcForm'); if (form && this.home && form.parentNode !== this.home) this.home.appendChild(form); if ($('#thrForm')) $('#thrForm').hidden = true; }
};
document.addEventListener('click', e => { const b = e.target.closest('[data-cmd]'); if (b) { e.preventDefault(); CMD.run(+b.dataset.cmd); } });
$('#thrFormCancel').onclick = () => CMD.closeForm();
$('#thrFormSend').onclick = () => SVC.send();
$('#thrForm').addEventListener('keydown', e => { if (e.key==='Escape') CMD.closeForm(); if (e.key==='Enter' && e.target.tagName==='INPUT') { e.preventDefault(); SVC.send(); } });

// Winlink login (3.22): the password is kept encrypted by CommsUnit (not in this page). When WLNK-1 answers something you
// sent with a login challenge (three digits), CommsUnit builds the answer, sends it, and then sends your command again.
const WL = {
  has:false,
  async load(){ try { this.has = !!(await api('/api/winlink')).hasPassword; } catch(e){ QUIET(e); } },
  form(){ CMD.closeForm(); $('#thrPass').hidden = false; $('#wlPass').value = ''; $('#wlState').textContent = this.has ? 'A password is saved.' : 'No password saved.'; $('#wlClear').hidden = !this.has; setTimeout(() => $('#wlPass').focus(), 30); },
  async save(){ try { const r = await api('/api/winlink', {action:'setPassword', password:$('#wlPass').value}); this.has = !!r.hasPassword; $('#wlPass').value = ''; $('#thrPass').hidden = true; toast('Winlink password saved. CommsUnit answers WLNK-1\'s login for you.'); MSG.render(); } catch(e){ $('#wlState').textContent = e.message; } },
  async clear(){ try { const r = await api('/api/winlink', {action:'clear'}); this.has = !!r.hasPassword; $('#thrPass').hidden = true; toast('The saved Winlink password was removed.'); MSG.render(); } catch(e){ toast(e.message, true); } },
  // WLNK-1 logs you out after a while; the next command then gets "Login [123]:" instead of an answer. CommsUnit answers it,
  // holds any multi-part message (an SP or a reply) while it does, and sends that message again from the start once logged in.
  hold:false, chain:null, interrupted:null, waiter:null,
  note(t){ api('/api/winlink', {action:'note', text:t}).catch(() => {}); },
  async onIncoming(c, text){
    if (this.waiter) { const w = this.waiter; this.waiter = null; w(text); }   // WLNK-1's answer to our login
    if (/invalid login/i.test(text)) { this.hold = false; if (this.chain) this.chain.stop = true; this.note('WLNK-1 rejected a login answer: ' + text); return; }
    if (!/login|challenge|password/i.test(text) || /valid|success|accepted|logged in|welcome|expire/i.test(text)) return;
    const all = [...String(text).matchAll(/(?:^|\D)([1-9])([1-9])([1-9])(?!\d)/g)]; if (!all.length) return;
    const ch = all.at(-1).slice(1, 4).join('');
    this.hold = true;
    if (this.chain && !this.chain.stop) { this.chain.stop = true; this.interrupted = this.chain.texts; }   // WLNK-1 dropped what we sent: send it again after login
    try {
      const trigger = [...c.items].reverse().find(x => x.dir==='out' && !x.login && Date.now() - x.ts < 5*60e3);
      if (!trigger) { this.note('WLNK-1 asked for a login (' + ch + ') but nothing was sent to it in the last 5 minutes; not answered'); return; }
      let r; try { r = await api('/api/winlink', {action:'answer', challenge:ch}); } catch(e){ this.note('login answer failed: ' + e.message); toast('Winlink login: '+e.message, true); return; }
      if (r.dup) return;   // another window already answered it
      if (r.noPassword) { toast('WLNK-1 asks for your Winlink password. Save it in Configuration > APRS and Winlink and CommsUnit answers from then on.', true); return; }
      const got = new Promise(res => { this.waiter = res; setTimeout(() => { if (this.waiter === res) { this.waiter = null; res(null); } }, 45000); });
      await MSG.send('WLNK-1', r.response); const it = c.items.at(-1); if (it) { it.login = true; MSG.save(); MSG.render(); }
      const end = performance.now() + 4*60e3; while (it && it.status !== 'ok' && it.status !== 'fail' && performance.now() < end) await new Promise(res => setTimeout(res, 1000));
      if (!it || it.status !== 'ok') { this.note('the login answer to WLNK-1 was not delivered'); return; }
      const reply = await got;
      if (reply && /invalid/i.test(reply)) { toast('WLNK-1 didn\'t accept the login. Check your Winlink password in Configuration > APRS and Winlink.', true); this.interrupted = null; return; }
      this.note('logged in to WLNK-1' + (this.interrupted ? '; sending the held message again' : ''));
      this.hold = false;
      await new Promise(res => setTimeout(res, 2000));
      if (this.interrupted) { const t = this.interrupted; this.interrupted = null; MSG.sendChain('WLNK-1', t); }
      else if (/^(L|R\d+|K\d+|AL|G\d*|H|I|F\d+\s.+|SMS\s.+)$/i.test(trigger.text.trim())) MSG.send('WLNK-1', trigger.text.trim());
    } finally { this.hold = false; }
  }
};
$('#wlSave').onclick = () => WL.save(); $('#wlClear').onclick = () => WL.clear(); $('#wlCancel').onclick = () => { $('#thrPass').hidden = true; };
$('#wlPass').onkeydown = e => { if (e.key==='Enter') { e.preventDefault(); WL.save(); } };
WL.load();

// QRU answers with places sent as objects, not with a message: after you ask, say in its conversation what arrived.
const QRUNOTE = {
  since:0, seen:new Set(),
  asked(){ this.since = Date.now(); this.seen = new Set(); },
  object(name){
    if (!this.since || Date.now() - this.since > 3*60e3 || this.seen.has(name)) return;
    this.seen.add(name); clearTimeout(this.t);
    this.t = setTimeout(() => { const c = MSG.conv('QRU'), n = this.seen.size, note = n+' new place'+(n===1?'':'s')+' arrived on the map after your request ('+[...this.seen].slice(0, 6).join(', ')+(n > 6 ? '…' : '')+').';
      const last = c.items.at(-1); if (last && last.qru) last.text = note; else c.items.push({dir:'in', text:note, ts:Date.now(), qru:true}); MSG.save(); MSG.render(); }, 4000);
  }
};

// Airport weather (METAR) in plain English.
function metarPlain(t){
  const m = String(t).toUpperCase().split(/\s+/), out = [];
  for (const w of m) {
    let x;
    if ((x = /^(\d{3}|VRB)(\d{2,3})(G(\d{2,3}))?KT$/.exec(w))) out.push(+x[2] === 0 ? 'Calm wind' : 'Wind '+(x[1]==='VRB' ? 'variable' : x[1]+'° '+compass(+x[1]))+' at '+(+x[2])+' kn'+(x[4] ? ', gusting '+(+x[4]) : ''));
    else if ((x = /^(M?)(\d+)?\s*(\d\/\d)?SM$/.exec(w)) || (x = /^(M?)(\d+(?:\/\d+)?)SM$/.exec(w))) out.push('Visibility '+(x[1]?'under ':'')+w.replace('SM','').replace(/^M/,'')+' mi');
    else if ((x = /^(FEW|SCT|BKN|OVC|VV)(\d{3})(CB|TCU)?$/.exec(w))) out.push({FEW:'Few clouds',SCT:'Scattered clouds',BKN:'Broken clouds',OVC:'Overcast',VV:'Sky obscured, vertical visibility'}[x[1]]+' at '+(+x[2]*100).toLocaleString()+' ft'+(x[3]==='CB'?' (thunderstorm clouds)':''));
    else if (w==='CLR' || w==='SKC') out.push('Clear skies');
    else if ((x = /^(M?\d{2})\/(M?\d{2})?$/.exec(w))) { const c = s => (s[0]==='M'?-1:1)*+s.replace('M',''); const tc = c(x[1]); out.push('Temperature '+tc+'°C ('+Math.round(tc*9/5+32)+'°F)'+(x[2] ? ', dew point '+c(x[2])+'°C' : '')); }
    else if ((x = /^A(\d{4})$/.exec(w))) out.push('Altimeter '+(+x[1]/100).toFixed(2)+' inHg');
    else if ((x = /^Q(\d{4})$/.exec(w))) out.push('Pressure '+(+x[1])+' hPa');
    else if ((x = /^([-+]|VC)?(MI|BC|PR|DR|BL|SH|TS|FZ)?(DZ|RA|SN|SG|PL|GR|GS|UP|BR|FG|FU|VA|DU|SA|HZ|SQ|FC|SS|DS)+$/.exec(w))) {
      const W = {DZ:'drizzle',RA:'rain',SN:'snow',SG:'snow grains',PL:'ice pellets',GR:'hail',GS:'small hail',UP:'precipitation',BR:'mist',FG:'fog',FU:'smoke',VA:'volcanic ash',DU:'dust',SA:'sand',HZ:'haze',SQ:'squalls',FC:'funnel cloud',SS:'sandstorm',DS:'duststorm'};
      const D = {MI:'shallow ',BC:'patches of ',PR:'partial ',DR:'drifting ',BL:'blowing ',SH:'showers of ',TS:'thunderstorm with ',FZ:'freezing '};
      const pre = x[1]==='-' ? 'Light ' : x[1]==='+' ? 'Heavy ' : x[1]==='VC' ? 'Nearby ' : '';
      const ph = (w.replace(/^([-+]|VC)/,'').replace(/^(MI|BC|PR|DR|BL|SH|TS|FZ)/,'').match(/../g)||[]).map(c => W[c]).filter(Boolean).join(' and ');
      out.push((pre + (D[x[2]]||'') + ph).replace(/^./, c => c.toUpperCase()));
    }
  }
  return out.join(' · ');
}

/* ================================================ GROUPS YOU HOST */
const GRP = {
  st:{groups:[], members:{}, log:{}, replyWindow:[], autoAnswer:true}, editing:null, seen:{},
  async load(){ try { this.seen = JSON.parse(localStorage.getItem('dws.grpSeen')||'{}'); } catch(e){ QUIET(e); } try { this.set(await api('/api/groups')); } catch(e){ QUIET(e); } },
  set(st){
    const before = this.st; this.st = st || this.st;
    $('#aaOn').checked = !!this.st.autoAnswer;
    // a toast for new group messages when you aren't looking at that group
    (this.st.groups||[]).forEach(g => { const l = (this.st.log||{})[g.name]||[], o = ((before.log||{})[g.name]||[]); const last = l.at(-1);
      if (last && o.length && last.ts > (o.at(-1)||{}).ts && last.kind==='in' && MSG.cur !== 'grp:'+g.name) toast('['+g.name+'] '+last.from+': '+last.text); });
    MSG.badge(); MSG.render(); if ($('#grpDlg').classList.contains('show')) this.renderManage();
  },
  members(name){ return Object.entries((this.st.members||{})[name]||{}).map(([call, m]) => Object.assign({call}, m)).sort((a,b) => a.call.localeCompare(b.call)); },
  isReply(call){ return (this.st.replyWindow||[]).includes(call) && (this.st.groups||[]).some(g => !g.paused && ((this.st.members||{})[g.name]||{})[call]); },
  unread(name){ const s = this.seen[name]||0; return ((this.st.log||{})[name]||[]).filter(x => x.kind==='in' && x.ts > s).length; },
  markSeen(name){ const l = (this.st.log||{})[name]||[]; this.seen[name] = l.length ? l.at(-1).ts : Date.now(); try { localStorage.setItem('dws.grpSeen', JSON.stringify(this.seen)); } catch(e){ QUIET(e); } },
  convItems(){
    return (this.st.groups||[]).map(g => { const l = (this.st.log||{})[g.name]||[], last = l.at(-1), n = this.members(g.name).length, u = this.unread(g.name);
      return `<button class="conv grp${MSG.cur==='grp:'+g.name?' on':''}" data-conv="grp:${esc(g.name)}"><b>${esc(g.name)} <span class="tag">${g.paused ? 'paused' : 'group · '+n+' member'+(n===1?'':'s')}</span>${u?`<i class="badge">${u}</i>`:''}</b><span>${last ? esc((last.kind==='sys' ? last.from+' '+last.text : (last.kind==='me' ? 'You: ' : last.from+': ') + last.text)) : 'Hosted by you. No messages yet.'}</span></button>`; }).join('');
  },
  renderThread(name){
    const g = (this.st.groups||[]).find(x => x.name===name); if (!g) { MSG.cur = null; MSG.render(); return; }
    this.markSeen(name); MSG.badge();
    const mem = this.members(name), ago = ts => { const m = Math.round((Date.now()-ts)/60000); return m < 1 ? 'just now' : m < 60 ? m+' min ago' : Math.round(m/60)+' h ago'; };
    $('#thrCall').textContent = name; $('#thrInfo').textContent = 'Group you host · members message '+name+' · '+(g.paused ? 'paused' : (g.open ? 'open to anyone' : 'closed'));
    $('#thrVia').style.display = 'none'; $('#thrDelete').style.display = ''; $('#thrDelete').textContent = 'Group settings';
    $('#thrText').disabled = $('#thrSend').disabled = !!g.paused; $('#thrText').placeholder = 'Message to everyone in '+name;
    const l = (this.st.log||{})[name]||[];
    $('#bubbles').innerHTML = `<div class="grpmem"><b>${mem.length} member${mem.length===1?'':'s'}</b>${mem.map(m => `<span class="chip" title="Joined ${new Date(m.joined).toLocaleString()}">${esc(m.call)} <small>${m.via==='is'?'internet':'radio'} · ${ago(m.last)}</small><button class="x" data-grprm="${esc(name)}|${esc(m.call)}" aria-label="Remove ${esc(m.call)}">✕</button></span>`).join('') || '<span class="small muted">Nobody yet. Stations join by sending CI or J to '+esc(name)+'.</span>'}</div>`
      + (l.length ? l.map(x => x.kind==='sys' ? `<div class="sysline">${esc(x.from)} ${esc(x.text)} · ${new Date(x.ts).toLocaleTimeString([], {hour:'2-digit', minute:'2-digit'})}</div>`
        : `<div class="bub${x.kind==='me'?' me':''}">${x.kind==='me' ? '' : `<b class="who">${esc(x.from)}</b> `}${esc(x.text)}<small>${new Date(x.ts).toLocaleString([], {month:'short', day:'numeric', hour:'2-digit', minute:'2-digit'})}</small></div>`).join('') : '<div class="empty">Messages to '+esc(name)+' show here and go out to every member, from your callsign labeled ['+esc(name)+'].</div>');
    $('#bubbles').scrollTop = 1e9;
  },
  async post(name, text){ try { this.set(await api('/api/groups', {action:'post', name, text})); } catch(e){ toast(e.message, true); } },
  async remove(name, call){ if (!await ASK.yes('Remove '+call+' from '+name+'? They\'ll get a message saying so.')) return; try { this.set(await api('/api/groups', {action:'remove', name, call})); } catch(e){ toast(e.message, true); } },
  // ---- settings dialog
  manage(name){ this.draft = JSON.parse(JSON.stringify(this.st.groups||[])).map(g => Object.assign(g, {was:g.name})); this.editing = name || (this.draft[0]||{}).name || null; SAVE.dirty($('#grpSave'), false); $('#grpDlg').classList.add('show'); this.renderManage(); },
  renderManage(){
    const d = this.draft||[];
    $('#grpList').innerHTML = d.map((g,i) => `<button class="svcitem${i===this.idx()?' on':''}" data-grpedit="${i}">${esc(g.name||'(new group)')}${g.paused?' <small class="muted">paused</small>':''}</button>`).join('') + '<button class="btn sm" id="grpAdd" style="margin:10px">Add a group</button>';
    $('#grpAdd').onclick = () => { this.read(); d.push({name:'', welcome:'', open:true, allow:'', via:'both', hours:12, max:20, paused:false, was:''}); this.editing = d.length-1; this.renderManage(); setTimeout(() => $('#gName').focus(), 30); };
    const g = d[this.idx()];
    $('#grpEdit').innerHTML = !g ? '<p class="hint">No groups. Add one to host it from this station.</p>' : `<div class="fields">
      <div class="field"><label class="l" for="gName">Group name</label><input id="gName" maxlength="9" style="text-transform:uppercase" value="${esc(g.name)}" placeholder="KITSAPDEM"><span class="hint">Up to 9 letters and numbers. Members send their messages to this name.</span></div>
      <div class="field"><label class="l" for="gVia">Send by</label><select id="gVia"><option value="both">Radio and internet</option><option value="rf">Radio only</option><option value="is">Internet only</option></select></div>
      <div class="field wide"><label class="l" for="gWelcome">Welcome line</label><input id="gWelcome" maxlength="67" value="${esc(g.welcome)}" placeholder="${esc((g.name||'GROUP')+': CI or J joins, CO or U leaves, other text goes to all.')}"><span class="hint">Sent to each station that joins. Up to 67 characters.</span></div>
      <div class="field"><label class="l" for="gOpen">Who can join</label><select id="gOpen"><option value="1">Anyone</option><option value="0">Only callsigns on my list</option></select></div>
      <div class="field" id="gAllowF"><label class="l" for="gAllow">My list</label><textarea id="gAllow" rows="3" class="mono" placeholder="KF7ABC N7XYZ">${esc(g.allow||'')}</textarea><span class="hint">Callsigns, separated by spaces or lines. A callsign without SSID allows all of its SSIDs.</span></div>
      <div class="field"><label class="l" for="gHours">Drop members after (hours quiet)</label><input id="gHours" type="number" min="1" max="72" value="${esc(g.hours)}"></div>
      <div class="field"><label class="l" for="gMax">Most members</label><input id="gMax" type="number" min="1" max="50" value="${esc(g.max)}"></div>
      <label class="check"><input type="checkbox" id="gPaused"${g.paused?' checked':''}> Paused (ignore messages to this group)</label></div>
      <p class="hint" style="margin-top:12px">Members send: <span class="mono">J</span> or <span class="mono">CI</span> to join, <span class="mono">U</span> or <span class="mono">CO</span> to leave, <span class="mono">L</span> or <span class="mono">?</span> for the member list, and anything else to message everyone. Each message goes out from your callsign, labeled [${esc(g.name||'NAME')}], with acknowledgements and retries. Up to 6 messages per member per 10 minutes.</p>
      <div class="row" style="margin-top:10px"><button class="btn sm ghost" id="gDelete">Delete this group</button></div>`;
    if (g) { $('#gVia').value = g.via||'both'; $('#gOpen').value = g.open===false ? '0' : '1'; const vis = () => { $('#gAllowF').style.display = $('#gOpen').value==='0' ? '' : 'none'; }; vis(); $('#gOpen').onchange = vis;
      $('#gDelete').onclick = async () => { if (!await ASK.yes('Delete the group '+(g.name||'')+'? Its members won\'t get any more messages.')) return; d.splice(this.idx(), 1); this.editing = 0; this.renderManage(); }; }
  },
  idx(){ const d = this.draft||[]; if (typeof this.editing === 'number') return Math.min(this.editing, d.length-1); const i = d.findIndex(g => g.name===this.editing); return i < 0 ? 0 : i; },
  read(){ const d = this.draft||[], g = d[this.idx()]; if (!g || !$('#gName')) return;
    Object.assign(g, {name:$('#gName').value.trim().toUpperCase(), via:$('#gVia').value, welcome:$('#gWelcome').value.trim(), open:$('#gOpen').value==='1', allow:$('#gAllow').value.trim().toUpperCase(), hours:+$('#gHours').value||12, max:+$('#gMax').value||20, paused:$('#gPaused').checked}); },
  async saveManage(){
    this.read();
    try { this.set(await api('/api/groups', {action:'save', groups:this.draft})); $('#grpDlg').classList.remove('show'); toast('Groups saved.'); }
    catch(e){ const b = $('#grpSave'); if (!b.classList.contains('blocked')) SAVE.block(b, e.message); }
  }
};
document.addEventListener('click', e => {
  const r = e.target.closest('[data-grprm]'); if (r) { e.preventDefault(); const [n, c] = r.dataset.grprm.split('|'); GRP.remove(n, c); return; }
  const ed = e.target.closest('[data-grpedit]'); if (ed) { e.preventDefault(); GRP.read(); GRP.editing = +ed.dataset.grpedit; GRP.renderManage(); }
});
$('#grpSave').onclick = () => GRP.saveManage();
$('#grpClose').onclick = () => $('#grpDlg').classList.remove('show');
$('#grpDlg').addEventListener('keydown', e => { if (e.key==='Escape') $('#grpDlg').classList.remove('show'); });
$('#aaOn').onchange = async () => { try { GRP.set(await api('/api/groups', {action:'autoAnswer', on:$('#aaOn').checked})); toast($('#aaOn').checked ? 'Queries to your callsign will be answered automatically.' : 'Automatic answers are off.'); } catch(e){ toast(e.message, true); } };
/* ================================================ GROUPS PAGE (find, join, chat; and the groups you host) */
// ANSRVR (worldwide, persistent) has turned off its full group list, so "Find a group" combines CQSRVR's active
// groups (it still answers "?": "NAME with N members"), a directory of well-known groups, and "Check a group".
const GROUPS = {
  known:[['SKYWARN','Severe weather spotters'],['SATERN','Salvation Army Team Emergency Radio Network'],['AMSAT','Amateur satellite operators'],['JOTA','Jamboree on the Air (Scouts)'],['SCOUTS','Scouting radio'],['SCR','School Club Roundup'],['FD','ARRL Field Day']],
  cq:null, cqAsked:0, checks:{}, lAnswer:'', lAsked:0,
  mine(){ let j = {}; try { j = JSON.parse(localStorage.getItem('dws.ans')||'{}'); } catch(e){ QUIET(e); }
    Object.keys(j).forEach(k => { if (typeof j[k] === 'number') j[k] = {server:'ANSRVR', last:j[k]}; }); return j; },
  saveMine(j){ try { localStorage.setItem('dws.ans', JSON.stringify(j)); } catch(e){ QUIET(e); } },
  dir(){ let d = []; try { d = JSON.parse(localStorage.getItem('dws.grpDir')||'[]'); } catch(e){ QUIET(e); } return this.known.concat(d.map(x => [x[0], x[1]||'Added by you', true])); },
  via(){ return ISTX.ready() ? 'is' : 'rf'; },
  can(){ if (ISTX.ready() || RFON()) return true; toast('Turn on Transmit to APRS-IS in Configuration (or start APRS) to reach the group servers.', true); return false; },
  ask(server, text){ MSG.conv(server).via = this.via(); MSG.save(); return MSG.send(server, text); },
  open(){ $('#groupsDlg').classList.add('show'); this.render(); },
  close(){ $('#groupsDlg').classList.remove('show'); },
  join(name, server){ if (!this.can()) return; name = name.toUpperCase(); const j = this.mine(); j[name] = {server:server||'ANSRVR', last:Date.now()}; this.saveMine(j); this.ask(server||'ANSRVR', 'J '+name); MSG.conv('ans:'+name); MSG.save(); toast('Joining '+name+'. The answer shows in the '+(server||'ANSRVR')+' conversation; group messages get their own chat.'); this.render(); MSG.render(); },
  async leave(name){ const j = this.mine(), g = j[name]; if (!g) return; if (!await ASK.yes('Leave '+name+'?')) return; if (this.can()) this.ask(g.server, 'U '+name); delete j[name]; this.saveMine(j); this.render(); MSG.render(); },
  refreshCq(){ if (!this.can()) return; this.cq = null; this.cqAsked = Date.now(); this.ask('CQSRVR', '?'); this.render(); },
  check(name){ name = (name||'').trim().toUpperCase(); if (!/^[A-Z0-9-]{1,9}$/.test(name)) { toast('Group names are up to 9 letters and numbers.', true); return; } if (!this.can()) return; this.checks[name] = {asked:Date.now(), answer:null}; this.ask('ANSRVR', '? '+name); this.render(); },
  checkMine(){ if (!this.can()) return; this.lAnswer = ''; this.lAsked = Date.now(); this.ask('ANSRVR', 'L'); this.render(); },
  addDir(name, desc){ name = (name||'').trim().toUpperCase(); if (!/^[A-Z0-9-]{1,9}$/.test(name)) { toast('Group names are up to 9 letters and numbers.', true); return; }
    let d = []; try { d = JSON.parse(localStorage.getItem('dws.grpDir')||'[]'); } catch(e){ QUIET(e); } if (!d.some(x => x[0]===name) && !this.known.some(x => x[0]===name)) d.push([name, (desc||'').trim()]);
    try { localStorage.setItem('dws.grpDir', JSON.stringify(d)); } catch(e){ QUIET(e); } this.render(); },
  rmDir(name){ let d = []; try { d = JSON.parse(localStorage.getItem('dws.grpDir')||'[]'); } catch(e){ QUIET(e); } d = d.filter(x => x[0]!==name); try { localStorage.setItem('dws.grpDir', JSON.stringify(d)); } catch(e){ QUIET(e); } this.render(); },
  // Answers from the servers, seen by MSG.onPacket.
  onReply(from, text){
    if (from === 'CQSRVR' && this.cqAsked && Date.now() - this.cqAsked < 120e3) {
      if (/no active groups/i.test(text)) this.cq = this.cq || [];
      else { let m, re = /([A-Z0-9-]{1,9})\s+with\s+(\d+)\s+members?/gi; this.cq = this.cq || []; while ((m = re.exec(text))) if (!this.cq.some(x => x[0]===m[1].toUpperCase())) this.cq.push([m[1].toUpperCase(), +m[2]]); }
      this.render();
    }
    if (from === 'ANSRVR') {
      Object.entries(this.checks).forEach(([n, c]) => { if (!c.answer && Date.now() - c.asked < 120e3 && new RegExp('\\b'+n.replace(/-/g,'\\-')+'\\b','i').test(text)) { c.answer = text; } });
      if (this.lAsked && Date.now() - this.lAsked < 120e3 && !Object.values(this.checks).some(c => c.answer === text)) this.lAnswer = (this.lAnswer ? this.lAnswer + ' ' : '') + text;
      this.render();
    }
  },
  // A message relayed to you from a group you joined: "CQ GROUP text" (CQSRVR) or "N:GROUP text" (ANSRVR).
  groupOf(text){ const m = /^(?:CQ\s+|N:\s*)([A-Z0-9-]{1,9})\s+([\s\S]+)$/i.exec(text||''); if (!m) return null; const g = m[1].toUpperCase(); return this.mine()[g] ? {group:g, text:m[2].trim()} : null; },
  ago(t){ const m = Math.round((Date.now()-t)/60000); return m < 1 ? 'just now' : m < 60 ? m+' min ago' : m < 2880 ? Math.round(m/60)+' h ago' : Math.round(m/1440)+' days ago'; },
  render(){
    if (!$('#groupsDlg').classList.contains('show')) return;
    const mine = this.mine(), joinBtn = (n, s) => mine[n] ? `<span class="small muted">Joined</span>` : `<button class="btn sm" data-gjoin="${esc(n)}" data-gsrv="${s}">Join</button>`;
    const cq = this.cq === null ? (this.cqAsked && Date.now()-this.cqAsked < 120e3 ? '<p class="small muted">Asking CQSRVR…</p>' : '<p class="small muted">Not checked yet.</p>')
      : this.cq.length ? this.cq.map(([n, c]) => `<div class="grow"><b>${esc(n)}</b><span class="small muted">${c} member${c===1?'':'s'} · CQSRVR</span>${joinBtn(n,'CQSRVR')}</div>`).join('') : '<p class="small muted">None right now. CQSRVR groups are mostly for short events like Field Day.</p>';
    const host = (GRP.st.groups||[]);
    $('#groupsBody').innerHTML = `
      <section><h2>My groups</h2>
        ${Object.keys(mine).length ? Object.entries(mine).sort().map(([n, g]) => `<div class="grow"><b>${esc(n)}</b><span class="small muted">${esc(g.server)} · renewed ${this.ago(g.last)}</span><button class="btn sm" data-gchat="${esc(n)}">Open chat</button><button class="btn sm ghost" data-gleave="${esc(n)}">Leave</button></div>`).join('') : '<p class="small muted">You haven\'t joined any groups from this CommsUnit. Find one below.</p>'}
        <div class="row" style="gap:8px;margin-top:8px"><button class="btn sm ghost" id="gCheckMine">Check with ANSRVR</button><span class="small muted">${this.lAsked && !this.lAnswer && Date.now()-this.lAsked < 120e3 ? 'Asking…' : this.lAnswer ? 'ANSRVR says: '+esc(this.lAnswer) : 'Asks ANSRVR which groups it has you in.'}</span></div>
        <p class="hint" style="margin:6px 0 0">Memberships lapse after 12 hours on the servers; CommsUnit renews yours every 11 hours while it's running.</p></section>
      <section><h2>Find a group</h2>
        <h3>Check a group</h3>
        <div class="inline" style="max-width:420px"><input id="gCheckName" placeholder="Group name, e.g. SKYWARN" style="text-transform:uppercase" maxlength="9"><button class="btn sm" id="gCheck">Check</button></div>
        ${Object.entries(this.checks).reverse().slice(0,4).map(([n, c]) => `<div class="grow"><b>${esc(n)}</b><span class="small muted">${c.answer ? 'ANSRVR: '+esc(c.answer) : Date.now()-c.asked < 120e3 ? 'Asking ANSRVR…' : 'No answer'}</span>${joinBtn(n,'ANSRVR')}</div>`).join('')}
        <h3>Event groups on CQSRVR</h3>${cq}
        <button class="btn sm ghost" id="gCq" style="margin-top:4px">Check CQSRVR now</button>
        <h3>Well-known groups</h3>
        ${this.dir().map(([n, d, own]) => `<div class="grow"><b>${esc(n)}</b><span class="small muted">${esc(d)} · ANSRVR</span>${own ? `<button class="btn sm ghost" data-gdirrm="${esc(n)}" aria-label="Remove ${esc(n)} from the list">Remove</button>` : ''}<button class="btn sm ghost" data-gcheck="${esc(n)}">Check</button>${joinBtn(n,'ANSRVR')}</div>`).join('')}
        <div class="inline" style="max-width:560px;margin-top:8px"><input id="gDirName" placeholder="Add a group to this list" style="text-transform:uppercase" maxlength="9"><input id="gDirDesc" placeholder="What it's for (optional)"><button class="btn sm" id="gDirAdd">Add</button></div>
        <p class="hint" style="margin:6px 0 0">ANSRVR has turned off its full list of groups, so this list is a starting point. Groups are only active while people are in them.</p></section>
      <section><h2>Groups you host</h2>
        ${host.length ? host.map(g => { const n = GRP.members(g.name).length; return `<div class="grow"><b>${esc(g.name)}</b><span class="small muted">${g.paused ? 'paused' : n+' member'+(n===1?'':'s')+' · '+(g.open?'open':'closed')} · stations message ${esc(g.name)}</span><button class="btn sm" data-ghost="${esc(g.name)}">Open chat</button><button class="btn sm ghost" data-ghostset="${esc(g.name)}">Settings</button></div>`; }).join('') : '<p class="small muted">None.</p>'}
        <button class="btn sm ghost" id="gHostNew" style="margin-top:6px">Host a new group</button></section>`;
    $('#gCheck').onclick = () => this.check($('#gCheckName').value); $('#gCheckName').onkeydown = e => { if (e.key==='Enter') this.check($('#gCheckName').value); };
    $('#gCq').onclick = () => this.refreshCq(); $('#gCheckMine').onclick = () => this.checkMine();
    $('#gDirAdd').onclick = () => this.addDir($('#gDirName').value, $('#gDirDesc').value);
    $('#gHostNew').onclick = () => { this.close(); GRP.manage(); setTimeout(() => $('#grpAdd') && $('#grpAdd').click(), 50); };
  }
};
document.addEventListener('click', e => {
  const t = e.target.closest('[data-gjoin],[data-gleave],[data-gchat],[data-gcheck],[data-gdirrm],[data-ghost],[data-ghostset]'); if (!t || !t.closest('#groupsDlg')) return;
  e.preventDefault(); const d = t.dataset;
  if (d.gjoin) GROUPS.join(d.gjoin, d.gsrv);
  else if (d.gleave) GROUPS.leave(d.gleave);
  else if (d.gcheck) GROUPS.check(d.gcheck);
  else if (d.gdirrm) GROUPS.rmDir(d.gdirrm);
  else if (d.gchat) { GROUPS.close(); go('messages'); MSG.conv('ans:'+d.gchat); MSG.cur = 'ans:'+d.gchat; MSG.render(); }
  else if (d.ghost) { GROUPS.close(); go('messages'); MSG.cur = 'grp:'+d.ghost; MSG.render(); }
  else if (d.ghostset) { GROUPS.close(); GRP.manage(d.ghostset); }
});
$('#groupsOpen').onclick = () => GROUPS.open();
// Bulletins: heard by radio and internet, and your own on a repeat schedule
const BLN = {
  data:{heard:[], mine:[]}, seen:(() => { try { return +localStorage.getItem('dws.blnSeen') || 0; } catch(e){ return 0; } })(),
  markSeen(){ this.seen = Date.now(); try { localStorage.setItem('dws.blnSeen', this.seen); } catch(e){ QUIET(e); } },
  async load(){ try { this.data = await api('/api/bulletins'); } catch(e){ return; } this.render(); },
  label(to){ const m = /^BLN([0-9A-Z])(.*)$/.exec(to) || []; return (/[A-Z]/.test(m[1]||'') ? 'Announcement ' : 'Bulletin ') + (m[1]||'') + (m[2] ? ' · group ' + m[2] : ''); },
  render(){
    const fresh = this.data.heard.filter(b => b.first > this.seen).length;
    $('#blnCnt').textContent = fresh ? fresh : '';
    if (!$('#blnDlg').classList.contains('show')) return;
    $('#blnHeard').innerHTML = this.data.heard.length ? this.data.heard.map(b => `<div class="blnrow"><div class="row" style="gap:8px"><b>${esc(b.from)}</b><span class="muted">${esc(this.label(b.to))}</span><span class="muted" style="margin-left:auto">${esc(fmtTime(b.last))} · ${b.via === 'both' ? 'radio and internet' : b.via === 'rf' ? 'radio' : 'internet'}</span></div><div>${esc(b.text)}</div></div>`).join('')
      : '<span class="muted">No bulletins heard in the last 48 hours.</span>';
    $('#blnMine').innerHTML = this.data.mine.length ? '<div class="muted" style="margin-bottom:4px">Yours</div>' + this.data.mine.map(b => `<div class="row" style="gap:8px;padding:3px 0"><span class="mono">${esc(b.to)}</span><span>${esc(b.text)}</span><span class="muted">sent ${b.sent}×, until ${esc(fmtTime(b.until))}</span><button class="btn sm ghost" data-blnstop="${esc(b.to)}" type="button" style="margin-left:auto">Stop</button></div>`).join('') : '';
  },
  open(){ $('#blnDlg').classList.add('show'); this.markSeen(); this.render(); this.load(); },
  async send(){
    try { this.data = await api('/api/bulletins', {line:$('#blnLine').value, group:$('#blnGroup').value.trim(), text:$('#blnText').value, via:$('#blnVia').value, every:+$('#blnEvery').value, hours:+$('#blnHours').value});
      $('#blnText').value = ''; this.render(); toast('Bulletin sending.'); } catch(e){ toast(e.message, true); }
  }
};
$('#blnOpen').onclick = () => BLN.open();
$('#blnClose').onclick = () => { $('#blnDlg').classList.remove('show'); BLN.markSeen(); BLN.render(); };
$('#blnSend').onclick = () => BLN.send();
setTimeout(() => { try { $('#blnVia').value = ISTX.ready() ? 'both' : 'rf'; } catch(e){ QUIET(e); } }, 3000);
document.addEventListener('click', async e => { const b = e.target.closest('[data-blnstop]'); if (!b) return; try { BLN.data = await api('/api/bulletins', {remove:b.dataset.blnstop}); BLN.render(); } catch(x){ toast(x.message, true); } });
setTimeout(() => BLN.load(), 2000);
$('#groupsClose').onclick = () => GROUPS.close();
$('#groupsDlg').addEventListener('keydown', e => { if (e.key==='Escape') GROUPS.close(); });
setInterval(() => GROUPS.render(), 30e3);

