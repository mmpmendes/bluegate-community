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
   // The production UI now checks session status before unlocking controls.
   // Wait for that asynchronous bootstrap rather than racing user events.
   for(let i=0;i<100&&(token!=='synthetic'||busy||applyPending);i++)await new Promise(resolve=>setTimeout(resolve,1));
   check(token==='synthetic'&&!busy&&!applyPending,'session bootstrap completed before user interaction');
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
   closeDetail(false);$('review').hidden=false;selection.set('fixture','fixture');updateSelection();
   await $('selectionList').querySelector('button').onclick();
   check(selection.size===0 && $('selectionBar').hidden && document.activeElement===$('clear'),'removing last item restores focus to visible review control');
   const originalFetch=window.fetch,requests=[];let hold=false,release,fail=false;
   window.fetch=async url=>{
    if(!url.startsWith('/api/data/page?'))return originalFetch(url);
    const after=Number(new URL(url,'https://fixture.invalid').searchParams.get('after'));requests.push(after);
    const response=()=>fail?new Response(JSON.stringify({code:'fixture_error',message:'Synthetic read failure'}),{status:500}):new Response(JSON.stringify({rows:[row],nextAfter:after<200?after+100:null}));
    if(hold)return new Promise(resolve=>{release=()=>resolve(response());});
    return response();
   };
   resetPage();await loadPage();
   check($('page').getAttribute('role')==='status' && $('page').textContent.includes('Página 1') && !$('next').disabled,'first page announced with Next available');
   hold=true;const pending=$('next').onclick();await Promise.resolve();
   check($('next').disabled && $('prev').disabled,'pagination controls locked during request');
   await $('next').onclick();
   check(requests.join(',')==='0,100','duplicate navigation cannot send another request');
   hold=false;release();await pending;
   check(cursor===100 && previous.join(',')==='0' && $('page').textContent.includes('Página 2'),'single successful advance');
   fail=true;await $('next').onclick();
   check(cursor===100 && previous.join(',')==='0' && $('page').textContent.includes('Página 2') && !$('next').disabled && !$('prev').disabled,'failed advance preserves page and cursor history');
   fail=false;await $('next').onclick();
   check(cursor===200 && previous.join(',')==='0,100' && $('page').textContent.includes('Página 3'),'retry goes to correct next page');
   fail=true;await $('prev').onclick();
   check(cursor===200 && previous.join(',')==='0,100' && $('page').textContent.includes('Página 3'),'failed backward navigation preserves history');
   fail=false;await $('prev').onclick();
   check(cursor===100 && previous.join(',')==='0' && $('page').textContent.includes('Página 2'),'retry goes to correct previous page');
   hold=true;const obsolete=$('next').onclick();await Promise.resolve();
   hold=false;await document.querySelector('[data-filter=All]').onclick();
   check(cursor===0 && previous.length===0 && !$('next').disabled && $('page').textContent.includes('Página 1'),'new filter replaces in-flight navigation');
   fail=true;release();await obsolete;
   check(cursor===0 && previous.length===0 && $('page').textContent.includes('Página 1') && !$('next').disabled,'obsolete request failure cannot roll back newer filter');
   fail=false;hold=true;const concurrent=$('next').onclick();await Promise.resolve();
   busy=true;updateButtons();hold=false;fail=true;release();await concurrent;
   check(busy && $('next').disabled && cursor===0,'a page read error cannot clear another operation lock');
   busy=false;updateButtons();
   mode='ddl';setUiMode('ddl');statusData={ddl:{}};fail=false;
   const ddlRequests=[];
   window.fetch=async url=>{
    if(!url.startsWith('/api/ddl/page?'))return originalFetch(url);
    const at=Number(new URL(url,'https://fixture.invalid').searchParams.get('offset'));ddlRequests.push(at);
    if(fail)return new Response(JSON.stringify({message:'Synthetic DDL read failure'}),{status:500});
    const item={row:{id:'ddl-'+at,key:{kind:'Table',schema:'dbo',name:'table_'+at},source:{definition:'{}'},target:{definition:'{}'},state:'Equal',selectable:false}};
    return new Response(JSON.stringify({rows:[item],total:75}));
   };
   resetPage();await loadPage();fail=true;await $('next').onclick();
   check(offset===0 && $('page').textContent.startsWith('1–') && !$('next').disabled,'DDL failure preserves offset and visible page');
   fail=false;await $('next').onclick();
   check(offset===25 && ddlRequests.join(',')==='0,25,25' && $('page').textContent.startsWith('26–'),'DDL retry advances once');
   await $('prev').onclick();
   check(offset===0 && $('page').textContent.startsWith('1–'),'DDL previous returns to first page');
   const failures=[],expect=(ok,message)=>{if(!ok)failures.push(message);};
   const chosen={row:{id:'chosen',key:{kind:'Table',schema:'dbo',name:'chosen'},source:{definition:'{}'},target:{definition:'{}'},state:'Different',selectable:true}};
   const equal={row:{...chosen.row,id:'equal',key:{kind:'Table',schema:'dbo',name:'equal'},state:'Equal',selectable:false}};
   let pendingFilter,filterFailure=false,holdFilter=false;
   window.fetch=async url=>{
    if(!url.startsWith('/api/ddl/page?'))return originalFetch(url);
    const f=new URL(url,'https://fixture.invalid').searchParams.get('filter');
    const response=()=>filterFailure?new Response(JSON.stringify({message:'Synthetic filter failure'}),{status:500}):new Response(JSON.stringify({rows:[f==='Equal'?equal:chosen],total:1}));
    return holdFilter?new Promise(resolve=>{pendingFilter=()=>resolve(response());}):response();
   };
   filter='Different';resetPage();selection.set('chosen','Tabela · dbo.chosen');reviewHash='synthetic-review';executionReview={eligible:false,expiresUtc:new Date(Date.now()+60000).toISOString()};updateSelection();await loadPage();
   expect(!!document.querySelector('#rows input[data-selection-id="chosen"]:checked'),'fixture selection visible');
   holdFilter=true;const filterRequest=document.querySelector('[data-filter=Equal]').onclick();await Promise.resolve();
   expect(!document.querySelector('#rows input[data-selection-id="chosen"]'),'old row is not shown under pending filter');
   holdFilter=false;filterFailure=true;pendingFilter();await filterRequest;
   expect(!document.querySelector('#rows input[data-selection-id="chosen"]') && $('page').textContent.includes('indisponíveis'),'failed new filter does not leave old rows or pagination');
   expect(selection.has('chosen') && reviewHash==='synthetic-review' && !executionReview.eligible,'filter error preserves explicit selection and export-only review');
   filterFailure=false;await document.querySelector('[data-filter=Equal]').onclick();
   expect($('rows').textContent.includes('dbo.equal') && selection.has('chosen') && $('hiddenSelection').textContent.startsWith('1 ') && reviewHash==='synthetic-review' && $('apply').disabled,'retry shows new filter and preserves hidden selection and review restrictions');
   filterFailure=true;$('search').value='different search';await $('search').oninput();
   expect(!$('rows').querySelector('.ddl-row') && $('page').textContent.includes('indisponíveis'),'failed search also clears old rows');
   filterFailure=false;await $('search').oninput();
   expect($('rows').textContent.includes('dbo.equal'),'search retry restores rows');
   selection.clear();invalidateLocal();updateSelection();
   mode='data';setUiMode('data');statusData={data:{source:{columns:[column]},key:['id']}};
   const longValue='x'.repeat(5000);row.source.cells[0]=cell(longValue);
   renderDataGrid({rows:[row]});document.querySelector('.grid-cell .small-action').click();
   const expand=$('detailBody').querySelector('button'),valuePre=$('detailBody').querySelector('pre');
   expand.focus();expand.click();
   expect(valuePre.textContent===longValue && document.activeElement===valuePre,'expanded integral value retains focus on actual text');
   $('detailJson').click();const jsonButton=$('detailBody').querySelector('button'),jsonPre=$('detailBody').querySelector('pre');
   jsonButton.focus();jsonButton.click();
   expect(!jsonPre.hidden && jsonPre.textContent.includes(longValue) && document.activeElement===jsonPre,'expanded diagnostic JSON retains focus on actual text');
   window.fetch=originalFetch;
   check(!failures.length,failures.join('; '));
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
 console.log('PASS offline UI: catalog identity, blocked reason, visible keyboard tabs, review focus, pagination, filter consistency and expanded text focus');
} finally {fs.rmSync(temp,{recursive:true,force:true});}
