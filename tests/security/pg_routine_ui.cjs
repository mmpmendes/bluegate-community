'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'disposable loopback fixture only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try {
  const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
  await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('PostgreSql');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
  await page.locator('#lab').check();await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('pg_routine_one');
  await page.getByRole('checkbox',{name:/Selecionar .*pg_routine_one/}).check();
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  const shown=await page.locator('#sql').textContent();assert(shown.includes('\nCREATE FUNCTION public.pg_routine_one('));
  assert(!shown.includes('\nCREATE OR REPLACE FUNCTION')&&!shown.includes('\nCREATE FUNCTION public.pg_routine_dep('),'individual source-only function');
  assert(await page.locator('#approvalFields').isHidden(),'no automatic apply for SQL function');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();
  const chunks=[];for await(const chunk of stream)chunks.push(chunk);assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')));
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS PG routine UI function selection, exact SQL download, export-only and session close');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL PG routine UI fixture:',msg);process.exit(1);});
