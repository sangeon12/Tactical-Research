using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class RecommendedAugments
{
    internal static JsonObject BuildEntry(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var output = new JsonObject { ["deckId"] = deckId };
        foreach (var (tier, entry) in data)
        {
            if (tier == "deckId")
                continue;
            if (tier is not ("S" or "A" or "B") || MetaDeckReferences.Resolve(entry, rows, post: true) is not JsonArray group)
                throw new InvalidDataException($"메타 덱 추천 증강체 그룹 형식 오류 ({deckId}, {tier}).");
            var ids = new JsonArray();
            foreach (var augment in group)
            {
                var reference = MetaDeckReferences.ReadPostReference(augment, rows, "추천 증강체", deckId);
                ids.Add(MetaDeckReferences.MapReference(reference, "augment", deckId, references, reported,
                    "recommendedAugments." + tier));
            }
            output.Add(tier, ids);
        }
        if (!output.ContainsKey("S") || !output.ContainsKey("A") || !output.ContainsKey("B"))
            throw new InvalidDataException($"메타 덱 추천 증강체 그룹 누락 ({deckId}).");
        var augmentCount = output.Where(entry => entry.Key != "deckId")
            .Sum(entry => entry.Value?.AsArray().Count ?? 0);
        Console.WriteLine($"[SUCCESS] 메타 덱 추천 증강체 파싱 ({deckId}, 그룹 {output.Count - 1}개, 증강체 {augmentCount}개)");
        return output;
    }
}