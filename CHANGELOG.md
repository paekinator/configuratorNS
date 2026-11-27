# Changelog

Every heading below is a git tag on `main`. The matching player build is attached to the GitHub
Release of the same name (https://github.com/paekinator/configuratorNS/releases), so any past version
can be downloaded and run. `Tools/Release-Version.ps1` turns a section here into that release.

## Unreleased

- Load bearing bars: a new Parts card places the catalogue's "Load Bearing Bar H3…H15" (Unity parts
  L3…L15, new CAD models under Assets/Models) exactly like a horizontal beam — click a blue ring,
  pick the length on the scale, peg into hole — but a bar is a shelf support, not a bay edge. It
  never creates, splits or removes a panel slot, it may be placed inside a bay that already holds a
  panel, and a panel laid over it later leaves it in place. Bars move with a panel layer, save and
  load with permanent part ids 96–101, and break the veneer only where their pegs enter a frame.
  They appear in the parts list as L{n} and are unpriced until the price list gets L entries.
- Fixed: the Horizontal beam tool could never place an H5 between two posts 528 mm apart (the
  scale showed "H5 · 487 mm" but the ghost stayed red and the click was refused with "candidate
  pose extends away from the gap"). The H5 prefab's mesh node carried a stray 90° roll that no other
  beam has; because the CAD meshes pivot 595 mm off-centre, that roll swung the rendered body
  842 mm away from its collider and pegs, so the span check rejected every pose. The mesh node is
  back at the same orientation as every other H prefab; H5 now places and pairs like H3/H7/H9.
- Colours: the palette (panel swatch + veneer/cap swatch) belongs to the open design. Each pick is
  one undo step, a loaded design shows its own pair without changing the palette new designs start
  from, and Clear all / New project start from your preferred pair. The six colour themes (Kiosk,
  Sky, Archive, Clinic, Suite, Gallery) are gone; the two swatch rows remain. In Space the Colours
  tab opens the colour groups of the selected design, the only colours a placed design changes.
- Start screen: on first run, "What are you making?" asks in a typed line or with chips for
  spaces (Bedroom, Home office, Living room, Retail wall, Workshop) and products (Shelving, Desk
  or table, Bed frame, Wardrobe, Seating, Display fixture), then the size with a preset prefilled.
  Continue draws the space on the floor and lands in the right workspace with one status line:
  a space opens Space with Designs, a product opens Design with quick tools (or Designs, to start
  from one of yours). Start again lives in the project menu. Presets and keywords are one table.
- Controls: View gained a Simple | Full | Engineering selector. Simple starts on quick tools and
  Full on the Parts row; both rows stay on offer whatever the setting. Engineering also switches
  to the Precise camera and adds Design code to the Build Kit for hand-off. The start screen sets
  it from the goal; it is a device preference until accounts exist.
- Fixed: the Add dialog's code box kept a 48-character limit from before design codes carried the
  palette, colour groups and group names, so a pasted code was cut short and "could not be read".
  The box takes any length now and the UI wiring check guards it.
- Colour groups can be named (Rename on a group row, in Design and in Space); the name travels in
  the design code as its own additive block, so older readers keep the colours and drop only the
  labels. In Space only a design's groups can be recoloured, never a single veneer, and the rows
  now read "Doors · Sage · 6 parts".
- Fixed: the palette and colours popovers opened half a screen too high and were cut off, so a
  group's colour could not be changed. Their host had no RectTransform, so the anchor measured
  from the screen centre; the colours panel also scrolls now when taller than the room above the
  dock. Typing in a group's name no longer rotates or removes the selection in Space.
- Words: the workspaces are Design and Space (not Pro and Lite); the library is Designs (not
  Blocks, modules or pieces); the dock tabs are Add | Designs in Design and Designs | Colours in
  Space; the column rows are Quick tools and Parts; Palette is Colours; Edit on a placed design is
  Customise and Make unique is Save as new design; Dimensions is Measure, View controls is View,
  Professional (CAD) is Precise. The empty "NEOSPACE range" heading hides until a range exists.
- Build Kit: the live price is a button at the top right, always visible, opening a panel with the
  estimate, the parts count, the fit against your space, Parts list, Request a quote and Your
  space. The Checkout and Style placeholder tabs are gone.
- Header project menu: the project name at the top left opens Projects (save, open, open from code,
  new). The rail keeps view tools only: Measure, Undo, Redo, View (camera icon), Help (?) and
  Fullscreen; its folder icon and the four small text rows are gone, and the keyboard hint pill
  with them. Help explains the six steps and the shortcuts.
- Slim dock: the bottom dock is 172 units tall instead of 330 (one row of cards, no footer), so the
  build gets about two thirds of the screen height instead of under half. Block cards turned
  landscape (snapshot left, name and size beside it, edit controls along the bottom). The page
  caption that lived in the footer now shows in the status pill on the Blocks and Checkout tabs.
- The dock gets out of the way by itself: arming any placement tool (a part card, a guided tool, a
  block, the module picker, a stamp) slides the dock down once the pointer leaves it, and putting
  the tool down (Esc) brings it back. The chevron and the Tab key still toggle it by hand; a dock
  you closed yourself stays closed. The status and hint pills stay visible during an automatic
  collapse, riding just above the bottom edge.
- The palette and part-colour popovers dock above the band at the dock's left edge; they were
  still positioned against the retired left panel and landed on top of the dock.
- `Tools > Configurator > Check UI Wiring` now fails when the scene's baked dock size disagrees
  with `UIChrome`, i.e. when the UI needs rebuilding after a geometry change;
  `ConfiguratorUIRebuildBatch.Run` rebuilds and checks a scene in batch mode.
- Individual part colours: click any veneer or cap to colour it alone, Shift+click or drag a
  rectangle to select several finishes at once (veneers, caps and panels together), or select a
  panel or a whole frame and use the new Colour button on the action card. Feet stay black.
  Colours survive regeneration, moves, layer moves, length changes, copy/stamp, undo and redo,
  and a frozen Space piece shows the colours it was saved with.
- Colour groups: select several finishes and press Group selection to make them one numbered
  group that always shares a colour. The Colours panel lists every group; a row selects the
  whole group so one swatch recolours all of its parts at once, × dissolves it. The palette
  popover gained "Colour groups" and "Reset part colours".
- Lite mode: the new Colours button on the piece action card recolours a placed piece's colour
  groups; the selected copies are re-issued with the new group colour (one undo step) and the
  space code carries it. Structure and individual part colours stay sealed in Lite.
- Design codes carry the palette pair, the colour groups and every part colour in a new
  additive extension block (schema still v1, older codes and the frozen golden code unchanged).
  Loading a design adopts its palette; blocks carry only their own parts' colours. The quote
  request lists panels and veneers per colour and each colour group.
- UI redesign merged: utility rail, bottom dock with Build / Blocks / Checkout tabs, Pro | Lite
  mode switch, block and project libraries, typography sets. Set space size, Parts & prices, the
  build/save guide and Prepare quote moved from the retired top-bar menu to rows on the rail.
- Release tooling: `Tools/Release-Version.ps1`; each player is stamped with its tag as the
  product version.

## v1.0.0-beta.1 - 2026-09-22

- Finish follows the Rhino NSFINISH rules: Cap Side rings at every connection level, Cap Ends and
  Feet aligned with yawed posts, a beam plugging into another beam breaks that channel, and a 2 mm
  seam allowance absorbs the whole-millimetre code quantization (fixes bare bottom channels on
  restored designs and Space pieces).
- Finish diagnostics: Tools > Configurator > Run Finish Diagnostics builds reference structures,
  reports per-channel coverage and renders evidence; `FinishDiagnostics.RunCode -finishCode <code>`
  does the same for one saved design.
- Local save and recovery, quote export, part pricing, Space merge and finish regressions from the
  September sessions.
