using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Playnite.SDK;

namespace ConsoleOverlay
{
    // Duración de un clip (igual que MediaElement.NaturalDuration para no cambiar el visor).
    internal struct ClipLength
    {
        public bool HasTimeSpan;
        public TimeSpan TimeSpan;
    }

    // Reproductor de clips basado en mpv (proceso propio). Dibuja el vídeo dentro de la ventana del plugin
    // y controla la reproducción por IPC (named pipe, JSON). Así el audio y los códecs no dependen de Windows.
    internal sealed class ClipPlayer : HwndHost
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly System.Collections.Generic.List<ClipPlayer> live = new System.Collections.Generic.List<ClipPlayer>();

        private static readonly Regex DataRx = new Regex("\"data\":(null|true|false|-?[0-9.]+(?:[eE][-+]?[0-9]+)?|\"[^\"]*\")", RegexOptions.Compiled);
        private static readonly Regex EventRx = new Regex("\"event\":\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex ReasonRx = new Regex("\"reason\":\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex ReqRx = new Regex("\"request_id\":([0-9]+)", RegexOptions.Compiled);

        private const int ReqDuration = 2;
        private const int ReqWidth = 6;
        private const int ReqHeight = 7;
        private const int ReqAudio = 5;
        private const int ReqTime = 1;
        private const int ReqChapters = 8;

        public event EventHandler MediaOpened;
        public event EventHandler MediaFailed;
        public event EventHandler MediaEnded;

        public bool ScrubbingEnabled;
        public double Volume = 1.0;

        public int NaturalVideoWidth { get; private set; }
        public int NaturalVideoHeight { get; private set; }
        public bool HasAudio { get; private set; }
        public int Chapters { get; private set; } // capítulos del vídeo abierto (0 si no tiene o aún no se sabe)

        public ClipLength NaturalDuration
        {
            get
            {
                ClipLength l = new ClipLength();
                lock (sync)
                {
                    l.HasTimeSpan = durationSec > 0;
                    l.TimeSpan = TimeSpan.FromSeconds(durationSec);
                }
                return l;
            }
        }

        public TimeSpan Position
        {
            get
            {
                lock (sync)
                {
                    return TimeSpan.FromSeconds(timePos);
                }
            }
            set
            {
                lock (sync)
                {
                    timePos = Math.Max(0, value.TotalSeconds);
                }
                Send("{\"command\":[\"seek\"," + value.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"absolute+exact\"]}");
            }
        }

        // Ruta del clip. Asignar null lo para.
        public Uri Source
        {
            get { return source; }
            set
            {
                source = value;
                if (value == null)
                {
                    target = null;
                    Send("{\"command\":[\"stop\"]}");
                    return;
                }
                Open(value.LocalPath);
            }
        }

        // Abre un archivo o una dirección web (los vídeos de internet los resuelve mpv con yt-dlp). Sirve antes y después de arrancar mpv.
        public void Open(string pathOrUrl)
        {
            target = pathOrUrl;
            Chapters = 0;
            lock (sync)
            {
                timePos = 0;
                durationSec = 0;
            }
            if (connected && !string.IsNullOrEmpty(pathOrUrl))
            {
                Send("{\"command\":[\"loadfile\",\"" + Escape(pathOrUrl) + "\",\"replace\"]}");
            }
        }

        // Envía una orden JSON de mpv tal cual (capítulos, volumen...).
        public void Raw(string json)
        {
            Send(json);
        }

        // Opciones extra de mpv para este reproductor (se leen al arrancar el proceso).
        public string ExtraArgs = "";

        private Uri source;
        private string target;
        private IntPtr childHwnd;
        private Process proc;
        private NamedPipeClientStream pipe;
        // Comandos pendientes: la interfaz solo encola; un hilo propio escribe en el pipe (nunca bloquea el menú).
        private readonly System.Collections.Concurrent.BlockingCollection<string> outQueue = new System.Collections.Concurrent.BlockingCollection<string>();
        private volatile bool connected;
        private volatile bool stopping;
        private bool playRequested;
        private double timePos;
        private double durationSec;
        private readonly object sync = new object();
        private DispatcherTimer poll;
        private string pipeName;

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h,
                                                    IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hwnd);

        private const int WS_CHILD = 0x40000000;
        private const int WS_VISIBLE = 0x10000000;
        private const int WS_CLIPCHILDREN = 0x02000000;
        private const int WS_CLIPSIBLINGS = 0x04000000;

        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            int w = (int)Math.Max(1, ActualWidth);
            int h = (int)Math.Max(1, ActualHeight);
            childHwnd = CreateWindowEx(0, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
                                       0, 0, w, h, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (playRequested)
            {
                Dispatcher.BeginInvoke(new Action(StartProcess));
            }
            return new HandleRef(this, childHwnd);
        }

        protected override void DestroyWindowCore(HandleRef hwnd)
        {
            Shutdown();
            try
            {
                DestroyWindow(hwnd.Handle);
            }
            catch
            {
            }
            childHwnd = IntPtr.Zero;
        }

        public void Play()
        {
            playRequested = true;
            if (proc == null && childHwnd != IntPtr.Zero)
            {
                StartProcess();
            }
            else
            {
                Send("{\"command\":[\"set\",\"pause\",\"no\"]}");
            }
        }

        public void Pause()
        {
            Send("{\"command\":[\"set\",\"pause\",\"yes\"]}");
        }

        public void Stop()
        {
            Send("{\"command\":[\"stop\"]}");
        }

        // Ruta de mpv.exe elegida en los ajustes (vacía = buscarlo solo).
        public static string UserPath = "";

        private static string ExePath()
        {
            return Find(UserPath);
        }

        // Carpeta de datos del complemento (la fija Plugin al arrancar).
        public static string DataDir = "";

        // Busca mpv.exe: primero la ruta de los ajustes; después la carpeta de la extensión (mpv\\mpv.exe o junto a la dll), el PATH
        // de Windows y los sitios habituales (Program Files, winget, Scoop, Chocolatey). Devuelve null si no lo encuentra.
        public static string Find(string userPath)
        {
            try
            {
                List<string> tries = new List<string>();
                if (!string.IsNullOrWhiteSpace(userPath))
                {
                    string u = userPath.Trim().Trim('"');
                    tries.Add(Directory.Exists(u) ? Path.Combine(u, "mpv.exe") : u);
                }
                // Carpeta de datos del complemento: Playnite no la toca al actualizar (la de la extensión se reemplaza entera).
                if (!string.IsNullOrEmpty(DataDir))
                {
                    tries.Add(Path.Combine(DataDir, "mpv", "mpv.exe"));
                }
                string dir = Path.GetDirectoryName(typeof(ClipPlayer).Assembly.Location) ?? "";
                tries.Add(Path.Combine(dir, "mpv", "mpv.exe"));
                tries.Add(Path.Combine(dir, "mpv.exe"));
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string p in path.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    tries.Add(Path.Combine(p.Trim().Trim('"'), "mpv.exe"));
                }
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                tries.Add(Path.Combine(pf, "mpv", "mpv.exe"));
                tries.Add(Path.Combine(pf86, "mpv", "mpv.exe"));
                tries.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "mpv.exe"));
                tries.Add(Path.Combine(home, "scoop", "apps", "mpv", "current", "mpv.exe"));
                tries.Add(Path.Combine(common, "chocolatey", "bin", "mpv.exe"));
                foreach (string t in tries)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(t) && File.Exists(t))
                        {
                            return t;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private void StartProcess()
        {
            if (proc != null || childHwnd == IntPtr.Zero)
            {
                return;
            }
            string exe = ExePath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                logger.Warn("No se encuentra mpv (ruta de los ajustes: \"" + UserPath + "\").");
                RaiseFailed();
                return;
            }
            try
            {
                pipeName = "ConsoleOverlay-mpv-" + Process.GetCurrentProcess().Id + "-" + Environment.TickCount;
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--no-config --no-terminal --idle=yes --keep-open=yes --force-window=yes" +
                                " --wid=" + childHwnd.ToInt64() +
                                " --osc=no --osd-level=0 --no-osc --no-input-default-bindings --input-vo-keyboard=no" +
                                " --input-cursor=no --no-border --hwdec=auto --volume=100 --keep-open-pause=no" +
                                " --input-ipc-server=\\\\.\\pipe\\" + pipeName +
                                (string.IsNullOrWhiteSpace(ExtraArgs) ? "" : " " + ExtraArgs.Trim()),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                proc = Process.Start(psi);
                lock (live)
                {
                    live.Add(this);
                }
                logger.Info("mpv iniciado (PID " + proc.Id + ")");
                Thread t = new Thread(() => ConnectAndRead(pipeName)) { IsBackground = true, Name = "mpv-ipc" };
                t.Start();
                poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                poll.Tick += (s, e) =>
                {
                    if (connected)
                    {
                        Send("{\"command\":[\"get_property\",\"time-pos\"],\"request_id\":" + ReqTime + "}");
                    }
                };
                poll.Start();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo iniciar mpv");
                RaiseFailed();
            }
        }

        private void ConnectAndRead(string name)
        {
            NamedPipeClientStream ps = null;
            try
            {
                for (int i = 0; i < 100 && !stopping; i++)
                {
                    try
                    {
                        // Asíncrono: lectura y escritura pueden ir a la vez sin bloquearse la una a la otra.
                        ps = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                        ps.Connect(100);
                        break;
                    }
                    catch
                    {
                        if (ps != null)
                        {
                            ps.Dispose();
                            ps = null;
                        }
                        Thread.Sleep(50);
                    }
                }
                if (ps == null || !ps.IsConnected)
                {
                    logger.Warn("No se pudo conectar con mpv por IPC");
                    Dispatcher.BeginInvoke(new Action(RaiseFailed));
                    return;
                }
                pipe = ps;
                Thread wt = new Thread(() => WriteLoop(ps)) { IsBackground = true, Name = "mpv-ipc-write" };
                wt.Start();
                connected = true;
                Send("{\"command\":[\"observe_property\",1,\"time-pos\"]}");
                string first = target;
                if (!string.IsNullOrEmpty(first))
                {
                    Send("{\"command\":[\"loadfile\",\"" + Escape(first) + "\",\"replace\"]}");
                }
                using (StreamReader reader = new StreamReader(ps, Encoding.UTF8))
                {
                    string line;
                    while (!stopping && (line = reader.ReadLine()) != null)
                    {
                        HandleLine(line);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Conexión con mpv interrumpida");
            }
            finally
            {
                connected = false;
            }
        }

        private void HandleLine(string line)
        {
            Match ev = EventRx.Match(line);
            if (ev.Success)
            {
                switch (ev.Groups[1].Value)
                {
                    case "file-loaded":
                        Send("{\"command\":[\"get_property\",\"duration\"],\"request_id\":" + ReqDuration + "}");
                        Send("{\"command\":[\"get_property\",\"width\"],\"request_id\":" + ReqWidth + "}");
                        Send("{\"command\":[\"get_property\",\"height\"],\"request_id\":" + ReqHeight + "}");
                        Send("{\"command\":[\"get_property\",\"chapters\"],\"request_id\":" + ReqChapters + "}");
                        Send("{\"command\":[\"get_property\",\"audio-codec-name\"],\"request_id\":" + ReqAudio + "}");
                        break;
                    case "end-file":
                        Match r = ReasonRx.Match(line);
                        string reason = r.Success ? r.Groups[1].Value : "";
                        if (reason == "error")
                        {
                            Dispatcher.BeginInvoke(new Action(RaiseFailed));
                        }
                        else if (reason == "eof")
                        {
                            Dispatcher.BeginInvoke(new Action(() => { if (MediaEnded != null) MediaEnded(this, EventArgs.Empty); }));
                        }
                        break;
                }
                return;
            }

            Match req = ReqRx.Match(line);
            if (!req.Success)
            {
                return;
            }
            int id = int.Parse(req.Groups[1].Value);
            Match d = DataRx.Match(line);
            string data = d.Success ? d.Groups[1].Value : "null";
            double num;
            switch (id)
            {
                case ReqTime:
                    if (double.TryParse(data, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out num))
                    {
                        lock (sync)
                        {
                            timePos = num;
                        }
                    }
                    break;
                case ReqDuration:
                    if (double.TryParse(data, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out num))
                    {
                        lock (sync)
                        {
                            durationSec = num;
                        }
                    }
                    break;
                case ReqWidth:
                    if (double.TryParse(data, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out num))
                    {
                        NaturalVideoWidth = (int)num;
                    }
                    break;
                case ReqHeight:
                    if (double.TryParse(data, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out num))
                    {
                        NaturalVideoHeight = (int)num;
                    }
                    break;
                case ReqChapters:
                    Chapters = double.TryParse(data, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out num) ? (int)num : 0;
                    break;
                case ReqAudio:
                    // La última petición de la tanda: aquí ya están listos duración y tamaño.
                    HasAudio = data != "null";
                    Dispatcher.BeginInvoke(new Action(() => { if (MediaOpened != null) MediaOpened(this, EventArgs.Empty); }));
                    break;
            }
        }

        private void RaiseFailed()
        {
            if (MediaFailed != null)
            {
                MediaFailed(this, EventArgs.Empty);
            }
        }

        private void WriteLoop(NamedPipeClientStream ps)
        {
            try
            {
                using (StreamWriter sw = new StreamWriter(ps, new UTF8Encoding(false)))
                {
                    sw.AutoFlush = true;
                    foreach (string line in outQueue.GetConsumingEnumerable())
                    {
                        sw.Write(line + "\n");
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                // Cierre normal: la tubería ya estaba cerrada al vaciar el último mensaje.
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Escritura hacia mpv interrumpida");
            }
        }

        private void Send(string json)
        {
            if (stopping)
            {
                return;
            }
            try
            {
                outQueue.Add(json);
            }
            catch
            {
            }
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        // Cierra todos los mpv abiertos (al apagar Playnite no deben quedar procesos huérfanos).
        public static void ShutdownAll()
        {
            ClipPlayer[] all;
            lock (live)
            {
                all = live.ToArray();
            }
            foreach (ClipPlayer c in all)
            {
                c.Shutdown();
            }
        }

        // Cierra mpv al destruir el visor.
        public void Shutdown()
        {
            stopping = true;
            lock (live)
            {
                live.Remove(this);
            }
            if (poll != null)
            {
                poll.Stop();
                poll = null;
            }
            try
            {
                outQueue.Add("{\"command\":[\"quit\"]}");
                outQueue.CompleteAdding();
            }
            catch
            {
            }
            try
            {
                if (proc != null)
                {
                    if (!proc.WaitForExit(500))
                    {
                        proc.Kill();
                    }
                    proc.Dispose();
                    proc = null;
                }
            }
            catch
            {
            }
            try
            {
                if (pipe != null)
                {
                    pipe.Dispose();
                    pipe = null;
                }
            }
            catch
            {
            }
            connected = false;
        }
    }
}
