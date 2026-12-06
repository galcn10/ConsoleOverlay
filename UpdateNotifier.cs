using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace ConsoleOverlay
{
    // Aviso de versión nueva con descarga directa. Clase independiente, pensada para copiarse tal cual a otro plugin
    // (Console Update Center): no usa nada del resto del proyecto. Recibe el Id de la extensión, su nombre, la versión
    // instalada, la URL del installer.yaml y la de la página de versiones, y unas pocas funciones del plugin anfitrión
    // (¿está activado?, ¿está ocupado el usuario?, traducir, escribir en el log).
    //
    //   - Comprueba al arrancar (con retraso, sin frenar el arranque) y después una vez al día.
    //   - Si el usuario está ocupado (juego abierto, menú abierto, otra aplicación delante) el aviso espera.
    //   - Tarjeta centrada manejable con mando, teclado o ratón: Descargar e instalar / Más tarde / Omitir esta versión.
    //   - Descarga el .pext a una carpeta temporal, comprueba que es un zip válido con el mismo Id y la versión anunciada,
    //     y lo abre con Playnite, que muestra su propia ventana de instalación. Nada se instala sin esa confirmación.
    //   - Sin red o con GitHub caído: silencio (solo una línea en el log).
    //
    // Prueba sin publicar nada: un archivo «update-test.yaml» en la carpeta de datos del plugin sustituye al installer.yaml
    // de GitHub (su PackageUrl puede ser una ruta local a un .pext).
    internal sealed class UpdateNotifier
    {
        public sealed class Options
        {
            public string AddonId;                       // Id de extension.yaml
            public string DisplayName;                   // «Console Overlay»
            public Version Installed;                    // versión instalada
            public string ManifestUrl;                   // installer.yaml en GitHub (raw)
            public string ReleasesUrl;                   // página de versiones, para el botón «Abrir GitHub»
            public string DataDir;                       // carpeta de datos del plugin (estado y archivo de prueba)
            public Func<bool> Enabled;                   // ajuste «Avisar de versiones nuevas»
            public Func<bool> Busy;                      // true = no molestar ahora (juego abierto, menú abierto…)
            public Func<bool> CheckEveryStart;           // modo diagnóstico: comprobar en cada arranque
            public Func<string, object[], string> T;     // traducción: (texto en español, argumentos)
            public Action<string> Log;
            public Func<Color> Accent;                   // color del botón enfocado
            public Func<FontFamily> Font;                // tipografía (null = la de Windows)
        }

        private sealed class Release
        {
            public Version Version;
            public string PackageUrl;
            public List<string> Changes = new List<string>();
        }

        private readonly Options o;
        private readonly object gate = new object();
        private CancellationTokenSource cts;
        private Release pending;
        private volatile bool cardOpen;
        private CardWindow card;

        // Estado guardado (archivo propio, no depende de los ajustes del plugin).
        private DateTime lastCheck = DateTime.MinValue;
        private DateTime laterUntil = DateTime.MinValue;
        private string skipped = "";

        public UpdateNotifier(Options options)
        {
            o = options;
        }

        public bool IsOpen
        {
            get { return cardOpen; }
        }

        public void Start()
        {
            lock (gate)
            {
                if (cts != null)
                {
                    return;
                }
                cts = new CancellationTokenSource();
            }
            CancellationToken token = cts.Token;
            Task.Run(() => Loop(token));
        }

        public void Stop()
        {
            CancellationTokenSource c;
            lock (gate)
            {
                c = cts;
                cts = null;
            }
            if (c != null)
            {
                c.Cancel();
            }
            CloseCard();
        }

        // Botón del mando (nombre de Playnite: DPadUp, LeftStickDown, A, B…). Devuelve true si la tarjeta está abierta
        // (el plugin no debe hacer nada más con ese botón).
        public bool HandleButton(string name, bool pressed)
        {
            if (!cardOpen)
            {
                return false;
            }
            if (!pressed)
            {
                return true;
            }
            string act = null;
            switch (name)
            {
                case "DPadUp":
                case "LeftStickUp":
                    act = "up";
                    break;
                case "DPadDown":
                case "LeftStickDown":
                    act = "down";
                    break;
                case "A":
                    act = "accept";
                    break;
                case "B":
                    act = "back";
                    break;
            }
            CardWindow w = card;
            if (act != null && w != null)
            {
                w.Dispatcher.BeginInvoke(new Action(() => w.Act(act)));
            }
            return true;
        }

        private string T(string es, params object[] args)
        {
            try
            {
                return o.T != null ? o.T(es, args) : (args.Length > 0 ? string.Format(es, args) : es);
            }
            catch
            {
                return es;
            }
        }

        private void Log(string text)
        {
            try
            {
                if (o.Log != null)
                {
                    o.Log("Versión nueva: " + text);
                }
            }
            catch
            {
            }
        }

        private static bool Safe(Func<bool> f, bool fallback)
        {
            try
            {
                return f != null ? f() : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        // ---------------- Bucle en segundo plano ----------------

        private void Loop(CancellationToken token)
        {
            try
            {
                LoadState();
                if (token.WaitHandle.WaitOne(20000))
                {
                    return;
                }
                bool first = true;
                while (!token.IsCancellationRequested)
                {
                    if (Safe(o.Enabled, true))
                    {
                        bool due = (DateTime.UtcNow - lastCheck).TotalHours >= 24 || (first && Safe(o.CheckEveryStart, false));
                        if (due && pending == null)
                        {
                            Check(first && Safe(o.CheckEveryStart, false));
                        }
                        first = false;
                        if (pending != null && !cardOpen && !Safe(o.Busy, false) && PlayniteInFront())
                        {
                            ShowCard(pending);
                        }
                    }
                    // Con un aviso esperando se mira cada pocos segundos si el usuario ya ha vuelto a Playnite; si no, cada 10 minutos.
                    if (token.WaitHandle.WaitOne(pending != null ? 4000 : 600000))
                    {
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Log("error en la comprobación (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        private void Check(bool ignoreLater)
        {
            string text = FetchManifest();
            if (text == null)
            {
                return; // sin red o GitHub caído: silencio; se reintenta en la próxima vuelta
            }
            lastCheck = DateTime.UtcNow;
            SaveState();
            Release best = null;
            foreach (Release r in Parse(text))
            {
                if (best == null || r.Version > best.Version)
                {
                    best = r;
                }
            }
            Version installed = Normalize(o.Installed);
            if (best == null || Normalize(best.Version) <= installed)
            {
                Log("comprobada (instalada " + installed + ", publicada " + (best != null ? best.Version.ToString() : "?") + ")");
                return;
            }
            if (string.Equals(skipped, best.Version.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                Log("comprobada; " + best.Version + " está omitida");
                return;
            }
            if (!ignoreLater && DateTime.UtcNow < laterUntil)
            {
                Log("comprobada; " + best.Version + " aplazada hasta mañana");
                return;
            }
            Log("disponible " + best.Version + " (instalada " + installed + ")");
            pending = best;
        }

        private static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        private string TestManifestPath()
        {
            return string.IsNullOrEmpty(o.DataDir) ? null : Path.Combine(o.DataDir, "update-test.yaml");
        }

        private string FetchManifest()
        {
            try
            {
                string test = TestManifestPath();
                if (test != null && File.Exists(test))
                {
                    Log("se usa el manifiesto de prueba " + test);
                    return File.ReadAllText(test);
                }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(o.ManifestUrl);
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.UserAgent = (o.AddonId ?? "playnite-addon") + "-update-check";
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    char[] buf = new char[400000];
                    int n = r.ReadBlock(buf, 0, buf.Length);
                    return new string(buf, 0, Math.Max(0, n));
                }
            }
            catch (Exception ex)
            {
                Log("no se pudo consultar (" + ex.GetType().Name + ")");
                return null;
            }
        }

        // Lee los paquetes del installer.yaml (formato fijo de Playnite; no hace falta un lector de YAML completo).
        private static List<Release> Parse(string text)
        {
            List<Release> list = new List<Release>();
            Release cur = null;
            bool inChanges = false;
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                Match mv = Regex.Match(raw, @"^\s*-\s*Version:\s*['""]?(\d+\.\d+(?:\.\d+){0,2})['""]?\s*$");
                if (mv.Success)
                {
                    Version v;
                    cur = null;
                    inChanges = false;
                    if (Version.TryParse(mv.Groups[1].Value, out v))
                    {
                        cur = new Release { Version = v };
                        list.Add(cur);
                    }
                    continue;
                }
                if (cur == null)
                {
                    continue;
                }
                Match mu = Regex.Match(raw, @"^\s*PackageUrl:\s*(\S.*?)\s*$");
                if (mu.Success)
                {
                    cur.PackageUrl = mu.Groups[1].Value.Trim('\'', '"');
                    inChanges = false;
                    continue;
                }
                if (Regex.IsMatch(raw, @"^\s*Changelog:\s*$"))
                {
                    inChanges = true;
                    continue;
                }
                if (inChanges)
                {
                    Match mc = Regex.Match(raw, @"^\s*-\s+(.*\S)\s*$");
                    if (mc.Success)
                    {
                        string item = mc.Groups[1].Value;
                        if (item.Length >= 2 && (item[0] == '"' || item[0] == '\'') && item[item.Length - 1] == item[0])
                        {
                            item = item.Substring(1, item.Length - 2);
                        }
                        cur.Changes.Add(item);
                    }
                    else if (raw.Trim().Length > 0 && !raw.StartsWith("        "))
                    {
                        inChanges = false;
                    }
                }
            }
            return list;
        }

        // ---------------- Estado ----------------

        private string StatePath()
        {
            return string.IsNullOrEmpty(o.DataDir) ? null : Path.Combine(o.DataDir, "update-notifier.txt");
        }

        private void LoadState()
        {
            try
            {
                string p = StatePath();
                if (p == null || !File.Exists(p))
                {
                    return;
                }
                foreach (string line in File.ReadAllLines(p))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0)
                    {
                        continue;
                    }
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    long ticks;
                    if (k == "lastCheck" && long.TryParse(v, out ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks)
                    {
                        lastCheck = new DateTime(ticks, DateTimeKind.Utc);
                    }
                    else if (k == "laterUntil" && long.TryParse(v, out ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks)
                    {
                        laterUntil = new DateTime(ticks, DateTimeKind.Utc);
                    }
                    else if (k == "skipped")
                    {
                        skipped = v;
                    }
                }
                if (lastCheck > DateTime.UtcNow)
                {
                    lastCheck = DateTime.MinValue; // reloj cambiado: se vuelve a comprobar
                }
            }
            catch
            {
            }
        }

        private void SaveState()
        {
            try
            {
                string p = StatePath();
                if (p == null)
                {
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllLines(p, new[]
                {
                    "lastCheck=" + lastCheck.Ticks,
                    "laterUntil=" + laterUntil.Ticks,
                    "skipped=" + (skipped ?? "")
                });
            }
            catch
            {
            }
        }

        // ---------------- Ventana delante ----------------

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        // El aviso solo sale con Playnite delante (no encima de otra aplicación).
        private static bool PlayniteInFront()
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch
            {
                return false;
            }
        }

        // ---------------- Tarjeta ----------------

        private void ShowCard(Release r)
        {
            Application app = Application.Current;
            if (app == null)
            {
                return;
            }
            cardOpen = true;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    CardWindow w = new CardWindow(this, r);
                    card = w;
                    w.Closed += (s, e) =>
                    {
                        if (ReferenceEquals(card, w))
                        {
                            card = null;
                        }
                        cardOpen = false;
                    };
                    w.Show();
                    w.Activate();
                    w.Focus();
                }
                catch (Exception ex)
                {
                    cardOpen = false;
                    pending = null;
                    Log("error al mostrar el aviso (" + ex.GetType().Name + ": " + ex.Message + ")");
                }
            }));
        }

        private void CloseCard()
        {
            CardWindow w = card;
            if (w != null)
            {
                try
                {
                    w.Dispatcher.BeginInvoke(new Action(() => w.CloseNow()));
                }
                catch
                {
                }
            }
        }

        private void Later(Release r)
        {
            laterUntil = DateTime.UtcNow.AddHours(20);
            pending = null;
            SaveState();
            Log("aplazada " + r.Version);
        }

        private void Skip(Release r)
        {
            skipped = r.Version.ToString();
            pending = null;
            SaveState();
            Log("omitida " + r.Version);
        }

        // ---------------- Descarga y comprobación ----------------

        private string TempFolder()
        {
            string dir = Path.Combine(Path.GetTempPath(), (o.AddonId ?? "playnite-addon") + "_update");
            Directory.CreateDirectory(dir);
            return dir;
        }

        // Descarga el paquete. Devuelve la ruta, o null si falla o se cancela. progress: 0..100, o -1 si no se sabe el tamaño.
        private string Download(Release r, Action<int> progress, CancellationToken token)
        {
            string target = null;
            try
            {
                if (string.IsNullOrEmpty(r.PackageUrl))
                {
                    Log("error: la versión " + r.Version + " no tiene PackageUrl");
                    return null;
                }
                string name = "update.pext";
                try
                {
                    string leaf = Path.GetFileName(new Uri(r.PackageUrl, UriKind.RelativeOrAbsolute).IsAbsoluteUri
                        ? new Uri(r.PackageUrl).LocalPath : r.PackageUrl);
                    if (!string.IsNullOrEmpty(leaf) && leaf.EndsWith(".pext", StringComparison.OrdinalIgnoreCase) &&
                        leaf.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    {
                        name = leaf;
                    }
                }
                catch
                {
                }
                target = Path.Combine(TempFolder(), name);
                if (File.Exists(target))
                {
                    File.Delete(target);
                }
                if (File.Exists(r.PackageUrl))
                {
                    // Solo en pruebas (update-test.yaml): el paquete es un archivo local.
                    File.Copy(r.PackageUrl, target, true);
                    progress(100);
                    return target;
                }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(r.PackageUrl);
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                req.AllowAutoRedirect = true;
                req.UserAgent = (o.AddonId ?? "playnite-addon") + "-update";
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (FileStream f = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long total = resp.ContentLength, done = 0;
                    if (total > 300L * 1024 * 1024)
                    {
                        Log("error: el paquete es demasiado grande (" + total + " bytes)");
                        return null;
                    }
                    byte[] buf = new byte[65536];
                    int last = -2;
                    while (true)
                    {
                        if (token.IsCancellationRequested)
                        {
                            return null;
                        }
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0)
                        {
                            break;
                        }
                        f.Write(buf, 0, n);
                        done += n;
                        if (done > 300L * 1024 * 1024)
                        {
                            Log("error: el paquete es demasiado grande");
                            return null;
                        }
                        int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : -1;
                        if (pct != last)
                        {
                            last = pct;
                            progress(pct);
                        }
                    }
                }
                return target;
            }
            catch (Exception ex)
            {
                Log("error en la descarga (" + ex.GetType().Name + ": " + ex.Message + ")");
                return null;
            }
            finally
            {
                if (token.IsCancellationRequested && target != null)
                {
                    try
                    {
                        File.Delete(target);
                    }
                    catch
                    {
                    }
                }
            }
        }

        // El .pext es un zip: debe abrirse y su extension.yaml debe llevar el mismo Id y la versión anunciada.
        private bool Verify(string path, Release r)
        {
            try
            {
                using (ZipArchive zip = ZipFile.OpenRead(path))
                {
                    ZipArchiveEntry entry = null;
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        if (string.Equals(e.FullName, "extension.yaml", StringComparison.OrdinalIgnoreCase))
                        {
                            entry = e;
                            break;
                        }
                    }
                    if (entry == null)
                    {
                        Log("error: el paquete no tiene extension.yaml");
                        return false;
                    }
                    string yaml;
                    using (StreamReader sr = new StreamReader(entry.Open(), Encoding.UTF8))
                    {
                        yaml = sr.ReadToEnd();
                    }
                    Match mid = Regex.Match(yaml, @"^Id:\s*['""]?(.+?)['""]?\s*$", RegexOptions.Multiline);
                    Match mver = Regex.Match(yaml, @"^Version:\s*['""]?(\d+(?:\.\d+){1,3})['""]?\s*$", RegexOptions.Multiline);
                    Version v;
                    if (!mid.Success || !string.Equals(mid.Groups[1].Value.Trim(), o.AddonId, StringComparison.OrdinalIgnoreCase))
                    {
                        Log("error: el paquete es de otra extensión (" + (mid.Success ? mid.Groups[1].Value.Trim() : "sin Id") + ")");
                        return false;
                    }
                    if (!mver.Success || !Version.TryParse(mver.Groups[1].Value, out v) || Normalize(v) != Normalize(r.Version))
                    {
                        Log("error: el paquete trae la versión " + (mver.Success ? mver.Groups[1].Value : "?") + " y se anunció la " + r.Version);
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log("error: el paquete no es un zip válido (" + ex.GetType().Name + ")");
                return false;
            }
        }

        private bool OpenPackage(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                Log("error al abrir el paquete (" + ex.GetType().Name + ": " + ex.Message + ")");
                return false;
            }
        }

        private void OpenReleases()
        {
            try
            {
                Process.Start(new ProcessStartInfo(o.ReleasesUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log("error al abrir GitHub (" + ex.GetType().Name + ")");
            }
        }

        // =====================================================================
        // Ventana de la tarjeta
        // =====================================================================

        private sealed class CardWindow : Window
        {
            private enum Mode { Ask, Downloading, Failed }

            private readonly UpdateNotifier n;
            private readonly Release rel;
            private readonly Color accent;
            private readonly StackPanel buttonsHost = new StackPanel();
            private readonly TextBlock status = new TextBlock();
            private readonly Border barBack = new Border();
            private readonly Border barFill = new Border();
            private readonly List<Border> buttons = new List<Border>();
            private readonly List<TextBlock> labels = new List<TextBlock>();
            private readonly List<Action> actions = new List<Action>();
            private Mode mode = Mode.Ask;
            private int selected;
            private DateTime shownAt = DateTime.UtcNow;
            private string lastAct;
            private DateTime lastActAt;
            private CancellationTokenSource download;
            private bool closing;

            public CardWindow(UpdateNotifier notifier, Release release)
            {
                n = notifier;
                rel = release;
                Color a = Color.FromRgb(0x4C, 0x7D, 0xFF);
                try
                {
                    if (n.o.Accent != null)
                    {
                        a = n.o.Accent();
                    }
                }
                catch
                {
                }
                accent = a;
                try
                {
                    FontFamily f = n.o.Font != null ? n.o.Font() : null;
                    if (f != null)
                    {
                        FontFamily = f;
                    }
                }
                catch
                {
                }

                WindowStyle = WindowStyle.None;
                AllowsTransparency = true;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                Topmost = true;
                Background = new SolidColorBrush(Color.FromArgb(150, 4, 6, 10));
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = 0;
                Top = 0;
                Width = SystemParameters.PrimaryScreenWidth;
                Height = SystemParameters.PrimaryScreenHeight;
                Focusable = true;

                Grid canvas = new Grid { Width = 1920, Height = 1080 };
                canvas.Children.Add(BuildCard());
                Content = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
                PreviewKeyDown += OnKey;
                // Playnite a pantalla completa convierte el mando en teclas para su ventana principal: mientras la tarjeta está
                // abierta se las queda la tarjeta (si no, la biblioteca se movería por detrás).
                Window main = null;
                try
                {
                    main = Application.Current != null ? Application.Current.MainWindow : null;
                    if (main != null && !ReferenceEquals(main, this))
                    {
                        main.PreviewKeyDown += OnKey;
                    }
                }
                catch
                {
                    main = null;
                }
                Closed += (s, e) =>
                {
                    try
                    {
                        if (main != null)
                        {
                            main.PreviewKeyDown -= OnKey;
                        }
                    }
                    catch
                    {
                    }
                    CancellationTokenSource d = download;
                    if (d != null)
                    {
                        d.Cancel();
                    }
                };
                SetMode(Mode.Ask);
            }

            private static Shapes.Path Icon(string data, Brush stroke)
            {
                return new Shapes.Path
                {
                    Data = Geometry.Parse(data),
                    Stroke = stroke,
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
            }

            private static Color Mix(Color a, Color b, double k)
            {
                return Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
            }

            private Brush Gradient(Color c)
            {
                LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                g.GradientStops.Add(new GradientStop(Mix(c, Colors.White, 0.18), 0));
                g.GradientStops.Add(new GradientStop(Mix(c, Colors.Black, 0.12), 1));
                g.Freeze();
                return g;
            }

            private UIElement BuildCard()
            {
                StackPanel col = new StackPanel { Width = 820 };
                col.Children.Add(new Border
                {
                    Width = 112,
                    Height = 112,
                    CornerRadius = new CornerRadius(34),
                    Background = Gradient(accent),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 28),
                    Child = new Viewbox
                    {
                        Width = 58,
                        Height = 58,
                        Child = new Canvas
                        {
                            Width = 24,
                            Height = 24,
                            Children = { Icon("M 21 15 v 4 a 2 2 0 0 1 -2 2 H 5 a 2 2 0 0 1 -2 -2 v -4 M 7 10 l 5 5 l 5 -5 M 12 15 V 3", Brushes.White) }
                        }
                    }
                });
                col.Children.Add(new TextBlock
                {
                    Text = n.T("{0} {1} disponible", n.o.DisplayName, rel.Version.ToString()),
                    FontSize = 46,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                });
                col.Children.Add(new TextBlock
                {
                    Text = n.T("Tienes instalada la {0}.", Normalize(n.o.Installed).ToString(3)),
                    FontSize = 25,
                    Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 12, 0, 0)
                });
                if (rel.Changes.Count > 0)
                {
                    StackPanel list = new StackPanel();
                    int shown = Math.Min(4, rel.Changes.Count);
                    for (int i = 0; i < shown; i++)
                    {
                        Grid row = new Grid { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.Children.Add(new TextBlock { Text = "•", FontSize = 22, Foreground = new SolidColorBrush(accent) });
                        TextBlock t = new TextBlock
                        {
                            Text = rel.Changes[i],
                            FontSize = 21,
                            Foreground = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                            TextWrapping = TextWrapping.Wrap,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            MaxHeight = 58,
                            LineHeight = 28
                        };
                        Grid.SetColumn(t, 1);
                        row.Children.Add(t);
                        list.Children.Add(row);
                    }
                    if (rel.Changes.Count > shown)
                    {
                        list.Children.Add(new TextBlock
                        {
                            Text = "+ " + (rel.Changes.Count - shown),
                            FontSize = 20,
                            Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
                            Margin = new Thickness(26, 8, 0, 0)
                        });
                    }
                    col.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(72, 0, 0, 0)),
                        CornerRadius = new CornerRadius(22),
                        Padding = new Thickness(24, 20, 24, 20),
                        Margin = new Thickness(0, 26, 0, 0),
                        Child = list
                    });
                }

                status.FontSize = 24;
                status.Foreground = Brushes.White;
                status.TextAlignment = TextAlignment.Center;
                status.TextWrapping = TextWrapping.Wrap;
                status.Margin = new Thickness(0, 30, 0, 0);
                col.Children.Add(status);

                barBack.Height = 12;
                barBack.CornerRadius = new CornerRadius(6);
                barBack.Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
                barBack.Margin = new Thickness(0, 16, 0, 0);
                barFill.Height = 12;
                barFill.CornerRadius = new CornerRadius(6);
                barFill.Background = Gradient(accent);
                barFill.HorizontalAlignment = HorizontalAlignment.Left;
                barFill.Width = 0;
                barBack.Child = barFill;
                col.Children.Add(barBack);

                buttonsHost.Margin = new Thickness(0, 30, 0, 0);
                col.Children.Add(buttonsHost);

                LinearGradientBrush glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                glass.GradientStops.Add(new GradientStop(Color.FromArgb(250, 38, 42, 55), 0));
                glass.GradientStops.Add(new GradientStop(Color.FromArgb(250, 20, 23, 32), 1));
                glass.Freeze();
                Border panel = new Border
                {
                    Background = glass,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                    BorderThickness = new Thickness(1.5),
                    CornerRadius = new CornerRadius(44),
                    Padding = new Thickness(60, 50, 60, 48),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = col,
                    RenderTransformOrigin = new Point(0.5, 0.5)
                };
                ScaleTransform st = new ScaleTransform(0.96, 0.96);
                panel.RenderTransform = st;
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                return panel;
            }

            private void AddButton(string text, Action action)
            {
                int index = buttons.Count;
                TextBlock label = new TextBlock
                {
                    Text = text,
                    FontSize = 27,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Border b = new Border
                {
                    Height = 78,
                    CornerRadius = new CornerRadius(24),
                    BorderThickness = new Thickness(1.5),
                    Margin = new Thickness(0, index == 0 ? 0 : 14, 0, 0),
                    Child = label,
                    Cursor = Cursors.Hand
                };
                b.MouseEnter += (s, e) => { selected = index; Paint(); };
                b.MouseLeftButtonUp += (s, e) => { selected = index; Paint(); action(); };
                buttons.Add(b);
                labels.Add(label);
                actions.Add(action);
                buttonsHost.Children.Add(b);
            }

            private void SetMode(Mode m)
            {
                mode = m;
                buttons.Clear();
                labels.Clear();
                actions.Clear();
                buttonsHost.Children.Clear();
                selected = 0;
                shownAt = DateTime.UtcNow;
                switch (m)
                {
                    case Mode.Ask:
                        status.Visibility = Visibility.Collapsed;
                        barBack.Visibility = Visibility.Collapsed;
                        AddButton(n.T("Descargar e instalar"), StartDownload);
                        AddButton(n.T("Más tarde"), () => { n.Later(rel); CloseNow(); });
                        AddButton(n.T("Omitir esta versión"), () => { n.Skip(rel); CloseNow(); });
                        break;
                    case Mode.Downloading:
                        status.Visibility = Visibility.Visible;
                        barBack.Visibility = Visibility.Visible;
                        status.Text = n.T("Descargando…");
                        barFill.Width = 0;
                        AddButton(n.T("Cancelar"), CancelDownload);
                        break;
                    case Mode.Failed:
                        status.Visibility = Visibility.Visible;
                        barBack.Visibility = Visibility.Collapsed;
                        AddButton(n.T("Abrir GitHub"), () => { n.OpenReleases(); n.Later(rel); CloseNow(); });
                        AddButton(n.T("Cerrar"), () => { n.Later(rel); CloseNow(); });
                        break;
                }
                Paint();
            }

            private void Paint()
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    bool sel = i == selected;
                    buttons[i].Background = sel ? Gradient(accent) : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                    buttons[i].BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(sel ? 140 : 105), 255, 255, 255));
                    labels[i].Foreground = Brushes.White;
                }
            }

            public void Act(string act)
            {
                DateTime now = DateTime.UtcNow;
                // Las primeras pulsaciones se ignoran (el botón que se estaba usando en Playnite) y también los duplicados:
                // el mando llega dos veces, como botón y como tecla.
                if ((now - shownAt).TotalMilliseconds < 450 || (act == lastAct && (now - lastActAt).TotalMilliseconds < 160))
                {
                    return;
                }
                lastAct = act;
                lastActAt = now;
                switch (act)
                {
                    case "up":
                        if (buttons.Count > 0)
                        {
                            selected = (selected + buttons.Count - 1) % buttons.Count;
                            Paint();
                        }
                        break;
                    case "down":
                        if (buttons.Count > 0)
                        {
                            selected = (selected + 1) % buttons.Count;
                            Paint();
                        }
                        break;
                    case "accept":
                        if (selected >= 0 && selected < actions.Count)
                        {
                            actions[selected]();
                        }
                        break;
                    case "back":
                        if (mode == Mode.Downloading)
                        {
                            CancelDownload();
                        }
                        else
                        {
                            n.Later(rel);
                            CloseNow();
                        }
                        break;
                }
            }

            private void OnKey(object sender, KeyEventArgs e)
            {
                switch (e.Key)
                {
                    case Key.Up:
                        Act("up");
                        break;
                    case Key.Down:
                        Act("down");
                        break;
                    case Key.Enter:
                    case Key.Space:
                        Act("accept");
                        break;
                    case Key.Escape:
                    case Key.Back:
                        Act("back");
                        break;
                }
                e.Handled = true; // nada llega a Playnite mientras la tarjeta está abierta
            }

            private void StartDownload()
            {
                if (mode != Mode.Ask)
                {
                    return;
                }
                SetMode(Mode.Downloading);
                CancellationTokenSource c = new CancellationTokenSource();
                download = c;
                Task.Run(() =>
                {
                    string path = n.Download(rel, pct => Dispatcher.BeginInvoke(new Action(() => Progress(pct))), c.Token);
                    if (c.IsCancellationRequested)
                    {
                        return;
                    }
                    if (path == null)
                    {
                        Dispatcher.BeginInvoke(new Action(() => Fail(n.T("No se pudo descargar. Puedes bajarla desde GitHub."))));
                        return;
                    }
                    n.Log("descargada " + rel.Version + " en " + path);
                    Dispatcher.BeginInvoke(new Action(() => { status.Text = n.T("Comprobando la descarga…"); }));
                    if (!n.Verify(path, rel))
                    {
                        try
                        {
                            File.Delete(path);
                        }
                        catch
                        {
                        }
                        Dispatcher.BeginInvoke(new Action(() => Fail(n.T("El archivo descargado no es válido. Puedes bajarla desde GitHub."))));
                        return;
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (closing)
                        {
                            return;
                        }
                        if (n.OpenPackage(path))
                        {
                            n.Log("abierta " + rel.Version + " (Playnite pide confirmación para instalar)");
                            // Si el usuario cancela la instalación de Playnite, el aviso vuelve mañana.
                            n.Later(rel);
                            CloseNow();
                        }
                        else
                        {
                            Fail(n.T("No se pudo abrir el instalador. Puedes bajarla desde GitHub."));
                        }
                    }));
                });
            }

            private void Progress(int pct)
            {
                if (mode != Mode.Downloading)
                {
                    return;
                }
                if (pct < 0)
                {
                    status.Text = n.T("Descargando…");
                    return;
                }
                status.Text = n.T("Descargando… {0} %", pct);
                double w = barBack.ActualWidth > 0 ? barBack.ActualWidth : 820;
                barFill.Width = Math.Max(0, w * pct / 100.0);
            }

            private void CancelDownload()
            {
                CancellationTokenSource c = download;
                download = null;
                if (c != null)
                {
                    c.Cancel();
                }
                n.Log("descarga cancelada");
                SetMode(Mode.Ask);
            }

            private void Fail(string text)
            {
                if (closing)
                {
                    return;
                }
                download = null;
                SetMode(Mode.Failed);
                status.Text = text;
            }

            public void CloseNow()
            {
                if (closing)
                {
                    return;
                }
                closing = true;
                try
                {
                    Close();
                }
                catch
                {
                }
            }
        }
    }
}
