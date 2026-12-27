(()=>{
const v=document.getElementById('lesson-player'),sel=document.getElementById('lesson-select'),err=document.getElementById('lesson-error');
const archive=document.querySelector('#lesson-archive video'),search=document.getElementById('lesson-query'),results=document.getElementById('lesson-results');
const update=()=>{sel.selectedIndex=Math.max(0,Array.from(sel.options).filter(o=>Number(o.value)<=v.currentTime+0.01).length-1)};
let startAt=null;
function applySeek(){
 if(startAt===null||v.readyState<1)return;
 v.currentTime=startAt;
 startAt=null;
}
v.addEventListener('loadedmetadata',applySeek);
function seek(t){
 startAt=t;
 applySeek();
 v.play().catch(()=>{if(v.error)err.hidden=false});
}
document.getElementById('lesson-jump').addEventListener('click',()=>seek(Number(sel.value)));
sel.addEventListener('change',()=>seek(Number(sel.value)));
v.addEventListener('timeupdate',()=>{if(document.activeElement!==sel)update()});
v.addEventListener('error',()=>err.hidden=false);
v.addEventListener('playing',()=>{archive?.pause();err.hidden=true});
archive?.addEventListener('playing',()=>v.pause());
document.getElementById('lesson-archive')?.addEventListener('toggle',e=>{if(!e.currentTarget.open)archive?.pause()});
if(v.error)err.hidden=false;
results.addEventListener('click',e=>{
 const b=e.target.closest('button[data-start]');if(!b)return;
 seek(Number(b.dataset.start));v.focus({preventScroll:true});v.scrollIntoView({block:'center'});
});
search.addEventListener('input',()=>{
 const terms=search.value.toLowerCase().trim().split(/\s+/);let count=0;
 for(const g of results.children){
 const title=g.firstElementChild.textContent;let found=0;
 for(const row of g.querySelectorAll('.lesson-step')){
 const body=(title+' '+row.textContent).toLowerCase();row.hidden=!terms.every(t=>body.includes(t));
 if(!row.hidden)found++;
 }
 g.hidden=found===0;count+=found;
 }
 results.scrollTop=0;document.getElementById('lesson-found').textContent=count===0?'No matching steps. Try a shorter phrase.':count+' matching '+(count===1?'step':'steps');
});
})();
