// Read-only. The desktop app reserves each period locally, without a device ID.
const base='https://abacus.jasoncameron.dev/get/antonbwxp-blip.github.io/';
const firstBuild='3.1.231';
const dayKey=d=>d.toISOString().slice(0,10).replaceAll('-','');
const value=n=>n===null?'—':n.toLocaleString('en');
const el=id=>document.getElementById(id);

async function read(url){
  const res=await fetch(url,{signal:AbortSignal.timeout(7500),credentials:'omit',referrerPolicy:'no-referrer',cache:'no-store'});
  const data=await res.json();
  if(res.status===404 && data.error==='Key not found')return 0;
  if(!res.ok || !Number.isSafeInteger(data.value) || data.value<0)throw Error('Counter unavailable');
  return data.value;
}
async function count(key){
  try{return await read(base+'slapp'+key)}catch{return null}
}
async function versions(day,total){
  if(!total)return [];
  const keys=new Set([firstBuild]);
  try{
    const r=await fetch('https://api.github.com/repos/antonbwxp-blip/Singlight/releases?per_page=100',
      {signal:AbortSignal.timeout(6000),credentials:'omit',referrerPolicy:'no-referrer'});
    if(r.ok)for(const release of await r.json()){
      const tag=release.tag_name.replace(/^v/,'');
      if(/^\d+\.\d+\.\d+$/.test(tag)&&tag.localeCompare(firstBuild,'en',{numeric:true})>=0)keys.add(tag);
      if(keys.size===9)break;
    }
  }catch{ /* Unlisted builds are included in the remaining total. */ }
  const rows=await Promise.all([...keys].map(async v=>[v,await count('v'+day+'x'+v.replaceAll('.','x'))]));
  const visible=rows.filter(([,n])=>n>0).sort((a,b)=>b[1]-a[1]);
  const remaining=total-visible.reduce((sum,[,n])=>sum+n,0);
  if(remaining>0)visible.push(['Other or unknown',remaining]);
  return visible;
}
function bars(list,rows){
  const max=Math.max(1,...rows.map(([,n])=>n||0));
  for(const [label,n] of rows){
    const item=document.createElement('li'),title=document.createElement('span'),track=document.createElement('i'),
      bar=document.createElement('em'),amount=document.createElement('b');
    title.textContent=label;amount.textContent=value(n);
    bar.style.width=(100*(n||0)/max)+'%';
    track.append(bar);item.append(title,track,amount);list.append(item);
  }
}
async function show(now){
  const today=dayKey(now),month=today.slice(0,6);
  const days=Array.from({length:7},(_,i)=>new Date(now.getTime()-(6-i)*86400000));
  const [monthly,returning,...daily]=await Promise.all([count('m'+month),count('r'+month),...days.map(d=>count('d'+dayKey(d)))]);
  const active=daily.at(-1);
  if([monthly,returning,...daily].every(n=>n===null))throw Error('No data');
  const partial=[monthly,returning,...daily].includes(null);
  el('usage-status').textContent=partial?'Some counts are unavailable (—).':
    monthly||daily.some(Boolean)?'Profiles with sharing enabled · '+now.toISOString().slice(0,10):
    'No shared launches yet this month. Only builds from 3.1.231 support sharing.';
  el('active-day').textContent=value(active);
  el('active-month').textContent=value(monthly);
  el('active-return').textContent=value(returning);
  const date=new Intl.DateTimeFormat('en',{month:'short',day:'numeric',timeZone:'UTC'});
  bars(el('usage-days'),days.map((d,i)=>[date.format(d),daily[i]]));
  el('usage-data').hidden=false;
  const box=el('usage-versions');
  if(!active){box.textContent=active===null?'Today’s count is unavailable.':'No launches reported today.';return}
  box.textContent='Checking versions…';
  const rows=await versions(today,active);
  const list=document.createElement('ol');
  bars(list,rows);box.replaceChildren(list);
}
show(new Date()).catch(()=>{el('usage-status').textContent='Desktop activity is temporarily unavailable. Please try again later.'});
