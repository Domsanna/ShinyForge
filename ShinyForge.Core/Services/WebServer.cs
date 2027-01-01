using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Small built-in web server (no admin rights needed):
///  - Stream overlay for Streamlabs/OBS: http://localhost:PORT/overlay  (Browser Source)  + text files in Data\Overlay
///  - Phone remote on your home network: http://PC-IP:PORT/remote?pin=XXXX  - hunt status, a live Switch screenshot,
///    Start / Pause / Resume / Stop. Protected by a PIN; only reachable from your own network.
/// </summary>
public static class WebServer
{
    private static TcpListener? _listener;
    private static CancellationTokenSource? _cts;
    public static bool Running => _listener != null;
    public static string OverlayDir => Path.Combine(AppPaths.DataDir, "Overlay");
    public static bool ShinyCharm { get; set; }
    private static HuntStatsResult? _stats;
    private static DateTime _statsAt;

    /// <summary>Remote actions the open game page/hunt registers ("start", "pause", "resume", "stop" + a status line).</summary>
    public static Func<string, string>? RemoteAction { get; set; }
    public static Func<string>? RemoteStatus { get; set; }

    /// <summary>A hunt ended: its remote actions go - unless another hunt has taken the remote since (several hunts run at once).</summary>
    public static void ReleaseRemote(Func<string, string> action)
    {
        if (RemoteAction != action) return;
        RemoteAction = null;
        RemoteStatus = null;
    }

    /// <summary>A running SOS chain (the SOS hunt window sets it): its numbers for the overlay and the phone remote, or null.</summary>
    public static Func<SosLiveInfo?>? SosLive { get; set; }

    public static string Pin
    {
        get
        {
            var s = AppSettings.Current;
            if (string.IsNullOrWhiteSpace(s.RemotePin))
            {
                s.RemotePin = Random.Shared.Next(100000, 999999).ToString();
                s.Save();
            }
            return s.RemotePin;
        }
    }

    public static IEnumerable<string> LanAddresses() =>
        Dns.GetHostAddresses(Dns.GetHostName()).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString());

    public static string OverlayUrl => $"http://localhost:{AppSettings.Current.WebPort}/overlay";
    /// <summary>The achievement pop-ups for a Streamlabs / OBS Browser source.</summary>
    public static string AchievementsUrl => $"http://localhost:{AppSettings.Current.WebPort}/achievements";
    public static string RemoteUrl => $"http://{LanAddresses().FirstOrDefault() ?? "localhost"}:{AppSettings.Current.WebPort}/remote?pin={Uri.EscapeDataString(Pin)}";

    /// <summary>Starts/stops the server to match the settings (call after changing them).</summary>
    public static void Apply()
    {
        Stop();
        var s = AppSettings.Current;
        if (!s.OverlayEnabled && !s.RemoteEnabled) return;
        try
        {
            _listener = new TcpListener(s.RemoteEnabled ? IPAddress.Any : IPAddress.Loopback, s.WebPort);
            _listener.Start();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => AcceptLoop(token));
            _ = Task.Run(() => OverlayFilesLoop(token));
            AppPaths.Log($"Web server on port {s.WebPort} (overlay={s.OverlayEnabled}, remote={s.RemoteEnabled})");
        }
        catch (Exception e)
        {
            _listener = null;
            HealthMonitor.Report("Overlay / remote", HealthState.Error, $"Couldn't start the web server on port {s.WebPort}: {e.Message}");
        }
    }

    public static void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    private static HuntStatsResult? Stats()
    {
        if (_stats != null && (DateTime.Now - _statsAt).TotalSeconds < 3) return _stats;
        var src = HuntStats.Active();
        _stats = src == null ? null : HuntStats.Compute(src, ShinyCharm);
        _statsAt = DateTime.Now;
        return _stats;
    }

    /// <summary>Text files for Streamlabs "Text (GDI+) → Read from file" sources, refreshed every 5 s.</summary>
    private static async Task OverlayFilesLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (AppSettings.Current.OverlayEnabled && Stats() is { } st)
                {
                    Directory.CreateDirectory(OverlayDir);
                    foreach (var (k, v) in HuntStats.OverlayTexts(st))
                        await File.WriteAllTextAsync(Path.Combine(OverlayDir, k + ".txt"), v, token);
                }
                // the SOS chain's own text files (empty while no chain runs)
                if (AppSettings.Current.OverlayEnabled)
                {
                    Directory.CreateDirectory(OverlayDir);
                    var sos = SosLive?.Invoke();
                    foreach (var (k, v) in new Dictionary<string, string>
                             {
                                 ["sos_chain"] = sos == null ? "" : $"Chain {sos.Chain:N0}",
                                 ["sos_odds"] = sos?.Odds ?? "",
                                 ["sos_target"] = sos?.Target ?? "",
                                 ["sos_last"] = sos?.Last ?? "",
                             })
                        await File.WriteAllTextAsync(Path.Combine(OverlayDir, k + ".txt"), v, token);
                }
            }
            catch { }
            try { await Task.Delay(5000, token); } catch { }
        }
    }

    private static async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(token); }
            catch (SocketException) when (!token.IsCancellationRequested) { await Task.Delay(200, CancellationToken.None); continue; } // one connection failed: the next may not
            catch { break; }
            _ = Task.Run(() => Handle(client), CancellationToken.None); // a request in progress finishes on its own (5 s timeout)
        }
    }

    private static async Task Handle(TcpClient client)
    {
        using var connection = client;
        try
        {
            using var limit = new CancellationTokenSource(5000); // phones open spare connections and send nothing on them
            var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(limit.Token) ?? "";
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(limit.Token))) { } // headers
            var parts = requestLine.Split(' ');
            if (parts.Length < 2) return;
            var url = new Uri("http://x" + parts[1]);
            var q = System.Web.HttpUtility.ParseQueryString(url.Query);
            var path = url.AbsolutePath.TrimEnd('/');
            var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            var isLocal = remote != null && IPAddress.IsLoopback(remote);
            var s = AppSettings.Current;
            bool PinOk() => q["pin"] == Pin;

            switch (path)
            {
                case "/overlay" when s.OverlayEnabled:
                    await Send(stream, "text/html", OverlayHtml); break;
                case "/achievements" when s.OverlayEnabled:
                    await Send(stream, "text/html", AchievementsHtml); break;
                case "/api/achievements" when isLocal:
                    var after = long.TryParse(q["after"], out var a) ? a : -1;
                    var last = Achievements.AchievementTracker.LastSeq;
                    var toasts = after < 0 ? new List<Achievements.Toast>() : Achievements.AchievementTracker.ToastsAfter(after);
                    await Send(stream, "application/json", JsonSerializer.Serialize(new
                    {
                        last,
                        toasts = toasts.Select(t => new
                        {
                            seq = t.Seq, name = t.Name, description = t.Description, tier = t.Tier.ToString(), game = t.Game, icon = t.IconUrl,
                            retro = t.Retro, points = t.Points, summary = t.Summary,
                        }),
                    })); break;
                case "/api/stats":
                    if (!isLocal && !(s.RemoteEnabled && PinOk())) { await Send(stream, "text/plain", "forbidden", 403); break; }
                    await Send(stream, "application/json", StatsJson()); break;
                case var p when p.StartsWith("/sprite/"):
                    var file = Path.Combine(AppPaths.AssetsDir, "Dex", Path.GetFileName(p[8..]));
                    if (File.Exists(file)) await Send(stream, "image/png", await File.ReadAllBytesAsync(file));
                    else await Send(stream, "text/plain", "not found", 404);
                    break;
                case "/remote" when s.RemoteEnabled:
                    if (!PinOk()) { await Send(stream, "text/html", "<h2>ShinyForge remote</h2><p>Wrong or missing PIN.</p>", 403); break; }
                    await Send(stream, "text/html", RemoteHtml.Replace("__PIN__", System.Web.HttpUtility.JavaScriptStringEncode(Pin))); break;
                case "/api/screen" when s.RemoteEnabled && PinOk():
                    var jpg = await Task.Run(SwitchScreenshot);
                    if (jpg != null) await Send(stream, "image/jpeg", jpg);
                    else await Send(stream, "text/plain", "no screenshot (Switch not reachable)", 503);
                    break;
                case "/api/running" when s.RemoteEnabled && PinOk():
                    await Send(stream, "application/json", RunningJson()); break;
                case "/api/stoppart" when s.RemoteEnabled && PinOk():
                {
                    // the part is named, not numbered: the list may have changed since the phone showed it
                    var name = q["name"] ?? "";
                    var part = RunningParts.Find().FirstOrDefault(p => p.Name == name);
                    string answer;
                    if (part == null) answer = "That isn't running any more.";
                    else
                    {
                        _ = Task.Run(() => { try { part.Stop(); } catch (Exception e) { AppPaths.Log($"Remote stop of {name}: {e.Message}"); } });
                        answer = "Stopping " + part.Name + ".";
                    }
                    AppPaths.Log($"Remote stop '{name}' from {remote}: {answer}");
                    await Send(stream, "application/json", JsonSerializer.Serialize(new { result = answer })); break;
                }
                case "/api/action" when s.RemoteEnabled && PinOk():
                    var what = q["do"] ?? "";
                    var result = RemoteAction?.Invoke(what) ?? HuntService.RemoteAction(what);
                    AppPaths.Log($"Remote action '{what}' from {remote}: {result}");
                    await Send(stream, "application/json", JsonSerializer.Serialize(new { result })); break;
                default:
                    await Send(stream, "text/plain", "ShinyForge", 404); break;
            }
        }
        catch { /* client went away */ }
    }

    private static string StatsJson()
    {
        var st = Stats();
        var status = RemoteStatus?.Invoke() ?? HuntService.StatusLine();
        var sos = SosLive?.Invoke();
        if (sos != null)
            return JsonSerializer.Serialize(new
            {
                source = sos.Game + " - SOS chain", status, sos = new { sos.Chain, sos.Odds, sos.Ivs, sos.Hidden, sos.Helpers, sos.PerHour, sos.Target, sos.Last, sos.Running },
                counter = sos.Chain, sprite = sos.LastSpecies > 0 ? $"/sprite/{sos.LastSpecies}.png" : "",
            });
        if (st == null) return JsonSerializer.Serialize(new { source = "", status });
        var sprite = st.Last == null ? "" : SpriteFor(st.Last.Species);
        return JsonSerializer.Serialize(new
        {
            source = st.Source, status, counter = st.Phase, total = st.Total, shinies = st.ShiniesFound,
            odds = $"1/{Math.Round(1 / st.Odds)}", chance = Math.Round(st.ChanceByNow * 100, 1), rate = Math.Round(st.PerHour),
            milestone = st.Milestone, eta90 = st.Eta90 is { } e ? $"{(int)e.TotalHours}h {e.Minutes:00}m" : "",
            last = st.Last == null ? null : new { st.Last.Species, st.Last.Nature, iv = st.Last.IvTotal, ivs = st.Last.Ivs, time = st.Last.Time.ToString("HH:mm:ss"), st.Last.Shiny },
            sprite,
            phaseTime = st.PhaseStart is { } ps ? $"{(int)(DateTime.Now - ps).TotalHours}h {(DateTime.Now - ps).Minutes:00}m" : "",
        });
    }

    /// <summary>Everything running, for the phone remote's list: ShinyForge's own parts (stoppable) and Pokémon Automation runs.</summary>
    private static string RunningJson()
    {
        var parts = RunningParts.Find().Select(p => new { name = p.Name, stop = true }).ToList();
        try
        {
            foreach (var r in PaRuns.Running())
                parts.Add(new { name = "Pokémon Automation: " + r.Name + (r.Game is { } g ? $" (Pokémon {g.Title})" : "") + (r.StatsText.Length > 0 ? " - " + r.StatsText : ""), stop = false });
        }
        catch { }
        return JsonSerializer.Serialize(new { parts });
    }

    private static string SpriteFor(string species)
    {
        var id = Enumerable.Range(1, 1025).FirstOrDefault(i =>
            string.Equals(PKHeX.Core.SpeciesName.GetSpeciesName((ushort)i, 2), species, StringComparison.OrdinalIgnoreCase));
        return id == 0 ? "" : $"/sprite/{id}.png";
    }

    /// <summary>
    /// The Switch's screen for the phone remote: from the capture card when there is one (it never needs sys-botbase, which
    /// with sys-botbase-cpp answers only the hunter while a hunt runs), else straight from sys-botbase.
    /// </summary>
    public static byte[]? SwitchScreenshot()
    {
        if (CaptureCard.GrabSwitch1() is { } card) return card;
        var s = AppSettings.Current;
        try
        {
            // read-only: the hunter's virtual controller stays attached
            using var bot = new SysBotSession(s.SwitchIP, s.SwitchPort, controller: false);
            return bot.Screenshot();
        }
        catch { return null; }
    }

    private static async Task Send(NetworkStream s, string type, string body, int code = 200) => await Send(s, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body), code);

    private static async Task Send(NetworkStream s, string type, byte[] body, int code = 200)
    {
        var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                   "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        await s.WriteAsync(body);
    }

    // ------------------------------------------------------------------ pages
    /// <summary>
    /// Steam-style achievement pop-ups: transparent page, one card at a time sliding in at the bottom right (6 s each), the
    /// tier's medal (Bronze / Silver / Gold / Platinum) or the RetroAchievements badge. Polls ShinyForge every second.
    /// </summary>
    private const string AchievementsHtml = """
<!doctype html><html><head><meta charset="utf-8"><title>ShinyForge achievements</title>
<style>
 html,body{margin:0;background:transparent;overflow:hidden;font-family:'Segoe UI',system-ui,sans-serif}
 #wrap{position:fixed;inset:0;display:flex;align-items:flex-end;justify-content:flex-end;padding:8px;box-sizing:border-box}
 .card{display:flex;align-items:center;gap:16px;width:540px;height:128px;box-sizing:border-box;padding:14px 18px;border-radius:14px;
   background:linear-gradient(135deg,rgba(24,22,38,.96),rgba(40,34,66,.96));border:1px solid rgba(255,255,255,.12);
   box-shadow:0 10px 30px rgba(0,0,0,.55);color:#fff;transform:translateX(120%);opacity:0;transition:transform .55s cubic-bezier(.2,.9,.3,1.2),opacity .4s}
 .card.show{transform:translateX(0);opacity:1}
 .medal{flex:0 0 92px;height:92px;border-radius:50%;display:flex;align-items:center;justify-content:center;font-size:46px;position:relative;
   box-shadow:inset 0 -6px 12px rgba(0,0,0,.35),0 0 18px var(--glow)}
 .medal img{width:92px;height:92px;border-radius:12px}
 .Bronze{background:radial-gradient(circle at 35% 30%,#f3c08a,#b4703a 55%,#6e3c16);--glow:rgba(205,127,50,.6)}
 .Silver{background:radial-gradient(circle at 35% 30%,#ffffff,#b9c2cf 55%,#6f7a89);--glow:rgba(200,210,230,.6)}
 .Gold{background:radial-gradient(circle at 35% 30%,#fff2a8,#f0b72f 55%,#9a6a00);--glow:rgba(255,200,60,.7)}
 .Platinum{background:radial-gradient(circle at 35% 30%,#ffffff,#a8e6ff 45%,#7c5cff 80%);--glow:rgba(150,180,255,.85)}
 .retro{background:none;box-shadow:none}
 .text{min-width:0}
 .top{font-size:13px;letter-spacing:.12em;text-transform:uppercase;color:#cfc8ff;font-weight:600}
 .name{font-size:23px;font-weight:700;margin:2px 0;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
 .desc{font-size:14px;color:#d6d3ea;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}
 .game{font-size:12px;color:#9f99c7;margin-top:3px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
</style></head><body><div id="wrap"></div>
<script>
let last=null, queue=[], busy=false;
const esc=s=>String(s??'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
async function poll(){
  try{
    const r=await fetch('/api/achievements?after='+(last===null?-1:last));const j=await r.json();
    if(last!==null) queue.push(...j.toasts);
    last=j.last; next();
  }catch(e){}
  setTimeout(poll,1000);
}
function next(){
  if(busy||!queue.length) return; busy=true;
  const t=queue.shift(), w=document.getElementById('wrap');
  const medal=t.icon?`<div class="medal retro"><img src="${esc(t.icon)}"></div>`:`<div class="medal ${esc(t.tier)}">${t.summary?'🏆':'★'}</div>`;
  const top=t.summary?'Achievements synced':(t.retro?'RetroAchievements unlocked':'Achievement unlocked · '+esc(t.tier));
  w.innerHTML=`<div class="card">${medal}<div class="text"><div class="top">${top}${t.points?' · '+t.points+' pts':''}</div>
    <div class="name">${esc(t.name)}</div><div class="desc">${esc(t.description)}</div><div class="game">${esc(t.game)}</div></div></div>`;
  const c=w.firstElementChild; requestAnimationFrame(()=>requestAnimationFrame(()=>c.classList.add('show')));
  setTimeout(()=>{c.classList.remove('show');setTimeout(()=>{busy=false;next();},650);},6000);
}
poll();
</script></body></html>
""";

    private const string OverlayHtml = """
<!doctype html><html><head><meta charset="utf-8"><title>ShinyForge overlay</title>
<style>
 body{margin:0;background:transparent;font-family:'Segoe UI',sans-serif;color:#fff}
 .box{display:flex;align-items:center;gap:14px;background:rgba(20,18,34,.78);border:2px solid #7c3aed;border-radius:16px;padding:10px 18px;width:max-content}
 img{width:80px;height:80px;image-rendering:pixelated}
 .n{font-size:44px;font-weight:800;line-height:1}
 .s{font-size:16px;color:#cfc8f5}.g{color:#ffd666}
</style></head><body><div class="box"><img id="sp" src=""><div>
<div class="n" id="c">-</div><div class="s" id="l1"></div><div class="s g" id="l2"></div></div></div>
<script>
async function tick(){try{const r=await fetch('/api/stats');const d=await r.json();
 if(d.sos){document.getElementById('c').textContent='Chain '+d.sos.Chain.toLocaleString();
  document.getElementById('l1').textContent=(d.sos.Last?d.sos.Last+' • ':'')+'odds '+d.sos.Odds;
  document.getElementById('l2').textContent=d.sos.Ivs+' perfect IVs • HA '+d.sos.Hidden+'% • '+d.sos.Running;
  if(d.sprite)document.getElementById('sp').src=d.sprite;return;}
 document.getElementById('c').textContent=(d.counter??0).toLocaleString()+' encounters';
 document.getElementById('l1').textContent=(d.last?d.last.Species+' • ':'')+'odds '+(d.odds||'')+' • '+(d.chance??0)+'% • '+(d.rate??0)+'/h';
 document.getElementById('l2').textContent=(d.shinies?('★ '+d.shinies+'  '):'')+(d.phaseTime||'');
 if(d.sprite)document.getElementById('sp').src=d.sprite;}catch(e){}}
tick();setInterval(tick,2000);
</script></body></html>
""";

    private const string RemoteHtml = """
<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>ShinyForge remote</title><style>
 body{margin:0;padding:16px;background:#0e0d16;color:#f0eefa;font-family:system-ui,'Segoe UI',sans-serif}
 h1{font-size:22px;margin:0 0 4px}.m{color:#a09cbe;font-size:14px}
 .card{background:#1a1828;border:1px solid #3a3658;border-radius:14px;padding:14px;margin:12px 0}
 .big{font-size:34px;font-weight:800}.g{color:#34d399}.y{color:#ffd666}
 button{font-size:17px;padding:12px 0;border:0;border-radius:10px;color:#fff;margin:4px 0;width:48%}
 .go{background:#7c3aed}.pa{background:#3a3658}.st{background:#963c50}
 img{width:100%;border-radius:10px;background:#000;min-height:60px}
</style></head><body>
<h1>✨ ShinyForge</h1><div class="m" id="src"></div>
<div class="card"><div class="big" id="c">-</div><div id="l1" class="m"></div><div id="l2" class="y"></div><div id="st" class="g"></div></div>
<div class="card"><button class="go" onclick="act('start')">Start</button> <button class="pa" onclick="act('pause')">Pause</button>
<button class="pa" onclick="act('resume')">Resume</button> <button class="st" onclick="act('stop')">Stop</button><div id="res" class="m"></div></div>
<div class="card"><b>Running now</b><div id="run" class="m">-</div></div>
<div class="card"><img id="scr" alt="Switch screen"><button class="pa" style="width:100%" onclick="shot()">Refresh screenshot</button></div>
<script>
const pin=encodeURIComponent('__PIN__');
async function tick(){try{const d=await (await fetch('/api/stats?pin='+pin)).json();
 document.getElementById('src').textContent=d.source||'No hunt log yet';
 if(d.sos){document.getElementById('c').textContent='Chain '+d.sos.Chain.toLocaleString();
  document.getElementById('l1').textContent='Looking for: '+d.sos.Target+(d.sos.Last?' • last: '+d.sos.Last:'');
  document.getElementById('l2').textContent='Odds '+d.sos.Odds+' • '+d.sos.Ivs+' perfect IVs • HA '+d.sos.Hidden+'% • '+d.sos.Helpers+' helpers ('+d.sos.PerHour+'/h) • '+d.sos.Running;
  document.getElementById('st').textContent=d.status||'';return;}
 document.getElementById('c').textContent=(d.counter??0).toLocaleString()+' encounters';
 document.getElementById('l1').textContent=d.last?('Last: '+d.last.Species+' '+d.last.Nature+' IVs '+d.last.iv+'/186 at '+d.last.time):'';
 document.getElementById('l2').textContent=(d.chance??0)+'% chance by now • '+(d.rate??0)+'/h • '+(d.milestone||'');
 document.getElementById('st').textContent=d.status||'';}catch(e){}}
async function act(w){if(w=='stop'&&!confirm('Stop the hunt?'))return;
 const r=await (await fetch('/api/action?pin='+pin+'&do='+w)).json();document.getElementById('res').textContent=r.result;tick();}
function shot(){document.getElementById('scr').src='/api/screen?pin='+pin+'&t='+Date.now();}
async function runs(){try{const d=await (await fetch('/api/running?pin='+pin)).json();const el=document.getElementById('run');el.innerHTML='';
 if(!d.parts.length){el.textContent='Nothing is running.';return;}
 for(const p of d.parts){const row=document.createElement('div');row.style.margin='8px 0';const t=document.createElement('div');t.textContent='● '+p.name;row.appendChild(t);
  if(p.stop){const b=document.createElement('button');b.className='st';b.textContent='Stop';b.onclick=async()=>{if(!confirm('Stop '+p.name+'?'))return;
   const r=await (await fetch('/api/stoppart?pin='+pin+'&name='+encodeURIComponent(p.name))).json();document.getElementById('res').textContent=r.result;runs();};row.appendChild(b);}
  el.appendChild(row);}}catch(e){}}
tick();setInterval(tick,4000);shot();runs();setInterval(runs,5000);
</script></body></html>
""";
}

/// <summary>A running SOS chain's numbers for the stream overlay and the phone remote.</summary>
public sealed record SosLiveInfo(string Game, int Chain, string Odds, int Ivs, int Hidden, int Helpers, int PerHour, string Target, string Last, int LastSpecies, string Running);
