# Studio 2.5.2 scene composition

## Composition and compatibility

`format` selects the output size and aspect ratio. `composition` controls placement and defaults to `free`. The scene tab exposes centered, balanced, left-third, right-third, desktop wallpaper, vertical wallpaper and mascot composition. Camera retains control of viewpoint and crop. The mascot crop guard applies to the participants targeted by mascot composition. The image request derives its wire size and any final crop from `format`.

Opening a draft from either known 2.5 or 2.5.1 revision materializes the wallpaper or mascot composition formerly implied by the format. Its saved target and lock carry forward. Explicit composition takes precedence, including `free`. Migration preserves original fields and roles and leaves an unknown catalog revision unresolved. Compatible 2.0 imports retain their exact legacy prompts.

The composer describes one frame and one moment with exactly the active participants. It retains selected environmental reflections. Reciprocal conversations render as one shared activity while their directed relationships and responses remain separately addressable. Effective directed attention replaces the competing gaze line and records its source. A locked gaze, closed eyes or competing attention targets keep incompatible effects dormant. Raw values and locks survive each case.

Plain white, tint and transparency suppress scenery focus and environment-only camera directions. An empty plain backdrop also suppresses composition placement, camera, style, palette and lighting. On populated plain backdrops, applicable visual treatment is scoped to people and visible objects. Tint continues to use the scene accent. Coastal props and pool options retain their existing applicability rules.

`walk` recognizes declared standing and stepping poses. `read` and `photograph` carry portable objects and keep complements scoped to their action. A known occupied-hand pose or locked incompatible arm placement keeps the relevant activity dormant. An unlocked neutral pose can adapt its arm or foot placement to the effective activity while the saved pose stays intact.

## Offline checks and evidence

The two experimental implementations consume identical catalog files. The catalog reference is `sha256:e88208bc86440b2305c102bbbc92f6ba26e3d421c130e3e8295b9877e9d51fdb`. Both schema identifiers remain at version `1`.

| File | SHA-256 |
| --- | --- |
| `catalog.json` | `022280308a8d09d2ef7ef3b898eb756d76665f670e72749291bf23a0e08f2962` |
| `outfits.json` | `1f69509f9a00d2df3870ea3147382e308f6dabcfbc784516a2f37ab64df19ebd` |
| `prefabs.json` | `5dfaf8ddd373ec837a3b67fc1dbe265cebe70b13b456a19e4e3254414299538a` |
| `scene25.json` | `9d9cac2c4885a385b6284b2e41031807cd5bcbdf31c2e447cc1a5255f795294e` |

```powershell
dotnet build CatgirlsStudio.slnx -c Release
dotnet run --project tools/CatalogCheck -c Release --no-build -- --context-evidence publish/scene-252/context.json --scene-evidence publish/scene-252/fixtures --replay-plan v251-shots/plan/prepared.json
python -B tools/CheckScene25Parity.py --cli <explorer-cli> --catalog <explorer-scene-directory> --evidence publish/scene-252/fixtures --output publish/scene-252/parity
```

The checks cover 808 context cases, 27 focused 2.5.2 assertions, the eight-cell layout matrix and all 208 original legacy prompts. The release checker replayed the 50 archived 2.5.1 drafts, including the eight morphology pairs and the C01, C02, C07 and C10 regressions. Cross-consumer parity compared active IDs, actions, interactions, responses and attention against Explorer for all 50 drafts plus seven contract fixtures. Explorer also matched the 808-case context matrix.

`replay-251-offline.json` records the archived plan hash, raw draft, updated snapshot, effective activities, diagnostics and both prompt digests. Its greedy ten-case example covers 50 of 88 options eligible in the replay candidates, from 163 entries considered in the selected scene and activity axes. Hold identities fixed in small composition matrices and alter one axis at a time in morphology pairs. Preserve both denominators when reporting coverage.

The desktop smoke test uses `--fake`, a fresh `--data` path and a fresh `--out` path. Scene image sidecars capture the draft, reached scene fields, effective activities, diagnostics, transport, request size, prompt digest and original and saved PNG digests.

The archived comparison pairs isolate the selected option at the prompt level. The archived images show pelvic interference for `gluteSize`, pose or lighting drift for `waistShape` and `muscleDefinition`, and a subtle difference for `legProportion`. The morphology wording remains localized to the selected axis. Fresh provider results are needed to assess these visual effects and the C07 and C10 visual regressions after the composition changes.
