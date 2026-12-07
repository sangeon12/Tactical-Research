using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Synergy
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/synergy?category=radiant";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Roster", "Synergy");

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

        Console.WriteLine("[INFO] 시너지 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') " +
            "and contains(@class, ':h-12')]/tr");

        if (rows == null || rows.Count == 0)
            throw new Exception("시너지 목록을 찾을 수 없습니다.");

        var synergies = new Dictionary<string, SynergyData>();

        foreach (var row in rows)
        {
            var iconNode = row.SelectSingleNode(
                ".//span[contains(@style, '--tft-trait-icon')]");

            var nameNode = row.SelectSingleNode(
                ".//span[contains(@class, " +
                "'text-ui-text-primary block truncate text-sm leading-5')]");

            var levelNode = row.SelectSingleNode(
                ".//span[contains(@class, '--builder-trait-color') " +
                "and contains(@class, 'min-w-5') " +
                "and contains(@class, '--badge-icon-size:12px')]");

            if (iconNode == null ||
                nameNode == null ||
                levelNode == null)
                throw new Exception("시너지 정보 탐색 실패");

            var name = HtmlEntity.DeEntitize(
                nameNode.InnerText).Trim();

            var style = HtmlEntity.DeEntitize(
                iconNode.GetAttributeValue("style", ""));

            var match = Regex.Match(
                style,
                @"--tft-trait-icon\s*:\s*url\(\s*[""']?(?<url>[^""')]+)[""']?\s*\)");

            if (!match.Success)
                throw new Exception(
                    $"시너지 이미지 URL 추출 실패: {name}");

            var source = match.Groups["url"].Value.Trim();

            var imageUrl = new Uri(new Uri(Url), source);

            var id = Uri.UnescapeDataString(
                Path.GetFileNameWithoutExtension(
                    imageUrl.AbsolutePath));

            if (string.IsNullOrWhiteSpace(id) ||
                id == "." || id == ".." ||
                id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                id.Any(char.IsControl))
                throw new Exception(
                    $"시너지 ID 추출 실패: {name}");

            var levelText = HtmlEntity.DeEntitize(
                levelNode.InnerText).Trim();

            if (!int.TryParse(levelText, out var maxLevel))
                throw new Exception(
                    $"시너지 단계 추출 실패: {name}");

            if (synergies.TryGetValue(id, out var existing))
            {
                if (existing.Name != name)
                    throw new Exception(
                        $"시너지 ID 충돌: {id}");

                existing.MaxLevel =
                    Math.Max(existing.MaxLevel, maxLevel);

                continue;
            }

            using var response = await client.GetAsync(imageUrl);

            response.EnsureSuccessStatusCode();

            var imageBytes =
                await response.Content.ReadAsByteArrayAsync();

            var contentType =
                response.Content.Headers.ContentType?.MediaType;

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

            var fileName = id + extension;
            var filePath = Path.Combine(ImagePath, fileName);

            if (isSvg)
            {
                using var stream = new MemoryStream(imageBytes);
                using var svg = new SKSvg();

                if (svg.Load(stream) == null)
                    throw new Exception(
                        $"SVG 로드 실패: {name}");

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
                throw new Exception(
                    $"시너지 이미지 저장 실패: {name}");

            var (dHash, pHash) = ImageHash.Compute(filePath);

            synergies.Add(id, new SynergyData
            {
                Id = id,
                Name = name,
                MaxLevel = maxLevel,
                Image = $"Images/{fileName}",
                Hashes = new Dictionary<string, string>
                {
                    ["dHash"] = dHash,
                    ["pHash"] = pHash
                }
            });

            Console.WriteLine(
                $"[PROGRESS] {synergies.Count} - {name}");
        }

        if (synergies.Count == 0)
            throw new Exception("수집된 시너지가 없습니다.");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        await File.WriteAllTextAsync(
            JsonPath,
            JsonSerializer.Serialize(synergies.Values, options));

        var backupPath = DirectoryPath + "-Backup";

        if (Directory.Exists(backupPath))
            throw new Exception(
                "기존 시너지 백업 폴더가 남아 있습니다.");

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
            $"[SUCCESS] 시너지 {synergies.Count}개 저장 완료");
    }

    private sealed class SynergyData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int MaxLevel { get; set; }
        public string Image { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }
}