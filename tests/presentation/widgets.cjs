// Browser integration checks against a mock MCP host; no Vision Suite calls.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../..');
const artifacts = path.join(root, 'artifacts/presentation');
const quick = fs.readFileSync(path.join(root, 'ui/quick-start.html'), 'utf8');
const sample = new Function('return ' + quick.match(/var SAMPLE = (\{[\s\S]*?\});\s*function demo/)[1])();
const report = fs.readFileSync(path.join(artifacts, 'demo-report.html'), 'utf8');
const initial = structuredClone(sample.structuredContent);
initial.ready = false; initial.choices.projectFolder = null;
const host = `<!doctype html><html><head><style>body{margin:0}iframe{border:0;width:100%;height:1300px}</style></head><body><iframe title="MCP widget" src="/ui/quick-start.html"></iframe><script>
window.calls=[];window.state=${JSON.stringify(initial)};window.report=${JSON.stringify(report).replace(/</g,'\\u003c')};window.failNext=false;
const frame=document.querySelector('iframe');
function send(method,params){frame.contentWindow.postMessage({jsonrpc:'2.0',method,params},'*')};window.send=send;
addEventListener('message',async e=>{const m=e.data;if(!m||!m.method)return;window.calls.push(m);if(m.id===undefined)return;
let result={};
if(m.method==='ui/initialize'){result={hostContext:{theme:'light',availableDisplayModes:['inline','fullscreen']}};setTimeout(()=>send('ui/notifications/tool-result',{structuredContent:window.state}),20)}
if(m.method==='tools/call'){
 const a=m.params.arguments;
 if(window.failNext){window.failNext=false;result={isError:true,content:[{type:'text',text:'Test error: connection unavailable'}]}}
 else if(m.params.name==='quick_start'){
  if(a.project_folder)window.state.choices.projectFolder=a.project_folder;
  if(a.emulator_model)window.state.choices.emulatorModel=a.emulator_model;
  if(a.action==='ready'){await new Promise(r=>setTimeout(r,80));window.state.ready=true}
  result={structuredContent:window.state};
 } else if(m.params.name==='browse_folders')result={structuredContent:{path:a.path||'C:/Demo',parent:'C:/',folders:[{name:'Demo project',path:'C:/Demo/Project',jobs:1,images:4}],here:{jobs:1,images:4}}};
 else if(m.params.name==='job_report_view')result={structuredContent:{job:'demo',title:'Ring integrity inspection',report:'demo.html',folder:'demo',zip:'demo.zip',html:window.report}};
 else if(m.params.name==='document_job')result={structuredContent:{task:{id:'report-task',running:true,step:'Rendering',seconds:1}}};
 else if(m.params.name==='wait_for_task')result={structuredContent:{job:'demo'}};
}
frame.contentWindow.postMessage({jsonrpc:'2.0',id:m.id,result},'*');});
<\/script></body></html>`;
const server = http.createServer((req,res)=>{
 const target = decodeURIComponent(req.url.split('?')[0]);
 if(target==='/host'){res.setHeader('Content-Type','text/html');res.end(host);return;}
 const file=path.resolve(root,'.'+target);
 if(!file.startsWith(root+path.sep)){res.writeHead(403);res.end();return;}
 try{res.setHeader('Content-Type',file.endsWith('.html')?'text/html':'application/octet-stream');res.end(fs.readFileSync(file));}catch{res.writeHead(404);res.end();}
});
(async()=>{
 await new Promise(r=>server.listen(0,'127.0.0.1',r));const origin='http://127.0.0.1:'+server.address().port;
 const browser=await chromium.launch({headless:true});
 try{
 const page=await browser.newPage({viewport:{width:760,height:1000}});const errors=[];const external=[];
 page.on('pageerror',e=>errors.push(e.message));
 page.on('request',r=>{if(!r.url().startsWith(origin)&&!r.url().startsWith('data:'))external.push(r.url());});
 await page.goto(origin+'/host');const f=page.frameLocator('iframe');
 await f.locator('#continue').filter({hasText:'Choose project folder'}).waitFor();
 assert.equal(await f.locator('button.primary:visible').count(),1);
 await f.locator('#continue').click();await f.locator('#useFolder:enabled').waitFor();
 assert.equal(await f.locator('button.primary:visible').count(),1);
 await f.locator('.folder-button').focus();await page.keyboard.press('Enter');
 await f.locator('#where').filter({hasText:'Project'}).waitFor();
 await f.locator('#useFolder').click();await f.locator('#continue').filter({hasText:'Prepare workspace'}).waitFor();
 await f.locator('#continue').click();await f.locator('#continue').filter({hasText:'Start working'}).waitFor();
 assert.equal(await f.locator('button.primary:visible').count(),1);
 await f.locator('#continue').click();await f.locator('#status').filter({hasText:'Continue in the chat'}).waitFor();
 const calls=await page.evaluate(()=>calls);
 assert.equal(calls.filter(c=>c.method==='tools/call'&&c.params.name==='quick_start'&&c.params.arguments.action==='ready').length,1);
 assert.equal(calls.filter(c=>c.method==='ui/message').length,1);
 await page.evaluate(()=>{state.ready=false;state.checks=[{label:'Vision Suite unavailable',state:'fail',fix:'Start Vision Suite and check again.'}];send('ui/notifications/tool-result',{structuredContent:state});});
 await f.locator('#checkPanel[open]').waitFor();assert.match(await f.locator('#checks').innerText(),/Start Vision Suite/);
 await page.evaluate(()=>{failNext=true});await f.locator('#continue').click();await f.locator('#logPanel[open]').waitFor();
 assert.match(await f.locator('#log').innerText(),/Test error/);assert.equal(await f.locator('#continue').isEnabled(),true);
 // Reuse the bridge to load the actual generated report, refresh through a task, and surface open errors.
 await page.evaluate(()=>document.querySelector('iframe').src='/ui/job-report.html');
 await f.locator('#title').waitFor();await page.evaluate(()=>send('ui/notifications/tool-result',{structuredContent:{job:'demo'}}));
 await f.locator('#frame .report-cover').waitFor();await f.locator('#open:enabled').waitFor();
 assert.equal(await f.locator('.result-chip.pass').count(),2);
 await f.locator('#more summary').click();await f.locator('#refresh').click();await f.locator('#open:enabled').waitFor();
 await page.waitForFunction(()=>calls.some(c=>c.params&&c.params.name==='wait_for_task'));
 await page.evaluate(()=>{failNext=true});await f.locator('#open').click();await f.locator('#msg.err').waitFor();
 assert.match(await f.locator('#msg').innerText(),/Test error/);
 // Viewport and offline asset coverage for both presentation surfaces.
 for(const width of [320,390,760,1280]){
  await page.setViewportSize({width,height:1000});
  for(const file of ['/ui/quick-start.html#screenshot','/artifacts/presentation/demo-report.html']){
   await page.goto(origin+file);await page.evaluate(()=>document.fonts.ready);
   assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),'Page overflow at '+width+' '+file);
   assert.ok(await page.evaluate(()=>Array.from(document.images).every(i=>i.complete&&i.naturalWidth>0)),'Missing image');
   if(file.includes('quick')){await page.evaluate(()=>document.documentElement.dataset.theme='dark');assert.equal(await page.locator('body').evaluate(el=>getComputedStyle(el).backgroundColor),'rgb(22, 23, 25)');}
  }
 }
 // Technical disclosures must print in full and restore their collapsed state.
 await page.evaluate(()=>dispatchEvent(new Event('beforeprint')));assert.equal(await page.locator('details:not([open])').count(),0);
 await page.evaluate(()=>dispatchEvent(new Event('afterprint')));
 assert.equal(await page.locator('details[open]').count(),0);
 await page.pdf({path:path.join(artifacts,'report-print.pdf'),format:'A4',printBackground:true});
 assert.equal(await page.locator('details[open]').count(),0);
 // Captures are generated from real HTML, never drawn mock screenshots.
 fs.mkdirSync(path.join(root,'docs/images'),{recursive:true});
 await page.setViewportSize({width:760,height:1000});await page.goto(origin+'/ui/quick-start.html#screenshot');await page.evaluate(()=>document.fonts.ready);
 await page.locator('.shell').screenshot({path:path.join(root,'docs/images/quick-start-panel.png')});
 await page.setViewportSize({width:390,height:1000});await page.locator('.shell').screenshot({path:path.join(root,'docs/images/quick-start-mobile.png')});
 await page.setViewportSize({width:1120,height:1020});await page.goto(origin+'/artifacts/presentation/demo-report.html');await page.evaluate(()=>document.fonts.ready);
 await page.screenshot({path:path.join(root,'docs/images/job-report.png')});
 await page.screenshot({path:path.join(artifacts,'report-full.png'),fullPage:true});
 assert.deepEqual(errors,[]);assert.deepEqual(external,[]);
 console.log('Widgets: one-path setup, keyboard folders, busy/action dispatch, errors, report task refresh, 4 widths, dark mode, print and offline assets passed.');
 } finally {await browser.close();server.close();}
})().catch(e=>{console.error(e);server.close();process.exitCode=1;});
