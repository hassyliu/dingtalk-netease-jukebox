namespace DianGeJi.Core;

/// <summary>程序里的各个服务：设置、网易云、点歌机、钉钉机器人。</summary>
public sealed class Services
{
    public AppSettings Settings { get; }
    public NcmClient Ncm { get; }
    public Jukebox Jukebox { get; }
    public DingTalkBot Bot { get; }

    private Services(AppSettings settings, NcmClient ncm, Jukebox jukebox, DingTalkBot bot)
    {
        Settings = settings;
        Ncm = ncm;
        Jukebox = jukebox;
        Bot = bot;
    }

    /// <summary>启动所有服务。调用前平台代码要先设置好 AppPaths 和 Secret.Protector。</summary>
    public static Services Start(IAudioPlayer player)
    {
        Log.Info("点歌机启动");
        var settings = AppSettings.Load();
        var ncm = new NcmClient();
        var jukebox = new Jukebox(settings, ncm, player);
        var bot = new DingTalkBot(settings, jukebox, ncm);
        jukebox.Start();
        bot.Start();
        return new Services(settings, ncm, jukebox, bot);
    }

    /// <summary>界面上能改的设置（手机界面、网页控制台共用）。ClientSecret 留空表示不修改。</summary>
    public sealed record SettingsInput(string ClientId, string ClientSecret, string CardPlayerTemplateId,
        string CardSearchTemplateId, string CardTopTemplateId, string Admins, int MaxSongsPerUser,
        bool SkipTrial, bool IdleInterrupt);

    /// <summary>保存设置，凭证变了就重连钉钉。返回给用户看的提示。</summary>
    public async Task<string> SaveSettingsAsync(SettingsInput s)
    {
        var c = Settings;
        var newId = s.ClientId.Trim();
        var typed = s.ClientSecret.Trim();
        // Client ID 和 Secret 是一对：换了 ID 就必须重新填 Secret，不能沿用旧的
        if (newId != c.ClientId && newId != "" && typed == "")
            throw new JukeboxException("修改了 Client ID，请同时填写对应的 Client Secret");
        var newSecret = typed == "" ? c.ClientSecret : typed;
        var botChanged = newId != c.ClientId || newSecret != c.ClientSecret;
        c.ClientId = newId;
        c.ClientSecret = newSecret;
        c.CardPlayerTemplateId = s.CardPlayerTemplateId.Trim();
        c.CardSearchTemplateId = s.CardSearchTemplateId.Trim();
        c.CardTopTemplateId = s.CardTopTemplateId.Trim();
        c.Admins = s.Admins.Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        c.MaxSongsPerUser = Math.Max(0, s.MaxSongsPerUser);
        c.SkipTrial = s.SkipTrial;
        c.IdleInterrupt = s.IdleInterrupt;
        await Task.Run(c.Save);
        if (botChanged)
            await Bot.RestartAsync();
        Jukebox.Event("设置已保存" + (botChanged ? "，钉钉机器人正在重新连接" : ""));
        return botChanged ? "已保存，正在连接钉钉…" : "设置已保存";
    }

    public async Task ShutdownAsync()
    {
        await Bot.StopAsync();
        Jukebox.Shutdown();
        Log.Info("点歌机退出");
    }
}
