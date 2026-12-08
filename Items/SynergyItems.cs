using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class SynergyItems
{
    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Items", "Synergy");

    private static readonly string ImagePath =
        Path.Combine(DirectoryPath, "Images");

    private static readonly string JsonPath =
        Path.Combine(DirectoryPath, "data.json");

    private static readonly string IndexPath =
        Path.Combine("TFT-Data", "Items", "index.json");

    public const string DataPath = "Synergy/data.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task InitializeAsync()
    {
        if (Directory.Exists(DirectoryPath))
            Directory.Delete(DirectoryPath, true);

        Directory.CreateDirectory(ImagePath);

        await File.WriteAllTextAsync(JsonPath, "[]");
    }

    public static async Task<string> RegisterAsync(
        string id,
        string name,
        Uri imageUrl)
    {
        if (string.IsNullOrWhiteSpace(id) ||
            id == "." || id == ".." ||
            id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
            id.Any(char.IsControl))
            throw new Exception($"시너지 아이템 ID 오류: {id}");

        Directory.CreateDirectory(ImagePath);

        var items = JsonNode.Parse(
            await File.ReadAllTextAsync(JsonPath))?.AsArray()
            ?? throw new Exception("시너지 아이템 JSON 로드 실패");

        var index = JsonNode.Parse(
            await File.ReadAllTextAsync(IndexPath))?.AsArray()
            ?? throw new Exception("통합 아이템 JSON 로드 실패");

        var existingItem = items
            .OfType<JsonObject>()
            .FirstOrDefault(item =>
                item["id"]?.GetValue<string>() == id);

        var existingIndex = index
            .OfType<JsonObject>()
            .FirstOrDefault(item =>
                item["id"]?.GetValue<string>() == id);

        if (existingIndex != null)
        {
            if (existingIndex["type"]?.GetValue<string>() != "synergy")
                throw new Exception($"기존 아이템 ID 충돌: {id}");

            if (existingItem != null)
                return id;

            throw new Exception($"시너지 아이템 참조 데이터 누락: {id}");
        }

        JsonObject itemData;

        if (existingItem != null)
        {
            itemData = existingItem;
        }
        else
        {
            using var client = new HttpClient();

            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Tactical-Research/1.0");

            var filePath = await DownloadImageAsync(
                client, imageUrl, id);

            var fileName = Path.GetFileName(filePath);

            var (dHash, pHash) =
                ImageHash.Compute(filePath);

            itemData = new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["image"] = $"Images/{fileName}",
                ["hashes"] = new JsonObject
                {
                    ["dHash"] = dHash,
                    ["pHash"] = pHash
                }
            };

            items.Add(itemData);
        }

        var indexData = new JsonObject
        {
            ["id"] = id,
            ["type"] = "synergy",
            ["dataPath"] = DataPath,
            ["hashes"] = itemData["hashes"]?.DeepClone()
                ?? throw new Exception($"해시 데이터 누락: {id}")
        };

        index.Add(indexData);

        var tempJsonPath = JsonPath + ".tmp";
        var tempIndexPath = IndexPath + ".tmp";

        await File.WriteAllTextAsync(
            tempJsonPath,
            items.ToJsonString(Options));

        await File.WriteAllTextAsync(
            tempIndexPath,
            index.ToJsonString(Options));

        File.Move(tempJsonPath, JsonPath, true);
        File.Move(tempIndexPath, IndexPath, true);

        Console.ForegroundColor = ConsoleColor.Green;

        Console.WriteLine(
            $"[SUCCESS] 시너지 아이템 등록 완료: {name} / {id}");

        Console.ResetColor();

        return id;
    }

    private static async Task<string> DownloadImageAsync(
        HttpClient client,
        Uri imageUrl,
        string id)
    {
        if (imageUrl.Scheme != Uri.UriSchemeHttp &&
            imageUrl.Scheme != Uri.UriSchemeHttps)
            throw new Exception(
                $"지원하지 않는 이미지 URL: {imageUrl}");

        using var response =
            await client.GetAsync(imageUrl);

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
                    $"SVG 로드 실패: {imageUrl}");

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
                $"이미지 저장 실패: {imageUrl}");

        return filePath;
    }
}