using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class Compatibility
{
    private static readonly string ItemDirectoryPath =
        Path.Combine("TFT-Data", "Items");

    private static readonly string ChampionJsonPath =
        Path.Combine(
            "TFT-Data", "Roster", "Champions", "data.json");

    private const string RowXPath =
        "//tbody[contains(@class, ':shadow-none') " +
        "and contains(@class, ':h-12')]/tr";

    public static async Task CollectAsync(string url, string type)
    {
        var jsonPath = type.ToLowerInvariant() switch
        {
            "artifact" => Path.Combine(
                ItemDirectoryPath, "Artifact", "data.json"),

            "radiant" => Path.Combine(
                ItemDirectoryPath, "Radiant", "data.json"),

            _ => throw new Exception(
                $"지원하지 않는 아이템 유형: {type}")
        };

        if (!File.Exists(jsonPath))
            throw new Exception(
                $"아이템 JSON 파일 누락: {jsonPath}");

        if (!File.Exists(ChampionJsonPath))
            throw new Exception(
                $"챔피언 JSON 파일 누락: {ChampionJsonPath}");

        var itemJson = await File.ReadAllTextAsync(jsonPath);

        var items = JsonNode.Parse(itemJson)?.AsArray()
            ?? throw new Exception("아이템 JSON 로드 실패");

        var itemIndex = new Dictionary<string, JsonObject>(
            StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (item is not JsonObject itemObject)
                continue;

            var id = itemObject["id"]?.GetValue<string>();

            if (string.IsNullOrWhiteSpace(id))
                continue;

            itemIndex.Add(id, itemObject);
        }

        var championIds = await LoadChampionIdsAsync();

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine(
            $"[INFO] {type} 궁합 챔피언 수집 시작");

        var html = await client.GetStringAsync(url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes(RowXPath);

        if (rows == null || rows.Count == 0)
            throw new Exception(
                $"아이템 목록 탐색 실패: {type}");

        var itemLinks = new Dictionary<string, string>(
            StringComparer.Ordinal);

        foreach (var row in rows)
        {
            var link = row.SelectSingleNode(
                ".//a[@href][.//img[@src]]");

            if (link == null)
            {
                PrintError("아이템 상세 페이지 링크 탐색 실패");
                continue;
            }

            var image = link.SelectSingleNode(".//img[@src]");

            if (image == null)
            {
                PrintError("아이템 이미지 탐색 실패");
                continue;
            }

            var href = HtmlEntity.DeEntitize(
                link.GetAttributeValue("href", "")).Trim();

            var source = HtmlEntity.DeEntitize(
                image.GetAttributeValue("src", "")).Trim();

            if (string.IsNullOrWhiteSpace(href) ||
                string.IsNullOrWhiteSpace(source))
            {
                PrintError("아이템 링크 또는 이미지 주소 누락");
                continue;
            }

            var imageUrl = new Uri(new Uri(url), source);
            var itemId = ExtractId(imageUrl);

            if (!itemIndex.ContainsKey(itemId))
            {
                PrintError($"아이템 ID 매핑 실패: {itemId}");
                continue;
            }

            var detailUrl = new Uri(new Uri(url), href);

            itemLinks.TryAdd(
                itemId,
                detailUrl.AbsoluteUri);
        }

        if (itemLinks.Count == 0)
            throw new Exception(
                $"매핑된 아이템 상세 페이지가 없습니다: {type}");

        Console.WriteLine(
            $"[INFO] {type} 아이템 {itemLinks.Count}개 발견");

        var completedCount = 0;

        foreach (var (itemId, detailUrl) in itemLinks)
        {
            var detailHtml =
                await client.GetStringAsync(detailUrl);

            var detailDocument = new HtmlDocument();
            detailDocument.LoadHtml(detailHtml);

            var championRows =
                detailDocument.DocumentNode.SelectNodes(RowXPath);

            if (championRows == null || championRows.Count == 0)
            {
                PrintError(
                    $"궁합 챔피언 목록 탐색 실패: {itemId}");

                continue;
            }

            var recommendedChampionIds = new List<string>();

            var collectedIds = new HashSet<string>(
                StringComparer.Ordinal);

            foreach (var championRow in championRows)
            {
                var championImage = championRow.SelectSingleNode(
                    ".//img[@src]");

                if (championImage == null)
                {
                    PrintError(
                        $"챔피언 이미지 탐색 실패: {itemId}");

                    continue;
                }

                var championName = HtmlEntity.DeEntitize(
                    championImage.GetAttributeValue("alt", "")).Trim();

                var championSource = HtmlEntity.DeEntitize(
                    championImage.GetAttributeValue("src", "")).Trim();

                if (string.IsNullOrWhiteSpace(championSource))
                {
                    PrintError(
                        $"챔피언 이미지 주소 누락: {itemId}");

                    continue;
                }

                var championImageUrl = new Uri(
                    new Uri(detailUrl),
                    championSource);

                var championId = ExtractId(championImageUrl);

                if (!championIds.Contains(championId))
                {
                    PrintError(
                        $"챔피언 ID 매핑 실패: " +
                        $"{itemId} / {championName} / {championId}");

                    continue;
                }

                if (!collectedIds.Add(championId))
                    continue;

                recommendedChampionIds.Add(championId);
            }

            if (recommendedChampionIds.Count == 0)
            {
                PrintError(
                    $"매핑된 궁합 챔피언이 없습니다: {itemId}");

                continue;
            }

            itemIndex[itemId]["recommendedChampionIds"] =
                JsonSerializer.SerializeToNode(
                    recommendedChampionIds);

            completedCount++;

            var itemName =
                itemIndex[itemId]["name"]?.GetValue<string>()
                ?? itemId;

            Console.WriteLine(
                $"[PROGRESS] {completedCount}/{itemLinks.Count} - " +
                $"{itemName} / 챔피언 {recommendedChampionIds.Count}개");
        }

        if (completedCount == 0)
            throw new Exception(
                $"저장할 궁합 챔피언 데이터가 없습니다: {type}");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        var tempJsonPath = jsonPath + ".tmp";

        await File.WriteAllTextAsync(
            tempJsonPath,
            items.ToJsonString(options));

        File.Move(tempJsonPath, jsonPath, true);

        Console.WriteLine(
            $"[SUCCESS] {type} 궁합 데이터 " +
            $"{completedCount}/{itemLinks.Count}개 저장 완료");
    }

    private static async Task<HashSet<string>> LoadChampionIdsAsync()
    {
        var json =
            await File.ReadAllTextAsync(ChampionJsonPath);

        using var document = JsonDocument.Parse(json);

        var ids = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var champion in
                 document.RootElement.EnumerateArray())
        {
            var id = champion.GetProperty("id").GetString();

            if (!string.IsNullOrWhiteSpace(id))
                ids.Add(id);
        }

        if (ids.Count == 0)
            throw new Exception("챔피언 참조 데이터가 없습니다.");

        return ids;
    }

    private static string ExtractId(Uri imageUrl)
    {
        return Uri.UnescapeDataString(
            Path.GetFileNameWithoutExtension(
                imageUrl.AbsolutePath));
    }

    private static void PrintError(string message)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"[ERROR] {message}");
        Console.ResetColor();
    }
}