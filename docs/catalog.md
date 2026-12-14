# Catalog guide

The desktop app embeds its catalog sources at publish time. Run the catalog
checker and republish after editing them. The copies in `web/data` belong to
the legacy browser prototype.

| File | Contents |
| --- | --- |
| [data/catalog.json](../data/catalog.json) | Prompt blocks, character and scene variables, shared colors, and patterns |
| [data/catalogs/1.json](../data/catalogs/1.json) and [data/catalogs/2.json](../data/catalogs/2.json) | Byte-identical legacy workbench sources |
| [data/prefabs.json](../data/prefabs.json) | Pose cards, pose text, and optional presets |
| [data/outfits.json](../data/outfits.json) | Outfit modes, garment slots, piece properties, and outfit phrasing |

## Runtime catalog selection

The **Catálogo** selector switches the workbench between v1, v2, and v2.5. Studio
starts with v2.5 and restores its saved workbench state at launch. Selection and
lock changes made in a legacy catalog stay in the open session until the
selection is migrated back to v2.5. Favorites and gallery files use their normal
storage.

Studio migrates field and option IDs through the destination selection rules.
It keeps valid choices and custom text, resolves exclusive multi-select slots,
and uses the destination defaults for new fields or incompatible choices. A
lock follows a compatible selection. Removed choices and locks stay removed
on a return trip. Switching regenerates the prompt and clears the manual text
and quick-edit baseline. A failed load keeps the previous workbench.

During loading and migration, the current workbench stays editable and shows
which catalog is loading. Studio includes edits made before the switch
commits. Selecting another version supersedes the pending switch. Selecting
the active version cancels the switch, and closing the window cancels its
pending update. A previously started native load may finish in the background.

The v2.5 option uses the pinned CatgirlEngine 2.5.2 dataset and v4 weights.
Versions v1 and v2 use separate native workbench handles built from their
original JSON and the shared pose and outfit files. The handles contain the
source trees needed by native workbench rules. The selector disables v4
weights with an explanation on these versions. Returning to v2.5 restores the
user's weight preference. The NPC and scene shortcuts are disabled.

Queued image requests retain their source catalog for prompt adaptation and
record it in their sidecars. A late result is saved to the gallery, and the
new catalog keeps its current selection and quick-edit baseline.

## Prompt templates

The [prompt engine](../src/CatgirlsStudio.Core/PromptEngine.cs) starts at
`blocks.prompt` and expands the pose, blocks, outfit provider, and selected
options. Variables reached during expansion determine which fields appear in
the editor.

- `{{name}}` expands a block, provider value, or selected option.
- `{{var.field}}` reads an auxiliary field from the selected option. Each
  option of that variable needs the field.
- `{{list:a,b,c}}` drops empty entries and joins the rest. Keep each list item
  free of commas so the join stays readable.
- Multi-select options with the same `slot` replace one another. A theme can
  introduce a detail field and make matching outfit pieces available.
- Empty option text removes adjacent joiners where applicable, such as
  `with {neckwear}` when no neckwear is selected.

Keep option IDs stable because favorites and image metadata store them.
Use `pt` for interface labels and `en` for prompt phrases.

An optional `group` field on an option, such as `"group": "Natureza"`, puts it
under that heading in the drop-down. The batch window uses the same groups.
Groups appear in the order of their first option, and options without a group
come first without a heading. Lists of twelve or more options also get a search
box.

The **Corpo** fields (`height`, `build`, `proportions`) default to `notset` and
add nothing to the prompt until a value is chosen. Each value is a complete,
neutral sentence about stature or drawing proportions. Keep new values in the
same tone. The face fields `eyeShape` and `faceMark` work the same way.

### Species and cat-only text

The `species` variable chooses a cat-girl or a human woman. Its `traits` field
lists what the species has; the cat-girl has `cat`. Wrap text that only fits a
cat-girl in `[cat: …]`, and give an alternative after `|` when the sentence
needs one:

```text
both hands loosely clasped behind her back[cat:, tail curling to the side]
tucking a strand of hair behind [cat:one of her cat ears|her ear] with one hand
```

The `[cat: …]` part is kept for a cat-girl and replaced by the alternative, or
removed, for a human woman. A species typed by hand has no traits, so its text
can describe its own ears or tail. Use the markup for her ears, her tail, and
cat-like body parts such as paw-like hands. Clothing with cat motifs, such as
a cat-ear hood or a paw print, suits both species and needs no markup. The
checker builds every pose, option, and outfit piece as a human woman and
reports any tail or cat ears left in the prompt. Older saved selections, which
have no species, load as cat-girls.

### Identity fields

`"identity": true` marks a variable as part of who the character is: species,
face, hair, and body. An NPC keeps these fields from her saved look in every
image, and **Abrir no estúdio** locks them. Identity fields must be
single-choice. A new face or body field that should stay the same across an
NPC's images needs the flag.

The NPC window builds her reference portrait from the `idle` pose with the
`neutral` pose variation and the `neutral` expression, on a transparent
background. Keep those ids. `blocks.referenceLead` opens the request for a new
scene with the reference attached. It may use `[cat: …]` like any other text.

## Outfit pieces

The [outfit engine](../src/CatgirlsStudio.Core/OutfitEngine.cs) uses a mode to
decide which slots appear. Within each slot, a garment lists its selectable
properties and uses `{property}` in its English phrase.

- A piece inherits slot properties. It can override a `default`, limit options
  with `allow`, lock a choice with `fixed`, or remove a property with `null`.
- A default such as `"@accentColor"` follows the named catalog variable.
  Supported custom colors render as an English color name and the hex value.
- `covers` suppresses other garment slots. A nightgown can cover `bottom`,
  and the previous bottom becomes visible again when the nightgown is replaced.
  `legs` controls whether legwear is offered for the active silhouette.
- `theme` limits a piece to the matching style. `relaxed` selects the relaxed
  text for `{{outfitModesty}}`.
- `modestyProfile` optionally references an entry in `outfits.modesty`. Ready
  outfits and dresses use their active main garment's profile. Pieces mode
  scopes each profile to the garment that owns it. Covered pieces still take
  part in calculating coverage, then their text, properties and profiles are
  omitted. The legacy default or relaxed text applies when there is no
  eligible active profile. Quick edits carry an explicit profile with the
  changed garment.
- In Pieces mode, selecting no top uses the basic cotton bra if no bra is
  specified. An explicitly selected bra is preserved.
- `group` puts a piece under a heading in its slot list. Use `Montar por partes`
  for the composable pieces, or `Do dia a dia`, `Em casa e pijamas`,
  `Temas e ofícios`, `Escola`, or `Em casa`. Style pieces are grouped
  automatically.
- Composable pieces such as `buildblouse` or `buildskirt` combine reusable
  properties: `fit`, `fabric`, `sleeve`, `neckline`, `trim`, `skirtShape`,
  `dressShape`, `pantsCut`, `pantsLength`, and `skirtLength`. Use `allow` to
  limit a property to options that suit the piece, such as knit fabrics for a
  sweater.
- Write `a` before a property in piece text, as in `a {fit} {color} blouse`.
  The engine changes it to `an` when the substituted text starts with a vowel,
  such as "an oversized" or "an olive green". The checker reports any remaining
  `a` before a vowel in a built prompt.

To add a nightgown for **Peças → Parte de cima**, add an entry to
`slots.top.pieces` in `data/outfits.json`. The following existing entry shows the
shape. Choose a new `id` and adapt the label and wording for a new piece.

```json
{
  "id": "nightgownjersey",
  "pt": "Camisola de malha macia",
  "relaxed": true,
  "legs": true,
  "covers": ["bottom"],
  "en": "a loose {color} {pattern} jersey nightgown with short sleeves"
}
```

`id`, `pt`, and `en` are required. This example inherits `color` and `pattern`
from the top slot. To add an entire outfit that appears in **Pronta**, put the
entry in `slots.full.pieces` and use that slot's properties such as `{main}`
and `{accent}`.

After checking and republishing, launch with `--fake`, select the new item in
its mode, and check that its English wording and customizations appear in the
prompt. For a piece that uses `covers`, verify that the covered field disappears
and returns when you switch back.

## Pose presets

Add an entry to `prefabs` with a stable `id`, interface name and description,
a category from the catalog, English pose text, and any applicable defaults.
Use `"outfit": "<id>"` to select a ready outfit. Leave character defaults out
of a pose that should keep the current character intact.

Applying the preset in Studio switches to **Pronta** if the outfit is unlocked.
The outfit lock retains the current mode and garment selections across pose
changes and restarts. Scene and identity locks protect their own defaults.

## Cumulative Expansion 01 and 02 snapshot

Studio embeds the three files from [data](../data). Use those same UTF-8, LF
bytes for the Catgirls Calibrator handoff.

The Expansion 01 source ZIP has SHA-256
`b52324cf0633d1c82ef80c632d230ad36cb423ebf1800375c1efc7f944444f26`.
Its manifest identified 104 entries missing from Studio commit `793f99b`.
The cumulative snapshot adds 36 backgrounds, 16 idle poses, 16 expressions,
six gaze options, six vibes, 24 presets and their **Editorial e glamour**
category. The merge preserved existing records, defaults and relative order.
The result has 104 presets, 257 garments, 45 catalog variables and 23
garment properties.

| File | Cumulative SHA-256 |
| --- | --- |
| `catalog.json` | `1505bcba08774eb78c97be9f8f41ffd0530fca146d6132a0bea47c132640f38e` |
| `outfits.json` | `1f69509f9a00d2df3870ea3147382e308f6dabcfbc784516a2f37ab64df19ebd` |
| `prefabs.json` | `5dfaf8ddd373ec837a3b67fc1dbe265cebe70b13b456a19e4e3254414299538a` |

The only difference from the Expansion 02 package's historical cumulative
candidate is the later Studio house-style note retained in `catalog.json`.

### Expansion 02 integration history

The Studio base was commit
`472377504998365a8b514754806969d0d0e57953` with 44 presets. Applying the
Expansion 02 patch by ID added 36 presets, 52 garments, three scene variables
and six garment properties. That intermediate snapshot had 80 presets, 257 garments,
45 catalog variables and 23 garment properties.

| File | Base SHA-256 | Expansion 02 intermediate SHA-256 |
| --- | --- | --- |
| `catalog.json` | `06e26567f7c3d1a00b6b7784383b38071120ebf87cbd6fe50b56fc82f03fbddf` | `3e1181721c5236faf4867e7a345c8cfc37c4958f39ab405dcc08cb0f4221684d` |
| `outfits.json` | `2483fc6513aed7a2998b4be25e4d88f0b447eee634d298a8e378dace4c9154e2` | `1f69509f9a00d2df3870ea3147382e308f6dabcfbc784516a2f37ab64df19ebd` |
| `prefabs.json` | `be192ea98adfdead82378a1971fa7bc277434b50dab49bba855546fdfb72455b` | `c56eb6aed1eba929a57ee8e524bf879210c4afa548a5883603eda9d2f1a77c9e` |

The Studio handoff ZIP has SHA-256
`0c637db2d8b7cc519aad97c04111fa695d2a474dd074672026dda56d592c755d`.
Its unchanged `expansion.patch.json` has SHA-256
`5e41e9d831007a9857e954d79238938ac5ae2fe904355fcff84318a3c6821bb0`.
The catalog's current house-rule note differed from the patch guard. A
temporary base copy retained its adult, cute, cozy and non-sensual guidance
as a legacy note and restored the expected source line for the guarded
replacement. The outfit note applied directly. The packaged validator
checked the final data against this reconciled base and the original patch.

Beach templates reach **Iluminação da cena**, **Condições do litoral** and
**Objetos de praia**.
Pool templates reach lighting. Neutral lighting, neutral weather and an empty
prop list contribute no scene text. The beach prop picker replaces props in the
same exclusion slot. JSON import preserves distinct known prop IDs, including
multiple IDs from the same slot.

## Check changes

```powershell
dotnet run --project tools/CatalogCheck
```

The checker validates references, option and property combinations, formatted
prompt output, layering, custom color support, cat-only wording for a human
woman, and the identity fields and reference lead that NPCs use. The desktop
`--fake --selftest` also checks the Expansion 02 controls, persistence and
embedded catalog hashes. Use `-- --show` for a sample
prompt, `-- --colors` to inspect color names, or `-- --compare-web` to compare
with the frozen browser catalog.
