# Local GPU generation

Launch the Windows x64 Studio and select **GPU local** under **Provedor**.
Pick the checkpoint under **Modelo**. Studio saves the provider choice.
The first request starts ComfyUI in the background. No browser is needed.
The normal launch uses the chosen provider when you submit a request.
Use `--simulate` (or its alias `--fake`) to simulate both providers.

## Seed

Enter a whole number from 0 through 18446744073709551615 or use the dice to
fill the seed field. Hover over the field to read its full value. Lock the
seed to use the displayed number for every image in a generation, edit, or
batch. With the lock open, Studio draws a seed per image. Studio remembers
the last valid number and the lock setting. Select a local gallery image
with a recorded seed and choose **Usar seed** to copy and lock its value.

## Runtime

Studio reads `D:\LLMs\configurations\models_manifest.json` and checks for
the checkpoint files and any external VAE. The validated profiles are SD 1.5,
SDXL Base 1.0, Pony V6 XL, Illustrious XL 0.1, NoobAI XL 1.1 and Realistic
Vision 6.0. Keep the installed PowerShell 7 launcher and Python environment
in place. Studio reuses a CUDA server at `127.0.0.1:8188` or runs
`D:\LLMs\runtimes\start_comfyui.ps1` hidden. Only a process tree started
by Studio is stopped on exit. A local failure never triggers a cloud request.
Check `D:\LLMs\logs` for startup or out-of-memory errors.

For a cold start, Studio checks the standard PowerShell 7 installation
under Program Files, the Microsoft Store execution aliases and absolute
directories on PATH. This also works when a desktop shortcut inherits a
PATH without WindowsApps. The launcher requires PowerShell 7. If Studio
cannot find it, enable the PowerShell 7 app execution alias in Windows
or install PowerShell 7 in its standard location.

Local jobs run serially. Use opaque backgrounds and at most one PNG input.
Editing uses image-to-image diffusion with denoise 0.72. Results can retain
old details or change identity. A single reference is not an identity lock.
The model profile sets the sampling pixel budget. Studio preserves aspect
ratio to the nearest latent grid and uses Lanczos to deliver the selected
output size. Resizing does not add native detail.

The gallery sidecar records the effective sampler seed in `seed` and
`localGeneration.seed`, alongside transport, original prompt, actual
conditioning, sampling dimensions, resize method and model settings.
`positiveChunks` holds the encoded windows and `prompt` records what each
field became.
The manifest digest identifies the declared checkpoint. For local jobs, the
sidecar's `costUsd` field is zero.
ComfyUI can retain history and temporary previews. After successful edits,
Studio removes its own matching upload in the configured input folder.
Interrupted requests may leave input files behind.

## Prompt adapters

Each checkpoint family has its own adapter, configured in
`data/prompt-tags.json`. Pony, Illustrious and NoobAI receive tags led by
their quality and subject tags. SDXL, SD 1.5 and Realistic Vision receive
prose. Generated, referenced and edited images are adapted field by field
from the prompt engine (`PromptEngine.Fields`), not from the joined text.

The adapters keep every choice:

- A negated phrase ("not sensual") moves to the negative prompt.
- The pixel size and a ratio such as "(16:9)" are removed. ComfyUI reads
  "(16:9)" as weight 9 on "16", which turned images into noise.
- Other parentheses are escaped. Tag families write an aside such as
  "(tareme)" as a tag of its own.
- "The camera" becomes the viewer, so CLIP does not draw a camera.
- Only the cloud-only instructions ("Create a completely new… image") are
  dropped, and the sidecar lists them.

Each group of fields (subject, setting, action, rendering) is packed into
windows of at most 75 CLIP tokens at phrase boundaries. Studio encodes each
window and joins them in order with `ConditioningConcat`. The first window
carries the quality and subject tags, since SDXL's pooled embedding comes
from it. Scenes arrive as composed text and are packed paragraph by
paragraph, with pair tags for two participants.

Hand edits keep the user's text and weights. Only a parenthesized pair that
is not a weight from 0 to 2 is escaped.

The tags live outside the catalog, so tuning a model never changes
`catalogRef`. To give an option its own tags, add it under `options` in
`prompt-tags.json`.

## Verification

Use fresh, separate state and output paths. To exercise the WPF controls
without showing a window or using the network, pass
`--simulate --checkpoint-report report.json --data state --out images`.
For a real NoobAI generation and single-image edit replace `--simulate` with
`--local-smoke`. The test uses a cloud spy and fails on a cloud call.
The JSON report includes weight checks and generation results. A PNG next
to it shows the controls when the local models are available.

`--simulate --workflow-report report.json --data state --out images`
checks the adapters on a fixture and on 60 rolled selections in every
family. It writes `prompt-adapters.json` with each family's windows and
`prompt-adapter-windows.txt`, one window per line, for a count with the
CLIP tokenizer in `ComfyUI\comfy\sd1_tokenizer`.
