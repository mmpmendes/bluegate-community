'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'disposable loopback only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const tighten=process.env.DB_SECURITY_NULLABILITY_TIGHTEN==='1',targetTable=tighten?'tighten_ui':'relax_ui',expectedSql=`ALTER TABLE [dbo].[${targetTable}] ALTER COLUMN [n] int ${tighten?'NOT NULL':'NULL'};`;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try {
  const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
  await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);await page.locator('#lab').check();
  await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill(targetTable);await page.locator(`#rows input[aria-label*="${targetTable}"]:not(:disabled)`).check();
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  const shown=await page.locator('#sql').textContent();
  assert(shown.includes(expectedSql)&&!shown.includes('[relax_big]'));
  if(tighten)assert(shown.includes('Existing UPDATE permission is required'),'reviewed tightening native permission check');
  assert(!await page.locator('#approvalFields').isHidden(),'guarded exact nullability change eligible');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
  assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')),'exact preview/download');
  await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes(expectedSql));
  await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);
  await page.locator('#apply').click();await page.waitForFunction(()=>['committed','rolled_back','rejected','unknown'].some(x=>document.querySelector('#applyState').classList.contains(x)),{},{timeout:90000});
  assert(await page.locator('#applyState').evaluate(x=>x.classList.contains('committed')),'expected committed nullability change');
  assert.equal(await page.locator('#writer').inputValue(),'');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS nullability real UI selected integer column, exact download, guarded approval, committed and closed session',tighten?'tightening':'relaxation');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET,process.env.DB_SECURITY_WRITER])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL relaxation fixture:',msg);process.exit(1);});
