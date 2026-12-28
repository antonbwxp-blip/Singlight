// Runs in the top-level converter only. Never follow links to other sites,
// act on an ambiguous list of results or interact with verification prompts.
(url, stage, creatorApproved = false) => {
  const spotify=/^https:\/\/open\.spotify\.com\/track\/[A-Za-z0-9]{22}$/.test(url);
  const video=/^https:\/\/www\.youtube\.com\/watch\?v=[A-Za-z0-9_-]{11}$/.test(url);
  const site=location.origin;
  // Forward the user's per-song export action to the public form only.
  // Never accept a new consent, solve a check, or retry a submitted export.
  if (creatorApproved && site==='https://murekadownloader.com') {
    const suno=/^https:\/\/suno\.com\/(s\/[\w-]{6,64}|song\/[0-9a-f-]{36})$/.test(url);
    const mureka=/^https:\/\/www\.mureka\.ai\/song-detail\/[\w-]{6,64}$/.test(url);
    if (!suno&&!mureka) return 'manual';
    const path=location.pathname.replace(/\/$/,'');
    // Export Now navigates to a second page. Match the entire original
    // song link and export type before acting on any result there.
    const sunoResult=suno&&path==='/download';
    if(sunoResult){
      const query=new URLSearchParams(location.search);
      if(stage!=='result'||query.getAll('type').length!==1||query.get('type')!=='sunomusic'||
         query.getAll('url').length!==1||query.get('url')!==url)return 'manual';
    }else if(path!==(suno?'/media/suno-music-downloader':''))return 'manual';
    const visible=el=>el.getClientRects().length&&getComputedStyle(el).visibility==='visible'&&
      !el.closest('nav,footer,header,aside,[hidden],[inert],[aria-hidden="true"],[data-ad-slot]');
    const pick=q=>Array.from(document.querySelectorAll(q)).filter(visible);
    const text=el=>(el.innerText||el.getAttribute('aria-label')||'').trim().replace(/\s+/g,' ');
    if(pick('dialog[open],[role="dialog"],[role="alertdialog"],iframe[src*="captcha"],iframe[src*="challenges.cloudflare"]').length)return 'manual';
    if(stage==='result'){
      if(sunoResult&&pick('input[type="checkbox"]:not(:checked),[role="checkbox"][aria-checked="false"]').length)return 'manual';
      const results=pick('button,a[download]').filter(b=>!b.disabled&&b.getAttribute('aria-disabled')!=='true'&&
        (!b.href||b.href.startsWith('blob:'+site+'/')||b.origin===site)&&
        /^(?:(?:download|save|export) (?:as )?mp3(?: \(\d+ kbps\))?|mp3 download)$/i.test(text(b)));
      if(results.length>1)return 'manual';
      if(!results.length)return pick('[role="alert"]').some(e=>text(e))?'manual':'result';
      results[0].click();
      return 'requested';
    }
    const fields=pick('input[type="url"]').filter(e=>!e.readOnly&&!e.disabled&&
      (suno?/suno\.com/i:/mureka/i).test(e.placeholder));
    if(fields.length!==1)return fields.length?'manual':stage;
    const field=fields[0];
    if(stage==='fill'){
      if(field.value&&field.value!==url)return 'manual';
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,url);
      field.dispatchEvent(new Event('input',{bubbles:true}));
      field.dispatchEvent(new Event('change',{bubbles:true}));
      return 'submit';
    }
    if(stage!=='submit'||field.value!==url)return 'manual';
    const buttons=pick('button').filter(b=>text(b)===(suno?'Export Now':'Try Now'));
    if(buttons.length!==1)return 'manual';
    const submit=buttons[0];
    if(mureka){
      // Only mirror the exact ownership box the user selected for this URL in Singlight.
      const boxes=pick('label').filter(l=>text(l)==='I confirm this is my own song, or I have permission from the rights holder to download it.');
      const box=boxes.length===1&&boxes[0].querySelector('input[type="checkbox"]');
      if(!box||box.disabled)return 'manual';
      if(!box.checked){
        if(box.dataset.singlightForwarded)return 'manual';
        box.dataset.singlightForwarded='1';box.click();return 'submit';
      }
    }
    if(submit.disabled||submit.getAttribute('aria-disabled')==='true')return 'submit';
    submit.click();return 'result';
  }
  const primary=site==='https://spotisaver.net';
  if (!(spotify && (primary || ['https://spotmate.online','https://spotidown.com'].includes(site))) &&
      !(video && ['https://cliptomp3.app','https://linktokeep.com'].includes(site))) return 'manual';
  const visible = el => el.getClientRects().length && getComputedStyle(el).visibility === 'visible' &&
      !el.disabled && el.getAttribute('aria-disabled') !== 'true' && !el.closest('[inert], [hidden], [aria-hidden=true]');
  const items = query => Array.from(document.querySelectorAll(query)).filter(visible);
  const label = el => {
    const text=(el.innerText || '').trim() || el.value || el.getAttribute('aria-label') ||
        el.title || el.getAttribute('data-bs-original-title') || el.getAttribute('data-original-title') ||
        el.querySelector('svg title')?.textContent || '';
    if (!text && el.querySelector('.fa-download, .bi-download, [data-icon="download"], [data-lucide="download"]') &&
        el.closest('[data-track-id], [data-spotify-id], .track, .track-row, .track-item, tr')) return 'Download track';
    return text.trim().replace(/\s+/g, ' ');
  };
  const isLocal = el => !el.href || el.href.startsWith('blob:'+location.origin+'/') ||
      (el.protocol === 'https:' && (el.hostname === location.hostname || el.hostname.endsWith('.'+location.hostname)));
  if (items('dialog[open], [role="dialog"], iframe[src*="captcha"], iframe[src*="challenges.cloudflare"]').length)
    return 'manual';
  const buttons = items('button, a[href], input[type="submit"], input[type="button"], [role="button"]')
      .filter(el => isLocal(el) && !el.closest('aside, footer, header, nav, [data-ad-slot], .advertisement'));
  const inputs = items('input[type="url"], input[type="text"], input:not([type])').filter(el=>!el.readOnly && el.offsetWidth>90);
  if (!primary) {
    const boxes=inputs.filter(el=>/https|link|url|spotify|youtube/i.test(el.placeholder+' '+el.name+' '+el.type));
    const field=boxes.length===1?boxes[0]:inputs.length===1?inputs[0]:null;
    const load=/^(?:convert(?: to mp3)?|download(?: now)?|search|start|fetch(?: video)?|go|paste and download|get mp3|get media(?: →)?)$/i;
    if (stage==='fill'){
      if(!field)return 'fill';
      if(field.value&&field.value.trim()!==url)return 'manual';
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,url);
      for(const type of ['input','change'])field.dispatchEvent(new Event(type,{bubbles:true}));
      return 'submit';
    }
    if (stage==='submit'){
      if(!field||field.value.trim()!==url)return 'manual';
      const action=buttons.filter(b=>load.test(label(b))&&(!field.form||field.form.contains(b)));
      if(action.length!==1)return 'submit';
      action[0].click();
      return 'result';
    }
    if(stage!=='result')return 'manual';
    if(site==='https://spotidown.com' && !document.documentElement.dataset.singlightRequest && ((field&&field.value.trim()===url)||items('a[href]').some(a=>a.href===url))){
      const links=buttons.filter(b=>/^get download link$/i.test(label(b)));
      if(links.length===1){document.documentElement.dataset.singlightRequest='1';links[0].click();return 'result';}
    }
    const downloads=buttons.filter(b=>!b.closest('form')&&/^(?:download(?: (?:as )?mp3| track| song)?|save mp3|convert to mp3|mp3(?: download)?)$/i.test(label(b)));
    if(downloads.length===0)return 'result';
    if(downloads.length!==1||!((field&&field.value.trim()===url)||items('a[href]').some(a=>a.href===url)))return 'manual';
    downloads[0].click();
    return 'requested';
  }
  const loads = buttons.filter(el=>/^load$/i.test(label(el)));
  const matches = buttons.filter(el=>/^(?:download(?: (?:mp3|track|song|as mp3))?|save mp3)$/i.test(label(el)));
  if (stage === 'fill') {
    if (inputs.length!==1 || loads.length>1 || matches.length>0) return 'fill';
    const field = inputs[0];
    if (field.value && field.value.trim() !== url) return 'manual';
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,url);
    for (const event of ['input','change']) field.dispatchEvent(new Event(event,{bubbles:true}));
    return 'submit';
  }
  if (stage === 'submit') {
    if (inputs.length!==1 || inputs[0].value.trim()!==url || matches.length>0) return 'manual';
    if (loads.length!==1) return 'submit';
    if (inputs[0].form && loads[0].form && inputs[0].form!==loads[0].form) return 'manual';
    loads[0].click();
    return 'result';
  }
  if (stage !== 'result' || matches.length>1) return 'manual';
  if (matches.length===0) return 'result';
  const id=url.split('/').pop();
  if (inputs.some(el=>el.value && el.value.trim()!==url)) return 'manual';
  const track = matches[0].closest('[data-track-id], [data-spotify-id]');
  if (track && (track.dataset.trackId||track.dataset.spotifyId)!==id) return 'manual';
  const associated = (track || inputs.some(el=>el.value.trim()===url) ||
      location.pathname.split('/').includes(id) ||
      items('a[href*="open.spotify.com/track/"]').some(el=>el.pathname.endsWith('/'+id)));
  if (!associated) return 'manual';
  matches[0].click();
  return 'requested';
}
