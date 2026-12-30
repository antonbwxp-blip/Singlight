import assert from 'node:assert/strict';
import {classify,destination,measure,counter,countries,countable} from '../traffic.mjs';
import {readFile} from 'node:fs/promises';
const root='https://antonbwxp-blip.github.io/Singlight/';
const page=new URL(root);
const app='https://github.com/antonbwxp-blip/Singlight/releases/download/v3.1.11/Singlight-Studio-3.1.11-Web-Windows-x64.zip';
const ref='https://l.facebook.com/redirect?private-data';
assert.equal(classify(page,ref),'facebook');
assert.equal(classify(new URL(root+'?src=fb04'),ref),'fb04');
assert.equal(classify(new URL(root+'?src=fb04'),root+'about.html'),'internal');
assert.equal(classify(new URL(root+'?utm_source=youtube'),''),'youtube');
assert.equal(classify(new URL(root+'?src=private-data'),''),'direct');
assert.equal(classify(new URL(root+'?fbclid=private-data'),''),'facebook');
assert.equal(classify(page,'https://notfacebook.com'),'other');
assert.equal(classify(page,'https://www.google.com.br/search?q=something'),'google');
assert.equal(classify(page,'https://github.com/antonbwxp-blip/'),'github');
assert.equal(classify(page,'https://www.linkedin.com/'),'linkedin');
assert.equal(classify(page,'https://youtu.be/abc'),'youtube');
assert.equal(destination(new URL(app)),'windows');
assert.equal(destination(new URL(app.replace('-Web-', '-'))),undefined);
assert.equal(destination(new URL(app.replace('Web-Windows-x64','Source'))),'source');
assert.equal(destination(new URL(app.replace('github.com','example.com'))),undefined);
assert.equal(destination(new URL('https://www.linkedin.com/in/anton-rogachevski-79a778129/')),'linkedin');
assert.equal(destination(new URL(root+'#learn')),'lesson');
assert.equal(countries.size,251);
assert.throws(()=>counter('hit','country','private-data'));
assert.throws(()=>counter('hit','link','constructor'));
assert.throws(()=>counter('hit','from','private-data'));
const click=(href=app)=>({isTrusted:true,button:0,type:'click',target:{closest:()=>({href})}});
async function simulate(url,referrer,online=true){
  const requests=[],listeners={};
  const doc={referrer,querySelector:()=>true,addEventListener:(name,fn)=>listeners[name]=fn};
  measure(new URL(url),doc,async (endpoint,options)=>{
    assert.equal(options.credentials,'omit');
    assert.equal(options.referrerPolicy,'no-referrer');
    assert.equal(options.keepalive,true);
    assert(!endpoint.includes('private-data'));
    if(endpoint==='https://api.country.is/'){
      if(!online)throw Error('offline');
      return {ok:true,json:async()=>({country:'IE',ip:'private-data'})};
    }
    requests.push(endpoint.split('/').pop());
  });
  await new Promise(r=>setImmediate(r));
  return {requests,listeners};
}
const a=await simulate(root+'?src=fb04&fbclid=private-data',ref);
a.listeners.click(click());
a.listeners.click({...click(),isTrusted:false});
a.listeners.click({...click(),defaultPrevented:true});
a.listeners.auxclick({...click(),button:2,type:'auxclick'});
a.listeners.auxclick({...click(root+'#learn'),button:1,type:'auxclick'});
assert.deepEqual(a.requests,['sl26fromfb04','sl26countryie','sl26linkwindows','sl26downloadfromfb04','sl26downloadcountryie','sl26linklesson']);
const b=await simulate(root,root+'about.html');
b.listeners.click(click());
assert.deepEqual(b.requests,['sl26linkwindows','sl26downloadfrominternal','sl26downloadcountryie']);
assert.deepEqual((await simulate(root,'',false)).requests,['sl26fromdirect','sl26countryzz']);
for(const path of ['statistics.html','feedback.html']){
  const idle=await simulate(root+path,ref);
  assert.deepEqual(idle,{requests:[],listeners:{}});
}
assert.equal(countable(page,{},false),true);
for(const browser of [{webdriver:true},{userAgent:'Googlebot/2.1'},{doNotTrack:'1'},{globalPrivacyControl:true}]){
  assert.equal(countable(page,browser,false),false);
}
assert.equal(countable(page,{},true),false);
for(const url of [root+'?build=test',root+'?preview=1','http://localhost:8000/Singlight/']){
  assert.equal(countable(new URL(url),{},false),false);
}
for(const [file,id] of [['first-duet.html','duet'],['tutorial.html','tutorial']]){
  assert.equal(destination(new URL(file,root)),id);
  assert.ok((await simulate(root+file,ref)).listeners.click);
}
const html=await readFile(new URL('../index.html',import.meta.url),'utf8');
const links=Array.from(html.matchAll(/href="([^"]+)"/g),m=>destination(new URL(m[1],root)));
for(const id of ['windows','release','source','lesson','features','github','faq','about','feedback'])assert(links.includes(id),id);
console.log('PASS country lookup, unknowns, tagged posts, referral categories, private URL handling, download and internal click counts, dashboard exclusion and live link patterns');
