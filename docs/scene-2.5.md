# Experimental Studio scenes

The [2.5.2 composition contract](scene-2.5.2.md) records the current shared revision, migration and offline checks.

Open **Cenas 2.5** from the Studio toolbar, or start the experimental
executable with `--scenes`. The character, NPC, wardrobe, favorites and batch
flows from expansion 2.0 remain in the main window. The experimental build
stores settings, favorites, scene documents and its gallery under
`%AppData%\CatgirlStudio-2.5`. Use `--simulate` and separate `--data` and
`--out` paths for disposable runs. Existing Stable Studio folders are
protected. A normal launch uses the provider selected in the Studio panel
when you submit a request.

The Scene tab edits reachable global controls and their targets. The
Character tab edits the selected active character, including an individual
pose, wardrobe, action, complement, alias and reference. To reduce a
two-character scene, select the character to keep and then change the
active count. The Interactions tab identifies each direction and puts the
response under its target and interaction ID. An alias identifies a
character in the UI and remains outside the composed prompt.

Import and export use `catgirl.scene-draft/1` from 2.5-A. Character IDs
are the keys of the character map. Legacy import preserves the source and
uses the original single-character prompt for compatible scenes. The batch
receives the composed text and a serialized snapshot of the scene when it
is queued. Existing retry and stop controls apply within the running Studio
session. A document with more than two active characters opens read-only.
Create a variant explicitly to select up to two while retaining the
original and all stored characters.

## Catalog and Explorer handoff

The build embeds the cumulative catalog derived from
`d540ab7061a00577d87d823a8fb120ad19eaa4e9` and the shared scene definitions
from 2.5-A. The 2.5.1-B update adds Body Morphology to individual characters.
The new scene catalog reference covers all four files. The
[Body Morphology contract](scene-2.5.1-body-morphology.md) records the
current reference, the compatible previous reference, and the fields for
the next Explorer sync. Explorer owns the instance projection and CSP.

The 2.5 compositor adapts canonical catalog text to the active character
count. Subject-aware controls default to the active cast and can target the
environment, a participant or an effective interaction. Selections with
unmet applicability rules stay in the scene document and show a reason in
the preview. The scene preset affordance applies global defaults. Automatic
role insertion from Explorer presets is outside the Studio UI.

See the [context coverage and semantic audit](scene-2.5-context-coverage.md)
for the measured counts, composition rules and offline replay commands.

The current transport supports one reference attached to one active
character. Studio blocks a multi-character request with an identity
reference or a request with multiple references, preserving the intended
associations in its document. Full scene satisfiability stays UNKNOWN
outside the rules evaluated by the shared contract. Image quality with two
characters has not been evaluated.

## Verification

```powershell
dotnet build CatgirlsStudio.slnx -c Release
dotnet run --project tools/CatalogCheck -c Release -- --scene-evidence <evidence-directory>
python tools/CheckScene25Parity.py --cli <2.5-A-cli> --catalog <2.5-A-catalog-directory> --evidence <evidence-directory> --output <report-directory>
```

The CLI replay checks that active and stored character counts, applied
actions, interactions and responses agree. It also checks canonical axis
reuse, owner-specific CSP counts, cancellation and the distinction between
raw locks and effective containment. Run the published Studio with
`--fake --selftest <report-file>` and fresh experimental paths to exercise
the real controls, persistence and simulated requests.
