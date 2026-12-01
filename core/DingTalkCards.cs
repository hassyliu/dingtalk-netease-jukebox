using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DianGeJi.Core;

/// <summary>
/// 钉钉互动卡片（酷应用）：群里的播放面板、群顶部吊顶面板、搜索结果卡片。
/// 卡片按钮的点击通过 Stream 推送回来（callbackType = STREAM），所以同样不需要公网 IP。
/// 卡片模板要在开发者后台「卡片平台」里搭好，模板 ID 填到设置里；没填就退回到普通 Markdown 回复。
/// </summary>
public sealed class DingTalkCards
{
    public const string CallbackTopic = "/v1.0/card/instances/callback";
    private const string Api = "https://api.dingtalk.com";
    private const int SearchSize = 5;
    private const int QueueShow = 10;
    private const int MaxLive = 30;
    private static readonly TimeSpan PushInterval = TimeSpan.FromSeconds(1.5);

    private static readonly JsonSerializerOptions FileJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly AppSettings _cfg;
    private readonly Jukebox _jb;
    private readonly NcmClient _ncm;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly object _gate = new();
    /// <summary>需要跟着播放状态自动刷新的卡片：outTrackId → 卡片信息。</summary>
    private readonly Dictionary<string, LiveCard> _live = new();
    /// <summary>搜索卡片的结果：outTrackId → 歌曲（「点 N」按钮用）。</summary>
    private readonly Dictionary<string, (DateTime At, List<Song> Songs)> _searches = new();
    /// <summary>staffId → 钉钉昵称（卡片回调里只有 userId）。</summary>
    private readonly Dictionary<string, string> _nicks = new();

    private string? _token;
    private DateTime _tokenExpire;
    private string _lastSig = "";
    private TaskCompletionSource _kick = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _cts;

    public sealed class LiveCard
    {
        public string Kind { get; set; } = "player"; // player | top
        public string Conv { get; set; } = "";
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>卡片要投递到的会话。</summary>
    public sealed record Target(string ConvId, bool IsGroup, string UserId, string RobotCode);

    public DingTalkCards(AppSettings cfg, Jukebox jb, NcmClient ncm)
    {
        _cfg = cfg;
        _jb = jb;
        _ncm = ncm;
        LoadLive();
    }

    public bool PlayerEnabled => !string.IsNullOrWhiteSpace(_cfg.CardPlayerTemplateId);
    public bool SearchEnabled => !string.IsNullOrWhiteSpace(_cfg.CardSearchTemplateId);
    public bool TopEnabled => !string.IsNullOrWhiteSpace(_cfg.CardTopTemplateId);

    public void RememberNick(string userId, string nick)
    {
        if (userId == "" || nick == "")
            return;
        lock (_gate)
            _nicks[userId] = nick;
    }

    // ================= 自动刷新 =================
    public void Start()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => PushLoopAsync(ct));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _token = null; // 换了 Client ID / Secret 后要重新取 token
    }

    /// <summary>播放状态可能变了，尽快刷新卡片。</summary>
    public void Kick() => _kick.TrySetResult();

    private async Task PushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var kick = _kick.Task;
            try
            {
                await Task.WhenAny(kick, Task.Delay(PushInterval, ct));
                if (kick.IsCompleted)
                    _kick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ct.ThrowIfCancellationRequested();
                await PushIfChangedAsync();
                // 两次刷新之间至少隔一会儿，避免连续切歌时疯狂调接口
                await Task.Delay(PushInterval, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Warn("刷新钉钉卡片失败：" + e.Message);
            }
        }
    }

    private async Task PushIfChangedAsync()
    {
        List<string> ids;
        lock (_gate)
            ids = _live.Keys.ToList();
        if (ids.Count == 0)
            return;
        var st = _jb.Snapshot();
        var sig = Signature(st);
        if (sig == _lastSig)
            return;
        _lastSig = sig;
        var data = PlayerParams(st);
        await Task.WhenAll(ids.Select(id => UpdateAsync(id, data)));
    }

    private static string Signature(AppState st)
        => string.Join("|", st.Current?.Uid, st.Loading, st.Paused, st.Idle.Name, string.Join(",", st.Queue.Select(x => x.Uid)));

    // ================= 投递卡片 =================
    /// <summary>在会话里发一张播放面板，之后它会跟着播放状态自动刷新。</summary>
    public async Task SendPlayerAsync(Target t)
    {
        var id = "djp-" + Guid.NewGuid().ToString("N");
        var data = PlayerParams(_jb.Snapshot());
        await DeliverAsync(id, _cfg.CardPlayerTemplateId.Trim(), data, t, top: false);
        Track(id, "player", t.ConvId);
    }

    /// <summary>把播放面板固定在群顶部（吊顶卡片，只能用于群聊）。</summary>
    public async Task SendTopAsync(Target t)
    {
        if (!t.IsGroup)
            throw new JukeboxException("吊顶面板只能放在群里");
        var id = "djt-" + Guid.NewGuid().ToString("N");
        var data = PlayerParams(_jb.Snapshot());
        await DeliverAsync(id, _cfg.CardTopTemplateId.Trim(), data, t, top: true);
        Track(id, "top", t.ConvId);
    }

    public async Task SendSearchAsync(Target t, string keyword, List<Song> songs)
    {
        songs = songs.Take(SearchSize).ToList();
        var id = "djs-" + Guid.NewGuid().ToString("N");
        lock (_gate)
        {
            _searches[id] = (DateTime.Now, songs);
            foreach (var k in _searches.Where(x => DateTime.Now - x.Value.At > TimeSpan.FromDays(1)).Select(x => x.Key).ToList())
                _searches.Remove(k);
        }
        await DeliverAsync(id, _cfg.CardSearchTemplateId.Trim(), SearchParams(keyword, songs, ""), t, top: false);
    }

    private void Track(string id, string kind, string conv)
    {
        List<string> stale;
        lock (_gate)
        {
            // 同一个会话只保留最新的一张同类面板在刷新，旧的标记为失效
            stale = _live.Where(x => x.Value.Kind == kind && x.Value.Conv == conv).Select(x => x.Key).ToList();
            foreach (var k in stale)
                _live.Remove(k);
            _live[id] = new LiveCard { Kind = kind, Conv = conv, CreatedAt = DateTime.Now };
            foreach (var k in _live.OrderByDescending(x => x.Value.CreatedAt).Skip(MaxLive).Select(x => x.Key).ToList())
                _live.Remove(k);
        }
        SaveLive();
        foreach (var k in stale)
            _ = UpdateAsync(k, new()
            {
                ["status"] = "已停止刷新",
                ["tip"] = "这张面板已停止刷新，请看最新的一张",
                ["md"] = "**这张面板已停止刷新**\n\n请看群里最新的一张播放面板，或 @机器人 发「面板」",
            });
    }

    private async Task DeliverAsync(string outTrackId, string templateId, Dictionary<string, string> data, Target t, bool top)
    {
        var body = new JsonObject
        {
            ["outTrackId"] = outTrackId,
            ["cardTemplateId"] = templateId,
            ["callbackType"] = "STREAM",
            ["userIdType"] = 1,
            ["cardData"] = new JsonObject { ["cardParamMap"] = ToJson(data) },
        };
        if (t.UserId != "")
            body["userId"] = t.UserId;
        if (top)
        {
            body["openSpaceId"] = $"dtv1.card//ONE_BOX.{t.ConvId}";
            body["topOpenSpaceModel"] = new JsonObject { ["spaceType"] = "ONE_BOX" };
            body["topOpenDeliverModel"] = new JsonObject
            {
                ["expiredTimeMillis"] = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeMilliseconds(),
                ["platforms"] = new JsonArray("android", "ios", "win", "mac"),
            };
        }
        else if (t.IsGroup)
        {
            body["openSpaceId"] = $"dtv1.card//IM_GROUP.{t.ConvId}";
            body["imGroupOpenSpaceModel"] = new JsonObject { ["supportForward"] = false };
            body["imGroupOpenDeliverModel"] = new JsonObject { ["robotCode"] = t.RobotCode };
        }
        else
        {
            body["openSpaceId"] = $"dtv1.card//IM_ROBOT.{t.UserId}";
            body["imRobotOpenSpaceModel"] = new JsonObject { ["supportForward"] = false };
            body["imRobotOpenDeliverModel"] = new JsonObject { ["spaceType"] = "IM_ROBOT", ["robotCode"] = t.RobotCode };
        }
        var resp = await CallAsync(HttpMethod.Post, "/v1.0/card/instances/createAndDeliver", body);
        // 整体成功但投递到会话失败时，错误在 deliverResults 里
        foreach (var r in resp?["result"]?["deliverResults"]?.AsArray() ?? [])
            if (r?["success"]?.GetValue<bool>() == false)
                throw new JukeboxException("卡片投递失败：" + (r["errorMsg"]?.GetValue<string>() ?? "未知原因"));
    }

    private async Task UpdateAsync(string outTrackId, Dictionary<string, string> data)
    {
        var body = new JsonObject
        {
            ["outTrackId"] = outTrackId,
            ["cardData"] = new JsonObject { ["cardParamMap"] = ToJson(data) },
            ["cardUpdateOptions"] = new JsonObject { ["updateCardDataByKey"] = true },
        };
        try
        {
            await CallAsync(HttpMethod.Put, "/v1.0/card/instances", body);
        }
        catch (JukeboxException e) when (e.Message.Contains("cardNotExist"))
        {
            lock (_gate)
                _live.Remove(outTrackId);
            SaveLive();
        }
        catch (Exception e)
        {
            Log.Warn($"更新钉钉卡片失败：{e.Message}");
        }
    }

    private static JsonObject ToJson(Dictionary<string, string> data)
    {
        var o = new JsonObject();
        foreach (var (k, v) in data)
            o[k] = v;
        return o;
    }

    // ================= 卡片内容 =================
    // cardParamMap 的值只能是字符串，数组/对象要先转成 JSON 字符串

    private static Dictionary<string, string> PlayerParams(AppState st)
    {
        var cur = st.Current;
        var status = cur == null ? "空闲" : st.Loading ? "加载中" : st.Paused ? "已暂停" : "播放中";
        var icon = cur == null ? "⏹" : st.Loading ? "⏳" : st.Paused ? "⏸" : "▶";

        var queueMd = new StringBuilder();
        foreach (var (x, i) in st.Queue.Take(QueueShow).Select((x, i) => (x, i)))
            queueMd.Append($"{i + 1}. {Md(x.Name)} - {Md(x.Artists)}（{Md(x.Requester ?? "")}）\n");
        if (st.Queue.Count > QueueShow)
            queueMd.Append($"\n…还有 {st.Queue.Count - QueueShow} 首");
        if (st.Queue.Count == 0)
            queueMd.Append(st.Idle.Id != null ? $"列表是空的，正在随机播放歌单「{Md(st.Idle.Name)}」" : "列表是空的，快来点歌吧");

        var md = new StringBuilder();
        md.Append(cur == null
            ? "**⏹ 现在没有在放歌**\n\n"
            : $"**{icon} {Md(cur.Name)}**\n\n{Md(cur.Artists)} · {Md(cur.Requester ?? "")} 点播 · {status}\n\n");
        md.Append($"**播放列表**（{st.Queue.Count} 首）\n\n");
        md.Append(queueMd);

        var queue = new JsonArray();
        foreach (var (x, i) in st.Queue.Take(QueueShow).Select((x, i) => (x, i)))
            queue.Add(new JsonObject
            {
                ["no"] = (i + 1).ToString(),
                ["uid"] = x.Uid,
                ["name"] = x.Name,
                ["artists"] = x.Artists,
                ["requester"] = x.Requester ?? "",
                ["duration"] = Fmt.Time(x.Duration),
            });

        return new()
        {
            ["md"] = md.ToString(),
            ["status"] = status,
            ["title"] = cur?.Name ?? "现在没有在放歌",
            ["artist"] = cur?.Artists ?? "",
            ["requester"] = cur == null ? "" : $"{cur.Requester} 点播",
            ["cover"] = string.IsNullOrEmpty(cur?.Cover) ? "" : cur.Cover + "?param=200y200",
            ["paused"] = (cur != null && st.Paused) ? "true" : "false",
            ["pauseLabel"] = st.Paused ? "继续" : "暂停",
            ["queueMd"] = queueMd.ToString(),
            ["queueCount"] = $"共 {st.Queue.Count} 首",
            ["queue"] = queue.ToJsonString(),
            ["updatedAt"] = DateTime.Now.ToString("HH:mm:ss") + " 更新",
        };
    }

    private static Dictionary<string, string> SearchParams(string keyword, List<Song> songs, string tip)
    {
        var md = new StringBuilder($"**搜索「{Md(keyword)}」**\n\n");
        var arr = new JsonArray();
        foreach (var (x, i) in songs.Select((x, i) => (x, i)))
        {
            md.Append($"{i + 1}. {Md(x.Name)} - {Md(x.Artists)}{(x.Fee == 1 ? "（VIP）" : "")}\n");
            arr.Add(new JsonObject
            {
                ["no"] = (i + 1).ToString(),
                ["id"] = x.Id.ToString(),
                ["name"] = x.Name,
                ["artists"] = x.Artists,
                ["album"] = x.Album ?? "",
                ["vip"] = x.Fee == 1 ? "VIP" : "",
                ["duration"] = Fmt.Time(x.Duration),
                ["cover"] = string.IsNullOrEmpty(x.Cover) ? "" : x.Cover + "?param=100y100",
            });
        }
        md.Append("\n点下面的按钮点歌");
        return new()
        {
            ["md"] = md.ToString(),
            ["keyword"] = keyword,
            ["count"] = songs.Count.ToString(),
            ["songs"] = arr.ToJsonString(),
            ["tip"] = tip,
        };
    }

    /// <summary>转义会被当成 Markdown 语法的字符（歌名里常有 * _ [ ]）。</summary>
    private static string Md(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is '\\' or '*' or '_' or '[' or ']' or '`' or '#' or '<' or '>')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ================= 按钮回调 =================
    /// <summary>处理卡片按钮点击（Stream 推过来的 data）。</summary>
    public async Task OnCallbackAsync(string data)
    {
        string outTrackId = "", userId = "";
        try
        {
            var m = JsonNode.Parse(data);
            outTrackId = m?["outTrackId"]?.GetValue<string>() ?? "";
            userId = m?["userId"]?.GetValue<string>() ?? "";
            var p = ParseParams(m);
            var action = p.GetValueOrDefault("action", "");
            Log.Info($"卡片回调 {outTrackId} {userId}: {string.Join(", ", p.Select(x => $"{x.Key}={x.Value}"))}");
            if (action == "")
            {
                Log.Warn("卡片回调里没有 action 参数，检查卡片模板按钮的回传参数。原始数据：" + Trunc(data, 800));
                return;
            }
            var nick = await NickAsync(userId);
            string tip;
            try
            {
                tip = await HandleActionAsync(outTrackId, action, p, userId, nick);
            }
            catch (Exception e) when (e is JukeboxException or NcmException)
            {
                tip = e.Message;
            }
            if (tip != "")
                tip = $"{DateTime.Now:HH:mm} {tip}";

            if (outTrackId.StartsWith("djs-"))
            {
                if (tip != "")
                    await UpdateAsync(outTrackId, new() { ["tip"] = tip });
            }
            else
            {
                // 重启后点了旧面板：重新接管它，继续自动刷新
                lock (_gate)
                    if (!_live.ContainsKey(outTrackId) && (outTrackId.StartsWith("djp-") || outTrackId.StartsWith("djt-")))
                        _live[outTrackId] = new LiveCard { Kind = outTrackId.StartsWith("djt-") ? "top" : "player", CreatedAt = DateTime.Now };
                var d = PlayerParams(_jb.Snapshot());
                if (tip != "")
                    d["tip"] = tip;
                await UpdateAsync(outTrackId, d);
            }
            Kick();
        }
        catch (Exception e)
        {
            Log.Error("处理卡片回调出错", e);
        }
    }

    private async Task<string> HandleActionAsync(string outTrackId, string action, Dictionary<string, string> p, string userId, string nick)
    {
        var isAdmin = _cfg.IsAdmin(nick, userId);
        switch (action)
        {
            case "next":
            {
                var cur = _jb.Next();
                if (cur == null)
                    return "现在没有在放歌";
                _jb.Event($"{nick} 在钉钉卡片上切掉了 {Fmt.Song(cur)}");
                return $"{nick} 切掉了 {Fmt.Song(cur)}";
            }
            case "toggle" or "pause" or "resume":
            {
                var pause = action == "pause" || (action == "toggle" && !_jb.Player.IsPaused);
                if (pause)
                    _jb.Pause();
                else
                    _jb.Resume();
                return $"{nick} {(pause ? "暂停了播放" : "继续播放")}";
            }
            case "refresh":
                return "";
            case "remove":
            {
                var song = FindQueued(p);
                if (!isAdmin && song.RequesterId != userId)
                    return "只能删除自己点的歌";
                _jb.Remove(song.Uid!);
                _jb.Event($"{nick} 删除了 {Fmt.Song(song)}");
                return $"{nick} 删除了 {Fmt.Song(song)}";
            }
            case "top":
            {
                if (!isAdmin)
                    return "只有管理员可以置顶";
                var song = FindQueued(p);
                _jb.Move(song.Uid!, 0);
                return $"{nick} 置顶了 {Fmt.Song(song)}";
            }
            case "pick" or "add":
            {
                var song = await SongFromParamsAsync(outTrackId, p);
                var pos = await _jb.AddAsync(song, nick, userId, "dingtalk");
                return $"{nick} 点了 {Fmt.Song(song)}，排在第 {pos} 位";
            }
            default:
                return $"不认识的操作：{action}";
        }
    }

    private Song FindQueued(Dictionary<string, string> p)
    {
        var q = _jb.Snapshot().Queue;
        Song? s = null;
        if (p.TryGetValue("uid", out var uid) && uid != "")
            s = q.FirstOrDefault(x => x.Uid == uid);
        else if (p.TryGetValue("n", out var n) && int.TryParse(n, out var i) && i >= 1 && i <= q.Count)
            s = q[i - 1];
        return s ?? throw new JukeboxException("列表里已经没有这首歌了");
    }

    private async Task<Song> SongFromParamsAsync(string outTrackId, Dictionary<string, string> p)
    {
        if (p.TryGetValue("id", out var idText) && long.TryParse(idText, out var id))
        {
            List<Song>? cached;
            lock (_gate)
                cached = _searches.TryGetValue(outTrackId, out var e) ? e.Songs : null;
            return cached?.FirstOrDefault(x => x.Id == id)
                ?? await _ncm.SongDetailAsync(id)
                ?? throw new JukeboxException("找不到这首歌");
        }
        if (p.TryGetValue("n", out var nText) && int.TryParse(nText, out var n))
        {
            List<Song>? songs;
            lock (_gate)
                songs = _searches.TryGetValue(outTrackId, out var e) ? e.Songs : null;
            if (songs == null)
                throw new JukeboxException("搜索结果已过期，请重新搜索");
            if (n < 1 || n > songs.Count)
                throw new JukeboxException($"只有 {songs.Count} 个结果");
            return songs[n - 1];
        }
        throw new JukeboxException("卡片按钮缺少 id 或 n 参数");
    }

    /// <summary>
    /// 取出按钮的回传参数。文档里出现过两种位置：content.cardPrivateData.params 和 value.params，都兼容。
    /// </summary>
    private static Dictionary<string, string> ParseParams(JsonNode? m)
    {
        var result = new Dictionary<string, string>();
        foreach (var key in new[] { "content", "value" })
        {
            JsonNode? inner;
            try
            {
                inner = m?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? JsonNode.Parse(s) : m?[key];
            }
            catch (JsonException)
            {
                continue;
            }
            foreach (var obj in new[] { inner?["cardPrivateData"]?["params"], inner?["params"] })
                if (obj is JsonObject o)
                    foreach (var (k, val) in o)
                        if (val != null)
                            result[k] = val is JsonValue jv && jv.TryGetValue<string>(out var str) ? str : val.ToJsonString();
        }
        return result;
    }

    private async Task<string> NickAsync(string userId)
    {
        lock (_gate)
            if (_nicks.TryGetValue(userId, out var n))
                return n;
        // 没在群里发过消息的人：查一下通讯录（需要通讯录读权限，没有就算了）
        try
        {
            var token = await TokenAsync();
            using var resp = await _http.PostAsync($"https://oapi.dingtalk.com/topapi/v2/user/get?access_token={Uri.EscapeDataString(token)}",
                new StringContent(JsonSerializer.Serialize(new { userid = userId }), Encoding.UTF8, "application/json"));
            var name = JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["result"]?["name"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(name))
            {
                RememberNick(userId, name);
                return name;
            }
        }
        catch (Exception)
        {
        }
        return "钉钉用户";
    }

    // ================= 接口调用 =================
    private async Task<string> TokenAsync()
    {
        if (_token != null && DateTime.Now < _tokenExpire)
            return _token;
        await _tokenLock.WaitAsync();
        try
        {
            if (_token != null && DateTime.Now < _tokenExpire)
                return _token;
            var body = JsonSerializer.Serialize(new { appKey = _cfg.ClientId.Trim(), appSecret = _cfg.ClientSecret.Trim() });
            using var resp = await _http.PostAsync($"{Api}/v1.0/oauth2/accessToken", new StringContent(body, Encoding.UTF8, "application/json"));
            var text = await resp.Content.ReadAsStringAsync();
            var j = JsonNode.Parse(text);
            var token = j?["accessToken"]?.GetValue<string>();
            if (!resp.IsSuccessStatusCode || token == null)
                throw new JukeboxException("获取钉钉 access token 失败：" + Trunc(text, 200));
            _token = token;
            _tokenExpire = DateTime.Now.AddSeconds((j?["expireIn"]?.GetValue<int>() ?? 7200) - 300);
            return token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task<JsonNode?> CallAsync(HttpMethod method, string path, JsonObject body)
    {
        var token = await TokenAsync();
        using var req = new HttpRequestMessage(method, Api + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-acs-dingtalk-access-token", token);
        using var resp = await _http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            if ((int)resp.StatusCode == 401)
                _token = null;
            string? code = null, msg = null;
            try
            {
                var j = JsonNode.Parse(text);
                code = j?["code"]?.GetValue<string>();
                msg = j?["message"]?.GetValue<string>();
            }
            catch (JsonException)
            {
            }
            Log.Warn($"钉钉卡片接口 {path} 失败：HTTP {(int)resp.StatusCode} {Trunc(text, 500)}");
            throw new JukeboxException($"钉钉卡片接口出错：{msg ?? text}（{code ?? ((int)resp.StatusCode).ToString()}）{Hint(code)}");
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    private static string Hint(string? code) => code switch
    {
        "Forbidden.AccessDenied.AccessTokenPermissionDenied" or "forbidden.accessDenied" => "\n→ 应用缺少「互动卡片实例写权限」(Card.Instance.Write)，到开发者后台「权限管理」开通",
        "param.templateUnpublished" => "\n→ 卡片模板还没发布，到卡片平台点「发布」",
        _ when code?.Contains("template", StringComparison.OrdinalIgnoreCase) == true => "\n→ 检查设置里的卡片模板 ID，以及模板是否关联了这个应用",
        _ => "",
    };

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    // ================= 持久化（重启后旧面板继续刷新） =================
    private static string LivePath => Path.Combine(AppPaths.Roaming, "cards.json");

    private void LoadLive()
    {
        try
        {
            if (!File.Exists(LivePath))
                return;
            var d = JsonSerializer.Deserialize<Dictionary<string, LiveCard>>(File.ReadAllText(LivePath), FileJson);
            foreach (var (k, v) in d ?? new())
                if (DateTime.Now - v.CreatedAt < TimeSpan.FromDays(30))
                    _live[k] = v;
        }
        catch (Exception e)
        {
            Log.Warn("读取卡片列表失败：" + e.Message);
        }
    }

    private void SaveLive()
    {
        string json;
        lock (_gate)
            json = JsonSerializer.Serialize(_live, FileJson);
        try
        {
            AppPaths.WriteAtomic(LivePath, json);
        }
        catch (Exception e)
        {
            Log.Warn("保存卡片列表失败：" + e.Message);
        }
    }
}
