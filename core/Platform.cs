namespace DianGeJi.Core;

/// <summary>
/// 播放器：一次只放一个本地文件，自然播完时触发 TrackEnded。实现必须线程安全。
/// Windows 用 NAudio（WASAPI），Android 用 MediaPlayer。
/// </summary>
public interface IAudioPlayer
{
    event Action? TrackEnded;

    /// <summary>选中的输出设备名，null 表示系统默认。</summary>
    string? DeviceName { get; }
    string? Error { get; }
    /// <summary>正在播放的文件（清理缓存时跳过它）。</summary>
    string? Path { get; }
    bool IsActive { get; }
    bool IsPaused { get; }
    double Position { get; }
    /// <summary>0-100</summary>
    int Volume { get; set; }

    /// <summary>只记下设备名，下次播放时生效（启动时用）。</summary>
    void SetDeviceName(string? name);
    /// <summary>切换输出设备；正在播放时从当前位置接着放。</summary>
    void SetDevice(string? name);
    void Play(string path, double startSec = 0);
    void Pause();
    void Resume();
    void Seek(double sec);
    void Stop();
}

/// <summary>把敏感数据（Client Secret、网易云登录信息）加密后再写到磁盘。</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);
    byte[] Unprotect(byte[] cipher);
}
