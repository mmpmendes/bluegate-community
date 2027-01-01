/* Offline synthetic HTTP responses only; no database, product writer or external network. */
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  for(const scenario of ['running-unknown','terminal-committed','terminal-rollback','terminal-unknown','fresh','unavailable']){
   const p=await browser.newPage();let reads=0,mutations=0,sessionReads=0;
   const terminal={state:'complete',kind:'apply',hasPreview:false,applyOutcome:{state:scenario==='terminal-committed'?'committed':scenario==='terminal-rollback'?'rolled_back':'unknown',changes:scenario==='terminal-committed'?1:0,code:'synthetic_receipt',message:'Synthetic terminal receipt'}};
   await p.route('**/*',route=>{
    const u=new URL(route.request().url()).pathname;
    if(['/','/app.css','/app.js','/comparison.js'].includes(u))return route.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',u==='/'?'index.html':u.slice(1))});
    if(route.request().method()!=='GET'){mutations++;return route.fulfill({status:409,json:{code:'unexpected_mutation'}});}
    if(u==='/api/session'){sessionReads++;return route.fulfill({json:{token:'offline',idleSeconds:1800}});}
    if(u==='/api/history')return route.fulfill({json:[]});
    if(u==='/api/status'){
     reads++;
     if(scenario==='unavailable'&&reads===1)return route.fulfill({status:503,json:{code:'synthetic_status_unavailable'}});
     if(scenario==='fresh')return route.fulfill({json:{state:'idle',kind:'',hasPreview:false,applyOutcome:null}});
     if(scenario==='running-unknown'&&reads<2)return route.fulfill({json:{state:'running',kind:'apply',message:'',hasPreview:false,applyOutcome:null}});
     return route.fulfill({json:terminal});
    }
    return route.fulfill({status:404,json:{}});
   });
   await p.goto('http://bluegate.invalid/');
   await p.waitForFunction(()=>token==='offline'&&(!busy||applyPending));
   if(scenario==='fresh'){assert(await p.isHidden('#applyResult'));assert(await p.isEnabled('#connect'));}
   else if(scenario==='unavailable'){
    await p.waitForSelector('#recoverStatus:not([hidden])');
    for(const id of ['connect','close','ddl','data','preview','recompare','apply'])assert(await p.isDisabled('#'+id),id);
    await p.click('#recoverStatus');await p.waitForFunction(()=>!applyPending);
    assert.match(await p.textContent('#applyState'),/desconhecido/);
   }else{
    if(scenario==='running-unknown'){
     await p.waitForFunction(()=>applyPending);
     for(const id of ['connect','close','ddl','data','preview','recompare','apply'])assert(await p.isDisabled('#'+id),id);
     await p.waitForFunction(()=>!applyPending);
    }else await p.waitForSelector('#applyResult:not([hidden])');
    assert.match(await p.textContent('#applyState'),scenario==='terminal-committed'?/Commit confirmado/:scenario==='terminal-rollback'?/Rollback confirmado/:/desconhecido/);
   }
   assert.equal(mutations,0,'status recovery must not submit any write');
   assert.equal(sessionReads,1);
   assert(await p.isDisabled('#apply'));
   assert(await p.evaluate(()=>executionReview===null&&reviewHash===''&&document.querySelector('#writer').value===''));
   await p.close();console.log('PASS synthetic resumed session '+scenario);
  }
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
