namespace CatgirlStudio.Core;

/// <summary>Reviews how a legacy pose or expression is used in a scoped 2.5 actor block.</summary>
internal static class SceneActorContext
{
    internal sealed record Pose(string Text, bool Seated = false, string? Support = null, bool EyesClosed = false,
        string? MascotEdge = null);

    // Support is an applicability rule. The pose on its own cannot add a fixture or change the background.
    sealed record Fixture(string Contact, string[] Backgrounds);

    static readonly Dictionary<string, Fixture> Fixtures = new(StringComparer.Ordinal)
    {
        ["wall"] = new("one shoulder rests lightly against the wall", ["hallway", "clubroom", "studio-shadow"]),
        ["window"] = new("one hand rests on the window frame", ["window", "kitchen", "studydesk", "cafe", "classroom",
            "city-window-night", "silk-window", "exp2-suite-balcony"]),
        ["windowsill"] = new("sitting on the windowsill[cat: with her tail hanging over the edge]", ["window"]),
        ["classroom-desk"] = new("sitting at one of the wooden desks", ["classroom"]),
        ["blackboard"] = new("standing by the classroom blackboard", ["classroom"]),
        ["cafe-table"] = new("sitting at a café table beside the window", ["cafe"]),
        ["ledge"] = new("sitting on the rooftop ledge", ["rooftop"]),
        ["stairs"] = new("one hand rests lightly on the stair railing", ["grand-stair"]),
        ["curtain"] = new("one hand lightly touches the curtain", ["studio-silk", "studio-velvet", "silk-window"]),
        ["armchair"] = new("one hand rests on the arm of the seat", ["evening-lounge"]),
        ["sofa"] = new("one arm rests along the back of the seat", ["evening-lounge", "livingroom"]),
        ["restaurant-table"] = new("one hand rests lightly on the table", ["candle-dinner"]),
        ["terrace-rail"] = new("both hands rest lightly on the terrace railing", ["terrace-candles"]),
        ["balcony-rail"] = new("one hand rests on the balcony railing", ["balcony", "moon-balcony"]),
        ["stone-rail"] = new("one hand rests lightly on the stone balustrade", ["coastal-terrace"]),
        ["bench"] = new("sitting on the bench", ["lake-dusk"]),
        ["cabana"] = new("sitting on the low cabana platform", ["exp2-beach-cabana"]),
        ["club-rail"] = new("one hand rests lightly on the wooden deck railing", ["exp2-beach-club"]),
        ["pool-lounge"] = new("her upper body rests against the raised backrest of a poolside lounge chair",
            ["exp2-pool-infinity", "exp2-pool-villa", "exp2-pool-rooftop", "exp2-pool-mosaic"]),
        ["pool-rail"] = new("one hand lightly rests on a dry poolside railing",
            ["exp2-pool-infinity", "exp2-pool-villa", "exp2-pool-rooftop", "exp2-pool-mosaic"]),
        ["pier-rail"] = new("one hand rests lightly on the pier railing", ["exp2-beach-pier"]),
        ["pier-elbow"] = new("one elbow rests lightly on the pier railing", ["exp2-beach-pier"]),
        ["pool-bench"] = new("sitting on a dry poolside bench with her feet on the deck", ["exp2-pool-mosaic"]),
        ["woven-chair"] = new("one hand rests on the arm of a woven chair", ["exp2-resort-veranda"]),
        ["doorframe"] = new("one hand rests lightly on the open balcony doorframe", ["exp2-suite-balcony"]),
        ["vanity"] = new("both hands rest lightly on the vanity top", ["exp2-vanity-lights"]),
        ["chair"] = new("sitting on a seat already present in the setting",
            ["livingroom", "evening-lounge", "exp2-resort-veranda", "exp2-vanity-lights", "exp2-beach-club"]),
        ["chaise"] = new("her upper body rests against the raised backrest of the chaise", ["exp2-studio-intimate"]),
        ["chaise-edge"] = new("sitting on the edge of the chaise", ["exp2-studio-intimate"]),
        ["bed"] = new("sitting on the edge of the neatly made bed", ["exp2-suite-linen"])
    };

    static readonly Dictionary<string, Pose> Idle = new(StringComparer.Ordinal)
    {
        ["breeze"] = new("standing relaxed with one hand tucking a strand of hair behind her ear"),
        ["tiptoe"] = new("standing on tiptoe with her hands clasped behind her back"),
        ["hand-waist"] = new("standing with one hand lightly resting at her waist and the other arm relaxed"),
        ["neutral"] = new("standing upright, arms relaxed at her sides, weight evenly on both feet[cat:, tail resting calmly behind her]"),
        ["crossed-ankles"] = new("standing with her ankles lightly crossed, hands relaxed and upper body gently turned"),
        ["side-profile"] = new("standing in a relaxed side profile, one arm bent loosely and her head turned slightly"),
        ["look-back-soft"] = new("standing with her torso turned away, her head gently turned back and her shoulders relaxed"),
        ["wall-lean"] = new("standing with her weight shifted to one side, one knee relaxed and hands at ease", Support: "wall"),
        ["window-rest"] = new("standing with one hand at about waist height and the other arm relaxed", Support: "window"),
        ["exp2-shoulder-turn"] = new("turning her shoulders gently while her feet remain in a relaxed three-quarter stance"),
        ["exp2-pool-rail"] = new("standing with her upper body turned slightly and one arm relaxed at waist height", Support: "pool-rail"),
        ["exp2-lounge-seated"] = new("sitting upright with one knee gently bent and her hands resting naturally beside her", true, "pool-lounge"),
        ["exp2-towel-shoulder"] = new("standing naturally with a folded towel draped over one shoulder and one hand lightly holding its edge"),
        ["exp2-shore-step"] = new("taking a relaxed step with natural arm movement and her head turned slightly"),
        ["exp2-crossed-seat"] = new("sitting comfortably with legs loosely crossed at the knees and one hand on her lap", true, "chair"),
        ["exp2-reclined-chaise"] = new("reclining with her upper body raised and hands resting naturally", true, "chaise")
    };

    static readonly Dictionary<string, Pose> Mascot = new(StringComparer.Ordinal)
    {
        ["stand"] = new("standing relaxed with her hands clasped behind her back", MascotEdge: "bottom"),
        ["wave"] = new("standing with one hand raised in a wave", MascotEdge: "bottom"),
        ["sitedge"] = new("sitting with her legs dangling and hands resting beside her", true, MascotEdge: "bottom"),
        ["knees"] = new("sitting and hugging her knees[cat:, tail wrapped around her feet]", true, MascotEdge: "bottom"),
        ["lying"] = new("lying on her stomach with her chin propped on her hands and her feet lifted behind her", MascotEdge: "bottom"),
        ["sleep"] = new("curled up asleep with her head resting on her folded arms[cat:, tail wrapped around her]", EyesClosed: true, MascotEdge: "bottom"),
        ["laptop"] = new("sitting cross-legged with both hands poised over an open laptop in her lap", true, MascotEdge: "bottom"),
        ["hang"] = new("both arms extended above her head with her feet dangling", MascotEdge: "top")
    };

    static readonly Dictionary<string, Pose> Prefabs = new(StringComparer.Ordinal)
    {
        ["cachecol"] = new("standing in a three-quarter stance with both hands holding a chunky knitted scarf near her cheeks, weight on one leg and head slightly tilted"),
        ["espreguicando"] = new("stretching both arms up over her head with fingers interlaced[cat:, tail standing straight up]"),
        ["guardachuva"] = new("holding a clear umbrella over her shoulder with both hands"),
        ["tedio"] = new("sitting with one knee raised, leaning back on one hand, cheek on the other hand and head tilted[cat:, tail resting behind her]", true),
        ["joelhos"] = new("sitting with her knees hugged close and chin resting on them[cat:, tail wrapped around her feet]", true),
        ["delado"] = new("sitting with her legs folded to one side, hands in her lap and back straight[cat:, tail curled beside her]", true),
        ["brucos"] = new("lying on her stomach, propped up on her elbows with her chin on her hands[cat:, tail swaying behind her]"),
        ["soneca"] = new("curled up asleep on her side with hands tucked near her face[cat:, tail wrapped around her]", EyesClosed: true),
        ["janela"] = new("sitting with one knee raised and both arms resting on it", true, "windowsill"),
        ["caixa"] = new("sitting curled up in a small cardboard box, hands resting on its edge[cat:, ears perked up, tail sticking out to one side]", true),
        ["retrato"] = new("turning her torso slightly, tilting her head and lightly touching her cheek"),
        ["espiando"] = new("leaning to one side with one shoulder forward and one hand raised near her shoulder"),
        ["selfie"] = new("one arm extended holding a phone, the other hand making a peace sign, cheek tilted slightly"),
        ["neve"] = new("reaching one hand gently upward with the other hand holding the end of her scarf"),
        ["esc-carteira"] = new("sitting with her chin on one hand and the other holding a pencil over an open notebook", true, "classroom-desk"),
        ["esc-mao"] = new("sitting upright with one hand raised high and the other resting on a notebook", true, "classroom-desk"),
        ["esc-janela"] = new("standing with one hand lifted to waist height and her head gently turned over one shoulder", Support: "window"),
        ["esc-portao"] = new("standing with a small school bag in one hand and the other raised in a small wave"),
        ["esc-corredor"] = new("walking with a few books in both arms and her head slightly turned[cat:, tail swaying behind her]"),
        ["esc-bento"] = new("sitting with a bento box in her lap, holding chopsticks halfway to her mouth", true),
        ["esc-quadro"] = new("standing half turned while holding a piece of chalk", Support: "blackboard"),
        ["wp-cafe"] = new("sitting with both hands around a warm cup", true, "cafe-table"),
        ["wp-telhado"] = new("sitting with her legs dangling and hands resting at her sides[cat:, tail curled around one arm]", true, "ledge"),
        ["wp-biblioteca"] = new("standing on tiptoe with one arm reaching up[cat:, tail raised for balance]"),
        ["wp-neve"] = new("standing with both hands holding her scarf up to her cheeks"),
        ["wp-sakura"] = new("standing with one hand reaching forward, palm open"),
        ["ed-silhouette"] = new("standing in three-quarter side profile with relaxed shoulders, one foot slightly forward and her head gently turned"),
        ["ed-stair"] = new("standing with her body at a three-quarter angle and one hand at waist height", Support: "stairs"),
        ["ed-curtain"] = new("standing with one hand lightly raised and her head gently turned", Support: "curtain"),
        ["ed-runway"] = new("walking with a composed natural stride, arms relaxed and head upright"),
        ["ed-profile"] = new("turning her head to the side while arranging a strand of hair behind her shoulder"),
        ["ed-perfume"] = new("turning her head slightly while holding a small glass perfume bottle beside her face"),
        ["ed-noir"] = new("standing with her chin slightly lowered, shoulders angled and one hand resting on her forearm"),
        ["ed-chair"] = new("sitting at a slight angle with one hand resting in her lap and both feet set naturally", true, "armchair"),
        ["ed-stool"] = new("sitting upright with ankles lightly crossed and both hands resting loosely in her lap", true),
        ["ed-sofa"] = new("sitting with feet together, one arm extended to the side and one hand resting in her lap", true, "sofa"),
        ["ed-window"] = new("standing with one hand at about waist height and her shoulders relaxed", Support: "window"),
        ["ed-dinner"] = new("sitting upright with one hand beside a cup and the other resting gently at waist height", true, "restaurant-table"),
        ["ed-terrace"] = new("standing with her shoulders turned and both arms lightly out in front", Support: "terrace-rail"),
        ["ed-moon"] = new("standing with one hand gently holding a loose strand of hair", Support: "balcony-rail"),
        ["ed-gallery"] = new("walking slowly with a small bag loosely held in one hand and her head gently turned"),
        ["ed-rose"] = new("standing with her head gently tilted, holding a single rose at chest height with both hands"),
        ["ed-rain"] = new("standing with one hand holding the edge of her coat and the other relaxed"),
        ["ed-coast"] = new("standing with one hand at waist height and her head slightly turned", Support: "stone-rail"),
        ["ed-lake"] = new("sitting with her body turned slightly and hands loosely clasped in her lap", true, "bench"),
        ["ed-lobby"] = new("standing with one hand adjusting her sleeve cuff, shoulders relaxed and chin gently raised"),
        ["ed-harbor"] = new("walking with natural arm movement and her head turned slightly to the side"),
        ["exp2-pf-shore-classic"] = new("standing in a relaxed three-quarter stance with one hand resting on her hip and her head gently turned"),
        ["exp2-pf-halter-breeze"] = new("standing with one hand gently gathering her hair behind her head and the other arm relaxed"),
        ["exp2-pf-bandeau-cabana"] = new("sitting upright with knees together and hands at her sides", true, "cabana"),
        ["exp2-pf-asymmetric-volcanic"] = new("standing in natural contrapposto with one shoulder angled forward and one hand resting lightly at her waist"),
        ["exp2-pf-cutout-club"] = new("standing in a three-quarter stance with one hand held at waist height", Support: "club-rail"),
        ["exp2-pf-openback-infinity"] = new("standing with her back at a three-quarter angle and her head gently turned over one shoulder"),
        ["exp2-pf-racer-pool"] = new("standing with a folded towel over one shoulder and her free hand relaxed at her side"),
        ["exp2-pf-tankini-lagoon"] = new("taking a relaxed step with her torso naturally upright"),
        ["exp2-pf-sarong-tidepool"] = new("standing with feet planted securely and hands relaxed at her sides"),
        ["exp2-pf-sport-pier"] = new("standing with one hand at waist height and her shoulders relaxed", Support: "pier-rail"),
        ["exp2-pf-mosaic-scoop"] = new("sitting upright with her feet supported and hands resting together in her lap", true, "pool-bench"),
        ["exp2-pf-rooftop-bandeau"] = new("standing with her upper body gently turned and one hand resting lightly on her hip"),
        ["exp2-pf-highleg-lounge"] = new("reclining with her upper body raised and both hands relaxed", true, "pool-lounge"),
        ["exp2-pf-linen-boardwalk"] = new("walking slowly with a natural arm swing and her head slightly turned"),
        ["exp2-pf-romper-veranda"] = new("sitting upright with ankles comfortably crossed", true, "woven-chair"),
        ["exp2-pf-wrap-courtyard"] = new("standing with her weight on one leg and hands loosely joined at her waist"),
        ["exp2-pf-wrap-balcony"] = new("standing with one hand lifted near shoulder height", Support: "doorframe"),
        ["exp2-pf-sarong-cabana"] = new("sitting with her knees angled to one side and one hand resting beside her", true, "cabana"),
        ["exp2-pf-linen-sunset"] = new("standing with one hand lightly holding the loose edge of her outer shirt and the other arm relaxed"),
        ["exp2-pf-romper-lagoon"] = new("standing relaxed and upright with her head gently turned"),
        ["exp2-pf-wrap-pier"] = new("standing with her shoulders turned and one elbow bent at waist height", Support: "pier-elbow"),
        ["exp2-pf-satin-rooftop"] = new("standing in natural contrapposto with one hand resting lightly at her waist"),
        ["exp2-pf-satin-vanity"] = new("sitting upright with both hands held comfortably at about waist height and her head slightly turned", true, "vanity"),
        ["exp2-pf-jumpsuit-balcony"] = new("standing with one hand at about waist height and her chin turned slightly", Support: "window"),
        ["exp2-pf-satin-mirror"] = new("standing with one hand resting lightly on her hip and shoulders angled"),
        ["exp2-pf-jumpsuit-studio"] = new("sitting upright with ankles crossed and hands resting naturally beside her", true, "chaise-edge"),
        ["exp2-pf-camisole-window"] = new("sitting upright with her knees together and hands resting naturally in her lap", true, "bed"),
        ["exp2-pf-camisole-mirror"] = new("standing with gently turned shoulders and one hand resting at her waist"),
        ["exp2-pf-camisole-chaise"] = new("reclining with her upper body raised and hands relaxed beside her", true, "chaise"),
        ["exp2-pf-lace-window"] = new("standing with one hand resting lightly at her waist and her shoulders softly angled"),
        ["exp2-pf-lace-vanity"] = new("sitting upright with knees together and hands resting in her lap", true)
    };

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

    public static Pose SelectPose(PromptEngine engine, Selection selection)
    {
        var prefab = engine.FindPrefab(selection.PrefabId);
        var field = prefab.Pose switch { "{{idlePose}}" => "idlePose", "{{mascotPose}}" => "mascotPose", _ => null };
        if (field is null) return Prefabs.GetValueOrDefault(prefab.Id) ?? new(prefab.Pose);
        var options = field == "mascotPose" ? Mascot : Idle;
        return options.GetValueOrDefault(selection.Values.GetValueOrDefault(field) ?? "") ?? new(engine.OptionText(field, selection));
    }

    public static string FormatPose(Pose pose, PromptEngine engine, Selection selection, string background,
        string actor, bool mascotFramed, List<SceneIssue> issues)
    {
        var text = pose.Text;
        if (pose.Support is { } support)
        {
            var fixture = Fixtures[support];
            if (fixture.Backgrounds.Contains(background, StringComparer.Ordinal))
                text += ". " + char.ToUpperInvariant(fixture.Contact[0]) + fixture.Contact[1..];
            else
                issues.Add(new(SceneIssueKind.Inactive, actor + "/pose",
                    $"Pose contact '{support}' requires a compatible background: {string.Join(", ", fixture.Backgrounds)}. The independent body posture is used."));
        }
        if (pose.MascotEdge is { } edge && !mascotFramed)
            issues.Add(new(SceneIssueKind.Inactive, actor + "/pose",
                $"The pose's {edge} frame-edge placement requires the mascot format to target this participant. The independent body posture is used."));
        return PromptEngine.Tidy(engine.Expand(text, selection, null));
    }

    public static string Expression(PromptEngine engine, Selection selection, Pose pose, string actor, List<SceneIssue> issues)
    {
        var id = selection.Values.GetValueOrDefault("expression") ?? "";
        if (pose.EyesClosed && Wink(id))
        {
            issues.Add(new(SceneIssueKind.Inactive, actor + "/expression", $"'{id}' requires one eye open while the selected pose is asleep."));
            return "a faint relaxed smile";
        }
        if ((pose.EyesClosed || selection.Values.GetValueOrDefault("gaze") == "closed") &&
            ClosedEyeExpressions.TryGetValue(id, out var expression))
            return expression;
        return Text(engine, selection, "expression", Expressions);
    }

    public static string Gaze(PromptEngine engine, Selection selection, Pose pose, string actor, List<SceneIssue> issues)
    {
        var expression = selection.Values.GetValueOrDefault("expression");
        var id = selection.Values.GetValueOrDefault("gaze");
        if (pose.EyesClosed || expression is "happy" or "asleep")
        {
            if (id != "closed")
                issues.Add(new(SceneIssueKind.Inactive, actor + "/gaze", $"'{id}' is retained because the selected pose or expression closes both eyes."));
            return ""; // The pose or expression already implies eye closure.
        }
        if (id == "closed" && Wink(expression))
        {
            issues.Add(new(SceneIssueKind.Inactive, actor + "/gaze", "'closed' requires both eyes shut. The selected wink closes one eye."));
            return "";
        }
        return Text(engine, selection, "gaze", Gazes);
    }

    static bool Wink(string? expression) => expression is "wink" or "elegant-wink" or "exp2-amused-wink";

    public static Selection Appearance(Selection selection, string actor, List<SceneIssue> issues)
    {
        if (selection.Values.GetValueOrDefault("theme") != "streamer" || selection.Values.GetValueOrDefault("streamProp") != "rgb")
            return selection;
        issues.Add(new(SceneIssueKind.Inactive, actor + "/streamProp",
            "'rgb' is retained. It requires a declared streaming setup in the background."));
        var appearance = selection.Clone();
        appearance.Values["streamProp"] = "none";
        return appearance;
    }

    public static string SeparatePortableProps(string appearance) => appearance
        .Replace("a game controller held loosely in her hands", "a game controller as a personal prop", StringComparison.Ordinal)
        .Replace("a water bottle in one hand", "a water bottle as a personal prop", StringComparison.Ordinal);

    public static string Vibe(PromptEngine engine, Selection selection) => Text(engine, selection, "vibe", Vibes);

    static string Text(PromptEngine engine, Selection selection, string field, Dictionary<string, string> options) =>
        options.GetValueOrDefault(selection.Values.GetValueOrDefault(field) ?? "") ?? engine.OptionText(field, selection);
}
