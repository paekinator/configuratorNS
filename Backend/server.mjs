import http from 'node:http';
import { timingSafeEqual } from 'node:crypto';
import { readFileSync, existsSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadLocalEnv, readConfig, backendRoot } from './config.mjs';
import { Store } from './store.mjs';
import { DesignAI } from './ai.mjs';
import { loadRulebook } from './rulebook.mjs';
import { validateDesign } from './design-schema.mjs';
import { HttpError, fail, text, plainObject, validateConfiguration, normalizeShareId, imageInput } from './validation.mjs';

function json(response, status, value) {
  const body = JSON.stringify(value);
  response.writeHead(status, {'Content-Type':'application/json; charset=utf-8','Content-Length':Buffer.byteLength(body),'Cache-Control':'no-store','X-Content-Type-Options':'nosniff'});
  response.end(body);
}
function readJson(request, limit) {
  if (!/^application\/json(?:;|$)/i.test(request.headers['content-type'] || '')) throw new HttpError(415,'json_required','Send application/json.');
  if (Number(request.headers['content-length'] || 0) > limit) throw new HttpError(413,'request_too_large','This request exceeds the demo upload limit.');
  return new Promise((resolveBody,reject) => {
    let size=0,failed=false; const chunks=[];
    request.on('data', chunk => {
      if (failed) return;
      size += chunk.length;
      if (size > limit) { failed=true; chunks.length=0; reject(new HttpError(413,'request_too_large','This request exceeds the demo upload limit.')); return; }
      chunks.push(chunk);
    });
    request.on('end', () => {
      if (failed) return;
      try { const value=JSON.parse(Buffer.concat(chunks).toString('utf8')); plainObject(value); resolveBody(value); }
      catch (error) { reject(error instanceof HttpError ? error : new HttpError(400,'invalid_json','The request contains invalid JSON.')); }
    });
    request.on('error', () => reject(new HttpError(400,'request_interrupted','The upload was interrupted.')));
  });
}
function authorised(request, token) {
  if (!token) return true;
  const actual=Buffer.from(request.headers.authorization || ''), expected=Buffer.from('Bearer ' + token);
  return actual.length===expected.length && timingSafeEqual(actual,expected);
}
export function readCatalogue() {
  const path=resolve(backendRoot,'catalogue.json');
  return existsSync(path) ? JSON.parse(readFileSync(path,'utf8')) : [];
}

export function createService(config, {store=new Store(config.dbPath),fetchImpl,catalogue=readCatalogue()} = {}) {
  const ai=new DesignAI(store,config,{fetchImpl,catalogue});
  const catalogueIds=new Set(catalogue.map(x=>x.id));
  const server=http.createServer(async (request,response) => {
    try {
      const origin=request.headers.origin;
      if (origin && !config.allowedOrigins.includes(origin)) throw new HttpError(403,'origin_denied','This browser origin is not allowed.');
      if (origin) { response.setHeader('Access-Control-Allow-Origin',origin); response.setHeader('Vary','Origin'); }
      if (request.method==='OPTIONS') {
        response.writeHead(204,{'Access-Control-Allow-Methods':'GET,POST,OPTIONS','Access-Control-Allow-Headers':'Content-Type,Authorization'}); response.end(); return;
      }
      if (['127.0.0.1','localhost','::1'].includes(config.host)) {
        const host=request.headers.host || '';
        if (!/^(localhost|127\.0\.0\.1|\[::1\])(?::\d+)?$/i.test(host)) throw new HttpError(403,'host_denied','This service accepts local hostnames only.');
      }
      const url=new URL(request.url,'http://localhost');
      if (request.method==='GET' && url.pathname==='/health') {
        const rulebook=loadRulebook(ai.rulebookPath);
        json(response,200,{status:'ok',service:'neospace-demo',schemaVersion:1,aiConfigured:!!config.apiKey,model:config.model,budgetUsd:config.maxUsd,rulebookRules:rulebook.rules.length,rulebookSkipped:rulebook.dropped,...store.usage()}); return;
      }
      if (!authorised(request,config.token)) throw new HttpError(401,'unauthorised','The demo access token is missing or invalid.');
      if (request.method==='POST' && url.pathname==='/v1/designs') {
        const body=await readJson(request,config.maxBodyBytes);
        const input={code:validateConfiguration(body.code),name:text(body.name,'Design name',100),description:text(body.description,'Description',2000,{optional:true}),isExample:body.isExample===true};
        input.currentStructure=text(body.currentStructure,'Current structure',20000,{optional:true});
        if (body.thumbnailBase64) input.thumbnailBase64=imageInput(body.thumbnailBase64,'image/png',{maxBytes:512*1024,maxDimension:1024}).base64;
        if (Object.hasOwn(body,'design')) input.design=body.design === null ? null : validateDesign(body.design,catalogueIds);
        json(response,201,store.saveDesign(input)); return;
      }
      if (request.method==='GET' && url.pathname.startsWith('/v1/designs/')) {
        const shareId=normalizeShareId(decodeURIComponent(url.pathname.slice('/v1/designs/'.length)));
        const design=store.getDesign(shareId);
        if (!design) throw new HttpError(404,'design_not_found','That sharing code was not found on this backend.');
        json(response,200,design); return;
      }
      if (request.method==='GET' && url.pathname==='/v1/examples') {
        json(response,200,{examples:store.examples(text(url.searchParams.get('q') || '','Search',200,{optional:true}),20)}); return;
      }
      if (request.method==='POST' && url.pathname==='/v1/chat') {
        const body=await readJson(request,config.maxBodyBytes);
        json(response,200,await ai.chat(body)); return;
      }
      throw new HttpError(404,'not_found','Endpoint not found.');
    } catch (error) {
      if (response.headersSent) { response.end(); return; }
      const safe=error instanceof HttpError ? error : new HttpError(500,'internal_error','The local service could not complete the request.');
      json(response,safe.status,{error:{code:safe.code,message:safe.message,...(safe.diagnostic ? {diagnostic:safe.diagnostic} : {})}});
    }
  });
  server.requestTimeout=20000; server.headersTimeout=10000; server.keepAliveTimeout=5000;
  return {server,store,ai,close:() => new Promise(resolveClose=>server.close(()=>{store.close();resolveClose();}))};
}

if (process.argv[1] && resolve(process.argv[1])===fileURLToPath(import.meta.url)) {
  try {
    loadLocalEnv();
    const config=readConfig();
    const service=createService(config);
    service.server.on('error',error=>{console.error(`NEOSPACE service could not start (${error.code || 'error'}).`);process.exitCode=1;});
    service.server.listen(config.port,config.host,()=>console.log(`NEOSPACE demo service: http://${config.host}:${config.port} | AI ${config.apiKey ? 'configured' : 'not configured'} | Budget US$${config.maxUsd}`));
    const shutdown=()=>{service.server.close(()=>{service.store.close();process.exit(0);});setTimeout(()=>process.exit(0),3000).unref();};
    process.on('SIGINT',shutdown);process.on('SIGTERM',shutdown);
  } catch (error) { console.error(error.message);process.exitCode=1; }
}
