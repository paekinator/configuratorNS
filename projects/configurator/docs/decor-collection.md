# Decor collection delivery

All 94 numbered families from the attached NEOSPACE Contextual Assets V3 inventory are supplied and registered. There are no missing inventory items. Twenty-two additional selectable forms bring the total to 116 models, including the expanded seven-size mattress family. Inventory names and permanent `neospace.decor.*` identifiers are preserved.

## Collection and locations

- **94 ready-to-place prefabs and rendered thumbnails:** `Assets/Resources/Decor/Prefabs` and `Assets/Resources/Decor/Thumbnails`.
- **116 editable Blender sources:** `Tools/DecorSource/Blends`; matching FBX exports are in `Assets/Decor/Models`.
- **45 shared URP/Lit materials and 180 original PBR maps:** `Assets/Decor/Materials` and `Assets/Decor/Textures`.
- **Library metadata:** `Assets/Resources/Decor/decor-catalogue.json`, including permanent identifiers, names, keywords, measured dimensions, placement permissions and variant mappings.
- **Complete per-item checklist:** [inventory.json](../validation/decor-collection/inventory.json), with each source, export, prefab, thumbnail and variant accounted for.
- **Source and rebuilding guide:** [Tools/DecorSource/README.md](../../../Tools/DecorSource/README.md).

The twelve browsing categories contain: Art & textiles (5), Books & personal (11), Dining & everyday (12), Electronics (18), Equipment (4), Garden & leisure (5), Lighting (2), Making & tools (13), Plants & artwork (4), Retail & packing (8), Safety & science (6), and Soft furnishings (6).

Each model form has three levels of detail, shared materials and a passive selection collider. Runtime geometry is capped at 60,000 triangles per form at the highest level. Source geometry retains editable construction parts. Prefabs respect the configurator's calibrated scale, and textures use appropriate colour-space, normal-map, mipmap and compression settings.

## Using and saving

Open **Decor** in the existing Design or Space dock. Search or choose a category, then drag an item onto a suitable surface. Existing selection, movement, rotation, duplication, deletion and Undo/Redo workflows include decor. Relevant size and variant choices appear when an item is selected. See [decor-feature.md](decor-feature.md) for controls.

Decor uses the existing configuration save mechanism. Stable asset and instance IDs, transforms, appearance choices and surface attachments travel with the editable configuration. Missing assets retain their saved records, and older designs remain compatible. There is no separate decor save step.

The furnished example is [furnished-showcase.ns1](../validation/decor-collection/furnished-showcase.ns1), an ordinary configuration code that can be opened through the existing configuration-code workflow. It contains 34 original structural parts, six panels and 28 decor instances. [View its Unity render](../validation/decor-collection/furnished-showcase.png).

## Mattress sizing update — 2026-09-29

The mattress family has seven Australian presets: Single 920 × 1880, Long Single 920 × 2030, King Single 1070 × 2030, Double 1370 × 1880, Queen 1530 × 2030, King 1830 × 2030 and Super King 2030 × 2030 mm (width × length). The shared source of truth is `Tools/DecorSource/mattress-sizes.json`, based on the [SleepMaker size guide](https://www.sleepmaker.com.au/pages/mattress-size-guide).

The update corrects Single's former 2030 mm length to 1880 mm and keeps the complete footprint within each stated width/length by replacing protruding rope handles with flat webbing handles and insetting edge piping. All sizes retain a common 255.845 mm height. The existing saved IDs for Queen, King and Single are preserved. Bed linen remains a separate three-size family. See [the size control guide](decor-feature.md#mattress-sizes) for usage.

Focused Unity verification passed **156 UI checks and 289 mattress runtime checks with zero failures**, covering all seven real models, exact footprints, active colliders, bottom pivots, displayed dimensions, two save/clear/reopen cycles, later edits, duplication, surface attachment, deletion and Undo/Redo. The models and their Unity renders were reviewed, and all **116 editable source files reopened** with their external textures resolved. See the [focused results](../validation/decor-collection/mattress-sizes-20260929/validation-results.txt), [mattress checks](../validation/decor-collection/mattress-sizes-20260929/mattress-sizes-verification.txt), [actual size-control screenshot](../validation/decor-collection/mattress-sizes-20260929/decor-size-ui.png) and [editable seven-size example](../validation/decor-collection/mattress-sizes-20260929/mattress-sizes.ns1).

The refreshed library validator reports 94 available families, zero missing assets and zero errors. One renderer-count warning counts all 21 renderers across the seven mattress forms and their three detail levels; only one model form is active at a time. The existing Editor Search indexing diagnostic is recorded separately from the passing application checks. Verified assets and their GUID metadata were transferred together into the main project.

The original validation and performance measurements below predate this sizing update; they are not new results for the expanded mattress family.

## Original collection verification — 2026-09-23

Validation ran on 2026-09-23 in an isolated copy of this project using Unity 6000.5.0f1 and the actual configurator scene, lighting and URP pipeline. That delivery contained 112 model forms (94 defaults and 18 variants). Verified assets and their GUID metadata were then transferred into the main project.

- Library validation: **94 available, zero missing, zero errors and zero warnings**.
- All **112 editable sources reopened** with their external texture references resolved.
- Reviewed actual Unity renders from the front, back and underside for all 94 families, plus variant views; corrected visible defects before the final build. Renders and contact sheets are under `projects/configurator/validation/decor-collection`.
- **1,696 pure checks**, existing runtime regression suites, **1,367 collection checks** and **192 furnished-scene checks** passed with zero application test failures. Coverage includes browsing/search, placement/edit/history, variants, saved transforms and appearance, subsequent edits, old configurations, missing assets, copying and structural workflows.
- The furnished configuration was saved, cleared and reopened as editable objects. Its re-encoded configuration matched exactly; [the comparison](../validation/decor-collection/furnished-showcase-roundtrip-diff.txt) contains no differing fields. This exercise also fixed fallback-pose drift caused by legacy structural millimetre rounding during restoration.

Detailed results are [validation-results.txt](../validation/decor/validation-results.txt), [asset-validation.json](../validation/decor/asset-validation.json), [editable-source-validation.json](../validation/decor-collection/editable-source-validation.json) and [furnished-showcase-verification.txt](../validation/decor-collection/furnished-showcase-verification.txt). The validation log separately records one existing Unity Editor Search database indexing exception; it did not fail the application suites.

## Original performance observations and limits — 2026-09-23

The Editor rendering probe exercised 30 authored props over 180 explicit 1600 × 1000 renders on an AMD Radeon RX 9060 XT using Direct3D12. Mean CPU render submission was 2.24 ms (95th percentile 2.70 ms); Unity reported 295 draw calls and 230,492 rendered triangles. Loading the complete catalogue's prefabs took 1.55 seconds; the furnished capture/restore probe took approximately 1.21/48.83 ms. [The full report](../validation/decor-collection/decor-collection-runtime.json) describes the measurement scope.

These Editor observations are not GPU frame times or standalone-player frame rates. Performance acceptance on supported Windows builds, WebGL browsers and mobile devices remains outstanding. Loaded prefab assets remain cached for the session; large scenes need device-specific memory and draw-call review.

The collection uses original procedural models and surface textures, not scans. Glass uses URP alpha transparency without optical refraction or caustics. Selection and collision use conservative bounds; unusual hollow or concave arrangements can need further collider tuning. No required inventory family is left as a placeholder.
