# Runic art spec cards

One card per asset, numbered across the project (art-pipeline skill). Status: needed | modelling | shapes approved |
texturing | final approved. Previews and measured numbers live in the folders each card names.

## ASSET-001 Class helmets (3 classes x 4 tiers)          status: FINAL APPROVED (step 4, 2026-11-18, owner: "3 APPROVED"), Mage recoloured to midnight blue + silver (owner pick A); IN GAME: autotest PASS 189 of 189 on 2026-11-18 (phase I: all 12 helmets on Helmet_attach, donor visual gone, hair hidden, no broken shader), screenshots ~/valheim-testbed/autotest-runic/latest/img/I-*.png
- What it is / where it is seen: the worn helmet of each Runic class armour set, seen on players at 2-15 m and in
  the inventory icon. Replaces the vanilla donor helmet entirely.
- Reference: DESIGN.md sec. 5; Features/Items/ArmorSets.cs (donors, TintFor); previews in unity/previews/armor/.
- Size: fits the vanilla head (about a 0.13 m sphere round Helmet_attach), player 1.905 m; hide hair on all.
- Budget: <= 2.5k tris per helmet; whole class kit (helmet + plates) <= ~6k per tier. Material slots from
  Metal, Leather, Fur, Glyph, Crystal, Mail, Gilt, Bone, Wood (only the ones used); UV0 world-scaled;
  textures = vanilla donor materials, no baked maps.
- Attach / origin: mesh under the item prefab's "attach" child, modelled in Helmet_attach (VisEquipment.m_helmet)
  space; no collider.
- Look: Mage = "the spell" (caster headwear: hoods, circlets, crowns, focus crystals; ice-white glow; the class colour changed from violet-blue to midnight blue + silver, 2026-11-18, owner: "i like everything but the purple", picked option A).
  SpellSword = "the carved blade" (agile open helms; green-teal). Paladin = "the shield and the band" (heavy,
  holy, Norse-heroic: Vendel/Valsgarde spectacle helms, face masks, mail aventails, combs ending in beast heads,
  gilded brow band, sun / shield-boss disc; T3/T4 wings, rune-cut horns, halo ring, ember/ice crown; warm gold
  glow). Tiers: T1 bronze/leather rough, T2 iron + fur, T3 black metal + ember, T4 frost-steel + ice; each tier a
  clearly richer upgrade of the same line.
- Owner's words: "The user was disappointed that the class armor reuses vanilla meshes with a tint."
- After review (2026-11-17): "they all need more detail ... looks too plain".
- After review (2026-11-17): "change the 2 mage helmets and the paladin helmets try again entirely".
  Redo Mage T1, Mage T2, Paladin T1-T4 with two variants each; v1 kept as *_v1.
- Redo delivered 2026-11-17: unity/previews/armor/helmets_redo_grid.png + helmets_redo_matcap.png; 12 helmets,
  1664-2386 tris (measured); new slots Gilt, Bone, Wood. Pick A or B per row.
- After review (2026-11-17): "B all". Per slot:
  - Mage T1 B (root-woven seer's crown), Mage T2 B (veiled iron crown) and Paladin T1-T4 B (the mask line, with
    wings at T3/T4): **shapes approved (B), 2026-11-17**.
  - Exported as the plain `helmet` part, <Class>_T<t>_helmet.fbx (geometry checked identical to the B build).
    A and v1 are kept as named alternates (helmet_A, helmet_v1).
  - SpellSword T1-T4 and Mage T3-T4: **not objected to; approval to confirm**. The owner only asked to change the
    others; no explicit verdict yet.
  - Current line-up: unity/previews/armor/helmets_chosen_grid.png (+ helmets_chosen_matcap.png).
- After review (2026-11-17): "approve spellsword, redo mage t3 t4, fix t4 plates".
  - SpellSword T1-T4: **shapes approved, 2026-11-17** ("approve spellsword").
  - Mage T3-T4: redone as caster crowns continuing T1 B / T2 B, two variants each (A, B). The first pass is kept as
    Mage_T3/T4_helmet_v1.
    - Previews: unity/previews/armor/mage_t3t4_redo_grid.png (+ _matcap).
    - Measured tris: T3 A 2432, T3 B 2270, T4 A 2304, T4 B 2118.
    - After review (2026-11-17): "B" and then "t4 mage go a":
      - Mage T3: **shapes approved (B), 2026-11-17** (the flame crown).
      - Mage T4: **shapes approved (A), 2026-11-17, owner: "t4 mage go a"** (the frost spire crown).
      - Each is exported as the plain `helmet` part (geometry checked identical to the rendered variant). The other
        variant and v1 are kept as named alternates (Mage_T3_helmet_A, Mage_T4_helmet_B, *_helmet_v1).
- Final line-up: unity/previews/armor/helmets_chosen_grid.png (the previous sheet is kept as helmets_chosen_grid_v2.png).

## ASSET-002 Rigid plate kits (per class, 4 tiers)          status: FINAL APPROVED (step 4, 2026-11-18, owner: "3 APPROVED"), class repaint included, Mage recoloured to midnight blue + silver (owner pick A); IN GAME: autotest PASS 189 of 189 on 2026-11-18 (phase I: every plate on its bone, shared Custom/Creature materials, repainted base layer, unequip clean), screenshots ~/valheim-testbed/autotest-runic/latest/img/I-*.png
- What it is / where it is seen: rigid plates riding bones over the vanilla skinned chest/legs (kept as the base
  layer, repainted per class in stage 3). Mage: shoulder mantles with floating focus crystals, rune belt with
  hanging stones. SpellSword: one left pauldron, two bracers with the carved blade, rune belt. Paladin: two
  pauldrons, gorget, two tassets.
- Reference: unity/previews/armor/lineup_<Class>.png (now with the chosen helmets on; earlier sheets kept as
  lineup_<Class>_v1.png), README.md there.
- Budget: <= 1.5k tris per plate; kit <= ~6k per tier with the helmet. Slots and UVs as ASSET-001.
- Attach / origin: per piece an anchor child of the named bone (unity/blender/armor_attach.json), mesh centred on
  its own bounds; no collider.
- Owner's words: (none yet on the plates)

- After review (2026-11-17): "fix t4 plates". The vanilla Deep North base swallowed the class plates and the plates cut
  into it. Both options use a strict fit (the base layer fully cleared, longer reach); measured base / body
  intersecting triangle pairs, today -> option A -> option B:
  - Mage: 543/56 -> 168/44 -> 108/34.
  - SpellSword: 740/0 -> 146/0 -> 146/0.
  - Paladin: 1328/40 -> 310/50 -> 175/67.
  - Option A keeps the vanilla Deep North base.
  - Option B swaps the T4 base layer. **If picked, Features/Items/ArmorSets.cs Donors changes** (and the donors also
    feed the item stats, so check the armour values):
    - Mage T4 -> ArmorMageChest + ArmorMageLegs (Mistlands robe);
    - Paladin T4 -> ArmorCarapaceChest + ArmorCarapaceLegs (Mistlands carapace);
    - SpellSword T4 keeps ArmorDeepNorthMediumChest/legs (already among the slimmest, shoulder bulk 2.7 cm).
  - Previews: unity/previews/armor/t4_plates_fix.png.
  - FBX + manifests: unity/blender/out/armor/t4fix_A/, t4fix_B/, t4fix_report.json.
  - Today's T4 plates in armor_attach.json are untouched until the pick.
- After review (2026-11-17): "B". T4 plates: **Option B approved, 2026-11-17**.
  - The strict fit and the slimmer bases are now the defaults (geometry checked identical to the rendered option B).
  - The previous T4 plates are kept as named alternates (<Class>_T4_<plate>_v1).
  - Remaining bind-pose intersecting pairs (base / body): Mage 108 / 34, SpellSword 146 / 0, Paladin 175 / 67.
  - **Code to change later (not done here):**
    - Features/Items/ArmorSets.cs Donors T4: Mage -> ArmorMageChest + ArmorMageLegs; Paladin -> ArmorCarapaceChest +
      ArmorCarapaceLegs; SpellSword stays ArmorDeepNorthMediumChest/legs.
    - Set the T4 armour stats in code so they do not come from the Mistlands donors (ItemKit.DonorShared copies the
      donor's shared data).
  - The donor names per kit are in armor_attach.json "_kits".
- Lineups: unity/previews/armor/lineup_<Class>.png (previous sheets kept as lineup_<Class>_v2.png and _v1.png).

- After review (2026-11-17), on the lineups: "im a bit confused on the paladin, t1 t2 he's half naked? same thing for
  the mage? spellsword good to go".
  - SpellSword kit (helmets + plates T1-T4): **shapes approved, 2026-11-17** ("spellsword good to go").
  - Why the others looked half-naked: most vanilla chest/legs armour is a texture on the body (_ChestTex/_LegsTex,
    composited by Custom/Player), which the clay lineups did not draw. The lineups now show the base layer in its
    real game textures (method check: unity/previews/armor/vanilla_base_check.png).
  - Measured bare skin per base (body texture only; extra meshes can still cover): arms bare on Paladin T1 (Bronze),
    T2 (Padded, the sleeves are an extra mesh), T4 (Carapace), Mage T4 (Mistlands robe) and the forearms of Mage T1
    (Troll leather) and SpellSword T1 (Root). Torso and legs are covered everywhere. Data:
    unity/blender/out/armor/base_bare_skin.json.
- After review (2026-11-17): "but yes fix t4 bracers". SpellSword T4 bracers: approved pending the bracer fix. Fix done:
  slim hinged frost-steel lames below the base's elbow cuff, 750 tris each, 18 base pairs each (was 68). The SpellSword
  T4 kit's base pairs went from 146 to 46. Previews: unity/previews/armor/spellsword_t4_bracers.png. The blocky pair is
  kept as SpellSword_T4_bracer_*_v2; _v1 is the pair from before the option-B fit.
- After review (2026-11-17): "all armor approved to texture phase". **All helmets and plate kits of all three classes,
  including the T4 bracer fix: shapes approved (step 2), 2026-11-17.** Geometry is locked from here (approved FBX copies
  in unity/blender/approved/armor_v1/; builds verify against them and only regenerate UVs).

- Step 3 (texture) done 2026-11-17, awaiting the owner's final-look approval (step 4):
  - Pieces use Custom/Creature, the vanilla helmet/armour shader, with our own generated tiling textures per slot
    (unity/blender/make_armor_textures.py: 32 PNG, 25 x 128 px, 5 x 64 px, 2 ramps; 0.41 MB; point-filtered like vanilla
    armour). Glyphs use the station's carved-glow ramp (UV0.x = depth, UV-only rebuild; geometry still = approved).
  - The vanilla chest/legs base gets a class repaint as masks + recipe for ArmorLook (cloth/leather recoloured, metal
    kept, rune-trim hems, sleeves on bare arms), and the vanilla extra meshes get the same recolour.
  - Everything for the integration is in unity/blender/armor_materials.json; previews in unity/previews/armor/final/.

- In game 2026-11-18 (Features/Items/ArmorSpec.cs, ArmorModels.cs, ArmorRepaint.cs, ArmorLook.cs; FEATURES.md "the class
  armour"):
  - plates ride VisEquipment's own attach_<bone> path: pauldrons, mantles, gorget and bracers with the chest; belt and
    tassets with the legs (`worn_with` in armor_attach.json, coordinator decision);
  - repaint masks are now format v2 (labels), proven equal to the approved previews (36 images, worst 1/255; the lineups
    re-rendered from them match final/, no pixel off by more than 8/255);
  - the Mage palette is midnight blue + silver with ice-white glyphs (owner: "i like everything but the purple", pick A;
    final/mage_vs_optionA.png); the violet sheets are kept as final/*_purple.png;
  - the T4 Mage/Paladin base swap is visual only: stats = the Deep North items (autotest-checked);
  - differences from the renders in game: bloom and sun push the ivory and frost-steel brighter; the vanilla atlases are
    point-filtered at 128 px (blocky on the Mage robes); the vanilla gloss/normal maps show a checker on the Mage T3 thigh
    steel patch and sheen bands on the Mage T4 robe (the renders had no vanilla gloss/normal).

## ASSET-003 Runic station + 7 biome extensions          status: in game (integrated), with own build-menu icons; autotest PASS 100 of 100 (2026-11-18); owner on seeing it: "pass is an understatement"
- What it is / where it is seen: the Runic crafting station (Meadows, after Eikthyr) and one extension per biome
  (T2 Carving Block, T3 Hide Stretcher, T4 Frost Whetstone, T5 Linen Scroll Rack, T6 Galdr Lectern, T7 Ember
  Reliquary, T8 Northern Rune Loom), built within 5 m of it, seen at 2-6 m. Replaces the vanilla donor meshes
  (Galdr table, workbench/galdr extensions) in Features/Items/StationPieces.cs.
- Reference: Assets/Icons/icon_5_workstation.png; DESIGN.md sec. 4 (aett colours) and sec. 6.
- Size: station ~2.1 x 1.4 m, bench top 0.92 m, slab 2.07 m; extensions <= ~1.5 m footprint.
- Budget: station <= 9k tris, extensions <= 5k; slots Wood, Stone, Metal, Cloth, Bone, Glyph (station: Glyph_Freyr /
  _Heimdall / _Tyr); UV0 world-scaled (1 UV = 1.5 m), UV1 = slot tag; textures = vanilla Custom/Piece donors per
  unity/blender/station_materials.json, no baked maps, no vertex colour (Custom/Piece ignores it).
- Attach / origin: ground centre, +Y up, front -Y; collider: one convex hull per model (< 255 tris).
- Look: Valheim-stylised hand-made workshop furniture, hewn oak + iron + carved stone, bold carved runes glowing in
  the aett colours (Freyr gold, Heimdall ice-blue, Tyr crimson).
- Files: unity/blender/make_station.py, approved geometry unity/blender/approved/v2/, FBX unity/Assets/Runic/Station/,
  previews unity/previews/station/ (v1/, step-1 v2, final/), README.md there has the measured audit.
- Owner's words: "The user was disappointed that these currently reuse vanilla meshes" (custom models approved).
- After review (2026-11-17): "they all need more detail, right direction, needs more looks too plain".
- After review (2026-11-17): shapes approved, "looks good except this" (the stone blank leaning on the station's front
  leg; removed).
- Integration (2026-11-18): bundled (`runic_assets`, 8 prefabs `<Name>_Model`), dressed at runtime by
  Features/Items/StationLook.cs from station_materials.json (embedded). Build, refcheck and dedicated-server smoke pass.
  Client autotest PASS (92/92, then 100/100 with the icon checks): station level 8, own mesh on all 8, materials,
  damage/repair, screenshots in ~/valheim-testbed/autotest-runic/latest/img/G-*.png.
- Icons (2026-11-18, owner: "fix 1 & 2"): Assets/Icons/generated/station_ext2..8.png rendered from the textured models
  (make_station.py --icons -> tools/make_icons.py --station-ext), sheet unity/previews/station/icons_sheet.png; the
  station keeps its painted station.png. Linen donor locator corrected to the Karve's sail_white (same texture).
