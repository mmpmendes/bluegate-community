'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict'),crypto=require('node:crypto');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'local disposable fixture only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try{
   const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
   await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
   await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);
   await page.locator('#lab').check();await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
   await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
   await page.locator('#search').fill('p1_schema');const selected=page.locator('#rows input[aria-label*="p1_schema"]:not([aria-label*="p1_seq"]):not(:disabled)');
   await selected.check();await page.locator('#rows input[aria-label*="p1_seq"]:not(:disabled)').check();
   await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
   const shown=await page.locator('#sql').textContent();assert(shown.indexOf('CREATE SCHEMA [p1_schema]')>=0&&shown.indexOf('CREATE SCHEMA [p1_schema]')<shown.indexOf('CREATE SEQUENCE [p1_schema].[p1_seq]'));
   assert(await page.locator('#approvalFields').isHidden(),'no automatic apply');
   const pending=page.waitForEvent('download');await page.locator('#exportSql').click();
   const stream=await (await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
   const exact=Buffer.concat(chunks);assert(exact.equals(Buffer.from(shown,'utf8')));
   assert.equal(crypto.createHash('sha256').update(exact).digest('hex'),crypto.createHash('sha256').update(shown).digest('hex'));
   await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
   console.log('PASS P1 real UI selected schema/sequence, exact download, hidden apply and closed session');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL P1 UI fixture:',msg);process.exit(1);});
