// Ettepanekute vaade ja Admini kasutusandmed väikese DOM-dublaažiga (sama raamistik mis web-shared-views.test.cjs). Ei ole brauseri- ega serveritest.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
class El {
 constructor(tag='div'){this.tagName=tag;this.children=[];this.value='';this.hidden=false;this.disabled=false;this.checked=false;this.attrs={};this.events={};this.textContent='';this.classList={toggle(){},add(){},remove(){}};}
 append(...items){this.children.push(...items);}replaceChildren(...items){this.children=items;}setAttribute(k,v){this.attrs[k]=String(v);}getAttribute(k){return this.attrs[k];}addEventListener(k,v){this.events[k]=v;}remove(){}click(){return this.onclick?.();}showModal(){this.open=true;}close(){this.open=false;}getBoundingClientRect(){return{left:0,top:0,width:1000,height:500};}setPointerCapture(){}
}
const root=path.join(__dirname,'../src/Calculaator.Server/wwwroot');const html=fs.readFileSync(path.join(root,'index.html'),'utf8');const source=fs.readFileSync(path.join(root,'app.js'),'utf8');
const els=new Map([...html.matchAll(/id="([^"]+)"/g)].map(m=>[m[1],new El()]));
const requests=[];let route=()=>({status:401});let promptAnswer='',promptDefault,confirmText='',confirmAnswer=true;
const context=vm.createContext({console,Number,Set,Map,Date,JSON,Array,Error,Blob,Math,String,RegExp,encodeURIComponent,structuredClone,crypto:require('node:crypto').webcrypto,setTimeout:()=>0,clearTimeout(){},confirm:m=>{confirmText=m;return confirmAnswer;},prompt:(m,d)=>{promptDefault=d;return promptAnswer;},URL:{createObjectURL:()=>'/blob',revokeObjectURL(){}},
 document:{getElementById:id=>{assert.ok(els.has(id),'Unknown DOM id '+id);return els.get(id);},createElement:tag=>new El(tag),createElementNS:(_,tag)=>new El(tag),querySelectorAll:()=>[],addEventListener(){},body:new El()},window:{print(){}},
 fetch:async(url,options)=>{requests.push({url,options,body:options.body?JSON.parse(options.body):undefined});const r=route(url,options.method||'GET');return{ok:r.status<400,status:r.status,text:async()=>JSON.stringify(r.data??{}),json:async()=>r.data??{},blob:async()=>new Blob(['x'])};}});
vm.runInContext(source,context);
const run=s=>vm.runInContext(s,context);const get=id=>els.get(id);const flush=async()=>{for(let i=0;i<5;i++)await new Promise(r=>setImmediate(r));};
const text=el=>el.textContent+el.children.map(text).join('');
const catalog={materials:[],machines:[],clients:[],version:'2.7.32'};
const s1={id:'11111111-1111-1111-1111-111111111111',number:1,title:'Tume teema <img src=x onerror=alert(1)>',text:'Rida 1\nRida 2',category:'ui',status:'new',author:'Worker',createdAt:'2026-10-27T10:00:00.000Z',modifiedAt:'2026-10-27T10:00:00.000Z',page:'Seaded',appVersion:'2.7.32',votes:1,votedByMe:true,adminReply:'',repliedBy:null,repliedAt:null};
const s2={id:'22222222-2222-2222-2222-222222222222',number:2,title:'Nesting jookseb kokku',text:'',category:'bug',status:'done',author:'mari',createdAt:'2026-10-26T10:00:00.000Z',modifiedAt:'2026-10-28T10:00:00.000Z',page:'',appVersion:'',votes:2,votedByMe:false,adminReply:'Parandatud 2.7.32-s. '.repeat(6),repliedBy:'jyri',repliedAt:'2026-10-28T10:00:00.000Z'};
const summary={from:'2026-10-01',to:'2026-10-03',totals:{events:1234,users:3,sessions:5,clients:2},perDay:[{day:'2026-10-01',users:2,sessions:3,events:400},{day:'2026-10-03',users:1,sessions:2,events:834}],
 pages:[{name:'Calculaator',count:120,users:3,totalMs:7200000}],actions:[{name:'BtnNestAuto',page:'Calculaator',count:80,users:3}],timings:[{name:'nesting',count:40,avgMs:5300,p90Ms:9000,maxMs:20000}],
 errors:[{name:'InvalidOperationException',count:2,users:1,lastAt:'2026-10-03T10:00:00.000Z',lastDetail:'Ei saanud avada <fail>'}],versions:[{version:'2.7.32',clients:2,users:3,lastAt:'2026-10-03T10:00:00.000Z'}],
 users:[{user:'mari',events:300,sessions:4,lastAt:'2026-10-03T10:00:00.000Z',version:'2.7.32'}],unused:['BtnSomething','BtnOld']};
(async()=>{
 assert.doesNotMatch(source,/innerHTML|insertAdjacentHTML|outerHTML/,'Kasutaja teksti ei panda kunagi HTML-ina');
 await flush();route=()=>({status:200,data:catalog});
 await run(`loggedIn({user:'worker',role:'user',csrf:'w'})`);
 assert.equal(get('usageCard').hidden,true,'Kasutusandmete kaart peidus tavakasutajal');assert.equal(get('navAdmin').hidden,true);
 run(`showView('admin')`);assert.equal(get('adminView').hidden,true,'Tavakasutaja ei ava Admin vaadet');
 requests.length=0;await run('loadUsage()');assert.equal(requests.length,0,'Tavakasutaja ei küsi kasutusandmeid');

 // Ettepanekute nimekiri
 route=(url,method)=>url.startsWith('/api/web/suggestions')&&method==='GET'?{status:200,data:[structuredClone(s1),structuredClone(s2)]}:{status:404};
 get('navSuggestions').onclick();await flush();
 assert.equal(get('suggestionsView').hidden,false);assert.equal(get('productionView').hidden,true);assert.equal(requests.at(-1).url,'/api/web/suggestions');
 let rows=get('suggestionsRows').children;assert.equal(rows.length,2);
 let cells=rows[0].children;assert.equal(cells[0].textContent,'#1');assert.equal(cells[1].children[0].textContent,s1.title,'Pealkiri tekstina');assert.equal(cells[2].textContent,'Kasutajaliides');assert.equal(cells[3].textContent,'Uus');assert.equal(cells[4].children[0].textContent,'▲ 1');assert.equal(cells[7].textContent,'—');
 cells=rows[1].children;assert.equal(cells[3].textContent,'Tehtud');assert.ok(cells[7].textContent.length<=80&&cells[7].textContent.endsWith('…'),'Pikk vastus kärbitud');
 assert.match(get('suggestionsMessage').textContent,/^2 ettepanekut · lahtisi 1$/);
 get('suggestionsCategory').value='bug';get('suggestionsCategory').onchange();assert.equal(get('suggestionsRows').children.length,1);assert.equal(get('suggestionsRows').children[0].children[0].textContent,'#2');
 get('suggestionsCategory').value='';get('suggestionsSearch').value='RIDA 2';get('suggestionsSearch').oninput();assert.equal(get('suggestionsRows').children.length,1,'Otsing ka kirjelduses');
 get('suggestionsSearch').value='';get('suggestionsSearch').oninput();
 get('suggestionsStatus').value='done';get('suggestionsMine').checked=true;get('suggestionsStatus').onchange();await flush();
 assert.equal(requests.at(-1).url,'/api/web/suggestions?status=done&mine=true');get('suggestionsStatus').value='';get('suggestionsMine').checked=false;await run('loadSuggestions()');

 // Hääletus nimekirjas
 route=(url,method)=>method==='POST'&&url.endsWith('/vote')?{status:200,data:{votes:3,votedByMe:true}}:{status:404};
 await get('suggestionsRows').children[1].children[4].children[0].onclick({stopPropagation(){}});
 let vote=requests.at(-1);assert.equal(vote.url,'/api/web/suggestions/'+s2.id+'/vote');assert.deepEqual(vote.body,{vote:true});assert.equal(vote.options.headers['X-Calculaator-CSRF'],'w');
 assert.equal(get('suggestionsRows').children[1].children[4].children[0].textContent,'▲ 3');

 // Detail: autor saab oma uut ettepanekut muuta ja kustutada, teise oma mitte; admini vorm peidus
 get('suggestionsRows').children[0].onclick();
 assert.equal(get('suggestionDetail').hidden,false);assert.equal(get('suggestionDetailTitle').textContent,'#1 '+s1.title);assert.equal(get('suggestionDetailText').textContent,'Rida 1\nRida 2');
 assert.equal(get('suggestionEdit').hidden,false,'Autor (tõstutundetult) muudab staatusega Uus');assert.equal(get('suggestionDelete').hidden,false);assert.equal(get('suggestionAdminForm').hidden,true);assert.equal(get('suggestionReplyBox').hidden,true);
 get('suggestionsRows').children[1].onclick();
 assert.equal(get('suggestionEdit').hidden,true);assert.equal(get('suggestionDelete').hidden,true);assert.equal(get('suggestionReplyBox').hidden,false);assert.match(get('suggestionDetailReplied').textContent,/^jyri, /);
 assert.match(get('suggestionVote').textContent,/Hääletatud \(3\)/);

 // Uus ettepanek
 route=(url,method)=>method==='POST'?{status:200,data:{...s1,id:'33333333-3333-3333-3333-333333333333',number:3,title:'Ekspordi PDF'}}:{status:200,data:[s1,s2]};
 get('newSuggestion').onclick();assert.equal(get('suggestionDialog').open,true);assert.equal(get('suggestionDialogTitle').textContent,'Uus ettepanek');
 get('suggestionTitle').value='ab';await get('suggestionForm').onsubmit({preventDefault(){}});assert.match(get('suggestionError').textContent,/vähemalt 3/);
 get('suggestionTitle').value='  Ekspordi PDF  ';get('suggestionCategory').value='feature';get('suggestionText').value='Mitu\nrida';
 await get('suggestionForm').onsubmit({preventDefault(){}});
 const created=requests.find(r=>r.options.method==='POST'&&r.url==='/api/web/suggestions');assert.equal(created.body.title,'Ekspordi PDF');assert.equal(created.body.category,'feature');assert.equal(created.body.text,'Mitu\nrida');assert.match(created.body.id,/^[0-9a-f-]{36}$/);
 assert.equal(get('suggestionDialog').open,false);assert.equal(get('suggestionsMessage').textContent,'Ettepanek #3 lisatud. Aitäh!');

 // Muutmine ja kustutamine autorina
 route=(url,method)=>method==='PUT'?{status:200,data:{...s1,title:'Tume teema kõikjal'}}:method==='DELETE'?{status:200,data:{}}:{status:200,data:[s1,s2]};
 run('showSuggestion(suggestionList[0])');get('suggestionEdit').onclick();assert.equal(get('suggestionTitle').value,s1.title);get('suggestionTitle').value='Tume teema kõikjal';
 await get('suggestionForm').onsubmit({preventDefault(){}});let put=requests.at(-2);assert.equal(put.options.method,'PUT');assert.equal(put.url,'/api/web/suggestions/'+s1.id);assert.deepEqual(Object.keys(put.body).sort(),['category','text','title']);
 run('showSuggestion(suggestionList[0])');await get('suggestionDelete').onclick();assert.ok(requests.some(r=>r.options.method==='DELETE'&&r.url==='/api/web/suggestions/'+s1.id));

 // Admin: kasutusandmed ja ettepaneku staatus/vastus
 route=()=>({status:200,data:catalog});await run(`loggedIn({user:'jyri',role:'admin',csrf:'a'})`);assert.equal(get('usageCard').hidden,false);
 route=url=>url.startsWith('/api/web/usage/summary')?{status:200,data:summary}:url==='/api/web/users'?{status:200,data:[]}:{status:404};
 get('usageFrom').value='2026-10-01';get('usageTo').value='2026-10-03';get('usageUser').value='mari';requests.length=0;
 await get('navAdmin').onclick();await flush();
 assert.equal(get('adminView').hidden,false);assert.ok(requests.some(r=>r.url==='/api/web/usage/summary?from=2026-10-01&to=2026-10-03&user=mari'),'Kokkuvõtte päring filtritega');
 const tiles=get('usageTiles').children;assert.equal(tiles.length,4);assert.deepEqual(tiles.map(t=>t.children[1].textContent),['Sündmusi','Kasutajaid','Käivitusi','Arvuteid']);assert.equal(tiles[0].children[0].textContent.replace(/\s/g,''),'1234');
 const bars=get('usageChart').children;assert.equal(bars.length,3,'Üks tulp päevas, ka andmeteta päev');assert.equal(bars[1].attrs.height,'0');assert.ok(Number(bars[2].attrs.height)>Number(bars[0].attrs.height));
 assert.equal(get('usageChart').attrs.viewBox,'0 0 30 100');assert.match(bars[2].children[0].textContent,/^2026-10-03: 834 sündmust/);
 assert.deepEqual(get('usagePages').children[0].children.map(c=>c.textContent),['Calculaator','120','3','2']);
 assert.deepEqual(get('usageTimings').children[0].children.map(c=>c.textContent),['nesting','40','5,3','9','20']);
 assert.match(get('usageErrors').children[0].children[3].textContent,/ – Ei saanud avada <fail>$/);
 assert.deepEqual(get('usageUnused').children.map(c=>c.textContent),['BtnSomething','BtnOld']);assert.equal(get('usageMessage').textContent,'Periood 2026-10-01 … 2026-10-03');
 route=()=>({status:200,data:{...summary,totals:{events:0,users:0,sessions:0,clients:0},perDay:[],pages:[],actions:[],timings:[],errors:[],versions:[],users:[],unused:[]}});
 await run('loadUsage()');assert.equal(get('usagePages').children[0].children[0].textContent,'Andmeid pole.');assert.match(get('usageMessage').textContent,/andmeid ei ole/);
 route=(url,method)=>method==='DELETE'?{status:200,data:{deleted:42}}:{status:200,data:summary};
 promptAnswer='eile';await get('usageDelete').onclick();assert.match(get('usageMessage').textContent,/^Kuupäev peab olema kujul AAAA-KK-PP/);
 assert.equal(promptDefault,'','Kustutamise kuupäeva ei pakuta ette (ei perioodi algust ega 30 päeva tagasi)');
 promptAnswer='2026-02-30';await get('usageDelete').onclick();assert.match(get('usageMessage').textContent,/^Kuupäev peab olema/,'Olematu kuupäev lükatakse tagasi');
 requests.length=0;confirmAnswer=false;promptAnswer='2026-01-01';await get('usageDelete').onclick();
 assert.match(confirmText,/kuni 31\.12\.2025 \(k\.a\), st enne 01\.01\.2026 \(2026-01-01\)/);assert.match(confirmText,/Seda ei saa tagasi võtta/);
 assert.equal(requests.filter(r=>r.options.method==='DELETE').length,0,'Kinnituseta ei kustutata');
 confirmAnswer=true;promptAnswer='';await get('usageDelete').onclick();assert.equal(requests.filter(r=>r.options.method==='DELETE').length,0,'Tühi vastus ei kustuta');
 promptAnswer='2026-01-01';await get('usageDelete').onclick();const del=requests.find(r=>r.options.method==='DELETE'&&r.url.startsWith('/api/web/usage'));
 assert.equal(del.url,'/api/web/usage?before=2026-01-01');assert.equal(del.options.headers['X-Calculaator-CSRF'],'a');assert.match(get('usageMessage').textContent,/^Kustutatud 42 sündmust/);
 route=(url,method)=>method==='PUT'?{status:200,data:{...s2,status:'planned',adminReply:'Teeme'}}:{status:200,data:[s1,s2]};
 await run('loadSuggestions()');run('showSuggestion(suggestionList[0])');
 assert.equal(get('suggestionAdminForm').hidden,false);assert.equal(get('suggestionDelete').hidden,false,'Admin kustutab iga ettepaneku');assert.equal(get('suggestionEdit').hidden,true,'Admin muudab staatust ja vastust, mitte teise teksti');
 get('suggestionAdminStatus').value='planned';get('suggestionAdminReply').value=' Teeme ';await get('suggestionAdminForm').onsubmit({preventDefault(){}});
 put=requests.find(r=>r.options.method==='PUT'&&r.url==='/api/web/suggestions/'+s1.id&&r.body.status);assert.deepEqual(put.body,{status:'planned',adminReply:'Teeme'});
 console.log('PASS: Ettepanekud (nimekiri, filtrid, hääletus, detail, uus, muutmine, kustutus, admini staatus ja vastus); kasutusandmed ainult adminile (paanid, päevatulbad, tabelid, kustutus)');
})().catch(error=>{console.error(error);process.exitCode=1;});
