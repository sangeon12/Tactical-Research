using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Tactical_Research;

internal static class ChampionPosition
{
    private const string Origin = "https://op.gg";
    private const string ChampionPath = "/ko/tft/meta-trends/champion/";
    private const string ListUrl = Origin + "/ko/tft/meta-trends/champion?region=kr";
    private const string ChunkDirectory = "/app-router/_next/static/chunks/";
    private const string ChunkPrefix = "https://s-stats-platform-cdn.op.gg" + ChunkDirectory;
    private const string PositionAction = "getTftStatsPositionDataAction";
    private const string CompsAction = "getTftStatsCompsDataAction";
    private const string FlightMediaType = "text/x-component";
    private const int Columns = 7;
    private const int Rows = 4;
    private const string JsonStringPattern = """
        "(?:[^"\\\x00-\x1F]|\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4}))*"
        """;

    private static readonly Regex FlightPush = new(
        @"(?:^|;)\s*self\.__next_f\.push\(\s*\[\s*(?<type>[13])\s*,\s*(?<value>" +
        JsonStringPattern + @")\s*\]\s*\)", RegexOptions.CultureInvariant);
    private static readonly Regex FlightString = new(
        JsonStringPattern, RegexOptions.CultureInvariant);
    private static readonly Regex ChunkPath = new(
        @"\A(?:[A-Za-z0-9_.~-]+/)*[A-Za-z0-9_.~-]+\.js\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex ActionReference = new(
        """
        \bcreateServerReference(?:\s*\))?\s*\(\s*["'](?<id>[0-9a-fA-F]{40,})["']\s*,\s*(?:[\w$]+\.)?callServer\s*,\s*(?:void\s+0|undefined|null)\s*,\s*(?:(?:[\w$]+\.)?findSourceMapURL|void\s+0|undefined|null)\s*,\s*["'](?<name>getTftStatsPositionDataAction|getTftStatsCompsDataAction)["']\s*\)
        """, RegexOptions.CultureInvariant);
    private static readonly Regex FlightReference = new(
        @"\A\$@?(?<id>[0-9a-fA-F]+)\z", RegexOptions.CultureInvariant);

    public static async Task CollectAsync()
    {
        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tactical-Research/1.0");

        var champions = await GetChampionsAsync(client);
        Console.WriteLine($"[INFO] 챔피언 목록 {champions.Count}개");
        if (champions.Count == 0)
            throw new InvalidDataException("챔피언 상세 경로를 찾을 수 없다.");

        var discoveryUrl = champions[0].PositionUrl;
        var actionId = await DiscoverActionAsync(client, discoveryUrl);
        var rediscovered = false;
        var collected = new List<ChampionPositions>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < champions.Count; index++)
        {
            var champion = champions[index];
            Console.WriteLine($"[PROGRESS] {index + 1}/{champions.Count} - {champion.Key}");
            try
            {
                var id = await GetChampionIdAsync(client, champion);
                var flight = await RequestPositionsAsync(client, champion, actionId);
                if (flight == null && !rediscovered)
                {
                    rediscovered = true;
                    actionId = await DiscoverActionAsync(client, discoveryUrl);
                    flight = await RequestPositionsAsync(client, champion, actionId);
                }

                if (flight == null)
                    throw new InvalidDataException("서버가 배치 Action ID를 거부했다.");

                var positions = ParsePositions(flight, champion.Key);
                if (!ids.Add(id))
                    throw new InvalidDataException($"이미지 파일명 기반 ID가 중복됐다 ({id}).");

                collected.Add(new ChampionPositions(id, positions));
                Console.WriteLine($"[SUCCESS] {champion.Key} / {id} 배치 좌표 {positions.Count}개 파싱");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                or InvalidDataException or JsonException or UriFormatException)
            {
                Console.WriteLine($"[ERROR] {champion.Key} 수집 실패 ({ex.Message})");
            }
        }

        Console.WriteLine(
            $"[INFO] 배치 수집 성공 {collected.Count}개 / 실패 {champions.Count - collected.Count}개");
        if (collected.Count == 0)
            throw new InvalidDataException("저장할 챔피언 배치 통계가 없다.");

        var directory = Path.Combine("TFT-Data", "Roster", "Champions");
        var output = Path.Combine(directory, "Position.json");
        var temporary = Path.Combine(directory, $".Position-{Guid.NewGuid():N}.tmp");
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(collected, options));
            File.Move(temporary, output, overwrite: true);
            Console.WriteLine($"[SUCCESS] JSON 저장 ({Path.GetFullPath(output)})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[ERROR] JSON 저장 실패 ({output}) ({ex.Message})");
            throw;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static async Task<List<Champion>> GetChampionsAsync(HttpClient client)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await client.GetStringAsync(ListUrl));
        Console.WriteLine("[INFO] 챔피언 목록 GET 성공");
        var rows = document.DocumentNode.SelectNodes(
            "//tbody[contains(@class, ':shadow-none') and contains(@class, ':h-12')]/tr");
        var champions = new List<Champion>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var listUri = new Uri(ListUrl);

        if (rows == null)
            return champions;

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
            if (key.Length == 0 || key.Contains('/') || key.Contains('\\') || key.Any(char.IsControl) ||
                !keys.Add(key))
                continue;

            var positionUrl = new Uri(
                Origin + ChampionPath + Uri.EscapeDataString(key) + "?detailsTab=position");
            champions.Add(new Champion(key, detailUrl, positionUrl));
        }

        return champions;
    }

    private static async Task<string> GetChampionIdAsync(HttpClient client, Champion champion)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await client.GetStringAsync(champion.DetailUrl));
        Console.WriteLine($"[INFO] {champion.Key} 상세 GET 성공");
        var image = document.DocumentNode.SelectSingleNode(
            "//div[contains(concat(' ', normalize-space(@class), ' '), ' space-y-2 ')][.//img]")
            ?.SelectSingleNode(".//img");
        var source = HtmlEntity.DeEntitize(image?.GetAttributeValue("src", "") ?? "").Trim();
        if (source.Length == 0 || !Uri.TryCreate(champion.DetailUrl, source, out var imageUrl) ||
            (imageUrl.Scheme != Uri.UriSchemeHttp && imageUrl.Scheme != Uri.UriSchemeHttps))
            throw new InvalidDataException("챔피언 이미지 주소를 찾을 수 없다.");

        var id = Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(imageUrl.AbsolutePath));
        if (string.IsNullOrWhiteSpace(id) || id == "." || id == ".." ||
            id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 || id.Any(char.IsControl))
            throw new InvalidDataException("이미지 파일명에서 유효한 챔피언 ID를 얻을 수 없다.");

        return id;
    }

    private static async Task<string> DiscoverActionAsync(HttpClient client, Uri positionUrl)
    {
        List<Uri> chunks;
        try
        {
            var html = await client.GetStringAsync(positionUrl);
            Console.WriteLine($"[INFO] 배치 Action 탐색용 GET 성공 ({positionUrl})");
            chunks = GetChunkUrls(html);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or JsonException or FormatException)
        {
            Console.WriteLine($"[ERROR] 배치 Action ID 탐색 실패 ({ex.Message})");
            throw new InvalidOperationException("배치 Action 탐색용 Flight를 읽을 수 없다.", ex);
        }

        Console.WriteLine($"[INFO] 허용된 JavaScript URL {chunks.Count}개");
        foreach (var url in chunks)
        {
            Console.WriteLine($"[INFO] JavaScript 검사 ({url})");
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

            var references = ActionReference.Matches(script);
            var comps = references.FirstOrDefault(match => match.Groups["name"].Value == CompsAction);
            if (comps != null)
                Console.WriteLine($"[INFO] {CompsAction} ID 추출 성공 ({url})");

            var position = references.FirstOrDefault(match => match.Groups["name"].Value == PositionAction);
            if (position != null)
            {
                Console.WriteLine($"[SUCCESS] {PositionAction} ID 추출 성공 ({url})");
                return position.Groups["id"].Value;
            }
        }

        Console.WriteLine($"[ERROR] {PositionAction} ID 추출 실패");
        throw new InvalidOperationException($"허용된 JavaScript에서 {PositionAction} 등록을 찾을 수 없다.");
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

    private static async Task<string?> RequestPositionsAsync(
        HttpClient client, Champion champion, string actionId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, champion.PositionUrl);
        request.Headers.Accept.ParseAdd(FlightMediaType);
        request.Headers.Add("Next-Action", actionId);
        request.Headers.Add("Origin", Origin);
        request.Headers.Referrer = champion.PositionUrl;
        request.Content = new StringContent(
            JsonSerializer.Serialize(new[] { champion.Key }), Encoding.UTF8, "text/plain");

        using var response = await client.SendAsync(request);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var flight = await response.Content.ReadAsStringAsync();
        if ((response.Headers.TryGetValues("x-nextjs-action-not-found", out var values) &&
             values.Contains("1")) ||
            (!response.IsSuccessStatusCode && mediaType == "text/plain" &&
             (flight.Trim().Equals("Server action not found.", StringComparison.OrdinalIgnoreCase) ||
              flight.StartsWith("Failed to find Server Action ", StringComparison.OrdinalIgnoreCase))))
        {
            Console.WriteLine($"[WARNING] {champion.Key} 배치 Action ID 거부 (HTTP {(int)response.StatusCode})");
            return null;
        }

        response.EnsureSuccessStatusCode();
        Console.WriteLine($"[INFO] {champion.Key} 배치 POST 성공 (HTTP {(int)response.StatusCode})");
        if (!string.Equals(mediaType, FlightMediaType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"배치 POST 응답 형식이 올바르지 않다 ({mediaType ?? "없음"}).");

        return flight;
    }

    private static List<Position> ParsePositions(string flight, string championKey)
    {
        var frames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(flight);
        while (reader.ReadLine() is { } line)
        {
            var separator = line.IndexOf(':');
            if (separator > 0)
                frames.TryAdd(line[..separator], line[(separator + 1)..]);
        }

        var root = ReadFrame(frames, "0");
        var result = ResolveReference(GetProperty(root, "a"), frames);
        var status = GetProperty(result, "status");
        if (status.ValueKind != JsonValueKind.String || status.GetString() != "ready")
            throw new InvalidDataException("서버에 완료된 배치 통계가 없다.");

        ValidateChampion(result, championKey, frames);
        var cells = ResolveReference(GetProperty(result, "cells"), frames);
        if (cells.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("배치 좌표 배열이 올바르지 않다.");

        Console.WriteLine($"[INFO] {championKey} 응답 좌표 {cells.GetArrayLength()}개");
        var positions = new Position?[Columns * Rows];
        foreach (var entry in cells.EnumerateArray())
        {
            var cell = ResolveReference(entry, frames);
            var coordinate = ResolveReference(GetProperty(cell, "cell"), frames);
            var x = GetProperty(coordinate, "x");
            var y = GetProperty(coordinate, "y");
            if (x.ValueKind != JsonValueKind.Number || !x.TryGetInt32(out var column) ||
                y.ValueKind != JsonValueKind.Number || !y.TryGetInt32(out var row) ||
                column is < 1 or > Columns || row is < 1 or > Rows)
                throw new InvalidDataException("배치 좌표가 7×4 범위를 벗어났다.");

            ValidateChampion(cell, championKey, frames);
            var index = (row - 1) * Columns + column - 1;
            if (positions[index] != null)
                throw new InvalidDataException($"배치 좌표가 중복됐다 ({column}, {row}).");

            positions[index] = new Position(column, row,
                ReadPercentage(cell, "winRate", frames),
                ReadPercentage(cell, "frequency", frames));
        }

        if (!positions.Any(position => position?.WinRate != null || position?.Frequency != null))
            throw new InvalidDataException("사용 가능한 승률이나 빈도가 없다.");

        var ordered = new List<Position>(positions.Length);
        for (var index = 0; index < positions.Length; index++)
        {
            ordered.Add(positions[index] ??
                new Position(index % Columns + 1, index / Columns + 1, null, null));
        }

        var missing = ordered.Count(position => position.WinRate == null || position.Frequency == null);
        if (missing > 0)
            Console.WriteLine($"[WARNING] {championKey} 승률 또는 빈도가 없는 좌표 {missing}개");

        return ordered;
    }

    private static JsonElement ReadFrame(Dictionary<string, string> frames, string id)
    {
        if (!frames.TryGetValue(id, out var frame))
            throw new InvalidDataException($"Flight 참조 프레임을 찾을 수 없다 ({id}).");
        if (frame.StartsWith('E'))
            throw new InvalidDataException($"서버가 Flight 오류를 반환했다 ({id}).");

        return JsonSerializer.Deserialize<JsonElement>(frame);
    }

    private static JsonElement ResolveReference(JsonElement value, Dictionary<string, string> frames)
    {
        HashSet<string>? visited = null;
        while (value.ValueKind == JsonValueKind.String)
        {
            var reference = FlightReference.Match(value.GetString()!);
            if (!reference.Success)
                break;

            var id = reference.Groups["id"].Value;
            visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!visited.Add(id))
                throw new InvalidDataException($"Flight 참조가 순환한다 ({id}).");

            value = ReadFrame(frames, id);
        }

        return value;
    }

    private static JsonElement GetProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
            throw new InvalidDataException($"배치 응답에 {name} 필드가 없다.");

        return value;
    }

    private static void ValidateChampion(
        JsonElement element, string expectedKey, Dictionary<string, string> frames)
    {
        if (!element.TryGetProperty("characterId", out var value))
            return;

        var id = ResolveReference(value, frames);
        if (id.ValueKind != JsonValueKind.String || id.GetString() != expectedKey)
            throw new InvalidDataException("배치 응답의 챔피언 키가 요청과 다르다.");
    }

    private static decimal? ReadPercentage(
        JsonElement cell, string name, Dictionary<string, string> frames)
    {
        if (!cell.TryGetProperty(name, out var value))
            return null;

        value = ResolveReference(value, frames);
        if (value.ValueKind == JsonValueKind.Null ||
            (value.ValueKind == JsonValueKind.String && value.GetString() == "$undefined"))
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var ratio) ||
            ratio is < 0 or > 1)
            throw new InvalidDataException($"배치 통계 {name} 값이 0~1 범위를 벗어났다.");

        return ratio * 100m;
    }

    private sealed record Champion(string Key, Uri DetailUrl, Uri PositionUrl);
    private sealed record ChampionPositions(string ChampionId, List<Position> Positions);
    private sealed record Position(int X, int Y, decimal? WinRate, decimal? Frequency);
}
