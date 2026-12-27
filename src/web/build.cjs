const esbuild=require('esbuild');
const fs=require('fs'),path=require('path');
const woff2Only={
 name:'woff2-only',
 setup(build){
  build.onLoad({filter:/katex\.min\.css$/},args=>{
   let css=fs.readFileSync(args.path,'utf8');
   css=css.replace(/,url\([^)]*\.woff\) format\(["']woff["']\)/g,'').replace(/,url\([^)]*\.ttf\) format\(["']truetype["']\)/g,'');
   return {contents:css,loader:'css',resolveDir:path.dirname(args.path)};
  });
 }
};
const result=esbuild.buildSync({entryPoints:['app.jsx'],bundle:true,minify:true,platform:'browser',target:'chrome115',define:{'process.env.NODE_ENV':'"production"'},loader:{'.svg':'dataurl','.woff2':'dataurl'},plugins:[woff2Only],outdir:'dist',metafile:true,legalComments:'eof'});
const packages=new Set();
for(let f of Object.keys(result.metafile.inputs)){
 let d=path.dirname(f);
 while(d.startsWith('node_modules')){
  if(fs.existsSync(d+'/package.json')&&JSON.parse(fs.readFileSync(d+'/package.json')).name){packages.add(d);break;}
  d=path.dirname(d)
 }
}
let credits='';
for(const d of [...packages].sort()){
 const p=JSON.parse(fs.readFileSync(d+'/package.json'));
 credits+=p.name+' '+p.version+' '+p.license+'\n';
 for(const name of fs.readdirSync(d).filter(n=>/^(licen[sc]e|notice)(\.|$)/i.test(n)))if(fs.statSync(d+'/'+name).isFile())credits+=fs.readFileSync(d+'/'+name,'utf8')+'\n';
}
fs.writeFileSync('dist/notices.txt',credits);
