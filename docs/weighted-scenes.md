# Weighted scene selection

## Workbench checkpoint

Enable **Usar pesos v4** to weight field and pose rolls. The switch starts off.
Studio remembers the switch and temperature in `state.json`. Low favors larger
scores most strongly. Chaos ignores scores. Existing locks remain in effect.
Changing the switch does not rewrite a selection, prompt or queued job.

The embedded snapshot has 2,394 general ratings for catalog 2.5.2. Rebuild
it with `python -B tools/ExportWorkbenchWeights.py` in the registered worktree
with the original v4 judge output and matching graph available. The exporter
checks both hashes. Experimental conditional rules are excluded.

For each candidate the workbench applies pose defaults or the proposed
field value, finds the graph endpoints reached by the prompt, and sends
the active ratings to Graph Engine operation 12. It scores each resulting
draft independently. Studio pools the native scores and temperature in a
single stabilized softmax draw, including domains larger than 64. Multi-select
fields use 16 slot-aware proposals, with duplicates retaining their frequency.
Fields outside the snapshot keep their original rolls. If a weighted choice
cannot be evaluated, Studio keeps the prior value and reports the issue.
This is sequential sampling, not a global optimum or a seeded scene replay.

## Independent scene editor

The editor's explicit request and seed remain independent of the workbench switch.

Open an independent scene and choose **Weighted selection…**. Select a JSON
request whose alternatives refer to the scene's active character IDs or
`$scene`. **Rank alternatives** previews the native ranking and blocking rules.
Choose Low, Normal, High or Chaos and optionally replace the suggested seed,
then choose **Roll scene** to apply a seeded draw. The prompt preview and the
scene queue use the resulting scene. Every roll requires this explicit action.

The request follows the Engine ABI contract in the SDK at
`share/doc/CatgirlGraphEngine/weighted-selection.md`. The workspace source
is `CatgirlGraphEngine/docs/weighted-selection.md`.
Supply `alternatives` with canonical assignments and optionally include
`preferences` and the matching `preferenceRevision`. Alternatives must cover
the same owner and axis slots. The request can offer scalar attributes, a
prefab, an action or an action complement. A prefab changes the pose choice
and retains the current attributes and outfit. Identity fields on actors with
reference assets are locked during the evaluation. Studio supplies
`temperature` and `seeds` from the dialog.

### Reading the composed preview

Check the effective action, camera and actor diagnostics alongside the
selection receipt. A saved pose can keep its ID while its gesture changes to
make room for a book or a camera. In the local compositor candidate, a crop
can also hide garment and body details for just the targeted participant.
Restore a full-body view to inspect the saved outfit. The candidate reports
incompatible fixed framing and pose requirements as invalid. These rendering
decisions are separate from the ranking contributions.

The saved scene has a `weightedSelection` receipt with the seed, temperature,
catalog, SDK ID, preference revision, chosen alternative and the draft and
request sent to the Engine. It describes the last successful roll. Subsequent
scene edits preserve the receipt, and a new roll replaces it. Existing scene
exports, favorites and image sidecars already carry the scene document.

## Offline replay

Run from a Studio checkout inside the workspace on Windows x64. The default
build uses the workspace SDK 0.1.0.2, ABI 1, and catalog 2.5.2.

```powershell
$workspace = (Get-Location).Path
while ($workspace -and -not (Test-Path (Join-Path $workspace 'SDKs/CatgirlGraphEngine'))) {
  $workspace = Split-Path $workspace -Parent
}
if (-not $workspace) { throw 'Run from a Studio checkout inside the workspace.' }
$pilot = Join-Path $workspace 'Evidence/GraphEngine/Calibration/NativePilot/native-pilot.json'
$output = Join-Path (Get-Location) '.local/weighted-replay'
New-Item -ItemType Directory -Path $output -Force | Out-Null
dotnet run --project tools/CatalogCheck -c Release -r win-x64 --artifacts-path "$output/build" -- `
  --weighted-replay "$pilot" --weighted-report "$output/pilot.json"
```

The replay uses the recorded draft and request and reports the loaded DLL,
SDK ID, catalog, rankings, explanations and draw ID for each seed from 0
through 32,767 in every temperature. It also checks the recorded fixed
seeds, scene conflicts, locks, invalid revisions and mismatched catalogs.
Pass a saved scene or its `weightedSelection` receipt as the replay input
to verify an individual Studio draw against the recorded SDK and catalog.

### Reopen a saved preference revision

Use the same draft and explicit alternatives that were ranked in Explorer
or the CLI. Supply the saved preference JSON directly and pin the expected
revision independently. The domain file can be an alternatives array or a
request object containing `alternatives`. CatalogCheck submits the reopened
document to the Engine together with that domain. An optional expected rank
file compares the complete native result, including the status, candidate
explanations and diagnostics.

```powershell
dotnet run --project tools/CatalogCheck -c Release -r win-x64 --artifacts-path "$output/build" -- `
  --weighted-replay "$draft" --weighted-domain "$domain" --weighted-preferences "$preferences" `
  --weighted-revision "$revision" --weighted-expect-rank "$expectedRank" `
  --weighted-report "$output/revision-replay.json"
```

The report identifies the loaded SDK and records input file hashes. A
reviewed zero can have the same score as a reset. Compare the contributing
edges to distinguish an explicit review from removal of that review.

### Try the mirror-selfie pilot

To try the desktop pilot, extract `fixture.draft` and `fixture.request` into
separate files. Import the draft with **Importar**, then open the request
with **Weighted selection…**. The pilot request includes experimental
preferences supplied by the fixture.

```powershell
$fixture = (Get-Content -LiteralPath $pilot -Raw | ConvertFrom-Json).fixture
$fixture.draft | ConvertTo-Json -Depth 32 | Set-Content "$output/draft.json" -Encoding utf8NoBOM
$fixture.request | ConvertTo-Json -Depth 32 | Set-Content "$output/request.json" -Encoding utf8NoBOM
```
