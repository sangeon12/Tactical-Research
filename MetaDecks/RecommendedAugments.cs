using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class RecommendedAugments
{
    internal static JsonObject BuildEntry(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var augments = new JsonObject();
        var output = new JsonObject
        {
            ["deckId"] = deckId,
            ["augments"] = augments
        };
        var tiers = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["S"] = 3,
            ["A"] = 2,
            ["B"] = 1
        };
        foreach (var (tier, rank) in tiers)
        {
            if (!data.TryGetPropertyValue(tier, out var entry)
                || MetaDeckReferences.Resolve(entry, rows, post: true) is not JsonArray group)
                throw new InvalidDataException($"메타 덱 추천 증강체 그룹 형식 오류 ({deckId}, {tier}).");
            foreach (var augment in group)
            {
                var reference = MetaDeckReferences.ReadPostReference(augment, rows, "추천 증강체", deckId);
                var mapped = MetaDeckReferences.MapReference(reference, "augment", deckId, references, reported,
                    "recommendedAugments." + tier);
                var id = mapped is JsonValue mappedValue && mappedValue.TryGetValue<string>(out var mappedId)
                    ? mappedId
                    : mapped?["unmappedSourceId"]?.GetValue<string>()
                        ?? throw new InvalidDataException($"메타 덱 추천 증강체 ID 누락 ({deckId}, {tier}).");
                if (!augments.TryGetPropertyValue(id, out var currentInfo)
                    || tiers[currentInfo!["tier"]!.GetValue<string>()] < rank)
                    augments[id] = new JsonObject { ["tier"] = tier };
            }
        }
        var augmentCount = augments.Count;
        Console.WriteLine($"[SUCCESS] 메타 덱 추천 증강체 파싱 ({deckId}, 증강체 {augmentCount}개)");
        return output;
    }
}