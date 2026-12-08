using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class ChampionPool
{
    private const string Url =
        "https://op.gg/ko/tft/game-guide/re-roll";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "GameRules");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "ChampionPool.json");

    public static async Task CollectAsync()
    {
        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 코스트별 챔피언 수량 수집 시작");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var nodes = document.DocumentNode.SelectNodes(
            "//thead[contains(concat(' ', normalize-space(@class), ' '), " +
            "' bg-ui-state-dark-weak ')]//th");

        if (nodes == null || nodes.Count < 6)
            throw new Exception("챔피언 수량 데이터 탐색 실패");

        var championPool = new Dictionary<int, int>();

        for (int cost = 1; cost <= 5; cost++)
        {
            var node = nodes[cost];

            var span = node.SelectSingleNode(
                ".//span[contains(@class, 'text-ui-text-secondary') " +
                "and contains(@class, 'mt-0.5')]");

            if (span == null)
                throw new Exception(
                    $"챔피언 수량 엘리먼트 탐색 실패: {cost}코스트");

            var text = HtmlEntity.DeEntitize(
                span.InnerText).Trim();

            var match = Regex.Match(
                text, @"유닛\s*수\s*:\s*(\d+)");

            if (!match.Success ||
                !int.TryParse(match.Groups[1].Value, out var count) ||
                count <= 0)
                throw new Exception(
                    $"챔피언 수량 변환 실패: {cost}코스트 / {text}");

            championPool.Add(cost, count);

            Console.WriteLine(
                $"[INFO] {cost}코스트: {count}개");
        }

        Directory.CreateDirectory(DirectoryPath);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        var tempJsonPath = JsonPath + ".tmp";

        await File.WriteAllTextAsync(
            tempJsonPath,
            JsonSerializer.Serialize(championPool, options));

        File.Move(tempJsonPath, JsonPath, true);

        Console.WriteLine("[SUCCESS] 코스트별 챔피언 수량 저장 완료");
    }
}