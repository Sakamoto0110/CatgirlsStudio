# Catgirl Studio tasks

## Runtime catalog switching

Parent [roadmap item](ROADMAP.md#runtime-catalog-switching).

- [x] Embed the two verified legacy sources and retain the current 2.5 package
  as the default. Use a native workbench handle per catalog and bind v4 weights
  to the pinned 2.5.2 graph.
- [x] Add a workbench selector, migrate the selection and locks by ID, rebuild
  the controls and prompt, and keep the previous session on load failure.
- [x] Invalidate previous-catalog rolls and keep pending image requests bound
  to their original prompt engine.
- [x] Load the native catalog and prepare the migration in the background.
  Exercise superseded loads, cancellation, edits during migration, and closure
  with work still pending.
- [x] Validate all six transitions, round trips, restrictions, weight
  compatibility, rollback, and the offline Windows x64 Release workbench.
  The packaged executable passed the catalog, layout, workflow, and checkpoint
  reports in simulation. CatalogCheck reported zero problems.

## Provider startup and responsive workbench

Parent [roadmap item](ROADMAP.md#provider-startup-and-responsive-workbench).

- [x] Resolve PowerShell 7 for local startup without a shell-specific PATH
  and verify the published desktop app with the Microsoft Store installation.

- [x] Move the prompt collapse control into its header and restore the editor
  from a slim clickable rail. Verify width, selection and saved state.

- [x] Use the selected provider in normal startup. Add `--simulate` and keep
  the `--fake` alias. Show configuration for missing OpenAI credentials and
  estimates for OpenAI requests. Keep local jobs at zero cost in metadata.
- [x] Define the prompt adapter contract, garment-scoped attributes, and
  provider and model selection. Route the existing prose and local
  conditioning through the contract.
- [x] Limit each divider to its adjacent cards. Fit saved widths to the
  current viewport and retain double-click restoration.
- [x] Adjust workbench density to available space and DPI. Preserve prompt
  text, quick edits, and selection when the prompt card is closed and reopened.
  Add a corner grip for resizing the prompt text box vertically.
- [x] Verify the Windows x64 Release publication, provider isolation, prompt
  parity, divider bounds, and layout at the five target resolutions. Render
  the 1920×1080 and 1280×720 layouts at 150% and 125% DPI, respectively.

## Automatic upscaling and gallery workflow

Parent [roadmap item](ROADMAP.md#automatic-upscaling-and-gallery-workflow).

- [x] Persist scale, TTA and automatic upscaling independently. Apply the
  captured settings to all images from a submitted request or batch.
- [x] Keep the workbench usable during toolbar rolls and discard stale
  results. Keep the NPCs and Cenas 2.5 toolbar shortcuts visible and disabled.
- [x] Add a persistent output folder preference, default restoration and
  fallback feedback. Preserve explicit test paths and in-flight destinations.
- [x] Store new PNGs, manifests and thumbnails in the documented layout.
  Keep legacy sidecars readable and originals linked to their upscales.
- [x] Verify settings, failure recovery, workbench interaction and gallery
  compatibility offline. Publish an isolated Windows x64 Release build.

## Local seed and model folders

Parent [roadmap item](ROADMAP.md#local-seed-and-model-folders).

- [x] Replace the quality cell for the local provider with a numeric seed,
  a dice button and a persistent lock. Keep the OpenAI quality control.
- [x] Record the effective local seed per image, including edits and batches,
  and make it reusable from the gallery.
- [x] Store new originals and upscales in their model folders. Read the
  existing layouts in place and retain asset links and shell actions.
- [x] Verify seed and gallery workflows with simulated providers and render
  the compact controls offscreen. Publish an isolated Windows x64 Release build.

## Local prompt adapters

Parent [roadmap item](ROADMAP.md#local-prompt-adapters).

- [x] Expose the prompt fields from the prompt engine, with the parts of each
  block and the chosen options.
- [x] Add tag and prose adapters for the six local families, configured
  outside the catalog in `data/prompt-tags.json`.
- [x] Pack each field group into CLIP windows at phrase boundaries and join
  them with `ConditioningConcat`. Record the windows and field traces in the
  sidecar.
- [x] Verify word coverage, escapes and window sizes offline on a fixture and
  60 rolled selections. Count the windows with the real CLIP tokenizer.
- [ ] Generate the same selection and seed with each local checkpoint and
  compare the results.
- [ ] Map options to Danbooru tags where their prose reads poorly as tags.
- [ ] Install Bria FIBO and write a JSON adapter for it.

## Desktop interface follow-ups

Parent [roadmap item](ROADMAP.md#desktop-interface-follow-ups).

- [ ] Write "1 falhou" for a single failed job in the batch summary.
- [ ] While jobs are generating, label the retry as returning the failed jobs
  to the end of the queue, show its cost beside it, and keep it secondary.
- [ ] Add an enlarge and reduce control to the quick edit and batch prompt text.
- [ ] Show an upscale failure beside **Ampliar** with a short explanation and
  the tool output on request. Clear it when another image is selected.
