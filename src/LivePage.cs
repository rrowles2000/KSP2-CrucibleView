using static Crucible.Report.Html;

namespace CrucibleView
{
    // The live page: polls /api/live once a second and redraws. Colours and boxes from Crucible's report style.
    public static class LivePage
    {
        public static string Html(string session)
        {
            string s = session == null ? "" : Esc(session);
            return Page("Crucible live", Style + "<p class=\"bar\"><a href=\"/\">&larr; Sessions</a><a id=\"rep\" href=\"/\">Full report</a>"
                + "<span class=\"mut\">window <select id=\"win\"><option value=\"60\">1 min</option><option value=\"300\" selected>5 min</option>"
                + "<option value=\"900\">15 min</option><option value=\"3600\">1 h</option></select></span></p>"
                + "<h1>Crucible live</h1><p class=\"sub\" id=\"sub\">connecting...</p><div id=\"st\" class=\"st\"></div><p id=\"endl\" class=\"bar\" hidden></p>"
                + "<div class=\"tiles\" id=\"tiles\"></div>"
                + "<h2>Frame time (ms)</h2><div id=\"c1\"></div><h2>Memory (MB)</h2><div id=\"c2\"></div>"
                + "<h2>CPU, from outside the game (% of one core)</h2><p class=\"mut\" id=\"ost\"></p><div id=\"c3\"></div>"
                + "<h2>GPU, from outside the game</h2><div id=\"c4\"></div>"
                + "<div class=\"two\"><div><h2>Scene loads</h2><div id=\"loads\"></div></div><div><h2>Exceptions</h2><div id=\"exc\"></div></div></div>"
                + "<div class=\"two\"><div><h2>Recent hitches</h2><div id=\"hit\"></div></div><div><h2>Recent events</h2><div id=\"ev\"></div></div></div>"
                + "<h2>Busiest threads now</h2><div id=\"top\"></div>"
                + "<script>const WANT=\"" + s + "\";" + Script + "</script>");
        }

        const string Style = "<style>:root{color-scheme:light dark}a{color:var(--note)}.bar{font-size:13px;margin:0 0 10px}.bar a{margin-right:14px}select{font:inherit;background:var(--card);color:var(--fg);border:1px solid var(--line)}"
            + ".st{padding:9px 12px;border-radius:4px;margin:8px 0;font-weight:600;border-left:6px solid var(--line);background:var(--card)}"
            + ".st.running{border-color:var(--ok)}.st.loading{border-color:var(--note)}.st.stall{border-color:var(--warn);color:var(--warn)}.st.ended{border-color:var(--mut);color:var(--mut)}"
            + ".st.hung,.st.died{border:2px solid var(--bad);border-left-width:6px;color:var(--bad)}"
            + ".tiles{display:flex;flex-wrap:wrap;gap:8px;margin:8px 0}.tile{background:var(--card);border-radius:4px;padding:6px 12px;min-width:110px}"
            + ".tile b{display:block;font-size:20px;font-variant-numeric:tabular-nums}.tile span{color:var(--mut);font-size:12px}"
            + ".two{display:grid;grid-template-columns:1fr 1fr;gap:20px}@media(max-width:900px){.two{grid-template-columns:1fr}}"
            + "svg.chart text{font-size:10px;fill:var(--mut)}.lg{font-size:12px;color:var(--mut)}.lg i{display:inline-block;width:12px;height:3px;margin:0 4px 3px 10px;vertical-align:middle}</style>";

        const string Script = @"
const $=id=>document.getElementById(id);
const esc=s=>String(s==null?'':s).replace(/[&<>""]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','""':'&quot;'})[c]);
const f=(v,d)=>v==null||isNaN(v)?'-':Number(v).toFixed(d==null?1:d);
const COL=['var(--s0)','var(--s2)','var(--bad)','var(--s3)'];
function chart(el,data,series,vlines,unit){
  const W=1100,H=230,L=48,R=10,T=10,B=22;
  if(!data.length){el.innerHTML='<p class=""miss"">No frame data yet.</p>';return;}
  const x0=data[0][0],x1=Math.max(data[data.length-1][0],x0+1);
  let ym=0;for(const r of data)for(const s of series){const v=r[s.i];if(v!=null&&v>ym)ym=v;}

  const nice=v=>{if(v<=0)return 1;const p=Math.pow(10,Math.floor(Math.log10(v)));for(const m of[1,2,2.5,5,10])if(v<=m*p)return m*p;return 10*p;};
  ym=nice(ym*1.05);if(series.cap&&ym>series.cap)ym=series.cap;
  const X=t=>L+(t-x0)/(x1-x0)*(W-L-R),Y=v=>T+(1-Math.min(v,ym)/ym)*(H-T-B);
  let g='';
  for(let k=0;k<=4;k++){const v=ym*k/4,y=Y(v);g+=`<line class=""grid"" x1=""${L}"" x2=""${W-R}"" y1=""${y}"" y2=""${y}""/><text x=""${L-6}"" y=""${y+3}"" text-anchor=""end"">${+v.toFixed(1)}</text>`;}
  const span=x1-x0,step=span>1800?600:span>600?120:span>120?30:10;
  for(let t=Math.ceil(x0/step)*step;t<=x1;t+=step){const m=Math.floor(t/60),s=Math.round(t%60);g+=`<text x=""${X(t)}"" y=""${H-6}"" text-anchor=""middle"">${m}:${String(s).padStart(2,'0')}</text>`;}
  for(const v of vlines){if(v.t<x0||v.t>x1)continue;const x=X(v.t);g+=`<line x1=""${x}"" x2=""${x}"" y1=""${T}"" y2=""${H-B}"" style=""stroke:${v.c}"" stroke-dasharray=""3 3""><title>${esc(v.tip)}</title></line>`;}
  series.forEach((s,n)=>{let d='',pen=false,pt=null;for(const r of data){const v=r[s.i];if(v==null||(pt!=null&&r[0]-pt>3)){pen=false;}pt=r[0];if(v==null)continue;d+=(pen?'L':'M')+X(r[0]).toFixed(1)+' '+Y(v).toFixed(1);pen=true;}
    g+=`<path d=""${d}"" fill=""none"" style=""stroke:${s.c}"" stroke-width=""1.4""/>`;});
  el.innerHTML=`<svg class=""chart"" viewBox=""0 0 ${W} ${H}"">${g}</svg><div class=""lg"">`+series.map(s=>`<i style=""background:${s.c}""></i>${esc(s.n)}`).join('')+
    (vlines.length?'<i style=""background:var(--note)""></i>scene load<i style=""background:var(--warn)""></i>mark':'')+(series.cap?` <span>(capped at ${series.cap} ${unit})</span>`:'')+'</div>';
}
function table(heads,rows){if(!rows.length)return '<p class=""miss"">None.</p>';
  return '<table><thead><tr>'+heads.map(h=>'<th>'+esc(h)+'</th>').join('')+'</tr></thead><tbody>'+rows.map(r=>'<tr>'+r.map(c=>'<td>'+c+'</td>').join('')+'</tr>').join('')+'</tbody></table>';}
const clock=t=>t==null||isNaN(t)?'-':Math.floor(t/60)+':'+String(Math.floor(t%60)).padStart(2,'0');
let busy=false;
async function tick(){
  if(busy)return;busy=true;
  try{
    const r=await fetch('/api/live?w='+$('win').value+(WANT?'&s='+encodeURIComponent(WANT):''),{cache:'no-store'});
    const d=await r.json();
    if(!d.id){$('sub').textContent='No sessions yet: start the game with Crucible installed.';return;}
    $('sub').innerHTML='Session <code>'+esc(d.id)+'</code>'+(d.following?' (following the newest session)':'')+' &middot; game time '+clock(d.t_last);
    $('rep').href='/report?s='+encodeURIComponent(d.id);
    const st=$('st');st.className='st '+d.status.kind;st.textContent=d.status.text;
    const bad=d.status.kind=='died'||d.status.kind=='hung',ids=encodeURIComponent(d.id);$('endl').hidden=!bad;
    if(bad)$('endl').innerHTML='<a href=""/end?s='+ids+'"">What happened at the end (last 30 s of every file) &rarr;</a><a href=""/bundle?s='+ids+'"">Save bug bundle (zip)</a>';
    const p=d.perf,last=p.length?p[p.length-1]:null;
    const tile=(v,n)=>`<div class=""tile""><b>${v}</b><span>${n}</span></div>`;
    $('tiles').innerHTML=tile(last?f(last[1],0):'-','fps')+tile(last?f(last[3]):'-','frame p95 ms')+tile(last?f(last[4],0):'-','worst frame ms')+
      tile(last?f(last[5]):'-','GPU wait ms')+tile(last?f(last[6],0):'-','Mono heap MB')+tile(last?f(last[7],0):'-','VRAM MB')+
      tile(d.loads.length,'scene loads')+tile(d.hitch_count,'hitches')+tile(d.exc_total,'exceptions');
    const vl=d.events.filter(e=>e[1]=='load_start'||e[1]=='load_end'||e[1]=='mark').map(e=>({t:+e[0],c:e[1]=='mark'?'var(--warn)':'var(--note)',tip:e[1]+' '+e[2]}));
    const s1=[{i:2,n:'median',c:COL[0]},{i:3,n:'p95',c:COL[1]},{i:4,n:'worst',c:COL[2]}];s1.cap=250;
    chart($('c1'),p,s1,vl,'ms');
    chart($('c2'),p,[{i:6,n:'Mono heap',c:COL[0]},{i:7,n:'VRAM',c:COL[1]}],vl,'MB');
    const o=d.outside||{pts:[],top:[]},op=o.pts,ol=op.length?op[op.length-1]:null;
    $('tiles').innerHTML+=tile(ol?f(ol[1],0)+'%':'-','main thread CPU')+tile(ol?f(ol[2],1):'-','game CPU cores')+tile(ol?f(ol[6],0)+'%':'-','GPU busy')+
      tile(ol?f(ol[8],0)+' &deg;C':'-','GPU temp')+tile(ol?f(ol[10],0)+' W':'-','GPU power');
    $('ost').textContent='Sampler: '+(o.status||'-')+' · GPU: '+(o.gpu||'-')+'. Main thread near 100% = the game waits on that one thread.';
    chart($('c3'),op,[{i:1,n:'main thread',c:COL[2]},{i:3,n:'job workers (sum)',c:COL[0]},{i:4,n:'render + DXVK (sum)',c:COL[3]}],vl,'%');
    const s4=[{i:6,n:'GPU busy %',c:COL[0]},{i:8,n:'temperature °C',c:COL[1]}];s4.cap=100;
    chart($('c4'),op,s4,vl,'');
    $('top').innerHTML=table(['% of a core','Thread','Id'],o.top.map(r=>[f(r[0]),esc(r[2]),esc(r[1])]));
    $('loads').innerHTML=table(['Load','To','Seconds','Worst frame 10 s','Mono before','Mono after'],d.loads.slice(-12).reverse().map(r=>[esc(r[0]),esc(r[1]),f(r[2]),f(r[3],0),f(r[5],0),f(r[6],0)]));
    $('exc').innerHTML=table(['Count','Mod','Type','Message'],d.exc.map(r=>[esc(r[3]),'<b>'+esc(r[0])+'</b>',esc(r[1]),'<span class=""mono"">'+esc(r[2])+'</span>']));
    $('hit').innerHTML=table(['Game time','Frame ms','Load'],d.hitches.slice().reverse().map(h=>[clock(h[0]),f(h[1],0),f(h[2],0)]))+(d.hitch_count?'<p class=""mut"">'+d.hitch_count+' in all, worst '+f(d.hitch_worst,0)+' ms</p>':'');
    $('ev').innerHTML=table(['Game time','Kind','Detail'],d.events.slice(-15).reverse().map(e=>[clock(+e[0]),esc(e[1]),'<span class=""mono"" title=""'+esc(e[2])+'"">'+esc(e[2].length>160?e[2].slice(0,160)+'...':e[2])+'</span>']));
  }catch(e){const st=$('st');st.className='st died';st.textContent='CrucibleView is not answering ('+e+'). Is it still running?';}
  finally{busy=false;}
}
tick();setInterval(tick,1000);$('win').onchange=tick;
";
    }
}
