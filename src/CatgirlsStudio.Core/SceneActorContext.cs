namespace CatgirlsStudio.Core;

/// <summary>Renders the expression, gaze and mood selected by the scene projection.</summary>
internal static class SceneActorContext
{
    static readonly Dictionary<string, string> Expressions = new(StringComparer.Ordinal)
    {
        ["shy"] = "a shy little smile and light blush",
        ["aloof"] = "a calm, aloof expression with a neutral closed mouth and no blush",
        ["editorial-calm"] = "a poised expression with relaxed brows and a composed closed-mouth smile",
        ["composed-pride"] = "a self-assured expression and a small satisfied smile",
        ["cool-confidence"] = "a sophisticated composed expression with a slight confident smile",
        ["exp2-poised-lips"] = "a poised expression with naturally relaxed, slightly parted lips and attentive eyes",
        ["exp2-coy-smile"] = "a restrained knowing smile with lightly raised cheeks and confident eyes",
        ["exp2-sun-smile"] = "a natural smile with relaxed cheeks and lightly narrowed smiling eyes"
    };

    static readonly Dictionary<string, string> Gazes = new(StringComparer.Ordinal)
    {
        ["upward"] = "looking upward toward the viewer",
        ["down"] = "looking downward",
        ["sky"] = "looking upward into the distance",
        ["side-glance"] = "glancing toward the viewer from the side",
        ["distance"] = "looking toward a distant point",
        ["lower-side"] = "looking slightly downward and to the side",
        ["exp2-over-shoulder"] = "looking toward the camera over her shoulder",
        ["exp2-horizon"] = "looking into the far distance toward the horizon",
        ["exp2-downward-soft"] = "looking gently downward",
        ["exp2-side-return"] = "glancing back toward the camera from the side"
    };

    static readonly Dictionary<string, string> ClosedEyeExpressions = new(StringComparer.Ordinal)
    {
        ["neutral"] = "a calm, neutral expression with a relaxed closed mouth and no blush",
        ["sweet"] = "a sweet, gentle closed-mouth smile and light blush",
        ["hintsmug"] = "a soft smile with one corner of the mouth slightly raised and light blush",
        ["smug"] = "a confident, playful smirk with one eyebrow slightly raised",
        ["surprised"] = "raised brows and a small surprised open \"o\" mouth",
        ["sleepy"] = "relaxed brows and a small sleepy yawn",
        ["curious"] = "slightly parted lips and a curious lift of the brows",
        ["determined"] = "a small confident smile and a determined expression",
        ["magnetic-gaze"] = "a calm confident expression with relaxed lips",
        ["warm-grin"] = "a genuine warm smile with softly lifted cheeks",
        ["exp2-half-lidded"] = "a composed expression with a slight smile",
        ["exp2-poised-lips"] = "a poised expression with naturally relaxed, slightly parted lips",
        ["exp2-sun-smile"] = "a natural smile with relaxed cheeks"
    };

    static readonly Dictionary<string, string> Vibes = new(StringComparer.Ordinal)
    {
        ["playful"] = "The mood is playfully mischievous, but never sensual.",
        ["romantic"] = "The mood is warm, affectionate and elegant.",
        ["luxury"] = "The mood is sophisticated and quietly luxurious.",
        ["evening"] = "The mood is poised and festive.",
        ["magnetic"] = "The mood is confident, graceful and charismatic.",
        ["exp2-beach-confidence"] = "The mood is confident and relaxed.",
        ["exp2-subtle-sensual"] = "The mood is subtly sensual and self-assured.",
        ["exp2-intimate-fashion"] = "The mood is refined, composed and glamorous.",
        ["exp2-playful-flirt"] = "The mood is lightly flirtatious and playful."
    };

    public static string SeparatePortableProps(string appearance) => appearance
        .Replace("a game controller held loosely in her hands", "a game controller as a personal prop", StringComparison.Ordinal)
        .Replace("a water bottle in one hand", "a water bottle as a personal prop", StringComparison.Ordinal);

    public static string Vibe(PromptEngine engine, Selection selection) => Text(engine, selection, "vibe", Vibes);

    public static string RenderExpression(string mode, PromptEngine engine, Selection selection) => mode switch
    {
        "standard" => Text(engine, selection, "expression", Expressions),
        "closedEyes" => ClosedEyeExpressions.GetValueOrDefault(selection.Values.GetValueOrDefault("expression") ?? "")
            ?? Text(engine, selection, "expression", Expressions),
        "relaxedSmile" => "a faint relaxed smile",
        _ => throw new InvalidDataException($"Unknown Studio expression mode '{mode}'.")
    };

    public static string RenderGaze(string mode, PromptEngine engine, Selection selection) => mode switch
    {
        "standard" => Text(engine, selection, "gaze", Gazes),
        "suppressed" => "",
        _ => throw new InvalidDataException($"Unknown Studio gaze mode '{mode}'.")
    };

    static string Text(PromptEngine engine, Selection selection, string field, Dictionary<string, string> options) =>
        options.GetValueOrDefault(selection.Values.GetValueOrDefault(field) ?? "") ?? engine.OptionText(field, selection);
}
