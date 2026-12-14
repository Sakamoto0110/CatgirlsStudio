namespace CatgirlsStudio.Core;

/// <summary>Independently authored adult morphology in the 2.5 participant block.</summary>
public static class BodyMorphology
{
    public const string Group = "Body Morphology";
    public const string Unspecified = "notset";

    public static IReadOnlyList<string> Fields { get; } = Array.AsReadOnly(new[]
    {
        "height", "build", "proportions", "bustSize", "gluteSize", "hipWidth", "waistShape",
        "thighThickness", "muscleDefinition", "shoulderWidth", "legProportion"
    });

    public static bool IsField(string key) => Fields.Contains(key, StringComparer.Ordinal);

    internal static string Describe(PromptEngine engine, Selection selection, string? crop = null)
    {
        var descriptions = new List<string>();
        foreach (var key in Fields)
        {
            if (crop is "portrait" or "waist" or "closeabove" or "knees")
            {
                if (key is "height" or "proportions" or "legProportion") continue;
                if (crop != "knees" && key is "gluteSize" or "hipWidth" or "thighThickness") continue;
                if (crop == "portrait" && key != "shoulderWidth") continue;
            }
            if (!selection.Values.TryGetValue(key, out var value) || value == Unspecified) continue;
            var option = engine.Catalog.Vars[key].Find(value);
            var text = option?.Field("sceneText") ?? option?.En ?? engine.OptionText(key, selection);
            text = PromptEngine.Tidy(engine.Expand(text, selection, null)).Replace('\n', ' ').TrimEnd('.');
            if (text.Length != 0) descriptions.Add(text + ".");
        }
        if (descriptions.Count == 0) return "";
        if (crop != null) return string.Join(" ", descriptions);
        descriptions.Add("Apply these independent proportions to this adult character. Fit clothing to them. " +
            "Prefer the selected proportions over any shape implied by clothing, pose, or rendering style.");
        return string.Join(" ", descriptions);
    }
}
