# CatgirlsStudio

CatgirlsStudio is a Windows character studio and image creation pipeline. It
focuses first on original adult feminine characters, including human waifus
and cat-girls. Its OutfitEngine builds outfits from garments, layers, and
piece-specific options.

Start with a pose, customize the character and outfit, then review and
edit the English prompt. Copy it into another tool or generate and edit
images with the OpenAI Images API.

The desktop catalog starts from a cat-girl template, and a character can also
be a human woman. Reusable NPC identities keep one character across a set of
expressions, outfits, and scenes with the same face, body, and personality.

The desktop interface is in Brazilian Portuguese. Prompt building, favorites,
and the image library are local. Only live OpenAI requests send the prompt and
any selected source image to OpenAI.

[Product direction](PRODUCT.md) · [Roadmap](ROADMAP.md) · [Catalog guide](docs/catalog.md)

## Build and run

Published Windows x64 packages are available on [GitHub Releases](https://github.com/Sakamoto0110/CatgirlsStudio/releases).
Extract a ZIP and run `CatgirlsStudio.exe`. Each ZIP has a matching SHA-256 file.

- `CatgirlsStudio-win-x64-complete.zip` includes the .NET Desktop Runtime and
  Real-ESRGAN for 2×, 3×, and 4× upscaling. Extract the entire ZIP.
- `CatgirlsStudio-win-x64-self-contained.zip` includes the .NET Desktop Runtime.
- `CatgirlsStudio-win-x64.zip` is smaller and uses the installed .NET 10 Desktop Runtime.

Build on Windows with the .NET 10 SDK. The build uses CatgirlEngine
0.2.0.0 (ABI 1) and catalog 2.5.2 from the workspace's `SDKs/CatgirlEngine`
directory. Up to 0.1.0.5 the Engine was published as CatgirlGraphEngine. For a
different installation, pass
`-p:CatgirlEngineSdkRoot=<directory containing 0.2.0.0 and catalogs>`.
Both variants embed the native DLL, catalog data, and app icon.

The scene editor supports opt-in [weighted selection](docs/weighted-scenes.md)
with an author-provided request, temperature and seed.

```powershell
dotnet publish src/CatgirlsStudio.App -c Release
.\publish\CatgirlsStudio.exe
```

To build the self-contained variant locally:

```powershell
dotnet publish src/CatgirlsStudio.App -c Release --self-contained true -o publish/self-contained
```

Close any running instance from the publish folder before rebuilding it. To try
the app with simulated responses, run:

```powershell
.\publish\CatgirlsStudio.exe --simulate
```

This build uses OpenAI for image generation. Set the user environment variable
`OpenAI_CatGirl_API` to enable OpenAI generation. Keep the key out of the
repository, prompts, and screenshots. When OpenAI needs a key, Studio shows the
configuration step and keeps the prompt editor and copy action available.

## Working in the studio

1. Pick a pose and customize the character, outfit, background, and framing.
   Lock the fields you want to keep when switching poses or rolling new options.
2. Review the prompt. You can edit it directly before copying or generating.
   After a manual edit, later field changes leave your text in place and show a
   warning. **Voltar ao gerado** restores the generated prompt.
3. Click **Gerar imagem** when the prompt is ready. With OpenAI selected, the
   button displays a cost estimate. The gallery saves a PNG and a JSON sidecar with the submitted prompt,
   selection, and generation details.
4. Select a recent image to restore its settings, including any hand-edited
   generation prompt. Change the fields and review **Ajuste rápido** before
   applying the edit to the selected image. Favorites save reusable setups.

Use **Catálogo** to switch among v1, v2, and v2.5 during the session. Studio keeps
compatible choices and locks, then builds a fresh prompt. The app starts in
v2.5, where the v4 weights are available. See the
[catalog guide](docs/catalog.md#runtime-catalog-selection).

**Sortear campos** and **Pose aleatória** leave the workbench available while
they run. A selection, field, lock or roll setting changed during the roll
supersedes the pending result. The **NPCs** and **Cenas 2.5** toolbar shortcuts
are disabled in this checkpoint.

Drag a divider to resize the two cards beside it. Double-click a divider to
restore the default widths. Click the chevron at the top right of **Prompt**
to collapse the panel sideways. Click anywhere on the slim **Prompt** rail to
restore its width, text selection and quick edit. Studio remembers the
collapsed state between sessions.
Drag the grip at the prompt text box's lower-right corner to adjust its height.
Double-click the grip to restore the default height.

### Image batches

Click **Lote** next to **Gerar imagem** to create several variations at once.
Choose how to create them:

- **Imagens novas** builds a new prompt for each variation from the current fields.
- **Ajustes da imagem escolhida** edits the image selected in the studio and
  changes only the chosen option. Use it to keep the same face across an
  expression set.

Choose what changes: expression, pose, background, ready outfit, or repeated
copies of the same prompt. Select the options and add them to the queue. Pose
variations apply pose defaults the same way as selecting a pose, so lock any
fields you want to keep. Before you generate, the queue shows each variation,
its prompt or edit request. With OpenAI selected, the batch also shows the estimated total cost.

The batch sends two requests at a time and saves each image as soon as it
arrives. A failed item keeps its error message and can be retried on its own.
Each image's JSON sidecar records the batch ID, item number, and label. Closing
the batch window only hides it, so the batch keeps running.

### Character and wardrobe

Use **Roupa → Peças** to combine garments, underlayers, and accessories. Nightgowns
appear under **Parte de cima** and replace the separate bottom while selected.
The pieces marked **(montar)** under **Montar por partes** are built from
parts. For example, **Blusa (montar)** lets you choose its fit, fabric,
sleeves, collar, and trim. **Saia (montar)**, **Calça (montar)**, and
**Vestido (montar)** add a cut and a length.

**Espécie** switches between a cat-girl and a human woman. A human woman has
no cat ears or tail, and poses and outfits describe her without them. **Sortear
campos** keeps the species; use the field's own dice to roll it.

To build a hairstyle, set **Penteado** to **Montar por partes**. You can then
choose the cut, length, texture, bangs, and finish (**Finalização**). The other
**Penteado** options are ready-made shortcuts. **Formato dos olhos** and
**Marca no rosto** add defining facial features. The **Corpo** group sets
height, build, and drawing proportions. These fields add nothing to the prompt
until you choose a value.

Long lists, such as backgrounds, hair, colors, and outfit pieces, are split into
groups. When one of these lists opens, a search box appears. Matching ignores
case and accents, and searching for a group name shows the whole group. Press
Enter to select the first match.

### NPCs

Click **NPCs** at the top of the studio to keep a character for reuse. **Nova
NPC** saves who she is from the fields on screen: species, face, hair, and
body. Her current outfit becomes her usual outfit. Give her a name, a role,
and a personality. The window saves them as you type.

1. **Retrato de referência** generates a neutral portrait: facing the viewer,
   with a calm expression, on a transparent background, in her usual outfit.
   Choose a framing first. The first portrait becomes her reference. You can
   also use the image chosen in the studio.
2. **Variações** start from the reference. Expressions and outfits are targeted
   edits of it, so only that one thing changes. **Cenas** creates a new image
   with a new pose, framing, and background, and attaches the reference so she
   stays the same character. Add the variations to the queue and click
   **Gerar**. With OpenAI selected, review the estimate on the button first.

Each image enters her set for review. Click an image, or click **Revisar**, to
compare it with the reference side by side. Approve it, or mark what drifted:
**Rosto**, **Silhueta**, or **Proporções**. For an expression or outfit edit on
a transparent background, the app compares the outline with the reference and
suggests a silhouette or proportion change. **Refazer** generates a variation
again, and **Usar como referência** makes the next variations start from that
image. When no image remains to review, **Aceitar conjunto** copies the
approved images to `npcs\<name>` in the image folder, with an `npc.json` that
lists them.

**Abrir no estúdio** opens her reference portrait in the studio and locks her
species, face, hair, and body fields. Each NPC image's JSON sidecar names the
NPC and what the image shows. NPCs are saved in `npcs.json` with the
favorites.

### Colors, layout, and files

Use **Outra cor…** on a supported color field to enter a custom hex color.
Drag the panel dividers to resize them, or double-click one to reset it.

State, favorites, and NPCs live in `%AppData%\CatgirlStudio-2.5`. Use the
settings button next to **Mostrar na pasta** to choose an output folder or
restore the default `images` folder. Studio shows the effective folder if
the saved folder is unavailable. The folder is fixed for each submitted
request or batch. Explicit `--out` paths apply for the session, and `--data`
keeps the saved preferences and default image folder under that state path.

Studio uses `NoobAI`, `Pony`, `SDXL`, `SD15`, `Illustrious`, `RealisticVision`,
`Sunburst`, and `Flare` as model folders under the effective output root.
Folders are reused or created on demand. Originals go directly in the model
folder and Real-ESRGAN PNGs go in its `upscaled/` folder. Both use the model
folder's `manifests/` and `thumbs/` directories with matching base names.
The manifest's `file` path is relative to the model folder. Studio reads older
root-level files and manifests in place. On Windows, an existing `Manifests`
directory also serves as `manifests/`. Wallpaper presets crop to 2560×1080,
1920×1080, or 1080×1920 on save.

## Optional upscaling

The app can upscale PNGs locally by 2×, 3×, or 4× using Real-ESRGAN and its
`realesr-animevideov3` models. The complete ZIP includes the upscaler in the
`realesrgan\` folder and its [third-party notices](third-party/realesrgan/NOTICE.md).
For the smaller app packages, use the optional
[Real-ESRGAN Windows Vulkan ZIP](https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip)
as a separate download. Extract it into a `realesrgan\` folder beside
`CatgirlsStudio.exe`, with `realesrgan-ncnn-vulkan.exe` and the `models\` folder
directly inside. Upscaling requires a Vulkan-capable GPU and driver. In a
development checkout, the app also looks in `tools\bin\realesrgan-ncnn-vulkan\`.

Upscaling processes color and transparency separately before merging them.
TTA uses additional passes and takes longer. Select **Automático** to upscale
each new image, including batches, using the scale and TTA settings from
submission. Each setting is saved as soon as it changes. **Ampliar** still
works on demand. An upscale is a separate gallery image linked to its
original. Quick edits and references use the original source. If automatic
upscaling fails, Studio keeps the original and shows a warning.

## Development

The planned architecture divides responsibilities among **Character** (the
reusable definition), **Composition** (the choices for an image), **Generation**
(prompt building and image processing), and **Assets** (the resulting images and
variants). See the [responsibility map](ROADMAP.md#planned-responsibilities).

| Path | Purpose |
| --- | --- |
| [src/CatgirlsStudio.App](src/CatgirlsStudio.App) | WPF workspace, local state, image library, and API client |
| [src/CatgirlsStudio.Core](src/CatgirlsStudio.Core) | Catalog, prompt and outfit engines, and image operations |
| [data](data) | Desktop catalogs for prompt options, poses, and outfits |
| [tools/CatalogCheck](tools/CatalogCheck) | Catalog validation and prompt inspection |
| [web](web) | Legacy browser prototype with its own frozen catalog |

```powershell
dotnet build CatgirlsStudio.slnx -c Release
dotnet run --project tools/CatalogCheck
```

For a desktop smoke test, publish the app and run the following with disposable
folders for settings and images. The test writes its findings to the specified
report and creates screenshots beside it.

```powershell
$smoke = Join-Path ([System.IO.Path]::GetTempPath()) ("CatgirlsStudio-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $smoke | Out-Null
Start-Process -FilePath .\publish\CatgirlsStudio.exe -ArgumentList @(
    '--fake', '--data', ('"{0}"' -f (Join-Path $smoke 'state')),
    '--out', ('"{0}"' -f (Join-Path $smoke 'images')),
    '--selftest', ('"{0}"' -f (Join-Path $smoke 'report.txt'))
) -Wait
Get-Content (Join-Path $smoke 'report.txt')
```

| Option | Purpose |
| --- | --- |
| `--simulate` | Simulate OpenAI generation without sending generation requests. |
| `--fake` | Compatibility alias for `--simulate`. |
| `--data DIR` | Use a different directory for settings and favorites. |
| `--out DIR` | Use a different directory for images and their metadata. |
| `--accent "#RRGGBB"` | Preview another interface accent color. |
| `--screenshot FILE.png` | Capture the app window and exit. |
| `--fake --selftest FILE` | Exercise the main desktop workflow and write a report. |

## Windows CI and release packages

GitHub Actions builds pushes to `main` and pull requests from this repository's
`deploy/*` branches into `main`. The job verifies the checked-out commit, pins
the downloaded Engine input by SHA-256, builds Studio with a stable .NET 10 SDK
and validates the catalogs. The `CatgirlsStudio-win-x64` artifact contains the
framework-dependent and self-contained ZIPs, SHA-256 sidecars and
`provenance.json` with the source commit, run identity, input and package digests.

To prepare a versioned package, run **Windows CI** manually on `main` with
`release_version` such as `0.1.0-preview.3`. Leave it empty for a CI version.
Select `complete` to include a third ZIP with Real-ESRGAN. This workflow does
not publish releases or run on pushed tags. Release publication is a separate
operation.

The bundled Neko app icon comes from the project's shared vD-Resources asset
collection.
