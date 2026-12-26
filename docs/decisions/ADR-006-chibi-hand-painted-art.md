# ADR-006 — Art direction of the game: chibi, hand-painted

| Field | Value |
|-------|-------|
| Status | Accepted (direction). The budgets are targets until T-1036 measures them on a reference phone; what is open is listed under "Not decided" |
| Date | 2026-12-07 |
| Decided by | Project owner, from the concept sheets of D-1035 round 2 (`.task-queue/designs/1035/index.html`): "Yes, this style", then the sheets approved with the recommended options |
| Applies to | The game on the branch `extend/job-based-mmorpg` (ADR-005) and the theme made for it. The template's placeholder theme `default` still follows ADR-003 |
| Supersedes | ADR-003 ("storybook toon") for the game. ADR-003 point 7 (readability at game distance comes first) stays in force |
| Options considered | A keep ADR-003's flat storybook toon (round 1 of the sheets), B chibi low-poly with hand-painted textures and painted faces (round 2) |

## Context
The art direction on record was ADR-003: flat colours, at most a light gradient, three cel steps and a dark outline drawn by the client, and a head about a third of the
body height. The game of ADR-005 inherited it, and everything on screen is still the generated placeholder theme in that look.

D-1035 drew concept sheets for the first six models of the game (the Company Nurse, the Exhaust Cloud, the Wet Floor Sign, the Stray Umbrella, the Broken Turnstile and the
Bundy clock). Round 1 used the flat look. The owner then gave a reference picture (`.task-queue/designs/1035/ref/style-reference.jpg`, used for style only), and round 2
redrew the same six in that style. The sheets are hand-drawn vector sketches: they are not 3D renders and not a generator's output.

Round 2 also said what the style changes in the game, in its section "What this style changes in the game": a texture on every model, the client's outline and cel shading
off for these models, and new bodies. It said the page could not decide that, because it changes the art direction on record. On 2026-12-07 the owner decided: "Yes, this
style", and approved the sheets with the recommended options. This ADR records that decision, so every later art task follows one rule.

None of it has been drawn in the client. What follows about draw calls, memory and the switches is read from the documents and, where said, from the client's code; nothing
was measured.

## Decision
The game uses a **chibi, hand-painted** style (option B).

1. **Proportions.** Characters are super-deformed: the head is about half the height, on a tiny body with mitten hands. Things are round, thick and toy-like. This
   replaces ADR-003 point 3 (head about a third).
2. **Faces are paint, not geometry.** A face is painted flat on the texture: tall oval eyes with two highlights, round blush, a small mouth. No modelled eyeballs or
   eyelids; mood comes from lids and brows. This holds for every model that has a face. On the modular player the face is a swappable cell of the character's shared
   image (point 6).
3. **A hand-painted diffuse texture on every model.** Soft gradients, a painted highlight, darker hems, stitches and small details are painted, not modelled. The base
   colour texture only: no normal, emission, occlusion or metallic-roughness map (a character part with one cannot join its character's surface, THEMES §1.9). This
   replaces ADR-003 point 5 (flat colour).
4. **Unlit, or softly shaded. No cel steps and no outline.** The shading is in the paint. The client's three cel steps and its dark outline are off for the game's
   theme, and they are turned off by the theme, with no client code:
   - **Cel steps off:** the models are exported with unlit materials (glTF `KHR_materials_unlit`). THEMES §1.6 says the client leaves unshaded materials alone, so they
     draw without the toon ramp. Where a softly lit look is wanted instead of an unlit one, the theme provides its own `mat.toon` (THEMES §1.6, last point: a theme
     restyles the look with its own `mat.toon`, `mat.outline` or `scene.environment`).
   - **Outline off:** by the theme's own `mat.outline` (THEMES §1.6), or per whole model with `"outline": false` (THEMES §2). §2 allows that field on whole models
     only (monsters, NPCs, job models, props), so the modular player, which is merged from parts, gets no outline through the theme's `mat.outline`.
   - An unlit model ignores the scene's light and takes no shadow. That is accepted for this look; it matters if a map is ever lit differently.
   - What the outline did was lift a character off the ground at phone size. Slightly darker painted edges and the shadow under the character have to do that now.
     ADR-003 point 7 still applies: every model is checked at the default zoom on a phone-sized view before it is accepted.
5. **Palette.** One pastel, warm palette family for the theme. The darkest colour is a plum, not black; the lightest a cream, not white. The sheets propose twelve
   colours (cream `#fffaf0`, skin `#ffe1c6`, blush `#ff8fa0`, mint `#8fe3bf`, coral `#ff7f8c`, sun `#f7bb30`, water `#5fb9ea`, soot `#7d7990`, steel `#aab4c6`, navy
   `#3d5288`, alert `#e23c3c`, plum `#4a3a5c`); they are the starting point for the theme's palette file, not content. Skin, hair and the job's cloth colour stay colour
   parameters (ARCHITECTURE §7.5.1). ADR-003's job colours were the template's three jobs'; the game's thirteen jobs take theirs from this family (the nurse's is mint).
6. **The modular player stays** (ARCHITECTURE §7.5.1). A player is still a body, a face, a hairstyle, the job's pieces and worn gear, merged into one mesh. All of
   them are rebuilt in this style:
   - **Body:** one new super-deformed body per gender on the shared `humanoid` rig, with the same bone names. Skin and cloth are painted white or grey in the image and
     take the skin tone and the job's colour by vertex colour (THEMES §1.7).
   - **Face:** a part, as today, that shows one painted cell of the shared image. Choosing a face chooses the cell.
   - **Hair:** a piece attached to `head`, painted grey so the hair colour tints it.
   - **Job look and gear:** worn pieces (`look.pieces`, equipment, outfits) on the same image.
   - **One image:** every character part uses one image of at most 1,024 × 1,024 with the same material settings, unlit or not alike, so a character stays one draw
     call (THEMES §1.9). A part on an image of its own costs one more draw call for every character that wears it.
   - A generated whole character (one fused mesh with its own texture layout) is a **reference** to rebuild from. It is never dropped in as the player: it cannot keep
     a chosen face, skin or hair.
   - **Amendment 1 (T-1103, the owner on 2026-12-26 after the T-1098 pilot: "pilot reco ok", then "go 1103"):** the **base bodies are generated**. One body per
     gender is made by image to 3D from a base concept (bald, faceless, minimal base clothing), rigged by the service and bound to the `humanoid` rig with its
     paint roles, so it still takes the skin tone and the job's colour and still keeps a chosen face and hair: it is not a whole character, so the line above
     stands. **Garments are made by hand, or painted** onto the body's cloth (an outfit's colours), never generated as over-layer shells. Hairstyles may be
     generated as rigid pieces on `head`. Faces stay parts showing a painted cell. THEMES §7 "Generated base bodies" has the route.
7. **Generators** (image-to-3D or text-to-3D services) may be used for **monsters, props, weapons and NPCs**, whose output is one whole model. Their faces and small
   painted detail are cleaned up by hand. For player parts they give a reference only (point 6), except the base bodies and hairstyles (point 6, amendment 1).
8. **Nothing readable on a model.** No words, letters, numbers, logos, real brands or protected emblems on any model or texture (ADR-005 point 4: original names
   only, no real brand, company, product or agency). The sheets follow it: the nurse has no red cross, the floor sign no warning words and no pictogram of a person,
   the clock's dial no numerals and no maker's name. Only the style of the reference picture is used, never its characters, costumes or names.

### Pointer: bosses
On the same day the owner decided that bosses may be people as archetypes, never real persons; ordinary monsters stay things and pests. T-1018 details it and amends
ADR-005's naming rule. This ADR designs no boss; a boss that is a person follows points 1 to 8 like any character.

## Consequences
- **Textures enter the budget.** The shipped placeholder theme has no texture at all (`ThemePackTests` pins that for `default`). In the game's theme every model
  carries an image: memory, download size and painting time, not a code change. The contract already allows it: one material a model, each texture at most
  1,024 × 1,024 (THEMES §1.1, ARCHITECTURE §9).
- **New bodies, head pieces and re-checked clips.** The sheets give the placeholder body as 2.05 units tall with a head a third of it, and propose about 1.75 (2.0 with a
  cap). Bone names stay, so the `humanoid` animation library still binds, but its clips were made for the taller body and are checked again; those that move the hips
  (die, sit) probably need new timing. Every hairstyle and cap is placed from the old head and is made again.
- **A new theme pack for the game**, a theme folder of its own with its own size budget. The `default` placeholder theme and its 3 MB test budget are unchanged, and
  the client still falls back to `default` for every key the game's theme lacks (THEMES, introduction).
- **One more draw call per textured prop on an untextured map.** The office floor is 3 draw calls because all its pieces are one vertex-coloured mesh without a
  texture (ARCHITECTURE §9, "Office floor"). A textured prop such as the clock cannot join that mesh, so it is a prop of its own and costs one more draw call there,
  unless the map is made again with a texture.
- **Hand clean-up of generated models.** Faces are the part a generator handles worst, so every route ends with painting the face by hand; stitches and small detail
  are repainted and light baked in from one side is removed.
- **Vertex colours on unlit whole models.** Read from the client's code, not run: `ToonLook` leaves an unshaded material as it is, and it is `ToonLook` that makes a
  whole model's vertex colours count. So an unlit monster, NPC or prop should carry its colour in its texture. The merge of a character's parts turns vertex colours
  on itself, so skin tone, hair colour and job colour still apply to unlit character parts. T-1036 confirms both in the client.
- **The outline on unlit models is to be confirmed.** THEMES §1.6 says unshaded materials draw without the outline; the code read for this ADR puts the outline on a
  model by distance and by its manifest entry, whatever its material. So point 4 does not rely on unlit materials for the outline: it names `mat.outline` and
  `"outline": false`. T-1036 checks which it is, and whether an outline material that draws nothing still costs its draw call.
- `docs/THEMES.md` §1.12 states the model contract for a theme in this look, and ARCHITECTURE §9 lists the targets below.

## Budgets: targets, to be measured on a reference phone in T-1036
These are the proposals of the concept sheets. They are **targets, not requirements**, until T-1036 measures them on a reference phone (ARCHITECTURE §9: a 2020-era
mid-range Android phone and an iPhone 11). The hard limits beside them are requirements today and are checked by `validate --theme <theme>`.

| Model | Triangles: target | Triangles: hard limit | Texture: target | Texture: hard limit |
|-------|-------------------|-----------------------|-----------------|---------------------|
| Player, dressed (body, face, hair, job pieces, gear) | 4,500 near, 1,800 far | 5,000 near, 2,000 far (THEMES §1.2, §1.7) | A share of **one** character image of 1,024 × 1,024 for all character parts: about 256 × 256 for a job's pieces, a 128 × 128 cell a face, 128 × 256 a hairstyle | One image, at most 1,024 × 1,024 (THEMES §1.9, ARCHITECTURE §9) |
| Weapon or other worn piece | 500 (the nurse's thermometer) | 1,000 (THEMES §1.8, ARCHITECTURE §8) | On the character image | As above |
| Monster with one level of detail | 800 to 1,800 by shape (sign 800, umbrella 1,200, cloud 1,600, turnstile 1,800) | 2,000 without a far mesh (THEMES §1.2) | 256 × 256; 512 × 512 where a face blurs close up | 1,024 × 1,024, one material (THEMES §1.1) |
| Static prop | 500 (the clock) | 2,000 (ARCHITECTURE §8) | 128 × 128; 256 × 256 where it is unreadable close up | 1,024 × 1,024, one material (THEMES §1.1) |

- For scale, from the sheets: a 256 × 256 image is about 0.26 MB uncompressed and a 1,024 × 1,024 one 4 MB. Textures are imported VRAM-compressed (ARCHITECTURE §8), so
  what a phone holds is to be measured, not read from these figures.
- The scene limits do not move: 100 draw calls, 150k visible triangles, 1 GB of app memory, a 200 MB first install (ARCHITECTURE §9).
- **The squeeze:** thirteen jobs' pieces, the faces, the hairstyles and the gear share one 1,024 × 1,024 image. That is tight for this much painted detail. A second
  image buys detail at one more draw call a character, and 40 characters on screen against 100 draw calls leave little room for it. T-1036 measures before anyone
  decides for a second image.

## Status of the placeholder theme
Unchanged, and still valid for development. `themes/default` stays the generated, untextured, vertex-coloured pack in ADR-003's look, with its cel steps, its outline
and its 3 MB test budget; tests, scripted client runs and screenshots keep using it. The game's content keeps drawing through it until the game's theme has a model for
a key. `main` (the neutral template) is not affected by this ADR.

## Not decided
| Open | Waits for |
|------|-----------|
| Who paints the clean-up (faces, stitches, removing baked light) | The owner. The sheets recommend a trial of the whole route on one monster (the Exhaust Cloud) before the rest |
| The exact generator settings: prompt length, whether a negative prompt is honoured, one or several views for image-to-3D, how a triangle target is set, texture and rigging options | T-1036, from the generator's own documentation. Nothing about its interface is assumed here |
| The total size budget of the game's theme pack | T-1036's measurement. Until then only the 200 MB install limit of ARCHITECTURE §9 binds it |
| Unlit, or softly lit by a theme `mat.toon` of its own, as the default | Unlit is the recommendation of the sheets; the phone check of T-1036 settles it |
| One character image or two | The measurement above |
