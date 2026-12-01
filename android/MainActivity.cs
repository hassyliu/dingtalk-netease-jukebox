using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using DianGeJi.Core;
using QRCoder;
using Orientation = Android.Widget.Orientation;

namespace DianGeJi.Droid;

/// <summary>
/// 手机上的管理界面：看状态、改设置、登录网易云。点歌和切歌平时都在钉钉里操作，这里不用常开。
/// 界面用代码搭建（没有布局文件），一页滚动到底。
/// </summary>
[Activity(Name = "com.diangeji.jukebox.MainActivity", Label = "点歌机", MainLauncher = true,
    Theme = "@android:style/Theme.Material.Light.DarkActionBar", LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public class MainActivity : Activity
{
    private const string DefaultDevice = "系统默认（插着耳机线就走耳机孔）";

    private Services Svc => Host.Get();
    private Handler _ui = null!;
    private bool _visible;
    private bool _volumeDragging;
    private bool _applying;

    private TextView _botText = null!, _accountText = null!, _consoleText = null!, _nowText = null!, _queueText = null!, _logText = null!, _batteryText = null!;
    private Button _toggleButton = null!;
    private SeekBar _volume = null!;
    private EditText _clientId = null!, _secret = null!, _tplPlayer = null!, _tplSearch = null!, _tplTop = null!, _admins = null!, _maxSongs = null!, _idleInput = null!;
    private CheckBox _skipTrial = null!, _idleInterrupt = null!;
    private Spinner _quality = null!, _device = null!;
    private TextView _idleText = null!;
    private List<string> _devices = new();

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _ui = new Handler(Looper.MainLooper!);
        JukeboxService.Start(this);
        SetContentView(BuildUi());
        LoadSettings();
        PhoneImport.Imported += OnImported;
        _ = LoadAccountAsync();
    }

    protected override void OnDestroy()
    {
        PhoneImport.Imported -= OnImported;
        base.OnDestroy();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _visible = true;
        LoadDevices();
        RefreshBattery();
        RefreshLoop();
    }

    protected override void OnPause()
    {
        _visible = false;
        base.OnPause();
    }

    private void OnImported(string msg) => _ui.Post(() =>
    {
        LoadSettings();
        _ = LoadAccountAsync();
        Toast(msg);
    });

    // ================= 界面搭建 =================
    private int Dp(float v) => (int)(v * Resources!.DisplayMetrics!.Density + 0.5f);

    private View BuildUi()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(8), Dp(16), Dp(32));

        // ---- 状态 ----
        Section(root, "状态");
        _botText = Text(root, "");
        _accountText = Text(root, "网易云：…");
        _consoleText = Text(root, "");
        _consoleText.SetTextIsSelectable(true);
        _nowText = Text(root, "", 16);
        _nowText.SetTypeface(null, TypefaceStyle.Bold);
        _toggleButton = Btn("暂停", TogglePlay);
        Row(root, _toggleButton, Btn("切歌", () => Run(() => Svc.Jukebox.Next())), Btn("刷新卡片", () => Svc.Bot.Cards.Kick()));

        Text(root, "音量（应用内）");
        _volume = new SeekBar(this) { Max = 100 };
        _volume.ProgressChanged += (_, e) =>
        {
            if (e.FromUser)
                Svc.Jukebox.Player.Volume = e.Progress;
        };
        _volume.StartTrackingTouch += (_, _) => _volumeDragging = true;
        _volume.StopTrackingTouch += (_, _) =>
        {
            _volumeDragging = false;
            var v = _volume.Progress;
            Run(() => Svc.Jukebox.SetVolume(v));
        };
        root.AddView(_volume);
        Row(root, Btn("手机媒体音量调到最大", MaxSystemVolume));

        Text(root, "输出设备");
        _device = new Spinner(this);
        _device.ItemSelected += (_, e) =>
        {
            if (_applying)
                return;
            var name = e.Position <= 0 ? null : _devices[e.Position];
            // Spinner 换了 Adapter 后会异步触发一次选中事件，选的没变就不处理
            if (name == Svc.Jukebox.Player.DeviceName)
                return;
            Run(() => Svc.Jukebox.SetDevice(name));
        };
        root.AddView(_device);

        Section(root, "播放列表");
        _queueText = Text(root, "");

        // ---- 保持常驻 ----
        Section(root, "保持后台运行");
        _batteryText = Text(root, "");
        Row(root, Btn("关闭电池优化", RequestNoBatteryOptimization), Btn("应用设置", OpenAppSettings));
        Text(root, "另外建议：在最近任务里下拉点歌机卡片「锁定」；一直插着充电；Wi-Fi 设置里「休眠时保持连接」选「始终」。", 12);

        // ---- 网易云 ----
        Section(root, "网易云音乐");
        Row(root, Btn("扫码登录", ShowLogin), Btn("退出登录", () =>
        {
            Svc.Ncm.Logout();
            _ = LoadAccountAsync();
        }));
        Text(root, "二维码显示在这台手机上，用你平时用的手机打开网易云音乐 App →「扫一扫」扫它。也可以在电脑上运行 tools\\push-to-phone.ps1，直接把电脑端的登录搬过来。", 12);
        Text(root, "音质");
        _quality = new Spinner(this)
        {
            Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerDropDownItem, Quality.Levels.Values.Select(v => v.Name).ToList()),
        };
        _quality.ItemSelected += (_, e) =>
        {
            if (_applying)
                return;
            var key = Quality.Levels.Keys.ElementAt(e.Position);
            if (key == Svc.Settings.Quality)
                return;
            Run(() => Svc.Jukebox.SetQuality(key));
        };
        root.AddView(_quality);
        _idleText = Text(root, "");
        _idleInput = Field(root, "空闲歌单：歌单链接或 ID", InputTypes.ClassText);
        Row(root, Btn("设为空闲歌单", SetIdle), Btn("关闭空闲歌单", () => RunAsync(async () =>
        {
            await Svc.Jukebox.SetIdlePlaylistAsync(null);
            Toast("已关闭空闲歌单");
        })));

        // ---- 钉钉 ----
        Section(root, "钉钉机器人");
        _clientId = Field(root, "Client ID", InputTypes.ClassText);
        _secret = Field(root, "Client Secret", InputTypes.ClassText | InputTypes.TextVariationPassword);
        _tplPlayer = Field(root, "播放面板卡片模板 ID（可选）", InputTypes.ClassText);
        _tplSearch = Field(root, "搜索结果卡片模板 ID（可选）", InputTypes.ClassText);
        _tplTop = Field(root, "吊顶卡片模板 ID（可选）", InputTypes.ClassText);

        Section(root, "点歌规则");
        _admins = Field(root, "管理员钉钉昵称，逗号分隔（留空 = 所有人）", InputTypes.ClassText);
        _maxSongs = Field(root, "每人最多排几首（0 = 不限）", InputTypes.ClassNumber);
        _skipTrial = new CheckBox(this) { Text = "跳过只能试听 30 秒的歌" };
        root.AddView(_skipTrial);
        _idleInterrupt = new CheckBox(this) { Text = "正在放空闲歌单时，有人点歌立即切过去" };
        root.AddView(_idleInterrupt);
        Row(root, Btn("保存设置", SaveSettings), Btn("重连钉钉", () => RunAsync(async () =>
        {
            await Svc.Bot.RestartAsync();
            Toast("正在重新连接钉钉…");
        })));

        // ---- 日志 ----
        Section(root, "最近动态");
        _logText = Text(root, "", 12);
        _logText.SetTextIsSelectable(true);
        Row(root, Btn("退出点歌机", () =>
        {
            FinishAndRemoveTask();
            JukeboxService.Quit(ApplicationContext!);
        }));

        var scroll = new ScrollView(this);
        scroll.AddView(root);
        return scroll;
    }

    private void Section(LinearLayout parent, string title)
    {
        var t = new TextView(this) { Text = title };
        t.SetTextSize(Android.Util.ComplexUnitType.Sp, 18);
        t.SetTypeface(null, TypefaceStyle.Bold);
        t.SetTextColor(Color.ParseColor("#1E88E5"));
        t.SetPadding(0, Dp(20), 0, Dp(6));
        parent.AddView(t);
    }

    private TextView Text(LinearLayout parent, string text, float sp = 14)
    {
        var t = new TextView(this) { Text = text };
        t.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        t.SetPadding(0, Dp(2), 0, Dp(2));
        parent.AddView(t);
        return t;
    }

    private EditText Field(LinearLayout parent, string hint, InputTypes type)
    {
        var e = new EditText(this) { Hint = hint, InputType = type };
        e.SetSingleLine(true);
        parent.AddView(e);
        return e;
    }

    private Button Btn(string text, Action click)
    {
        var b = new Button(this) { Text = text };
        b.SetAllCaps(false);
        b.Click += (_, _) => click();
        return b;
    }

    private void Row(LinearLayout parent, params View[] views)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var v in views)
            row.AddView(v, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        parent.AddView(row);
    }

    private void Toast(string msg) => Android.Widget.Toast.MakeText(this, msg, ToastLength.Long)!.Show();

    /// <summary>在后台线程执行，出错时弹提示。</summary>
    private void Run(Action action) => RunAsync(() => Task.Run(action));

    private async void RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is JukeboxException or NcmException)
        {
            Toast(e.Message);
        }
        catch (Exception e)
        {
            Log.Error("操作失败", e);
            Toast("出错了：" + e.Message);
        }
        Refresh();
    }

    // ================= 状态刷新 =================
    private void RefreshLoop()
    {
        if (!_visible)
            return;
        Refresh();
        _ui.PostDelayed(RefreshLoop, 1000);
    }

    private void Refresh()
    {
        var svc = Svc;
        var st = svc.Jukebox.Snapshot();
        _botText.Text = "钉钉：" + svc.Bot.Status + (svc.Bot.LastMessage is { } t ? $"（最近消息 {t}）" : "");
        var console = Host.Console;
        _consoleText.Text = console?.Error is { } err ? "网页控制台：" + err
            : console?.Url is { } url ? "网页控制台（电脑浏览器打开）：" + url
            : "网页控制台：没有连上 Wi-Fi";
        if (st.Current is { } cur)
        {
            var state = st.Loading ? "加载中" : st.Paused ? "已暂停" : "播放中";
            _nowText.Text = $"{state}：{Fmt.Song(cur)}\n{Fmt.Time(st.Position)} / {Fmt.Time(cur.Duration)} · {cur.Requester}";
        }
        else
        {
            _nowText.Text = "没有在播放";
        }
        if (st.PlayerError != null)
            _nowText.Text += "\n⚠ " + st.PlayerError;
        _toggleButton.Text = st.Paused ? "继续" : "暂停";
        if (!_volumeDragging)
            _volume.Progress = st.Volume;

        _queueText.Text = st.Queue.Count == 0
            ? "列表是空的" + (st.Idle.Id != null ? $"，空闲时随机播放「{st.Idle.Name}」" : "")
            : string.Join("\n", st.Queue.Take(15).Select((s, i) => $"{i + 1}. {s.Name} - {s.Artists}（{s.Requester}）"))
              + (st.Queue.Count > 15 ? $"\n…还有 {st.Queue.Count - 15} 首" : "");
        _idleText.Text = st.Idle.Id != null ? $"空闲歌单：「{st.Idle.Name}」（{st.Idle.Count} 首）" : "空闲歌单：未设置";
        _logText.Text = string.Join("\n", st.Events.Take(30).Select(e => $"{e.T}  {e.Text}"));
    }

    private async Task LoadAccountAsync()
    {
        try
        {
            var a = await Svc.Ncm.AccountAsync();
            _accountText.Text = a == null ? "网易云：未登录（只能放免费歌曲）" : $"网易云：{a.Nickname}{(a.Vip ? "（VIP）" : "（非 VIP）")}";
        }
        catch (Exception e)
        {
            _accountText.Text = "网易云：" + e.Message;
        }
    }

    private void RefreshBattery()
    {
        var pm = (PowerManager)GetSystemService(PowerService)!;
        _batteryText.Text = pm.IsIgnoringBatteryOptimizations(PackageName)
            ? "电池优化：已关闭 ✓"
            : "电池优化：未关闭，息屏后可能被系统停掉，点下面的按钮关闭";
    }

    // ================= 操作 =================
    private void TogglePlay() => Run(() =>
    {
        var jb = Svc.Jukebox;
        if (jb.Player.IsPaused)
            jb.Resume();
        else
            jb.Pause();
        Svc.Bot.Cards.Kick();
    });

    private void MaxSystemVolume()
    {
        var am = (AudioManager)GetSystemService(AudioService)!;
        am.SetStreamVolume(Android.Media.Stream.Music, am.GetStreamMaxVolume(Android.Media.Stream.Music), VolumeNotificationFlags.ShowUi);
    }

    private void LoadDevices()
    {
        _devices = new List<string> { DefaultDevice };
        _devices.AddRange(AndroidPlayer.ListDevices(this));
        var cur = Svc.Jukebox.Player.DeviceName;
        if (cur != null && !_devices.Contains(cur))
            _devices.Add(cur); // 设备暂时拔掉了也保留选择
        _applying = true;
        _device.Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerDropDownItem, _devices);
        _device.SetSelection(cur == null ? 0 : _devices.IndexOf(cur), false);
        _ui.Post(() => _applying = false);
    }

    private void RequestNoBatteryOptimization()
    {
        var pm = (PowerManager)GetSystemService(PowerService)!;
        if (pm.IsIgnoringBatteryOptimizations(PackageName))
        {
            Toast("已经关闭电池优化了");
            return;
        }
        var i = new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations,
            Android.Net.Uri.Parse("package:" + PackageName));
        StartActivity(i);
    }

    private void OpenAppSettings()
    {
        StartActivity(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings,
            Android.Net.Uri.Parse("package:" + PackageName)));
    }

    private void SetIdle() => RunAsync(async () =>
    {
        var input = _idleInput.Text?.Trim() ?? "";
        var id = await Svc.Ncm.ParseIdAsync(input, "playlist") ?? throw new JukeboxException("没认出歌单，请粘贴网易云歌单分享链接或歌单 ID");
        await Svc.Jukebox.SetIdlePlaylistAsync(id);
        _idleInput.Text = "";
        Toast($"空闲歌单已设置为「{Svc.Settings.IdlePlaylistName}」");
    });

    // ================= 设置 =================
    private void LoadSettings()
    {
        var c = Svc.Settings;
        _applying = true;
        _clientId.Text = c.ClientId;
        _secret.Text = "";
        _secret.Hint = c.ClientSecret != "" ? "Client Secret（已保存，留空表示不修改）" : "Client Secret";
        _tplPlayer.Text = c.CardPlayerTemplateId;
        _tplSearch.Text = c.CardSearchTemplateId;
        _tplTop.Text = c.CardTopTemplateId;
        _admins.Text = string.Join("，", c.Admins);
        _maxSongs.Text = c.MaxSongsPerUser.ToString();
        _skipTrial.Checked = c.SkipTrial;
        _idleInterrupt.Checked = c.IdleInterrupt;
        _quality.SetSelection(Math.Max(0, Quality.Levels.Keys.ToList().IndexOf(c.Quality)), false);
        _ui.Post(() => _applying = false);
    }

    private void SaveSettings() => RunAsync(async () =>
    {
        var c = Svc.Settings;
        var newId = _clientId.Text?.Trim() ?? "";
        var typed = _secret.Text?.Trim() ?? "";
        // Client ID 和 Secret 是一对：换了 ID 就必须重新填 Secret
        if (newId != c.ClientId && newId != "" && typed == "")
        {
            Toast("修改了 Client ID，请同时填写对应的 Client Secret");
            return;
        }
        var newSecret = typed == "" ? c.ClientSecret : typed;
        var botChanged = newId != c.ClientId || newSecret != c.ClientSecret;
        c.ClientId = newId;
        c.ClientSecret = newSecret;
        c.CardPlayerTemplateId = _tplPlayer.Text?.Trim() ?? "";
        c.CardSearchTemplateId = _tplSearch.Text?.Trim() ?? "";
        c.CardTopTemplateId = _tplTop.Text?.Trim() ?? "";
        c.Admins = (_admins.Text ?? "").Split(new[] { ',', '，', ';', '；', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        c.MaxSongsPerUser = int.TryParse(_maxSongs.Text, out var n) ? Math.Max(0, n) : 0;
        c.SkipTrial = _skipTrial.Checked;
        c.IdleInterrupt = _idleInterrupt.Checked;
        await Task.Run(c.Save);
        if (botChanged)
            await Svc.Bot.RestartAsync();
        Svc.Jukebox.Event("设置已保存" + (botChanged ? "，钉钉机器人正在重新连接" : ""));
        Toast(botChanged ? "已保存，正在连接钉钉…" : "设置已保存");
        LoadSettings();
    });

    // ================= 网易云扫码登录 =================
    private async void ShowLogin()
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetPadding(Dp(24), Dp(16), Dp(24), 0);
        var img = new ImageView(this);
        box.AddView(img, new LinearLayout.LayoutParams(Dp(260), Dp(260)) { Gravity = GravityFlags.CenterHorizontal });
        var status = new TextView(this) { Text = "正在获取二维码…", Gravity = GravityFlags.Center };
        status.SetPadding(0, Dp(12), 0, 0);
        box.AddView(status);
        var dlg = new AlertDialog.Builder(this).SetTitle("网易云扫码登录")!.SetView(box)!.SetNegativeButton("取消", (_, _) => { })!.Create()!;
        var cts = new CancellationTokenSource();
        dlg.DismissEvent += (_, _) => cts.Cancel();
        dlg.Show();
        try
        {
            var (key, url) = await Svc.Ncm.QrCreateAsync();
            var png = new PngByteQRCode(new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.M)).GetGraphic(10);
            img.SetImageBitmap(BitmapFactory.DecodeByteArray(png, 0, png.Length));
            status.Text = "用另一台手机的网易云音乐 App「扫一扫」扫这个码";
            while (true)
            {
                await Task.Delay(2000, cts.Token);
                int code;
                try
                {
                    code = await Svc.Ncm.QrCheckAsync(key);
                }
                catch (NcmException)
                {
                    continue; // 网络抖动，下次再查
                }
                if (cts.IsCancellationRequested)
                    return;
                switch (code)
                {
                    case 802:
                        status.Text = "已扫码，请在手机上点「确认登录」";
                        break;
                    case 800:
                        status.Text = "二维码已过期，关掉重新打开";
                        img.Alpha = 0.25f;
                        return;
                    case 803:
                        dlg.Dismiss();
                        await LoadAccountAsync();
                        Svc.Jukebox.Event("网易云已登录：" + _accountText.Text);
                        Toast("登录成功");
                        return;
                }
            }
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.Error("网易云扫码登录失败", e);
            status.Text = "获取二维码失败：" + e.Message;
        }
    }
}
