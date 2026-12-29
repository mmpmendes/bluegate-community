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
  await page.locator('#search').fill('work"queue');
  // Select the ordinary new schema and its enum, not the table or column.
  await page.getByRole('checkbox',{name:/Selecionar .* · work"queue\.work"queue$/}).check();
  await page.getByRole('checkbox',{name:/Selecionar .* · work"queue\.state"kind$/}).check();
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  const shown=await page.locator('#sql').textContent();assert(shown.indexOf('CREATE SCHEMA')>=0&&shown.indexOf('CREATE SCHEMA')<shown.indexOf('CREATE TYPE'));
  assert(shown.includes('AS ENUM')&&!shown.includes('CREATE TABLE'),'individual enum creation');
  assert(await page.locator('#approvalFields').isHidden(),'no automatic apply for custom enum');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();
  const chunks=[];for await(const chunk of stream)chunks.push(chunk);assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')));
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS PG enum UI schema/type selection, exact SQL download, export-only and session close');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL PG enum UI fixture:',msg);process.exit(1);});
