using System.Text.Json;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;

namespace Tactical_Research;

internal static class Champions
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/champion?region=kr";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Champions");

    private static readonly string ImagePath =
        Path.Combine(DirectoryPath, "Images");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "data.json");

    public static async Task CollectAsync()
    {
        if (File.Exists(JsonPath))
        {
            Console.WriteLine("[INFO] 기존 챔피언 데이터 존재 - 수집 생략");
            return;
        }

        Directory.CreateDirectory(ImagePath);

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 챔피언 목록 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') " +
            "and contains(@class, ':h-12')]/tr");

        if (rows == null || rows.Count == 0)
            throw new Exception("챔피언 목록을 찾을 수 없습니다.");

        var championUrls = new HashSet<string>();

        foreach (var row in rows)
        {
            var link = row.SelectSingleNode(".//a[@href]");

            if (link == null)
                continue;

            var href = HtmlEntity.DeEntitize(
                link.GetAttributeValue("href", ""));

            if (string.IsNullOrWhiteSpace(href))
                continue;

            var championUrl = new Uri(new Uri(Url), href);

            championUrls.Add(championUrl.AbsoluteUri);
        }

        if (championUrls.Count == 0)
            throw new Exception("챔피언 상세 페이지를 찾을 수 없습니다.");

        Console.WriteLine(
            $"[INFO] 챔피언 {championUrls.Count}개 발견");

        var champions = new List<ChampionData>();

        foreach (var championUrl in championUrls)
        {
            Console.WriteLine(
                $"[INFO] 챔피언 상세 페이지 요청: {championUrl}");

            var championHtml = await client.GetStringAsync(championUrl);

            var championDocument = new HtmlDocument();
            championDocument.LoadHtml(championHtml);

            var nameNode = championDocument.DocumentNode.SelectSingleNode(
                "//span[@class='flex flex-wrap items-center gap-2']/span");

            var imageNode = championDocument.DocumentNode.SelectSingleNode(
                "//div[contains(concat(' ', normalize-space(@class), ' '), ' space-y-2 ')]//img");

            if (nameNode == null || imageNode == null)
                throw new Exception(
                    $"챔피언 정보 탐색 실패: {championUrl}");

            var name = HtmlEntity.DeEntitize(
                nameNode.InnerText).Trim();

            var source = HtmlEntity.DeEntitize(
                imageNode.GetAttributeValue("src", "")).Trim();

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(source))
                throw new Exception(
                    $"챔피언 정보 누락: {championUrl}");

            var imageUrl = new Uri(new Uri(championUrl), source);

            using var imageResponse = await client.GetAsync(imageUrl);

            imageResponse.EnsureSuccessStatusCode();

            var imageBytes =
                await imageResponse.Content.ReadAsByteArrayAsync();

            var contentType =
                imageResponse.Content.Headers.ContentType?.MediaType;

            var extension =
                Path.GetExtension(imageUrl.AbsolutePath).ToLowerInvariant();

            var isSvg =
                extension == ".svg" || contentType == "image/svg+xml";

            if (isSvg)
                extension = ".png";

            if (string.IsNullOrEmpty(extension))
                extension = ".img";

            var id = $"champion_{champions.Count + 1:D3}";
            var fileName = id + extension;
            var filePath = Path.Combine(ImagePath, fileName);

            if (isSvg)
            {
                using var stream = new MemoryStream(imageBytes);
                using var svg = new SKSvg();

                if (svg.Load(stream) == null)
                    throw new Exception($"SVG 로드 실패: {name}");

                svg.Save(
                    filePath,
                    SKColors.Transparent,
                    SKEncodedImageFormat.Png,
                    100,
                    1f,
                    1f);

                if (!File.Exists(filePath) ||
                    new FileInfo(filePath).Length == 0)
                    throw new Exception($"PNG 변환 실패: {name}");
            }
            else
            {
                await File.WriteAllBytesAsync(filePath, imageBytes);
            }

            champions.Add(new ChampionData
            {
                Id = id,
                Name = name,
                Image = $"Images/{fileName}",
                SourceUrl = championUrl
            });

            Console.WriteLine(
                $"[PROGRESS] {champions.Count}/{championUrls.Count} - {name}");
        }

        var json = JsonSerializer.Serialize(
            champions,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = System.Text.Encodings.Web
                    .JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

        await File.WriteAllTextAsync(JsonPath, json);

        Console.WriteLine(
            $"[SUCCESS] 챔피언 {champions.Count}개 수집 완료");
    }

    private sealed class ChampionData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Image { get; set; } = "";
        public string SourceUrl { get; set; } = "";

        public Dictionary<string, object?> Attributes { get; set; } = new();
    }
}