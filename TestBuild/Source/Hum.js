// One clip per user-authorized search on the public Hum / Cover page.
// No microphone permission or service credentials. All recognition, usage
// limits and results stay in the site's own visible interface.
function singlightHum(origin, path, pcm) {
  "use strict";
  if (window.top !== window || location.origin !== origin || location.pathname.replace(/\/$/, "") !== path)
    return "wrong page";
  const show = (kind, data = {}) => window.chrome.webview.postMessage(JSON.stringify({kind, ...data}));
  const visible = e => !!(e && e.getClientRects().length && getComputedStyle(e).visibility !== "hidden");
  const trim = s => (s || "").replace(/\s+/g, " ").trim();
  const humButton = () => Array.from(document.querySelectorAll("button")).find(b =>
    visible(b) && !b.disabled && /^click and hum$/i.test(trim(b.getAttribute("aria-label") || b.innerText)));
  const rightMode = () => Array.from(document.querySelectorAll('[role="tab"]')).some(t =>
    visible(t) && t.getAttribute("aria-selected")==="true" && /hum\s*\/\s*cover/i.test(t.innerText));
  let elapsed = 0, sent = false, started = false, ready = false, ctx, tracks, used = false;
  const bytes = atob(pcm);
  if (bytes.length < 192000 || bytes.length > 320000 || bytes.length%2) return "invalid";
  let audio = new Float32Array(bytes.length/2);
  for (let i = 0; i < audio.length; ++i)
    audio[i] = ((bytes.charCodeAt(i*2) | (bytes.charCodeAt(i*2+1)<<8))<<16>>16)/32768;
  pcm = "";
  function validText(s) {
    return s && s.length<=140 && !/^(?:try another|view details|share|record|hum \/ cover|play|save|click and hum|listen|sign in|your result|result|match found|find a song|powered by|download|searching|identify|no match|advertisement|add to)/i.test(s);
  }
  function suggestion() {
    const details = Array.from(document.querySelectorAll('a,button')).find(b =>
      visible(b) && /^view details$/i.test(trim(b.innerText || b.getAttribute("aria-label"))));
    if(!details)return;
    let el=details.parentElement;
    for(let level=0;el && level<6;level++, el=el.parentElement){
      const text=el.innerText||"";
      if(text.length>850)break;
      const heading=Array.from(el.querySelectorAll("h1,h2,h3,h4,[role=heading]"))
        .filter(visible).map(h=>trim(h.innerText)).find(validText);
      if(!heading)continue;
      const lines=text.split(/\r?\n/).map(trim).filter(Boolean);
      const pos=lines.indexOf(heading);
      const artist=pos>=0 ? (lines[pos+1]||"").replace(/^by\s+/i,"") : "";
      if(validText(artist) && artist!==heading){
        show("result",{title:heading,artist});return true;
      }
    }
    show("read");return true;
  }
  function shut(){
    if(tracks)tracks.forEach(t=>t.stop());
    if(ctx&&ctx.state!=="closed")ctx.close().catch(()=>{});
    audio=null;
  }
  window.addEventListener("pagehide",shut,{once:true});
  function connect(button){
    if(!navigator.mediaDevices || !window.AudioContext)throw Error("Web Audio unavailable");
    ctx=new AudioContext();
    // Play into a private MediaStream, never into the loudspeaker.
    const input=async request=>{
      if (!request || !request.audio || request.video || !started || used || !audio ||
          location.origin!==origin || location.pathname.replace(/\/$/, "")!==path)
        throw new DOMException("Only one excerpt is available", "NotAllowedError");
      used=true;
      await ctx.resume();
      const buffer=ctx.createBuffer(1,audio.length,16000);
      buffer.copyToChannel(audio,0);audio=null;
      const destination=ctx.createMediaStreamDestination();
      const source=ctx.createBufferSource();source.buffer=buffer;source.connect(destination);
      tracks=destination.stream.getTracks();
      source.start(ctx.currentTime+0.12);
      sent=true;show("playing");
      setTimeout(shut,12800);
      return destination.stream;
    };
    Object.defineProperty(navigator.mediaDevices,"getUserMedia",{value:input,configurable:true});
    document.addEventListener("click",e=>{
      const b=humButton();
      if(b && b.contains(e.target) && rightMode() && !used){
        started=true;ctx.resume().catch(()=>show("manual"));
      }
    },true);
    // Web Audio may wait for a real user gesture. Try once when the
    // context runs. A manual click takes precedence and is never repeated.
    const start=()=>{
      if(started||used||!audio||!rightMode())return;
      const current=humButton();
      if(!current){show("manual");return;}
      started=true;current.click();
    };
    if(ctx.state==="running")start();
    else{
      ctx.resume().then(start,()=>show("manual"));
      setTimeout(()=>{if(!started)show("manual");},850);
    }
  }
  const poll=setInterval(()=>{
    try {
      elapsed++;
      if(!ready){
        const b=humButton();
        if(b&&rightMode()){ready=true;connect(b);}
        else if(elapsed===24)show("wait");
      }else if(sent && suggestion()){clearInterval(poll);return;}
      if(ready && !sent && elapsed===20)show("manual");
      if(elapsed>=240){clearInterval(poll);shut();show(sent?"read":"expired");}
    }catch(e){clearInterval(poll);shut();show("failed");}
  },500);
  return "ready";
}
