namespace DianGeJi.Core;

/// <summary>网页控制台的页面（单文件，无外部依赖）。</summary>
internal static class WebConsolePage
{
    private const string Css = """
        :root{--bg:#f4f5f7;--card:#fff;--fg:#1d1f23;--muted:#6b7280;--line:#e5e7eb;--accent:#e60026;--accent-soft:#fde8eb;--ok:#16a34a;--warn:#d97706;--bad:#dc2626;--hover:#f3f4f6}
        @media (prefers-color-scheme:dark){:root{--bg:#111214;--card:#1b1c1f;--fg:#e8e8ea;--muted:#9a9ca3;--line:#2c2e33;--accent:#ff4d5e;--accent-soft:#3a1d22;--hover:#25272b}}
        *{box-sizing:border-box}
        body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 -apple-system,"Segoe UI","PingFang SC","Microsoft YaHei",sans-serif}
        .wrap{max-width:960px;margin:0 auto;padding:16px}
        header{display:flex;align-items:center;gap:12px;flex-wrap:wrap;margin-bottom:14px}
        header h1{font-size:20px;margin:0 8px 0 0}
        .pill{display:inline-flex;align-items:center;gap:6px;padding:3px 10px;border-radius:999px;background:var(--card);border:1px solid var(--line);font-size:13px;color:var(--muted)}
        .dot{width:8px;height:8px;border-radius:50%;background:var(--muted)}
        .dot.ok{background:var(--ok)}.dot.warn{background:var(--warn)}.dot.bad{background:var(--bad)}
        .card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:16px;margin-bottom:14px}
        .now{display:flex;gap:16px;align-items:center}
        .cover{width:96px;height:96px;border-radius:10px;background:var(--line) center/cover;flex:none}
        .now .info{flex:1;min-width:0}
        .title{font-size:18px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .sub{color:var(--muted);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .bar{height:6px;border-radius:3px;background:var(--line);margin:10px 0 4px;cursor:pointer;position:relative}
        .bar i{position:absolute;left:0;top:0;bottom:0;border-radius:3px;background:var(--accent)}
        .times{display:flex;justify-content:space-between;color:var(--muted);font-size:12px;font-variant-numeric:tabular-nums}
        .controls{display:flex;gap:8px;align-items:center;margin-top:10px;flex-wrap:wrap}
        button{font:inherit;border:1px solid var(--line);background:var(--card);color:var(--fg);border-radius:8px;padding:6px 14px;cursor:pointer}
        button:hover{background:var(--hover)}
        button.primary{background:var(--accent);border-color:var(--accent);color:#fff}
        button.primary:hover{filter:brightness(1.08)}
        button.small{padding:2px 9px;font-size:12px}
        button:disabled{opacity:.5;cursor:default}
        input[type=text],input[type=password],input[type=number],select{font:inherit;color:var(--fg);background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:7px 10px;width:100%}
        input[type=range]{accent-color:var(--accent)}
        label.check{display:flex;gap:8px;align-items:center;margin:6px 0}
        .vol{display:flex;align-items:center;gap:8px;margin-left:auto;color:var(--muted)}
        .warn-text{color:var(--warn);font-size:13px;margin-top:6px}
        nav{display:flex;gap:4px;margin-bottom:10px;border-bottom:1px solid var(--line);overflow-x:auto}
        nav a{padding:8px 14px;cursor:pointer;color:var(--muted);border-bottom:2px solid transparent;white-space:nowrap;user-select:none}
        nav a.on{color:var(--fg);border-color:var(--accent);font-weight:600}
        .tab{display:none}.tab.on{display:block}
        .row{display:flex;align-items:center;gap:10px;padding:8px 6px;border-bottom:1px solid var(--line)}
        .row:last-child{border-bottom:none}
        .row:hover{background:var(--hover)}
        .row .no{width:28px;text-align:right;color:var(--muted);font-variant-numeric:tabular-nums}
        .row .thumb{width:40px;height:40px;border-radius:6px;background:var(--line) center/cover;flex:none}
        .row .main{flex:1;min-width:0}
        .row .name{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .row .meta{color:var(--muted);font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .row .ops{display:flex;gap:4px;flex:none}
        .tag{font-size:11px;padding:0 5px;border-radius:4px;background:var(--accent-soft);color:var(--accent);margin-left:6px}
        .empty{color:var(--muted);padding:20px;text-align:center}
        .line{display:flex;gap:8px;margin-bottom:10px}
        .line>input{flex:1}
        .grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:12px}
        .field{margin-bottom:10px}.field>span{display:block;color:var(--muted);font-size:12px;margin-bottom:4px}
        h3{margin:4px 0 12px;font-size:15px}
        .events div{padding:3px 0;border-bottom:1px dashed var(--line);font-size:13px}
        .events b{font-weight:normal;color:var(--muted);font-variant-numeric:tabular-nums;margin-right:8px}
        #toast{position:fixed;left:50%;bottom:24px;transform:translateX(-50%);background:#222;color:#fff;padding:8px 16px;border-radius:8px;opacity:0;transition:opacity .2s;pointer-events:none;max-width:90vw}
        #toast.show{opacity:.95}#toast.err{background:var(--bad)}
        .modal{position:fixed;inset:0;background:rgba(0,0,0,.45);display:none;align-items:center;justify-content:center}
        .modal.show{display:flex}
        .modal .card{width:320px;text-align:center}
        .modal img{width:240px;height:240px;background:#fff;border-radius:8px}
        """;

    public static string Main => """
        <!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <title>点歌机 · 控制台</title><style>
        """ + Css + """
        </style></head><body><div class="wrap">
        <header>
          <h1>🎵 点歌机</h1>
          <span class="pill"><span class="dot" id="botDot"></span><span id="botText">钉钉</span></span>
          <span class="pill"><span class="dot" id="ncmDot"></span><span id="ncmText">网易云</span></span>
        </header>

        <div class="card">
          <div class="now">
            <div class="cover" id="cover"></div>
            <div class="info">
              <div class="title" id="title">没有在播放</div>
              <div class="sub" id="sub">在钉钉群里 @机器人 点歌，或者在下面「点歌」里搜</div>
              <div class="bar" id="bar" title="点击跳转"><i id="barFill" style="width:0"></i></div>
              <div class="times"><span id="pos">0:00</span><span id="dur">0:00</span></div>
            </div>
          </div>
          <div class="controls">
            <button class="primary" id="toggleBtn" onclick="act({action:'toggle'})">暂停</button>
            <button onclick="act({action:'next'})">切歌 ⏭</button>
            <div class="vol">🔊 <input type="range" min="0" max="100" id="vol"> <span id="volText"></span></div>
          </div>
          <div class="warn-text" id="playerError"></div>
        </div>

        <nav>
          <a data-tab="queue" class="on">播放列表 <span id="qCount"></span></a>
          <a data-tab="search">点歌</a>
          <a data-tab="lists">歌单</a>
          <a data-tab="events">动态</a>
          <a data-tab="settings">设置</a>
        </nav>

        <div class="card tab on" id="tab-queue">
          <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:6px">
            <span class="sub" id="idleInfo"></span>
            <button class="small" onclick="if(confirm('清空播放列表？'))act({action:'clear'})">清空</button>
          </div>
          <div id="queue"></div>
          <h3 style="margin-top:18px">最近播放</h3>
          <div id="history"></div>
        </div>

        <div class="card tab" id="tab-search">
          <form class="line" onsubmit="search();return false">
            <input type="text" id="q" placeholder="歌名、歌手，或粘贴网易云分享链接">
            <button class="primary">搜索</button>
          </form>
          <div id="results"><div class="empty">搜点什么吧</div></div>
        </div>

        <div class="card tab" id="tab-lists">
          <h3>歌单链接 / ID</h3>
          <div class="line"><input type="text" id="plInput" placeholder="粘贴网易云歌单分享链接或歌单 ID"></div>
          <div class="controls" style="margin:0 0 16px">
            <button onclick="act({action:'import',input:val('plInput'),shuffle:$('#shuffle').checked})">导入到播放列表</button>
            <button onclick="act({action:'idle',input:val('plInput')})">设为空闲歌单</button>
            <button onclick="act({action:'idleOff'})">关闭空闲歌单</button>
            <label class="check" style="margin:0"><input type="checkbox" id="shuffle" checked> 导入时打乱顺序</label>
          </div>
          <h3>我的歌单 <button class="small" onclick="loadPlaylists()">刷新</button></h3>
          <div id="playlists"><div class="empty">登录网易云后显示</div></div>
        </div>

        <div class="card tab" id="tab-events"><div class="events" id="events"></div></div>

        <div class="tab" id="tab-settings">
          <div class="grid">
            <div class="card">
              <h3>网易云音乐</h3>
              <div class="sub" id="acctLine" style="margin-bottom:10px"></div>
              <div class="controls" style="margin:0 0 14px">
                <button class="primary" onclick="qrLogin()">扫码登录</button>
                <button onclick="if(confirm('退出网易云登录？'))act({action:'logout'})">退出登录</button>
              </div>
              <div class="field"><span>音质</span><select id="quality" onchange="act({action:'quality',q:this.value})"></select></div>
              <div class="field"><span>输出设备（插着耳机线时，系统默认就是耳机孔）</span><select id="device" onchange="act({action:'device',name:this.value})"></select></div>
            </div>
            <div class="card">
              <h3>钉钉机器人</h3>
              <div class="field"><span>Client ID</span><input type="text" id="s_clientId"></div>
              <div class="field"><span>Client Secret</span><input type="password" id="s_clientSecret" autocomplete="new-password"></div>
              <div class="field"><span>播放面板卡片模板 ID</span><input type="text" id="s_cardPlayerTemplateId"></div>
              <div class="field"><span>搜索结果卡片模板 ID</span><input type="text" id="s_cardSearchTemplateId"></div>
              <div class="field"><span>吊顶卡片模板 ID</span><input type="text" id="s_cardTopTemplateId"></div>
            </div>
            <div class="card">
              <h3>点歌规则</h3>
              <div class="field"><span>管理员（钉钉昵称，逗号分隔；留空 = 所有人）</span><input type="text" id="s_admins"></div>
              <div class="field"><span>每人最多排几首（0 = 不限）</span><input type="number" min="0" id="s_maxSongsPerUser"></div>
              <label class="check"><input type="checkbox" id="s_skipTrial"> 跳过只能试听 30 秒的歌</label>
              <label class="check"><input type="checkbox" id="s_idleInterrupt"> 正在放空闲歌单时，有人点歌立即切过去</label>
              <div class="controls">
                <button class="primary" onclick="saveSettings()">保存设置</button>
                <button onclick="act({action:'reconnect'})">重连钉钉</button>
              </div>
            </div>
          </div>
        </div>
        </div>

        <div class="modal" id="qrModal"><div class="card">
          <h3>网易云扫码登录</h3>
          <img id="qrImg" alt="">
          <div class="sub" id="qrText" style="margin:10px 0;white-space:normal">正在获取二维码…</div>
          <button onclick="closeQr()">关闭</button>
        </div></div>
        <div id="toast"></div>

        <script>
        const $ = s => document.querySelector(s);
        const val = id => document.getElementById(id).value.trim();
        const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
        const fmt = s => { s = Math.max(0, Math.floor(s || 0)); return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0'); };
        let st = null, lastAt = 0, keys = {}, settingsLoaded = false, volDrag = false, qrKey = null, qrTimer = null;

        async function api(path, body) {
          const opt = body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) };
          const r = await fetch(path, opt);
          if (r.status === 401) { location.reload(); throw new Error('需要重新输入密钥'); }
          const j = await r.json().catch(() => ({ error: 'HTTP ' + r.status }));
          if (!r.ok) throw new Error(j.error || ('HTTP ' + r.status));
          return j;
        }
        function toast(msg, err) {
          if (!msg) return;
          const t = $('#toast'); t.textContent = msg; t.className = 'show' + (err ? ' err' : '');
          clearTimeout(t._h); t._h = setTimeout(() => t.className = '', 2600);
        }
        async function act(body) {
          try { const j = await api('/api/do', body); toast(j.msg); }
          catch (e) { toast(e.message, true); }
          refresh();
        }

        // ---- 状态 ----
        async function refresh() {
          try { st = await api('/api/state'); lastAt = Date.now(); render(); }
          catch (e) { $('#botText').textContent = '控制台连不上点歌机'; $('#botDot').className = 'dot bad'; }
        }
        function once(key, value, fn) { if (keys[key] !== value) { keys[key] = value; fn(); } }

        function render() {
          const b = st.bot.status || '';
          $('#botDot').className = 'dot ' + (b === '已连接' ? 'ok' : b.includes('失败') || b.includes('未配置') ? 'bad' : 'warn');
          $('#botText').textContent = '钉钉：' + b;
          const a = st.account;
          $('#ncmDot').className = 'dot ' + (a ? (a.vip ? 'ok' : 'warn') : st.loggedIn ? 'warn' : 'bad');
          $('#ncmText').textContent = a ? '网易云：' + a.nickname + (a.vip ? ' · VIP' : ' · 非VIP') : st.loggedIn ? '网易云：已登录' : '网易云：未登录';
          $('#acctLine').textContent = a ? `当前账号：${a.nickname}（${a.vip ? 'VIP，可以放 VIP 歌曲' : '非 VIP，VIP 歌曲只能试听'}）` : '未登录：只能放免费歌曲。点「扫码登录」，用网易云音乐 App 扫码。';

          const c = st.current;
          $('#title').textContent = c ? c.name : '没有在播放';
          $('#sub').textContent = c ? `${c.artists}${c.album ? ' · ' + c.album : ''} · ${c.requester || ''} 点播` : '在钉钉群里 @机器人 点歌，或者在下面「点歌」里搜';
          $('#cover').style.backgroundImage = c && c.cover ? `url("${c.cover}")` : '';
          $('#toggleBtn').textContent = st.loading ? '加载中…' : st.paused ? '继续 ▶' : '暂停 ⏸';
          $('#toggleBtn').disabled = !c;
          $('#playerError').textContent = st.playerError ? '⚠ ' + st.playerError : '';
          if (!volDrag) { $('#vol').value = st.volume; $('#volText').textContent = st.volume; }
          tick();

          $('#qCount').textContent = st.queue.length ? `(${st.queue.length})` : '';
          $('#idleInfo').textContent = st.idle.id ? `空闲时随机播放「${st.idle.name}」（${st.idle.count} 首）` : '没有设置空闲歌单';
          once('queue', st.queue.map(s => s.uid).join(), () => {
            $('#queue').innerHTML = st.queue.length ? st.queue.map((s, i) => songRow(s, i + 1, `
              <button class="small" title="置顶" onclick="act({action:'move',uid:'${s.uid}',to:0})" ${i === 0 ? 'disabled' : ''}>置顶</button>
              <button class="small" title="上移" onclick="act({action:'move',uid:'${s.uid}',to:${i - 1}})" ${i === 0 ? 'disabled' : ''}>↑</button>
              <button class="small" title="下移" onclick="act({action:'move',uid:'${s.uid}',to:${i + 1}})" ${i === st.queue.length - 1 ? 'disabled' : ''}>↓</button>
              <button class="small" title="删除" onclick="act({action:'remove',uid:'${s.uid}'})">✕</button>`)).join('')
              : '<div class="empty">列表是空的，快去点歌吧</div>';
          });
          once('history', st.history.map(s => s.uid).join(), () => {
            $('#history').innerHTML = st.history.length ? st.history.map(s => songRow(s, '', `
              <button class="small" onclick="act({action:'add',id:${s.id}})">再点一次</button>`)).join('') : '<div class="empty">还没有</div>';
          });
          once('events', st.events.map(e => e.t + e.text).join('|'), () => {
            $('#events').innerHTML = st.events.map(e => `<div><b>${esc(e.t)}</b>${esc(e.text)}</div>`).join('') || '<div class="empty">还没有动态</div>';
          });
          once('quality', st.quality + st.qualities.length, () => {
            $('#quality').innerHTML = st.qualities.map(q => `<option value="${q.key}">${esc(q.name)}</option>`).join('');
            $('#quality').value = st.quality;
          });
          once('devices', (st.device || '') + '|' + st.devices.join('|'), () => {
            const list = [''].concat(st.devices);
            if (st.device && !list.includes(st.device)) list.push(st.device);
            $('#device').innerHTML = list.map(d => `<option value="${esc(d)}">${esc(d || '系统默认')}</option>`).join('');
            $('#device').value = st.device || '';
          });
          if (!settingsLoaded) { settingsLoaded = true; fillSettings(); }
        }

        function songRow(s, no, ops) {
          return `<div class="row"><span class="no">${no}</span>
            <div class="thumb" style="${s.cover ? `background-image:url('${esc(s.cover)}')` : ''}"></div>
            <div class="main"><div class="name">${esc(s.name)}${s.vip ? '<span class="tag">VIP</span>' : ''}</div>
            <div class="meta">${esc(s.artists)}${s.album ? ' · ' + esc(s.album) : ''}${s.requester ? ' · ' + esc(s.requester) : ''} · ${fmt(s.duration)}</div></div>
            <div class="ops">${ops}</div></div>`;
        }

        // 两次轮询之间进度条自己往前走
        function tick() {
          if (!st) return;
          const c = st.current;
          let pos = st.position;
          if (c && !st.paused && !st.loading) pos += (Date.now() - lastAt) / 1000;
          const dur = c ? c.duration : 0;
          pos = Math.min(pos, dur);
          $('#pos').textContent = fmt(pos); $('#dur').textContent = fmt(dur);
          $('#barFill').style.width = dur ? (pos / dur * 100) + '%' : '0';
        }
        $('#bar').onclick = e => {
          if (!st || !st.current) return;
          const r = e.currentTarget.getBoundingClientRect();
          act({ action: 'seek', sec: (e.clientX - r.left) / r.width * st.current.duration });
        };
        $('#vol').oninput = e => { volDrag = true; $('#volText').textContent = e.target.value; };
        $('#vol').onchange = e => { volDrag = false; act({ action: 'volume', v: +e.target.value }); };

        // ---- 标签页 ----
        document.querySelectorAll('nav a').forEach(a => a.onclick = () => {
          document.querySelectorAll('nav a').forEach(x => x.classList.toggle('on', x === a));
          document.querySelectorAll('.tab').forEach(t => t.classList.toggle('on', t.id === 'tab-' + a.dataset.tab));
          if (a.dataset.tab === 'lists' && !keys.playlistsLoaded) loadPlaylists();
          if (a.dataset.tab === 'search') $('#q').focus();
        });

        // ---- 点歌 ----
        async function search() {
          const q = val('q'); if (!q) return;
          $('#results').innerHTML = '<div class="empty">搜索中…</div>';
          try {
            const j = await api('/api/search?q=' + encodeURIComponent(q));
            $('#results').innerHTML = j.songs.length ? j.songs.map((s, i) => songRow(s, i + 1, `
              <button class="small primary" onclick="act({action:'add',id:${s.id}})">点歌</button>
              <button class="small" onclick="act({action:'add',id:${s.id},top:true})">插队</button>`)).join('') : '<div class="empty">没搜到</div>';
          } catch (e) { $('#results').innerHTML = `<div class="empty">${esc(e.message)}</div>`; }
        }

        async function loadPlaylists() {
          keys.playlistsLoaded = true;
          $('#playlists').innerHTML = '<div class="empty">加载中…</div>';
          try {
            const j = await api('/api/playlists');
            $('#playlists').innerHTML = j.playlists.length ? j.playlists.map(p => `<div class="row">
              <div class="thumb" style="${p.cover ? `background-image:url('${esc(p.cover)}')` : ''}"></div>
              <div class="main"><div class="name">${esc(p.name)}</div><div class="meta">${p.count} 首</div></div>
              <div class="ops"><button class="small" onclick="act({action:'import',id:${p.id},shuffle:$('#shuffle').checked})">导入</button>
              <button class="small" onclick="act({action:'idle',id:${p.id}})">设为空闲歌单</button></div></div>`).join('') : '<div class="empty">登录网易云后显示</div>';
          } catch (e) { $('#playlists').innerHTML = `<div class="empty">${esc(e.message)}</div>`; }
        }

        // ---- 设置 ----
        const fields = ['clientId', 'cardPlayerTemplateId', 'cardSearchTemplateId', 'cardTopTemplateId', 'admins', 'maxSongsPerUser'];
        function fillSettings() {
          const s = st.settings;
          fields.forEach(f => document.getElementById('s_' + f).value = s[f] ?? '');
          $('#s_clientSecret').value = '';
          $('#s_clientSecret').placeholder = s.hasSecret ? '已保存，留空表示不修改' : '';
          $('#s_skipTrial').checked = s.skipTrial;
          $('#s_idleInterrupt').checked = s.idleInterrupt;
        }
        async function saveSettings() {
          const body = {};
          fields.forEach(f => body[f] = val('s_' + f));
          body.maxSongsPerUser = +body.maxSongsPerUser || 0;
          body.clientSecret = val('s_clientSecret');
          body.skipTrial = $('#s_skipTrial').checked;
          body.idleInterrupt = $('#s_idleInterrupt').checked;
          try { const j = await api('/api/settings', body); toast(j.msg); settingsLoaded = false; }
          catch (e) { toast(e.message, true); }
          refresh();
        }

        // ---- 扫码登录 ----
        async function qrLogin() {
          $('#qrModal').classList.add('show'); $('#qrImg').src = ''; $('#qrText').textContent = '正在获取二维码…';
          try {
            const j = await api('/api/qr', {}); qrKey = j.key; $('#qrImg').src = j.img;
            $('#qrText').textContent = '用网易云音乐 App「扫一扫」扫码';
            clearInterval(qrTimer);
            qrTimer = setInterval(async () => {
              let r; try { r = await api('/api/qr?key=' + encodeURIComponent(qrKey)); } catch { return; }
              if (r.code === 802) $('#qrText').textContent = '已扫码，请在手机上点「确认登录」';
              if (r.code === 800) { $('#qrText').textContent = '二维码已过期，关掉重新打开'; clearInterval(qrTimer); }
              if (r.code === 803) { closeQr(); toast('登录成功'); refresh(); keys.playlistsLoaded = false; }
            }, 2000);
          } catch (e) { $('#qrText').textContent = '获取二维码失败：' + e.message; }
        }
        function closeQr() { clearInterval(qrTimer); $('#qrModal').classList.remove('show'); }

        refresh();
        setInterval(refresh, 1500);
        setInterval(tick, 250);
        </script></body></html>
        """;

    public static string Login(string? error) => """
        <!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <title>点歌机 · 控制台</title><style>
        """ + Css + """
        </style></head><body><div class="wrap" style="max-width:380px;margin-top:12vh">
        <div class="card"><h3>🎵 点歌机控制台</h3>
        <p class="sub" style="white-space:normal">需要访问密钥。管理员私聊钉钉机器人发「控制台」可以拿到带密钥的链接，或者在手机上的点歌机里查看。</p>
        <form class="line" onsubmit="location='/?k='+encodeURIComponent(document.getElementById('k').value.trim());return false">
        <input type="text" id="k" placeholder="访问密钥" autofocus><button class="primary">进入</button></form>
        """ + (error == null ? "" : $"<div class=\"warn-text\">{System.Net.WebUtility.HtmlEncode(error)}</div>") + """
        </div></div></body></html>
        """;
}
