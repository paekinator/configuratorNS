import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { deflateRawSync } from 'node:zlib';
import { Store } from '../store.mjs';
import { createService } from '../server.mjs';
import { DesignAI, estimateReservation, providerError, providerDiagnostic } from '../ai.mjs';
import { readConfig } from '../config.mjs';
import { crc32, validateConfiguration, imageInput, normalizeShareId } from '../validation.mjs';
import { validateDesign } from '../design-schema.mjs';

const golden='NS1-TlNDAQAAAQABAOIEAAAAvCOpXA';
const png='iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jFz8AAAAASUVORK5CYII=';
function configuration(body, space=false) {
  const bytes=Buffer.concat([Buffer.from(space ? [78,83,83,1] : [78,83,67,1,1]),deflateRawSync(Buffer.from(body))]);
  const crc=Buffer.alloc(4);crc.writeUInt32LE(crc32(bytes));
  return (space ? 'NSS1-' : 'NS1-')+Buffer.concat([bytes,crc]).toString('base64url');
}
function spec() { return {
  schemaVersion:1,title:'Sage bedroom',summary:'A low bed with a tall headboard.',assumptions:['Dimensions estimated from image.'],
  roomWidthMm:5000,roomDepthMm:5000,cameraYawDegrees:-35,cameraPitchDegrees:25,
  objects:[{id:'bed',kind:'bed',xMm:0,zMm:0,yawDegrees:0,widthMm:1800,depthMm:2150,heightMm:400,levels:1,bays:2,
    headboardHeightMm:1100,panelColor:'#A1B2C3',frameColor:'#EEEEDD',accentColor:'#ABC4B2',backPanel:false,sidePanels:false}],decor:[]
}; }
// rulebookPath is blank so the owner's real rulebook never changes these tests.
function config(overrides={}) { return {...readConfig({}),apiKey:'test-only-not-a-real-key',rulebookPath:'',hardwareLimitsPath:'',...overrides}; }
function output(value, usage={input_tokens:1000,output_tokens:100}) {
  return {ok:true,status:200,json:async()=>({status:'completed',usage,output:[{type:'message',content:[{type:'output_text',text:JSON.stringify(value)}]}]})};
}

test('existing Unity golden code and compressed piece/space envelopes validate; corruption does not',()=>{
  assert.equal(validateConfiguration(golden),golden);
  assert.equal(validateConfiguration(configuration('binary payload')).startsWith('NS1-'),true);
  assert.equal(validateConfiguration(configuration('S1\n',true)).startsWith('NSS1-'),true);
  assert.throws(()=>validateConfiguration(golden.slice(0,-1)+'B'),/checksum|malformed/);
  assert.throws(()=>validateConfiguration('NS1-garbage!'),/complete/);
  assert.throws(()=>validateConfiguration(configuration(Buffer.alloc(8_000_001))),/size limit/);
});

test('database short codes persist and identify immutable exact design revisions',()=>{
  const folder=mkdtempSync(join(tmpdir(),'neospace-test-'));const path=join(folder,'db.sqlite');
  let store=new Store(path);
  try {
    const first=store.saveDesign({code:golden,name:'Bed',description:'Sage headboard',isExample:false,design:spec()});
    assert.match(first.shareId,/^NS-[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$/);
    const duplicate=store.saveDesign({code:golden,name:'Changed name',description:'Changed',isExample:true});
    assert.equal(duplicate.shareId,first.shareId);assert.equal(duplicate.name,'Changed name');assert.equal(duplicate.isExample,true);
    const changed=store.saveDesign({code:configuration('different design'),name:'Bed edited',description:'',isExample:false});
    assert.notEqual(changed.shareId,first.shareId);
    store.close();store=new Store(path);
    assert.equal(store.getDesign(first.shareId).code,golden);
    assert.equal(store.examples('headboard')[0].shareId,first.shareId);
    assert.equal(store.examples('headboard')[0].design.objects[0].kind,'bed');
  } finally {store.close();rmSync(folder,{recursive:true,force:true});}
});

test('approving an existing share enriches its reference once without changing saved content',()=>{
  const store=new Store(':memory:');
  try {
    const shared=store.saveDesign({code:golden,name:'Shared design',description:'',isExample:false});
    const ordinary=store.saveDesign({code:golden,name:'Unapproved metadata',description:'Not approved',thumbnailBase64:png,isExample:false});
    assert.equal(ordinary.name,'Shared design');assert.equal(ordinary.thumbnailBase64,'');
    const approved=store.saveDesign({code:golden,name:'Sage bed reference',description:'Sage bed with a tall headboard',
      isExample:true,thumbnailBase64:png,currentStructure:'Part 42 at mm 0,400,0; panel #A1B2C3',design:spec()});
    assert.equal(approved.shareId,shared.shareId);assert.equal(approved.code,golden);assert.equal(approved.createdUtc,shared.createdUtc);
    assert.equal(approved.name,'Sage bed reference');assert.equal(approved.thumbnailBase64,png);assert.equal(approved.design.title,'Sage bedroom');
    const example=store.examples('sage bed')[0];
    assert.equal(example.thumbnailBase64,png);assert.match(example.currentStructure,/#A1B2C3/);assert.equal('code' in example,false);
    const second=store.saveDesign({code:golden,name:'Changed approval',description:'Overwrite',isExample:true,currentStructure:'Overwrite'});
    assert.equal(second.name,approved.name);assert.equal(second.currentStructure,approved.currentStructure);
    const manualCode=configuration('manually edited bed');
    store.saveDesign({code:manualCode,name:'Prior shared label',description:'',isExample:false,design:spec()});
    const manual=store.saveDesign({code:manualCode,name:'Manual reference',description:'Actual current parts',isExample:true,
      design:null,thumbnailBase64:png,currentStructure:'Part 7 at mm 0,0,0'});
    assert.equal(manual.design,null);assert.match(manual.currentStructure,/Part 7/);
  } finally {store.close();}
});

test('request boundary validates image dimensions, colours, unique ids and supported kinds',()=>{
  assert.equal(imageInput(png,'image/png').width,1);
  assert.throws(()=>imageInput(png,'image/gif'),/PNG or JPEG/);
  const large=Buffer.from(png,'base64');large.writeUInt32BE(3000,16);
  assert.throws(()=>imageInput(large.toString('base64'),'image/png'),/2048/);
  assert.equal(normalizeShareId('ns-abcd-2345-efgh'),'NS-ABCD-2345-EFGH');
  assert.throws(()=>normalizeShareId('NS-0000-OOOO-IIII'),/format/);
  assert.equal(validateDesign(spec()).title,'Sage bedroom');
  const duplicate=spec();duplicate.objects.push({...duplicate.objects[0]});assert.throws(()=>validateDesign(duplicate),/unique/);
  const invalid=spec();invalid.objects[0].panelColor='red';assert.throws(()=>validateDesign(invalid),/panelColor/);
  invalid.objects[0].panelColor='#AABBCC';invalid.objects[0].kind='bunk_bed';assert.throws(()=>validateDesign(invalid),/available choice/);
});

test('budget reserves atomically, reconciles usage, and retains uncertain calls',()=>{
  const store=new Store(':memory:');
  try {
    const one=store.reserve('gpt-5.4',0.2,0.25);
    assert.throws(()=>store.reserve('gpt-5.4',0.1,0.25),/budget/);
    assert.equal(store.reconcile(one,{input_tokens:1000,output_tokens:100},config()),0.004);
    const two=store.reserve('gpt-5.4',0.1,0.25);store.uncertain(two);
    assert.equal(store.usage().uncertainUsd,0.1);
    assert.equal(store.usage().totalUsd,0.10400000000000001);
    assert.throws(()=>readConfig({DEMO_BUDGET_USD:'26'}),/between/);
    assert.throws(()=>readConfig({OPENAI_MODEL:'different-model'}),/prices/);
    assert.throws(()=>readConfig({HOST:'0.0.0.0'}),/ACCESS_TOKEN/);
  } finally {store.close();}
});

test('image chat uses actual image, strict schema and current design; recolour retains conversation image',async()=>{
  const store=new Store(':memory:');const requests=[];
  const ai=new DesignAI(store,config(),{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Updated the blue panels.',design:spec()});}});
  try {
    const first=await ai.chat({message:'Make a bed like this',imageBase64:png,imageMime:'image/png'});
    assert.equal(first.design.objects[0].kind,'bed');assert.equal(first.usageUsd,0.004);
    assert.equal(requests[0].text.format.strict,true);assert.equal(requests[0].store,false);
    assert.match(requests[0].input.at(-1).content.find(x=>x.type==='input_image').image_url,/^data:image\/png;base64,/);
    const current=spec();current.objects[0].panelColor='#0000FF';
    const next=await ai.chat({message:'Make the headboard taller',conversationId:first.conversationId,currentDesign:current});
    assert.equal(next.conversationId,first.conversationId);
    assert.equal(requests[1].input.some(x=>typeof x.content==='string' && x.content.includes('#0000FF')),true);
    assert.equal(requests[1].input.at(-1).content.some(x=>x.type==='input_image'),true);
    assert.equal(store.history(first.conversationId).length,4);
  } finally {store.close();}
});

test('reference and current render are distinct; clearImage removes only retained reference',async()=>{
  const store=new Store(':memory:');const requests=[];
  const ai=new DesignAI(store,config(),{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Refined colours.',design:spec()});}});
  try {
    const first=await ai.chat({message:'Build',imageBase64:png,imageMime:'image/png'});
    await ai.chat({message:'Refine resemblance',conversationId:first.conversationId,renderBase64:png,renderMime:'image/png',currentStructure:'The headboard was manually raised.'});
    const content=requests[1].input.at(-1).content;
    assert.equal(content.filter(x=>x.type==='input_image').length,2);
    assert.equal(content.some(x=>x.text?.includes('CURRENT UNITY RENDER')),true);
    assert.equal(requests[1].input.some(x=>typeof x.content==='string' && x.content.includes('manually raised')),true);
    await ai.chat({message:'Now blue',conversationId:first.conversationId,clearImage:true});
    assert.equal(requests[2].input.at(-1).content.some(x=>x.type==='input_image'),false);
    assert.ok(estimateReservation(requests[1],config(),2)>estimateReservation(requests[1],config(),1));
  } finally {store.close();}
});

test('approved manual references include at most two labelled thumbnails and bounded parts, counted in budget',async()=>{
  const store=new Store(':memory:');const requests=[];
  const ai=new DesignAI(store,config(),{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Proposed bed.',design:spec()});}});
  try {
    for (let i=0;i<3;i++) store.saveDesign({code:configuration('example '+i),name:'Bed '+i,description:'Sage bedroom',isExample:true,
      thumbnailBase64:png,currentStructure:'Part 123; '.repeat(2000)});
    store.saveDesign({code:golden,name:'Unapproved bed',description:'Sage bedroom',isExample:false,thumbnailBase64:png});
    await ai.chat({message:'Make a sage bed',imageBase64:png,imageMime:'image/png'});
    const sent=requests[0];const exampleContent=sent.input[0].content;
    const metadata=exampleContent.filter(x=>x.text?.startsWith('APPROVED_EXAMPLE')).map(x=>JSON.parse(x.text.split('\n').slice(1).join('\n')));
    assert.equal(metadata.length,2);assert.ok(metadata.every(x=>x.label.includes('Approved example') && x.currentStructure.length===6000));
    assert.equal(exampleContent.filter(x=>x.type==='input_image').length,2);
    assert.equal(JSON.stringify(sent).includes('Unapproved bed'),false);assert.equal(JSON.stringify(sent).includes('NS1-'),false);
    const reserved=store.db.prepare('SELECT reserved_usd FROM usage').get().reserved_usd;
    assert.equal(reserved,estimateReservation(sent,config(),3));
    assert.ok(reserved>estimateReservation(sent,config(),1));
  } finally {store.close();}
});

test('authoritative null current design does not resurrect a stale scene from chat history',async()=>{
  const store=new Store(':memory:');const requests=[];
  const ai=new DesignAI(store,config(),{fetchImpl:async(_url,options)=>{requests.push(JSON.parse(options.body));return output({message:'Can I replace your manually edited scene?',design:null});}});
  try {
    const conversation=store.conversation(null,null);
    store.addMessage(conversation.id,'assistant',JSON.stringify({message:'Old bedroom',design:spec()}));
    await ai.chat({message:'Make it blue',conversationId:conversation.id,currentDesign:null,currentDesignIsAuthoritative:true,currentStructure:'Live scene: 20 beams, 4 panels.'});
    assert.equal(requests[0].input.some(x=>typeof x.content==='string' && x.content.startsWith('CURRENT_DESIGN (')),false);
    assert.equal(requests[0].input.some(x=>typeof x.content==='string' && x.content.startsWith('CURRENT_DESIGN_BINDING')),true);
  } finally {store.close();}
});

test('provider quota errors and malformed designs stay explicit, never substitute a fake scene',async()=>{
  const store=new Store(':memory:');
  try {
    const quota=new DesignAI(store,config(),{fetchImpl:async()=>({ok:false,status:429,json:async()=>({error:{code:'insufficient_quota'}})})});
    await assert.rejects(quota.chat({message:'Bed'}),e=>e.code==='api_credits');assert.equal(store.usage().totalUsd,0);
    const invalid=new DesignAI(store,config(),{fetchImpl:async()=>output({message:'Done',design:{title:'Bad'}})});
    await assert.rejects(invalid.chat({message:'Bed'}),e=>e.code==='invalid_model_design');assert.equal(store.usage().totalUsd,0.004);
    const offline=new DesignAI(store,config(),{fetchImpl:async()=>{throw new Error('network');}});
    await assert.rejects(offline.chat({message:'Bed'}),e=>e.code==='provider_connection');assert.ok(store.usage().uncertainUsd>0);
    const missing=new DesignAI(store,config({apiKey:''}));await assert.rejects(missing.chat({message:'Bed'}),e=>e.code==='api_key_missing');
  } finally {store.close();}
});

test('429 billing and rate-limit failures are distinct and diagnostics contain no raw message',()=>{
  assert.equal(providerError(429,{error:{type:'insufficient_quota'}}).code,'api_credits');
  assert.equal(providerError(429,{error:{code:'credit_balance_exhausted'}}).code,'api_credits');
  assert.equal(providerError(429,{error:{code:'credit_balance_exhausted',type:'insufficient_quota',message:'No credits remaining.'}}).code,'api_credits');
  assert.equal(providerError(429,{error:{code:null,message:'You exceeded your current quota, please check your plan and billing details.'}}).code,'api_credits');
  assert.equal(providerError(429,{error:{code:'billing_hard_limit_reached'}}).code,'api_credits');
  assert.equal(providerError(429,{error:{code:'rate_limit_exceeded',message:'Tokens per min exceeded'}}).code,'api_rate_limit');
  assert.equal(providerError(429,{error:{message:'Unknown provider limit'}}).code,'api_usage_limit');
  const safe=providerDiagnostic(429,{error:{code:'insufficient_quota',type:'requests',message:'Do not log this raw provider text or image content'}},new Headers({'x-request-id':'req_abc123xyz','retry-after':'30'}));
  assert.deepEqual(safe,{status:429,providerCode:'insufficient_quota',providerType:'requests',requestId:'req_abc123xyz',retryAfterSeconds:30});
  assert.equal(JSON.stringify(safe).includes('raw provider'),false);
  const hostile=providerDiagnostic(429,{error:{code:'sk-not-a-real-key-secret',type:'not safe\n'}},new Headers({'x-request-id':'untrusted-value'}));
  assert.equal(hostile.providerCode,'');assert.equal(hostile.providerType,'');assert.equal(hostile.requestId,'');
});

test('reservation excludes base64 text and bounds remaining input before any charge',()=>{
  const body={input:[{role:'user',content:[{type:'input_text',text:'hello'},{type:'input_image',image_url:'data:'+ 'A'.repeat(5_000_000)}]}]};
  assert.ok(estimateReservation(body,config(),true)<1);
  body.input[0].content[0].text='x'.repeat(90_000);assert.throws(()=>estimateReservation(body,config(),true),/too large/);
});

test('HTTP sharing can run without API key and rejects wrong tokens, origins and malformed input',async()=>{
  const settings=config({port:0,apiKey:'',token:'test-demo-token-for-http-only'});
  const service=createService(settings,{store:new Store(':memory:'),catalogue:[]});
  await new Promise(resolve=>service.server.listen(0,'127.0.0.1',resolve));
  const base=`http://127.0.0.1:${service.server.address().port}`;
  const headers={'Content-Type':'application/json',Authorization:'Bearer '+settings.token};
  try {
    assert.equal((await (await fetch(base+'/health')).json()).aiConfigured,false);
    assert.equal((await fetch(base+'/v1/designs',{method:'POST',headers:{'Content-Type':'application/json'},body:'{}'})).status,401);
    const shared=await fetch(base+'/v1/designs',{method:'POST',headers,body:JSON.stringify({code:golden,name:'Demo bed',description:'',isExample:true,thumbnailBase64:png,currentStructure:'Part 12 at mm 0,400,0'})});
    assert.equal(shared.status,201);const saved=await shared.json();
    assert.equal(saved.currentStructure,'Part 12 at mm 0,400,0');assert.equal(saved.thumbnailBase64,png);
    const loaded=await fetch(base+'/v1/designs/'+saved.shareId,{headers});assert.equal((await loaded.json()).code,golden);
    assert.equal((await fetch(base+'/v1/designs',{method:'POST',headers,body:'{broken'})).status,400);
    assert.equal((await fetch(base+'/v1/designs',{method:'POST',headers,body:JSON.stringify({code:golden,name:'Too long',currentStructure:'x'.repeat(20001)})})).status,400);
    assert.equal((await fetch(base+'/v1/designs',{method:'POST',headers:{...headers,Origin:'https://untrusted.example'},body:'{}'})).status,403);
    assert.equal((await fetch(base+'/v1/chat',{method:'POST',headers,body:JSON.stringify({message:'Bed'})})).status,503);
    assert.equal((await fetch(base+'/v1/designs/NS-ABCD-2345-EFGH',{headers})).status,404);
  } finally {await service.close();}
});
