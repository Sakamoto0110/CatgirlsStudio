namespace CatgirlStudio.Core;

/// <summary>Environment details and optional defaults owned by the Studio 2.5 scene compositor.</summary>
internal static class SceneEnvironmentContext
{
    internal static readonly IReadOnlySet<string> CoastalBackgrounds = new HashSet<string>(StringComparer.Ordinal)
    {
        "beach", "exp2-beach-white", "exp2-beach-rock", "exp2-beach-black", "exp2-beach-cove",
        "exp2-beach-dunes", "exp2-beach-boardwalk", "exp2-beach-pier", "exp2-beach-tidepools",
        "exp2-beach-palm", "exp2-beach-lagoon", "exp2-beach-club", "exp2-beach-cabana"
    };

    sealed record Setting(string Description, string? Lighting = null, string? Weather = null);

    // Light fixtures remain scenery. Their effect on illumination is a default that an
    // explicit lighting selection can replace. Coastal weather follows the same rule.
    static readonly Dictionary<string, Setting> Settings = new(StringComparer.Ordinal)
    {
        ["transparent"] = new("fully transparent background (PNG) with no floor shadow"),
        ["white"] = new("plain solid white backdrop without texture or shadow"),
        ["tint"] = new("plain soft backdrop in a very light tint of {{accentColor}} without texture"),
        ["bedroom"] = new("a cozy bedroom with fairy lights and plush pillows", "a gentle glow from the fairy lights"),
        ["livingroom"] = new("a cozy living room with a soft sofa, a knitted throw and a lamp", "warm lamplight"),
        ["kitchen"] = new("a kitchen with potted herbs on the windowsill and a kettle on the stove", "bright natural sunlight"),
        ["studydesk"] = new("a tidy desk by a window with a desk lamp, a stack of books and a mug", "a warm desk lamp against a dark night exterior"),
        ["cafe"] = new("a quiet café by a rainy window with lamps inside", "warm indoor lamplight"),
        ["library"] = new("a welcoming library with tall wooden bookshelves"),
        ["bookstore"] = new("an old bookstore with crowded wooden shelves and hanging lamps", "warm light from the hanging lamps"),
        ["aquarium"] = new("an aquarium tunnel with fish drifting overhead", "soft blue light from the aquarium"),
        ["train"] = new("a quiet train car with windows and the countryside passing by", "sunlight through the windows"),
        ["konbini"] = new("a convenience store with tidy shelves and a sign outside", "bright aisle lighting at night and a glowing sign outside"),
        ["snow"] = new("a snowy street with shopfronts and gently falling snow", "warm shop lights against a night sky"),
        ["rooftop"] = new("a rooftop with a distant city skyline", "sunset light"),
        ["festival"] = new("a summer festival with paper lanterns and food stalls", "glowing paper lanterns at dusk"),
        ["christmas"] = new("a winter Christmas market with strings of lights and small wooden stalls", "twinkling festive lights"),
        ["forest"] = new("a green forest under a leafy canopy", "soft sunbeams filtering through the leaves"),
        ["beach"] = new("a beach with an open shoreline", "soft sunset light", "gentle waves and soft pink clouds"),
        ["starryhill"] = new("a grassy hill under a clear star-filled sky", "natural night light"),
        ["classroom"] = new("a Japanese school classroom with tall windows and rows of wooden desks", "warm afternoon sunlight through the windows"),
        ["hallway"] = new("a school hallway with tall windows and shoe lockers", "bright ambient daylight"),
        ["studio-noir"] = new("a fashion photography studio with a charcoal seamless backdrop", "a narrow softbox glow"),
        ["studio-velvet"] = new("an editorial studio with deep burgundy velvet curtains", "diffused warm light"),
        ["studio-arch"] = new("a minimalist editorial set with a tall plaster arch", "warm indirect light"),
        ["studio-amber"] = new("an editorial studio with warm amber glass panels", "a gentle rim light"),
        ["studio-rose"] = new("a fashion editorial set with dusty rose fabric panels", "softly graduated shadows"),
        ["studio-cobalt"] = new("a rich cobalt-blue photographic backdrop", "a soft luminous edge against the backdrop"),
        ["studio-spot"] = new("a bare theater stage with fine dust in the air", "a single soft spotlight against a dark stage with faint golden dust"),
        ["studio-perfume"] = new("an upscale perfume editorial set with sculptural glass bottles", "soft reflections on the glass"),
        ["studio-marble"] = new("a pale marble fashion set with restrained brass accents", "indirect light"),
        ["studio-shadow"] = new("a neutral studio wall beside a window", "sculptural geometric window shadows on the wall"),
        ["studio-bokeh"] = new("an abstract setting with a muted dark backdrop and softly glowing light points", "warm light points"),
        ["evening-lounge"] = new("an elegant evening lounge with deep green velvet seating and shaded lamps", "warm light from the shaded lamps"),
        ["candle-dinner"] = new("an intimate restaurant table set with flowers and candles", "soft candlelight"),
        ["jazz-lobby"] = new("an art deco jazz venue with a bare stage and copper lamps", "warm light from the copper lamps"),
        ["hotel-atrium"] = new("a refined hotel atrium with tall arches and pendant lamps", "golden light from the pendant lamps"),
        ["opera-foyer"] = new("an ornate opera house foyer with a curved staircase and delicate chandeliers"),
        ["city-window-night"] = new("a floor-to-ceiling window overlooking a city", "distant city lights at night"),
        ["city-neon-rain"] = new("a quiet rain-slicked city street with neon fixtures", "reflections from muted pink and blue neon lights in the evening"),
        ["terrace-candles"] = new("a quiet rooftop terrace with small lanterns and a skyline", "a softly lit skyline and lantern glow"),
        ["moon-balcony"] = new("a stone balcony overlooking the sea with a soft breeze", "moonlight on the sea"),
        ["moon-garden"] = new("a formal garden with flowering shrubs and a stone path", "pale moonlight on the path"),
        ["night-conservatory"] = new("a glass conservatory with tiny lamps among dark green foliage", "warm lamplight at night"),
        ["rain-arcade"] = new("an elegant covered shopping arcade with reflections on polished stone", "nighttime ambient light"),
        ["grand-stair"] = new("a grand marble staircase with a sculpted balustrade", "soft daylight"),
        ["gallery-evening"] = new("a quiet modern art gallery with minimalist sculptures", "warm indirect light"),
        ["museum-arch"] = new("a historic courtyard with pale stone arches", "gentle afternoon shadows"),
        ["rose-garden"] = new("a landscaped rose garden with a white stone path", "soft golden-hour light"),
        ["golden-vineyard"] = new("a quiet vineyard with long rows of vines", "golden evening light"),
        ["silk-window"] = new("a sitting room with flowing sheer curtains and a warm wooden floor", "sunlight through the sheer curtains"),
        ["lake-dusk"] = new("a lakeside terrace with lanterns", "soft purple twilight reflected in the water"),
        ["desert-gold"] = new("rolling desert dunes with a clear horizon", "golden-hour light with warm soft shadows"),
        ["tropical-veranda"] = new("a refined tropical veranda with green palms", "late-afternoon light"),
        ["evening-harbor"] = new("a quiet harbor promenade", "blue-hour light with warm reflections on the water"),
        ["exp2-beach-pier"] = new("a wooden pier extending over coastal water with a distant shoreline", Weather: "calm coastal water")
    };

    public static string Background(string id, string canonical) =>
        Settings.TryGetValue(id, out var setting) ? $"Background: {setting.Description}." : canonical;

    public static string DefaultLighting(string id) => Settings.GetValueOrDefault(id)?.Lighting is { } light
        ? $"Lighting: {light}." : "";

    public static string DefaultWeather(string id) => Settings.GetValueOrDefault(id)?.Weather is { } weather
        ? $"Coastal conditions: {weather}." : "";

    public static string BeachProp(string id, string option, string canonical)
    {
        if (id is not ("exp2-beach-boardwalk" or "exp2-beach-pier" or "exp2-beach-club" or "exp2-beach-cabana"))
            return canonical;
        return option switch
        {
            "exp2-prop-towel" => "Scene prop: a folded beach towel resting on a nearby dry surface.",
            "exp2-prop-shells" => "Scene prop: a few natural seashells arranged on a nearby surface.",
            _ => canonical
        };
    }
}
