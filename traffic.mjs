// Only catalog keys can become counters. Never forward URLs, arbitrary tags or identifiers.
export const countries = new Set(('AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS XK YE YT ZA ZM ZW ZZ').split(' '));
export const channels = {
  facebook:'Facebook', instagram:'Instagram', youtube:'YouTube', google:'Google',
  bing:'Bing', duckduckgo:'DuckDuckGo', github:'GitHub', reddit:'Reddit',
  tiktok:'TikTok', x:'X / Twitter', threads:'Threads', linkedin:'LinkedIn',
  whatsapp:'WhatsApp', telegram:'Telegram', discord:'Discord', chatgpt:'ChatGPT',
  email:'Email', other:'Other sites', direct:'Direct or unknown'
};
export const campaigns = Object.fromEntries(Array.from({length:10},(_,i)=>{
  const n=String(i+1).padStart(2,'0');
  return ['fb'+n,'Facebook '+n];
}));
export const links = {
  duet:'Full duet video guide', tutorial:'Illustrated tutorial', windows:'Windows ZIP', source:'Source ZIP', release:'Release notes', github:'GitHub repository',
  releases:'All releases', video:'Tutorial video', manual:'User guide', make:'Karaoke guide',
  record:'Recording guide', practice:'Practice guide', feedback:'Feedback', about:'About',
  lesson:'Watch tutorial', features:'Features', colors:'Studio colors', faq:'FAQ',
  news:'What’s new', guides:'Guides', code:'Source section', start:'Quick start', linkedin:'LinkedIn profile'
};
const domains={
  facebook:['facebook.com','fb.com','fb.me','messenger.com'],instagram:['instagram.com'],
  youtube:['youtube.com','youtu.be'],google:['google.com','google.co.uk','google.co.il'],
  bing:['bing.com'],duckduckgo:['duckduckgo.com'],github:['github.com'],
  reddit:['reddit.com','redd.it'],tiktok:['tiktok.com'],x:['x.com','twitter.com','t.co'],
  threads:['threads.net','threads.com'],linkedin:['linkedin.com','lnkd.in'],
  whatsapp:['whatsapp.com','wa.me'],telegram:['telegram.org','t.me'],discord:['discord.com','discord.gg'],
  chatgpt:['chatgpt.com','chat.openai.com']
};
const site='https://antonbwxp-blip.github.io';
export function classify(page,referrer){
  let ref;
  try{ref=new URL(referrer)}catch{}
  if(ref?.origin===site && ref.pathname.startsWith('/Singlight/'))return 'internal';
  const tag=(page.searchParams.get('src')||page.searchParams.get('utm_source')||'').toLowerCase();
  if(Object.hasOwn(campaigns,tag)||Object.hasOwn(channels,tag))return tag;
  if(tag==='fb'||page.searchParams.has('fbclid'))return 'facebook';
  if(!ref || !/^https?:$/.test(ref.protocol))return 'direct';
  const host=ref.hostname;
  if(/^(?:www\.)?google\.(?:(?:co|com)\.)?[a-z]{2}$/.test(host))return 'google';
  return Object.keys(domains).find(key=>domains[key].some(d=>host===d||host.endsWith('.'+d)))||'other';
}
export function destination(url){
  if(url.origin==='https://www.linkedin.com'&&url.pathname==='/in/anton-rogachevski-79a778129/')return 'linkedin';
  if(url.origin==='https://github.com'){
    const path=url.pathname.replace(/^\/antonbwxp-blip\/Singlight(?=\/|$)/,'');
    if(path===url.pathname)return;
    if(!path||path==='/')return 'github';
    if(path==='/releases')return 'releases';
    if(/^\/releases\/tag\/v\d/.test(path))return 'release';
    if(/^\/releases\/download\/v[\d.]+\/Singlight-Studio-[\d.]+-Web-Windows-x64\.zip$/.test(path))return 'windows';
    if(/^\/releases\/download\/v[\d.]+\/Singlight-Studio-[\d.]+-Source\.zip$/.test(path))return 'source';
  }
  if(url.origin!==site||!url.pathname.startsWith('/Singlight/'))return;
  const file=url.pathname.slice('/Singlight/'.length);
  if(!file||file==='index.html')return new Map([['#learn','lesson'],['#features','features'],['#colors','colors'],['#faq','faq'],['#whats-new','news'],['#guides','guides'],['#source','code'],['#start','start']]).get(url.hash);
  return new Map([['first-duet.html','duet'],['tutorial.html','tutorial'],['Singlight-3.mp4','video'],['studio-guide.txt','manual'],['feedback.html','feedback'],
    ['about.html','about'],['practice-with-isolated-vocals.html','practice'],
    ['how-to-make-karaoke-video.html','make'],['how-to-record-karaoke-vocals.html','record']]).get(file);
}
export function counter(action,type,key){
  if(!['get','hit'].includes(action))throw Error('Invalid counter action');
  const ok=type==='link'?Object.hasOwn(links,key):
    ['country','downloadcountry'].includes(type)?countries.has(key):
    ['from','downloadfrom'].includes(type)&&(Object.hasOwn(channels,key)||Object.hasOwn(campaigns,key)||key==='internal');
  if(!ok)throw Error('Unknown category');
  return 'https://abacus.jasoncameron.dev/'+action+'/antonbwxp-blip.github.io/sl26'+type+key.toLowerCase();
}
export const exclusionKey='singlight:exclude-this-browser';
export function countable(page,browser,excluded){
  return page.origin===site && page.pathname.startsWith('/Singlight/') &&
    !excluded && !browser.webdriver && browser.globalPrivacyControl!==true && browser.doNotTrack!=='1' &&
    !/bot\b|crawler|spider|headlesschrome|lighthouse|facebookexternalhit/i.test(browser.userAgent||'') &&
    !page.searchParams.has('build') && page.searchParams.get('preview')!=='1';
}
export function canCount(){
  let excluded=false;
  try{excluded=localStorage.getItem(exclusionKey)==='1'}catch{}
  return countable(new URL(location.href),navigator,excluded);
}
export function measure(page,doc,request){
  if(page.origin!==site||!/^\/Singlight\/(?:index\.html|how-to-make-karaoke-video\.html|how-to-record-karaoke-vocals\.html|practice-with-isolated-vocals\.html|about\.html|tutorial\.html|first-duet\.html)?$/.test(page.pathname))return;
  const opts={credentials:'omit',referrerPolicy:'no-referrer',cache:'no-store',keepalive:true};
  function hit(type,key){request(counter('hit',type,key),{...opts,signal:AbortSignal.timeout(7000)}).catch(()=>{})}
  const source=classify(page,doc.referrer);
  if(source!=='internal')hit('from',source);
  let country='ZZ';
  if(source!=='internal'||doc.querySelector('a[href$="-Windows-x64.zip"]'))request('https://api.country.is/',{...opts,signal:AbortSignal.timeout(4000)})
    .then(r=>r.ok?r.json():null).then(r=>{if(countries.has(r?.country))country=r.country})
    .catch(()=>{}).finally(()=>{if(source!=='internal')hit('country',country)});
  function click(event){
    if(!event.isTrusted||event.defaultPrevented||event.button!==(event.type==='auxclick'?1:0))return;
    const anchor=event.target.closest?.('a[href]');
    if(!anchor)return;
    const link=destination(new URL(anchor.href));
    if(!link)return;
    hit('link',link);
    if(link==='windows'){
      hit('downloadfrom',source);
      hit('downloadcountry',country);
    }
  }
  doc.addEventListener('click',click);
  doc.addEventListener('auxclick',click);
}
if(typeof document!=='undefined' && canCount()){
  const begin=()=>measure(new URL(location.href),document,(...args)=>canCount()?fetch(...args):Promise.reject());
  if(document.prerendering)document.addEventListener('prerenderingchange',begin,{once:true});
  else begin();
}
