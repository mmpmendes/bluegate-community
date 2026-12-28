'use strict';
// Only called by run.py with its disposable fixture URLs; no credential logging.
const {chromium}=require('playwright'),assert=require('node:assert/strict');
(async()=>{
 const url=process.env.DB_SECURITY_URL,engine=process.env.DB_SECURITY_ENGINE;
 assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url),'loopback fixtures only');
 assert(['PostgreSql','SqlServer'].includes(engine),'fixture engine');
 const executablePath=process.env.BLUEGATE_CHROME_EXECUTABLE;
 const browser=await chromium.launch({...(executablePath?{executablePath}:{}),headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1440,height:1000}});page.on('dialog',d=>d.accept());
  await page.goto(url);
  await page.waitForFunction(()=>!document.querySelector('#labLabel').hidden);
  await page.locator('#engine').selectOption(engine);await page.locator('#source').fill(process.env.DB_SECURITY_SOURCE);await page.locator('#target').fill(process.env.DB_SECURITY_TARGET);await page.locator('#lab').check();
  await page.locator('#connect').click();await page.waitForFunction(()=>!document.querySelector('#data').disabled);
  if(engine==='PostgreSql'){
   if(await page.locator('#dataOptions').isHidden())await page.locator('#modeData').click();
   await page.locator('#schema').fill('public');await page.locator('#table').fill('cascade_parent');await page.locator('#data').click();
   await page.locator('#results:not([hidden])').waitFor({timeout:90000});
   await page.locator('#rows input[aria-label="Selecionar célula 1 / code"]').check();
  }else{
   if(await page.locator('#ddlOptions').isHidden())await page.locator('#modeDdl').click();
   await page.locator('#ddl').click();await page.locator('#results:not([hidden])').waitFor({timeout:90000});
   await page.locator('#search').fill('ddl_ui');await page.waitForTimeout(300);
   await page.locator('#rows input[aria-label*="approved"]:not(:disabled)').check();
  }
  await page.locator('#preview').click();await page.locator('#executionReview:not([hidden])').waitFor({timeout:90000});
  const text=await page.locator('#executionInfo').textContent();
  assert(text.includes('Apenas exportação para revisão manual'), 'localized safety explanation');
  assert(text.includes(engine==='PostgreSql'?'registos não selecionados':'visibilidade dos triggers DDL'),'specific localized threat');
  assert(await page.locator('#approvalFields').isHidden(),'no approval override');
  assert((await page.locator('#sql').textContent()).length>0,'manual SQL remains visible');
  assert(await page.locator('#exportSql').isEnabled(),'manual export remains possible');
  await page.locator('#close').click();await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('encerrada'));
  console.log('PASS PT-PT safety review and hidden apply verified '+engine);
 }finally{await browser.close();}
})().catch(e=>{let msg=String(e.message);for(const secret of [process.env.DB_SECURITY_SOURCE,process.env.DB_SECURITY_TARGET])if(secret)msg=msg.replaceAll(secret,'[redacted]');console.error('FAIL browser security fixture:',msg);process.exit(1);});
