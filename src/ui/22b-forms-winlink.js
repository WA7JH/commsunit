// 3.73.0: the forms that both CommsUnit and Winlink Express have. Each one is filled in here and goes out as Winlink's own
// attachment (RMS_Express_Form_*.xml), so Winlink Express opens it as its form; one that comes in opens here.
// v: Winlink's page for reading it. t: Winlink's names for its template, left out of the list of forms. f: our box to its box, or
// a date and time to two boxes. j: one of its boxes from several of ours. c: check boxes. tb: tables; # is the row, i our columns,
// at the rows by position, free the lines for positions Winlink's form doesn't name.
const WLMAP = (() => {
  const P = {'2df':'DateFrom', '2dt':'DateTo', '2tf':'TimeFrom', '2tt':'TimeTo'}, L = 'ABCDEFGHIJKLMNOPQRSTUVWXY'.split(''), one = a => a.map(v => ['', [v]]);
  const yes = v => ({v, o:{Yes:'YES', No:'NO'}});
  return {
    '201':{v:'ICS201 Incident Briefing viewer.html', t:['ICS201 Incident Briefing'], f:{'1':'Incident_Name', '2':'IncidentNumber', '3d':'DateFrom', '3t':'TimeFrom', '5':'HealthBriefing', '7':'Objectives', '6n':'Prepedby', '6p':'Position', '6s':'Prepsig', '6dt':'prepDateTime'},
      tb:{'8':{n:20, c:['ActivityTime#', 'Activities#']}, '10':{n:15, c:['Resource#', 'ResID#', 'OrderT#', 'ETA#', 'Tcbox#', 'ResNotes#']},
        '9':{at:{'Incident Commander(s)':['icA1'], 'Liaison Officer':['A5'], 'Safety Officer':['A6'], 'Public Information Officer':['A7'], 'Planning Section Chief':['A7A'], 'Operations Section Chief':['A16'], 'Finance/Admin Section Chief':['A21'], 'Logistics Section Chief':['A26']}, free:[['A17'], ['A18'], ['A19a'], ['A19'], ['A20'], ['A0'], ['A8'], ['A9'], ['A11'], ['A12']]}}},
    '202':{v:'ICS202_Incident_Objectives_Viewer.html', t:['ICS202 Incident Objectives'], f:{'1':'IncidentName', ...P, '3':'Objectives', '4':'Emphais', '4g':'SitAwareness', '5l':'PlansAt', '7n':'Prepedby', '8n':'ApprovedName', '8s':'ApprovedSig', '8dt':'DateTime'}, j:{Prepsig:{k:['7s', '7dt'], s:', '}},
      c:{'5':yes('PlanNeeded'), '6':{m:{'ICS 203':'fld1', 'ICS 204':'fld2', 'ICS 205':'fld3', 'ICS 205A':'fld4', 'ICS 206':'fld5', 'ICS 207':'fld6', 'ICS 208':'fld7', 'Map/Chart':'fld8', 'Weather Forecast/Tides/Currents':'fld9', 'Other Attachments':'AddedOthers'}}}},
    '203':{v:'ICS203 Org Assignment Viewer.html', t:['ICS203 Organizational Assignment'], f:{'1':'Incidentname', ...P, '9dt':'PreparedDate'}, j:{PreparedBY:{k:['9n', '9s'], s:' / '}},
      tb:{'3':{at:{'IC/UCs':['A1'], 'Deputy':['A6'], 'Safety Officer':['A7'], 'Public Info. Officer':['A8'], 'Liaison Officer':['A9']}, free:[['A2', 'A3'], ['A4', 'A5']]},
        '4':{rows:[1, 3, 5, 7, 9, 11].map(n => ['B' + n, 'B' + (n + 1)])},
        '5':{at:{'Chief':['C1'], 'Deputy':['C2'], 'Resources Unit':['C3'], 'Situation Unit':['C4'], 'Documentation Unit':['C5'], 'Demobilization Unit':['C6'], 'Technical Specialists':['C7']}, free:[['C8', 'C9'], ['C10', 'C11'], ['C12', 'C13']]},
        '6':{at:{'Chief':['D1'], 'Deputy':['D2'], 'Support Branch Director':['D3'], 'Supply Unit':['D4'], 'Facilities Unit':['D5'], 'Ground Support Unit':['D6'], 'Service Branch Director':['D7'], 'Communications Unit':['D8'], 'Medical Unit':['D9'], 'Food Unit':['D10']}},
        '7':{at:{'Chief':['E1'], 'Deputy':['E3'], 'Staging Area':['E8'], 'Branch Director':['F1', 'G1', 'H1'], 'Division/Group':['F5', 'F7', 'F9', 'F11', 'F13', 'G5', 'G7', 'G9', 'G11', 'G13', 'H5', 'H7', 'H9', 'H11', 'H13'], 'Air Operations Branch Director':['H15']}, free:[['H18', 'H19'], ['E5', 'E6']]},
        '8':{at:{'Chief':['I1'], 'Deputy':['I2'], 'Time Unit':['I3'], 'Procurement Unit':['I4'], 'Comp/Claims Unit':['I5'], 'Cost Unit':['I6']}}}},
    '204':{v:'ICS204_Viewer.html', t:['ICS204 Assignment List'], f:{'1':'Incident_Name', ...P, '3':'branch', '6':'Workassign', '7':'SpecialINSTRUCTION', '9p':'PreparedTitle', '9dt':'PrepareDateTime'}, j:{PreparedName:{k:['9n', '9s'], s:' / '}},
      tb:{'4':{at:{'Operations Section Chief':['opschief'], 'Branch Director':['BranchDirector'], 'Division/Group Supervisor':['DivSupervisor']}}, '5':{n:10, c:['Resource#', 'Leader#', 'Cntpeople#', 'Contact#', 'location#']}, '8':{n:4, c:['Comm#a', 'Comm#b']}}},
    '205':{v:'ICS205 Radio Plan_Viewer.html', t:['ICS205 Radio Plan'], f:{'1':'Incident_Name', '2':'ActivityDateTime2', '3df':'DateFrom', '3dt':'DateTo', '3tf':'TimeFrom', '3tt':'TimeTo', '5':'SpecialInstructions', '6dt':'ActivityDateTime1'}, j:{PreparedName:{k:['6n', '6s'], s:' / '}},
      tb:{'4':{n:10, c:['ZoneGrp#', 'Ch#', 'Function#', 'ChannelName#', 'Assignment#', {nw:['RX#', 'NWMode#']}, 'RXTone#', {nw:['TX#', 'TNWMode#']}, 'TXTone#', 'Mode#', 'Remarks#']}}},
    '205A':{v:'ICS205A_Viewer.html', t:['ICS205A Communications List'], f:{'1':'Incident_Name', ...P, '4dt':'ActivityDateTime1'}, j:{PreparedName:{k:['4n', '4p', '4s'], s:' / '}}, tb:{'3':{n:20, c:['Assignment#', 'Name#', 'Method#']}}},
    '206':{v:'ICS206_Viewer.html', t:['ICS206 Medical Plan'], f:{'1':'Incident_Name', ...P, '6':'Procedures', '8dt':'approvedatetime'}, j:{Prepared_By:{k:['7n', '7s'], s:' / '}, Review_By:{k:['8n', '8s'], s:' / '}},
      tb:{'3':{n:5, c:['Med_Sta#', 'Med_Loc#', 'Med_contact#', 'Med_Line#']}, '4':{n:4, c:['Amb_Name#', 'Amb_Info#', 'Amb_contact#', 'Amb_Line#']}, '5':{n:5, c:['Hosp_Name#', 'Hosp_Ad#', 'Hosp_Ph#', 'airtime#', 'groiundtime#', 'HosTrama#', 'burn#', 'heli#'], more:{'HosTrama#':'hoslevel#'}}}},
    '208':{v:'ICS208_Safety Message_Plan _Viewer.html', t:['ICS208 Safety Message Plan'], f:{'1':'IncidentName', ...P, '3':'Objectives', '4l':'PlansAt', '5n':'Prepedby', '5p':'Position', '5s':'Prepsig', '5dt':'DateTime'}, c:{'4':yes('PlanNeeded')}},
    '210':{v:'ICS210_Viewer.html', t:['ICS210 Resource Status Change'], f:{'1':'Incident_Name', '2':'FormTitle', '8':'Comments', '9dt':'TimeDate'}, j:{PreparedName:{k:['9n', '9p', '9s'], s:' / '}}, tb:{'3':{n:20, c:['Res#', 'Sta#', 'Fro#', 'To#', {dt:['Date#', 'Time#']}]}}},
    '213':{v:'ICS213_Initial_Viewer.html', r:'ICS213_SendReply.0', rv:'ICS213_SendReply_Viewer.html', t:['ICS213 General Message'], f:{'1':'inc_name', '2':'to_name', '3':'fm_name', '4':'Subjectline', '5':'Mdate', '6':'Mtime', '7':'Message', '8p':'Approved_PosTitle'}, j:{Approved_Name:{k:['8n', '8s'], s:' / '}},
      rf:{'9':'reply', '10p':'rply_Position', '10dt':'rply_dtm'}, rj:{rply_by:{k:['10n', '10s'], s:' / '}}},
    '213RR':{v:'ICS213RR_Viewer.html', t:['ICS213RR Resource Request Message'], f:{'1':'IncName', '2':'ActivityDateTime1', '3':'ReqNum', '5':'Delivery', '6':'Subs1', '7n':'ReqName', '9':'SecApp', '10':'LogNum', '11':'SupInfo', '12':'SupName', '13':'Notes', '14':'AuthSig', '14dt':'ActivityDateTime2', '16':'FinComm', '17':'FinRepName', '17dt':'ActivityDateTime3'},
      c:{'8':{v:'Priority', o:{Urgent:'URGENT', Routine:'Routine', Low:'Low'}}, '15':{v:'OrderBy', o:{SPUL:'SPUL', PROC:'PROC'}}}, tb:{'4':{n:8, c:['Qty#', 'Kind#', 'Type#', 'Item#', 'ReqDateTime#', 'EstDateTime#', 'Cost#']}}},
    '214':{v:'ICS214_Viewer.html', t:['ICS214 Activity Log'], f:{'1':'Incident_Name', '3':'Name', '4':'ICS_Position', '5':'Home_Agency'}, j:{DateTimeFrom:{k:['2df', '2tf'], s:' '}, DateTimeTo:{k:['2dt', '2tt'], s:' '}, PreparedName:{k:['8n', '8p', '8s', '8dt'], s:' / '}},
      tb:{'6':{n:8, c:['Name#', 'ICS_Position#', 'Home_Agency#']}, '7':{n:24, c:['ActivityDateTime#', 'Activities#']}}},
    '215A':{v:'ICS215A_Incident-Safety Analysis_viewer.html', t:['ICS215A Incident Safety Analysis'], f:{'1':'IncidentName', '2':'IncidentNumber', '3':['PreparedDate', 'PreparedTime'], '4f':['DateFrom', 'TimeFrom'], '4t':['DateTo', 'TimeTo'], '6n':'Prepedby', '6s':'Prepsig', '7n':'Prepedbychief', '7s':'OpsChiefpsig', '7dt':'Formdatetime'}, tb:{'5':{n:15, c:['area#', 'hazard#', 'Mitigtion#']}}},
    '217A':{v:'ICS217A_Viewer.html', t:['ICS217A Communications Worksheet'], f:{'1':'Incident', '2':'ActivityDateTime1', '3':'Bands', '4':'Description'}, tb:{'5':{n:20, c:[{no:1}, 'ChConfig#', 'ChName#', 'Users#', {nw:['RxFreq#', 'NWMode#']}, 'RxTone#', {nw:['TxFreq#', 'TNWMode#']}, 'TxTone#', 'Mode#', 'Remarks#']}}},
    '309':{v:'Form-309_Viewer.html', t:['Form-309 Communications Log'], f:{'1':'TaskName', '3':'Title', '4c':'OperId', '7':'ActivityDateTime1'}, j:{OpPer:{k:['2f', '2t'], s:' to '}, OpName:{k:['4n', '6'], s:' / prepared by '}}, tb:{'5':{n:30, c:['Time#', {i:[1, 2], v:'From#', s:' #'}, {i:[3, 4], v:'To#', s:' #'}, {i:[5], v:'Sub#'}]}}},
    'NETLOG':{v:'Radio Net Log Viewer.html', t:['Radio Net Log'], f:{'1':'Incident_Name', 'freq':'Title', ...P, '3':'NCS', '4':'BackupNCS', '6':'Comments'}, tb:{'5':{rows:L.map(x => [1, 2, 3, 4, 5].map(n => x + n))}}},
    'EMD078':{v:'Emergency_Workers_Activity_WA_Viewer.html', t:['WA Emergency Workers Activity'], f:{'cty':'County', 'msn':'MisNum', '1':'MisName', 'df':'DateFrom', 'dt':'DateTo', 'unit':'UnitName', 'addr':'UnitAdd', 'd1':'Date1', 'd2':'Date2', 'tp':'TotPers', 'th':'TotHrs', 'tm':'TotMil'}, j:{Approv:{k:['sn', 'ss'], s:' / '}},
      tb:{'tbl':{n:24, c:[{i:[0, 2], v:'Name#', s:' - '}, {i:[1], v:'Card#'}, {i:[3], v:'TimeI#A'}, {i:[4], v:'TimeO#A'}, {i:[5], v:'TimeI#B'}, {i:[6], v:'TimeO#B'}, {i:[7], v:'Hours#'}, {i:[8], v:'Miles#'}]}}}
  };
})();
const WLX = {
  // Winlink's own housekeeping: not something the sender filled in
  OWN:/^(msg.*|themsgsender|templateversion|parseme\d*|attached_.*|testcall|formtitle|title|submit|txtstr|iap_?page|pagenumber|page\d*|pageof|pageto|gps.*|maplat|maplon|mgrs|locationsource|location_source|isexercise|showdr|dr_num|priority2|internetcheck|seqnum|message2|allattachments|safetyreq|nameto.*|fld\d+|t?cbox\d+|filecontents|.*filetoread|savebtn|resetform|phone)$/i,
  has(type){ return !!WLMAP[type]; },
  nw(s){ const m = /^(.*?)\s*\b([NW])$/i.exec(s.trim()); return m && /\d/.test(m[1]) ? [m[1], m[2].toUpperCase()] : [s, '']; },
  dt(s){ const m = /^(\d{4}-\d\d-\d\d|\d{1,2}\/\d{1,2}\/\d{2,4})[ T]+(.+)$/.exec(s.trim()); return m ? [m[1], m[2]] : /^\d{1,2}:\d\d/.test(s.trim()) ? ['', s] : [s, '']; },
  // our answers as Winlink's: {vars, left}. left: what has no box there, by its name here
  pack(type, d, reply){
    const m = WLMAP[type], def = FORMDEFS[type], vars = {}, left = [], used = new Set(), S = x => String(x == null ? '' : x).trim(), lab = k => { const f = def.fields.concat(def.reply || []).find(x => x.k === k); return f ? f.l.replace(/ \(.*$/, '') : k; };
    const put = (src, f, j) => {
      Object.entries(f || {}).forEach(([k, v]) => { used.add(k); if (Array.isArray(v)) { const [a, b] = this.dt(S(src[k])); vars[v[0]] = a; vars[v[1]] = b; } else vars[v] = S(src[k]); });
      Object.entries(j || {}).forEach(([v, o]) => { o.k.forEach(k => used.add(k)); const p = o.k.map(k => S(src[k])).filter(Boolean); vars[v] = (/\/|by/.test(o.s) ? p.filter((x, i) => p.indexOf(x) === i) : p).join(o.s); });
    };
    put(d, m.f, m.j); if (reply) put(reply, m.rf, m.rj);
    Object.entries(m.c || {}).forEach(([k, o]) => { used.add(k); const on = S(d[k]).split('|').filter(Boolean); if (o.m) Object.entries(o.m).forEach(([n, v]) => { vars[v] = /^fld/.test(v) ? (on.includes(n) ? '[ X ] ' : '[ ] ') : on.includes(n) ? 'Yes' : ''; }); else vars[o.v] = on.map(x => o.o[x] || x).join(', '); });
    Object.entries(m.tb || {}).forEach(([k, t]) => {
      used.add(k); const rows = (d[k] || []).filter(r => (r || []).some(x => S(x))); let over = 0;
      if (t.at) {
        const n = {}, free = (t.free || []).slice();
        rows.filter(r => r.slice(1).some(x => S(x))).forEach(r => { const p = S(r[0]), v = (t.at[p] || [])[n[p] || 0], name = r.slice(1).map(S).filter(Boolean).join(', '); if (v) { n[p] = (n[p] || 0) + 1; vars[v] = name; } else if (free.length) { const s = free.shift(); if (s.length > 1) { vars[s[0]] = p; vars[s[1]] = name; } else vars[s[0]] = p ? p + ': ' + name : name; } else over++; });
      } else if (t.rows) rows.forEach((r, i) => { const s = t.rows[i]; if (s) s.forEach((v, c) => { vars[v] = S(r[c]); }); else over++; });
      else rows.forEach((r, i) => {
        if (i >= t.n) { over++; return; }
        t.c.forEach((c, ci) => { const at = v => v.replace('#', i + 1);
          if (typeof c === 'string') vars[at(c)] = S(r[ci]); else if (c.nw) { const [a, b] = this.nw(S(r[ci])); vars[at(c.nw[0])] = a; vars[at(c.nw[1])] = b; } else if (c.dt) { const [a, b] = this.dt(S(r[ci])); vars[at(c.dt[0])] = a; vars[at(c.dt[1])] = b; }
          else if (c.no) { if (S(r[ci]) && S(r[ci]) !== String(i + 1)) left.push(def.fields.find(f => f.k === k).cols[ci] + ' ' + S(r[ci])); } else vars[at(c.v)] = c.i.map(x => S(r[x])).filter(Boolean).join(c.s); });
      });
      if (over) left.push(over + ' more line' + (over === 1 ? '' : 's') + ' of ' + lab(k));
    });
    def.fields.forEach(f => { if (f.t !== 'head' && f.t !== 'table' && !used.has(f.k) && S(d[f.k])) left.push(f.l.replace(/ \(.*$/, '')); });
    return {vars, left, display:reply && m.rv ? m.rv : m.v, reply:reply ? '' : m.r || ''};
  },
  typeOf(display){ const n = String(display || '').toLowerCase().replace(/\.html?$/, ''); return Object.keys(WLMAP).find(t => [WLMAP[t].v, WLMAP[t].rv].some(v => v && v.toLowerCase().replace(/\.html?$/, '') === n)); },
  // Winlink's answers as ours: {type, data, reply, extra}. extra: answers that only Winlink's page shows
  unpack(display, vars){
    const type = this.typeOf(display); if (!type) return null; const m = WLMAP[type], V = {}, seen = new Set(), data = {}, S = x => String(x == null ? '' : x).trim(); Object.entries(vars || {}).forEach(([k, v]) => { V[k.toLowerCase()] = S(v); });
    const g = v => { seen.add(v.toLowerCase()); return V[v.toLowerCase()] || ''; }, cut = (s, sep) => { const i = s.indexOf(sep); return i < 0 ? [s, ''] : [s.slice(0, i), s.slice(i + sep.length)]; };
    const get = (out, f, j) => {
      Object.entries(f || {}).forEach(([k, v]) => { out[k] = Array.isArray(v) ? v.map(g).filter(Boolean).join(' ') : g(v); });
      Object.entries(j || {}).forEach(([v, o]) => { let s = g(v); o.k.forEach((k, i) => { if (i === o.k.length - 1) out[k] = s; else { const [a, b] = cut(s, o.s); out[k] = a; s = b; } }); });
    };
    get(data, m.f, m.j); const isRep = m.rv && this.typeOf(display) && S(display).toLowerCase().includes('reply'), reply = {}; if (isRep) get(reply, m.rf, m.rj);
    // a date box here wants YYYY-MM-DD
    FORMDEFS[type].fields.filter(f => f.t === 'date' && data[f.k]).forEach(f => { const x = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(data[f.k]); if (x) data[f.k] = x[3] + '-' + x[1].padStart(2, '0') + '-' + x[2].padStart(2, '0'); });
    Object.entries(m.c || {}).forEach(([k, o]) => { data[k] = o.m ? Object.entries(o.m).filter(([, v]) => { const x = g(v); return /^fld/.test(v) ? /x/i.test(x) : x; }).map(([n]) => n).join('|') : Object.entries(o.o).filter(([, v]) => v.toLowerCase() === g(o.v).toLowerCase()).map(([n]) => n).join('|'); });
    Object.entries(m.tb || {}).forEach(([k, t]) => {
      const cols = FORMDEFS[type].fields.find(f => f.k === k).cols.length, rows = [], pad = r => r.concat(Array(Math.max(0, cols - r.length)).fill('')).slice(0, cols);
      if (t.at) { Object.entries(t.at).forEach(([p, l]) => l.forEach((v, i) => { const x = g(v); if (x || !i) { const [a, b] = cols > 2 ? cut(x, ', ') : [x, '']; rows.push(pad([p, a, b])); } })); (t.free || []).forEach(s => { const x = s.map(g); if (x.some(Boolean)) rows.push(pad(s.length > 1 ? x : x[0].includes(': ') ? cut(x[0], ': ') : ['', x[0]])); }); }
      else if (t.rows) t.rows.forEach(s => rows.push(pad(s.map(g))));
      else for (let i = 1; i <= t.n; i++) { const r = Array(cols).fill('');
        t.c.forEach((c, ci) => { const at = v => g(v.replace('#', i)); if (typeof c === 'string') r[ci] = [at(c), t.more && t.more[c] ? at(t.more[c]) : ''].filter(Boolean).join(' '); else if (c.nw || c.dt) r[ci] = (c.nw || c.dt).map(at).filter(Boolean).join(' '); else if (c.no) r[ci] = ''; else { let s = at(c.v); c.i.forEach((x, n) => { if (n === c.i.length - 1) r[x] = s; else { const [a, b] = cut(s, c.s); r[x] = a; s = b; } }); } });
        if (t.c[0].no && r.some(Boolean)) r[0] = String(i); rows.push(r); }
      while (rows.length && !t.at && !rows[rows.length - 1].some(Boolean)) rows.pop(); data[k] = rows;
    });
    const extra = Object.keys(V).filter(k => V[k] && !seen.has(k) && !this.OWN.test(k));
    return {type, data, reply:isRep ? reply : null, extra};
  }
};
