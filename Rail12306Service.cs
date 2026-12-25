using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace TrainArrivalChart;

public class Rail12306Service
{
    private const string BigScreenUrl = "https://mobile.12306.cn/wxxcx/wechat/bigScreen/queryTrainByStation";
    private const string DetailUrl = "https://mobile.12306.cn/wxxcx/wechat/main/travelServiceQrcodeTrainInfo";
    private const string StationJsUrl = "https://kyfw.12306.cn/otn/resources/js/framework/station_name.js";

    private const string WeChatUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36 MicroMessenger/7.0.20.1781(0x6700143B) NetType/WIFI MiniProgramEnv/Windows WindowsWechat/WMPF WindowsWechat(0x63090c11)XWEB/11581";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseCookies = false
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    private static string? NormalizeTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim();
        if (raw == "----" || raw == "--") return null;
        if (raw.Length == 4 && raw.All(char.IsDigit))
            raw = raw.Substring(0, 2) + ":" + raw.Substring(2, 2);
        var parts = raw.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m) && m < 60)
            return $"{h:D2}:{m:D2}";
        return null;
    }

    private static async Task<List<string[]>> LoadStationIndexAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, StationJsUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        var js = await Http.SendAsync(req, ct).ConfigureAwait(false);
        js.EnsureSuccessStatusCode();
        var text = await js.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var list = new List<string[]>();
        foreach (var seg in text.Split("|||"))
        {
            var p = seg.Split('|');
            if (p.Length >= 5 && p[1].Length > 0) list.Add(p);
        }
        return list;
    }

    private async Task<(string OfficialName, string Telecode)> ResolveStationAsync(string input, CancellationToken ct)
    {
        input = input.Trim();
        if (input.EndsWith("站") && input.Length > 2) input = input[..^1];

        // 直接是三字码
        if (input.Length == 3 && input.All(char.IsLetter))
        {
            string up = input.ToUpperInvariant();
            using var c = new HttpClient();
            var js = await c.GetStringAsync(StationJsUrl, ct).ConfigureAwait(false);
            foreach (var seg in js.Split("|||"))
            {
                var p = seg.Split('|');
                if (p.Length > 2 && p[2] == up) return (p[1], up);
            }
        }

        var stations = await LoadStationIndexAsync(ct).ConfigureAwait(false);
        // 1. 精确中文名
        var exact = stations.FirstOrDefault(p => p[1] == input);
        if (exact != null) return (exact[1], exact[2]);
        // 2. 全拼或简拼
        var lower = input.ToLowerInvariant();
        var pinyin = stations.FirstOrDefault(p => p[3].ToLowerInvariant() == lower || p[4].ToLowerInvariant() == lower);
        if (pinyin != null) return (pinyin[1], pinyin[2]);
        // 3. 包含关键词的第一个
        var fuzzy = stations.FirstOrDefault(p => p[1].Contains(input, StringComparison.OrdinalIgnoreCase));
        if (fuzzy != null) return (fuzzy[1], fuzzy[2]);

        throw new InvalidOperationException($"未找到车站「{input}」，请检查站名（支持中文名、拼音或三字电报码）。");
    }

    public async Task<ChartDataSnapshot> FetchAsync(string stationInput, DateTime date, IProgress<FetchProgress>? progress, CancellationToken ct = default)
    {
        progress?.Report(new FetchProgress { Message = "正在解析车站电报码..." });
        var (officialName, telecode) = await ResolveStationAsync(stationInput, ct).ConfigureAwait(false);

        progress?.Report(new FetchProgress { Message = $"正在从 12306 获取 {officialName} 站 {date:yyyy-MM-dd} 的车次列表..." });

        var cookieContainer = new CookieContainer();
        cookieContainer.Add(new Uri("https://mobile.12306.cn"), new Cookie("BIGipServerweixin_xiaochengxu", "2028077578.5670.0000"));
        using var handler = new HttpClientHandler { CookieContainer = cookieContainer, UseCookies = true };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", WeChatUa);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["train_station_code"] = telecode,
            ["train_start_date"] = date.ToString("yyyyMMdd")
        });
        var resp = await client.PostAsync(BigScreenUrl, form, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(raw);
        if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("12306 返回的数据格式异常，请稍后重试。");

        var trains = new List<TrainItem>();
        foreach (var item in dataEl.EnumerateArray())
        {
            string num = GetStr(item, "station_train_code") ?? "";
            string origin = GetStr(item, "start_station_name") ?? "";
            string terminal = GetStr(item, "end_station_name") ?? "";
            string? stName = GetStr(item, "station_name") ?? officialName;

            string? arr = origin == stName ? null : NormalizeTime(GetStr(item, "arrive_time"));
            string? dep = terminal == stName ? null : NormalizeTime(GetStr(item, "start_time"));

            string? plat = GetStr(item, "platform_no");
            if (string.IsNullOrWhiteSpace(plat)) plat = null;

            trains.Add(new TrainItem
            {
                Number = num,
                Origin = origin,
                Terminal = terminal,
                Arrival = arr,
                Departure = dep,
                StartTrainDate = GetStr(item, "start_train_date"),
                TrainStyle = GetStr(item, "train_style"),
                Platform = plat?.Trim()
            });
        }

        if (trains.Count == 0)
            throw new InvalidOperationException($"{officialName} 在 {date:yyyy-MM-dd} 未查询到列车数据（请确认日期或稍后再试）。");

        // 并发获取每趟车在本站的真实候车室、检票口与晚点信息
        int done = 0;
        int total = trains.Count;
        progress?.Report(new FetchProgress { Done = 0, Total = total, Message = $"已获取 {total} 趟车次，正在并发读取真实候车室、检票口与正晚点..." });

        using var detailHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        detailHttp.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

        var parallelOpts = new ParallelOptions { MaxDegreeOfParallelism = 14, CancellationToken = ct };
        await Parallel.ForEachAsync(trains, parallelOpts, async (train, token) =>
        {
            try
            {
                string startDay = string.IsNullOrWhiteSpace(train.StartTrainDate) ? date.ToString("yyyyMMdd") : train.StartTrainDate;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                        {
                            ["trainCode"] = train.Number,
                            ["startDay"] = startDay,
                            ["startTime"] = "",
                            ["endDay"] = "",
                            ["endTime"] = ""
                        });
                        using var r = await detailHttp.PostAsync(DetailUrl, content, token).ConfigureAwait(false);
                        if (!r.IsSuccessStatusCode) continue;

                        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                        if (d.RootElement.TryGetProperty("data", out var de) && de.ValueKind == JsonValueKind.Object &&
                            de.TryGetProperty("trainDetail", out var td) && td.ValueKind == JsonValueKind.Object &&
                            td.TryGetProperty("stopTime", out var st) && st.ValueKind == JsonValueKind.Array)
                        {
                            JsonElement? match = null;
                            foreach (var s in st.EnumerateArray())
                            {
                                if (GetStr(s, "stationTelecode") == telecode || GetStr(s, "stationName") == officialName)
                                {
                                    match = s;
                                    break;
                                }
                            }
                            if (match.HasValue)
                            {
                                ParseDetailFields(train, match.Value);
                                break;
                            }
                            break;
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch
                    {
                        if (attempt == 0) await Task.Delay(300, token).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                int cur = Interlocked.Increment(ref done);
                if (cur % 5 == 0 || cur == total)
                {
                    progress?.Report(new FetchProgress { Done = cur, Total = total, Message = $"正在读取真实候车室与检票口 ({cur}/{total})..." });
                }
            }
        });

        var snap = new ChartDataSnapshot
        {
            StationName = stationInput,
            StationOfficialName = officialName,
            Telecode = telecode,
            Date = date.ToString("yyyy-MM-dd"),
            GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Trains = trains
        };

        TrySaveCache(snap);
        return snap;
    }

    private static void ParseDetailFields(TrainItem train, JsonElement item)
    {
        string? room = GetStr(item, "waitingRoom");
        if (!string.IsNullOrWhiteSpace(room) && room != "--")
            train.WaitingRoom = room.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(p => p != "--")?.Trim();

        string? wk = GetStr(item, "wicket");
        if (!string.IsNullOrWhiteSpace(wk) && wk != "--")
        {
            var parts = wk.Split([',', '，', '、', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                          .Where(p => p != "--").ToList();
            var numbered = parts.Where(p => p.Any(char.IsDigit))
                                .Select(p => p.Replace("检票口", "").Trim())
                                .Where(p => p.Length > 0)
                                .Distinct().ToList();
            train.TicketChecks = numbered.Count > 0 ? numbered : parts.Distinct().ToList();
        }

        string? tdStr = GetStr(item, "ticketDelay");
        if (int.TryParse(tdStr, out int d) && Math.Abs(d) <= 360)
        {
            train.DelayMinutes = d;
            train.DelayKnown = true;
        }

        if (string.IsNullOrWhiteSpace(train.TrainStyle))
            train.TrainStyle = GetStr(item, "train_style");
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : (p.ValueKind != JsonValueKind.Null && p.ValueKind != JsonValueKind.Undefined ? p.ToString() : null);

    public static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrainArrivalChart", "cache");

    private static void TrySaveCache(ChartDataSnapshot snap)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            string file = Path.Combine(CacheDir, $"chart_{snap.Telecode}_{snap.Date}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = false }));
        }
        catch { }
    }

    public static List<string> GetCacheFiles() =>
        Directory.Exists(CacheDir) ? Directory.GetFiles(CacheDir, "chart_*.json").OrderByDescending(File.GetLastWriteTime).ToList() : [];

    public static ChartDataSnapshot? LoadCache(string path)
    {
        try { return JsonSerializer.Deserialize<ChartDataSnapshot>(File.ReadAllText(path)); }
        catch { return null; }
    }
}
