// Offline synthetic browser entry point. Never opens database connections.
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
(async()=>{
 assert(process.argv.length===2);
 const url='http://bluegate.invalid',key={kind:'Column',schema:'dbo',parent:'scores',name:'score'},id='col';
 const change={id,key,action:'Change',selectionGranularity:'sql16-fill-int-v1:synthetic'};
 const effect='Substituir apenas os NULL de dbo.scores.score pelo DEFAULT 7 em 2 linhas do destino e impor NOT NULL. Os restantes valores serão preservados.';
 const commands='UPDATE [dbo].[scores] SET [score] = DEFAULT WHERE [score] IS NULL;\nALTER TABLE [dbo].[scores] ALTER COLUMN [score] int NOT NULL;';
 const plan={planSha256:'synthetic',script:'-- Bluegate SQL Server NULL fill review only\n-- '+commands.replace('\n','\n-- ')+'\n',requested:[id],included:[id],changes:[change],warnings:[effect]};
 const review={mode:'ddl',eligible:true,planHash:'synthetic',reviewHash:'review',revisionId:'id',expiresUtc:'2099-01-01T00:00:00Z',confirmation:'APLICAR dbcmp',target:{engine:'SqlServer'},ddl:{sql:commands},existingRowsEffect:effect};
 const calls=[];let kind='ddl';
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  const p=await browser.newPage({serviceWorkers:'block'});p.setDefaultTimeout(5000);
  await p.route('**/*',r=>{
   const u=new URL(r.request().url());if(u.origin!==url)return r.abort();const q=u.pathname;
   if(['/','/app.css','/app.js','/comparison.js'].includes(q))return r.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',q==='/'?'index.html':q.slice(1))});
   if(r.request().method()==='POST'){
    if(q==='/api/preview')kind='preview';else if(q==='/api/apply'){calls.push(r.request().postDataJSON());kind='apply';}else if(q==='/api/ddl/compare')kind='ddl';
   }
   const equal=calls.length>0,side=n=>({definition:JSON.stringify({typeName:'int',is_nullable:!n,defaultDefinition:'((7))'})});
   const row={id,key,differenceId:equal?null:id,selectable:!equal,source:side(true),target:side(equal),state:equal?'Equal':'Different',risks:[],dependencies:[],relatedDifferenceIds:[]};
   const status={state:'complete',kind,hasPreview:kind==='preview',applyOutcome:{state:'committed'},ddl:{source:{database:'src'},target:{database:'dbcmp'},total:1,equal:equal?1:0,different:equal?0:1,coverage:[]}};
   return r.fulfill({json:{'/api/session':{token:'offline',localLab:true},'/api/status':status,'/api/history':[], '/api/ddl/page':{rows:[{row,detail:equal?null:change}],total:1},'/api/review':review,'/api/preview':plan}[q]||{}});
  });
  await p.goto(url);await p.waitForSelector('#labLabel');await p.selectOption('#engine','SqlServer');await p.check('#lab');
  await p.fill('#source','synthetic-source');await p.fill('#target','synthetic-target');await p.click('#connect');await p.waitForSelector('#ddl:enabled');
  await p.click('#ddl');await p.waitForSelector('.ddl-row');await p.locator('.ddl-row').filter({hasText:'dbo.scores.score'}).getByRole('checkbox').check();
  await p.click('#preview');await p.click('#planCommandsTab');assert.equal((await p.textContent('#executionSql')).trim(),commands);
  assert.equal(await p.innerText('#existingRowsEffect'),effect);assert(await p.isVisible('#existingRowsLabel'));assert.equal(await p.innerText('#planSqlTab'),'SQL de revisão (não executável)');
  for(const name of ['reviewed','backup','maintenance'])await p.check('#'+name);
  await p.fill('#confirm','APLICAR dbcmp');await p.fill('#writer','synthetic-writer');assert(await p.isDisabled('#apply'));
  assert.equal(calls.length,0);await p.check('#existingRowsConfirmed');assert(await p.isEnabled('#apply'));
  await p.click('#apply');await p.waitForSelector('#applyState.committed');assert.equal(calls.length,1);assert(calls[0].existingRowsConfirmed);assert.equal(calls[0].planHash,'synthetic');
  await p.click('#recompare');await p.waitForSelector('#results');await p.click('[data-filter="Equal"]');await p.locator('.ddl-row').filter({hasText:'dbo.scores.score'}).locator('.state.Equal').waitFor();
  await p.click('#close');console.log('PASS offline SQL fill reviewed commands explicit effect consent synthetic dispatch and recomparison');
 }finally{await browser.close();}
})().catch(e=>{console.error('FAIL offline SQL product UI',e.message);process.exitCode=1;});
