// Offline browser review with local assets and synthetic API responses.
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  const page=await browser.newPage();
  let review,submitted;
  const ddl={source:{database:'src'},target:{database:'lab'},total:0,equal:0,different:0,coverage:[]};
  const status={state:'complete',kind:'ddl',ddl};
  const plan={planSha256:'hash',script:'-- SQL de exportação',targetEndpoint:{database:'lab'},sourceEndpoint:{database:'src'}};
  await page.route('**/*',route=>{
   const url=new URL(route.request().url()).pathname;
   if(['/','/app.css','/app.js','/comparison.js'].includes(url))
    return route.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',url==='/'?'index.html':url.slice(1))});
   if(url==='/api/apply')submitted=route.request().postDataJSON();
   const json={'/api/status':status,'/api/ddl/page':{rows:[],total:0},'/api/session':{token:'offline'},'/api/history':[],'/api/preview':plan,'/api/review':review}[url]||{};
   return route.fulfill({json});
  });
  await page.goto('http://bluegate.invalid/');
  await page.waitForFunction(()=>token==='offline');
  await page.fill('#source','synthetic-source');
  await page.fill('#target','synthetic-target');
  await page.click('#connect');
  for(const [limits,expected] of [
   [['Unverified SQL Server catalog version; inventory only, no DDL export or automatic application.'],'Apenas inventário'],
   [[], 'cobertura integral não está confirmada'],
   [['Catalog-only comparison'],'Consulta os limites']
  ]){
   ddl.coverage=limits;
   await page.click('#ddl');
   await page.waitForFunction(text=>document.querySelector('#catalogScope').innerText.includes(text),expected);
   assert(await page.isVisible('#catalogScope'));
   assert.equal(await page.isVisible('#coverageTitle'),limits.length>0);
   assert.match(await page.innerText('#catalogScope'),/metadados visíveis/);
   assert.equal(await page.textContent('#coverage'),limits.join(' · '));
   assert(await page.isDisabled('#preview'));
   assert(await page.isHidden('#executionReview')||await page.isHidden('#plan'));
  }
  assert.match(await page.innerText('#catalogScope'),/ligação de escrita/);
  await page.click('#coverageTitle');
  assert(await page.isVisible('#coverage'));
  assert.equal(submitted,undefined);
  for(const direction of ['tighten','relax']){
   const sql='ALTER TABLE [dbo].[items] ALTER COLUMN [score] int '+(direction==='tighten'?'NOT NULL':'NULL')+';';
   review={eligible:true,mode:'ddl',revisionId:'r',reviewHash:'review',planHash:'hash',confirmation:'APLICAR lab',
    expiresUtc:new Date(Date.now()+60000).toISOString(),ddl:{sql},sqlServerNullability:direction};
   await page.evaluate(async()=>{invalidateLocal();await showPreview()});
   assert.match(await page.innerText('#executionInfo'),direction==='tighten'?/Nenhum valor será preenchido/:/passará a aceitar NULL/);
   assert(await page.isDisabled('#reviewed'));
   await page.click('#planCommandsTab');
   assert.equal(await page.textContent('#executionSql'),sql);
   for(const id of ['reviewed','backup','maintenance'])await page.check('#'+id);
   await page.fill('#writer','synthetic');
   assert(await page.isDisabled('#apply'));
   await page.fill('#confirm','APLICAR lab');
   assert(await page.isEnabled('#apply'));
   if(direction==='tighten'){
    review={...review,eligible:false,reason:'Metadados insuficientes'};
    await page.evaluate(async()=>{invalidateLocal();await showPreview()});
    assert(await page.isHidden('#approvalFields'));
    assert(await page.isDisabled('#apply'));
    assert.doesNotMatch(await page.innerText('#executionInfo'),/Aviso/);
    assert.match(await page.innerText('#executionInfo'),/Metadados insuficientes/);
    assert.equal(submitted,undefined);
   }
  }
  await Promise.all([page.waitForResponse('**/api/apply'),page.click('#apply')]);
  assert.equal(submitted.writer,'synthetic');
  assert.equal(submitted.reviewHash,'review');
  assert(submitted.reviewed&&submitted.backupConfirmed&&submitted.maintenanceConfirmed);
  assert.equal(submitted.sql,undefined);
  console.log('PASS offline tighten, blocked review, relax and confirmed request');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
