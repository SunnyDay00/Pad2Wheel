// Execute the shipped page's own JS with deterministic sensor + transport fixtures.
// This is not a test of a physical handset, browser certificate trust or Wake Lock support.
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const html = readFileSync(join(__dirname, '../../desktop-v1/Phone/index.html'), 'utf8');
const source = html.match(/<script>([\s\S]+?)<\/script>/)[1];
async function simulate(steering,dashboard=true) {
  const fields = Object.fromEntries([...html.matchAll(/id="([^"]+)"/g)].map(m => [m[1], {style:{},value:''}]));
  let sock, tick, n=0, hidden, disconnected=false, awake=false, requested=0;
  const events = {}, packets = [];
  const window = {
    isSecureContext:true, addEventListener:(k,v)=>events[k]=v,
    removeEventListener:k=>delete events[k],
  };
  const ctx = {
    document: {getElementById:id=>fields[id], addEventListener:(key,val)=>{if(key==='visibilitychange') hidden=val}},
    location: {hash:'#fixture',host:'127.0.0.1:38671',pathname:'/'},history:{replaceState(){}},
    performance:{now:()=>n}, window,
    setTimeout:()=>1, clearTimeout:()=>{},setInterval:cb=>{tick=cb;return 1},clearInterval:()=>{},
    navigator:{wakeLock:{request:async()=>{awake=true;return {release:async()=>{awake=false}}}}},
    DeviceMotionEvent:{requestPermission:async()=>{requested++;return 'granted'}},
    WebSocket:class{constructor(url){assert.equal(url,'wss://127.0.0.1:38671/wheel');sock=this;this.readyState=1;this.bufferedAmount=0}
      send(value){packets.push(value)}close(){disconnected=true}}
  };
  vm.runInNewContext(steering ? source : source.replace("const needsMotion=true;", "const needsMotion=false;"), ctx);
  await fields.connect.onclick();
  sock.onopen();assert.equal(packets.shift(),'fixture');
  const message = m=>sock.onmessage({data:JSON.stringify(m)});
  message({key:'fixture',steering,dashboard});
  await new Promise(resolve=>setImmediate(resolve));
  const frame = {echo:700, angle:45, live:true, ready:true, fresh:true, stage:4, gas:255, brake:0, hz:60, ping:14};
  message({...frame,live:false,ready:false,running:false,fresh:false});
  assert.match(fields.msg.textContent,/启动/);assert.equal(fields.center.disabled,true);
  if(!dashboard){
    message({echo:701,running:true});
    assert.equal(fields.angle.hidden,true);assert.equal(fields.center.hidden,true);
    assert.equal(fields.stats.hidden,true);assert.match(fields.msg.textContent,/回中/);
    n=500;events.devicemotion({timeStamp:200,rotationRate:{alpha:-90,beta:4,gamma:5},accelerationIncludingGravity:{x:1,y:9.7,z:0}});
    assert.equal(disconnected,true);assert.match(fields.guide.textContent,/积压/);
    return;
  }
  message(frame);
  assert.equal(fields.angle.textContent,'45.0°'); assert.match(fields.stats.textContent,/14 ms/);
  assert.equal(awake,true); assert.equal(fields.center.disabled,false);
  fields.center.onclick(); assert.deepEqual(JSON.parse(packets.pop()),[700,1]);
  if(steering) {
    assert.equal(fields.dial.style.transform,'rotate(-45deg)');
    assert.equal(requested,1);
    function move(t){
      n=t;events.devicemotion({timeStamp:t,rotationRate:{alpha:-90,beta:4,gamma:5},accelerationIncludingGravity:{x:1,y:9.7,z:0}})
    }
    move(100);sock.bufferedAmount=4096;move(150);move(200);sock.bufferedAmount=0;move(250);
    assert.deepEqual(JSON.parse(packets.at(-1)),[700,4,250,13.5,4,5,-90,1,9.7,0,0]);
    move(500); assert.equal(disconnected,true);assert.equal(events.devicemotion,undefined);
  } else {
    assert.equal(requested,0);assert.equal(events.devicemotion,undefined);assert.equal(fields.dial.style.transform,'');
    n=80;tick();assert.deepEqual(JSON.parse(packets.pop()),[700,0]);
    ctx.document.hidden=true;hidden();assert.equal(disconnected,true);
  }
  assert.equal(awake,false);assert.equal(fields.dial.hidden,true);
}
(async()=>{await simulate(true);await simulate(false);await simulate(true,false);console.log('PASS: shipped HTML / sensor integration across dropped sends / dashboard / recenter / wake lock / disconnect')})().catch(e=>{console.error(e);process.exitCode=1});
