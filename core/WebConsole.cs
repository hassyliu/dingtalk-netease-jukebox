using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using QRCoder;

namespace DianGeJi.Core;

/// <summary>
/// 局域网网页控制台：在电脑浏览器里看状态、点歌、管理列表、改设置、扫码登录网易云。
/// 自己实现的极简 HTTP/1.1 服务（每个请求一个连接），不依赖 HttpListener，Android 和 Windows 行为一致。
/// 访问要带密钥：第一次用 ?k=密钥 打开，之后记在 Cookie 里。
/// </summary>
public sealed class WebConsole
{
    private const string CookieName = "dgj_k";
    private const int MaxHeader = 16 * 1024;
    private const int MaxBody = 64 * 1024;
    private const string Me = "网页控制台";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Services _svc;
    private readonly Func<List<string>> _devices;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Account? _account;
    private DateTime _accountAt = DateTime.MinValue;
    private int _accountLoading;

    /// <summary>平台可以提供更准确的局域网 IP（比如 Android 的 Wi-Fi 地址）。</summary>
    public Func<string?>? LocalIpProvider { get; set; }
    public string? Error { get; private set; }
    public int Port => _svc.Settings.WebPort is > 0 and < 65536 ? _svc.Settings.WebPort : 8848;

    public WebConsole(Services svc, Func<List<string>> devices)
    {
        _svc = svc;
        _devices = devices;
    }

    private AppSettings Cfg => _svc.Settings;
    private Jukebox Jb => _svc.Jukebox;

    /// <summary>带密钥的完整链接；没联网时为 null。</summary>
    public string? Url => LocalIp() is { } ip ? $"http://{ip}:{Port}/?k={Cfg.WebKey}" : null;

    public string? LocalIp()
    {
        try
        {
            if (LocalIpProvider?.Invoke() is { Length: > 0 } ip)
                return ip;
        }
        catch (Exception)
        {
        }
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString())
                .OrderBy(a => a.StartsWith("192.168.") ? 0 : a.StartsWith("10.") ? 1 : 2)
                .FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ================= 启动 / 停止 =================
    public void Start()
    {
        if (Cfg.WebKey.Length < 8)
        {
            const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789"; // 去掉容易看错的 i l o 0 1
            Cfg.WebKey = new string(Enumerable.Range(0, 10).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
            Cfg.Save();
        }
        _cts = new CancellationTokenSource();
        try
        {
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            Error = null;
            Log.Info($"网页控制台已启动：端口 {Port}");
        }
        catch (Exception e)
        {
            Error = $"端口 {Port} 打不开：{e.Message}";
            Log.Error("网页控制台启动失败", e);
            return;
        }
        _ = AcceptLoopAsync(_listener, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Warn("网页控制台接受连接失败：" + e.Message);
                await Task.Delay(500, CancellationToken.None);
                continue;
            }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    // ================= HTTP =================
    private sealed record Request(string Method, string Path, Dictionary<string, string> Query,
        Dictionary<string, string> Headers, byte[] Body)
    {
        public string? Cookie(string name)
        {
            if (!Headers.TryGetValue("cookie", out var raw))
                return null;
            foreach (var part in raw.Split(';'))
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && kv[0].Trim() == name)
                    return Uri.UnescapeDataString(kv[1].Trim());
            }
            return null;
        }

        public JsonNode BodyJson() => (Body.Length == 0 ? null : JsonNode.Parse(Body)) ?? new JsonObject();
    }

    private sealed record Response(int Status, string ContentType, byte[] Body, Dictionary<string, string>? Headers = null);

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                var stream = client.GetStream();
                var req = await ReadRequestAsync(stream, timeout.Token);
                if (req == null)
                    return;
                Response resp;
                try
                {
                    resp = await RouteAsync(req);
                }
                catch (Exception e) when (e is JukeboxException or NcmException)
                {
                    resp = JsonResp(new { error = e.Message }, 400);
                }
                catch (Exception e)
                {
                    Log.Error("网页控制台请求出错：" + req.Path, e);
                    resp = JsonResp(new { error = "出错了：" + e.Message }, 500);
                }
                await WriteResponseAsync(stream, resp, timeout.Token);
            }
            catch (Exception)
            {
                // 浏览器断开、超时之类的，不用管
            }
        }
    }

    private static async Task<Request?> ReadRequestAsync(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[MaxHeader];
        var len = 0;
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            if (len == buf.Length)
                return null;
            var n = await s.ReadAsync(buf.AsMemory(len), ct);
            if (n == 0)
                return null;
            len += n;
            headerEnd = buf.AsSpan(0, len).IndexOf("\r\n\r\n"u8);
        }
        var lines = Encoding.UTF8.GetString(buf, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2)
            return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var i = line.IndexOf(':');
            if (i > 0)
                headers[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        var bodyStart = headerEnd + 4;
        var contentLength = headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var c) ? c : 0;
        if (contentLength is < 0 or > MaxBody)
            return null;
        var body = new byte[contentLength];
        var have = Math.Min(len - bodyStart, contentLength);
        Buffer.BlockCopy(buf, bodyStart, body, 0, have);
        while (have < contentLength)
        {
            var n = await s.ReadAsync(body.AsMemory(have), ct);
            if (n == 0)
                return null;
            have += n;
        }

        var target = first[1];
        var q = target.IndexOf('?');
        var path = q >= 0 ? target[..q] : target;
        var query = new Dictionary<string, string>();
        if (q >= 0)
        {
            foreach (var part in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                query[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
            }
        }
        return new Request(first[0].ToUpperInvariant(), path, query, headers, body);
    }

    private static async Task WriteResponseAsync(NetworkStream s, Response r, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {r.Status} {(r.Status switch { 200 => "OK", 302 => "Found", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", _ => "Error" })}\r\n");
        sb.Append($"Content-Type: {r.ContentType}\r\n");
        sb.Append($"Content-Length: {r.Body.Length}\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Referrer-Policy: no-referrer\r\n");
        sb.Append("Connection: close\r\n");
        foreach (var (k, v) in r.Headers ?? new())
            sb.Append($"{k}: {v}\r\n");
        sb.Append("\r\n");
        await s.WriteAsync(Encoding.UTF8.GetBytes(sb.ToString()), ct);
        await s.WriteAsync(r.Body, ct);
    }

    private static Response JsonResp(object o, int status = 200)
        => new(status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(o, Json));

    private static Response Html(string html, int status = 200)
        => new(status, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));

    private bool KeyOk(string? key)
        => key != null && Cfg.WebKey.Length >= 8
           && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(Cfg.WebKey));

    // ================= 路由 =================
    private async Task<Response> RouteAsync(Request r)
    {
        // 第一次用 ?k=密钥 打开：记到 Cookie 里，再跳转去掉地址栏里的密钥
        if (r.Path == "/" && r.Query.TryGetValue("k", out var k))
        {
            if (!KeyOk(k.Trim()))
                return Html(WebConsolePage.Login("密钥不对"), 401);
            return new Response(302, "text/plain; charset=utf-8", Array.Empty<byte>(), new()
            {
                ["Location"] = "/",
                ["Set-Cookie"] = $"{CookieName}={Uri.EscapeDataString(k.Trim())}; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict",
            });
        }
        var authed = KeyOk(r.Cookie(CookieName));
        if (r.Path == "/")
            return authed ? Html(WebConsolePage.Main) : Html(WebConsolePage.Login(null), 401);
        if (r.Path == "/favicon.ico")
            return new Response(404, "text/plain", Array.Empty<byte>());
        if (!authed)
            return JsonResp(new { error = "需要访问密钥，请刷新页面" }, 401);
        // 写操作只接受 JSON：跨站页面发 JSON 会先触发 CORS 预检，这里不响应预检，等于拒绝
        if (r.Method == "POST" && !(r.Headers.GetValueOrDefault("content-type") ?? "").StartsWith("application/json"))
            return JsonResp(new { error = "只接受 JSON" }, 400);

        return (r.Method, r.Path) switch
        {
            ("GET", "/api/state") => JsonResp(State()),
            ("GET", "/api/search") => JsonResp(await SearchAsync(r.Query.GetValueOrDefault("q") ?? "")),
            ("GET", "/api/playlists") => JsonResp(await PlaylistsAsync()),
            ("POST", "/api/do") => JsonResp(new { msg = await DoAsync(r.BodyJson()) }),
            ("POST", "/api/settings") => JsonResp(new { msg = await SaveSettingsAsync(r.BodyJson()) }),
            ("POST", "/api/qr") => JsonResp(await QrCreateAsync()),
            ("GET", "/api/qr") => JsonResp(await QrCheckAsync(r.Query.GetValueOrDefault("key") ?? "")),
            _ => JsonResp(new { error = "没有这个接口" }, 404),
        };
    }

    // ================= 接口 =================
    private object State()
    {
        RefreshAccountIfStale();
        var st = Jb.Snapshot();
        return new
        {
            bot = new { status = _svc.Bot.Status, lastMessage = _svc.Bot.LastMessage },
            account = _account == null ? null : new { _account.Nickname, _account.Vip, _account.Avatar },
            loggedIn = _svc.Ncm.HasLogin,
            current = st.Current == null ? null : SongJson(st.Current),
            st.Loading,
            st.Paused,
            st.Position,
            st.Volume,
            st.PlayerError,
            queue = st.Queue.Select(SongJson),
            history = st.History.Select(SongJson),
            idle = st.Idle,
            events = st.Events,
            quality = st.Quality,
            qualities = Quality.Levels.Select(kv => new { key = kv.Key, name = kv.Value.Name }),
            device = st.Device,
            devices = _devices(),
            settings = new
            {
                Cfg.ClientId,
                hasSecret = Cfg.ClientSecret != "",
                Cfg.CardPlayerTemplateId,
                Cfg.CardSearchTemplateId,
                Cfg.CardTopTemplateId,
                admins = string.Join("，", Cfg.Admins),
                Cfg.MaxSongsPerUser,
                Cfg.SkipTrial,
                Cfg.IdleInterrupt,
            },
        };
    }

    private static object SongJson(Song s) => new
    {
        s.Id,
        s.Uid,
        s.Name,
        s.Artists,
        s.Album,
        cover = s.Thumb,
        s.Duration,
        vip = s.IsVip,
        s.Requester,
    };

    private void RefreshAccountIfStale(bool force = false)
    {
        if (!force && DateTime.Now - _accountAt < TimeSpan.FromMinutes(10))
            return;
        if (Interlocked.Exchange(ref _accountLoading, 1) == 1)
            return;
        _accountAt = DateTime.Now;
        _ = Task.Run(async () =>
        {
            try
            {
                _account = await _svc.Ncm.AccountAsync();
            }
            catch (Exception)
            {
                _accountAt = DateTime.MinValue; // 下次再试
            }
            finally
            {
                Interlocked.Exchange(ref _accountLoading, 0);
            }
        });
    }

    private async Task<object> SearchAsync(string q)
    {
        q = q.Trim();
        if (q == "")
            return new { songs = Array.Empty<object>() };
        // 粘贴的是分享链接或歌曲 ID：直接查这首
        if (NcmClient.LooksLikeLink(q) || (q.Length >= 5 && q.All(char.IsDigit)))
        {
            if (await _svc.Ncm.ParseIdAsync(q, "song") is long id && await _svc.Ncm.SongDetailAsync(id) is { } song)
                return new { songs = new[] { SongJson(song) } };
        }
        var list = await _svc.Ncm.SearchAsync(q, 30);
        return new { songs = list.Select(SongJson) };
    }

    private async Task<object> PlaylistsAsync()
    {
        var a = _account ?? await _svc.Ncm.AccountAsync();
        if (a == null)
            return new { playlists = Array.Empty<object>() };
        var list = await _svc.Ncm.UserPlaylistsAsync(a.Uid);
        return new { playlists = list.Select(p => new { p.Id, p.Name, p.Count, cover = p.Thumb }) };
    }

    private static string Str(JsonNode b, string k) => b[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : b[k]?.ToJsonString() ?? "";

    private static double Num(JsonNode b, string k)
        => b[k] is JsonValue v && (v.TryGetValue<double>(out var d) || (v.TryGetValue<string>(out var s) && double.TryParse(s, out d))) ? d : 0;

    private static bool Bool(JsonNode b, string k) => b[k] is JsonValue v && v.TryGetValue<bool>(out var x) && x;

    private async Task<string> DoAsync(JsonNode b)
    {
        var action = Str(b, "action");
        try
        {
            switch (action)
            {
                case "toggle":
                    if (Jb.Player.IsPaused)
                    {
                        Jb.Resume();
                        return "继续播放";
                    }
                    Jb.Pause();
                    return "已暂停";
                case "next":
                    var cur = Jb.Next();
                    return cur != null ? $"已切掉 {Fmt.Song(cur)}" : "现在没有在放歌";
                case "volume":
                    Jb.SetVolume((int)Num(b, "v"));
                    return $"音量 {Jb.Player.Volume}";
                case "seek":
                    Jb.Seek(Num(b, "sec"));
                    return "";
                case "add":
                {
                    var song = await _svc.Ncm.SongDetailAsync((long)Num(b, "id")) ?? throw new JukeboxException("没找到这首歌");
                    var pos = await Jb.AddAsync(song, Me, top: Bool(b, "top"));
                    return $"已点 {Fmt.Song(song)}，排在第 {pos} 位";
                }
                case "remove":
                {
                    var s = Jb.Remove(Str(b, "uid"));
                    Jb.Event($"{Me} 删除了 {Fmt.Song(s)}");
                    return $"已删除 {Fmt.Song(s)}";
                }
                case "move":
                    Jb.Move(Str(b, "uid"), (int)Num(b, "to"));
                    return "";
                case "clear":
                    Jb.Clear();
                    return "播放列表已清空";
                case "import":
                {
                    var id = await PlaylistIdAsync(b);
                    var (name, songs) = await _svc.Ncm.PlaylistAsync(id);
                    var n = Jb.AddMany(songs, $"歌单·{name}", Bool(b, "shuffle"));
                    return $"已从「{name}」导入 {n} 首";
                }
                case "idle":
                    await Jb.SetIdlePlaylistAsync(await PlaylistIdAsync(b));
                    return $"空闲歌单已设置为「{Cfg.IdlePlaylistName}」";
                case "idleOff":
                    await Jb.SetIdlePlaylistAsync(null);
                    return "已关闭空闲歌单";
                case "quality":
                    Jb.SetQuality(Str(b, "q"));
                    return "音质已切换，之后下载的歌生效";
                case "device":
                {
                    var name = Str(b, "name");
                    await Task.Run(() => Jb.SetDevice(name == "" ? null : name));
                    return $"已切换到：{(name == "" ? "系统默认" : name)}";
                }
                case "reconnect":
                    await _svc.Bot.RestartAsync();
                    return "正在重新连接钉钉…";
                case "logout":
                    _svc.Ncm.Logout();
                    _account = null;
                    Jb.Event("网易云已退出登录");
                    return "已退出网易云";
                default:
                    throw new JukeboxException("未知操作：" + action);
            }
        }
        finally
        {
            _svc.Bot.Cards.Kick();
        }
    }

    private async Task<long> PlaylistIdAsync(JsonNode b)
    {
        if (Num(b, "id") is > 0 and var id)
            return (long)id;
        return await _svc.Ncm.ParseIdAsync(Str(b, "input"), "playlist")
               ?? throw new JukeboxException("没认出歌单，请粘贴网易云歌单分享链接或歌单 ID");
    }

    private Task<string> SaveSettingsAsync(JsonNode b) => _svc.SaveSettingsAsync(new Services.SettingsInput(
        Str(b, "clientId"), Str(b, "clientSecret"), Str(b, "cardPlayerTemplateId"), Str(b, "cardSearchTemplateId"),
        Str(b, "cardTopTemplateId"), Str(b, "admins"), (int)Num(b, "maxSongsPerUser"), Bool(b, "skipTrial"), Bool(b, "idleInterrupt")));

    private async Task<object> QrCreateAsync()
    {
        var (key, url) = await _svc.Ncm.QrCreateAsync();
        var png = new PngByteQRCode(new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.M)).GetGraphic(8);
        return new { key, img = "data:image/png;base64," + Convert.ToBase64String(png) };
    }

    private async Task<object> QrCheckAsync(string key)
    {
        var code = await _svc.Ncm.QrCheckAsync(key);
        if (code == 803)
        {
            Jb.Event("网易云已登录（网页控制台扫码）");
            _account = await _svc.Ncm.AccountAsync();
            _accountAt = DateTime.Now;
        }
        return new { code };
    }
}
