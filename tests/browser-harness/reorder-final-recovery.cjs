// Offline browser review with local assets and synthetic API responses.
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  const p=await browser.newPage();let kind='ddl',observed=null,applies=0,trialBody=null,finalBody=null,attempts=0;
  const marker='SQL Server ordinal rebuild review (non-executable)';
  const key={kind:'Table',schema:'dbo',name:'scores'}, id='table-scores';
  const difference={id,key,action:'Change',selectionGranularity:marker,risks:['Locking','Dependency','Security','Unknown'],dependencies:[]};
  const side=columns=>({definition:JSON.stringify({objectType:'USER_TABLE',columns}),catalogSupported:true});
  const item={row:{id,key,state:'Different',source:side([{name:'b'},{name:'a'}]),target:side([{name:'a'},{name:'b'}]),differenceId:id,selectable:true,relatedDifferenceIds:[],dependencies:[],risks:difference.risks},detail:difference};
  const ddl={source:{database:'source'},target:{database:'target'},total:1,equal:0,different:1,coverage:[]};
  const script='-- Bluegate ordinal rebuild review only; not executable.\n-- Copiar 3 linhas do destino sem conversão.\n-- Observed recovery copy fingerprint: synthetic-digest\n';
  const plan={requested:[id],included:[id],addedDependencies:[],changes:[difference],script,planSha256:'hash',sourceEndpoint:{database:'source'},targetEndpoint:{database:'target'}};
  const review={revisionId:'review',reviewHash:'review-hash',planHash:'hash',mode:'ddl',eligible:false,reason:'Revisão de reconstrução não executável.',preparation:{trialHash:'trial-hash',confirmation:'PREPARAR E REVERTER target',rows:3,commands:'CREATE TABLE [dbo].[__bluegate_reorder_trial] ([b] int NOT NULL, [a] int NOT NULL);\nINSERT INTO [dbo].[__bluegate_reorder_trial] ([b], [a]) SELECT [b], [a] FROM [dbo].[scores];'},reconstruction:{finalHash:'final-hash',confirmation:'RECONSTRUIR target',rows:3,commands:"CREATE TABLE [dbo].[__bluegate_reorder_trial] ([b] int NOT NULL, [a] int NOT NULL);\nINSERT INTO [dbo].[__bluegate_reorder_trial] ([b], [a]) SELECT [b], [a] FROM [dbo].[scores];\nDROP TABLE [dbo].[scores];\nEXEC sys.sp_rename @objname=N'[dbo].[__bluegate_reorder_trial]', @newname=N'scores', @objtype=N'OBJECT';"},expiresUtc:new Date(Date.now()+60000).toISOString()};
  await p.route('**/*',route=>{
   const u=new URL(route.request().url()).pathname;
   if(['/','/app.css','/app.js','/comparison.js'].includes(u))return route.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',u==='/'?'index.html':u.slice(1))});
   if(u==='/api/ddl/compare')kind='ddl';
   if(u==='/api/preview'&&route.request().method()==='POST'){kind='preview';observed=route.request().postDataJSON();return route.fulfill({json:{}});}
   if(u==='/api/reorder/replace'){attempts++; kind='apply'; if(process.env.TRANSPORT==='1')return route.abort('failed'); return route.fulfill({status:process.env.EXPIRED==='1'?403:503,json:{code:'synthetic_transport',message:'synthetic'}});}if(u==='/api/apply')applies++;if(u==='/api/reorder/prepare'){trialBody=route.request().postDataJSON();kind='apply';return route.fulfill({status:202,json:{}});}
   const json={'/api/status':{state:'complete',kind,hasPreview:kind==='preview',ddl,applyOutcome:kind==='apply'?{state:'committed',changes:1,code:'reorder_final_verified',message:'Verified replacement'}:null},'/api/ddl/page':{rows:[item],total:1},'/api/session':{token:'offline'},'/api/history':[],'/api/preview':plan,'/api/review':review}[u]||{};
   return route.fulfill({json});
  });
  await p.goto('http://bluegate.invalid/');
  await p.waitForFunction(()=>token==='offline');
  await p.fill('#source','synthetic-source');await p.fill('#target','synthetic-target');await p.click('#connect');
  await p.click('#ddl');
  await p.waitForSelector('.ddl-row');
  const row=p.locator('.ddl-row');
  assert.match(await row.innerText(),/Só revisão · não executável/);
  await row.getByRole('checkbox').check();
  assert(!await p.isHidden('#recoveryCopy'));
  const testSecret='synthetic recovery credential never retained';
  await p.fill('#restoredBackup',testSecret);
  await p.click('#preview');await p.waitForSelector('#plan:not([hidden])');
  assert.deepEqual(observed.selected,[id]);
  assert.equal(observed.allowDestructive,false);
  assert.equal(observed.restoredBackup,testSecret);
  assert.equal(await p.inputValue('#restoredBackup'),'');
  assert(!(await p.innerText('#plan')).includes(testSecret));
  assert.match(await p.innerText('#planEligibility'),/Reconstrução: confirmação própria/);
  assert.match(await p.innerText('#planSqlDescription'),/A revisão não é um script executável.*apenas para revisão.*aplicação permanece indisponível quando não qualificada/);
  assert.equal(await p.textContent('#sql'),script);
  assert(await p.isHidden('#approvalFields'));
  assert(await p.isDisabled('#apply'));
  await p.click('#planCommandsTab');
  assert.match(await p.textContent('#executionSql'),/Não elegível/);
  assert(await p.isDisabled('#apply') && applies===0);
  assert(await p.isVisible('#reconstructionFields'));
  assert(await p.isDisabled('#replaceTable'));assert.match(await p.innerText('#finalCommands'),/DROP TABLE/);
  await p.fill('#finalWriter','synthetic distinct writer');await p.fill('#finalRestored','synthetic restored read');
  await p.check('#finalReviewed');await p.check('#finalBackup');await p.check('#finalMaintenance');
  await p.fill('#finalConfirm','PREPARAR E REVERTER target');assert(await p.isDisabled('#replaceTable'));
  await p.fill('#finalConfirm','RECONSTRUIR target');assert(await p.isEnabled('#replaceTable'));
  await p.click('#replaceTable');await p.waitForSelector('#applyResult:not([hidden])');
  assert.equal(attempts,1);assert.equal(await p.inputValue('#finalWriter'),'');assert.equal(await p.inputValue('#finalRestored'),'');
  assert.equal(await p.inputValue('#finalConfirm'),'');assert(!await p.isChecked('#finalReviewed')&&!await p.isChecked('#finalBackup')&&!await p.isChecked('#finalMaintenance'));
  assert(await p.isHidden('#plan'));assert(await p.isDisabled('#apply'));assert(await p.evaluate(()=>executionReview===null&&reviewHash===''));
  assert(!(await p.locator('body').innerText()).includes('synthetic distinct writer'));assert(!(await p.locator('body').innerText()).includes('synthetic restored read'));
  if(process.env.EXPIRED==='1'){
    assert(await p.isHidden('#recoverStatus'));assert.match(await p.textContent('#applyGuidance'),/Não repetir.*verifica manualmente/i);
    assert.match(await p.textContent('#applyMessage'),/Sessão perdida.*Verifica manualmente/i);
  }else{
    assert(await p.isVisible('#recoverStatus'));for(const id of ['connect','close','ddl','data','recompare','preview'])assert(await p.isDisabled('#'+id),id);
    assert.match(await p.textContent('#applyGuidance'),/Não repetir/);
    await p.click('#recoverStatus');await p.waitForFunction(()=>document.querySelector('#applyState').textContent.includes('confirmado'));
    assert.equal(attempts,1);assert(await p.isHidden('#recoverStatus'));assert(await p.isDisabled('#apply'));
  }
  console.log('PASS synthetic replace uncertain recovery '+(process.env.EXPIRED==='1'?'expired':'status'));

 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
