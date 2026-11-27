import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Store } from '../store.mjs';
import { createService } from '../server.mjs';
import { DesignAI } from '../ai.mjs';
import { readConfig, backendRoot } from '../config.mjs';
import { parseRulebook, loadRulebook, rulebookPrompt, RULEBOOK_MAX_CHARS, RULE_MAX_CHARS } from '../rulebook.mjs';

function spec() { return {
  schemaVersion:1,title:'Sage bedroom',summary:'A low bed.',assumptions:[],
  roomWidthMm:5000,roomDepthMm:5000,cameraYawDegrees:-35,cameraPitchDegrees:25,
  objects:[{id:'bed',kind:'bed',xMm:0,zMm:0,yawDegrees:0,widthMm:1800,depthMm:2150,heightMm:400,levels:1,bays:2,
    headboardHeightMm:1100,panelColor:'#A1B2C3',frameColor:'#EEEEDD',accentColor:'#ABC4B2',backPanel:false,sidePanels:false}],decor:[]
}; }
function output(value) {
  return {ok:true,status:200,json:async()=>({status:'completed',usage:{input_tokens:1000,output_tokens:100},output:[{type:'message',content:[{type:'output_text',text:JSON.stringify(value)}]}]})};
}

test('rulebook keeps one rule per line and ignores notes, blanks and list decoration',()=>{
  const parsed=parseRulebook('# a note\n\n- Beds wider than 1600 mm use 3 bays.\n2. Shelves over 1500 mm   get a back panel.\n   \n#off rule\nDesks face a wall.\r\n');
  assert.deepEqual(parsed.rules,['Beds wider than 1600 mm use 3 bays.','Shelves over 1500 mm get a back panel.','Desks face a wall.']);
  assert.equal(parsed.dropped,0);
  assert.equal(rulebookPrompt([]),'');
  assert.match(rulebookPrompt(parsed.rules),/OWNER RULEBOOK[\s\S]*\n1\. Beds wider[\s\S]*\n3\. Desks face a wall\.\n$/);
});

test('oversized rules and rules beyond the total limit are skipped and counted, not truncated',()=>{
  const long='x'.repeat(RULE_MAX_CHARS+1);
  assert.deepEqual(parseRulebook(`ok rule\n${long}`),{rules:['ok rule'],dropped:1});
  const line='y'.repeat(500);
  const many=parseRulebook(Array.from({length:40},()=>line).join('\n'));
  assert.equal(many.rules.length,Math.floor(RULEBOOK_MAX_CHARS/500));
  assert.equal(many.rules.length+many.dropped,40);
});

test('a missing rulebook means no rules and the shipped starter file switches nothing on',()=>{
  assert.deepEqual(loadRulebook(''),{rules:[],dropped:0});
  assert.deepEqual(loadRulebook(join(tmpdir(),'neospace-no-such-rulebook.md')),{rules:[],dropped:0});
  assert.equal(readConfig({}).rulebookPath,join(backendRoot,'rulebook.md'));
});

test('rules reach the model as instructions and an edit applies to the next request without a restart',async()=>{
  const dir=mkdtempSync(join(tmpdir(),'neospace-rulebook-'));const path=join(dir,'rulebook.md');
  const store=new Store(':memory:');const requests=[];
  const config={...readConfig({}),apiKey:'test-only-not-a-real-key',rulebookPath:path};
  const ai=new DesignAI(store,config,{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Done.',design:spec()});}});
  try {
    await ai.chat({message:'A bed please'});
    assert.equal(requests[0].instructions.includes('OWNER RULEBOOK'),false);
    writeFileSync(path,'# my rules\nBeds wider than 1600 mm use at least 3 bays.\n');
    await ai.chat({message:'A bed please'});
    assert.match(requests[1].instructions,/OWNER RULEBOOK[\s\S]*1\. Beds wider than 1600 mm use at least 3 bays\./);
    assert.equal(requests[1].instructions.includes('my rules'),false);
    assert.ok(requests[1].instructions.indexOf('OWNER RULEBOOK')<requests[1].instructions.indexOf('AVAILABLE_ACCESSORIES='));
    writeFileSync(path,'Shelves over 1500 mm get a back panel.\n');
    await ai.chat({message:'A shelf please'});
    assert.equal(requests[2].instructions.includes('Beds wider'),false);
    assert.match(requests[2].instructions,/1\. Shelves over 1500 mm get a back panel\./);
    // Rules are owner instructions, so they never travel in the user-visible input turns.
    assert.equal(JSON.stringify(requests[2].input).includes('back panel'),false);
  } finally {store.close();rmSync(dir,{recursive:true,force:true});}
});

test('health reports how many rules are active and how many were skipped',async()=>{
  const dir=mkdtempSync(join(tmpdir(),'neospace-rulebook-'));const path=join(dir,'rulebook.md');
  writeFileSync(path,`Rule one.\nRule two.\n${'z'.repeat(RULE_MAX_CHARS+1)}\n`);
  const service=createService({...readConfig({}),apiKey:'',rulebookPath:path},{store:new Store(':memory:'),catalogue:[]});
  await new Promise(resolve=>service.server.listen(0,'127.0.0.1',resolve));
  try {
    const {port}=service.server.address();
    const health=await (await fetch(`http://127.0.0.1:${port}/health`)).json();
    assert.equal(health.rulebookRules,2);assert.equal(health.rulebookSkipped,1);
  } finally {await service.close();rmSync(dir,{recursive:true,force:true});}
});
