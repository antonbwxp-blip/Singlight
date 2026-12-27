// Only public review issues. Treat every field as plain text.
async function recentReviews(){
  const list=document.querySelector('#reviews');
  const repo='antonbwxp-blip/Singlight';
  const query=encodeURIComponent('repo:'+repo+' is:issue in:title "[Review]"');
  try {
    const response=await fetch('https://api.github.com/search/issues?q='+query+'&sort=created&order=desc&per_page=30',{
      credentials:'omit',referrerPolicy:'no-referrer',signal:AbortSignal.timeout(8000)
    });
    if(!response.ok)return;
    const data=await response.json();
    const reviews=data.items.filter(item=>!item.pull_request&&Number.isSafeInteger(item.number)&&/^\[Review\]\s+\S/i.test(item.title)&&item.body?.trim()).slice(0,3);
    if(!reviews.length){
      if(!data.incomplete_results)list.firstElementChild.textContent='No reviews yet. Be the first to share your experience.';
      return;
    }
    const cards=reviews.map(item=>{
      const article=document.createElement('article'),link=document.createElement('a'),text=document.createElement('p');
      link.href='https://github.com/'+repo+'/issues/'+item.number;
      link.textContent=item.title.replace(/^\[Review\]\s+/i,'').slice(0,100);
      const body=item.body.trim();
      text.textContent=body.length>230?body.slice(0,227)+'…':body;
      text.dir=link.dir='auto';
      article.append(link,text);
      return article;
    });
    list.replaceChildren(...cards);
  }catch{ /* The GitHub link works even when live previews are unavailable. */ }
}
recentReviews();

