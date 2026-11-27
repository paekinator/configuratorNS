# NEOSPACE original Decor sources

The numbered recipes implement the 94 families in `NEOSPACE_Configurator_Asset_Checklist.pdf` (Contextual Assets V3). The existing stable `neospace.decor.*` identifiers and exact inventory names are retained. Generic original designs contain no downloaded meshes or third-party texture imagery.

## Files

- `models_household.py`: 1–32 and 87, with open/folded/hanging/rolled/crockery/packet and bedding-size choices.
- `models_electronics.py`: 33–50 and 88–94, including open and closed laptop.
- `models_workshop.py`: 51–86, including cutting/ESD mat, thread/yarn, fabric roll, open carton and beaker size choices.
- `Blends/`: 116 editable Blender documents: 94 default forms and 22 additional geometry variants. Named construction parts and modifiers remain editable; shared image paths are relative to the project.
- `mattress-sizes.json`: the seven Australian mattress presets, their permanent variant IDs and physical width/length, shared by the household generator and Unity collection builder. Dimensions follow the [SleepMaker size guide](https://www.sleepmaker.com.au/pages/mattress-size-guide).
- `BuildReports/`: one machine-readable report per model form, containing the family ID, variant ID, measured dimensions, exported path, material names and triangle counts.
- `create_materials.py`, `materials.json`, `decor_geometry.py`: reproducible original PBR surfaces and the shared Blender material setup.
- `build_collection.py`: source authoring, geometry checks, UV preparation, runtime consolidation, FBX export and three detail levels.
- `review_collection.py`: labelled contact sheets assembled from actual Unity camera renders.

Runtime exports are under `Assets/Decor/Models`, materials under `Assets/Decor/Materials`, and shared 512px texture maps under `Assets/Decor/Textures`. Prefabs and 384px rendered thumbnail sprites are under `Assets/Resources/Decor`. The existing catalogue JSON is the stable asset resolver.

## Regeneration

Use Blender 4.5 LTS and Python with NumPy/Pillow. The portable Blender used for this build lives in the ignored local `tmp/decor-tools` folder and is not a project dependency.

1. Run `python Tools/DecorSource/create_materials.py` to regenerate the shared maps.
2. Run `blender --background --python Tools/DecorSource/build_collection.py` to rebuild the complete collection. Append `-- 6 7 28` to rebuild selected inventory numbers, including their variants.
3. In a disposable copy of the project, run Unity's `NEOSPACE > Decor > Build original collection` editor command. The batch entry is `DecorCollectionBuilder.Build`. It rebuilds URP materials, prefabs, geometry choices, real thumbnails and front/back/underside evidence. The command replaces only generated collection assets and catalogue metadata; run it in a copy while another Unity editor has the main project open.
4. Run `ConfiguratorValidation.Run` in that copy to exercise the existing configurator and complete collection save/replay tests. Batch validation enters Play mode and exits when the suite is finished; do not add `-quit` to this validation invocation.
5. Inspect the actual renders and resolve defects before transferring the generated assets and their `.meta` files back together. Preserve GUIDs when rebuilding.

## Asset contract

Source geometry uses metres, Blender Z up and -Y front. The FBX importer and prefab builder bake the Unity axis correction into the visual hierarchy. Prefab roots remain position zero, identity rotation and unit scale, with a bottom-centre pivot. `DecorInstance` applies the existing NEOSPACE unit conversion on its visual child, leaving saved logical scale independent of import units.

The FBX files contain consolidated `Model_LOD0`, `Model_LOD1` and `Model_LOD2` meshes. Runtime detail is capped at 60,000 triangles per model form, with approximately 52% and 22% detail levels for distance. Original `.blend` sources retain their construction detail. Each model form has a passive box collider and a LOD group; variant colliders activate with their geometry.

Geometry variants are children of the same prefab and have permanent `VariantId` values. The existing configuration record already persists that value. `DefaultModelRoot` and `DecorMaterialVariant.ModelRoot` connect saved choices to the correct geometry. Unknown variant IDs are retained in the record while the default geometry remains available.

Mattress sizes are Single 920 × 1880, Long Single 920 × 2030, King Single 1070 × 2030, Double 1370 × 1880, Queen 1530 × 2030, King 1830 × 2030 and Super King 2030 × 2030 mm (width × length). All share a 255.845 mm model height. The September 2026 sizing update corrects Single's former 2030 mm length to 1880 mm and places piping and flat webbing handles within the stated footprint; the earlier handles made the full model approximately 73 mm wider than its nominal size. Queen remains the empty saved variant ID (`default` in source files), while `single` and `king` keep their existing saved IDs. Bed linen retains its separate three presets.

The texture suffixes are `BaseColor` (sRGB), `Normal` (normal-map import), `MetallicSmoothness` (linear, metallic red and smoothness alpha), and `Roughness` (Blender source). Unity uses URP/Lit, shared materials, mipmaps, compressed textures and no CPU texture copies. Glass uses URP alpha transparency and double-sided rendering; it does not simulate optical refraction or caustics.

## Acceptance and limits

The inventory and verification evidence are in `projects/configurator/validation/decor-collection`. The original complete-collection validation ran on 2026-09-23; it covered 112 forms before the mattress expansion. `asset-validation.json` checks actual prefabs, shaders, materials, thumbnails, dimensions, colliders, identifiers and variant paths. The runtime suite tests all 94 families through the existing editable save/reopen mechanism, subsequent edits and missing-asset preservation. See the delivery notes for dated validation results for later changes.

These are original procedural models and surface textures, not scans. Visual review and target-device profiling are separate from successful file generation. The Editor rendering probe reports its hardware and workload; it must not be described as a mobile/WebGL performance certification. See [the delivery notes](../../projects/configurator/docs/decor-collection.md) for the actual run results and remaining limitations.
