using System.Text.Json;
using System.Globalization;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class Reroll
{
    private const string Url =
        "https://op.gg/ko/tft/game-guide/re-roll";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "GameRules");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "Reroll.json");

    public static async Task CollectAsync()
    {
        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 레벨별 리롤 확률 수집 시작");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') " +
            "and contains(@class, ':h-12')]/tr");

        if (rows == null || rows.Count == 0)
            throw new Exception("리롤 확률 데이터 탐색 실패");

        var rerollData =
            new Dictionary<int, Dictionary<int, decimal>>();

        for (int i = 0; i < rows.Count; i++)
        {
            var level = i + 1;

            var cells = rows[i].SelectNodes("./td");

            if (cells == null || cells.Count < 6)
                throw new Exception(
                    $"리롤 확률 엘리먼트 탐색 실패: {level}레벨");

            var probabilities = new Dictionary<int, decimal>();

            for (int cost = 1; cost <= 5; cost++)
            {
                var text = HtmlEntity.DeEntitize(
                    cells[cost].InnerText).Trim();

                decimal probability;

                if (text is "-" or "–" or "—" or "−")
                {
                    probability = 0;
                }
                else
                {
                    text = text.Replace("%", "").Trim();

                    if (!decimal.TryParse(
                        text,
                        NumberStyles.Number,
                        CultureInfo.InvariantCulture,
                        out probability) ||
                        probability < 0 ||
                        probability > 100)
                        throw new Exception(
                            $"리롤 확률 변환 실패: " +
                            $"{level}레벨 / {cost}코스트 / {text}");
                }

                probabilities.Add(cost, probability);
            }

            rerollData.Add(level, probabilities);

            Console.WriteLine(
                $"[PROGRESS] {level}레벨: " +
                string.Join(", ", probabilities.Select(
                    x => $"{x.Key}코스트={x.Value}%")));
        }

        Directory.CreateDirectory(DirectoryPath);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        var tempJsonPath = JsonPath + ".tmp";

        await File.WriteAllTextAsync(
            tempJsonPath,
            JsonSerializer.Serialize(rerollData, options));

        File.Move(tempJsonPath, JsonPath, true);

        Console.WriteLine(
            $"[SUCCESS] 리롤 확률 {rerollData.Count}개 레벨 저장 완료");
    }
}