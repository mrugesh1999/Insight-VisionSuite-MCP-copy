// Browser integration checks against a mock MCP host; no Vision Suite calls.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const artifacts = path.join(root, 'artifacts/presentation');
const report = fs.readFileSync(path.join(artifacts, 'demo-report.html'), 'utf8');
// a fresh Quick Start: everything installed, nothing chosen yet, Vision Suite not running
const fresh = {
  ready: false, installed: true, panelId: 1,
  install: { visionSuite: { ok: true, version: '3.1.0.0' }, editor: { ok: true, version: '26.2.0' }, emulator: { ok: true, version: '26.2.0' }, newest: '26.2.0', wanted: '26.2.0' },
  running: { visionSuite: 'stopped', emulator: null, spreadsheet: { connected: false } },
  edgeAiKey: { present: false },
  choices: { emulatorModel: null, emulatorVersion: '26.2.0', projectFolder: null, newJob: true },
  suggested: { recentProjects: [{ path: 'C:/Demo/Project', label: 'Project' }], recentModels: ['IS3905M'], matchingModels: [] },
  models: ['IS2802M', 'IS3812M', 'IS3905M', 'IS8905M'],
  modelInfo: { IS3905M: { width: 2448, height: 2048, mp: 5 }, IS3812M: { width: 4096, height: 3000, mp: 12.3 } },
  checks: [{ id: 'job', state: 'ok' }, { id: 'images', state: 'ok' }],
  session: { rev: 1, latestPanel: 1, started: false, items: [] }
};
const host = `<!doctype html><html><head><style>body{margin:0}iframe{border:0;width:100%;height:1400px}</style></head><body><iframe title="MCP widget" src="/ui/quick-start.html"></iframe><script>
window.calls=[];window.state=${JSON.stringify(fresh)};window.report=${JSON.stringify(report).replace(/</g, '\\u003c')};window.failNext=false;window.latestPanel=1;
const frame=document.querySelector('iframe');
function send(method,params){frame.contentWindow.postMessage({jsonrpc:'2.0',method,params},'*')};window.send=send;
addEventListener('message',async e=>{const m=e.data;if(!m||!m.method)return;window.calls.push(m);if(m.id===undefined)return;
let result={};
if(m.method==='ui/initialize'){result={hostContext:{theme:'light',availableDisplayModes:['inline','fullscreen']}};setTimeout(()=>send('ui/notifications/tool-result',{structuredContent:window.state}),20)}
if(m.method==='tools/call'){
 const a=m.params.arguments, n=m.params.name;
 if(window.failNext){window.failNext=false;result={isError:true,content:[{type:'text',text:'STOPPED: Test error: connection unavailable'}]}}
 else if(n==='workspace_setup'){
  const s=window.state;
  if(a.emulator_model)s.choices.emulatorModel=a.emulator_model;
  if(a.project_folder){s.choices.projectFolder=a.project_folder;s.choices.projectLabel='Accounts/Project';s.jobs=[];s.imageFolders=[{path:'C:/Demo/Project/images',label:'images',count:4}];s.images={count:4,width:2448,height:2048};s.suggested.matchingModels=['IS3905M','IS8905M']}
  if(a.action==='ready'){await new Promise(r=>setTimeout(r,80));s.ready=true;s.running={visionSuite:'running',emulator:{model:s.choices.emulatorModel,version:'26.2.0',matches:true},spreadsheet:{connected:true,job:'[Unsaved Job]@PC',runMode:'Offline'}}}
  if(a.action==='start'){s.session.started=true}
  result={structuredContent:s};
 } else if(n==='session_status')result={structuredContent:Object.assign({},window.state.session,{rev:window.state.session.rev+(window.latestPanel>1?1:0),latestPanel:window.latestPanel})};
 else if(n==='browse_folders')result={structuredContent:{path:a.path||'C:/Demo',display:a.path?'Accounts/Project':'Accounts',parent:'C:/',folders:a.path?[]:[{name:'Project',path:'C:/Demo/Project',jobs:0,images:4}],here:{jobs:0,images:4}}};
 else if(n==='job_report_view')result={structuredContent:{job:'demo',title:'Ring integrity inspection',report:'demo.pdf',pdf:'demo.pdf',folder:'demo',zip:'demo.zip',html:window.report}};
 else if(n==='image_preview')result=a.step===1?{content:[{type:'image',data:'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=',mimeType:'image/png'},{type:'text',text:'step 1'}]}:{isError:true,content:[{type:'text',text:'No picture kept'}]};
 else if(n==='open_path')result={content:[{type:'text',text:'Opened'}]};
 else if(n==='document_job')result={structuredContent:{task:{id:'report-task',running:true,step:'Rendering',seconds:1}}};
 else if(n==='wait_for_task')result={structuredContent:{job:'demo'}};
}
frame.contentWindow.postMessage({jsonrpc:'2.0',id:m.id,result},'*');});
<\/script></body></html>`;
const server = http.createServer((req, res) => {
  const target = decodeURIComponent(req.url.split('?')[0]);
  if (target === '/host') { res.setHeader('Content-Type', 'text/html'); res.end(host); return; }
  const file = path.resolve(root, '.' + target);
  if (!file.startsWith(root + path.sep)) { res.writeHead(403); res.end(); return; }
  try { res.setHeader('Content-Type', file.endsWith('.html') ? 'text/html' : 'application/octet-stream'); res.end(fs.readFileSync(file)); } catch { res.writeHead(404); res.end(); }
});
(async () => {
  await new Promise(r => server.listen(0, '127.0.0.1', r)); const origin = 'http://127.0.0.1:' + server.address().port;
  const browser = await chromium.launch({ headless: true, channel: process.env.PW_CHANNEL || undefined });
  try {
    const page = await browser.newPage({ viewport: { width: 760, height: 1000 } }); const errors = []; const external = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('request', r => { if (!r.url().startsWith(origin) && !r.url().startsWith('data:')) external.push(r.url()); });
    await page.goto(origin + '/host'); const f = page.frameLocator('iframe');
    // 1 Check: starts on step 1, nothing preselected
    await f.locator('#s-check[aria-current="step"]').waitFor();
    await f.locator('#primary:enabled').filter({ hasText: 'Continue' }).waitFor();
    assert.equal(await f.locator('.btn.primary:visible').count(), 1);
    await f.locator('#primary').click();
    // 2 Choose: Continue stays disabled until camera and project are chosen
    await f.locator('#p-choose:visible').waitFor();
    assert.equal(await f.locator('#primary').isEnabled(), false);
    await f.locator('#model').selectOption('IS3905M');
    await f.locator('#modelInfo').filter({ hasText: '2448 x 2048' }).waitFor();
    await f.locator('.folder').first().focus(); await page.keyboard.press('Enter');
    await f.locator('#where').filter({ hasText: 'Project' }).waitFor();
    await f.locator('#useFolder:enabled').click();
    await f.locator('#selected:visible').waitFor();
    await f.locator('#primary:enabled').click();
    // 3 Prepare: one batch action, then the dashboard (no more wizard steps)
    await f.locator('#primary').filter({ hasText: 'Prepare workspace' }).waitFor();
    await f.locator('#primary').click();
    await f.locator('#p-dash:visible').waitFor();
    assert.equal(await f.locator('#steps').isVisible(), false, 'The step strip goes away on the dashboard');
    assert.match(await f.locator('#facts').innerText(), /IS3905M/);
    await f.locator('#streamEmpty:visible').waitFor();
    // the setup goes to the chat once, then the hand-off button goes away
    await f.locator('#primary').filter({ hasText: 'Start in chat' }).click();
    await f.locator('#status').filter({ hasText: 'Sent to the chat' }).waitFor();
    assert.equal(await f.locator('#primary').isVisible(), false);
    // Claude's steps stream in: a running row with the live label, then done with its note and the run result
    await page.evaluate(() => { const s = state.session; s.rev++; s.busy = true; s.items = [
      { id: 1, at: '10:00:00', label: 'Looking at an image', detail: 'img_01.png', state: 'done', seconds: 0.4, image: true },
      { id: 2, at: '10:00:05', label: 'Building the job in Vision Suite', detail: 'Ring-Check', state: 'running', seconds: 3, step: 'Pasting cells' }] });
    await f.locator('.task[data-state="running"]').waitFor();
    await f.locator('#liveStep').filter({ hasText: 'Pasting cells' }).waitFor();
    assert.equal(await f.locator('#streamCount').innerText(), '1/2');
    assert.equal(await f.locator('#badge').innerText(), 'LIVE');
    await page.evaluate(() => { const s = state.session; s.rev++; s.busy = false; Object.assign(s.items[1], { state: 'done', seconds: 21, note: 'Built Ring-Check.jobx (412 cells)' }); delete s.items[1].step; });
    await f.locator('.task[data-state="done"]').nth(1).waitFor();
    await f.locator('#live').waitFor({ state: 'hidden' });
    assert.equal(await f.locator('#streamCount').innerText(), '2/2');
    assert.match(await f.locator('.task').nth(1).innerText(), /412 cells/);
    // no setup chips and no run card: the board is Claude's work
    assert.equal(await f.locator('#dashMeta, #result').count(), 0);
    // a step with a picture opens it below the stream; a step without one is not a button
    assert.equal(await f.locator('.task.pic').count(), 1);
    assert.equal(await f.locator('.task').nth(1).getAttribute('role'), null);
    await f.locator('.task.pic').click();
    await f.locator('#shot:visible').waitFor();
    await page.waitForFunction(() => document.querySelector('iframe').contentDocument.querySelector('#shotImg')?.naturalWidth > 0);
    assert.match(await f.locator('#shotTitle').innerText(), /Looking at an image: img_01\.png/);
    assert.equal(await f.locator('.task.pic').getAttribute('aria-expanded'), 'true');
    await f.locator('#shotClose').click(); await f.locator('#shot').waitFor({ state: 'hidden' });
    await f.locator('.task.pic').focus(); await page.keyboard.press('Enter'); await f.locator('#shot:visible').waitFor();
    await page.keyboard.press('Escape'); await f.locator('#shot').waitFor({ state: 'hidden' });
    // once document_job wrote the package: its files, opened or shown in File Explorer
    assert.equal(await f.locator('#deliver').isVisible(), false);
    await page.evaluate(() => { const s = state.session; s.rev++; s.deliverables = { name: 'Ring-Check', job: 'C:/Demo/Project/Ring-Check.jobx', folder: 'C:/Demo/Project/Claude-Docs/Ring-Check',
      jobFolder: 'C:/Demo/Project', pdf: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check.pdf', zip: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check-package.zip', zipKb: 2048, at: 'Oct 15, 10:37' } });
    await f.locator('#deliver:visible').waitFor();
    assert.equal(await f.locator('#dashEyebrow').innerText(), 'PACKAGE READY');
    assert.match(await f.locator('#deliverFiles').innerText(), /Ring-Check\.pdf[\s\S]*Ring-Check-package\.zip · 2 MB[\s\S]*Ring-Check\.jobx/);
    await f.locator('#deliverFiles button', { hasText: 'Open' }).first().click();
    await f.locator('#status').filter({ hasText: 'Opened the report PDF' }).waitFor();
    await f.locator('#deliverFiles li').nth(1).locator('button').click();
    await f.locator('#status').filter({ hasText: 'Shown in File Explorer' }).waitFor();
    await f.locator('#deliverFolder').click();
    await page.waitForFunction(() => calls.filter(c => c.params && c.params.name === 'open_path').length === 3);
    const opened = (await page.evaluate(() => calls)).filter(c => c.params && c.params.name === 'open_path').map(c => c.params.arguments);
    assert.deepEqual(opened, [{ path: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check.pdf', reveal: false }, { path: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check-package.zip', reveal: true },
                              { path: 'C:/Demo/Project/Claude-Docs/Ring-Check', reveal: false }]);
    // the application plan: one headline under the eyebrow, from session.plan (a failed evaluate, refine 1 of 5)
    assert.equal(await f.locator('#planLine').isVisible(), false, 'No plan, no headline');
    await page.evaluate(() => { const s = state.session; s.rev++; s.plan = { type: 'orientation', title: 'Orientation and polarity', variant: 'two_features', node: 'refine', index: 8, count: 11,
      state: 'current', loop: [1, 5], gates: [{ label: 'labels_match', ok: false, why: '11/12' }, { label: 'speed', ok: true, why: '21 ms' }], waiting: 'edit, dry_run, preview, import.' } });
    await f.locator('#planLine:visible').waitFor();
    assert.equal(await f.locator('#planLine').innerText(), 'Plan · Orientation · 8/11 · evaluate failed · refine 1/5');
    assert.equal(await f.locator('#planLine .bad').innerText(), 'evaluate failed');
    let calls = await page.evaluate(() => calls);
    assert.equal(calls.filter(c => c.method === 'tools/call' && c.params.name === 'workspace_setup' && c.params.arguments.action === 'ready').length, 1);
    assert.equal(calls.filter(c => c.method === 'ui/message').length, 1);
    assert.ok(calls.some(c => c.method === 'ui/notifications/size-changed'), 'The panel reports its size');
    // errors stay visible in the action bar; the dashboard leads back to the setup steps
    await f.locator('#setupBtn').click(); await f.locator('#p-choose:visible').waitFor();
    await page.evaluate(() => { failNext = true }); await f.locator('#model').selectOption('IS3812M');
    await f.locator('#status.error').filter({ hasText: 'Test error' }).waitFor();
    // the chat runs an older connector than the installed one: a banner says to restart the app
    assert.equal(await f.locator('#restart').isVisible(), false);
    await page.evaluate(() => { state.server = { restartNeeded: true, restartMessage: 'Restart test' } });
    await f.locator('#model').selectOption('IS3905M');
    await f.locator('#restart').filter({ hasText: 'Restart test' }).waitFor();
    // a newer Quick Start panel shrinks this one to one line
    await page.evaluate(() => { latestPanel = 2 });
    await f.locator('#compact:visible').waitFor({ timeout: 20000 });
    // the job report panel: actual generated report, refresh through a task, open errors
    await page.evaluate(() => document.querySelector('iframe').src = '/ui/job-report.html');
    await f.locator('#title').waitFor(); await page.evaluate(() => send('ui/notifications/tool-result', { structuredContent: { job: 'demo' } }));
    await f.locator('#frame').locator('.slide.cover').waitFor(); await f.locator('#open:enabled').waitFor();
    assert.equal(await f.locator('#frame').locator('.chip.ok').count(), 2);
    await f.locator('#refresh').click(); await f.locator('#open:enabled').waitFor();
    await page.waitForFunction(() => calls.some(c => c.params && c.params.name === 'wait_for_task'));
    await page.evaluate(() => { failNext = true }); await f.locator('#open').click(); await f.locator('#msg.err').waitFor();
    assert.match(await f.locator('#msg').innerText(), /Test error/);
    // widths, dark mode and offline assets for every surface
    for (const width of [320, 390, 760, 1280]) {
      await page.setViewportSize({ width, height: 1000 });
      for (const file of ['/ui/quick-start.html#screenshot', '/ui/quick-start.html#choose', '/ui/quick-start.html#prepare', '/ui/image-walkthrough.html', '/artifacts/presentation/demo-report.html']) {
        await page.goto(origin + file);
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Page overflow at ' + width + ' ' + file);
        assert.ok(await page.evaluate(() => Array.from(document.images).every(i => i.complete && i.naturalWidth > 0)), 'Missing image');
        if (file.includes('/ui/')) { await page.evaluate(() => document.documentElement.dataset.theme = 'dark'); assert.equal(await page.locator('body').evaluate(el => getComputedStyle(el).backgroundColor), 'rgb(18, 18, 18)'); }
      }
    }
    // the report prints as 16:9 pages
    await page.goto(origin + '/artifacts/presentation/demo-report.html');
    await page.pdf({ path: path.join(artifacts, 'report-print.pdf'), preferCSSPageSize: true, printBackground: true });
    // captures come from the real HTML, never drawn mock screenshots
    fs.mkdirSync(path.join(root, 'docs/images'), { recursive: true });
    await page.setViewportSize({ width: 760, height: 1000 }); await page.goto(origin + '/ui/quick-start.html#screenshot');
    await page.locator('.shell').screenshot({ path: path.join(root, 'docs/images/quick-start-panel.png') });
    await page.setViewportSize({ width: 390, height: 1000 }); await page.locator('.shell').screenshot({ path: path.join(root, 'docs/images/quick-start-mobile.png') });
    await page.setViewportSize({ width: 760, height: 1000 }); await page.goto(origin + '/ui/image-walkthrough.html'); await page.waitForTimeout(300);
    await page.locator('.shell').screenshot({ path: path.join(root, 'docs/images/image-walkthrough.png') });
    await page.setViewportSize({ width: 1120, height: 700 }); await page.goto(origin + '/artifacts/presentation/demo-report.html');
    await page.screenshot({ path: path.join(root, 'docs/images/job-report.png') });
    await page.screenshot({ path: path.join(artifacts, 'report-full.png'), fullPage: true });
    assert.deepEqual(errors, []); assert.deepEqual(external, []);
    console.log('Widgets: three-step setup, in-panel folders, prepare, live dashboard stream, step pictures, deliverables, plan headline and chat hand-off, errors, superseded panel, report task refresh, 4 widths, dark mode, print and offline assets passed.');
  } finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
