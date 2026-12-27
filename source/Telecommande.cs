// Page web de la telecommande, affichee sur le telephone.
static class RemotePage
{
    public const string Body = @"
<style>.r{display:flex;gap:10px;margin:14px 0}.r button{flex:1;margin:0;padding:18px 4px;font-size:17px;background:#3a3a42;color:#fff}.r .p{background:#ff8800;color:#000;font-size:26px}
input[type=range]{padding:0;height:36px;accent-color:#ff8800;background:none;border:0;margin:0}select{width:100%;padding:12px;font-size:16px;border-radius:8px;border:1px solid #555;background:#2a2a30;color:#fff;margin:4px 0 12px}
#t{font-size:18px;font-weight:600;overflow-wrap:anywhere;min-height:46px}.h{display:flex;justify-content:space-between;color:#aaa;font-size:14px}label{color:#aaa;font-size:14px}
summary{padding:16px 0;font-size:17px;font-weight:600;cursor:pointer}#z{flex-wrap:wrap}#z button{flex:1 1 40%;padding:14px 4px;font-size:16px;overflow-wrap:anywhere}#z .on{background:#ff8800;color:#000}#g label{display:flex;justify-content:space-between}</style>
<a href='./'>{{films}}</a>
<p id=t>{{connecting}}</p>
<input id=s type=range min=0 max=1 step=1 value=0 dir=ltr aria-label=""{{position}}""><div class=h dir=ltr><span id=a>0:00:00</span><span id=b>0:00:00</span></div>
<div class=r dir=ltr><button onclick=""c('saut',-60)"">&minus;1 {{min}}</button><button onclick=""c('saut',-10)"">&minus;10 {{sec}}</button><button onclick=""c('saut',10)"">+10 {{sec}}</button><button onclick=""c('saut',60)"">+1 {{min}}</button></div>
<div class=r><button class=p id=p onclick=""c('pause')"" aria-label=""{{play}}"">&#9654;&#65038;</button></div>
<label for=v>{{volume}} <span dir=ltr id=w></span></label><input id=v type=range min=0 max=130 step=1>
<div class=r><button id=m onclick=""c('muet')"">{{mute}}</button><button id=f onclick=""c('plein')"">{{full}}</button></div>
<label for=x>{{audio}}</label><select id=x></select><label for=y>{{subs}}</label><select id=y></select>
<details><summary>{{image}}</summary><div class=r id=z></div><div id=g></div></details>
<script>
const $=i=>document.getElementById(i),h=n=>{n=Math.max(0,Math.floor(n));return Math.floor(n/3600)+':'+String(Math.floor(n/60)%60).padStart(2,'0')+':'+String(n%60).padStart(2,'0')};
let hold={},last='';
async function c(a,v=''){try{await fetch('cmd',{method:'POST',body:'a='+a+'&v='+v})}catch(e){}setTimeout(g,350)}
function fill(e,l,none){e.replaceChildren();if(none)e.add(new Option([[none]],'no',false,!l.some(k=>k.sel)));for(const k of l)e.add(new Option(k.nom,k.id,false,k.sel))}
async function g(){if(document.hidden)return;let d;
try{const r=await fetch('etat',{cache:'no-store'});if(!r.ok){$('t').textContent=[[rescan]];return}d=await r.json()}catch(e){$('t').textContent=[[unreachable]];return}
$('t').textContent=d.titre||[[nofilm]];
$('b').textContent=h(d.duree);$('s').max=Math.max(1,Math.floor(d.duree));
if(!hold.s){$('s').value=d.pos;$('a').textContent=h(d.pos)}
if(!hold.v){$('v').value=d.volume;$('w').textContent=Math.round(d.volume)+' %'}
$('p').innerHTML=d.titre&&!d.pause?'&#10074;&#10074;':'&#9654;&#65038;';
$('m').textContent=d.muet?[[unmute]]:[[mute]];$('f').textContent=d.plein?[[unfull]]:[[full]];
const k=JSON.stringify([d.audio,d.sub]);if(k!==last){last=k;fill($('x'),d.audio,false);fill($('y'),d.sub,true)}
if(d.image)d.image.forEach((n,i)=>{if(!hold['i'+i]){$('i'+i).value=n;$('n'+i).textContent=n}});
[...$('z').children].forEach((e,i)=>e.className=i===d.mode?'on':'')}
function slide(i,a,show){const e=$(i);e.oninput=()=>{hold[i]=1;show(e.value)};e.onchange=()=>{c(a,e.value);setTimeout(()=>{hold[i]=0},900)}}
slide('s','aller',v=>$('a').textContent=h(v));slide('v','volume',v=>$('w').textContent=v+' %');
$('x').onchange=e=>c('audio',e.target.value);$('y').onchange=e=>c('sub',e.target.value);
[[[pre0]],[[pre1]],[[pre2]],[[pre3]]].forEach((n,i)=>{const e=document.createElement('button');e.textContent=n;e.onclick=()=>c('mode',i);$('z').append(e)});
// Pendant le glissement, une seule requete a la fois : la derniere valeur part toujours en dernier.
let next={},busy=false;
async function live(){if(busy)return;busy=true;for(let k;k=Object.keys(next)[0];){const v=next[k];delete next[k];try{await fetch('cmd',{method:'POST',body:'a='+k+'&v='+v})}catch(e){}await new Promise(r=>setTimeout(r,60))}busy=false}
[[[img0]],[[img1]],[[img2]],[[img3]],[[img4]],[[img5]],[[img6]]].forEach((n,i)=>{const l=document.createElement('label'),t=document.createElement('span'),o=document.createElement('span'),e=document.createElement('input'),k='i'+i;let end;
t.textContent=n;o.id='n'+i;o.dir=e.dir='ltr';e.id=l.htmlFor=k;e.type='range';e.min=i<6?-100:0;e.max=100;e.value=0;l.append(t,o);$('g').append(l,e);
e.oninput=()=>{if(i<6&&Math.abs(e.value)<=2)e.value=0;o.textContent=e.value;hold[k]=1;next['image'+i]=e.value;live();clearTimeout(end);end=setTimeout(()=>{hold[k]=0},1200)}});
document.onvisibilitychange=g;setInterval(g,1000);g();
</script>";
}
