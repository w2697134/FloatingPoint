import React,{useState,memo,useLayoutEffect} from 'react';
import {createRoot} from 'react-dom/client';
import {Streamdown} from 'streamdown';
import {createMathPlugin} from '@streamdown/math';
import {cjk} from '@streamdown/cjk';
import hljs from 'highlight.js/lib/common';
import 'katex/dist/katex.min.css';
import './style.css';
const bridge=window.chrome.webview, root=createRoot(document.getElementById('chat'));
let agentMode=false,actionText="",rows=[],generation=0,busy=false,following=true,latest=null;
const send=(op,index=-1,text='')=>bridge.postMessage({op,index,text,generation});
const icons={copy:'M5 4V3Q5 1 7 1H13Q15 1 15 3V9Q15 11 13 11H12M3 5H9Q11 5 11 7V13Q11 15 9 15H3Q1 15 1 13V7Q1 5 3 5Z',ok:'M2 8L6 12L14 4',edit:'M2 14L3 10L12 1L15 4L6 13ZM10 3L13 6',retry:'M14 7A6 6 0 1 0 13 11M14 2V7H9',branch:'M3 15V2M3 11C3 5 13 10 13 1M9 5L13 1L16 5',raw:'M5 3L1 8L5 13M11 3L15 8L11 13M9 2L7 14',down:'M8 1V14M2 8L8 14L14 8'};
function Tool({op,label,action,disabled}){
 const [ok,set]=useState(false);
 return <button type="button" disabled={disabled} title={label} aria-label={label} onClick={()=>{action();if(op==='copy'){set(true);setTimeout(()=>set(false),1000)}}}><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round"><path d={icons[ok?'ok':op]}/></svg></button>;
}
const plugins={math:createMathPlugin({singleDollarTextMath:true,errorColor:'currentColor'}),cjk};
const components={
 a:({children,href})=><span className="link" title={href}>{children}</span>,
 img:({alt})=><span>{alt||'图片'}</span>,
 table:({children})=><div className="table"><table>{children}</table></div>,
 pre:({node,children})=>{
   const child=node?.children?.[0];
   if(child?.tagName!=='code')return <pre>{children}</pre>;
   const raw=child.children.map(n=>n.value||'').join('').replace(/\n$/,'');
   const lang=(child.properties?.className||[]).find(n=>n.startsWith('language-'))?.slice(9)||'';
   let highlighted=null;
   try{if(raw.length<40000&&lang&&hljs.getLanguage(lang))highlighted=hljs.highlight(raw,{language:lang,ignoreIllegals:true}).value}catch{}
   return <section className="code"><header>{lang||'代码'}<Tool op="copy" label="复制代码" action={()=>send('selection',-1,raw)}/></header><pre>{highlighted?<code dangerouslySetInnerHTML={{__html:highlighted}}/>:<code>{raw}</code>}</pre></section>;
 },
 code:({children})=><code>{children}</code>
};
function prepare(s){
 return s.replace(/^\x60{3,}[\s\S]*?^\x60{3,}[ \t]*$|^~~~[\s\S]*?^~~~[ \t]*$|\x60[^\x60\n]*\x60|\\\[([\s\S]*?)\\\]|\\\(([\s\S]*?)\\\)|\$\$([\s\S]*?)\$\$/gm,(all,b,i,d,pos)=>{
   if(i!==undefined)return '$'+i.trim()+'$';
   if(b!==undefined||d!==undefined){
     const left=s.slice(s.lastIndexOf('\n',pos-1)+1,pos);
     const indent=/^[ \t]*$/.test(left)?left:'';
     const lines=(b??d).trim().split('\n').map(x=>x.startsWith(indent)?x.slice(indent.length):x);
     return (left.trim()?'\n\n':'')+'$$\n'+indent+lines.join('\n'+indent)+'\n'+indent+'$$'+(/^[ \t]*(?:\r?\n|$)/.test(s.slice(pos+all.length))?'':'\n\n');
   }
   return all;
 });
}
class Safe extends React.Component {
 state={bad:false};
 static getDerivedStateFromError(){return {bad:true}}
 render(){return this.state.bad?<div className="raw">{this.props.text}</div>:this.props.children}
}
const Body=memo(function Body({text,live}){
 return <Safe key={live?'live':'final'} text={text}><Streamdown components={components} plugins={plugins} controls={false} skipHtml={true} rehypePlugins={[]} mode={live?'streaming':'static'} isAnimating={live} parseIncompleteMarkdown={live}>{prepare(text)}</Streamdown></Safe>
});
function VoiceText({m,live}){
 let end=m.text.length;
 const parts=m.voices.slice().reverse().map(v=>{
  const body=m.text.slice(end-v.length,end);end=Math.max(0,end-v.length-2);
  return {body:v.document?body.slice(v.title.length+1):body,title:v.title,document:v.document};
 }).reverse();
 return <>{parts.map((x,j)=><details className="voiceCard" key={j}>
 <summary><svg width="16" height="17" viewBox="0 0 16 17" fill="none" stroke="currentColor" strokeLinecap="round" strokeWidth="1.4"><path d={x.document?"M3 1h7l4 4v11H3z M10 1v5h4 M6 9h5 M6 12h4":"M1 6v4m3-7v10M7 1v15m3-12v8m3-6v4"}/></svg>{x.title}</summary>
 <div className="raw">{x.body}</div></details>)}{end>0&&<Body text={m.text.slice(0,end)} live={live}/>}</>
}
function TrialDetails({m}){
 const trials=m.trials||[];
 if(!trials.length)return <small className="verification">{m.verification}</small>
 const names={java:'Java',c:'C',cpp:'C++',python:'Python'};
 const norm=s=>s.replace(/\r\n/g,'\n').replace(/\n+$/,'');
 const show=s=>s==null?'未运行':s===''?'（空）':s;
 return <details className="checks" onClick={e=>{if(e.target.closest('summary'))following=false}}>
   <summary>{m.verification}</summary>
   {trials.map((r,i)=><section key={i}>
     <strong>第 {i+1} 轮 · {names[r.lang]||r.lang}</strong>
     <details><summary>送测源码</summary><pre>{r.source}</pre></details>
     {!r.samples.length&&<div>未运行样例</div>}
     {r.samples.map(([input,expected],j)=>{
       const actual=r.actual?.[j];
       return <div className="sample" key={j}>
        <b>样例 {j+1} · {actual==null?(r.error&&j===r.actual?.length?'运行异常':'未运行'):norm(actual)===norm(expected)?'通过':'不匹配'}</b>
        <div>输入</div><pre>{show(input)}</pre>
        <div>预期输出</div><pre>{show(expected)}</pre>
        <div>实际输出</div><pre>{show(actual??(j===r.actual?.length?r.partial:null))}</pre>
       </div>
     })}
     {r.error&&<pre>{r.error}</pre>}{r.review&&<div>{r.review}</div>}
   </section>)}
 </details>
}
const Message=memo(function Message({m,i,live,locked}){
 const [raw,toggle]=useState(false);
 return <article className={m.mine?'mine':m.error?'problem':''} data-index={i} aria-label={m.mine?"我":"AI"}>
 <div className={m.image?"payload picture":"payload"}>
 {m.image?<img className="photo" alt="图片" onClick={()=>send('copy',i)} src={'data:image/'+(m.image.startsWith('/9j/')?'jpeg':'png')+';base64,'+m.image}/>:raw||m.error?<div className="raw">{m.text}</div>:m.voices?.length?<VoiceText m={m} live={live}/>:<Body text={m.text||''} live={live}/>}
 </div>
 {m.incomplete&&!live&&<small className="interrupted">未完成</small>}
 {m.verification&&!live&&<TrialDetails m={m}/>}
 <nav>{!agentMode&&m.mine&&!m.image&&<Tool op="edit" label="编辑并另开分支" disabled={locked} action={()=>send('edit',i)}/>}
 <Tool op="copy" label="复制原文" action={()=>send('copy',i)}/>
 {!m.image&&!m.error&&<Tool op="raw" label={raw?'排版':'原文'} action={()=>toggle(!raw)}/>}
 {!agentMode&&!m.mine&&<Tool op="retry" label="重新生成" disabled={locked} action={()=>send('retry',i)}/>}
 {!agentMode&&!m.mine&&!m.error&&<Tool op="branch" label="从这里分支" disabled={locked} action={()=>send('branch',i)}/>}</nav>
 </article>
});
function bottom(){
 if(following&&!getSelection()?.toString())window.scrollTo(0,document.documentElement.scrollHeight);
 const jump=document.getElementById("jump");
 if(jump)jump.style.display=following?'none':'flex';
}
function Waiting({text}){
 return <div className="waiting" role="status" aria-live="polite"><i/><i/><i/><span>{text||"正在回复"}</span></div>
}
function Chat({list,id,locked,live}){
 useLayoutEffect(()=>{if(!list.length&&id===generation)send('cleared')},[id,list.length]);
 const waiting=locked&&list.length>0;
 useLayoutEffect(()=>{requestAnimationFrame(bottom)});
 return <>{!list.length&&!locked&&<div className="welcome">
 <div className="float-mark" aria-hidden="true"/>
 <span>有什么想问的？</span></div>}{list.map((m,i)=><Message key={id+':'+i} i={i} m={m} live={live&&i===list.length-1} locked={locked}/>)}{waiting&&<Waiting text={actionText}/>}<button id="jump" aria-label="回到最新消息" className="jump" onClick={()=>{following=true;bottom()}}><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.5"><path d={icons.down}/></svg></button></>
}
function draw(){root.render(<Chat list={rows} id={generation} locked={busy} live={latest}/>)}
new ResizeObserver(bottom).observe(document.getElementById('chat'));
addEventListener('scroll',()=>{following=document.documentElement.scrollHeight-innerHeight-scrollY<30;const j=document.querySelector('#jump');if(j)j.style.display=following?'none':'flex'});
addEventListener('pointerdown',()=>send('blur'));
addEventListener('mouseup',e=>{if(e.button===0&&!e.target.closest('button')){let s=getSelection().toString();if(s)send('selection',-1,s)}});
addEventListener('contextmenu',e=>{e.preventDefault();let s=getSelection().toString(),a=e.target.closest('article');if(s)send('selection',-1,s);else if(a)send('copy',Number(a.dataset.index))});
bridge.addEventListener('message',({data:p})=>{
 if(p.op==='reset'){getSelection()?.removeAllRanges();generation=p.id;rows=p.rows;following=true}
 else if(p.id!==generation)return;
 if(p.op==='append'){rows=rows.concat([p.row]);if(p.row.mine){getSelection()?.removeAllRanges();following=true}}
 if(p.op==='delta'&&rows.length&&p.index===rows.length-1){const prev=rows[rows.length-1];rows=rows.slice(0,-1).concat([{...prev,text:(prev.text||'')+(p.chunk||'')}])}
 if(p.op==='update'&&rows.length&&p.index===rows.length-1)rows=rows.slice(0,-1).concat([p.row]);
 if(p.ink){
   const style=document.body.style
   style.setProperty('--bubble',p.bubble+'%')
   document.body.style.setProperty('--ink',p.ink);document.body.style.setProperty('--ui',p.ui);document.body.style.setProperty('--weight',p.weight);document.body.style.setProperty('--sysWeight',p.sysWeight)}
 if(p.agent!==undefined)agentMode=p.agent;
 if(p.action!==undefined)actionText=p.action;
 if(!p.busy)actionText="";
 latest=p.live;busy=p.busy;draw();
});
send('ready');
