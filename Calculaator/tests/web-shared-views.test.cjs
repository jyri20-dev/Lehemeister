// Ühised tööd / Pakkumised / Admin vaadete loogika väikese DOM-dublaažiga (sama raamistik mis web-client.test.cjs). Ei ole brauseri- ega serveritest.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
class El {
 constructor(tag='div'){this.tagName=tag;this.children=[];this.value='';this.hidden=false;this.disabled=false;this.checked=false;this.attrs={};this.events={};this.textContent='';this.classList={toggle(){},add(){},remove(){}};}
 append(...items){this.children.push(...items);}replaceChildren(...items){this.children=items;}setAttribute(k,v){this.attrs[k]=String(v);}getAttribute(k){return this.attrs[k];}addEventListener(k,v){this.events[k]=v;}remove(){}click(){return this.onclick?.();}showModal(){this.open=true;}close(){this.open=false;}getBoundingClientRect(){return{left:0,top:0,width:1000,height:500};}setPointerCapture(){}
}
const root=path.join(__dirname,'../src/Calculaator.Server/wwwroot');const html=fs.readFileSync(path.join(root,'index.html'),'utf8');const els=new Map([...html.matchAll(/id="([^"]+)"/g)].map(m=>[m[1],new El()]));
const requests=[];let reply={status:401};let printed=false;const context=vm.createContext({console,Number,Set,Map,Date,JSON,Array,Error,Blob,encodeURIComponent,structuredClone,crypto:require('node:crypto').webcrypto,setTimeout:()=>0,clearTimeout(){},confirm:()=>true,URL:{createObjectURL:()=>'/blob',revokeObjectURL(){}},document:{getElementById:id=>{assert.ok(els.has(id),'Unknown DOM id '+id);return els.get(id);},createElement:tag=>new El(tag),createElementNS:(_,tag)=>new El(tag),querySelectorAll:()=>[],addEventListener(){},body:new El()},window:{print(){printed=true;}},fetch:async(url,options)=>{requests.push({url,options});let current=reply;return{ok:current.status<400,status:current.status,text:async()=>JSON.stringify(current.data||{}),json:async()=>current.data||{},blob:async()=>new Blob(['export'])};}});
vm.runInContext(fs.readFileSync(path.join(root,'app.js'),'utf8'),context);
const run=s=>vm.runInContext(s,context);const get=id=>els.get(id);
const project={id:'11111111-1111-1111-1111-111111111111',name:'Ühine töö',client:'Klient',summary:'',author:'mari',createdAt:'2026-10-27T10:00:00.000Z',modifiedBy:'jyri',modifiedAt:'2026-10-27T11:00:00.000Z',revision:2,sizeBytes:10,lock:{user:'mari',machine:'PC1',until:'2026-10-27T11:02:00.000Z'}};
(async()=>{
 await new Promise(resolve=>setImmediate(resolve));assert.equal(get('loginScreen').hidden,false);
 reply={status:200,data:{materials:[],machines:[],clients:[],version:'2.7.32'}};
 await run(`loggedIn({user:'worker',role:'user',csrf:'x'})`);assert.equal(get('usersCard').hidden,true);assert.equal(get('navAdmin').hidden,true,'Admin menüü peidus tavakasutajal');
 run(`showView('admin')`);assert.equal(get('adminView').hidden,true,'Tavakasutaja ei ava Admin vaadet');assert.equal(get('productionView').hidden,false);
 reply={status:200,data:[project]};get('navProjects').onclick();await new Promise(resolve=>setImmediate(resolve));
 assert.equal(get('projectsView').hidden,false);assert.equal(requests.at(-1).url,'/api/web/projects');
 let cells=get('projectsRows').children[0].children;assert.equal(cells.at(-1).children.length,1,'Tavakasutajal pole Kustuta nuppu');assert.match(cells[4].textContent,/^mari \(PC1\), kuni/);
 get('projectsFilter').value='puudub';get('projectsFilter').oninput();assert.equal(get('projectsRows').children.length,0);get('projectsFilter').value='';
 reply={status:200,data:{materials:[],machines:[],clients:[],version:'2.7.32'}};await run(`loggedIn({user:'admin',role:'admin',csrf:'y'})`);
 assert.equal(get('navAdmin').hidden,false);assert.equal(get('productionView').hidden,false,'Sisselogimine avab tootmisvaate');run(`showView('admin')`);assert.equal(get('adminView').hidden,false);assert.equal(get('serverLicenseForm').hidden,false);
 run('renderProjects()');cells=get('projectsRows').children[0].children;assert.equal(cells.at(-1).children[1].textContent,'Vabasta lukk');assert.equal(cells.at(-1).children[2].textContent,'Kustuta');
 reply={status:200,data:[]};await cells.at(-1).children[1].onclick();assert.ok(requests.some(r=>/\/unlock$/.test(r.url)&&r.options.method==='POST'),'Luku vabastus');await cells.at(-1).children[2].onclick();const del=requests.find(r=>r.options.method==='DELETE');assert.match(del.url,/^\/api\/web\/projects\/11111111-/);assert.equal(del.options.headers['X-Calculaator-CSRF'],'y');
 reply={status:200,data:[{id:'q',quoteNumber:'FSC-261027-1200',clientName:'Klient',totalEur:12.5,status:'accepted',author:'mari',modifiedBy:'mari',modifiedAt:'2026-10-27T11:00:00.000Z',revision:1,projectId:project.id}]};
 get('quotesSearch').value='Müür';get('quotesStatus').value='sent';await run('loadQuotes()');assert.equal(requests.at(-1).url,'/api/web/quotes?search=M%C3%BC%C3%BCr&status=sent');
 const q=get('quotesRows').children[0].children;assert.equal(q[0].textContent,'FSC-261027-1200');assert.equal(q[3].textContent,'Aktsepteeritud');
 reply={status:200,data:[project]};await q[6].children[0].onclick();assert.equal(get('projectsView').hidden,false);assert.equal(get('projectsFilter').value,'Ühine töö');assert.equal(get('projectsRows').children[0].className,'highlight');
 console.log('PASS: Ühised tööd (filter, lukk, luku vabastus ja kustutus adminile), Pakkumised (otsing, staatus, seotud töö), Admin ainult administraatorile');
})().catch(error=>{console.error(error);process.exitCode=1;});
