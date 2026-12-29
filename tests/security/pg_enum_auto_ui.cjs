'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'disposable loopback fixture only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
  await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('PostgreSql');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
  await page.locator('#lab').check();await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('pg_enum_auto_attr_mismatch');await page.locator('#rows input[aria-label*="pg_enum_auto_attr_mismatch"]:not(:disabled)').check();
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  assert(await page.locator('#approvalFields').isHidden(),'unproven owner remains manual');
  assert((await page.locator('#executionInfo').textContent()).includes('proprietário ordinário'),'specific PT-PT owner evidence explanation');
  const cmp=page.waitForResponse(r=>r.url().endsWith('/api/ddl/compare')&&r.request().method()==='POST');
  await page.locator('#ddl').click();assert.equal((await cmp).status(),202);await page.waitForFunction(()=>document.querySelector('#progress').hidden,{},{timeout:90000});
  await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('pg_enum_auto_ui');await page.locator('#rows input[aria-label*="pg_enum_auto_ui"]:not(:disabled)').check();
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  assert(!await page.locator('#approvalFields').isHidden(),'expected automatic enum approval: '+await page.locator('#executionInfo').textContent());
  const shown=await page.locator('#sql').textContent();assert(shown.includes('CREATE TYPE "public"."pg_enum_auto_ui" AS ENUM'));
  assert((await page.locator('#executionInfo').textContent()).includes('dbcmp_writer'),'review shows required distinct enum owner');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();
  const chunks=[];for await(const chunk of stream)chunks.push(chunk);assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')));
  await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes('CREATE TYPE "public"."pg_enum_auto_ui" AS ENUM'));
  await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();
  await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);await page.locator('#apply').click();
  await page.waitForFunction(()=>['committed','rolled_back','rejected','unknown'].some(x=>document.querySelector('#applyState').classList.contains(x)),{},{timeout:90000});
  assert(await page.locator('#applyState').evaluate(x=>x.classList.contains('committed')),'expected committed enum: '+await page.locator('#applyResult').textContent());
  assert.equal(await page.locator('#writer').inputValue(),'','writer cleared after commit');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS PG automatic enum UI specific manual owner reason, single selection, owner review, exact SQL, guarded approval/commit and close');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET,process.env.DB_SECURITY_WRITER])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL PG enum auto UI fixture:',msg);process.exit(1);});
