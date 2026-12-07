using System.Text.Json;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Radiant
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/item?region=kr&category=radiant";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Items", "Radiant");

    private static readonly string TempPath =
        DirectoryPath + "-Temp";

    private static readonly string ImagePath =
        Path.Combine(TempPath, "Images");

    private static readonly string JsonPath =
        Path.Combine(TempPath, "data.json");

    public static async Task CollectAsync()
    {
        if (Directory.Exists(TempPath))
            Directory.Delete(TempPath, true);

        Directory.CreateDirectory(ImagePath);

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 찬란한 아이템 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') " +
            "and contains(@class, ':h-12')]/tr");

        if (rows == null || rows.Count == 0)
            throw new Exception("찬란한 아이템 목록을 찾을 수 없습니다.");

        Console.WriteLine(
            $"[INFO] 찬란한 아이템 {rows.Count}개 발견");

        var radiants = new List<RadiantData>();
        var collected = new HashSet<string>();

        foreach (var row in rows)
        {
            var imageNode = row.SelectSingleNode(
                ".//img[@alt and @src]");

            if (imageNode == null)
                throw new Exception("찬란한 아이템 이미지 태그 탐색 실패");

            var name = HtmlEntity.DeEntitize(
                imageNode.GetAttributeValue("alt", "")).Trim();

            var source = HtmlEntity.DeEntitize(
                imageNode.GetAttributeValue("src", "")).Trim();

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(source))
                throw new Exception("찬란한 아이템 이름 또는 이미지 주소 누락");

            var imageUrl = new Uri(new Uri(Url), source);

            using var imageResponse = await client.GetAsync(imageUrl);

            imageResponse.EnsureSuccessStatusCode();

            var imageBytes =
                await imageResponse.Content.ReadAsByteArrayAsync();

            var contentType =
                imageResponse.Content.Headers.ContentType?.MediaType;

            var extension =
                Path.GetExtension(imageUrl.AbsolutePath)
                    .ToLowerInvariant();

            var isSvg =
                extension == ".svg" ||
                contentType == "image/svg+xml";

            extension = isSvg ? ".png" : contentType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/webp" => ".webp",
                "image/gif" => ".gif",
                "image/bmp" => ".bmp",
                "image/tiff" => ".tiff",
                "image/avif" => ".avif",
                "image/x-icon" => ".ico",
                "image/vnd.microsoft.icon" => ".ico",
                "image/heic" => ".heic",
                "image/heif" => ".heif",
                _ => string.IsNullOrEmpty(extension)
                    ? ".img"
                    : extension
            };

            var id = Uri.UnescapeDataString(
                Path.GetFileNameWithoutExtension(imageUrl.AbsolutePath));

            if (string.IsNullOrWhiteSpace(id) ||
                id == "." || id == ".." ||
                id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                id.Any(char.IsControl))
                throw new Exception($"아이템 ID 추출 실패: {name}");

            if (!collected.Add(id))
                continue;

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
            }
            else
            {
                await File.WriteAllBytesAsync(
                    filePath, imageBytes);
            }

            if (!File.Exists(filePath) ||
                new FileInfo(filePath).Length == 0)
                throw new Exception($"이미지 저장 실패: {name}");

            var (dHash, pHash) = ImageHash.Compute(filePath);

            radiants.Add(new RadiantData
            {
                Id = id,
                Name = name,
                Rank = radiants.Count + 1,
                Image = $"Images/{fileName}",
                Hashes = new Dictionary<string, string>
                {
                    ["dHash"] = dHash,
                    ["pHash"] = pHash
                }
            });

            Console.WriteLine(
                $"[PROGRESS] {radiants.Count}/{rows.Count} - {name}");
        }

        if (radiants.Count == 0)
            throw new Exception("수집된 찬란한 아이템이 없습니다.");

        var json = JsonSerializer.Serialize(
            radiants,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = System.Text.Encodings.Web
                    .JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

        await File.WriteAllTextAsync(JsonPath, json);

        var backupPath = DirectoryPath + "-Backup";

        if (Directory.Exists(backupPath))
            throw new Exception("기존 찬란한 아이템 백업 폴더가 남아 있습니다.");

        if (Directory.Exists(DirectoryPath))
            Directory.Move(DirectoryPath, backupPath);

        try
        {
            Directory.Move(TempPath, DirectoryPath);
        }
        catch
        {
            if (Directory.Exists(backupPath))
                Directory.Move(backupPath, DirectoryPath);

            throw;
        }

        if (Directory.Exists(backupPath))
            Directory.Delete(backupPath, true);

        Console.WriteLine(
            $"[SUCCESS] 찬란한 아이템 {radiants.Count}개 갱신 완료");
    }

    private sealed class RadiantData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Rank { get; set; }
        public string Image { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }
}