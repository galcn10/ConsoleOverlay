using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace ConsoleOverlay
{
    internal enum AwState
    {
        Off,        // la fuente AW Next no está activada
        Searching,  // activada pero sin conexión (AW Next cerrado o puerto distinto)
        Connected
    }

    // Logros de un juego tal como los devuelve Achievement Watcher Next.
    internal sealed class AwGameData
    {
        public string AwId;                 // id del juego en AW Next (el "appID" de los avisos en vivo)
        public string Name;
        public List<AchievementItem> Items;
        public long Version;                // cambia en cada lectura nueva
    }

    // Cliente propio del protocolo local de Achievement Watcher Next 3.x (WebSocket en 127.0.0.1). Solo usa el protocolo
    // público; no contiene código de AW Next. Todo ocurre en segundo plano: nunca bloquea el menú ni Playnite.
    internal sealed class AwNextClient
    {
        public static readonly AwNextClient Instance = new AwNextClient();

        private static readonly ILogger logger = LogManager.GetLogger();

        // ----- mensajes recibidos (los campos de tipo variable se leen como object y se convierten a mano) -----
        public class AwProgressDto
        {
            public double? Current { get; set; }
            public double? Max { get; set; }
        }

        public class AwAchDto
        {
            public object Id { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
            public string Icon { get; set; }
            public string IconLocked { get; set; }
            public bool? Hidden { get; set; }
            public bool? Unlocked { get; set; }
            public double? UnlockedAt { get; set; }
            public object Rarity { get; set; }
            public AwProgressDto Progress { get; set; }
        }

        public class AwGameDto
        {
            public object Id { get; set; }
            public string Name { get; set; }
            public List<AwAchDto> Achievements { get; set; }
        }

        public class AwMessage
        {
            public string Cmd { get; set; }
            public object Id { get; set; }
            public bool? Found { get; set; }
            public AwGameDto Game { get; set; }
            public object AppID { get; set; }
            public string Achievement { get; set; }
            public string NotificationType { get; set; }
            public bool? Test { get; set; }
        }

        private readonly object sync = new object();
        private readonly object sendLock = new object();
        private readonly Dictionary<int, TaskCompletionSource<AwMessage>> pending = new Dictionary<int, TaskCompletionSource<AwMessage>>();
        private readonly Dictionary<string, AwGameData> cache = new Dictionary<string, AwGameData>();
        private readonly Dictionary<string, DateTime> notFound = new Dictionary<string, DateTime>();

        private CancellationTokenSource cts;
        private ClientWebSocket socket;
        private bool enabled;
        private int port = 8082;
        private string login = "";
        private int nextId;
        private long version;
        private string iconDir;
        private string lastLogged = "";

        public AwState State { get; private set; }
        public int Port { get { return port; } }

        // Se avisa (en un hilo de segundo plano) cuando AW Next comunica un desbloqueo o progreso real de un juego.
        public event Action<string, string> LiveUnlock;   // (appID de AW Next, id del logro)

        // Se avisa cuando cambia el estado de la conexión.
        public event Action StateChanged;

        public void Configure(bool wantEnabled, int wantPort, string wantLogin, string dataDir)
        {
            lock (sync)
            {
                if (wantPort < 1 || wantPort > 65535)
                {
                    wantPort = 8082;
                }
                wantLogin = wantLogin ?? "";
                if (!string.IsNullOrEmpty(dataDir))
                {
                    iconDir = Path.Combine(dataDir, "awicons");
                }
                bool changed = wantEnabled != enabled || wantPort != port || wantLogin != login;
                if (!changed && (cts != null || !enabled))
                {
                    return;
                }
                enabled = wantEnabled;
                port = wantPort;
                login = wantLogin;
                if (cts != null)
                {
                    cts.Cancel();
                    cts = null;
                }
                CloseSocket();
                cache.Clear();
                notFound.Clear();
                version++;
                SetState(enabled ? AwState.Searching : AwState.Off);
                if (enabled)
                {
                    cts = new CancellationTokenSource();
                    CancellationToken tok = cts.Token;
                    int p = port;
                    string l = login;
                    logger.Info("AW Next: conexión activada (puerto " + p + (l.Length > 0 ? ", con contraseña" : "") + ").");
                    Task.Run(() => Loop(p, l, tok));
                }
                else
                {
                    logger.Info("AW Next: conexión desactivada.");
                }
            }
        }

        public long Version { get { return Interlocked.Read(ref version); } }

        // Logros ya leídos de AW Next para ese juego de Playnite (null si no hay o AW Next no lo conoce).
        public AwGameData Cached(string playniteGameId)
        {
            lock (sync)
            {
                AwGameData d;
                return playniteGameId != null && cache.TryGetValue(playniteGameId, out d) ? d : null;
            }
        }

        // true si se preguntó hace poco y AW Next dijo que no conoce el juego (evita preguntar en cada apertura del menú).
        public bool RecentlyNotFound(string playniteGameId, int seconds)
        {
            lock (sync)
            {
                DateTime t;
                return playniteGameId != null && notFound.TryGetValue(playniteGameId, out t) && (DateTime.UtcNow - t).TotalSeconds < seconds;
            }
        }

        public string PlayniteIdForAwId(string awId)
        {
            lock (sync)
            {
                foreach (KeyValuePair<string, AwGameData> kv in cache)
                {
                    if (string.Equals(kv.Value.AwId, awId, StringComparison.OrdinalIgnoreCase))
                    {
                        return kv.Key;
                    }
                }
            }
            return null;
        }

        private void SetState(AwState s)
        {
            if (State == s)
            {
                return;
            }
            State = s;
            Action a = StateChanged;
            if (a != null)
            {
                try { a(); } catch { }
            }
        }

        private void CloseSocket()
        {
            ClientWebSocket ws = socket;
            socket = null;
            if (ws != null)
            {
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
            }
            List<TaskCompletionSource<AwMessage>> waiting;
            lock (pending)
            {
                waiting = pending.Values.ToList();
                pending.Clear();
            }
            foreach (TaskCompletionSource<AwMessage> t in waiting)
            {
                t.TrySetResult(null);
            }
        }

        private void LogOnce(string key, string text)
        {
            if (lastLogged != key)
            {
                lastLogged = key;
                logger.Info(text);
            }
        }

        // Conexión en segundo plano con espera creciente entre intentos (5 s → 60 s).
        private void Loop(int p, string l, CancellationToken tok)
        {
            int wait = 5000;
            while (!tok.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    if (!string.IsNullOrEmpty(l))
                    {
                        ws.Options.SetRequestHeader("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(l)));
                    }
                    Uri uri = new Uri("ws://127.0.0.1:" + p + "/?client=console-overlay");
                    using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(tok))
                    {
                        limit.CancelAfter(5000);
                        ws.ConnectAsync(uri, limit.Token).Wait();
                    }
                    if (tok.IsCancellationRequested)
                    {
                        return;
                    }
                    lock (sync)
                    {
                        if (tok.IsCancellationRequested)
                        {
                            return;
                        }
                        socket = ws;
                    }
                    wait = 5000;
                    LogOnce("up", "AW Next: conectado en el puerto " + p + ".");
                    SetState(AwState.Connected);
                    Receive(ws, tok);
                }
                catch (Exception ex)
                {
                    if (!tok.IsCancellationRequested)
                    {
                        Exception inner = ex is AggregateException && ex.InnerException != null ? ex.InnerException : ex;
                        LogOnce("down", "AW Next: no detectado en el puerto " + p + " (" + inner.GetType().Name + "). Se sigue intentando en segundo plano.");
                    }
                }
                finally
                {
                    lock (sync)
                    {
                        if (socket == ws)
                        {
                            socket = null;
                        }
                    }
                    if (ws != null)
                    {
                        try { ws.Abort(); } catch { }
                        try { ws.Dispose(); } catch { }
                    }
                }
                if (tok.IsCancellationRequested)
                {
                    return;
                }
                CloseSocketWaiters();
                if (State == AwState.Connected)
                {
                    LogOnce("down", "AW Next: conexión cerrada. Se vuelve a intentar.");
                }
                SetState(AwState.Searching);
                tok.WaitHandle.WaitOne(wait);
                wait = Math.Min(60000, wait * 2);
            }
        }

        private void CloseSocketWaiters()
        {
            List<TaskCompletionSource<AwMessage>> waiting;
            lock (pending)
            {
                waiting = pending.Values.ToList();
                pending.Clear();
            }
            foreach (TaskCompletionSource<AwMessage> t in waiting)
            {
                t.TrySetResult(null);
            }
        }

        private void Receive(ClientWebSocket ws, CancellationToken tok)
        {
            byte[] buf = new byte[16384];
            while (ws.State == WebSocketState.Open && !tok.IsCancellationRequested)
            {
                MemoryStream ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = ws.ReceiveAsync(new ArraySegment<byte>(buf), tok).Result;
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }
                    ms.Write(buf, 0, r.Count);
                    if (ms.Length > 32 * 1024 * 1024)
                    {
                        return;
                    }
                } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    Handle(Encoding.UTF8.GetString(ms.ToArray()));
                }
            }
        }

        private void Handle(string json)
        {
            try
            {
                AwMessage m = Serialization.FromJson<AwMessage>(json);
                if (m == null)
                {
                    return;
                }
                if (string.Equals(m.Cmd, "bridge-game", StringComparison.OrdinalIgnoreCase) && m.Id != null)
                {
                    int id;
                    if (int.TryParse(Convert.ToString(m.Id, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    {
                        TaskCompletionSource<AwMessage> t;
                        lock (pending)
                        {
                            pending.TryGetValue(id, out t);
                            pending.Remove(id);
                        }
                        if (t != null)
                        {
                            t.TrySetResult(m);
                        }
                    }
                    return;
                }
                if (m.AppID != null && !string.IsNullOrEmpty(m.Achievement) && m.Test != true)
                {
                    string type = m.NotificationType ?? "";
                    if (type == "achievement" || type == "progress")
                    {
                        string app = Convert.ToString(m.AppID, CultureInfo.InvariantCulture);
                        if (Diag.Enabled)
                        {
                            logger.Info("AW Next: aviso en vivo (" + type + ") del juego " + app + ": " + m.Achievement);
                        }
                        Action<string, string> h = LiveUnlock;
                        if (h != null)
                        {
                            h(app, m.Achievement);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (Diag.Enabled)
                {
                    logger.Info("AW Next: mensaje no reconocido (" + ex.GetType().Name + ").");
                }
            }
        }

        private static string Q(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        // Pide a AW Next los logros del juego. Bloquea como mucho ~5 s (más la descarga de iconos): llamar siempre desde un
        // hilo de segundo plano. Devuelve null si no hay conexión, si no responde o si AW Next no conoce el juego.
        public AwGameData Request(string playniteGameId, string exe, string launchOptions, string steamAppId, string name)
        {
            ClientWebSocket ws = socket;
            if (ws == null || ws.State != WebSocketState.Open)
            {
                return null;
            }
            int id = Interlocked.Increment(ref nextId);
            TaskCompletionSource<AwMessage> tcs = new TaskCompletionSource<AwMessage>();
            lock (pending)
            {
                pending[id] = tcs;
            }
            DateTime t0 = DateTime.UtcNow;
            try
            {
                string json = "{\"cmd\":\"bridge-game\",\"id\":" + id +
                              ",\"exe\":" + Q(exe) + ",\"launchOptions\":" + Q(launchOptions) +
                              ",\"steamAppId\":" + Q(steamAppId) + ",\"name\":" + Q(name) + "}";
                if (Diag.Enabled)
                {
                    logger.Info("AW Next: petición " + id + " para \"" + name + "\" (exe " + (string.IsNullOrEmpty(exe) ? "-" : exe) +
                                ", steam " + (string.IsNullOrEmpty(steamAppId) ? "-" : steamAppId) + ").");
                }
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                lock (sendLock)
                {
                    if (!ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait(5000))
                    {
                        throw new TimeoutException();
                    }
                }
                if (!tcs.Task.Wait(5000))
                {
                    lock (pending) { pending.Remove(id); }
                    if (Diag.Enabled)
                    {
                        logger.Info("AW Next: sin respuesta en 5 s para \"" + name + "\".");
                    }
                    return null;
                }
                AwMessage msg = tcs.Task.Result;
                if (msg == null)
                {
                    return null;
                }
                if (msg.Found != true || msg.Game == null || msg.Game.Achievements == null)
                {
                    lock (sync)
                    {
                        cache.Remove(playniteGameId);
                        notFound[playniteGameId] = DateTime.UtcNow;
                    }
                    if (Diag.Enabled)
                    {
                        logger.Info("AW Next: found=false para \"" + name + "\" (" + (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms).");
                    }
                    return null;
                }

                AwGameData data = new AwGameData
                {
                    AwId = Convert.ToString(msg.Game.Id, CultureInfo.InvariantCulture),
                    Name = msg.Game.Name,
                    Items = new List<AchievementItem>()
                };
                List<Task> downloads = new List<Task>();
                Dictionary<AchievementItem, string> iconUrls = new Dictionary<AchievementItem, string>();
                foreach (AwAchDto a in msg.Game.Achievements)
                {
                    bool unlocked = a.Unlocked == true;
                    AchievementItem it = new AchievementItem
                    {
                        Api = Convert.ToString(a.Id, CultureInfo.InvariantCulture),
                        Name = a.Name ?? "",
                        Description = a.Description ?? "",
                        Unlocked = unlocked,
                        Hidden = a.Hidden == true,
                        UnlockTime = unlocked ? FromUnix(a.UnlockedAt) : null,
                        Percent = ParseRarity(a.Rarity)
                    };
                    if (a.Progress != null && a.Progress.Max.HasValue && a.Progress.Max.Value > 0)
                    {
                        it.ProgressNum = (int)Math.Max(0, Math.Min(int.MaxValue, a.Progress.Current ?? 0));
                        it.ProgressDenom = (int)Math.Min(int.MaxValue, a.Progress.Max.Value);
                    }
                    string url = !unlocked && !string.IsNullOrEmpty(a.IconLocked) ? a.IconLocked : a.Icon;
                    if (string.IsNullOrEmpty(url))
                    {
                        url = a.Icon;
                    }
                    iconUrls[it] = url;
                    data.Items.Add(it);
                }
                ResolveIcons(iconUrls);

                lock (sync)
                {
                    data.Version = Interlocked.Increment(ref version);
                    cache[playniteGameId] = data;
                    notFound.Remove(playniteGameId);
                }
                logger.Info("AW Next: \"" + name + "\" → " + data.Items.Count + " logros (" + data.Items.Count(x => x.Unlocked) + " conseguidos), " +
                            (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms.");
                return data;
            }
            catch (Exception ex)
            {
                lock (pending) { pending.Remove(id); }
                logger.Warn("AW Next: la petición falló (" + ex.GetType().Name + ").");
                return null;
            }
        }

        // ----- iconos -----
        private static string IconFile(string dir, string url)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
                return Path.Combine(dir, BitConverter.ToString(h).Replace("-", "").ToLowerInvariant() + ".img");
            }
        }

        // Los iconos que ya estén en disco se usan al momento; los demás se descargan (hasta 8 s en total) y, si no dio tiempo,
        // quedan para la siguiente lectura.
        private void ResolveIcons(Dictionary<AchievementItem, string> iconUrls)
        {
            string dir = iconDir;
            List<Task> tasks = new List<Task>();
            SemaphoreSlim gate = new SemaphoreSlim(6);
            foreach (KeyValuePair<AchievementItem, string> kv in iconUrls)
            {
                string url = kv.Value;
                AchievementItem it = kv.Key;
                if (string.IsNullOrEmpty(url))
                {
                    continue;
                }
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u))
                {
                    continue;
                }
                if (u.IsFile)
                {
                    if (File.Exists(u.LocalPath))
                    {
                        it.IconPath = u.LocalPath;
                    }
                    continue;
                }
                if (string.IsNullOrEmpty(dir) || (u.Scheme != "http" && u.Scheme != "https"))
                {
                    continue;
                }
                string file = IconFile(dir, url);
                if (File.Exists(file))
                {
                    it.IconPath = file;
                    continue;
                }
                tasks.Add(Task.Run(() =>
                {
                    gate.Wait();
                    try
                    {
                        if (Download(u, file))
                        {
                            it.IconPath = file;
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));
            }
            if (tasks.Count > 0)
            {
                try { Task.WaitAll(tasks.ToArray(), 8000); } catch { }
            }
        }

        private bool Download(Uri u, string file)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.UserAgent = "ConsoleOverlay";
                bool local = u.IsLoopback;
                if (local && !string.IsNullOrEmpty(login))
                {
                    req.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(login));
                }
                string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (FileStream fs = File.Create(tmp))
                {
                    s.CopyTo(fs);
                }
                if (new FileInfo(tmp).Length == 0)
                {
                    File.Delete(tmp);
                    return false;
                }
                try
                {
                    if (File.Exists(file))
                    {
                        File.Delete(tmp);
                    }
                    else
                    {
                        File.Move(tmp, file);
                    }
                }
                catch
                {
                    try { File.Delete(tmp); } catch { }
                }
                return File.Exists(file);
            }
            catch
            {
                return false;
            }
        }

        private static DateTime? FromUnix(double? v)
        {
            if (!v.HasValue || v.Value <= 0)
            {
                return null;
            }
            double s = v.Value > 100000000000d ? v.Value / 1000d : v.Value; // por si llega en milisegundos
            try
            {
                return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s).ToLocalTime();
            }
            catch
            {
                return null;
            }
        }

        // «rarity» es opcional. Si llega como número se toma como porcentaje de jugadores que lo tienen; si llega como palabra
        // (common, rare…) se convierte a un porcentaje aproximado para el tipo de trofeo.
        private static double? ParseRarity(object r)
        {
            if (r == null)
            {
                return null;
            }
            try
            {
                string t = Convert.ToString(r, CultureInfo.InvariantCulture).Trim();
                double d;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                {
                    return d >= 0 && d <= 100 ? d : (double?)null;
                }
                switch (t.ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", ""))
                {
                    case "common": return 60;
                    case "uncommon": return 35;
                    case "rare": return 15;
                    case "veryrare":
                    case "ultrarare":
                    case "epic":
                    case "legendary": return 3;
                }
            }
            catch
            {
            }
            return null;
        }
    }
}
