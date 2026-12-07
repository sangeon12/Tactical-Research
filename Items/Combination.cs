using System.Text.Json;
using System.Text.Encodings.Web;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Combination
{
    private static readonly string Url =
        "https://op.gg/ko/tft/game-guide/items";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Items", "Combination");

    private static readonly string TempPath =
        DirectoryPath + "-Temp";

    private static readonly string ImagePath =
        Path.Combine(TempPath, "Images");

    public static async Task CollectAsync()
    {
        if (Directory.Exists(TempPath))
            Directory.Delete(TempPath, true);

        Directory.CreateDirectory(ImagePath);

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var table = document.DocumentNode.SelectSingleNode(
            "//table[contains(@class, 'caption-bottom') " +
            "and contains(@class, 'border-separate') " +
            "and contains(@class, 'border-spacing-1') " +
            "and contains(@class, 'table-auto')]");

        if (table == null)
            throw new Exception("조합 아이템 테이블 탐색 실패");

        var headerRow = table.SelectSingleNode("./thead/tr");
        var bodyRows = table.SelectNodes("./tbody/tr");

        if (headerRow == null || bodyRows == null)
            throw new Exception("조합 아이템 행 탐색 실패");

        var headerCells = headerRow.SelectNodes("./th");

        if (headerCells == null || headerCells.Count < 2)
            throw new Exception("기본 아이템 탐색 실패");

        var width = headerCells.Count;
        var height = bodyRows.Count + 1;

        var grid = new ItemCell?[height, width];

        for (int x = 1; x < width; x++)
        {
            grid[0, x] = ExtractItem(headerCells[x]);
        }

        for (int y = 0; y < bodyRows.Count; y++)
        {
            var row = bodyRows[y];

            var componentCell = row.SelectSingleNode("./th");
            var completedCells = row.SelectNodes("./td");

            if (componentCell == null)
                throw new Exception(
                    $"기본 아이템 탐색 실패: Y={y + 1}");

            if (completedCells == null ||
                completedCells.Count != width - 1)
                throw new Exception(
                    $"그리드 열 개수 불일치: Y={y + 1}");

            grid[y + 1, 0] = ExtractItem(componentCell, true);

            for (int x = 0; x < completedCells.Count; x++)
            {
                grid[y + 1, x + 1] =
                    ExtractItem(completedCells[x], true);
            }
        }

        var components = new Dictionary<string, ComponentData>();
        var combinations = new Dictionary<string, CombinationData>();

        for (int x = 1; x < width; x++)
        {
            var item = grid[0, x];

            if (item == null)
                throw new Exception($"상단 기본 아이템 누락: X={x}");

            await SaveComponentAsync(client, item, components);
        }

        for (int y = 1; y < height; y++)
        {
            var item = grid[y, 0];

            if (item == null)
                throw new Exception($"좌측 기본 아이템 누락: Y={y}");

            await SaveComponentAsync(client, item, components);
        }

        for (int y = 1; y < height; y++)
        {
            for (int x = 1; x < width; x++)
            {
                var item = grid[y, x];

                if (item == null)
                    continue;

                var first = grid[0, x];
                var second = grid[y, 0];

                if (first == null || second == null)
                    throw new Exception(
                        $"조합 아이템 매핑 실패: {item.Name}");

                if (!components.ContainsKey(first.Id) ||
                    !components.ContainsKey(second.Id))
                    throw new Exception(
                        $"기본 아이템 ID 탐색 실패: {item.Name}");

                var componentIds = new[]
                {
                    first.Id,
                    second.Id
                };

                if (combinations.TryGetValue(item.Id, out var existing))
                {
                    if (existing.Name != item.Name ||
                        !existing.ComponentIds
                            .OrderBy(id => id, StringComparer.Ordinal)
                            .SequenceEqual(componentIds
                                .OrderBy(id => id, StringComparer.Ordinal)))
                        throw new Exception(
                            $"조합 아이템 ID 충돌: {item.Id}");

                    continue;
                }

                if (components.ContainsKey(item.Id))
                    throw new Exception(
                        $"기본 및 조합 아이템 ID 충돌: {item.Id}");

                var (image, hashes) =
                    await SaveImageAsync(client, item);

                combinations.Add(item.Id, new CombinationData
                {
                    Id = item.Id,
                    Name = item.Name,
                    Image = image,
                    Hashes = hashes,
                    ComponentIds = componentIds
                });
            }
        }

        if (components.Count == 0 || combinations.Count == 0)
            throw new Exception("수집된 조합 데이터가 없습니다.");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        await File.WriteAllTextAsync(
            Path.Combine(TempPath, "Components.json"),
            JsonSerializer.Serialize(components.Values, options));

        await File.WriteAllTextAsync(
            Path.Combine(TempPath, "Combinations.json"),
            JsonSerializer.Serialize(combinations.Values, options));

        var backupPath = DirectoryPath + "-Backup";

        if (Directory.Exists(backupPath))
            throw new Exception("기존 조합 아이템 백업 폴더가 남아 있습니다.");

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
            $"[SUCCESS] 기본 아이템 {components.Count}개 저장 완료");

        Console.WriteLine(
            $"[SUCCESS] 조합 아이템 {combinations.Count}개 저장 완료");
    }

    private static ItemCell? ExtractItem(
        HtmlNode cell, bool deep = false)
    {
        var button = cell.SelectSingleNode(
            deep
                ? ".//button[@aria-label]"
                : "./button[@aria-label]");

        if (button == null)
            return null;

        var image = button.SelectSingleNode(".//img[@src]");

        if (image == null)
            return null;

        var name = HtmlEntity.DeEntitize(
            button.GetAttributeValue("aria-label", "")).Trim();

        var source = HtmlEntity.DeEntitize(
            image.GetAttributeValue("src", "")).Trim();

        if (string.IsNullOrWhiteSpace(name) ||
            string.IsNullOrWhiteSpace(source))
            return null;

        var imageUrl = new Uri(new Uri(Url), source);

        var id = Uri.UnescapeDataString(
            Path.GetFileNameWithoutExtension(imageUrl.AbsolutePath));

        if (string.IsNullOrWhiteSpace(id) ||
            id == "." || id == ".." ||
            id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
            id.Any(char.IsControl))
            throw new Exception($"아이템 ID 추출 실패: {name}");

        return new ItemCell
        {
            Id = id,
            Name = name,
            ImageUrl = imageUrl.AbsoluteUri
        };
    }

    private static async Task SaveComponentAsync(
        HttpClient client,
        ItemCell item,
        Dictionary<string, ComponentData> components)
    {
        if (components.TryGetValue(item.Id, out var existing))
        {
            if (existing.Name != item.Name)
                throw new Exception(
                    $"기본 아이템 ID 충돌: {item.Id}");

            return;
        }

        var (image, hashes) = await SaveImageAsync(client, item);

        components.Add(item.Id, new ComponentData
        {
            Id = item.Id,
            Name = item.Name,
            Image = image,
            Hashes = hashes
        });
    }

    private static async Task<(
        string Image,
        Dictionary<string, string> Hashes
    )> SaveImageAsync(HttpClient client, ItemCell item)
    {
        using var response = await client.GetAsync(item.ImageUrl);

        response.EnsureSuccessStatusCode();

        var imageBytes =
            await response.Content.ReadAsByteArrayAsync();

        var contentType =
            response.Content.Headers.ContentType?.MediaType;

        var imageUrl = new Uri(item.ImageUrl);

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

        var fileName = item.Id + extension;
        var filePath = Path.Combine(ImagePath, fileName);

        if (isSvg)
        {
            using var stream = new MemoryStream(imageBytes);
            using var svg = new SKSvg();

            if (svg.Load(stream) == null)
                throw new Exception(
                    $"SVG 로드 실패: {item.Name}");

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
            await File.WriteAllBytesAsync(filePath, imageBytes);
        }

        if (!File.Exists(filePath) ||
            new FileInfo(filePath).Length == 0)
            throw new Exception(
                $"이미지 저장 실패: {item.Name}");

        var (dHash, pHash) = ImageHash.Compute(filePath);

        return (
            $"Images/{fileName}",
            new Dictionary<string, string>
            {
                ["dHash"] = dHash,
                ["pHash"] = pHash
            }
        );
    }

    private sealed class ItemCell
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string ImageUrl { get; set; } = "";
    }

    private sealed class ComponentData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Image { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }

    private sealed class CombinationData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Image { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
        public string[] ComponentIds { get; set; } = [];
    }
}