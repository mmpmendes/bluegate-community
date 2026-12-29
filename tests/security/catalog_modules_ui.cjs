'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'disposable loopback only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try {
  const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
  await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);await page.locator('#lab').check();
  await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('p2_caller');await page.locator('#rows input[aria-label*="p2_caller"]:not(:disabled)').check();
  await page.locator('#deps').check();await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  const shown=await page.locator('#sql').textContent();
  assert(shown.indexOf('CREATE PROCEDURE dbo.p2_callee')>=0&&shown.indexOf('CREATE PROCEDURE dbo.p2_callee')<shown.indexOf('CREATE PROCEDURE dbo.p2_caller'));
  assert(await page.locator('#approvalFields').isHidden(),'manual export-only');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
  assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')),'exact preview/download');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS P2 real UI selected caller + callee dependency, exact download, hidden apply and closed session');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL P2 modules fixture:',msg);process.exit(1);});
