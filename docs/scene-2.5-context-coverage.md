# Studio 2.5 context coverage and semantic audit

The baseline is Studio commit `9b8ecc24fb6ac80d57f498d9b67beb7632b31c73`. The
matrix exercises the text produced by `SceneComposer.Build` with zero, one,
two and three active participants. It compares a selected option with a
control where only that selection is empty. A case counts as emitted when
the corresponding component in the actual prompt contains new text. The
baseline inventory follows the same single-selection method against the
pre-change compositor, whose scene instructions were partly combined.

## Context coverage

The columns count emitted options in order of 0 / 1 / 2 / 3 participants.
The camera and lighting cases that require a pool use an eligible setting.
The seated editorial camera uses a seated target, and coastal options use
a beach. Separate tests exercise these options outside their domains.

| Dimension | Options | Before | After |
| --- | ---: | ---: | ---: |
| Background | 92 | 7 / 7 / 7 / 7 | 92 / 92 / 92 / 92 |
| Format | 7 | 5 / 7 / 7 / 7 | 6 / 7 / 7 / 7 |
| Camera | 14 | 3 / 4 / 4 / 4 | 3 / 14 / 14 / 14 |
| Focus | 4 | 2 / 4 / 4 / 4 | 2 / 4 / 4 / 4 |
| Palette | 12 | 6 / 6 / 6 / 6 | 12 / 12 / 12 / 12 |
| Style | 6 | 5 / 5 / 5 / 5 | 6 / 6 / 6 / 6 |
| Lighting | 12 | 5 / 5 / 5 / 5 | 11 / 11 / 11 / 11 |
| Coastal weather | 8 | 7 / 7 / 7 / 7 | 7 / 7 / 7 / 7 |
| Beach props | 10 | 10 / 10 / 10 / 10 | 10 / 10 / 10 / 10 |
| Scene accent | 29 | 29 / 29 / 29 / 29 | 29 / 29 / 29 / 29 |
| **Total** | **194** | **331** | **754** |

The 776 after cases include 754 emitted, eight neutral lighting or weather
cases, and 14 diagnosed as inapplicable. The 14 consist of 11 subject-based
cameras, mascot format, face focus and outfit focus in empty scenes. The
baseline recorded eight neutral cases and 437 other diagnosed selections.

Coastal controls reach 13 compatible settings, including the original
beach and all 12 expansion beaches, up from one. The 368-background
dependency replay selects a breeze, two props and golden light in every
background and cardinality. It verifies the wording in the prompt, checks
for duplicate light instructions and checks the reason where a control is
out of domain. Broad lighting applies in 89 settings with zero participants
and all 92 with participants. An empty transparent, solid white or flat
tinted backdrop has no subject to light. Pool framing and pool reflections
require a swimming-pool setting, with four compatible backgrounds.

## Semantic independence

The `Scene` block has components for format, background, lighting, coastal
weather, props, focus, camera, style and palette. Physical objects and
materials belong to the background. Its authored light or coastal
conditions provide a default in the corresponding component. Choosing
lighting or weather explicitly replaces that default. Backgrounds retain
identifying details such as burgundy velvet curtains, volcanic sand, a
mosaic pool or the harbor promenade. The palette sets tonal relationships
and color grading. Style describes the rendering treatment. Focus sets
visual emphasis. Camera describes angle, distance and crop.

Each participant has separate appearance, pose, expression, gaze and mood
instructions. Actions and directional interactions retain their own
blocks and existing shared rules. A pose can request physical contact
through an explicit background rule. For example, a selected pier pose
uses its railing contact at the pier. Elsewhere the body posture still
applies and the preview explains the inactive contact. The seated
editorial camera requires seated poses for all targeted participants.
Mascot framing declares edge placement when it targets a corresponding
mascot pose. A close crop on the same mascot target is diagnosed because
the format requires head-to-toe visibility. A portrait of a different
target can coexist. There is also an explicit eye-closure rule for gaze,
expression and sleeping poses.

The audit compares allowed and actual component changes. It covers every
scene option in the context matrix, all 104 legacy prefab poses in 2.5
composition, all idle and mascot pose options, all expression, gaze and
mood options, and focused mutations for appearance, actions, directional
interactions, declared dependencies, and incompatible combinations. The
standalone mutation replay ran 239 checks. The context suite also passed
14 target and pool checks and the 22 existing focused Core checks.

## Offline validation and evidence

```powershell
dotnet build CatgirlsStudio.slnx -c Release
dotnet run --project tools/CatalogCheck -c Release --no-build -- --context-evidence publish/context-coverage/after.json --scene-evidence publish/context-coverage/scene-evidence
dotnet publish src/CatgirlsStudio.App -c Release --no-build --self-contained false -o publish/context-coverage/desktop
```

Run the published app with `--fake --selftest <report-file>` and fresh
experimental `--data` and `--out` paths. The smoke test selects the volcanic
beach, golden illumination and rose-noir palette in the actual UI. It
checks that all three reach the two-participant preview and the immutable
prompt saved by simulated generation. Provider image behavior and visual
quality are outside the offline run. The desktop self-test passed 15
Studio 2.5 checks and all 16 expansion 2.0 checks. The scope of these constraints is
the set of declared composition and applicability rules. The Studio
continues to report full scene satisfiability as unknown.

The local evidence folder `publish/context-coverage/` contains `before.json`,
`after.json`, the build and test logs, the WPF smoke report, and
`SHA256SUMS.txt`. The JSON files include original option text, emitted
prompt lines and diagnostic reasons. The after report includes the
one-selection semantic probes and records which components changed.

Both revisions produced identical legacy prompts for 104 presets in two
species modes, with aggregate SHA-256
`c9f76df93f1fa4b99267b67750f43aa85994493dfa846c92992ce03542fd918b`.
The legacy path still uses the 2.0 composer for compatible imports. The
presentation changes are local to Studio. The shared document contract,
catalog reference and original catalog files keep the same bytes.

| Catalog | SHA-256 |
| --- | --- |
| `catalog.json` | `1505bcba08774eb78c97be9f8f41ffd0530fca146d6132a0bea47c132640f38e` |
| `outfits.json` | `1f69509f9a00d2df3870ea3147382e308f6dabcfbc784516a2f37ab64df19ebd` |
| `prefabs.json` | `5dfaf8ddd373ec837a3b67fc1dbe265cebe70b13b456a19e4e3254414299538a` |
| `scene25.json` | `cca485cd47b7abf2669dc81a4108951e91675cdc87318d89e40a7e8498b336b5` |
