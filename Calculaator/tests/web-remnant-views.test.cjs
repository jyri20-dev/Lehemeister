// Jüri 10.11: veebi „Jäägiladu” vaade väikese DOM-dublaažiga (sama raamistik mis web-shared-views.test.cjs). Ei ole brauseri- ega serveritest.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict'),path=require('node:path');
class El {
 constructor(tag='div'){this.tagName=tag;this.children=[];this.value='';this.hidden=false;this.disabled=false;this.checked=false;this.attrs={};this.events={};this.textContent='';this.className='';this.classList={toggle(){},add(){},remove(){}};}
 append(...items){this.children.push(...items);}replaceChildren(...items){this.children=items;}setAttribute(k,v){this.attrs[k]=String(v);}getAttribute(k){return this.attrs[k];}addEventListener(k,v){this.events[k]=v;}remove(){}click(){return this.onclick?.();}showModal(){this.open=true;}close(){this.open=false;}getBoundingClientRect(){return{left:0,top:0,width:1000,height:500};}setPointerCapture(){}
}
const root=path.join(__dirname,'../src/Calculaator.Server/wwwroot');const html=fs.readFileSync(path.join(root,'index.html'),'utf8');const source=fs.readFileSync(path.join(root,'app.js'),'utf8');
const els=new Map([...html.matchAll(/id="([^"]+)"/g)].map(m=>[m[1],new El()]));
// Lehe vaikimisi valik (HTML-i „selected”): staatus „Laos”.
els.get('remnantsStatus').value='laos';
const requests=[];let route=()=>({status:401});let confirmAnswer=true,confirmText='';
const context=vm.createContext({console,Number,Set,Map,Date,JSON,Array,Error,Blob,Math,String,RegExp,Object,encodeURIComponent,structuredClone,crypto:require('node:crypto').webcrypto,setTimeout:()=>0,clearTimeout(){},confirm:m=>{confirmText=m;return confirmAnswer;},prompt:()=>'',URL:{createObjectURL:()=>'/blob',revokeObjectURL(){}},
 document:{getElementById:id=>{assert.ok(els.has(id),'Unknown DOM id '+id);return els.get(id);},createElement:tag=>new El(tag),createElementNS:(_,tag)=>new El(tag),querySelectorAll:()=>[],addEventListener(){},body:new El()},window:{print(){}},
 fetch:async(url,options)=>{requests.push({url,options,body:options.body?JSON.parse(options.body):undefined});const r=route(url,options.method||'GET',options.body?JSON.parse(options.body):undefined);return{ok:r.status<400,status:r.status,text:async()=>JSON.stringify(r.data??{}),json:async()=>r.data??{},blob:async()=>new Blob(['x'])};}});
vm.runInContext(source,context);
const run=s=>vm.runInContext(s,context);const get=id=>els.get(id);const flush=async()=>{for(let i=0;i<5;i++)await new Promise(r=>setImmediate(r));};
const catalog={materials:[],machines:[],clients:[],version:'2.7.32'};
const mk=(n,extra)=>({id:'0000000'+n+'-1111-2222-3333-444444444444',number:'J-000'+n,materialKey:'S355-5',materialName:'5 mm S355',thicknessMm:5,widthMm:2900,heightMm:1500,weightKg:170.7,
 sourceProject:'Kärcher kiik',sourceBatch:'Partii 1',sourceSheet:2,sourceKey:'k',author:'mari',createdAt:'2026-11-10T08:00:00.000Z',status:'laos',location:'riiul 3',usedProject:'',usedAt:'',modifiedBy:'mari',modifiedAt:'2026-11-10T08:00:00.000Z',revision:1,...extra});
const list=[mk(3,{materialKey:'AW-3',materialName:'3 mm AW5754',thicknessMm:3,widthMm:800,heightMm:600,location:'Õue riiul'}),mk(2,{status:'kasutatud',usedProject:'Uus töö'}),mk(1)];
(async()=>{
 assert.doesNotMatch(source,/innerHTML|insertAdjacentHTML|outerHTML/,'Kasutaja teksti ei panda kunagi HTML-ina');
 await flush();route=()=>({status:200,data:catalog});
 await run(`loggedIn({user:'worker',role:'user',csrf:'w'})`);
 route=(url,method)=>url==='/api/web/remnants'&&method==='GET'?{status:200,data:structuredClone(list)}:{status:404};
 get('navRemnants').onclick();await flush();
 assert.equal(get('remnantsView').hidden,false);assert.equal(get('productionView').hidden,true);assert.equal(requests.at(-1).url,'/api/web/remnants');
 let rows=get('remnantsRows').children;assert.equal(rows.length,2,'Vaikimisi ainult laos olevad');
 let cells=rows[0].children;assert.equal(cells[0].textContent,'J-0003');assert.equal(cells[1].textContent,'3 mm AW5754');assert.equal(cells[2].textContent,'800 × 600');
 assert.equal(cells[5].children[0].value,'Õue riiul');assert.equal(cells[6].children[0].value,'laos');assert.equal(cells[8].children.length,0,'Tavakasutajal pole Kustuta nuppu');
 assert.match(cells[7].children[0].textContent,/^Kärcher kiik · leht #2 · Partii 1$/);
 assert.match(get('remnantsMessage').textContent,/^2 \/ 3 jääki · laos 4,83 m²$/);
 assert.deepEqual(get('remnantsMaterial').children.map(o=>o.value),['','AW-3','S355-5'],'Materjalid andmetest, nime järgi');
 assert.deepEqual(get('remnantsThickness').children.map(o=>o.value),['','3','5']);
 get('remnantsStatus').value='';get('remnantsStatus').onchange();assert.equal(get('remnantsRows').children.length,3);
 get('remnantsMaterial').value='S355-5';get('remnantsMaterial').onchange();assert.deepEqual(get('remnantsRows').children.map(r=>r.children[0].textContent),['J-0002','J-0001']);
 get('remnantsMaterial').value='';get('remnantsThickness').value='3';get('remnantsThickness').onchange();assert.equal(get('remnantsRows').children.length,1);
 get('remnantsThickness').value='';get('remnantsSearch').value='UUS TÖÖ';get('remnantsSearch').oninput();assert.deepEqual(get('remnantsRows').children.map(r=>r.children[0].textContent),['J-0002'],'Otsing ka kasutanud töös');
 get('remnantsSearch').value='õue';get('remnantsSearch').oninput();assert.deepEqual(get('remnantsRows').children.map(r=>r.children[0].textContent),['J-0003'],'Otsing täpitähtedega');
 get('remnantsSearch').value='';get('remnantsSearch').oninput();

 // Staatuse ja asukoha muutmine
 route=(url,method,body)=>method==='PUT'?{status:200,data:{...list[2],...body,modifiedBy:'worker'}}:{status:404};
 let row=get('remnantsRows').children.find(r=>r.children[0].textContent==='J-0001');
 row.children[6].children[0].value='maha kantud';await row.children[6].children[0].onchange();
 let put=requests.at(-1);assert.equal(put.options.method,'PUT');assert.equal(put.url,'/api/web/remnants/'+list[2].id);assert.deepEqual(put.body,{status:'maha kantud',expectedRevision:1},'Muudatus oodatud versiooniga (409 kui keegi muutis vahepeal)');assert.equal(put.options.headers['X-Calculaator-CSRF'],'w');
 assert.equal(get('remnantsMessage').textContent,'J-0001 salvestatud (Maha kantud, riiul 3).');
 row=get('remnantsRows').children.find(r=>r.children[0].textContent==='J-0001');assert.equal(row.children[6].children[0].value,'maha kantud');
 row.children[5].children[0].value='  riiul 7 ';await row.children[5].children[0].onchange();assert.deepEqual(requests.at(-1).body,{location:'riiul 7',expectedRevision:1});
 route=(url,method)=>method==='PUT'?{status:409,data:{error:'J-0003 on teise töö reserveeringus (Müür #abc123).'}}:{status:200,data:[list[0],{...list[1]},{...list[2],status:'reserveeritud',reservedFor:'Müür #abc123'}]};
 row=get('remnantsRows').children.find(r=>r.children[0].textContent==='J-0003');row.children[6].children[0].value='kadunud';await row.children[6].children[0].onchange();
 assert.equal(get('remnantsMessage').textContent,'J-0003 on teise töö reserveeringus (Müür #abc123).');assert.equal(requests.at(-1).url,'/api/web/remnants','409 järel laetakse nimekiri uuesti');
 get('remnantsStatus').value='';get('remnantsStatus').onchange();assert.match(get('remnantsRows').children.find(r=>r.children[0].textContent==='J-0001').children[7].children[1].textContent,/reserveeritud: Müür #abc123/,'Päritolus reserveerija');
 get('remnantsStatus').value='laos';get('remnantsStatus').onchange();assert.equal(get('remnantsRows').children.find(r=>r.children[0].textContent==='J-0003').children[6].children[0].value,'laos','Vea korral näidatakse serveri väärtust');

 // Admin: kustutamine kinnitusega
 route=()=>({status:200,data:catalog});await run(`loggedIn({user:'jyri',role:'admin',csrf:'a'})`);
 route=(url,method)=>method==='GET'?{status:200,data:structuredClone(list)}:method==='DELETE'?{status:200,data:{}}:{status:404};
 await run('loadRemnants()');row=get('remnantsRows').children[0];assert.equal(row.children[8].children[0].textContent,'Kustuta');
 confirmAnswer=false;requests.length=0;await row.children[8].children[0].onclick();assert.equal(requests.filter(r=>r.options.method==='DELETE').length,0,'Kinnituseta ei kustutata');
 assert.match(confirmText,/Maha kantud/);
 confirmAnswer=true;await row.children[8].children[0].onclick();const del=requests.find(r=>r.options.method==='DELETE');assert.equal(del.url,'/api/web/remnants/'+list[0].id);assert.equal(del.options.headers['X-Calculaator-CSRF'],'a');
 assert.equal(get('remnantsMessage').textContent,'Jääk J-0003 kustutatud.');
 route=()=>({status:200,data:[]});await run('loadRemnants()');assert.match(get('remnantsMessage').textContent,/^Ladu on tühi/);
 console.log('PASS: Jäägiladu (laos vaikimisi, filtrid materjal/paksus/staatus/otsing, asukoha ja staatuse muutmine, viga, kustutamine ainult adminile kinnitusega)');
})().catch(error=>{console.error(error);process.exitCode=1;});
