'use strict';
const $=id=>document.getElementById(id);let clusterCapability=null,clusterReviewTimer=null,clusterReadReview=null,clusterExecutionReview=null;let schemaGroupCapability=null,schemaGroupReview=null,schemaGroupPendingId=null,schemaGroupPendingReadHash=null,schemaGroupTimer=null;let token='',connected=false,busy=false,connecting=false,invalidating=false,mode='ddl',filter='Different',offset=0,cursor=0,previous=[],nextCursor=null,statusData=null,selection=new Map(),reorderIds=new Set(),withValuesIds=new Set(),withValuesQualifiedIds=new Set(),preserveHistoryIds=new Set(),preserveQualifiedIds=new Set(),preserveOnlyIds=new Set(),pollTimer=null,pendingReset=Promise.resolve(),reviewHash='',executionReview=null,expanded=new Set(),revision=0,uiMode='ddl',visibleIds=new Set(),selectionLimit=100,configuredEngine='SqlServer',configuredLab=false,dataOptionsSnapshot=null,identityInfo=null,pageCanPrev=false,pageCanNext=false,pageLoading=false,currentDetail=null,detailTab='diff',detailTrigger=null,dataGridPage=null,catalogAvailable=false,catalogOffset=0,catalogTotal=null,catalogEpoch=0,catalogLoading=false,catalogTables=new Map(),knownObjects=new Map();
let planText='',planEpoch=0,sqlHits=[],sqlHit=-1,applyPending=false,applyUncertain=false,reviewExpiryTimer=null,commandsInspected=false;
const presentation=globalThis.DbComparePresentation;
const states={Equal:'Igual',Different:'Diferente',SourceOnly:'Só origem',TargetOnly:'Só destino',Indeterminate:'Indeterminado'};
const kinds={Schema:'Esquema',Table:'Tabela',Column:'Coluna',Constraint:'Restrição',Index:'Índice',View:'View',Sequence:'Sequência',Function:'Função',Procedure:'Procedimento',Trigger:'Trigger',Permission:'Permissão',Principal:'Utilizador/função',Type:'Tipo',Extension:'Extensão',Policy:'Política',Other:'Outro'};
function el(tag,text,cls){const node=document.createElement(tag);if(text!==undefined&&text!==null)node.textContent=String(text);if(cls)node.className=cls;return node;}
async function api(path,body,verb){const sentToken=token;const opts={method:verb||(body===undefined?'GET':'POST'),headers:{'X-DbCompare-Token':token,'X-DbCompare-Client':'web-v1'}};if(body!==undefined){opts.headers['Content-Type']='application/json';opts.body=JSON.stringify(body);}const r=await fetch('/api/'+path,opts);if(!r.ok){if(r.status===403&&sentToken&&sentToken===token&&path!=='session'){const lost=applyPending;eraseLocal('Sessão expirada ou encerrada. Configura novas ligações.');if(lost)showApplyResult('unknown','Sessão perdida durante aplicação. Verifica manualmente o destino.');throw Error('Sessão expirada ou encerrada.');}let msg='HTTP '+r.status;try{const detail=await r.json();msg=(detail.code?detail.code+': ':'')+(detail.message||msg);}catch{}const err=Error(msg);err.remote=true;throw err;}return r;}
async function json(path,body,verb){const r=await api(path,body,verb);return r.json();}
const statusTranslations={
 'Completed; nothing executed.':'Operação concluída, sem alterações executadas.',
 'Cancelled; nothing executed.':'Operação cancelada, sem alterações executadas.',
 'Both read-only connection tests passed.':'Ambas as ligações de leitura foram validadas.',
 'Committed. Recompare the destination to verify the result.':'Commit confirmado. Compara novamente para verificar o destino.',
 'Transaction rolled back. Recompare before another attempt.':'Transação revertida. Compara novamente antes de outra tentativa.',
 'Cancelled before mutation. Recompare.':'Cancelado antes de alterar. Compara novamente.',
 'Commit acknowledgement unavailable. Do not retry; inspect destination and recompare.':'Confirmação do commit indisponível. Não repitas; verifica o destino.',
 'Execution could not be confirmed. Do not retry; recompare and inspect destination.':'Não foi possível confirmar a aplicação. Verifica o destino antes de repetir.'
};
// Safety reasons are displayed plainly in PT-PT; preserve original server
// text and codes in the technical panel. No acknowledgement overrides a block.
function safetyTranslation(text='',code=''){
 text=String(text??'');code=String(code??'');
 if(code.includes('same_database')||text.includes('identify the same SQL Server database')||text.includes('identify the same PostgreSQL database'))return 'Origem e destino identificam a mesma base de dados, mesmo através de endereços diferentes. Aplicação bloqueada.';
 if(code.includes('identity_indeterminate')||text.includes('cluster identity is unavailable'))return 'Não foi possível provar que os clusters PostgreSQL são distintos. Apenas exportação para revisão manual.';
 if(code.includes('nullability_visibility'))return 'Aplicação bloqueada. Não foi possível confirmar VIEW DEFINITION e VIEW SECURITY DEFINITION no destino.';
 if(configuredEngine==='SqlServer'&&(code.includes('nullability_permissions')||code.includes('nullability_postcondition')))return 'Aplicação bloqueada. Não foi possível confirmar a preservação das permissões ou dos metadados do destino. Verifica o resultado da transação antes de voltar a comparar.';
 if(code.includes('nullability_update_permission'))return 'O SQL Server exige que o utilizador de escrita já possua permissão UPDATE efetiva na tabela revista para validar NOT NULL. Operação recusada antes do SQL; o Bluegate não concede permissões nem altera valores.';
 if(code.includes('ddl_trigger_observation_timeout'))return 'Não foi possível observar a segurança dos triggers DDL no prazo. Verifica a exclusividade da manutenção com o DBA.';
 if(code.includes('ddl_trigger_visibility')||text.includes('DDL trigger visibility'))return 'Não foi possível comprovar a visibilidade dos triggers DDL do servidor e da base. Apenas exportação para revisão manual.';
 if(code.includes('ddl_triggers')||text.includes('DDL or event triggers'))return 'Existem triggers DDL/eventos ativos que podem executar alterações não selecionadas. Apenas exportação para revisão manual.';
 if(code.includes('cascade_unproven')||text.includes('Inbound foreign key cascade'))return 'Uma chave estrangeira pode alterar registos não selecionados (cascata, SET NULL, SET DEFAULT ou ação desconhecida). Apenas exportação para revisão manual.';
 if(code.includes('dependency_visibility')||text.includes('Related foreign-key table visibility')||text.includes('Related FK table visibility'))return 'A visibilidade ou segurança das tabelas relacionadas não está comprovada, incluindo políticas RLS. Podem existir registos ocultos ou efeitos não selecionados. Apenas exportação para revisão manual.';
 if(text.startsWith('pg_schema_scope:'))return 'A aplicação automática suporta apenas um schema novo, vazio e independente numa seleção isolada. As restantes seleções continuam em exportação manual.';
 if(text.startsWith('pg_schema_proof:'))return 'Não estão comprovados o namespace vazio, proprietário ordinário, privilégios predefinidos e segurança de resolução de nomes (search_path). Apenas exportação manual.';
 if(text.startsWith('pg_schema_sql:'))return 'Não foi possível reconstruir a revisão exata do schema. Apenas exportação manual.';
 if(text.startsWith('pg_fk_proof:'))return 'Aplicação automática apenas para uma FK NO ACTION nova, validada e imediata entre colunas integer já NOT NULL, com constraint UNIQUE, PK ou índice UNIQUE autónomo preexistente e dependências RI comprovadas. Outras FK permanecem em exportação manual quando suportadas.';
 if(text.startsWith('pg_primary_key_proof:'))return 'Aplicação automática apenas para uma PRIMARY KEY nova numa coluna integer já NOT NULL, índice de suporte e dependências comprovados, identidade DEFAULT, sem publicações e WAL não lógico em ambos os lados. A chave passa a ser a identidade efetiva DEFAULT; as configurações não mudam.';
 if(text.startsWith('pg_unique_proof:'))return 'Aplicação automática apenas para uma constraint UNIQUE nova numa coluna integer já NOT NULL, com índice btree de suporte, tabela, proprietário, namespace e dependências comprovados. Outros UNIQUE permanecem em exportação manual.';
 if(text.startsWith('pg_view_proof:'))return 'Aplicação automática apenas para uma view nova de projeção direta de colunas integer, com AST, tabela equivalente, proprietário, permissões, nomes e dependências comprovados. Outros casos ficam em exportação manual.';
 if(text.startsWith('pg_nullability_proof:'))return 'A alteração automática de nullability exige uma única coluna integer numa tabela ordinária equivalente, com proprietário e dependências comprovados.';
 if(text.startsWith('pg_default_proof:'))return 'Aplicação automática apenas para um DEFAULT literal integer não negativo, numa coluna existente equivalente sem default anterior, com proprietário e dependências comprovados. Outros casos ficam em exportação manual.';
 if(text.startsWith('pg_check_proof:'))return 'Aplicação automática apenas para CHECK validado e independente (coluna integer >= literal inteiro não negativo), em tabelas ordinárias equivalentes, com proprietário e dependências comprovados. Outros CHECK permanecem em exportação manual.';
 if(text.startsWith('pg_index_scope:'))return 'A aplicação automática suporta apenas um índice novo, simples e independente numa seleção isolada. As restantes seleções continuam em exportação manual.';
 if(text.startsWith('pg_unique_index_proof:'))return 'A aplicação automática exige um btree UNIQUE autónomo novo com colunas inteiras, ordem das chaves e política de NULL verificadas, ou uma única chave uuid NOT NULL ASC com política de NULL padrão, numa tabela independente com proprietário, namespace e dependências comprovados.';
 if(text.startsWith('pg_index_proof:'))return 'Não estão comprovados todos os requisitos do índice btree simples, tabela e proprietário equivalentes, namespace, dependências e tablespace padrão. Apenas exportação manual.';
 if(text.startsWith('pg_index_sql:'))return 'Não foi possível reconstruir a revisão exata do índice. Apenas exportação manual.';
 if(text.startsWith('pg_enum_scope:'))return 'A aplicação automática suporta apenas um enum novo e independente, numa seleção isolada. Alterações aditivas, combinações e restantes casos continuam em exportação manual.';
 if(text.startsWith('pg_enum_environment:'))return 'Não estão comprovados PostgreSQL 17, os privilégios predefinidos do tipo e a codificação/capacidade dos identificadores. Apenas exportação manual.';
 if(text.startsWith('pg_enum_event:'))return 'Não foi comprovada a ausência de triggers de eventos nas duas bases. Apenas exportação manual.';
 if(text.startsWith('pg_enum_array:'))return 'Não estão comprovados o nome, o proprietário, as permissões e os metadados do array implícito criado com o enum. Apenas exportação manual.';
 if(text.startsWith('pg_enum_dependencies:'))return 'O enum tem dependências ou o schema equivalente não está comprovado. Apenas exportação manual.';
 if(text.startsWith('pg_enum_role:'))return 'Não estão comprovados metadados equivalentes de um proprietário ordinário, sem privilégios elevados, associações a outros papéis ou configurações especiais. Apenas exportação manual.';
 if(text.startsWith('pg_enum_inbound:'))return 'Não está comprovada a ausência de dependências que referenciem o enum ou o seu array implícito. Apenas exportação manual.';
 if(text.startsWith('pg_enum_namespace:'))return 'Não estão comprovados todos os nomes de tipos nem a ausência de colisões com tipos implícitos. Apenas exportação manual.';
 if(text.startsWith('pg_enum_sql:'))return 'O SQL revisto não corresponde à reconstrução tipada exata. Apenas exportação manual.';
 if(text.startsWith('pg_enum_metadata:'))return 'Os metadados necessários do enum ou do schema não estão integralmente comprovados. Apenas exportação manual.';
 if(code.includes('enum_owner')||text.includes('reviewed enum owner'))return 'A conta de escrita distinta e o principal efetivo têm de corresponder ao proprietário do enum revisto. Nenhuma alteração foi autorizada.';
 if(text.startsWith('This DDL is export-only.'))return 'Esta seleção DDL não pertence a um subconjunto de aplicação automática comprovado. Revê o SQL para exportação manual.';
 if(code.includes('approval_expired')||text.includes('Review expired; generate'))return 'A revisão expirou. Gera uma nova pré-visualização antes de aplicar ou exportar.';
 return null;
}
function info(text,error=false,raw=false){
 let shown=safetyTranslation(text,/^[a-z_][a-z0-9_:]+(?=: )/.exec(text)?.[0]||'')||statusTranslations[text]||text;
 if(raw&&shown===text){const code=/^[a-z_][a-z0-9_:]+(?=: )/.exec(text)?.[0];shown=error?'Operação bloqueada ou falhou'+(code?' ('+code+')':'')+'. Consulta o detalhe técnico.':'Consulta o resultado técnico da operação.';}
 $('status').textContent=shown;$('status').classList.toggle('error',error);$('statusOriginal').textContent=shown!==text?text:'';$('statusTechnical').hidden=shown===text;$('statusTechnical').open=false;
}
function connectionFeedback(message=''){$('connectionFeedback').textContent=message;$('connectionFeedback').hidden=!message;for(const id of ['source','target']){if(message)$(id).setAttribute('aria-invalid','true');else $(id).removeAttribute('aria-invalid');}}
function theme(dark){document.documentElement.dataset.theme=dark?'dark':'light';$('themeToggle').setAttribute('aria-pressed',String(dark));$('themeToggle').setAttribute('aria-label',dark?'Ativar tema claro':'Ativar tema escuro');}
theme(window.matchMedia('(prefers-color-scheme: dark)').matches);$('themeToggle').onclick=()=>theme(document.documentElement.dataset.theme!=='dark');

function updateIdentity(){
 const left=$('identitySource'),right=$('identityTarget');
 left.textContent=connected?(identityInfo?endpoint(identityInfo.source):'Ligação validada · comparar para identificar'):'Por configurar';
 right.textContent=connected?(identityInfo?endpoint(identityInfo.target):'Ligação validada · comparar para identificar'):'Por configurar';
 left.title=left.textContent;right.title=right.textContent;
 const badge=$('sessionState');badge.textContent=busy?'Operação em curso':connected?'Sessão temporária · ativa':token?'Sessão temporária':'Sessão encerrada';badge.classList.toggle('ready',!!token&&!busy);badge.classList.toggle('working',busy);badge.dataset.short=busy?'Em curso':connected?'Ativa':token?'Temporária':'Encerrada';badge.title=badge.textContent;
 $('connectionSummary').textContent=connected?'Ligações de leitura validadas · '+configuredEngine:'Configura as bases de dados de leitura';
 $('settings').setAttribute('aria-expanded',String($('connectionCard').open));
}
function updateButtons(){const locked=busy||invalidating||applyPending;for(const id of ['ddl','data'])$(id).disabled=locked||!connected;for(const id of ['history','exportHistory'])$(id).disabled=!token||busy;for(const id of ['connect','close','engine','source','target','restoredBackup','lab','schema','table','key','quota','locking','limit','clear','deps','destructive','identity','historicalDefaultIntent','modeDdl','modeData','settings','search','objectKind','selectionJump','moreSelection','onlyChangedColumns','catalogTable','catalogMore','detailClose','detailDiff','detailDeps','detailRisks','detailJson','detailHeight'])$(id).disabled=locked;$('cancel').disabled=!busy||connecting;$('recoverStatus').hidden=!applyPending||!applyUncertain;$('recompare').disabled=locked||!connected;$('copySql').disabled=$('exportSql').disabled=$('exportPlan').disabled=locked||!reviewHash;$('prev').disabled=locked||pageLoading||!pageCanPrev;$('next').disabled=locked||pageLoading||!pageCanNext;$('preview').disabled=locked||selection.size===0||(configuredEngine==='PostgreSql'&&[...selection.keys()].some(id=>preserveOnlyIds.has(id))&&$('historicalDefaultIntent').value!=='preserve_new_nullable_rows_as_null')||(!$('historicalDefaultChoice').hidden&&!!$('historicalDefaultIntent').value&&($('deps').checked||$('destructive').checked||$('identity').checked));$('previewJump').disabled=$('preview').disabled;document.querySelectorAll('.filters button,#rows input,#rows button,#selectionList button,#detailBody button').forEach(n=>n.disabled=locked||n.dataset.disabled==='true');$('schemaGroupClose').disabled=locked;$('progress').hidden=!busy;updateApply();updateClusterApply();updateSchemaGroupApply();updateIdentity();$('catalogTable').disabled=locked;$('catalogMore').disabled=locked||catalogLoading||!catalogAvailable||(catalogTotal!==null&&catalogOffset>=catalogTotal);}
function resetSelection(){selection.clear();reorderIds.clear();withValuesIds.clear();withValuesQualifiedIds.clear();preserveHistoryIds.clear();preserveQualifiedIds.clear();preserveOnlyIds.clear();$('historicalDefaultIntent').value='';$('restoredBackup').value='';visibleIds.clear();expanded.clear();selectionLimit=100;invalidateLocal();updateSelection();}
function selectionSummary(){
 const outside=[...selection.keys()].filter(id=>!visibleIds.has(id)).length, count=selection.size+(selection.size===1?' selecionada':' selecionadas'), hidden=outside+' fora da página/filtro atual';
 const sqlHistorical=mode==='ddl'&&configuredEngine==='SqlServer'&&selection.size===1&&withValuesIds.has([...selection.keys()][0]);
 const pgHistorical=mode==='ddl'&&configuredEngine==='PostgreSql'&&selection.size>0&&[...selection.keys()].every(id=>preserveHistoryIds.has(id));
 $('historicalDefaultChoice').hidden=!(sqlHistorical||pgHistorical);
 $('historicalDefaultOrdinary').textContent=pgHistorical?'Preencher linhas históricas com o DEFAULT (comportamento normal PostgreSQL)':'Manter NULL nas linhas históricas (DEFAULT só em omissões futuras)';
 $('historicalDefaultSqlFill').hidden=$('historicalDefaultSqlFill').disabled=!sqlHistorical;
 $('historicalDefaultPgPreserve').hidden=$('historicalDefaultPgPreserve').disabled=!pgHistorical;
 const sqlFillQualified=sqlHistorical&&withValuesQualifiedIds.has([...selection.keys()][0]);
 const pgPreserveQualified=pgHistorical&&[...selection.keys()].every(id=>preserveQualifiedIds.has(id));
 $('historicalDefaultHint').textContent=pgHistorical?(pgPreserveQualified?'A preservação de NULL exige a seleção completa do sufixo nullable. O plano confirma as linhas históricas; a aplicação depende da prova nativa e das confirmações, e o DEFAULT só vale para omissões futuras.':'A preservação de NULL exige a seleção completa do sufixo nullable. Gera uma revisão explícita, em qualificação, sem aplicação automática; o DEFAULT será definido apenas para omissões futuras.'):(sqlFillQualified?'WITH VALUES gera uma revisão própria. Confirma a contagem exata das linhas históricas e o literal revisto; a aplicação depende da prova nativa e das confirmações. Não copia valores da origem e mantém NULL explícito futuro.':'Esta escolha gera uma revisão própria. A opção WITH VALUES está em qualificação, sem aplicação automática; não copia valores da origem e mantém NULL explícito futuro.');
 if(!(sqlHistorical||pgHistorical)||$('historicalDefaultIntent').value==='fill_new_nullable_rows_with_default'&&!sqlHistorical||$('historicalDefaultIntent').value==='preserve_new_nullable_rows_as_null'&&!pgHistorical)$('historicalDefaultIntent').value='';
 const recoverySelected=mode==='ddl'&&selection.size===1&&reorderIds.has([...selection.keys()][0]);$('recoveryCopy').hidden=!recoverySelected;if(!recoverySelected)$('restoredBackup').value='';
 $('selected').textContent=count;$('selectionCount').textContent=count;$('hiddenSelection').textContent=hidden;$('selectionHidden').textContent=hidden+(executionReview?(Date.parse(executionReview.expiresUtc)<=Date.now()?' · Revisão expirada':executionReview.eligible?' · Plano elegível':' · Só exportação'):'');$('selectionBar').hidden=selection.size===0||$('review').hidden;
}
function invalidateLocal(){clearSchemaGroupReview();clearClusterReview();clearPreparation();planEpoch++;clearTimeout(reviewExpiryTimer);reviewHash='';executionReview=null;planText='';commandsInspected=false;sqlHits=[];sqlHit=-1;$('sqlSearch').value='';$('sqlMatches').textContent='';$('sqlPrevious').disabled=$('sqlNext').disabled=true;for(const id of ['planDestination','planEligibility','planItems','planRisks','planWarnings','planTechnicalInfo','executionInfo'])$(id).replaceChildren();$('planWarnings').hidden=true;$('executionReview').hidden=true;$('approvalFields').hidden=true;$('writer').value='';$('executionSql').textContent='';$('plan').hidden=true;$('sql').textContent='';$('planJson').textContent='';$('planInfo').replaceChildren();$('reviewed').checked=$('backup').checked=$('maintenance').checked=$('existingRowsDefaultConfirmed').checked=$('existingRowsConfirmed').checked=$('physicalRewriteConfirmed').checked=false;$('existingRowsEffect').textContent='';$('existingRowsEffect').hidden=true;$('existingRowsLabel').hidden=true;$('physicalRewriteLabel').hidden=true;$('confirm').value=$('extraConfirm').value='';$('confirm').placeholder=$('extraConfirm').placeholder='';$('confirmInstruction').textContent=$('extraInstruction').textContent='';selectionSummary();}
async function invalidate(){invalidateLocal();invalidating=true;updateButtons();try{await api('invalidate',{});}finally{invalidating=false;updateButtons();}}
function updateSelection(){selectionSummary();$('selectionList').replaceChildren();for(const [id,label] of [...selection].slice(0,selectionLimit)){const item=el('div',null,'selection-item');item.append(el('span',label));const remove=el('button','Remover');remove.setAttribute('aria-label','Remover '+label);remove.onclick=()=>guard(()=>select(id,label,false,[],true));item.append(remove);$('selectionList').append(item);}$('moreSelection').hidden=selection.size<=selectionLimit;updateButtons();}
function refreshSelectionVisual(){for(const input of $('rows').querySelectorAll('input[data-selection-id]')){input.checked=selection.has(input.dataset.selectionId);input.closest('.grid-cell')?.classList.toggle('is-selected',input.checked);if(input.closest('.grid-key'))input.closest('tr')?.classList.toggle('row-selected',input.checked);}selectionSummary();}
async function select(id,label,checked,related=[],fromReview=false){$('historicalDefaultIntent').value='';if(checked){for(const x of related)selection.delete(x);selection.set(id,label);}else selection.delete(id);updateSelection();refreshSelectionVisual();await invalidate();if(fromReview){($('selectionList').querySelector('button')||$('clear')).focus({preventScroll:true});}else{[...$('rows').querySelectorAll('input[data-selection-id]')].find(x=>x.dataset.selectionId===id)?.focus({preventScroll:true});}}
function hasWork(){return selection.size>0||!!reviewHash||!!executionReview||!!clusterReadReview||!!clusterExecutionReview||!$('clusterReview').hidden||!!schemaGroupReview||!!schemaGroupPendingId||!$('schemaGroupReview').hidden;}
function confirmDiscard(action){return !hasWork()||window.confirm(action+' vai descartar a seleção e a pré-visualização atuais. Queres continuar?');}
function clearComparison(){clearClusterReview();clearSchemaGroupReview();schemaGroupCapability=null;clusterCapability=null;$('schemaGroupAvailability').hidden=$('clusterAvailability').hidden=true;revision++;closeDetail(false);dataGridPage=null;$('onlyChangedColumns').checked=false;resetSelection();resetPage();statusData=null;$('results').hidden=$('review').hidden=true;$('rows').replaceChildren();selectionSummary();}
function setUiMode(kind){uiMode=kind;$('modeDdl').setAttribute('aria-pressed',String(kind==='ddl'));$('modeData').setAttribute('aria-pressed',String(kind==='data'));$('ddlOptions').hidden=kind!=='ddl';$('dataOptions').hidden=kind!=='data';renderCatalogPicker();}
function readDataOptions(){return Object.fromEntries(['schema','table','key','quota','locking'].map(id=>[id,id==='locking'?$(id).checked:$(id).value]));}
function restoreDataOptions(options){if(!options)return;for(const [id,value] of Object.entries(options)){if(id==='locking')$(id).checked=value;else $(id).value=value;}}
function checkbox(id,label,enabled,related=[]){const wrap=el('label');const c=el('input');c.type='checkbox';c.checked=selection.has(id);c.dataset.disabled=String(!enabled);c.disabled=!enabled||busy;c.dataset.selectionId=id;c.setAttribute('aria-label',label);c.addEventListener('change',()=>guard(()=>select(id,label,c.checked,related)));wrap.append(c,el('span',label));return wrap;}
function guard(fn){return Promise.resolve().then(fn).catch(e=>{info(e.message,true,!!e.remote);if(connecting)connectionFeedback('Não foi possível validar as ligações. Confirma os parâmetros e consulta o detalhe técnico.');busy=false;connecting=false;updateButtons();});}
function resetPage(){pageLoading=false;offset=0;cursor=0;previous=[];nextCursor=null;pageCanPrev=pageCanNext=false;document.querySelector('.comparison-scroll').scrollTop=0;}
function quantity(n,singular,plural){return n+' '+(n===1?singular:plural);}
function endpoint(x){return x?x.server+' / '+x.database:'—';}
function showCatalogScope(result){
 const summary=mode==='ddl'?result.fillSummary:null;
 $('fillSummary').textContent=summary?'Simulação sem execução · '+summary:'';
 $('fillSummary').hidden=!summary;
 const notice=$('catalogScope'),title=$('coverageTitle');
 notice.hidden=mode!=='ddl';
 notice.textContent='';
 title.textContent='Limites da comparação e informação de cobertura';
 title.parentElement.hidden=mode==='ddl'&&!result.coverage?.length;
 if(notice.hidden)return;
 const limits=Array.isArray(result.coverage)?result.coverage:[];
 const inventoryOnly=limits.includes('Unverified SQL Server catalog version; inventory only, no DDL export or automatic application.');
 const detail=inventoryOnly?'Versão do catálogo SQL Server não verificada. Apenas inventário, sem exportação DDL nem aplicação automática.':
  limits.length?'Consulta os limites indicados abaixo.':'A cobertura integral não está confirmada.';
 notice.textContent='A comparação inclui apenas os metadados visíveis em cada ligação de leitura. O inventário pode estar incompleto. '+detail+
  (inventoryOnly?'':configuredEngine==='SqlServer'?' O SQL Server verifica as permissões da ligação de escrita ao aplicar.':'');
 if(limits.length)title.textContent='Consultar limites da comparação ('+limits.length+')';
}
function showResults(s){const result=mode==='ddl'?s.ddl:s.data;if(!result)return;if(mode==='ddl'){catalogAvailable=true;renderCatalogPicker();}$('dataGridOptions').hidden=mode!=='data'||result.reportOnly===true;identityInfo={source:mode==='ddl'?result.source:result.sourceEndpoint,target:mode==='ddl'?result.target:result.targetEndpoint};$('results').classList.toggle('data-mode',mode==='data');$('results').hidden=false;$('review').hidden=false;updateIdentity();selectionSummary();$('resultTitle').textContent=mode==='ddl'?'Objetos DDL':'Dados · '+result.source.table.schema+'.'+result.source.table.table;$('leftId').textContent=endpoint(mode==='ddl'?result.source:result.sourceEndpoint);$('rightId').textContent=endpoint(mode==='ddl'?result.target:result.targetEndpoint);$('ddlSearch').hidden=mode!=='ddl';$('dependencyLabel').hidden=mode!=='ddl';$('identityLabel').hidden=mode!=='data';$('counts').textContent=mode==='ddl'?`${quantity(result.total,'objeto','objetos')} · ${quantity(result.equal,'igual','iguais')} · ${result.different} a rever`:`${quantity(result.counts.total,'linha','linhas')} · ${quantity(result.counts.equal,'igual','iguais')} · ${quantity(result.counts.different,'diferente','diferentes')} · ${result.counts.sourceOnly} só origem · ${result.counts.targetOnly} só destino`;const totals=mode==='ddl'?{all:result.total,equal:result.equal,different:result.different}:{all:result.counts.total,equal:result.counts.equal,different:result.counts.total-result.counts.equal};for(const [f,label,n] of [['All','Tudo',totals.all],['Equal','Iguais',totals.equal],['Different','Diferentes',totals.different]])document.querySelector('[data-filter='+f+']').textContent=label+' '+n;showCatalogScope(result);$('coverage').textContent=mode==='ddl'?(result.coverage||[]).join(' · '):result.reportOnly?`${result.reportOnlyReason} · Origem: ${result.sourceRows} linhas · Destino: ${result.targetRows} linhas`:(result.warnings||[]).join(' · ');}
function head(row,label,allow,rowLabel,related=[]){const n=el('article',null,'row');const h=el('div',null,'rowhead');h.append(el('span',states[row.state]||row.state,'state '+row.state),el('strong',label));if(rowLabel)h.append(checkbox(row.differenceId||row.id,rowLabel,allow,related));if(row.unsupportedReason)h.append(el('span',row.unsupportedReason,'muted'));n.append(h);return n;}
function side(value,missing=false,changed=false){return el('div',missing?'Ausente':value??'NULL','cell'+(missing?' missing':'')+(changed?' changed':''));}
function definition(side,k){
 if(!side)return 'Ausente';
 try{
  const d=JSON.parse(side.definition);
  if(k.kind==='Column'){
   const type=d.typeName||d.type||d.dataType||d.formatted_type||d.nativeType||d.type_name;
   const nullable=d.is_nullable??d.nullable??(typeof d.notNull==='boolean'?!d.notNull:undefined);
   if(type){
    let t=type;
    if(d.max_length!==undefined&&/^(n?varchar|n?char|varbinary|binary)$/i.test(type))t+=`(${d.max_length<0?'max':/^n/i.test(type)?d.max_length/2:d.max_length})`;
    else if(d.precision!==undefined&&/^(decimal|numeric)$/i.test(type))t+=`(${d.precision},${d.scale})`;
    const def=d.defaultDefinition??d.default??d.column_default,identity=d.is_identity||!!d.identity,generated=d.is_computed||!!d.generated||Number(d.generated_always_type)>0;
    return [t,nullable===true?'NULL':nullable===false?'NOT NULL':'',def!=null?'DEFAULT '+def:'',identity?'IDENTITY':'',generated?'GENERATED / COMPUTED':'',d.computedDefinition?'AS '+d.computedDefinition:'',d.collation_name||d.collation?'COLLATION '+(d.collation_name||[d.collationSchema,d.collation].filter(Boolean).join('.')):''].filter(Boolean).join(' · ');
   }
  }
  if(k.kind==='Table'){
   if(Array.isArray(d.columns))return [d.objectType||'TABLE',d.columns.length+' colunas',Array.isArray(d.indexes)?d.indexes.length+' índices':'',Array.isArray(d.constraints)?d.constraints.length+' constraints':''].filter(Boolean).join(' · ');
   if(d.kind)return [d.partition?'PARTIÇÃO':d.kind==='p'?'TABELA PARTICIONADA':d.kind==='f'?'FOREIGN TABLE':'TABLE',d.rls?'RLS':'',d.inheritance?'HERANÇA':'',d.partitionKey||'',d.partitionBound||'',d.accessMethod||'',d.tablespace||''].filter(Boolean).join(' · ');
  }
  if(d.definition||d.module||d.sql)return d.definition||d.module||d.sql;
  if(side.changeSql)return side.changeSql;
  return Object.entries(d).filter(([k,v])=>v!==null&&v!==false&&typeof v!=='object').slice(0,8).map(([k,v])=>k+': '+v).join(' · ')||JSON.stringify(d,null,2);
 }catch{return side.changeSql||side.definition;}
}
function blockedReason(reason){
 if(!reason)return 'Alteração não selecionável nesta comparação.';
 if(reason.includes('Catalog-only coverage'))return 'Apenas inventário: a alteração não tem um script de catálogo comprovado.';
 if(reason.includes('Native schema comparison is not included'))return 'A comparação nativa não está incluída; igualdade global não certificada.';
 if(reason.includes('Native DacFx tree unavailable'))return 'Árvore DacFx indisponível; detalhes de catálogo não comprovados.';
 if(reason.includes('DacFx native comparison tree'))return 'Não foi possível enumerar a árvore DacFx; a igualdade global não está certificada.';
 if(reason.includes('Inventory-only or unsupported'))return 'Apenas inventário ou funcionalidade não suportada.';
 if(reason.includes('Catalog difference outside DacFx'))return 'Diferença fora da cobertura selecionável do DacFx.';
 if(reason.includes('unsupported SQL Server object'))return 'Objeto SQL Server fora da cobertura validada.';
 if(reason.includes('indeterminate'))return 'Cobertura indeterminada; consultar a definição completa.';
 if(reason.includes('Only valid ordinary btree'))return 'Apenas índices btree ordinários válidos são exportáveis.';
 return 'Motivo técnico: '+reason;
}
function clearClusterReview(){clearTimeout(clusterReviewTimer);clusterReviewTimer=null;clusterReadReview=clusterExecutionReview=null;$('clusterReview').hidden=$('clusterExecutionReviewFields').hidden=$('clusterApplyFields').hidden=true;$('clusterReviewSummary').textContent=$('clusterCommand').textContent=$('clusterExpiry').textContent=$('clusterConfirmationText').textContent='';$('clusterWarnings').replaceChildren();for(const id of ['clusterRestore','clusterWriter','clusterConfirmation'])$(id).value='';for(const id of ['clusterReviewed','clusterBackup','clusterMaintenance','clusterSpace','clusterRewrite','clusterReplica'])$(id).checked=false;updateClusterApply();}
function updateClusterApply(){
 const locked=busy||invalidating||applyPending;
 $('clusterReviewExecution').disabled=locked||!(clusterReadReview?.action==='CreateLogicalKey'?clusterCapability?.canPreviewLogicalExecution:clusterCapability?.canPreviewExecution)||!clusterReadReview||!$('clusterRestore').value.trim();
 const r=clusterExecutionReview,p=r?.preview;
 $('clusterApply').disabled=locked||!r||!p?.canApply||!(p.action==='CreateLogicalKey'?clusterCapability?.canApplyLogicalKey:clusterCapability?.canApply)||!Number.isFinite(Date.parse(r.expiresUtc))||Date.parse(r.expiresUtc)<=Date.now()||!$('clusterReviewed').checked||!$('clusterBackup').checked||!$('clusterMaintenance').checked||
 (p.spaceRequired&&!$('clusterSpace').checked)||(p.physicalRewriteRequired&&!$('clusterRewrite').checked)||(p.replicaIdentityRequired&&!$('clusterReplica').checked)||$('clusterConfirmation').value!==r.confirmation||!$('clusterWriter').value.trim();
}
for(const id of ['clusterRestore','clusterWriter','clusterConfirmation','clusterReviewed','clusterBackup','clusterMaintenance','clusterSpace','clusterRewrite','clusterReplica'])$(id).oninput=updateClusterApply;
$('clusterReviewExecution').onclick=()=>guard(async()=>{
 const p=clusterReadReview;updateClusterApply();if(!p||$('clusterReviewExecution').disabled)return;
 const logical=p.action==='CreateLogicalKey',body=logical?{catalogId:p.catalogId,restoredBackup:$('clusterRestore').value}:{catalogId:p.catalogId,action:p.action,restoredBackup:$('clusterRestore').value};clearClusterReview();busy=true;updateButtons();try{await api('ddl/postgresql-cluster/'+(logical?'review-key-execution':'review-execution'),body);}finally{delete body.restoredBackup;}await poll();
});
$('clusterApply').onclick=()=>guard(async()=>{
 const r=clusterExecutionReview;updateClusterApply();if(!r||$('clusterApply').disabled)return;
 const logical=r.preview.action==='CreateLogicalKey',base={revisionId:r.revisionId,reviewSha256:r.preview.reviewSha256,confirmation:$('clusterConfirmation').value,reviewed:true,backupConfirmed:true,maintenanceConfirmed:true,writer:$('clusterWriter').value};const body=logical?{...base,replicaIdentityAcknowledged:$('clusterReplica').checked}:{...base,action:r.preview.action,spaceConfirmed:$('clusterSpace').checked,physicalRewriteConfirmed:$('clusterRewrite').checked};
 busy=true;applyPending=true;applyUncertain=false;invalidateLocal();$('results').hidden=$('review').hidden=true;selectionSummary();updateButtons();showApplyResult('pending','Pedido de operação nativa CLUSTER em curso.');
 try{await api('ddl/postgresql-cluster/'+(logical?'apply-key':'apply'),body);}catch(e){clearComparison();if(!token){applyPending=false;showApplyResult('unknown','Sessão perdida durante CLUSTER. Verifica manualmente o destino antes de repetir.');}else{busy=false;applyUncertain=true;showApplyResult('unknown','Não foi possível confirmar o pedido CLUSTER. Consulta o estado sem reenviar.');}return;}finally{delete body.writer;}await poll();
});
async function refreshClusterCapability(){
 clusterCapability=null;$('clusterAvailability').hidden=true;
 if(configuredEngine!=='PostgreSql'||mode!=='ddl')return;
 try{clusterCapability=await json('ddl/postgresql-cluster/capability');}catch(e){if(!token)throw e;return;}
 const note=$('clusterAvailability');note.hidden=false;
 note.textContent=clusterCapability.canPreview?'CLUSTER PostgreSQL: guardar preferência ou rever reorganização física pontual; a ordem não é mantida por futuras escritas.':'CLUSTER PostgreSQL: guardar preferência e reorganizar uma vez são operações distintas. A revisão ainda não está disponível; não existe ordem física mantida por futuras escritas.';
}
function isClusterPair(r){
 if(configuredEngine!=='PostgreSql'||!clusterCapability?.canPreview||r.key.kind!=='Constraint'||r.state!=='Equal'||!r.source?.catalogSupported||!r.target?.catalogSupported)return false;
 try{const sr=JSON.parse(r.source.definition),tr=JSON.parse(r.target.definition);return (sr.type==='p'||sr.type==='u')&&sr.type===tr.type&&sr.valid===true&&tr.valid===true;}catch{return false;}
}
function isMissingClusterPair(r){
 if(configuredEngine!=='PostgreSql'||!clusterCapability?.canPreviewLogicalKey||r.key.kind!=='Constraint'||r.state!=='SourceOnly'||!r.source?.catalogSupported||r.target)return false;
 try{const sr=JSON.parse(r.source.definition);return (sr.type==='p'||sr.type==='u')&&sr.valid===true;}catch{return false;}
}
async function startClusterReview(id,action){
 const logical=action==='CreateLogicalKey';
 if(!(logical?clusterCapability?.canPreviewLogicalKey:clusterCapability?.canPreview)||busy||invalidating||applyPending||!confirmDiscard('Rever CLUSTER numa operação separada'))return;
 await pendingReset;resetSelection();busy=true;updateButtons();await api('ddl/postgresql-cluster/'+(logical?'preview-key':'preview'),logical?{catalogId:id}:{catalogId:id,action});await poll();
}
async function showClusterReview(){
 const review=await json('ddl/postgresql-cluster/preview'),{preview:p,expiresUtc,revisionId,confirmation}=review;clearClusterReview();
 if(!p||!['MarkPreference','RewriteHeapOnce','CreateLogicalKey'].includes(p.action)||!['PrimaryKey','UniqueConstraint'].includes(p.keyKind)||!Number.isFinite(Date.parse(expiresUtc))||Date.parse(expiresUtc)<=Date.now()||p.canExport||(p.canApply&&(!(p.action==='CreateLogicalKey'?clusterCapability?.canApplyLogicalKey:clusterCapability?.canApply)||!revisionId||!confirmation)))throw Error('Revisão CLUSTER não disponível neste candidato.');
 $('clusterReviewSummary').textContent=(p.action==='CreateLogicalKey'?'Criar apenas chave lógica, sem CLUSTER':p.action==='MarkPreference'?'Guardar preferência (não reorganiza a tabela)':'Reorganizar fisicamente uma vez')+' · '+(p.keyKind==='PrimaryKey'?'PRIMARY KEY':'UNIQUE')+' · '+objectLabel(p.constraint)+' · Origem: '+p.sourceRows+' linhas · Destino: '+p.targetRows+' linhas';
 $('clusterCommand').textContent=p.command;$('clusterWarnings').replaceChildren(...(p.warnings||[]).map(w=>el('li',w)));$('clusterExpiry').textContent='Expira às '+new Date(expiresUtc).toLocaleTimeString();$('clusterReview').hidden=false;
 if(p.canApply){clusterExecutionReview=review;$('clusterApplyFields').hidden=false;$('clusterSpaceLabel').hidden=!p.spaceRequired;$('clusterRewriteLabel').hidden=!p.physicalRewriteRequired;$('clusterReplicaLabel').hidden=!p.replicaIdentityRequired;$('clusterConfirmationText').textContent=confirmation;$('clusterReviewSummary').textContent+=' · Destino: '+p.targetDatabase+' · Cópia restaurada: '+p.restoredDatabase;}
 else if((p.action==='CreateLogicalKey'?clusterCapability?.canPreviewLogicalExecution:clusterCapability?.canPreviewExecution)&&p.catalogId){clusterReadReview=p;$('clusterExecutionReviewFields').hidden=false;}
 updateClusterApply();$('clusterReviewTitle').focus({preventScroll:true});$('clusterReview').scrollIntoView({block:'start'});
 clusterReviewTimer=setTimeout(()=>{clearClusterReview();info('Revisão CLUSTER expirada. Volta a comparar.',true);},Math.max(0,Date.parse(expiresUtc)-Date.now()));
}
$('clusterReviewClose').onclick=()=>guard(invalidate);
function clearSchemaGroupReview(){
 clearTimeout(schemaGroupTimer);schemaGroupTimer=null;schemaGroupReview=null;schemaGroupPendingId=schemaGroupPendingReadHash=null;$('schemaGroupReview').hidden=$('schemaGroupExecutionFields').hidden=$('schemaGroupApplyFields').hidden=$('schemaGroupOwnerReadLabel').hidden=true;
 for(const id of ['schemaGroupSummary','schemaGroupNodes','schemaGroupCommands','schemaGroupWarnings','schemaGroupExpiry','schemaGroupHashes','schemaGroupNotice','schemaGroupExecutionContext','schemaGroupConfirmationText'])$(id).replaceChildren();
 for(const id of ['schemaGroupRestore','schemaGroupOwnerRead','schemaGroupWriter','schemaGroupConfirmation'])$(id).value='';for(const id of ['schemaGroupReviewed','schemaGroupBackup','schemaGroupMaintenance','schemaGroupWhole'])$(id).checked=false;updateSchemaGroupApply();
}
async function refreshSchemaGroupCapability(){
 schemaGroupCapability=null;$('schemaGroupAvailability').hidden=true;if(mode!=='ddl')return;const epoch=planEpoch,session=token;
 try{const c=await json('ddl/ordinary-schema/capability');if(epoch!==planEpoch||session!==token||mode!=='ddl'||c?.mode!=='ordinary_schema_group'||c.canExport!==false||typeof c.canPreview!=='boolean'||typeof c.canPreviewExecution!=='boolean'||c.canApply!==c.canPreviewExecution||c.canApply&&!c.canPreview)return;schemaGroupCapability=c;}catch(e){if(!token)throw e;return;}
 const note=$('schemaGroupAvailability');note.hidden=false;note.textContent=schemaGroupCapability.canPreview?'Revisão agrupada disponível: seleciona um schema inteiro para ver objetos, dependências e comandos exatos. '+(schemaGroupCapability.canApply?'Alguns grupos podem permitir nova revisão com backup restaurado e consentimento.':'A execução agrupada ainda não está qualificada.'):'Revisão agrupada de schema ainda não qualificada para este motor; as operações existentes continuam separadas.';
}
function isSchemaGroupRow(r){return schemaGroupCapability?.canPreview===true&&r?.key?.kind==='Schema'&&!!r.source&&['SourceOnly','Equal','Different'].includes(r.state)&&typeof r.id==='string';}
async function startSchemaGroupReview(catalogId){
 if(schemaGroupCapability?.canPreview!==true||mode!=='ddl'||busy||invalidating||applyPending||!confirmDiscard('Rever o schema inteiro e suas dependências numa operação separada'))return;
 await pendingReset;resetSelection();refreshSelectionVisual();schemaGroupPendingId=catalogId;busy=true;updateButtons();
 try{await api('ddl/ordinary-schema/preview',{catalogId,wholeSchema:true});await poll();}catch(e){clearSchemaGroupReview();throw e;}
}
function validSchemaGroup(p,catalogId){
 const digest=x=>typeof x==='string'&&/^[a-f0-9]{64}$/.test(x), validKey=k=>k&&typeof k.schema==='string'&&typeof k.name==='string';
 if(!p||p.mode!=='ordinary_schema_group'||p.catalogId!==catalogId||p.engine!==configuredEngine||!validKey(p.schema)||p.schema.kind!=='Schema'||
    p.canApply!==false||p.canExport!==false||typeof p.canReviewExecution!=='boolean'||typeof p.requiresTargetOwnerRead!=='boolean'||(p.requiresTargetOwnerRead&&p.engine!=='PostgreSql')||!validKey({schema:p.source?.server,name:p.source?.database})||!validKey({schema:p.target?.server,name:p.target?.database})||
    ![p.reviewSha256,p.graphSha256,p.nativeEvidenceSha256,p.sourceFingerprint,p.targetFingerprint].every(digest)||
    !Array.isArray(p.requested)||p.requested.length!==1||p.requested[0]!==catalogId||!Array.isArray(p.addedDependencies)||!Array.isArray(p.ordered)||!p.ordered.length||p.ordered.length>4096||!Array.isArray(p.commands)||!p.commands.length||p.commands.length>4096||!Array.isArray(p.warnings)||p.warnings.some(x=>typeof x!=='string'))return false;
 const known=new Map();for(const n of p.ordered){if(!n||typeof n.id!=='string'||known.has(n.id)||!validKey(n.key)||n.key.schema!==p.schema.schema||!['Absent','Equivalent'].includes(n.state)||!digest(n.definitionSha256)||!Array.isArray(n.dependencies)||n.dependencies.some(d=>!known.has(d)))return false;known.set(n.id,n);}
 if(!known.has(catalogId)||p.addedDependencies.length!==known.size-1||new Set(p.addedDependencies).size!==p.addedDependencies.length||p.addedDependencies.some(id=>id===catalogId||!known.has(id)))return false;
 const done=new Set([...known.values()].filter(n=>n.state==='Equivalent').map(n=>n.id));let charCount=0;
 for(const [i,step] of p.commands.entries()){if(!step||step.order!==i+1||!Array.isArray(step.nodeIds)||!step.nodeIds.length||new Set(step.nodeIds).size!==step.nodeIds.length||typeof step.sql!=='string'||!step.sql.trim()||(charCount+=step.sql.length)>1048576)return false;
  const same=new Set(step.nodeIds);if(step.nodeIds.some(id=>!known.has(id)||done.has(id)||known.get(id).state!=='Absent'||known.get(id).dependencies.some(d=>!done.has(d)&&!same.has(d))))return false;step.nodeIds.forEach(id=>done.add(id));}
 return done.size===known.size;
}
function updateSchemaGroupApply(){
 const r=schemaGroupReview,locked=busy||invalidating||applyPending,fresh=Number.isFinite(Date.parse(r?.expiresUtc))&&Date.parse(r.expiresUtc)>Date.now();
 $('schemaGroupRestore').disabled=$('schemaGroupOwnerRead').disabled=locked;$('schemaGroupWriter').disabled=$('schemaGroupConfirmation').disabled=locked;
 for(const id of ['schemaGroupReviewed','schemaGroupBackup','schemaGroupMaintenance','schemaGroupWhole'])$(id).disabled=locked;
 $('schemaGroupReviewExecution').disabled=locked||!fresh||!r||r.canApply!==false||r.preview?.canReviewExecution!==true||schemaGroupCapability?.canPreviewExecution!==true||!$('schemaGroupRestore').value.trim()||(r.preview.requiresTargetOwnerRead&&!$('schemaGroupOwnerRead').value.trim());
 $('schemaGroupApply').disabled=locked||!fresh||!r||r.canApply!==true||r.preview?.canReviewExecution!==true||schemaGroupCapability?.canApply!==true||!$('schemaGroupReviewed').checked||!$('schemaGroupBackup').checked||!$('schemaGroupMaintenance').checked||!$('schemaGroupWhole').checked||!$('schemaGroupWriter').value.trim()||$('schemaGroupConfirmation').value!==r.confirmation;
}
for(const id of ['schemaGroupRestore','schemaGroupOwnerRead','schemaGroupWriter','schemaGroupConfirmation','schemaGroupReviewed','schemaGroupBackup','schemaGroupMaintenance','schemaGroupWhole'])$(id).addEventListener('input',updateSchemaGroupApply);
$('schemaGroupReviewExecution').onclick=()=>guard(async()=>{
 updateSchemaGroupApply();if($('schemaGroupReviewExecution').disabled)return;
 const p=schemaGroupReview.preview,body={catalogId:p.catalogId,readReviewSha256:p.reviewSha256,restoredBackup:$('schemaGroupRestore').value};if(p.requiresTargetOwnerRead)body.targetOwnerRead=$('schemaGroupOwnerRead').value;
 clearSchemaGroupReview();schemaGroupPendingId=p.catalogId;schemaGroupPendingReadHash=p.reviewSha256;busy=true;updateButtons();
 try{await api('ddl/ordinary-schema/review-execution',body);await poll();}catch(e){clearSchemaGroupReview();throw e;}finally{delete body.restoredBackup;delete body.targetOwnerRead;}
});
$('schemaGroupApply').onclick=()=>guard(async()=>{
 updateSchemaGroupApply();if($('schemaGroupApply').disabled)return;
 const r=schemaGroupReview,body={revisionId:r.revisionId,reviewSha256:r.preview.reviewSha256,executionReviewSha256:r.executionReviewSha256,
  confirmation:$('schemaGroupConfirmation').value,reviewed:true,backupConfirmed:true,maintenanceConfirmed:true,wholeGroupConfirmed:true,writer:$('schemaGroupWriter').value};
 busy=true;applyPending=true;applyUncertain=false;invalidateLocal();$('results').hidden=$('review').hidden=true;selectionSummary();updateButtons();showApplyResult('pending','Pedido de execução de grupo de schema ordinário em curso.');
 try{await api('ddl/ordinary-schema/apply',body);}catch(e){clearComparison();if(!token){applyPending=false;showApplyResult('unknown','Sessão perdida durante execução de schema. Verifica o destino antes de repetir.');}else{busy=false;applyUncertain=true;showApplyResult('unknown','Não foi possível confirmar o pedido de schema. Consulta o estado sem reenviar.');}return;}finally{delete body.writer;}await poll();
});
async function showSchemaGroupReview(){
 const catalogId=schemaGroupPendingId,readHash=schemaGroupPendingReadHash,epoch=planEpoch,session=token,review=await json('ddl/ordinary-schema/preview');
 if(epoch!==planEpoch||session!==token||catalogId!==schemaGroupPendingId)return;
 clearSchemaGroupReview();const p=review?.preview,expiry=Date.parse(review?.expiresUtc);
 if(!catalogId||!Number.isFinite(expiry)||expiry<=Date.now()||schemaGroupCapability?.canPreview!==true||!validSchemaGroup(p,catalogId)||
    (p.canReviewExecution&&schemaGroupCapability.canPreviewExecution!==true)||
    (readHash?(review.canApply!==true||p.canReviewExecution!==true||schemaGroupCapability.canApply!==true||p.reviewSha256!==readHash||typeof review.revisionId!=='string'||!review.revisionId||!(/^[a-f0-9]{64}$/.test(review.executionReviewSha256||''))||typeof review.confirmation!=='string'||!review.confirmation||review.targetDatabase!==p.target.database||typeof review.restoredDatabase!=='string'||!review.restoredDatabase):review.canApply!==false))throw Error('Revisão de schema inválida, incompleta ou expirada. Volta a comparar.');
 schemaGroupReview=review;const added=new Set(p.addedDependencies),labels=new Map(p.ordered.map(n=>[n.id,objectLabel(n.key)]));const absent=p.ordered.filter(n=>n.state==='Absent').length;
 $('schemaGroupSummary').textContent=objectLabel(p.schema)+' · Origem: '+endpoint(p.source)+' · Destino: '+endpoint(p.target)+' · '+absent+' objetos em falta · '+(p.ordered.length-absent)+' equivalentes · '+p.commands.length+' comandos agrupados';
 $('schemaGroupNodes').replaceChildren(...p.ordered.map(n=>el('li',labels.get(n.id)+' · '+(n.state==='Equivalent'?'Equivalente — não executar':'Em falta — criar')+(added.has(n.id)?' · DEPENDÊNCIA DO GRUPO':' · SELEÇÃO')+(n.dependencies.length?' · Depende de: '+n.dependencies.map(id=>labels.get(id)).join(', '):''))));
 $('schemaGroupCommands').replaceChildren(...p.commands.map(step=>{const li=el('li');li.append(el('p',step.nodeIds.map(id=>labels.get(id)).join(', ')),el('pre',step.sql));return li;}));
 $('schemaGroupWarnings').replaceChildren(...(p.warnings.length?p.warnings:['Sem aviso adicional; confirmar sempre as limitações do catálogo.']).map(x=>el('li',x)));
 $('schemaGroupHashes').textContent='Revisão: '+p.reviewSha256+'\nGrafo: '+p.graphSha256+'\nEvidência nativa: '+p.nativeEvidenceSha256+'\nOrigem: '+p.sourceFingerprint+'\nDestino: '+p.targetFingerprint;
 $('schemaGroupNotice').textContent=review.canApply?'Esta revisão de execução é de uso único; o grupo só pode aplicar-se com todas as confirmações e a credencial legítima. Um resultado desconhecido não permite repetir a escrita.':'Revisão de leitura independente. Objetos equivalentes não são recriados; esta revisão não autoriza Apply ou exportação executável.';
 if(review.canApply){$('schemaGroupApplyFields').hidden=false;$('schemaGroupConfirmationText').textContent=review.confirmation;$('schemaGroupExecutionContext').textContent='Destino: '+review.targetDatabase+' · Cópia restaurada: '+review.restoredDatabase;$('schemaGroupHashes').textContent+='\nRevisão de execução: '+review.executionReviewSha256;}
 else { $('schemaGroupExecutionFields').hidden=p.canReviewExecution!==true||schemaGroupCapability?.canPreviewExecution!==true; $('schemaGroupOwnerReadLabel').hidden=!p.requiresTargetOwnerRead; $('schemaGroupRestoreLabel').textContent=p.requiresTargetOwnerRead?'Cópia restaurada independente (leitura com o owner)':'Cópia restaurada independente (ligação de leitura)'; }
 updateSchemaGroupApply();$('schemaGroupExpiry').textContent='Expira às '+new Date(expiry).toLocaleTimeString();$('schemaGroupReview').hidden=false;$('schemaGroupTitle').focus({preventScroll:true});$('schemaGroupReview').scrollIntoView({block:'start'});
 schemaGroupTimer=setTimeout(()=>{clearSchemaGroupReview();info('Revisão de schema expirada. Volta a comparar.',true);},Math.max(0,expiry-Date.now()));
}
$('schemaGroupClose').onclick=()=>guard(invalidate);
function ddlRow(item){
 const r=item.row,k=r.key,label=(kinds[k.kind]||k.kind)+' · '+[k.schema,k.parent,k.name].filter(x=>x!=null).join('.');
 const n=el('article',null,'row ddl-row'),h=el('div',null,'rowhead');
 h.append(el('span',states[r.state]||r.state,'state '+r.state),el('strong',label));n.append(h);
 const pair=el('div',null,'pair'),left=definition(r.source,k),right=definition(r.target,k),changed=r.state==='Different';
 const sourceCell=side(left,!r.source,changed),targetCell=side(right,!r.target,changed);sourceCell.dataset.side='Origem';targetCell.dataset.side='Destino';sourceCell.setAttribute('aria-label','Origem: '+left);targetCell.setAttribute('aria-label','Destino: '+right);pair.append(sourceCell,targetCell);n.append(pair);
 const action=el('div',null,'ddl-action');const granularity=item.detail?.selectionGranularity||'';
 const candidateId=r.differenceId||r.id;if(item.canChooseHistoricalDefaultFill===true){withValuesIds.add(candidateId);if(item.historicalDefaultFillWebQualified===true)withValuesQualifiedIds.add(candidateId);else withValuesQualifiedIds.delete(candidateId);}else{withValuesIds.delete(candidateId);withValuesQualifiedIds.delete(candidateId);}
 if(item.canChooseHistoricalDefaultPreserve===true){preserveHistoryIds.add(candidateId);if(item.historicalDefaultPreserveWebQualified===true)preserveQualifiedIds.add(candidateId);else preserveQualifiedIds.delete(candidateId);if(!r.selectable)preserveOnlyIds.add(candidateId);else preserveOnlyIds.delete(candidateId);}else{preserveHistoryIds.delete(candidateId);preserveQualifiedIds.delete(candidateId);preserveOnlyIds.delete(candidateId);}

 if(r.selectable||item.canChooseHistoricalDefaultPreserve===true){
  const c=checkbox(r.differenceId||r.id,'Selecionar '+label,true);c.querySelector('span').textContent='Selecionar';action.append(c);
  const manual=granularity.includes('export only')||granularity==='Native DacFx atomic object group';
  const reorder=['SQL Server ordinal rebuild review (non-executable)','PostgreSQL ordinal rebuild review (non-executable)'].includes(granularity);
  if(reorder){reorderIds.add(r.differenceId||r.id);c.querySelector('span').textContent='Rever reconstrução';}else reorderIds.delete(r.differenceId||r.id);
  const badge=el('span',!r.selectable&&item.canChooseHistoricalDefaultPreserve===true?(item.historicalDefaultPreserveWebQualified===true?'Revisão explícita · preservar NULL':'Só revisão explícita · preservar NULL'):(granularity.startsWith('pg17-fill-int4-v1:')||granularity.startsWith('sql16-fill-int-v1:'))?'Preencher NULL com DEFAULT e impor NOT NULL':reorder?'Só revisão · não executável':manual?'Só exportação':'Selecionável · rever no plano','availability '+(manual||reorder?'export':'pending'));badge.title=reorder?'Reordenação de colunas com reconstrução; apenas pré-visualização, sem aplicação.':manual?'Este tipo de alteração está limitado à exportação.':'A elegibilidade para aplicação é avaliada pelo servidor no plano revisto.';action.append(badge);
  if(item.canChooseHistoricalDefaultFill===true){const qualified=item.historicalDefaultFillWebQualified===true;const alternate=el('span',qualified?'WITH VALUES · revisão própria':'WITH VALUES · só revisão explícita','availability '+(qualified?'pending':'export'));alternate.title='A intenção alternativa não é a adição nullable normal; a elegibilidade é validada pelo servidor na revisão própria.';action.append(alternate);}
 }else if(r.state==='Equal')action.append(el('span','Sem alteração','availability'));
 else{action.append(el('span','Bloqueado','availability blocked'));const why=el('span',blockedReason(r.unsupportedReason),'muted');why.title=r.unsupportedReason||'';action.append(why);}
 if((configuredEngine==='PostgreSql'||configuredEngine==='SqlServer')&&changed&&k.kind==='Column'&&r.differenceId&&(!r.selectable||granularity.startsWith('pg17-fill-int4-v1:')||granularity.startsWith('sql16-fill-int-v1:'))){
  let src,dst;
  try{src=JSON.parse(r.source.definition);dst=JSON.parse(r.target.definition);}catch{/* Missing metadata keeps the estimate unavailable. */}
  if((configuredEngine==='PostgreSql'&&src?.type==='integer'&&src.notNull===true&&dst?.notNull===false&&src.default!=null&&src.default===dst.default)||
     (configuredEngine==='SqlServer'&&src?.typeName==='int'&&src.is_nullable===false&&dst?.is_nullable===true&&src.defaultDefinition!=null&&src.defaultDefinition===dst.defaultDefinition)){
   const estimate=el('button','Estimar preenchimento de NULL (só leitura)');
   estimate.title='Voltar a comparar e contar linhas visíveis e NULL no destino. Limite de 10 000 linhas.';
   estimate.onclick=()=>guard(()=>start('ddl',{},null,r.differenceId));
   action.append(estimate);
  }
 }
 if(isSchemaGroupRow(r)){const b=el('button','Rever schema completo e dependências');b.title='Grupo de operações ordinárias, em ordem explícita, sem aplicação automática nesta revisão.';b.onclick=()=>guard(()=>startSchemaGroupReview(r.id));action.append(b);}
 if(isMissingClusterPair(r)){const b=el('button','Rever criação de chave lógica (sem CLUSTER)');b.onclick=()=>guard(()=>startClusterReview(r.id,'CreateLogicalKey'));action.append(b);}
 if(isClusterPair(r)){for(const [a,label] of [['MarkPreference','Rever preferência CLUSTER'],['RewriteHeapOnce','Rever reorganização pontual']]){const b=el('button',label);b.onclick=()=>guard(()=>startClusterReview(r.id,a));action.append(b);}}
 if(k.kind==='Table'&&r.source&&r.target){const b=el('button','Comparar dados desta tabela');b.onclick=()=>guard(()=>start('data',{schema:k.schema,table:k.name,key:[],allowLockingRead:$('locking').checked,maxSpoolMiB:Number($('quota').value)},()=>{$('schema').value=k.schema;$('table').value=k.name;$('key').value='';}));action.append(b);}
 n.append(action);
 if(changed&&left===right&&r.source&&r.target)n.append(el('p','O resumo coincide; existem diferenças nas definições completas.', 'ddl-detail-note muted'));
 const detail=el('button','Detalhes','ddl-detail-button');detail.setAttribute('aria-label','Inspecionar '+label);detail.onclick=()=>showDdlDetail(item,detail);action.append(detail);return n;
}
function objectLabel(key){return (kinds[key.kind]||key.kind)+' · '+[key.schema,key.parent,key.name].filter(x=>x!=null).join('.');}
function closeDetail(restore=true){
 const trigger=detailTrigger;currentDetail=null;detailTrigger=null;$('detailPanel').hidden=true;$('detailBody').replaceChildren();
 for(const a of $('rows').querySelectorAll('.inspecting'))a.classList.remove('inspecting');
 if(restore&&trigger?.isConnected)trigger.focus({preventScroll:true});
}
function openDetail(detail,trigger){
 currentDetail=detail;detailTrigger=trigger;detailTab='diff';$('detailPanel').hidden=false;
 for(const a of $('rows').querySelectorAll('.inspecting'))a.classList.remove('inspecting');
 trigger?.closest('article,tr,td')?.classList.add('inspecting');
 renderDetail();$('detailPanel').scrollIntoView({block:'start'});$('detailTitle').focus({preventScroll:true});
}
function showDdlDetail(item,trigger){openDetail({kind:'ddl',item},trigger);}
function showCellDetail(row,column,index,trigger){openDetail({kind:'cell',row,column,index},trigger);}
function showKeyDetail(row,trigger){openDetail({kind:'key',row},trigger);}
function detailSection(title,body){const x=el('section',null,'detail-section');x.append(el('h4',title),body);return x;}
function detailList(ids,empty){const ul=el('ul',null,'technical-list');if(!ids.length)ul.append(el('li',empty));for(const id of ids)ul.append(el('li',knownObjects.has(id)?knownObjects.get(id)+' · '+id:id+' · nome não resolvido no catálogo carregado'));return ul;}
function addFullText(parent,label,value,kind){
 const box=el('div',null,'detail-value');box.append(el('small',label));
 if(value===null){box.append(el('pre',kind==='missing'?'Ausente':'NULL'));parent.append(box);return;}
 if(value===''){box.append(el('pre',kind==='binary'?'Base64 vazia · 0 bytes':'"" (vazio)'));parent.append(box);return;}
 const pre=el('pre',value.length>4096?value.slice(0,4096)+'…':value);pre.tabIndex=0;box.append(pre);
 if(value.length>4096){const b=el('button','Mostrar valor integral ('+value.length+' caracteres)');b.onclick=()=>{pre.textContent=value;b.remove();pre.focus();};box.append(b);}
 parent.append(box);
}
function renderDetail(){
 if(!currentDetail)return;
 const panel=$('detailBody'),d=currentDetail;panel.replaceChildren();panel.scrollTop=0;
 const isDdl=d.kind==='ddl';$('detailDeps').hidden=$('detailRisks').hidden=!isDdl;$('detailDiff').textContent=isDdl?'Diferenças':'Valores';$('detailEyebrow').textContent=isDdl?'INSPEÇÃO DO CATÁLOGO':'INSPEÇÃO DOS DADOS';
 for(const b of $('detailTabs').querySelectorAll('button'))b.setAttribute('aria-pressed',String(b.dataset.detailTab===detailTab));
 if(isDdl){
  const item=d.item,r=item.row;$('detailTitle').textContent=objectLabel(r.key);$('detailState').textContent=states[r.state]+(r.selectable?' · selecionar/rever no plano':r.unsupportedReason?' · '+blockedReason(r.unsupportedReason):'');
  if(detailTab==='diff'){
   const a=presentation.formatDefinition(r.source),b=presentation.formatDefinition(r.target),delta=presentation.alignDefinitions(a.text,b.text);
   panel.append(el('p','Comparação visual do texto de catálogo recebido. + Só origem; − Só destino; linhas neutras coincidem no texto, não certificam igualdade do objeto. Não é SQL a executar.','muted'));
   if(delta.limited)panel.append(el('p','Definição extensa: alinhamento automático limitado. A vista posicional não infere equivalências; consulta Diagnóstico JSON para os dados completos.','warning'));
   if(!delta.rows.length)panel.append(el('p','Sem texto de catálogo disponível.','muted'));
   const grid=el('div',null,'diff-grid'),head=el('div',null,'diff-head');head.append(el('div','ORIGEM · '+a.kind),el('div','DESTINO · '+b.kind));grid.append(head);
   for(const line of delta.rows){
    const row=el('div',null,'diff-pair');
    for(const [which,val] of [['source',line.left],['target',line.right]]){
     const side=el('div',null,'diff-line '+(line.mark==='changed'&&val?(which==='source'?'added':'removed'):line.mark==='uncertain'?'uncertain':'')+(!val?' no-line':''));
     side.append(el('span',val?val.number:'','line-number'),el('span',val&&line.mark==='changed'?(which==='source'?'+':'−'):'','line-sign'),el('code',val?(val.text.length>4000?val.text.slice(0,4000)+'… [linha abreviada]':val.text):''));
     row.append(side);
    }grid.append(row);
   }
   panel.append(grid);
   if(r.source?.changeSql||r.target?.changeSql){const raw=el('details');raw.append(el('summary','SQL de alteração fornecido pelo motor (diagnóstico, não é o plano a executar)'));const pair=el('div',null,'detail-value-pair');addFullText(pair,'Origem',r.source?.changeSql??null,r.source?.changeSql==null?'missing':'value');addFullText(pair,'Destino',r.target?.changeSql??null,r.target?.changeSql==null?'missing':'value');raw.append(pair);panel.append(raw);}
  }else if(detailTab==='deps'){
   panel.append(el('p','Dependências e relações reportadas pelo servidor. Esta lista não seleciona nem fecha dependências automaticamente.','muted'),detailSection('Dependências',detailList(r.dependencies||[],'Nenhuma dependência reportada. Isto não certifica ausência.')),detailSection('Diferenças relacionadas',detailList(r.relatedDifferenceIds||[],'Nenhuma diferença relacionada reportada.')));
  }else if(detailTab==='risks'){
   const list=el('ul',null,'technical-list');for(const risk of r.risks||[])list.append(el('li',risk));if(!(r.risks||[]).length)list.append(el('li','Nenhum risco reportado nesta linha; não significa autorização ou segurança universal.'));
   panel.append(detailSection('Riscos reportados',list),el('p',item.detail?.selectionGranularity||'Sem granularidade de seleção adicional reportada.','muted'));if(r.unsupportedReason)panel.append(el('p','Motivo técnico: '+r.unsupportedReason,'warning'));
  }else renderDiagnostic(panel,{source:r.source,target:r.target,difference:item.detail,related:r.relatedDifferenceIds,dependencies:r.dependencies,risks:r.risks});
 }else{
  const r=d.row,key=displayKey(r);$('detailTitle').textContent=d.kind==='key'?'Chave '+key:d.column.name+' · Chave '+key;$('detailState').textContent=states[r.state]+' · valores canónicos fornecidos pelo motor';
  const entries=d.kind==='key'?(statusData?.data?.key||[]).map((name,i)=>({name,source:r.source?.key[i],target:r.target?.key[i]})):[{name:d.column.name,source:r.source?.cells[d.index],target:r.target?.cells[d.index]}];
  if(detailTab==='json')renderDiagnostic(panel,{rowId:r.id,key:statusData?.data?.key,state:r.state,values:entries,change:d.kind==='cell'?r.changes.find(c=>c.column===d.column.name):undefined});
  else for(const entry of entries){
   const wrap=el('div',null,'detail-value-pair');
   for(const [side,val] of [['Origem',entry.source],['Destino',entry.target]]){const v=presentation.cellPresentation(val);addFullText(wrap,side+' · '+entry.name+(v.kind==='binary'?' · '+v.label+' (base64)':''),v.kind==='missing'||v.kind==='null'?null:v.full,v.kind);}
   panel.append(wrap);
  }
 }
}
function renderDiagnostic(panel,value){
 panel.append(el('p','Resposta de diagnóstico completa, sem transformar o plano SQL.','muted'));
 const b=el('button','Mostrar JSON integral'),pre=el('pre');pre.hidden=true;pre.tabIndex=0;b.onclick=()=>{pre.textContent=JSON.stringify(value,null,2);pre.hidden=false;b.remove();pre.focus();};panel.append(b,pre);
}
function displayKey(r){
 const key=(r.source||r.target)?.key||[];
 return key.map(c=>{const p=presentation.cellPresentation(c,48);return c?.kind==='Binary'&&c.value!==null?p.label+' · '+c.value.slice(0,32)+(c.value.length>32?'…':''):p.label;}).join(' / ');
}
function renderDataGrid(page){
 const manifest=statusData?.data,shape=manifest?.source;
 if(!shape||manifest.reportOnly)return;
 const scroll=document.querySelector('.comparison-scroll'),scrollLeft=scroll.scrollLeft,scrollTop=scroll.scrollTop;
 const cols=presentation.visibleColumns(page.rows,shape.columns,$('onlyChangedColumns').checked),table=el('table',null,'data-grid');
 table.setAttribute('aria-label','Grelha comparativa de dados alinhados por chave');table.setAttribute('role','table');
 const thead=el('thead'),header=el('tr'),keyHead=el('th',null,'grid-key grid-key-head');keyHead.scope='col';keyHead.append(el('strong','Chave'),el('small',(manifest.key||[]).join(' / ')||'Chave validada'));header.append(keyHead);
 for(const {column} of cols){const h=el('th',null,'grid-column-head');h.scope='col';h.append(el('strong',column.name),el('small',column.nativeType));const labels=el('div',null,'grid-pair-labels');labels.append(el('span','Origem'),el('span','Destino'));h.append(labels);header.append(h);}
 thead.setAttribute('role','rowgroup');header.setAttribute('role','row');for(const h of header.children)h.setAttribute('role','columnheader');thead.append(header);table.append(thead);
 const tbody=el('tbody');tbody.setAttribute('role','rowgroup');
 for(const r of page.rows){
  const key=displayKey(r),tr=el('tr',null,'row data-grid-row');tr.dataset.rowId=r.id;tr.setAttribute('role','row');
  const keyCell=el('th',null,'grid-key rowhead');keyCell.scope='row';keyCell.setAttribute('role','rowheader');keyCell.append(el('span',states[r.state]||r.state,'state '+r.state),el('strong','Chave '+key));
  const cb=checkbox(r.id,'Selecionar linha '+key,r.rowSelectable,r.changes.map(c=>c.id));cb.querySelector('span').textContent='Linha';keyCell.append(cb);
  if(r.unsupportedReason)keyCell.append(el('span',r.unsupportedReason,'muted'));
  if((r.source||r.target)?.key?.some(c=>presentation.cellPresentation(c,48).long)){const kb=el('button','Ver chave','small-action');kb.onclick=()=>showKeyDetail(r,kb);keyCell.append(kb);}
  tr.append(keyCell);const changedMap=new Map(r.changes.map(c=>[c.column,c]));
  for(const {column,index} of cols){
   const change=changedMap.get(column.name),state=!r.source?'target-only':!r.target?'source-only':r.state==='Indeterminate'?'unknown':change?'different':'equal';
   const cell=el('td',null,'grid-cell '+state);cell.dataset.column=column.name;cell.setAttribute('role','cell');cell.dataset.cellState=state;
   const values=el('div',null,'grid-values');
   let expandable=false;
   for(const [which,val] of [['Origem',r.source?.cells[index]],['Destino',r.target?.cells[index]]]){
    const v=presentation.cellPresentation(val),x=el('div',v.label,'grid-value '+v.kind);x.setAttribute('aria-label',which+' '+column.name+': '+v.label);x.dataset.side=which;values.append(x);if(v.long||v.kind==='value'&&v.full.length>36)expandable=true;
   }
   cell.append(values);const actions=el('div',null,'grid-cell-actions');
   const stateText={equal:'Igual',different:'Diferente','source-only':'Só origem','target-only':'Só destino',unknown:'Indeterminado'}[state];
   actions.append(el('span',stateText,'cell-state'));
   if(change){const input=checkbox(change.id,'Selecionar célula '+key+' / '+column.name,change.selectable,[r.id]);input.querySelector('span').textContent='Célula';actions.append(input);if(!change.selectable&&change.unsupportedReason)actions.append(el('span','Bloqueada · '+change.unsupportedReason,'cell-blocked'));}
   if(expandable){const detail=el('button','Ver','small-action');detail.setAttribute('aria-label','Ver valor integral '+key+' / '+column.name);detail.onclick=()=>showCellDetail(r,column,index,detail);actions.append(detail);}
   cell.append(actions);tr.append(cell);
  }
  tbody.append(tr);
 }
 table.append(tbody);$('rows').replaceChildren(table);
 const hint=$('onlyChangedColumns').checked?cols.length+' de '+shape.columns.length+' colunas nesta página (linhas exclusivas/indeterminadas mostram todas).':shape.columns.length+' colunas · valores alinhados por chave. Em ecrãs pequenos, origem e destino aparecem empilhados.';
 $('dataGridHint').textContent=hint;
 if(!page.rows.length)$('rows').append(el('p','Nenhuma linha corresponde ao filtro.','empty-state'));
 else if(!cols.length)$('rows').append(el('p','Nenhuma coluna diferente nesta página. Desativa a opção para consultar os valores.','empty-state'));
 scroll.scrollLeft=scrollLeft;scroll.scrollTop=scrollTop;refreshSelectionVisual();updateButtons();
}
function clearCatalog(){catalogEpoch++;catalogLoading=false;catalogAvailable=false;catalogOffset=0;catalogTotal=null;catalogTables.clear();knownObjects.clear();renderCatalogPicker();}
function observeCatalog(items){
 for(const item of items){const r=item.row,k=r.key;if(knownObjects.size<4000){knownObjects.set(r.id,objectLabel(k));if(r.differenceId)knownObjects.set(r.differenceId,objectLabel(k));}if(k.kind==='Table'&&r.source&&r.target)catalogTables.set(JSON.stringify([k.schema,k.name]),{schema:k.schema,table:k.name});}
 renderCatalogPicker();
}
function syncCatalogSelection(){const id=JSON.stringify([$('schema').value,$('table').value]);$('catalogTable').value=catalogTables.has(id)?id:'';}
function renderCatalogPicker(){
 const picker=$('catalogPicker');picker.hidden=uiMode!=='data'||!catalogAvailable;
 const sel=$('catalogTable');
 sel.replaceChildren(el('option','Indicar manualmente'));sel.firstChild.value='';
 const entries=[...catalogTables.entries()].sort((a,b)=>a[1].schema.localeCompare(b[1].schema)||a[1].table.localeCompare(b[1].table));
 for(const [id,t] of entries){const option=el('option',t.schema+'.'+t.table);option.value=id;sel.append(option);}
 syncCatalogSelection();
 $('catalogHint').textContent=catalogTables.size+' tabelas presentes nos dois lados · '+(catalogTotal===null?'catálogo parcial disponível':catalogOffset+' de '+catalogTotal+' objetos tabela consultados');
 $('catalogMore').textContent=catalogOffset===0?'Carregar tabelas DDL':'Carregar mais tabelas';$('catalogMore').disabled=busy||invalidating||catalogLoading||!catalogAvailable||(catalogTotal!==null&&catalogOffset>=catalogTotal);
}
async function loadCatalogMore(){
 if(!catalogAvailable||catalogLoading)return;
 const at=catalogOffset,epoch=catalogEpoch,session=token;catalogLoading=true;renderCatalogPicker();
 try{const response=await json('ddl/page?filter=All&offset='+at+'&limit=100&search=&objectKind=Table');
  if(!catalogAvailable||catalogEpoch!==epoch||token!==session||catalogOffset!==at)return;
  catalogTotal=response.total;catalogOffset+=response.rows.length;observeCatalog(response.rows);
 }catch(e){if(token===session&&catalogEpoch===epoch&&token){clearCatalog();info('Catálogo DDL indisponível. Compara a estrutura novamente ou indica a tabela manualmente.',true);}}
 finally{if(catalogEpoch===epoch&&token===session){catalogLoading=false;renderCatalogPicker();}}
}
$('catalogMore').onclick=()=>guard(loadCatalogMore);
$('catalogTable').onchange=()=>{const t=catalogTables.get($('catalogTable').value);if(!t)return;$('schema').value=t.schema;$('table').value=t.table;$('key').value='';tableDirty();syncCatalogSelection();};
$('detailClose').onclick=()=>closeDetail();$('detailHeight').oninput=()=>{$('detailBody').style.setProperty('--detail-height',Number($('detailHeight').value)+'px');};
for(const b of $('detailTabs').querySelectorAll('button'))b.onclick=()=>{detailTab=b.dataset.detailTab;renderDetail();};
$('onlyChangedColumns').onchange=()=>{if(dataGridPage){closeDetail(false);document.querySelector('.comparison-scroll').scrollLeft=0;renderDataGrid(dataGridPage);}};
async function loadPage(){
 if(!statusData)return;const rev=++revision;const limit=Number($('limit').value);let result;
 pageLoading=true;updateButtons();
 try{
 if(mode==='ddl'){
  result=await json(`ddl/page?filter=${filter}&offset=${offset}&limit=${limit}&search=${encodeURIComponent($('search').value)}&objectKind=${encodeURIComponent($('objectKind').value)}`);if(rev!==revision)return;
  closeDetail(false);dataGridPage=null;observeCatalog(result.rows);visibleIds=new Set(result.rows.map(x=>x.row.differenceId||x.row.id));$('rows').replaceChildren(...result.rows.map(ddlRow));if(!result.rows.length)$('rows').append(el('p','Nenhum objeto corresponde ao filtro.','empty-state'));$('page').textContent=`${Math.min(offset+1,result.total)}–${Math.min(offset+result.rows.length,result.total)} de ${result.total}`;nextCursor=offset+limit<result.total?offset+limit:null;pageCanPrev=offset>0;
 }else{
  if(statusData.data.reportOnly){dataGridPage=null;closeDetail(false);visibleIds.clear();selectionSummary();$('rows').replaceChildren(el('p','Apenas relatório: '+statusData.data.reportOnlyReason,'empty-state'));$('page').textContent='Sem linhas selecionáveis';pageCanPrev=pageCanNext=false;updateButtons();return;}
  result=await json(`data/page?filter=${filter}&after=${cursor}&limit=${limit}`);if(rev!==revision)return;
  closeDetail(false);dataGridPage=result;visibleIds=new Set(result.rows.flatMap(r=>[r.id,...r.changes.map(c=>c.id)]));renderDataGrid(result);$('page').textContent=`Página ${previous.length+1} · ${result.rows.length} linhas`;nextCursor=result.nextAfter;pageCanPrev=previous.length>0;
 }
 pageCanNext=nextCursor!==null;selectionSummary();
 }catch(e){if(rev===revision)throw e;}
 finally{if(rev===revision){pageLoading=false;updateButtons();}}
}
function showPagePlaceholder(message,label){
 closeDetail(false);dataGridPage=null;visibleIds.clear();$('dataGridHint').textContent='';
 $('rows').replaceChildren(el('p',message,'empty-state'));$('page').textContent=label;selectionSummary();
}
async function reloadFilteredPage(){
 if(!statusData)return;
 resetPage();const rev=revision+1;
 // The previous result does not belong to the new filter. Keep selected IDs
 // and any reviewed plan, but never present the old rows as matching it.
 showPagePlaceholder('A carregar resultados…','A carregar…');
 try{await loadPage();}catch(e){if(revision===rev){showPagePlaceholder('Não foi possível carregar os resultados. Volta a escolher o filtro ou altera a pesquisa para tentar novamente.','Resultados indisponíveis');if(!busy&&!applyPending)info(e.message,true,!!e.remote);updateButtons();}}
}
async function navigatePage(forward){
 if(!statusData||pageLoading||busy||invalidating||applyPending||!(forward?pageCanNext:pageCanPrev))return;
 const snapshot={offset,cursor,previous:[...previous]},rev=revision+1;
 document.querySelector('.comparison-scroll').scrollTop=0;
 if(mode==='ddl')offset=forward?nextCursor:Math.max(0,offset-Number($('limit').value));
 else if(forward){previous.push(cursor);cursor=nextCursor;}else cursor=previous.pop()??0;
 // Do not rewind a newer filter/comparison or reset operation state on a read error.
 try{await loadPage();}catch(e){if(revision===rev){({offset,cursor,previous}=snapshot);if(!busy&&!applyPending)info(e.message,true,!!e.remote);updateButtons();}}
}
function showApplyResult(state,message,code='',changes=null){
 const names={pending:'⏳ Aplicação em curso',committed:'✓ Commit confirmado',rolled_back:'↶ Rollback confirmado',rejected:'⛔ Aplicação rejeitada',cancelled:'⛔ Cancelamento confirmado',unknown:'⚠ Resultado desconhecido'};
 const stale=state==='rejected'&&/stale|changed|fingerprint/i.test(code);
 $('applyResult').hidden=false;$('applyState').className='plan-badge '+state;$('applyState').textContent=stale?'⛔ Comparação desatualizada':names[state]||names.unknown;
 const resultText=code==='trial_preparation_verified'?'Preparação validada e revertida; original preservado. A reconstrução não está autorizada.':safetyTranslation(message,code)||statusTranslations[message]||(!code?message||'Sem confirmação de resultado.':state==='committed'?'Transação confirmada.':state==='rolled_back'?'Transação revertida.':state==='unknown'?'Não foi possível confirmar o resultado.':stale?'Os dados ou a estrutura mudaram desde a comparação.':'O servidor recusou a aplicação.');
 $('applyMessage').textContent=resultText+(code?' ('+code+')':'')+(changes!==null?' · Alterações: '+changes:'');
 $('applyOriginal').textContent=message&&message!==resultText?message+(code?' ('+code+')':''):'';$('applyTechnical').hidden=!$('applyOriginal').textContent;$('applyTechnical').open=false;
 $('applyGuidance').textContent=state==='pending'?'Aguarda o resultado. Cancelar é apenas um pedido; o resultado final depende da confirmação do servidor.':state==='unknown'?'Não repetir a aplicação. Consulta o estado, se disponível, e verifica manualmente a base de destino antes de iniciar outra comparação.':state==='committed'?'O commit foi confirmado pelo servidor. Compara novamente para verificar o resultado.':'Reavalia o destino e inicia uma nova comparação antes de gerar outro plano.';
 $('recompare').hidden=state==='pending';updateButtons();
}
async function poll(initial=null){
 clearTimeout(pollTimer);let s;
 try{s=initial??await json('status');}catch(e){if(applyPending&&token){busy=false;applyUncertain=true;showApplyResult('unknown','Ligação perdida após enviar a aplicação. Não foi possível confirmar o resultado.');return;}throw e;}
 statusData=s;busy=s.state==='running';updateButtons();
 if(busy){info('A processar '+({data:'dados',ddl:'estrutura',preview:'pré-visualização',apply:'aplicação'}[s.kind]||'operação')+(s.kind==='data'?' · '+s.rowsProcessed+' linhas alinhadas':'')+'…');if(s.kind==='apply'){applyUncertain=false;showApplyResult('pending','A aguardar conclusão da transação.');}pollTimer=setTimeout(()=>guard(poll),400);return;}
 info(s.message||'Pronto',s.state==='failed'||s.state==='blocked',!!s.message);if(s.kind==='ordinary-schema-preview'&&s.state!=='complete')clearSchemaGroupReview();
 if(s.kind==='apply'||applyPending){applyPending=false;applyUncertain=false;clearCatalog();closeDetail(false);dataGridPage=null;$('results').hidden=$('review').hidden=true;$('rows').replaceChildren();resetSelection();const o=s.applyOutcome;showApplyResult(o?.state||'unknown',o?.message||s.message,o?.code||'',o?.changes??null);$('applyResult').scrollIntoView({block:'start'});}
 else if(s.state==='complete'){if(s.kind==='preview'){if(s.hasPreview)await showPreview();}else if(s.kind==='postgresql-cluster-preview'){await showClusterReview();}else if(s.kind==='ordinary-schema-preview'){await showSchemaGroupReview();}else{showResults(s);if(s.kind==='ddl'){await refreshClusterCapability();await refreshSchemaGroupCapability();}await loadPage();$('resultTitle').focus({preventScroll:true});}}
 await history();
}
async function start(kind,body,beforeStart,nullFillId){if(applyPending||!confirmDiscard('Iniciar uma nova comparação'))return;await pendingReset;if(beforeStart)beforeStart();$('applyResult').hidden=true;if(kind==='ddl')clearCatalog();clearComparison();mode=kind;setUiMode(kind);dataOptionsSnapshot=readDataOptions();busy=true;updateButtons();await api(kind+'/compare'+(nullFillId?'?nullFillId='+encodeURIComponent(nullFillId):''),body||{});await poll();}
function planTab(tab){if(tab==='Commands'){commandsInspected=true;updateApply();}for(const key of ['Summary','Sql','Commands','Technical']){$('plan'+key+'Tab').setAttribute('aria-pressed',String(key===tab));$('plan'+key+'Panel').hidden=key!==tab;}}
for(const x of ['Summary','Sql','Commands','Technical'])$('plan'+x+'Tab').onclick=()=>planTab(x);
function sqlHighlight(line,container){
 const re=/(--.*$|'(?:''|[^'])*'|\b(?:CREATE|ALTER|DROP|INSERT|UPDATE|DELETE|SELECT|FROM|WHERE|JOIN|ON|AS|NULL|NOT|ADD|TABLE|VIEW|BEGIN|COMMIT|TRANSACTION|SET|VALUES|INTO|AND|OR|GO|ROLLBACK|INDEX|CONSTRAINT|PRIMARY|KEY)\b)/gi;
 let pos=0;for(const m of line.matchAll(re)){container.append(document.createTextNode(line.slice(pos,m.index)));container.append(el('span',m[0],m[0].startsWith('--')?'sql-comment':m[0].startsWith("'")?'sql-string':'sql-keyword'));pos=m.index+m[0].length;}
 container.append(document.createTextNode(line.slice(pos)));
}
function renderSql(text){const box=$('sql');box.replaceChildren();const lines=text.split('\n');if(lines.length>5000||text.length>500000){box.textContent=text;return;}const f=document.createDocumentFragment();lines.forEach((line,i)=>{const n=el('span',null,'sql-line');n.dataset.line=i+1;sqlHighlight(line,n);f.append(n);if(i<lines.length-1)f.append(el('span','\n','sql-newline'));});box.append(f);}
function searchSql(){const q=$('sqlSearch').value.toLocaleLowerCase();const rows=[...$('sql').querySelectorAll('.sql-line')];rows.forEach(x=>x.classList.remove('search-hit','current-hit'));sqlHits=q?rows.filter(x=>x.textContent.toLocaleLowerCase().includes(q)):[];sqlHit=-1;$('sqlMatches').textContent=q?(rows.length?sqlHits.length+' linhas encontradas':(planText.toLocaleLowerCase().includes(q)?'Encontrado no texto integral; usa a pesquisa do browser.':'Nenhuma ocorrência')):'';$('sqlPrevious').disabled=$('sqlNext').disabled=!sqlHits.length;if(sqlHits.length){sqlHits.forEach(x=>x.classList.add('search-hit'));moveSqlHit(1);}}
function moveSqlHit(delta){if(!sqlHits.length)return;sqlHits[sqlHit]?.classList.remove('current-hit');sqlHit=(sqlHit+delta+sqlHits.length)%sqlHits.length;const hit=sqlHits[sqlHit];hit.classList.add('current-hit');$('sqlMatches').textContent=(sqlHit+1)+' de '+sqlHits.length+' linhas';hit.scrollIntoView({block:'nearest'});}
$('sqlSearch').oninput=searchSql;$('sqlNext').onclick=()=>moveSqlHit(1);$('sqlPrevious').onclick=()=>moveSqlHit(-1);
$('copySql').onclick=()=>guard(async()=>{if(!reviewHash||!executionReview||Date.parse(executionReview.expiresUtc)<=Date.now())return;await navigator.clipboard.writeText(planText);info('SQL integral copiado.');});
$('planBack').onclick=()=>{$('review').scrollIntoView({block:'start'});$('clear').focus({preventScroll:true});};
const riskLabels={Locking:'⚠ Bloqueios',PossibleDataLoss:'⛔ Possível perda de dados',Unsupported:'⛔ Não suportado',Security:'⚠ Segurança',Dependency:'⚠ Dependências',Unknown:'⚠ Risco desconhecido'};
function renderPlan(p){
 const fillReview=p.script?.startsWith('-- Bluegate PostgreSQL NULL fill review only')===true||p.script?.startsWith('-- Bluegate SQL Server NULL fill review only')===true;
 const explicitSqlFill=p.historicalDefaultIntent==='fill_new_nullable_rows_with_default';
 const applicationOnly=fillReview||explicitSqlFill||p.script?.startsWith('-- Bluegate application-only SQL Server DEFAULT review;')===true;
 const reorderOnly=p.changes?.some(x=>['SQL Server ordinal rebuild review (non-executable)','PostgreSQL ordinal rebuild review (non-executable)'].includes(x.selectionGranularity))===true;
 $('planSqlTab').textContent=applicationOnly||reorderOnly?'SQL de revisão (não executável)':'SQL de exportação';
 $('planSqlHeading').textContent=applicationOnly||reorderOnly?'SQL de revisão — não executável autonomamente':'SQL de exportação — texto integral';
 $('planSqlDescription').textContent=reorderOnly?'A revisão não é um script executável. Os comandos apresentados são apenas para revisão; a aplicação permanece indisponível quando não qualificada.':fillReview?'A revisão contém apenas comentários. Confirma os dois comandos e o preenchimento dos NULL antes de aplicar.':explicitSqlFill?'O ficheiro contém uma instrução de bloqueio deliberada e não é um script de migração autónomo. O comando WITH VALUES revisto está em Comandos e parâmetros quando a revisão é elegível para aplicação.':applicationOnly?'O ficheiro contém uma instrução de bloqueio deliberada. Os dois comandos reais a executar em conjunto estão em Comandos e parâmetros; confirma-os antes de aplicar. O ficheiro não é um script de migração autónomo.':'Este texto é o produzido pelo servidor, sem reformatação. A exportação não executa nem aprova alterações.';
 $('copySql').textContent=applicationOnly||reorderOnly?'Copiar revisão':'Copiar SQL';$('exportSql').textContent=applicationOnly||reorderOnly?'Descarregar revisão':'Descarregar SQL';
 const requested=p.requested||p.selected||[],added=new Set(p.addedDependencies||[]),data=!!p.operations,items=p.changes||p.operations||[];
 $('planDestination').textContent=(data?'Dados · '+p.table.schema+'.'+p.table.table:'Estrutura DDL')+' · Destino: '+endpoint(p.targetEndpoint);
 $('planInfo').replaceChildren(el('p','Origem: '+endpoint(p.sourceEndpoint)),el('p',quantity(requested.length,'diferença pedida','diferenças pedidas')),el('p',quantity(items.length,'operação no plano','operações no plano')),el('p',quantity(added.size,'dependência adicional','dependências adicionais')));
 const labels=new Map(selection);const objectNames=new Map(items.filter(x=>x.id&&x.key).map(x=>[x.id,[x.key.schema,x.key.parent,x.key.name].filter(Boolean).join('.')]));const label=id=>labels.get(id)||objectNames.get(id)||id;
 const ordered=items.map((x,i)=>{const a={Add:'Criar / inserir',Change:'Modificar',Remove:'Remover'}[x.action]||x.action;const name=data?([label(x.rowId),...(x.selectedColumnIds||[]).map(label)].join(' · ')):[x.key.schema,x.key.parent,x.key.name].filter(Boolean).join('.');return (i+1)+'. '+a+' · '+name+(!data&&added.has(x.id)?' [DEPENDÊNCIA ADICIONAL]':'')+' · '+((x.risks||[]).map(r=>riskLabels[r]||r).join(', ')||'Sem risco específico indicado')+(!data&&x.dependencies?.length?' · Depende de: '+x.dependencies.map(label).join(', '):'');});
 $('planItems').textContent='PEDIDOS EXATOS ('+requested.length+')\n'+requested.map(label).join('\n')+'\n\nORDEM DO PLANO\n'+ordered.join('\n');
 const risks=[...new Set(items.flatMap(x=>x.risks||[]))];$('planRisks').replaceChildren(...(risks.length?risks.map(r=>el('span',riskLabels[r]||'⚠ '+r,'risk-tag '+(['PossibleDataLoss','Unsupported'].includes(r)?'high':''))):[el('span','Sem risco específico indicado pelo motor','plan-badge')]));
 $('planWarnings').textContent=(p.warnings||[]).map(w=>safetyTranslation(w)||w).join(' · ');$('planWarnings').hidden=!$('planWarnings').textContent;
 $('planTechnicalInfo').replaceChildren(el('p','SHA-256 SQL: '+p.scriptSha256),el('p','SHA-256 plano: '+p.planSha256),el('p','Impressões digitais: '+p.sourceFingerprint+' → '+p.targetFingerprint));
 if(p.historicalDefaultIntent==='preserve_new_nullable_rows_as_null'){
  $('planTechnicalInfo').append(el('p','Intenção explícita: preservar NULL nas colunas novas das linhas históricas, DEFAULT só em omissões futuras.'));
  if(p.historicalDefaultEffectSha256&&Number.isInteger(p.historicalDefaultRows))$('planTechnicalInfo').append(el('p','Linhas históricas revistas: '+p.historicalDefaultRows+' · efeito SHA-256: '+p.historicalDefaultEffectSha256));
 }
 if(p.historicalDefaultIntent==='fill_new_nullable_rows_with_default'){
  $('planTechnicalInfo').append(el('p','Intenção explícita: preencher a nova coluna nullable nas linhas históricas (WITH VALUES).'));
  if(p.historicalDefaultEffectSha256&&Number.isInteger(p.historicalDefaultRows))$('planTechnicalInfo').append(el('p','Linhas históricas revistas: '+p.historicalDefaultRows+' · efeito SHA-256: '+p.historicalDefaultEffectSha256));
 }

}
async function showPreview(){
 const epoch=planEpoch,session=token,p=await json('preview');if(epoch!==planEpoch||session!==token)return;
 const r=await json('review');if(epoch!==planEpoch||session!==token)return;if(r.planHash!==p.planSha256)throw Error('O plano mudou. Gera nova revisão.');
 reviewHash=p.planSha256;executionReview=r;planText=p.script;renderSql(planText);$('planJson').textContent=JSON.stringify(p,null,2);renderPlan(p);showExecution(r);planTab('Sql');$('plan').hidden=false;selectionSummary();updateButtons();$('plan').scrollIntoView({block:'start'});$('planTitle').focus({preventScroll:true});
 reviewExpiryTimer=setTimeout(()=>{if(executionReview===r){invalidateLocal();info('Revisão expirada: gera uma nova pré-visualização antes de aplicar ou exportar.',true);updateButtons();}},Math.max(0,Date.parse(r.expiresUtc)-Date.now()));
}
function clearFinal(){const box=$('reconstructionFields');if(!box)return;box.hidden=true;for(const id of ['finalWriter','finalRestored','finalConfirm'])$(id).value='';for(const id of ['finalReviewed','finalBackup','finalMaintenance','finalSpace'])$(id).checked=false;$('finalSpaceLabel').hidden=true;$('finalInstruction').textContent='';$('finalCommands').textContent='';$('replaceTable').disabled=true;}
function updateFinal(){const r=executionReview,b=$('replaceTable');if(!b)return;b.disabled=busy||invalidating||applyPending||!r?.reconstruction||r.eligible||Date.parse(r.expiresUtc)<=Date.now()||!$('finalReviewed').checked||!$('finalBackup').checked||!$('finalMaintenance').checked||(r.reconstruction.spaceRequired&&!$('finalSpace').checked)||$('finalConfirm').value!==r.reconstruction.confirmation||!$('finalWriter').value||!$('finalRestored').value;}
for(const id of ['finalReviewed','finalBackup','finalMaintenance','finalSpace','finalWriter','finalRestored','finalConfirm'])$(id).oninput=updateFinal;
$('replaceTable').onclick=()=>guard(async()=>{const r=executionReview;updateFinal();if($('replaceTable').disabled||!r?.reconstruction)return;const body={revisionId:r.revisionId,reviewHash:r.reviewHash,planHash:r.planHash,finalHash:r.reconstruction.finalHash,confirmation:$('finalConfirm').value,backupConfirmed:true,reviewed:true,maintenanceConfirmed:true,replaceConfirmed:true,spaceConfirmed:$('finalSpace').checked,writer:$('finalWriter').value,restoredBackup:$('finalRestored').value};busy=true;applyPending=true;applyUncertain=false;invalidateLocal();$('results').hidden=$('review').hidden=true;selectionSummary();updateButtons();showApplyResult('pending','Pedido de reconstrução em curso.');try{await api('reorder/replace',body);}catch(e){clearComparison();if(!token){applyPending=false;showApplyResult('unknown','Sessão perdida durante reconstrução. Verifica manualmente o destino antes de qualquer nova operação.');}else{busy=false;applyUncertain=true;showApplyResult('unknown','Não foi possível confirmar o pedido de reconstrução. Consulta o estado sem reenviar.');}return;}finally{delete body.writer;delete body.restoredBackup;}await poll();});
function clearPreparation(){clearFinal();const box=$('preparationFields');if(!box)return;box.hidden=true;for(const id of ['prepWriter','prepRestored','prepConfirm'])$(id).value='';for(const id of ['prepReviewed','prepBackup','prepMaintenance'])$(id).checked=false;$('prepInstruction').textContent='';$('prepCommands').textContent='';$('prepareTrial').disabled=true;}
function updatePreparation(){const r=executionReview,b=$('prepareTrial');if(!b)return;b.disabled=busy||invalidating||applyPending||!r?.preparation||r.eligible||Date.parse(r.expiresUtc)<=Date.now()||!$('prepReviewed').checked||!$('prepBackup').checked||!$('prepMaintenance').checked||$('prepConfirm').value!==r.preparation.confirmation||!$('prepWriter').value||!$('prepRestored').value;}
for(const id of ['prepReviewed','prepBackup','prepMaintenance','prepWriter','prepRestored','prepConfirm'])$(id).oninput=updatePreparation;
$('prepareTrial').onclick=()=>guard(async()=>{const r=executionReview;updatePreparation();if($('prepareTrial').disabled||!r?.preparation)return;const body={revisionId:r.revisionId,reviewHash:r.reviewHash,planHash:r.planHash,trialHash:r.preparation.trialHash,confirmation:$('prepConfirm').value,backupConfirmed:true,reviewed:true,maintenanceConfirmed:true,preparationConfirmed:true,writer:$('prepWriter').value,restoredBackup:$('prepRestored').value};busy=true;applyPending=true;applyUncertain=false;invalidateLocal();$('results').hidden=$('review').hidden=true;selectionSummary();updateButtons();showApplyResult('pending','Pedido de preparação em curso.');try{await api('reorder/prepare',body);}catch(e){clearComparison();if(!token){applyPending=false;showApplyResult('unknown','Sessão perdida durante preparação. Verifica manualmente o destino antes de qualquer nova operação.');}else{busy=false;applyUncertain=true;showApplyResult('unknown','Não foi possível confirmar o pedido de preparação. Consulta o estado sem reenviar.');}return;}finally{delete body.writer;delete body.restoredBackup;}await poll();});
function updateApply(){
 updatePreparation();updateFinal();const r=executionReview;const b=$('apply');if(!b)return;
 $('reviewed').disabled=!commandsInspected||!r||!r.eligible;$('commandsNotice').hidden=commandsInspected;
 // The server remains authoritative. This list only explains the existing
 // client-side button conditions; it never changes the reviewed operation.
 b.disabled=busy||invalidating||applyPending||!commandsInspected||!r||Date.parse(r.expiresUtc)<=Date.now()||!r.eligible||!$('reviewed').checked||!$('backup').checked||(r.mode==='ddl'&&!$('maintenance').checked)||(r.ddl?.existingRowsDefaultEffect&&!$('existingRowsDefaultConfirmed').checked)||(r.existingRowsEffect&&!$('existingRowsConfirmed').checked)||((r.ddl?.sqlMixedMaxSuffixPhysicalEffectRequired||r.ddl?.sqlNativeWideningRewriteRequired||r.ddl?.sqlNativeFillPhysicalEffectRequired||r.ddl?.sqlNativeNullabilityPhysicalEffectRequired)&&!$('physicalRewriteConfirmed').checked)||$('confirm').value!==r.confirmation||(r.destructive&&$('extraConfirm').value!==r.destructiveConfirmation)||!$('writer').value;
 const missing=[];
 if(busy||invalidating||applyPending)missing.push('aguardar a conclusão do pedido em curso');
 if(!r)missing.push('gerar uma revisão');
 else{
  if(Date.parse(r.expiresUtc)<=Date.now())missing.push('gerar nova revisão porque a anterior expirou');
  if(!r.eligible)missing.push('obter uma revisão elegível do servidor');
  if(!commandsInspected)missing.push('abrir Comandos e parâmetros');
  if(!$('reviewed').checked)missing.push('confirmar a leitura da revisão e dos comandos');
  if(!$('backup').checked)missing.push('confirmar o backup e o procedimento de restauro');
  if(r.mode==='ddl'&&!$('maintenance').checked)missing.push('confirmar a janela exclusiva de manutenção');
  if(r.ddl?.existingRowsDefaultEffect&&!$('existingRowsDefaultConfirmed').checked)missing.push('confirmar o efeito do DEFAULT nas linhas existentes');
  if(r.existingRowsEffect&&!$('existingRowsConfirmed').checked)missing.push('confirmar o efeito nas linhas existentes');
  if((r.ddl?.sqlMixedMaxSuffixPhysicalEffectRequired||r.ddl?.sqlNativeWideningRewriteRequired||r.ddl?.sqlNativeFillPhysicalEffectRequired||r.ddl?.sqlNativeNullabilityPhysicalEffectRequired)&&!$('physicalRewriteConfirmed').checked)missing.push((r.ddl?.sqlNativeFillPhysicalEffectRequired||r.ddl?.sqlNativeNullabilityPhysicalEffectRequired)?'confirmar a criação da unidade ROW_OVERFLOW':'confirmar a possível reescrita física do widening');
  if($('confirm').value!==r.confirmation)missing.push('escrever a confirmação indicada');
  if(r.destructive&&$('extraConfirm').value!==r.destructiveConfirmation)missing.push('escrever a confirmação destrutiva adicional');
  if(!$('writer').value)missing.push('indicar a ligação de escrita do destino');
 }
 $('applyRequirements').textContent=missing.length?'Para aplicar, falta: '+missing.join('; ')+'.':'Confirmações preenchidas. O servidor continuará a validar a operação antes de aplicar.';
}

function showExecution(r){clearPreparation();if(r.reconstruction){$('reconstructionFields').hidden=false;$('finalInstruction').textContent=r.reconstruction.confirmation;$('finalCommands').textContent=r.reconstruction.commands||'';$('finalSpaceLabel').hidden=!r.reconstruction.spaceRequired;}if(r.preparation){$('preparationFields').hidden=false;$('prepInstruction').textContent=r.preparation.confirmation;$('prepCommands').textContent=r.preparation.commands||'';}
 $('existingRowsLabel').lastChild.textContent=r.ddl?.sqlNullableWithValuesEffectSha256?
 ' Confirmo preencher exatamente as '+r.ddl.sqlNullableWithValuesHistoricalRows+' linhas históricas revistas com o DEFAULT literal na nova coluna nullable; mantenho NULL explícito futuro.':
 r.ddl?.sqlNativeFillEffectSha256?
 ' Confirmo o preenchimento de exatamente '+r.ddl.sqlNativeFillNullCount+' NULL com o DEFAULT revisto, seguido de NOT NULL.':
 r.ddl?.pgAdditionalDefaultOperation==='preserveHistoricalNull'?
 ' Confirmo manter NULL exatamente nas '+r.ddl.pgPreserveHistoryDefaultRows+' linhas históricas revistas, com DEFAULT apenas para omissões futuras.':
 r.ddl?.pgAdditionalDefaultOperation==='addMixedDefault'?
 (r.ddl.pgMixedDefaultRequiresEmpty?' Confirmo que este grupo exige destino vazio (a verificar pelo proprietário sob bloqueio), sem copiar linhas da origem.':' Confirmo a adição ordenada das colunas com DEFAULT revisto ou NULL onde não existe DEFAULT, preservando todos os valores e histórico anteriores.'):
 (r.ddl?.pgBroadDefaultEvidenceSha256||r.ddl?.pgAdditionalDefaultEvidenceSha256)?
 ' Confirmo a adição das colunas com os DEFAULT revistos em todas as linhas existentes, preservando os valores e o histórico anteriores.':
 r.ddl?.pgRequiredDefaultProductEvidenceSha256?
 ' Confirmo a adição das colunas NOT NULL com os DEFAULT revistos em todas as linhas existentes, preservando o histórico anterior.':
 r.ddl?.pgScalarWidenRewrite===true?
 ' Confirmo a reescrita física nativa da tabela, o espaço/WAL necessários e a duração do bloqueio.':
 (r.target?.engine==='PostgreSql'||planText.startsWith('-- Bluegate SQL Server NULL fill review only'))?
 ' Confirmo o preenchimento dos NULL indicados com o DEFAULT revisto e a alteração para NOT NULL.':
 ' Confirmo o efeito SQL Server acima em todas as linhas existentes do destino.';
$('existingRowsEffect').textContent=r.existingRowsEffect||'';$('existingRowsEffect').hidden=!r.existingRowsEffect;$('existingRowsLabel').hidden=!r.existingRowsEffect;$('executionReview').hidden=false;$('approvalFields').hidden=!r.eligible;$('planEligibility').className='plan-badge '+(r.eligible?'eligible':'export');$('planEligibility').textContent=r.eligible?'✓ Elegível para aplicação transacional':r.reconstruction?'⚠ Reconstrução: confirmação própria':planText.startsWith('-- Bluegate ordinal rebuild review only;')?'⚠ Apenas revisão não executável':'⚠ Apenas exportação (revisão manual)';
 $('executionInfo').replaceChildren(el('p',r.eligible?'Transação serializável; bloqueios, revalidação e rollback quando confirmado.':'Sem execução automática: '+(safetyTranslation(r.reason)||r.reason)),el('p','Válida até '+new Date(r.expiresUtc).toLocaleString('pt-PT')));
 if(r.eligible&&r.ddl?.pgBroadDefaultOperation==='setFutureDefault'){
  $('executionInfo').append(el('p','Aviso · SET DEFAULT altera apenas futuras inserções omissas. As linhas existentes e os valores históricos permanecem intactos. Revê o SQL e confirma um backup restaurável.','warning'));
 }
 if(r.eligible&&r.ddl?.pgDirectNullProductEvidenceSha256){
  const tighten=r.ddl.pgDirectNullProductTightens===true;
  $('executionInfo').append(el('p','Aviso · '+(tighten?'NULL → NOT NULL: a aplicação é recusada se existir algum NULL no destino; nenhum valor será preenchido.':'NOT NULL → NULL: a coluna passará a aceitar valores nulos; verifica a compatibilidade das aplicações.')+' O PostgreSQL exige bloqueio exclusivo e a autoridade do proprietário. Confirma um backup restaurável e revê o SQL antes de aplicar.','warning'));
 }
 if(r.eligible&&r.ddl&&['tighten','relax'].includes(r.sqlServerNullability)){
  const tighten=r.sqlServerNullability==='tighten';
  const impact=tighten
   ? 'NULL → NOT NULL. A operação é recusada se existir algum NULL. Nenhum valor será preenchido. A coluna deixará de aceitar NULL. O SQL Server exige também UPDATE na tabela.'
   : 'NOT NULL → NULL. A coluna passará a aceitar NULL. Verifica se as aplicações que leem esta coluna suportam valores nulos.';
  $('executionInfo').append(el('p','Aviso · '+impact+' A alteração exige um bloqueio exclusivo. Revê o SQL em Comandos e parâmetros antes de confirmar.','warning'),
   el('p','O Bluegate usa a ligação de escrita fornecida para o destino. O SQL Server valida os direitos de escrita. A confirmação não dispensa as verificações de integridade, metadados e preservação das permissões observadas.'));
 }
 if(r.eligible&&r.ddl?.existingDefault){$('executionInfo').append(el('p','Aplicação exclusiva pelo Bluegate: os dois comandos apresentados são enviados juntos na transação aprovada; o ficheiro SQL de revisão bloqueia a execução autónoma.'),el('p','SHA-256 dos comandos reais: '+r.ddl.existingDefault.sqlSha256));$('planTechnicalInfo').append(el('p','Revisão tipada DEFAULT: '+r.ddl.existingDefault.reviewSha256));}
 if(r.ddl?.existingRowsDefaultEffect){const e=r.ddl.existingRowsDefaultEffect;$('executionInfo').append(el('p','Efeito da coluna nova '+e.table.schema+'.'+e.table.table+'.'+e.column+': todas as linhas existentes no destino no momento da aplicação passarão a apresentar o literal '+e.literal+'. As colunas anteriores mantêm os seus valores; valores históricos da origem não são copiados. Inserções futuras que omitam a coluna ou usem DEFAULT recebem esse literal. As linhas podem mudar entre a revisão e a aplicação.','warning'));}
 if(r.ddl?.sqlNativeWideningRewriteRequired)$('executionInfo').append(el('p','O motor pode reescrever fisicamente a tabela durante o widening; reserva tempo e espaço de manutenção adequados. A operação preserva valores históricos e mantém as identidades físicas observadas; não pressupõe ausência de reescrita.','warning'));
 if(r.ddl?.sqlMixedMaxSuffixEffects){
  const d=r.ddl;
  $('executionInfo').append(el('p','Sufixo misto MAX: '+d.sqlMixedMaxSuffixHistoricalRows+' linhas históricas revistas, '+d.sqlMixedMaxSuffixRequiredCells+' células com literal obrigatório. As restantes colunas novas terão NULL nas linhas existentes.','warning'));
  for(const item of d.sqlMixedMaxSuffixEffects)$('executionInfo').append(el('p',item.column+': valor histórico '+item.historicalValueSql+'; DEFAULT futuro '+(item.futureDefaultSql??'(sem DEFAULT)')+'.'));
  $('executionInfo').append(el('p',d.sqlMixedMaxSuffixPhysicalWarning,'warning'));
  $('planTechnicalInfo').append(el('p','Revisão nativa MAX: '+d.sqlMixedMaxSuffixEvidenceSha256+' · efeito histórico SHA-256: '+d.sqlMixedMaxSuffixEffectSha256+' · efeito físico SHA-256: '+d.sqlMixedMaxSuffixPhysicalEffectSha256+' · referência: '+d.sqlMixedMaxSuffixPhysicalReferenceSha256));
 }
 if(r.ddl?.sqlMixedAdditionalSuffixEffects){
  const d=r.ddl;
  $('executionInfo').append(el('p','Sufixo nativo misto: '+d.sqlMixedAdditionalSuffixHistoricalRows+' linhas históricas revistas, '+d.sqlMixedAdditionalSuffixRequiredCells+' células com literal obrigatório. As restantes colunas novas terão NULL nas linhas existentes.','warning'));
  for(const item of d.sqlMixedAdditionalSuffixEffects)$('executionInfo').append(el('p',item.column+': valor histórico '+item.historicalValueSql+'; DEFAULT futuro '+(item.futureDefaultSql??'(sem DEFAULT)')+'.'));
  $('planTechnicalInfo').append(el('p','Revisão nativa do grupo: '+d.sqlMixedAdditionalSuffixEvidenceSha256+' · efeito SHA-256: '+d.sqlMixedAdditionalSuffixEffectSha256));
 }
 if(r.ddl?.sqlMultiDefaultAppendEffects){
  const d=r.ddl;
  $('executionInfo').append(el('p','Grupo DEFAULT: '+d.sqlMultiDefaultAppendHistoricalRows+' linhas históricas revistas, '+d.sqlMultiDefaultAppendRequiredCells+' células com literal obrigatório. As restantes colunas novas terão NULL nas linhas existentes.','warning'));
  for(const item of d.sqlMultiDefaultAppendEffects)$('executionInfo').append(el('p',item.column+': valor histórico '+item.historicalValueSql+'; DEFAULT futuro '+(item.futureDefaultSql??'(sem DEFAULT)')+'.'));
  $('planTechnicalInfo').append(el('p','Revisão nativa do grupo: '+d.sqlMultiDefaultAppendEvidenceSha256+' · efeito SHA-256: '+d.sqlMultiDefaultAppendEffectSha256));
 }
 if(r.ddl?.sqlAdditionalDefaultOperation){
  const d=r.ddl,op=d.sqlAdditionalDefaultOperation;
  if(op==='AppendNullable')$('executionInfo').append(el('p','As linhas existentes terão NULL na coluna nova. O DEFAULT '+d.sqlAdditionalDefaultLiteral+' aplica-se apenas às inserções futuras que omitam essa coluna.','warning'));
  $('executionInfo').append(el('p','Tipo nativo: '+d.sqlAdditionalDefaultType+' · literal exato: '+d.sqlAdditionalDefaultLiteral));
  $('planTechnicalInfo').append(el('p','Revisão nativa DEFAULT: '+d.sqlAdditionalDefaultEvidenceSha256));
  if(d.sqlAdditionalDefaultEffectSha256)$('planTechnicalInfo').append(el('p','Linhas históricas revistas: '+d.sqlAdditionalDefaultHistoricalRows+' · efeito SHA-256: '+d.sqlAdditionalDefaultEffectSha256));
 }
 if(r.ddl?.sqlTypedDefaultOperation){
  const d=r.ddl,op=d.sqlTypedDefaultOperation;
  if(op==='AppendNullable')$('executionInfo').append(el('p','As linhas existentes terão NULL na coluna nova. O DEFAULT '+d.sqlTypedDefaultLiteral+' aplica-se apenas às inserções futuras que omitam essa coluna.','warning'));
  if(op==='ExistingAdd'||op==='ExistingReplace')$('executionInfo').append(el('p','DEFAULT '+d.sqlTypedDefaultLiteral+' apenas para inserções futuras; todos os valores históricos são preservados. '+(op==='ExistingReplace'?'A constraint nomeada recebe uma nova identidade física.':''),'warning'));
  $('planTechnicalInfo').append(el('p','Revisão nativa DEFAULT: '+d.sqlTypedDefaultEvidenceSha256));
  if(d.sqlTypedDefaultEffectSha256)$('planTechnicalInfo').append(el('p','Linhas históricas revistas: '+d.sqlTypedDefaultHistoricalRows+' · efeito SHA-256: '+d.sqlTypedDefaultEffectSha256));
 }
 if(r.ddl?.sqlIntegerDefaultOperation){
  const d=r.ddl,op=d.sqlIntegerDefaultOperation;
  if(op==='AppendNullable')$('executionInfo').append(el('p','As linhas existentes terão NULL na coluna nova. O DEFAULT '+d.sqlIntegerDefaultLiteral+' aplica-se apenas às inserções futuras que omitam essa coluna.','warning'));
  if(op==='ExistingAdd'||op==='ExistingReplace')$('executionInfo').append(el('p','DEFAULT '+d.sqlIntegerDefaultLiteral+' apenas para inserções futuras; todos os valores históricos são preservados. '+(op==='ExistingReplace'?'A constraint nomeada recebe uma nova identidade física.':''),'warning'));
  $('planTechnicalInfo').append(el('p','Revisão nativa DEFAULT: '+d.sqlIntegerDefaultEvidenceSha256));
  if(d.sqlIntegerDefaultEffectSha256)$('planTechnicalInfo').append(el('p','Linhas históricas revistas: '+d.sqlIntegerDefaultHistoricalRows+' · efeito SHA-256: '+d.sqlIntegerDefaultEffectSha256));
 }
 if(r.ddl?.pgMixedDefaultOwnerRowsPending){
  $('executionInfo').append(el('p',r.ddl.pgMixedDefaultRequiresEmpty?'Aviso · Este grupo inclui NOT NULL sem DEFAULT e exige destino vazio. A revisão não confirmou zero linhas. O proprietário verifica antes e sob o bloqueio exclusivo; qualquer linha existente ou tardia impede a execução.':'Aviso · A revisão de metadados ainda não confirmou a contagem nem os valores históricos. O proprietário lê todas as linhas e volta a verificar sob o bloqueio exclusivo; apenas os DEFAULT revistos serão aplicados, e as colunas NULL sem DEFAULT recebem NULL.','warning'));
  $('planTechnicalInfo').append(el('p','Revisão nativa mista: '+r.ddl.pgAdditionalDefaultEvidenceSha256));
 }
 if(r.ddl?.pgEmptyRequiredAppendOwnerRowsPending||r.ddl?.pgAdditionalAppendOwnerRowsPending){
  $('executionInfo').append(el('p','Aviso · A operação só pode ser aplicada se a tabela estiver realmente vazia. Esta revisão de metadados ainda não confirmou zero linhas. O proprietário legítimo verificará a ausência de linhas antes e sob o bloqueio exclusivo; qualquer linha existente ou inserida entretanto impede a execução.','warning'),el('p','Não serão copiados dados da origem, preenchidos valores ou criados DEFAULTs. As colunas novas serão obrigatórias em inserções futuras.'));
  $('planTechnicalInfo').append(el('p','Revisão nativa dos metadados: '+r.ddl.pgEmptyRequiredAppendEvidenceSha256+' · prova de zero linhas pendente do proprietário.'));
 }
 if(r.eligible&&r.ddl?.requiredDatabasePrincipal)$('executionInfo').append(el('p','Principal efetivo de escrita necessário: '+r.ddl.requiredDatabasePrincipal+'. '+(configuredEngine==='PostgreSql'?'A conta de sessão distinta deve coincidir com este proprietário. ':'')+'Não serão alterados proprietários nem permissões.'));
 $('planTechnicalInfo').append(el('p','Identidade física origem: '+JSON.stringify(r.source)),el('p','Identidade física destino: '+JSON.stringify(r.target)),el('p','Revisão: '+r.revisionId+' · '+r.reviewHash),el('p','Expira: '+r.expiresUtc));if(!r.eligible&&safetyTranslation(r.reason))$('planTechnicalInfo').append(el('p','Motivo técnico: '+r.reason));
 $('executionSql').textContent=!r.eligible?'Não elegível para aplicação automática':r.ddl?r.ddl.sql:r.data?.length?r.data.map(x=>x.sqlTemplate+'\n'+JSON.stringify(x.parameters,null,2)+'\nExpected affected rows: '+x.expectedAffectedRows).join('\n\n'):'Não elegível para aplicação automática';
 $('confirm').placeholder=r.confirmation||'';$('extraConfirm').placeholder=r.destructiveConfirmation||'';$('confirmInstruction').textContent=r.confirmation||'';$('extraInstruction').textContent=r.destructiveConfirmation||'';$('extraLabel').hidden=!r.destructive;$('existingRowsDefaultLabel').hidden=!r.ddl?.existingRowsDefaultEffect;$('physicalRewriteLabel').hidden=!(r.ddl?.sqlMixedMaxSuffixPhysicalEffectRequired||r.ddl?.sqlNativeWideningRewriteRequired||r.ddl?.sqlNativeFillPhysicalEffectRequired||r.ddl?.sqlNativeNullabilityPhysicalEffectRequired);$('physicalRewriteLabel').lastChild.textContent=r.ddl?.sqlMixedMaxSuffixPhysicalEffectRequired?' Confirmo expressamente a criação de uma unidade LOB e uma ROW_OVERFLOW no mesmo heap e a capacidade de manutenção necessária.':(r.ddl?.sqlNativeFillPhysicalEffectRequired||r.ddl?.sqlNativeNullabilityPhysicalEffectRequired)?' Confirmo expressamente a criação de uma unidade ROW_OVERFLOW no mesmo heap e a capacidade de manutenção necessária.':' Confirmo expressamente a possível reescrita física durante o widening e a janela/espaço de manutenção necessários.';$('maintenanceLabel').hidden=r.mode!=='ddl';$('reviewed').checked=$('backup').checked=$('maintenance').checked=$('existingRowsDefaultConfirmed').checked=$('existingRowsConfirmed').checked=$('physicalRewriteConfirmed').checked=false;$('confirm').value=$('extraConfirm').value=$('writer').value='';updateApply();
}
for(const id of ['reviewed','backup','maintenance','existingRowsDefaultConfirmed','existingRowsConfirmed','physicalRewriteConfirmed','confirm','extraConfirm','writer'])$(id).oninput=updateApply;
$('apply').onclick=()=>guard(async()=>{const r=executionReview;if(!r||$('apply').disabled)return;const body={revisionId:r.revisionId,reviewHash:r.reviewHash,planHash:r.planHash,confirmation:$('confirm').value,destructiveConfirmation:$('extraConfirm').value,backupConfirmed:$('backup').checked,maintenanceConfirmed:$('maintenance').checked,existingRowsDefaultConfirmed:$('existingRowsDefaultConfirmed').checked,existingRowsConfirmed:$('existingRowsConfirmed').checked,physicalRewriteConfirmed:$('physicalRewriteConfirmed').checked,sqlAdditionalDefaultEffectSha256:r.ddl?.sqlAdditionalDefaultEffectSha256??null,sqlAdditionalDefaultHistoricalRows:r.ddl?.sqlAdditionalDefaultHistoricalRows??null,sqlTypedDefaultEffectSha256:r.ddl?.sqlTypedDefaultEffectSha256??null,sqlTypedDefaultHistoricalRows:r.ddl?.sqlTypedDefaultHistoricalRows??null,sqlIntegerDefaultEffectSha256:r.ddl?.sqlIntegerDefaultEffectSha256??null,sqlIntegerDefaultHistoricalRows:r.ddl?.sqlIntegerDefaultHistoricalRows??null,sqlMixedMaxSuffixEffectSha256:r.ddl?.sqlMixedMaxSuffixEffectSha256??null,sqlMixedMaxSuffixHistoricalRows:r.ddl?.sqlMixedMaxSuffixHistoricalRows??null,sqlMixedMaxSuffixRequiredCells:r.ddl?.sqlMixedMaxSuffixRequiredCells??null,sqlMixedMaxSuffixPhysicalEffectSha256:r.ddl?.sqlMixedMaxSuffixPhysicalEffectSha256??null,sqlMixedAdditionalSuffixEffectSha256:r.ddl?.sqlMixedAdditionalSuffixEffectSha256??null,sqlMixedAdditionalSuffixHistoricalRows:r.ddl?.sqlMixedAdditionalSuffixHistoricalRows??null,sqlMixedAdditionalSuffixRequiredCells:r.ddl?.sqlMixedAdditionalSuffixRequiredCells??null,sqlMultiDefaultAppendEffectSha256:r.ddl?.sqlMultiDefaultAppendEffectSha256??null,sqlMultiDefaultAppendHistoricalRows:r.ddl?.sqlMultiDefaultAppendHistoricalRows??null,sqlMultiDefaultAppendRequiredCells:r.ddl?.sqlMultiDefaultAppendRequiredCells??null,sqlNativeFillEffectSha256:r.ddl?.sqlNativeFillEffectSha256??null,sqlNativeFillNullCount:r.ddl?.sqlNativeFillNullCount??null,historicalDefaultIntent:r.ddl?.sqlNullableWithValuesIntent??r.ddl?.pgPreserveHistoryDefaultIntent??null,pgPreserveHistoryDefaultEffectSha256:r.ddl?.pgPreserveHistoryDefaultEffectSha256??null,pgPreserveHistoryDefaultRows:r.ddl?.pgPreserveHistoryDefaultRows??null,sqlNullableWithValuesEffectSha256:r.ddl?.sqlNullableWithValuesEffectSha256??null,sqlNullableWithValuesHistoricalRows:r.ddl?.sqlNullableWithValuesHistoricalRows??null,reviewed:$('reviewed').checked,writer:$('writer').value};$('writer').value='';busy=true;applyPending=true;applyUncertain=false;invalidateLocal();$('results').hidden=$('review').hidden=true;selectionSummary();showApplyResult('pending','Pedido de aplicação em curso.');try{await api('apply',body);}catch(e){clearComparison();if(!token){applyPending=false;showApplyResult('unknown','Sessão perdida durante aplicação. Verifica manualmente o destino.');}else{busy=false;applyUncertain=true;showApplyResult('unknown','Não foi possível confirmar a aceitação do pedido. Consulta o estado sem reenviar.');}return;}$('applyResult').scrollIntoView({block:'start'});await poll();});
$('recoverStatus').onclick=()=>guard(poll);
$('recompare').onclick=()=>{if(applyPending)return;if(mode==='data'){restoreDataOptions(dataOptionsSnapshot);$('data').click();}else $('ddl').click();};

const historyLabels={'DDL comparison':'Comparação de estrutura','Data comparison':'Comparação de dados','DDL preview':'Pré-visualização DDL','Data preview':'Pré-visualização de dados','Apply started — reconcile if no terminal result':'Aplicação iniciada — verificar se não houver resultado terminal','Apply committed':'Commit confirmado','Apply rolled_back':'Rollback confirmado','Apply rejected':'Aplicação rejeitada','Apply unknown':'Resultado desconhecido'};
async function history(){if(!token)return;const h=await json('history');$('historyRows').replaceChildren(...h.slice().reverse().map(x=>{const n=el('div',`${new Date(x.utc).toLocaleString('pt-PT')} · ${historyLabels[x.action]||x.action} · ${endpoint(x.source)} → ${endpoint(x.target)} · ${x.count} · ${x.planSha256||'—'}`);n.title=x.action+' · '+x.utc;return n;}));}
async function download(path,name){if(!reviewHash||!executionReview||Date.parse(executionReview.expiresUtc)<=Date.now())throw Error('Pré-visualiza novamente.');const r=await api(path+'?hash='+encodeURIComponent(reviewHash)),blob=await r.blob();const url=URL.createObjectURL(blob),a=el('a');a.href=url;a.download=name;document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),2000);}
$('connect').onclick=()=>guard(async()=>{if(!confirmDiscard('Configurar novas ligações'))return;await pendingReset;if(!token&&await openSession())return;connected=false;identityInfo=null;connectionFeedback();clearCatalog();busy=true;connecting=true;clearComparison();updateButtons();await api('connect',{engine:$('engine').value,source:$('source').value,target:$('target').value,localLab:$('lab').checked});$('source').value=$('target').value='';busy=false;connecting=false;connected=true;configuredEngine=$('engine').value;configuredLab=$('lab').checked;clearComparison();$('connectionCard').open=false;info('Ligações de leitura validadas. Inicia uma comparação.');updateButtons();});
function eraseLocal(message){clearClusterReview();clearSchemaGroupReview();schemaGroupCapability=null;clusterCapability=null;$('schemaGroupAvailability').hidden=$('clusterAvailability').hidden=true;connectionFeedback();$('applyOriginal').textContent='';$('applyTechnical').hidden=true;$('statusOriginal').textContent='';$('statusTechnical').hidden=true;applyPending=false;applyUncertain=false;clearTimeout(pollTimer);token='';connected=false;invalidating=false;identityInfo=null;clearCatalog();closeDetail(false);dataGridPage=null;configuredEngine='SqlServer';configuredLab=false;dataOptionsSnapshot=null;setUiMode('ddl');$('connectionCard').open=true;busy=false;connecting=false;statusData=null;pendingReset=Promise.resolve();revision++;resetSelection();resetPage();$('results').hidden=$('review').hidden=$('applyResult').hidden=true;$('rows').replaceChildren();for(const id of ['source','target','writer','confirm','extraConfirm','table','key','search'])$(id).value='';$('engine').value='SqlServer';$('schema').value='dbo';$('objectKind').value='';$('quota').value='2048';$('locking').checked=$('lab').checked=false;for(const id of ['leftId','rightId','counts','coverage','page','applyMessage','applyState','executionInfo','historyRows'])$(id).replaceChildren();$('reviewed').checked=$('backup').checked=$('maintenance').checked=$('existingRowsDefaultConfirmed').checked=$('existingRowsConfirmed').checked=$('physicalRewriteConfirmed').checked=$('deps').checked=$('identity').checked=$('destructive').checked=false;$('existingRowsEffect').textContent='';$('existingRowsEffect').hidden=true;$('existingRowsLabel').hidden=true;$('physicalRewriteLabel').hidden=true;info(message);selectionSummary();updateButtons();}
$('close').onclick=()=>guard(async()=>{if(!confirmDiscard('Fechar a sessão'))return;if(token)await api('close',{});eraseLocal('Sessão encerrada. Configura novas ligações para voltar a comparar.');});
function connectionDirty(e){
 connectionFeedback();if(!connected)return;
 const id=e?.target?.id;
 if(!confirmDiscard('Alterar as ligações')){if(id==='engine')$('engine').value=configuredEngine;else if(id==='lab')$('lab').checked=configuredLab;else if(id==='source'||id==='target')$(id).value='';return;}
 connected=false;identityInfo=null;clearCatalog();clearComparison();$('connectionCard').open=true;info('Ligações alteradas: configura novamente antes de comparar.');updateButtons();pendingReset=api('disconnect',{}).catch(e=>{info('Não foi possível desligar: '+e.message,true);});
}
$('engine').onchange=e=>{connectionDirty(e);if(!connected)$('schema').value=$('engine').value==='SqlServer'?'dbo':'public';};$('source').oninput=connectionDirty;$('target').oninput=connectionDirty;$('lab').onchange=connectionDirty;
function tableDirty(){if(!connected||busy||mode!=='data'||$('results').hidden)return true;if(!confirmDiscard('Alterar tabela ou chave')){restoreDataOptions(dataOptionsSnapshot);return false;}clearComparison();info('Tabela/chave alterada: volta a comparar antes de rever.');pendingReset=api('invalidate',{}).catch(e=>info(e.message,true));}
async function switchMode(kind){if(kind===uiMode)return;if(!confirmDiscard('Trocar de área de comparação'))return;await pendingReset;clearComparison();mode=kind;setUiMode(kind);if(token&&connected)await invalidate();info(connected?'Escolhe a comparação a executar.':'Configura as ligações para começar.');}
$('modeDdl').onclick=()=>guard(()=>switchMode('ddl'));$('modeData').onclick=()=>guard(()=>switchMode('data'));
$('settings').onclick=()=>{$('connectionCard').open=!$('connectionCard').open;updateIdentity();if($('connectionCard').open)$('connectionCard').scrollIntoView({block:'start'});};
$('connectionCard').ontoggle=updateIdentity;
$('selectionJump').onclick=()=>{$('review').scrollIntoView({block:'start'});$('clear').focus({preventScroll:true});};
$('previewJump').onclick=()=>{if(reviewHash&&executionReview&&Date.parse(executionReview.expiresUtc)>Date.now()){$('plan').scrollIntoView({block:'start'});$('planTitle').focus({preventScroll:true});}else if(!$('preview').disabled)$('preview').click();};
$('moreSelection').onclick=()=>{selectionLimit+=100;updateSelection();};
for(const id of ['schema','table','key','quota','locking'])$(id).oninput=()=>{tableDirty();syncCatalogSelection();};$('ddl').onclick=()=>guard(()=>start('ddl'));$('data').onclick=()=>guard(()=>start('data',{schema:$('schema').value,table:$('table').value,key:$('key').value.split('\n').map(s=>s.trim()).filter(Boolean),allowLockingRead:$('locking').checked,maxSpoolMiB:Number($('quota').value)}));$('cancel').onclick=()=>guard(()=>api('cancel',{}));$('clear').onclick=()=>guard(async()=>{if(!confirmDiscard('Limpar a seleção'))return;resetSelection();await invalidate();await loadPage();});for(const id of ['deps','destructive','identity'])$(id).onchange=()=>guard(invalidate);$('historicalDefaultIntent').onchange=()=>guard(invalidate);$('preview').onclick=()=>guard(async()=>{if($('preview').disabled)return;await pendingReset;invalidateLocal();busy=true;updateButtons();const body={mode,selected:[...selection.keys()],includeDependencies:$('deps').checked,allowDestructive:$('destructive').checked,allowIdentity:$('identity').checked};if(!$('historicalDefaultChoice').hidden&&$('historicalDefaultIntent').value)body.historicalDefaultIntent=$('historicalDefaultIntent').value;if(!$('recoveryCopy').hidden&&$('restoredBackup').value)body.restoredBackup=$('restoredBackup').value;$('restoredBackup').value='';try{await api('preview',body);}finally{delete body.restoredBackup;}await poll();});$('exportSql').onclick=()=>guard(()=>download('export/sql','dbcompare.sql'));$('exportPlan').onclick=()=>guard(()=>download('export/plan','dbcompare-plan.json'));$('history').onclick=()=>guard(history);document.querySelectorAll('.filters button').forEach(b=>b.onclick=()=>guard(async()=>{filter=b.dataset.filter;document.querySelectorAll('.filters button').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));await reloadFilteredPage();}));$('prev').onclick=()=>guard(()=>navigatePage(false));$('next').onclick=()=>guard(()=>navigatePage(true));$('search').oninput=()=>guard(reloadFilteredPage);$('objectKind').onchange=()=>guard(reloadFilteredPage);$('limit').onchange=()=>guard(reloadFilteredPage);async function openSession(){
 busy=true;updateButtons();
 const s=await json('session');token=s.token;const build=s.buildVersion||'indisponível';
 $('buildVersion').textContent='Build '+build;$('buildVersion').title=build;$('labLabel').hidden=!s.localLab;
 $('sessionPolicy').textContent='Uma única sessão temporária. Expira após '+s.idleSeconds+' segundos de inatividade. Exporta o que precisares antes de fechar. Se uma aplicação anterior ficou sem confirmação e a sessão terminou, verifica manualmente o destino.';
 // A browser reload does not end a live server session. Retrieve the
 // authoritative operation status before allowing new connection setup.
 // Do not restore credentials, invent a commit or resend any prior request.
 let status;
 try{status=await json('status');}catch(e){
  if(token){busy=false;applyPending=true;applyUncertain=true;showApplyResult('unknown','Não foi possível consultar o estado da sessão. Confirma o resultado de uma eventual aplicação anterior antes de continuar.');return true;}
  throw e;
 }
 if(status.kind==='apply'&&(status.state==='running'||status.state!=='idle'&&status.applyOutcome)){
  applyPending=true;applyUncertain=false;
  await poll(status);
  return true;
 }
 busy=false;await history();updateButtons();return false;
}
$('exportHistory').onclick=()=>guard(async()=>{const h=await json('history');const blob=new Blob([JSON.stringify(h,null,2)],{type:'application/json'}),url=URL.createObjectURL(blob),a=el('a');a.href=url;a.download='dbcompare-session.json';document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),2000);});
async function checkSession(){if(!token||busy||connecting||invalidating||applyPending)return;if(executionReview&&Date.parse(executionReview.expiresUtc)<=Date.now()){invalidateLocal();info('Revisão expirada: gera uma nova pré-visualização.',true);}updateApply();selectionSummary();try{await api('status');}catch(e){if(token)eraseLocal('Ligação perdida. Sessão local limpa; volta a configurar as ligações.');}}
setInterval(checkSession,2000);document.addEventListener('visibilitychange',()=>{if(!document.hidden)checkSession();});
if('ResizeObserver' in window){const header=document.querySelector('.topbar'),nav=document.querySelector('.global-mode-tabs');const measure=()=>{document.documentElement.style.setProperty('--header-height',header.offsetHeight+'px');document.documentElement.style.setProperty('--top-height',(header.offsetHeight+nav.offsetHeight+12)+'px');};const observer=new ResizeObserver(measure);observer.observe(header);observer.observe(nav);measure();}
for(const group of document.querySelectorAll('.mode-tabs,.plan-tabs,.detail-tabs,.filters'))group.addEventListener('keydown',e=>{
 if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key)||e.target.tagName!=='BUTTON')return;const buttons=[...group.querySelectorAll('button:not(:disabled):not([hidden])')];if(!buttons.length)return;const at=buttons.indexOf(e.target);if(at<0)return;e.preventDefault();buttons[e.key==='Home'?0:e.key==='End'?buttons.length-1:(at+(e.key==='ArrowRight'?1:-1)+buttons.length)%buttons.length].focus();
});
document.addEventListener('keydown',e=>{
 if(e.ctrlKey&&e.shiftKey&&e.key.toLowerCase()==='f'&&!busy&&!invalidating&&!applyPending){const target=!$('plan').hidden&&!$('planSqlPanel').hidden?$('sqlSearch'):!$('results').hidden&&mode==='ddl'?$('search'):null;if(target&&!target.disabled){e.preventDefault();target.focus();target.select();}}
 if(e.key==='Escape'&&!$('detailPanel').hidden&&$('detailPanel').contains(document.activeElement)&&!busy&&!invalidating)closeDetail();
});
guard(openSession);
