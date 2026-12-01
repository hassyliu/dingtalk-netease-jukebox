using Android.Content;
using Android.Media;
using Android.OS;
using DianGeJi.Core;

namespace DianGeJi.Droid;

/// <summary>
/// Android 播放器：MediaPlayer 直接播放缓存里的 mp3 / flac / m4a。
/// 输出设备用 SetPreferredDevice 指定（例如固定走耳机孔）；没指定时由系统决定，插着耳机线就走耳机孔。
/// </summary>
public sealed class AndroidPlayer : IAudioPlayer
{
    private readonly Context _ctx;
    private readonly object _gate = new();
    private MediaPlayer? _mp;
    private bool _paused;
    private int _volume = 70;

    public AndroidPlayer(Context ctx) => _ctx = ctx;

    public event Action? TrackEnded;

    public string? DeviceName { get; private set; }
    public string? Error { get; private set; }
    public string? Path { get; private set; }

    public bool IsActive
    {
        get { lock (_gate) return _mp != null; }
    }

    public bool IsPaused
    {
        get { lock (_gate) return _mp != null && _paused; }
    }

    public double Position
    {
        get
        {
            lock (_gate)
            {
                try
                {
                    return (_mp?.CurrentPosition ?? 0) / 1000.0;
                }
                catch (Java.Lang.IllegalStateException)
                {
                    return 0;
                }
            }
        }
    }

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            lock (_gate)
                _mp?.SetVolume(Gain, Gain);
        }
    }

    // 和桌面端一样用平方曲线，滑块更均匀。这是应用内音量，手机的媒体音量建议调到最大
    private float Gain => (float)Math.Pow(_volume / 100.0, 2);

    // ================= 输出设备 =================
    private static string? Label(AudioDeviceInfo d) => d.Type switch
    {
        AudioDeviceType.BuiltinSpeaker => "手机扬声器",
        AudioDeviceType.WiredHeadset or AudioDeviceType.WiredHeadphones => "耳机孔",
        AudioDeviceType.BluetoothA2dp => "蓝牙：" + d.ProductName,
        AudioDeviceType.UsbDevice or AudioDeviceType.UsbHeadset or AudioDeviceType.UsbAccessory => "USB：" + d.ProductName,
        AudioDeviceType.Hdmi => "HDMI",
        _ => null, // 听筒、电话线路之类的不列出来
    };

    private static IEnumerable<(string Name, AudioDeviceInfo Info)> Outputs(Context ctx)
    {
        var am = (AudioManager)ctx.GetSystemService(Context.AudioService)!;
        foreach (var d in am.GetDevices(GetDevicesTargets.Outputs) ?? [])
            if (Label(d) is { } name)
                yield return (name, d);
    }

    public static List<string> ListDevices(Context ctx) => Outputs(ctx).Select(x => x.Name).Distinct().ToList();

    public void SetDeviceName(string? name) => DeviceName = string.IsNullOrEmpty(name) ? null : name;

    public void SetDevice(string? name)
    {
        lock (_gate)
        {
            SetDeviceName(name);
            Error = null;
            if (_mp != null)
                ApplyDeviceLocked(_mp);
        }
    }

    private void ApplyDeviceLocked(MediaPlayer mp)
    {
        AudioDeviceInfo? dev = null;
        if (DeviceName != null)
        {
            dev = Outputs(_ctx).FirstOrDefault(x => x.Name == DeviceName).Info;
            if (dev == null)
                Error = $"设备「{DeviceName}」现在不可用，暂时用系统默认输出";
        }
        mp.SetPreferredDevice(dev);
    }

    // ================= 播放控制 =================
    public void Play(string path, double startSec = 0)
    {
        lock (_gate)
        {
            StopLocked();
            Error = null;
            var mp = new MediaPlayer();
            try
            {
                mp.SetAudioAttributes(new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.Media)!
                    .SetContentType(AudioContentType.Music)!
                    .Build()!);
                mp.SetWakeMode(_ctx, WakeLockFlags.Partial);
                mp.SetDataSource(path);
                mp.Prepare();
                if (startSec > 0)
                    mp.SeekTo((int)(startSec * 1000));
                ApplyDeviceLocked(mp);
                mp.SetVolume(Gain, Gain);
                mp.Completion += OnCompletion;
                mp.Error += OnError;
                mp.Start();
            }
            catch
            {
                mp.Release();
                throw;
            }
            _mp = mp;
            _paused = false;
            Path = path;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_mp == null || _paused)
                return;
            _mp.Pause();
            _paused = true;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_mp == null || !_paused)
                return;
            _mp.Start();
            _paused = false;
        }
    }

    public void Seek(double sec)
    {
        lock (_gate)
        {
            if (_mp == null)
                return;
            var max = Math.Max(0, _mp.Duration / 1000.0 - 0.5);
            _mp.SeekTo((int)(Math.Clamp(sec, 0, max) * 1000));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopLocked();
            Path = null;
        }
    }

    // MediaPlayer 的回调在主线程（创建它的线程没有 Looper）。只处理当前播放器的事件
    private void OnCompletion(object? sender, EventArgs e) => Finish(sender, null);

    private void OnError(object? sender, MediaPlayer.ErrorEventArgs e)
    {
        e.Handled = true;
        Finish(sender, $"播放出错（{e.What} / {e.Extra}）");
    }

    private void Finish(object? sender, string? error)
    {
        lock (_gate)
        {
            if (sender == null || !ReferenceEquals(sender, _mp))
                return;
            if (error != null)
            {
                Error = error;
                Log.Warn(error);
            }
            StopLocked();
            Path = null;
        }
        Task.Run(() => TrackEnded?.Invoke());
    }

    private void StopLocked()
    {
        var mp = _mp;
        _mp = null;
        _paused = false;
        if (mp == null)
            return;
        mp.Completion -= OnCompletion;
        mp.Error -= OnError;
        try
        {
            mp.Stop();
        }
        catch (Java.Lang.IllegalStateException)
        {
        }
        mp.Release();
    }
}
