# Decor integration

The Decor software is integrated into the existing Unity configurator. The original collection now supplies all **94 required families**, with **22 additional geometry variants** across **116 model forms**, editable Blender sources, URP materials and rendered thumbnails. The inventory preserves every numbered entry from `NEOSPACE_Configurator_Asset_Checklist.pdf`. See the collection delivery notes for verification dates and platform limitations.

## Using Decor

Open **Decor** in the existing dock in either Design or Space. Search names, categories and keywords, or filter the 12 categories. Missing library artwork is labelled **Asset required**. Once a validated asset is registered, its real thumbnail and drag-to-place action become available.

Drag an available card into the scene, or click it and then click a valid surface. The actual model previews its placement with an outline; unsuitable surfaces or overlapping objects show invalid feedback. Floor, wall and surface permissions belong to each asset family. Placement snaps to 10 mm; hold Shift for unsnapped placement. R rotates a preview, and Esc cancels it. Wall-mounted items align to the surface normal.

Click placed decor to select it. Drag to move, or use M; R rotates, Ctrl/Cmd+D duplicates, and Delete removes. The dock exposes the same actions, optional proportional resizing, material variants and tint when an asset supports them. Existing Undo/Redo controls apply. A cancelled move retains the original saved placement.

Unavailable saved items remain in the design. The **unavailable saved items · View** control lets users inspect and explicitly remove those records; loading never swaps them for unrelated geometry.

## Mattress sizes

In Design, place a **Mattress**, select it, then choose **Size** in the Decor dock. The seven Australian presets use these dimensions (width × length):

- Single: **920 × 1880 mm**.
- Long Single: **920 × 2030 mm**.
- King Single: **1070 × 2030 mm**.
- Double: **1370 × 1880 mm**.
- Queen: **1530 × 2030 mm**.
- King: **1830 × 2030 mm**.
- Super King: **2030 × 2030 mm**.

Dimensions follow the [SleepMaker mattress size guide](https://www.sleepmaker.com.au/pages/mattress-size-guide). Every preset keeps the same approximately 256 mm thickness. Size changes are part of the normal editable configuration and use the existing save and Undo/Redo workflows.

Single now has its correct 1880 mm length; choose Long Single for 2030 mm. The earlier turning handles extended the model approximately 73 mm beyond its named width; the new flat handles and piping fit within the stated footprint. Existing Queen, King and Single choices keep their saved identifiers and placement. Bed linen still has its independent Queen, King and Single presets; a mattress size change does not resize linen automatically.

## Persistence and architecture

- `DecorLibrary` reads lightweight Resources JSON metadata and optional production ScriptableObject overrides. Asset IDs are permanent; models load on demand and repeated instances share prefab resources/materials.
- `DecorInstance` owns editable runtime state, appearance and logical surface attachment. Structural Transform roots remain unchanged. Positions in saved records are physical metres, with calibrated conversion through `NeospaceUnits`; scale is dimensionless and rotation is a quaternion.
- `DecorController` shares gesture arbitration, active-tool cancellation, status feedback, keyboard focus rules and existing workspace histories. Space mesh surfaces supplement its enclosing structural selection boxes so decor can land on shelves.
- The existing NS1 configuration payload has an additive `0x20` decor block; NSS1 spaces carry the same data and stable structural instance IDs. There is no new saving service or separate decor file. Project save/reopen, existing local persistence, code copy/share and editable exports carry it automatically.
- Each record stores its unique instance ID, stable asset ID, world pose, logical scale, variant/material IDs, tint, parent/surface identity, local pose and support normal. Unknown art and appearance IDs remain in saved data.
- Build and Space histories include decor. Mode switches isolate the two workspaces. Furnished block placement, duplication and clipboard stamping remap IDs and preserve attachments. The existing unsaved-work comparison now includes decor.
- Asset loading is asynchronous; metadata is present immediately, so saving while art loads still captures complete records. Failed configuration replay restores the previous objects and their exact poses.

## Assets and release validation

See [decor-assets.md](decor-assets.md) for the complete inventory, authoring contract, URP materials, thumbnails, resource registration and acceptance checks. The editor menu **NEOSPACE / Decor / Validate library** writes a machine-readable report identifying missing items and invalid supplied assets.

`ConfiguratorValidation.Run` includes catalogue and search checks, backwards-compatible codec cases, clipboard record transforms, real filesystem persistence checks, baked UI checks, runtime placement/edit/history tests and transactional restore/mode/copy tests. Runtime geometry fixtures are disposable, editor-only tests and are never shipped as decor.

The original delivery validation record (2026-09-23) is `projects/configurator/validation/decor/validation-results.txt`. Model views, contact sheets, source checks and a furnished editable example are in `projects/configurator/validation/decor-collection`. See the delivery notes for later focused validation reports.

The original collection was imported, measured and reviewed in Unity on 2026-09-23; those results cover the 112 model forms delivered at that time. See [decor-collection.md](decor-collection.md) for dated visual evidence, source locations and measured Editor rendering observations. Standalone Windows, WebGL and mobile performance acceptance remains outstanding. Dense-scene collision checks conservatively use visual bounds; unusual hollow/concave objects may require tuned colliders and placement review. Resource loading is lazy but loaded prefab assets remain cached during a session.
