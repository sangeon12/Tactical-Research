using System.Text.Json;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;

namespace Tactical_Research;

internal static class Items
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/item?region=kr";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Items");

    private static readonly string ImagePath =
        Path.Combine(DirectoryPath, "Images");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "data.json");

    public static async Task CollectAsync()
    {
        if (File.Exists(JsonPath))
        {
            Console.WriteLine("[INFO] 기존 아이템 데이터 존재 - 수집 생략");
            return;
        }

        Directory.CreateDirectory(ImagePath);

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 아이템 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes("//tbody[contains(@class, ':shadow-none') and contains(@class, ':h-12')]/tr");

        if (rows == null || rows.Count == 0)
            throw new Exception("아이템 목록을 찾을 수 없습니다.");

        var items = new List<ItemData>();
        var collected = new HashSet<string>();

        Console.WriteLine($"[INFO] 아이템 행 {rows.Count}개 발견");

        foreach (var row in rows)
        {
            var image = row.SelectSingleNode(".//img[@alt and @src]");

            if (image == null)
                continue;

            var name = HtmlEntity.DeEntitize(
                image.GetAttributeValue("alt", "")).Trim();

            var source = HtmlEntity.DeEntitize(
                image.GetAttributeValue("src", ""));

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(source))
                continue;

            if (!collected.Add(name))
                continue;

            var imageUrl = new Uri(new Uri(Url), source);

            using var imageResponse = await client.GetAsync(imageUrl);

            imageResponse.EnsureSuccessStatusCode();

            var imageBytes = await imageResponse.Content.ReadAsByteArrayAsync();
            var contentType = imageResponse.Content.Headers.ContentType?.MediaType;
            var extension = Path.GetExtension(imageUrl.AbsolutePath).ToLowerInvariant();

            var isSvg = extension == ".svg" || contentType == "image/svg+xml";

            if (isSvg)
                extension = ".png";

            if (string.IsNullOrEmpty(extension))
                extension = ".img";

            var id = $"item_{items.Count + 1:D3}";
            var fileName = id + extension;
            var filePath = Path.Combine(ImagePath, fileName);

            if (isSvg)
            {
                using var stream = new MemoryStream(imageBytes);
                using var svg = new SKSvg();

                if (svg.Load(stream) == null)
                    throw new Exception($"SVG 로드 실패: {name}");

                svg.Save(filePath, SKColors.Transparent, SKEncodedImageFormat.Png, 100, 1f, 1f);

                if (!File.Exists(filePath) || new FileInfo(filePath).Length == 0)
                    throw new Exception($"PNG 변환 실패: {name}");

                Console.WriteLine($"[INFO] SVG → PNG 변환 완료: {name}");
            }
            else
            {
                await File.WriteAllBytesAsync(filePath, imageBytes);
            }

            items.Add(new ItemData(
                id,
                name,
                $"Images/{fileName}"
            ));

            Console.WriteLine(
                $"[PROGRESS] {items.Count}/{rows.Count} - {name}");
        }

        if (items.Count == 0)
            throw new Exception("수집된 아이템이 없습니다.");

        var json = JsonSerializer.Serialize(items,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = System.Text.Encodings.Web
                    .JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

        await File.WriteAllTextAsync(JsonPath, json);

        Console.WriteLine(
            $"[SUCCESS] 아이템 {items.Count}개 수집 완료");
    }

    private record ItemData(
        string Id,
        string Name,
        string Image
    );
}