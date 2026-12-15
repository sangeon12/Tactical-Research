using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class BuildUp
{
    private static JsonArray NormalizeLevelBoards(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        Dictionary<string, string> itemTypes, string deckId, HashSet<(string, string)> reported)
    {
        var source = MetaDeckReferences.Resolve(data["boards"], rows, post: true) as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배치 보드 배열 누락 ({deckId}).");
        var levels = new JsonArray();
        var boardsByLevel = new Dictionary<int, JsonArray>();
        var unitCount = 0;
        var instrumentCount = 0;
        var invalidPositions = 0;
        foreach (var entry in source)
        {
            var board = MetaDeckReferences.Resolve(entry, rows, post: true) as JsonObject
                ?? throw new InvalidDataException($"메타 덱 배치 보드 형식 오류 ({deckId}).");
            var boardId = (MetaDeckReferences.Resolve(board["id"], rows, post: true) as JsonValue)?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(boardId))
                throw new InvalidDataException($"메타 덱 배치 보드 ID 누락 ({deckId}).");
            if (MetaDeckReferences.Resolve(board["level"], rows, post: true) is not JsonValue levelValue
                || !levelValue.TryGetValue<int>(out var level) || level <= 0)
                throw new InvalidDataException($"메타 덱 배치 보드 레벨 오류 ({deckId}, {boardId}).");
            var play = MetaDeckReferences.Resolve(board["play"], rows, post: true);
            var winRate = MetaDeckReferences.Resolve(board["winRate"], rows, post: true);
            if ((play is not null && play.GetValueKind() != JsonValueKind.Number)
                || (winRate is not null && winRate.GetValueKind() != JsonValueKind.Number))
                throw new InvalidDataException($"메타 덱 배치 보드 통계 형식 오류 ({deckId}, {boardId}).");
            var sourceUnits = MetaDeckReferences.Resolve(board["units"], rows, post: true) as JsonArray
                ?? throw new InvalidDataException($"메타 덱 배치 유닛 배열 누락 ({deckId}, {boardId}).");
            var units = new JsonArray();
            for (var index = 0; index < sourceUnits.Count; index++)
            {
                var unit = MetaDeckReferences.Resolve(sourceUnits[index], rows, post: true) as JsonObject
                    ?? throw new InvalidDataException($"메타 덱 배치 유닛 형식 오류 ({deckId}, {boardId}).");
                unitCount++;
                var cell = MetaDeckReferences.Resolve(unit["cell"], rows, post: true) as JsonObject;
                if (MetaDeckReferences.Resolve(cell?["x"], rows, post: true) is not JsonValue xValue
                    || !xValue.TryGetValue<int>(out var x)
                    || MetaDeckReferences.Resolve(cell?["y"], rows, post: true) is not JsonValue yValue
                    || !yValue.TryGetValue<int>(out var y))
                {
                    invalidPositions++;
                    Console.WriteLine($"[WARNING] 미확인 유형 ({deckId}, {boardId}:unit:{index + 1}, 유형 없음)");
                    continue;
                }
                var normalized = NormalizeBoardUnit(unit, rows, references, itemTypes, deckId, reported);
                normalized["x"] = x;
                normalized["y"] = y;
                if (MetaDeckReferences.ReadString(normalized, "unitType") == "instrument")
                    instrumentCount++;
                units.Add(normalized);
            }
            var traits = MetaDeckReferences.Resolve(board["traits"], rows, post: true) as JsonArray
                ?? throw new InvalidDataException($"메타 덱 배치 특성 배열 누락 ({deckId}, {boardId}).");
            var synergies = new JsonArray();
            foreach (var traitEntry in traits)
            {
                var trait = MetaDeckReferences.Resolve(traitEntry, rows, post: true) as JsonObject
                    ?? throw new InvalidDataException($"메타 덱 배치 특성 형식 오류 ({deckId}, {boardId}).");
                var reference = MetaDeckReferences.ReadPostReference(trait["trait"] ?? trait, rows, "배치 특성", deckId);
                var synergy = new JsonObject
                {
                    ["synergyId"] = MetaDeckReferences.MapReference(reference, "synergy", deckId,
                        references, reported, "levelBoards.traits")
                };
                MetaDeckReferences.CopyScalar(synergy, "count", MetaDeckReferences.Resolve(trait["count"], rows, post: true));
                MetaDeckReferences.CopyScalar(synergy, "style", MetaDeckReferences.Resolve(trait["style"], rows, post: true));
                synergies.Add(synergy);
            }
            if (!boardsByLevel.TryGetValue(level, out var boards))
            {
                boards = new JsonArray();
                boardsByLevel.Add(level, boards);
                levels.Add(new JsonObject { ["level"] = level, ["boards"] = boards });
            }
            boards.Add(new JsonObject
            {
                ["boardId"] = boardId,
                ["play"] = play?.DeepClone() ?? JsonValue.Create(0),
                ["winRate"] = winRate?.DeepClone() ?? JsonValue.Create(0),
                ["units"] = units,
                ["synergies"] = synergies
            });
        }
        if (invalidPositions > 0)
            throw new InvalidDataException($"메타 덱 배치 좌표 누락 또는 오류 {invalidPositions}개 ({deckId}).");
        var levelCounts = string.Join(", ", levels.OfType<JsonObject>()
            .Select(entry => $"{entry["level"]}레벨 {entry["boards"]!.AsArray().Count}개"));
        Console.WriteLine($"[SUCCESS] 메타 덱 배치 파싱 ({deckId}, 레벨 {levels.Count}개, 보드 {source.Count}개, "
            + $"유닛 {unitCount}개, 악기 {instrumentCount}개, 좌표 오류 {invalidPositions}개, [{levelCounts}])");
        return levels;
    }

    private static JsonObject NormalizeBoardUnit(
        JsonObject unit, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        Dictionary<string, string> itemTypes, string deckId, HashSet<(string, string)> reported)
    {
        var reference = MetaDeckReferences.ReadPostReference(unit["champion"] ?? unit, rows, "배치 유닛", deckId);
        var result = new JsonObject();
        var sourceKey = reference is JsonObject fields
            ? MetaDeckReferences.ReadString(fields, "key") ?? MetaDeckReferences.ReadString(fields, "id")
                ?? MetaDeckReferences.ReadString(fields, "mappedId")
            : reference.GetValue<string>();
        var unitType = (MetaDeckReferences.Resolve(unit["unitType"] ?? unit["type"], rows, post: true)
            as JsonValue)?.GetValue<string>();
        var instrument = string.Equals(unitType, "instrument", StringComparison.OrdinalIgnoreCase)
            || sourceKey?.Contains("Instrument", StringComparison.OrdinalIgnoreCase) == true;
        var special = instrument || (!string.IsNullOrWhiteSpace(unitType)
            && !string.Equals(unitType, "champion", StringComparison.OrdinalIgnoreCase))
            || (MetaDeckReferences.Resolve(unit["cost"], rows, post: true) is JsonValue cost
                && cost.TryGetValue<int>(out var unitCost) && unitCost == 0);
        if (special)
        {
            if (string.IsNullOrWhiteSpace(sourceKey))
                throw new InvalidDataException($"메타 덱 특수 배치 유닛의 원본 ID가 누락됐다 ({deckId}).");
            var existingId = MetaDeckReferences.MatchReference(sourceKey, references["champion"]);
            if (existingId is null && reference is JsonObject specialReference)
            {
                var image = MetaDeckReferences.ReadString(specialReference, "imageUrl")
                    ?? MetaDeckReferences.ReadString(specialReference, "tileImageUrl");
                if (Uri.TryCreate(image, UriKind.Absolute, out var imageUri))
                    existingId = MetaDeckReferences.MatchReference(
                        Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(imageUri.AbsolutePath)), references["champion"]);
            }
            result["unitId"] = existingId ?? sourceKey;
            if (instrument)
                result["unitType"] = "instrument";
            else if (reported.Add(("specialUnit", sourceKey)))
                Console.WriteLine($"[WARNING] 미확인 유형 ({deckId}, {sourceKey}, 유형 없음)");
        }
        else
        {
            result["championId"] = MetaDeckReferences.MapReference(reference, "champion", deckId,
                references, reported, "levelBoards.units");
        }
        var items = MetaDeckReferences.Resolve(unit["items"], rows, post: true) as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배치 유닛 아이템 배열 누락 ({deckId}, {sourceKey}).");
        foreach (var itemEntry in items)
        {
            var item = MetaDeckReferences.Resolve(itemEntry, rows, post: true);
            var wrapper = item as JsonObject;
            var itemReference = MetaDeckReferences.ReadPostReference(wrapper?["item"] ?? item, rows, "배치 아이템", deckId);
            var mapped = MetaDeckReferences.MapReference(itemReference, "item", deckId, references, reported,
                "levelBoards.items", registerItem: false);
            var category = (MetaDeckReferences.Resolve(wrapper?["itemCategory"] ?? wrapper?["category"]
                ?? (MetaDeckReferences.Resolve(wrapper?["item"], rows, post: true) as JsonObject)?["category"], rows, post: true)
                as JsonValue)?.GetValue<string>();
            if (category is null && mapped is JsonValue mappedValue)
                itemTypes.TryGetValue(mappedValue.GetValue<string>(), out category);
            var field = category switch { "artifact" => "artifactIds", "radiant" => "radiantIds", _ => "itemIds" };
            if (result[field] is not JsonArray ids)
            {
                ids = new JsonArray();
                result[field] = ids;
            }
            ids.Add(mapped);
        }
        return result;
    }

    private static JsonObject NormalizeBuildLevel(
        JsonObject source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var level = new JsonObject();
        MetaDeckReferences.CopyScalar(level, "level", source["level"]);
        MetaDeckReferences.CopyScalar(level, "stage", source["stage"]);
        var sourceUnits = source["units"] as JsonArray ?? new JsonArray();
        var hasDetails = sourceUnits.OfType<JsonObject>().Any(unit =>
            MetaDeckReferences.UnitHasDetails(unit["unit"] ?? unit));
        if (hasDetails)
        {
            var units = new JsonArray();
            foreach (var unit in sourceUnits)
                units.Add(MetaDeckReferences.NormalizeUnit(unit, references, deckId, reported, false,
                    "BuildUp.levels.units"));
            level["units"] = units;
        }
        else
        {
            level["championIds"] = MetaDeckReferences.NormalizeReferenceArray(sourceUnits, "champion",
                references, deckId, reported, "unit");
        }
        return level;
    }

    private static JsonArray NormalizeVariants(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var variant in source.OfType<JsonObject>())
        {
            var entry = new JsonObject();
            MetaDeckReferences.CopyScalar(entry, "level", variant["level"]);
            MetaDeckReferences.CopyScalar(entry, "role", variant["role"]);
            var units = NormalizeComposition(variant["units"] as JsonArray,
                references, deckId, reported, "BuildUp.variants.units");
            if (units.Count > 0)
                entry["units"] = units;
            var added = MetaDeckReferences.NormalizeReferenceArray(variant["addedUnits"] as JsonArray,
                "champion", references, deckId, reported);
            var removed = MetaDeckReferences.NormalizeReferenceArray(variant["removedUnits"] as JsonArray,
                "champion", references, deckId, reported);
            if (added.Count > 0)
                entry["addedChampionIds"] = added;
            if (removed.Count > 0)
                entry["removedChampionIds"] = removed;
            if (entry.Count > 0)
                result.Add(entry);
        }
        return result;
    }

    private static JsonArray NormalizeFinishBoards(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var finish in source.OfType<JsonObject>())
        {
            var level = new JsonObject();
            MetaDeckReferences.CopyScalar(level, "level", finish["level"]);
            var boards = new JsonArray();
            if (finish["boards"] is JsonArray sourceBoards)
            {
                foreach (var board in sourceBoards.OfType<JsonObject>())
                {
                    var normalized = new JsonObject();
                    MetaDeckReferences.CopyScalar(normalized, "role", board["role"]);
                    var units = NormalizeComposition(board["units"] as JsonArray,
                        references, deckId, reported, "BuildUp.finishBoards.units");
                    if (units.Count > 0)
                        normalized["units"] = units;
                    if (normalized.Count > 0)
                        boards.Add(normalized);
                }
            }
            if (boards.Count > 0)
            {
                level["boards"] = boards;
                result.Add(level);
            }
        }
        return result;
    }

    private static JsonArray NormalizeComposition(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, string fieldContext)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        var hasDetails = source.Any(MetaDeckReferences.UnitHasDetails);
        foreach (var unit in source)
        {
            if (hasDetails)
                result.Add(MetaDeckReferences.NormalizeUnit(unit, references, deckId, reported, false, fieldContext));
            else
                result.Add(MetaDeckReferences.MapReference(unit, "champion", deckId, references, reported));
        }
        return result;
    }

    private static JsonObject NormalizeCompletion(
        JsonNode? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonObject();
        if (source is not JsonObject completion)
            return result;
        foreach (var field in new[] { "level", "rank", "targetStar", "criterion", "mechanism" })
            MetaDeckReferences.CopyScalar(result, field, completion[field]);
        if (completion["bottleneckUnit"] is JsonNode bottleneck)
            result["bottleneckChampionId"] = MetaDeckReferences.MapReference(bottleneck, "champion",
                deckId, references, reported);
        return result;
    }

    private static JsonNode? NormalizeMeaningfulNode(
        JsonNode? source, string? kind, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        if (source is JsonArray array)
        {
            var result = new JsonArray();
            foreach (var element in array)
            {
                var normalized = NormalizeMeaningfulNode(element, kind, references, deckId, reported);
                if (normalized is not null)
                    result.Add(normalized);
            }
            return result.Count == 0 ? null : result;
        }
        if (source is JsonObject obj)
        {
            if (kind is not null && MetaDeckReferences.IsReferenceObject(obj))
                return MetaDeckReferences.MapReference(obj, kind, deckId, references, reported);
            var result = new JsonObject();
            foreach (var (field, childValue) in obj)
            {
                if (childValue is null || MetaDeckReferences.IsExcludedField(obj, field)
                    || field is "name" or "key" or "id" or "imageUrl" or "tileImageUrl"
                        or "splashImageUrl" or "sourceImageAvailable" or "cost" or "ability"
                        or "traits" or "champions" or "teamCode" or "components" or "componentItems"
                        or "priorityText" or "mappedId" or "status" or "available" or "isAvailable"
                        or "source" or "sourceField" or "sourceKind" or "metadata" or "filters"
                        or "generation" or "label" or "title" or "text" or "caption")
                    continue;
                var childKind = MetaDeckReferences.ReferenceKind(field) ?? kind;
                var normalized = NormalizeMeaningfulNode(childValue, childKind, references, deckId, reported);
                if (normalized is not null)
                    result[field] = normalized;
            }
            return result.Count == 0 ? null : result;
        }
        if (kind is not null && source is JsonValue value && value.TryGetValue<string>(out _))
            return MetaDeckReferences.MapReference(source, kind, deckId, references, reported);
        return source?.DeepClone();
    }

    internal static void AddLevelBoards(
        JsonObject entry, JsonObject data, Dictionary<string, JsonNode?> rows,
        Dictionary<string, HashSet<string>> references, Dictionary<string, string> itemTypes,
        string deckId, HashSet<(string, string)> reported)
    {
        entry["levelBoards"] = NormalizeLevelBoards(data, rows, references, itemTypes, deckId, reported);
    }

    internal static JsonObject BuildEntry(
        string deckId, JsonObject guide,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var result = new JsonObject { ["deckId"] = deckId };
        var timeline = guide["timeline"] as JsonObject
            ?? throw new InvalidDataException($"메타 덱 빌드업 누락: {deckId}");
        var levels = timeline["levels"] as JsonArray
            ?? throw new InvalidDataException($"메타 덱 빌드업 레벨 누락: {deckId}");
        if (timeline["available"]?.GetValue<bool>() != false && levels.Count == 0)
            throw new InvalidDataException($"메타 덱 빌드업 레벨 누락: {deckId}");
        foreach (var level in levels)
        {
            if (level is not JsonObject row || row["level"] is null || row["stage"] is null
                || row["units"] is not JsonArray { Count: > 0 })
                throw new InvalidDataException($"잘못된 빌드업 레벨 데이터: {deckId}");
        }
        if (levels.Count > 0)
        {
            var normalizedLevels = new JsonArray();
            foreach (var level in levels.OfType<JsonObject>())
                normalizedLevels.Add(NormalizeBuildLevel(level, references, deckId, reported));
            if (normalizedLevels.Count > 0)
                result["levels"] = normalizedLevels;
        }

        var componentIds = new JsonArray();
        if (guide["coreComponents"] is JsonArray components)
        {
            for (var index = 0; index < components.Count; index++)
            {
                if (components[index] is not JsonObject component)
                    continue;
                var copies = component["copies"]?.GetValue<int>() ?? 1;
                var itemId = MetaDeckReferences.MapReference(component["item"], "item", deckId, references, reported,
                    $"BuildUp.coreComponents[{index}]");
                if (itemId is null)
                    continue;
                for (var copyIndex = 0; copyIndex < Math.Max(0, copies); copyIndex++)
                    componentIds.Add(itemId.DeepClone());
            }
        }
        if (componentIds.Count > 0)
            result["componentIds"] = componentIds;

        var variants = guide["variants"] as JsonArray;
        var normalizedVariants = NormalizeVariants(variants, references, deckId, reported);
        if (normalizedVariants.Count > 0)
        {
            result["variants"] = normalizedVariants;
            var defaultId = guide["defaultVariantId"]?.GetValue<string>();
            if (defaultId is not null && variants is not null)
            {
                var index = variants.OfType<JsonObject>()
                    .Select((variant, index) => (variant, index))
                    .Where(entry => entry.variant["id"]?.GetValue<string>() == defaultId)
                    .Select(entry => entry.index)
                    .FirstOrDefault(-1);
                if (index >= 0)
                    result["defaultVariantIndex"] = index;
            }
        }

        var finishBoards = NormalizeFinishBoards(guide["finishBoards"] as JsonArray,
            references, deckId, reported);
        if (finishBoards.Count > 0)
            result["finishBoards"] = finishBoards;

        var situational = MetaDeckReferences.NormalizeReferenceArray(guide["situationalUnits"] as JsonArray,
            "champion", references, deckId, reported, "unit");
        if (situational.Count > 0)
            result["situationalChampionIds"] = situational;

        var choices = NormalizeMeaningfulNode(guide["unitChoices"], null,
            references, deckId, reported);
        if (choices is JsonArray { Count: > 0 } or JsonObject { Count: > 0 })
            result["unitChoices"] = choices;

        var completion = NormalizeCompletion(guide["completion"], references, deckId, reported);
        if (completion.Count > 0)
            result["completion"] = completion;

        return result;
    }
}