// Temporary: downloads files in real Chrome and notes what its download check says. Usage: run.mjs <folder with files> <chrome.exe>
import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path'; import { spawn } from 'node:child_process';
const [folder, chrome] = process.argv.slice(2);
const wait = ms => new Promise(r => setTimeout(r, ms));
const files = fs.readdirSync(folder).sort();
http.createServer((q, s) => {
  const name = decodeURIComponent(q.url.slice(1));
  if (files.includes(name)) { s.writeHead(200, { 'content-type': 'application/octet-stream', 'content-disposition': `attachment; filename="${name}"`, 'content-length': fs.statSync(path.join(folder, name)).size }); fs.createReadStream(path.join(folder, name)).pipe(s); }
  else { s.writeHead(200, { 'content-type': 'text/html' }); s.end('<body>' + files.map((f, i) => `<a id=f${i} href="/${encodeURIComponent(f)}">${f}</a><br>`).join('')); }
}).listen(8123);
const profile = path.resolve('chrome-profile'), target = path.resolve('chrome-downloads');
fs.mkdirSync(path.join(profile, 'Default'), { recursive: true }); fs.mkdirSync(target, { recursive: true });
fs.writeFileSync(path.join(profile, 'Default', 'Preferences'), JSON.stringify({ download: { default_directory: target, prompt_for_download: false }, safebrowsing: { enabled: true, enhanced: false }, profile: { default_content_setting_values: { automatic_downloads: 1 } } }));
spawn(chrome, [`--user-data-dir=${profile}`, '--remote-debugging-port=9333', '--no-first-run', '--no-default-browser-check', 'about:blank'], { detached: true, stdio: 'ignore' }).unref();
await wait(8000);
const list = async () => (await fetch('http://127.0.0.1:9333/json')).json();
async function open(url) {
  const t = await (await fetch('http://127.0.0.1:9333/json/new?' + encodeURIComponent(url), { method: 'PUT' })).json();
  return attach(t);
}
async function attach(t) {
  const ws = new WebSocket(t.webSocketDebuggerUrl); await new Promise(r => ws.onopen = r);
  let n = 0; const waiting = new Map();
  ws.onmessage = m => { const d = JSON.parse(m.data); waiting.get(d.id)?.(d); };
  const send = (method, params = {}) => new Promise(r => { waiting.set(++n, r); ws.send(JSON.stringify({ id: n, method, params })); });
  return { send, run: async (e, g) => (await send('Runtime.evaluate', { expression: e, awaitPromise: true, returnByValue: true, userGesture: !!g })).result?.result?.value };
}
console.log((await (await fetch('http://127.0.0.1:9333/json/version')).json()).Browser);
async function inside(url) { const p = await open('about:blank'); await p.send('Page.navigate', { url }); await wait(3000); console.log(url, await p.run('location.href + " " + document.title')); return p; }
const sb = await inside('chrome://safe-browsing/');
const downloads = await inside('chrome://downloads/');
console.log(await sb.run(`[...document.querySelectorAll('[id]')].map(e => e.id).join(' ')`));
await wait(60000); // Chrome fetches its lists first.
const status = `(() => { const m = document.querySelector('downloads-manager'); return JSON.stringify([...m.shadowRoot.querySelectorAll('downloads-item')].map(i => { const d = i.data || {}; return { name: d.fileName, state: d.state, danger: d.dangerType, percent: d.percent, text: i.shadowRoot.querySelector('.description:not([hidden])')?.innerText || i.shadowRoot.querySelector('#description')?.innerText }; })); })()`;
async function get(label, act) {
  await act();
  let last = '';
  for (let i = 0; i < 45; i++) { await wait(1000); const all = JSON.parse(await downloads.run(status) || '[]'); last = JSON.stringify(all[0]); if (i > 5 && all[0] && all[0].percent !== undefined && !/IN_PROGRESS|^0$/.test(String(all[0].state))) break; }
  console.log(`RESULT ${label} => ${last}`);
}
const page = await open('http://localhost:8123/'); await wait(1500);
const control = await open('https://testsafebrowsing.appspot.com/'); await wait(4000);
await get('CONTROL Google test file', () => control.run(`(() => { const a = document.createElement('a'); a.href = 'https://testsafebrowsing.appspot.com/s/content.exe'; document.body.append(a); a.click(); })()`, true));
for (let i = 0; i < files.length; i++) await get(files[i], () => page.run(`document.getElementById('f${i}').click()`, true));
for (const url of (process.env.DIRECT || '').split(' ').filter(Boolean)) await get('DIRECT ' + new URL(url).host, () => page.run(`(() => { const a = document.createElement('a'); a.href = ${JSON.stringify(url)}; document.body.append(a); a.click(); })()`, true));
await wait(3000);
const text = await sb.run(`(() => { const out = []; for (const id of ['sent-client-download-requests-list', 'received-client-download-response-list']) { const e = document.getElementById(id); out.push('#### ' + id + '\\n' + (e ? e.textContent : 'missing')); } return out.join('\\n'); })()`);
fs.writeFileSync('safe-browsing.txt', text || 'nothing'); console.log('log size', (text || '').length);
process.exit(0);
