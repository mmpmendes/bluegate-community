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
   // Exercise the actual UI approval path for a separate trusted CHECK.
   const cmp=page.waitForResponse(r=>r.url().endsWith('/api/ddl/compare')&&r.request().method()==='POST');
   await page.locator('#ddl').click();assert.equal((await cmp).status(),202);await page.waitForFunction(()=>document.querySelector('#progress').hidden,{},{timeout:90000});
   await page.locator('#results:not([hidden])').waitFor({timeout:90000});
   await page.locator('#search').fill('CK_p1_ui');await page.locator('#rows input[aria-label*="CK_p1_ui"]:not(:disabled)').check();
   await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
   assert((await page.locator('#sql').textContent()).includes('WITH CHECK ADD CONSTRAINT [CK_p1_ui]'));
   await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes('CK_p1_ui'));
   await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();
   await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());
   await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);await page.locator('#apply').click();
   await page.waitForFunction(()=>document.querySelector('#applyState').classList.contains('committed'),{},{timeout:90000});
   assert.equal(await page.locator('#writer').inputValue(),'','writer cleared after commit');
   const cmpKey=page.waitForResponse(r=>r.url().endsWith('/api/ddl/compare')&&r.request().method()==='POST');
   await page.locator('#ddl').click();assert.equal((await cmpKey).status(),202);await page.waitForFunction(()=>document.querySelector('#progress').hidden,{},{timeout:90000});
   await page.locator('#results:not([hidden])').waitFor({timeout:90000});
   await page.locator('#search').fill('UQ_p1_ui_key');await page.locator('#rows input[aria-label*="UQ_p1_ui_key"]:not(:disabled)').check();
   await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
   assert((await page.locator('#sql').textContent()).includes('UNIQUE NONCLUSTERED'));
   await page.locator('#planCommandsTab').click();assert((await page.locator('#executionSql').textContent()).includes('UQ_p1_ui_key'));
   await page.locator('#reviewed').check();await page.locator('#backup').check();await page.locator('#maintenance').check();
   await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());
   await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);await page.locator('#apply').click();
   await page.waitForFunction(()=>document.querySelector('#applyState').classList.contains('committed'),{},{timeout:90000});
   assert.equal(await page.locator('#writer').inputValue(),'','writer cleared after unique commit');

   await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
   console.log('PASS P1 real UI selected schema/sequence, exact download, hidden apply for unproven classes, trusted CHECK approval/commit and closed session');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET,process.env.DB_SECURITY_WRITER])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL P1 UI fixture:',msg);process.exit(1);});
