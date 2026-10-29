// Browser integration checks against a mock MCP host; no Vision Suite calls.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const artifacts = path.join(root, 'artifacts/presentation');
const PNG = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=';
// the side pane: the connector serves the same page marked as the pane, and answers its calls over HTTP (POST /call)
const pane = { calls: [], session: { rev: 3, latestPanel: 0, started: true, busy: true, sinceStep: 0, dashboardUrl: 'http://127.0.0.1:47800/',
  choices: { emulatorModel: 'IS3905M', projectFolder: 'C:/Demo/Project', projectLabel: 'Accounts/Project', job: 'new', imageFolder: 'C:/Demo/Project' },
  imageSets: { train: 8, test: 2 }, modelInfo: { IS3905M: { width: 2448, height: 2048, mp: 5 } },
  items: [{ id: 1, at: '10:00:00', label: 'Image 1 - good ring', detail: 'img_01.png', state: 'done', seconds: 0.4, image: true, says: 'Even coating all the way round.' },
          { id: 2, at: '10:00:05', label: 'Building the job in Vision Suite', detail: 'Ring-Check', state: 'running', seconds: 3, step: 'Pasting cells' }] } };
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
window.calls=[];window.state=${JSON.stringify(fresh)};window.failNext=false;window.latestPanel=1;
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
 else if(n==='image_preview')result=a.step===1||a.step===3?{content:[{type:'image',data:'${PNG}',mimeType:'image/png'},{type:'text',text:'step '+a.step}]}:{isError:true,content:[{type:'text',text:'No picture kept'}]};
 else if(n==='open_path')result={content:[{type:'text',text:'Opened'}]};
 else if(n==='stop_task'){const s=window.state.session;s.rev++;const run=s.items.filter(i=>i.state==='running').pop();if(run){run.state='stopped';run.note='Stopped by you at 10:02:04'}s.busy=false;s.stop={at:'10:02:04',label:run?run.label:'You pressed Stop',released:true};result={content:[{type:'text',text:'Stopped.'}]}}
 else if(n==='wait_for_task')result={structuredContent:{job:'demo'}};
 else if(n==='approach_feedback'){const s=window.state.session;s.rev++;if(a.answer==='agree'){s.plan.node='design';delete s.plan.approach}else s.plan.approach.feedback=[{kind:a.answer,text:a.text,at:'10:04'}];result={content:[{type:'text',text:'Sent.'}]}}
}
frame.contentWindow.postMessage({jsonrpc:'2.0',id:m.id,result},'*');});
<\/script></body></html>`;
const server = http.createServer((req, res) => {
  const target = decodeURIComponent(req.url.split('?')[0]);
  if (target === '/host') { res.setHeader('Content-Type', 'text/html'); res.end(host); return; }
  if (target === '/pane') {
    res.setHeader('Content-Type', 'text/html');
    res.end(fs.readFileSync(path.join(root, 'ui/quick-start.html'), 'utf8').replace('</head>', '<meta name="isvs-pane" content="1">\n</head>'));
    return;
  }
  if (target === '/call' && req.method === 'POST') {
    let body = ''; req.on('data', d => { body += d; });
    req.on('end', () => {
      const p = JSON.parse(body), s = pane.session; let r;
      pane.calls.push({ name: p.name, mark: req.headers['x-isvs-dashboard'], args: p.arguments });
      if (p.name === 'session_status') r = { structuredContent: s };
      else if (p.name === 'approach_feedback') {
        s.rev++;
        if (p.arguments.answer === 'agree') { s.plan.node = 'design'; delete s.plan.approach; }
        else s.plan.approach.feedback = [{ kind: p.arguments.answer, text: p.arguments.text, at: '10:04' }];
        r = { content: [{ type: 'text', text: 'Sent.' }] };
      }
      else if (p.name === 'stop_task') {
        s.rev++; const run = s.items.find(i => i.state === 'running');
        if (run) { run.state = 'stopped'; run.note = 'Stopped by you at 10:00:09'; }
        s.busy = false; s.sinceStep = 4; s.stop = { at: '10:00:09', label: run ? run.label : 'You pressed Stop', released: false };
        r = { content: [{ type: 'text', text: 'Stopped.' }] };
      } else if (p.name === 'image_preview') r = { content: [{ type: 'image', data: PNG, mimeType: 'image/png' }] };
      else r = { isError: true, content: [{ type: 'text', text: 'Not a dashboard call' }] };
      res.setHeader('Content-Type', 'application/json'); res.end(JSON.stringify(r));
    });
    return;
  }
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
      { id: 1, at: '10:00:00', stage: 'Study the images and the request', label: 'Looking at an image', detail: 'img_01.png', state: 'done', seconds: 0.4, image: true },
      { id: 2, at: '10:00:05', stage: 'Build with verify', label: 'Building Ring-Check in Vision Suite', detail: 'from a blank job', state: 'running', seconds: 3, step: 'Pasting cells' }] });
    await f.locator('.task[data-state="running"]').waitFor();
    await f.locator('#liveStep').filter({ hasText: 'Pasting cells' }).waitFor();
    assert.equal(await f.locator('#streamCount').count(), 0, 'No step count in the header');
    // the corner: Stop while Claude works, beside the setup chip (no status badge on the dashboard)
    assert.equal(await f.locator('#badge').isVisible(), false);
    await f.locator('.appbar #stopBtn:visible').waitFor();
    // newest on top, each plan step's rows under its heading
    assert.match(await f.locator('.task').first().innerText(), /Building Ring-Check/);
    assert.deepEqual(await f.locator('.tasks .stage').allInnerTexts(), ['BUILD WITH VERIFY', 'STUDY THE IMAGES AND THE REQUEST']);
    await page.evaluate(() => { const s = state.session; s.rev++; s.items.push({ id: 9, at: '10:00:30', stage: 'Run the training images', label: 'Next: Run the training images', note: 'Build with verify: checks passed', state: 'next' }); });
    await f.locator('.task[data-state="next"]').waitFor();
    assert.match(await f.locator('.task').first().innerText(), /Next: Run the training images[\s\S]*Build with verify: checks passed/);
    assert.equal(await f.locator('.tasks .stage').first().innerText(), 'RUN THE TRAINING IMAGES');
    await page.evaluate(() => { const s = state.session; s.rev++; s.items = s.items.filter(i => i.id !== 9); });
    await page.evaluate(() => { const s = state.session; s.rev++; s.busy = false; Object.assign(s.items[1], { state: 'done', seconds: 21, note: 'Built Ring-Check.jobx (412 cells)' }); delete s.items[1].step; });
    await f.locator('.task[data-state="done"]').nth(1).waitFor();
    await f.locator('#live').waitFor({ state: 'hidden' });
    assert.equal(await f.locator('#stopBtn').isVisible(), false);
    assert.match(await f.locator('.task').first().innerText(), /412 cells/);
    // no setup chips and no run card: the board is Claude's work
    assert.equal(await f.locator('#dashMeta, #result').count(), 0);
    // the picture pane shows the newest step's picture by itself; a step without one is not a button
    assert.equal(await f.locator('.task.pic').count(), 1);
    assert.equal(await f.locator('.task').first().getAttribute('role'), null);
    await page.waitForFunction(() => document.querySelector('iframe').contentDocument.querySelector('#shotImg')?.naturalWidth > 0);
    assert.match(await f.locator('#shotTitle').innerText(), /Looking at an image: img_01\.png/);
    assert.equal(await f.locator('.task.pic').getAttribute('aria-pressed'), 'true');
    assert.equal(await f.locator('#shotLatest').isVisible(), false);
    // a newer picture takes over, with Claude's note; picking the older step holds it until Latest
    await page.evaluate(() => { const s = state.session; s.rev++; s.items.push({ id: 3, at: '10:01:00', label: 'Image 7 - gap at the top', detail: 'img_07.png', state: 'done', seconds: 0.5, image: true, says: "The band breaks at 12 o'clock." }); });
    await f.locator('#shotTitle').filter({ hasText: 'Image 7 - gap at the top' }).waitFor();
    assert.match(await f.locator('#shotSays').innerText(), /12 o'clock/);
    await f.locator('.task.pic').last().click();
    await f.locator('#shotTitle').filter({ hasText: 'img_01.png' }).waitFor();
    await f.locator('#shotLatest:visible').click();
    await f.locator('#shotTitle').filter({ hasText: 'Image 7' }).waitFor();
    await f.locator('.task.pic').last().focus(); await page.keyboard.press('Enter');
    await f.locator('#shotTitle').filter({ hasText: 'img_01.png' }).waitFor();
    // the setup sits in the corner: the camera on the chip, the rest on hover
    assert.equal(await f.locator('#setupChipText').innerText(), 'IS3905M');
    assert.equal(await f.locator('#facts').isVisible(), false);
    await f.locator('#setupChip').hover(); await f.locator('#facts:visible').waitFor();
    await page.mouse.move(5, 995);
    // Stop is at hand in the corner while a step runs; the row and the header say stopped at once
    await page.evaluate(() => { const s = state.session; s.rev++; s.busy = true; s.items.push({ id: 4, at: '10:02:00', label: 'Running the job on images', detail: 'train', state: 'running', seconds: 2, step: 'Image 3 of 8' }); });
    await f.locator('#stopBtn:visible').click();
    await f.locator('#stopped:visible').waitFor();
    assert.equal(await f.locator('#stopBtn').isVisible(), false);
    assert.equal(await f.locator('#dashEyebrow').innerText(), 'STOPPED BY YOU');
    await f.locator('.task[data-state="stopped"]').waitFor();
    assert.equal(await f.locator('#live').isVisible(), false);
    await page.evaluate(() => { const s = state.session; s.rev++; delete s.stop; });
    await f.locator('#stopped').waitFor({ state: 'hidden' });
    // once document_job wrote the package: one button in the corner opens its report
    assert.equal(await f.locator('#deliverBtn').isVisible(), false);
    await page.evaluate(() => { const s = state.session; s.rev++; s.deliverables = { name: 'Ring-Check', job: 'C:/Demo/Project/Ring-Check.jobx', folder: 'C:/Demo/Project/Claude-Docs/Ring-Check',
      jobFolder: 'C:/Demo/Project', pdf: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check.pdf', zip: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check-package.zip', zipKb: 2048, at: 'Oct 15, 10:37' } });
    await f.locator('.appbar #deliverBtn:visible').waitFor();
    assert.equal(await f.locator('#dashEyebrow').innerText(), 'PACKAGE READY');
    assert.match(await f.locator('#deliverBtn').getAttribute('title'), /Ring-Check report \(Ring-Check\.pdf\), written Oct 15, 10:37/);
    await f.locator('#deliverBtn').click();
    await f.locator('#status').filter({ hasText: 'Opened the Ring-Check report' }).waitFor();
    const opened = (await page.evaluate(() => calls)).filter(c => c.params && c.params.name === 'open_path').map(c => c.params.arguments);
    assert.deepEqual(opened, [{ path: 'C:/Demo/Project/Claude-Docs/Ring-Check/Ring-Check.pdf', reveal: false }]);
    // the application plan: one headline under the eyebrow, from session.plan (a failed evaluate, refine 1 of 5)
    assert.equal(await f.locator('#planLine').isVisible(), false, 'No plan, no headline');
    await page.evaluate(() => { const s = state.session; s.rev++; s.plan = { type: 'orientation', title: 'Orientation and polarity', variant: 'two_features', node: 'refine', index: 8, count: 11,
      state: 'current', loop: [1, 5], gates: [{ label: 'labels_match', ok: false, why: '11/12' }, { label: 'speed', ok: true, why: '21 ms' }], waiting: 'edit, dry_run, preview, import.' } });
    await f.locator('#planLine:visible').waitFor();
    assert.equal(await f.locator('#planLine').innerText(), 'Plan · Orientation');
    assert.equal(await f.locator('#h-stream').count(), 0, 'No title over the feed');
    let calls = await page.evaluate(() => calls);
    assert.equal(calls.filter(c => c.method === 'tools/call' && c.params.name === 'workspace_setup' && c.params.arguments.action === 'ready').length, 1);
    assert.equal(calls.filter(c => c.method === 'ui/message').length, 1);
    assert.ok(calls.some(c => c.method === 'ui/notifications/size-changed'), 'The panel reports its size');
    // the researched approach: a card asks the user; Agree goes to the connector and, from the chat panel, into the chat
    const approach = { rev: 1, at: '10:03', ready: true, asked: true, feedback: [], problems: [{ problem: 'Find the ring', choice: 'FindCircle', why: 'radius 120 ± 0.6 px on 8/8',
      candidates: [{ tool: 'FindCircle', family: 'edge', chosen: true, evidence: 'contrast 96 on 8/8' }, { tool: 'FindPatMaxRedLine', family: 'PatMax', evidence: 'score 0.62 on a gap' }] }] };
    assert.equal(await f.locator('#approach').isVisible(), false, 'No approach to agree, no card');
    await page.evaluate(a => { const s = state.session; s.rev++; s.plan = Object.assign({}, s.plan, { node: 'strategy', approach: a }); }, approach);
    await f.locator('#approach:visible').waitFor();
    assert.match(await f.locator('#approachList').innerText(), /FindCircle[\s\S]*EDGE · RECOMMENDED[\s\S]*contrast 96/);
    await f.locator('#approachAgree').click();
    await f.locator('#approach').waitFor({ state: 'hidden' });
    calls = await page.evaluate(() => calls);
    assert.deepEqual(calls.filter(c => c.method === 'tools/call' && c.params.name === 'approach_feedback').map(c => c.params.arguments), [{ answer: 'agree', text: '', rev: 1 }]);
    assert.ok(calls.some(c => c.method === 'ui/message' && /I agree the approach/.test(c.params.content[0].text)), 'The chat panel says the answer in the chat');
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
    // the side pane: the same dashboard from the connector over HTTP (no chat bridge), the setup steps gone, Stop with the header
    const pp = await browser.newPage({ viewport: { width: 1000, height: 760 } }); pp.on('pageerror', e => errors.push(e.message));
    await pp.goto(origin + '/pane');
    await pp.locator('.task[data-state="running"]').waitFor();
    assert.ok(await pp.evaluate(() => document.documentElement.classList.contains('pane')), 'The pane layout is on');
    assert.equal(await pp.locator('#steps').isVisible(), false); assert.equal(await pp.locator('#primary').isVisible(), false);
    assert.equal(await pp.locator('#h-dash').innerText(), 'Project');
    assert.match(await pp.locator('#shotTitle').innerText(), /Image 1 - good ring/);
    assert.match(await pp.locator('#shotSays').innerText(), /Even coating/);
    await pp.locator('#stopBtn').click();
    await pp.locator('#stopped:visible').waitFor();
    assert.equal(await pp.locator('#stopBtn').isVisible(), false);
    await pp.locator('.task[data-state="stopped"]').waitFor();
    await pp.locator('#stoppedSub').filter({ hasText: 'Letting go' }).waitFor();
    pane.session.rev++; pane.session.stop.released = true;
    await pp.locator('#stoppedSub').filter({ hasText: 'Vision Suite is free' }).waitFor({ timeout: 8000 });
    assert.ok(pane.calls.some(c => c.name === 'stop_task'), 'Stop goes to the connector');
    // the approach card in the side pane: Tweak carries the user's words, Agree goes back to the connector (the pane cannot reach the chat)
    pane.session.rev++; delete pane.session.stop;
    pane.session.plan = { type: 'presence', title: 'Presence, absence and coverage', node: 'strategy', node_title: 'Research and agree the approach', approach: Object.assign({}, approach, { rev: 2 }) };
    await pp.locator('#approach:visible').waitFor();
    await pp.locator('#approachTweak').click();
    await pp.locator('#approachText').fill('Try calipers on the rim');
    await pp.locator('#approachSend').click();
    await pp.locator('#approachSaid').filter({ hasText: 'Try calipers on the rim' }).waitFor();
    fs.mkdirSync(artifacts, { recursive: true });
    await pp.locator('#approach').screenshot({ path: path.join(artifacts, 'approach-card.png') });
    await pp.locator('#approachAgree').click();
    await pp.locator('#approach').waitFor({ state: 'hidden' });
    await pp.locator('#status').filter({ hasText: 'tell it in the chat to go on' }).waitFor();
    assert.deepEqual(pane.calls.filter(c => c.name === 'approach_feedback').map(c => [c.args.answer, c.args.text, c.args.rev]), [['tweak', 'Try calipers on the rim', 2], ['agree', '', 2]]);
    assert.ok(pane.calls.every(c => c.mark === '1'), 'Every pane call carries the dashboard header');
    await pp.close();
    // widths, dark mode and offline assets for every surface
    for (const width of [320, 390, 760, 1280]) {
      await page.setViewportSize({ width, height: 1000 });
      for (const file of ['/ui/quick-start.html#screenshot', '/ui/quick-start.html#choose', '/ui/quick-start.html#prepare', '/ui/quick-start.html#pane', '/ui/quick-start.html#pane-approach', '/artifacts/presentation/demo-report.html']) {
        await page.goto(origin + file);
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Page overflow at ' + width + ' ' + file);
        assert.ok(await page.evaluate(() => Array.from(document.images).every(i => i.complete && i.naturalWidth > 0)), 'Missing image');
        if (file.includes('/ui/')) { await page.evaluate(() => document.documentElement.dataset.theme = 'dark'); assert.equal(await page.locator('body').evaluate(el => getComputedStyle(el).backgroundColor), 'rgb(18, 18, 18)'); }
      }
    }
    // the report prints as 16:9 pages
    await page.goto(origin + '/artifacts/presentation/demo-report.html');
    await page.pdf({ path: path.join(artifacts, 'report-print.pdf'), preferCSSPageSize: true, printBackground: true });
    // nothing runs under the yellow footer of a printed page: the results pictures, the overall results page and its
    // statistics cards packed into columns, and the job's 12 steps in plain English over two pages; no page is titled
    // "(continued)"
    for (const file of ['demo-report.html', 'big-report.html']) {
      await page.setViewportSize({ width: 1280, height: 720 });
      await page.goto(origin + '/artifacts/presentation/' + file);
      await page.emulateMedia({ media: 'print' });
      const under = await page.evaluate(() => Array.from(document.querySelectorAll('.slide')).flatMap((s, i) => {
        const band = s.querySelector(':scope > .band');
        if (!band) return [];
        const top = band.getBoundingClientRect().top;
        const hit = Array.from(s.querySelectorAll('*')).find(e => !band.contains(e) && e.getBoundingClientRect().height > 0 && e.getBoundingClientRect().bottom > top + 1);
        return hit ? [i + ' ' + (s.querySelector('h2') || {}).textContent + ': ' + hit.tagName + '.' + hit.className] : [];
      }));
      assert.deepEqual(under, [], 'Content under the footer in ' + file);
      if (file === 'big-report.html') {
        const walk = await page.evaluate(() => ({ continued: Array.from(document.querySelectorAll('h2')).filter(h => /continued/i.test(h.textContent)).length,
          lists: document.querySelectorAll('ol.howto').length, steps: document.querySelectorAll('ol.howto > li').length,
          packed: document.querySelectorAll('[data-pack].packed > .pcol').length,
          last: Array.from(document.querySelectorAll('h2')).map(h => h.textContent).pop() }));
        // this job has no settings, so no appendix: maintenance is its last page (the demo's appendix comes last, below)
        assert.ok(walk.continued === 0 && walk.lists === 2 && walk.steps === 12 && walk.packed >= 2 && walk.last === 'Maintenance and next steps',
          'The 12 plain steps on two pages, the cards packed, no "(continued)" page: ' + JSON.stringify(walk));
      } else {
        const last = await page.evaluate(() => Array.from(document.querySelectorAll('h2')).map(h => h.textContent).pop());
        assert.match(last, /^Appendix: settings/, 'The appendix is the last page');
      }
      await page.emulateMedia({ media: null });
    }
    // captures come from the real HTML, never drawn mock screenshots
    fs.mkdirSync(path.join(root, 'docs/images'), { recursive: true });
    await page.setViewportSize({ width: 760, height: 1000 }); await page.goto(origin + '/ui/quick-start.html#screenshot');
    await page.locator('.shell').screenshot({ path: path.join(root, 'docs/images/quick-start-panel.png') });
    await page.setViewportSize({ width: 390, height: 1000 }); await page.locator('.shell').screenshot({ path: path.join(root, 'docs/images/quick-start-mobile.png') });
    await page.setViewportSize({ width: 1100, height: 760 }); await page.goto(origin + '/ui/quick-start.html#pane'); await page.waitForTimeout(300);
    await page.screenshot({ path: path.join(root, 'docs/images/dashboard-pane.png') });
    await page.setViewportSize({ width: 1120, height: 700 }); await page.goto(origin + '/artifacts/presentation/demo-report.html');
    await page.screenshot({ path: path.join(root, 'docs/images/job-report.png') });
    await page.screenshot({ path: path.join(artifacts, 'report-full.png'), fullPage: true });
    assert.deepEqual(errors, []); assert.deepEqual(external, []);
    console.log('Widgets: three-step setup, in-panel folders, prepare, live dashboard stream, picture pane, setup popover, Stop, deliverables, plan headline, approach card (Agree / Tweak) and chat hand-off, errors, superseded panel, side pane over HTTP, 4 widths, dark mode, print (nothing under the report footer) and offline assets passed.');
  } finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
