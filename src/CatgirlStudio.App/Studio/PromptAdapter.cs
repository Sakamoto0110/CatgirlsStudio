using System.Text.Json.Nodes;
using CatgirlStudio.Core;

namespace CatgirlStudio.App.Studio;

internal enum PromptImageProvider
{
    OpenAi,
    ComfyUi
}

// Slots distinguish pieces within a subject. Attribute keys distinguish the main color
// from individual details on that piece, even when adjacent pieces use the same keys.
internal sealed record PromptPieceAttribute(string Key, string Value);
internal sealed record PromptPiece(string Slot, string PieceId, IReadOnlyList<PromptPieceAttribute> Attributes);
internal sealed record PromptSubject(string Id, IReadOnlyList<PromptPiece> Pieces);

// Existing requests carry authored text. A structured producer can supply the subjects
// alongside it without asking an adapter to recover garment associations from prose.
// Fields are the prompt template's placeholders with their own texts (PromptEngine.Fields),
// so an adapter can write each choice in its model's form instead of parsing the prose.
internal sealed record PromptAdapterInput(
    string ExistingText, string? ManualText = null, int ParticipantCount = 1, IReadOnlyList<PromptSubject>? Subjects = null,
    IReadOnlyList<PromptField>? Fields = null)
{
    internal string EffectiveText => ManualText ?? ExistingText;
}

// Chunks are encoded separately and concatenated, so a 75-token CLIP window never cuts a phrase.
// Trace records what each field became, for the image's sidecar.
internal sealed record AdaptedPrompt(string Positive, string? Negative = null, IReadOnlyList<string>? Chunks = null, JsonObject? Trace = null);

// Future adapter sketch (illustrative only):
// Participant 1 wears the piece in slot "top", identified as "jacket".
// The jacket owns primaryColor = "blue" and cuffColor = "white".
// The skirt can also have a primaryColor without changing the jacket.
// A prose adapter can say "a blue jacket with white cuffs".
// A tag adapter can emit "blue jacket, white jacket cuffs".
// Keep the cuff phrase attached to the jacket before joining other pieces.
// When the user types "a raincoat with red cuffs", use that manual text
// as the positive input instead of composing from the selected pieces.
// If the target has a negative channel, return "watermark" separately.
// A prose target without that channel can leave Negative empty.
internal delegate AdaptedPrompt PromptAdapter(PromptAdapterInput input);

internal static class PromptAdapters
{
    internal static PromptAdapter Select(PromptImageProvider provider, string model) => provider switch
    {
        PromptImageProvider.OpenAi => PreserveText,
        PromptImageProvider.ComfyUi => input => LocalPromptAdapters.Adapt(model, input),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    static AdaptedPrompt PreserveText(PromptAdapterInput input) => new(input.EffectiveText);
}
