'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict'),crypto=require('node:crypto');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url));
 const browser=await chromium.launch({...(process.env.BLUEGATE_CHROME_EXECUTABLE?{executablePath:process.env.BLUEGATE_CHROME_EXECUTABLE}:{}),headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1440,height:1000}});
  page.on('dialog',d=>d.accept());await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
  await page.locator('#lab').check();await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('IX_uq_ui');await page.locator('#rows input[aria-label*="IX_uq_ui"]:not(:disabled)').check();
  await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
  const shown=await page.locator('#sql').textContent();assert(shown.includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_ui]')&&!shown.includes('IX_uq_other'));
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await(await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
  assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')));
  await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_ui]'));
  await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);
  await page.locator('#apply').click();await page.waitForFunction(()=>document.querySelector('#applyState').classList.contains('committed'),{},{timeout:90000});
  assert.equal(await page.locator('#writer').inputValue(),'');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS SQL UNIQUE index auto UI exact SQL, distinct writer, approval and commit');
  // The nullable recorte is a separate single selection; existing NOT NULL
  // workflow above still executes as a regression.
  await page.reload();await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
  await page.locator('#lab').check();await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('IX_uq_nullable_ui');await page.locator('#rows input[aria-label*="IX_uq_nullable_ui"]:not(:disabled)').check();
  await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
  const nullableShown=await page.locator('#sql').textContent();
  assert(nullableShown.includes('at most one NULL')&&nullableShown.includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_nullable_ui]')&&
    nullableShown.includes('IGNORE_DUP_KEY=OFF')&&!nullableShown.includes('IX_uq_nullable_other')&&!nullableShown.includes('ALTER COLUMN'));
  const nullablePending=page.waitForEvent('download');await page.locator('#exportSql').click();const nullableChunks=[];
  for await(const c of await(await nullablePending).createReadStream())nullableChunks.push(c);
  assert(Buffer.concat(nullableChunks).equals(Buffer.from(nullableShown,'utf8')));
  await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_nullable_ui]'));
  await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();
  await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);
  await page.locator('#apply').click();await page.waitForFunction(()=>document.querySelector('#applyState').classList.contains('committed'),{},{timeout:90000});
  assert.equal(await page.locator('#writer').inputValue(),'');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS SQL UNIQUE nullable index UI exact native NULL warning, approval and commit');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const s of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET,process.env.DB_SECURITY_WRITER])if(s)msg=msg.replaceAll(s,'[redacted]');console.error('FAIL SQL UNIQUE index UI:',msg);process.exit(1);});
