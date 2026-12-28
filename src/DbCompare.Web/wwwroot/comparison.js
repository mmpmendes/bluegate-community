'use strict';
// Pure presentation only. IDs, state, changes and canonical values come from
// the provider. Do not synthesize SQL, data differences or executable plans.
(function(root){
function formatDefinition(side){
 if(!side)return {text:null,kind:'Ausente'};
 const raw=side.definition;
 if(typeof raw!=='string')return {text:null,kind:'Definição indisponível'};
 const trimmed=raw.trimStart();
 if(raw.length<=250000&&(trimmed.startsWith('{')||trimmed.startsWith('['))){
  try{return {text:JSON.stringify(JSON.parse(raw),null,2),kind:'Catálogo JSON formatado'};}catch{}
 }
 return {text:raw,kind:'Texto de catálogo'};
}
function lines(text){
 // Normalize only line delimiters for the visual comparison. Original remains
 // in diagnostics. Keep trailing empty lines and significant spaces.
 return text===null?[]:text.split(/\r\n|\n|\r/);
}
function alignDefinitions(a,b,limits={maxLines:700,maxWork:280000,maxChars:250000}){
 const excessive=(a?.length||0)>limits.maxChars||(b?.length||0)>limits.maxChars;
 const left=lines(excessive&&a!==null?a.slice(0,limits.maxChars):a);
 const right=lines(excessive&&b!==null?b.slice(0,limits.maxChars):b);
 const n=left.length,m=right.length;
 const rows=[];
 const pair=(i,j,mark)=>rows.push({left:i===null?null:{number:i+1,text:left[i]},right:j===null?null:{number:j+1,text:right[j]},mark});
 if(excessive||n>limits.maxLines||m>limits.maxLines||n*m>limits.maxWork){
  // Never imply equality or change from unrelated positional alignment.
  const len=Math.min(Math.max(n,m),limits.maxLines);
  for(let i=0;i<len;i++)pair(i<n?i:null,i<m?i:null,'uncertain');
  return {rows,limited:true,leftLines:n,rightLines:m};
 }
 // Bounded longest-common-subsequence. Lines between exact matching anchors
 // are displayed as source + / target −, not as inferred SQL operations.
 const width=m+1,dp=new Uint16Array((n+1)*width);
 for(let i=n-1;i>=0;i--)for(let j=m-1;j>=0;j--)dp[i*width+j]=left[i]===right[j]?1+dp[(i+1)*width+j+1]:Math.max(dp[(i+1)*width+j],dp[i*width+j+1]);
 let i=0,j=0,removed=[],added=[];
 const flush=()=>{for(let k=0;k<Math.max(removed.length,added.length);k++)pair(added[k]??null,removed[k]??null,'changed');removed=[];added=[];};
 while(i<n||j<m){
  if(i<n&&j<m&&left[i]===right[j]){flush();pair(i++,j++,'same');}
  else if(i<n&&(j===m||dp[(i+1)*width+j]>=dp[i*width+j+1]))added.push(i++);
  else removed.push(j++);
 }
 flush();return {rows,limited:false,leftLines:n,rightLines:m};
}
function visibleColumns(rows,columns,onlyChanged){
 if(!onlyChanged)return columns.map((column,index)=>({column,index}));
 // A missing row means all its columns are present on just one side. It is
 // not proof of column-level equality. Indeterminate also cannot hide columns.
 if(rows.some(r=>!r.source||!r.target||r.state==='Indeterminate'))return columns.map((column,index)=>({column,index}));
 const changed=new Set(rows.flatMap(r=>(r.changes||[]).map(c=>c.column)));
 return columns.map((column,index)=>({column,index})).filter(x=>changed.has(x.column.name));
}
function cellPresentation(cell,max=96){
 if(cell===undefined||cell===null)return {label:'Ausente',kind:'missing',full:null,long:false};
 if(cell.value===null)return {label:'NULL',kind:'null',full:null,long:false};
 if(cell.kind==='Binary'){
  const value=String(cell.value),padding=value.endsWith('==')?2:value.endsWith('=')?1:0,bytes=Math.max(0,Math.floor(value.length*3/4)-padding);
  return {label:bytes===0?'Binário vazio':'Binário · '+bytes+' B',kind:'binary',full:value,long:true};
 }
 const value=String(cell.value);
 if(value==='')return {label:'"" (vazio)',kind:'empty',full:'',long:false};
 const short=value.length>max?value.slice(0,max)+'…':value;
 return {label:short,kind:'value',full:value,long:value.length>max||value.includes('\n')||value.includes('\r')};
}
const api={formatDefinition,alignDefinitions,visibleColumns,cellPresentation};
root.DbComparePresentation=api;
if(typeof module==='object'&&module.exports)module.exports=api;
})(typeof globalThis==='object'?globalThis:this);
