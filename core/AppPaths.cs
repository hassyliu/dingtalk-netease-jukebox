using System.IO;
using System.Text;

namespace DianGeJi.Core;

/// <summary>
/// 文件位置（Windows 默认）：
///   %APPDATA%\点歌机\        设置、登录凭证（加密）、播放列表
///   %LOCALAPPDATA%\点歌机\   歌曲缓存、日志
/// Android 端启动时调用 Configure 换成应用私有目录。
/// </summary>
public static class AppPaths
{
    public const string AppName = "点歌机";

    private static readonly object Gate = new();
    private static string? _roaming, _local, _cache, _logs;

    /// <summary>指定数据目录，必须在读写任何文件之前调用。</summary>
    public static void Configure(string roaming, string local)
    {
        lock (Gate)
        {
            _roaming = Ensure(roaming);
            _local = Ensure(local);
            _cache = _logs = null;
        }
    }

    // 测试时可以用环境变量 DIANGEJI_HOME 把所有数据放到别的目录
    private static string? Override => Environment.GetEnvironmentVariable("DIANGEJI_HOME");

    public static string Roaming => Get(ref _roaming, () => Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName));
    public static string Local => Get(ref _local, () => Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName));
    public static string Cache => Get(ref _cache, () => Path.Combine(Local, "cache"));
    public static string Logs => Get(ref _logs, () => Path.Combine(Local, "logs"));

    public static string Settings => Path.Combine(Roaming, "settings.json");
    public static string State => Path.Combine(Roaming, "state.json");
    public static string NeteaseSession => Path.Combine(Roaming, "netease.dat");

    private static string Get(ref string? field, Func<string> make)
    {
        if (field != null)
            return field;
        lock (Gate)
            return field ??= Ensure(make());
    }

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>把文本写到临时文件再替换，避免写一半断电导致文件损坏。</summary>
    public static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// 敏感数据加密（Windows 用 DPAPI，Android 用 Keystore），密文以 Base64 文本保存。
/// 平台代码启动时设置 Protector；没设置时拒绝保存，避免把明文写到磁盘。
/// </summary>
public static class Secret
{
    public static ISecretProtector? Protector { get; set; }

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain))
            return "";
        var p = Protector ?? throw new InvalidOperationException("没有设置 Secret.Protector");
        return Convert.ToBase64String(p.Protect(Encoding.UTF8.GetBytes(plain)));
    }

    public static string Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher))
            return "";
        try
        {
            var p = Protector ?? throw new InvalidOperationException("没有设置 Secret.Protector");
            return Encoding.UTF8.GetString(p.Unprotect(Convert.FromBase64String(cipher)));
        }
        catch (Exception e)
        {
            Log.Warn("解密失败（可能是换了账号或设备）：" + e.Message);
            return "";
        }
    }
}

/// <summary>简单的文件日志。</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static event Action<string>? Written;

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? e = null) => Write("ERROR", e == null ? msg : $"{msg}: {e}");

    public static string FilePath => Path.Combine(AppPaths.Logs, "点歌机.log");

    private static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}";
        lock (Gate)
        {
            try
            {
                var path = FilePath;
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException)
            {
            }
        }
        System.Diagnostics.Debug.WriteLine(line);
        Written?.Invoke(line);
    }
}
