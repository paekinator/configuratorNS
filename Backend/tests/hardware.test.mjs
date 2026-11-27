import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Store } from '../store.mjs';
import { DesignAI } from '../ai.mjs';
import { readConfig } from '../config.mjs';
import { loadHardwareLimits, hardwarePrompt } from '../hardware.mjs';

function spec() { return {
  schemaVersion:1,title:'Bench',summary:'A bench.',assumptions:[],
  roomWidthMm:5000,roomDepthMm:5000,cameraYawDegrees:-35,cameraPitchDegrees:25,
  objects:[{id:'bench',kind:'bench',xMm:0,zMm:0,yawDegrees:0,widthMm:1449,depthMm:569,heightMm:403,levels:1,bays:2,
    headboardHeightMm:0,panelColor:'#A1B2C3',frameColor:'#EEEEDD',accentColor:'#ABC4B2',backPanel:false,sidePanels:false}],decor:[]
}; }
function output(value) {
  return {ok:true,status:200,json:async()=>({status:'completed',usage:{input_tokens:1000,output_tokens:100},output:[{type:'message',content:[{type:'output_text',text:JSON.stringify(value)}]}]})};
}

test('the shipped hardware limits file is valid and every assumed limit is labelled as assumed',()=>{
  const limits=loadHardwareLimits(readConfig({}).hardwareLimitsPath);
  assert.ok(limits.length>=6);
  const byId=Object.fromEntries(limits.map(x=>[x.id,x]));
  assert.equal(byId.jointCantileverFailureNm.status,'measured');
  assert.equal(byId.jointCantileverFailureNm.rule,'');
  assert.equal(byId.maxPeopleSpanMm.status,'assumed');
  assert.match(byId.maxPeopleSpanMm.rule,new RegExp(`at most ${byId.maxPeopleSpanMm.value} mm`));
  assert.equal(limits.some(x=>x.rule.includes('{value}')),false);
  const prompt=hardwarePrompt(limits);
  assert.match(prompt,/HARDWARE LIMITS[\s\S]*- \(assumed\) [\s\S]*- \(unknown\) No load rating exists/);
  assert.equal(prompt.includes('jointCantileverFailureNm'),false);
});

test('a missing or malformed limits file means no limits, and bad entries are dropped',()=>{
  const dir=mkdtempSync(join(tmpdir(),'neospace-hardware-'));
  try {
    assert.deepEqual(loadHardwareLimits(''),[]);
    assert.deepEqual(loadHardwareLimits(join(dir,'none.json')),[]);
    const bad=join(dir,'bad.json');writeFileSync(bad,'{ not json');
    assert.deepEqual(loadHardwareLimits(bad),[]);
    const mixed=join(dir,'mixed.json');
    writeFileSync(mixed,JSON.stringify({limits:[{id:'a',value:5,unit:'mm',status:'confirmed',rule:'At most {value} mm.'},{id:'b',value:'x',status:'assumed',rule:'r'},{id:'c',value:1,status:'made-up',rule:'r'},null]}));
    assert.deepEqual(loadHardwareLimits(mixed),[{id:'a',value:5,unit:'mm',status:'confirmed',rule:'At most 5 mm.'}]);
    assert.equal(hardwarePrompt([]),'');
  } finally {rmSync(dir,{recursive:true,force:true});}
});

test('limits reach the model before the owner rulebook and an edited number applies to the next request',async()=>{
  const dir=mkdtempSync(join(tmpdir(),'neospace-hardware-'));const path=join(dir,'limits.json');const rules=join(dir,'rulebook.md');
  writeFileSync(path,JSON.stringify({limits:[{id:'maxPeopleSpanMm',value:1056,unit:'mm',status:'assumed',rule:'Benches: at most {value} mm between posts.'}]}));
  writeFileSync(rules,'Benches are always ivory.\n');
  const store=new Store(':memory:');const requests=[];
  const config={...readConfig({}),apiKey:'test-only-not-a-real-key',hardwareLimitsPath:path,rulebookPath:rules};
  const ai=new DesignAI(store,config,{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Done.',design:spec()});}});
  try {
    await ai.chat({message:'A bench'});
    const first=requests[0].instructions;
    assert.match(first,/- \(assumed\) Benches: at most 1056 mm between posts\./);
    assert.ok(first.indexOf('HARDWARE LIMITS')<first.indexOf('OWNER RULEBOOK'));
    assert.ok(first.indexOf('OWNER RULEBOOK')<first.indexOf('AVAILABLE_ACCESSORIES='));
    writeFileSync(path,JSON.stringify({limits:[{id:'maxPeopleSpanMm',value:880,unit:'mm',status:'confirmed',rule:'Benches: at most {value} mm between posts.'}]}));
    await ai.chat({message:'A bench'});
    assert.match(requests[1].instructions,/- \(confirmed\) Benches: at most 880 mm between posts\./);
  } finally {store.close();rmSync(dir,{recursive:true,force:true});}
});
