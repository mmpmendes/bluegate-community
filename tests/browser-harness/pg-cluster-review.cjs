'use strict';
// Real production browser assets with synthetic fetch responses only. No DB,
// server, Docker or live credentials. Both writer capabilities are simulated
// to exercise closed/qualified UI contracts independently of native admission.
const assert=require('node:assert/strict');
const fs=require('node:fs');
const os=require('node:os');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const {spawnSync}=require('node:child_process');
const root=path.resolve(__dirname,'../../src/DbCompare.Web/wwwroot');
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'bluegate-pg-cluster-ui-'));
try {
 const fixture=`<script>
 window.fixtureCalls=[];window.fixtureStatus={state:'idle'};window.fixtureReview=null;
 window.fixtureCapability={mode:'postgresql_cluster',canPreview:false,canPreviewLogicalKey:false,canApply:false,canApplyLogicalKey:false,canPreviewExecution:false,canPreviewLogicalExecution:false,canExport:false};
 window.fixtureKeys={pk:{kind:'Constraint',schema:'lab',parent:'pk_items',name:'pk_key'},uq:{kind:'Constraint',schema:'lab',parent:'uq_items',name:'uq_key'},missingPk:{kind:'Constraint',schema:'lab',parent:'missing_pk',name:'missing_pk_key'},missingUq:{kind:'Constraint',schema:'lab',parent:'missing_uq',name:'missing_uq_key'}};
 let reviewSeq=0;
 function fixturePreview(id,action,execution){
   const k=fixtureKeys[id],pk=id.toLowerCase().includes('pk'),rewrite=action==='RewriteHeapOnce',logical=action==='CreateLogicalKey';
   const command=logical?'ALTER TABLE '+k.schema+'.'+k.parent+' ADD CONSTRAINT '+k.name+(pk?' PRIMARY KEY (id)':' UNIQUE (id)')+';':rewrite?'CLUSTER '+k.schema+'.'+k.parent+' USING '+k.name+';':'ALTER TABLE '+k.schema+'.'+k.parent+' CLUSTER ON '+k.name+';';
   const preview={mode:logical?'postgresql_cluster_logical_key':'postgresql_cluster',catalogId:id,action,keyKind:pk?'PrimaryKey':'UniqueConstraint',constraint:k,command,reviewSha256:'synthetic-hash-'+(++reviewSeq),sourceRows:3,targetRows:2,warnings:['Future writes do not preserve physical order.'],canApply:execution,canExport:false,spaceRequired:execution&&rewrite,physicalRewriteRequired:execution&&rewrite,replicaIdentityRequired:execution&&logical&&pk,targetDatabase:'target',restoredDatabase:'backup'};
   return {preview,expiresUtc:new Date(Date.now()+60000).toISOString(),...(execution?{revisionId:'rev-'+reviewSeq,confirmation:action+' target'}:{})};
 }
 window.fetch=async(url,options={})=>{
   const method=options.method||'GET',body=options.body?JSON.parse(options.body):null;fixtureCalls.push({url,method,body});
   const reply=x=>new Response(JSON.stringify(x),{headers:{'Content-Type':'application/json'}});
   if(url==='/api/session')return reply({token:'synthetic',idleSeconds:60});
   if(url==='/api/history')return reply([]);
   if(url==='/api/status')return reply(fixtureStatus);
   if(url==='/api/invalidate'){fixtureReview=null;return reply({});}
   if(url==='/api/ddl/postgresql-cluster/capability')return reply(fixtureCapability);
   if(url==='/api/ddl/postgresql-cluster/preview'&&method==='GET')return reply(fixtureReview);
   if(method==='POST'&&['/api/ddl/postgresql-cluster/preview','/api/ddl/postgresql-cluster/preview-key','/api/ddl/postgresql-cluster/review-execution','/api/ddl/postgresql-cluster/review-key-execution'].includes(url)){
      const logical=url.endsWith('-key')||url.endsWith('key-execution'),execution=url.includes('/review-');
      fixtureReview=fixturePreview(body.catalogId,logical?'CreateLogicalKey':body.action,execution);fixtureStatus={state:'complete',kind:'postgresql-cluster-preview',hasPreview:false};return reply({});
   }
   if(method==='POST'&&['/api/ddl/postgresql-cluster/apply','/api/ddl/postgresql-cluster/apply-key'].includes(url)){
      fixtureReview=null;fixtureStatus={state:'complete',kind:'apply',applyOutcome:{state:'committed',changes:1,code:'synthetic_qualified',message:'Synthetic confirmation only'}};return reply({});
   }
   return reply({});
 };
 window.confirm=()=>true;
 </script>`;
 const tests=`<script>
 window.addEventListener('DOMContentLoaded',async()=>{
  const output=document.createElement('output');output.id='fixture-result';document.body.append(output);
  let n=0;const check=(v,m)=>{if(!v)throw Error(m);n++;};
  const wait=async(fn,m)=>{for(let i=0;i<300&&!fn();i++)await new Promise(r=>setTimeout(r,1));if(!fn())throw Error(m);};
  const input=(id,v)=>{$(id).value=v;$(id).dispatchEvent(new Event('input',{bubbles:true}));};
  const clickBox=id=>$(id).click();
  const call=(suffix)=>[...fixtureCalls].reverse().find(x=>x.url==='/api/ddl/postgresql-cluster/'+suffix&&x.method==='POST');
  const row=(id,state='Equal',kind=null)=>{
    const key=fixtureKeys[id]||{kind:'Constraint',schema:'lab',parent:'items',name:id};const type=kind||((id.toLowerCase().includes('pk'))?'p':'u');
    const side={catalogSupported:true,definition:JSON.stringify({type,valid:true,sql:type==='p'?'PRIMARY KEY (id)':'UNIQUE (id)'})};
    return {row:{id,key,state,source:side,target:state==='SourceOnly'?null:side,selectable:false,relatedDifferenceIds:[],dependencies:[],risks:[],unsupportedReason:'not generic apply'}};
  };
  const buttons=(id,state='Equal',kind=null)=>[...ddlRow(row(id,state,kind)).querySelectorAll('button')].map(b=>b.textContent);
  const begin=async(id,state,action,label)=>{
    const rendered=ddlRow(row(id,state));$('rows').replaceChildren(rendered);const b=[...rendered.querySelectorAll('button')].find(x=>x.textContent===label);check(!!b,'missing exact row action '+id+' '+action);b.click();
    await wait(()=>!busy&&!$('clusterReview').hidden&&fixtureReview?.preview?.catalogId===id&&fixtureReview.preview.action===action,'row preview end '+id+' '+action);
    check($('clusterCommand').textContent===fixtureReview.preview.command,'exact selected command '+id+' '+action);
    check(!$('clusterWarnings').textContent.includes('sensitive-')&&$('clusterWarnings').textContent.includes('Future writes do not preserve'),'physical warning shown without credential');
  };
  const execution=async(id,action)=>{
    check(!$('clusterExecutionReviewFields').hidden&&$('clusterReviewExecution').disabled&&$('clusterApplyFields').hidden,'restored backup required before execution review');
    input('clusterRestore','sensitive-synthetic-backup');check(!$('clusterReviewExecution').disabled,'restore field enables only separate review');$('clusterReviewExecution').click();
    await wait(()=>!busy&&!$('clusterApplyFields').hidden&&fixtureReview?.preview?.catalogId===id&&fixtureReview.preview.action===action,'execution review ready');
    check($('clusterRestore').value===''&&$('clusterWriter').value===''&&$('clusterApply').disabled,'credentials cleared and no approval inferred');
    check($('clusterReviewSummary').textContent.includes('Destino: target')&&$('clusterReviewSummary').textContent.includes('Cópia restaurada: backup'),'destination and restored copy visible');
    const logical=action==='CreateLogicalKey',request=call(logical?'review-key-execution':'review-execution').body;
    check(JSON.stringify(request)===JSON.stringify(logical?{catalogId:id,restoredBackup:'sensitive-synthetic-backup'}:{catalogId:id,action,restoredBackup:'sensitive-synthetic-backup'}),'exact mode/selection/backup review payload');
  };
  const approveBase=()=>{for(const id of ['clusterReviewed','clusterBackup','clusterMaintenance']){clickBox(id);check($('clusterApply').disabled,'still requires confirmation after '+id);}input('clusterConfirmation','wrong');input('clusterWriter','sensitive-synthetic-writer');check($('clusterApply').disabled,'wrong destination confirmation refused');input('clusterConfirmation',fixtureReview.confirmation);};
  const submit=async(logical,extras)=>{
    const saved=fixtureReview,previousCalls=fixtureCalls.length;check(!$('clusterApply').disabled,'all exact explicit requirements met');$('clusterApply').click();await wait(()=>fixtureCalls.length>previousCalls&&fixtureReview===null&&call(logical?'apply-key':'apply')?.body?.revisionId===saved.revisionId&&!busy&&!applyPending&&$('applyState').classList.contains('committed'),'synthetic receipt shown');
    const request=call(logical?'apply-key':'apply').body;
    const expected={revisionId:saved.revisionId,reviewSha256:saved.preview.reviewSha256,confirmation:saved.confirmation,reviewed:true,backupConfirmed:true,maintenanceConfirmed:true,writer:'sensitive-synthetic-writer',...extras};
    check(JSON.stringify(request)===JSON.stringify(expected),'exact separate application payload');
    check($('clusterWriter').value===''&&$('clusterConfirmation').value===''&&$('clusterReview').hidden&&!clusterExecutionReview,'one-use review/credentials cleared locally');
    check($('apply').disabled,'generic Apply remains disabled');
  };
  try{
    await wait(()=>token==='synthetic'&&!busy,'session bootstrap');connected=true;configuredEngine='PostgreSql';mode='ddl';$('results').hidden=false;$('review').hidden=false;updateButtons();
    await refreshClusterCapability();check(!$('clusterAvailability').hidden&&$('clusterAvailability').textContent.includes('não existe ordem física mantida'),'closed capability warning');
    check(!buttons('pk').some(x=>x.includes('CLUSTER')||x.includes('reorganização')),'closed native reader advertises no actions');
    fixtureCapability={...fixtureCapability,canPreview:true,canPreviewLogicalKey:true};await refreshClusterCapability();
    check($('clusterAvailability').textContent.includes('não é mantida por futuras escritas'),'native limitation explicit');
    for(const id of ['pk','uq'])check(buttons(id).includes('Rever preferência CLUSTER')&&buttons(id).includes('Rever reorganização pontual')&&!buttons(id).some(x=>x.includes('criação de chave')),'existing key offers only two distinct physical choices '+id);
    for(const id of ['missingPk','missingUq'])check(buttons(id,'SourceOnly').includes('Rever criação de chave lógica (sem CLUSTER)')&&!buttons(id,'SourceOnly').includes('Rever reorganização pontual'),'missing key only logical creation '+id);
    check(!buttons('check','Equal','c').some(x=>x.includes('CLUSTER')||x.includes('reorganização')),'non-key constraint no native cluster action');
    configuredEngine='SqlServer';check(!buttons('pk').some(x=>x.includes('CLUSTER')||x.includes('reorganização')),'SQL Server UI unchanged');configuredEngine='PostgreSql';
    await begin('pk','Equal','MarkPreference','Rever preferência CLUSTER');
    check($('clusterReviewSummary').textContent.includes('não reorganiza a tabela')&&$('clusterExecutionReviewFields').hidden&&$('clusterApplyFields').hidden&&$('apply').disabled,'reader-only marker cannot authorize apply');
    check(JSON.stringify(call('preview').body)===JSON.stringify({catalogId:'pk',action:'MarkPreference'}),'exact PK selection');
    await begin('missingUq','SourceOnly','CreateLogicalKey','Rever criação de chave lógica (sem CLUSTER)');
    check($('clusterReviewSummary').textContent.includes('sem CLUSTER')&&$('clusterApplyFields').hidden&&$('clusterExecutionReviewFields').hidden,'reader-only logical key cannot execute');
    check(JSON.stringify(call('preview-key').body)===JSON.stringify({catalogId:'missingUq'}),'exact missing UNIQUE selection, no physical mode');
    fixtureCapability={...fixtureCapability,canPreviewExecution:true,canApply:true};await refreshClusterCapability();
    await begin('pk','Equal','MarkPreference','Rever preferência CLUSTER');await execution('pk','MarkPreference');
    check($('clusterSpaceLabel').hidden&&$('clusterRewriteLabel').hidden&&$('clusterReplicaLabel').hidden,'mark-only does not acquire physical or replica confirmation');
    approveBase();check(!$('clusterApply').disabled,'marker exact confirmations sufficient');
    for(const id of ['clusterReviewed','clusterBackup','clusterMaintenance']){clickBox(id);check($('clusterApply').disabled,'marker requires '+id);clickBox(id);}
    busy=true;updateButtons();check($('clusterApply').disabled,'busy locks application');busy=false;updateButtons();
    clusterExecutionReview.expiresUtc=new Date(Date.now()-1000).toISOString();updateClusterApply();check($('clusterApply').disabled,'expired exact review refused');
    $('clusterReviewClose').click();await wait(()=>!invalidating&&$('clusterReview').hidden,'review invalidated');check($('clusterWriter').value===''&&$('clusterConfirmation').value===''&&!$('clusterReviewed').checked,'invalidate clears writer and approval');
    await begin('uq','Equal','RewriteHeapOnce','Rever reorganização pontual');await execution('uq','RewriteHeapOnce');
    check(!$('clusterSpaceLabel').hidden&&!$('clusterRewriteLabel').hidden&&$('clusterReplicaLabel').hidden,'rewrite specific controls only');
    approveBase();check($('clusterApply').disabled,'rewrite still requires space and physical effect');clickBox('clusterSpace');check($('clusterApply').disabled,'space alone not consent to rewrite');clickBox('clusterRewrite');check(!$('clusterApply').disabled,'rewrite explicit space and physical confirmation received');clickBox('clusterSpace');check($('clusterApply').disabled,'physical effect alone does not confirm space');clickBox('clusterSpace');
    await submit(false,{action:'RewriteHeapOnce',spaceConfirmed:true,physicalRewriteConfirmed:true});
    fixtureCapability={...fixtureCapability,canPreviewLogicalExecution:true,canApplyLogicalKey:true};await refreshClusterCapability();$('results').hidden=false;$('review').hidden=false;
    await begin('missingPk','SourceOnly','CreateLogicalKey','Rever criação de chave lógica (sem CLUSTER)');await execution('missingPk','CreateLogicalKey');
    check($('clusterSpaceLabel').hidden&&$('clusterRewriteLabel').hidden&&!$('clusterReplicaLabel').hidden,'PK explicit DEFAULT replica identity only');
    approveBase();check($('clusterApply').disabled,'PK still requires replica identity acknowledgement');clickBox('clusterReplica');await submit(true,{replicaIdentityAcknowledged:true});
    $('results').hidden=false;$('review').hidden=false;
    await begin('missingUq','SourceOnly','CreateLogicalKey','Rever criação de chave lógica (sem CLUSTER)');await execution('missingUq','CreateLogicalKey');
    check($('clusterReplicaLabel').hidden&&$('clusterSpaceLabel').hidden&&$('clusterRewriteLabel').hidden,'UNIQUE never requests PK or physical acknowledgement');approveBase();await submit(true,{replicaIdentityAcknowledged:false});
    $('results').hidden=false;$('review').hidden=false;
    await begin('pk','Equal','MarkPreference','Rever preferência CLUSTER');await execution('pk','MarkPreference');
    check(hasWork(),'held cluster revision must be considered discardable work');
    const previousRevision=clusterExecutionReview.revisionId,previousRequests=fixtureCalls.length;let discardPrompted=false;window.confirm=()=>{discardPrompted=true;return false;};
    await startClusterReview('uq','RewriteHeapOnce');check(discardPrompted&&fixtureCalls.length===previousRequests&&clusterExecutionReview.revisionId===previousRevision,'declining discard keeps exact held revision and sends nothing');window.confirm=()=>true;

    input('clusterWriter','sensitive-synthetic-writer');clearComparison();check($('clusterReview').hidden&&!clusterExecutionReview&&!clusterCapability&&$('clusterWriter').value==='','comparison reset clears native review and credentials');
    fixtureCapability={...fixtureCapability,canPreviewExecution:true,canApply:true};await refreshClusterCapability();
    fixtureReview=fixturePreview('pk','MarkPreference',true);fixtureReview.expiresUtc='invalid-timestamp';let refused=false;try{await showClusterReview();}catch{refused=true;}
    check(refused&&$('clusterApply').disabled&&$('clusterReview').hidden,'malformed expiry fails closed');
    fixtureReview=fixturePreview('pk','MarkPreference',true);fixtureReview.preview.canExport=true;refused=false;try{await showClusterReview();}catch{refused=true;}
    check(refused&&$('clusterApply').disabled,'unexpected executable export fails closed');
    fixtureReview=fixturePreview('pk','MarkPreference',true);fixtureReview.preview.action='UnexpectedAction';refused=false;try{await showClusterReview();}catch{refused=true;}
    check(refused&&$('clusterApply').disabled,'unknown native mode fails closed');

    check(!fixtureCalls.some(x=>x.url==='/api/apply'||x.url==='/api/preview'&&x.method==='POST'||x.url.startsWith('/api/export/')),'no generic apply, generic preview or export dispatch');
    check(!document.body.innerText.includes('sensitive-synthetic-'),'credentials not echoed in rendered text');
    output.textContent='PASS '+n;
  }catch(e){output.textContent='FAIL: '+e.message+' @'+n+' status='+$('status').textContent+' flags='+[busy,applyPending,invalidating,connected,mode,!!clusterCapability,clusterCapability?.canPreviewLogicalKey].join('/')+' paths='+fixtureCalls.slice(-8).map(x=>x.url+' '+x.method).join(',');}
 });
 </script>`;
 const html=fs.readFileSync(path.join(root,'index.html'),'utf8')
  .replace('href="/app.css"','href="app.css"').replace('src="/comparison.js"','src="comparison.js"').replace('src="/app.js"','src="app.js"')
  .replace('</head>',fixture+'</head>').replace('</body>',tests+'</body>');
 for(const name of ['app.css','app.js','comparison.js'])fs.copyFileSync(path.join(root,name),path.join(temp,name));
 const entry=path.join(temp,'index.html');fs.writeFileSync(entry,html);
 const run=spawnSync(process.env.BLUEGATE_CHROME_EXECUTABLE||'chromium',[
  '--headless','--disable-gpu','--disable-background-networking','--no-first-run',
  '--user-data-dir='+path.join(temp,'profile'),'--dump-dom','--virtual-time-budget=4000',pathToFileURL(entry).href
 ],{encoding:'utf8',timeout:30000,maxBuffer:2*1024*1024});
 if(run.error)throw run.error;
 assert.equal(run.status,0,'Chromium exited unsuccessfully: '+run.stderr.slice(0,600));
 const outcome=run.stdout.match(/<output id="fixture-result">([^<]*)<\/output>/)?.[1];
 assert.match(outcome||'',/^PASS \d+$/,outcome||'no browser result');
 console.log('PASS offline UI: PostgreSQL native cluster separate review/approval and lifecycle; '+outcome.split(' ')[1]+' checks');
} finally {fs.rmSync(temp,{recursive:true,force:true});}
