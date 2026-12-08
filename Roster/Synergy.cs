using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Synergy
{
    private const string Url =
        "https://op.gg/ko/tft/game-guide/synergy";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Roster", "Synergy");

    private static readonly string TempPath =
        DirectoryPath + "-Temp";

    private static readonly string ImagePath =
        Path.Combine(TempPath, "Images");

    private static readonly string JsonPath =
        Path.Combine(TempPath, "data.json");

    private static readonly string ChampionJsonPath =
        Path.Combine(
            "TFT-Data", "Roster", "Champions", "data.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task CollectAsync()
    {
        var backupPath = DirectoryPath + "-Backup";

        if (Directory.Exists(backupPath))
            throw new Exception(
                "기존 시너지 백업 폴더가 남아 있습니다.");

        if (Directory.Exists(TempPath))
            Directory.Delete(TempPath, true);

        Directory.CreateDirectory(ImagePath);

        if (!File.Exists(ChampionJsonPath))
            throw new Exception("챔피언 데이터가 없습니다.");

        var championJson =
            await File.ReadAllTextAsync(ChampionJsonPath);

        var champions = JsonNode.Parse(championJson)?.AsArray()
            ?? throw new Exception("챔피언 JSON 로드 실패");

        var championIndex =
            new Dictionary<string, JsonObject>(
                StringComparer.Ordinal);

        foreach (var champion in champions)
        {
            if (champion is not JsonObject championObject)
                continue;

            var id = championObject["id"]?.GetValue<string>();

            if (string.IsNullOrWhiteSpace(id))
                throw new Exception("챔피언 ID 누락");

            championObject["synergyIds"] = new JsonArray();

            if (!championIndex.TryAdd(id, championObject))
                throw new Exception($"챔피언 ID 중복: {id}");
        }

        if (championIndex.Count == 0)
            throw new Exception("챔피언 참조 데이터가 없습니다.");

        Console.WriteLine(
            $"[INFO] 챔피언 참조 데이터 {championIndex.Count}개 로드");

        using var client = new HttpClient();

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Tactical-Research/1.0");

        Console.WriteLine("[INFO] 시너지 페이지 요청");

        var html = await client.GetStringAsync(Url);

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var synergyNodes = document.DocumentNode.SelectNodes(
            "//div[@class='grid grid-cols-2 gap-2 " +
            "md:grid-cols-3 lg:grid-cols-4']/div");

        if (synergyNodes == null || synergyNodes.Count == 0)
            throw new Exception("시너지 목록 탐색 실패");

        Console.WriteLine(
            $"[INFO] 시너지 {synergyNodes.Count}개 발견");

        var synergies = new List<SynergyData>();

        var collectedIds = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var synergyNode in synergyNodes)
        {
            var children = synergyNode.SelectNodes("./div")?.ToList();

            if (children != null && children.Count > 0)
            {
                if (children[0].GetAttributeValue("class", "").Trim() ==
                    "pointer-events-none absolute inset-x-0 top-0 -z-10 aspect-[2/1] opacity-40 [mask-image:linear-gradient(#000,transparent)]")
                {
                    children.RemoveAt(0);
                }
            }
            
            if (children == null || children.Count < 2)
                throw new Exception("시너지 데이터 구조 불일치");
            
            var infoNode = children[0];
            var championContainer = children[1];
            
            var levelContainer =
                children.Count >= 3 ? children[2] : null;

            var nameNode = infoNode.SelectSingleNode(".//h3");
            var imageNode = infoNode.SelectSingleNode(".//img[@src]");

            if (nameNode == null || imageNode == null)
                throw new Exception("시너지 이름 또는 이미지 탐색 실패");

            var name = HtmlEntity.DeEntitize(
                nameNode.InnerText).Trim();

            var source = HtmlEntity.DeEntitize(
                imageNode.GetAttributeValue("src", "")).Trim();

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(source))
                throw new Exception("시너지 기본 정보 누락");

            var imageUrl = new Uri(new Uri(Url), source);

            var id = ExtractId(imageUrl);

            if (string.IsNullOrWhiteSpace(id) ||
                id == "." || id == ".." ||
                id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                id.Any(char.IsControl))
                throw new Exception(
                    $"시너지 ID 추출 실패: {name}");

            if (!collectedIds.Add(id))
                throw new Exception(
                    $"시너지 ID 중복: {name} / {id}");

            var filePath = await DownloadImageAsync(
                client,
                imageUrl,
                id);

            var fileName = Path.GetFileName(filePath);

            var (dHash, pHash) =
                ImageHash.Compute(filePath);

            var levels = new List<int>();

            var levelNodes =
                levelContainer?.SelectNodes("./div");

            if (levelNodes != null)
            {
                foreach (var levelNode in levelNodes)
                {
                    var span = levelNode.SelectSingleNode("./span");

                    if (span == null)
                        throw new Exception(
                            $"시너지 단계 탐색 실패: {name}");

                    var levelText = HtmlEntity.DeEntitize(
                        span.InnerText).Trim();

                    if (!int.TryParse(levelText, out var level) ||
                        level <= 0)
                        throw new Exception(
                            $"시너지 단계 변환 실패: " +
                            $"{name} / {levelText}");

                    if (!levels.Contains(level))
                        levels.Add(level);
                }
            }

            var championNodes =
                championContainer.SelectNodes("./div");

            var mappedChampionIds = new HashSet<string>(
                StringComparer.Ordinal);

            if (championNodes != null)
            {
                foreach (var championNode in championNodes)
                {
                    var championImage =
                        championNode.SelectSingleNode(".//img[@src]");

                    if (championImage == null)
                    {
                        PrintError(
                            $"챔피언 이미지 탐색 실패: {name}");

                        continue;
                    }

                    var championSource = HtmlEntity.DeEntitize(
                        championImage.GetAttributeValue(
                            "src", "")).Trim();

                    if (string.IsNullOrWhiteSpace(championSource))
                    {
                        PrintError(
                            $"챔피언 이미지 주소 누락: {name}");

                        continue;
                    }

                    var championImageUrl = new Uri(
                        new Uri(Url),
                        championSource);

                    var championId =
                        ExtractId(championImageUrl);

                    if (!championIndex.TryGetValue(
                        championId, out var championObject))
                    {
                        PrintError(
                            $"챔피언 ID 매핑 실패: " +
                            $"{name} / {championId}");

                        continue;
                    }

                    if (!mappedChampionIds.Add(championId))
                        continue;

                    var synergyIds =
                        championObject["synergyIds"]!.AsArray();

                    synergyIds.Add(JsonValue.Create(id));
                }
            }

            synergies.Add(new SynergyData
            {
                Id = id,
                Name = name,
                Levels = levels.ToArray(),
                Image = $"Images/{fileName}",
                Hashes = new Dictionary<string, string>
                {
                    ["dHash"] = dHash,
                    ["pHash"] = pHash
                }
            });

            Console.WriteLine(
                $"[PROGRESS] {synergies.Count}/{synergyNodes.Count} - " +
                $"{name} / " +
                $"단계: [{string.Join(", ", levels)}] / " +
                $"챔피언: {mappedChampionIds.Count}개");
        }

        if (synergies.Count != synergyNodes.Count ||
            synergies.Count == 0)
            throw new Exception("시너지 수집 개수 불일치");

        await File.WriteAllTextAsync(
            JsonPath,
            JsonSerializer.Serialize(synergies, Options));

        var championTempPath = ChampionJsonPath + ".tmp";

        await File.WriteAllTextAsync(
            championTempPath,
            champions.ToJsonString(Options));

        if (Directory.Exists(DirectoryPath))
            Directory.Move(DirectoryPath, backupPath);

        var synergyMoved = false;

        try
        {
            Directory.Move(TempPath, DirectoryPath);

            synergyMoved = true;

            File.Move(
                championTempPath,
                ChampionJsonPath,
                true);
        }
        catch
        {
            if (synergyMoved &&
                Directory.Exists(DirectoryPath))
                Directory.Delete(DirectoryPath, true);

            if (Directory.Exists(backupPath))
                Directory.Move(backupPath, DirectoryPath);

            if (File.Exists(championTempPath))
                File.Delete(championTempPath);

            throw;
        }

        if (Directory.Exists(backupPath))
            Directory.Delete(backupPath, true);

        Console.WriteLine(
            $"[SUCCESS] 시너지 {synergies.Count}개 저장 완료");

        Console.WriteLine(
            "[SUCCESS] 챔피언 시너지 데이터 갱신 완료");
    }

    private static string ExtractId(Uri imageUrl)
    {
        return Uri.UnescapeDataString(
            Path.GetFileNameWithoutExtension(
                imageUrl.AbsolutePath));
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

        var filePath =
            Path.Combine(ImagePath, id + extension);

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
                filePath,
                imageBytes);
        }

        if (!File.Exists(filePath) ||
            new FileInfo(filePath).Length == 0)
            throw new Exception(
                $"이미지 저장 실패: {imageUrl}");

        return filePath;
    }

    private static void PrintError(string message)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"[ERROR] {message}");
        Console.ResetColor();
    }

    private sealed class SynergyData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int[] Levels { get; set; } = [];
        public string Image { get; set; } = "";

        public Dictionary<string, string> Hashes { get; set; } = new();
    }
}