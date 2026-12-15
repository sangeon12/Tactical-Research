using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class ItemPriority
{
    private static JsonArray NormalizeItemRecommendations(
        JsonArray? source, string category, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        for (var index = 0; index < source.Count; index++)
        {
            var value = source[index];
            var item = MetaDeckReferences.MapReference(value is JsonObject obj ? obj["item"] ?? value : value,
                "item", deckId, references, reported,
                $"ItemPriority.champions.{category}[{index}]");
            if (item is not null)
                result.Add(item);
        }
        return result;
    }

    private static JsonArray NormalizeDeckItems(
        JsonArray? source, string kind, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported,
        bool includeWearers, string fieldContext)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        for (var recommendationIndex = 0; recommendationIndex < source.Count; recommendationIndex++)
        {
            if (source[recommendationIndex] is not JsonObject recommendation)
                continue;
            var items = recommendation["items"] as JsonArray;
            if (items is null)
                items = new JsonArray(recommendation["item"]?.DeepClone());
            for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
            {
                var item = items[itemIndex];
                if (item is null)
                    continue;
                var itemId = MetaDeckReferences.MapReference(item, kind, deckId, references, reported,
                    $"{fieldContext}[{recommendationIndex}].items[{itemIndex}]");
                if (itemId is null)
                    continue;
                if (includeWearers && recommendation["wearers"] is JsonArray wearers)
                {
                    var championIds = MetaDeckReferences.NormalizeReferenceArray(wearers, "champion",
                        references, deckId, reported, "unit");
                    result.Add(new JsonObject { ["itemId"] = itemId, ["championIds"] = championIds });
                }
                else if (includeWearers)
                {
                    result.Add(itemId);
                }
                else if (recommendation["unit"] is JsonNode unit)
                {
                    result.Add(new JsonObject
                    {
                        ["artifactId"] = itemId,
                        ["championId"] = MetaDeckReferences.MapReference(unit, "champion", deckId, references, reported)
                    });
                }
                else
                {
                    result.Add(itemId);
                }
            }
        }
        return result;
    }

    internal static JsonObject BuildEntry(
        string deckId, JsonObject guide,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var priorities = guide["itemPriority"] as JsonArray
            ?? throw new InvalidDataException($"메타 덱 아이템 우선순위 누락: {deckId}");
        if (priorities.Count == 0)
            throw new InvalidDataException($"메타 덱 아이템 우선순위가 비어 있음: {deckId}");
        var champions = new JsonArray();
        foreach (var entry in priorities)
        {
            if (entry is not JsonObject priority || priority["unit"]?["key"] is null)
                throw new InvalidDataException($"아이템 우선순위 챔피언 누락: {deckId}");
            foreach (var category in new[] { "core", "important", "optional", "artifact", "radiant" })
            {
                if (priority[category] is not JsonArray)
                    throw new InvalidDataException($"메타 덱 배열 누락: {category}");
            }
            var champion = new JsonObject
            {
                ["championId"] = MetaDeckReferences.MapReference(priority["unit"], "champion", deckId, references, reported)
            };
            MetaDeckReferences.CopyScalar(champion, "priority", priority["priority"]);
            foreach (var category in new[] { "core", "important", "optional", "artifact", "radiant" })
            {
                var ids = NormalizeItemRecommendations(priority[category] as JsonArray,
                    category, deckId, references, reported);
                if (ids.Count > 0)
                    champion[category] = ids;
            }
            champions.Add(champion);
        }

        var result = new JsonObject
        {
            ["deckId"] = deckId,
            ["champions"] = champions
        };
        var emblems = NormalizeDeckItems(guide["emblems"] as JsonArray, "item",
            deckId, references, reported, true, "ItemPriority.emblems");
        if (emblems.Count > 0)
        {
            if (emblems.All(item => item is JsonValue))
                result["emblemIds"] = emblems;
            else
                result["emblems"] = emblems;
        }
        var artifacts = NormalizeDeckItems(guide["artifacts"] as JsonArray, "item",
            deckId, references, reported, false, "ItemPriority.artifacts");
        if (artifacts.Count > 0)
            result["artifactRecommendations"] = artifacts;
        return result;
    }
}