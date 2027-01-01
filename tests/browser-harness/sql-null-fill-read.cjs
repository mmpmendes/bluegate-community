// Offline synthetic SQL Server UI only. No connection to any database.
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
let stage='configuration';
(async()=>{
 assert(process.argv.length===2);
 const url='http://bluegate.invalid',source='synthetic-source',target='synthetic-target';
 stage='browser';
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  const page=await browser.newPage();
  page.setDefaultTimeout(5000);
  let summary=null, writes=0;
  const side=notNull=>({definition:JSON.stringify({typeName:'int',is_nullable:!notNull,defaultDefinition:'((7))'})});
  const row={id:'Column:42',differenceId:'Column:42',key:{kind:'Column',schema:'lab',parent:'scores',name:'score'},
   source:side(true),target:side(false),selectable:false,state:'Different',risks:[],dependencies:[],relatedDifferenceIds:[]};
  await page.route('**/*',route=>{
   const u=new URL(route.request().url()),p=u.pathname;
   if(u.origin!==url||p==='/api/apply'||p==='/api/preview'){writes++;return route.abort()}
   if(['/','/app.css','/app.js','/comparison.js'].includes(p))
    return route.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',p==='/'?'index.html':p.slice(1))});
   if(p==='/api/ddl/compare')summary=u.searchParams.get('nullFillId')===row.id?
    'Estimativa não executável. DEFAULT: 7. Linhas visíveis no destino: 5. Com NULL: 2. Esta estimativa não autoriza aplicação automática.':null;
   const ddl={source:{database:'src'},target:{database:'dst'},total:1,equal:0,different:1,coverage:[],fillSummary:summary};
   return route.fulfill({json:{'/api/session':{token:'offline',localLab:true},'/api/history':[],
    '/api/status':{state:'complete',kind:'ddl',ddl},'/api/ddl/page':{rows:[{row}],total:1}}[p]||{}});
  });
  async function actionResponse(endpoint,action){
   const [response]=await Promise.all([page.waitForResponse(r=>{
    const u=new URL(r.url());
    return u.origin===url&&u.pathname==='/api/'+endpoint;
   }),action()]);
   assert(response.ok());
  }
  stage='session';
  await page.goto(url);
  stage='lab-unavailable';
  await page.waitForSelector('#labLabel');
  await page.selectOption('#engine','SqlServer');
  await page.check('#lab');
  await page.fill('#source',source);await page.fill('#target',target);
  stage='connection';
  await actionResponse('connect',()=>page.click('#connect'));
  await page.waitForSelector('#ddl:enabled');
  stage='comparison';
  await page.click('#ddl');
  await page.waitForSelector('#results');
  stage='selection-missing';
  await page.waitForSelector('.ddl-row');
  await actionResponse('ddl/page',()=>page.fill('#search','scores'));
  const item=page.locator('.ddl-row').filter({hasText:'lab.scores.score'});
  const estimate=item.getByRole('button',{name:/Estimar preenchimento/});
  await estimate.waitFor();
  stage='estimate-unavailable';
  await actionResponse('ddl/compare',()=>estimate.click());
  await page.waitForSelector('#fillSummary');
  const text=await page.innerText('#fillSummary');
  if(text.includes('Estimativa indisponível')){
   if(text.includes('confirmar a seleção'))stage='estimate-unavailable-scope';
   else if(text.includes('identidade'))stage='estimate-unavailable-catalog-or-access';
   else if(text.includes('ultrapassa'))stage='estimate-unavailable-limit';
   throw new Error();
  }
  stage='assertion';
  assert.match(text,/não executável/);assert.match(text,/destino: 5\. Com NULL: 2\./);assert.match(text,/DEFAULT: 7/);assert.match(text,/não autoriza aplicação automática/);
  assert(await page.isDisabled('#preview')&&await page.isHidden('#plan'));
  stage='recomparison';
  await page.click('#ddl');
  await page.waitForFunction(()=>document.querySelector('#results').hidden===false&&document.querySelector('#fillSummary').hidden);
  stage='close';
  await actionResponse('close',()=>page.click('#close'));
  stage='assertion';
  assert.equal(writes,0);
  console.log('PASS offline SQL Server synthetic read-only review');
 }finally{await browser.close()}
})().catch(()=>{console.error('FAIL read-only preview stage='+stage);process.exitCode=1});
