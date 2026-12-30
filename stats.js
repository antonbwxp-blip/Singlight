const historyData = fetch('growth.json',{cache:'no-cache'}).then(r=>r.json()).catch(()=>[]);
async function savedCount(target){
  const key=target.id==='view-count'?'views':'webDownloads';
  const row=(await historyData).findLast(r=>Number.isSafeInteger(r[key]));
  if(!row){target.textContent='Count temporarily unavailable';return false}
  target.textContent=row[key].toLocaleString('en');
  target.title='Saved total on '+row.date+' UTC';
  const note=document.createElement('small');
  note.textContent=' · '+row.date;
  note.style.fontSize='0.8rem';
  target.append(note);
  return true;
}
async function drawGrowth(){
  const box=document.getElementById('growth');
  if(!box)return;
  const rows=(await historyData).slice(-30),label=document.getElementById('period');
  if(!rows.length){label.textContent='Daily history is unavailable. Please try again later.';return}
  label.textContent=rows.length===1?'First snapshot on '+rows[0].date+' UTC. The trend starts with the next daily reading.':'Cumulative totals from '+rows[0].date+' to '+rows.at(-1).date+' UTC. Live counts may be higher.';
  const time=r=>Date.parse(r.date),start=time(rows[0]),end=time(rows.at(-1));
  const max=Math.ceil(Math.max(1,...rows.flatMap(r=>[r.views||0,r.webDownloads||0]))/4)*4;
  const W=box.clientWidth<500?340:720,L=48,R=W-18;
  const x=r=>end===start?(L+R)/2:L+(R-L)*(time(r)-start)/(end-start);
  const y=v=>182-v/max*162;
  let svg='<svg viewBox="0 0 '+W+' 220" role="img" aria-label="Cumulative page loads and website ZIP downloads. Daily totals follow." fill="#b8bbcf" font-size="12">';
  for(let i=0;i<=4;i++){
    const v=i*max/4;
    svg+='<path stroke="#37394c" d="M'+L+' '+y(v)+' H'+R+'"/><text x="40" text-anchor="end" y="'+(y(v)+4)+'">'+v+'</text>';
  }
  for(const [key,color] of [['views','#83dfbb'],['webDownloads','#d2c3ff']]){
    let prev;
    for(const row of rows){
      const v=row[key];
      if(!Number.isSafeInteger(v)){prev=null;continue}
      if(prev&&time(row)-time(prev)===86400000)svg+='<path stroke="'+color+'" stroke-width="3" d="M'+x(prev)+' '+y(prev[key])+' L'+x(row)+' '+y(v)+'"/>';
      svg+='<circle cx="'+x(row)+'" cy="'+y(v)+'" r="4" fill="'+color+'"><title>'+row.date+' · '+v+' '+(key==='views'?'page loads':'website ZIP downloads')+'</title></circle>';
      prev=row;
    }
  }
  for(const r of new Set([rows[0],rows.at(-1)])){
    const align=start===end?'middle':r===rows[0]?'start':'end';
    svg+='<text x="'+x(r)+'" y="207" text-anchor="'+align+'">'+new Date(r.date).toLocaleDateString('en-US',{month:'short',day:'numeric',timeZone:'UTC'})+'</text>';
  }
  document.getElementById('plot').innerHTML=svg+'</svg>';
  const table=box.querySelector('tbody');
  for(const row of rows.reverse()){
    const tr=table.insertRow();
    for(const value of [row.date,row.views,row.webDownloads])tr.insertCell().textContent=value??'—';
  }
  box.querySelector('details').hidden=false;
}
drawGrowth();
(async () => {
  const target = document.getElementById('download-count');
  if (!target) return;
  try {
    if (await savedCount(target)) return;
    let total = 0;
    for (let page = 1; ; page++) {
      const response = await fetch('https://api.github.com/repos/antonbwxp-blip/Singlight/releases?per_page=100&page=' + page, { headers: { Accept: 'application/vnd.github+json' }, credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(12000) });
      if (!response.ok) throw new Error('GitHub API ' + response.status);
      const releases = await response.json();
      if (!Array.isArray(releases)) throw new Error('Unexpected release data');
      for (const release of releases) {
        if (release.draft || release.prerelease) continue;
        for (const asset of release.assets || []) {
          if (/^Singlight-Studio-[\d.]+-Web-Windows-x64\.zip$/i.test(asset.name) && Number.isSafeInteger(asset.download_count)) total += asset.download_count;
        }
      }
      if (releases.length < 100) break;
      if (page >= 20) throw new Error('Too many releases');
    }
    target.textContent = new Intl.NumberFormat('en').format(total);
  } catch {
    await savedCount(target);
  }
})();

(async () => {
  const target = document.getElementById('view-count');
  if (!target) return;
  const readOnly = target.hasAttribute('data-readonly');
  try {
    // Preview builds, automated checks and excluded browsers only read totals.
    const action = !readOnly && (await import('./traffic.mjs?v=5')).canCount() ? 'hit' : 'get';
    const response = await fetch('https://abacus.jasoncameron.dev/' + action + '/antonbwxp-blip.github.io/singlightviews', {
      cache: 'no-store', credentials: 'omit', referrerPolicy: 'no-referrer',
      signal: AbortSignal.timeout(12000)
    });
    if (!response.ok) throw new Error('Counter unavailable');
    const {value} = await response.json();
    if (!Number.isSafeInteger(value) || value < 0) throw new Error('Invalid count');
    target.textContent = new Intl.NumberFormat('en').format(value);
  } catch {
    await savedCount(target);
  }
})();
