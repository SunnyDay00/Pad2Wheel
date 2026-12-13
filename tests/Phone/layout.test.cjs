// Optional Playwright layout QA. No network, game, sensor or steering output.
const { chromium }=require('playwright'),assert=require('node:assert/strict'),fs=require('node:fs');
(async()=>{
 const b=await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined,headless:true});
 try {
 const p=await b.newPage({locale:'zh-CN',hasTouch:true,isMobile:true,viewport:{width:844,height:390}});
 const pageErrors=[]; p.on('pageerror',e=>pageErrors.push(e.message));
 await p.route('https://127.0.0.1:38671/',r=>r.fulfill({contentType:'text/html',body:fs.readFileSync(__dirname+'/../../desktop-v1/Phone/index.html','utf8')}));
 await p.addInitScript(()=>{
   window.WebSocket=class{constructor(){window.sock=this;this.readyState=1;this.bufferedAmount=0;setTimeout(()=>this.onopen(),0)}send(s){if (s==='placeholder')this.onmessage({data:JSON.stringify({steering:false,dashboard:true,key:'ui'})});else if(JSON.parse(s)[1]===1){window.didCenter=true;input.centerId=JSON.parse(s)[2];input.centerState='accepted'}}close(){}};
   window.input={echo:1234,angle:-27.5,gas:198,brake:12,hz:59.9,ping:4,ready:true,live:true,running:true,stage:4,fresh:true,race:{state:'live',kmh:184,gear:5,rpm:6870,limit:8050}};
   window.paint=()=>sock.onmessage({data:JSON.stringify(input)});
   setInterval(()=>{if(window.sock?.onmessage)paint()},50);
 });
 await p.goto('https://127.0.0.1:38671/#placeholder');
 await p.click('#connect');await p.waitForSelector('#cockpit.race');
 for(const [w,h] of [[844,390],[390,844],[667,375],[360,640],[320,480],[1024,768],[768,1024],[896,414],[740,320]]){
   await p.setViewportSize({width:w,height:h});
   for(const live of [true,false]){
     await p.evaluate(v=>{input.race.state=v?'live':'waiting';paint()},live);
     if(process.env.COCKPIT_SHOTS)await p.screenshot({path:process.env.COCKPIT_SHOTS+'/cockpit-'+w+'-'+Number(live)+'.png'});
     const errors=await p.evaluate(()=>{
       const rect=id=>document.getElementById(id).getBoundingClientRect();
       const errors=[];
       for(const id of ['angle','center','msg','drive','pedals','stats','feed','rpm','power']){
         const r=rect(id);
         if (r.right>innerWidth+1||r.bottom>innerHeight+1||r.x<0||r.y<0)errors.push(id+' clipping');
       }
       for(const id of ['gasBar','brakeBar','gasValue','brakeValue','feed','stats']){
         const a=rect('dial'),r=rect(id);
         if (r.left<a.right && r.right>a.left && r.top<a.bottom && r.bottom>a.top)errors.push('dial vs '+id);
       }
       return errors;
     });
     assert.deepEqual(errors,[],w+'x'+h+' live='+live+' '+errors);
     await p.locator('#center').tap();assert(await p.evaluate(()=>window.didCenter));await p.evaluate(()=>window.didCenter=false);
   }
 }
 assert.deepEqual(pageErrors,[]);console.log('PASS: 9 viewports × 2 display states, pedal clearance, clipping and recenter tap');
 }finally{await b.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
