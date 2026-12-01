using System.Text.Json.Nodes;
using Android.Content;
using DianGeJi.Core;

namespace DianGeJi.Droid;

/// <summary>
/// 从电脑导入设置和网易云登录（免得在手机上敲 Client Secret、再扫一次码）。
/// 电脑上运行 tools\push-to-phone.ps1，它通过 USB 调试把 import.json 推到
///   /sdcard/Android/data/com.diangeji.jukebox/files/import.json
/// 后台服务发现这个文件就导入，然后立刻删除。
/// </summary>
public static class PhoneImport
{
    private static int _busy;

    /// <summary>导入完成后通知界面刷新设置（参数是提示文字）。</summary>
    public static event Action<string>? Imported;

    public static string FilePath(Context ctx) => System.IO.Path.Combine(ctx.GetExternalFilesDir(null)!.AbsolutePath, "import.json");

    public static async Task TryImportAsync(Context ctx, Services svc)
    {
        var path = FilePath(ctx);
        if (!File.Exists(path) || Interlocked.Exchange(ref _busy, 1) == 1)
            return;
        try
        {
            string json;
            try
            {
                json = await File.ReadAllTextAsync(path);
            }
            finally
            {
                // 文件里有明文 Secret 和登录 cookie，读完马上删
                File.Delete(path);
            }
            var msg = await ApplyAsync(svc, json);
            svc.Jukebox.Event(msg);
            Imported?.Invoke(msg);
        }
        catch (Exception e)
        {
            Log.Error("从电脑导入失败", e);
            svc.Jukebox.Event("从电脑导入失败：" + e.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private static async Task<string> ApplyAsync(Services svc, string json)
    {
        var root = JsonNode.Parse(json) ?? throw new InvalidDataException("导入文件是空的");
        var parts = new List<string>();
        var c = svc.Settings;
        bool botChanged = false;
        long? idle = null;

        if (root["settings"] is JsonObject s)
        {
            string Str(string k, string def) => s[k]?.GetValue<string>()?.Trim() ?? def;
            var id = Str("clientId", c.ClientId);
            var secret = Str("clientSecret", "");
            if (secret != "")
            {
                botChanged = id != c.ClientId || secret != c.ClientSecret;
                c.ClientId = id;
                c.ClientSecret = secret;
            }
            c.CardPlayerTemplateId = Str("cardPlayerTemplateId", c.CardPlayerTemplateId);
            c.CardSearchTemplateId = Str("cardSearchTemplateId", c.CardSearchTemplateId);
            c.CardTopTemplateId = Str("cardTopTemplateId", c.CardTopTemplateId);
            // PowerShell 5.1 有时把只有一项的数组写成单个字符串，两种都接受
            c.Admins = s["admins"] switch
            {
                JsonArray arr => arr.Select(a => a?.GetValue<string>()?.Trim() ?? "").Where(a => a != "").ToList(),
                JsonValue v when v.TryGetValue<string>(out var one) => one.Split(',', '，').Select(a => a.Trim()).Where(a => a != "").ToList(),
                _ => c.Admins,
            };
            c.MaxSongsPerUser = s["maxSongsPerUser"]?.GetValue<int>() ?? c.MaxSongsPerUser;
            c.SkipTrial = s["skipTrial"]?.GetValue<bool>() ?? c.SkipTrial;
            c.IdleInterrupt = s["idleInterrupt"]?.GetValue<bool>() ?? c.IdleInterrupt;
            var q = Str("quality", c.Quality);
            if (Quality.Levels.ContainsKey(q))
                c.Quality = q;
            idle = s["idlePlaylistId"] is JsonValue iv && iv.TryGetValue<long>(out var pid) ? pid : null;
            c.Save();
            parts.Add("设置");
        }

        if (root["neteaseCookies"] is JsonObject cookies && cookies["MUSIC_U"] != null)
        {
            svc.Ncm.ImportCookies(cookies.ToDictionary(kv => kv.Key, kv => kv.Value?.GetValue<string>() ?? ""));
            parts.Add("网易云登录");
        }

        if (botChanged)
            await svc.Bot.RestartAsync();
        if (idle is long playlist && playlist != c.IdlePlaylistId)
        {
            try
            {
                await svc.Jukebox.SetIdlePlaylistAsync(playlist);
            }
            catch (Exception e)
            {
                svc.Jukebox.Event("空闲歌单加载失败：" + e.Message);
            }
        }
        return parts.Count == 0 ? "导入文件里没有可用的内容" : $"已从电脑导入：{string.Join("、", parts)}";
    }
}
