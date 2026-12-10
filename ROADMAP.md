# CatGirlStudio roadmap

This roadmap lists planned work by topic. Implementation order and milestones
are open. **Consistent NPCs** remain a key product goal.

## Planned responsibilities

### Runtime catalog switching

Implemented and validated in the local Windows x64 Release package.

- Let users move between the original v1, v2, and v2.5 workbench catalogs in one
  window. Start each launch with the existing v2.5 experience.
- Keep compatible selections and locks by ID. Fill new or incompatible
  selections with destination defaults, rerender the prompt, and commit the
  switch only after loading and migration succeed.
- Prepare the destination off the UI thread. Apply the latest requested
  version using the latest selections and locks from the editing session.
- Use native workbench rules for all three catalogs and enable v4 weights only
  on the compatible 2.5.2 graph. Keep the NPC and scene shortcuts disabled.
- Qualify all six forward and backward transitions and the existing workbench
  using offline Release builds. See the [tasks](TODO.md#runtime-catalog-switching).

### Studio checkpoint

- [x] Add an opt-in switch for general v4 graph weights on the workbench.
  Keep locks, the original unweighted rolls and explicit scene requests.
- [x] Offer local GPU generation through a hidden ComfyUI server alongside
  the existing cloud provider. Keep the two transports isolated in queues,
  retries and saved metadata. Verify native GPU execution and fake mode.
- [x] Qualify the combined desktop checkpoint in isolated state and output
  folders. Keep contextual research panels outside the shipped table.
  See [workbench weights](docs/weighted-scenes.md) and
  [local generation](docs/local-generation.md).

### Provider startup and responsive workbench

Implemented and validated offline in the expansion 2.5 worktree.

- Use the selected real provider after the user submits a request. Keep both
  transports available in simulation and show OpenAI estimates before submission.
- Establish a provider and model selection point for prompt adapters. Preserve
  the generated, manual, and existing local conditioning text.
- Keep image generation inside the viewport during divider drags, resizing, and
  restart with saved widths. Collapse the prompt from its header into a
  clickable side rail. Preserve editor state, restore the previous width
  and let the user resize the text area from its corner.
- Verify the workbench across the target display sizes and publish an isolated
  Windows x64 build. See the [checkpoint tasks](TODO.md).

### Automatic upscaling and gallery workflow

Implemented and validated offline in the expansion 2.5 worktree.

- Add automatic Real-ESRGAN upscaling to individual requests and batches.
  Keep the originals and manual controls available.
- Keep the workbench interactive during field and pose rolls. Pause the NPC
  and scene toolbar shortcuts during this checkpoint.
- Let Studio remember an output folder and use the default when it is
  unavailable. Preserve the destination of a submitted batch.
- Organize each new image and upscale alongside its manifest and thumbnail
  directories while retaining access to existing sidecars and asset links.
  See the [checkpoint tasks](TODO.md#automatic-upscaling-and-gallery-workflow).

### Local seed and model folders

- Give the local provider a numeric seed, a dice button and a persistent lock
  in the quality cell. Record the effective seed per image and make it
  reusable from the gallery.
- Store new images by model under the effective output root. Keep each
  upscale linked to its original across both current and earlier layouts.
  See the [tasks](TODO.md#local-seed-and-model-folders).

### Local prompt adapters

- Adapt automatic prompts to each local checkpoint family: tags for Pony,
  Illustrious and NoobAI, prose for SDXL, SD 1.5 and Realistic Vision. Keep
  every choice, move negations to the negative prompt and never let a ratio
  reach ComfyUI as a weight. See [local generation](docs/local-generation.md#prompt-adapters).
- Tune per-option tags in `data/prompt-tags.json` against real generations.
- Evaluate Bria FIBO, which takes a structured JSON prompt, once it is
  installed. See the [tasks](TODO.md#local-prompt-adapters).

### Desktop interface follow-ups

Planned from the 2026-12-02 interface review. The local branch
`fix/ui-ux-prints` (`8d29f39`) holds an earlier version for the views that
expansion 2.5 replaced. Use it as a reference, not as a patch.

- Agree in number for a single failed batch job, and say what a retry does
  while other jobs are still generating.
- Let the quick edit and batch prompt text grow to be read whole.
- Explain an upscale failure beside **Ampliar**, with the tool output on
  request. See the [tasks](TODO.md#desktop-interface-follow-ups).

This is the intended division of responsibilities for CatGirlStudio.

```text
CatGirlStudio
├── Character
│   ├── Identity
│   ├── Anatomy
│   ├── Species
│   └── Personality
├── Composition
│   ├── OutfitEngine
│   ├── Appearance
│   ├── Pose
│   └── Scenario
├── Generation
│   ├── PromptBuilder
│   ├── BatchProcessor
│   └── ImageProcessor
└── Assets
    ├── NPC Variants
    ├── Expressions
    └── 2D Transformations
```

- **Character** owns the reusable character definition, including its identity,
  anatomy, species, and personality. Shared interfaces expose the
  capabilities of humans and cat-girls.
- **Composition** defines how a character appears in one image. It selects
  clothing through the OutfitEngine and combines presentation choices, pose,
  and scenario with the saved character definition.
- **Generation** builds the editable prompt from the character and composition,
  runs image jobs, and processes the results. The ImageProcessor performs
  pixel operations such as crop and rotation.
- **Assets** organizes the outputs, including NPC variants, expression sets,
  and transformed copies. Each variant keeps a link to its character, and a
  transformed copy keeps a link to its source image.

## Current baseline

- A WPF desktop app with a cat-girl prompt template, pose and character
  controls, a modular OutfitEngine, and editable English prompts.
- Prompt copying, OpenAI image generation and edits, local history with JSON
  sidecars, and favorites. One generation request can return several images
  from the same prompt.
- Image batches. A batch varies the expression, pose, background, or ready
  outfit, or repeats one setup. Its jobs create new images or edit the chosen
  image. The batch window previews each variant and the estimated total cost,
  shows each job's status, keeps completed images when another job fails, and
  retries failed jobs one at a time.
- A composable wardrobe. Build-by-parts blouses, sweaters, t-shirts, shirts,
  skirts, trousers, dresses, cardigans, and jackets combine reusable fit,
  fabric, sleeve, neckline, trim, shape, and length properties. The
  OutfitEngine checks compatibility, and themed ready outfits are included.
- A build-by-parts hair editor with cuts, lengths, textures, bangs, and
  finishing details, plus ready-made looks as shortcuts.
- About thirty grouped background scenes: plain, home, city, nature, and
  school.
- Height, build, and drawing-proportion fields. Favorites, image metadata,
  and batch variants keep them.
- Grouped, searchable lists for long catalogs.
- Cat-girl and human species. Catalog text marks cat-only details, such as
  ears, a tail, and cat-like body language, so a human woman's prompt leaves
  them out. Older saved selections load as cat-girls.
- Reusable NPCs with a name, role, personality, and identity: species, face,
  hair, and body. An NPC's set starts from a neutral reference portrait.
  Expressions and outfits are targeted edits of the portrait. New scenes
  attach it as the character reference. Each image is reviewed side by side
  with the reference. It is approved or flagged for drift in the face,
  silhouette, or proportions. For edits on a transparent background, an
  outline comparison suggests drift. An accepted set is copied to a folder for
  the NPC, and every image's sidecar names its NPC.
- Transparent PNG and wallpaper workflows, plus optional Real-ESRGAN upscaling.
- A catalog checker and a simulated desktop smoke test.

## Masculine characters

Support masculine characters through the shared character interfaces, with
applicable hair, wardrobe, body, and prompt options. Reuse the composable
wardrobe pieces where they fit, and keep the existing feminine options intact.

## Frozen: NPCs and scenes

NPCs and Cenas 2.5 are frozen for now. Their toolbar buttons stay visible and
disabled, and their code and tests remain. The following work waits until the
freeze is lifted.

- NPC consistency with live images, in the next section.
- Show the whole cost of an NPC set beside **Gerar** rather than inside it,
  as on `fix/ui-ux-prints`.
- Check the 2.5.2 scene composition against fresh provider images, including
  the C07 and C10 regressions and the morphology pairs. See the
  [offline checks](docs/scene-2.5.2.md#offline-checks-and-evidence).

## NPC consistency with live images

The NPC workflow is in place and tested with simulated images. Next, generate
real sets and compare targeted edits with new scenes that use the reference.
Use the results to tune the reference prompt and the outline thresholds.

**Done when** several real NPC sets are recognizable as the same character with
the same facial features and body proportions, and the review records which
method drifted less.

## 2D transformations

Add a post-processing step for generated assets. Candidate first operations
are flip, rotation, scale, and crop. Save transformed copies beside the source
and preserve transparency and the connection to the original image.

## Release and library work

Extend release qualification with a desktop smoke test and improve image API
diagnostics. Review project licensing separately from the Windows preview.
Group gallery images by character and batch as those features become available.

## History

The [browser prototype](web) preceded the desktop app. It and its tablet and
phone layouts are kept as history and will not be developed further. The
2026-12-02 review also changed them on `fix/ui-ux-prints`.
