/* ---- APRS symbols in CommsUnit's own style (3.67.0) */
// One drawing for each symbol code, on the same 24-unit grid as the vehicles and the tower. A drawing that takes a character
// puts the overlay inside; the others get it in the lower right corner. A code that isn't here keeps the standard picture:
// logos and emblems (Red Cross, scouts, Kenwood, Apple, Windows, X), and the area symbol, which is drawn as a shape.
const APRS_ICONS = (() => {
  const D='#10161B',RED='#E5484D',BLU='#4FA3E0',NAVY='#1F4E8C',GRN='#3FA34D',YEL='#F0B03C',WHT='#F2F4F6',GRY='#8A9BA8',STL='#C9D5DC';
  const p=(d,f,x='')=>`<path d="${d}" fill="${f}" stroke="${D}" stroke-width=".8" stroke-linejoin="round" ${x}/>`;
  const n=(d,f)=>`<path d="${d}" fill="${f}"/>`;
  const c=(x,y,r,f,w=.8)=>`<circle cx="${x}" cy="${y}" r="${r}" fill="${f}" stroke="${D}" stroke-width="${w}"/>`;
  const r=(x,y,w,h,f,q=1,s=.8)=>`<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${q}" fill="${f}" stroke="${D}" stroke-width="${s}"/>`;
  const b=(x,y,w,h,f,q=0)=>`<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${q}" fill="${f}"/>`;
  // a line that reads on both maps: dark casing under a light or colored stroke, like the digipeater mast
  const l=(d,k,w=1.6)=>`<path d="${d}" fill="none" stroke="${D}" stroke-width="${w+1.5}" stroke-linecap="round" stroke-linejoin="round"/><path d="${d}" fill="none" stroke="${k}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`;
  const s=(d,k,w=1.2)=>`<path d="${d}" fill="none" stroke="${k}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`;
  const t=(x,y,z,q,f='#fff',w='')=>`<text x="${x}" y="${y}" text-anchor="middle" font-size="${z}" font-weight="800" font-family="Segoe UI,Arial,sans-serif" fill="${f}" ${w}>${q}</text>`;
  const corner=o=>o?t(19.4,22.6,9.5,o,'#14324A','stroke="#fff" stroke-width="2.4" paint-order="stroke"'):'';
  const mid=(o,f='#fff',y=16)=>o?t(12,y,11,o,f):'';
  // buildings: white edge and lit windows, like the EOC
  const win=(x,y,w,h)=>`<rect class="apw" x="${x}" y="${y}" width="${w}" height="${h}" rx=".5"/>`;
  const wall=(d,f,e='#fff')=>`<path d="${d}" fill="${f}" stroke="${e}" stroke-width="1" stroke-linejoin="round"/>`;
  const inst=(f,sign,e)=>wall('M2 21.5V11h5V2.8h10V11h5v10.5z',f,e)+win(3.5,13,2.5,2.4)+win(3.5,17,2.5,2.4)+win(18,13,2.5,2.4)+win(18,17,2.5,2.4)+win(10.2,15.6,3.6,5.9)+sign;
  const house=(f,roof,x='')=>wall('M4 11.5h16v10H4z',f)+wall('M12 3L22 12.3H2z',roof)+win(5.8,14.3,3.2,3.2)+win(15,14.3,3.2,3.2)+win(10.4,14.3,3.2,7.2)+x;
  const refuge=x=>wall('M3 21.5V11.5L12 3l9 8.5v10z','#2F6FE0')+x;
  const cross=(x,y,a,f)=>b(x-a/6,y-a/2,a/3,a,f)+b(x-a/2,y-a/6,a,a/3,f);
  const bed=(x,y)=>s(`M${x-4} ${y-2.6}v5.2M${x-4} ${y+1.2}h8v1.4M${x+4} ${y+1.2}v-1.6h-4.6`,'#fff',1.3)+`<circle cx="${x-2}" cy="${y-1}" r="1" fill="#fff"/>`;
  // weather
  const CP='M7 14.3a4 4 0 0 1-.7-7.94A5.7 5.7 0 0 1 17 6a4.2 4.2 0 0 1 .4 8.3z';
  const cloud=(f='#DCE6EC',dy=0)=>`<g transform="translate(0 ${dy})">${p(CP,f)}</g>`;
  const drop=(x,y,k=BLU)=>p(`M${x} ${y}c1.1 1.6 1.6 2.4 1.6 3.2a1.6 1.6 0 0 1-3.2 0c0-.8.5-1.6 1.6-3.2z`,k,'style="stroke-width:.6"');
  const flake=(x,y,a,w=1.1)=>l([0,60,120].map(g=>{const q=g*Math.PI/180,i=Math.sin(q)*a,j=Math.cos(q)*a;return `M${(x-i).toFixed(1)} ${(y-j).toFixed(1)}L${(x+i).toFixed(1)} ${(y+j).toFixed(1)}`}).join(''),'#BFE6FF',w);
  const bolt=(x,y,k='#FFD23F')=>`<g transform="translate(${x} ${y})">${p('M3 0L-1.6 5.6H1.2L-.8 11 5 4.2H2L4.6 0z',k)}</g>`;
  const sun=(x,y,a)=>l([...Array(8)].map((_,i)=>{const q=i*Math.PI/4,h=a+1.9,k=a+3.4;return `M${(x+Math.cos(q)*h).toFixed(1)} ${(y+Math.sin(q)*h).toFixed(1)}L${(x+Math.cos(q)*k).toFixed(1)} ${(y+Math.sin(q)*k).toFixed(1)}`}).join(''),YEL,1.4)+c(x,y,a,'#FFD23F');
  const cane=(f,x='')=>`<path d="M12 5.2c4.6-3 8-2 10-.4-3-.3-4 .8-3.6 3.4 .9 2.2 .8 4 .4 5.3-1.2 3.5-4 5.3-6.8 5.3-4.6 3-8 2-10 .4 3 .3 4-.8 3.6-3.4-.9-2.2-.8-4-.4-5.3 1.2-3.5 4-5.3 6.8-5.3z" fill="${f}" stroke="${D}" stroke-width=".9" stroke-linejoin="round" ${x}/>`;
  const flame=(x=0,y=0,k=1)=>`<g transform="translate(${x} ${y}) scale(${k})">${p('M12.5 1.5c.6 3.5 5.8 5.8 6.2 11.3.3 5-3 8.9-6.9 8.9s-7-3.2-7-7.5c0-3.3 1.8-5 2.7-7.2 1.3.8 1.9 2 2 3.2 2-2 3.2-5 3-8.7z','#F26B21')}${n('M12.3 10.5c.5 2.2 3 3.3 3 6.3 0 2.2-1.5 3.8-3.4 3.8s-3.4-1.5-3.4-3.5c0-1.8 1-2.7 1.5-3.8.7.4 1 .9 1.1 1.5.9-1.2 1.3-2.6 1.2-4.3z','#FFD23F')}</g>`;
  const twist=x=>l('M5 '+x+'h14M7 '+(x+3.3)+'h10.5M9 '+(x+6.6)+'h7M11 '+(x+9.9)+'h3.5',STL,2);
  // signs, screens and shapes
  const sign=(f,x)=>r(2.5,2.5,19,19,f,4)+x;
  const disc=(f,x='')=>c(12,12,9.5,f,1)+x;
  const tri=(f,x='')=>p('M12 2.5L22.3 20.8H1.7z',f)+x;
  const dia=(f,x='')=>p('M12 1.5L22.5 12 12 22.5 1.5 12z',f)+x;
  const pc=x=>r(2.5,3.5,19,13,'#22303A',1.5)+x+p('M9.5 16.5h5l.8 3.5H8.7z',STL)+r(6.5,19.6,11,1.9,STL,.8);
  const globe=f=>c(12,12,9.3,f)+s('M2.8 12h18.4M12 2.8c-6 5-6 13.4 0 18.4M12 2.8c6 5 6 13.4 0 18.4M4.5 7.3h15M4.5 16.7h15','#fff',1);
  const nws=o=>p('M8.3 12.5L6.5 21.7h11l-1.8-9.2z',STL)+s('M8 14.5l8 6M16 14.5l-8 6',D,.7)+c(12,8,6.2,WHT)+s('M6.3 6.4h11.4M6.3 9.8h11.4M12 2v12','#A9B8C2',.7)+corner(o);
  const man=(x,k)=>c(x,5,2.3,k)+p(`M${x-2.6} 8.3h5.2v6.2h-1.1v7h-3v-7h-1.1z`,k);
  const bldNum=(q,f)=>`<circle cx="12" cy="12" r="10.3" fill="${D}"/><circle cx="12" cy="12" r="9.2" fill="${f}" stroke="#fff" stroke-width="1.3"/>`+t(12,16,11.5,q);
  const dish=p('M4.5 4.5C3 12 9.5 20 18.5 18.7z',WHT)+l('M10.5 12.5L17 6',STL,1.2)+c(17.5,5.5,1.9,RED)+p('M8.5 17.5l-2.5 4.5h10l-3-3.5z',GRY);
  const canoe=p('M12 1.2c2.8 3.5 3.7 7 3.7 10.8S14.8 19.3 12 22.8C9.2 19.3 8.3 15.8 8.3 12S9.2 4.7 12 1.2z',RED)+n('M12 4.5c1.5 2.5 2 5 2 7.5s-.5 5-2 7.5c-1.5-2.5-2-5-2-7.5s.5-5 2-7.5z','#7A2326')+b(9.3,8,5.4,1.2,'#E8C98A')+b(9.3,14.5,5.4,1.2,'#E8C98A')+l('M4.5 16L19.5 9','#E8C98A',1);
  const yagi=l('M12 5V1.5M4.5 2.5h15M6 .8v3.4M10 .8v3.4M14.5 .8v3.4M18.5 .8v3.4',STL,1);
  const icons = {
    // buildings and services
    '/-':()=>house('#E9CF86','#3E8E41'),
    '\\-':()=>house('#E9CF86',NAVY,l('M3 6V2.5M21 6V2.5M3 2.5C8 4 16 4 21 2.5',STL,.9)),
    '/y':()=>house('#E9CF86','#3E8E41',yagi),
    '/!':()=>inst(NAVY,n('M12 4.2l1.3 2.8 3 .3-2.3 2.1.7 3-2.7-1.6-2.7 1.6.7-3L7.7 7.3l3-.3z','#FFD23F')),
    '/d':()=>wall('M2 21.5V9.5h5.5L12 5l4.5 4.5H22v12z','#D9342B')+win(3.8,14,7.2,7.5)+win(13,14,7.2,7.5)+s('M3.8 16.5h7.2M3.8 19h7.2M13 16.5h7.2M13 19h7.2',D,.6)+c(12,10,1.9,'#FFD23F'),
    '/h':()=>inst(WHT,t(12,11.7,9.5,'H','#2F6FE0'),D),
    '/A':()=>p('M12 2.5L22.5 11.5 21 21.5H3L1.5 11.5z',WHT)+s('M1.5 11.5h21',D,.8)+cross(12,15.5,8,'#1E9E5A'),
    '/z':()=>refuge(bed(12,15)),
    '\\z':o=>refuge(o?t(12,18.5,11,o):bed(12,15)),
    '/c':()=>r(2.5,2.5,19,19,'#fff',1.5,1)+n('M21 3.6V20q0 1-1 1H3.6z','#1E9E5A')+r(2.5,2.5,19,19,'none',1.5,1),
    '\\c':o=>disc('#1F4E8C',p('M12 4.5l7 12H5z','#fff')+(o?t(12,15.3,8,o,NAVY):'')),
    '\\!':()=>tri(RED,b(10.9,8.2,2.2,7,'#fff',1)+`<circle cx="12" cy="17.7" r="1.3" fill="#fff"/>`),
    '/:':()=>flame(),
    '\\)':()=>l('M2.5 7V2.5H7M17 2.5h4.5V7M21.5 17v4.5H17M7 21.5H2.5V17',WHT,1.3)+flame(4.2,4,.65),
    "\\'":()=>p('M12 1l2.5 5.5L20 3.5l-1.7 5.7L23.5 11l-5 3 2.3 6-6-2L12 23l-2.5-5-6 2 2.2-5.7L.5 12l5.2-2.5L4 3.5l5.5 3z','#F26B21')+p('M12 7l1.5 3 3.2.4-2.2 2.3.8 3.3-3.3-1.5L8.7 16l.7-3.3-2.2-2.3 3.3-.4z','#FFD23F'),
    '\\x':()=>l('M5 13v9.5M19 13v9.5',STL,1.3)+r(.8,1.2,22.4,12.3,WHT,.8,1)+t(12,6.7,5.5,'ROAD',D)+t(12,12.1,5.5,'CLOSED',D,'textLength="20.4" lengthAdjust="spacingAndGlyphs"')+r(1.3,15,21.4,4.4,'#fff',.4)+n('M2 19l3-3.6h3L5 19zM8 19l3-3.6h3L11 19zM14 19l3-3.6h3L17 19z','#F26B21'),
    '/p':()=>[[5,10.5,2.1],[9.3,5.8,2.3],[14.7,5.8,2.3],[19,10.5,2.1]].map(q=>c(...q,'#D99A5B')).join('')+p('M12 11c3 0 6 3.6 6 6.6 0 2-1.5 3-3.2 2.8-1.9-.2-3.7-.2-5.6 0C7.5 20.6 6 19.6 6 17.6 6 14.6 9 11 12 11z','#D99A5B'),
    '/w':()=>p('M12 1.5c4.5 6 7 9.3 7 13a7 7 0 0 1-14 0c0-3.7 2.5-7 7-13z',BLU)+s('M8.2 14.5a4 4 0 0 0 3 3.8','#fff',1.5),
    '/K':()=>inst('#B5532E',n('M12 4c2.2 0 3 1.5 3 3.3 0 1.8.4 2.5 1.2 3.2H7.8C8.6 9.8 9 9.1 9 7.3 9 5.5 9.8 4 12 4zM10.8 11h2.4a1.2 1.2 0 0 1-2.4 0z','#FFD23F')),
    '/H':()=>inst('#6B4FA3',`<g transform="translate(12 8) scale(.82) translate(-12 -8)">${bed(12,8)}</g>`),
    '\\+':()=>wall('M3 21.5v-7l5-3.5V9l4-3.5L16 9v2l5 3.5v7z','#8C6B4F')+win(4.8,16,2.4,3)+win(16.8,16,2.4,3)+win(10.3,14.5,3.4,7)+l('M12 6V1.5M10.2 3h3.6','#fff',1.1),
    '\\$':()=>wall('M12 2L22 8.5v2H2v-2z','#2E7D4F')+wall('M3 10.5h18v11H3z','#2E7D4F')+b(4.7,12,2.2,8,'#fff')+b(17.1,12,2.2,8,'#fff')+t(12,20,10,'$'),
    '\\h':()=>wall('M3.5 10h17v11.5h-17z','#D98B3A')+wall('M2 10.5L4 5h16l2 5.5z',RED)+n('M8 5h2.5L10 10.5H6.8zM13.5 5H16l1.2 5.5H14z','#fff')+win(5.5,13,6,5)+win(14,13,4,8.5)+l('M18 4.5V1',STL,1),
    '\\R':()=>sign('#E07B26',s('M7 6v3.5a1.8 1.8 0 0 0 3.6 0V6M8.8 6v12.5','#fff',1.4)+n('M15 5.5c2 1 2.6 3.5 2.3 7H16v6h-1.6V6z','#fff')),
    '\\P':()=>sign('#2F6FE0',t(12,17.5,15.5,'P')),
    '\\r':()=>sign('#2F6FE0','<g fill="#fff"><circle cx="8" cy="7" r="1.8"/><path d="M6 9.5h4v5h-.8v5H6.8v-5H6z"/><circle cx="16" cy="7" r="1.8"/><path d="M15 9.5h2l1.8 6h-1.6v4h-2.4v-4h-1.6z"/></g>'+s('M12 5.5v13','#fff',.8)),
    '\\9':()=>r(4,3,11,18.5,RED,1.5)+r(6,5.2,7,5,WHT,.6,.5)+l('M15.5 12h2v5.5a1.5 1.5 0 0 0 3 0V8.5L18 6',STL,1.3)+r(3,20,13,2,GRY,.5),
    '/t':()=>sign('#1F6FB5','<rect x="6" y="5" width="12" height="12" rx="1.5" fill="#fff"/><rect x="7.5" y="6.5" width="9" height="4.5" rx=".6" fill="#1F6FB5"/><circle cx="8.3" cy="14" r="1.2" fill="#F0B03C"/><circle cx="15.7" cy="14" r="1.2" fill="#F0B03C"/><rect x="6.7" y="17" width="2.7" height="2.5" fill="#fff"/><rect x="14.6" y="17" width="2.7" height="2.5" fill="#fff"/>'),
    '\\X':()=>sign('#1E9E5A','<g transform="rotate(-40 12 12)"><rect x="4.5" y="8.8" width="15" height="6.4" rx="3.2" fill="#fff"/><path d="M12 8.8h4.3a3.2 3.2 0 0 1 0 6.4H12z" fill="#E5484D"/></g>'),
    '\\?':()=>disc('#2F6FE0','<circle cx="12" cy="7" r="1.6" fill="#fff"/><rect x="10.7" y="10" width="2.6" height="8" rx=".6" fill="#fff"/>'),
    '\\;':()=>r(6.3,11,2,9,'#8C6B4F',.3,.6)+c(7.3,7.5,5.3,GRN)+l('M12.5 14.5h9.5M11.5 17.8h11.5M15 14.5l-1.7 7M19.5 14.5l1.7 7','#D9A45B',1.2),
    '/;':()=>p('M10.5 2.5L20 19.5H1z',GRN)+`<path class="apw" d="M10.5 9l5 10.5h-10z"/>`+s('M10.5 9v10.5',D,.7)+`<ellipse class="apglow" cx="17" cy="18.5" rx="6" ry="5" fill="#FF9A3D" opacity=".35"/>`+l('M13.3 22.3l7.4-1.8M13.3 20.5l7.4 1.8','#A8713C',1.2)+`<g class="apfire">${flame(11.9,12.2,.43)}</g>`,
    '/i':()=>p('M2 20c2-3.5 6-5 10-5s8 1.5 10 5z','#E8C98A')+l('M12 16.5c-.5-4 .3-7 1.5-9','#A8713C',1.5)+p('M13.5 7.5C11 3.5 7.5 3.5 5 6.5c3-.5 6 0 8.5 1zM13.5 7.5c2.5-4 6-4 8.5-1-3-.5-6 0-8.5 1zM13.5 7.5c3.5 0 5.5 2 5.5 5-1.5-2.5-3.5-4-5.5-5zM13.5 7.5C10 8 8 9.5 7.8 12.5 9.3 10 11.5 8.5 13.5 7.5z',GRN),
    '\\%':()=>p('M4 21.5c2-4 2.5-7.5 1.5-12h9c-1 4.5-.5 8 1.5 12z',STL)+l('M7 6.5c-1-2 1-2.5.5-4M12 6.5c-1-2 1-2.5.5-4',WHT,1.3)+bolt(17.5,9.5),
    '\\L':()=>n('M10.5 5L1 2v7zM13.5 5L23 2v7z','#FFD23F')+p('M9.3 9h5.4l1.6 12.5H7.7z',WHT)+n('M9 11.7h6l.4 3H8.6zM8.2 17.7h7.6l.3 3H7.9z',RED)+r(9.7,3.7,4.6,5.3,'#FFD23F',.5)+p('M8.7 4L12 1l3.3 3z',RED),
    // radio, network and computers
    '/$':()=>p('M6.2 2.5l3.5 4.7-2 2.5c1 2.8 3.8 5.6 6.6 6.6l2.5-2 4.7 3.5c-.5 2.5-2.2 4-4.5 4C9.5 21.8 2.2 14.5 2.2 7c0-2.3 1.5-4 4-4.5z',GRN),
    '/%':()=>globe(NAVY)+r(3.5,7.7,17,8.6,'#fff',1.5)+t(12,14.7,8,'DX',NAVY),
    '\\d':()=>p('M12 23C7 16.5 3.2 13 3.2 9a8.8 8.8 0 0 1 17.6 0c0 4-3.8 7.5-8.8 14z','#6B4FA3')+t(12,12,8,'DX'),
    '/&':()=>dia(NAVY,t(12,16,11,'G')),
    '\\&':o=>dia(NAVY,o?mid(o):s('M7.5 10h8l-2.2-2.2M16.5 14h-8l2.2 2.2','#fff',1.6)),
    '/I':()=>globe('#1E9E5A'),
    '/?':()=>[3,9,15].map(y=>r(4,y,16,5.5,'#3A4A56',1)+`<circle cx="7" cy="${y+2.75}" r="1" fill="#3FD17A"/>`+s(`M11 ${y+2.75}h6`,STL,1)).join(''),
    '/L':()=>pc(b(4,5,16,10,BLU,.5)),
    '/l':()=>r(4.5,4.5,15,11,'#22303A',1.2)+b(6,6,12,8,BLU,.4)+p('M3.5 15.5h17l2 4.5h-21z',STL),
    '/T':()=>pc(b(4,5,16,10,'#8FD0F5',.5)+n('M4 15l5-6 3.5 4 2.5-2.5L20 15z',GRN)+'<circle cx="16" cy="7.7" r="1.5" fill="#FFD23F"/>'),
    '/B':()=>pc(s('M6 7.5l2.7 2.5L6 12.5M11 13h5','#3FD17A',1.5)),
    '/]':()=>r(10.7,14,2.6,8,'#8C6B4F',.3)+p('M7 5h11a4 4 0 0 1 4 4v6H3V9a4 4 0 0 1 4-4z',BLU)+p('M7 5a4 4 0 0 1 4 4v6H3V9a4 4 0 0 1 4-4z','#1F6FB5')+l('M16 11V3.5h3.5',RED,1.4),
    '/N':()=>r(2,5,20,14.5,WHT,1.2)+s('M2.5 6L12 12l9.5-6',D,.9)+r(5.5,11.2,13,7,'#6B4FA3',1,.6)+t(12,16.8,5.8,'NTS'),
    '/n':()=>l('M12 5.5L5 18M12 5.5L19 18M5 18h14',STL,1.4)+c(12,5.5,3.4,BLU)+c(5,18,3.4,BLU)+c(19,18,3.4,BLU),
    '\\8':o=>r(3,15,18,6,'#3A4A56',1.2)+'<circle cx="6.5" cy="18" r="1.1" fill="#3FD17A"/><circle cx="10" cy="18" r="1.1" fill="#3FD17A"/>'+l('M7.5 9.2a6.4 6.4 0 0 1 9 0M4.7 6a10.5 10.5 0 0 1 14.6 0',BLU,1.5)+c(12,12,1.5,BLU)+corner(o),
    '/m':()=>l('M12 10v11.5M8.5 21.5h7',WHT,1.6)+r(8.8,1.5,6.4,10,GRN,3.2)+s('M10 5h4M10 7.5h4','#fff',.9)+l('M6 8.5a6 6 0 0 0 12 0',WHT,1.2),
    '/`':()=>dish,
    '/(':()=>VEH.van.b+c(12,13.5,3.9,WHT)+c(12,13.5,1.1,RED,.5),
    '\\Y':o=>r(7,1,2,7,'#3A4A56',.8)+r(6,6.5,12,15.5,'#3A4A56',1.8)+b(8,8.5,8,4,'#8FE0A8',.5)+[14.5,17,19.5].map(y=>[9.3,12,14.7].map(x=>`<circle cx="${x}" cy="${y}" r=".85" fill="${STL}"/>`).join('')).join('')+corner(o),
    '\\=':()=>r(4,2,16,20,'#3A4A56',2)+[5.7,9.9,14.1,18.3].map(y=>[8,12,16].map(x=>`<circle cx="${x}" cy="${y}" r="1.5" fill="#fff"/>`).join('')).join(''),
    '\\M':()=>p('M12 1.5l9 3v7c0 5.5-4 9-9 11-5-2-9-5.5-9-11v-7z','#5E7340')+t(12,16,11,'M'),
    '\\a':o=>dia(RED,mid(o)),
    '/W':()=>nws(''),
    '\\W':o=>nws(o),
    '\\V':()=>p('M7 3.5h10L22 12l-5 8.5H7L2 12z',NAVY)+n('M6.5 5.5l3-1.5 2 3.5-3 1.7zM17.5 5.5l-3-1.5-2 3.5 3 1.7zM10 16.5h4V20h-4z','#fff')+c(12,12,2,'#fff'),
    '\\S':o=>`<g transform="rotate(-35 12 12)">${r(.5,8.5,7,7,'#2F6FE0',.4)}${r(16.5,8.5,7,7,'#2F6FE0',.4)}${s('M4 8.5v7M.5 12h7M20 8.5v7M16.5 12h7','#BFE6FF',.6)}${r(8.5,7,7,10,YEL,1)}</g>`+corner(o),
    '\\O':o=>`<g transform="rotate(30 12 12)">${p('M9.5 17.5h5L12 23.5z','#F26B21')}${p('M8 12l-3.5 5v2.5L8.5 17zM16 12l3.5 5v2.5L15.5 17z',RED)}${p('M12 .8c3 3 4.2 6.5 4.2 10 0 2.7-.6 5-1.4 7H9.2c-.8-2-1.4-4.3-1.4-7 0-3.5 1.2-7 4.2-10z',WHT)}${c(12,9,2,BLU)}</g>`+corner(o),
    '/S':()=>p('M12 1c1.5 1.2 2 3 2 5v5l7 7.5v2h-7l-.7 2H10.7l-.7-2H3v-2L10 11V6c0-2 .5-3.8 2-5z',WHT)+n('M10.8 4.5h2.4v1.7h-2.4z',D)+s('M12 13v7','#A9B8C2',.9),
    // people, animals and movers (seen from above, turned to their course like our vehicles)
    '/[':()=>c(13.5,4,2.5,YEL)+l('M12.7 8.5L11.5 14.5M11.5 14.5l3.5 3v4.5M11.5 14.5L9.5 18 6 21M12.7 8.5l-4 2-1 3.5M12.7 8.5l3 3 3.3.5',YEL,2.3),
    '/)':()=>sign('#2F6FE0','<circle cx="10.5" cy="6" r="1.7" fill="#fff"/>'+s('M10.5 9v5h5l2 4.5M10.5 11h4M8.5 11.8a4.2 4.2 0 1 0 5.7 5','#fff',1.6)),
    '/e':()=>`<path d="M7 20C2.5 14 3.5 4 12 4s9.5 10 5 16" fill="none" stroke="${D}" stroke-width="6" /><path d="M7.2 19.7C3 14 4 4.2 12 4.2s9 9.8 4.8 15.5" fill="none" stroke="#C98A4B" stroke-width="4.4"/>`+s('M5.7 12h.1M7.2 7.5h.1M12 4.8h.1M16.8 7.5h.1M18.2 12h.1',D,1.3),
    '/V':()=>[[4,3],[16,3],[4,15.5],[16,15.5]].map(q=>r(q[0],q[1],4,6,'#22282C',1)).join('')+r(8.3,4,7.4,16.4,GRN,2)+l('M6.5 9h11',STL,1)+r(9.7,11,4.6,7,'#22282C',1.5,.4),
    '/*':()=>l('M7 2.5v7M17 2.5v7M7 7l3 1.5M17 7l-3 1.5',STL,1.5)+r(9.5,14,5,8,'#22282C',.8)+p('M12 2.5c2.7 1.5 3.5 4 3.5 7v7h-7v-7c0-3 .8-5.5 3.5-7z',BLU)+l('M8 10.5h8',STL,1)+r(10.2,12.5,3.6,6,'#22282C',1,.4),
    '/C':()=>canoe,
    '/Y':()=>SHIP_ICONS.sail.b,
    '/s':()=>SHIP_ICONS.pleasure.b,
    '\\s':()=>SHIP_ICONS.pleasure.b,
    '\\C':()=>SHIP_ICONS.cg.b,
    '\\N':()=>atonSvg({kind:'nun', lit:true, float:true, fill:'#E5484D'}, 24).replace(/^<svg[^>]*>|<\/svg>$/g, ''),
    // weather
    '\\(':()=>cloud('#DCE6EC',2.5),
    '\\p':()=>sun(9,8,3.6)+`<g transform="translate(3 7.5) scale(.92)">${p(CP,'#DCE6EC')}</g>`,
    '\\U':()=>sun(12,12,5.5),
    '\\`':()=>cloud(GRY)+drop(7,15.5)+drop(12,17)+drop(17,15.5),
    '\\I':()=>cloud()+l('M8 16.5l-2 5M13 16.5l-2 5M18 16.5l-2 5',BLU,1.6),
    '\\D':()=>cloud()+[[7,17],[12,17],[17,17],[9.5,20.7],[14.5,20.7]].map(q=>c(...q,1.25,BLU,.6)).join(''),
    '\\F':()=>cloud(GRY)+drop(7,15.8)+flake(15.5,18.5,3.4),
    '\\e':()=>cloud(GRY)+l('M8 16.5l-1.5 4.5M17.5 16.5L16 21',BLU,1.5)+c(12.3,19.5,1.9,'#fff'),
    '\\:':()=>cloud(GRY)+c(6.8,18,2,'#fff')+c(12,20.3,2,'#fff')+c(17.2,18,2,'#fff'),
    '\\*':()=>flake(12,12,9,1.8)+l('M9.5 4.5L12 7l2.5-2.5M9.5 19.5L12 17l2.5 2.5','#BFE6FF',1.2),
    '\\G':()=>cloud()+flake(8,18.7,3)+flake(16,18.7,3),
    '\\B':()=>flake(15.5,7.5,4.8,1.3)+l('M2 12h7M3 16.5h14.5a2.3 2.3 0 1 0-2.2-3M6 20.5h9','#BFE6FF',1.5),
    '\\b':()=>l('M2.5 8.5H16a2.7 2.7 0 1 0-2.5-3.7M2.5 13h17M5 17.5h11.5a2.2 2.2 0 1 1-2 3','#D9A45B',1.8)+c(5,4.5,1.1,'#D9A45B',.5)+c(9,3.8,1.1,'#D9A45B',.5)+c(5.5,21.3,1.1,'#D9A45B',.5),
    '\\H':()=>c(12,9,5.5,'#E8C98A')+l('M3 15h6M12.5 15H21M5.5 19.5H15M18.5 19.5h1','#CFC3A6',1.6),
    '\\{':()=>cloud()+l('M4 17.5h16M6.5 21.3h11',STL,1.5),
    '\\J':()=>p('M15 1L4.5 13.5h6L8 23 19.5 9.5h-6.2L17.5 1z','#FFD23F'),
    '\\T':()=>cloud('#6F8190')+bolt(10.7,12),
    '\\[':()=>cloud('#6F8190')+p('M5.5 14h10.5l-1.5 4.5H7z','#4C5B67')+l('M19 17v4.5','#8FA0AC',1),
    '\\f':()=>p('M8 13.5h8.5c-1 3-2.5 4-3 8-1.5-3.5-4.5-4.5-5.5-8z','#4C5B67')+cloud('#6F8190'),
    '\\t':()=>l('M3 3.5h18M5 7.5h14M7.5 11.5h10M9.5 15.5h6.5M10.5 19.5h3.5',STL,2.2),
    '\\y':()=>sign('#F26B21',s('M6 6.5h12M7.5 9.7h9.5M9.5 12.9h6.3M10.5 16.1h4M11.3 19h1.7','#fff',2)),
    '\\@':()=>cane(RED)+c(12,12,2.8,'#fff'),
    '/@':()=>`<g>${cane('#fff')}<path d="M12 5.2c4.6-3 8-2 10-.4-3-.3-4 .8-3.6 3.4.9 2.2.8 4 .4 5.3-1.2 3.5-4 5.3-6.8 5.3-4.6 3-8 2-10 .4 3 .3 4-.8 3.6-3.4-.9-2.2-.8-4-.4-5.3C6.4 7 9.2 5.2 12 5.2z" fill="none" stroke="${RED}" stroke-width="1.5" stroke-dasharray="2.5 1.5"/></g>`+c(12,12,2.5,RED),
    '\\g':()=>l('M5 1.5v21',STL,1.5)+p('M5.8 2.5L20 6.5 5.8 10.5zM5.8 11.5L20 15.5 5.8 19.5z',RED),
    '\\<':()=>l('M6 1.5v21',STL,1.5)+p('M6.8 2.5L21 8 6.8 13.5z',YEL),
    '\\w':()=>wall('M5 17V9.5L12 3.5l7 6V17z','#E9CF86')+win(10.3,10.5,3.4,3.4)+l('M1.8 17q2.5-2.5 5.1 0t5.1 0 5.1 0 5.1 0M1.8 21q2.5-2.5 5.1 0t5.1 0 5.1 0 5.1 0',BLU,1.7),
    '\\E':()=>c(13,5,3.3,'#A9B4BC')+c(9,9.5,3.8,'#8D99A2')+c(13.5,13.5,4,'#75828C')+p('M9 17h7l-1 5h-5z','#8C4A32'),
    '\\Q':()=>disc('#8C4A32',s('M4 12h3.5l1.5-4 2.5 9 2.5-11 2 6h4','#fff',1.5)),
    // markers
    '/.':()=>l('M5 5l14 14M19 5L5 19',RED,3),
    '//':()=>c(12,12,4.8,RED),
    '/E':()=>p('M1.5 12C5 6.5 8.5 4.5 12 4.5S19 6.5 22.5 12C19 17.5 15.5 19.5 12 19.5S5 17.5 1.5 12z','#fff')+c(12,12,5,BLU)+`<circle cx="12" cy="12" r="2.3" fill="${D}"/>`,
    '/\\':()=>tri('#FFD23F',t(12,18.8,7.5,'DF',D)),
    '/G':()=>sign(WHT,s('M8.8 3v18M15.2 3v18M3 8.8h18M3 15.2h18',NAVY,1.2)),
    '/q':()=>sign(WHT,s('M12 3v18M3 12h18',NAVY,1.6)),
    '\\.':()=>disc('#75828C',t(12,16.5,13,'?')),
    '\\/':()=>l('M5 1.5v21',STL,1.5)+r(5.8,3,15,10.5,'#fff',.3)+n('M5.8 3h3.75v3.5H5.8zM13.3 3h3.75v3.5H13.3zM9.55 6.5h3.75V10H9.55zM17.05 6.5h3.75V10h-3.75zM5.8 10h3.75v3.5H5.8zM13.3 10h3.75v3.5H13.3z',D),
    '\\0':o=>disc('#1F6FB5',mid(o)),
    '\\A':o=>sign('#1F6FB5',mid(o)),
    '\\n':o=>tri(RED,o?t(12,18.5,9.5,o):''),
    '\\i':()=>sign('#6B4FA3',n('M12 5l2.1 4.7 5.1.5-3.8 3.5 1.1 5L12 16.1l-4.5 2.6 1.1-5-3.8-3.5 5.1-.5z','#FFD23F')),
    '\\m':()=>r(10.9,12,2.2,10,GRY,.3)+r(2,3,20,10,NAVY,1.5)+t(12,11,8.5,'123'),
    '\\o':()=>c(12,12,6.5,RED)+c(12,12,3.8,'#fff',0)+c(12,12,1.9,RED,0),
  };
  ['#22303A','#7A4A21','#C8262B','#E07B26','#B98A00','#2E8B3D','#2F6FE0','#C2378C','#1F3F7A','#4C5B67'].forEach((f, i) => { icons['/' + i] = () => bldNum(i, f); });
  icons.corner = corner;
  return icons;
})();
// Seen from above, so they turn to their course like the vehicles
const APRS_TURN = new Set(['/V', '/*', '/C', '/Y', '/s', '\\s', '\\C']);
// With windows that light up at night
const APRS_LIT = new Set(['/-', '\\-', '/y', '/!', '/d', '/h', '/K', '/H', '/;', '\\+', '\\$', '\\h', '\\w']);
function aprsIcon(e, z){
  const k = symKey(e), draw = k.length === 2 && Object.prototype.hasOwnProperty.call(APRS_ICONS, k) ? APRS_ICONS[k] : null;
  if (!draw) return null;
  const t = symOf(e)[0], ov = t && t !== '/' && t !== '\\' ? esc(t) : '', night = APRS_LIT.has(k) && NIGHT_ON() && isNight(e.lat, e.lon);
  e._nl = night;
  let pic = draw(ov);
  if (APRS_TURN.has(k)) {
    if ((e.speed||0) >= 3 && e.course != null) e.hdg = e.course;
    if (e.hdg) pic = `<g transform="rotate(${+e.hdg || 0} 12 12)">${pic}</g>`;
  }
  if (ov && !draw.length) pic += APRS_ICONS.corner(ov);
  return `<span class="sym${night ? ' apnight' : ''}" style="width:${z}px;height:${z}px"><svg viewBox="0 0 24 24" style="display:block;width:${z}px;height:${z}px;overflow:visible">${pic}</svg></span>`;
}
// The same picture, standing still, for windows, lists and the symbol picker.
function symStill(e, z){
  const k = symKey(e), vk = VEH_SYM[k], apf = APAC_SYM[k], sv = b => `<svg class="vico" viewBox="0 0 24 24" style="width:${z}px;height:${z}px">${b}</svg>`;
  if (vk && VEH[vk]) return sv(VEH[vk].b);
  if (apf) return sv(`<path d="${AC_SHAPES[apf].d}" fill="#F0B03C" stroke="#10161B" stroke-width="1"/>`);
  if (k === '/r') return sv(TOWER.body);
  const [t, c] = symOf(e);
  return customSym(Object.assign({}, e, {hdg:0, speed:0, wx:Object.assign({}, e.wx, {dir:null})}), z) || symHtml(t, c, z);
}
const symArt = (t, c, z) => symStill({symT:t, symC:c, key:'', label:'', last:Date.now(), wx:{tf:58, spd:0}}, z);
// Both pictures for one choice: ours, and the standard symbol (setup, Station, Beacon and Add object).
const symPair = (t, c) => symArt(t, c, 28) + symHtml(t, c, 20);
function symBoth(sel, code){
  const ok = code.length === 2;
  $(sel).innerHTML = ok ? `<div>${symArt(code[0], code[1], 40)}<span>On your CommsUnit map</span></div><div>${symHtml(code[0], code[1], 40)}<span>Standard APRS symbol</span></div>` : '';
}
