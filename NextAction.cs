using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class NextAction
{
    internal const string PositionAction = "getTftStatsPositionDataAction";
    private const string Origin = "https://op.gg";
    private const string ChampionPath = "/ko/tft/meta-trends/champion/";
    private const string ListUrl = Origin + "/ko/tft/meta-trends/champion?region=kr";
    private const string ChunkDirectory = "/app-router/_next/static/chunks/";
    private const string ChunkPrefix = "https://s-stats-platform-cdn.op.gg" + ChunkDirectory;
    private const string OutputDirectory = "TFT-Data";
    private const string JsonStringPattern = """
        "(?:[^"\\\x00-\x1F]|\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4}))*"
        """;

    internal static readonly string OutputPath = Path.Combine(OutputDirectory, "NextAction.json");
    private static readonly string[] TargetActions =
        [PositionAction, "getTftStatsCompsDataAction", "getTftCompBuildUpAction", "getTftCompAugmentTiersAction"];
    private static readonly Regex FlightPush = new(
        @"(?:^|;)\s*self\.__next_f\.push\(\s*\[\s*(?<type>[13])\s*,\s*(?<value>" +
        JsonStringPattern + @")\s*\]\s*\)", RegexOptions.CultureInvariant);
    private static readonly Regex FlightString = new(
        JsonStringPattern, RegexOptions.CultureInvariant);
    private static readonly Regex ChunkPath = new(
        @"\A(?:[A-Za-z0-9_.~-]+/)*[A-Za-z0-9_.~-]+\.js\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex ActionReference = new(
        $$"""
        \bcreateServerReference(?:\s*\))?\s*\(\s*["'](?<id>[0-9a-fA-F]{40,})["']\s*,\s*(?:[\w$]+\.)?callServer\s*,\s*(?:void\s+0|undefined|null)\s*,\s*(?:(?:[\w$]+\.)?findSourceMapURL|void\s+0|undefined|null)\s*,\s*["'](?<name>{{string.Join("|", TargetActions.Select(Regex.Escape))}})["']\s*\)
        """, RegexOptions.CultureInvariant);

    public static async Task CollectAsync()
    {
        Console.WriteLine("[INFO] Next-Action 수집 시작");
        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tactical-Research/1.0");

        try
        {
            var discoveryUrl = await GetDiscoveryUrlAsync(client);
            var actions = await DiscoverActionAsync(client, discoveryUrl);
            await SaveAsync(actions);
            Console.WriteLine("[SUCCESS] Next-Action 수집 완료");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or FormatException or JsonException or IOException or UnauthorizedAccessException
            or InvalidDataException or InvalidOperationException)
        {
            Console.WriteLine($"[ERROR] Next-Action 수집 실패 ({ex.Message})");
            throw;
        }
    }

    private static async Task<Uri> GetDiscoveryUrlAsync(HttpClient client)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await client.GetStringAsync(ListUrl));
        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') and contains(@class, ':h-12')]/tr");
        var listUri = new Uri(ListUrl);

        if (rows != null)
        {
            foreach (var row in rows)
            {
                var link = row.SelectSingleNode(".//a[@href]");
                if (link == null)
                    continue;

                var href = HtmlEntity.DeEntitize(link.GetAttributeValue("href", "")).Trim();
                if (!Uri.TryCreate(listUri, href, out var detailUrl) ||
                    detailUrl.GetLeftPart(UriPartial.Authority) != Origin ||
                    !detailUrl.AbsolutePath.StartsWith(ChampionPath, StringComparison.Ordinal))
                    continue;

                var key = Uri.UnescapeDataString(detailUrl.AbsolutePath[ChampionPath.Length..]);
                if (key.Length == 0 || key.Contains('/') || key.Contains('\\') || key.Any(char.IsControl))
                    continue;

                return new Uri(Origin + ChampionPath + Uri.EscapeDataString(key) + "?detailsTab=position");
            }
        }

        throw new InvalidDataException("Next-Action 탐색에 사용할 챔피언 상세 경로를 찾을 수 없다.");
    }

    private static async Task<Dictionary<string, string>> DiscoverActionAsync(HttpClient client, Uri discoveryUrl)
    {
        Console.WriteLine($"[INFO] Next-Action 탐색 페이지 ({discoveryUrl})");
        var html = await client.GetStringAsync(discoveryUrl);
        var chunks = GetChunkUrls(html);
        Console.WriteLine($"[INFO] 허용된 JavaScript URL {chunks.Count}개");

        var actions = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspected = 0;
        foreach (var url in chunks)
        {
            string script;
            try
            {
                script = await client.GetStringAsync(url);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                Console.WriteLine($"[WARNING] JavaScript GET 실패 ({url}) ({ex.Message})");
                continue;
            }

            Console.WriteLine($"[INFO] JavaScript 검사 ({url})");
            inspected++;
            foreach (Match reference in ActionReference.Matches(script))
            {
                var name = reference.Groups["name"].Value;
                var id = reference.Groups["id"].Value;
                if (!actions.TryAdd(name, id))
                    continue;

                Console.WriteLine($"[SUCCESS] {name} ID 추출 성공 ({id}, {url})");
                if (actions.Count == TargetActions.Length)
                    break;
            }

            if (actions.Count == TargetActions.Length)
                break;
        }

        Console.WriteLine($"[INFO] 검사한 JavaScript 파일 {inspected}개");
        if (actions.Count != TargetActions.Length)
        {
            var missing = TargetActions.Where(name => !actions.ContainsKey(name));
            throw new InvalidOperationException($"허용된 JavaScript에서 필수 Server Action 등록을 찾을 수 없다 ({string.Join(", ", missing)}).");
        }

        return actions;
    }

    private static List<Uri> GetChunkUrls(string html)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var scripts = document.DocumentNode.SelectNodes("//script[not(@src)]");
        var urls = new List<Uri>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (scripts == null)
            return urls;

        using var flight = new MemoryStream();
        foreach (var script in scripts)
        {
            foreach (Match push in FlightPush.Matches(script.InnerHtml))
            {
                var segment = JsonSerializer.Deserialize<string>(push.Groups["value"].Value)!;
                var bytes = push.Groups["type"].Value == "1"
                    ? Encoding.UTF8.GetBytes(segment)
                    : Convert.FromBase64String(segment);
                flight.Write(bytes);
            }
        }

        foreach (Match token in FlightString.Matches(Encoding.UTF8.GetString(flight.ToArray())))
        {
            var url = JsonSerializer.Deserialize<string>(token.Value)!;
            if (!url.StartsWith(ChunkPrefix, StringComparison.Ordinal) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.AbsoluteUri != url ||
                uri.Fragment.Length != 0 ||
                !ChunkPath.IsMatch(uri.AbsolutePath[ChunkDirectory.Length..]) || !seen.Add(url))
                continue;

            urls.Add(uri);
        }

        return urls;
    }

    private static async Task SaveAsync(Dictionary<string, string> actions)
    {
        var temporary = Path.Combine(OutputDirectory, $".NextAction-{Guid.NewGuid():N}.tmp");
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        try
        {
            Directory.CreateDirectory(OutputDirectory);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(actions, options));
            File.Move(temporary, OutputPath, overwrite: true);
            Console.WriteLine($"[SUCCESS] JSON 저장 ({Path.GetFullPath(OutputPath)})");
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
