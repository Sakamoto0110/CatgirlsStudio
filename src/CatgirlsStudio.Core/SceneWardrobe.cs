namespace CatgirlsStudio.Core;

public sealed partial class OutfitEngine
{
    // Work from the active pieces. A saved jacket in an inactive slot cannot supply a lapel.
    internal string LapelGesture(Selection appearance, string original)
    {
        var worn = State(appearance);
        if (worn.Any(x => (x.Slot.Id, x.Piece.Id) is ("outer", "blazer" or "trench") or
            ("full", "blazer" or "detective"))) return original;
        var gesture = worn.Any(x => x.Slot.Id == "full" && x.Piece.Id == "office")
            ? "adjusting the bow at her collar" : "raised near her collarbone";
        return $"standing in three-quarter view with one hand {gesture} and the other resting naturally at her side";
    }

    // Cropping is a rendering concern. The full selection still supplies garment coverage
    // instructions, receipts and subsequent views. Never edit a finished prompt.
    internal string FramedOutfit(Selection appearance, string crop)
    {
        var view = bridge.Inspect(appearance);
        var items = new List<string>();
        foreach (var row in State(view))
        {
            var slot = row.Slot.Id;
            if (slot == "feet" || (crop != "knees" && slot == "legs")) continue;
            if (crop is "portrait" or "waist" && slot is "bottom" or "underBottom") continue;
            var wording = slot == "full" ? FramedSet(row.Piece, crop) : null;
            var part = PromptEngine.Tidy(PieceText(slot, row.Piece, appearance, view, wording));
            if (part.Length > 0) items.Add(part);
        }
        return items.Count < 2 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
    }

    static string? FramedSet(Piece piece, string crop)
    {
        if (crop is "knees" or "closeabove")
        {
            foreach (var suffix in new[] { "; her legs and feet are bare", "; her lower legs and feet are bare",
                " and chunky sneakers", " and rubber boots", " and sturdy hiking boots", " and sneakers" })
                if (piece.En.EndsWith(suffix, StringComparison.Ordinal)) return piece.En[..^suffix.Length];
            return piece.Id switch
            {
                "exp2-resort-linen" => "an opaque {main} linen cropped top with broad straps and matching high-waisted shorts under an open {accent} linen shirt",
                "exp2-resort-romper" => "an opaque {main} linen romper with a fitted waist, a {accent} belt and tailored shorts",
                "exp2-resort-wrap" => "an opaque {main} halter top and matching midi wrap skirt with a securely overlapping front and a {accent} waist tie",
                "exp2-evening-satin" => "an opaque lined {main} satin midi dress with a draped neckline and a side slit ending above the knee",
                "exp2-evening-jumpsuit" => "an opaque tailored {main} evening jumpsuit with an open back ending above the waist and a {accent} waist belt",
                _ => null
            };
        }
        return piece.Id switch
        {
            "cardigan" => "a cozy oversized {main} cardigan over a high-necked {accent} T-shirt",
            "hoodie" or "theme-streamer" => "an oversized {main} hoodie with cat-ear details on the hood",
            "turtleneck" => "a soft {main} turtleneck sweater",
            "pajamas" => "a cozy {main} pajama top with a {accent} cat-paw pattern",
            "street" => "an oversized {main} bomber jacket over a {accent} hoodie",
            "raincoat" => "a glossy {main} raincoat with the hood down over a {accent} sweater",
            "office" => "a {main} blouse with a soft bow at the collar",
            "sporty" => "a zipped-up {main} track jacket",
            "librarian" => "a {main} knit cardigan over a cream blouse with a {accent} bow at the high collar",
            "baker" => "a long-sleeved {main} baker's jacket with a {accent} neckerchief",
            "gardener" => "loose {main} denim overalls over a {accent} gingham shirt",
            "painter" => "a {main} painter's smock over a {accent} striped top",
            "detective" => "a {main} trench coat over a {accent} turtleneck sweater",
            "shrine" => "a white long-sleeved kimono top and a {accent} ribbon in her hair",
            "explorer" => "a {main} field jacket over a {accent} long-sleeved shirt",
            "sailor" => "a {main} sailor uniform with a wide striped collar and {accent} neckerchief",
            "blazer" => "a {main} blazer with an emblem over a white collared shirt with a {accent} ribbon",
            "schoolvest" => "a {main} knit vest over a white collared shirt with a {accent} ribbon",
            "schoolcardigan" or "theme-nerdy" => "an oversized {main} cardigan over a white collared shirt with a {accent} ribbon",
            "gym" or "theme-sporty" => "a zipped-up {main} track jacket with {accent} stripes",
            "cropjamas" => "a short-sleeved {main} pajama top with {accent} piping",
            "camijamas" => "a soft cotton {main} camisole with thin straps",
            "cropsweats" => "a cozy {main} hoodie",
            "tankjamas" => "a loose {main} tank top",
            "nightie" => "a soft cotton {main} nightgown with thin straps",
            "nightiesleeve" => "a loose cotton {main} nightgown with puffed short sleeves and a rounded collar",
            "nightiecardigan" => "a soft cotton {main} nightgown under a loose {accent} knit cardigan",
            "lounge" => "an oversized {main} sweatshirt worn properly on both shoulders",
            "theme-idol" => "a frilly {main} stage outfit with a high collar, puffed sleeves and {accent} ribbons",
            "theme-gothic" => "a modest {main} gothic dress with black lace trim and a high collar",
            "theme-magical" => "a modest {main} and {accent} dress with puffed sleeves and a bow at the high collar",
            "theme-pastel" => "an oversized pastel {main} hoodie with cloud and star prints",
            "exp2-bikini-classic" => "a lined opaque {main} triangle bikini top with secure straps",
            "exp2-bikini-halter" => "a lined opaque {main} halter bikini top with {accent} edging",
            "exp2-bikini-bandeau" => "an opaque {main} bandeau bikini top with a {accent} center knot",
            "exp2-bikini-highwaist" => "a fully lined opaque {main} balconette bikini top",
            "exp2-bikini-sport" => "an opaque lined scoop-neck {main} athletic bikini top",
            "exp2-bikini-asymmetric" => "an opaque one-shoulder {main} bikini top with a {accent} strap detail",
            "exp2-bikini-builder" => "a lined opaque {main} swimsuit top, {exp2SwimTopCut} in {exp2SwimFinish} with {accent} edging",
            "exp2-swimsuit-scoop" => "an opaque {main} swimsuit with a scoop neckline and {accent} piping",
            "exp2-swimsuit-racer" => "an opaque {main} racerback swimsuit with {accent} athletic panels",
            "exp2-swimsuit-back" => "an opaque {main} swimsuit with a {accent} halter strap",
            "exp2-swimsuit-cutout" => "an opaque {main} swimsuit with {accent} edging",
            "exp2-tankini" => "an opaque lined {main} tankini top",
            "exp2-swim-sarong" => "a fully lined opaque {main} bikini top with standard coverage",
            "exp2-resort-linen" => "an opaque {main} linen top with broad straps under an open {accent} linen shirt",
            "exp2-resort-romper" => "an opaque {main} linen romper",
            "exp2-resort-wrap" => "an opaque {main} halter top",
            "exp2-evening-satin" => "an opaque lined {main} satin dress with a draped neckline",
            "exp2-evening-jumpsuit" => "an opaque tailored {main} evening jumpsuit with an open back",
            "exp2-lounge-satin" => "an opaque lined {main} satin camisole with small {accent} piping details",
            "exp2-lined-lace-set" => "a fully lined opaque {main} lace bralette under a loose {accent} satin robe",
            _ => null
        };
    }
}
