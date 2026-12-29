'use strict';
// Offline DOM regression test. Run with Node and an installed Chromium:
// BLUEGATE_CHROME_EXECUTABLE=chromium node tests/browser-harness/ux-small-wins.cjs
// No DB, API server, ports, network fixtures, or real credentials are used.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const {pathToFileURL} = require('node:url');
const {spawnSync} = require('node:child_process');
const root = path.resolve(__dirname, '../../src/DbCompare.Web/wwwroot');
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'bluegate-ux-'));
try {
 const fixture = `<script>
 window.fetch = async url => new Response(JSON.stringify(url === '/api/session' ?
   {token:'synthetic', idleSeconds:60} : url === '/api/history' ? [] : {}));
 </script>`;
 const tests = `<script>
 window.addEventListener('DOMContentLoaded', async () => {
  const check=(condition,message)=>{if(!condition)throw Error(message);};
  const result=document.createElement('output');result.id='ux-test';document.body.append(result);
  try {
   const event=(id,type)=>$(id).dispatchEvent(new Event(type,{bubbles:true}));
   const key=(id,name)=>$(id).dispatchEvent(new KeyboardEvent('keydown',{key:name,bubbles:true,cancelable:true}));
   const tableKey=(schema,name)=>JSON.stringify([schema,name]);
   catalogAvailable=true;setUiMode('data');
   observeCatalog(['one','two'].map(name=>({row:{key:{kind:'Table',schema:'dbo',name},id:name,source:{},target:{}}})));
   $('catalogTable').value=tableKey('dbo','one');event('catalogTable','change');
   check($('table').value==='one','catalog selection fills table');
   $('table').value='manual';event('table','input');
   check($('catalogTable').value==='','manual table edit clears stale catalog selection');
   $('catalogTable').value=tableKey('dbo','one');event('catalogTable','change');
   check($('table').value==='one','previous catalog table can be reselected');
   $('table').value='two';event('table','input');
   check($('catalogTable').value===tableKey('dbo','two'),'matching manual table updates selector');
   $('schema').value='another';event('schema','input');
   check($('catalogTable').value==='','schema identity is also checked');
   $('schema').value='dbo';event('schema','input');
   connected=true;mode='data';$('results').hidden=false;dataOptionsSnapshot=readDataOptions();selection.set('fixture','fixture');
   window.confirm=()=>false;
   $('catalogTable').value=tableKey('dbo','one');event('catalogTable','change');
   check($('table').value==='two' && $('catalogTable').value===tableKey('dbo','two') && selection.has('fixture'),'cancel preserves previous table, catalog and selection');
   selection.clear();
   const column={name:'value',nativeType:'text'},reason='Synthetic blocked reason <not markup>';
   statusData={data:{source:{columns:[column]},key:['id']}};
   const cell=value=>({kind:'Text',value});
   const row={id:'row',state:'Different',rowSelectable:false,source:{key:[cell('1')],cells:[cell('a'.repeat(100))]},target:{key:[cell('1')],cells:[cell('b')]},changes:[{id:'change',column:'value',selectable:false,unsupportedReason:reason}]};
   renderDataGrid({rows:[row]});
   const blocked=document.querySelector('.cell-blocked');
   check(blocked && blocked.textContent.includes(reason) && blocked.getBoundingClientRect().height>0,'blocked reason visible without hovering');
   check(!blocked.children.length && document.querySelector('[data-selection-id="change"]').disabled,'reason rendered as text and selection remains disabled');
   document.querySelector('.grid-cell .small-action').click();
   check($('detailDeps').hidden && $('detailRisks').hidden,'data detail hides DDL-only tabs');
   $('detailDiff').focus();key('detailDiff','ArrowRight');
   check(document.activeElement===$('detailJson'),'right skips hidden tabs');
   key('detailJson','ArrowLeft');check(document.activeElement===$('detailDiff'),'left skips hidden tabs');
   key('detailDiff','End');check(document.activeElement===$('detailJson'),'End selects last visible tab');
   key('detailJson','Home');check(document.activeElement===$('detailDiff'),'Home selects first visible tab');
   result.textContent='PASS';
  }catch(e){result.textContent='FAIL: '+e.message;}
 });
 </script>`;
 const html=fs.readFileSync(path.join(root,'index.html'),'utf8')
   .replace('href="/app.css"','href="app.css"')
   .replace('src="/comparison.js"','src="comparison.js"')
   .replace('src="/app.js"','src="app.js"')
   .replace('</head>',fixture+'</head>').replace('</body>',tests+'</body>');
 for(const name of ['app.css','app.js','comparison.js'])fs.copyFileSync(path.join(root,name),path.join(temp,name));
 const entry=path.join(temp,'index.html');fs.writeFileSync(entry,html);
 const run=spawnSync(process.env.BLUEGATE_CHROME_EXECUTABLE || 'chromium',[
  '--headless','--disable-gpu','--disable-background-networking','--no-first-run',
  '--user-data-dir='+path.join(temp,'profile'),'--dump-dom','--virtual-time-budget=1000',pathToFileURL(entry).href
 ],{encoding:'utf8',timeout:30000,maxBuffer:2*1024*1024});
 if(run.error)throw run.error;
 assert.equal(run.status,0,'Chromium exited unsuccessfully');
 const outcome=run.stdout.match(/<output id="ux-test">([^<]*)<\/output>/)?.[1];
 assert.equal(outcome,'PASS');
 console.log('PASS offline UI: catalog identity, blocked reason and visible keyboard tabs');
} finally {fs.rmSync(temp,{recursive:true,force:true});}
