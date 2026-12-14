'use strict';
const $ = id => document.getElementById(id);
const canvas = $('map');
const regions = ['溪谷林地','秋水稻乡','雪地山口','赤岩绿洲'];
const modes = ['原版','轻量','均衡','精细'];
const fields = [
  ['cliff','山崖层次',0,3],['trees','林木密度',0,3],['bank','河岸层次',0,3],
  ['grass','草丛密度',0,3],['paint','地表笔触',0,100],['shadow','投影强度',0,100],
  ['gravel','贴地碎石',0,100],['zoom','镜头半高',16,54]
];
const tiers = [
  [0,0,0,0,0,0,0],[1,1,1,1,42,72,50],[2,2,2,2,65,80,75],[3,3,3,3,85,90,100]
];
// Order: cliff, trees, bank, grass. Limit dense woods to two layers at the normal zoom.
const balanced = [[2,2,3,1],[1,2,1,2],[1,2,2,2],[2,2,3,1]];
const state = {region:0,baseline:false,zoom:36,x:0,z:0};
let mode=2,peek=false,game=null,testing=false,cancel=false;
const storeKey='sanguo.terrainLook.v1';
const controls = [...document.querySelectorAll('button, select')];
const describe = () => regions[state.region]+' · '+(peek?'原版':modes[mode] || '自定义');
function buttons(id,items,fn){
  items.forEach((text,i)=>{
    const el=document.createElement('button');
    el.textContent=text;
    el.addEventListener('click',()=>fn(i));
    $(id).appendChild(el);
    controls.push(el);
  });
}
function preset(i) {
  mode=i;
  state.baseline=i===0;
  if (i) tiers[i].forEach((value,k)=>state[fields[k][0]]=value);
  if (i===2) balanced[state.region].forEach((value,k)=>state[fields[k][0]]=value);
  apply();
}
function reset() {
  Object.assign(state,{zoom:36,x:0,z:0});
  apply();
}
buttons('regions',regions,i=>{
  state.region=i;
  if(mode===2){Object.assign(state,{zoom:36,x:0,z:0});preset(2)}
  else reset();
});
buttons('modes',modes,preset);
for (const [key,title,lo,hi] of fields){
  const label=document.createElement('label');
  label.innerHTML='<span>'+title+'</span><input type="range" min="'+lo+'" max="'+hi+'" id="'+key+'"><output id="'+key+'Value"></output>';
  $('sliders').appendChild(label);
  const el=$(key);
  controls.push(el);
  el.oninput=()=>{
    if (key!=='zoom') {state.baseline=false;mode=-1}
    state[key]=Number(el.value);
    apply();
  };
}

// Count actual WebGL submissions in this canvas, including instanced draws.
let draws=0,triangles=0,latest=null,last=0,frames=[],settle=0;
const glProto=window.WebGL2RenderingContext?.prototype;
if (glProto) {
  for (const [method,countIndex,instancesIndex] of [
    ['drawElements',1,-1],['drawArrays',2,-1],['drawElementsInstanced',1,4],['drawArraysInstanced',2,3]
  ]) {
    const draw=glProto[method];
    glProto[method]=function(...args) {
      if(this.canvas===canvas){
        draws++;
        if(args[0]===4) triangles+=Math.floor(args[countIndex]/3)*(instancesIndex<0?1:args[instancesIndex]);
      }
      return draw.apply(this,args);
    };
  }
}
function summary(buffer){
  const values=buffer.map(v=>v.dt).sort((a,b)=>a-b);
  const mean=key=>buffer.reduce((s,v)=>s+v[key],0)/buffer.length;
  return [(1000/mean('dt')).toFixed(1),values[Math.ceil(values.length*.95)-1].toFixed(1),
    Math.round(mean('triangles')).toLocaleString('zh-CN'),mean('draws').toFixed(1)];
}
function tick(time){
  if(last && time>last && draws>0 && game && !document.hidden){
    const entry={dt:time-last,draws,triangles};
    if(time>settle) {
      frames.push(entry);
      if(frames.length>120) frames.shift();
      if(frames.length>=10 && (!latest || time-latest>250)) {
        const vals=summary(frames);
        ['fps','p95','tris','calls'].forEach((id,i)=>$(id).textContent=vals[i]);
        latest=time;
      }
    }
  }
  if(draws>0)last=time;
  draws=triangles=0;
  requestAnimationFrame(tick);
}
function restart(){
  frames=[];last=latest=0;settle=performance.now()+400;
}
function apply(){
  if (!testing && $('results').querySelector('table')) $('results').hidden=true;
  $('label').textContent=describe();
  controls.forEach(c=>c.disabled=!game || (testing && c.id!=='compare'));
  $('hold').disabled=!game || testing || state.baseline;
  $('save').disabled=!game || testing || state.baseline;
  for(const [id,selected] of [['modes',peek?0:mode],['regions',state.region]]){
    [...$(id).children].forEach((b,i)=>b.setAttribute('aria-pressed',String(i===selected)));
  }
  fields.forEach(([key,,,hi])=>{
    $(key).value=state[key];
    $(key+'Value').textContent=state.baseline && key!=='zoom'?'—':state[key]+(hi===100?'%':'');
  });
  if(game)game.SendMessage('TerrainLab','SetLook',JSON.stringify({...state,baseline:peek||state.baseline}));
  restart();
}
function note(s){
  $('results').hidden=false;
  $('results').textContent=s;
}
$('reset').onclick=reset;
$('res').onchange=()=>{
  canvas.width=+$('res').value;canvas.height=canvas.width*16/9;
  apply();
};
$('save').onclick=()=>{
  try{
    localStorage.setItem(storeKey,JSON.stringify(state));
    note('已保存当前画质、地貌和镜头。');
  }catch{note('浏览器未允许本地保存。')}
};
$('recall').onclick=()=>{
  try{
    const saved=JSON.parse(localStorage.getItem(storeKey));
    if(!saved){note('尚未保存自定义参数。');return}
    Object.assign(state,{gravel:75},saved);
    mode=-1;
    apply();note('已载入本机保存的画质和镜头。');
  }catch{note('无法读取本地参数。')}
};
function hold(next){
  if(peek===next || testing || state.baseline || !game) return;
  peek=next;
  $('hold').classList.toggle('active',peek);
  apply();
}
$('hold').onpointerdown=e=>{e.currentTarget.setPointerCapture(e.pointerId);hold(true)};
$('hold').onlostpointercapture=()=>hold(false);
$('hold').oncontextmenu=e=>e.preventDefault();
window.addEventListener('keydown',e=>{
  if(e.code==='Space'){e.preventDefault();hold(true)}
},true);
window.addEventListener('keyup',e=>{if(e.code==='Space')hold(false)},true);
function pause(){
  hold(false);
  if(testing)cancel=true;
  restart();
}
window.addEventListener('blur',pause);
document.addEventListener('visibilitychange',pause);
const pointers=new Map();
const pinch=()=>{const [a,b]=pointers.values();return Math.hypot(a[0]-b[0],a[1]-b[1])};
function zoom(size){
  state.zoom=Math.min(54,Math.max(16,Math.round(size)));
  apply();
}
canvas.addEventListener('wheel',e=>{
  e.preventDefault();
  if(game&&!testing)zoom(state.zoom+(e.deltaY>0?2:-2));
},{passive:false});
let pinchStart=0,startZoom=0;
canvas.onpointerdown=e=>{
  if(testing || !game)return;
  canvas.setPointerCapture(e.pointerId);
  pointers.set(e.pointerId,[e.clientX,e.clientY]);
  if(pointers.size===2){pinchStart=pinch();startZoom=state.zoom}
};
canvas.onlostpointercapture=e=>pointers.delete(e.pointerId);
canvas.onpointermove=e=>{
  if(!pointers.has(e.pointerId)||testing)return;
  const [x,y]=pointers.get(e.pointerId);
  pointers.set(e.pointerId,[e.clientX,e.clientY]);
  if(pointers.size===2){zoom(startZoom*pinchStart/Math.max(1,pinch()));return}
  const factor=state.zoom*2/canvas.clientHeight;
  const fx=[-19,-16,-29,-22][state.region], fz=[5,8,8,0][state.region];
  const tx=65-state.zoom*9/16,tz=94-state.zoom*1.415;
  state.x=Math.max(-tx-fx,Math.min(tx-fx,state.x-(e.clientX-x)*factor));
  state.z=Math.max(-tz-fz,Math.min(tz-fz,state.z+(e.clientY-y)*factor*1.4142));
  apply();
};
const wait=t=>new Promise(ok=>setTimeout(ok,t));
$('compare').onclick=async()=>{
  if(testing){cancel=true;return}
  hold(false);
  const saved={...state},prior=mode;
  testing=true;cancel=false;
  $('compare').textContent='停止采样';
  const rows=[];
  try {
    for(let i=0;i<4;i++){
      preset(i);
      note('采集中 · '+modes[i]+'（'+(i+1)+'/4），切换窗口将中止。');
      const started=performance.now();
      while(frames.length<120 && !cancel && performance.now()-started<30000) await wait(40);
      if(cancel || frames.length<120){note(cancel?'采样已中止，未保留不完整结果。':'绘制样本不足，请检查 WebGL。');return}
      rows.push([modes[i],...summary(frames)]);
    }
    note(regions[state.region]+' · 半高 '+state.zoom+' · '+canvas.width+' × '+canvas.height+' · 每档 120 帧');
    const table=document.createElement('table');
    table.innerHTML='<tr><th>档位</th><th>FPS</th><th>P95 毫秒</th><th>三角形</th><th>调用</th></tr>'+
      rows.map(row=>'<tr>'+row.map(v=>'<td>'+v+'</td>').join('')+'</tr>').join('');
    $('results').appendChild(table);
  } finally {
    mode=prior;Object.assign(state,saved);
    testing=false;$('compare').textContent='四档同机位采样';apply();
    $('results').hidden=false;
  }
};
preset(2);
requestAnimationFrame(tick);
const path='Build/'+window.buildName;
createUnityInstance(canvas,{
  dataUrl:path+'.data',frameworkUrl:path+'.framework.js',codeUrl:path+'.wasm',
  streamingAssetsUrl:'StreamingAssets',companyName:'Sanguo',productName:'TerrainLookLab',productVersion:'1.0',
  devicePixelRatio:1,matchWebGLToCanvasSize:false
},value=>$('loading').querySelector('progress').value=value).then(instance=>{
  game=instance;
  $('loading').hidden=true;
  apply();
}).catch(err=>{$('loading').textContent='加载失败 · '+String(err).slice(0,120)});
