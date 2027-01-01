'use strict';
// Offline browser fixture: production UI with synthetic fetch responses only.
const assert=require('node:assert/strict');
const fs=require('node:fs');
const os=require('node:os');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const {spawnSync}=require('node:child_process');
const root=path.resolve(__dirname,'../../src/DbCompare.Web/wwwroot');
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'bluegate-apply-requirements-'));
try {
 const fixture=`<script>
 window.fixtureCalls=[];window.fixturePosted=false;
 window.fixturePlan={planSha256:'synthetic-plan',scriptSha256:'synthetic-sql',script:'-- synthetic review only',sourceFingerprint:'s',targetFingerprint:'t',sourceEndpoint:{database:'source'},targetEndpoint:{database:'target'},requested:[],changes:[],warnings:[]};
 window.fixtureReview={eligible:true,mode:'ddl',revisionId:'synthetic-revision',reviewHash:'synthetic-review',planHash:'synthetic-plan',confirmation:'CONFIRMAR DESTINO',destructive:true,destructiveConfirmation:'CONFIRMAR ALTERAÇÃO',expiresUtc:new Date(Date.now()+60000).toISOString(),source:{database:'source'},target:{database:'target'},ddl:{sql:'synthetic reviewed command',existingRowsDefaultEffect:{table:{schema:'dbo',table:'items'},column:'n',literal:7}},existingRowsEffect:'Efeito sintético'};
 window.fetch=async (url,options={})=>{
  fixtureCalls.push({url,method:options.method||'GET'});
  if(url==='/api/preview'&&options.method==='POST'){fixturePosted=true;return new Response('{}');}
  const body=url==='/api/session'?{token:'synthetic',idleSeconds:60}:url==='/api/history'?[]:
   url==='/api/status'?(fixturePosted?{state:'complete',kind:'preview',hasPreview:true}:{state:'idle'}):
   url==='/api/preview'?fixturePlan:url==='/api/review'?fixtureReview:{};
  return new Response(JSON.stringify(body),{headers:{'Content-Type':'application/json'}});
 };
 </script>`;
 const tests=`<script>
 window.addEventListener('DOMContentLoaded',async()=>{
  const output=document.createElement('output');output.id='fixture-result';document.body.append(output);
  const check=(v,m)=>{if(!v)throw Error(m)};
  const includes=x=>$('applyRequirements').textContent.includes(x);
  const input=(id,value)=>{$(id).value=value;$(id).dispatchEvent(new Event('input',{bubbles:true}));};
  try{
   for(let i=0;i<100&&(token!=='synthetic'||busy||applyPending);i++)await new Promise(r=>setTimeout(r,1));
   check(token==='synthetic'&&!busy&&!applyPending,'session bootstrap');
   connected=true;mode='ddl';selection.set('x','Coluna sintética');$('review').hidden=false;updateButtons();
   $('preview').click();
   for(let i=0;i<100&&(!executionReview||$('plan').hidden);i++)await new Promise(r=>setTimeout(r,1));
   check(executionReview&&executionReview.eligible&&!$('plan').hidden,'normal preview entry');
   check($('apply').disabled&&$('apply').getAttribute('aria-describedby')==='applyRequirements','disabled button explains conditions');
   for(const part of ['abrir Comandos','leitura da revisão','backup','janela exclusiva','efeito do DEFAULT','efeito nas linhas','confirmação indicada','confirmação destrutiva','ligação de escrita'])check(includes(part),'missing '+part);
   $('planCommandsTab').click();
   check(!includes('abrir Comandos')&&!$('reviewed').disabled&&$('executionSql').textContent==='synthetic reviewed command','reviewed command shown');
   for(const id of ['reviewed','backup','maintenance','existingRowsDefaultConfirmed','existingRowsConfirmed'])$(id).click();
   check($('apply').disabled&&includes('confirmação indicada')&&includes('confirmação destrutiva')&&includes('ligação de escrita'),'text confirmations remain');
   input('confirm','CONFIRMAR DESTINO');input('extraConfirm','CONFIRMAR ALTERAÇÃO');input('writer','sensitive-synthetic-value');
   check(!$('apply').disabled&&includes('servidor continuará a validar'),'all conditions met without authorizing');
   check(!$('applyRequirements').textContent.includes('sensitive-synthetic-value'),'credential never echoed');
   applyPending=true;updateButtons();check($('apply').disabled&&includes('aguardar'),'pending request remains locked');
   applyPending=false;updateButtons();check(!$('apply').disabled,'same conditions restore eligible control');
   executionReview.expiresUtc=new Date(Date.now()-1000).toISOString();updateApply();
   check($('apply').disabled&&includes('anterior expirou'),'expired review explained');
   invalidateLocal();fixtureReview={...fixtureReview,eligible:false,reason:'Metadados insuficientes',expiresUtc:new Date(Date.now()+60000).toISOString()};
   await showPreview();check($('approvalFields').hidden&&$('apply').disabled&&$('executionInfo').textContent.includes('Metadados insuficientes'),'server rejection remains authoritative');
   invalidateLocal();fixturePlan={...fixturePlan,operations:[],table:{schema:'dbo',table:'items'}};
   fixtureReview={...fixtureReview,eligible:true,mode:'data',destructive:false,ddl:null,existingRowsEffect:null,data:[{sqlTemplate:'synthetic data command',parameters:[],expectedAffectedRows:1}]};
   await showPreview();$('planCommandsTab').click();$('reviewed').click();$('backup').click();
   input('confirm','CONFIRMAR DESTINO');input('writer','synthetic-data-writer');
   check(!$('maintenance').checked&&!$('apply').disabled&&!includes('janela exclusiva'),'data review does not acquire a new DDL requirement');
   check(!fixtureCalls.some(x=>x.url==='/api/apply'),'no application request sent');
   output.textContent='PASS';
  }catch(e){output.textContent='FAIL: '+e.message;}
 });
 </script>`;
 const html=fs.readFileSync(path.join(root,'index.html'),'utf8')
  .replace('href="/app.css"','href="app.css"').replace('src="/comparison.js"','src="comparison.js"').replace('src="/app.js"','src="app.js"')
  .replace('</head>',fixture+'</head>').replace('</body>',tests+'</body>');
 for(const name of ['app.css','app.js','comparison.js'])fs.copyFileSync(path.join(root,name),path.join(temp,name));
 const entry=path.join(temp,'index.html');fs.writeFileSync(entry,html);
 const run=spawnSync(process.env.BLUEGATE_CHROME_EXECUTABLE||'chromium',[
  '--headless','--disable-gpu','--disable-background-networking','--no-first-run',
  '--user-data-dir='+path.join(temp,'profile'),'--dump-dom','--virtual-time-budget=2000',pathToFileURL(entry).href
 ],{encoding:'utf8',timeout:30000,maxBuffer:2*1024*1024});
 if(run.error)throw run.error;
 assert.equal(run.status,0,'Chromium exited unsuccessfully: '+run.stderr.slice(0,600));
 const outcome=run.stdout.match(/<output id="fixture-result">([^<]*)<\/output>/)?.[1];
 assert.equal(outcome,'PASS');
 console.log('PASS offline UI: preview entry, exact pending confirmations, reviewed command, expiry and server block');
} finally {fs.rmSync(temp,{recursive:true,force:true});}
