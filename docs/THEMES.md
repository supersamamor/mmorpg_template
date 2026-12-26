# Themes: the contract, variants and the import tool

A **theme** is a folder `themes/<theme>/` with an `asset-manifest.json` that maps asset keys to files (ARCHITECTURE §8). This repository is a template: it ships
the generated placeholder theme `default` (and the small test theme `test`). A game made from it is a fork that adds its own theme. The game on the branch
`extend/job-based-mmorpg` has begun its own, `office`, which holds its UI art so far (§6). This page says exactly
what a theme must provide, and how `tools/themeimport` turns an art pack into one. [FORKING.md](FORKING.md) is the step-by-step guide for a fork.

A theme may be **partial**: the client looks a key up in the active theme, then in `default` (§7.7). So a fork can replace the monsters first and leave the rest
to the placeholders. `validate --theme <theme>` checks the whole chain.

## 1. The contract

Rules marked **checked** are checked by `validate` (`src/Game.Content/Validation/ThemeCheck.cs`) and by `tools/themeimport`, with one finding per failure that
names the manifest, the key, the reason and the fix. Rules marked *by eye* cannot be measured from the files; check them in the game at the default zoom on a
phone-sized view (ADR-003 point 7).

### 1.1 Every model (`model.*`)

| Rule | Value | Check |
|------|-------|-------|
| Format | glTF 2.0 binary (`.glb`), one buffer, textures embedded, except a theme's one character image, which its parts name by a file `uri` (§1.9, T-1089) | **checked** (a file that is not glTF is an error; `themeimport` also reads `.gltf` and embeds its files; an image `uri` must be a file of the same theme) |
| Mesh names | The mesh node is `Body_LOD0`; a cheaper `Body_LOD1` is optional | **checked** (`theme.model`) |
| Materials | 1 material per model (one draw call per character, two with the outline; §9) | **checked** (`theme.budget`) |
| Texture size | Each texture ≤ 1024 × 1024 (§9) | **checked** (`theme.budget`) |
| Atlas | A character's parts share one atlas image, so a dressed character merges into one surface (ADR-003 point 5, §7.5, §1.9) | **checked** as a warning for every character part (§1.9) |
| Scale | 1 cell = 1 world unit. A living model is 0.1 to 8 units tall; a worn piece or prop is at most 4 units across | **checked** (`theme.model`, with the `scale` to set) |
| Large props (T-1104) | Big scenery (a parked train car) declares `"size_class": "large"` on its manifest entry and has the large class's limits instead: at most 16 units in its longest direction on the ground and 4 high, `Body_LOD0` at most 3,000 triangles, a far mesh `Body_LOD1` **required** at most 1,500, textures at most 512. Only a whole static prop (`model.prop.*`, no rig, not a worn piece, not a variant) can declare it. Every other prop keeps the 4-unit rule and the 2,000-triangle prop budget | **checked** (`theme.model`, `theme.budget`; meshgen checks the same) |
| Origin | On the ground under the model: its lowest point within 35 % of its height of the origin | **checked** as a warning (`warn.theme_look`) |
| Facing | Faces **-Z** (north at yaw 0) | **checked** for the humanoid rig (its right hand must be on +X); *by eye* for other rigs |
| Opaque | Materials are opaque (`alphaMode` `OPAQUE`). The toon look and the outline leave blended and cut-out materials alone | **checked** as a warning |

### 1.2 Living models (characters, monsters, NPCs: entries with `anims`)

| Rule | Value | Check |
|------|-------|-------|
| LOD0 budget | ≤ 5,000 triangles (the nearest 8 characters; §9) | **checked** |
| LOD1 budget | ≤ 2,000 triangles (everyone else). Without `Body_LOD1`, far characters draw LOD0, so LOD0 must then be ≤ 2,000 | **checked** |
| Skin | A model with `rig` has a skin, and the skeleton sits under a node named `Armature` (Godot imports it as `Armature/Skeleton3D`) | **checked** (`themeimport` renames or adds the node) |
| Same bones as its clips | Every bone its animation library moves exists in the model, by name | **checked** (`theme.anim`) |
| Library on the same rig | The model's `anims` library has the model's `rig` | **checked** |
| Outline directions | Each vertex carries its outline direction as glTF `TANGENT` (the normal averaged over the vertices at the same place) so the outline hull stays closed at hard edges | **checked** as a warning (`themeimport` writes them) |
| Proportions and palette | Chibi-leaning, head about a third of the height; the theme palette (ADR-003 points 3 and 4) | *by eye* |

### 1.3 The shared humanoid rig

Every character body, face, hairstyle and garment uses **one** rig named `humanoid`, so gear and appearance attach to any character (§7.5, §7.5.1), and, when textured, **one** atlas image (§1.9), so they merge into one draw call. Its bones
must include these names (more bones, such as fingers, are fine):

`hips` (the root, and the default attach point), `spine`, `head`, `arm_l`, `hand_l`, `arm_r`, `hand_r`, `leg_l`, `leg_r` — **checked**.

Other rigs (`blob`, `sprout`, `insect`, `quadruped` in the placeholders, or whatever a pack has) are theme-internal: any names, as long as each model and its
library agree. A pack's own bone names (`mixamorig:RightHand`, `Hand.R`) are mapped once per rig in the import mapping (§3).

### 1.4 Attachment points

| Kind | Manifest | Modelled in | Check |
|------|----------|-------------|-------|
| Rigid piece (weapon, shield, headgear, hairstyle) | `"attach": "<bone>"`, an attach point of VOCABULARY ("Attach points") | The bone's own space: origin at the bone, facing -Z | **checked**: the bone exists in the rig of every body model of `appearance.yaml` |
| Garment (armour, clothes, footgear) | `"skinned": "<rig>"` | The body's mesh space, skinned to the body's own bones | **checked**: the rig exists, and the garment uses no bone the rig lacks |
| Face | `"rig": "humanoid"` (no `anims`) | Skinned to the body's head | **checked** with the appearance rule (§7.5.1) |

The placeholders use `hand_r` (weapons), `hand_l` (shield) and `head` (caps, hair). VOCABULARY also names `face`, `mouth` and `back`: a rig that has those
bones may use them; the check stops an item that names a bone the rig lacks.

### 1.5 Animation libraries (`anim.*`)

| Rule | Check |
|------|-------|
| The entry names its `rig` | **checked** |
| `clips` maps the animation ids **idle, walk, attack, hit, die** to clip names in the file (cast, sit and pick_up are optional) | **checked**: each missing id is an error that lists the file's clips |
| Every mapped clip name exists in the file | **checked** |
| Every clip id is an animation id (VOCABULARY) or `<animation id>.<weapon type>` (`attack.staff`) | **checked** |
| The clips move only bones the rig has (same names as the models) | **checked** |
| Loops: **idle** and **walk** loop, the rest play once and the die clip holds its last frame | Not needed in the file: the client sets the loop mode itself, so a pack's loop flags do not matter |
| `impact_delay`: seconds from the start of the attack clip to the blow (on the library, or per model) | Optional; without it the client default (0.2 s) applies |

A pack that ships animations inside each model file is fine: point the `anim.*` entry at the same source file as the model.

### 1.6 The toon look on imported models (T-222, ADR-003)

The client draws real art the same way as the placeholders, with no code change:

- Every opaque, untextured or textured `BaseMaterial3D` the glTF importer makes becomes a **toon material** with the same colour and texture (three cel steps
  from one warm light). Vertex colours multiply the base colour. A vertex colour with alpha 0 is drawn unlit (glowing parts: crystals, runes).
- Blended or cut-out materials, unshaded (`KHR_materials_unlit`) materials and shader materials are left alone: they draw without the toon ramp and without the outline.
- The **outline** is an inverted hull drawn over living models and ground items within 10 cells of the camera target, at most 6 at a time. It pushes each vertex
  along its `TANGENT`, else its normal; without proper outline directions it opens at hard edges, so `themeimport` writes them. Normal maps are not used by the
  toon material, so overwriting a pack's tangents loses nothing in the toon look.
- Terrain and props get the toon ramp without outlines. Lighting, sky and haze come from the theme's `scene.environment`; a theme that has none uses `default`'s.
- To restyle the look itself, a theme provides its own `mat.toon`, `mat.outline` or `scene.environment` (entries tagged `"render"`, VOCABULARY "Render roles").

### 1.7 Appearance: bodies, faces, hairstyles (T-706)

A character is one mesh made of its gender's body, its face, its hairstyle, its job's pieces and its equipment (ARCHITECTURE §7.5.1). `content/appearance.yaml` names the body, face and hairstyle keys and the palettes; a
theme supplies the models. The character's colours are **vertex colours**: paint what should change with the colours below, and the client replaces them.

| Colour role | Takes | Painted with (the contract; sRGB of glTF `COLOR_0`) | On |
|-------------|-------|------------------------------------------------------|----|
| `skin` | The skin tone | `#f1c7a1`, and shades that follow it: `#e9a08a` (cheek) | Body, face |
| `hair` | The hair colour | A hairstyle as a whole, whatever its paint (its most common colour becomes the hair colour, lighter and darker strands keep their relation). On a body or face (a scalp, brows): `#7a4a2a`, `#c9b79a`, `#3a3040`, `#b5643a`, each on its own | Hairstyle, body, face |
| `cloth` | The job's `look.cloth_color` | `#efe3c8`, and its shade `#bbb19c` | Body |

- **Other paint:** name a model's own in its manifest entry: `"recolor": { "skin": ["#ffccaa", "#dd9977"], "cloth": [] }`. The first colour of a list becomes the character's, the others keep their relation to it; an empty
  list means nothing on this model takes that colour. On a hairstyle, naming `hair` colours only that paint, so a ribbon can stay. Names and values are **checked** (`theme.appearance`).
- **Textured art:** a vertex colour multiplies the texture, so leave skin and cloth white (or grey shading) in the atlas and paint them by vertex colour. Faces and hairstyles go on the body's atlas (§1.9); one with
  an image of its own stays a second surface, one more draw call per character (**checked** as a warning).
- **Body without paint:** a body whose skin paint no vertex has shows no skin tone, and one without cloth paint shows no job (**checked** as warnings).
- **Budgets:** the body with its largest face and hairstyle must be inside 5,000 triangles near and 2,000 far (**checked**, `theme.budget`); faces and hairstyles may have a `Body_LOD1`, and need one when the far sum is too big.
- **A hairstyle that headgear hides:** `"hides_hair": true` on the worn piece's entry (**checked**: a worn piece, true or false). The hairstyle is then not drawn at all, so the body needs a scalp under it (the placeholder body
  has one, painted `hair`). `default` has one example, `model.equip.leather_cap`.
- **Job pieces** (`look.pieces` in `content/jobs/*.yaml`) are worn pieces: exactly one of `attach` and `skinned` (**checked**), and gear in the piece's slot is drawn instead of it.
- **NPC looks** (T-1100, `look` in `content/npcs/*.yaml`, VOCABULARY "NPC look"): an NPC with a look is drawn on its gender's body with its face, hairstyle, colours and `pieces`, by
  the same merge, so its pieces follow the job pieces' rules (worn pieces, on the one character image, inside the character budgets) and are always drawn. Its
  `model_asset_key` is only drawn where the theme has no bodies. In `default`, a hand-held piece no item wears (an NPC's held prop) is drawn by themegen as a small
  box in the hand (about 2 KB), so the placeholder pack stays under its 3 MB.
- *By eye*, on the creation screen (`run-e2e.ps1 -Run appearance -Windowed -Screenshot shot.png`): every hairstyle on every face, the darkest and lightest tones, and headgear over long hair.

### 1.8 Outfits (T-708)

An outfit's pieces (`content/outfits/*.yaml`, ARCHITECTURE §7.5.2) are **worn pieces**, like equipment: each `model.*` key needs exactly one of `attach` and `skinned` (**checked**), and is merged into the
character's one mesh in place of the gear of the slots it covers. Model a piece just outside the body (a coat over the torso and the hips, a hood over the head), on the shared `humanoid` rig.
- **One per gender** where the body differs: give the outfit a piece per gender for that slot (the template's Rain Cloak has two coats).
- **Colours:** a piece keeps its own vertex colours, unless the outfit lists `takes_colors`; then the parts painted with a role's colours (the contract's, §1.7, or the entry's `recolor`) take the
  character's. The template's coat is painted with the cloth paint (`#efe3c8`, `#bbb19c`), so it takes the job's colour. An outfit that takes a colour none of its pieces is painted with is **checked** as a warning.
- **`hides_hair`** on a head piece takes the hairstyle off while it shows (the template's hood); keep a scalp on the body.
- **Budgets:** a piece is a worn piece (1,000 triangles at most, **checked**), and the body with its outfit is one mesh: keep a full outfit in the size of the gear it replaces.
- Never a texture of its own: put it on the character's atlas (§1.9), or it is one more draw call per character wearing it (**checked** as a warning).

### 1.9 One draw call a character: the atlas rule (T-711)

The client merges a character's body, face, hairstyle, job pieces, outfit pieces and worn equipment into one mesh. Parts become **one surface** (one draw call; two with the outline) when their materials match:

- **The same image.** Every `.glb` embeds its own copy of a texture, so the client tells images apart by **content**: the bytes of the image as imported, hashed once per texture at load (`ImageIdentity`).
  The same atlas exported into twenty files is one image; one changed pixel is another. A part without a texture matches only parts without a texture.
- **The same material settings:** opaque, the base colour texture only (no normal, emission, occlusion or metallic-roughness map), the same roughness, metallic, sides and shading (unlit or not).
  The base colour *factor* may differ: it is baked into the vertex colours like the vertex-coloured art's.

**What an artist does for one draw call per character:** one atlas image per theme for all character parts (by asset key: every `model.char.body_*`, face, hairstyle, job piece, `model.outfit.*` and worn
`model.equip.*` a body can wear), at most 1024 × 1024, with one material on each model that points at it and the same settings everywhere. Paint skin, hair and cloth by vertex colour over white
or grey in the atlas (§1.7), so skin tones, hair colours and job colours still show. Or go without textures altogether, as `default` does: vertex colours only, which is also one image ("none").

**What costs a second draw call:** each part whose image or settings differ from its body's (a hairstyle on its own texture, an untextured weapon on a textured body, a cape with a normal map, a
see-through veil). It still draws, as one more surface on every character that has it at that moment, so 40 characters with one such part cost 40 draw calls more (§9: 100 in a scene).

**What `validate --theme <theme>` checks** (warnings, `warn.theme_look`, at the part's manifest line): for each gender, every part above whose `Body_LOD0` materials differ from its body's, naming the
part's key, the bodies it splits from, and what differs (the image, by its hash; "no texture"; the settings; "a material of its own"). It compares the image's bytes in the file, so the same
pixels encoded twice differently are a warning the client does not need (it compares the imported pixels); the same bytes are never missed. A body with more than one material is the budget's error (§1.1). An untextured part on an untextured body is not checked: other settings there (a metal blade) cost the surface they did before T-711, and this rule is about the atlas.

**Why a rule and not an atlas built at load:** packing the parts' textures into one atlas on the phone would need a texture as big as all of them (up to 1024² per part, so 4 MB each uncompressed,
more than the 1024² §9 allows a character), re-written texture coordinates in every part, mipmaps that bleed between neighbours, and the GPU-compressed formats (ETC2, ASTC) decompressed and
compressed again, at every start, on a worker; a texture that changes with every look also defeats the cache shared by every character. An artist packs the atlas once, in Blender, at no cost on the phone.

**One file, named by every part (T-1089).** Embedding the atlas in every file makes each file carry a copy (a 1024 image in 70 parts is tens of MB) and the engine
imports each copy as a texture of its own. So a theme may instead keep its character image as **one PNG** and have every character part name it with a relative
`uri` (`"images": [{ "uri": "../character.png" }]`): the engine imports it once and every part gets the same texture, so the parts merge by path as well as by
content, and only one copy is in memory. `validate` reads the named file (its size counts against the 1024 limit, its bytes are the image's identity) and fails an
image `uri` that is not a file of the same theme. The image's import settings are part of it: commit its `.import` file (mipmaps on, `detect_3d/compress_to=0`),
which `.gitignore` otherwise leaves out. `office` does this (§7, "The character image").

**Testing it:** `dotnet run --project tools/themegen -- --textured <name> [--other key,key]` writes `themes/<name>`, a textured copy of `default`'s character parts (one atlas in every file, another
image for the keys after `--other`), which ignores itself in Git and is left out of exports; `validate --theme <name>` shows the warnings, `--set theme=<name>` draws it, and `run-e2e.ps1 -Run textured`
checks it in the engine.

### 1.10 Minimap pictures (T-812)

Every map needs a picture for the minimap, under the key `minimap.<map id>` (`minimap.map.starter_meadow`). The key follows from the map's id and is never written in content; `validate` fails a map whose
key is not in the manifest (`asset.missing`, path `minimap`) — **checked**. The map export (`client/export-maps.ps1`) draws it from the baked grid into `maps/<name>.minimap.png` beside the map's scenes, so
a fork's map gets one by exporting it and adding the manifest line beside the scene key; `export-maps.ps1 -Check` fails a missing or stale one. Its colours (walkable, blocked, blocks line of sight, with
alpha) and pixels per cell are the plugin's `config.json` `minimap` section, so a theme's look is a config change and an export.

**Own art instead** (a painted map): point the key at any PNG that covers the whole map, north at the top, with the map's aspect ratio (its width in pixels divided by the map's width in cells is the
pixels per cell, the same both ways), at most 2048 pixels a side. The client draws the part around the player from it and never renders the world a second time. It is shown over a dark square, so
transparent pixels read as "nowhere to walk". `-Check` then reports it as stale (it is not the export's), so keep the export's picture in `default` and put the painted one in the fork's theme, which the
client looks up first (§7.7). Like any texture, it must show only what every player may see: no spawn areas, no secret rooms the grid does not have (hard rule 11).

### 1.11 Audio (T-304, T-813)

Sounds are reached only by asset key (`sfx.*`, `ambience.*`, `music.*`); a theme's manifest maps each to OGG Vorbis files (ARCHITECTURE §7.8, §8). The `audio` rule of `validate` checks the entries and
that every key content uses is listed. **Every audio file in a theme folder needs a line in the theme's licence record, `audio/licences.json`** — **checked** (`theme.audio_licence`), for every file
there (`.ogg`, `.wav`, `.mp3` and other audio types), whether a manifest entry names it or not, since every file ships. §5 says how sounds are made and what the record holds.

### 1.12 A game theme in the chibi hand-painted look (ADR-006, T-1037)

ADR-006 replaces ADR-003's storybook toon for the game on the branch `extend/job-based-mmorpg`. Its theme is a folder of its own beside `default`. **Nothing in §1.1 to
§1.11 changes for `default`**, which stays untextured, vertex-coloured, cel-shaded and outlined, and every **checked** rule above holds for a theme in the new look as
it stands. What differs is this:

| Point | `default` (ADR-003) | A theme following ADR-006 |
|-------|---------------------|---------------------------|
| Texture | None: vertex colours only | **Allowed and expected:** one hand-painted base colour image a model, at most 1,024 × 1,024, one material (§1.1). No normal, emission, occlusion or metallic-roughness map |
| Shading | Three cel steps from the client's toon material (§1.6) | Painted into the texture. Models are exported **unlit** (`KHR_materials_unlit`): §1.6 leaves unshaded materials alone, so no toon ramp is drawn over the paint |
| Outline | The client's, on the nearest 6 living models within 10 cells (§1.6) | Off: the theme's own `mat.outline` (§1.6), or `"outline": false` on a whole model (§2; not on worn pieces or appearance parts, which merge into their character) |
| Proportions (§1.2, *by eye*) | Chibi-leaning, head about a third of the height | Super-deformed, head about half the height, a tiny body, mitten hands. The scale rule of §1.1 (a living model 0.1 to 8 units tall) is unchanged |
| Faces | Modelled parts | Painted flat on the texture. A player's face is still a part of §1.7; it shows one cell of the character image |
| Palette (*by eye*) | The theme's palette, bright and slightly saturated | One pastel, warm family; the darkest colour a plum, the lightest a cream (ADR-006 point 5) |
| Words and marks | None | None: no words, letters, numbers, logos, real brands or protected emblems on a model or in a texture (ADR-005 point 4) |

- **Characters stay modular and stay one draw call.** The rules of §1.3, §1.7, §1.8 and §1.9 apply as written: one `humanoid` rig with the same bone names, one
  character image shared by every body, face, hairstyle, job piece, outfit piece and worn equipment, and **the same material settings on all of them, so all unlit or
  none** (§1.9: "the same ... shading (unlit or not)"). Skin, hair and cloth are painted white or grey in the image and coloured by vertex colour (§1.7).
- **A softly lit look instead of an unlit one** is a theme `mat.toon` of its own (§1.6), with the models exported lit. The models, textures and budgets are the same.
- **Unlit means no scene light and no shadow on the model.** Check the read at the default zoom on a phone-sized view (ADR-003 point 7, which ADR-006 keeps): without
  the outline, the darker painted edges and the shadow under a character have to separate it from the ground.
- **Not yet confirmed in the client** (ADR-006, "Consequences"): that an unlit model draws without the outline, as §1.6 says, and that an unlit whole model shows its
  vertex colours. Until T-1036 has checked both, turn the outline off with the switches in the table and put a whole model's colour in its texture.
- **Budgets:** the hard limits of §1.1, §1.2, §1.7 and §1.8 are unchanged and **checked**. ADR-006's smaller per-model figures are targets pending a phone measurement
  (ARCHITECTURE §9, "Chibi hand-painted look").
- **Outline directions** (§1.2, a warning): only the outline uses them. A model that never draws an outline still gets them from `themeimport`, which costs nothing.

## 2. Variants

One model can serve several keys. A variant entry names another entry's key in `variant_of` and draws that model, optionally changed:

```json
"model.monster.gel_slime_elite": { "variant_of": "model.monster.gel_slime", "tint": "#ffb070", "scale": 1.4, "outline": "#5a2410" }
```

| Field | Meaning |
|-------|---------|
| `variant_of` | The base key, looked up through the theme chain like any key, so a fork that redraws the base redraws its variants too |
| `tint` | `#rrggbb` the model's material colours are multiplied by (one extra material per variant, shared by every instance) |
| `scale` | A uniform scale on the whole model, 0.1 to 4; the origin stays on the ground |
| `outline` | `false` for no outline, or an outline colour `#rrggbb` |
| `impact_delay` | Optional; else the base's |

The variant takes the base's file, rig, animations and clips; it must not have `file`, `rig`, `anims`, `attach`, `skinned` or `clips` of its own. A variant may
stand on another variant (tints and scales multiply, the nearest outline override wins), at most 4 deep. Only whole models can be variants or bases
(`model.monster.*`, `model.npc.*`, `model.char.*` job models, `model.prop.*`): worn pieces merge into their character's mesh, where a tint or scale cannot apply.
A plain alias (`variant_of` alone) is the cheap way to let several monsters share one model while a pack has fewer models than the game has monsters.

All of it is **checked** (`theme.variant`): the base exists in the chain and has a file, no loop, no field that comes from the base, a valid tint, scale and
outline. `default` has one example, `model.monster.gel_slime_elite`, which no content uses yet: a fork's elite monster can point at it.

## 3. The import tool

`tools/themeimport` turns a pack folder into a theme folder from a small mapping file:

```powershell
dotnet run --project tools/themeimport -- --mapping theme-import/my-theme.yaml
```

It reads the mapping, writes `themes/<theme>/` (each file under the themegen layout: `models/monster/gel_slime.glb`, `anims/humanoid.glb`, `icons/item/x.png`,
`audio/...`) and its `asset-manifest.json`, runs the content boot and ThemeCheck for that theme and prints a report:

- **done**: each file written or unchanged, with the fixes made (bones renamed, mesh renamed, `Armature` added, scale, turn, outline directions);
- **missing**: the keys content uses that the theme does not list (the placeholders stand in), grouped by kind;
- **rules**: every finding, with its fix; the last line is `OK` or `FAILED`.

It is **idempotent**: the output depends only on the mapping and the pack, and a file is written only when its bytes change, so a second run reports every file
`unchanged`. `--check` writes nothing and exits 1 when a file would change. Files in the theme that the mapping no longer produces are reported as stale, not
deleted. It refuses to write `default` and `test` (they are generated by `tools/themegen`). Options: `--pack <dir>`, `--themes <dir>`, `--content <dir>`. Exit code
0 when the theme meets the contract (warnings allowed), 1 when not, 2 when the mapping cannot be used.

### 3.1 Mapping format

```yaml
theme: eval-meadow-pack        # the theme folder to write; eval-* is git-ignored, for trials
pack: ../packs/meadow-pack     # the pack folder, relative to this file (never committed: packs/ is git-ignored)

rigs:                          # fixes for every file on a rig: models, garments and the library alike
  humanoid:
    bones:                     # the pack's bone name: the contract's
      "mixamorig:Hips": hips
      "mixamorig:Spine": spine
      "mixamorig:Head": head
      "mixamorig:LeftArm": arm_l
      "mixamorig:LeftHand": hand_l
      "mixamorig:RightArm": arm_r
      "mixamorig:RightHand": hand_r
      "mixamorig:LeftUpLeg": leg_l
      "mixamorig:RightUpLeg": leg_r

assets:
  model.char.wanderer:
    source: characters/ranger.glb    # a file in the pack (.glb or .gltf for models and animations)
    rig: humanoid                    # manifest fields, as in ARCHITECTURE §8
    anims: anim.humanoid
    scale: 0.01                      # centimetres to cells
    facing: +z                       # the way the source faces: -z (default), +z, +x or -x; the tool turns it to -Z
    meshes: { lod0: Ranger, lod1: Ranger_low }   # only when the mesh nodes are not already Body_LOD0 / Body_LOD1
  anim.humanoid:
    source: characters/ranger.glb    # the clips may live in a model file
    rig: humanoid
    scale: 0.01
    facing: +z
    clips:                           # animation renames: animation id: the clip's name in the source
      idle: Idle_Loop
      walk: Walk_Fwd
      attack: Sword_Slash
      hit: Hit_React
      die: Death_Back
      attack.staff: Staff_Swing
    impact_delay: 0.3
  model.equip.iron_blade:
    source: weapons/sword.glb
    attach: hand_r                   # the attachment bone
    scale: 0.01
  model.monster.gel_slime:
    source: monsters/blob.gltf
    rig: blob
    anims: anim.blob
    facing: +x
  model.monster.gel_slime_elite:
    variant: { of: model.monster.gel_slime, tint: "#ffb070", scale: 1.4, outline: "#5a2410" }   # outline: "false" for none
  icon.item.iron_blade:
    source: icons/sword.png          # any other key: the file is copied as it is
  sfx.monster.die.generic:
    source: audio/splat.ogg
    extra: { bus: sfx, volume_db: -3 }   # more manifest fields, copied as they are

fallbacks:                           # optional: the manifest's fallbacks table
  missing: model.missing
  stall: model.prop.vending_stall    # T-1024: what stands beside a player whose vending stall is open; left out, the missing model is drawn there
```

Per asset: `source`, `scale` (default 1), `facing` (default `-z`), `rig`, `anims`, `attach`, `skinned`, `clips`, `impact_delay`, `meshes` (`lod0`, `lod1`),
`outline_directions` (default true), `variant` (`of`, `tint`, `scale`, `outline`) instead of a source, and `extra`. An unknown field is an error with its line.

### 3.2 What the tool fixes and what it does not

| It fixes | How |
|----------|-----|
| Bone names | `rigs.<rig>.bones` renames joints in every file on that rig |
| Mesh names | `meshes`, or a file's only mesh node becomes `Body_LOD0` |
| The `Armature` node | The node that holds the root bone is renamed, or a new one is put above a root bone that is a scene root |
| Scale and facing | Composed into the scene roots' transforms (a root that a clip moves gets a new parent instead) |
| Outline directions | Written as `TANGENT` on every primitive |
| Clip names | Recorded in the manifest's `clips`; the file keeps its own names |

It does not decimate meshes, merge several meshes or materials into one, bake an atlas, move an origin or convert FBX: those need Blender, and the report says
which rule failed and what to do.

## 4. Testing without downloads

`tests/Game.Tests/Tools/ThemeImportTests.cs` writes a small synthetic pack in code (`SyntheticPack.cs`: a humanoid in centimetres facing +Z with exporter bone,
mesh and clip names; a slime whose root bone has no `Armature`; a sword; an icon), imports it, and checks that the fixed mapping meets the contract, that a
second run changes nothing, and that without the fixes each rule fails with its fix. No pack is downloaded by the tests. A trial with a real pack needs the
project owner's approval first (licence, size): put it in the git-ignored `packs/` folder and write the theme as `eval-<name>`.

**The generated pack is the same on every OS (T-1048).** `tools/themegen` writes byte-identical files on Windows, Linux and macOS, so
`ThemePackTests` (the pack on disk is exactly what the generator writes) passes wherever it runs, whoever generated the committed art. `MathF.Sin/Cos/Pow`, and
the `System.Numerics` helpers that call them (`Quaternion.CreateFromAxisAngle`, `Matrix4x4.CreateRotation*`), go to the platform's C runtime, whose last bit
differs between Windows and Linux: the placeholders' animation rotations and tilted cylinders came out an ulp apart. The generator therefore takes sine,
cosine and power from `tools/themegen/PortableMath.cs`, built only from exact IEEE operations (fixed range reduction and polynomials in double, rounded once to
float). Code added to the generator uses `PortableMath` for any trig, power, exp or log, never `MathF`/`Math` or those helpers.
`tests/Game.Tests/Client/PortableMathTests.cs` pins the helper's bits and the SHA-256 of a few generated files; if a hash test fails and nothing was changed on
purpose, something platform-dependent got into the generator.

**The placeholder pictures are compressed (T-1073).** The icons and portraits of `default` (`Media.Png`: 64 x 64, four colours) were written with a stored,
uncompressed deflate block, 1,180 bytes each, and 230 of them were most of the free room in the 3 MB test budget. They now go through the generator's own deflate
(`UiPng.Zlib` in `UiRaster.cs`, integer code only, no compression library, so the bytes are the same on every OS): 209 to 313 bytes each, 61.7 KB for 230 instead of
271.4 KB, the same header, palette and pixels. `tests/Game.Tests/Client/PlaceholderPngTests.cs` checks that the runtime's standard inflate reads each one back to
the generator's own scanlines, that sample files decode to what their uncompressed versions did, and pins one file's bytes. Map scenes, minimap pictures (written by
`tools/mapgen`, stored by design) and models are not touched by this.

**More room, still lossless (T-1088).** The generated models bind every vertex rigidly to one bone, so their skin weights are always 1, 0, 0, 0; themegen writes
them as normalized unsigned bytes (255 and 0, which glTF defines as exactly 1.0 and 0.0) instead of four floats: 12 bytes a vertex less, 335,528 bytes over the
36 skinned files, and every accessor decodes to the same values (`tests/Game.Tests/Client/PackSpaceTests.cs` pins the decoded content of sample files as it was
with floats). The deflate above moved to `src/Game.Content/Themes/CanonicalZlib.cs` unchanged, and the map export's minimap pictures
(`client/addons/map_authoring/Core/MinimapPicture.cs`, which links that file into the editor build) use it instead of stored blocks: 40,220 bytes to 1,948 for
the nine maps, the same pixels, still the same bytes on every OS for `export-maps.ps1 -Check`.

## 5. Sounds: generating them, and their licences (T-813)

> **Before publishing, you must check the licence of the service or model each sound came from, for your own plan, and that it allows commercial use.** The tool records what applied; it cannot
> decide that for you, and the record is not legal advice. Terms change: read them on the day you make the sounds, and keep a copy.

`tools/soundgen` makes a theme's sounds from its **sound sheet**, `themes/<theme>/audio/sounds.yaml` (a theme without one uses `default`'s): for every audio key a prompt in plain words, a kind, a
length and whether it loops, and per kind the loudness and size targets. Prompts describe the sound itself; never name another game, band, song or product (original art only). The game never
reads the sheet. **The tool installs and downloads nothing**, and the repository ships no generated sounds: `default` still plays the silent placeholder until the owner chooses.

### 5.1 Back-ends

| `--backend` | What it is | Music | What you do first |
|---|---|---|---|
| `placeholder` | Plain synthesized tones and noise, no network, no model. For proving the pipeline (and CI); not for shipping | stand-in only | nothing |
| `audiogen` | Meta AudioCraft's AudioGen, run on this PC | no | install the package and download the model (below) |
| `elevenlabs` | ElevenLabs' hosted sound-effects API (paid service) | no | create an account and a key, set it in the environment |

- **`audiogen`: read its licence first.** AudioCraft's code is MIT, but the **model weights are CC-BY-NC 4.0 (NonCommercial)** (AudioCraft README and the `facebook/audiogen-medium` model card,
  read 2026-11-29). That licence does not permit commercial use of the model, so treat AudioGen sounds as prototypes unless you have established that your use is allowed.
  AudioCraft needs **Python 3.9 and PyTorch 2.1.0** (its README); give it a virtual environment of its own. With `uv`:

  ```powershell
  uv venv --python 3.9 --seed C:\audiocraft
  ```
  ```powershell
  C:\audiocraft\Scripts\python.exe -m pip install "torch==2.1.0" setuptools wheel audiocraft
  ```
  ```powershell
  C:\audiocraft\Scripts\python.exe -c "from audiocraft.models import AudioGen; AudioGen.get_pretrained('facebook/audiogen-medium')"
  ```

  The first command may download Python 3.9, the second the packages, the third the model and its text encoder (several GB); you run them, the tool never does. These steps have **not been run** by
  the project. The tool checks for the package and for the model's files in the Hugging Face cache (`HF_HOME` / `HF_HUB_CACHE` are honoured; it expects the `t5-large` text encoder) and stops with
  the command to run when one is missing. It starts the model with `HF_HUB_OFFLINE=1` and `TRANSFORMERS_OFFLINE=1`. It writes WAV files with Python's standard library.
- **`elevenlabs`.** The key is read from the environment variable `ELEVENLABS_API_KEY` **only**: no option, no file. It is sent in one header to `https://api.elevenlabs.io/v1/sound-generation`
  (redirects are not followed), is blanked from every error message, and is not handed to other programs. Never put it in a file of the repository. Set it for the PowerShell window you work in:

  ```powershell
  $env:ELEVENLABS_API_KEY = '<your key>'
  ```

  It asks for raw PCM, `pcm_24000` by default (the API's reference page says 44.1 kHz PCM needs the Pro tier; it says nothing about lower rates on lower tiers). With a plan that has it, add
  `--output-format pcm_44100`. One sound is at most 30 s. Each take is a request your plan pays for. The tool was built from the API's reference page and **has never called it**.
- **Music.** Neither AI back-end makes music: both refuse the `music.*` keys, and a run over the whole sheet leaves them out. Music needs another tool (a music generator, a composer, a licensed
  library), which the owner chooses; until then the keys stay silent, or take placeholder takes for trying the loop and the volume. A recording made another way comes in
  with `soundgen import` as a take (§5.5: WAV only, a loop keeps its length) and is chosen like any other.

### 5.2 Generating, listening, choosing

Make takes (add `--backend audiogen --python C:\audiocraft\Scripts\python.exe` for the local model; `--key a,b` for some keys only):

```powershell
dotnet run --project tools/soundgen -- generate --backend elevenlabs --kind sfx,ui,ambience --variations 3
```

Listen: open `http://127.0.0.1:7891/` yourself; Ctrl+C stops the server.

```powershell
dotnet run --project tools/soundgen -- review --serve
```

Keep a take, then check the theme. `list` shows each key, what the theme plays and how many takes it has.

```powershell
dotnet run --project tools/soundgen -- choose --key sfx.skill.heal --take elevenlabs-2 --commercial-use-confirmed "<the plan and terms you checked, and when>"
```
```powershell
dotnet run --project src/Game.Tools -- validate
```

- **Takes** go to `soundgen-out/<theme>/<key>/` (ignored by Git, never exported), each an `.ogg` and a `.json` with its record. Generating again adds takes; it never overwrites one.
- **Post-processing**, the same for every back-end: down to the kind's channel count (a mono source stays mono) and 44.1 kHz; silence trimmed from both ends (under -50 dB of the sound's peak);
  a one-shot cut to its target length at most and faded at both ends; a loop cut to the target and its seam closed with a 1.5 s equal-power cross-fade; loudness (ITU-R BS.1770) brought to the
  kind's target under a -1.5 dBFS peak ceiling with a limiter (a very peaky sound may stay quieter; the tool says so); encoded as OGG Vorbis at the best quality that fits the kind's size budget.

  | Kind | Loudness | Most per file | Channels |
  |---|---|---|---|
  | `sfx` (combat, skills, creatures, items, fanfares) | -16 LUFS | 64 KB | 1 |
  | `ui` (taps, panels, pickups) | -20 LUFS | 32 KB | 1 |
  | `ambience` (loop) | -26 LUFS | 768 KB | up to 2 |
  | `music` (loop) | -18 LUFS | 600 KB (T-1049; was 1536) | up to 2 |

  All of a theme's audio together is at most **8 MB** (`format.theme_budget_kb`), 4 % of the 200 MB install budget (ARCHITECTURE §9); `choose` refuses to pass it. With the eight
  music tracks of §5.5 at 600 KB each (4.7 MB) and every effect and ambience of the sheet at its limit (3.2 MB), the sheet fills 7.9 MB of the 8; at 1536 KB a track the
  music alone would be 12 MB. Effects decoded in memory stay far
  under §9's 48 MB. The encoder is the tool's own (C#, no ffmpeg): it is simpler than libvorbis, so at the same size it sounds somewhat worse. Listen to the take: it is the file that ships.
- **Review.** `review` writes `soundgen-out/<theme>/review.html`; `review --serve` serves the same page on 127.0.0.1 only. For each key: the prompt, what the theme plays now and every take, each
  with a player, its numbers, its licence record and the command that keeps it. The page changes nothing.
- **Choosing** copies the take to `themes/<theme>/audio/<the key, dots as folders>.ogg`, writes its record, points the manifest entry at it (`loop` for loops; other fields such as `volume_db` stay)
  and removes the key's earlier chosen files that nothing names. Several takes (`--take elevenlabs-1,elevenlabs-3`) become the entry's `files`, one picked at random each time. `.ogg` files are in
  Git LFS. `tools/themegen` leaves chosen sounds, the sheet and the record alone.
- If a prompt does not work, edit the sheet and generate again. The record keeps the prompt each file was made from.

### 5.3 Trying the pipeline without a model or a key

```powershell
dotnet run --project tools/soundgen -- generate --backend placeholder
```
```powershell
dotnet run --project tools/soundgen -- review --serve
```

### 5.4 The licence record

`themes/<theme>/audio/licences.json`, one record on a line:

| Field | Meaning |
|---|---|
| `file` | The file, relative to the theme folder |
| `backend`, `service`, `version` | `audiogen`, `elevenlabs`, `placeholder`, or your own word; the model or service and its version |
| `prompt` | The text it was made from, or what it is |
| `date` | The day it was made |
| `licence` | The terms that applied; `choose --commercial-use-confirmed` adds your words |
| `commercial_use_confirmed` | `true` only when the owner confirmed it for their plan. `false` on a sound the theme plays is a **warning** (`warn.audio_licence`) |
| `sha256` | Optional: when present, the file must still match it, so a replaced file needs a new record |
| `key` | Optional: the asset key it was made for |

`validate` **fails** a theme when an audio file in its folder has no record, a record leaves one of `backend`, `service`, `version`, `prompt`, `date` or `licence` empty or names a hash the file does
not have, or the record file cannot be read. It checks that a record is there, not that what it says is true. `themeimport` copies a pack's sounds but writes no records: add them by hand.

### 5.5 The game's music: one track for each kind of map (T-1049)

Maps share music by kind: a map's `music_asset_key` names one of eight tracks, and the sound sheet's music section is the track list, each with its brief as its
prompt. Replacing a track replaces its file in the theme; no content changes.

| Key | Kind of map | Maps |
|---|---|---|
| `music.map.plaza` | plaza and hub | Sinag Plaza |
| `music.map.office` | office floors | Sinag Tower 12F |
| `music.map.commute` | commute | Sinag Skywalk |
| `music.map.field` | field | Basement Parking |
| `music.map.dungeon` | party dungeons | After-Hours Floor, Dagsa Underpass |
| `music.map.boss_room` | boss room | none yet: a boss stands in a room of a dungeon map, and music that changes during a fight is a later task |
| `music.map.war` | guild war | The Boardroom Floor |
| `music.map.break_room` | rest area | Coffee Break (the duo trial) |

- **Where they play from.** `default` lists every key with its silent placeholder, so content validates and the client plays silence until a track arrives. The
  game's tracks go into `themes/office` (`--theme office`), which the client looks up first; a key the game theme has no file for still plays `default`'s.
  `tools/themegen` keeps the game theme's sound entries when it rewrites that manifest, and its pack test leaves `audio/` to this section.
- **Free CC0 loops first.** A recording made elsewhere comes in as a take and is chosen like a generated one (every download is the owner's to approve first):

  ```powershell
  dotnet run --project tools/soundgen -- import --theme office --key music.map.plaza --file <loop.wav> --title "<title>" --author "<author>" --source <page URL> --licence "<the page's licence line>"
  ```
  ```powershell
  dotnet run --project tools/soundgen -- choose --theme office --key music.map.plaza --take import-1 --commercial-use-confirmed "CC0 1.0 on <page URL>, read <date>"
  ```

  A loop keeps its own length (its end already runs into its start, so nothing is trimmed, cut or cross-faded); it is brought to 44.1 kHz, at most 2 channels and
  -18 LUFS under the -1.5 dBFS ceiling, and encoded within 600 KB by the tool's own encoder (a long loop is encoded at a lower quality; one that cannot fit is refused:
  112 s of stereo did not fit, 80 s did).
  The record is `backend: import`, `service`: title by author, `version`: the page's address, `prompt`: what it is and the brief it was chosen for, `licence`: the
  page's licence line, then the owner's words.
- **WAV only.** The tool has an OGG Vorbis encoder and no decoder: it reads WAV (16 or 24 bit, or 32 bit float) and refuses OGG, MP3 and FLAC with that reason.
- **Checked.** `soundgen check --theme office --kind music` checks each chosen file: OGG Vorbis with every page's checksum, 44.1 kHz, at most 2 channels, 15 to 180 s
  (`min_seconds` of the kind), within 600 KB, a looping entry on the `music` bus, a complete licence record that matches the file and confirms commercial use, and the
  theme within its budget. `--complete` also fails a key still played from `default`, except the keys `--allow-waiting` names (a mistyped one is refused). Loudness is
  set when the take is made and shown with it; the check does not measure it again (no decoder). `MusicTrackTests` holds the track list, the maps, the chain, the
  records and the check. `choose` puts a new manifest entry in key order, so the game theme's manifest stays as `themegen` writes it.

  ```powershell
  dotnet run --project tools/soundgen -- check --theme office --kind music --complete --allow-waiting music.map.boss_room
  ```

**The game's tracks** (T-1049, chosen 2026-12-24 with the owner's approval of each download; all CC0 from OpenGameArt, recorded in `themes/office/audio/licences.json`
with the page's licence line). The boss room alone waits on `default`'s silence. All seven together: **3,939 KB of the theme's 8,192 KB**.

| Key | Track, author | Source WAV | Length | File |
|---|---|---|---|---|
| `music.map.plaza` | Happy Clappy Loop, OwlishMedia | 32-bit float, 44.1 kHz | 17.4 s | 517 KB |
| `music.map.office` | Two Simple Game Music Loops (menu tune), qubodup | 16-bit, 44.1 kHz | 51.6 s | 468 KB |
| `music.map.commute` | Wacky Workings, Fupi | 16-bit, 48 kHz (resampled) | 39.6 s | 590 KB |
| `music.map.field` | Sneaky Music Pack: Sneaking into the Robot Factory, Umplix | 16-bit, 44.1 kHz | 61.2 s | 590 KB |
| `music.map.dungeon` | Zelda-like Dungeon theme, ursacascadia | 16-bit, 44.1 kHz | 32.4 s | 587 KB |
| `music.map.war` | The Battlefield, Umplix: its first 80.00 s, where the piece returns to its opening (the whole 112 s does not fit 600 KB) | 24-bit, 44.1 kHz | 80.0 s | 599 KB |
| `music.map.break_room` | Somewhere in the Elevator, Peachtea | 16-bit, 44.1 kHz | 61.4 s | 588 KB |

The plaza loop is short (17 s) and repeats often: that is why the music kind's `min_seconds` is 15. The field track starts with 0.3 s of silence and ends with 0.05 s,
so its seam has a short pause; the war track starts with 0.06 s of silence. Listen before release (`soundgen review --serve --theme office`).

## 6. The game's theme `office` and the UI atlas (T-1046)

The approved HUD and panel design (D-1045, direction A, office stationery) needs frames, sprites and glyphs that the placeholder pack has no room for: `default` is
at 2.99 MB of its 3 MB test budget, and it is the template's, not the game's. **Decision:** the UI art lives in the game's own theme pack, `themes/office`
(ADR-006: "a new theme pack for the game, a theme folder of its own with its own size budget"). `default` gets no new file and its budget and test are unchanged.

- **`office` is partial.** It holds the UI art and, since T-1061, the game's icons (§6.4), and since T-1036 the generated models (§7), and the asset plan (§8, T-1085); the client finds every other key in `default` (the chain of the introduction). Models, icons,
  sounds and maps move into it as the game's art arrives, key by key, with no code change (the maps since T-1075, §6.5).
- **The client's setting** `theme` in `client/client_settings.json` is `office`, so the game and the scripted runs use it. `--set theme=default` (or `test`) still
  works: a theme without the UI keys is drawn with flat boxes in the same colours, built in code (`client/Scene/Kit/UiSkin.cs`). A missing `ui.*` key is never an error.
- **One atlas.** Every piece is in `themes/office/ui/atlas.png`, 1024 x 512: 2 MB in memory uncompressed. If the art outgrows 512 rows the generator makes it
  1024 x 1024, never larger. One image lets the engine draw pieces that follow each other in one draw call; it does not by itself make a screen cheap, because a
  frame and the text on it use different images and so end the batch. **Measured** (`run-e2e.ps1 -Run ui -Windowed`, 1280 x 720, the starter map): the HUD adds
  42 draw calls with the atlas and 42 with the flat fallback (59 in the frame, 17 without the HUD; the budget is 100, ARCHITECTURE §9); the kit gallery, 256
  controls, adds 131. A screen with many framed controls (a grid of item cells) must draw its frames together and its words together to stay inside the budget.
- **Generated, not painted.** `tools/themegen` draws the pieces from code as flat vector shapes in the design's colours (`UiPack.cs`: the frames; `UiGlyphs`: the
  design's one-colour glyphs; `UiRaster.cs`: the painter and a PNG writer with no library, so the bytes are the same on every machine). No text is in any
  picture: stamps, tags and tabs are frames with a label on top (ARCHITECTURE §7.4). Painted art replaces a piece later by pointing its key at another file or region.

  ```
  dotnet run --project tools/themegen               # writes default, test and office; deletes what it no longer makes
  dotnet run --project tools/themegen -- --check    # writes nothing; exit 1 if any of the three differs from the generator
  dotnet run --project src/Game.Tools -- validate --theme office
  ```

  Do not edit `themes/office/ui/atlas.png` or `themes/office/asset-manifest.json` by hand: both are the generator's output. To add a piece, add it to
  `UiPack.Pieces()` (or a glyph to `UiGlyphs.All`), add its key to `client/Core/Ui/Kit/UiKeys.cs`, and run the generator.
- **Budget: 192 KB on disk** for the UI art and the manifest (`OfficeThemePackTests`; the icon pages have their own, §6.4), measured at 129 KB before the icons: the atlas 118 KB and the manifest 11 KB (19 KB with the 74 icon entries of T-1061). The number is the measured
  size plus room for about twenty more pieces; it is deliberately tight so a second image or an uncompressed one fails the test. The total budget of the game's
  theme once it holds models and sounds is ADR-006's open point (T-1036): each kind of art brings its own number when it arrives.

### 6.1 Atlas pieces in a manifest

An entry may name a piece of an image instead of a whole file. All fields but `file` and `region` are optional; **checked** by `validate` (`theme.atlas`).

```json
"ui.panel.frame": { "file": "ui/atlas.png", "region": [760, 2, 102, 104], "margin": [42, 42, 52, 54], "expand": [0, 0, 10, 12], "density": 2 },
"ui.button.off": { "file": "ui/atlas.png", "region": [2, 196, 80, 80], "margin": [30, 30, 30, 30], "density": 2, "tile": true },
"ui.glyph.bag": { "file": "ui/atlas.png", "region": [532, 286, 48, 48], "density": 1.5 }
```

| Field | Meaning |
|-------|---------|
| `region` | `[x, y, width, height]` in the image's pixels. Must lie inside the image |
| `margin` | `[left, top, right, bottom]`: the nine-patch borders that are not stretched. Left out (or all 0): a sprite, drawn stretched to its rectangle |
| `expand` | `[left, top, right, bottom]`: how far the art reaches outside the control it frames (a hard shadow, a clip above the edge). The margins include it |
| `density` | The image's pixels in one dp. The frames are drawn at 2, the glyphs at 1.5 (48 pixels for the design's 32 dp drawing). Default 1 |
| `tile` | `true`: the middle of each edge repeats (a dashed outline, stripes) where an ordinary piece stretches |

The client draws a nine-patch **at the UI scale**: the whole piece is scaled by dp and by the player's UI size, so a 3 dp outline is 3 dp on every screen
(`KitBox` in `client/Scene/Kit/UiSkin.cs`; the engine's own textured style box would draw the borders in image pixels whatever the scale). A theme of real art
may give any key a file of its own with no `region`: it is then drawn as a sprite.

### 6.2 The `ui.*` keys

`client/Core/Ui/Kit/UiKeys.cs` is the one list of the keys the kit draws; a test holds the manifest of `office` equal to it, so a key cannot be misspelled on
either side and a piece nobody draws is not shipped.

| Keys | What |
|------|------|
| `ui.panel.frame`, `ui.panel.title`, `ui.panel.clip` | The paper panel (3 dp plum outline, hard offset shadow), the manila title bar, the binder clip |
| `ui.tab.on`, `ui.tab.off` | Folder tabs |
| `ui.button.primary`, `.secondary`, `.danger`, `.off`, `.shadow`, `.focus` | Button faces, the shadow a pressed button moves down onto, the focus ring |
| `ui.well`, `ui.field` | A content well; a text field and the stepper's value box |
| `ui.cell.normal`, `.empty`, `.ring`, `.tick`; `ui.row.normal`, `.locked` | Item cells and list rows, the selection ring and tick |
| `ui.chip.solid`, `.dashed`; `ui.note`, `ui.note.tape`; `ui.idcard.frame`; `ui.portrait.mask`, `.frame` | HUD chips, the sticky note, the ID card with its clip, the portrait |
| `ui.bar.track`; `ui.bar.hp`, `.sp`, `.exp`, `.weight`, `.heavy`, `.kpi`, `.cast`, `.boss` | The bar track and its fills (SP and heavy are striped) |
| `ui.slot.ring`, `ui.slot.mask`; `ui.attack.up`, `.pressed` | The skill slot and the Attack button |
| `ui.status.buff`, `ui.status.debuff` | Status frames: rounded for a buff, cut corners for a debuff |
| `ui.stamp`, `ui.tag`, `ui.tag.outline`, `ui.dot` | White pieces the client tints: stamp frame, tag pills, the count dot |
| `ui.toast.solid`, `.dashed`, `.band`; `ui.warn` | Message lines (toast, refusal, announcement) and the warning line |
| `ui.minimap.frame`, `ui.pip.on`, `.off`, `ui.scroll.grabber` | The corner map's frame, pips, the scroll bar |
| `ui.glyph.<name>` (40) | One-colour glyphs, white on clear, tinted in code: `bag book quest party duo guild gear door chat menu weight lock notrade clock hit x plus minus check up down left right star shirt stats map shield heal crown info warn target store drag fire skull trash people coin` |

Not in the pack: the design's ruled-paper tile (the panel is plain paper) and the floating stick (not built in T-1046).

### 6.3 The font

The design asks for one rounded font family in two weights. **No font file ships yet:** none with an open licence was available when the kit was built, and
nothing may be downloaded into the repository without the owner. The client reads two optional keys from the theme chain, `font.ui.regular` and `font.ui.bold`
(a `.ttf` or `.otf`; Git LFS by `.gitattributes`), and uses the engine's font while they are absent, with bold made by thickening it. To supply the font, the
owner adds the files to `themes/office/fonts/`, the two entries to the manifest (through `UiPack.Generate`, which owns the file), a line for the licence in the
theme's `CREDITS.md`, and raises the budget of §6 by the files' size (about 150 to 300 KB for two weights). Text sizes then need one pass of the layout check
(`run-e2e.ps1 -Run ui`), because another font has other widths.

### 6.4 The game's icons (T-1061)

The approved icon style (D-1047, style A "flat vector") is built as **SVG drawings kept in the repository**, one per `icon.*` key, which `tools/themegen` paints
(with no library: `IconSvg.cs`) and packs into atlas pages of `office` (`IconPack.cs`), in the same run and the same `--check` as the rest of the pack.

- **One drawing per key.** `tools/themegen/icons/<category>/<name>.svg` is the picture of `icon.<category>.<name>`. A drawing holds only its object on the
  96 x 96 canvas of the grammar; the root names the pale plate tint it sits on (`data-tint="food"`, the names in `icons/tints.json`). A drawing whose key no content
  uses fails the generator.
- **Templates from the content.** The plate (the category's silhouette) is a template in `icons/templates/`, chosen from the content, never from the drawing:
  - items: the item plate, the quest item's bookmark, the card (no plate), or the equipment plate with its keyline and slot corner, whose mark comes from the
    item's first slot (`mark.<slot>.svg`; nine marks for ten slots, the two accessory slots share one). A slot change in content is a re-export, not a redraw;
  - skills: the disc (active) or the hexagon (passive, `passive: true`), in the colour of the job that teaches the skill: the job's `look.cloth_color`
    (D-1038's job colours). A skill no job teaches (the duo skill) takes `no_job` of `icons/fields.json`. The template's light and dark rims are that colour mixed
    half with cream and 40 % with plum;
  - statuses: the buff frame (rounded, green keyline, light field) or the debuff frame (cut corners, red keyline, plum field), from the status's `debuff`. Two
    statuses that share a key (Gardening Leave uses Sick Leave's) must agree;
  - jobs: the crest in the job's `look.cloth_color`; a **promotion** (a job two or more steps from a starting job in the `parent_job_id` chain, VOCABULARY
    "Job steps") sits on the **senior crest** instead (`job_senior.svg`, D-1068 C6 option B, T-1102): the same crest with a brass top band and a small star,
    its object scaled to 0.86 under the band. The brass colours are `brass` and `brass_light` of `icons/palette.json`, which any template may name as
    `{palette.<name>}`. The first jobs (parent `job.wanderer`) keep the plain crest, so T-1102 changed no page; a promotion added to the content needs only its
    drawing in `icons/job/`; guild emblems: the pennant in the drawing's own `data-field` colour (the content gives emblems no colour);
    outfits: the arch (a wardrobe mirror) in the drawing's `data-tint`.
- **The SVG it reads** is a small part of the standard, and anything else is refused with the file's name: `g path rect circle ellipse line polyline polygon`;
  path commands `M L H V C S Q T A Z`; `fill`, `stroke` (`#rgb`, `#rrggbb`, `none`), `stroke-width`, `opacity`, `fill-opacity`, `stroke-opacity`, `fill-rule`,
  `stroke-dasharray`, `transform` (matrix, translate, scale, rotate). Lines are always round-capped and round-joined (the grammar asks for nothing else).
  `opacity` on a group applies to each shape in it. A drawing opens in any browser or vector editor, so an artist can redraw one and the generator takes it.
- **Pages.** 96 x 96 cells on a 100-pixel grid (4 clear pixels between icons so filtering never mixes neighbours), ten a row, up to 100 a page, pages 1024 wide
  and as high as their rows need (a power of two). Categories are packed in the order item, job, emblem, outfit, skill, status, so the bag's icons share a page
  and the skill bar's and the status row's share the next ones. The manifest names each icon as a region of its page (§6.1); the client draws an icon from its
  page directly (`UiSkin.Icon`, `TryIconRegion`), so all the icons of one page in view are one draw call, and nothing is copied onto the skin's icon sheet.
- **Batches.** The icons landed in four batches the owner approved one at a time: (1) the 74 items and pieces of equipment, (2) the 64 skills, (3) the 64
  statuses (65 statuses, one shared key), (4) the 14 jobs, 4 guild emblems and 3 outfits. Every icon key of the content now has its own picture in `office`;
  `themegen --icons-complete` passes and `OfficeIconTests` holds it (a new content key with no drawing fails both, and falls back to `default` in the client
  until it is drawn; `--list-missing` names such keys). The 36 monster skills have no icon key and get no icon (D-1047).
- **Where the client shows them.** Item cells, shop cards, the storage, the skill slots and the skill panel, the status row and its sheet, the job list, and the
  job's emblem, 20 dp, before the name on the HUD ID card (`IdCardPart`, `UiSizes.JobEmblem`; nothing is drawn when the theme has no picture for the job's key).
  A status icon carries its own frame, so the status row draws the UI's frame (`ui.status.buff`, `.debuff`) only around a picture that has none, a placeholder
  (`UiSkin.IconHasPlate`).
- **Budget: 1.5 MB on disk** for the icon pages (`OfficeIconTests`). Measured with all 223 icons: three pages, 921 KB (475 KB, 379 KB, 68 KB; batch 1 alone was
  385 KB on one page). In memory a page is 4 MB uncompressed (1024 x 1024 RGBA, no mipmaps, as the engine imports the theme's PNGs): **10 MB** for the two full
  pages and the 1024 x 512 one, estimated from the image sizes against the 1 GB app budget of ARCHITECTURE §9; not measured on a phone. The UI art's own budget
  (§6, 192 KB) now holds the UI atlas (118 KB) and the manifest with every icon entry (34 KB).
- **Draw calls, measured** (`--e2e-ui --e2e-ui-shots`, windowed 1280 x 720, Intel UHD on this Linux laptop; "before" is the same build with the skill and status
  pages moved aside, so those keys came from `default`, and for the bag the batch-1 page too):

  | View | With the icon pages | With the placeholders |
  |------|------|------|
  | HUD quiet | 43 | 46 |
  | HUD in a boss fight (status row, skill arc) | 51 | 56 |
  | HUD with the status sheet open | 65 | 70 |
  | Skill panel open | 83 | 84 |
  | Bag full / bag / bag worn | 78 / 77 / 65 | 80 / 79 / 67 |
  | Shop, sell | 62.9 | 63 |

  The pages cost nothing: icons from one page batch into one draw call, as the skin's icon sheet did for the placeholders, and the status frame is no longer a
  separate piece.

  ```
  dotnet run --project tools/themegen -- --list-missing     # writes the pack and names every icon key that has no drawing yet
  ```

### 6.5 The game's maps (T-1075, D-1074)

The approved map look (D-1074, option B) does not fit the placeholder pack's 3 MB, so **the game's map scenes live in `themes/office/maps`** with a budget of their own:
**1.5 MB** for `maps/` and `render/` together (`OfficeMapLookTests`; the basement alone is about 62 KB; all ten maps, T-1075 batches 2 to 4, are 1.15 MB). `themes/default` keeps the template's scenes, authoring scenes,
minimap pictures and budget unchanged, so scripted runs with `--set theme=default` and forks see the template's maps.

- **What a map scene is.** `tools/mapgen/office_maps.py` (the presets and plans, with `office_outdoor.py` and `office_indoor.py`; the shared system in
  `tools/mapgen/look.py`) writes `maps/<map>.tscn` and its look mask
  `maps/<map>.look.png`. The scene has the template scene's collision text for text, the ground (`render/map_ground.gdshader`), one merged mesh
  (`render/map_look.gdshader`) and its own environment: 2 draw calls (ARCHITECTURE §9). The shaders include the default theme's `toon_light.gdshaderinc`, so terrain,
  props and characters keep one ramp. VOCABULARY "Map look" names the parts.
- **No authoring scene here.** The grid, its hash and the minimap come from the authoring scene in `themes/default/maps`; `validate --theme office` checks the grid
  against it (a theme's scene with no authoring scene beside it restyles the map below), and `export-maps -Check` stays byte for byte.
- **The manifest** names `scene.map.<map>` -> `maps/<map>.tscn` for every scene in the folder; `tools/themegen` writes those entries from the files, so run it after
  `office_maps.py`. Each key's asset-plan row says `in_game` once its scene is here.
- **Hero props** (T-1069). A map scene may place theme models as **map prop markers** (VOCABULARY "Map look"): `DioramaLook.prop(key, x, z, yaw)` in a
  plan writes an empty `Node3D` under `Props` with `metadata/prop_asset_key`, after checking that the model's footprint (its `Body_LOD0` bounds, read from the
  office manifest's file) lies on blocked cells. The client puts the model there (`ThemeMapView.PlaceProps`, near mesh only); `validate` refuses a marker whose key
  is not a `model.prop.*` the chain has a file for (`map.prop`). Each prop is one draw call more where it is in view. Sinag Central Station places five
  (departures board, ticket booth, parked train car, signal gantry, depot crane); the default theme's scene places none.

## 7. Generated models: `tools/meshgen` and their records (T-1036)

The game's models in the chibi hand-painted look (ADR-006) start as an approved concept card (D-1035 and the later sheets) and go through **Meshy's image-to-3D
API** into `themes/office`, under the key content already uses. `default` is never written. The tool is a development tool: nothing of it ships.

```
dotnet run --project tools/meshgen -- plan --credit-cap 400                          # the list, tries and credits so far (no network)
dotnet run --project tools/meshgen -- concept --key model.monster.exhaust_cloud      # the card's SVG symbol -> tools/meshgen/concepts/<name>.png (Godot renders it)
. ~/.config/meshy/env && dotnet run --project tools/meshgen -- balance               # the account's credits (free)
. ~/.config/meshy/env && dotnet run --project tools/meshgen -- generate --key model.monster.exhaust_cloud --credit-cap 400   # ONE generation
. ~/.config/meshy/env && dotnet run --project tools/meshgen -- generate --keys k1,k2,... --credit-cap N [--parallel 8]   # a batch (T-1036 full run)
dotnet run --project tools/meshgen -- process --key <key> --task <id>                # build and check an earlier generation again, no credits
dotnet run --project tools/meshgen -- pack                                           # the worn pieces onto the character image (T-1089), no network
dotnet run --project tools/meshgen -- check                                          # the theme's generated models against the list and records, and the pack
godot --script tools/meshgen/contact_sheet.gd -- <out.png> <model.glb>=<label> ...    # a contact sheet: each model from the front and at 3/4 (needs a display)
. ~/.config/meshy/env && dotnet run --project tools/meshgen -- process --key <body> --task <id> --credit-cap N   # T-1098: rig a kept body generation (a rig costs)
cd client && godot --path . --script ../tools/meshgen/character_preview.gd -- <out.png> <humanoid.glb> "label|body.glb|face.glb|piece.glb@bone,...|#cloth,#skin,#hair"   # T-1103 dressed, posed, game camera
```

- **The list** is `tools/meshgen/assets.yaml`: the service's settings as read from its documentation (model, texture model, price a generation, the licence line
  and where and when it was read) and one entry per key from its card (the concept symbol and view box, prompt and negative prompt, triangle target and the
  contract's limit, texture side, height in cells, facing, rig, library and bind bone, file size). A mistake in it is refused with the entry and the reason.
- **What is sent.** Image to 3D takes the concept image (as a data URI, never a public URL) and the face count; it takes **no prompt and no negative prompt**, and the
  texture model the pilot uses (`meshy-n1`, which paints from the image) refuses a texture prompt. So the card's prompts are kept in the record, not sent.
- **Limits, checked before anything that costs:** at most `max_generations_per_asset` tries per key (3, the owner's rule; failed tries count), and the run's
  `--credit-cap`: a generation whose price could take the ledger's total past the cap is refused, and so is one the account's balance cannot pay. Every generation
  goes into `tools/meshgen/ledger.json` (committed: task id, date, models, estimate, credits charged, status, outcome) before it is followed, so a crash or a timeout
  still counts. Downloads are kept in the git-ignored `meshgen-out/<key>/<task>/` (the service keeps its files 3 days), so `process` rebuilds a try for free.
- **What the tool makes of a generation:** one mesh `Body_LOD0` turned to face -Z, scaled to the card's height with its origin on the ground, outline directions,
  one unlit (`KHR_materials_unlit`) material with only the base colour image, resampled to the card's side from the painted texels only (seams are not darkened by
  the empty background), and, for a living model, the whole mesh bound to the card's bone of its **existing** rig, with the bones and rest poses read from the
  theme's animation library (D-1035: "no auto-rig, whole mesh bound to body"). It is then checked (triangles against the limit, texture side, one material, unlit,
  file size, height, the bones the library moves) and written with its manifest entry (`file`, `rig`, `anims`, `"outline": false`) only when every check passes and
  the theme's own `validate` finds no error for the key; otherwise the theme is left as it was.
- **The record:** `themes/<theme>/models/licences.json`, one line per model: service, task id, models, date, the card, the concept image and its SHA-256, the
  prompts and what was sent, the licence line, credits, triangles, texture side, the **hand work still to do** (faces and small details are painted by hand,
  ADR-006 point 7; the tool does not paint) and the file's SHA-256. `check` (and `MeshGenTests`) fail a model without a record or whose bytes differ from it: a
  hand-painted version is recorded as such.
- **The key** is read from the environment variable `MESHY_API_KEY` only, sent in one header to `https://api.meshy.ai/` and never to a download (result files are
  signed URLs on `assets.meshy.ai`, the only host the tool downloads from); it is blanked out of every message and never written. Tests answer with recorded
  responses from a fake HTTP handler and check that a sentinel key is in no file and no log line.
- **Batches** (`generate --keys`): one process submits up to `--parallel` generations at once (default 8; the owner's Premium plan runs 30 tasks at once,
  docs.meshy.ai/en/api/rate-limits) and follows them in one loop, so the ledger has one writer. The cap and the account's balance are checked before each
  submission; a key past its tries is skipped; the first refusal by the cap or the balance starts no new one and the running ones are followed to the end. Reads
  and downloads are tried again (up to 8 times) on a dropped connection, a name that does not resolve or a busy service; a create only when nothing can have
  been made (the connection never opened, or a 429), so a generation is never paid twice.
- **Cards without a drawing** (the hero-prop tables of D-1066 and D-1074): an entry without `concept` is made by **text to 3D** (same models and price) from its
  `prompt`, which is then sent and must fit 800 characters; the record says `concept: none` and what was sent.
- **Far meshes:** an entry with `lod1: N` gets a `Body_LOD1` of at most N triangles made from the generated mesh (vertex clustering inside each texture
  island, the finest grid that fits), on the same material, image and bone; its `triangle_limit` may then be the near limit (5,000; §1.2). The elites and
  bosses use it.
- **Large props** (T-1104, §1.1): a `prop` entry with `size_class: large` must have `lod1` (at most 1,500, fewer than `triangles`), a `triangle_limit` up
  to 3,000, a texture up to 512 and a height up to 4; the built model is checked at most 16 cells long and 4 high (every other prop: at most 4 across), and its
  manifest entry gets `"size_class": "large"`. The parked train car (D-1070) is one: rebuilt with `process` from its kept try (no credits) at 1.69 high,
  9.97 long, 1.36 wide, 1,941 triangles near and 964 far, 512 texture.
- **Worn pieces** (`kind: equip`, ADR-006 point 6: rigid pieces only): no rig; `attach` (the manifest's attach point), `axis` (where the top of the drawing points
  in the bone's space: `-z` for a blade held forward, `+y` for a staff), and either `grip` (the fraction of its length from the bottom of the drawing that sits at
  the bone) or `center` (where its middle sits: caps, glasses, shields); `height` is its length along `axis`. A generated piece has an image of its own, while a
  character draws one image (§1.9, §1.12), so the tool writes the file and its record **but not a manifest entry**, and sets the plan row to `generated`: once
  it is on the character image, `meshgen pack` writes the entry (`file`, `attach`, `hides_hair`; never `"outline": false`) and sets the row to `in_game` (next point).
  Placements follow today's placeholder body and are checked again on the hand-built chibi bodies.
- **The character image** (T-1089, `meshgen pack`, no network, no credits): the generated worn pieces that content draws (a manifest-worthy piece: `default` has a
  worn entry for its key, and its plan row is not `planned_for`) are packed onto `office`'s one character image, `character/character.png` (1024 x 1024, cells of
  128 and, since T-1106, small cells of 64: "Mixed cell sizes" below). Each piece's texture is scaled into its cell (a 256 texture averaged down, a 64 one
  repeated up) and its texture coordinates moved into the cell, half a texel inside its edge; its embedded image is dropped and it names the character image by
  `uri` (§1.9). The pieces go to `character/worn/`, with the manifest entry (`file`, `attach`, `hides_hair` from the card, the same as `default`'s; never
  `"outline": false`), their record's hand work says "packed", and their plan row moves to `in_game`. **Why the placeholders are copied too:** `office` has no
  bodies of its own yet, and a textured piece on `default`'s untextured body would split every dressed character into two surfaces. So `default`'s bodies, faces,
  hairstyles, outfit pieces and the gear with no art yet are copied to `character/placeholder/`, reading the white cell (so vertex colour times white is their
  old colour exactly) with the same material settings. They are still the placeholders: the asset plan does not count a file there as the game's art
  (`ThemeContract.CharacterPlaceholderFolder`). **Lit, for now:** a character's parts are all lit or all unlit (§1.12); the placeholder bodies are lit, so the
  packed pieces drop `KHR_materials_unlit` and take the bodies' roughness and metallic; with the hand-built bodies (unlit) the pack turns unlit again.
  **Why meshgen and not themegen:** meshgen owns the worn pieces (their cards, records and plan rows) and reads their PNGs; the pack is the last step of their
  route. `meshgen check` (and `CharacterImageTests`) compare the theme with a fresh pack byte for byte (the image is written with the canonical deflate), so a
  regenerated piece or a changed placeholder in `default` fails until `meshgen pack` is run again. A generated worn piece is packed once a job or an item
  draws it (`default` has a worn entry for it) and its plan row is no longer planned ahead; since T-1101 the jobs wear D-1038's 17 pieces (`look.pieces`).
- **Mixed cell sizes** (T-1106; the owner chose smaller cells over a second image, which would be one more draw call a character). The page is 8 x 8 cells of
  128; a cell can be split into four **small cells** of 64. `CharacterParts.Layout` places, in this order: each base body on an aligned 3 x 3 block from the
  end of the page; each 128 piece on the next free cell from cell 1; each small piece on the next free small cell: first the three beside the **white cell**
  (itself a small cell, the top left quarter of cell 0, which the placeholders read at its middle), then the four quarters of each next free cell, left to right
  and top to bottom. Pieces are taken in key order (worn pieces, then bodies and hairstyles), so the same inputs give the same page byte for byte.
  - **The cell rule** (`CharacterImage.CellFor`): a rigid piece (worn piece or generated hairstyle) whose near mesh has at most **1.25 square cells of
    surface** (`SmallPieceArea`, measured on the file in its own space, `CharacterImage.SurfaceArea`) takes a small cell; a larger one a 128 cell. Why the
    surface: a piece's texels spread over its surface, so its sharpness is the cell's side over the square root of its surface; the triangle count says
    little (a 74-triangle pair of glasses and a 300-triangle cap are both small, a 465-triangle hammer has a fifth of the surface of a 306-triangle cap), and a
    declared size in `assets.yaml` could drift from the model. At the limit a small cell still gives about 57 texels per cell of surface; today's hairstyles
    (0.87 to 1.0) and caps (about 1.0) are under it, and so are glasses, masks, daggers, knuckles, shields and most weapons (thin: 0.05 to 0.95); the two big
    calculators (1.7 and 3.1), the half helmet, the file cabinet and the supply crate (1.3 to 2.9) are over it.
  - **Texel density at the game camera** (pitch 50 degrees, fov 30, distance 15): about 8 cells of height fill the frame at the target, so a cell is about 90
    pixels high on a 720p frame and 134 on a 1080p phone. A small-cell piece gets 57 to 290 texels per cell of surface, a 128 piece twice that; a head
    piece is drawn larger by the head bone's scale (1.36 to 1.48, T-1103), so a cap or hairstyle at its limit is about 40 texels per cell on screen: a little
    soft close up (camera at 8), not seen at the game camera. Compare `.task-queue/shots/T-1106_before.png` and `T-1106_after.png` (dressed characters at the
    game camera and at 5 cells, `character_preview.gd`), and `T-1106_closer_before_after.png`.
  - **Room** (2026-12-26): 41 of the 43 worn pieces are on small cells, the two calculators on 128 cells, the bodies on two 3 x 3 blocks: **33 cells of 128
    and 2 small cells free** (134 small cells), against 2 cells before T-1106. Beside it fit D-1038's 17 job pieces (measured: 14 small, 3 at 128), the 8
    generated hairstyles (small, as today's measure), D-1068's 16 job look pieces even all at 128, and its 13 signature weapons at 64, with 5 cells and 3 small
    cells to spare (`CharacterImageTests`). **T-1101** packed those 17 job pieces: 55 worn pieces on small cells, 5 on 128 cells, **27 cells of 128 free**;
    the hairstyles, D-1068's look pieces at 128 and its weapons at 64 still fit with the same 5 cells and 3 small cells to spare.
- **Generated base bodies** (T-1103, after the T-1098 pilot; ADR-006 point 6, amendment 1). `model.char.body_male` and `model.char.body_female` (kind `char`,
  `auto_rig: true`) are made from `tools/meshgen/base/base_bodies.html`: a head about 40 % of the height, bald and faceless (the face part draws the face,
  a hairstyle covers the head), minimal base clothing (a tee in the cloth paint, knee shorts, sneakers). Only `office` points the keys at them
  (`character/parts/`); `default` keeps its placeholder bodies (its 3 MB test budget). A `char` entry is a base body (`model.char.body_<gender>`) or a
  hairstyle (`model.char.hair_<name>`, a rigid piece on `head`); garments are made by hand or painted, so the pilot's shells are gone.
  - **Body:** image to 3D in a pose (`pose: a-pose`, Meshy's `pose_mode`), then Meshy's automatic rig (`POST /openapi/v1/rigging`, the generated model sent
    as a data URI, biped, the default `meshyrig` skeleton of 24 bones, 5 credits, docs.meshy.ai/en/api/rigging-and-animation and /en/api/pricing). The rig
    counts against the cap and the account's balance like a generation, as `<key>#rig` in the ledger, not as a try. The rigged mesh is then **bound to the
    theme's `humanoid` rig** (`HumanoidBinder`), not retargeted: the theme's clips stay as they are. Each vertex's Meshy weights are summed onto the humanoid
    bone each Meshy bone maps to (`rig_bones` in the list's service section; an unlisted bone is an error); each humanoid bone sits at its Meshy anchor
    (shoulder, hip, spine base), except `hips`, which stays at the library's 0.9 because the clips move it to absolute heights. A limb generated at an angle
    (the A-pose's arms, about 30 degrees; the legs about 15) is bound turned along its own direction, so at rest it hangs straight as the library's limb and
    every clip swings it from there. The humanoid rig has no elbows, knees or collarbones, so a Meshy forearm follows its arm and a foot its leg.
  - **The head bone** (`head_box`): today's faces, hairstyles and caps are placed for the placeholder head. `head_box` is that head's skull (from the height
    where it is widest up to its top) in the head bone's space, declared a little inside it for room. The binder measures the generated skull the same way
    (the vertices that follow the head, from their widest height up), scales the head bone by **one** factor, the largest that takes the box to the skull on
    any axis, and puts it so their tops meet and their middles line up. One factor keeps a piece's shape; the pilot's width scale counted the ears and kept
    the placeholder's height, so its caps sat low. Measured: male skull 0.89 x 0.40 x 0.77, scale 1.48; female 0.87 x 0.42 x 0.67, scale 1.36. The head bone
    never turns and has no child, so its scale moves only what hangs on it.
  - **Colour roles** (`paint`): the texture's colours are listed with a role (`skin`, `cloth`, `keep`); each triangle takes the role of the nearest one,
    vertices where roles meet are split, `skin` and `cloth` triangles get the contract's paint by vertex colour (§1.7) and their texels are divided by the
    role's brightest colour, so the client's skin tone and job colour apply.
  - **On the character image:** each body on a 384 x 384 region (3 x 3 cells; the pilot's 256 was soft up close), taken from the end of the page
    (`CharacterParts.Layout`); the worn pieces and hairstyles fill the cells left by the cell rule (T-1106, "Mixed cell sizes" above). **Not a second page:** a
    second image is one more draw call for every character (§1.9, ADR-006 "the squeeze").
  - **Far meshes:** a body keeps the service's own lower level (`lod1`); `meshgen pack` gives every rigid worn piece and every attached placeholder copy a
    `Body_LOD1` of at most a third of its triangles (`CharacterImage.FarDivisor`, colours and outline directions carried from the nearest near vertex), so a
    dressed character far away stays inside ARCHITECTURE §9's 2,000 (the pilot's was about 2,400). Skinned parts (faces) keep one level.
  - **Seen** with `tools/meshgen/character_preview.gd`: the parts put together as the client's merge does (the face on the body's skeleton with its own
    binds, rigid pieces on their bones, the paint turned into skin tone and job colour, the far meshes hidden), standing, walking and attacking, at the game
    camera (pitch 50 degrees, fov 30, distance 15, the middle of the frame enlarged) and at 5 cells.
- **The plan follows:** when a model is written, its row in `asset-plan.yaml` moves from `designed` to `in_game`, or to `generated` for a row planned ahead of its
  content (`planned_for`, §8) or a worn piece.
- **Retries** are for a model that fails a check, the theme's contract included: a word or a mark on a model (ADR-005 point 4) is a failure even when the
  numbers pass. Text to 3D paints signs with words on machines; say "no sign" in the prompt. A request the service's moderation refuses makes no task and costs
  nothing; reword it.
- **Concept pictures:** Godot's SVG renderer leaves a shape unfilled when its gradient is defined later in the sheet, or when the shape is one curve between two
  points on a level line (its gradient box has no height); the tool moves gradients, clip paths and patterns to the front and gives such an outline two empty
  corner points. The ground shadow (the symbol's first translucent ellipse) is left out of each picture with `omit`. Everything of the sheet's hidden SVG goes
  into one `<defs>` and only the card's symbol is drawn by a `<use>`: D-1093's sheets keep their symbols outside a `<defs>`, where they would all be drawn.
- **Ownership of the manifest:** `tools/themegen` keeps the `model.*` entries it finds in `office`'s manifest (as it keeps soundgen's sounds), so `themegen --check`
  stays exact. When Godot imports a model it extracts the embedded image beside it (`<name>_0.png`); those files are git-ignored, the `.glb` is the source.
- **Not decided here:** the theme pack's size budget for models (ARCHITECTURE §9 has the first measurement), whether a theme's textures are imported VRAM-compressed
  outside the editor, and the clean-up painting itself.

## 8. The asset plan: every key the content uses, planned (T-1085)

New monsters, skills, items, jobs and maps name their art and sounds by key, and a key `default` already has (a re-tint, the placeholder effect, silence) validates
and ships quietly. **`themes/office/asset-plan.yaml`** closes that gap: one row for every **model, scene, animation clip, effect, sound and music** key the content
uses, saying how the finished asset is made and how far it is. The suite fails on a key without a row, so content cannot pass with its art unplanned.

- **Where, and why there.** In the game's theme beside its sound records and models, because the plan is about what that theme will ship, and `default` (the
  template's) has none. It is a development file like the sound sheet: the client never reads it, the export's `include_filter` takes only `asset-manifest.json`
  from a theme folder, and `OfficeThemePackTests` leaves it out of the pack's budget. Its JSON Schema, `schemas/asset_plan.schema.json`, is generated from
  `AssetPlanDef` (`src/Game.Shared/Definitions/AssetPlanDef.cs`) with the content schemas (`dotnet run --project src/Game.Tools -- schema`).
- **A row:**

  ```yaml
  - key: vfx.skill.ember_bolt          # the asset key, or for an animation <library key>.<animation id>: anim.blob.cast
    kind: vfx                          # model | scene | animation | vfx | sfx | ambience | music (VOCABULARY "Asset plan kinds"), from the prefix
    source: "D-1066 monsters.html ..." # the approved design card, or a sound's one-line description; needed from designed on
    route: hand                        # meshy | elevenlabs | hand | code | cc0 | placeholder_ok ("Asset routes")
    status: needs_design               # needs_design -> designed -> generated -> in_game ("Asset plan statuses")
    shared_with: [skill.ember_bolt]    # ids that use the key on purpose (or generic: true: any content may use it)
    borrowed_by: [skill.signal_beam]   # ids that use it as a stand-in: each needs an asset (a key) of its own
    planned_for: "T-1075 ..."          # only for a key no content uses yet: the task or reason that will use it
    notes: "..."
  ```

- **What is checked** (`AssetPlanCheck`, run by `validate --theme office` and `AssetPlanTests`; codes `plan.*`):
  - every key a definition names in a tracked field has a row (`plan.missing`; the message names the key, the definition, the field, the content file and the
    plan). The fields are those of the content walker (`ContentWalker.Assets`: models of jobs, job pieces, monsters, NPCs, equipment visuals, ground models,
    outfit pieces; skill, status and ground-zone effects; skill, monster and item sounds; map scenes, music and ambience) and the body, face and hair models of
    `appearance.yaml`. A field added to a definition is added to the walker once, as the walker's own rule says, and the plan follows;
  - **animations:** for every skill with an `animation_id`, the clip on the library of each rig that uses it: the players' body rig for a skill a job teaches (or
    that no monster uses), the monster's model's rig for a monster skill, as the theme chain resolves it. A clip the library lacks needs a row that records the gap
    (any status but `in_game`); a row that says `in_game` for a missing clip fails (`plan.clip`), and so does a `code` row still short of `in_game` once the
    clip exists. Since T-1090 every rig has a cast clip (themegen's `Cast`, one second, looping) and the client holds a skill's `cast` or `sit` clip while
    its caster's cast bar runs (`AnimationDriver`; a library without the clip casts with its attack and sits by idling); an instant skill tells the client
    nothing, so its `animation_id` is not seen (an `attack` skill swings when its hit lands);
  - **shared keys:** a key that more than one definition uses must be `generic: true` or list every one of them in `shared_with` or `borrowed_by`, and a listed id
    must still use it (`plan.shared`). A new skill that reuses a fire bolt therefore fails until someone decides: on purpose, or a stand-in to replace;
  - **statuses against the theme:** `in_game` needs the game's theme to answer the key (not `default`), except a `placeholder_ok` row; a key the game's theme ships
    cannot stay `needs_design` or `designed` (`plan.status`);
  - **rows nothing uses fail** (`plan.unused`), except rows with `planned_for` (a model made ahead of the content that will use it, such as the map props
    T-1075 places; the report lists them as "Planned, not used by content yet", and a planned row that content uses, or that names a reason of nothing or
    users, fails as `plan.row`) and keys of the sound sheet (the interface, event and weapon sounds the client plays, and `music.map.boss_room`):
    a stale row would put an asset nobody shows on Meshy's or ElevenLabs' list. Malformed rows (duplicates, terms outside the vocabulary, a kind that does not
    match the key, no source past `needs_design`) fail as `plan.row`, and the file must match its schema.
- **Adding content:** give each new key a row in the same change, `needs_design` until a card or a sound line is approved. A monster on an existing key it does
  not own goes into that row's `borrowed_by` (or `shared_with` if the reuse is meant). Then the owner's standing rule queues the companion design task, and the
  work list shows the key.
- **The work list:**

  ```
  dotnet run --project src/Game.Tools -- validate --theme office --assets
  ```

  Counts by kind, route and status, then what Meshy still has to make (with the card), what ElevenLabs still has to make (with each sound's line from the sound
  sheet, the text `soundgen` sends), what is left by hand and in code (the missing clips flagged `NO CLIP`), the stand-ins (who borrows which key), and what is in
  the game. Each line shows what the client plays now (`office: <file>`, `default: variant of <key>`, `default: audio/silence.ogg`).
- **Meshy and ElevenLabs take their lists from it.** `meshgen plan` prints the plan's `meshy` keys with an approved card that `tools/meshgen/assets.yaml` has no
  entry for yet; `meshgen check` (and `AssetPlanTests`) fail when a list entry's row is not `meshy` or still `needs_design`, or a generated model's row is not
  `generated` or `in_game`. Set the row to `in_game` when a model or sound is chosen into the theme. The ElevenLabs list is the `elevenlabs` section of the report;
  a new sound key also gets a line in the sound sheet (§5) so `soundgen` can make it.
- **Seeded 2026-12-25** from the content, the manifests and the approved sheets (D-1035, D-1038, D-1040, D-1042, D-1066, D-1072, D-1074): 167 rows. Every monster
  key has an approved card; one model (the Exhaust Cloud) and seven music tracks are in the game; every effect is the template's placeholder scene and every sound
  but the music is silence; creature rigs have no cast clip. Run the report for today's numbers.

## 9. Effect recipes and the sprite sheet (T-1092, D-1091)

Skill and status effects are **data**, not scenes: a `vfx.*` manifest entry may be a **recipe** (`fx`) that the client's one effect batch plays, so a theme
restyles its effects by changing colours and motifs, and every effect on screen together costs one draw call (ARCHITECTURE §7.6, §9). A key that needs a
hand-made scene keeps a `file` instead; an entry has one or the other.

```json
"vfx.skill.bolt.fire": { "fx": { "family": "bolt", "colors": ["#f7bb30", "#ff7f8c"], "motif": "flame", "size": 1 } },
"vfx.death.generic":   { "effect": "effect.death", "fx": { "family": "death", "colors": ["#5a5560", "#4a3a5c"], "motif": "puff" } },
"vfx.fx_sheet":        { "file": "vfx/fx_sheet.png", "render": "fx_sheet" }
```

- **`family`** (required): one of VOCABULARY "Effect families": how it moves and where it plays (a bolt flies from the caster and lands with the hit; a burst's
  edge grows to the area's real square; good things rise, bad things sink).
- **`colors`**: 1 to 3 `#rrggbb` (core, edge, accent; a missing one repeats the one before; none: the sheet's white). Element and kind colours follow D-1091
  "Colours". Anything lying on the ground (an area's edge, a buff's ring) takes the **side** colour instead, from the viewer: teal plain for a friend, red-orange
  dashed for a foe, as the floor decals (T-1081); no recipe names them.
- **`motif`**: one of VOCABULARY "Effect motifs", a cell of the sheet; the family's own when left out.
- **`size`**: 0.25 to 3, a scale on the family's own size (1).
- **`lasting`**: `head`, `body` or `ground` for a status look that stays while the status lasts: its start plays once, then its loop (T-1092 batch c, VOCABULARY
  "Lasting look": one per place per character, at most 8 on screen, the own first; Reduced effects keeps only the own); the place also puts the start (a root's coil
  at the feet, a cheat-death ring over the head). A `control` recipe also makes its status's pip over other heads a diamond (VOCABULARY "Status pips"). An `aura` recipe's status keeps its **ring** on the ground while its
  bearer has it, drawn with the floor decals in the bearer's side look, its reach the status's `aura_radius` from the display bundle (T-1092 batch b).
- **The sheet:** one 256x256 PNG of 4 x 4 cells of 64 px, every motif white with a 2 px outline in the theme's darkest colour (plum for `office`, `ink` from the
  palette for `default`), tinted by each sprite's colour. `tools/themegen` draws it (`tools/themegen/FxSheet.cs`) and writes its entry, tagged with the render
  role `fx_sheet`; `themegen --check` compares it. The first theme layer with the role gives the sheet.
- **Where they come from:** `office`'s recipes are written by hand in its manifest (themegen keeps them when it rewrites the manifest); `default` gives each key a
  plain fallback recipe (family and motif, white) so the content validates against the template's theme too. T-1092 batch c retired the 13 placeholder effect
  keys (`vfx.skill.buff`, `vfx.status.stun`, ...): no content names them, `office`'s plan has no row for them, and `default` lists none (its `vfx/placeholder.tscn` went with them).
- **The first layer that lists a key decides** (the client's `ThemeCatalog.TryFindRecipe`): a recipe there plays in the batch; a scene file there plays as a scene.
- **`validate` checks** (`EffectRecipeCheck`, code `theme.effect`): an `fx` only on a `vfx.*` key and never beside a `file`; every field (family, 1 to 3 colours,
  motif, size, lasting; no unknown field); a chain with recipes has a sheet that is there and 256x256; every vfx key the content names plays something (a valid
  recipe or a scene file that is there).
- **Asset plan:** a recipe key is `route: code`, and `in_game` once the theme lists it; family keys are `generic: true` (any content of the kind may use them).
