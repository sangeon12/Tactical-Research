using System.Text.Json;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class Damage
{
    private const string Url =
        "https://op.gg/ko/tft/game-guide/damage-formula";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "GameRules");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "Damage.json");

    public static async Task CollectAsync()
    {
        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 피해량 데이터 수집 시작");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var tables = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') " +
            "and contains(@class, ':h-12')]");

        if (tables == null || tables.Count != 2)
            throw new Exception("피해량 데이터 테이블 탐색 실패");

        var damageData = new Dictionary<string, Dictionary<int, int>>();

        var types = new[]
        {
            "unitDamage",
            "stageDamage"
        };

        for (int i = 0; i < tables.Count; i++)
        {
            var type = types[i];

            var rows = tables[i].SelectNodes("./tr");

            if (rows == null || rows.Count == 0)
                throw new Exception(
                    $"피해량 데이터 탐색 실패: {type}");

            var values = new Dictionary<int, int>();

            for (int j = 0; j < rows.Count; j++)
            {
                var key = j + 1;

                var span = rows[j].SelectSingleNode(
                    "./td[2]/span");

                if (span == null)
                    throw new Exception(
                        $"피해량 엘리먼트 탐색 실패: {type} / {key}");

                var text = HtmlEntity.DeEntitize(
                    span.InnerText).Trim();

                if (!int.TryParse(text, out var damage) ||
                    damage < 0)
                    throw new Exception(
                        $"피해량 변환 실패: {type} / {key} / {text}");

                values.Add(key, damage);

                Console.WriteLine(
                    $"[INFO] {type} / {key}: {damage}");
            }

            damageData.Add(type, values);
        }

        Directory.CreateDirectory(DirectoryPath);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        var tempJsonPath = JsonPath + ".tmp";

        await File.WriteAllTextAsync(
            tempJsonPath,
            JsonSerializer.Serialize(damageData, options));

        File.Move(tempJsonPath, JsonPath, true);

        Console.WriteLine("[SUCCESS] 피해량 데이터 저장 완료");
    }
}