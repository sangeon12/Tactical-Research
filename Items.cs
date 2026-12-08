using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace Tactical_Research;

internal static class Items
{
    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Items");

    private static readonly string IndexPath =
        Path.Combine(DirectoryPath, "index.json");

    public static async Task CollectAsync()
    {
        await Artifact.CollectAsync();
        await Radiant.CollectAsync();
        await Combination.CollectAsync();

        await SynergyItems.InitializeAsync();

        await CreateIndexAsync();
    }

    private static async Task CreateIndexAsync()
    {
        var items = new Dictionary<string, ItemIndexData>(
            StringComparer.Ordinal);

        var sources = new[]
        {
            ("component", "Combination/Components.json"),
            ("combination", "Combination/Combinations.json"),
            ("artifact", "Artifact/data.json"),
            ("radiant", "Radiant/data.json"),
            ("synergy", "Synergy/data.json")
        };

        foreach (var (type, dataPath) in sources)
        {
            var fullPath = Path.Combine(DirectoryPath, dataPath);

            if (!File.Exists(fullPath))
                throw new Exception(
                    $"아이템 데이터 파일을 찾을 수 없습니다: {fullPath}");

            var json = await File.ReadAllTextAsync(fullPath);

            using var document = JsonDocument.Parse(json);

            foreach (var element in document.RootElement.EnumerateArray())
            {
                var id = element.GetProperty("id").GetString();

                if (string.IsNullOrWhiteSpace(id))
                    throw new Exception(
                        $"아이템 ID 누락: {fullPath}");

                var hashes = element.GetProperty("hashes");

                var dHash = hashes.GetProperty("dHash").GetString();
                var pHash = hashes.GetProperty("pHash").GetString();

                if (string.IsNullOrWhiteSpace(dHash) ||
                    string.IsNullOrWhiteSpace(pHash))
                    throw new Exception(
                        $"아이템 해시값 누락: {id}");

                if (!items.TryAdd(id, new ItemIndexData
                {
                    Id = id,
                    Type = type,
                    DataPath = dataPath,
                    Hashes = new Dictionary<string, string>
                    {
                        ["dHash"] = dHash,
                        ["pHash"] = pHash
                    }
                }))
                    throw new Exception(
                        $"통합 아이템 ID 중복: {id}");
            }
        }

        if (items.Count == 0)
            throw new Exception("통합할 아이템 데이터가 없습니다.");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        var indexJson = JsonSerializer.Serialize(
            items.Values, options);

        var tempIndexPath = IndexPath + ".tmp";

        await File.WriteAllTextAsync(tempIndexPath, indexJson);

        File.Move(tempIndexPath, IndexPath, true);

        Console.WriteLine(
            $"[SUCCESS] 통합 아이템 목록 {items.Count}개 저장 완료");
    }

    public static async Task CollectCompatibilityAsync()
    {
        await Compatibility.CollectAsync(
            "https://op.gg/ko/tft/meta-trends/item?region=kr&category=artifact",
            "artifact");

        await Compatibility.CollectAsync(
            "https://op.gg/ko/tft/meta-trends/item?region=kr&category=radiant",
            "radiant");
    }

    private sealed class ItemIndexData
    {
        public string Id { get; set; } = "";
        public string Type { get; set; } = "";
        public string DataPath { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }
}