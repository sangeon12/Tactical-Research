using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HtmlAgilityPack;
using Svg.Skia;
using SkiaSharp;
using Tactical_Research.Modules;

namespace Tactical_Research;

internal static class DeckList
{
    private const string Url = "https://op.gg/ko/tft/meta-trends/comps?region=kr";
    private const string CardXPath = "//div[@data-slot='card']//h2/a[starts-with(@href, '/ko/tft/meta-trends/comps')]";
    private const string FlightMarker = "self.__next_f.push(";
    private const string BoardActionName = "getTftCompBuildUpAction";
    private const string AugmentActionName = "getTftCompAugmentTiersAction";
    private const string RouterStateTree = "%5B%22%22%2C%7B%22children%22%3A%5B%5B%22lang%22%2C%22ko%22%2C%22d%22%2Cnull%5D%2C%7B%22children%22%3A%5B%22tft%22%2C%7B%22children%22%3A%5B%22meta-trends%22%2C%7B%22children%22%3A%5B%22comps%22%2C%7B%22children%22%3A%5B%22__PAGE__%22%2C%7B%7D%2Cnull%2Cnull%2C0%5D%7D%2Cnull%2Cnull%2C0%5D%7D%2Cnull%2Cnull%2C0%5D%7D%2Cnull%2Cnull%2C0%5D%7D%2Cnull%2Cnull%2C0%5D%7D%2Cnull%2Cnull%2C16%5D";

    private static readonly string DataPath = "TFT-Data";
    private static readonly string OutputPath = Path.Combine(DataPath, "MetaDecks");
    private static readonly Dictionary<string, JsonObject> UnmappedItems = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> UnmappedItemAliases = new(StringComparer.Ordinal);
    private static HttpClient? _requestClient;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task CollectAsync()
    {
        UnmappedItems.Clear();
        UnmappedItemAliases.Clear();
        var (references, itemTypes) = await LoadReferencesAsync();
        var actionIds = await LoadDeckActionIdsAsync();
        if (!actionIds.TryGetValue(BoardActionName, out var boardActionId)
            || !actionIds.TryGetValue(AugmentActionName, out var augmentActionId))
            throw new InvalidDataException("메타 덱 POST에 필요한 Next-Action ID를 읽을 수 없다.");
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tactical-Research/1.0");
        _requestClient = client;

        var list = await DownloadAsync(client, Url);
        var links = list.DocumentNode.SelectNodes(CardXPath)
            ?? throw new InvalidDataException("메타 덱 카드 링크 누락");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var deckList = new JsonArray();
        var buildUp = new JsonArray();
        var itemPriority = new JsonArray();
        var recommendedAugments = new JsonArray();

        foreach (var link in links)
        {
            var deckId = ReadDeckId(link);
            if (deckId is null || !ids.Add(deckId))
                continue;

            var detail = await DownloadAsync(client, $"{Url}&deckId={Uri.EscapeDataString(deckId)}");
            string payload;
            try
            {
                payload = BuildBoardPositionPayload(detail, deckId);
                Console.WriteLine($"[SUCCESS] 배치 payload 생성 ({deckId})");
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"메타 덱 요청 payload 추출 실패 ({deckId}, {ex.Message})", ex);
            }

            var props = ReadFlight(detail, out var detailRows);
            var initialDetail = Resolve(props["initialDetail"], detailRows) as JsonObject;
            var data = initialDetail?["data"] as JsonObject
                ?? throw new InvalidDataException($"메타 덱 상세 데이터 누락: {deckId}");
            initialDetail!.Remove("data");

            var listData = props["payload"]?["value"] as JsonObject
                ?? throw new InvalidDataException($"메타 덱 목록 데이터 누락: {deckId}");
            var summary = RequireArray(listData, "comps").OfType<JsonObject>()
                .FirstOrDefault(entry => entry["id"]?.GetValue<string>() == deckId)
                ?? throw new InvalidDataException($"메타 덱 목록 요약 누락: {deckId}");
            var tables = props["payload"]?["tables"] as JsonObject;
            var listEntry = Resolve(ExpandSummary(summary, tables), detailRows)!.AsObject();
            var integratedTier = listEntry["integratedTier"]?.DeepClone();
            var tier = integratedTier?["tier"]?.GetValue<string>()
                ?? listEntry["stats"]?["tier"]?.GetValue<string>()
                ?? throw new InvalidDataException($"메타 덱 목록 티어 누락: {deckId}");

            if (!string.Equals(props["initialDeckId"]?.GetValue<string>(), deckId, StringComparison.Ordinal)
                || !string.Equals(data["comp"]?["id"]?.GetValue<string>(), deckId, StringComparison.Ordinal))
                throw new InvalidDataException($"메타 덱 상세 ID 불일치: {deckId}");
            var comp = data["comp"]!.AsObject();
            if (RequireArray(comp, "units").Count == 0)
                throw new InvalidDataException($"메타 덱 조합이 비어 있음: {deckId}");

            var guide = data["guide"] as JsonObject
                ?? throw new InvalidDataException($"메타 덱 가이드 누락: {deckId}");
            var timeline = guide["timeline"] as JsonObject
                ?? throw new InvalidDataException($"메타 덱 빌드업 누락: {deckId}");
            var levels = RequireArray(timeline, "levels");
            if (timeline["available"]?.GetValue<bool>() != false && levels.Count == 0)
                throw new InvalidDataException($"메타 덱 빌드업 레벨 누락: {deckId}");
            foreach (var level in levels)
            {
                if (level is not JsonObject row || row["level"] is null || row["stage"] is null
                    || RequireArray(row, "units").Count == 0)
                    throw new InvalidDataException($"잘못된 빌드업 레벨 데이터: {deckId}");
            }

            var priorities = RequireArray(guide, "itemPriority");
            if (priorities.Count == 0)
                throw new InvalidDataException($"메타 덱 아이템 우선순위가 비어 있음: {deckId}");
            foreach (var priority in priorities)
            {
                if (priority is not JsonObject row || row["unit"]?["key"] is null)
                    throw new InvalidDataException($"아이템 우선순위 챔피언 누락: {deckId}");

                foreach (var category in new[] { "core", "important", "optional", "artifact", "radiant" })
                    RequireArray(row, category);
            }

            var reportedMappings = new HashSet<(string, string)>();
            var overview = BuildDeckEntry(deckId, tier, listEntry, data, guide,
                references, reportedMappings);
            var build = BuildBuildUpEntry(deckId, guide, references, reportedMappings);
            var items = BuildItemPriorityEntry(deckId, priorities, guide,
                references, reportedMappings);
            var (boardData, boardRows) = await RequestDeckActionAsync("배치", deckId, boardActionId, payload);
            build["levelBoards"] = NormalizeLevelBoards(boardData, boardRows, references, itemTypes, deckId, reportedMappings);
            var (augmentData, augmentRows) = await RequestDeckActionAsync("추천 증강체", deckId, augmentActionId, payload);
            var augments = NormalizeRecommendedAugments(augmentData, augmentRows, references, deckId, reportedMappings);

            deckList.Add(overview);
            buildUp.Add(build);
            itemPriority.Add(items);
            recommendedAugments.Add(augments);
            Console.WriteLine($"[PROGRESS] 메타 덱 {deckList.Count}개 수집: {deckId}");
        }

        if (deckList.Count == 0)
            throw new InvalidDataException("수집한 메타 덱이 없습니다.");

        await RegisterUnmappedItemsAsync(client, references);
        foreach (var output in new[] { deckList, buildUp, itemPriority })
            ReplaceRegisteredItemReferences(output);

        await SaveAsync(new Dictionary<string, JsonArray>
        {
            ["DeckList.json"] = deckList,
            ["BuildUp.json"] = buildUp,
            ["ItemPriority.json"] = itemPriority,
            ["RecommendedAugments.json"] = recommendedAugments
        });
        Console.WriteLine($"[SUCCESS] 메타 덱 {deckList.Count}개 저장 완료");
        _requestClient = null;
    }

    private static async Task<Dictionary<string, string>> LoadDeckActionIdsAsync()
    {
        var requiredActions = new[] { BoardActionName, AugmentActionName };
        try
        {
            var json = await File.ReadAllTextAsync(NextAction.OutputPath);
            var actions = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in requiredActions)
            {
                if (actions is null || !actions.TryGetValue(name, out var actionId))
                {
                    Console.WriteLine($"[ERROR] Next-Action 누락 ({name})");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(actionId) || actionId.Length < 40 ||
                    !actionId.All(Uri.IsHexDigit))
                {
                    Console.WriteLine($"[ERROR] Next-Action ID 형식 오류 ({name})");
                    continue;
                }

                result.Add(name, actionId);
                Console.WriteLine($"[INFO] Next-Action 로드 ({name}, {actionId})");
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            foreach (var name in requiredActions)
                Console.WriteLine($"[ERROR] Next-Action 로드 실패 ({name}, {NextAction.OutputPath}, {ex.Message})");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static async Task<(JsonObject Data, Dictionary<string, JsonNode?> Rows)> RequestDeckActionAsync(
        string actionLabel, string deckId, string actionId, string payload)
    {
        try
        {
            var response = await RequestPostAsync(actionId, payload);
            return ReadPostFlight(response, deckId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            or InvalidDataException or InvalidOperationException or JsonException)
        {
            throw new InvalidDataException($"메타 덱 {actionLabel} POST 처리 실패 ({deckId}, {ex.Message})", ex);
        }
    }

    private static async Task<string> RequestPostAsync(string nextAction, string payload)
    {
        var client = _requestClient
            ?? throw new InvalidOperationException("메타 덱 요청용 HttpClient가 준비되지 않았다.");
        using var payloadDocument = JsonDocument.Parse(payload);
        var deckId = payloadDocument.RootElement[0].GetProperty("deckId").GetString();
        if (string.IsNullOrWhiteSpace(deckId))
            throw new InvalidDataException("POST payload의 deckId가 비어 있다.");

        var requestUrl = $"{Url}&deckId={Uri.EscapeDataString(deckId)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl);
        request.Headers.Accept.ParseAdd("text/x-component");
        request.Headers.TryAddWithoutValidation("Next-Action", nextAction);
        request.Headers.TryAddWithoutValidation("Origin", "https://op.gg");
        request.Headers.Referrer = new Uri(requestUrl);
        request.Headers.TryAddWithoutValidation("Next-Router-State-Tree", RouterStateTree);
        request.Content = new StringContent(payload, Encoding.UTF8, "text/plain");

        try
        {
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            var contentType = response.Content.Headers.ContentType?.MediaType;
            var rejected = response.Headers.TryGetValues("x-nextjs-action-not-found", out var values) &&
                values.Contains("1", StringComparer.OrdinalIgnoreCase);

            if (rejected)
                throw new InvalidOperationException($"Server Action 거부 (HTTP {(int)response.StatusCode}): {body}");
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {body}", null, response.StatusCode);
            if (!string.Equals(contentType, "text/x-component", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"예상하지 못한 응답 Content-Type ({contentType ?? "없음"}): {body}");
            if (string.IsNullOrWhiteSpace(body))
                throw new InvalidDataException("POST 응답 본문이 비어 있다.");

            Console.WriteLine($"[INFO] 메타 덱 Server Action POST 성공 (HTTP {(int)response.StatusCode})");
            return body;
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"[ERROR] 메타 덱 Server Action HTTP 요청 실패 ({ex.Message})");
            throw;
        }
    }

    private static async Task<HtmlDocument> DownloadAsync(HttpClient client, string url)
    {
        var document = new HtmlDocument();
        document.LoadHtml(await client.GetStringAsync(url));
        return document;
    }

    private static string BuildBoardPositionPayload(HtmlDocument detail, string deckId)
    {
        var anchors = detail.DocumentNode.SelectNodes(
            "//a[@aria-label='팀 빌더' and starts-with(@href, '/ko/tft/tools/team-builder?')]");
        if (anchors is null)
            throw new InvalidDataException("팀 빌더 링크 누락");

        Dictionary<string, string>? matchingParameters = null;
        foreach (var anchor in anchors)
        {
            var href = HtmlEntity.DeEntitize(anchor.GetAttributeValue("href", "")).Trim();
            if (!Uri.TryCreate(new Uri("https://op.gg"), href, out var uri) ||
                uri.GetLeftPart(UriPartial.Authority) != "https://op.gg" ||
                uri.AbsolutePath != "/ko/tft/tools/team-builder")
                continue;

            Dictionary<string, string> parameters;
            try
            {
                parameters = ParseQueryParameters(uri.Query);
            }
            catch (InvalidDataException)
            {
                continue;
            }

            if (parameters.TryGetValue("deckId", out var linkedDeckId) &&
                string.Equals(linkedDeckId, deckId, StringComparison.Ordinal))
            {
                matchingParameters = parameters;
                break;
            }
        }

        if (matchingParameters is null)
            throw new InvalidDataException("현재 deckId와 일치하는 팀 빌더 링크를 찾을 수 없음 (deckId)");

        var generation = ReadRequiredQueryParameter(matchingParameters, "generation");
        var generationParts = generation.Split('/', StringSplitOptions.None);
        if (generationParts.Length != 2 || string.IsNullOrWhiteSpace(generationParts[0]) ||
            string.IsNullOrWhiteSpace(generationParts[1]))
            throw new InvalidDataException("generation 값에 artifactVersion/runId 쌍이 올바르게 포함되지 않음 (generation)");

        var artifactVersion = generationParts[0];
        var runId = generationParts[1];
        if (!artifactVersion.StartsWith("set", StringComparison.Ordinal))
            throw new InvalidDataException("artifactVersion에 set 접두사가 없음 (artifactVersion)");

        var versionSeparator = artifactVersion.IndexOf("-v", 3, StringComparison.Ordinal);
        if (versionSeparator <= 3 || versionSeparator + 2 >= artifactVersion.Length ||
            !int.TryParse(artifactVersion.AsSpan(3, versionSeparator - 3), NumberStyles.None,
                CultureInfo.InvariantCulture, out var set) || set <= 0)
            throw new InvalidDataException("artifactVersion에서 set 번호를 추출할 수 없음 (set)");

        var patch = ReadRequiredQueryParameter(matchingParameters, "version");
        return JsonSerializer.Serialize(new[]
        {
            new
            {
                deckId,
                generation = new { artifactVersion, runId, set, patch },
                region = "kr",
                window = 72,
                locale = "ko"
            }
        });
    }

    private static Dictionary<string, string> ParseQueryParameters(string query)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var component in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = component.IndexOf('=');
            var key = DecodeQueryComponent(separator < 0 ? component : component[..separator]);
            var value = DecodeQueryComponent(separator < 0 ? "" : component[(separator + 1)..]);
            if (!parameters.TryAdd(key, value))
                throw new InvalidDataException($"팀 빌더 링크의 query parameter 중복 ({key})");
        }

        return parameters;
    }

    private static string DecodeQueryComponent(string value)
    {
        return Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));
    }

    private static string ReadRequiredQueryParameter(
        Dictionary<string, string> parameters, string name)
    {
        if (!parameters.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"팀 빌더 링크의 필수 query parameter 누락 또는 빈 값 ({name})");

        return value;
    }

    private static string? ReadDeckId(HtmlNode link)
    {
        var href = HtmlEntity.DeEntitize(link.GetAttributeValue("href", ""));
        if (!Uri.TryCreate(new Uri(Url), href, out var uri))
            throw new InvalidDataException($"잘못된 메타 덱 링크: {href}");

        foreach (var parameter in uri.Query.TrimStart('?').Split('&'))
        {
            var pair = parameter.Split('=', 2);
            if (Uri.UnescapeDataString(pair[0]) != "deckId")
                continue;
            if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[1]))
                throw new InvalidDataException($"메타 덱 ID 누락: {href}");

            return Uri.UnescapeDataString(pair[1]);
        }

        return null;
    }

    private static JsonObject ReadFlight(
        HtmlDocument document, out Dictionary<string, JsonNode?> rows)
    {
        var stream = new StringBuilder();
        var scripts = document.DocumentNode.SelectNodes("//script[contains(text(), 'self.__next_f.push([1,')]")
            ?? throw new InvalidDataException("메타 덱 Flight 스크립트 누락");

        foreach (var script in scripts)
        {
            var text = script.InnerText.Trim();
            if (!text.StartsWith(FlightMarker, StringComparison.Ordinal))
                throw new InvalidDataException("잘못된 메타 덱 Flight 스크립트 시작");

            var arguments = text.AsSpan(FlightMarker.Length).TrimEnd();
            if (arguments.EndsWith(";"))
                arguments = arguments[..^1].TrimEnd();
            if (!arguments.EndsWith(")"))
                throw new InvalidDataException("잘못된 메타 덱 Flight 스크립트 끝");

            var chunk = JsonNode.Parse(arguments[..^1].ToString())?.AsArray()
                ?? throw new InvalidDataException("잘못된 메타 덱 Flight 인수");
            stream.Append(chunk[1]?.GetValue<string>()
                ?? throw new InvalidDataException("메타 덱 Flight 청크 누락"));
        }

        rows = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        using var reader = new StringReader(stream.ToString());
        while (reader.ReadLine() is { } line)
        {
            var separator = line.IndexOf(':');
            if (separator <= 0 || separator == line.Length - 1
                || !line.AsSpan(0, separator).ToString().All(Uri.IsHexDigit))
                continue;

            var value = line[(separator + 1)..];
            if (value[0] is '{' or '[' or '"' or '-' or >= '0' and <= '9'
                || value is "null" or "true" or "false")
                rows.Add(line[..separator], JsonNode.Parse(value));
        }

        foreach (var row in rows.Values)
        {
            if (FindProps(row) is { } props)
                return props;
        }

        throw new InvalidDataException("메타 덱 Flight 속성 누락: initialDetail");
    }

    private static JsonObject? FindProps(JsonNode? node)
    {
        if (node is JsonObject obj && obj.ContainsKey("initialDetail") && obj.ContainsKey("initialDeckId"))
            return obj;

        IEnumerable<JsonNode?> children = node switch
        {
            JsonObject fields => fields.Select(field => field.Value),
            JsonArray values => values,
            _ => Array.Empty<JsonNode?>()
        };
        foreach (var child in children)
        {
            if (FindProps(child) is { } props)
                return props;
        }

        return null;
    }

    private static (JsonObject Data, Dictionary<string, JsonNode?> Rows) ReadPostFlight(string flight, string deckId)
    {
        var rows = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        var bytes = Encoding.UTF8.GetBytes(flight);
        var start = 0;
        while (start < bytes.Length)
        {
            if (bytes[start] is (byte)'\r' or (byte)'\n')
            {
                start++;
                continue;
            }

            var separator = Array.IndexOf(bytes, (byte)':', start);
            if (separator < 0 || separator + 1 == bytes.Length)
                throw new InvalidDataException("메타 덱 POST Flight 행이 올바르지 않다.");
            var id = Encoding.ASCII.GetString(bytes, start, separator - start);
            if (!id.All(Uri.IsHexDigit))
                throw new InvalidDataException("메타 덱 POST Flight 행 ID가 올바르지 않다.");

            start = separator + 1;
            if (id.Length != 0 && bytes[start] == 'T')
            {
                var comma = Array.IndexOf(bytes, (byte)',', start + 1);
                if (comma < 0 || !int.TryParse(Encoding.ASCII.GetString(bytes, start + 1, comma - start - 1),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length)
                    || length < 0 || length > bytes.Length - comma - 1)
                    throw new InvalidDataException($"메타 덱 POST Flight 텍스트 길이 오류 ({id}).");

                if (!rows.TryAdd(id, JsonValue.Create(Encoding.UTF8.GetString(bytes, comma + 1, length))))
                    throw new InvalidDataException($"메타 덱 POST Flight 행 ID 중복 ({id}).");
                start = comma + 1 + length;
                continue;
            }

            var end = Array.IndexOf(bytes, (byte)'\n', start);
            if (end < 0)
                end = bytes.Length;
            var frame = bytes.AsSpan(start, end - start);
            start = end + 1;
            if (frame.IsEmpty || id.Length == 0)
                continue;
            if (frame[0] == 'E')
                throw new InvalidDataException($"서버가 메타 덱 POST Flight 오류를 반환했다 ({id}).");
            if ((frame[0] is (byte)'{' or (byte)'[' or (byte)'"' or (byte)'-'
                or >= (byte)'0' and <= (byte)'9' or (byte)'t' or (byte)'f' or (byte)'n')
                && !rows.TryAdd(id, JsonNode.Parse(frame)))
                throw new InvalidDataException($"메타 덱 POST Flight 행 ID 중복 ({id}).");
        }

        if (!rows.TryGetValue("0", out var rootNode) || rootNode is not JsonObject root
            || Resolve(root["a"], rows, post: true) is not JsonObject result)
            throw new InvalidDataException("메타 덱 POST Flight의 Server Action 결과가 누락됐다.");
        if (Resolve(result["ok"], rows, post: true) is not JsonValue ok || !ok.TryGetValue<bool>(out var succeeded) || !succeeded
            || Resolve(result["data"], rows, post: true) is not JsonObject data)
            throw new InvalidDataException("메타 덱 POST Server Action이 유효한 데이터를 반환하지 않았다.");

        var query = Resolve(root["q"], rows, post: true);
        if (query is JsonValue queryValue && queryValue.TryGetValue<string>(out var queryText)
            && ParseQueryParameters(queryText).TryGetValue("deckId", out var responseDeckId)
            && responseDeckId != deckId)
            throw new InvalidDataException($"메타 덱 POST 요청과 응답의 덱 ID가 다르다 ({responseDeckId}).");
        if (data.TryGetPropertyValue("deckId", out var dataDeckId)
            && (Resolve(dataDeckId, rows, post: true) is not JsonValue idValue
                || !idValue.TryGetValue<string>(out var returnedId) || returnedId != deckId))
            throw new InvalidDataException("메타 덱 POST 결과의 덱 ID가 요청과 다르다.");

        return (data, rows);
    }

    private static JsonNode? Resolve(
        JsonNode? node, Dictionary<string, JsonNode?> rows, HashSet<string>? active = null, bool post = false)
    {
        if (!post && node is JsonObject obj)
        {
            var result = new JsonObject();
            foreach (var field in obj)
            {
                if (IsExcludedField(obj, field.Key))
                    continue;

                var resolved = Resolve(field.Value, rows, active);
                if (resolved is JsonObject { Count: 0 } && field.Value is JsonObject { Count: > 0 })
                    continue;

                result.Add(field.Key, resolved);
            }
            return result;
        }

        if (!post && node is JsonArray array)
            return new JsonArray(array.Select(element => Resolve(element, rows, active)).ToArray());

        if (node is not JsonValue value || !value.TryGetValue<string>(out var text)
            || !text.StartsWith('$'))
            return post ? node : node?.DeepClone();

        if (text.StartsWith("$$", StringComparison.Ordinal))
            return JsonValue.Create(text[1..]);

        var path = text[(post && text.StartsWith("$@", StringComparison.Ordinal) ? 2 : 1)..].Split(':');
        if (path[0].Length == 0 || !path[0].All(Uri.IsHexDigit))
        {
            if (post)
            {
                if (text == "$undefined")
                    return null;
                throw new InvalidDataException($"지원하지 않는 메타 덱 POST Flight 참조 ({text}).");
            }
            return node.DeepClone();
        }

        active ??= new HashSet<string>(StringComparer.Ordinal);
        if (!active.Add(text) || !rows.TryGetValue(path[0], out var target))
            throw new InvalidDataException($"해석할 수 없는 메타 덱 Flight 참조: {text}");

        foreach (var segment in path.Skip(1))
        {
            if (target is JsonValue)
                target = Resolve(target, rows, active, post);

            if (target is JsonObject fields && fields.TryGetPropertyValue(segment, out var field))
                target = field;
            else if (target is JsonArray values && segment == "props" && values.Count == 4
                && values[0]?.ToJsonString() == "\"$\"")
                target = values[3];
            else if (target is JsonArray entries
                && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index < entries.Count)
                target = entries[index];
            else
                throw new InvalidDataException($"잘못된 메타 덱 Flight 참조 경로: {text}");
        }

        var resultNode = Resolve(target, rows, active, post);
        active.Remove(text);
        return resultNode;
    }

    private static bool IsExcludedField(JsonObject owner, string field)
    {
        return field switch
        {
            "count" => !owner.ContainsKey("style"),
            "description" or "shortDescription" or "longDescription" or "tooltip" or "tooltipText"
                or "explanation" or "strategyExplanation" or "unlock" or "reason" or "sliceReason" => true,
            "combatStats" or "headline" or "regionAll" or "benchmark" or "distribution" or "metaShare"
                or "residual" or "commitFold" or "buildupFail" or "reached" or "stalled" => true,
            "avgPlacement" or "averagePlacement" or "averageRolls" or "pickRatePerLobby"
                or "matchCount" or "gameCount" or "sampleN" or "sampleSize" or "smallSample"
                or "deckCount" or "groupCount" or "share" or "winShare" or "top4Share" => true,
            "concentration" or "dependency" or "delta" or "deltaText" or "holdText" or "comboBonus"
                or "necessity" or "estimate" or "score" or "scoreKind" or "scoreValue"
                or "itemPlacementDelta" or "starPlacementDelta" or "contestPlacementDelta"
                or "placementLift" or "placementStdDev" or "expectedLp" or "costAxis" or "performanceAxis"
                or "percentile" or "rollGold" or "levelGold" or "effectiveGold" or "modalFinishLevel"
                or "stabilizationRounds"
                or "leaguePoints" or "durationSeconds" or "goldLeft" or "playersEliminated" or "damage" => true,
            "rate" => true,
            _ => field.EndsWith("Rate", StringComparison.Ordinal)
        };
    }

    private static JsonObject ExpandSummary(JsonObject summary, JsonObject? tables)
    {
        var entry = summary.DeepClone().AsObject();
        foreach (var field in new[] { "units", "flexUnits" })
        {
            foreach (var unit in RequireArray(entry, field).OfType<JsonObject>())
            {
                ExpandTableReference(unit, "champion", tables, "champions");
                if (unit["champion"]?["traits"] is JsonArray championTraits)
                {
                    foreach (var trait in championTraits.OfType<JsonObject>())
                        ExpandTableReference(trait, "trait", tables, "traits");
                }
                if (unit["items"] is JsonArray items)
                {
                    for (var index = 0; index < items.Count; index++)
                        items[index] = ReadTableReference(items[index], tables, "items");
                }
            }
        }

        foreach (var trait in RequireArray(entry, "traits").OfType<JsonObject>())
            ExpandTableReference(trait, "trait", tables, "traits");
        return entry;
    }

    private static void ExpandTableReference(JsonObject entry, string key, JsonObject? tables, string table)
    {
        if (entry[key] is JsonValue)
            entry[key] = ReadTableReference(entry[key], tables, table);
    }

    private static JsonNode? ReadTableReference(JsonNode? value, JsonObject? tables, string table)
    {
        if (value is not JsonValue indexValue || !indexValue.TryGetValue<int>(out var index))
            return value?.DeepClone();

        if (tables?[table] is not JsonArray values || index < 0 || index >= values.Count
            || values[index] is null)
            throw new InvalidDataException($"잘못된 메타 덱 목록 테이블 참조: {table}/{index}");

        return values[index]!.DeepClone();
    }

    private static JsonArray RequireArray(JsonObject obj, string field)
    {
        return obj[field] as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배열 누락: {field}");
    }

    private static JsonArray NormalizeLevelBoards(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        Dictionary<string, string> itemTypes, string deckId, HashSet<(string, string)> reported)
    {
        var source = Resolve(data["boards"], rows, post: true) as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배치 보드 배열 누락 ({deckId}).");
        var levels = new JsonArray();
        var boardsByLevel = new Dictionary<int, JsonArray>();
        var unitCount = 0;
        var instrumentCount = 0;
        var invalidPositions = 0;

        foreach (var entry in source)
        {
            var board = Resolve(entry, rows, post: true) as JsonObject
                ?? throw new InvalidDataException($"메타 덱 배치 보드 형식 오류 ({deckId}).");
            var boardId = (Resolve(board["id"], rows, post: true) as JsonValue)?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(boardId))
                throw new InvalidDataException($"메타 덱 배치 보드 ID 누락 ({deckId}).");
            if (Resolve(board["level"], rows, post: true) is not JsonValue levelValue
                || !levelValue.TryGetValue<int>(out var level) || level <= 0)
                throw new InvalidDataException($"메타 덱 배치 보드 레벨 오류 ({deckId}, {boardId}).");
            var play = Resolve(board["play"], rows, post: true);
            var winRate = Resolve(board["winRate"], rows, post: true);
            if (play?.GetValueKind() != JsonValueKind.Number || winRate?.GetValueKind() != JsonValueKind.Number)
                throw new InvalidDataException($"메타 덱 배치 보드 통계 누락 또는 형식 오류 ({deckId}, {boardId}).");

            var sourceUnits = Resolve(board["units"], rows, post: true) as JsonArray
                ?? throw new InvalidDataException($"메타 덱 배치 유닛 배열 누락 ({deckId}, {boardId}).");
            var units = new JsonArray();
            for (var index = 0; index < sourceUnits.Count; index++)
            {
                var unit = Resolve(sourceUnits[index], rows, post: true) as JsonObject
                    ?? throw new InvalidDataException($"메타 덱 배치 유닛 형식 오류 ({deckId}, {boardId}).");
                unitCount++;
                var cell = Resolve(unit["cell"], rows, post: true) as JsonObject;
                if (Resolve(cell?["x"], rows, post: true) is not JsonValue xValue
                    || !xValue.TryGetValue<int>(out var x)
                    || Resolve(cell?["y"], rows, post: true) is not JsonValue yValue
                    || !yValue.TryGetValue<int>(out var y))
                {
                    invalidPositions++;
                    Console.WriteLine($"[WARNING] 메타 덱 배치 좌표 누락 또는 형식 오류 ({deckId}, {boardId}, 유닛 {index + 1})");
                    continue;
                }

                var normalized = NormalizeBoardUnit(unit, rows, references, itemTypes, deckId, reported);
                normalized["x"] = x;
                normalized["y"] = y;
                if (ReadString(normalized, "unitType") == "instrument")
                    instrumentCount++;
                units.Add(normalized);
            }

            var traits = Resolve(board["traits"], rows, post: true) as JsonArray
                ?? throw new InvalidDataException($"메타 덱 배치 특성 배열 누락 ({deckId}, {boardId}).");
            var synergies = new JsonArray();
            foreach (var traitEntry in traits)
            {
                var trait = Resolve(traitEntry, rows, post: true) as JsonObject
                    ?? throw new InvalidDataException($"메타 덱 배치 특성 형식 오류 ({deckId}, {boardId}).");
                var reference = ReadPostReference(trait["trait"] ?? trait, rows, "배치 특성", deckId);
                var synergy = new JsonObject
                {
                    ["synergyId"] = MapReference(reference, "synergy", deckId, references, reported, "levelBoards.traits")
                };
                CopyScalar(synergy, "count", Resolve(trait["count"], rows, post: true));
                CopyScalar(synergy, "style", Resolve(trait["style"], rows, post: true));
                synergies.Add(synergy);
            }

            if (!boardsByLevel.TryGetValue(level, out var boards))
            {
                boards = new JsonArray();
                boardsByLevel.Add(level, boards);
                levels.Add(new JsonObject { ["level"] = level, ["boards"] = boards });
            }
            boards.Add(new JsonObject
            {
                ["boardId"] = boardId,
                ["play"] = play!.DeepClone(),
                ["winRate"] = winRate!.DeepClone(),
                ["units"] = units,
                ["synergies"] = synergies
            });
        }

        if (invalidPositions > 0)
            throw new InvalidDataException($"메타 덱 배치 좌표 누락 또는 오류 {invalidPositions}개 ({deckId}).");
        var levelCounts = string.Join(", ", levels.OfType<JsonObject>()
            .Select(entry => $"{entry["level"]}레벨 {entry["boards"]!.AsArray().Count}개"));
        Console.WriteLine($"[SUCCESS] 메타 덱 배치 파싱 ({deckId}, 레벨 {levels.Count}개, 보드 {source.Count}개, "
            + $"유닛 {unitCount}개, 악기 {instrumentCount}개, 좌표 오류 {invalidPositions}개, [{levelCounts}])");
        return levels;
    }

    private static JsonObject NormalizeBoardUnit(
        JsonObject unit, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        Dictionary<string, string> itemTypes, string deckId, HashSet<(string, string)> reported)
    {
        var reference = ReadPostReference(unit["champion"] ?? unit, rows, "배치 유닛", deckId);
        var result = new JsonObject();
        var sourceKey = reference is JsonObject fields
            ? ReadString(fields, "key") ?? ReadString(fields, "id") ?? ReadString(fields, "mappedId")
            : reference.GetValue<string>();
        var unitType = (Resolve(unit["unitType"] ?? unit["type"], rows, post: true) as JsonValue)?.GetValue<string>();
        var instrument = string.Equals(unitType, "instrument", StringComparison.OrdinalIgnoreCase)
            || sourceKey?.Contains("Instrument", StringComparison.OrdinalIgnoreCase) == true;
        var special = instrument || (!string.IsNullOrWhiteSpace(unitType)
            && !string.Equals(unitType, "champion", StringComparison.OrdinalIgnoreCase))
            || (Resolve(unit["cost"], rows, post: true) is JsonValue cost
                && cost.TryGetValue<int>(out var unitCost) && unitCost == 0);
        if (special)
        {
            if (string.IsNullOrWhiteSpace(sourceKey))
                throw new InvalidDataException($"메타 덱 특수 배치 유닛의 원본 ID가 누락됐다 ({deckId}).");
            var existingId = MatchReference(sourceKey, references["champion"]);
            if (existingId is null && reference is JsonObject specialReference)
            {
                var image = ReadString(specialReference, "imageUrl") ?? ReadString(specialReference, "tileImageUrl");
                if (Uri.TryCreate(image, UriKind.Absolute, out var imageUri))
                    existingId = MatchReference(Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(imageUri.AbsolutePath)),
                        references["champion"]);
            }
            result["unitId"] = existingId ?? sourceKey;
            if (instrument)
                result["unitType"] = "instrument";
            else if (reported.Add(("specialUnit", sourceKey)))
                Console.WriteLine($"[WARNING] 메타 덱 특수 배치 유닛 유형 미확인 ({deckId}, {sourceKey}, {unitType ?? "유형 없음"})");
        }
        else
        {
            result["championId"] = MapReference(reference, "champion", deckId, references, reported, "levelBoards.units");
        }

        var items = Resolve(unit["items"], rows, post: true) as JsonArray
            ?? throw new InvalidDataException($"메타 덱 배치 유닛 아이템 배열 누락 ({deckId}, {sourceKey}).");
        foreach (var itemEntry in items)
        {
            var item = Resolve(itemEntry, rows, post: true);
            var wrapper = item as JsonObject;
            var itemReference = ReadPostReference(wrapper?["item"] ?? item, rows, "배치 아이템", deckId);
            var mapped = MapReference(itemReference, "item", deckId, references, reported, "levelBoards.items",
                registerItem: false);
            var category = (Resolve(wrapper?["itemCategory"] ?? wrapper?["category"]
                ?? (Resolve(wrapper?["item"], rows, post: true) as JsonObject)?["category"], rows, post: true)
                as JsonValue)?.GetValue<string>();
            if (category is null && mapped is JsonValue mappedValue)
                itemTypes.TryGetValue(mappedValue.GetValue<string>(), out category);
            var field = category switch
            {
                "artifact" => "artifactIds",
                "radiant" => "radiantIds",
                _ => "itemIds"
            };
            if (result[field] is not JsonArray ids)
            {
                ids = new JsonArray();
                result[field] = ids;
            }
            ids.Add(mapped);
        }
        return result;
    }

    private static JsonObject NormalizeRecommendedAugments(
        JsonObject data, Dictionary<string, JsonNode?> rows, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var output = new JsonObject { ["deckId"] = deckId };
        var total = 0;
        foreach (var (tier, entry) in data)
        {
            if (tier == "deckId")
                continue;
            if (tier is not ("S" or "A" or "B") || Resolve(entry, rows, post: true) is not JsonArray group)
                throw new InvalidDataException($"메타 덱 추천 증강체 그룹 형식 오류 ({deckId}, {tier}).");
            var ids = new JsonArray();
            foreach (var augment in group)
            {
                var reference = ReadPostReference(augment, rows, "추천 증강체", deckId);
                ids.Add(MapReference(reference, "augment", deckId, references, reported, "recommendedAugments." + tier));
            }
            total += ids.Count;
            output.Add(tier, ids);
        }
        if (!output.ContainsKey("S") || !output.ContainsKey("A") || !output.ContainsKey("B"))
            throw new InvalidDataException($"메타 덱 추천 증강체 그룹 누락 ({deckId}).");
        Console.WriteLine($"[SUCCESS] 메타 덱 추천 증강체 파싱 ({deckId}, 그룹 {output.Count - 1}개, 증강체 {total}개)");
        return output;
    }

    private static JsonNode ReadPostReference(
        JsonNode? node, Dictionary<string, JsonNode?> rows, string label, string deckId)
    {
        var source = Resolve(node, rows, post: true);
        if (source is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
            return value;
        if (source is JsonObject obj)
        {
            var reference = new JsonObject();
            foreach (var field in new[] { "key", "id", "mappedId", "imageUrl", "tileImageUrl" })
            {
                if (Resolve(obj[field], rows, post: true) is JsonValue scalar
                    && scalar.TryGetValue<string>(out var content) && !string.IsNullOrWhiteSpace(content))
                    reference[field] = content;
            }
            if (reference.Count > 0)
                return reference;
        }
        throw new InvalidDataException($"메타 덱 {label} 원본 식별자 누락 ({deckId}).");
    }

    private static async Task<(Dictionary<string, HashSet<string>> References, Dictionary<string, string> ItemTypes)>
        LoadReferencesAsync()
    {
        var references = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var itemTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (kind, path) in new[]
        {
            ("champion", Path.Combine("Roster", "Champions", "data.json")),
            ("item", Path.Combine("Items", "index.json")),
            ("synergy", Path.Combine("Roster", "Synergy", "data.json")),
            ("augment", Path.Combine("Augments", "data.json"))
        })
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var fullPath = Path.Combine(DataPath, path);
            if (File.Exists(fullPath))
            {
                var data = JsonNode.Parse(await File.ReadAllTextAsync(fullPath))?.AsArray()
                    ?? throw new InvalidDataException($"식별자 참조 배열 누락: {fullPath}");
                foreach (var entry in data)
                {
                    var id = entry?["id"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(id))
                        continue;
                    ids.Add(id);
                    if (kind == "item" && entry is JsonObject item && ReadString(item, "type") is { } itemType)
                        itemTypes.TryAdd(id, itemType);
                }
            }
            if (ids.Count == 0)
                Console.WriteLine($"[WARNING] 식별자 참조 데이터 없음: {fullPath}");
            references.Add(kind, ids);
        }

        return (references, itemTypes);
    }

    private static JsonObject BuildDeckEntry(
        string deckId, string tier, JsonObject listing, JsonObject data, JsonObject guide,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var comp = data["comp"] as JsonObject;
        var sourceUnits = listing["units"] as JsonArray ?? comp?["units"] as JsonArray ?? new JsonArray();
        var positionUnits = guide["positioning"]?["units"] as JsonArray;
        var positions = ReadPositions(positionUnits,
            references, deckId, reported);
        var units = new JsonArray();
        foreach (var source in sourceUnits)
        {
            var unit = NormalizeUnit(source, references, deckId, reported,
                fieldContext: "DeckList.units");
            var championId = unit["championId"] is JsonValue idValue
                && idValue.TryGetValue<string>(out var id) ? id : null;
            var detailUnit = FindMatchingUnit(comp?["units"] as JsonArray, championId,
                deckId, references, reported);
            if (detailUnit is not null)
            {
                var details = NormalizeUnit(detailUnit, references, deckId, reported, false);
                MergeUnitDetails(unit, details, detailUnit["displayTargetStar"] is not null);
            }
            if (championId is not null && positions.TryGetValue(championId, out var position))
                unit["position"] = position;
            units.Add(unit);
        }

        var result = new JsonObject
        {
            ["deckId"] = deckId,
            ["tier"] = tier,
            ["units"] = units
        };
        var synergies = NormalizeSynergies(comp?["traits"] as JsonArray ?? listing["traits"] as JsonArray,
            references, deckId, reported);
        if (synergies.Count > 0)
            result["synergies"] = synergies;
        var flexUnits = NormalizeReferenceArray(listing["flexUnits"] as JsonArray,
            "champion", references, deckId, reported, "champion");
        if (flexUnits.Count > 0)
            result["flexChampionIds"] = flexUnits;

        var conditions = data["guide"]?["conditions"] as JsonObject ?? guide["conditions"] as JsonObject;
        var requirements = new JsonObject();
        CopyScalar(requirements, "rerollType", conditions?["rerollType"]);
        if (conditions?["isReroll"]?.GetValue<bool>() == true)
            requirements["reroll"] = true;
        if (conditions?["emblemRequired"]?.GetValue<bool>() == true
            && conditions["emblem"]?["item"] is not null)
            requirements["emblemId"] = MapReference(conditions["emblem"]?["item"], "item",
                deckId, references, reported);
        if (requirements.Count > 0)
            result["requirements"] = requirements;

        return result;
    }

    private static JsonObject? FindMatchingUnit(
        JsonArray? source, string? championId, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        if (source is null || championId is null)
            return null;
        foreach (var candidate in source.OfType<JsonObject>())
        {
            var reference = GetChampionReference(candidate);
            var mapped = MapReference(reference, "champion", deckId, references, reported);
            if (mapped is JsonValue value && value.TryGetValue<string>(out var id)
                && id == championId)
                return candidate;
        }
        return null;
    }

    private static JsonNode? GetChampionReference(JsonNode? source)
    {
        if (source is not JsonObject obj)
            return source;
        if (obj["unit"] is JsonObject unit)
            obj = unit;
        return obj["champion"] ?? obj["unit"] ?? obj;
    }

    private static void MergeUnitDetails(JsonObject target, JsonObject details, bool hasTargetStar)
    {
        foreach (var field in new[] { "star", "observedStar", "role", "isCore", "priority", "position" })
        {
            if (details[field] is null)
                continue;
            if (target[field] is null || field == "star" && hasTargetStar)
                target[field] = details[field]!.DeepClone();
        }
        foreach (var field in new[] { "itemIds", "artifactIds", "radiantIds" })
        {
            if (details[field] is JsonArray { Count: > 0 } sourceItems
                && target[field] is JsonArray { Count: 0 })
                target[field] = sourceItems.DeepClone();
        }
    }

    private static JsonObject BuildBuildUpEntry(
        string deckId, JsonObject guide,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var result = new JsonObject { ["deckId"] = deckId };
        if (guide["timeline"]?["levels"] is JsonArray levels)
        {
            var normalizedLevels = new JsonArray();
            foreach (var level in levels.OfType<JsonObject>())
                normalizedLevels.Add(NormalizeBuildLevel(level, references, deckId, reported));
            if (normalizedLevels.Count > 0)
                result["levels"] = normalizedLevels;
        }

        var componentIds = new JsonArray();
        if (guide["coreComponents"] is JsonArray components)
        {
            for (var index = 0; index < components.Count; index++)
            {
                if (components[index] is not JsonObject component)
                    continue;
                var copies = component["copies"]?.GetValue<int>() ?? 1;
                var itemId = MapReference(component["item"], "item", deckId, references, reported,
                    $"BuildUp.coreComponents[{index}]");
                if (itemId is null)
                    continue;
                for (var copyIndex = 0; copyIndex < Math.Max(0, copies); copyIndex++)
                    componentIds.Add(itemId?.DeepClone());
            }
        }
        if (componentIds.Count > 0)
            result["componentIds"] = componentIds;

        var variants = guide["variants"] as JsonArray;
        var normalizedVariants = NormalizeVariants(variants, references, deckId, reported);
        if (normalizedVariants.Count > 0)
        {
            result["variants"] = normalizedVariants;
            var defaultId = guide["defaultVariantId"]?.GetValue<string>();
            if (defaultId is not null && variants is not null)
            {
                var index = variants.OfType<JsonObject>()
                    .Select((variant, index) => (variant, index))
                    .Where(entry => entry.variant["id"]?.GetValue<string>() == defaultId)
                    .Select(entry => entry.index)
                    .FirstOrDefault(-1);
                if (index >= 0)
                    result["defaultVariantIndex"] = index;
            }
        }

        var finishBoards = NormalizeFinishBoards(guide["finishBoards"] as JsonArray,
            references, deckId, reported);
        if (finishBoards.Count > 0)
            result["finishBoards"] = finishBoards;

        var situational = NormalizeReferenceArray(guide["situationalUnits"] as JsonArray,
            "champion", references, deckId, reported, "unit");
        if (situational.Count > 0)
            result["situationalChampionIds"] = situational;

        var choices = NormalizeMeaningfulNode(guide["unitChoices"], null,
            references, deckId, reported);
        if (choices is JsonArray { Count: > 0 } or JsonObject { Count: > 0 })
            result["unitChoices"] = choices;

        var completion = NormalizeCompletion(guide["completion"], references, deckId, reported);
        if (completion.Count > 0)
            result["completion"] = completion;

        return result;
    }

    private static JsonObject BuildItemPriorityEntry(
        string deckId, JsonArray priorities, JsonObject guide,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var champions = new JsonArray();
        foreach (var priority in priorities.OfType<JsonObject>())
        {
            var champion = new JsonObject
            {
                ["championId"] = MapReference(priority["unit"], "champion", deckId,
                    references, reported)
            };
            CopyScalar(champion, "priority", priority["priority"]);
            foreach (var category in new[] { "core", "important", "optional", "artifact", "radiant" })
            {
                var ids = NormalizeItemRecommendations(priority[category] as JsonArray,
                    category, deckId, references, reported);
                if (ids.Count > 0)
                    champion[category] = ids;
            }
            champions.Add(champion);
        }

        var result = new JsonObject
        {
            ["deckId"] = deckId,
            ["champions"] = champions
        };
        var emblems = NormalizeDeckItems(guide["emblems"] as JsonArray, "item",
            deckId, references, reported, true, "ItemPriority.emblems");
        if (emblems.Count > 0)
        {
            if (emblems.All(item => item is JsonValue))
                result["emblemIds"] = emblems;
            else
                result["emblems"] = emblems;
        }
        var artifacts = NormalizeDeckItems(guide["artifacts"] as JsonArray, "item",
            deckId, references, reported, false, "ItemPriority.artifacts");
        if (artifacts.Count > 0)
            result["artifactRecommendations"] = artifacts;
        return result;
    }

    private static JsonObject NormalizeBuildLevel(
        JsonObject source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var level = new JsonObject();
        CopyScalar(level, "level", source["level"]);
        CopyScalar(level, "stage", source["stage"]);
        var sourceUnits = source["units"] as JsonArray ?? new JsonArray();
        var hasDetails = sourceUnits.OfType<JsonObject>().Any(unit =>
            UnitHasDetails(unit["unit"] ?? unit));
        if (hasDetails)
        {
            var units = new JsonArray();
            foreach (var unit in sourceUnits)
                units.Add(NormalizeUnit(unit, references, deckId, reported, false,
                    "BuildUp.levels.units"));
            level["units"] = units;
        }
        else
        {
            level["championIds"] = NormalizeReferenceArray(sourceUnits, "champion",
                references, deckId, reported, "unit");
        }
        return level;
    }

    private static JsonObject NormalizeUnit(
        JsonNode? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, bool includeEmptyItems = true,
        string fieldContext = "units")
    {
        var wrapper = source as JsonObject;
        var unit = wrapper?["unit"] as JsonObject ?? wrapper;
        var champion = unit?["champion"] ?? unit?["unit"] ?? unit;
        var result = new JsonObject();
        var championId = MapReference(champion, "champion", deckId, references, reported);
        if (championId is not null)
            result["championId"] = championId;
        var star = unit?["displayTargetStar"] ?? unit?["star"] ?? wrapper?["displayTargetStar"] ?? wrapper?["star"];
        CopyScalar(result, "star", star);
        CopyScalar(result, "observedStar", unit?["observedStar"] ?? wrapper?["observedStar"]);
        CopyScalar(result, "role", unit?["role"] ?? wrapper?["role"]);
        CopyScalar(result, "isCore", unit?["isCore"] ?? wrapper?["isCore"]);
        CopyScalar(result, "priority", unit?["priority"] ?? wrapper?["priority"]);
        CopyScalar(result, "position", unit?["cell"] ?? wrapper?["cell"]);

        var itemIds = new JsonArray();
        var artifactIds = new JsonArray();
        var radiantIds = new JsonArray();
        if ((unit?["items"] ?? wrapper?["items"]) is JsonArray items)
        {
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                var itemObject = item as JsonObject;
                var reference = itemObject?["item"] ?? item;
                var category = itemObject?["itemCategory"]?.GetValue<string>()
                    ?? reference?["category"]?.GetValue<string>();
                var target = category switch
                {
                    "artifact" => artifactIds,
                    "radiant" => radiantIds,
                    _ => itemIds
                };
                var itemId = MapReference(reference, "item", deckId, references, reported,
                    $"{fieldContext}.items[{index}]");
                if (itemId is not null)
                    target.Add(itemId);
            }
        }
        if (includeEmptyItems || itemIds.Count > 0)
            result["itemIds"] = itemIds;
        if (includeEmptyItems || artifactIds.Count > 0)
            result["artifactIds"] = artifactIds;
        if (radiantIds.Count > 0)
            result["radiantIds"] = radiantIds;
        return result;
    }

    private static JsonArray NormalizeSynergies(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var value in source.OfType<JsonObject>())
        {
            var trait = value["trait"] ?? value;
            var entry = new JsonObject
            {
                ["synergyId"] = MapReference(trait, "synergy", deckId, references, reported)
            };
            CopyScalar(entry, "count", value["count"]);
            CopyScalar(entry, "style", value["style"]);
            result.Add(entry);
        }
        return result;
    }

    private static JsonArray NormalizeVariants(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var variant in source.OfType<JsonObject>())
        {
            var entry = new JsonObject();
            CopyScalar(entry, "level", variant["level"]);
            CopyScalar(entry, "role", variant["role"]);
            var units = NormalizeComposition(variant["units"] as JsonArray,
                references, deckId, reported, "BuildUp.variants.units");
            if (units.Count > 0)
                entry["units"] = units;
            var added = NormalizeReferenceArray(variant["addedUnits"] as JsonArray,
                "champion", references, deckId, reported);
            var removed = NormalizeReferenceArray(variant["removedUnits"] as JsonArray,
                "champion", references, deckId, reported);
            if (added.Count > 0)
                entry["addedChampionIds"] = added;
            if (removed.Count > 0)
                entry["removedChampionIds"] = removed;
            if (entry.Count > 0)
                result.Add(entry);
        }
        return result;
    }

    private static JsonArray NormalizeFinishBoards(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var finish in source.OfType<JsonObject>())
        {
            var level = new JsonObject();
            CopyScalar(level, "level", finish["level"]);
            var boards = new JsonArray();
            if (finish["boards"] is JsonArray sourceBoards)
            {
                foreach (var board in sourceBoards.OfType<JsonObject>())
                {
                    var normalized = new JsonObject();
                    CopyScalar(normalized, "role", board["role"]);
                    var units = NormalizeComposition(board["units"] as JsonArray,
                        references, deckId, reported, "BuildUp.finishBoards.units");
                    if (units.Count > 0)
                        normalized["units"] = units;
                    if (normalized.Count > 0)
                        boards.Add(normalized);
                }
            }
            if (boards.Count > 0)
            {
                level["boards"] = boards;
                result.Add(level);
            }
        }
        return result;
    }

    private static JsonArray NormalizeComposition(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, string fieldContext)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        var hasDetails = source.Any(UnitHasDetails);
        foreach (var unit in source)
        {
            if (hasDetails)
                result.Add(NormalizeUnit(unit, references, deckId, reported, false, fieldContext));
            else
                result.Add(MapReference(unit, "champion", deckId, references, reported));
        }
        return result;
    }

    private static JsonArray NormalizeItemRecommendations(
        JsonArray? source, string category, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        for (var index = 0; index < source.Count; index++)
        {
            var value = source[index];
            var item = MapReference(value is JsonObject obj ? obj["item"] ?? value : value,
                "item", deckId, references, reported,
                $"ItemPriority.champions.{category}[{index}]");
            if (item is not null)
                result.Add(item);
        }
        return result;
    }

    private static JsonArray NormalizeDeckItems(
        JsonArray? source, string kind, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported,
        bool includeWearers, string fieldContext)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        for (var recommendationIndex = 0; recommendationIndex < source.Count; recommendationIndex++)
        {
            if (source[recommendationIndex] is not JsonObject recommendation)
                continue;
            var items = recommendation["items"] as JsonArray;
            if (items is null)
                items = new JsonArray(recommendation["item"]?.DeepClone());
            for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
            {
                var item = items[itemIndex];
                if (item is null)
                    continue;
                var itemId = MapReference(item, kind, deckId, references, reported,
                    $"{fieldContext}[{recommendationIndex}].items[{itemIndex}]");
                if (itemId is null)
                    continue;
                if (includeWearers && recommendation["wearers"] is JsonArray wearers)
                {
                    var championIds = NormalizeReferenceArray(wearers, "champion",
                        references, deckId, reported, "unit");
                    result.Add(new JsonObject
                    {
                        ["itemId"] = itemId,
                        ["championIds"] = championIds
                    });
                }
                else if (includeWearers)
                {
                    result.Add(itemId);
                }
                else if (recommendation["unit"] is JsonNode unit)
                {
                    result.Add(new JsonObject
                    {
                        ["artifactId"] = itemId,
                        ["championId"] = MapReference(unit, "champion", deckId, references, reported)
                    });
                }
                else
                {
                    result.Add(itemId);
                }
            }
        }
        return result;
    }

    private static JsonArray NormalizeReferenceArray(
        JsonArray? source, string kind, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported, string? unwrapField = null)
    {
        var result = new JsonArray();
        if (source is null)
            return result;
        foreach (var value in source)
        {
            if (value is null)
                continue;
            var reference = value is JsonObject obj && unwrapField is not null
                ? obj[unwrapField] ?? value : value;
            var mapped = MapReference(reference, kind, deckId, references, reported);
            if (mapped is not null)
                result.Add(mapped);
        }
        return result;
    }

    private static JsonObject NormalizeCompletion(
        JsonNode? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new JsonObject();
        if (source is not JsonObject completion)
            return result;
        foreach (var field in new[] { "level", "rank", "targetStar", "criterion", "mechanism" })
            CopyScalar(result, field, completion[field]);
        if (completion["bottleneckUnit"] is JsonNode bottleneck)
            result["bottleneckChampionId"] = MapReference(bottleneck, "champion",
                deckId, references, reported);
        return result;
    }

    private static JsonNode? NormalizeMeaningfulNode(
        JsonNode? source, string? kind, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        if (source is JsonArray array)
        {
            var result = new JsonArray();
            foreach (var element in array)
            {
                var normalized = NormalizeMeaningfulNode(element, kind, references, deckId, reported);
                if (normalized is not null)
                    result.Add(normalized);
            }
            return result.Count == 0 ? null : result;
        }
        if (source is JsonObject obj)
        {
            if (kind is not null && IsReferenceObject(obj))
                return MapReference(obj, kind, deckId, references, reported);
            var result = new JsonObject();
            foreach (var (field, childValue) in obj)
            {
                if (childValue is null || IsExcludedField(obj, field)
                    || field is "name" or "key" or "id" or "imageUrl" or "tileImageUrl"
                        or "splashImageUrl" or "sourceImageAvailable" or "cost" or "ability"
                        or "traits" or "champions" or "teamCode" or "components" or "componentItems"
                        or "priorityText" or "mappedId" or "status" or "available" or "isAvailable"
                        or "source" or "sourceField" or "sourceKind" or "metadata" or "filters"
                        or "generation" or "label" or "title" or "text" or "caption")
                    continue;
                var childKind = ReferenceKind(field) ?? kind;
                var normalized = NormalizeMeaningfulNode(childValue, childKind, references, deckId, reported);
                if (normalized is not null)
                    result[field] = normalized;
            }
            return result.Count == 0 ? null : result;
        }
        if (kind is not null && source is JsonValue value && value.TryGetValue<string>(out _))
            return MapReference(source, kind, deckId, references, reported);
        return source?.DeepClone();
    }

    private static JsonNode? MapReference(
        JsonNode? source, string kind, string deckId,
        Dictionary<string, HashSet<string>> references, HashSet<(string, string)> reported,
        string? fieldContext = null, bool registerItem = true)
    {
        if (source is null)
            return null;
        var sourceElement = source.DeepClone();
        if (source is JsonObject wrapper)
        {
            var nested = kind switch
            {
                "champion" => wrapper["unit"] ?? wrapper["champion"],
                "item" => wrapper["item"],
                "synergy" => wrapper["trait"],
                _ => null
            };
            if (nested is not null)
                source = nested;
        }
        var ids = references[kind];
        string? key = null;
        string? existingMappedId = null;
        string? image = null;
        if (source is JsonValue value && value.TryGetValue<string>(out var text))
            key = text;
        else if (source is JsonObject obj)
        {
            existingMappedId = ReadString(obj, "mappedId");
            key = ReadString(obj, "key") ?? ReadString(obj, "id");
            image = ReadString(obj, "imageUrl") ?? ReadString(obj, "tileImageUrl");
        }

        var fileName = Uri.TryCreate(image, UriKind.Absolute, out var uri)
            ? Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(uri.AbsolutePath)) : null;
        var mappedId = MatchReference(existingMappedId, ids)
            ?? MatchReference(key, ids)
            ?? MatchReference(fileName, ids);
        if (mappedId is null && kind == "champion" && key is not null)
            mappedId = MatchChampionKey(key, ids);
        if (mappedId is not null)
            return JsonValue.Create(mappedId)!;

        var sourceId = key ?? existingMappedId ?? fileName ?? image ?? source?.ToJsonString() ?? "(empty)";
        if (kind == "item" && registerItem)
            QueueUnmappedItem(sourceElement, key, existingMappedId, fileName, image, sourceId);
        var reportKey = $"{sourceId}|{fieldContext}|{sourceElement?.ToJsonString()}";
        if (reported.Add((kind, reportKey)))
        {
            var reason = ids.Count == 0 ? "참조 데이터 없음" : "일치하는 ID 또는 이미지 파일명 없음";
            var sourceDetails = BuildReferenceFailureDetails(sourceElement, key, image);
            var context = string.IsNullOrWhiteSpace(fieldContext) ? "미지정 위치" : fieldContext;
            Console.WriteLine($"[WARNING] 메타 덱 식별자 매핑 실패: deckId={deckId}; type={kind}; "
                + $"sourceId={sourceId}; reason={reason}; field={context}; {sourceDetails}");
        }
        return new JsonObject { ["unmappedSourceId"] = sourceId };
    }

    private static void QueueUnmappedItem(
        JsonNode? source, string? key, string? mappedId, string? imageId,
        string? imageUrl, string sourceId)
    {
        if (source is not JsonObject item || string.IsNullOrWhiteSpace(imageId)
            || string.IsNullOrWhiteSpace(imageUrl)
            || string.IsNullOrWhiteSpace(ReadString(item, "name")))
            return;

        if (!IsValidItemId(imageId))
            return;

        if (!UnmappedItems.TryGetValue(imageId, out var existing))
            UnmappedItems.Add(imageId, item.DeepClone().AsObject());
        else if (!string.Equals(ReadString(existing, "imageUrl") ?? ReadString(existing, "tileImageUrl"),
            imageUrl, StringComparison.Ordinal))
            return;

        foreach (var alias in new[] { sourceId, key, mappedId, imageId })
        {
            if (string.IsNullOrWhiteSpace(alias))
                continue;
            if (!UnmappedItemAliases.TryGetValue(alias, out var registeredId))
                UnmappedItemAliases.Add(alias, imageId);
            else if (!string.Equals(registeredId, imageId, StringComparison.Ordinal))
                Console.WriteLine($"[WARNING] 미매핑 아이템 별칭 충돌: alias={alias}; first={registeredId}; next={imageId}");
        }
    }

    private static async Task RegisterUnmappedItemsAsync(
        HttpClient client, Dictionary<string, HashSet<string>> references)
    {
        if (UnmappedItems.Count == 0)
            return;

        var itemsPath = Path.Combine(DataPath, "Items");
        var combinationsPath = Path.Combine(itemsPath, "Combination", "Combinations.json");
        var indexPath = Path.Combine(itemsPath, "index.json");
        var combinations = JsonNode.Parse(await File.ReadAllTextAsync(combinationsPath))?.AsArray()
            ?? throw new InvalidDataException($"조합 아이템 배열 누락: {combinationsPath}");
        var index = JsonNode.Parse(await File.ReadAllTextAsync(indexPath))?.AsArray()
            ?? throw new InvalidDataException($"통합 아이템 배열 누락: {indexPath}");
        var imagesPath = Path.Combine(itemsPath, "Combination", "Images");
        Directory.CreateDirectory(imagesPath);
        var registered = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (id, source) in UnmappedItems)
        {
            var existingItem = combinations.OfType<JsonObject>()
                .FirstOrDefault(entry => ReadString(entry, "id") == id);
            var existingIndex = index.OfType<JsonObject>()
                .FirstOrDefault(entry => ReadString(entry, "id") == id);
            if (existingIndex is not null && ReadString(existingIndex, "type") != "combination")
            {
                Console.WriteLine($"[WARNING] 미매핑 아이템 등록 ID 충돌: id={id}; type={ReadString(existingIndex, "type")}; element={source.ToJsonString()}");
                continue;
            }

            JsonObject itemData;
            if (existingItem is not null)
            {
                itemData = existingItem;
            }
            else
            {
                var name = ReadString(source, "name")!;
                var image = ReadString(source, "imageUrl") ?? ReadString(source, "tileImageUrl")!;
                var imageUrl = Uri.TryCreate(image, UriKind.Absolute, out var absolute)
                    ? absolute : new Uri(new Uri(Url), image);
                var (relativeImage, hashes) = await SaveUnmappedItemImageAsync(client, id, imageUrl, imagesPath);
                itemData = new JsonObject
                {
                    ["id"] = id,
                    ["name"] = name,
                    ["image"] = relativeImage,
                    ["hashes"] = new JsonObject
                    {
                        ["dHash"] = hashes.DHash,
                        ["pHash"] = hashes.PHash
                    },
                    ["componentIds"] = new JsonArray()
                };
                combinations.Add(itemData);
            }

            var hashesNode = itemData["hashes"] as JsonObject
                ?? throw new InvalidDataException($"미매핑 아이템 해시 누락: {id}");
            if (existingIndex is null)
            {
                index.Add(new JsonObject
                {
                    ["id"] = id,
                    ["type"] = "combination",
                    ["dataPath"] = "Combination/Combinations.json",
                    ["hashes"] = hashesNode.DeepClone()
                });
            }

            references["item"].Add(id);
            registered.Add(id);
            Console.WriteLine($"[SUCCESS] 미매핑 아이템 등록: {nameForLog(source)} / {id}");
        }

        if (registered.Count == 0)
            return;

        await WriteJsonAtomicallyAsync(combinationsPath, combinations);
        await WriteJsonAtomicallyAsync(indexPath, index);
    }

    private static async Task<(string Image, (string DHash, string PHash) Hashes)> SaveUnmappedItemImageAsync(
        HttpClient client, string id, Uri imageUrl, string imagesPath)
    {
        if (imageUrl.Scheme is not ("http" or "https"))
            throw new InvalidDataException($"지원하지 않는 미매핑 아이템 이미지 URL: {imageUrl}");

        using var response = await client.GetAsync(imageUrl);
        response.EnsureSuccessStatusCode();
        var imageBytes = await response.Content.ReadAsByteArrayAsync();
        var contentType = response.Content.Headers.ContentType?.MediaType;
        var extension = Path.GetExtension(imageUrl.AbsolutePath).ToLowerInvariant();
        var isSvg = extension == ".svg" || contentType == "image/svg+xml";
        extension = isSvg ? ".png" : contentType switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "image/bmp" => ".bmp",
            "image/tiff" => ".tiff",
            "image/avif" => ".avif",
            "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
            "image/heic" => ".heic",
            "image/heif" => ".heif",
            _ => string.IsNullOrEmpty(extension) ? ".img" : extension
        };

        var fileName = id + extension;
        var filePath = Path.Combine(imagesPath, fileName);
        if (isSvg)
        {
            using var stream = new MemoryStream(imageBytes);
            using var svg = new SKSvg();
            if (svg.Load(stream) is null)
                throw new InvalidDataException($"미매핑 아이템 SVG 로드 실패: {imageUrl}");
            svg.Save(filePath, SKColors.Transparent, SKEncodedImageFormat.Png, 100, 1f, 1f);
        }
        else
        {
            await File.WriteAllBytesAsync(filePath, imageBytes);
        }

        if (!File.Exists(filePath) || new FileInfo(filePath).Length == 0)
            throw new InvalidDataException($"미매핑 아이템 이미지 저장 실패: {imageUrl}");

        return ($"Images/{fileName}", ImageHash.Compute(filePath));
    }

    private static async Task WriteJsonAtomicallyAsync(string path, JsonArray content)
    {
        var tempPath = path + ".tmp";
        await File.WriteAllTextAsync(tempPath, content.ToJsonString(Options));
        File.Move(tempPath, path, true);
    }

    private static bool IsValidItemId(string id)
    {
        return !string.IsNullOrWhiteSpace(id) && id is not ("." or "..")
            && id.IndexOfAny("<>:\"/\\|?*".ToCharArray()) < 0
            && !id.Any(char.IsControl);
    }

    private static string nameForLog(JsonObject item)
    {
        return ReadString(item, "name") ?? "(이름 없음)";
    }

    private static void ReplaceRegisteredItemReferences(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var field in obj.Select(property => property.Key).ToArray())
            {
                if (field == "levelBoards")
                    continue;
                var value = obj[field];
                if (field == "unmappedSourceId" && value is JsonValue sourceValue
                    && sourceValue.TryGetValue<string>(out var sourceId)
                    && UnmappedItemAliases.TryGetValue(sourceId, out var itemId))
                {
                    obj[field] = itemId;
                }
                else if (value is JsonObject { Count: 1 } marker
                    && marker["unmappedSourceId"] is JsonValue markerValue
                    && markerValue.TryGetValue<string>(out var markerId)
                    && UnmappedItemAliases.TryGetValue(markerId, out itemId))
                {
                    obj[field] = itemId;
                }
                else
                {
                    ReplaceRegisteredItemReferences(value);
                }
            }
        }
        else if (node is JsonArray array)
        {
            for (var index = 0; index < array.Count; index++)
            {
                if (array[index] is JsonObject { Count: 1 } marker
                    && marker["unmappedSourceId"] is JsonValue markerValue
                    && markerValue.TryGetValue<string>(out var markerId)
                    && UnmappedItemAliases.TryGetValue(markerId, out var itemId))
                    array[index] = itemId;
                else
                    ReplaceRegisteredItemReferences(array[index]);
            }
        }
    }

    private static string BuildReferenceFailureDetails(JsonNode? source, string? identifier, string? imageUrl)
    {
        var details = new List<string>();
        if (source is JsonObject obj)
        {
            AddDetail(details, "name", ReadString(obj, "name"));
            AddDetail(details, "key", ReadString(obj, "key"));
            AddDetail(details, "id", ReadString(obj, "id"));
            AddDetail(details, "mappedId", ReadString(obj, "mappedId"));
            AddDetail(details, "category", ReadString(obj, "category"));
            AddDetail(details, "itemCategory", ReadString(obj, "itemCategory"));
            AddDetail(details, "imageUrl", ReadString(obj, "imageUrl") ?? imageUrl);
            AddDetail(details, "tileImageUrl", ReadString(obj, "tileImageUrl"));
            if (obj["components"] is JsonArray components)
                details.Add($"components={components.ToJsonString()}");
            if (obj["componentItems"] is JsonArray componentItems)
                details.Add($"componentItems={componentItems.ToJsonString()}");
        }
        AddDetail(details, "identifier", identifier);
        details.Add($"element={source?.ToJsonString() ?? "null"}");
        return string.Join("; ", details);
    }

    private static void AddDetail(List<string> details, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            details.Add($"{name}={value}");
    }

    private static string? MatchReference(string? candidate, HashSet<string> ids)
    {
        if (candidate is null)
            return null;
        if (ids.Contains(candidate))
            return candidate;
        return ids.FirstOrDefault(id => string.Equals(id, candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, int> ReadPositions(
        JsonArray? source, Dictionary<string, HashSet<string>> references,
        string deckId, HashSet<(string, string)> reported)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (source is null)
            return result;
        for (var index = 0; index < source.Count; index++)
        {
            if (source[index] is not JsonObject entry || entry["unit"] is null
                || entry["cell"] is not JsonValue cellValue
                || !cellValue.TryGetValue<int>(out var cell))
                continue;
            var mapped = MapReference(entry["unit"], "champion", deckId, references, reported);
            if (mapped is JsonValue idValue && idValue.TryGetValue<string>(out var id))
                result[id] = cell;
            result[index.ToString(CultureInfo.InvariantCulture)] = cell;
        }
        return result;
    }

    private static string? ReadString(JsonObject obj, string field)
    {
        return obj[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    private static bool IsReferenceObject(JsonObject obj)
    {
        return obj.ContainsKey("key") || obj.ContainsKey("mappedId")
            || obj.ContainsKey("id") || obj.ContainsKey("imageUrl") || obj.ContainsKey("tileImageUrl");
    }

    private static bool UnitHasDetails(JsonNode? source)
    {
        var unit = source as JsonObject;
        if (unit?["unit"] is JsonObject nested)
            unit = nested;
        return unit is not null && (unit["displayTargetStar"] is not null || unit["star"] is not null
            || unit["observedStar"] is not null
            || unit["role"] is not null || unit["isCore"] is not null || unit["priority"] is not null
            || unit["cell"] is not null || unit["items"] is JsonArray { Count: > 0 });
    }

    private static string? ReferenceKind(string field)
    {
        return field switch
        {
            "unit" or "champion" or "wearers" or "addedUnits" or "removedUnits" or "bottleneckUnit" => "champion",
            "item" or "items" or "emblem" or "artifacts" or "artifact" or "components" => "item",
            "trait" or "traits" or "synergy" or "synergies" => "synergy",
            _ => null
        };
    }

    private static void CopyScalar(JsonObject target, string field, JsonNode? value)
    {
        if (value is JsonValue)
            target[field] = value.DeepClone();
    }

    private static string? MatchChampionKey(string key, HashSet<string> ids)
    {
        var name = key.StartsWith("DA_", StringComparison.OrdinalIgnoreCase) ? key[3..] : key;
        var start = 0;
        while (start < name.Length && (char.IsAsciiDigit(name[start]) || name[start] == '_'))
            start++;

        var end = name.Length;
        while (end > start && char.IsAsciiDigit(name[end - 1]))
            end--;

        var normalized = NormalizeChampionName(name[start..end]);
        if (normalized.Length == 0)
            return null;

        var matches = ids.Where(id => NormalizeChampionName(id) == normalized).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string NormalizeChampionName(string name)
    {
        return string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    private static async Task SaveAsync(Dictionary<string, JsonArray> outputs)
    {
        Directory.CreateDirectory(DataPath);
        var backup = OutputPath + "-Backup";
        if (Directory.Exists(backup))
            throw new IOException($"메타 덱 백업 폴더가 남아 있음: {backup}");

        var stagePath = OutputPath + "-Temp-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stagePath);
        try
        {
            foreach (var (file, content) in outputs)
                await File.WriteAllTextAsync(Path.Combine(stagePath, file), content.ToJsonString(Options));

            if (Directory.Exists(OutputPath))
                Directory.Move(OutputPath, backup);
            try
            {
                Directory.Move(stagePath, OutputPath);
            }
            catch
            {
                if (Directory.Exists(backup))
                    Directory.Move(backup, OutputPath);
                throw;
            }

            if (Directory.Exists(backup))
                Directory.Delete(backup, true);
            foreach (var file in outputs.Keys)
                Console.WriteLine($"[SUCCESS] 메타 덱 JSON 저장 ({Path.GetFullPath(Path.Combine(OutputPath, file))})");
        }
        finally
        {
            if (Directory.Exists(stagePath))
                Directory.Delete(stagePath, true);
        }
    }
}
