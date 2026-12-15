using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tactical_Research;

internal static class BuildUp
{
    private static JsonArray NormalizeLevelBoards(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var source = MetaDeckReferences.Resolve(data["boards"], rows, post: true) as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배치 보드 배열 누락 ({deckId}).");
        var levels = new JsonArray();
        var boardsByLevel = new Dictionary<int, JsonArray>();
        var invalidPositions = 0;
        foreach (var entry in source)
        {
            var board = MetaDeckReferences.Resolve(entry, rows, post: true) as JsonObject
                ?? throw new InvalidDataException($"메타 덱 배치 보드 형식 오류 ({deckId}).");
            if (MetaDeckReferences.Resolve(board["level"], rows, post: true) is not JsonValue levelValue
                || !levelValue.TryGetValue<int>(out var level) || level <= 0)
                throw new InvalidDataException($"메타 덱 배치 보드 레벨 오류 ({deckId}).");
            var play = MetaDeckReferences.Resolve(board["play"], rows, post: true);
            var winRate = MetaDeckReferences.Resolve(board["winRate"], rows, post: true);
            if ((play is not null && play.GetValueKind() != JsonValueKind.Number)
                || (winRate is not null && winRate.GetValueKind() != JsonValueKind.Number))
                throw new InvalidDataException($"메타 덱 배치 보드 통계 형식 오류 ({deckId}).");
            var sourceUnits = MetaDeckReferences.Resolve(board["units"], rows, post: true) as JsonArray
                ?? throw new InvalidDataException($"메타 덱 배치 유닛 배열 누락 ({deckId}).");
            var units = new JsonArray();
            for (var index = 0; index < sourceUnits.Count; index++)
            {
                var unit = MetaDeckReferences.Resolve(sourceUnits[index], rows, post: true) as JsonObject
                    ?? throw new InvalidDataException($"메타 덱 배치 유닛 형식 오류 ({deckId}).");
                var normalized = NormalizeBoardUnit(unit, rows, references, deckId, reported);
                if (normalized is null)
                    continue;
                var cell = MetaDeckReferences.Resolve(unit["cell"], rows, post: true) as JsonObject;
                if (MetaDeckReferences.Resolve(cell?["x"], rows, post: true) is not JsonValue xValue
                    || !xValue.TryGetValue<int>(out var x)
                    || MetaDeckReferences.Resolve(cell?["y"], rows, post: true) is not JsonValue yValue
                    || !yValue.TryGetValue<int>(out var y))
                {
                    invalidPositions++;
                    Console.WriteLine($"[WARNING] 미확인 유형 ({deckId}, level:{level}:unit:{index + 1}, 위치 없음)");
                    continue;
                }
                normalized["x"] = x;
                normalized["y"] = y;
                units.Add(normalized);
            }
            if (!boardsByLevel.TryGetValue(level, out var boards))
            {
                boards = new JsonArray();
                boardsByLevel.Add(level, boards);
                levels.Add(new JsonObject { ["level"] = level, ["compositions"] = boards });
            }
            boards.Add(new JsonObject
            {
                ["play"] = play?.DeepClone() ?? JsonValue.Create(0),
                ["winRate"] = winRate?.DeepClone() ?? JsonValue.Create(0),
                ["champions"] = units
            });
        }
        if (invalidPositions > 0)
            throw new InvalidDataException($"메타 덱 배치 좌표 누락 또는 오류 {invalidPositions}개 ({deckId}).");
        var levelCounts = string.Join(", ", levels.OfType<JsonObject>()
            .Select(entry => $"{entry["level"]}레벨 {entry["compositions"]!.AsArray().Count}개"));
        Console.WriteLine($"[SUCCESS] 메타 덱 빌드업 파싱 ({deckId}, 레벨 {levels.Count}개, 조합 {source.Count}개, "
            + $"좌표 오류 {invalidPositions}개, [{levelCounts}])");
        return levels;
    }

    private static JsonObject? NormalizeBoardUnit(
        JsonObject unit, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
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
                throw new InvalidDataException($"메타 덱 특수 유닛의 원본 ID가 누락됐다 ({deckId}).");
            var unitId = MetaDeckReferences.MatchReference(sourceKey, references["champion"]);
            if (unitId is null && reference is JsonObject specialReference)
            {
                var image = MetaDeckReferences.ReadString(specialReference, "imageUrl")
                    ?? MetaDeckReferences.ReadString(specialReference, "tileImageUrl");
                if (Uri.TryCreate(image, UriKind.Absolute, out var imageUri))
                    unitId = MetaDeckReferences.MatchReference(
                        Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(imageUri.AbsolutePath)), references["champion"]);
            }
            unitId ??= sourceKey;
            if (reported.Add(("specialUnit", sourceKey)))
                Console.WriteLine($"[WARNING] 메타 덱 스페셜 유닛 기록 ({deckId}, {sourceKey})");
            result["unitId"] = unitId;
            result["unitType"] = instrument ? "instrument" : unitType ?? "special";
            return result;
        }
        var championId = MetaDeckReferences.MapReference(reference, "champion", deckId,
            references, reported, "BuildUp.compositions.champions");
        if (championId is not JsonValue)
            return null;
        result["championId"] = championId;
        return result;
    }

    internal static void AddLevelBoards(
        JsonObject entry, JsonObject data, Dictionary<string, JsonNode?> rows,
        Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        entry["levels"] = NormalizeLevelBoards(data, rows, references, deckId, reported);
    }

    internal static JsonObject BuildEntry(string deckId)
    {
        return new JsonObject { ["deckId"] = deckId };
    }
}