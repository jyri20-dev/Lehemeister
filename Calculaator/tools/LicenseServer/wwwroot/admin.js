'use strict';
const $=id=>document.getElementById(id);
let bearer='',challenge='',sessionEnd=0,unlocked=false,history=[],lastLicense=null,busy=false,devices=[],requestsList=[],status=null;
const message=(text,type='')=>{$('message').textContent=text;$('message').className=type;};
function controls(){document.querySelectorAll('button').forEach(b=>b.disabled=busy||(b.hasAttribute('data-unlocked')&&!unlocked));}
// Jüri 09.11 (1.4.0): API aadress ühes kohas. DSM-i sees (/webman/3rdparty/…, ka QuickConnect) käib kõik läbi api.cgi:
// DSM-i administraatori seanss (küpsis + SynoToken) ja halduri seansivõti päises X-Calc-Auth. HTTPS-domeenil otse nagu varem.
const DSM=location.pathname.includes('/webman/3rdparty/');
let synoToken='';
async function dsmSession(){if(!DSM)return;try{const r=await fetch('/webman/login.cgi',{credentials:'same-origin',redirect:'error'});const j=await r.json();if(typeof j.SynoToken==='string')synoToken=j.SynoToken;}catch{}
  if(!synoToken){try{synoToken=String(window.parent.SYNO.SDS.Session.SynoToken||'');}catch{}}
  if(!synoToken)throw Error('DSM-i seanssi ei leitud. Logi DSM-i sisse ja ava rakendus uuesti.');}
// 1.4.1: SynoToken nii päises kui päringus. api.cgi vastab alati HTTP 200 ja tegelik olek on päises X-Calc-Status;
// X-Calc-Cgi puudumine tähendab, et vastas DSM-i veebiserver ise (siis näidatakse olek, Server-päis ja lühike väljavõte).
// Kui DSM blokeerib POST-i 3rdparty CGI-le, minnakse üle GET-tunnelile (m=POST&b=base64url), kuni 6 KB.
const TUNNEL_MAX=6144;
let postTunnel=false;
function apiUrl(path,extra=''){return DSM?'api.cgi?p='+encodeURIComponent(path)+extra+'&SynoToken='+encodeURIComponent(synoToken):path;}
function authHeaders(){return DSM?{'X-SYNO-TOKEN':synoToken,...(bearer?{'X-Calc-Auth':bearer}:{})}:(bearer?{'Authorization':'Bearer '+bearer}:{});}
function b64url(text){let binary='';for(const byte of new TextEncoder().encode(text))binary+=String.fromCharCode(byte);return btoa(binary).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');}
function fromCgi(response){return response.headers.get('X-Calc-Cgi')!==null;}
function statusOf(response){const value=Number(response.headers.get('X-Calc-Status'));return Number.isInteger(value)&&value>=100&&value<600?value:response.status;}
async function send(path,body,forcePost=false){
  const json=body===undefined?undefined:JSON.stringify(body);
  if(DSM&&json!==undefined&&postTunnel&&!forcePost){
    if(new TextEncoder().encode(json).length>TUNNEL_MAX)throw Error('DSM ei luba siin POST-päringuid ja andmed on GET-tunneli jaoks liiga suured (üle 6 KB). Võtmehoidla impordiks kasuta HTTPS-domeeni või kohtvõrku.');
    return fetch(apiUrl(path,'&m=POST&b='+b64url(json)),{method:'GET',headers:authHeaders(),credentials:'same-origin',redirect:'error'});
  }
  return fetch(apiUrl(path),{method:json===undefined?'GET':'POST',headers:{...(json===undefined?{}:{'Content-Type':'application/json'}),...authHeaders()},body:json,credentials:DSM?'same-origin':'omit',redirect:'error'});
}
async function failure(response,status){
  const text=await response.text().catch(()=>'');let info=null;try{info=JSON.parse(text);}catch{}
  if(info&&typeof info.message==='string'&&info.message)return Error(info.message);
  if(status===429)return Error('Liiga palju päringuid. Oota enne uuesti proovimist.');
  const snippet=text.replace(/<[^>]*>/g,' ').replace(/[^\p{L}\p{N}\p{P}\p{Zs}]/gu,' ').replace(/\s+/g,' ').trim().slice(0,150);
  const server=response.headers.get('Server');
  const who=DSM&&!fromCgi(response)?', vastas DSM-i veebiserver, mitte paketi skript'+(server?' (Server: '+server+')':''):(server?', Server: '+server:'');
  return Error('Päring ebaõnnestus ('+status+who+')'+(snippet?': '+snippet:'.'));
}
async function api(path,body){
  let response=await send(path,body),status=statusOf(response);
  if(DSM&&body!==undefined&&!postTunnel&&!fromCgi(response)&&(response.status===403||response.status===405)){postTunnel=true;response=await send(path,body);status=statusOf(response);}
  if(status<200||status>=300){if(status===401&&bearer){reset();throw Error('Haldusseanss aegus. Logi uuesti sisse.');}throw await failure(response,status);}
  return response.json();
}
async function run(action){if(busy)return;busy=true;controls();try{await action();}catch(error){message(error.message,'error');}finally{busy=false;controls();}}
function onForm(id,action){$(id).addEventListener('submit',event=>{event.preventDefault();run(action);});}
function reset(){bearer='';challenge='';sessionEnd=0;unlocked=false;history=[];lastLicense=null;$('workspace').hidden=true;$('login').hidden=false;$('logout').hidden=true;$('verify-code').hidden=true;$('new-token').value='';$('new-license').hidden=true;$('requests').replaceChildren();$('history').replaceChildren();devices=[];requestsList=[];status=null;for(const id of ['ov-requests','ov-devices','ov-licenses'])$(id).replaceChildren();tab('overview');$('owner-name').textContent='Halduri sisselogimine';document.querySelectorAll('input[type=password]').forEach(i=>i.value='');}
function date(value){return value.startsWith('9999')?'Tähtajatu':new Date(value).toLocaleDateString('et-EE');}
function expiry(id){const value=$(id).value;if(!value)throw Error('Vali kehtivusaeg.');const until=new Date(value+'T00:00:00Z');until.setUTCDate(until.getUTCDate()+1);if(!Number.isFinite(until.getTime())||until<=new Date())throw Error('Kehtivusaeg peab olema tulevikus.');return until.toISOString();}
function download(name,content,type='application/octet-stream'){const url=URL.createObjectURL(new Blob([content],{type}));const link=document.createElement('a');link.href=url;link.download=name;link.click();setTimeout(()=>URL.revokeObjectURL(url),1000);}
function licenseFile(license){download('Calculaator-litsents.callicense',JSON.stringify({Format:'CalculaatorLicense/1',Email:license.email,Token:license.token},null,2),'application/json');}
function cell(row,text,kind=''){const td=document.createElement('td');td.textContent=text;if(kind)td.className=kind;row.append(td);return td;}
function actionButton(parent,label,action,needsKey=false){const button=document.createElement('button');button.type='button';button.className='table-button';button.textContent=label;if(needsKey)button.setAttribute('data-unlocked','');button.addEventListener('click',()=>run(action));parent.append(button);}
function empty(body,columns,text){const row=document.createElement('tr');const td=cell(row,text,'empty');td.colSpan=columns;body.append(row);}
function tab(name){document.querySelectorAll('[id^=tab-]').forEach(p=>p.hidden=p.id!=='tab-'+name);document.querySelectorAll('[data-tab]').forEach(b=>b.classList.toggle('selected',b.dataset.tab===name));}
function vaultBadge(){const badge=$('vault-badge');badge.textContent=unlocked?'Võtmehoidla avatud':'Võtmehoidla lukus';badge.classList.toggle('ready',unlocked);$('request-hint').hidden=unlocked;renderVault();controls();}
async function health(){const h=await api('/health');$('vault-state').textContent=h.vaultExists?'NAS-is on väljaandja võtmehoidla olemas. Ava see parooliga.':'NAS-is ei ole veel võtmehoidlat. Impordi senine hoidla või loo esimene võti.';$('first-vault').hidden=h.vaultExists;$('smtp-state').textContent=h.smtpConfigured?'SMTP-parool on NAS-is seadistatud. Saatja: licens@portfoolio.eu.':'SMTP-parool on NAS-is seadistamata. Kontrolli paigaldust.';return h;}
function renderHistory(){const body=$('history');body.replaceChildren();const search=$('search').value.trim().toLowerCase();const items=history.filter(l=>l.email.toLowerCase().includes(search));for(const item of items){const row=document.createElement('tr');cell(row,item.email);const device=cell(row,item.device?'Üks arvuti':'Meiliaadress');if(item.device){const small=document.createElement('small');small.className='mono';small.textContent=item.device;device.append(small);}cell(row,date(item.expires));cell(row,date(item.issued));const actions=cell(row,'');actionButton(actions,'Laadi alla',async()=>licenseFile(item));actionButton(actions,'Kopeeri',async()=>{await navigator.clipboard.writeText(item.token);message('Litsentsivõti kopeeritud.','success');});body.append(row);}if(!items.length)empty(body,5,'Väljastatud litsentse ei leitud.');}
// Jüri 09.11 „Ülevaade”: ainult lugemine; tekst alati textContent kaudu (andmed tulevad arvutitelt ja taotlustest).
const DAY=86400000;
function licenseState(expires){if(String(expires).startsWith('9999'))return['Kehtib (tähtajatu)','ok'];const left=new Date(expires).getTime()-Date.now();if(!Number.isFinite(left))return['Teadmata','muted'];if(left<=0)return['Aegunud','bad'];if(left<=30*DAY)return['Aegub '+Math.max(1,Math.ceil(left/DAY))+' p pärast','warn'];return['Kehtib','ok'];}
function shortDevice(device){return device?device.slice(0,8)+'…'+device.slice(-4):'';}
function ago(value){const ms=Date.now()-new Date(value).getTime();if(!Number.isFinite(ms))return '';const minutes=Math.round(ms/60000);if(minutes<1)return 'just praegu';if(minutes<60)return minutes+' min tagasi';const hours=Math.round(minutes/60);return hours<48?hours+' h tagasi':Math.round(hours/24)+' p tagasi';}
function dateTime(value){const d=new Date(value);return Number.isFinite(d.getTime())?d.toLocaleString('et-EE',{dateStyle:'short',timeStyle:'short'}):'';}
function uptime(seconds){const d=Math.floor(seconds/86400),h=Math.floor(seconds%86400/3600),m=Math.floor(seconds%3600/60);return 'Töötab '+(d?d+' p ':'')+(d||h?h+' h ':'')+m+' min';}
function tokenLicenseId(token){try{const part=String(token).split('.')[1].replace(/-/g,'+').replace(/_/g,'/');const json=JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(part.padEnd(Math.ceil(part.length/4)*4,'=')),c=>c.charCodeAt(0))));return typeof json.LicenseId==='string'?json.LicenseId:'';}catch{return '';}}
function pill(parent,text,kind){const span=document.createElement('span');span.className='pill '+kind;span.textContent=text;parent.append(span);return span;}
function small(parent,text,kind=''){const item=document.createElement('small');item.textContent=text;if(kind)item.className=kind;parent.append(item);return item;}
function renderVault(){if(!status)return;$('ov-vault').textContent=!status.vaultExists?'Puudub':unlocked?'Avatud':'Lukus';$('ov-key').textContent=!status.vaultExists?'Impordi või loo hoidla seadete vaates.':status.publicKeyKnown?'Avalik kontrollvõti on NAS-is teada.':'Ava hoidla korra, siis kontrollitakse arvutite teateid allkirjaga.';}
function renderOverview(){
 $('online-count').textContent=devices.filter(d=>d.online).length;$('device-total').textContent='Teadaolevaid arvuteid: '+devices.length;
 const states=history.map(l=>licenseState(l.expires)[1]);$('expiring-count').textContent=states.filter(s=>s==='warn').length;$('expired-total').textContent='Aegunud: '+states.filter(s=>s==='bad').length;
 if(status){$('ov-smtp').textContent=status.smtpConfigured?'Seadistatud':'Seadistamata';$('ov-version').textContent='Versioon '+status.version;$('ov-uptime').textContent=uptime(status.uptimeSeconds);}
 renderVault();
 const pending=requestsList.filter(r=>r.state==='pending');$('ov-pending-count').textContent=pending.length;
 let body=$('ov-requests');body.replaceChildren();
 for(const request of pending){const row=document.createElement('tr');const who=cell(row,request.email);if(request.note)small(who,request.note);cell(row,shortDevice(request.device),'mono').title=request.device;cell(row,date(request.created));actionButton(cell(row,''),'Kinnita või lükka tagasi →',async()=>tab('requests'));body.append(row);}
 if(!pending.length)empty(body,4,'Ootel taotlusi pole.');
 body=$('ov-devices');body.replaceChildren();const seen=new Map();
 for(const device of devices){if(device.licenseId&&!(seen.get(device.licenseId)>=new Date(device.lastSeen)))seen.set(device.licenseId,new Date(device.lastSeen));
  const row=document.createElement('tr');const name=cell(row,device.computer||'(nimetu arvuti)');small(name,shortDevice(device.device),'mono').title=device.device;cell(row,device.user||'–');cell(row,device.appVersion||'–');
  const license=cell(row,device.email||'–');small(license,(device.licenseType==='email'?'Meilipõhine':'Arvutipõhine')+' · kehtib kuni '+date(device.licenseExpires));
  const last=cell(row,dateTime(device.lastSeen));small(last,ago(device.lastSeen));
  const state=cell(row,'');pill(state,device.online?'Võrgus':'Ammu nähtud',device.online?'ok':'muted');if(licenseState(device.licenseExpires)[1]==='bad')pill(state,'Litsents aegunud','bad');body.append(row);}
 if(!devices.length)empty(body,6,'Ükski arvuti pole veel teatanud. Arvutid ilmuvad pärast uuendatud Calculaatori käivitamist.');
 body=$('ov-licenses');body.replaceChildren();
 for(const item of history){const row=document.createElement('tr');cell(row,item.email);const bound=cell(row,item.device?shortDevice(item.device):'Meiliaadress',item.device?'mono':'');if(item.device)bound.title=item.device;cell(row,date(item.issued));cell(row,date(item.expires));const [text,kind]=licenseState(item.expires);pill(cell(row,''),text,kind);const when=seen.get(tokenLicenseId(item.token));cell(row,when?ago(when):'–');body.append(row);}
 if(!history.length)empty(body,6,'Väljastatud litsentse pole veel.');
}
async function refresh(){if(!bearer)return;const [requests,licenses,connected,service]=await Promise.all([api('/activation/requests'),api('/licenses/history'),api('/licenses/devices'),api('/owner/status')]);history=licenses;requestsList=requests;devices=connected;status=service;$('pending-count').textContent=requests.filter(r=>r.state==='pending').length;$('issued-count').textContent=licenses.length;$('active-count').textContent=licenses.filter(l=>new Date(l.expires)>new Date()).length;
 const body=$('requests');body.replaceChildren();for(const request of requests){const row=document.createElement('tr');const who=cell(row,request.email);if(request.note){const note=document.createElement('small');note.textContent=request.note;who.append(note);}cell(row,request.device,'mono');cell(row,date(request.created));cell(row,{pending:'Ootel',approved:'Kinnitatud',rejected:'Tagasi lükatud'}[request.state]||request.state);const actions=cell(row,'');if(request.state==='pending'){actionButton(actions,'Kinnita',async()=>{await api('/activation/approve',{id:request.id,expires:expiry('approval-until')});await refresh();message('Taotlus kinnitatud. Calculaator saab litsentsi NAS-ist kätte.','success');},true);actionButton(actions,'Lükka tagasi',async()=>{const reason=prompt('Tagasilükkamise põhjus (kuni 300 märki):','Haldur ei kinnitanud taotlust.');if(reason===null)return;await api('/activation/reject',{id:request.id,reason});await refresh();message('Taotlus tagasi lükatud.');});}body.append(row);}if(!requests.length)empty(body,5,'Taotlusi pole veel saabunud.');renderHistory();renderOverview();controls();
}
onForm('send-code',async()=>{if(!DSM&&location.protocol!=='https:'&&!['localhost','127.0.0.1'].includes(location.hostname))throw Error('Haldusse sisselogimiseks kasuta HTTPS-aadressi või ava haldus DSM-i peamenüüst.');if(DSM)await dsmSession();reset();const result=await api('/owner/code',{email:$('owner-email').value});challenge=result.id;$('verify-code').hidden=false;$('code').focus();message('Kontrollkood saadetud valitud halduri meilile.','success');});
function startSession(result){bearer=result.token;sessionEnd=new Date(result.expires).getTime();challenge='';$('code').value='';$('login').hidden=true;$('workspace').hidden=false;$('logout').hidden=false;$('owner-name').textContent=result.email;}
onForm('verify-code',async()=>{if(!challenge)throw Error('Telli esmalt kontrollkood.');const result=await api('/owner/verify',{id:challenge,code:$('code').value});startSession(result);await health();await refresh();message('Haldur kinnitatud. Litsentside väljastamiseks ava võtmehoidla seadete vaates.','success');});
// 1.4.1 (Jüri 09.11): DSM-i sees kinnitatud administraator siseneb ilma meilikoodita (api.cgi → /owner/dsm).
// Võtmehoidla parool jääb privaatvõtme avamiseks kohustuslikuks – lukus hoidla korral avaneb kohe selle väli.
async function enterWithDsm(){
  await dsmSession();
  const result=await api('/dsm/session');
  startSession(result);await health();await refresh();
  if(status&&status.vaultExists&&!unlocked){tab('settings');$('vault-password').focus();message('Sisenesid DSM-i kontoga ('+result.email.replace(/^DSM: /,'')+'). Litsentside väljastamiseks ava võtmehoidla parooliga.','success');}
  else message('Sisenesid DSM-i kontoga ('+result.email.replace(/^DSM: /,'')+').','success');
}
// Ühenduse kontroll (DSM-i sees): GET /dsm/diag ja POST-proov /dsm/ping; vajadusel lülitab sisse GET-tunneli.
async function connectionCheck(){
  const list=$('check-results');list.replaceChildren();
  const line=(ok,text)=>{const item=document.createElement('li');item.className=ok?'check-ok':'check-bad';item.textContent=(ok?'✓ ':'✗ ')+text;list.append(item);return ok;};
  try{await dsmSession();line(true,'DSM-i seanss ja SynoToken leitud.');}catch(error){line(false,error.message);return false;}
  let admin=false;
  try{
    const response=await send('/dsm/diag');
    if(!fromCgi(response))line(false,'GET api.cgi: vastas DSM-i veebiserver ('+response.status+(response.headers.get('Server')?', '+response.headers.get('Server'):'')+'), mitte paketi skript.');
    else{const d=await response.json();
      line(d.token,'SynoToken jõudis skriptini.');line(!!d.user,'DSM-i kasutaja: '+(d.user||'puudub'));admin=line(d.admin,'Administraator: '+(d.admin?'jah':'ei'));
      line(true,'Skript töötab kasutajana: '+(d.runAs||'?')+' (api.cgi '+d.cgi+').');line(d.bridgeSecretReadable,'DSM-i silla saladus loetav: '+(d.bridgeSecretReadable?'jah':'ei'));
      line(d.backendHealth==='200','Litsentsiteenus /health: '+d.backendHealth);}
  }catch(error){line(false,'GET api.cgi: '+error.message);}
  try{
    const response=await send('/dsm/ping',{probe:1},true);
    if(fromCgi(response)&&statusOf(response)===200){postTunnel=false;line(true,'POST jõuab skriptini.');}
    else if(fromCgi(response)){line(false,'POST-proov: '+(await failure(response,statusOf(response))).message);}
    else{line(false,'POST blokeeritud ('+response.status+(response.headers.get('Server')?', '+response.headers.get('Server'):'')+'). Kasutan GET-tunnelit.');postTunnel=true;
      const tunnel=await send('/dsm/ping',{probe:1});line(fromCgi(tunnel)&&statusOf(tunnel)===200,'GET-tunnel (kuni 6 KB): '+(fromCgi(tunnel)&&statusOf(tunnel)===200?'töötab':'ei tööta ('+tunnel.status+')'));}
  }catch(error){line(false,'POST-proov: '+error.message);}
  return admin;
}
onForm('unlock',async()=>{try{await api('/vault/unlock',{password:$('vault-password').value});unlocked=true;if(status)status.publicKeyKnown=true;vaultBadge();message('Võtmehoidla avatud. Saad taotlusi kinnitada ja litsentse väljastada.','success');}finally{$('vault-password').value='';}});
onForm('import-vault',async()=>{try{const file=$('vault-file').files[0];if(!file||file.size>16000)throw Error('Vali sobiv krüpteeritud võtmehoidla fail (kuni 16 KB).');const bytes=new Uint8Array(await file.arrayBuffer());await api('/vault/import',{vault:btoa(String.fromCharCode(...bytes)),password:$('import-password').value});if(status){status.vaultExists=true;status.publicKeyKnown=true;renderVault();}await health();message('Senine hoidla imporditud. Ava see parooliga.','success');}finally{$('import-password').value='';$('vault-file').value='';}});
onForm('create-vault',async()=>{try{if($('create-password').value!==$('confirm-password').value)throw Error('Paroolid ei ühti.');if(!confirm('Loo uus võti ainult siis, kui varasemat hoidlat pole. Calculaator tuleb selle avaliku võtmega uuesti ehitada. Kas jätkad?'))return;await api('/vault/create',{password:$('create-password').value});unlocked=true;if(status){status.vaultExists=true;status.publicKeyKnown=true;}vaultBadge();await health();message('Esimene hoidla loodud. Laadi avalik võti alla, lisa see Calculaatori lähtekoodi ja ehita programm uuesti.','success');}finally{$('create-password').value='';$('confirm-password').value='';}});
onForm('issue',async()=>{const email=$('recipient').value.trim(),device=$('bind-device').checked?$('device').value.trim().toUpperCase():null;if(device&&!/^[A-F0-9]{64}$/.test(device)||device==='')throw Error('Sisesta 64-märgiline arvuti tunnus.');const result=await api('/licenses/issue',{email,device,expires:$('unlimited').checked?'9999-12-31T23:59:59.9999999+00:00':expiry('until')});lastLicense={email,token:result.token};$('new-token').value=result.token;$('new-license').hidden=false;await refresh();message('Litsents väljastatud. Saad alla laadida faili või kopeerida võtme.','success');});
$('logout').addEventListener('click',()=>run(async()=>{try{await api('/owner/logout',{});}finally{reset();message('Välja logitud.');}}));
$('lock-vault').addEventListener('click',()=>run(async()=>{await api('/vault/lock',{});unlocked=false;vaultBadge();message('Võtmehoidla lukustatud.');}));
$('refresh').addEventListener('click',()=>run(refresh));
$('search').addEventListener('input',renderHistory);
$('unlimited').addEventListener('change',()=>{$('until').disabled=$('unlimited').checked;$('until').required=!$('unlimited').checked;});
$('bind-device').addEventListener('change',()=>{$('device').disabled=!$('bind-device').checked;});
$('new-copy').addEventListener('click',()=>run(async()=>{if(lastLicense){await navigator.clipboard.writeText(lastLicense.token);message('Võti kopeeritud.','success');}}));
$('new-download').addEventListener('click',()=>{if(lastLicense)licenseFile(lastLicense);});
$('copy-address').addEventListener('click',()=>run(async()=>{const address=$('connection-address').value;if(!address)throw Error('HTTPS-domeen on seadistamata. Arvutid vajavad NAS-i teenuseni teed (LAN, VPN või HTTPS-domeen).');await navigator.clipboard.writeText(address);message('Ühendusaadress kopeeritud.','success');}));
for(const [id,path,name] of [['backup','/vault/backup','Calculaator-issuer.keyvault'],['public-key','/vault/public-key','issuer-public-key.pem']]){$(id).addEventListener('click',()=>run(async()=>{const response=await send(path);if(statusOf(response)!==200)throw Error('Ava võtmehoidla ja kontrolli seansi kehtivust.');download(name,await response.blob());}));}
document.querySelectorAll('[data-tab]').forEach(b=>b.addEventListener('click',()=>tab(b.dataset.tab)));
document.querySelectorAll('[data-goto]').forEach(b=>b.addEventListener('click',()=>tab(b.dataset.goto)));
const nextYear=new Date();nextYear.setFullYear(nextYear.getFullYear()+1);for(const id of ['until','approval-until'])$(id).value=nextYear.toISOString().slice(0,10);
$('connection-address').value=DSM?'':location.origin;controls();
if(DSM){
  document.body.classList.add('in-dsm');document.querySelectorAll('[data-web-only]').forEach(e=>e.hidden=true);
  $('dsm-login').hidden=false;$('dsm-check').hidden=false;
  $('dsm-enter').addEventListener('click',()=>run(enterWithDsm));
  $('run-check').addEventListener('click',()=>run(connectionCheck));
  // Algus: ühenduse kontroll (valib POST-i või GET-tunneli), siis sisenemine DSM-i kontoga; tõrke korral meilikoodiga sisselogimine.
  run(async()=>{
    message('Kontrollin DSM-i ühendust…');
    await connectionCheck();
    try{const c=await api('/dsm/config');$('connection-address').value=c.adminUrl||'';$('connection-address').placeholder='HTTPS-domeen on seadistamata (vt juhend)';}catch{}
    try{await enterWithDsm();}
    catch(error){$('dsm-check').open=true;await health().catch(()=>{});message('DSM-i kontoga sisenemine ebaõnnestus: '+error.message+' Vaata „Ühenduse kontroll” või logi sisse meilikoodiga.','error');}
  });
}else{
  health().then(()=>message('Teenuse ühendus töötab. Logi haldurina sisse.')).catch(()=>message('NAS-i teenuse ühendust ei saanud kontrollida.','error'));
}
setInterval(()=>{if(bearer&&Date.now()>=sessionEnd){reset();message('30-minutiline haldusseanss aegus. Logi uuesti sisse.');}},15000);
