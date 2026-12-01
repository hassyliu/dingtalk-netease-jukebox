using Android.App;
using Android.Content;
using Android.Net.Wifi;
using Android.Runtime;
using DianGeJi.Core;

namespace DianGeJi.Droid;

[Application(Label = "点歌机", Icon = "@drawable/icon", AllowBackup = false, UsesCleartextTraffic = true)]
public class MainApplication : Application
{
    public MainApplication(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        // 设置、登录信息、缓存、日志都放在应用私有目录（/data/data/com.diangeji.jukebox/files）
        var dir = FilesDir!.AbsolutePath;
        AppPaths.Configure(dir, dir);
        Secret.Protector = new KeystoreProtector();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("未处理的异常", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("后台任务异常", e.Exception);
            e.SetObserved();
        };
        JukeboxService.CreateChannel(this);
    }
}

/// <summary>整个应用共用一套服务（前台服务和界面都从这里拿）。</summary>
public static class Host
{
    private static readonly object Gate = new();
    private static Services? _svc;
    private static WebConsole? _console;

    /// <summary>局域网网页控制台（电脑浏览器打开）。</summary>
    public static WebConsole? Console => _console;

    public static Services Get()
    {
        lock (Gate)
        {
            if (_svc != null)
                return _svc;
            var ctx = Application.Context;
            _svc = Services.Start(new AndroidPlayer(ctx));
            _console = new WebConsole(_svc, () => AndroidPlayer.ListDevices(ctx)) { LocalIpProvider = () => WifiIp(ctx) };
            _console.Start();
            var console = _console;
            _svc.Bot.ConsoleUrl = () => console.Url;
            return _svc;
        }
    }

    /// <summary>Wi-Fi 的局域网 IP（比枚举网卡准：手机可能同时有移动网络、热点等接口）。</summary>
    private static string? WifiIp(Context ctx)
    {
        var wm = (WifiManager?)ctx.GetSystemService(Context.WifiService);
#pragma warning disable CA1422 // ConnectionInfo 在新系统上废弃，Android 9 上可用
        var ip = wm?.ConnectionInfo?.IpAddress ?? 0;
#pragma warning restore CA1422
        return ip == 0 ? null : $"{ip & 0xff}.{(ip >> 8) & 0xff}.{(ip >> 16) & 0xff}.{(ip >> 24) & 0xff}";
    }

    public static async Task ShutdownAsync()
    {
        Services? s;
        lock (Gate)
        {
            s = _svc;
            _svc = null;
            _console?.Stop();
            _console = null;
        }
        if (s != null)
            await s.ShutdownAsync();
    }
}
