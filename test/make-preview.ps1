# Erzeugt test\ui-vorschau.html: die echte App-Oberflaeche mit einer gespielten Gegenstelle (kein Handy, kein PC noetig).
# Ansichten per #anker: main, gesperrt, countdown, programme, fenster, einstellungen, pin, frage, koppeln, appsperre, update,
# timer, gast (Gastzugang mit wenigen Rechten), neugeraet (Hinweis auf fremdes Handy),
# verlauf (Reiter Verlauf), offline (PC unbekannt), aus (PC aus, Starten moeglich), startet (Startsignal gesendet, PC meldet sich nach 7 s)
$root = Split-Path $PSScriptRoot -Parent
$html = [IO.File]::ReadAllText("$root\android\app\src\main\assets\index.html")
# ASCII only below (JS \u escapes), so Windows PowerShell 5.1 reads this file correctly
$mock = @'
<script>
(function(){ const m = {}; Object.defineProperty(window, 'localStorage', { value: { getItem: k => (k in m ? m[k] : null), setItem: (k, v) => { m[k] = String(v); } } });
window.__errs = []; window.__sent = []; window.confirm = () => false; window.addEventListener('error', e => window.__errs.push(e.message));
const mode = location.hash.slice(1) || 'main';
window.__st = { pc: 'MEIN-PC', pcVersion: '1.15.0', pcUpdate: null, locked: mode === 'gesperrt' || mode === 'pin',unlock: true, remote: true, agent: true,
  perms: mode === 'gast' ? ['lock'] : ['lock','unlock','power','apps','windows'], guest: mode === 'gast', expires: mode === 'gast' ? Date.now() + 86400000 : 0,
  timer: mode === 'main' ? { mode: 'net', action: 'shutdown', minutes: 10, quiet: 190 } : null,
  devices: mode === 'gast' ? undefined : [{ name: 'Pixel 9', created: '2026-11-02 18:40', self: true, online: true }, { name: 'iPad K\u00fcche', created: '2026-12-01 09:12', guest: true }].concat(mode === 'neugeraet' ? [{ name: 'Galaxy A52', created: '2026-12-19 03:14' }] : []) };
m.knownDev = JSON.stringify(['iPad K\u00fcche|2026-12-01 09:12']);
window.__upd = mode === 'update' ? 12 : 11; window.__off = ['offline', 'aus', 'startet'].includes(mode); window.__boot = 0;
window.__pw = mode === 'countdown' ? 'shutdown' : null;
if (mode === 'programme') m.fav = JSON.stringify(['a1', 'a2']);
window.FSN = { call(id, m, arg) { const reply = r => setTimeout(() => FS.cb(id, JSON.stringify(r)), 30);
  const data = d => reply({ ok: true, data: JSON.stringify(Object.assign({ ok: true }, d)) });
  if (m === 'state') return reply({ ok: true, paired: mode !== 'koppeln', authed: mode !== 'appsperre' && mode !== 'koppeln', secure: true, hosts: mode === 'koppeln' ? [] : ['192.168.178.20', '100.101.102.103'], pc: 'MEIN-PC', name: 'Pixel 9', strongbox: true, profiles: [{ id: 'p1', label: 'MEIN-PC', icon: 'desktop', color: '#EF4444' }], profile: 'p1', wake: mode !== 'offline', wakeMacs: mode !== 'offline' ? ['0A1B2C3D4E5F'] : [] });
  if (m === 'version') return reply({ ok: true, code: 11, name: '1.9.1', pkg: 'de.notnixxus.fernsperre' });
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
    if (p.cmd === 'procs') return data({ procs: [{ name: 'blender', desc: 'Blender', count: 1, cpu: 38.2, mem: 2.1 * 1073741824, title: 'Szene.blend' }, { name: 'chrome', desc: 'Google Chrome', count: 23, cpu: 4.1, mem: 1.6 * 1073741824, title: 'YouTube' }, { name: 'Discord', desc: 'Discord', count: 6, cpu: 0.8, mem: 512 * 1048576, title: 'Discord' }, { name: 'explorer', desc: 'Windows-Explorer', count: 1, cpu: 0.2, mem: 180 * 1048576, lock: true }] });
    if (p.cmd === 'pc-update-info') return data({ current: '1.15.0', state: 'idle', latest: mode === 'pcupdate' ? 'v1.16.0' : 'v1.15.0', available: mode === 'pcupdate', size: 690000, notes: 'Neu: Updates direkt aus der App.' });
    if (p.cmd === 'pc-update') return data({ msg: 'Update wird geladen und geprüft. Der PC-Dienst startet danach neu – die App ist dann kurz getrennt.' });
    if (p.cmd === 'verlauf') { const d = n => { const t = new Date(Date.now() - n * 60000); const z = x => String(x).padStart(2, '0'); return t.getFullYear() + '-' + z(t.getMonth() + 1) + '-' + z(t.getDate()) + ' ' + z(t.getHours()) + ':' + z(t.getMinutes()) + ':00'; };
      return data({ days: p.days, items: [
        { t: d(3), kind: 'handy', who: 'Pixel 9 (192.168.178.31)', text: 'PC gesperrt' },
        { t: d(42), kind: 'handy', who: 'Pixel 9 (192.168.178.31)', text: 'Programm ge\u00f6ffnet: Spotify' },
        { t: d(95), kind: 'handy', who: 'Pixel 9 (192.168.178.31)', text: 'PC entsperrt' },
        { t: d(96), kind: 'handy', who: 'iPad K\u00fcche (192.168.178.40)', text: 'Entsperren abgelehnt: Dieses Handy darf das nicht.' },
        { t: d(180), kind: 'an', who: 'Windows', text: 'PC eingeschaltet (Schnellstart)' },
        { t: d(900), kind: 'aus', who: 'Windows', text: 'PC ausgeschaltet' },
        { t: d(901), kind: 'aus', who: 'MEIN-PC\\Boss', text: 'Herunterfahren angefordert von Explorer.EXE' },
        { t: d(1500), kind: 'neustart', who: 'Windows', text: 'PC neu gestartet' },
        { t: d(1502), kind: 'neustart', who: 'Handy', text: 'Pixel 9 hat einen Neustart angefordert.' },
        { t: d(1502), kind: 'handy', who: 'Pixel 9 (100.101.102.103)', text: 'Neustart in 30 s angefordert' },
        { t: d(2900), kind: 'absturz', who: 'Windows', text: 'Vorher nicht sauber heruntergefahren (Absturz, Stromausfall oder Ausschalter gedr\u00fcckt)' },
        { t: d(3100), kind: 'schlaf', who: 'Windows', text: 'Energiesparmodus' }] }); }
    if (p.cmd === 'update-info') return data({ code: window.__upd, name: '2.0', size: 2148205, sha256: '0'.repeat(64) });
    if (p.cmd === 'apps') return data({ apps: ['Blender','Discord','Editor','Firefox','OBS Studio','Rechner','Spotify','Steam','Visual Studio Code','VLC media player'].map((n,i)=>({id:'a'+i, name:n})) });
    if (p.cmd === 'windows') return data({ windows: [{h:1,title:'Discord',app:'Discord'},{h:2,title:'FernSperre \u2013 Mozilla Firefox',app:'Firefox'},{h:3,title:'Spotify Premium',app:'Spotify'},{h:4,title:'Unbenannt \u2013 Editor',app:'Editor'}] });
    return data({ msg: 'ok' }); }
  reply({ ok: true }); } };
window.addEventListener('load', () => setTimeout(() => {
  const tab = { programme: 'pApps', fenster: 'pWins', verlauf: 'pLog', einstellungen: 'pSet' }[mode];
  if (tab) document.querySelector('[data-tab=' + tab + ']').click();
  if (mode === 'pin') document.getElementById('btnMain').click();
  if (mode === 'frage') document.getElementById('btnRestart').click();
  if (mode === 'timer') setTimeout(() => document.getElementById('btnTimer').click(), 300);
  if (mode === 'startet') setTimeout(() => document.getElementById('btnMain').click(), 600);
}, 400));
})();
</script>
'@
$i = $html.IndexOf('<script>')
$out = $html.Substring(0, $i) + $mock + $html.Substring($i)
[IO.File]::WriteAllText("$root\test\ui-vorschau.html", $out, (New-Object Text.UTF8Encoding $false))
'ok'
