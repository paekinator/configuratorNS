# Decor inventory and production asset handoff

The required inventory is **94 families** from `NEOSPACE_Configurator_Asset_Checklist.pdf`, Contextual Assets V3. Every numbered name is represented exactly in `Assets/Resources/Decor/decor-catalogue.json`. The catalogue groups these families into twelve browsing categories and adds search keywords, measured default dimensions, permitted supporting surfaces and resize policy.

**Collection supplied: 94 families, with 22 additional geometry variants.** Original editable Blender sources, 116 FBX model forms, shared URP PBR materials, colliders, three detail levels and actual Unity-rendered thumbnails are supplied. See `Tools/DecorSource/README.md` for source files and reproducible authoring. The per-item inventory is `projects/configurator/validation/decor/asset-inventory.json`; visual and runtime evidence is in `projects/configurator/validation/decor-collection`. The original collection-wide checks are dated 2026-09-23 and precede the mattress expansion; see the delivery notes for validation dates. These are original procedural models and textures, not scans. Unavailable future assets still remain explicit in the library.

The catalogue's physical dimensions are measured from each imported default model in millimetres. They describe original generic designs, not replicas of manufacturer products. Alternative forms retain their own authored sizes. Mattress width and length follow Australian presets in the [SleepMaker size guide](https://www.sleepmaker.com.au/pages/mattress-size-guide), recorded in `Tools/DecorSource/mattress-sizes.json`. See [Mattress sizes](decor-feature.md#mattress-sizes) for all seven dimensions. The inventory descriptions are preserved as source context; they are not instructions to modify the rest of the project.

## Registering an asset

1. Supply a model and its licensed textures with sufficient detail for close configurator views. Keep model source, licence and any required attribution with the asset. The licence must permit distribution in the built configurator.
2. Create a prefab under `Assets/Resources/Decor/Prefabs/<family>.prefab`. All art is lazy loaded through its extensionless Resources path; identifiers in saved configurations never contain filenames or asset-array indices.
3. Open **NEOSPACE > Decor > Register production asset**. Choose the existing checklist family, its prefab and a recognisable sprite thumbnail. Record the source, licence and attribution. The resulting ScriptableObject is stored under `Assets/Resources/Decor/Definitions` and starts unavailable.
4. Inspect the definition. Match `SizeMm` to the final prefab, verify allowed surfaces, and configure optional material variants. Preserve `Id` and `ChecklistNumber` permanently. Additional families may be added with new `neospace.decor.*` identifiers and checklist number `0`; do not reuse a retired identifier.
5. Run **NEOSPACE > Decor > Validate library**. This checks all 94 inventory numbers, duplicate registrations, physical dimensions, missing references, licence metadata, thumbnails, colliders, material shaders and variant mappings. It also warns about geometry, renderer and texture costs. Imported assets with a resource path are checked even while unavailable.
6. Visually review the asset in the actual configurator lighting, then enable `Ready`, clear the missing reason, and validate again. Re-enter Play mode to reload the library. Confirm placement, selection, duplicate/delete, undo/redo and save/close/reopen for that asset.

Do not mark entries available until actual production art is imported and reviewed. A checked `Ready` flag is an authoring declaration; the validator and real-device testing are still necessary.

## Scale, orientation and surfaces

The project uses `NeospaceUnits`, currently **0.01 Unity units per millimetre**, based on its existing structural prefabs. Ordinary Unity art authored in metres therefore needs a factor of ten in this project. Do not assume the configurator uses one Unity unit per metre.

Author the decor visual prefab in metres, upright on local `+Y`, with local `+Z` facing forward. Set its root position and rotation to zero and root scale to one. A bottom-centre pivot is preferred for floor and surface objects. The runtime places from rendered bounds, so off-centre model geometry still seats on the support. Wall-facing objects should have their back toward local `-Z`; local `+Z` points outward from the wall. Their scale and thickness must be plausible, with no surrounding furniture or support structure merged into the family.

`PrefabUnitsPerMetre` defaults to `1`. The runtime visual child receives `DefaultScale = NeospaceUnits.Mm(1000) / PrefabUnitsPerMetre`; the placed instance keeps its independent logical scale. This prevents unit conversion from contaminating saved user resizing. Use `SizeMm` in width (X), height (Y), depth (Z) order. Prefer separate approved size presets for products whose physical proportions should not be stretched. Resize is disabled by default for devices, tools and most measured products.

`DecorPlacement` is a bit mask: Floor `1`, Wall `2`, Surface `4`. Small props are surface items; artwork/screens can use a wall or a supporting surface, while floor-capable bags, cartons and towers permit both floor and surface. Any specialised mount should be reviewed on the intended structural surface.

Add simple enabled non-trigger colliders to the visual prefab for picking. Avoid detailed mesh colliders unless they are necessary. Decor that must support other props needs a collider matching the usable surface. Any rigidbody must be kinematic; props must remain stable while users edit the design.

## Materials, thumbnails and variants

The project runs **Unity 6000.5.0f1 with Universal Render Pipeline 17.5.0**, with PC and Mobile quality assets. Use compatible URP Lit/PBR materials with consistent albedo, normal, smoothness and metallic conventions. Correct glass/foliage transparency, believable fabric/wood/metal roughness, clean shading and realistic proportions need visual review. Material compatibility validation alone does not prove visual quality.

Create a consistently framed 256-512px sprite thumbnail from the actual final model. Use matching lighting and clear silhouettes across the collection. Leave thumbnail fields empty until the real art exists; availability text identifies missing art.

`DecorMaterialVariant` uses a permanent `Id`, a display `Name`, and material assignments addressed by prefab-relative renderer path and material slot. Materials are shared across instances. Maintain renderer paths and variant ids as part of the asset's saved-data contract. `SupportsColor` is an explicit opt-in for families whose material supports user colour changes. Do not enable arbitrary tinting on printed artwork, screens or materials where it would harm realism.

Mattress geometry presets keep a common bottom-centre pivot and 255.845 mm height. Quilting, piping and webbing handles fit within each named width and length. The `single` ID now uses the correct 1880 mm length; `long-single` provides the 2030 mm option. Existing `single`, `king` and empty Queen IDs remain valid, with saved instance positions and attachments retained. Bed linen's three independent choices are unchanged.

## Runtime loading and missing assets

`DecorLibrary.Entries`, `Find(id)` and `Search(query, category)` share one catalogue and identifier map. Entries and thumbnails are lightweight; model geometry loads on demand. Concurrent asynchronous requests for a prefab share one resource request, and loaded prefab references are reused. Avoid calling `Resources.LoadAll<GameObject>` on the entire collection.

ScriptableObject registrations override matching catalogue ids. The JSON remains the complete required inventory even before art is supplied. A missing model load returns `null` and marks that family unavailable for the session; it never falls back to a different model. Saved records retain their original asset identifier so the runtime can restore them after the correct asset returns.

Material variants referenced by a registration are small shared assets and may load with that registration. Keep texture sharing deliberate, and avoid creating a complete independent texture set per cosmetic colour option. For substantially larger future libraries, replace the Resources resolver behind `DecorLibrary` with Addressables while retaining the same persistent ids and catalogue API.

## Acceptance and performance

The validator reports missing inventory separately from errors in an imported asset. Reports are written to `projects/configurator/validation/decor/asset-validation.json`. `DecorLibrarySelfTest.RunAll` verifies identifier resolution, complete checklist coverage, metadata contracts, combined keyword search, empty results, unit conversion and completion of unavailable loads.

Initial review thresholds are warnings, not measured device budgets: add LODs when a family exceeds 60,000 triangles, investigate more than twelve renderers, use suitable compressed platform texture formats, and review textures above 2048px. Enable mipmaps for scene textures and disable unnecessary Read/Write copies. Reuse geometry and PBR materials; do not reduce detail until surfaces become visibly faceted. Mark small decor static only if the selected batching strategy is compatible with runtime editing.

A representative furnished scene must be profiled on the actual Windows, WebGL and supported mobile targets before setting device budgets. The delivered Editor probe records its exact hardware and rendering workload, plus load and save/replay timing. It does not certify mobile/browser performance. A furnished example uses actual NEOSPACE structures and ordinary editable configuration data; see the collection evidence and delivery notes.
