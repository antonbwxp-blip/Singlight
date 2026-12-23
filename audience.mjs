import {channels,campaigns,countries,links,exclusionKey} from './traffic.mjs?v=4';

const byId=id=>document.getElementById(id);
const exclude=byId('exclude-browser');
const message=byId('exclusion-status');
function preference(save){
  try{
    if(save){
      if(exclude.checked)localStorage.setItem(exclusionKey,'1');
      else localStorage.removeItem(exclusionKey);
    }
    exclude.checked=localStorage.getItem(exclusionKey)==='1';
    exclude.disabled=false;
    message.textContent=exclude.checked?'Excluded on this browser. Reload any Singlight tabs already open.':'The site still respects browser privacy signals.';
  }catch{
    exclude.checked=false;
    exclude.disabled=true;
    message.textContent='Browser storage unavailable. Use ?preview=1 on each page for an uncounted check.';
  }
}
preference(false);
exclude.addEventListener('change',()=>preference(true));
const number=n=>n.toLocaleString('en');
const regions=new Intl.DisplayNames('en',{type:'region'});
const sourceNames={...channels,...campaigns,internal:'Within Singlight'};
const countryNames=Object.fromEntries(Array.from(countries,k=>[k,k==='ZZ'?'Unknown country':regions.of(k)]));
const chooser=byId('breakdown');
const names={from:sourceNames,country:countryNames,link:links};
const option=byId('tag');
const url=byId('tag-url');
for(const [key,label] of Object.entries({...campaigns,...channels})){
  if(!['direct','other'].includes(key))option.add(new Option(label,key));
}
function tag(){
  const link=new URL('./',location.href);
  link.searchParams.set('src',option.value);
  url.value=link.href;
  byId('copy-result').textContent='';
}
tag();
option.addEventListener('change',tag);
byId('copy-tag').addEventListener('click',async()=>{
  try{await navigator.clipboard.writeText(url.value);byId('copy-result').textContent='Copied'}
  catch{url.select();byId('copy-result').textContent='Select Copy to copy the link.'}
});

function render(data){
  const {counts,updated}=data;
  const value=id=>Number.isSafeInteger(counts[id])&&counts[id]>0?counts[id]:0;
  const type=chooser.value;
  const isLink=type==='link';
  const rows=Object.entries(names[type]).map(([k,name])=>({
    name,n:value(type+'-'+k),clicks:isLink?0:value('download'+type+'-'+k)
  })).filter(r=>r.n||r.clicks).sort((a,b)=>b.n-a.n||b.clicks-a.clicks||a.name.localeCompare(b.name));
  const total=rows.reduce((s,r)=>s+r.n,0);
  const table=byId('ranking');
  table.hidden=!rows.length;
  table.tHead.rows[0].cells[0].textContent={country:'Country',from:'Source',link:'Link'}[type];
  table.tHead.rows[0].cells[1].textContent=isLink?'Clicks':'Entries';
  table.tHead.rows[0].cells[2].hidden=isLink;
  const body=table.tBodies[0];
  body.replaceChildren();
  for(const r of rows){
    const row=body.insertRow();
    const label=row.insertCell();
    label.textContent=r.name;
    const bar=document.createElement('span');
    bar.className='bar';
    bar.style.width=(100*r.n/(rows[0].n||1))+'%';
    label.append(bar);
    row.insertCell().textContent=number(r.n);
    if(!isLink)row.insertCell().textContent=number(r.clicks);
  }
  byId('summary').textContent=rows.length?
    number(total)+(isLink?' link clicks':' entries')+' · '+number(value('link-windows'))+' Windows ZIP clicks':
    updated?'No '+(isLink?'link clicks':'entries')+' recorded yet.':'Waiting for the first traffic report.';
  byId('explain').textContent={
    from:'An entry is a page load from outside Singlight or with no visible referrer. Tagged links take priority. Windows clicks after browsing another Singlight page appear under Within Singlight.',
    country:'Countries are estimated from the network connection. VPNs can change the result. Blocked or unfinished lookups appear as unknown.',
    link:'Each click on a tracked link counts once, including repeat clicks. A Windows ZIP click can happen without a completed download. GitHub also counts downloads from outside this site.'
  }[type];
}
async function report(){
  try{
    const response=await fetch('audience.json',{cache:'no-cache'});
    if(!response.ok)throw Error();
    const data=await response.json();
    if(!data?.counts)throw Error();
    render(data);
    chooser.addEventListener('change',()=>render(data));
    chooser.disabled=false;
    byId('freshness').textContent='Since 21 Dec 2026 · Checked every six hours'+(data.updated?' · Last change '+new Date(data.updated).toLocaleString('en-GB',{dateStyle:'medium',timeStyle:'short',timeZone:'UTC'})+' UTC':'');
  }catch{byId('summary').textContent='Traffic report temporarily unavailable. Please try again later.'}
}
report();
