'use strict';
// Executes the production validation/button functions with synthetic state; no browser or network.
const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm'),path=require('node:path');
const source=fs.readFileSync(path.resolve(__dirname,'../../src/DbCompare.Web/wwwroot/app.js'),'utf8');
function section(start,end){const a=source.indexOf(start),b=source.indexOf(end,a);assert(a>=0&&b>a);return source.slice(a,b);}
const elements=new Map();const $=id=>{if(!elements.has(id))elements.set(id,{disabled:false,value:'',checked:false,hidden:false,replaceChildren(){}});return elements.get(id);};
const ctx=vm.createContext({$,Date,Map,Set,Number,Array,console,clearTimeout(){},schemaGroupTimer:null,schemaGroupPendingId:null,schemaGroupPendingReadHash:null,configuredEngine:'PostgreSql',busy:false,invalidating:false,applyPending:false,schemaGroupReview:null,schemaGroupCapability:{canPreviewExecution:true,canApply:true}});
vm.runInContext(section('function validSchemaGroup(', 'function updateSchemaGroupApply(')+section('function updateSchemaGroupApply(',"for(const id of ['schemaGroupRestore'"),ctx);
const hash='a'.repeat(64),schema={kind:'Schema',schema:'s',name:'s'},table={kind:'Table',schema:'s',name:'t'};
const p={mode:'ordinary_schema_group',catalogId:'schema',engine:'PostgreSql',schema,canApply:false,canExport:false,canReviewExecution:false,requiresTargetOwnerRead:false,source:{server:'a',database:'db'},target:{server:'b',database:'db'},reviewSha256:hash,graphSha256:hash,nativeEvidenceSha256:hash,sourceFingerprint:hash,targetFingerprint:hash,requested:['schema'],addedDependencies:['table'],ordered:[{id:'schema',key:schema,state:'Equivalent',definitionSha256:hash,dependencies:[]},{id:'table',key:table,state:'Absent',definitionSha256:hash,dependencies:['schema']}],commands:[{order:1,nodeIds:['table'],sql:'CREATE TABLE s.t(id int);'}],warnings:[]};
assert.equal(ctx.validSchemaGroup(p,'schema'),true);for(const v of [undefined,null,'true',1]){p.canReviewExecution=v;assert.equal(ctx.validSchemaGroup(p,'schema'),false);}p.canReviewExecution=false;
ctx.schemaGroupReview={preview:p,canApply:false,expiresUtc:new Date(Date.now()+60000).toISOString()};$('schemaGroupRestore').value='backup';ctx.updateSchemaGroupApply();assert.equal($('schemaGroupReviewExecution').disabled,true);
p.canReviewExecution=true;ctx.updateSchemaGroupApply();assert.equal($('schemaGroupReviewExecution').disabled,false);
p.requiresTargetOwnerRead=true;ctx.updateSchemaGroupApply();assert.equal($('schemaGroupReviewExecution').disabled,true);
$('schemaGroupOwnerRead').value='owner';ctx.updateSchemaGroupApply();assert.equal($('schemaGroupReviewExecution').disabled,false);
for(const v of [undefined,null,'true',1]){p.requiresTargetOwnerRead=v;assert.equal(ctx.validSchemaGroup(p,'schema'),false);}p.requiresTargetOwnerRead=true;
ctx.configuredEngine='SqlServer';p.engine='SqlServer';assert.equal(ctx.validSchemaGroup(p,'schema'),false);ctx.configuredEngine='PostgreSql';p.engine='PostgreSql';p.requiresTargetOwnerRead=false;
ctx.schemaGroupCapability.canPreviewExecution=false;ctx.updateSchemaGroupApply();assert.equal($('schemaGroupReviewExecution').disabled,true);
ctx.schemaGroupCapability.canPreviewExecution=true;ctx.schemaGroupReview.canApply=true;ctx.schemaGroupReview.confirmation='yes';$('schemaGroupWriter').value='writer';$('schemaGroupConfirmation').value='yes';for(const id of ['schemaGroupReviewed','schemaGroupBackup','schemaGroupMaintenance','schemaGroupWhole'])$(id).checked=true;
ctx.updateSchemaGroupApply();assert.equal($('schemaGroupApply').disabled,false);p.canReviewExecution=false;ctx.updateSchemaGroupApply();assert.equal($('schemaGroupApply').disabled,true);
vm.runInContext(section('function clearSchemaGroupReview()', 'async function refreshSchemaGroupCapability()'),ctx);
$('schemaGroupOwnerRead').value='secret-owner';$('schemaGroupRestore').value='secret-restore';ctx.clearSchemaGroupReview();
assert.equal($('schemaGroupOwnerRead').value,'');assert.equal($('schemaGroupRestore').value,'');assert.equal($('schemaGroupOwnerReadLabel').hidden,true);
console.log('PASS offline JS: scoped review type, crossed execution capabilities and credential cleanup');
