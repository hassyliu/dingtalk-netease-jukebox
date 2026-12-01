using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Net.Wifi;
using Android.OS;
using DianGeJi.Core;

namespace DianGeJi.Droid;

/// <summary>
/// 前台服务：让点歌机在后台一直跑（钉钉连接、下载、播放），通知栏显示正在播放并提供暂停 / 切歌按钮。
/// 持有 CPU 唤醒锁和 Wi-Fi 锁，息屏后也不会断网、不会停。
/// </summary>
[Service(Name = "com.diangeji.jukebox.JukeboxService", Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public class JukeboxService : Service
{
    private const string ChannelId = "player";
    private const int NotificationId = 1;
    private const string ActionToggle = "com.diangeji.jukebox.TOGGLE";
    private const string ActionNext = "com.diangeji.jukebox.NEXT";
    private const string ActionQuit = "com.diangeji.jukebox.QUIT";

    private PowerManager.WakeLock? _wake;
    private WifiManager.WifiLock? _wifi;
    private Timer? _timer;
    private string _lastKey = "";

    public static void Start(Context ctx) => ctx.StartForegroundService(new Intent(ctx, typeof(JukeboxService)));

    public static void CreateChannel(Context ctx)
    {
        var ch = new NotificationChannel(ChannelId, "播放状态", NotificationImportance.Low)
        {
            Description = "点歌机在后台运行时显示正在播放的歌",
        };
        ch.SetShowBadge(false);
        ((NotificationManager)ctx.GetSystemService(NotificationService)!).CreateNotificationChannel(ch);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        var n = Build("点歌机", "正在启动…", paused: false, hasSong: false);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            StartForeground(NotificationId, n, ForegroundService.TypeMediaPlayback);
        else
            StartForeground(NotificationId, n);

        var pm = (PowerManager)GetSystemService(PowerService)!;
        _wake = pm.NewWakeLock(WakeLockFlags.Partial, "diangeji:service");
        _wake!.SetReferenceCounted(false);
        _wake.Acquire();
        var wm = (WifiManager)ApplicationContext!.GetSystemService(WifiService)!;
#pragma warning disable CA1422 // FullHighPerf 在新系统上已废弃，Android 9 上仍然有效
        var mode = OperatingSystem.IsAndroidVersionAtLeast(29) ? Android.Net.WifiMode.FullLowLatency : Android.Net.WifiMode.FullHighPerf;
#pragma warning restore CA1422
        _wifi = wm.CreateWifiLock(mode, "diangeji:wifi");
        _wifi!.SetReferenceCounted(false);
        _wifi.Acquire();

        Host.Get();
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Log.Info("后台服务已启动");
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var svc = Host.Get();
        switch (intent?.Action)
        {
            case ActionToggle:
                Task.Run(() =>
                {
                    if (svc.Jukebox.Player.IsPaused)
                        svc.Jukebox.Resume();
                    else
                        svc.Jukebox.Pause();
                    svc.Bot.Cards.Kick();
                });
                break;
            case ActionNext:
                Task.Run(() =>
                {
                    svc.Jukebox.Next();
                    svc.Bot.Cards.Kick();
                });
                break;
            case ActionQuit:
                Quit(this);
                break;
        }
        Tick();
        // 被系统杀掉后自动重启
        return StartCommandResult.Sticky;
    }

    /// <summary>彻底退出：停服务、保存状态、结束进程。</summary>
    public static void Quit(Context ctx)
    {
        Task.Run(async () =>
        {
            await Host.ShutdownAsync();
            ctx.StopService(new Intent(ctx, typeof(JukeboxService)));
            Process.KillProcess(Process.MyPid());
        });
    }

    public override void OnDestroy()
    {
        _timer?.Dispose();
        if (_wake?.IsHeld == true)
            _wake.Release();
        if (_wifi?.IsHeld == true)
            _wifi.Release();
        base.OnDestroy();
    }

    private void Tick()
    {
        try
        {
            var svc = Host.Get();
            _ = PhoneImport.TryImportAsync(this, svc);
            var st = svc.Jukebox.Snapshot();
            var title = st.Current == null ? "没有在播放" : Fmt.Song(st.Current);
            var state = st.Current == null ? "" : st.Loading ? "加载中 · " : st.Paused ? "已暂停 · " : "";
            var ip = Host.Console?.LocalIp();
            var text = $"{state}钉钉{svc.Bot.Status} · 列表 {st.Queue.Count} 首" + (ip != null ? $" · 控制台 {ip}:{Host.Console!.Port}" : "");
            var key = $"{title}|{text}|{st.Paused}";
            if (key == _lastKey)
                return;
            _lastKey = key;
            var nm = (NotificationManager)GetSystemService(NotificationService)!;
            nm.Notify(NotificationId, Build(title, text, st.Paused, st.Current != null));
        }
        catch (Exception e)
        {
            Log.Warn("刷新通知失败：" + e.Message);
        }
    }

    private Notification Build(string title, string text, bool paused, bool hasSong)
    {
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var b = new Notification.Builder(this, ChannelId)
            .SetSmallIcon(Android.Resource.Drawable.IcMediaPlay)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetContentIntent(open)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .SetShowWhen(false);
        if (hasSong)
        {
            b.AddAction(Action(paused ? Android.Resource.Drawable.IcMediaPlay : Android.Resource.Drawable.IcMediaPause,
                paused ? "继续" : "暂停", ActionToggle, 1));
            b.AddAction(Action(Android.Resource.Drawable.IcMediaNext, "切歌", ActionNext, 2));
        }
        b.AddAction(Action(Android.Resource.Drawable.IcMenuCloseClearCancel, "退出", ActionQuit, 3));
        return b.Build()!;
    }

    private Notification.Action Action(int icon, string label, string action, int code)
    {
        var pi = PendingIntent.GetService(this, code, new Intent(this, typeof(JukeboxService)).SetAction(action),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        return new Notification.Action.Builder(Icon.CreateWithResource(this, icon), label, pi).Build()!;
    }
}

/// <summary>开机自动启动点歌机。</summary>
[BroadcastReceiver(Name = "com.diangeji.jukebox.BootReceiver", Enabled = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionBootCompleted, "android.intent.action.QUICKBOOT_POWERON" })]
public class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null)
            return;
        Log.Info("开机自启动");
        JukeboxService.Start(context);
    }
}
