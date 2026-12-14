using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatgirlsStudio.Core;
using CatgirlsStudio.Engine;

internal static class WeightedReplay
{
    public sealed record SavedRevisionFiles(string Domain, string Preferences, string Revision, string? ExpectedRank);

    public static int Run(IReadOnlyDictionary<string, byte[]> files, string input, string output, SavedRevisionFiles? saved = null)
    {
        var outputPath = Path.GetFullPath(output);
        var inputs = new[] { input, saved?.Domain, saved?.Preferences, saved?.ExpectedRank };
        if (inputs.Any(path => path is not null &&
            string.Equals(Path.GetFullPath(path), outputPath, StringComparison.OrdinalIgnoreCase)))
        {
            Console.Error.WriteLine("The replay report must use a different path from every input.");
            return 1;
        }

        try
        {
            using var engine = PackagedCatgirlEngine.Open(files, Path.Combine(AppContext.BaseDirectory, "catgirl-engine"));
            var bytes = File.ReadAllBytes(input);
            using var source = JsonDocument.Parse(bytes);
            var root = source.RootElement;
            object replay = saved is not null ? SavedRevision(engine.Weighted, root, saved)
                : root.TryGetProperty("fixture", out var fixture) ? Pilot(engine.Weighted, root, fixture)
                : Receipt(engine, root.TryGetProperty(StudioWeightedSelection.ReceiptKey, out var receipt) ? receipt : root);
            Write(output, new { status = "passed", inputSha256 = Digest(bytes),
                identity = engine.Identity, replay });
            return 0;
        }
        catch (Exception error)
        {
            Write(output, new { status = "failed", nativeStatus = (error as CatgirlEngineException)?.Status, error = error.ToString() });
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static object SavedRevision(StudioWeightedSelection weighted, JsonElement draft, SavedRevisionFiles paths)
    {
        var domainBytes = File.ReadAllBytes(paths.Domain);
        var preferenceBytes = File.ReadAllBytes(paths.Preferences);
        using var domain = JsonDocument.Parse(domainBytes);
        using var preferences = JsonDocument.Parse(preferenceBytes);
        var alternatives = domain.RootElement.ValueKind == JsonValueKind.Array
            ? domain.RootElement : domain.RootElement.GetProperty("alternatives");
        var request = JsonSerializer.SerializeToElement(new
        {
            alternatives,
            preferences = preferences.RootElement,
            preferenceRevision = paths.Revision
        });
        var rank = weighted.Rank(draft, request);
        string? expectedRankSha256 = null;
        if (paths.ExpectedRank is { } path)
        {
            var expectedBytes = File.ReadAllBytes(path);
            using var expected = JsonDocument.Parse(expectedBytes);
            Require(JsonElement.DeepEquals(rank, expected.RootElement), "The saved revision ranking or native explanation differs.");
            expectedRankSha256 = Digest(expectedBytes);
        }
        return new
        {
            domainSha256 = Digest(domainBytes), preferencesSha256 = Digest(preferenceBytes), expectedRankSha256, rank
        };
    }

    private static object Pilot(StudioWeightedSelection weighted, JsonElement source, JsonElement fixture)
    {
        var draft = fixture.GetProperty("draft");
        var request = fixture.GetProperty("request");
        var rank = weighted.Rank(draft, request);
        Require(rank.GetProperty("status").GetString() == "SAT" &&
            rank.GetProperty("ranking").EnumerateArray().Select(row => row.GetString()).SequenceEqual(["portrait", "landscape"]),
            "Pilot format ranking differs.");
        var oracle = source.GetProperty("exhaustiveOracle");
        var oracleRank = weighted.Rank(draft, WithAlternatives(request, oracle));
        Require(JsonElement.DeepEquals(oracleRank, oracle), "The exhaustive pilot explanations differ.");

        var seedRange = source.GetProperty("seedRange");
        var first = seedRange[0].GetInt32();
        var last = seedRange[1].GetInt32();
        var seeds = Enumerable.Range(first, last - first + 1).Select(seed => (ulong)seed).ToArray();
        var recorded = source.GetProperty("calibration");
        var sampling = new Dictionary<string, object>(StringComparer.Ordinal);
        var controls = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var mode in new[] { "low", "normal", "high", "chaos" })
        {
            var reference = recorded.GetProperty(mode);
            var samples = weighted.Sample(draft, StudioWeightedSelection.SamplingRequest(request, mode, seeds));
            Require(JsonElement.DeepEquals(samples.GetProperty("ranking"), rank.GetProperty("ranking")),
                $"{mode} changed the candidate ranking.");
            var draws = Draws(samples).EnumerateArray().ToArray();
            Require(draws.Select(row => row.GetProperty("seed").GetUInt64()).SequenceEqual(seeds), $"{mode} changed seed order.");
            var ids = draws.Select(row => row.GetProperty("id").GetString()!).ToArray();
            var counts = ids.CountBy(id => id).ToDictionary();
            Require(counts.Count == 2 && counts["portrait"] == reference.GetProperty("portraitDraws").GetInt32() &&
                counts["landscape"] == reference.GetProperty("landscapeDraws").GetInt32(), $"{mode} changed pilot draw counts.");
            var replay = reference.GetProperty("replay");
            var replaySeeds = replay.EnumerateArray().Select(row => row.GetProperty("seed").GetUInt64()).ToArray();
            var again = Draws(weighted.Sample(draft, StudioWeightedSelection.SamplingRequest(request, mode, replaySeeds)));
            Require(JsonElement.DeepEquals(again, replay), $"{mode} changed the recorded fixed-seed replay.");
            sampling.Add(mode, new { counts, drawIdBySeed = ids, fixedDraws = again, candidates = samples.GetProperty("candidates") });

            foreach (var format in new[] { "portrait", "landscape" })
            {
                var locked = Node(draft);
                locked["scene"]!["attributes"]!["format"] = format;
                locked["scene"]!["locks"] = new JsonArray(format == "portrait" ? "format" : "attributes.format");
                var result = weighted.Sample(Element(locked), StudioWeightedSelection.SamplingRequest(request, mode, replaySeeds));
                Require(Draws(result).GetArrayLength() == replaySeeds.Length &&
                    Draws(result).EnumerateArray().All(row => row.GetProperty("id").GetString() == format) &&
                    HasReason(result, "locked-choice"), $"{mode} did not preserve the {format} lock.");
                controls.Add($"locked-{format}-{mode}", result);
            }
        }

        var occupied = Node(draft);
        occupied["characters"]!["a"]!["pose"]!["prefabId"] = "brucos";
        foreach (var name in new[] { "occupiedHands", "allBlocked" })
        {
            var expected = source.GetProperty("controls").GetProperty(name);
            var actual = weighted.Sample(Element(occupied),
                StudioWeightedSelection.SamplingRequest(WithAlternatives(request, expected), "chaos", [0, 1]));
            Require(actual.GetProperty("status").GetString() == (name == "allBlocked" ? "UNSAT" : "SAT") &&
                actual.GetProperty("candidates").EnumerateArray().Any(row => row.GetProperty("diagnostics").EnumerateArray()
                    .Any(issue => issue.GetProperty("code").GetString() == "activity-hands-occupied-by-pose")) &&
                Draws(actual).GetArrayLength() == (name == "allBlocked" ? 0 : 2) &&
                Draws(actual).EnumerateArray().All(row => row.GetProperty("id").GetString() == "plain"),
                $"The {name} control differs.");
            controls.Add(name, actual);
        }

        var old = Node(request);
        old["preferenceRevision"] = "stale-revision";
        var rejectedRevision = Reject(() => weighted.Rank(draft, Element(old)), 1);
        var wrongCatalog = "sha256:" + new string('0', 64);
        var staleDraft = Node(draft);
        staleDraft["catalogRef"] = wrongCatalog;
        var rejectedDraftCatalog = Reject(() => weighted.Rank(Element(staleDraft), request), 4);
        var stalePreferences = Node(request);
        stalePreferences["preferences"]!["catalogRef"] = wrongCatalog;
        var rejectedPreferenceCatalog = Reject(() => weighted.Rank(draft, Element(stalePreferences)), 4);
        return new { fixture, rank, oracleRank, firstSeed = first, lastSeed = last, sampling, controls,
            rejectedRevision, rejectedDraftCatalog, rejectedPreferenceCatalog };
    }

    private static object Receipt(PackagedCatgirlEngine engine, JsonElement receipt)
    {
        Require(receipt.GetProperty("schemaVersion").GetString() == "catgirl.studio-weighted-replay/1" &&
            receipt.GetProperty("sdkId").GetString() == engine.Identity.SdkId &&
            receipt.GetProperty("catalogRef").GetString() == engine.Identity.CatalogRef, "The replay receipt requires its original SDK and catalog.");
        var draft = receipt.GetProperty("draft");
        var request = receipt.GetProperty("request");
        var result = engine.Weighted.Sample(draft, request);
        var ranked = Node(request);
        ranked.Remove("seeds");
        ranked.Remove("temperature");
        var rank = engine.Weighted.Rank(draft, Element(ranked));
        var draw = Draws(result).EnumerateArray().Single();
        Require(draw.GetProperty("seed").GetUInt64() == receipt.GetProperty("seed").GetUInt64() &&
            draw.GetProperty("id").GetString() == receipt.GetProperty("selectedId").GetString() &&
            result.GetProperty("sampling").GetProperty("mode").GetString() == receipt.GetProperty("temperature").GetString() &&
            JsonElement.DeepEquals(result.GetProperty("preferenceRevision"), receipt.GetProperty("preferenceRevision")),
            "The recorded Studio draw does not replay.");
        return new { receipt, rank, result };
    }

    private static JsonElement WithAlternatives(JsonElement request, JsonElement result)
    {
        var options = Node(request);
        options["alternatives"] = JsonSerializer.SerializeToNode(result.GetProperty("candidates").EnumerateArray()
            .Select(row => new { id = row.GetProperty("id"), assignments = row.GetProperty("assignments") }).ToArray());
        return Element(options);
    }

    private static bool HasReason(JsonElement result, string code) => result.GetProperty("candidates").EnumerateArray()
        .Any(row => row.GetProperty("reasons").EnumerateArray().Any(reason => reason.GetProperty("code").GetString() == code));
    private static JsonElement Draws(JsonElement result) => result.GetProperty("sampling").GetProperty("draws");
    private static JsonObject Node(JsonElement value) => JsonNode.Parse(value.GetRawText())!.AsObject();
    private static JsonElement Element(JsonObject value) => JsonSerializer.SerializeToElement(value);
    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static object Reject(Func<JsonElement> call, uint status)
    {
        try { call(); }
        catch (CatgirlEngineException error) when (error.Status == status)
        {
            return new { error.Status, error.Message };
        }
        throw new InvalidDataException($"The SDK accepted an input that should return status {status}.");
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    private static void Write(string output, object report) => File.WriteAllText(output, JsonSerializer.Serialize(report, SceneDraft.Json));
}
