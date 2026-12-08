using System.Numerics;
using System.Text.Json;
using System.Text.Encodings.Web;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class Champions
{
    private static readonly string Url =
        "https://op.gg/ko/tft/meta-trends/champion?region=kr";

    private static readonly string DirectoryPath =
        Path.Combine("TFT-Data", "Roster", "Champions");

    private static readonly string TempPath =
        DirectoryPath + "-Temp";

    private static readonly string ImagePath =
        Path.Combine(TempPath, "Images");

    private static readonly string MappingPath =
        Path.Combine(TempPath, "Mapping");

    private static readonly string JsonPath =
        Path.Combine(TempPath, "data.json");

    private static readonly string SynergyJsonPath =
        Path.Combine("TFT-Data", "Roster", "Synergy", "data.json");

    private static readonly string ItemDirectoryPath =
        Path.Combine("TFT-Data", "Items");

    private static readonly string ItemIndexPath =
        Path.Combine(ItemDirectoryPath, "index.json");

    private const int MaxHashDistance = 8;
    private const int MinCandidateGap = 4;

    public static async Task CollectAsync()
    {
        var backupPath = DirectoryPath + "-Backup";

        if (Directory.Exists(backupPath))
            throw new Exception("기존 챔피언 백업 폴더가 남아 있습니다.");

        if (Directory.Exists(TempPath))
            Directory.Delete(TempPath, true);

        Directory.CreateDirectory(ImagePath);
        Directory.CreateDirectory(MappingPath);

        var synergyReferences =
            await LoadReferencesAsync(SynergyJsonPath);

        var itemIndex =
            await LoadItemIndexAsync();

        var synergyCache =
            new Dictionary<string, string>();

        Console.WriteLine(
            $"[INFO] 시너지 참조 데이터 {synergyReferences.Count}개 로드");

        Console.WriteLine(
            $"[INFO] 통합 아이템 목록 {itemIndex.Count}개 로드");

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
                link.GetAttributeValue("href", "")).Trim();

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

        var collectedIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var championUrl in championUrls)
        {
            var championHtml =
                await client.GetStringAsync(championUrl);

            var championDocument = new HtmlDocument();
            championDocument.LoadHtml(championHtml);

            var nameNode = championDocument.DocumentNode.SelectSingleNode(
                "//span[@class='flex flex-wrap items-center gap-2']/span");

            var championArea = championDocument.DocumentNode.SelectSingleNode(
                "//div[contains(concat(' ', normalize-space(@class), ' '), " +
                "' space-y-2 ')][.//img]");

            var imageNode =
                championArea?.SelectSingleNode(".//img");

            if (nameNode == null ||
                championArea == null ||
                imageNode == null)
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

            var id = Uri.UnescapeDataString(
                Path.GetFileNameWithoutExtension(
                    imageUrl.AbsolutePath));

            if (string.IsNullOrWhiteSpace(id) ||
                id == "." || id == ".." ||
                id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
                id.Any(char.IsControl))
                throw new Exception(
                    $"챔피언 ID 추출 실패: {name}");

            if (!collectedIds.Add(id))
                throw new Exception(
                    $"챔피언 ID 중복: {name} / {id}");

            var costNode = championArea.SelectSingleNode(
                ".//span[contains(@class, 'bg-[var(--tft-avatar-cost)]') " +
                "and contains(@class, 'rounded-bl-[12px]') " +
                "and contains(@class, 'rounded-tr-[6px]')]");

            if (costNode == null)
                throw new Exception(
                    $"챔피언 코스트 탐색 실패: {name}");

            var costText = HtmlEntity.DeEntitize(
                costNode.InnerText).Trim();

            if (!int.TryParse(costText, out var cost) || cost <= 0)
                throw new Exception(
                    $"챔피언 코스트 변환 실패: {name} / {costText}");

            var filePath = await DownloadImageAsync(
                client,
                imageUrl,
                ImagePath,
                id);

            var fileName = Path.GetFileName(filePath);

            var (dHash, pHash) =
                ImageHash.Compute(filePath);

            var synergyNodes = championArea.SelectNodes(
                ".//span[contains(@class, 'flex items-center gap-1 text-white') " +
                "and contains(@class, 'max-md:leading-5')]");

            if (synergyNodes == null || synergyNodes.Count == 0)
                throw new Exception(
                    $"챔피언 시너지 탐색 실패: {name}");

            var synergyIds = new List<string>();

            foreach (var synergyNode in synergyNodes)
            {
                var synergyImage = synergyNode.SelectSingleNode(
                    ".//img[@src]");

                if (synergyImage == null)
                    throw new Exception(
                        $"시너지 이미지 탐색 실패: {name}");

                var synergySource = HtmlEntity.DeEntitize(
                    synergyImage.GetAttributeValue("src", "")).Trim();

                if (string.IsNullOrWhiteSpace(synergySource))
                    throw new Exception(
                        $"시너지 이미지 주소 누락: {name}");

                var synergyUrl = new Uri(
                    new Uri(championUrl),
                    synergySource);

                var synergyId = await MatchImageAsync(
                    client,
                    synergyUrl,
                    synergyReferences,
                    synergyCache,
                    $"{name} 시너지");

                if (!synergyIds.Contains(synergyId))
                    synergyIds.Add(synergyId);
            }

            var recommendationNodes =
                championDocument.DocumentNode.SelectNodes(
                    "//div[contains(concat(' ', normalize-space(@class), ' '), " +
                    "' w-[104px] ') " +
                    "and contains(concat(' ', normalize-space(@class), ' '), " +
                    "' shrink-0 ')]");

            if (recommendationNodes == null ||
                recommendationNodes.Count != 10)
                throw new Exception(
                    $"추천 아이템 영역 개수 불일치: {name} / " +
                    $"{recommendationNodes?.Count ?? 0}개");

            var recommendedBuilds = new List<string[]>();
            var recommendedItemIds = new List<string>();

            for (int i = 0; i < recommendationNodes.Count; i++)
            {
                var recommendationNode =
                    recommendationNodes[i];

                var itemNodes = recommendationNode.SelectNodes(
                    ".//div[contains(@class, " +
                    "'flex min-w-0 items-center gap-2')]");

                var expectedCount = i < 5 ? 3 : 1;

                if (itemNodes == null ||
                    itemNodes.Count != expectedCount)
                    throw new Exception(
                        $"추천 아이템 개수 불일치: {name} / " +
                        $"영역={i} / 예상={expectedCount} / " +
                        $"실제={itemNodes?.Count ?? 0}");

                var itemIds = new List<string>();

                foreach (var itemNode in itemNodes)
                {
                    var itemImage = itemNode.SelectSingleNode(
                        ".//img[@alt and @src]");

                    if (itemImage == null)
                    {
                        Console.WriteLine(
                            $"[ERROR] 추천 아이템 이미지 탐색 실패: {name}");

                        continue;
                    }

                    var itemName = HtmlEntity.DeEntitize(
                        itemImage.GetAttributeValue("alt", "")).Trim();

                    var itemSource = HtmlEntity.DeEntitize(
                        itemImage.GetAttributeValue("src", "")).Trim();

                    if (string.IsNullOrWhiteSpace(itemName) ||
                        string.IsNullOrWhiteSpace(itemSource))
                    {
                        Console.WriteLine(
                            $"[ERROR] 추천 아이템 정보 누락: {name}");

                        continue;
                    }

                    var itemUrl = new Uri(
                        new Uri(championUrl),
                        itemSource);

                    var itemId = await FindItemAsync(
                        itemUrl,
                        itemName,
                        name,
                        itemIndex);

                    if (itemId == null)
                        continue;

                    itemIds.Add(itemId);
                }

                if (i < 5)
                {
                    if (itemIds.Count == 3)
                        recommendedBuilds.Add(itemIds.ToArray());
                }
                else
                {
                    if (itemIds.Count == 1)
                        recommendedItemIds.Add(itemIds[0]);
                }
            }

            champions.Add(new ChampionData
            {
                Id = id,
                Name = name,
                Cost = cost,
                Image = $"Images/{fileName}",
                Hashes = new Dictionary<string, string>
                {
                    ["dHash"] = dHash,
                    ["pHash"] = pHash
                },
                SynergyIds = synergyIds.ToArray(),
                RecommendedItemIds = recommendedItemIds.ToArray(),
                RecommendedBuilds = recommendedBuilds.ToArray()
            });

            Console.WriteLine(
                $"[PROGRESS] {champions.Count}/{championUrls.Count} - " +
                $"{name} ({cost}코스트)");
        }

        if (champions.Count != championUrls.Count ||
            champions.Count == 0)
            throw new Exception("챔피언 데이터 수집 개수 불일치");

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        await File.WriteAllTextAsync(
            JsonPath,
            JsonSerializer.Serialize(champions, options));

        Directory.Delete(MappingPath, true);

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
            $"[SUCCESS] 챔피언 {champions.Count}개 갱신 완료");
    }

    private static async Task<List<ReferenceData>> LoadReferencesAsync(
        string jsonPath)
    {
        if (!File.Exists(jsonPath))
            throw new Exception(
                $"참조 JSON 파일을 찾을 수 없습니다: {jsonPath}");

        var json = await File.ReadAllTextAsync(jsonPath);

        using var document = JsonDocument.Parse(json);

        var references = new List<ReferenceData>();
        var collectedIds = new HashSet<string>();

        foreach (var element in document.RootElement.EnumerateArray())
        {
            var id = element.GetProperty("id").GetString() ?? "";
            var name = element.GetProperty("name").GetString() ?? "";

            var hashes = element.GetProperty("hashes");

            var dHash = hashes.GetProperty("dHash").GetString() ?? "";
            var pHash = hashes.GetProperty("pHash").GetString() ?? "";

            if (string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(name) ||
                dHash.Length != 16 ||
                pHash.Length != 16)
                throw new Exception(
                    $"잘못된 참조 데이터: {jsonPath} / {id}");

            if (!collectedIds.Add(id))
                throw new Exception(
                    $"참조 데이터 ID 중복: {jsonPath} / {id}");

            references.Add(new ReferenceData(
                id,
                name,
                Convert.ToUInt64(dHash, 16),
                Convert.ToUInt64(pHash, 16)
            ));
        }

        if (references.Count == 0)
            throw new Exception(
                $"참조 데이터가 없습니다: {jsonPath}");

        return references;
    }

    private static async Task<string> MatchImageAsync(
        HttpClient client,
        Uri imageUrl,
        List<ReferenceData> references,
        Dictionary<string, string> cache,
        string context)
    {
        if (cache.TryGetValue(
            imageUrl.AbsoluteUri,
            out var cachedId))
            return cachedId;

        var tempId = Guid.NewGuid().ToString("N");

        var filePath = await DownloadImageAsync(
            client,
            imageUrl,
            MappingPath,
            tempId);

        try
        {
            var (dHash, pHash) =
                ImageHash.Compute(filePath);

            var detectedDHash =
                Convert.ToUInt64(dHash, 16);

            var detectedPHash =
                Convert.ToUInt64(pHash, 16);

            var candidates = references
                .Select(reference => new
                {
                    Reference = reference,
                    DDistance = BitOperations.PopCount(
                        detectedDHash ^ reference.DHash),
                    PDistance = BitOperations.PopCount(
                        detectedPHash ^ reference.PHash)
                })
                .OrderBy(candidate =>
                    candidate.DDistance + candidate.PDistance)
                .ToList();

            var best = candidates[0];

            var bestDistance =
                best.DDistance + best.PDistance;

            var exactMatches = candidates.Count(candidate =>
                candidate.DDistance == 0 &&
                candidate.PDistance == 0);

            if (exactMatches > 1)
                throw new Exception(
                    $"동일 해시를 가진 참조 데이터가 여러 개 존재: {context}");

            if (exactMatches == 0)
            {
                if (best.DDistance > MaxHashDistance ||
                    best.PDistance > MaxHashDistance)
                    throw new Exception(
                        $"이미지 해시 매핑 실패: {context} / " +
                        $"최근접 후보={best.Reference.Name} / " +
                        $"dHash 거리={best.DDistance} / " +
                        $"pHash 거리={best.PDistance}");

                if (candidates.Count > 1)
                {
                    var secondDistance =
                        candidates[1].DDistance +
                        candidates[1].PDistance;

                    if (secondDistance - bestDistance < MinCandidateGap)
                        throw new Exception(
                            $"이미지 해시 매핑 후보 불명확: {context}");
                }
            }

            cache.Add(
                imageUrl.AbsoluteUri,
                best.Reference.Id);

            return best.Reference.Id;
        }
        finally
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
    }

    private static async Task<string> DownloadImageAsync(
        HttpClient client,
        Uri imageUrl,
        string directory,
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
        var filePath = Path.Combine(directory, fileName);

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

    private static async Task<Dictionary<string, string>>
        LoadItemIndexAsync()
    {
        if (!File.Exists(ItemIndexPath))
            throw new Exception(
                $"통합 아이템 목록을 찾을 수 없습니다: {ItemIndexPath}");

        var json = await File.ReadAllTextAsync(ItemIndexPath);

        using var document = JsonDocument.Parse(json);

        var index = new Dictionary<string, string>(
            StringComparer.Ordinal);

        foreach (var element in document.RootElement.EnumerateArray())
        {
            var id = element.GetProperty("id").GetString();
            var dataPath = element.GetProperty("dataPath").GetString();

            if (string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(dataPath))
                throw new Exception("잘못된 통합 아이템 목록 데이터");

            if (!index.TryAdd(id, dataPath))
                throw new Exception($"통합 아이템 ID 중복: {id}");
        }

        if (index.Count == 0)
            throw new Exception("통합 아이템 목록이 비어 있습니다.");

        return index;
    }

    private static async Task<string?> FindItemAsync(
        Uri imageUrl,
        string itemName,
        string championName,
        Dictionary<string, string> itemIndex)
    {
        var id = Uri.UnescapeDataString(
            Path.GetFileNameWithoutExtension(
                imageUrl.AbsolutePath));

        if (!itemIndex.TryGetValue(id, out var dataPath))
        {
            return await HandleMissingItemAsync(
                id,
                itemName,
                imageUrl,
                championName,
                itemIndex);
        }

        var fullPath = Path.Combine(
            ItemDirectoryPath, dataPath);

        if (!File.Exists(fullPath))
        {
            Console.ForegroundColor = ConsoleColor.Red;

            Console.WriteLine(
                $"[ERROR] 아이템 데이터 파일 누락: " +
                $"{itemName} / {fullPath}");

            Console.ResetColor();

            return null;
        }

        var json = await File.ReadAllTextAsync(fullPath);

        using var document = JsonDocument.Parse(json);

        foreach (var element in document.RootElement.EnumerateArray())
        {
            var storedId = element.GetProperty("id").GetString();

            if (storedId == id)
                return storedId;
        }

        Console.ForegroundColor = ConsoleColor.Red;

        Console.WriteLine(
            $"[ERROR] 상세 아이템 데이터 탐색 실패: " +
            $"{championName} / {itemName} / ID={id}");

        Console.ResetColor();

        return null;
    }

    private static async Task<string?> HandleMissingItemAsync(
        string id,
        string itemName,
        Uri imageUrl,
        string championName,
        Dictionary<string, string> itemIndex)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
    
        Console.WriteLine("[WARNING] 미등록 아이템 발견");
        Console.WriteLine($"    챔피언: {championName}");
        Console.WriteLine($"    아이템: {itemName}");
        Console.WriteLine($"    ID: {id}");
        Console.WriteLine($"    이미지 URL: {imageUrl}");
    
        Console.ResetColor();
    
        try
        {
            var registeredId =
                await SynergyItems.RegisterAsync(
                    id,
                    itemName,
                    imageUrl);
    
            itemIndex[registeredId] = SynergyItems.DataPath;
    
            return registeredId;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
    
            Console.WriteLine(
                $"[ERROR] 시너지 아이템 등록 실패: {itemName}");
    
            Console.WriteLine($"[ERROR] {ex.Message}");
    
            Console.ResetColor();
    
            return null;
        }
    }

    private sealed record ReferenceData(
        string Id,
        string Name,
        ulong DHash,
        ulong PHash
    );

    private sealed class ChampionData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Cost { get; set; }
        public string Image { get; set; } = "";

        public Dictionary<string, string> Hashes { get; set; } = new();

        public string[] SynergyIds { get; set; } = [];
        public string[] RecommendedItemIds { get; set; } = [];
        public string[][] RecommendedBuilds { get; set; } = [];
    }
}