using System.Globalization;
using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class MetaDeckReferences
{
    internal static readonly Dictionary<string, JsonObject> UnmappedItems = new(StringComparer.Ordinal);
    internal static readonly Dictionary<string, string> UnmappedItemAliases = new(StringComparer.Ordinal);

    internal static JsonNode? Resolve(
        JsonNode? node, Dictionary<string, JsonNode?> rows, HashSet<string>? active = null, bool post = false)
    {
        if (!post && node is JsonObject obj)
        {
            var result = new JsonObject();
            foreach (var field in obj)
            {
                if (IsExcludedField(obj, field.Key))
                    continue;
                var resolved = Resolve(field.Value, rows, active);
                if (resolved is JsonObject { Count: 0 } && field.Value is JsonObject { Count: > 0 })
                    continue;
                result.Add(field.Key, resolved);
            }
            return result;
        }
        if (!post && node is JsonArray array)
            return new JsonArray(array.Select(element => Resolve(element, rows, active)).ToArray());
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text) || !text.StartsWith('$'))
            return post ? node : node?.DeepClone();
        if (text.StartsWith("$$", StringComparison.Ordinal))
            return JsonValue.Create(text[1..]);
        var path = text[(post && text.StartsWith("$@", StringComparison.Ordinal) ? 2 : 1)..].Split(':');
        if (path[0].Length == 0 || !path[0].All(Uri.IsHexDigit))
        {
            if (post)
            {
                if (text == "$undefined")
                    return null;
                throw new InvalidDataException($"지원하지 않는 메타 덱 POST Flight 참조 ({text}).");
            }
            return node.DeepClone();
        }
        active ??= new HashSet<string>(StringComparer.Ordinal);
        if (!active.Add(text) || !rows.TryGetValue(path[0], out var target))
            throw new InvalidDataException($"해석할 수 없는 메타 덱 Flight 참조: {text}");
        foreach (var segment in path.Skip(1))
        {
            if (target is JsonValue)
                target = Resolve(target, rows, active, post);
            if (target is JsonObject fields && fields.TryGetPropertyValue(segment, out var field))
                target = field;
            else if (target is JsonArray values && segment == "props" && values.Count == 4
                && values[0]?.ToJsonString() == "\"$\"")
                target = values[3];
            else if (target is JsonArray entries
                && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index < entries.Count)
                target = entries[index];
            else
                throw new InvalidDataException($"잘못된 메타 덱 Flight 참조 경로: {text}");
        }
        var resultNode = Resolve(target, rows, active, post);
        active.Remove(text);
        return resultNode;
    }

    internal static JsonNode ReadPostReference(
        JsonNode? node, Dictionary<string, JsonNode?> rows, string label, string deckId)
    {
        var source = Resolve(node, rows, post: true);
        if (source is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
            return value;
        if (source is JsonObject obj)
        {
            var reference = new JsonObject();
            foreach (var field in new[] { "key", "id", "mappedId", "imageUrl", "tileImageUrl" })
            {
                if (Resolve(obj[field], rows, post: true) is JsonValue scalar
                    && scalar.TryGetValue<string>(out var content) && !string.IsNullOrWhiteSpace(content))
                    reference[field] = content;
            }
            if (reference.Count > 0)
                return reference;
        }
        throw new InvalidDataException($"메타 덱 {label} 원본 식별자 누락 ({deckId}).");
    }

    internal static JsonNode? MapReference(
        JsonNode? source, string kind, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported,
        string? fieldContext = null, bool registerItem = true)
    {
        if (source is null)
            return null;
        var sourceElement = source.DeepClone();
        if (source is JsonObject wrapper)
        {
            var nested = kind switch
            {
                "champion" => wrapper["unit"] ?? wrapper["champion"],
                "item" => wrapper["item"],
                "synergy" => wrapper["trait"],
                _ => null
            };
            if (nested is not null)
                source = nested;
        }
        var ids = references[kind];
        string? key = null;
        string? existingMappedId = null;
        string? image = null;
        if (source is JsonValue value && value.TryGetValue<string>(out var text))
            key = text;
        else if (source is JsonObject obj)
        {
            existingMappedId = ReadString(obj, "mappedId");
            key = ReadString(obj, "key") ?? ReadString(obj, "id");
            image = ReadString(obj, "imageUrl") ?? ReadString(obj, "tileImageUrl");
        }
        var fileName = Uri.TryCreate(image, UriKind.Absolute, out var uri)
            ? Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(uri.AbsolutePath)) : null;
        var mappedId = MatchReference(existingMappedId, ids)
            ?? MatchReference(key, ids)
            ?? MatchReference(fileName, ids);
        if (mappedId is null && kind == "champion" && key is not null)
            mappedId = MatchChampionKey(key, ids);
        if (mappedId is not null)
            return JsonValue.Create(mappedId)!;
        var sourceId = key ?? existingMappedId ?? fileName ?? image ?? source?.ToJsonString() ?? "(empty)";
        if (kind == "item" && registerItem)
            QueueUnmappedItem(sourceElement, key, existingMappedId, fileName, image, sourceId, deckId);
        var reportKey = $"{sourceId}|{fieldContext}|{sourceElement?.ToJsonString()}";
        if (reported.Add((kind, reportKey)))
            Console.WriteLine($"[WARNING] 미확인 유형 ({deckId}, {sourceId}, 유형 없음)");
        return new JsonObject { ["unmappedSourceId"] = sourceId };
    }

    internal static JsonArray NormalizeReferenceArray(
        JsonArray? source, string kind, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, string? unwrapField = null)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var value in source)
        {
            if (value is null)
                continue;
            var reference = value is JsonObject obj && unwrapField is not null ? obj[unwrapField] ?? value : value;
            var mapped = MapReference(reference, kind, deckId, references, reported);
            if (mapped is not null)
                result.Add(mapped);
        }
        return result;
    }

    internal static JsonObject NormalizeUnit(
        JsonNode? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, bool includeEmptyItems = true,
        string fieldContext = "units", HashSet<string>? excludedFields = null)
    {
        var wrapper = source as JsonObject;
        var unit = wrapper?["unit"] as JsonObject ?? wrapper;
        var champion = unit?["champion"] ?? unit?["unit"] ?? unit;
        var result = new JsonObject();
        var championId = MapReference(champion, "champion", deckId, references, reported);
        if (championId is not null)
            result["championId"] = championId;
        var star = unit?["displayTargetStar"] ?? unit?["star"] ?? wrapper?["displayTargetStar"] ?? wrapper?["star"];
        CopyScalar(result, "star", star);
        if (excludedFields?.Contains("observedStar") != true)
            CopyScalar(result, "observedStar", unit?["observedStar"] ?? wrapper?["observedStar"]);
        CopyScalar(result, "role", unit?["role"] ?? wrapper?["role"]);
        if (excludedFields?.Contains("isCore") != true)
            CopyScalar(result, "isCore", unit?["isCore"] ?? wrapper?["isCore"]);
        CopyScalar(result, "priority", unit?["priority"] ?? wrapper?["priority"]);
        if (excludedFields?.Contains("position") != true)
            CopyScalar(result, "position", unit?["cell"] ?? wrapper?["cell"]);
        var itemIds = new JsonArray();
        var artifactIds = new JsonArray();
        var radiantIds = new JsonArray();
        if ((unit?["items"] ?? wrapper?["items"]) is JsonArray items)
        {
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                var itemObject = item as JsonObject;
                var reference = itemObject?["item"] ?? item;
                var category = itemObject?["itemCategory"]?.GetValue<string>()
                    ?? reference?["category"]?.GetValue<string>();
                var field = category switch
                {
                    "artifact" => "artifactIds",
                    "radiant" => "radiantIds",
                    _ => "itemIds"
                };
                if (excludedFields?.Contains(field) == true)
                    continue;
                var target = category switch
                {
                    "artifact" => artifactIds,
                    "radiant" => radiantIds,
                    _ => itemIds
                };
                var itemId = MapReference(reference, "item", deckId, references, reported,
                    $"{fieldContext}.items[{index}]");
                if (itemId is not null)
                    target.Add(itemId);
            }
        }
        if (excludedFields?.Contains("itemIds") != true && (includeEmptyItems || itemIds.Count > 0))
            result["itemIds"] = itemIds;
        if (excludedFields?.Contains("artifactIds") != true && (includeEmptyItems || artifactIds.Count > 0))
            result["artifactIds"] = artifactIds;
        if (radiantIds.Count > 0)
            result["radiantIds"] = radiantIds;
        return result;
    }

    internal static string? MatchReference(string? candidate, HashSet<string> ids)
    {
        if (candidate is null)
            return null;
        if (ids.Contains(candidate))
            return candidate;
        return ids.FirstOrDefault(id => string.Equals(id, candidate, StringComparison.OrdinalIgnoreCase));
    }

    internal static string? ReadString(JsonObject obj, string field)
    {
        return obj[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    internal static void CopyScalar(JsonObject target, string field, JsonNode? value)
    {
        if (value is JsonValue)
            target[field] = value.DeepClone();
    }

    internal static bool UnitHasDetails(JsonNode? source)
    {
        var unit = source as JsonObject;
        if (unit?["unit"] is JsonObject nested)
            unit = nested;
        return unit is not null && (unit["displayTargetStar"] is not null || unit["star"] is not null
            || unit["observedStar"] is not null || unit["role"] is not null || unit["isCore"] is not null
            || unit["priority"] is not null || unit["cell"] is not null || unit["items"] is JsonArray { Count: > 0 });
    }

    internal static bool IsReferenceObject(JsonObject obj)
    {
        return obj.ContainsKey("key") || obj.ContainsKey("mappedId")
            || obj.ContainsKey("id") || obj.ContainsKey("imageUrl") || obj.ContainsKey("tileImageUrl");
    }

    internal static string? ReferenceKind(string field)
    {
        return field switch
        {
            "unit" or "champion" or "wearers" or "addedUnits" or "removedUnits" or "bottleneckUnit" => "champion",
            "item" or "items" or "emblem" or "artifacts" or "artifact" or "components" => "item",
            "trait" or "traits" or "synergy" or "synergies" => "synergy",
            _ => null
        };
    }

    internal static bool IsExcludedField(JsonObject owner, string field)
    {
        return field switch
        {
            "count" => !owner.ContainsKey("style"),
            "description" or "shortDescription" or "longDescription" or "tooltip" or "tooltipText"
                or "explanation" or "strategyExplanation" or "unlock" or "reason" or "sliceReason" => true,
            "combatStats" or "headline" or "regionAll" or "benchmark" or "distribution" or "metaShare"
                or "residual" or "commitFold" or "buildupFail" or "reached" or "stalled" => true,
            "avgPlacement" or "averagePlacement" or "averageRolls" or "pickRatePerLobby"
                or "matchCount" or "gameCount" or "sampleN" or "sampleSize" or "smallSample"
                or "deckCount" or "groupCount" or "share" or "winShare" or "top4Share" => true,
            "concentration" or "dependency" or "delta" or "deltaText" or "holdText" or "comboBonus"
                or "necessity" or "estimate" or "score" or "scoreKind" or "scoreValue"
                or "itemPlacementDelta" or "starPlacementDelta" or "contestPlacementDelta"
                or "placementLift" or "placementStdDev" or "expectedLp" or "costAxis" or "performanceAxis"
                or "percentile" or "rollGold" or "levelGold" or "effectiveGold" or "modalFinishLevel"
                or "stabilizationRounds" or "leaguePoints" or "durationSeconds" or "goldLeft"
                or "playersEliminated" or "damage" => true,
            "rate" => true,
            _ => field.EndsWith("Rate", StringComparison.Ordinal)
        };
    }

    private static void QueueUnmappedItem(
        JsonNode? source, string? key, string? mappedId, string? imageId,
        string? imageUrl, string sourceId, string deckId)
    {
        if (source is not JsonObject item || string.IsNullOrWhiteSpace(imageId)
            || string.IsNullOrWhiteSpace(imageUrl) || string.IsNullOrWhiteSpace(ReadString(item, "name")))
            return;
        if (string.IsNullOrWhiteSpace(imageId) || imageId is "." or ".."
            || imageId.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 || imageId.Any(char.IsControl))
            return;
        if (!UnmappedItems.TryGetValue(imageId, out var existing))
            UnmappedItems.Add(imageId, item.DeepClone().AsObject());
        else if (!string.Equals(ReadString(existing, "imageUrl") ?? ReadString(existing, "tileImageUrl"),
            imageUrl, StringComparison.Ordinal))
            return;
        foreach (var alias in new[] { sourceId, key, mappedId, imageId })
        {
            if (string.IsNullOrWhiteSpace(alias))
                continue;
            if (!UnmappedItemAliases.TryGetValue(alias, out var registeredId))
                UnmappedItemAliases.Add(alias, imageId);
            else if (!string.Equals(registeredId, imageId, StringComparison.Ordinal))
                Console.WriteLine($"[WARNING] 미확인 유형 ({deckId}, {alias}, 유형 없음)");
        }
    }

    private static string? MatchChampionKey(string key, HashSet<string> ids)
    {
        var name = key.StartsWith("DA_", StringComparison.OrdinalIgnoreCase) ? key[3..] : key;
        var start = 0;
        while (start < name.Length && (char.IsAsciiDigit(name[start]) || name[start] == '_'))
            start++;
        var end = name.Length;
        while (end > start && char.IsAsciiDigit(name[end - 1]))
            end--;
        var normalized = NormalizeChampionName(name[start..end]);
        if (normalized.Length == 0)
            return null;
        var matches = ids.Where(id => NormalizeChampionName(id) == normalized).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string NormalizeChampionName(string name)
    {
        return string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }
}
