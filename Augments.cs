using System.Text.Json;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Augments
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/augments";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Augments");

    private static readonly string TempPath =
        Path.Combine("TFT-Data", "Augments-Temp");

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

        Console.WriteLine("[INFO] 증강체 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var tierNodes = document.DocumentNode.SelectNodes(
            "//div[contains(concat(' ', normalize-space(@class), ' '), ' relative ') " +
            "and contains(concat(' ', normalize-space(@class), ' '), ' min-w-0 ')]/div/div[@aria-label]");

        if (tierNodes == null || tierNodes.Count == 0)
            throw new Exception("증강체 티어 목록을 찾을 수 없습니다.");

        var augments = new List<AugmentData>();
        var collected = new HashSet<string>();

        var validTiers = new HashSet<string>
        {
            "OP", "S", "A", "B", "C"
        };

        foreach (var tierNode in tierNodes)
        {
            var tier = HtmlEntity.DeEntitize(
                tierNode.GetAttributeValue("aria-label", "")).Trim();

            if (!validTiers.Contains(tier))
                continue;

            var augmentNodes = tierNode.SelectNodes(
                "./div[2]/div");

            if (augmentNodes == null || augmentNodes.Count == 0)
            {
                Console.WriteLine(
                    $"[WARNING] {tier} 티어 증강체 없음");

                continue;
            }

            Console.WriteLine(
                $"[INFO] {tier} 티어 증강체 {augmentNodes.Count}개 발견");

            foreach (var augmentNode in augmentNodes)
            {
                var name = HtmlEntity.DeEntitize(
                    augmentNode.GetAttributeValue("aria-label", "")).Trim();

                var imageNode = augmentNode.SelectSingleNode(
                    "./span[1]/img");

                if (string.IsNullOrWhiteSpace(name) || imageNode == null)
                    throw new Exception(
                        $"증강체 정보 탐색 실패: {tier} / {name}");

                var source = HtmlEntity.DeEntitize(
                    imageNode.GetAttributeValue("src", "")).Trim();

                if (string.IsNullOrWhiteSpace(source))
                    throw new Exception(
                        $"증강체 이미지 주소 누락: {name}");

                var imageUrl = new Uri(new Uri(Url), source);

                using var imageResponse =
                    await client.GetAsync(imageUrl);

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

                if (isSvg)
                    extension = ".png";

                if (string.IsNullOrEmpty(extension))
                {
                    extension = contentType switch
                    {
                        "image/png" => ".png",
                        "image/jpeg" => ".jpg",
                        "image/webp" => ".webp",
                        "image/gif" => ".gif",
                        _ => ".img"
                    };
                }

                var id = Uri.UnescapeDataString(
                    Path.GetFileNameWithoutExtension(imageUrl.AbsolutePath));
                
                if (string.IsNullOrWhiteSpace(id) ||
                    id == "." || id == ".." ||
                    id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                    id.Any(char.IsControl))
                    throw new Exception($"증강체 ID 추출 실패: {name}");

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

                augments.Add(new AugmentData
                {
                    Id = id,
                    Name = name,
                    Tier = tier,
                    Image = $"Images/{fileName}",
                    Hashes = new Dictionary<string, string>
                    {
                        ["dHash"] = dHash,
                        ["pHash"] = pHash
                    }
                });

                Console.WriteLine(
                    $"[PROGRESS] {augments.Count} - [{tier}] {name}");
            }
        }

        if (augments.Count == 0)
            throw new Exception("수집된 증강체가 없습니다.");

        var json = JsonSerializer.Serialize(
            augments,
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
            throw new Exception("이전 증강체 백업 폴더가 남아 있습니다.");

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
            $"[SUCCESS] 증강체 {augments.Count}개 갱신 완료");
    }

    private sealed class AugmentData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Tier { get; set; } = "";
        public string Image { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }
}