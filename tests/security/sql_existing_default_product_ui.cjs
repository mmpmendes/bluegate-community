'use strict';
const {chromium}=require('playwright'),assert=require('node:assert/strict'),crypto=require('node:crypto');
(async()=>{
 const url=process.env.DB_SECURITY_URL;assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'disposable loopback only');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1440,height:1000}});let mutations=0;
  page.on('request',r=>{if(r.method()==='POST'&&new URL(r.url()).pathname==='/api/apply')mutations++;});
  page.on('dialog',d=>d.accept());await page.goto(url);await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption('SqlServer');await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);await page.locator('#lab').check();
  await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#ddl').disabled);
  await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
  await page.locator('#search').fill('DF_bg_df_gate');const selection=page.locator('#rows input[aria-label*="DF_bg_df_gate"]:not(:disabled)');await selection.waitFor();assert.equal(await selection.count(),1);await selection.check();
  await page.locator('#preview').click();await page.locator('#approvalFields:not([hidden])').waitFor({timeout:90000});
  const exact='ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\nALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT (2) FOR [n];';
  const shown=await page.locator('#sql').textContent(),hash=crypto.createHash('sha256').update(exact,'utf8').digest('hex');
  assert(shown.includes("THROW 50000, 'Application-only review")&&shown.includes(exact)&&shown.includes(hash));
  assert((await page.locator('#planSqlHeading').textContent()).includes('não executável'));
  assert.equal(await page.locator('#exportSql').textContent(),'Descarregar revisão');
  const pending=page.waitForEvent('download');await page.locator('#exportSql').click();const stream=await (await pending).createReadStream();const chunks=[];for await(const c of stream)chunks.push(c);
  assert(Buffer.concat(chunks).equals(Buffer.from(shown,'utf8')),'exact non-executable review/download');
  assert(await page.locator('#reviewed').isDisabled(),'mandatory Commands inspection not completed');
  assert(await page.locator('#apply').isDisabled());
  await page.locator('#planCommandsTab').click();assert.equal(await page.locator('#executionSql').textContent(),exact);
  assert((await page.locator('#executionInfo').textContent()).includes(hash));
  assert(!await page.locator('#reviewed').isDisabled());
  await page.locator('#backup').check();await page.locator('#maintenance').check();await page.locator('#confirm').fill(await page.locator('#confirmInstruction').textContent());await page.locator('#writer').fill(process.env.DB_SECURITY_WRITER);
  assert(!await page.locator('#reviewed').isChecked());assert(await page.locator('#apply').isDisabled(),'no explicit reviewed confirmation');
  await page.locator('#maintenance').uncheck();await page.locator('#reviewed').check();assert(await page.locator('#apply').isDisabled(),'exclusive maintenance still required');
  // Deliberately never submit, or bypass a disabled approval control.
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  assert.equal(mutations,0,'no apply request without explicit approval');
  console.log('PASS existing DEFAULT real UI exact wrapper, actual command pair, mandatory inspection and no apply');
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const s of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET,process.env.DB_SECURITY_WRITER])if(s)msg=msg.replaceAll(s,'[redacted]');console.error('FAIL existing DEFAULT UI:',msg);process.exit(1);});
