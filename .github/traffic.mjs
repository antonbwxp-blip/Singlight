import {channels,campaigns,countries,links,counter} from '../traffic.mjs';
import {setTimeout as delay} from 'node:timers/promises';
import {readFile,writeFile} from 'node:fs/promises';

const previous=JSON.parse(await readFile('audience.json','utf8'));
const counts={...previous.counts};
let failures=0, last=0, success=0;
async function read(type,key){
  const id=type+'-'+key;
  // Abacus allows 30 requests per IP per 10 seconds. Keep the snapshot below 23.
  for(let attempt=0;attempt<2;attempt++){
    await delay(Math.max(0,last+470-Date.now()));
    last=Date.now();
    try{
      const res=await fetch(counter('get',type,key),{signal:AbortSignal.timeout(6000)});
      if(res.status===429){await res.body?.cancel();await delay(11500);continue}
      const body=await res.json();
      if(res.status===404 && body.error==='Key not found' && !counts[id]){success++;return 0}
      if(res.ok && Number.isSafeInteger(body.value) && body.value>=0){
        if(body.value)counts[id]=Math.max(counts[id]||0,body.value);
        success++;
        return counts[id]||0;
      }
    }catch{}
    await delay(1200);
  }
  console.warn('::warning::Could not refresh '+id);
  if(++failures>=8)throw Error('Counters unavailable. Keeping previous snapshot.');
  return counts[id]||0;
}
// Check a known counter first, so an outage doesn't look like zero traffic.
const check=await fetch('https://abacus.jasoncameron.dev/get/antonbwxp-blip.github.io/singlightviews',{signal:AbortSignal.timeout(12000)});
if(!check.ok||!Number.isSafeInteger((await check.json()).value))throw Error('Counter service unavailable');
for(const key of Object.keys(links))await read('link',key);
for(const key of [...Object.keys(channels),...Object.keys(campaigns)]){
  const n=await read('from',key);
  if(n||counts['downloadfrom-'+key])await read('downloadfrom',key);
}
await read('downloadfrom','internal');
for(const key of countries){
  const n=await read('country',key);
  if(n||key==='ZZ'||counts['downloadcountry-'+key])await read('downloadcountry',key);
}
console.log('Read',success,'categories with',failures,'temporary errors.');
if(!previous.updated||JSON.stringify(counts)!==JSON.stringify(previous.counts)){
  await writeFile('audience.json',JSON.stringify({since:previous.since,updated:new Date().toISOString(),counts},null,2)+'\n');
}
