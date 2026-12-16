using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class DeckItemEvaluation
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task CollectAsync()
    {
        var metaDecksPath = Path.Combine("TFT-Data", "MetaDecks");
        var itemsPath = Path.Combine("TFT-Data", "Items", "Combination");
        var itemPriorityPath = Path.Combine(metaDecksPath, "ItemPriority.json");
        var combinationsPath = Path.Combine(itemsPath, "Combinations.json");
        var componentsPath = Path.Combine(itemsPath, "Components.json");

        var itemPriority = JsonNode.Parse(await File.ReadAllTextAsync(itemPriorityPath))?.AsArray()
            ?? throw new InvalidDataException($"메타 덱 아이템 우선순위 배열 누락: {itemPriorityPath}");
        var combinations = JsonNode.Parse(await File.ReadAllTextAsync(combinationsPath))?.AsArray()
            ?? throw new InvalidDataException($"조합 아이템 배열 누락: {combinationsPath}");
        var components = JsonNode.Parse(await File.ReadAllTextAsync(componentsPath))?.AsArray()
            ?? throw new InvalidDataException($"기본 아이템 배열 누락: {componentsPath}");

        var componentIds = components.OfType<JsonObject>()
            .Select(item => ReadString(item, "id"))
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);
        var recipes = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var item in combinations.OfType<JsonObject>())
        {
            var itemId = ReadString(item, "id");
            if (itemId is null || item["componentIds"] is not JsonArray recipe
                || recipe.Count != 2
                || recipe.Any(component => component is not JsonValue value
                    || !value.TryGetValue<string>(out var id)
                    || !componentIds.Contains(id)))
                continue;

            recipes[itemId] = recipe;
        }

        var output = new JsonArray();
        foreach (var deck in itemPriority.OfType<JsonObject>())
        {
            var deckId = ReadString(deck, "deckId");
            if (deckId is null)
                continue;

            var coreRequirements = new JsonArray();
            var itemGroups = new JsonObject
            {
                ["priority1"] = new JsonArray(),
                ["priority2"] = new JsonArray(),
                ["priority3"] = new JsonArray(),
                ["priority4"] = new JsonArray(),
                ["priority5"] = new JsonArray()
            };
            var componentIndex = new JsonObject();
            var categories = new[]
            {
                ("core", "priority1"),
                ("important", "priority2"),
                ("optional", "priority3"),
                ("artifact", "priority4"),
                ("radiant", "priority5")
            };

            foreach (var champion in (deck["champions"] as JsonArray)?.OfType<JsonObject>()
                ?? Enumerable.Empty<JsonObject>())
            {
                var championId = ReadString(champion, "championId");
                if (championId is null)
                    continue;

                var coreItems = champion["core"] as JsonArray;
                if (coreItems is { Count: > 0 })
                {
                    coreRequirements.Add(new JsonObject
                    {
                        ["championId"] = championId,
                        ["count"] = coreItems.Count
                    });
                }

                foreach (var (category, priority) in categories)
                {
                    if (champion[category] is not JsonArray items)
                        continue;

                    var group = (JsonArray)itemGroups[priority]!;
                    foreach (var value in items)
                    {
                        var itemId = value is JsonValue scalar && scalar.TryGetValue<string>(out var id)
                            ? id
                            : null;
                        if (itemId is null)
                            continue;

                        var itemEntry = new JsonObject
                        {
                            ["ref"] = itemId,
                            ["championId"] = championId,
                            ["itemId"] = itemId,
                            ["components"] = recipes.TryGetValue(itemId, out var recipe)
                                ? recipe.DeepClone()
                                : null,
                            ["slotId"] = null
                        };
                        group.Add(itemEntry);

                        if (!recipes.TryGetValue(itemId, out recipe))
                            continue;
                        foreach (var component in recipe)
                        {
                            var componentId = component!.GetValue<string>();
                            if (componentIndex[componentId] is not JsonArray references)
                            {
                                references = new JsonArray();
                                componentIndex[componentId] = references;
                            }
                            references.Add(itemId);
                        }
                    }
                }
            }

            output.Add(new JsonObject
            {
                ["deckId"] = deckId,
                ["coreRequirement"] = coreRequirements,
                ["itemGroups"] = itemGroups,
                ["componentIndex"] = componentIndex
            });
        }

        var outputPath = Path.Combine(metaDecksPath, "DeckItemEvaluation.json");
        var tempPath = outputPath + ".tmp";
        await File.WriteAllTextAsync(tempPath, output.ToJsonString(Options));
        File.Move(tempPath, outputPath, true);
    }

    private static string? ReadString(JsonObject value, string property)
    {
        return value[property] is JsonValue scalar && scalar.TryGetValue<string>(out var text)
            ? text
            : null;
    }
}