// Default offline. --lab requires already provisioned disposable PG17 endpoints.
const {chromium}=require('playwright'),assert=require('node:assert/strict'),path=require('node:path');
let stage='configuration';
(async()=>{
 const lab=process.argv[2]==='--lab';
 const url=lab?process.env.BLUEGATE_LAB_URL:'http://bluegate.invalid';
 const source=lab?process.env.BLUEGATE_PG_SOURCE:'synthetic-source';
 const target=lab?process.env.BLUEGATE_PG_TARGET:'synthetic-target';
 if(lab){
  assert(/^http:\/\/127\.0\.0\.1:\d+$/.test(url));
  for(const value of [source,target])assert(/^Host=127\.0\.0\.1;Port=\d+;Database=dbcmp;Username=dbcmp_reader;Password=[^;]+;SSL Mode=Disable;Timeout=5$/.test(value));
 }
 stage='browser';
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
 try{
  const page=await browser.newPage();
  page.setDefaultTimeout(lab?90000:5000);
  let summary=null, writes=0;
  const side=notNull=>({definition:JSON.stringify({type:'integer',notNull,default:'7'})});
  const row={id:'Column:42',differenceId:'Column:42',key:{kind:'Column',schema:'lab',parent:'scores',name:'score'},
   source:side(true),target:side(false),selectable:false,state:'Different',risks:[],dependencies:[],relatedDifferenceIds:[]};
  await page.route('**/*',route=>{
   const u=new URL(route.request().url()),p=u.pathname;
   if(u.origin!==url||p==='/api/apply'||p==='/api/preview'){writes++;return route.abort()}
   if(lab)return route.continue();
   if(['/','/app.css','/app.js','/comparison.js'].includes(p))
    return route.fulfill({path:path.join(__dirname,'../../src/DbCompare.Web/wwwroot',p==='/'?'index.html':p.slice(1))});
   if(p==='/api/ddl/compare')summary=u.searchParams.get('nullFillId')===row.id?
    'Estimativa não executável. Linhas visíveis no destino: 5. Com NULL: 2. Cobertura limitada à leitura atual.':null;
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
  await page.selectOption('#engine','PostgreSql');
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
  assert.match(text,/não executável/);assert.match(text,/destino: 5\. Com NULL: 2\./);assert.match(text,/Cobertura limitada/);
  assert(await page.isDisabled('#preview')&&await page.isHidden('#plan'));
  stage='recomparison';
  await page.click('#ddl');
  await page.waitForFunction(()=>document.querySelector('#results').hidden===false&&document.querySelector('#fillSummary').hidden);
  stage='close';
  await actionResponse('close',()=>page.click('#close'));
  stage='assertion';
  assert.equal(writes,0);
  console.log(lab?'PASS lab read-only':'PASS offline synthetic review');
 }finally{await browser.close()}
})().catch(()=>{console.error('FAIL read-only preview stage='+stage);process.exitCode=1});
