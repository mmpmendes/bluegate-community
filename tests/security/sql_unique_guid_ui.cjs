'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict');
let stage='launch';
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url));
 const browser=await chromium.launch({...(process.env.BLUEGATE_CHROME_EXECUTABLE?{executablePath:process.env.BLUEGATE_CHROME_EXECUTABLE}:{}),headless:true});
 try{
  stage='page';const page=await browser.newPage({viewport:{width:1440,height:1000}});
  let applyRequests=0;page.on('request',r=>{if(new URL(r.url()).pathname==='/api/apply')applyRequests++;});
  page.on('dialog',d=>d.accept());stage='navigate';await page.goto(url);stage='lab_ready';await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  stage='input';await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
  stage='connect';await page.locator('#lab').check();await page.locator('#connect').click();stage='connect_ready';await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  stage='compare';await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  stage='select';await page.locator('#search').fill('IX_uq_guid_ui');await page.locator('#rows input[aria-label*="IX_uq_guid_ui"]:not(:disabled)').check();
  stage='review';await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
  stage='review_sql';const shown=await page.locator('#sql').textContent();assert(shown.includes('native uniqueidentifier UNIQUE')&&shown.includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_guid_ui]')&&shown.includes('IGNORE_DUP_KEY=OFF')&&!shown.includes('IX_uq_guid_other')&&!shown.includes('ALTER COLUMN'));
  stage='download';const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await(await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
  assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')));assert(await page.locator('#apply').isDisabled());assert.equal(applyRequests,0);
  stage='commands';await page.locator('#planCommandsTab').click();const commands=await page.locator('#executionSql').textContent();assert(commands.includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_guid_ui]')&&commands.includes('IGNORE_DUP_KEY=OFF'));
  stage='confirmation';await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);
  assert.equal(applyRequests,0);stage='apply';await page.locator('#apply').click();stage='commit';await page.waitForFunction(()=>document.querySelector('#applyState').classList.contains('committed'),{},{timeout:90000});assert.equal(applyRequests,1);
  stage='writer_erased';assert.equal(await page.locator('#writer').inputValue(),'');stage='close';await page.locator('#close').click();stage='closed';await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  stage='complete';console.log('PASS SQL GUID UNIQUE index UI exact reviewed SQL and explicit approval');
 }finally{await browser.close();}
})().catch(e=>{const kind=e?.name==='TimeoutError'?'timeout':e?.name==='AssertionError'?'assertion':'other';console.error(`FAIL SQL GUID UNIQUE UI: stage=${stage} kind=${kind}`);process.exit(1);});
