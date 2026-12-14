using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.Core;

internal static class Expansion02Checks
{
    public static void Run(PromptEngine engine, OutfitEngine outfit, string outfitsJson, List<string> problems)
    {
        void Check(string test, bool passed)
        {
            if (!passed) problems.Add($"expansion 02: {test}");
        }

        Selection Select(params (string Key, string Id)[] values)
        {
            var selection = engine.DefaultSelection();
            foreach (var (key, id) in values) selection.Values[key] = id;
            return selection;
        }

        string Rule(Selection s) => outfit.Text(OutfitEngine.ModestyVar, s);
        string Wear(Selection s) => engine.Expand("{{outfit}}", s, null);
        SlotState Slot(string id, Selection s) => outfit.State(s).Single(row => row.Slot.Id == id);
        bool Hidden(OutfitEngine consumer, Selection s, params string[] slots) =>
            consumer.State(s).All(row => !slots.Contains(row.Slot.Id));

        var ready = Select(("outfit.legs", "thighhigh"), ("outfit.feet", "loafers"));
        var legacy = engine.Build(ready).Text;
        Check("legacy ready/default", legacy.Contains(outfit.Modesty["default"]) && legacy.Contains("thigh-high socks") && legacy.Contains("loafers"));
        ready.Values["outfit.full"] = "camijamas";
        Check("legacy ready/relaxed", Rule(ready) == outfit.Modesty["relaxed"]);
        const string presentation = "{{pose}} | {{expression}} | {{vibe}}";
        var beforePresentation = engine.Expand(presentation, ready, null);
        ready.Values["outfit.full"] = "exp2-bikini-classic";
        var swim = engine.Build(ready).Text;
        Check("ready swimwear owns legwear and shoes", Hidden(outfit, ready, "legs", "feet") &&
            !swim.Contains("thigh-high socks") && !swim.Contains("loafers") &&
            swim.Contains(outfit.Modesty["swimwear"]) && !swim.Contains(outfit.Modesty["default"]) &&
            engine.Expand(presentation, ready, null) == beforePresentation);
        ready.Values["outfit.full"] = "cardigan";
        Check("ready restores covered choices", engine.Build(ready).Text == legacy);

        var layers = Select(("outfit.mode", "pieces"), ("outfit.top", "exp2-swim-top"), ("outfit.bottom", "exp2-swim-bottom"),
            ("outfit.underTop", "softbra"), ("outfit.underBottom", "briefs"));
        var layerParts = outfit.Parts(OutfitEngine.Var, layers);
        Check("split swimwear covers underwear and keeps both profile owners", Hidden(outfit, layers, "underTop", "underBottom") &&
            layers.Values["outfit.underTop"] == "softbra" && layers.Values["outfit.underBottom"] == "briefs" &&
            !Wear(layers).Contains("cotton") && layerParts.Where(p => p.EditInstruction?.Contains(outfit.Modesty["swimwear"]) == true)
                .Select(p => p.Key).SequenceEqual(["outfit.top", "outfit.bottom"]));

        var mixed = Select(("outfit.mode", "pieces"), ("outfit.bottom", "pleated"), ("outfit.bottom.skirtLength", "midi"),
            ("outfit.full", "exp2-bikini-classic"), ("outfit.bottom.color", "lavender"));
        var legacyPieces = engine.Build(mixed).Text;
        var skirtText = outfit.Parts(OutfitEngine.Var, mixed).Single(p => p.Key == "outfit.bottom").Text;
        var sweaterText = outfit.Parts(OutfitEngine.Var, mixed).Single(p => p.Key == "outfit.top").Text;
        Check("inactive full profile stays dormant", Hidden(outfit, mixed, "full") && Rule(mixed) == outfit.Modesty["default"] &&
            !legacyPieces.Contains(outfit.Modesty["swimwear"]) && !legacyPieces.Contains("triangle bikini"));
        mixed.Values["outfit.top"] = "exp2-satin-cami";
        var cami = engine.Build(mixed).Text;
        Check("camisole keeps the selected skirt and its properties", cami.Contains(PromptEngine.Tidy(skirtText)) &&
            cami.Contains(outfit.Modesty["intimate-fashion"]) && !cami.Contains(outfit.Modesty["default"]) &&
            !Wear(mixed).Contains("shorts") && !Wear(mixed).Contains("bikini"));
        mixed.Values["outfit.top"] = "oversizedsweater";
        mixed.Values["outfit.bottom"] = "exp2-swim-bottom";
        Check("bottom swimwear leaves the legacy sweater intact", Wear(mixed).Contains(PromptEngine.Tidy(sweaterText)) &&
            Rule(mixed).StartsWith("Apply these instructions only to the selected bottom.") &&
            !Rule(mixed).Contains(outfit.Modesty["default"]));

        var before = mixed.Clone();
        mixed.Values["outfit.top"] = "exp2-fashion-bustier";
        mixed.Values["outfit.top.pattern"] = "polka";
        mixed.Values["outfit.bottom"] = "exp2-linen-shorts";
        var top = Slot("top", mixed);
        var bottom = Slot("bottom", mixed);
        var rule = Rule(mixed);
        Check("explicit profiles remain tied to their slots", top.Piece.ModestyProfile == "intimate-fashion" &&
            bottom.Piece.ModestyProfile == "resort" &&
            rule.Contains("selected top. " + outfit.Modesty["intimate-fashion"]) &&
            rule.Contains("selected bottom. " + outfit.Modesty["resort"]));
        Check("null removes an inherited property without erasing stored input", top.Props.All(p => p.Key != "pattern") &&
            mixed.Values["outfit.top.pattern"] == "polka");
        var quick = engine.EditRequest(before, mixed);
        Check("quick edit carries instructions only on the changed piece",
            quick.Changes.Any(c => c.Slot == "outfit.top" && c.After.Contains(outfit.Modesty["intimate-fashion"])) &&
            quick.Changes.Any(c => c.Slot == "outfit.bottom" && c.After.Contains(outfit.Modesty["resort"])) &&
            !quick.Text.Contains(outfit.Modesty["swimwear"]));

        var builder = Select(("outfit.full", "exp2-bikini-builder"), ("accentColor", "#7FB3D5"),
            ("outfit.full.exp2SwimTopCut", "exp2-bandeau"), ("outfit.full.exp2SwimBottomCut", "exp2-high-waist"),
            ("outfit.full.exp2SwimFinish", "exp2-ribbed"));
        var swimProps = Slot("full", builder).Props;
        Check("swim builder inherits base colors and renders all three local properties",
            swimProps.Select(p => p.Key).ToHashSet().SetEquals(["main", "accent", "exp2SwimTopCut", "exp2SwimBottomCut", "exp2SwimFinish"]) &&
            Wear(builder).Contains("(#7FB3D5)") && RendersSelectedProperties("full", builder, swimProps));
        var evening = Select(("outfit.mode", "dress"), ("outfit.dress", "exp2-evening-builder"),
            ("outfit.dress.exp2EveningFabric", "exp2-velvet"), ("outfit.dress.exp2EveningNeckline", "exp2-cowl"),
            ("outfit.dress.exp2EveningHem", "exp2-ankle"));
        var eveningProps = Slot("dress", evening).Props;
        Check("evening builder renders all three local properties",
            eveningProps.Select(p => p.Key).ToHashSet().SetEquals(["color", "pattern", "exp2EveningFabric", "exp2EveningNeckline", "exp2EveningHem"]) &&
            RendersSelectedProperties("dress", evening, eveningProps) && Rule(evening).Contains(outfit.Modesty["evening"]));

        bool RendersSelectedProperties(string slot, Selection s, IEnumerable<PieceProp> props)
        {
            var built = engine.Build(s).Text;
            return props.Where(p => p.Key.StartsWith("exp2")).All(p =>
                s.Values[$"outfit.{slot}.{p.Key}"] == outfit.PropValue(slot, p, s) &&
                built.Contains(p.Options.Single(o => o.Id == s.Values[$"outfit.{slot}.{p.Key}"]).En));
        }

        var allowed = Select(("outfit.mode", "pieces"), ("outfit.top", "buildblouse"), ("outfit.top.fabric", "wool"));
        var blouse = Slot("top", allowed);
        var fabric = blouse.Props.Single(p => p.Key == "fabric");
        Check("allow rejects an unavailable value", fabric.Options.All(o => o.Id != "wool") &&
            outfit.PropValue("top", fabric, allowed) == "cotton");

        var variant = JsonNode.Parse(outfitsJson)!;
        JsonNode VariantPiece(string slot, string id) =>
            variant["slots"]![slot]!["pieces"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == id)!;
        var coveredBra = VariantPiece("underTop", "softbra");
        coveredBra["covers"] = new JsonArray("top");
        coveredBra["modestyProfile"] = "resort";
        var variantBuilder = VariantPiece("full", "exp2-bikini-builder");
        variantBuilder["props"]!["exp2SwimFinish"]!["fixed"] = "exp2-pique";
        variantBuilder["en"] = variantBuilder["en"]!.GetValue<string>() + " with {{accentColor}} piping";
        VariantPiece("feet", "loafers")["modestyProfile"] = "swimwear";
        var variantOutfit = new OutfitEngine(engine.Catalog, variant.ToJsonString(), engine.StudioGraph);
        var variantEngine = new PromptEngine(engine.Catalog, variantOutfit, engine.StudioGraph);
        var reciprocal = variantEngine.Build(layers).Text;
        Check("reciprocal coverage hides both pieces after collecting covers", Hidden(variantOutfit, layers, "underTop", "top") &&
            !reciprocal.Contains("cotton bra") && !reciprocal.Contains("swim top") && !reciprocal.Contains(outfit.Modesty["resort"]) &&
            layers.Values["outfit.top"] == "exp2-swim-top" && layers.Values["outfit.underTop"] == "softbra");
        Check("footwear cannot give the ready outfit its profile", variantOutfit.Text(OutfitEngine.ModestyVar, ready) == outfit.Modesty["default"]);
        var variantText = variantEngine.Build(builder).Text;
        var fixedFinish = variantOutfit.State(builder).Single().Props.Single(p => p.Key == "exp2SwimFinish");
        Check("fixed wins and double braces reach the catalog", !fixedFinish.Editable &&
            variantOutfit.PropValue("full", fixedFinish, builder) == "exp2-pique" && variantText.Contains("(#7FB3D5) piping"));
        coveredBra["modestyProfile"] = "unknown-profile";
        var rejected = false;
        try { _ = new OutfitEngine(engine.Catalog, variant.ToJsonString(), engine.StudioGraph); }
        catch (InvalidDataException e) { rejected = e.Message.Contains("underTop/softbra") && e.Message.Contains("unknown-profile"); }
        Check("catalog with an unresolved profile is rejected", rejected);

        string[] sceneFields = ["sceneLighting", "coastalWeather", "beachProps"];
        var scene = Select(("background", "exp2-beach-white"));
        var neutral = engine.Build(scene);
        Check("neutral beach values emit clean text and reach all three fields", sceneFields.All(neutral.Used.Contains) &&
            !neutral.Text.Contains("Lighting:") && !neutral.Text.Contains("Coastal conditions:") && !neutral.Text.Contains("Scene prop:") &&
            !neutral.Text.Contains(PromptEngine.EmptyMarker) && !neutral.Text.Contains("{{"));
        scene.Values["sceneLighting"] = "exp2-light-golden";
        scene.Values["coastalWeather"] = "exp2-weather-breeze";
        scene.Lists["beachProps"] = ["exp2-prop-board", "exp2-prop-paddleboard"];
        var beach = engine.Build(scene);
        Check("beach recursively expands all chosen scene fields", beach.Text.Contains("Lighting: low warm golden sunlight") &&
            beach.Text.Contains("Coastal conditions: a light sea breeze") && beach.Text.Contains("a paddleboard"));
        using var importedScene = JsonDocument.Parse(scene.ToJson().ToJsonString());
        Check("core import preserves distinct known IDs despite a shared picker slot",
            Selection.FromJson(importedScene.RootElement, engine).Lists["beachProps"].SequenceEqual(scene.Lists["beachProps"]));
        scene.Values["background"] = "exp2-pool-infinity";
        var pool = engine.Build(scene);
        Check("pool exposes lighting only and preserves unreachable choices",
            sceneFields.Where(pool.Used.Contains).SequenceEqual(["sceneLighting"]) && pool.Text.Contains("golden sunlight") &&
            !pool.Text.Contains("sea breeze") && !pool.Text.Contains("paddleboard") && scene.Lists["beachProps"].Count == 2);
        scene.Values["background"] = "bedroom";
        Check("legacy backgrounds do not reach the added fields", !sceneFields.Any(engine.Build(scene).Used.Contains));

        builder.Values["outfit.top"] = "exp2-off-shoulder";
        builder.Values["outfit.dress"] = "exp2-off-shoulder";
        using var exported = JsonDocument.Parse(builder.ToJson().ToJsonString());
        var roundTrip = Selection.FromJson(exported.RootElement, engine);
        Check("round-trip keeps new builder values and slot-scoped piece IDs",
            engine.Build(roundTrip).Text == engine.Build(builder).Text &&
            outfit.PieceIn("top", roundTrip).Pt != outfit.PieceIn("dress", roundTrip).Pt &&
            roundTrip.Values["outfit.top"] == "exp2-off-shoulder" && roundTrip.Values["outfit.dress"] == "exp2-off-shoulder");
        using var oldSave = JsonDocument.Parse("""{"prefabId":"idle","values":{"outfit":"camijamas","mainColor":"lavender","accessory":"glasses"}}""");
        var restored = Selection.FromJson(oldSave.RootElement, engine);
        Check("legacy alias, color and scalar accessory are still imported",
            restored.Values["outfit.full"] == "camijamas" && restored.Values["outfit.full.main"] == "lavender" &&
            restored.Lists["accessory"].SequenceEqual(["glasses"]) && Rule(restored) == outfit.Modesty["relaxed"]);
    }
}
