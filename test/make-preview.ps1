# Erzeugt test\ui-vorschau.html: die echte App-Oberflaeche mit einer gespielten Gegenstelle (kein Handy, kein PC noetig).
# Ansichten per #anker: main, gesperrt, countdown, programme, fenster, einstellungen, pin, frage, koppeln, appsperre, update,
# live (Live-Ansicht eines Fensters), offline (PC unbekannt), aus (PC aus, Starten moeglich), startet (Startsignal gesendet, PC meldet sich nach 7 s)
$root = Split-Path $PSScriptRoot -Parent
$html = [IO.File]::ReadAllText("$root\android\app\src\main\assets\index.html")
# Extra preview modes: dashboard, colors, catalog, remote, typing, live-tools.
$mock = @'
<script>
(function(){ const m = {}; Object.defineProperty(window, 'localStorage', { value: { getItem: k => (k in m ? m[k] : null), setItem: (k, v) => { m[k] = String(v); } } });
window.__errs = []; window.__sent = []; window.confirm = () => false; window.addEventListener('error', e => window.__errs.push(e.message));
const mode = location.hash.slice(1) || 'main';
const profiles = [{id:'home',label:'Studio',icon:'desktop',color:'#52DBC3'},
  {id:'mobile',label:'Notebook',icon:'laptop',color:'#7DD3FC'}];
if (mode==='colors') { m['theme.home']='day'; profiles[0].color='#C4B5FD'; }
if (mode==='catalog') { m['theme.home']='oled'; profiles[0].color='#FFBF54'; }
window.__st = { pc: 'MEIN-PC', locked: mode === 'gesperrt' || mode === 'pin',unlock: true, remote: true, agent: true };
window.__upd = mode === 'update' ? 12 : 11; window.__off = ['offline', 'aus', 'startet'].includes(mode); window.__boot = 0;
window.__pw = mode === 'countdown' ? 'shutdown' : null;
if (mode === 'programme') m.fav = JSON.stringify(['a1', 'a2']);
window.FSN = { call(id, m, arg) { const reply = r => setTimeout(() => FS.cb(id, JSON.stringify(r)), 30);
  const data = d => reply({ ok: true, data: JSON.stringify(Object.assign({ ok: true }, d)) });
  if (m === 'state') return reply({ ok: true, paired: mode !== 'koppeln', authed: mode !== 'appsperre' && mode !== 'koppeln', secure: true, hosts: mode === 'koppeln' ? [] : ['192.168.178.20', '100.101.102.103'], pc: 'MEIN-PC', name: 'Pixel 9', strongbox: true, wake: mode !== 'offline', wakeMacs: mode !== 'offline' ? ['0A1B2C3D4E5F'] : [] });
  if (m === 'version') return reply({ ok: true, code: 11, name: '1.9.1' });
  if (m === 'wake') { window.__sent.push('wake'); window.__boot = Date.now() + 7000; return reply({ ok: true, sent: 12, sameNet: true }); }
  if (m === 'auth') return setTimeout(() => FS.onAuth(true), 50);
  if (m === 'update') { setTimeout(() => FS.onUpd(42), 200); return setTimeout(() => reply({ ok: true }), 600); }
  if (m === 'req') { const p = JSON.parse(arg); window.__sent.push(p.cmd);
    if (window.__boot && Date.now() > window.__boot) { window.__off = false; window.__boot = 0; window.__st.locked = null; window.__st.agent = false; }
    if (window.__off) return setTimeout(() => reply({ ok: false, offline: true, err: 'PC nicht erreichbar.' }), 400);
    if (p.cmd === 'status') return data(Object.assign({}, window.__st, { power: window.__pw || null, powerIn: window.__pw ? 24 : 0, wake: [{ mac: '0A1B2C3D4E5F', ip: '192.168.178.20', bc: '192.168.178.255', prefix: 24 }] }));
    if (p.cmd === 'power') { if (p.action === 'cancel') { window.__pw = null; return data({ msg: 'Abgebrochen \u2013 der PC bleibt an.', power: null, powerIn: 0 }); } window.__pw = p.action; return data({ msg: p.action === 'restart' ? 'PC startet in 30 Sekunden neu.' : 'PC f\u00e4hrt in 30 Sekunden herunter.', power: p.action, powerIn: 30 }); }
    if (p.cmd === 'lock') { window.__st.locked = true; return data({ msg: 'PC gesperrt' }); }
    if (p.cmd === 'unlock') { window.__st.locked = false; return data({ msg: 'PC entsperrt' }); }
    if (p.cmd === 'close') return data({ title: 'Discord', msg: 'Geschlossen' });
    if (p.cmd === 'shot') { const c = document.createElement('canvas'); c.width = 800; c.height = 500; const g = c.getContext('2d');
      g.fillStyle = '#f3f3f3'; g.fillRect(0, 0, 800, 500); g.fillStyle = '#ddd'; g.fillRect(0, 0, 800, 34); g.fillStyle = '#222'; g.font = '16px sans-serif';
      g.fillText('Unbenannt \u2013 Editor', 14, 22); g.font = '20px monospace';
      ['Einkaufsliste', '- Milch', '- Brot', 'Uhrzeit am PC: ' + new Date().toLocaleTimeString('de-DE')].forEach((t, i) => g.fillText(t, 20, 80 + i * 32));
      return data({ title: 'Unbenannt \u2013 Editor', state: 'ok', id: String(Date.now() % 1e9), img: c.toDataURL('image/jpeg', 0.6).split(',')[1], w: 800, h: 500 }); }
    if (p.cmd === 'update-info') return data({ code: window.__upd, name: '2.0', size: 2148205, sha256: '0'.repeat(64) });
    if (p.cmd === 'apps') return data({ apps: ['Blender','Discord','Editor','Firefox','OBS Studio','Rechner','Spotify','Steam','Visual Studio Code','VLC media player'].map((n,i)=>({id:'a'+i, name:n})) });
    if (p.cmd === 'windows') return data({ windows: [{h:1,title:'Discord',app:'Discord'},{h:2,title:'FernSperre \u2013 Mozilla Firefox',app:'Firefox'},{h:3,title:'Spotify Premium',app:'Spotify'},{h:4,title:'Unbenannt \u2013 Editor',app:'Editor'}] });
    return data({ msg: 'ok' }); }
  reply({ ok: true }); } };
const baseCall = FSN.call.bind(FSN);
FSN.call = (id,method,arg) => {
  const reply = r => setTimeout(()=>FS.cb(id,JSON.stringify(r)),30);
  const data = d => reply({ok:true,data:JSON.stringify({ok:true,...d})});
  if (method==='state' && ['dashboard','colors','catalog','remote','typing','live-tools'].includes(mode))
    return reply({ok:true,paired:true,authed:true,secure:true,pc:'Studio',name:'Pixel',hosts:['192.168.1.20'],profile:'home',profiles});
  if (method==='req') {
    const p = JSON.parse(arg);
    if (p.cmd==='interact') return data({active:true,token:'preview'});
    if (p.cmd==='tools' && p.action==='metrics')
      return data({cpu:18,gpu:24,ram:42,ramUsed:13.4,ramTotal:32,down:480,up:35,disks:[{drive:'C:',free:162,total:512}]});
    if (p.cmd==='shot' && ['remote','typing'].includes(mode)) {
      if (p.prev) return data({state:'same',id:p.prev});
      const canvas=document.createElement('canvas'), ctx=canvas.getContext('2d');
      canvas.width=900; canvas.height=680;
      ctx.fillStyle='#f8fafc'; ctx.fillRect(0,0,900,680);
      ctx.fillStyle='#e3eaf0'; ctx.fillRect(0,0,900,66);
      ctx.fillStyle='#263647'; ctx.font='25px system-ui'; ctx.fillText('Wochenende.txt    \u2014    Editor',28,42);
      ctx.fillText('\u2013       \u25a1       \u00d7',748,42);
      ctx.font='bold 44px system-ui'; ctx.fillText('Tour am Samstag',60,174);
      ctx.font='32px system-ui';
      ['09:00   Treffpunkt am Bahnhof','10:15   Wanderung zum See','12:30   Picknick am Ufer','16:00   R\u00fcckfahrt'].forEach((t,i)=>ctx.fillText(t,60,264+68*i));
      ctx.fillStyle='#0a8279'; ctx.fillRect(60,540,4,43);
      return data({state:'ok',id:'demo',title:'Wochenende.txt \u2014 Editor',img:canvas.toDataURL('image/jpeg',.95).split(',')[1],w:900,h:680});
    }
  }
  baseCall(id,method,arg);
};
window.addEventListener('load', () => setTimeout(() => {
  if (['dashboard','colors','catalog','remote','typing','live-tools'].includes(mode)) {
    window.__st.pc='Studio';
    window.__st.permissions={interact:true,windows:true,live:true};
    setStatus(window.__st);
    const page={colors:'pSet',catalog:'pApps','live-tools':'pTools'}[mode];
    if (page) document.querySelector('[data-tab='+page+']').click();
    if (mode==='live-tools') tool('metrics');
    if (mode==='remote'||mode==='typing') {
      liveOpen({h:4,title:'Wochenende.txt \u2014 Editor'});
      setTimeout(async()=>{
        await requestControl();
        if (mode==='typing') { $('liveType').click(); setTimeout(()=>{ $('liveInput').value='Regenjacke und Wasser mitnehmen.'; },50); }
      },180);
    }
  }
  const tab = { programme: 'pApps', fenster: 'pWins', einstellungen: 'pSet', live: 'pWins' }[mode];
  if (tab) document.querySelector('[data-tab=' + tab + ']').click();
  if (mode === 'pin') document.getElementById('btnMain').click();
  if (mode === 'live') setTimeout(() => document.querySelector('.win:nth-child(4) .acts button').click(), 300);
  if (mode === 'frage') document.getElementById('btnRestart').click();
  if (mode === 'startet') setTimeout(() => document.getElementById('btnMain').click(), 600);
}, 400));
})();
</script>
'@
$i = $html.IndexOf('<script>')
$out = $html.Substring(0, $i) + $mock + $html.Substring($i)
[IO.File]::WriteAllText("$root\test\ui-vorschau.html", $out, (New-Object Text.UTF8Encoding $false))
'ok'
