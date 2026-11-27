# NEOSPACE local demo service

Requires Node.js 24 or newer. No npm installation or third-party packages are required.

From the repository root:

```powershell
./Backend/start-local.ps1
node --test Backend/tests/*.test.mjs
```

The Unity demo connects to `http://127.0.0.1:8787`. The server reads `OPENAI_API_KEY` from the environment or the workspace's ignored `.env.local`; secrets never go into the Unity player. `/health` reports readiness without revealing credentials. Local sharing works without an AI key.

The SQLite database is `Backend/data/demo.sqlite`, with WAL sidecars. Stop the service before backing up that directory, or use SQLite's online backup facility. Keep this directory when updating the service: short codes are database references, not self-contained design payloads.

## Sharing

`POST /v1/designs` accepts `{code,name,description,isExample,thumbnailBase64?,design?,currentStructure?}`. It validates the full NS1/NSS1 envelope, CRC and decompression size. Unity still validates and restores the actual catalogue geometry. The response contains `shareId`, the full `code`, metadata and `createdUtc`. Each code points to an immutable design snapshot; a changed full configuration receives a new short ID. Saving identical content reuses its ID and retains the original metadata. The first explicit approval as an AI example may enrich its name, description, PNG thumbnail, readable design and actual-parts context. Later duplicate saves cannot overwrite the approved reference. The exact configuration, creation time and short ID never change. `currentStructure` allows up to 20,000 characters; thumbnails must be PNG, at most 1024 pixels per side and 512 KB. Existing local databases migrate additively on startup.

`GET /v1/designs/NS-XXXX-XXXX-XXXX` retrieves a snapshot. `GET /v1/examples?q=bed` searches approved names and descriptions; this is simple local word ranking, not model training or an embedding service. The generator receives at most two highest-ranked candidates, with recent approvals as the fallback when text gives no matching words. Each candidate has a shared label connecting its thumbnail, description, up to 6000 characters of parts context and optional readable `DesignSpec`. Manual structures can therefore be references without an AI-generated spec. The model is instructed to ignore irrelevant examples. Raw compressed codes are never used as model construction targets.

## Image chat

`POST /v1/chat` accepts `{message,imageBase64?,imageMime?,clearImage?,renderBase64?,renderMime?,conversationId?,currentDesign?,currentDesignIsAuthoritative?,currentStructure?}` and returns `{conversationId,message,design,usageUsd,totalUsageUsd}`. `design:null` means the assistant is asking a question or answering without building. All errors return `{error:{code,message}}`. Omitted/null image input retains the conversation's reference image; `clearImage:true` explicitly removes it (a simultaneous new image replaces it). `renderBase64` supplies a separately labelled current Unity render for comparison against the reference; this render is not retained as the reference. `currentStructure` is up to 20,000 characters describing actual scene state/manual edits. Send `currentDesignIsAuthoritative:true` with each app request: when its spec is null, this prevents the server from resurrecting an old generated scene from history. Only attach a spec if it still matches the actual full configuration. Detached populated scenes prompt for replacement permission instead of treating an ordinary edit as permission to discard manual changes. There are no automatic paid retries or image-refinement calls.

PNG/JPEG inputs must be at most 2048 pixels on each side and 4 MB. The Unity client should resize before upload. The server stores the latest selected image with the local conversation so follow-up changes retain visual context. Conversation text and reference images remain in the local database; there is no automatic upload of user saves into the approved example library. The chosen image, relevant conversation context, current design, optional current render and selected approved example descriptions/thumbnails/parts context are sent to OpenAI for requested generation. Requests set `store:false`; this is not a claim about provider-wide retention policies.

The default model is `gpt-5.4`, using Responses image input and strict structured outputs. The geometry contract is mirrored in `Assets/Scripts/AI/AIDesignSpec.cs`. Generated structures remain proposals until Unity builds/validates them. Unsupported images, provider refusals, malformed output and unavailable credit produce explicit errors; no canned result pretends to be a model response.

Provider failures emit a safe diagnostic record with HTTP status, provider error code/type, request ID and optional retry delay. The same metadata appears in the JSON error's `diagnostic` field. Raw provider messages, prompts, images and credentials are not logged. `insufficient_quota` and `credit_balance_exhausted` are distinguished from request/token rate limits even when both return HTTP 429; an unclassified 429 remains an explicit ambiguous usage-limit error rather than encouraging blind retries.

## Rulebook

`Backend/rulebook.md` is the owner's plain-text guidance for the assistant: one rule per line, `#` lines are notes. The file is read on every `/v1/chat` request, so a saved edit applies to the next generation without a restart. Active rules are appended to the system instructions as a numbered `OWNER RULEBOOK` section, before the accessory catalogue. Rules longer than 600 characters, or beyond about 12,000 characters in total, are skipped rather than truncated. `/health` reports `rulebookRules` and `rulebookSkipped` so an edit can be confirmed. Set `RULEBOOK_PATH` to use a different file; a missing file means no rules.

Rulebook text is trusted instruction, unlike approved examples, which are data. Only the person running the service should be able to edit the file; there is deliberately no API for writing it. Written rules guide the model and are not guaranteed: anything that must never be broken belongs in the Unity checker. A rule cannot make the model produce something the `DesignSpec` cannot express.

## Speed settings

`OPENAI_REASONING_EFFORT` (`none`, `minimal`, `low`, `medium`, `high`; default `low`) sets how long the model thinks before answering. `AI_EXAMPLE_COUNT` (0 to 2, default 2) sets how many approved examples travel with each request. Measured on 27 November 2026 with one four-piece bedroom prompt: medium with two examples took 20 to 25 s, low with two examples 7 to 13 s, low with none about 7 s, and none with none about 6 s; every result passed a basic layout check. That is one simple request, so raise the effort if harder requests (photo matching, crowded rooms) come back wrong.

## Spend control

`DEMO_BUDGET_USD` defaults to **25** and cannot exceed 25 in this demo. The persistent SQLite usage ledger is cumulative across restarts. Before each generation, it reserves a conservative text-byte token bound plus an image allowance and the configured output maximum. Successful responses replace the reservation with reported input/output token cost. A timeout or ambiguous provider failure keeps the reservation charged; it is not automatically retried. Cached input is deliberately charged at the higher normal rate in the estimate. This is an application estimate, not the provider's billing statement, and does not track calls made outside this service. Do not delete the usage database to continue testing without a new budget decision.

Default rates verified in official documentation: GPT-5.4 input US$2.50/million tokens, output US$15/million. `OPENAI_MAX_OUTPUT_TOKENS` defaults to 8000 (maximum 16000). `OPENAI_TIMEOUT_MS` defaults to 180000. A changed `OPENAI_MODEL` requires `OPENAI_INPUT_USD_PER_MILLION` and `OPENAI_OUTPUT_USD_PER_MILLION` to be explicitly configured. Use the provider's current prices.

## Preparing online deployment

The Dockerfile is a deployment starting point, not a deployed service. Build with `docker build -t neospace-demo Backend`. Provide `OPENAI_API_KEY` and a random `DEMO_ACCESS_TOKEN` of at least 24 characters through the hosting provider's secret settings; mount persistent storage at `/app/data`. Non-loopback binding is rejected without an access token. Unity must send that demo token as a bearer credential and use the deployed HTTPS endpoint. Never distribute the OpenAI key.

A shared demo token is suitable only for a small trusted demonstration, not public multi-user hosting. Before public use, add individual identity/access checks, per-user budgets, managed backups and HTTPS ingress. The current service is one Node process with one SQLite database and one concurrent AI request. Browser clients additionally require their exact origins in comma-separated `ALLOWED_ORIGINS`; no wildcard CORS is enabled. Windows Unity clients do not require CORS.

Official sources: [Responses structured outputs](https://developers.openai.com/api/docs/guides/structured-outputs), [image input](https://developers.openai.com/api/docs/guides/images-vision), [GPT-5.4 capabilities and prices](https://developers.openai.com/api/docs/models/gpt-5.4).
