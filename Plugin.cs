using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace ConsoleOverlay
{
    // FASE 1:
    //  - Pulsación corta del atajo: salir al menú (juego pausado y silenciado, diálogo de Playnite con opciones)
    //    o, si ya estás en el menú, volver al juego.
    //  - Pulsación larga: menú de energía (suspender, reiniciar, apagar).
    //  - Segundo atajo: finalizar el juego directamente.
    public class ConsoleOverlayPlugin : GenericPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;
        private const int HOTKEY_ID = 0x5C01;
        private const int END_ID = 0x5C02;
        private const int WM_HOTKEY = 0x0312;

        private enum MenuPage
        {
            Main,
            Power
        }

        private enum MenuAction
        {
            ElevatedHelp,
            Back,
            Browse,
            EndGame,
            Power,
            Sleep,
            Restart,
            Shutdown,
            Cancel,
            Screenshot,
            Clip,
            Gallery,
            Achievements,
            Captures,
            RemoveAdmin,
            OpenMusic,
            SwitchGame,
            Music,
            Record,
            Downloads,
            DoneNotice
        }

        private static readonly string[] LauncherNames =
        {
            "steam", "steamwebhelper", "epicgameslauncher", "galaxyclient", "upc",
            "ubisoftconnect", "eadesktop", "origin", "battle.net",
            "playnite.desktopapp", "playnite.fullscreenapp", "explorer", "cmd",
            "conhost", "powershell"
        };

        private readonly ConsoleOverlaySettings settings;
        private HwndSource hwndSource;
        private readonly object gate = new object();
        private bool busy;
        private bool menuOpen;
        private bool dialogOpen;
        private Game currentGame;
        private int startedPid;
        private volatile bool playniteMinimizedByGuard;
        private CancellationTokenSource guardianCts;
        private DateTime gameStartUtc = DateTime.UtcNow;
        private List<int> pausedPids = new List<int>();
        private IntPtr gameHwnd = IntPtr.Zero;
        private List<MenuRecent> pendingRecents;
        private string pendingDownload;   // texto de la píldora de descargas del menú principal
        private string switchTargetId;
        private volatile bool switching;
        private volatile bool leavingToGame;
        private volatile bool switcherWatch;
        private int browsePong = 1;

        // «Ir a Playnite» deja el juego suspendido. Si el usuario lanza el juego desde Playnite, este se queda esperando a la
        // ventana del juego (que no puede responder) y se congela. Si Playnite no responde 1,5 s mientras se navega, se reanuda
        // el juego: eso lo desbloquea y se vuelve al juego como si se hubiera elegido «Volver al juego».
        private void WatchBrowsingHang()
        {
            Task.Run(() =>
            {
                try
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    long sentAt = 0;
                    Interlocked.Exchange(ref browsePong, 1);
                    while (browsing)
                    {
                        Thread.Sleep(250);
                        if (Volatile.Read(ref browsePong) == 1)
                        {
                            Interlocked.Exchange(ref browsePong, 0);
                            sentAt = clock.ElapsedMilliseconds;
                            PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    // De paso se anota qué juego está resaltado en Playnite (ver OnBrowseAccept).
                                    IEnumerable<Game> sel = PlayniteApi.MainView.SelectedGames;
                                    Game sg = sel != null ? sel.FirstOrDefault() : null;
                                    browseSelectedId = sg != null ? sg.Id.ToString() : null;
                                }
                                catch
                                {
                                    browseSelectedId = null;
                                }
                                Interlocked.Exchange(ref browsePong, 1);
                            }));
                            continue;
                        }
                        if (clock.ElapsedMilliseconds - sentAt < 1500)
                        {
                            continue;
                        }
                        List<int> pids;
                        lock (gate)
                        {
                            pids = new List<int>(pausedPids);
                        }
                        if (!browsing || pids.Count == 0)
                        {
                            return;
                        }
                        logger.Warn("Playnite no responde desde hace 1,5 s con el juego pausado: se reanuda el juego para desbloquearlo.");
                        Resume(pids);
                        ReturnToGame();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Error vigilando a Playnite mientras se navega");
                }
            });
        }

        // Juego resaltado en Playnite mientras se navega (lo refresca el vigilante cada 0,25 s).
        private volatile string browseSelectedId;
        private int browseAcceptBusy;

        // «Ir a Playnite» con el juego pausado: si se pulsa A con el juego en marcha resaltado (Resume), Playnite intentaría traerlo al frente
        // y se quedaría bloqueado esperando a un proceso suspendido. Se reanuda el juego en ese mismo instante, antes de que Playnite lo toque.
        // Si Playnite lo lleva al frente, se cierra el modo «navegando»; si no (A hizo otra cosa), se vuelve a pausar.
        private void OnBrowseAccept()
        {
            Game cg;
            List<int> pids;
            lock (gate)
            {
                cg = currentGame;
                pids = new List<int>(pausedPids);
            }
            string sel = browseSelectedId;
            if (cg == null || pids.Count == 0 || sel == null || sel != cg.Id.ToString())
            {
                return;
            }
            if (Interlocked.Exchange(ref browseAcceptBusy, 1) == 1)
            {
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    // Se espera a que se suelte A: si el juego se reanuda con A aún pulsada, la lee como una pulsación suya.
                    WaitPadReleased(500);
                    PauseTracker.Resume(pids);
                    logger.Info("Ir a Playnite: A sobre el juego en marcha; se reanuda al instante para que Playnite no se bloquee.");
                    bool front = false;
                    while (sw.ElapsedMilliseconds < 1500 && browsing)
                    {
                        Thread.Sleep(100);
                        int fg = ProcessGuard.GetForegroundPid();
                        if (fg > 0 && pids.Contains(fg))
                        {
                            front = true;
                            break;
                        }
                    }
                    if (!browsing)
                    {
                        return; // otro camino (vigilante, menú) ya cerró el modo «navegando»
                    }
                    if (front)
                    {
                        logger.Info("Ir a Playnite: el juego pasó al frente a los " + sw.ElapsedMilliseconds + " ms.");
                        ReturnToGame();
                        return;
                    }
                    foreach (int p in pids.Where(IsAlive).ToList())
                    {
                        string reason;
                        PauseTracker.Suspend(p, out reason);
                    }
                    logger.Info("Ir a Playnite: el juego no pasó al frente; se vuelve a pausar.");
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Error al reanudar el juego desde Playnite");
                }
                finally
                {
                    Interlocked.Exchange(ref browseAcceptBusy, 0);
                }
            });
        }

        // Alt+Tab con el menú abierto: el juego está suspendido y no puede procesar la X del conmutador de tareas. Se reanuda
        // mientras el conmutador esté delante y, al cerrarse, se decide: juego al frente = volver al juego; menú u otra
        // aplicación = se vuelve a pausar; juego cerrado = no se hace nada (lo gestiona el fin de partida).
        private void OnTaskSwitcherShown()
        {
            if (switcherWatch || switching || leavingToGame)
            {
                return;
            }
            List<int> pids;
            lock (gate)
            {
                pids = new List<int>(pausedPids);
            }
            if (pids.Count == 0)
            {
                return;
            }
            switcherWatch = true;
            Task.Run(() =>
            {
                try
                {
                    logger.Info("Conmutador de tareas abierto con el juego pausado: se reanuda para poder cerrarlo desde ahí.");
                    PauseTracker.Resume(pids);
                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 120000 && NativeMethods.IsTaskSwitcher(NativeMethods.GetForegroundWindow()))
                    {
                        Thread.Sleep(150);
                    }
                    Thread.Sleep(350); // el foco tarda un momento en asentarse al cerrar el conmutador
                    List<int> alive = pids.Where(IsAlive).ToList();
                    if (alive.Count == 0)
                    {
                        logger.Info("Conmutador de tareas: el juego se cerró desde ahí.");
                        return;
                    }
                    MenuWindow m = activeMenu;
                    int fg = ProcessGuard.GetForegroundPid();
                    if (m != null && fg > 0 && alive.Contains(fg))
                    {
                        logger.Info("Conmutador de tareas: se eligió el juego; se vuelve a él.");
                        Action toGame = m.LeftToGame;
                        if (toGame != null)
                        {
                            toGame();
                        }
                        return;
                    }
                    if (m == null)
                    {
                        return; // el menú ya se cerró por otra vía y el juego sigue su flujo normal
                    }
                    foreach (int p in alive)
                    {
                        string reason;
                        PauseTracker.Suspend(p, out reason);
                    }
                    logger.Info("Conmutador de tareas cerrado sin elegir el juego: se vuelve a pausar.");
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Error al gestionar el conmutador de tareas");
                }
                finally
                {
                    switcherWatch = false;
                }
            });
        }
        private volatile bool endFromChord;   // el juego se está cerrando con Start + LB mientras el menú estaba abierto
        private volatile bool extWaitCover;    // la ventana externa es la propia a pantalla completa: se espera a que tape la pantalla
        private volatile Process extKillProc;  // proceso de la ventana propia del navegador: se cierra del todo al volver
        private volatile bool extPlayerActive; // un clip se está viendo en el reproductor externo (el menú está oculto)
        private IntPtr extPlayerHwnd = IntPtr.Zero;
        private volatile bool extPlayerKeepOpen; // la ventana externa es el navegador: al volver al menú se deja abierta, no se cierra
        private int lastClosedOn = -1;
        private MenuAction rememberedMain = MenuAction.Back; // última fila usada del menú principal (opción «Recordar la última posición»)
        private readonly ManualResetEventSlim stoppedSignal = new ManualResetEventSlim(false);
        private readonly Dictionary<string, ImageSource> recentImages = new Dictionary<string, ImageSource>();
        private IntPtr playniteHwnd = IntPtr.Zero;
        private int foregroundPid;
        private System.Threading.Timer watchdog;
        private volatile MenuWindow activeMenu;
        private Window curtain;
        private ImageSource coverCache;
        private int muteGen;
        private string coverFor;
        private ImageSource backdropCache;
        private List<AchievementItem> achCache;
        private string achFor;
        private long achStamp;
        private List<CaptureItem> capCache;
        private string capFor;
        private string elevatedFlagExe;   // ejecutable (del juego o su lanzador) que tiene la marca de administrador del usuario
        private string elevatedWhy;       // por qué el juego actual se ejecuta como administrador (si se sabe)
        private bool playniteMuted;       // Playnite está silenciado por el menú
        private bool clipWasMuted;
        private long lastGameFgTick;   // Environment.TickCount de la última vez que el juego tuvo el primer plano
        private int lastGameFgPid;
        private readonly object learnLock = new object();
        private Dictionary<string, List<string>> learnedFolders;
        private string backdropFor;
        private IntPtr curtainHwnd = IntPtr.Zero;
        private readonly object guideLock = new object();
        private bool guideDown;
        private bool guideFired;
        private System.Threading.Timer guideTimer;

        public override Guid Id { get; } = new Guid("bc4b53fa-1c9f-46ee-bc39-4388ebd1c8e7");

        public ConsoleOverlayPlugin(IPlayniteAPI api) : base(api)
        {
            settings = new ConsoleOverlaySettings(this);
            UiFeedback.Log = s => logger.Info(s);
            UiFeedback.DataDir = GetPluginUserDataPath();
            ApplyFeedback();
            LoadLocale();
            ClipPlayer.DataDir = GetPluginUserDataPath();
            MenuWindow.AchShotResolver = FindAchShot;
            MenuWindow.GuideBrowserAction = GuideOpenBrowser;
            MenuWindow.GuideVideoSearch = GuideFindVideos;
            MenuWindow.GuideDataDir = GetPluginUserDataPath();
            MenuWindow.GuideAiAction = GuideAskAi;
            GuideHelp.DataDir = GetPluginUserDataPath();
            ClipPlayer.UserPath = settings.MpvPath;
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };
        }

        private void LoadLocale()
        {
            try
            {
                Loc.HostLanguage = PlayniteApi.ApplicationSettings.Language;
            }
            catch
            {
            }
            Loc.Init(GetPluginUserDataPath(), settings.Language);
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return settings;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new ConsoleOverlaySettingsView();
        }

        private string RecoveryFile
        {
            get
            {
                string dir = GetPluginUserDataPath();
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "suspended.txt");
            }
        }

        // ------------------------------------------------------------------
        // Eventos de Playnite
        // ------------------------------------------------------------------

        // Aviso de versión nueva con descarga directa (ajuste «Avisar de versiones nuevas»). Toda la lógica está en
        // UpdateNotifier, una clase independiente que se comparte tal cual con Console Update Center.
        private UpdateNotifier updateNotifier;

        private void StartUpdateCheck()
        {
            try
            {
                if (updateNotifier != null)
                {
                    return;
                }
                updateNotifier = new UpdateNotifier(new UpdateNotifier.Options
                {
                    AddonId = "ConsoleOverlay_galcn10",
                    DisplayName = "Console Overlay",
                    Installed = GetType().Assembly.GetName().Version,
                    ManifestUrl = UpdateChecker.ManifestUrl,
                    ReleasesUrl = UpdateChecker.ReleasesUrl,
                    DataDir = GetPluginUserDataPath(),
                    Enabled = () => settings.CheckForUpdates,
                    // Nunca dentro de un juego ni con el menú del overlay (o el panel de Descargas) abierto.
                    Busy = () =>
                    {
                        lock (gate)
                        {
                            if (currentGame != null)
                            {
                                return true;
                            }
                        }
                        return activeMenu != null || browsing || CucPanelOpen();
                    },
                    CheckEveryStart = () => Diag.Enabled,
                    T = (es, args) => Loc.T(es, args),
                    Log = text => logger.Info(text),
                    Accent = () => Color.FromRgb(0x4C, 0x7D, 0xFF),
                    Font = () =>
                    {
                        string info;
                        return Palette.ChosenFont(settings.MenuFont, out info) ?? Palette.ThemeFont(out info);
                    }
                });
                updateNotifier.Start();
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo iniciar el aviso de versión");
            }
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            try
            {
                logger.Info("Console Overlay " + GetType().Assembly.GetName().Version.ToString(3) + ". Datos en: " + GetPluginUserDataPath());
                RecoverSuspended();
                Diag.Enabled = settings.Diagnostics;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
                TaskScheduler.UnobservedTaskException += OnUnobserved;
                if (settings.ShowMusic)
                {
                    // Se prepara ya, en segundo plano, para que la música esté lista cuando se abra el menú.
                    lastMusicPlayer = settings.MusicPlayer;
                    MusicWatcher.Instance.Start(settings.MusicPlayer);
                }
                watchdog = new System.Threading.Timer(_ => WatchdogTick(), null, 5000, 5000);
                StartUpdateCheck();
                HookAwEvents();
                ApplyAwSettings();

                if (PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Desktop &&
                    Process.GetProcessesByName("Playnite.FullscreenApp").Length > 0)
                {
                    logger.Info("Modo escritorio con Fullscreen abierto: no se registran los atajos aquí.");
                    return;
                }

                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    hwndSource = new HwndSource(0, 0, 0, 0, 0, "ConsoleOverlayHotkey", new IntPtr(-3));
                    hwndSource.AddHook(WndProc);
                    RegisterHotkeys();
                });
                ShowFirstRunNotice();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error al iniciar el plugin");
            }
        }

        // Una sola vez: avisa de cómo se abre el menú (por defecto, botón Guía del mando o Select + Start).
        private void ShowFirstRunNotice()
        {
            try
            {
                if (settings.FirstRunDone)
                {
                    return;
                }
                List<string> ways = new List<string>();
                if (settings.UseGuideButton)
                {
                    ways.Add(Loc.T("el botón Guía del mando"));
                }
                if (settings.UseChordButton)
                {
                    ways.Add(Loc.T("Select + Start (1 s)"));
                }
                ways.Add(settings.Combo(settings.MenuKey));
                string text = Loc.T("Console Overlay: abre el menú durante el juego con {0}. Puedes cambiarlo en los ajustes del plugin.",
                    string.Join(Loc.T(" o "), ways));
                PlayniteApi.Notifications.Add(new NotificationMessage("ConsoleOverlay_firstrun", text, NotificationType.Info));
                logger.Info("Aviso: " + text);
                settings.FirstRunDone = true;
                SavePluginSettings(settings);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar el aviso inicial");
            }
        }

        // Red de seguridad: solo deja constancia en el log de los errores que nadie ha capturado (no cambia el comportamiento de Playnite).
        private void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            try { logger.Error(e.ExceptionObject as Exception, "Excepción no controlada (registrada por Console Overlay)"); } catch { }
        }

        private void OnUnobserved(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try { logger.Warn(e.Exception, "Error en una tarea en segundo plano (registrado por Console Overlay)"); } catch { }
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            try
            {
                AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
                TaskScheduler.UnobservedTaskException -= OnUnobserved;
                UiFeedback.Shutdown();
                if (updateNotifier != null)
                {
                    updateNotifier.Stop();
                }
                ClipPlayer.ShutdownAll();
                SuppressPlayniteGuideFocus(false);
                if (watchdog != null)
                {
                    watchdog.Dispose();
                    watchdog = null;
                }
                lock (guideLock)
                {
                    if (guideTimer != null)
                    {
                        guideTimer.Dispose();
                        guideTimer = null;
                    }
                }
                List<int> pids;
                lock (gate)
                {
                    pids = new List<int>(pausedPids);
                }
                if (pids.Count > 0)
                {
                    Resume(pids);
                    if (settings.MuteGame)
                    {
                        AudioMuter.SetMute(pids, false);
                    }
                    DeleteRecovery();
                }
                PauseTracker.ResumeAll();
                CloseMenuWindow();
                HideCurtain();
                MutePlaynite(false);
                if (hwndSource != null)
                {
                    NativeMethods.UnregisterHotKey(hwndSource.Handle, HOTKEY_ID);
                    NativeMethods.UnregisterHotKey(hwndSource.Handle, END_ID);
                    hwndSource.Dispose();
                    hwndSource = null;
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error al cerrar el plugin");
            }
        }

        // Opcional: quita la marca "ejecutar como administrador" del usuario antes de lanzar el juego, así el juego
        // arranca con permisos normales y se puede pausar sin reiniciarlo después.
        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            try
            {
                AskSwitchGame(args);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo preguntar por el cambio de juego");
            }
            try
            {
                if (!settings.AutoRemoveAdmin || args.Game == null || args.CancelStartup)
                {
                    return;
                }
                string dir = null;
                if (!string.IsNullOrWhiteSpace(args.Game.InstallDirectory))
                {
                    dir = PlayniteApi.ExpandGameVariables(args.Game, args.Game.InstallDirectory);
                }
                List<string> changed = AdminFlag.RemoveUnder(dir);
                foreach (string c in changed)
                {
                    logger.Info("Antes de iniciar: quitada la marca de administrador de " + c);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo revisar la marca de administrador");
            }
        }

        // Se abre otro juego desde Playnite con uno ya en marcha (pausado tras «Ir a Playnite»): como en las consolas, se pregunta
        // si se cierra el anterior. Con «Sí» se cierra y se abre el nuevo; con «No» no se abre nada y el anterior sigue como estaba.
        private void AskSwitchGame(OnGameStartingEventArgs args)
        {
            if (!settings.AskSwitchGame || args.Game == null)
            {
                return;
            }
            Game old;
            lock (gate)
            {
                old = currentGame;
            }
            if (old == null || old.Id == args.Game.Id || FindGamePids().Count == 0)
            {
                return;
            }
            logger.Info("Se va a abrir \"" + args.Game.Name + "\" con \"" + old.Name + "\" todavía abierto: se pregunta.");
            MessageBoxResult r = PlayniteApi.Dialogs.ShowMessage(
                Loc.T("«{0}» sigue abierto. ¿Cerrarlo y abrir «{1}»?", old.Name, args.Game.Name),
                Loc.T("Cambiar de juego"), MessageBoxButton.YesNo);
            if (r != MessageBoxResult.Yes)
            {
                args.CancelStartup = true;
                logger.Info("Cambio de juego cancelado por el usuario; \"" + old.Name + "\" sigue abierto.");
                return;
            }
            logger.Info("Se cierra \"" + old.Name + "\" para abrir \"" + args.Game.Name + "\".");
            EndGameCore();
            endedByMenu = false;
            lock (gate)
            {
                pausedPids.Clear();
            }
            mutedPids = new List<int>();
            DeleteRecovery();
        }

        // ---- Sesiones de juego (inicio y fin), para repartir por hora las capturas de las carpetas compartidas ----
        private readonly object sessionLock = new object();
        private readonly Dictionary<Guid, DateTime> sessionStarts = new Dictionary<Guid, DateTime>();

        private string SessionsFile()
        {
            return Path.Combine(GetPluginUserDataPath(), "sessions.txt");
        }

        private void SessionBegin(Game g)
        {
            if (g == null)
            {
                return;
            }
            lock (sessionLock)
            {
                sessionStarts[g.Id] = DateTime.UtcNow;
            }
        }

        private void SessionEnd(Game g)
        {
            if (g == null)
            {
                return;
            }
            try
            {
                lock (sessionLock)
                {
                    DateTime start;
                    if (!sessionStarts.TryGetValue(g.Id, out start))
                    {
                        return;
                    }
                    sessionStarts.Remove(g.Id);
                    File.AppendAllText(SessionsFile(), g.Id + "|" + start.Ticks + "|" + DateTime.UtcNow.Ticks + "\r\n");
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo guardar la sesión de juego");
            }
        }

        // Sesiones conocidas de un juego, en hora local (con un margen: la captura puede escribirse un poco después de cerrar).
        private List<DateTime[]> SessionsOf(Guid id)
        {
            List<DateTime[]> res = new List<DateTime[]>();
            try
            {
                lock (sessionLock)
                {
                    string prefix = id + "|";
                    if (File.Exists(SessionsFile()))
                    {
                        foreach (string line in File.ReadAllLines(SessionsFile()))
                        {
                            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            string[] p = line.Split('|');
                            long a, b;
                            if (p.Length >= 3 && long.TryParse(p[1], out a) && long.TryParse(p[2], out b))
                            {
                                res.Add(new[] { new DateTime(a, DateTimeKind.Utc).ToLocalTime().AddSeconds(-5), new DateTime(b, DateTimeKind.Utc).ToLocalTime().AddMinutes(2) });
                            }
                        }
                    }
                    DateTime start;
                    if (sessionStarts.TryGetValue(id, out start))
                    {
                        res.Add(new[] { start.ToLocalTime().AddSeconds(-5), DateTime.Now.AddMinutes(2) });
                    }
                }
            }
            catch
            {
            }
            return res;
        }

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            gameStartedAt = DateTime.UtcNow;
            SessionBegin(args.Game);
            browsing = false;
            Game startedGame = args.Game;
            Task.Run(() =>
            {
                // Los logros de AW Next se piden con el juego ya en marcha (AW Next lo reconoce por su .exe) y antes de abrir el menú.
                try
                {
                    Thread.Sleep(5000);
                    RequestAwInBackground(startedGame, true);
                }
                catch
                {
                }
            });
            rememberedMain = MenuAction.Back;
            Task.Run(() =>
            {
                try
                {
                    if (Cuc.Available)
                    {
                        Cuc.ClearDone();
                        Cuc.Forget();
                        Cuc.Read();
                    }
                }
                catch
                {
                }
            });
            if (settings.ShowMusic && autoMusicApps == null)
            {
                Task.Run(() => { try { GetMusicApps(); WarmMusicIcons(); } catch { } }); // detección de reproductores e iconos en segundo plano
            }
            SuppressPlayniteGuideFocus(true);
            List<int> leftover;
            lock (gate)
            {
                leftover = new List<int>(pausedPids);
                currentGame = args.Game;
                startedPid = args.StartedProcessId;
                gameStartUtc = DateTime.UtcNow;
                menuOpen = false;
                pausedPids.Clear();
            }
            foregroundPid = 0;
            recordingActive = false;
            noFocus = false;
            notPaused = false;
            mutedPids = new List<int>();
            logger.Info("Juego iniciado: " + args.Game.Name + " (PID inicial " + args.StartedProcessId + ")");
            StartGuardian();

            if (leftover.Count > 0)
            {
                logger.Warn("Había un juego pausado al iniciar otro; se reanuda: " + string.Join(",", leftover));
                Resume(leftover);
                AudioMuter.SetMute(leftover, false);
                DeleteRecovery();
            }

            // Un Playnite "siempre encima" taparía el juego recién iniciado.
            if (playniteHwnd != IntPtr.Zero)
            {
                NativeMethods.SetTopmost(playniteHwnd, false);
            }

            if (settings.MuteGame)
            {
                // Por si un cierre anterior dejó el juego silenciado en el mezclador de Windows.
                Task.Run(() =>
                {
                    try
                    {
                        Thread.Sleep(6000);
                        bool open;
                        lock (gate)
                        {
                            open = menuOpen;
                        }
                        if (!open)
                        {
                            AudioMuter.SetMute(FindGamePids(), false);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "No se pudo comprobar el silencio al iniciar");
                    }
                });
            }
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            SessionEnd(args.Game);
            try
            {
                Game curGame;
                lock (gate)
                {
                    curGame = currentGame;
                }
                if (curGame != null && args.Game != null && curGame.Id != args.Game.Id)
                {
                    // Terminó un juego anterior (cerrado al cambiar de juego) cuando el nuevo ya está en marcha: no se toca el estado del actual.
                    logger.Info("Juego detenido: " + args.Game.Name + " (no era el actual, \"" + curGame.Name + "\" sigue en marcha).");
                    return;
                }
                SuppressPlayniteGuideFocus(false);
                List<int> pids;
                lock (gate)
                {
                    pids = new List<int>(pausedPids);
                }
                if (pids.Count > 0)
                {
                    Resume(pids);
                    if (settings.MuteGame)
                    {
                        AudioMuter.SetMute(pids, false);
                    }
                }
                if (playniteHwnd != IntPtr.Zero)
                {
                    NativeMethods.SetTopmost(playniteHwnd, false);
                }
                lock (gate)
                {
                    currentGame = null;
                    startedPid = 0;
                    menuOpen = false;
                    pausedPids.Clear();
                }
                foregroundPid = 0;
                recordingActive = false;
                browsing = false;
                PauseTracker.ResumeAll();
                DeleteRecovery();
                CloseMenuWindow();
                noFocus = false;
                notPaused = false;
                mutedPids = new List<int>();
                HideCurtain();
                MutePlaynite(false);
                StopGuardian();
                if (playniteMinimizedByGuard)
                {
                    // Playnite se minimizó para que no tapara al overlay de capturas: se restaura al cerrar el juego.
                    playniteMinimizedByGuard = false;
                    ActivatePlayniteWindow();
                }
                // Si Playnite sigue minimizado u oculto (p. ej. tras cerrar un juego de administrador), se trae de vuelta.
                EnsurePlayniteVisible(true);
                logger.Info("Juego detenido: " + args.Game.Name);
                AdoptOtherRunningGame(args.Game);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error en OnGameStopped");
            }
            finally
            {
                stoppedSignal.Set();
            }
        }

        // Si al cerrar un juego queda otro abierto (se inició un segundo desde «Ir a Playnite»), el overlay pasa a ese juego.
        private void AdoptOtherRunningGame(Game stopped)
        {
            try
            {
                Game other = PlayniteApi.Database.Games.FirstOrDefault(g => g.IsRunning && (stopped == null || g.Id != stopped.Id));
                if (other == null)
                {
                    return;
                }
                lock (gate)
                {
                    currentGame = other;
                    startedPid = 0;
                    gameStartUtc = DateTime.UtcNow;
                    menuOpen = false;
                    pausedPids.Clear();
                }
                SuppressPlayniteGuideFocus(true);
                StartGuardian();
                logger.Info("Sigue abierto otro juego; el overlay pasa a: " + other.Name);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo pasar al otro juego abierto");
            }
        }

        // Integración opcional con Console Update Center (solo si está instalado; si no, no hace nada).
        private CucBridge cucBridge;
        private CucBridge Cuc
        {
            get
            {
                CucBridge b = cucBridge;
                if (b == null)
                {
                    b = new CucBridge(PlayniteApi);
                    cucBridge = b;
                }
                return b;
            }
        }

        // true mientras el panel de Console Update Center está abierto: el overlay no reacciona a nada del mando.
        private bool CucPanelOpen()
        {
            return Cuc.IsPanelOpen;
        }

        // Mando: navegación del menú y botón PS / Guide (pulsación corta y larga).
        public override void OnControllerButtonStateChanged(OnControllerButtonStateChangedArgs args)
        {
            try
            {
                string name = args.Button.ToString();
                bool pressed = args.State == ControllerInputState.Pressed;

                // Tarjeta de «versión nueva» abierta: el mando es suyo.
                UpdateNotifier un = updateNotifier;
                if (un != null && un.HandleButton(name, pressed))
                {
                    return;
                }

                if (CucPanelOpen())
                {
                    // Con el panel de Console Update Center abierto el mando es suyo: el overlay lo ignora por completo.
                    lock (guideLock)
                    {
                        guideDown = false;
                        guideFired = true;
                        if (guideTimer != null)
                        {
                            guideTimer.Dispose();
                            guideTimer = null;
                        }
                    }
                    return;
                }

                if (name == "Guide")
                {
                    if (pressed)
                    {
                        logger.Info("Mando: botón Guide pulsado");
                    }
                    if (settings.UseGuideButton && hwndSource != null)
                    {
                        OnGuide(pressed);
                    }
                    return;
                }

                if (browsing && pressed && name == "A")
                {
                    OnBrowseAccept();
                }

                if ((name == "Back" || name == "Start") && settings.UseChordButton && hwndSource != null)
                {
                    OnChord(name == "Back", pressed);
                }

                if (name == "Back" || PadChordToken(name) != null)
                {
                    OnPadChords(name, pressed);
                }

                if (settings.UseCloseChord && (name == "Start" || name == "LeftShoulder"))
                {
                    if (name == "LeftShoulder" && pressed)
                    {
                        logger.Info("Mando: botón LB pulsado (atajo de cierre)");
                    }
                    OnCloseChord(name, pressed);
                }

                MenuWindow w = activeMenu;
                // Con Start pulsado, LB forma parte del atajo de cierre: no debe cambiar de pista. Con el reproductor externo delante,
                // el mando no mueve el menú oculto.
                bool partOfCloseChord = settings.UseCloseChord && name == "LeftShoulder" && closeStartDown;
                // Start pulsado y soltado solo (sin otro botón en medio, para no chocar con los atajos Start+LB o Select+Start):
                // con el menú principal abierto, abre Descargas.
                if (name == "Start")
                {
                    if (pressed)
                    {
                        startTapDown = true;
                        startTapAt = DateTime.UtcNow;
                    }
                    else if (startTapDown)
                    {
                        startTapDown = false;
                        if (w != null && !extPlayerActive && (DateTime.UtcNow - startTapAt).TotalMilliseconds < 700)
                        {
                            w.Dispatcher.BeginInvoke(new Action(() => w.HandleButton("StartTap")));
                        }
                    }
                }
                else if (pressed)
                {
                    startTapDown = false;
                }
                // Con el navegador de la ayuda delante, el mando hace de ratón (puntero, clic, desplazar, atrás/adelante).
                if (extPlayerActive && PadMouse.Active && name != "B" && name != "Y" && PadMouse.Button(name, pressed))
                {
                    return;
                }
                // Con el reproductor o el navegador externo delante, B vuelve al menú (como Guía).
                if (w != null && pressed && extPlayerActive && (name == "B" || (name == "Y" && extPlayerKeepOpen)))
                {
                    logger.Info("Mando: " + name + " con la ventana externa abierta, se vuelve al menú.");
                    ReturnFromExternal(name == "Y");
                    return;
                }
                if (w != null && pressed && !extPlayerActive && !partOfCloseChord)
                {
                    w.Dispatcher.BeginInvoke(new Action(() => w.HandleButton(name)));
                }
            }
            catch
            {
            }
        }

        // Select + botón mantenidos 0,7 s (opcional, se elige en Ajustes): lanza el atajo de «Guardar clip», «Grabar vídeo» o «Capturar
        // pantalla» sin abrir el menú ni pausar el juego. Así la Game Bar conserva la grabación de lo que acaba de pasar (con el menú,
        // el juego se pausa y la grabación empieza de cero al volver) y no hay que esperar a volver al juego.
        private const int PadHoldMs = 700;
        private readonly object padLock = new object();
        private bool padBackDown;
        private readonly HashSet<string> padTokensDown = new HashSet<string>();
        private readonly HashSet<string> padFired = new HashSet<string>();
        private readonly Dictionary<string, System.Threading.Timer> padTimers = new Dictionary<string, System.Threading.Timer>();

        // Botón del mando que puede formar combinación con Select (null si no).
        private static string PadChordToken(string name)
        {
            switch (name)
            {
                case "RightShoulder": return "rb";
                case "LeftShoulder": return "lb";
                case "X": return "x";
                case "Y": return "y";
                default: return null;
            }
        }

        // Acciones configuradas: combinación -> acción (si dos acciones usan la misma, vale la primera: clip, grabar, captura).
        private List<KeyValuePair<string, string>> PadChordActions()
        {
            List<KeyValuePair<string, string>> res = new List<KeyValuePair<string, string>>();
            string[][] cfg =
            {
                new[] { "clip", settings.ClipChord },
                new[] { "record", settings.RecordChord },
                new[] { "shot", settings.ScreenshotChord }
            };
            HashSet<string> used = new HashSet<string>();
            foreach (string[] c in cfg)
            {
                if (!string.IsNullOrEmpty(c[1]) && used.Add(c[1]))
                {
                    res.Add(new KeyValuePair<string, string>(c[1], c[0]));
                }
            }
            return res;
        }

        private void OnPadChords(string name, bool pressed)
        {
            List<KeyValuePair<string, string>> actions = PadChordActions();
            lock (padLock)
            {
                if (name == "Back")
                {
                    padBackDown = pressed;
                }
                else
                {
                    string t = PadChordToken(name);
                    if (t != null)
                    {
                        if (pressed) padTokensDown.Add(t); else padTokensDown.Remove(t);
                    }
                }
                foreach (KeyValuePair<string, string> a in actions)
                {
                    string token = a.Key, act = a.Value;
                    bool both = padBackDown && padTokensDown.Contains(token);
                    System.Threading.Timer tm;
                    padTimers.TryGetValue(act, out tm);
                    if (both && !padFired.Contains(act) && tm == null)
                    {
                        string actCopy = act;
                        padTimers[act] = new System.Threading.Timer(_ => PadChordHeld(actCopy), null, PadHoldMs, Timeout.Infinite);
                    }
                    else if (!both)
                    {
                        if (tm != null)
                        {
                            tm.Dispose();
                            padTimers.Remove(act);
                        }
                        if (!padBackDown && !padTokensDown.Contains(token))
                        {
                            padFired.Remove(act);
                        }
                    }
                }
            }
        }

        private void PadChordHeld(string act)
        {
            string token = null;
            foreach (KeyValuePair<string, string> a in PadChordActions())
            {
                if (a.Value == act)
                {
                    token = a.Key;
                }
            }
            lock (padLock)
            {
                if (token == null || !(padBackDown && padTokensDown.Contains(token)) || padFired.Contains(act))
                {
                    return;
                }
                padFired.Add(act);
                System.Threading.Timer tm;
                if (padTimers.TryGetValue(act, out tm))
                {
                    tm.Dispose();
                    padTimers.Remove(act);
                }
            }
            try
            {
                Game cg;
                bool inGame;
                lock (gate)
                {
                    cg = currentGame;
                    inGame = currentGame != null && !menuOpen;
                }
                string keys = act == "clip" ? settings.ClipKeys : (act == "record" ? settings.RecordKeys : settings.ScreenshotKeys);
                if (!inGame || activeMenu != null || browsing || !KeyChord.IsValid(keys))
                {
                    return;
                }
                Diag.Enabled = settings.Diagnostics;
                logger.Info("Mando: Select + " + token.ToUpperInvariant() + " mantenidos; atajo de " + act + " sin abrir el menú.");
                UiFeedback.Pulse(120, 0.6);
                DateTime since = DateTime.Now.AddSeconds(-1);
                bool ok = KeyChord.Send(keys);
                logger.Info("Atajo (" + keys + ") enviado: " + ok + ". Primer plano: " +
                            NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
                if (act == "clip")
                {
                    WatchNewClip(since);
                }
                else if (act == "shot")
                {
                    LearnCaptureFolder(cg, since);
                }
                else if (act == "record" && ok)
                {
                    OnRecordShortcutSent();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo lanzar la captura con la combinación de mando");
            }
        }

        // Start + LB mantenidos 1,5 s: cierra el juego, con el menú cerrado o abierto (el atajo mantenido tiene prioridad).
        private const int CloseHoldMs = 1500;
        private readonly object closeLock = new object();
        private bool closeStartDown;
        private bool startTapDown;
        private DateTime startTapAt;
        private bool pendingDownloadsKey;
        private MenuAction? downloadsReturnRow;   // fila del cursor cuando Descargas se abrió con Start   // la pantalla principal que se va a abrir admite Start = Descargas
        private bool closeLbDown;
        private System.Threading.Timer closeTimer;

        private void OnCloseChord(string name, bool pressed)
        {
            lock (closeLock)
            {
                if (name == "Start")
                {
                    if (pressed)
                    {
                        logger.Info("Mando: Start pulsado (atajo de cierre)");
                    }
                    closeStartDown = pressed;
                }
                else
                {
                    closeLbDown = pressed;
                }
                bool both = closeStartDown && closeLbDown;
                if (both && closeTimer == null)
                {
                    closeTimer = new System.Threading.Timer(_ => CloseHeld(), null, CloseHoldMs, Timeout.Infinite);
                }
                else if (!both && closeTimer != null)
                {
                    closeTimer.Dispose();
                    closeTimer = null;
                }
            }
        }

        private void CloseHeld()
        {
            lock (closeLock)
            {
                if (!(closeStartDown && closeLbDown))
                {
                    return;
                }
                if (closeTimer != null)
                {
                    closeTimer.Dispose();
                    closeTimer = null;
                }
            }
            bool menuIsOpen = activeMenu != null;
            logger.Info("Mando: Start + LB mantenidos, cerrando el juego" + (menuIsOpen ? " (con el menú abierto)" : ""));
            UiFeedback.Pulse(200, 0.8);
            if (menuIsOpen)
            {
                if (extPlayerActive || switching)
                {
                    return;
                }
                // El bucle del menú ve la marca al volver y no reanuda el juego ni vuelve a mostrar la pantalla principal.
                endFromChord = true;
                Task.Run(() =>
                {
                    try
                    {
                        EndGameWithSplash();
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Error al finalizar el juego (Start + LB)");
                    }
                    finally
                    {
                        endFromChord = false;
                    }
                });
                return;
            }
            Task.Run(() => OnEndHotkey());
        }

        // Select/Back + Start mantenidos: abre o cierra el menú (como una pulsación corta del botón Guía).
        private const int ChordHoldMs = 1000;
        private readonly object chordLock = new object();
        private bool backDown;
        private bool startDown;
        private bool chordFired;
        private System.Threading.Timer chordTimer;

        private void OnChord(bool isBack, bool pressed)
        {
            lock (chordLock)
            {
                if (isBack)
                {
                    backDown = pressed;
                }
                else
                {
                    startDown = pressed;
                }
                if (pressed && backDown && startDown && !chordFired)
                {
                    if (chordTimer != null)
                    {
                        chordTimer.Dispose();
                    }
                    chordTimer = new System.Threading.Timer(_ => ChordHeld(), null, ChordHoldMs, Timeout.Infinite);
                }
                else if (!pressed)
                {
                    if (chordTimer != null)
                    {
                        chordTimer.Dispose();
                        chordTimer = null;
                    }
                    if (!backDown && !startDown)
                    {
                        chordFired = false;
                    }
                }
            }
        }

        private void ChordHeld()
        {
            lock (chordLock)
            {
                if (!backDown || !startDown || chordFired)
                {
                    return;
                }
                chordFired = true;
            }
            logger.Info("Mando: Select + Start mantenidos");
            FireGuide(false);
        }

        // Algunos mandos (o programas como GameHQ que reenvían el botón) generan varias pulsaciones de Guide en menos de medio segundo:
        // la 2.ª cerraba el menú nada más abrirlo y la 3.ª lo volvía a abrir, en bucle. Tras una pulsación atendida se ignoran las que
        // lleguen en los 700 ms siguientes (el menú tarda más que eso en abrirse, así que no se pierde nada útil).
        private int lastGuideFireTick = Environment.TickCount - 100000;
        private bool guideIgnoredDown;

        private void OnGuide(bool pressed)
        {
            if (pressed)
            {
                lock (guideLock)
                {
                    if (guideDown || guideIgnoredDown)
                    {
                        return;
                    }
                    if (unchecked(Environment.TickCount - lastGuideFireTick) < 700)
                    {
                        guideIgnoredDown = true;
                        logger.Info("Botón Guide: pulsación repetida a los " + unchecked(Environment.TickCount - lastGuideFireTick) + " ms; se ignora.");
                        return;
                    }
                    guideDown = true;
                    guideFired = false;
                    if (guideTimer != null)
                    {
                        guideTimer.Dispose();
                    }
                    guideTimer = new System.Threading.Timer(_ => GuideHeld(), null, settings.LongPressMs, Timeout.Infinite);
                }
                if (!guidePopSuppressed)
                {
                    Task.Run(() => PreCover());
                }
                return;
            }

            bool fire;
            lock (guideLock)
            {
                if (guideIgnoredDown)
                {
                    guideIgnoredDown = false;
                    return;
                }
                guideDown = false;
                fire = !guideFired;
                guideFired = true;
                if (guideTimer != null)
                {
                    guideTimer.Dispose();
                    guideTimer = null;
                }
            }
            if (fire)
            {
                FireGuide(false);
            }
        }

        // Playnite se pone delante por sí solo al pulsar PS. Para que no se vea, el telón oscuro se
        // coloca ya al pulsar (si hay un juego delante); si al final no se abre el menú, se quita.
        private void PreCover()
        {
            try
            {
                Game g;
                bool skip;
                lock (gate)
                {
                    g = currentGame;
                    skip = menuOpen || busy || dialogOpen;
                }
                // Playnite se adelanta a este código al pulsar PS: puede que el primer plano ya no sea el juego.
                // Por eso también vale que el juego lo tuviera hace un instante.
                bool recentlyInGame = lastGameFgPid != 0 && unchecked(Environment.TickCount - lastGameFgTick) < 1500;
                if (g == null || skip || activeMenu != null || !(IsForegroundGame(g) || recentlyInGame))
                {
                    return;
                }
                int fgp = ProcessGuard.GetForegroundPid();
                if (recentlyInGame && fgp != lastGameFgPid)
                {
                    fgp = lastGameFgPid;
                }
                if (fgp > 0 && NativeMethods.IsElevated(fgp) == 1 && NativeMethods.IsElevated(Process.GetCurrentProcess().Id) == 0)
                {
                    return; // juego elevado: no hay cambio de pantalla que tapar
                }
                ShowCurtain();
                Thread.Sleep(2500);
                lock (gate)
                {
                    skip = menuOpen || busy || dialogOpen;
                }
                if (!skip && activeMenu == null)
                {
                    HideCurtain();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Error al preparar el telón");
            }
        }

        private bool IsForegroundGame(Game g)
        {
            int pid = ProcessGuard.GetForegroundPid();
            if (pid == 0 || pid == Process.GetCurrentProcess().Id)
            {
                return false;
            }
            if (pid == startedPid)
            {
                return true;
            }
            string path = NativeMethods.GetProcessPath(pid);
            if (string.IsNullOrEmpty(path) || string.IsNullOrWhiteSpace(g.InstallDirectory))
            {
                return false;
            }
            try
            {
                string dir = PlayniteApi.ExpandGameVariables(g, g.InstallDirectory).TrimEnd('\\') + "\\";
                return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private void GuideHeld()
        {
            lock (guideLock)
            {
                if (!guideDown || guideFired)
                {
                    return;
                }
                guideFired = true;
                guideDown = false;
            }
            FireGuide(true);
        }

        private void FireGuide(bool longPress)
        {
            lastGuideFireTick = Environment.TickCount;
            logger.Info("Botón PS / Guide: " + (longPress ? "pulsación larga" : "pulsación corta"));
            MenuWindow w = activeMenu;
            if (w != null)
            {
                if (!longPress)
                {
                    w.Dispatcher.BeginInvoke(new Action(() => w.Cancel()));
                }
                return;
            }
            Task.Run(() => HandleGesture(longPress));
        }

        // Silencia el audio de Playnite (su música de fondo) mientras el menú del plugin está abierto.
        // Playnite crea su sesión de audio cuando le conviene, por eso se reaplica cada segundo.
        // Con delayMs > 0 el desilenciado se hace tarde, salvo que mientras tanto se vuelva a silenciar.
        private void MutePlaynite(bool mute, int delayMs = 0)
        {
            int gen = Interlocked.Increment(ref muteGen);
            playniteMuted = mute;
            if (mute)
            {
                ApplyPlayniteMute(true);
                Task.Run(() =>
                {
                    while (true)
                    {
                        Thread.Sleep(1000);
                        if (gen != Volatile.Read(ref muteGen))
                        {
                            return;
                        }
                        ApplyPlayniteMute(true);
                    }
                });
                return;
            }

            if (delayMs <= 0)
            {
                ApplyPlayniteMute(false);
                return;
            }
            Task.Run(() =>
            {
                Thread.Sleep(delayMs);
                if (gen == Volatile.Read(ref muteGen))
                {
                    ApplyPlayniteMute(false);
                }
            });
        }

        // Cada silenciado nuevo invalida los reintentos de desilenciado pendientes.
        private static volatile int muteEpoch;

        private static int ApplyPlayniteMute(bool mute, bool fullVolume = false)
        {
            try
            {
                int epoch = mute ? Interlocked.Increment(ref muteEpoch) : muteEpoch;
                int touched = AudioMuter.SetMute(new List<int> { Process.GetCurrentProcess().Id }, mute, fullVolume);
                if (!mute && touched == 0)
                {
                    // Windows solo ve las sesiones de audio activas: si Playnite no tiene sonido en ese momento,
                    // la orden no encuentra nada y la sesión se queda silenciada. Se reintenta hasta que aparezca.
                    RetryUnmute(epoch, fullVolume);
                }
                return touched;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo cambiar el silencio de Playnite");
                return 0;
            }
        }

        private static void RetryUnmute(int epoch, bool fullVolume)
        {
            Task.Run(() =>
            {
                for (int i = 0; i < 40; i++)
                {
                    Thread.Sleep(50);
                    if (epoch != muteEpoch)
                    {
                        return;
                    }
                    try
                    {
                        if (AudioMuter.SetMute(new List<int> { Process.GetCurrentProcess().Id }, false, fullVolume) > 0)
                        {
                            logger.Info("Audio de Playnite desilenciado tras " + ((i + 1) * 50) + " ms");
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }
                }
                logger.Warn("No se encontró la sesión de audio de Playnite para desilenciarla");
            });
        }

        // El botón Guide/PS lo gestiona este plugin. Si Playnite tiene activada "El botón Guide enfoca Playnite", Playnite se trae a sí
        // mismo al frente justo al pulsar PS (se ve un salto de su pantalla antes de que salga el menú). Mientras hay un juego en
        // marcha se activa en Playnite "solo cuando no hay juego en ejecución" (ajuste que ya existe) y se restaura al terminar.
        private bool guideRestoreNeeded;
        // true cuando Playnite ya no se adelanta al pulsar Guía mientras hay juego: no hace falta el telón previo.
        private bool guidePopSuppressed;

        private void SuppressPlayniteGuideFocus(bool on)
        {
            try
            {
                if (!on)
                {
                    guidePopSuppressed = false;
                }
                if (on == guideRestoreNeeded)
                {
                    return;
                }
                object api = PlayniteApi.ApplicationSettings;
                System.Reflection.PropertyInfo fp = api.GetType().GetProperty("Fullscreen");
                object fsApi = fp != null ? fp.GetValue(api, null) : null;
                System.Reflection.FieldInfo sf = fsApi != null
                    ? fsApi.GetType().GetField("settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    : null;
                object fs = sf != null ? sf.GetValue(fsApi) : null;
                if (fs == null)
                {
                    return;
                }
                System.Reflection.PropertyInfo focus = fs.GetType().GetProperty("GuideButtonFocus");
                System.Reflection.PropertyInfo only = fs.GetType().GetProperty("GuideButtonFocusOnlyWhenNoGameRunning");
                if (focus == null || only == null)
                {
                    return;
                }
                if (on)
                {
                    bool f = (bool)focus.GetValue(fs, null);
                    bool o = (bool)only.GetValue(fs, null);
                    guidePopSuppressed = true;
                    if (f && !o)
                    {
                        only.SetValue(fs, true, null);
                        guideRestoreNeeded = true;
                        logger.Info("Playnite: 'Guide enfoca Playnite' limitado a cuando no hay juego (se restaura al cerrar el juego).");
                    }
                }
                else
                {
                    only.SetValue(fs, false, null);
                    guideRestoreNeeded = false;
                    logger.Info("Playnite: ajuste del botón Guide restaurado.");
                }
            }
            catch (Exception ex)
            {
                logger.Info("No se pudo ajustar el botón Guide de Playnite: " + ex.Message);
            }
        }

        // Telón: ventana oscura a pantalla completa que tapa Playnite mientras dura el menú,
        // para que no se vea parpadear al cambiar de pantalla.
        private void ShowCurtain()
        {
            ShowCurtain(IntPtr.Zero);
        }

        private IntPtr curtainThumb = IntPtr.Zero;

        // freeze = ventana del juego cuya imagen (en directo o congelada si está pausado) se muestra a pantalla completa en el telón:
        // así, entre pantallas, se sigue viendo el juego y no un fondo oscuro ni Playnite. Sin imagen válida el telón es oscuro.
        private void ShowCurtain(IntPtr freeze)
        {
            ShowCurtain(freeze, null);
        }

        // El telón se crea con el juego delante. Si el juego va en pantalla completa exclusiva a otra resolución (p. ej. 1080p en una
        // tele 4K), al abrir el menú la pantalla vuelve a la del escritorio y el telón se quedaba con el tamaño antiguo: tapaba solo
        // una esquina y por el resto se veía Playnite. Aquí se reajusta al tamaño actual de la pantalla. Llamar desde el hilo de la UI.
        private void FitCurtain(Window w)
        {
            try
            {
                IntPtr h = curtainHwnd;
                NativeMethods.RECT cr;
                if (h == IntPtr.Zero || !NativeMethods.GetWindowRect(h, out cr))
                {
                    return;
                }
                // Medidas nativas y leídas ahora: las de WPF (SystemParameters) pueden seguir con la resolución anterior.
                int sw = NativeMethods.ScreenWidth(), sh = NativeMethods.ScreenHeight();
                int cw = cr.Right - cr.Left, ch = cr.Bottom - cr.Top;
                if (sw <= 0 || sh <= 0 || (cr.Left == 0 && cr.Top == 0 && cw == sw && ch == sh))
                {
                    return;
                }
                logger.Info("Telón: reajustado de " + cw + "x" + ch + " (" + cr.Left + "," + cr.Top + ") a " + sw + "x" + sh);
                NativeMethods.SetWindowPos(h, IntPtr.Zero, 0, 0, sw, sh, 0x0004 | 0x0010); // SWP_NOZORDER | SWP_NOACTIVATE
                if (curtainThumb != IntPtr.Zero)
                {
                    curtainThumbW = sw;
                    curtainThumbH = sh;
                }
            }
            catch (Exception ex)
            {
                logger.Info("Telón: no se pudo reajustar (" + ex.Message + ")");
            }
        }

        // Pone en el telón una imagen fija (la del menú) encima de la del juego, o la quita para volver a ver el juego.
        private void CurtainCover(ImageSource cover)
        {
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Window w = curtain;
                    if (w == null)
                    {
                        return;
                    }
                    FitCurtain(w);
                    // Si el telón ya muestra esa misma imagen no se vuelve a montar (evita un repintado innecesario).
                    if (cover == null || !ReferenceEquals(cover, curtainCoverSrc) || !(w.Content is Grid))
                    {
                        w.Content = cover != null ? CurtainContent(cover) : null;
                        if (cover == null)
                        {
                            curtainCoverSrc = null;
                        }
                    }
                    if (curtainThumb != IntPtr.Zero && curtainThumbW > 0)
                    {
                        // La miniatura DWM se pinta por encima del contenido de la ventana: con la imagen fija del menú pasa a
                        // ocupar solo el hueco de la miniatura del juego (que la imagen fija no recoge); sin ella, toda la pantalla.
                        PlaceCurtainThumb(cover != null);
                    }
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo cambiar la imagen del telón");
            }
        }

        private int curtainThumbW, curtainThumbH;
        private Image curtainBlurImg;
        private ImageSource curtainCoverSrc;
        private System.Windows.Shapes.Rectangle curtainDim;

        // Imagen fija del menú para el telón, con una copia difuminada y un velo oscuro encima (ocultos) para cuando
        // Descargas se abre por encima: el menú se ve congelado y desenfocado detrás del panel, como en una consola.
        private UIElement CurtainContent(ImageSource cover)
        {
            Grid g = new Grid();
            curtainCoverSrc = cover;
            g.Children.Add(new Image { Source = cover, Stretch = Stretch.Fill });
            curtainBlurImg = new Image
            {
                Source = cover,
                Stretch = Stretch.Fill,
                Opacity = 0,
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 28, KernelType = System.Windows.Media.Effects.KernelType.Gaussian }
            };
            g.Children.Add(curtainBlurImg);
            curtainDim = new System.Windows.Shapes.Rectangle { Fill = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)), Opacity = 0 };
            g.Children.Add(curtainDim);
            return g;
        }

        // Difumina (o devuelve a nítida) la imagen fija del menú en el telón, con una transición corta. Espera a que termine.
        private void CurtainBlur(bool on)
        {
            try
            {
                bool any = false;
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Image b = curtainBlurImg;
                    System.Windows.Shapes.Rectangle d = curtainDim;
                    Grid g = curtain != null ? curtain.Content as Grid : null;
                    if (g == null || b == null || d == null || !g.Children.Contains(b))
                    {
                        return;
                    }
                    any = true;
                    TimeSpan t = TimeSpan.FromMilliseconds(UiFeedback.Animations ? 200 : 1);
                    b.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 1 : 0, t));
                    d.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 0.25 : 0, t));
                });
                if (any && UiFeedback.Animations)
                {
                    Thread.Sleep(210);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo difuminar el telón");
            }
        }

        // Ventana del panel de Descargas (Console Update Center): la ventana visible más grande de Playnite que no es
        // la principal, el telón ni el menú.
        private IntPtr FindCucPanelWindow()
        {
            IntPtr main = IntPtr.Zero;
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    if (Application.Current != null && Application.Current.MainWindow != null)
                    {
                        main = new WindowInteropHelper(Application.Current.MainWindow).Handle;
                    }
                });
            }
            catch
            {
            }
            uint own = (uint)Process.GetCurrentProcess().Id;
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            IntPtr cur = curtainHwnd;
            NativeMethods.EnumWindows((h, l) =>
            {
                try
                {
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(h, out pid);
                    if (pid != own || h == main || h == cur || !NativeMethods.IsWindowVisible(h))
                    {
                        return true;
                    }
                    NativeMethods.RECT r;
                    if (NativeMethods.GetWindowRect(h, out r))
                    {
                        long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                        if (area > bestArea)
                        {
                            bestArea = area;
                            best = h;
                        }
                    }
                }
                catch
                {
                }
                return true;
            }, IntPtr.Zero);
            return bestArea > 200 * 200 ? best : IntPtr.Zero;
        }
        private int[] curtainPip;   // hueco de la miniatura del juego en la imagen fija del menú (x, y, ancho, alto) o null

        private void PlaceCurtainThumb(bool covered)
        {
            int[] r = curtainPip;
            if (!covered)
            {
                DwmThumb.Place(curtainThumb, 0, 0, curtainThumbW, curtainThumbH, true);
            }
            else if (r != null)
            {
                DwmThumb.Place(curtainThumb, r[0], r[1], r[0] + r[2], r[1] + r[3], true);
            }
            else
            {
                DwmThumb.Place(curtainThumb, 0, 0, curtainThumbW, curtainThumbH, false);
            }
        }

        private void ShowCurtain(IntPtr freeze, ImageSource cover)
        {
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    if (curtain != null)
                    {
                        return;
                    }
                    Window w = new Window
                    {
                        WindowStyle = WindowStyle.None,
                        ResizeMode = ResizeMode.NoResize,
                        ShowInTaskbar = false,
                        Topmost = true,
                        ShowActivated = false,
                        Focusable = false,
                        Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x0F, 0x14)),
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = 0,
                        Top = 0,
                        Width = SystemParameters.PrimaryScreenWidth,
                        Height = SystemParameters.PrimaryScreenHeight
                    };
                    if (cover != null)
                    {
                        w.Content = CurtainContent(cover);
                    }
                    w.Show();
                    curtain = w;
                    curtainHwnd = new WindowInteropHelper(w).Handle;
                    NativeMethods.MakeClickThrough(curtainHwnd);
                    if (freeze != IntPtr.Zero && NativeMethods.IsWindow(freeze) && !NativeMethods.IsMinimized(freeze))
                    {
                        try
                        {
                            int sw, sh;
                            IntPtr th = DwmThumb.Register(curtainHwnd, freeze, out sw, out sh);
                            NativeMethods.RECT cr;
                            if (th != IntPtr.Zero && NativeMethods.GetWindowRect(curtainHwnd, out cr))
                            {
                                int cw = cr.Right - cr.Left, ch = cr.Bottom - cr.Top;
                                double ar = (double)sw / sh, car = (double)cw / ch;
                                // Solo si el juego ocupa la pantalla (si va en ventana, el telón oscuro es lo correcto).
                                if (cw > 0 && ch > 0 && Math.Abs(ar - car) < 0.05 && sw >= cw * 0.8)
                                {
                                    curtainThumb = th;
                                    curtainThumbW = cw;
                                    curtainThumbH = ch;
                                    PlaceCurtainThumb(cover != null);
                                }
                                else
                                {
                                    DwmThumb.Unregister(th);
                                    logger.Info("Telón: el juego (" + sw + "x" + sh + ") no ocupa la pantalla (" + cw + "x" + ch + "); telón oscuro");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Info("Telón: sin imagen del juego (" + ex.Message + ")");
                        }
                    }
                    // Esperar a que el telón se haya pintado de verdad antes de traer Playnite.
                    bool painted = false;
                    w.ContentRendered += (s2, e2) => painted = true;
                    DateTime limit = DateTime.UtcNow.AddMilliseconds(120); // en el log casi siempre agotaba los 400 ms sin recibir el aviso: se acorta
                    while (!painted && DateTime.UtcNow < limit)
                    {
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
                        Thread.Sleep(10);
                    }
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar el telón");
            }
        }

        private void RaiseCurtain()
        {
            IntPtr h = curtainHwnd;
            if (h != IntPtr.Zero)
            {
                NativeMethods.RaiseTopmostNoActivate(h);
            }
        }

        private void HideCurtain()
        {
            HideCurtain(false);
        }

        // fade se conserva por compatibilidad: el telón ya no se desvanece (muestra la misma imagen que el juego, el corte no se nota).
        private void HideCurtain(bool fade)
        {
            try
            {
                if (curtain == null)
                {
                    return;
                }
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Window w = curtain;
                    if (w == null)
                    {
                        return;
                    }
                    curtain = null;
                    curtainHwnd = IntPtr.Zero;
                    DwmThumb.Unregister(curtainThumb);
                    curtainThumb = IntPtr.Zero;
                    curtainThumbW = curtainThumbH = 0;
                    w.Close();
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo quitar el telón");
            }
        }

        // Vigilante: si el juego pausado desaparece (cierre, fallo), limpia el estado del menú.
        // Mientras se juega, vigila las descargas de Console Update Center para poder avisar de las terminadas en el menú.
        private void PollCuc()
        {
            try
            {
                bool playing;
                lock (gate)
                {
                    playing = currentGame != null;
                }
                if (playing && Cuc.Available)
                {
                    Cuc.Read();
                }
            }
            catch
            {
            }
        }

        private void WatchdogTick()
        {
            try
            {
                PauseTracker.Prune();
                PollCuc();
                List<int> pids;
                bool open;
                lock (gate)
                {
                    pids = new List<int>(pausedPids);
                    open = menuOpen;
                }
                if (!open || pids.Count == 0 || pids.Any(IsAlive))
                {
                    return;
                }
                logger.Warn("Vigilante: el juego pausado ya no existe; se limpia el estado del menú.");
                PauseTracker.Resume(pids);
                lock (gate)
                {
                    pausedPids.Clear();
                    menuOpen = false;
                }
                foregroundPid = 0;
                DeleteRecovery();
                CloseMenuWindow();
                HideCurtain();
                MutePlaynite(false);
                if (playniteHwnd != IntPtr.Zero)
                {
                    NativeMethods.SetTopmost(playniteHwnd, false);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Error en el vigilante");
            }
        }

        // ------------------------------------------------------------------
        // Atajos
        // ------------------------------------------------------------------

        private void RegisterHotkeys()
        {
            if (hwndSource == null)
            {
                return;
            }
            NativeMethods.UnregisterHotKey(hwndSource.Handle, HOTKEY_ID);
            NativeMethods.UnregisterHotKey(hwndSource.Handle, END_ID);

            uint mods = MOD_NOREPEAT;
            if (settings.UseCtrl) mods |= MOD_CONTROL;
            if (settings.UseAlt) mods |= MOD_ALT;
            if (settings.UseShift) mods |= MOD_SHIFT;

            bool ok1 = NativeMethods.RegisterHotKey(hwndSource.Handle, HOTKEY_ID, mods, (uint)settings.MenuVk);
            bool ok2 = NativeMethods.RegisterHotKey(hwndSource.Handle, END_ID, mods, (uint)settings.EndVk);
            logger.Info("Atajo del menú " + settings.Combo(settings.MenuKey) + " registrado: " + ok1);
            logger.Info("Atajo de finalizar " + settings.Combo(settings.EndKey) + " registrado: " + ok2);
            if (!ok1)
            {
                Notify(Loc.T("No se pudo registrar {0}. Puede que otro programa lo esté usando.", settings.Combo(settings.MenuKey)));
            }
            if (!ok2)
            {
                Notify(Loc.T("No se pudo registrar {0}. Puede que otro programa lo esté usando.", settings.Combo(settings.EndKey)));
            }
        }

        // Se llama al guardar los ajustes.
        private void ApplyFeedback()
        {
            UiFeedback.Apply(settings.AnimationsEnabled, settings.SoundsEnabled, settings.SoundVolume, settings.VibrationEnabled);
            MenuLook.Apply(settings);
            MenuWindow.GuideVideoOn = settings.GuideVideo;
            MenuWindow.GuideAiOn = settings.GuideAi;
            GuideHelp.UserYtDlp = settings.YtDlpPath;
        }

        // ---------- Ayuda de logros pendientes (guía en vídeo, navegador, IA) ----------

        private string GuideGameName()
        {
            Game g = currentGame;
            return g != null ? (g.Name ?? "") : "";
        }

        // Abre la búsqueda de una guía del logro. Por defecto, en una ventana propia de Edge o Chrome a pantalla completa (modo
        // aplicación, con un perfil aparte: sin las pestañas ni la sesión del usuario) que B cierra del todo. Con «Navegador del PC»
        // se usa el navegador del usuario. En ambos casos el mando hace de ratón mientras la ventana está delante (PadMouse).
        private bool GuideOpenBrowser(AchievementItem a)
        {
            // En el idioma del menú («guía logro» en español); en inglés si no hay palabras para ese idioma.
            string words = GuideHelp.LocalGuideWord() ?? "achievement guide";
            // El nombre del logro, entre comillas: se busca esa frase exacta.
            string q = Uri.EscapeDataString((GuideGameName() + " \"" + (a.Name ?? "").Replace("\"", "").Trim() + "\" " + words).Trim());
            string region = GuideHelp.SearchRegion();
            string url = "https://duckduckgo.com/?q=" + q + (region != null ? "&kl=" + region : "");
            if (settings.GuideBrowser != "system")
            {
                string exe = FindAppBrowser();
                if (exe != null)
                {
                    bool ok = false;
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        string profile = Path.Combine(GetPluginUserDataPath(), "guide-browser");
                        ProcessStartInfo psi = new ProcessStartInfo(exe)
                        {
                            // Modo aplicación a pantalla completa. (El modo quiosco dejaba la página en blanco con Edge.)
                            Arguments = "\"--app=" + url + "\" --start-fullscreen \"--user-data-dir=" + profile + "\"" +
                                        " --no-first-run --no-default-browser-check --disable-background-mode --disable-session-crashed-bubble" +
                                        // Edge y Chrome dejan de pintar una ventana tapada por otra (aquí, el menú, que se queda delante hasta
                                        // que el navegador ocupa la pantalla) y no vuelven a pintar hasta recibir una pulsación: se veía en gris.
                                        " --disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding",
                            UseShellExecute = false
                        };
                        ok = OpenExternalStart(psi, false, 15000, true, true);
                    });
                    if (ok)
                    {
                        logger.Info("Ayuda del logro: búsqueda en ventana propia (" + Path.GetFileName(exe) + ").");
                        return true;
                    }
                }
                else
                {
                    logger.Info("Ayuda del logro: no se encontró Edge ni Chrome; se usa el navegador del PC.");
                }
            }
            return GuideOpenSystemBrowser(url);
        }

        // Edge (viene con Windows), Chrome o Brave: los tres aceptan el modo aplicación. Null si no hay ninguno.
        private static string FindAppBrowser()
        {
            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] tries =
                {
                    Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"),
                    Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"),
                    Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"),
                    Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"),
                    Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe"),
                    Path.Combine(pf, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                    Path.Combine(local, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
                };
                foreach (string t in tries)
                {
                    if (!string.IsNullOrEmpty(t) && File.Exists(t))
                    {
                        return t;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private bool GuideOpenSystemBrowser(string url)
        {
            bool ok = false;
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                string exe = (settings.GuideBrowserPath ?? "").Trim().Trim('"');
                ProcessStartInfo psi = !string.IsNullOrEmpty(exe) && File.Exists(exe)
                    ? new ProcessStartInfo(exe) { Arguments = "\"" + url + "\"", UseShellExecute = false }
                    : new ProcessStartInfo(url) { UseShellExecute = true };
                ok = OpenExternalStart(psi, true, 15000, true, false);
            });
            return ok;
        }

        private string GuideAskAi(AchievementItem a)
        {
            return GuideHelp.AskAi(settings.AiUrl, GuideGameName(), a.Name, a.Description);
        }

        // Busca las mejores guías en vídeo con yt-dlp (tarda unos segundos; se llama fuera del hilo de la interfaz). El menú las
        // reproduce dentro de sí mismo con mpv incrustado (GuideVideo.cs): no se abre ninguna ventana aparte.
        private GuideHelp.VideoSearch GuideFindVideos(AchievementItem a)
        {
            GuideHelp.VideoSearch r = new GuideHelp.VideoSearch();
            try
            {
                string mpv = ClipPlayer.Find(settings.MpvPath);
                string yt = GuideHelp.FindYtDlp(mpv);
                if (mpv == null || yt == null)
                {
                    logger.Info("Guía en vídeo: falta " + (mpv == null ? "mpv" : "yt-dlp") + ".");
                    r.Error = Loc.T("Falta mpv o yt-dlp. Mira los ajustes de Logros.");
                    return r;
                }
                r.YtDlp = yt;
                Stopwatch sw = Stopwatch.StartNew();
                r.Hits = GuideHelp.SearchVideos(yt, GuideGameName(), a.Name, a.Description, a.Api) ?? new List<GuideHelp.VideoHit>();
                if (r.Hits.Count == 0)
                {
                    logger.Info("Guía en vídeo para «" + a.Name + "»: sin resultados del juego (" + sw.ElapsedMilliseconds + " ms).");
                    r.Error = Loc.T("No se encontró ninguna guía en vídeo.");
                }
                else
                {
                    logger.Info("Guía en vídeo para «" + a.Name + "» (" + sw.ElapsedMilliseconds + " ms): " + string.Join(" | ", r.Hits.Select(h => h.Score + " " + h.Title)));
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Guía en vídeo");
                r.Error = Loc.T("No se pudo buscar la guía.");
            }
            return r;
        }

        public void ApplySettings()
        {
            try
            {
                LoadLocale();
                ClipPlayer.UserPath = settings.MpvPath;
                HookAwEvents();
                ApplyAwSettings();
                ApplyFeedback();
                PlayniteApi.MainView.UIDispatcher.Invoke(() => RegisterHotkeys());
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron aplicar los ajustes");
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_ID)
                {
                    handled = true;
                    Task.Run(() => OnMenuHotkey());
                }
                else if (id == END_ID)
                {
                    handled = true;
                    Task.Run(() => OnEndHotkey());
                }
            }
            return IntPtr.Zero;
        }

        // Mide cuánto tiempo se mantiene la tecla: corta = menú, larga = energía.
        private void OnMenuHotkey()
        {
            try
            {
                int vk = settings.MenuVk;
                int threshold = settings.LongPressMs;
                bool longPress = false;
                Stopwatch sw = Stopwatch.StartNew();
                while (true)
                {
                    if ((NativeMethods.GetAsyncKeyState(vk) & 0x8000) == 0)
                    {
                        break;
                    }
                    if (sw.ElapsedMilliseconds >= threshold)
                    {
                        longPress = true;
                        break;
                    }
                    Thread.Sleep(15);
                }
                logger.Info("Atajo del menú: " + (longPress ? "pulsación larga" : "pulsación corta") +
                            " (" + sw.ElapsedMilliseconds + " ms)");
                HandleGesture(longPress);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error en el atajo del menú");
            }
        }

        // Vuelve del reproductor o del navegador externo al menú. El reproductor se cierra; el navegador se deja abierto (podría
        // tener otras pestañas), pero el menú vuelve a ponerse delante.
        private void ReturnFromExternal(bool closeTab = false)
        {
            // Primero el menú delante (ya estaba justo detrás de la ventana externa): al cerrarla, lo que queda a la vista es el menú,
            // sin pasar por Playnite ni por la imagen del juego. El telón no se sube: está detrás del menú.
            IntPtr ph = extPlayerHwnd;
            bool keep = extPlayerKeepOpen;
            if (ph != IntPtr.Zero && keep && closeTab)
            {
                // Navegador del PC: Y cierra la pestaña de la búsqueda (Ctrl+W). Se manda mientras el navegador tiene el foco.
                try
                {
                    KeyChord.Send("Ctrl+W");
                    Thread.Sleep(150);
                }
                catch
                {
                }
            }
            MenuWindow back = activeMenu;
            if (back != null)
            {
                try
                {
                    PlayniteApi.MainView.UIDispatcher.Invoke(() => back.ShowAfterExternal());
                }
                catch
                {
                }
            }
            if (ph != IntPtr.Zero && keep)
            {
                // Navegador del PC: la ventana se minimiza para que no moleste detrás de Playnite. No se cierra entera: podría
                // tener otras pestañas.
                try
                {
                    if (NativeMethods.IsWindow(ph))
                    {
                        NativeMethods.Minimize(ph);
                    }
                }
                catch
                {
                }
            }
            extPlayerActive = false;
            if (ph != IntPtr.Zero && !keep)
            {
                NativeMethods.CloseWindow(ph);
            }
        }

        private void HandleGesture(bool longPress)
        {
            Diag.Enabled = settings.Diagnostics;
            Diag.Begin();
            if (switching || CucPanelOpen())
            {
                return;
            }
            if (extPlayerActive)
            {
                // Con un clip en el reproductor externo, Guía vuelve al menú (la galería), no al juego.
                logger.Info("Guía con el reproductor externo abierto: se cierra y se vuelve al menú.");
                ReturnFromExternal();
                return;
            }
            MenuWindow openMenu = activeMenu;
            if (openMenu != null)
            {
                if (!longPress)
                {
                    // Un segundo Guide casi a la vez que se abre el menú suele ser un rebote: se ignora.
                    if ((DateTime.UtcNow - openMenu.ShownAtUtc).TotalMilliseconds < 1000)
                    {
                        logger.Info("Botón Guide ignorado: el menú acaba de abrirse.");
                        return;
                    }
                    openMenu.Dispatcher.BeginInvoke(new Action(() => openMenu.Cancel()));
                }
                return;
            }

            bool dlg;
            lock (gate)
            {
                dlg = dialogOpen;
            }
            if (dlg)
            {
                // Con un diálogo abierto, la pulsación corta equivale a Esc (cancelar = volver al juego).
                if (!longPress)
                {
                    WaitKeysReleased(2000);
                    NativeMethods.TapKey(0x1B);
                }
                return;
            }

            lock (gate)
            {
                if (busy)
                {
                    return;
                }
                busy = true;
            }

            try
            {
                bool hasGame;
                bool open;
                lock (gate)
                {
                    hasGame = currentGame != null;
                    open = menuOpen;
                }

                if (!hasGame)
                {
                    // Sin juego en marcha el plugin no actúa (como una consola: solo dentro del juego),
                    // salvo que el usuario lo active en Ajustes.
                    // Con Console Update Center instalado, Guía sobre una carátula es suya: solo la pulsación larga abre Energía.
                    if (settings.PowerMenuOutsideGame && (longPress || !Cuc.Available))
                    {
                        ShowMenuLoop(MenuPage.Power, false);
                    }
                    return;
                }

                if (!open)
                {
                    Game cg;
                    lock (gate)
                    {
                        cg = currentGame;
                    }
                    // Mientras el juego carga (aún sin ventana visible) el menú no se abre: pausar entonces estropea el arranque.
                    if ((DateTime.UtcNow - gameStartedAt).TotalSeconds < 90 && FindMainWindow(FindGamePids()) == IntPtr.Zero)
                    {
                        logger.Info("Menú no abierto: el juego aún se está abriendo.");
                        return;
                    }
                    string skip = SkipOverlayReason(cg);
                    if (skip != null)
                    {
                        // El juego (p. ej. un emulador con su propio menú) se queda con el botón: el plugin no hace nada.
                        logger.Info("Menú no abierto: " + skip + ".");
                        return;
                    }
                    Stopwatch tMenu = Stopwatch.StartNew();
                    menuTimer = tMenu;
                    if (!EnterMenu())
                    {
                        return;
                    }
                    logger.Info("Tiempo: Playnite al frente y juego pausado en " + tMenu.ElapsedMilliseconds + " ms");
                    ShowMenuLoop(longPress ? MenuPage.Power : MenuPage.Main, true);
                }
                else if (longPress)
                {
                    ShowMenuLoop(MenuPage.Power, true);
                }
                else
                {
                    // El juego sigue pausado y el usuario está en Playnite: PS vuelve a abrir el menú
                    // (desde ahí, "Volver al juego" o PS otra vez reanudan).
                    ShowMenuLoop(MenuPage.Main, true);
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error en el menú");
                Notify(Loc.T("Error en el plugin. Revisa extensions.log."));
            }
            finally
            {
                lock (gate)
                {
                    busy = false;
                }
            }
        }

        private void OnEndHotkey()
        {
            lock (gate)
            {
                if (busy || dialogOpen)
                {
                    return;
                }
                busy = true;
            }
            try
            {
                EndGameWithSplash();
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error al finalizar el juego");
                Notify(Loc.T("Error al finalizar el juego. Revisa extensions.log."));
            }
            finally
            {
                lock (gate)
                {
                    busy = false;
                }
            }
        }

        // ------------------------------------------------------------------
        // Menú (diálogos de Playnite: se manejan con el mando en Fullscreen)
        // ------------------------------------------------------------------

        private void ShowMenuLoop(MenuPage page, bool hasGame)
        {
            try
            {
                ShowMenuLoopCore(page, hasGame);
            }
            finally
            {
                CloseMenuWindow();
            }
        }

        private void ShowMenuLoopCore(MenuPage page, bool hasGame)
        {
            MenuAction lastMain = settings.RememberPosition ? rememberedMain : MenuAction.Back; // la pantalla principal se reabre con el cursor donde estaba
            if (settings.RememberPosition)
            {
                logger.Info("Menú: posición restaurada " + rememberedMain);
            }
            while (true)
            {
                if (endFromChord)
                {
                    return;
                }
                MenuAction action = page == MenuPage.Main ? ShowMainPage(lastMain) : ShowPowerPage(hasGame);
                if (endFromChord)
                {
                    return;
                }
                if (page == MenuPage.Main)
                {
                    lastMain = action;
                    if (action == MenuAction.Downloads && downloadsReturnRow.HasValue)
                    {
                        lastMain = downloadsReturnRow.Value;
                    }
                    downloadsReturnRow = null;
                }
                switch (action)
                {
                    case MenuAction.Back:
                        CoverIfBrowsing();
                        CloseMenuWindow(true);
                        ReturnToGame();
                        return;

                    case MenuAction.Screenshot:
                        CoverIfBrowsing();
                        CloseMenuWindow(true);
                        ReturnToGame();
                        {
                            Game cg;
                            lock (gate)
                            {
                                cg = currentGame;
                            }
                            DateTime since = DateTime.Now.AddSeconds(-1);
                            SendCaptureKeys(settings.ScreenshotKeys, "captura");
                            LearnCaptureFolder(cg, since);
                        }
                        return;

                    case MenuAction.Clip:
                        CoverIfBrowsing();
                        CloseMenuWindow(true);
                        ReturnToGame();
                        {
                            DateTime sinceClip = DateTime.Now.AddSeconds(-1);
                            SendCaptureKeys(settings.ClipKeys, "clip");
                            WatchNewClip(sinceClip);
                        }
                        return;

                    case MenuAction.Record:
                        CoverIfBrowsing();
                        CloseMenuWindow(true);
                        ReturnToGame();
                        SendCaptureKeys(settings.RecordKeys, "grabación");
                        OnRecordShortcutSent();
                        return;

                    case MenuAction.Gallery:
                        CoverIfBrowsing();
                        CloseMenuWindow(true);
                        ReturnToGame();
                        SendCaptureKeys(settings.GalleryKeys, "ver capturas");
                        return;

                    case MenuAction.Browse:
                        // Se queda en Playnite con el juego pausado. PS (o el atajo) vuelve a abrir el menú.
                        CloseMenuWindow();
                        MutePlaynite(false);
                        // Aquí sí hace falta Playnite "siempre encima", para verlo sobre el juego.
                        if (playniteHwnd != IntPtr.Zero)
                        {
                            NativeMethods.SetTopmost(playniteHwnd, true);
                        }
                        HideCurtain();
                        browsing = true;
                        WatchBrowsingHang();
                        logger.Info("Ir a Playnite: antes -> " + DescribePlaynite());
                        ActivatePlayniteWindow(true);
                        logger.Info("Ir a Playnite: tras activar -> " + DescribePlaynite());
                        Task.Run(() =>
                        {
                            Thread.Sleep(1500);
                            logger.Info("Ir a Playnite: 1,5 s después -> " + DescribePlaynite() + " | primer plano: " +
                                        NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
                        });
                        return;

                    case MenuAction.ElevatedHelp:
                        Choose(Loc.T("Este juego se ejecuta como administrador. Para pausarlo y volver a Playnite desde aquí, Playnite también debe ejecutarse como administrador."),
                               Loc.T("Juego como administrador"),
                               new List<MenuEntry> { new MenuEntry("check", Loc.T("Entendido")) }, 0, 0, true);
                        page = MenuPage.Main;
                        break;

                    case MenuAction.RemoveAdmin:
                        if (Confirm(Loc.T("¿Quitar «ejecutar como administrador» a este juego? Se aplica la próxima vez que lo inicies. Si deja de funcionar, se puede volver a activar en Propiedades > Compatibilidad.")))
                        {
                            bool removed = AdminFlag.RemoveFromUser(notPausedExe);
                            logger.Info("Quitar RUNASADMIN de " + notPausedExe + ": " + removed);
                            Notify(removed ? Loc.T("Hecho. Cierra el juego y vuelve a abrirlo para que se pueda pausar.")
                                           : Loc.T("No se ha podido quitar la marca."));
                        }
                        page = MenuPage.Main;
                        break;

                    case MenuAction.SwitchGame:
                        {
                            Game target = null;
                            Guid tid;
                            if (Guid.TryParse(switchTargetId, out tid))
                            {
                                target = PlayniteApi.Database.Games.Get(tid);
                            }
                            if (target == null)
                            {
                                page = MenuPage.Main;
                                break;
                            }
                            if (Confirm(Loc.T("¿Cerrar el juego y abrir {0}? Se perderá el progreso que no esté guardado.", target.Name),
                                        "play", Loc.T("Cambiar de juego"), target.Name, SafeCover(target)))
                            {
                                SwitchGameCore(target);
                                return;
                            }
                            page = MenuPage.Main;
                            break;
                        }

                    case MenuAction.OpenMusic:
                        {
                            List<KeyValuePair<string, string>> apps = GetMusicApps();
                            int pick = 0;
                            if (apps.Count > 1)
                            {
                                List<MenuEntry> list = apps.Select(a =>
                                {
                                    MenuEntry me = new MenuEntry("music", a.Key) { OpenOnly = true };
                                    ApplyMusicIcon(me, a.Value);
                                    return me;
                                }).ToList();
                                list.Add(new MenuEntry("arrow-left", Loc.T("Atrás")));
                                pick = Choose(Loc.T("¿Qué reproductor quieres abrir?"), Loc.T("Música"), list, 0, list.Count - 1, hasGame);
                            }
                            if (pick < 0 || pick >= apps.Count)
                            {
                                page = MenuPage.Main;
                                break;
                            }
                            // El menú se queda abierto: vuelve de inmediato a la pantalla principal mientras el reproductor
                            // arranca minimizado; cuando hay música, la fila cambia en el sitio.
                            LaunchMusicApp(apps[pick].Value);
                            WatchMusicOpen(apps[pick].Value);
                            page = MenuPage.Main;
                            break;
                        }

                    case MenuAction.Achievements:
                        ShowAchievementsPage();
                        page = MenuPage.Main;
                        break;

                    case MenuAction.Downloads:
                        OpenDownloadsPanel();
                        page = MenuPage.Main;
                        break;

                    case MenuAction.DoneNotice:
                        Cuc.ClearDone();
                        page = MenuPage.Main;
                        break;

                    case MenuAction.Captures:
                        ShowCapturesPage();
                        page = MenuPage.Main;
                        break;

                    case MenuAction.Power:
                        page = MenuPage.Power;
                        break;

                    case MenuAction.Cancel:
                        if (hasGame)
                        {
                            page = MenuPage.Main;
                            break;
                        }
                        return;

                    case MenuAction.EndGame:
                        if (Confirm(noFocus
                            ? Loc.T("¿Finalizar el juego? Windows puede pedirte permiso de administrador. Se perderá el progreso que no esté guardado.")
                            : Loc.T("¿Finalizar el juego? Se perderá el progreso que no esté guardado."),
                            "circle-x", Loc.T("Finalizar juego"), GameName()))
                        {
                            EndGameWithSplash();
                            return;
                        }
                        page = MenuPage.Main;
                        break;

                    case MenuAction.Sleep:
                        if (Confirm(Loc.T("¿Suspender el equipo?"), "moon", Loc.T("Suspender"), null))
                        {
                            DoSleep();
                        }
                        page = hasGame ? MenuPage.Main : MenuPage.Power;
                        break;

                    case MenuAction.Restart:
                        if (Confirm(hasGame ? Loc.T("¿Reiniciar el equipo? Se cerrará el juego.") : Loc.T("¿Reiniciar el equipo?"),
                                    "refresh-cw", Loc.T("Reiniciar"), hasGame ? GameName() : null))
                        {
                            RunPowerCommand(settings.RestartCommand, hasGame, Loc.T("Reiniciando el equipo…"));
                            return;
                        }
                        page = MenuPage.Power;
                        break;

                    case MenuAction.Shutdown:
                        if (Confirm(hasGame ? Loc.T("¿Apagar el equipo? Se cerrará el juego.") : Loc.T("¿Apagar el equipo?"),
                                    "power", Loc.T("Apagar"), hasGame ? GameName() : null))
                        {
                            RunPowerCommand(settings.ShutdownCommand, hasGame, Loc.T("Apagando el equipo…"));
                            return;
                        }
                        page = MenuPage.Power;
                        break;

                    default:
                        return;
                }
            }
        }

        // Los 3 últimos juegos jugados (sin el actual) para el panel «Cambiar a».
        private List<MenuRecent> GetRecents()
        {
            try
            {
                Game cur;
                lock (gate)
                {
                    cur = currentGame;
                }
                if (cur == null)
                {
                    return null;
                }
                List<Game> games = PlayniteApi.Database.Games
                    .Where(g => g.Id != cur.Id && g.IsInstalled && !g.Hidden && g.LastActivity.HasValue)
                    .OrderByDescending(g => g.LastActivity.Value)
                    .Take(3)
                    .ToList();
                List<MenuRecent> res = new List<MenuRecent>();
                foreach (Game g in games)
                {
                    ImageSource img = null;
                    string key = g.CoverImage ?? g.Icon;
                    if (!string.IsNullOrEmpty(key) && !recentImages.TryGetValue(key, out img))
                    {
                        img = LoadImage(key, 240, 0);
                        if (recentImages.Count > 12)
                        {
                            recentImages.Clear();
                        }
                        recentImages[key] = img;
                    }
                    res.Add(new MenuRecent { Id = g.Id.ToString(), Name = g.Name, Image = img, When = WhenText(g.LastActivity.Value) });
                }
                return res.Count > 0 ? res : null;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron leer los juegos recientes");
                return null;
            }
        }

        private static string WhenText(DateTime dt)
        {
            int d = (int)(DateTime.Now.Date - dt.Date).TotalDays;
            if (d <= 0)
            {
                return Loc.T("Hoy");
            }
            return d == 1 ? Loc.T("Ayer") : Loc.T("Hace {0} días", d);
        }

        // Cierra el juego actual y abre otro detrás de una pantalla de transición, para que no se vea nada intermedio.
        private void SwitchGameCore(Game target)
        {
            switching = true;
            SwitchSplash splash = null;
            try
            {
                logger.Info("Cambiar de juego a: " + target.Name);
                ImageSource cov = LoadImage(target.CoverImage, 0, 720) ?? LoadImage(target.Icon, 0, 720);
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    FontFamily font = null;
                    try
                    {
                        string fi;
                        font = Palette.ThemeFont(out fi);
                    }
                    catch
                    {
                    }
                    splash = new SwitchSplash(target.Name, cov, font);
                    splash.Show();
                });
                Thread.Sleep(150);

                stoppedSignal.Reset();
                CloseMenuWindow(false);
                // Playnite sigue en silencio durante todo el cambio: si no, la música del tema suena un instante entre un juego y otro.
                MutePlaynite(true);
                EndGameCore();
                // Se espera a que Playnite confirme que el juego anterior terminó, para no mezclar su estado con el del nuevo.
                if (!stoppedSignal.Wait(8000))
                {
                    logger.Warn("Cambiar de juego: no llegó el aviso de parada; se continúa igualmente.");
                }
                MutePlaynite(true); // el aviso de parada del juego anterior le devuelve el sonido: se vuelve a silenciar
                Thread.Sleep(300);

                PlayniteApi.MainView.UIDispatcher.Invoke(() => PlayniteApi.StartGame(target.Id));

                // Se mantiene la pantalla hasta que el juego nuevo tiene ventana visible (con un máximo de 30 s).
                Stopwatch sw = Stopwatch.StartNew();
                bool ready = false;
                while (sw.ElapsedMilliseconds < 30000)
                {
                    Game cur;
                    lock (gate)
                    {
                        cur = currentGame;
                    }
                    if (cur != null && cur.Id == target.Id)
                    {
                        IntPtr h = FindMainWindow(FindGamePids());
                        if (h != IntPtr.Zero && NativeMethods.IsWindow(h) && NativeMethods.IsWindowVisible(h) && !NativeMethods.IsMinimized(h))
                        {
                            ready = true;
                            break;
                        }
                    }
                    Thread.Sleep(250);
                }
                logger.Info("Cambiar de juego: ventana lista = " + ready + " tras " + sw.ElapsedMilliseconds + " ms");
                Thread.Sleep(ready ? 1200 : 0);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Error al cambiar de juego");
                try
                {
                    Notify(Loc.T("No se pudo cambiar de juego."));
                    EnsurePlayniteVisible(true);
                }
                catch
                {
                }
            }
            finally
            {
                try
                {
                    SwitchSplash sp = splash;
                    if (sp != null)
                    {
                        PlayniteApi.MainView.UIDispatcher.Invoke(() => sp.FadeAndClose());
                    }
                }
                catch
                {
                }
                switching = false;
                MutePlaynite(false, 1500);
            }
        }

        // Reproductores de la lista de ajustes (Nombre|ruta). Sin lista, si Spotify está instalado se ofrece Spotify.
        private List<KeyValuePair<string, string>> GetMusicApps()
        {
            List<KeyValuePair<string, string>> res = new List<KeyValuePair<string, string>>();
            foreach (string raw in (settings.MusicApps ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                int bar = line.IndexOf('|');
                string name = bar > 0 ? line.Substring(0, bar).Trim() : "";
                string target = bar > 0 ? line.Substring(bar + 1).Trim().Trim('"') : line.Trim('"');
                if (target.Length == 0)
                {
                    continue;
                }
                if (name.Length == 0)
                {
                    name = target.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase) ? "Spotify" : Path.GetFileNameWithoutExtension(target);
                }
                res.Add(new KeyValuePair<string, string>(name, target));
            }
            {
                if (autoMusicApps == null)
                {
                    autoMusicApps = DetectMusicApps();
                }
                // Los de ajustes van primero; los detectados se añaden sin repetir nombre ni destino.
                foreach (KeyValuePair<string, string> au in autoMusicApps)
                {
                    if (!res.Any(r => r.Key.Equals(au.Key, StringComparison.OrdinalIgnoreCase) || r.Value.Equals(au.Value, StringComparison.OrdinalIgnoreCase)))
                    {
                        res.Add(au);
                    }
                }
                foreach (string raw in (settings.LearnedMusicApps ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int bar = raw.IndexOf('|');
                    if (bar <= 0)
                    {
                        continue;
                    }
                    string nm = raw.Substring(0, bar).Trim();
                    string tg = raw.Substring(bar + 1).Trim();
                    if (nm.Length > 0 && tg.Length > 0 && !res.Any(r => r.Key.Equals(nm, StringComparison.OrdinalIgnoreCase) || r.Value.Equals(tg, StringComparison.OrdinalIgnoreCase)))
                    {
                        res.Add(new KeyValuePair<string, string>(FriendlyMusicName(nm), tg));
                    }
                }
            }
            HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in (settings.HiddenMusicApps ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.Trim().Length > 0)
                {
                    hidden.Add(raw.Trim());
                }
            }
            if (hidden.Count > 0)
            {
                res.RemoveAll(r => hidden.Contains(r.Key.Trim()));
            }
            return res;
        }

        // Nombre legible de una app que Windows identifica por su paquete (p. ej. Microsoft.ZuneMusic = el Reproductor multimedia).
        private static string FriendlyMusicName(string name)
        {
            if (name != null && name.StartsWith("Microsoft.ZuneMusic", StringComparison.OrdinalIgnoreCase))
            {
                return Loc.T("Reproductor multimedia");
            }
            return name;
        }

        private List<KeyValuePair<string, string>> autoMusicApps;

        // Sin lista en ajustes: se buscan los reproductores conocidos instalados (Spotify y los de la lista de programas de Windows).
        // Destino de un reproductor -> dónde sacar su icono (p. ej. Spotify de la Tienda, que se abre con «spotify:»).
        private static readonly Dictionary<string, string> MusicIconSource = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static List<KeyValuePair<string, string>> DetectMusicApps()
        {
            List<KeyValuePair<string, string>> res = new List<KeyValuePair<string, string>>();
            try
            {
                string spotifyExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe");
                if (File.Exists(spotifyExe))
                {
                    res.Add(new KeyValuePair<string, string>("Spotify", spotifyExe));
                }
                else
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("spotify"))
                    {
                        if (k != null)
                        {
                            res.Add(new KeyValuePair<string, string>("Spotify", "spotify:"));
                        }
                    }
                }
            }
            catch
            {
            }
            string[] known = { "SimpMusic", "foobar2000", "AIMP", "MusicBee", "iTunes", "Apple Music", "Winamp", "Deezer", "TIDAL", "Amazon Music", "YouTube Music", "Pear Desktop", "Cider", "Qobuz", "Plexamp", "Pandora", "SoundCloud", "Audacious", "Strawberry", "MediaMonkey" };
            string[] hives = { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
            foreach (Microsoft.Win32.RegistryKey root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            {
                foreach (string hive in hives)
                {
                    try
                    {
                        using (Microsoft.Win32.RegistryKey u = root.OpenSubKey(hive))
                        {
                            if (u == null)
                            {
                                continue;
                            }
                            foreach (string sub in u.GetSubKeyNames())
                            {
                                using (Microsoft.Win32.RegistryKey a = u.OpenSubKey(sub))
                                {
                                    string name = a == null ? null : a.GetValue("DisplayName") as string;
                                    if (string.IsNullOrEmpty(name))
                                    {
                                        continue;
                                    }
                                    string label = known.FirstOrDefault(kn => name.IndexOf(kn, StringComparison.OrdinalIgnoreCase) >= 0);
                                    if (label == null || res.Any(r => r.Key.Equals(label, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        continue;
                                    }
                                    string exe = ExeOfUninstallEntry(a);
                                    if (exe != null)
                                    {
                                        res.Add(new KeyValuePair<string, string>(label == "VLC media player" ? "VLC" : label, exe));
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            // Apps de la Tienda / MSIX (WindowsApps no deja lanzar el .exe por su ruta): se abren por su identificador de aplicación.
            try
            {
                {
                    Dictionary<string, string> startApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    ProcessStartInfo ps = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -NonInteractive -Command \"Get-StartApps | ForEach-Object { $_.Name + '|' + $_.AppID }\"")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (Process pr = Process.Start(ps))
                    {
                        string outp = pr.StandardOutput.ReadToEnd();
                        pr.WaitForExit(8000);
                        foreach (string line in outp.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int bar = line.IndexOf('|');
                            if (bar <= 0)
                            {
                                continue;
                            }
                            string nm = line.Substring(0, bar).Trim();
                            string id = line.Substring(bar + 1).Trim();
                            startApps[nm] = id;
                            string flatNm = nm.Replace(" ", "");
                            string label = known.FirstOrDefault(kn => flatNm.StartsWith(kn.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) &&
                                                                     flatNm.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) < 0 &&
                                                                     flatNm.IndexOf("desinstal", StringComparison.OrdinalIgnoreCase) < 0);
                            if (label != null || flatNm.IndexOf("simp", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                logger.Info("Música: app de Inicio '" + nm + "' (" + id + ")" + (label != null ? " -> " + label : " sin coincidir"));
                            }
                            if (label == null || id.IndexOf('!') < 0 || res.Any(r => r.Key.Equals(label == "VLC media player" ? "VLC" : label, StringComparison.OrdinalIgnoreCase)))
                            {
                                continue;
                            }
                            res.Add(new KeyValuePair<string, string>(label == "VLC media player" ? "VLC" : label, "shell:AppsFolder\\" + id));
                        }
                        logger.Info("Música: apps de Inicio leídas = " + startApps.Count);
                        // Reproductores que no se abren desde el menú Inicio (p. ej. Spotify con «spotify:»): el icono sale de su app de Inicio.
                        foreach (KeyValuePair<string, string> r in res.ToList())
                        {
                            string sid;
                            if (!File.Exists(r.Value) && !r.Value.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && startApps.TryGetValue(r.Key, out sid))
                            {
                                MusicIconSource[r.Value] = "shell:AppsFolder\\" + sid;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Música: no se pudieron leer las apps de Inicio");
            }
            // Segunda vía para las apps de la Tienda, sin PowerShell: se consultan los paquetes instalados del usuario.
            try
            {
                Windows.Management.Deployment.PackageManager pm = new Windows.Management.Deployment.PackageManager();
                int pkgCount = 0;
                string spotifyAumid = null;
                foreach (Windows.ApplicationModel.Package pkg in pm.FindPackagesForUser(""))
                {
                    pkgCount++;
                    string pname = pkg.Id.Name ?? "";
                    if (spotifyAumid == null && pname.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            foreach (Windows.ApplicationModel.Core.AppListEntry se in pkg.GetAppListEntries())
                            {
                                spotifyAumid = se.AppUserModelId;
                                break;
                            }
                        }
                        catch
                        {
                        }
                    }
                    string pkgLabel = null;
                    foreach (string kn in known)
                    {
                        string lab = kn == "VLC media player" ? "VLC" : kn;
                        if (res.Any(r => r.Key.Equals(lab, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }
                        if (pname.IndexOf(kn.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            pkgLabel = lab;
                            break;
                        }
                    }
                    if (pkgLabel == null)
                    {
                        continue;
                    }
                    foreach (Windows.ApplicationModel.Core.AppListEntry entry in pkg.GetAppListEntries())
                    {
                        string aumid = entry.AppUserModelId;
                        logger.Info("Música: paquete '" + pname + "' -> " + aumid);
                        if (!string.IsNullOrEmpty(aumid))
                        {
                            res.Add(new KeyValuePair<string, string>(pkgLabel, "shell:AppsFolder\\" + aumid));
                            break;
                        }
                    }
                }
                logger.Info("Música: paquetes del usuario revisados = " + pkgCount);
                // Spotify de la Tienda se abre con «spotify:»; su icono sale de su paquete.
                if (spotifyAumid != null)
                {
                    foreach (KeyValuePair<string, string> r in res)
                    {
                        if (r.Value.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase) && !MusicIconSource.ContainsKey(r.Value))
                        {
                            MusicIconSource[r.Value] = "shell:AppsFolder\\" + spotifyAumid;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Música: no se pudieron revisar los paquetes instalados");
            }
            // Respaldo: accesos directos del menú Inicio y carpetas habituales (instaladores que no registran el icono).
            try
            {
                List<string> lnks = new List<string>();
                foreach (Environment.SpecialFolder sf in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
                {
                    string dir = Environment.GetFolderPath(sf);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        lnks.AddRange(Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories));
                    }
                }
                List<string> roots = new List<string>
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                };
                foreach (string kn in known)
                {
                    string label = kn == "VLC media player" ? "VLC" : kn;
                    if (res.Any(r => r.Key.Equals(label, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    string flat = kn.Replace(" ", "");
                    string exe = null;
                    foreach (string l in lnks)
                    {
                        string fn = Path.GetFileNameWithoutExtension(l).Replace(" ", "");
                        if (fn.IndexOf(flat, StringComparison.OrdinalIgnoreCase) >= 0 && fn.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            exe = ShortcutTarget(l);
                            if (exe != null)
                            {
                                break;
                            }
                        }
                    }
                    if (exe == null)
                    {
                        // Alias de ejecución de las apps MSIX (se pueden lanzar por su nombre aunque WindowsApps no deje abrir el .exe).
                        try
                        {
                            string aliasDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
                            if (Directory.Exists(aliasDir))
                            {
                                exe = Directory.GetFiles(aliasDir, "*.exe")
                                    .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).StartsWith(flat, StringComparison.OrdinalIgnoreCase));
                            }
                        }
                        catch
                        {
                        }
                    }
                    if (exe == null)
                    {
                        foreach (string r in roots)
                        {
                            try
                            {
                                string d = Path.Combine(r, kn);
                                if (!Directory.Exists(d))
                                {
                                    d = Path.Combine(r, flat);
                                }
                                if (!Directory.Exists(d))
                                {
                                    continue;
                                }
                                string[] exes = Directory.GetFiles(d, "*.exe", SearchOption.AllDirectories)
                                    .Where(e => !Path.GetFileName(e).StartsWith("unins", StringComparison.OrdinalIgnoreCase) &&
                                                !Path.GetFileName(e).StartsWith("update", StringComparison.OrdinalIgnoreCase))
                                    .ToArray();
                                exe = exes.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e).Replace(" ", "").Equals(flat, StringComparison.OrdinalIgnoreCase)) ?? exes.FirstOrDefault();
                                if (exe != null)
                                {
                                    break;
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                    if (exe != null)
                    {
                        res.Add(new KeyValuePair<string, string>(label, exe));
                    }
                }
            }
            catch
            {
            }
            return res;
        }

        // Destino de un acceso directo (.lnk) si es un .exe existente.
        private static string ShortcutTarget(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                string target = sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null) as string;
                return !string.IsNullOrEmpty(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target) ? target : null;
            }
            catch
            {
                return null;
            }
        }

        // Ejecutable de un programa instalado: el icono que registra (DisplayIcon) o, si no, el .exe con su nombre en la carpeta de instalación.
        private static string ExeOfUninstallEntry(Microsoft.Win32.RegistryKey a)
        {
            string icon = a.GetValue("DisplayIcon") as string;
            if (!string.IsNullOrEmpty(icon))
            {
                int comma = icon.LastIndexOf(',');
                if (comma > 0)
                {
                    icon = icon.Substring(0, comma);
                }
                icon = icon.Trim().Trim('"');
                if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon))
                {
                    return icon;
                }
            }
            string dir = a.GetValue("InstallLocation") as string;
            string name = a.GetValue("DisplayName") as string;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
                string best = exes.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e).Equals(name, StringComparison.OrdinalIgnoreCase))
                              ?? exes.FirstOrDefault(e => !Path.GetFileName(e).StartsWith("unins", StringComparison.OrdinalIgnoreCase));
                return best;
            }
            return null;
        }

        // ¿Sigue abierta la aplicación que publicó la sesión de música? Se compara con el nombre de los procesos.
        private static void MusicOpenTexts(List<KeyValuePair<string, string>> apps, out string desc, out string right)
        {
            right = apps.Count == 1 ? apps[0].Key : null;
            desc = apps.Count == 1 ? Loc.T("Abre {0} y vuelve al juego", apps[0].Key) : Loc.T("Elige un reproductor y vuelve al juego");
        }

        private static string SourceProcessName(string appId)
        {
            string s = appId ?? "";
            int bang = s.LastIndexOf('!');
            if (bang >= 0 && bang < s.Length - 1)
            {
                s = s.Substring(bang + 1);
            }
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            int us = s.IndexOf('_');
            if (us > 0)
            {
                s = s.Substring(0, us);
            }
            return s;
        }

        private volatile bool musicOpening;

        // Abre el único reproductor conocido sin cerrar ni redibujar el menú; cuando hay música cambia la fila en el sitio.
        // Devuelve false si hay que elegir entre varios reproductores (lo resuelve el bucle del menú).
        private bool OpenMusicInline()
        {
            List<KeyValuePair<string, string>> apps = GetMusicApps();
            if (apps.Count != 1)
            {
                return false;
            }
            if (musicOpening)
            {
                return true;
            }
            LaunchMusicApp(apps[0].Value);
            WatchMusicOpen(apps[0].Value);
            return true;
        }

        // Espera (hasta 8 s) a que el reproductor recién abierto publique su sesión y cambia la fila de música en el sitio.
        // Nombre del proceso que se espera al abrir un reproductor (para minimizar su ventana).
        private static string MusicProcessFor(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                return "";
            }
            if (target.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
            {
                return "Spotify";
            }
            const string AppsPrefix = "shell:AppsFolder\\";
            if (target.StartsWith(AppsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return SourceProcessName(target.Substring(AppsPrefix.Length));
            }
            try { return Path.GetFileNameWithoutExtension(target); } catch { return ""; }
        }

        // Las ventanas del reproductor recién abierto se minimizan sin quitar el foco, para que no tapen el menú ni el juego.
        private void MinimizeMusicWindows(string procName)
        {
            if (procName.Length < 4 || BrowserNames.Any(b => procName.StartsWith(b, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            HashSet<int> skip = new HashSet<int>();
            try { foreach (int gp in FindGamePids()) { skip.Add(gp); } } catch { }
            skip.Add(Process.GetCurrentProcess().Id);
            HashSet<uint> pids = new HashSet<uint>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName.StartsWith(procName, StringComparison.OrdinalIgnoreCase) && !skip.Contains(p.Id))
                    {
                        pids.Add((uint)p.Id);
                    }
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }
            if (pids.Count == 0)
            {
                return;
            }
            // Todas las ventanas visibles de esos procesos (las apps de Java o Chromium no siempre tienen «ventana principal»).
            NativeMethods.EnumWindows((h, l) =>
            {
                try
                {
                    uint wp;
                    NativeMethods.GetWindowThreadProcessId(h, out wp);
                    if (pids.Contains(wp) && NativeMethods.IsWindowVisible(h) && !NativeMethods.IsIconic(h))
                    {
                        NativeMethods.ShowWindow(h, 7); // SW_SHOWMINNOACTIVE
                    }
                }
                catch
                {
                }
                return true;
            }, IntPtr.Zero);
        }

        private static int SuspendedThreads(int pid)
        {
            int n = 0;
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    foreach (ProcessThread t in p.Threads)
                    {
                        try
                        {
                            if (t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == ThreadWaitReason.Suspended)
                            {
                                n++;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            return n;
        }

        private void WatchMusicOpen(string target = null)
        {
            string procName = MusicProcessFor(target);
            if (procName.Length >= 4)
            {
                Task.Run(() =>
                {
                    // Solo mientras el menú siga abierto y unos segundos: antes seguía 20 s tocando ventanas aunque
                    // ya se hubiera vuelto al juego, lo que podía interferir con la ventana del juego.
                    int idle = 0;
                    for (int i = 0; i < 30 && idle < 3; i++)
                    {
                        // Los primeros segundos (cuando la app abre su ventana y roba el foco) se vigila más a menudo.
                        Thread.Sleep(i < 20 ? 150 : 400);
                        if (activeMenu == null)
                        {
                            idle++;
                            continue;
                        }
                        idle = 0;
                        try { MinimizeMusicWindows(procName); } catch { }
                        if (i < 20)
                        {
                            KeepMenuOnTop();
                        }
                    }
                });
            }
            if (musicOpening)
            {
                return;
            }
            musicOpening = true;
            Task.Run(() =>
            {
                try
                {
                    Stopwatch wait = Stopwatch.StartNew();
                    while (wait.ElapsedMilliseconds < 8000)
                    {
                        MusicInfo mi = MusicWatcher.Instance.Current;
                        if (mi.HasSession && SourceRunning(mi.SourceId))
                        {
                            break;
                        }
                        Thread.Sleep(250);
                    }
                    // Dos intentos: si la pantalla principal aún se estaba dibujando, el segundo la encuentra lista.
                    for (int i = 0; i < 2; i++)
                    {
                        PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                        {
                            MenuWindow m = activeMenu;
                            MusicInfo mi = MusicWatcher.Instance.Current;
                            if (m != null && mi.HasSession && SourceRunning(mi.SourceId))
                            {
                                MenuEntry probe = new MenuEntry("music", "");
                                ApplyLiveIcon(probe, mi);
                                m.SetMusicRow(true, Loc.T("Música"), Loc.T("{A} pausa · {L1}/{R1} canción · {X} cerrar"), null, probe.Image, probe.AccentColor, true);
                                m.Activate();
                            }
                        }));
                        Thread.Sleep(700);
                    }
                }
                catch
                {
                }
                finally
                {
                    musicOpening = false;
                }
            });
        }

        // Icono de la app que está sonando (por nombre, por paquete de la Tienda o por su proceso en marcha).
        private void ApplyLiveIcon(MenuEntry live, MusicInfo mi)
        {
        KeyValuePair<string, string> src = GetMusicApps().FirstOrDefault(a => !string.IsNullOrEmpty(mi.Source) &&
            (a.Key.IndexOf(mi.Source, StringComparison.OrdinalIgnoreCase) >= 0 || mi.Source.IndexOf(a.Key, StringComparison.OrdinalIgnoreCase) >= 0));
        if (src.Value != null)
        {
            ApplyMusicIcon(live, src.Value);
        }
        if (live.Image == null)
        {
            // Sin coincidencia por nombre: se usa directamente la app que está sonando.
            string sid = mi.SourceId ?? "";
            if (sid.IndexOf('!') >= 0)
            {
                ApplyMusicIcon(live, "shell:AppsFolder\\" + sid);
            }
            else
            {
                string pn = SourceProcessName(sid);
                try
                {
                    foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcessesByName(pn))
                    {
                        string path = null;
                        try { path = pr.MainModule.FileName; } catch { }
                        if (path != null)
                        {
                            ApplyMusicIcon(live, path);
                            if (live.Image != null)
                            {
                                break;
                            }
                        }
                    }
                    if (live.Image == null && pn.StartsWith("spotify", StringComparison.OrdinalIgnoreCase))
                    {
                        string sp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe");
                        ApplyMusicIcon(live, sp);
                        if (live.Image == null)
                        {
                            foreach (KeyValuePair<string, string> k in MusicIconSource)
                            {
                                if (k.Key.StartsWith("spotify", StringComparison.OrdinalIgnoreCase))
                                {
                                    ApplyMusicIcon(live, k.Key);
                                    break;
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
            }
        }
        }

        // Icono y color del reproductor para su fila (se calculan una vez por reproductor).
        private readonly Dictionary<string, KeyValuePair<ImageSource, Color?>> musicIcons = new Dictionary<string, KeyValuePair<ImageSource, Color?>>();

        // Prepara los iconos de los reproductores en segundo plano para que el selector abra al instante.
        private void WarmMusicIcons()
        {
            foreach (KeyValuePair<string, string> a in GetMusicApps())
            {
                ApplyMusicIcon(new MenuEntry("music", ""), a.Value);
            }
        }

        private void ApplyMusicIcon(MenuEntry e, string target)
        {
            try
            {
                KeyValuePair<ImageSource, Color?> v;
                bool have;
                lock (musicIcons)
                {
                    have = musicIcons.TryGetValue(target, out v);
                }
                if (!have)
                {
                    Color? dom = null;
                    string iconSrc;
                    string eff = MusicIconSource.TryGetValue(target, out iconSrc) ? iconSrc : target;
                    ImageSource img = null;
                    const string AppsPrefix = "shell:AppsFolder\\";
                    if (File.Exists(eff))
                    {
                        img = AppIcon.Load(eff, out dom);
                    }
                    else if (eff.StartsWith(AppsPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        // App de la Tienda: el logo se pide a su paquete (el icono del Explorador salía como documento en blanco).
                        img = AppIcon.LoadBytes(PackagedLogo(eff.Substring(AppsPrefix.Length)), out dom);
                    }
                    v = new KeyValuePair<ImageSource, Color?>(img, dom);
                    if (img != null)
                    {
                        lock (musicIcons)
                        {
                            musicIcons[target] = v;
                        }
                    }
                }
                e.Image = v.Key;
                e.AccentColor = v.Value;
            }
            catch
            {
            }
        }

        // Logo (PNG) de una app de la Tienda a partir de su identificador de aplicación.
        private static byte[] PackagedLogo(string aumid)
        {
            try
            {
                Windows.Management.Deployment.PackageManager pm = new Windows.Management.Deployment.PackageManager();
                int bang = aumid.IndexOf('!');
                // Con el nombre de familia se pide solo ese paquete (recorrer los 120 instalados tardaba segundos).
                IEnumerable<Windows.ApplicationModel.Package> pkgs = bang > 0 ? pm.FindPackagesForUser("", aumid.Substring(0, bang)) : pm.FindPackagesForUser("");
                foreach (Windows.ApplicationModel.Package pkg in pkgs)
                {
                    foreach (Windows.ApplicationModel.Core.AppListEntry entry in pkg.GetAppListEntries())
                    {
                        if (!string.Equals(entry.AppUserModelId, aumid, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        Windows.Storage.Streams.RandomAccessStreamReference logo = entry.DisplayInfo.GetLogo(new Windows.Foundation.Size(128, 128));
                        using (Windows.Storage.Streams.IRandomAccessStreamWithContentType rs = logo.OpenReadAsync().AsTask().GetAwaiter().GetResult())
                        using (Stream st = rs.AsStreamForRead())
                        using (MemoryStream ms = new MemoryStream())
                        {
                            st.CopyTo(ms);
                            return ms.ToArray();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Info("Música: sin logo para " + aumid + " (" + ex.GetType().Name + ")");
            }
            return null;
        }

        // Si la app de la Tienda que suena no está en la lista, se recuerda para poder abrirla otro día.
        private void LearnMusicApp(MusicInfo mi)
        {
            try
            {
                string id = mi.SourceId ?? "";
                if (string.IsNullOrWhiteSpace(mi.Source))
                {
                    return;
                }
                string target = null;
                if (id.IndexOf('!') >= 0 && !id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    target = "shell:AppsFolder\\" + id; // app de la Tienda
                }
                else if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    // Programa de escritorio: se toma la ruta de su proceso en marcha (nunca navegadores ni Spotify, que ya tiene su vía).
                    string pn = SourceProcessName(id);
                    if (pn.Length < 4 || BrowserNames.Any(b => pn.StartsWith(b, StringComparison.OrdinalIgnoreCase)) ||
                        pn.StartsWith("spotify", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    foreach (Process p in Process.GetProcessesByName(pn))
                    {
                        try
                        {
                            string path = p.MainModule.FileName;
                            if (File.Exists(path))
                            {
                                target = path;
                                break;
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            p.Dispose();
                        }
                    }
                }
                if (target == null)
                {
                    return;
                }
                if (GetMusicApps().Any(a => a.Value.Equals(target, StringComparison.OrdinalIgnoreCase) ||
                                            a.Key.Equals(mi.Source, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }
                settings.LearnedMusicApps = (settings.LearnedMusicApps ?? "").TrimEnd() + "\n" + mi.Source.Trim() + "|" + target;
                SavePluginSettings(settings);
                logger.Info("Música: reproductor recordado " + mi.Source + " (" + target + ")");
            }
            catch
            {
            }
        }

        // Volumen del reproductor en el mezclador de Windows (el control de medios no tiene volumen).
        private void ChangeMusicVolume(MenuWindow w, float delta)
        {
            MusicInfo mi = MusicWatcher.Instance.Current;
            string name = SourceProcessName(mi.SourceId);
            if (name.Length < 4)
            {
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    List<int> pids = new List<int>();
                    foreach (Process p in Process.GetProcesses())
                    {
                        try
                        {
                            if (p.ProcessName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                            {
                                pids.Add(p.Id);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            p.Dispose();
                        }
                    }
                    float v = AudioMuter.AdjustVolume(pids, delta);
                    if (v >= 0)
                    {
                        w.Dispatcher.BeginInvoke(new Action(() => w.ShowMusicVolume(v)));
                    }
                    else
                    {
                        logger.Info("Música: no hay sesión de audio de '" + name + "' para cambiar el volumen");
                    }
                }
                catch
                {
                }
            });
        }

        private static readonly string[] BrowserNames = { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore" };

        // Cierra el reproductor que está sonando y deja la fila lista para volver a abrirlo.
        private void CloseMusicInline()
        {
            MusicInfo mi = MusicWatcher.Instance.Current;
            string name = SourceProcessName(mi.SourceId);
            Task.Run(() =>
            {
                try
                {
                    bool browser = BrowserNames.Any(b => name.StartsWith(b, StringComparison.OrdinalIgnoreCase));
                    if (name.Length >= 4 && !browser)
                    {
                        HashSet<int> gamePids = new HashSet<int>();
                        try { foreach (int gp in FindGamePids()) { gamePids.Add(gp); } } catch { }
                        gamePids.Add(Process.GetCurrentProcess().Id);
                        foreach (Process p in Process.GetProcesses())
                        {
                            try
                            {
                                if (p.ProcessName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (gamePids.Contains(p.Id))
                                    {
                                        logger.Info("Música: no se cierra " + p.ProcessName + " (PID " + p.Id + ") porque es del juego o de Playnite");
                                        continue;
                                    }
                                    logger.Info("Música: cerrando " + p.ProcessName + " (PID " + p.Id + ")");
                                    p.Kill();
                                }
                            }
                            catch
                            {
                            }
                            finally
                            {
                                p.Dispose();
                            }
                        }
                        logger.Info("Música: cerrado " + name);
                    }
                    else
                    {
                        logger.Info("Música: no se cierra '" + name + "' (navegador o nombre dudoso)");
                    }
                    // Nada más cerrar la app, el menú se vuelve a poner delante (antes esperaba 0,7 s y se veía desaparecer).
                    foreach (int quick in new[] { 0, 120, 300, 500 })
                    {
                        if (quick > 0)
                        {
                            Thread.Sleep(quick == 120 ? 120 : 180);
                        }
                        KeepMenuOnTop();
                    }
                    Thread.Sleep(200);
                    PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                    {
                        MenuWindow m = activeMenu;
                        if (m == null)
                        {
                            return;
                        }
                        MusicInfo cur = MusicWatcher.Instance.Current;
                        if (!(cur.HasSession && SourceRunning(cur.SourceId)))
                        {
                            string od, orr;
                            MusicOpenTexts(GetMusicApps(), out od, out orr);
                            m.SetMusicRow(false, Loc.T("Abrir música"), od, orr, null, null, true);
                        }
                        m.Activate();
                    }));
                    // Al cerrarse la app, Windows reparte el foco y a veces el menú se queda detrás: se vuelve a activar.
                    foreach (int wait in new[] { 600, 1500 })
                    {
                        Thread.Sleep(wait);
                        PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                        {
                            MenuWindow m2 = activeMenu;
                            if (m2 != null)
                            {
                                m2.Activate();
                            }
                        }));
                    }
                }
                catch
                {
                }
            });
        }

        private static bool SourceRunning(string appId)
        {
            try
            {
                string s = appId ?? "";
                int bang = s.LastIndexOf('!');
                if (bang >= 0 && bang < s.Length - 1)
                {
                    s = s.Substring(bang + 1);
                }
                if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(0, s.Length - 4);
                }
                int us = s.IndexOf('_');
                if (us > 0)
                {
                    s = s.Substring(0, us);
                }
                if (s.Length < 4)
                {
                    return true;
                }
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.ProcessName.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        // Desde cualquier hilo: pide al menú abierto que se quede delante.
        private void KeepMenuOnTop()
        {
            try
            {
                PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                {
                    MenuWindow m = activeMenu;
                    if (m != null)
                    {
                        m.KeepOnTop();
                    }
                }));
            }
            catch
            {
            }
        }

        // Abre el reproductor minimizado (el menú sigue abierto delante). Spotify admite --minimized.
        private void LaunchMusicApp(string target)
        {
            Task.Run(() =>
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(target) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized };
                    if (Path.GetFileName(target).Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        psi.Arguments = "--minimized";
                    }
                    Process.Start(psi);
                    logger.Info("Música: abierto " + target);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Música: no se pudo abrir " + target);
                }
            });
        }

        // Filas de Console Update Center: avisos de actualizaciones terminadas y «Descargas» con el estado de las descargas.
        private void AddCucRows(List<MenuEntry> items, List<MenuAction> map)
        {
            try
            {
                if (!Cuc.Available)
                {
                    return;
                }
                CucStatus st = Cuc.Read();
                List<CucDone> done = Cuc.Done();
                if (done.Count > 0)
                {
                    string names = string.Join(", ", done.Select(d => d.Name).Distinct().Take(3));
                    if (done.Select(d => d.Name).Distinct().Count() > 3)
                    {
                        names += "…";
                    }
                    items.Add(new MenuEntry("check", Loc.T("Actualización completada")) { Desc = Loc.T("{0} · Listo para jugar", names) });
                    map.Add(MenuAction.DoneNotice);
                }
                Game cg;
                lock (gate)
                {
                    cg = currentGame;
                }
                List<CucItem> active = CucBridge.Active(st);
                CucItem mine = CucBridge.ForGame(st, cg);
                string right = null;
                string desc = Loc.T("Ver y gestionar las actualizaciones");
                if (active.Count == 1)
                {
                    CucItem a = active[0];
                    string eta = CucBridge.FormatEta(a.SecondsLeft);
                    int pct = (int)Math.Round(Math.Max(0, Math.Min(1, a.Progress)) * 100);
                    right = pct + " %" + (eta != null ? " · " + eta : "");
                    desc = eta != null ? Loc.T("Descargando {0} · {1} % · {2}", a.Name, pct, eta)
                                       : Loc.T("Descargando {0} · {1} %", a.Name, pct);
                }
                else if (active.Count > 1)
                {
                    double avg = active.Average(a => Math.Max(0, Math.Min(1, a.Progress)));
                    right = Loc.T("{0} descargas", active.Count);
                    desc = Loc.T("Descargando {0} · {1} %", string.Join(", ", active.Take(2).Select(a => a.Name)) + (active.Count > 2 ? "…" : ""), (int)Math.Round(avg * 100));
                }
                else if (mine != null)
                {
                    right = Loc.T("Actualización pendiente");
                    desc = string.Equals(mine.Status, "Paused", StringComparison.OrdinalIgnoreCase)
                        ? Loc.T("Este juego tiene una actualización en pausa")
                        : Loc.T("Este juego tiene una actualización pendiente");
                }
                else if (st != null && st.Pending > 0)
                {
                    right = Loc.T("{0} pendientes", st.Pending);
                }
                if (active.Count > 0 && mine != null && !active.Contains(mine))
                {
                    desc += " · " + Loc.T("Este juego tiene una actualización pendiente");
                }
                // Sin nada en curso ni pendiente, la fila se queda discreta (más baja y atenuada, sin descripción).
                bool idle = active.Count == 0 && mine == null && (st == null || st.Pending <= 0);
                if (idle && settings.AlwaysShowDownloads)
                {
                    desc = Loc.T("Ver y gestionar las actualizaciones");
                    right = Loc.T("Sin descargas");
                    idle = false;
                }
                if (idle)
                {
                    // Sin nada en curso ni pendiente no hay fila: no ocupa sitio en el menú.
                    pendingDownload = null;
                    return;
                }
                items.Add(new MenuEntry("download", Loc.T("Descargas")) { Right = right, Desc = desc });
                map.Add(MenuAction.Downloads);
                // Píldora informativa arriba a la derecha mientras se descarga algo.
                pendingDownload = active.Count > 0 ? desc : null;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron añadir las filas de Console Update Center");
            }
        }

        // Abre el panel de Console Update Center sobre Playnite y, al cerrarlo (B o Guía), devuelve el control al menú del overlay.
        private void OpenDownloadsPanel()
        {
            Game cg;
            lock (gate)
            {
                cg = currentGame;
            }
            bool curtainWas = curtain != null;
            // El telón muestra una imagen fija del menú mientras se abre y se cierra el panel: así en medio no se ve el juego.
            ImageSource menuShot = null;
            try
            {
                MenuWindow mw = activeMenu;
                if (mw != null)
                {
                    int[] pip = null;
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        menuShot = mw.Snapshot();
                        int px, py, pw, ph;
                        if (mw.PipScreenRect(out px, out py, out pw, out ph))
                        {
                            pip = new[] { px, py, pw, ph };
                        }
                    });
                    curtainPip = pip;
                }
            }
            catch
            {
            }
            if (menuShot != null)
            {
                if (curtain == null)
                {
                    ShowCurtain(gameHwnd, menuShot);
                    curtainWas = true;
                }
                else
                {
                    CurtainCover(menuShot);
                }
            }
            using (ManualResetEventSlim closed = new ManualResetEventSlim(false))
            {
                CloseMenuWindow();
                bool opened = false;
                try
                {
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        opened = Cuc.OpenPanel(cg != null ? (Guid?)cg.Id : null, () => closed.Set());
                    });
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Error al abrir Descargas");
                }
                if (opened)
                {
                    for (int i = 0; i < 30 && !Cuc.IsPanelOpen && !closed.IsSet; i++)
                    {
                        Thread.Sleep(100);
                    }
                    if (Cuc.IsPanelOpen)
                    {
                        // El panel se abre por encima del menú congelado y difuminado (la imagen fija en el telón), como en una
                        // consola: orden de arriba abajo, panel > telón > Playnite. Si no se encuentra su ventana, se quita el telón.
                        IntPtr panel = IntPtr.Zero;
                        if (menuShot != null && curtain != null)
                        {
                            for (int i = 0; i < 10 && panel == IntPtr.Zero; i++)
                            {
                                panel = FindCucPanelWindow();
                                if (panel == IntPtr.Zero)
                                {
                                    Thread.Sleep(50);
                                }
                            }
                        }
                        if (panel != IntPtr.Zero)
                        {
                            NativeMethods.RaiseTopmostNoActivate(panel);
                            NativeMethods.PlaceBehindTopmost(curtainHwnd, panel);
                            logger.Info("Descargas: panel encima del menú congelado (" + NativeMethods.Describe(panel) + ")");
                            CurtainBlur(true);
                        }
                        else
                        {
                            HideCurtain(); // el telón taparía el panel
                        }
                        logger.Info("Descargas: panel de Console Update Center abierto desde el menú.");
                        while (!closed.Wait(400))
                        {
                            bool gone;
                            lock (gate)
                            {
                                gone = currentGame == null;
                            }
                            if (gone)
                            {
                                Cuc.ClosePanel();
                                break;
                            }
                            if (!Cuc.IsPanelOpen && !closed.Wait(1500))
                            {
                                break;
                            }
                        }
                    }
                    else if (!closed.IsSet)
                    {
                        opened = false;
                    }
                }
                if (!opened)
                {
                    Notify(Loc.T("No se pudo abrir el panel de Descargas."));
                }
            }
            if (curtainWas || curtain != null)
            {
                if (curtain == null)
                {
                    ShowCurtain(gameHwnd, menuShot);
                }
                else
                {
                    RaiseCurtain();
                    CurtainBlur(false); // el menú congelado vuelve a verse nítido justo antes de reaparecer
                    CurtainCover(menuShot);
                }
                if (menuShot != null)
                {
                    // Cuando el menú vuelve a estar a la vista, el telón (detrás) recupera la imagen del juego.
                    Task.Run(() =>
                    {
                        for (int i = 0; i < 60; i++)
                        {
                            Thread.Sleep(50);
                            MenuWindow mw = activeMenu;
                            bool shown = false;
                            try
                            {
                                if (mw != null)
                                {
                                    PlayniteApi.MainView.UIDispatcher.Invoke(() => shown = mw.IsVisible && mw.IsLoaded && mw.IsRevealed);
                                }
                            }
                            catch
                            {
                            }
                            if (shown)
                            {
                                Thread.Sleep(400);
                                break;
                            }
                        }
                        CurtainCover(null);
                        curtainPip = null;
                    });
                }
            }
            // El menú que vuelve entra sin fundido: debajo ya está su imagen fija y el cambio no se nota.
            MenuWindow.NextQuiet = menuShot != null;
            // La B (o Guía) que cerró el panel no debe llegar al menú que vuelve a abrirse.
            WaitPadReleased(1500);
            Thread.Sleep(150);
            Cuc.Read();
        }

        private MenuAction ShowMainPage(MenuAction startOn)
        {
            List<MenuEntry> items = new List<MenuEntry>();
            List<MenuAction> map = new List<MenuAction>();
            items.Add(new MenuEntry("play", Loc.T("Volver al juego")) { Desc = Loc.T("Cierra el menú y sigue jugando") });
            map.Add(MenuAction.Back);
            if (KeyChord.IsValid(settings.ScreenshotKeys))
            {
                items.Add(new MenuEntry("camera", Loc.T("Capturar pantalla")) { Desc = Loc.T("Guarda una imagen de lo que se ve ahora") });
                map.Add(MenuAction.Screenshot);
            }
            if (KeyChord.IsValid(settings.ClipKeys))
            {
                // Solo con el grabador de Xbox Game Bar: reinicia su grabación al perder el foco el juego, así que desde el menú el clip solo recoge
                // lo posterior al regreso. Otros grabadores (GameHQ, NVIDIA...) mantienen su búfer y conservan la descripción de siempre.
                bool gameBarClip = string.Equals((settings.ClipKeys ?? "").Replace(" ", ""), "Win+Alt+G", StringComparison.OrdinalIgnoreCase);
                string clipDesc = !gameBarClip
                    ? Loc.T("Guarda los últimos segundos de juego")
                    : (string.IsNullOrEmpty(settings.ClipChord)
                        ? Loc.T("Solo guarda desde que vuelves al juego")
                        : Loc.T("Para más segundos, mantén {0} en el juego", "Select + " + settings.ClipChord.ToUpperInvariant()));
                items.Add(new MenuEntry("video", Loc.T("Guardar clip")) { Desc = clipDesc });
                map.Add(MenuAction.Clip);
            }
            if (KeyChord.IsValid(settings.RecordKeys))
            {
                items.Add(recordingActive
                    ? new MenuEntry("record", Loc.T("Detener grabación")) { Desc = Loc.T("Detiene y guarda la grabación") }
                    : new MenuEntry("record", Loc.T("Grabar vídeo")) { Desc = Loc.T("Envía el atajo de tu grabador al juego") });
                map.Add(MenuAction.Record);
            }
            List<CaptureItem> caps = GetCaptures();
            if (caps != null && caps.Count > 0)
            {
                items.Add(new MenuEntry("images", Loc.T("Capturas y clips")) { Right = caps.Count.ToString(), Desc = Loc.T("Ver, reproducir y revisar lo guardado") });
                map.Add(MenuAction.Captures);
            }
            else if (KeyChord.IsValid(settings.GalleryKeys))
            {
                // Sin capturas propias localizadas: se ofrece abrir el visor del programa de capturas.
                items.Add(new MenuEntry("images", Loc.T("Capturas y clips")) { Right = Loc.T("0 · abrir visor"), Desc = Loc.T("Ver, reproducir y revisar lo guardado") });
                map.Add(MenuAction.Gallery);
            }
            List<AchievementItem> achs = GetAchievements();
            if (achs != null)
            {
                int got = achs.Count(x => x.Unlocked);
                items.Add(new MenuEntry("trophy", Loc.T("Logros")) { Right = got + " / " + achs.Count, Desc = Loc.T("Logros del juego actual"), Platinum = achs.Count > 0 && (got == achs.Count || achs.Any(x => x.Unlocked && MenuWindow.TrophyTier(x) >= 3)) });
                map.Add(MenuAction.Achievements);
            }
            pendingDownload = null;
            AddCucRows(items, map);
            if (settings.ShowMusic)
            {
                if (lastMusicPlayer != settings.MusicPlayer)
                {
                    lastMusicPlayer = settings.MusicPlayer;
                    MusicWatcher.Instance.SetPreferred(settings.MusicPlayer);
                }
                MusicWatcher.Instance.Start(settings.MusicPlayer);
                MusicInfo mi = MusicWatcher.Instance.Current;
                // Una sesión parada cuya aplicación ya se cerró no sirve para controlar nada: se ofrece abrir un reproductor.
                if (MusicWatcher.Instance.Available && mi.HasSession && (mi.Playing || SourceRunning(mi.SourceId)))
                {
                    // Esta fila no cierra el menú: aceptar pausa o reanuda, izquierda y derecha cambian de canción.
                    LearnMusicApp(mi);
                    MenuEntry live = new MenuEntry("music", Loc.T("Música")) { MainMusic = true, Desc = Loc.T("{A} pausa · {L1}/{R1} canción · {X} cerrar") };
                    ApplyLiveIcon(live, mi);
                    items.Add(live);
                    map.Add(MenuAction.Music);
                }
                else
                {
                    List<KeyValuePair<string, string>> apps = GetMusicApps();
                    if (apps.Count > 0)
                    {
                        // Nada sonando: la fila ofrece abrir el reproductor (o elegir entre varios).
                        string od, orr;
                        MusicOpenTexts(apps, out od, out orr);
                        MenuEntry openRow = new MenuEntry("music", Loc.T("Abrir música")) { OpenOnly = true, MainMusic = true, Right = orr, Desc = od };
                        if (apps.Count == 1)
                        {
                            ApplyMusicIcon(openRow, apps[0].Value);
                        }
                        items.Add(openRow);
                        map.Add(MenuAction.OpenMusic);
                    }
                }
            }
            if (!noFocus)
            {
                items.Add(new MenuEntry("house", Loc.T("Ir a Playnite")) { Desc = Loc.T("Vuelve a la biblioteca de Playnite") });
                map.Add(MenuAction.Browse);
            }
            else
            {
                items.Add(new MenuEntry("lock", Loc.T("Ir a Playnite")) { Right = Loc.T("Playnite como administrador") });
                map.Add(MenuAction.ElevatedHelp);
            }
            if (notPaused && AdminFlag.HasInUser(notPausedExe))
            {
                items.Add(new MenuEntry("lock", Loc.T("Quitar modo administrador del juego")));
                map.Add(MenuAction.RemoveAdmin);
            }
            List<MenuRecent> recents = settings.ShowRecents ? GetRecents() : null;
            string endDesc = recents != null ? Loc.T("Cierra el juego · ← cambiar a otro") : null;
            items.Add(noFocus
                ? new MenuEntry("circle-x", Loc.T("Finalizar juego")) { Danger = true, Right = Loc.T("pide permiso de Windows"), Desc = endDesc }
                : new MenuEntry("circle-x", Loc.T("Finalizar juego")) { Danger = true, Desc = endDesc });
            map.Add(MenuAction.EndGame);
            items.Add(new MenuEntry("power", Loc.T("Energía")) { Desc = Loc.T("Suspender, reiniciar o apagar el equipo") });
            map.Add(MenuAction.Power);

            // Identificadores y grupos de las filas; después se aplican el orden y la visibilidad elegidos en los ajustes.
            for (int i = 0; i < items.Count && i < map.Count; i++)
            {
                string rid = RowIdOf(map[i]);
                items[i].Id = rid;
                MenuRowDef rdef = rid != null ? MenuLook.Def(rid) : null;
                items[i].Group = rdef != null ? rdef.Group : 1;
            }
            ArrangeRows(items, map);
            int cancelRow = Math.Max(0, map.IndexOf(MenuAction.Back));

            string sess = SessionText();
            string head = noFocus
                ? Loc.T("Juego como administrador · sin pausa · sesión {0}", sess)
                : (notPaused
                    ? (notPausedReason != null
                        ? Loc.T("Juego en marcha (no se pausa: {0}) · sesión {1}", Loc.T(notPausedReason), sess)
                        : Loc.T("Juego en marcha (no se puede pausar) · sesión {0}", sess))
                    : Loc.T("Juego pausado · sesión {0}", sess));
            // Tras abrir un reproductor la fila pasa de «Abrir música» a «Música»: el cursor se queda en ella.
            int start = map.IndexOf(startOn);
            if (start < 0 && startOn == MenuAction.OpenMusic)
            {
                start = map.IndexOf(MenuAction.Music);
            }
            start = Math.Max(0, start);
            int idx;
            pendingRecents = recents;
            pendingDownloadsKey = Cuc.Available;
            try
            {
                idx = Choose(head, GameName(), items, start, cancelRow, true);
            }
            finally
            {
                pendingRecents = null;
                pendingDownload = null;
                pendingDownloadsKey = false;
            }
            // «Recordar la última posición»: se guarda la fila en la que estaba el cursor al cerrar el menú, sea cual sea la vía
            // (aceptar, B, Guía…), no solo la acción elegida.
            int closedOn = lastClosedOn;
            if (closedOn >= 0 && closedOn < map.Count)
            {
                MenuAction onRow = map[closedOn];
                rememberedMain = (onRow == MenuAction.EndGame || onRow == MenuAction.Power) ? MenuAction.Back : onRow;
                if (settings.RememberPosition)
                {
                    logger.Info("Menú: posición guardada " + rememberedMain);
                }
            }
            if (idx == MenuWindow.DownloadsChoice)
            {
                // Descargas con Start: al volver, el cursor sigue en la fila en la que estaba.
                downloadsReturnRow = closedOn >= 0 && closedOn < map.Count ? (MenuAction?)map[closedOn] : null;
                return MenuAction.Downloads;
            }
            if (recents != null && idx >= map.Count && idx - map.Count < recents.Count)
            {
                switchTargetId = recents[idx - map.Count].Id;
                return MenuAction.SwitchGame;
            }
            return idx >= 0 && idx < map.Count ? map[idx] : MenuAction.Back;
        }

        private static string RowIdOf(MenuAction a)
        {
            switch (a)
            {
                case MenuAction.Back: return "back";
                case MenuAction.Screenshot: return "screenshot";
                case MenuAction.Clip: return "clip";
                case MenuAction.Record: return "record";
                case MenuAction.Captures:
                case MenuAction.Gallery: return "captures";
                case MenuAction.Achievements: return "achievements";
                case MenuAction.Downloads: return "downloads";
                case MenuAction.DoneNotice: return "done";
                case MenuAction.Music:
                case MenuAction.OpenMusic: return "music";
                case MenuAction.Browse:
                case MenuAction.ElevatedHelp: return "browse";
                case MenuAction.RemoveAdmin: return "removeadmin";
                case MenuAction.EndGame: return "end";
                case MenuAction.Power: return "power";
                default: return null;
            }
        }

        // Aplica el orden y las filas ocultas de los ajustes («Volver al juego» y «Energía» nunca se ocultan).
        private void ArrangeRows(List<MenuEntry> items, List<MenuAction> map)
        {
            try
            {
                List<string> order = MenuLook.EffectiveOrder(settings.MenuRowOrder);
                HashSet<string> hidden = new HashSet<string>(settings.MenuRowHidden ?? new List<string>());
                List<MenuEntry> ni = new List<MenuEntry>();
                List<MenuAction> nm = new List<MenuAction>();
                foreach (string id in order)
                {
                    MenuRowDef d = MenuLook.Def(id);
                    if (d != null && d.CanHide && hidden.Contains(id))
                    {
                        continue;
                    }
                    for (int i = 0; i < items.Count && i < map.Count; i++)
                    {
                        if (items[i].Id == id)
                        {
                            ni.Add(items[i]);
                            nm.Add(map[i]);
                        }
                    }
                }
                // «Actualización completada» es un aviso, no una fila configurable: va justo antes de las filas de información o de sistema.
                for (int i = 0; i < items.Count && i < map.Count; i++)
                {
                    if (items[i].Id == "done")
                    {
                        int at = ni.FindIndex(x => x.Group >= 1);
                        if (at < 0)
                        {
                            at = ni.Count;
                        }
                        ni.Insert(at, items[i]);
                        nm.Insert(at, map[i]);
                    }
                }
                if (ni.Count == 0)
                {
                    return;
                }
                items.Clear();
                items.AddRange(ni);
                map.Clear();
                map.AddRange(nm);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo aplicar el orden de las filas del menú");
            }
        }

        private MenuAction ShowPowerPage(bool hasGame)
        {
            List<MenuEntry> items = new List<MenuEntry>
            {
                new MenuEntry("moon", Loc.T("Suspender")),
                new MenuEntry("refresh-cw", Loc.T("Reiniciar")) { Danger = true },
                new MenuEntry("power", Loc.T("Apagar")) { Danger = true },
                new MenuEntry("arrow-left", Loc.T("Atrás"))
            };
            string text = hasGame
                ? Loc.T("Energía. Suspender deja el juego pausado. Reiniciar y apagar cierran antes el juego.")
                : Loc.T("Energía");
            int idx = Choose(text, Loc.T("Energía"), items, 0, 3, hasGame);
            switch (idx)
            {
                case 0: return MenuAction.Sleep;
                case 1: return MenuAction.Restart;
                case 2: return MenuAction.Shutdown;
                default: return MenuAction.Cancel;
            }
        }

        // Logros del juego actual (null si no hay plugin, datos o juego). Se lee una vez por menú.
        private static bool IsSteamGame(Game g)
        {
            try
            {
                return g != null && g.PluginId == new Guid("CB91DFC9-B977-43BF-8E70-55F46E410FAB") && SteamLive.IsSteamAppId(g.GameId);
            }
            catch
            {
                return false;
            }
        }

        private string achSourceLogged = "";
        private DateTime awAskedAt = DateTime.MinValue;
        private int awAsking;

        // Una sola configuración del cliente de AW Next, también al cambiar los ajustes.
        private void ApplyAwSettings()
        {
            try
            {
                string src = settings.AchievementSource ?? "auto";
                AwNextClient.Instance.Configure(src == "auto" || src == "awnext", settings.AwPort, settings.AwLogin, GetPluginUserDataPath());
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo configurar la conexión con AW Next");
            }
        }

        private bool awEventsHooked;

        private void HookAwEvents()
        {
            if (awEventsHooked)
            {
                return;
            }
            awEventsHooked = true;
            AwNextClient.Instance.LiveUnlock += OnAwLiveUnlock;
            AwNextClient.Instance.StateChanged += () =>
            {
                // Al conectarse, se piden ya los logros del juego en curso (si lo hay).
                if (AwNextClient.Instance.State == AwState.Connected)
                {
                    Game cg;
                    lock (gate)
                    {
                        cg = currentGame;
                    }
                    if (cg != null)
                    {
                        RequestAwInBackground(cg, true);
                    }
                }
            };
        }

        // Ruta del .exe del juego en marcha (la ventana principal del juego), para que AW Next lo reconozca con el máximo acierto.
        private string GameExeForAw(Game g)
        {
            try
            {
                List<int> pids = FindGamePids();
                IntPtr hw = FindMainWindow(pids);
                if (hw != IntPtr.Zero)
                {
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(hw, out pid);
                    string p = NativeMethods.GetProcessPath((int)pid);
                    if (!string.IsNullOrEmpty(p))
                    {
                        return p;
                    }
                }
                foreach (int pid in pids)
                {
                    string p = NativeMethods.GetProcessPath(pid);
                    if (!string.IsNullOrEmpty(p))
                    {
                        return p;
                    }
                }
            }
            catch
            {
            }
            return "";
        }

        private string GameLaunchOptionsForAw(Game g)
        {
            try
            {
                GameAction a = g.GameActions != null ? g.GameActions.FirstOrDefault(x => x.IsPlayAction) : null;
                if (a != null && !string.IsNullOrEmpty(a.Arguments))
                {
                    return PlayniteApi.ExpandGameVariables(g, a.Arguments) ?? "";
                }
            }
            catch
            {
            }
            return "";
        }

        // Pide (en segundo plano, sin bloquear nada) los logros del juego a AW Next. Con force = false no repite la pregunta
        // si se hizo hace menos de 10 s o si AW Next dijo hace poco que no conoce el juego.
        private void RequestAwInBackground(Game g, bool force)
        {
            try
            {
                string src = settings.AchievementSource ?? "auto";
                if ((src != "auto" && src != "awnext") || g == null || AwNextClient.Instance.State != AwState.Connected)
                {
                    return;
                }
                string id = g.Id.ToString();
                if (!force)
                {
                    if ((DateTime.UtcNow - awAskedAt).TotalSeconds < 10 || AwNextClient.Instance.RecentlyNotFound(id, 60))
                    {
                        return;
                    }
                }
                if (Interlocked.CompareExchange(ref awAsking, 1, 0) != 0)
                {
                    return;
                }
                awAskedAt = DateTime.UtcNow;
                string name = g.Name ?? "";
                string steam = IsSteamGame(g) ? g.GameId : "";
                Task.Run(() =>
                {
                    try
                    {
                        string exe = GameExeForAw(g);
                        string opts = GameLaunchOptionsForAw(g);
                        AwGameData d = AwNextClient.Instance.Request(id, exe, opts, steam, name);
                        if (d != null)
                        {
                            OnAwDataChanged(id, null);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Error al pedir los logros a AW Next");
                    }
                    finally
                    {
                        Interlocked.Exchange(ref awAsking, 0);
                    }
                });
            }
            catch
            {
            }
        }

        // Un desbloqueo (o progreso) real del juego en curso: se vuelve a pedir la lista y, con el menú abierto, se refresca.
        private void OnAwLiveUnlock(string awAppId, string achievementId)
        {
            try
            {
                Game g;
                lock (gate)
                {
                    g = currentGame;
                }
                if (g == null)
                {
                    return;
                }
                string id = g.Id.ToString();
                string known = AwNextClient.Instance.PlayniteIdForAwId(awAppId);
                if (known != null && known != id)
                {
                    return; // es de otro juego
                }
                Task.Run(() =>
                {
                    try
                    {
                        // Si hay una petición en curso se espera un momento para no perder el cambio.
                        for (int i = 0; i < 20 && Interlocked.CompareExchange(ref awAsking, 1, 0) != 0; i++)
                        {
                            Thread.Sleep(250);
                        }
                        if (awAsking != 1)
                        {
                            return;
                        }
                        try
                        {
                            awAskedAt = DateTime.UtcNow;
                            AwGameData d = AwNextClient.Instance.Request(id, GameExeForAw(g), GameLaunchOptionsForAw(g),
                                                                          IsSteamGame(g) ? g.GameId : "", g.Name ?? "");
                            if (d != null)
                            {
                                OnUnlockToast(d, achievementId);
                                OnAwDataChanged(id, achievementId);
                            }
                        }
                        finally
                        {
                            Interlocked.Exchange(ref awAsking, 0);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "Error al actualizar los logros tras un aviso de AW Next");
                    }
                });
            }
            catch
            {
            }
        }

        private static string AchKey(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        private readonly HashSet<string> shotLogged = new HashSet<string>();

        // Captura que Playnite Achievements guardó al desbloquear un logro. Se busca en la carpeta que indican sus ajustes
        // (si se puede leer) y en su carpeta de datos, por el nombre API o el nombre del logro dentro de la ruta. Solo lee.
        private string FindAchShot(AchievementItem a)
        {
            Game g;
            lock (gate)
            {
                g = currentGame;
            }
            if (g == null || a == null)
            {
                return null;
            }
            List<string> roots = new List<string>();
            try
            {
                string pa = Path.Combine(PlayniteApi.Paths.ExtensionsDataPath, "e6aad2c9-6e06-4d8d-ac55-ac3b252b5f7b");
                if (Directory.Exists(pa))
                {
                    foreach (string f in Directory.GetFiles(pa, "*.json", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(f);
                            if (fi.Length > 600 * 1024)
                            {
                                continue;
                            }
                            string txt = File.ReadAllText(f);
                            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(txt, "\"([^\"]*(?:[Ss]creenshot|[Cc]apture)[^\"]*)\"\\s*:\\s*\"([^\"]+)\""))
                            {
                                string v = m.Groups[2].Value.Replace("\\\\", "\\");
                                if (v.Length > 2 && Directory.Exists(v) && !roots.Contains(v))
                                {
                                    roots.Add(v);
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                    roots.Add(pa);
                }
            }
            catch
            {
            }
            string api = AchKey(a.Api);
            string nm = AchKey(a.Name);
            string gid = g.Id.ToString().ToLowerInvariant();
            string gname = AchKey(g.Name);
            string best = null;
            DateTime bestTime = DateTime.MinValue;
            int scanned = 0;
            foreach (string root in roots)
            {
                try
                {
                    foreach (string f in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                    {
                        if (++scanned > 20000)
                        {
                            break;
                        }
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".webp" && ext != ".bmp")
                        {
                            continue;
                        }
                        string key = AchKey(f.Substring(root.Length));
                        bool byAch = (api.Length > 2 && key.Contains(api)) || (nm.Length > 3 && key.Contains(nm));
                        if (!byAch)
                        {
                            continue;
                        }
                        // En una carpeta general hace falta además que la ruta nombre el juego (por su id o su nombre).
                        bool byGame = key.Contains(AchKey(gid)) || (gname.Length > 2 && key.Contains(gname));
                        if (!byGame && roots.IndexOf(root) == roots.Count - 1)
                        {
                            continue;
                        }
                        DateTime t = File.GetLastWriteTimeUtc(f);
                        if (t > bestTime)
                        {
                            bestTime = t;
                            best = f;
                        }
                    }
                }
                catch
                {
                }
                if (best != null)
                {
                    break;
                }
            }
            string logKey = g.Id + "|" + a.Api;
            lock (shotLogged)
            {
                if (shotLogged.Add(logKey))
                {
                    logger.Info("Captura del logro \"" + a.Name + "\": " + (best ?? "no encontrada") + " (" + scanned + " archivos mirados en " + roots.Count + " carpeta(s): " + string.Join(" ; ", roots) + ").");
                }
            }
            return best;
        }

        private string lastToastApi;
        private DateTime lastToastAt = DateTime.MinValue;

        // Aviso dorado de logro conseguido (opcional). Solo con el juego en pantalla: con el menú abierto el logro ya sale resaltado en la lista.
        private void OnUnlockToast(AwGameData d, string api)
        {
            try
            {
                if (!settings.UnlockToast || activeMenu != null || d == null || d.Items == null || string.IsNullOrEmpty(api))
                {
                    return;
                }
                AchievementItem a = d.Items.FirstOrDefault(x => string.Equals(x.Api, api, StringComparison.OrdinalIgnoreCase));
                if (a == null || !a.Unlocked)
                {
                    return;
                }
                if (lastToastApi == api && (DateTime.UtcNow - lastToastAt).TotalSeconds < 15)
                {
                    return; // el mismo aviso llegó dos veces
                }
                lastToastApi = api;
                lastToastAt = DateTime.UtcNow;
                string name = a.Hidden && string.IsNullOrEmpty(a.Name) ? Loc.T("Logro secreto") : a.Name;
                int tier = MenuWindow.TrophyTier(a);
                logger.Info("Aviso de logro: \"" + name + "\".");
                UiFeedback.Play(UiFeedback.Kind.Trophy);
                PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() => Toast.ShowTrophy(Loc.T("Logro desbloqueado"), name, a.IconPath, tier)));
            }
            catch
            {
            }
        }

        // Llegaron datos nuevos de AW Next. Si la pantalla de logros está abierta, se actualiza al momento.
        private void OnAwDataChanged(string playniteGameId, string focusApi)
        {
            MenuWindow w = activeMenu;
            if (w == null)
            {
                return;
            }
            PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    MenuWindow m = activeMenu;
                    Game g;
                    lock (gate)
                    {
                        g = currentGame;
                    }
                    if (m == null || g == null || g.Id.ToString() != playniteGameId || !m.InAchievements)
                    {
                        return;
                    }
                    List<AchievementItem> list = GetAchievements();
                    if (list == null)
                    {
                        return;
                    }
                    int got = list.Count(x => x.Unlocked);
                    double frac = list.Count > 0 ? (double)got / list.Count : 0;
                    string summary = Loc.T("{0} de {1} · {2} %", got, list.Count, (int)Math.Round(frac * 100));
                    m.RefreshAchievements(list, summary, frac, focusApi);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo refrescar la pantalla de logros");
                }
            }));
        }

        private List<AchievementItem> GetAchievements()
        {
            try
            {
                Game g;
                lock (gate)
                {
                    g = currentGame;
                }
                if (g == null)
                {
                    return null;
                }
                string id = g.Id.ToString();
                string steamId = IsSteamGame(g) ? g.GameId : null;
                string source = settings.AchievementSource ?? "auto";
                if (source == "none")
                {
                    return null;
                }
                // Achievement Watcher Next: solo se usa lo que ya llegó en segundo plano; el menú nunca espera a la conexión.
                AwGameData aw = null;
                if (source == "auto" || source == "awnext")
                {
                    aw = AwNextClient.Instance.Cached(id);
                    RequestAwInBackground(g, false);
                }
                long stamp = (aw != null ? aw.Version * 7919 : AchievementReader.Stamp(PlayniteApi.Paths.ExtensionsDataPath) ^ (SteamLive.Stamp(steamId) * 31))
                             ^ (aw != null ? 1 : 0) ^ (long)source.GetHashCode();
                // Se vuelve a leer si cambiaron los datos desde la última lectura.
                if (achFor == id && stamp == achStamp)
                {
                    return achCache;
                }
                List<AchievementItem> list;
                if (aw != null)
                {
                    list = aw.Items.ToList();
                    if (achSourceLogged != id + "|aw")
                    {
                        achSourceLogged = id + "|aw";
                        logger.Info("Logros: fuente usada para \"" + g.Name + "\": Achievement Watcher Next (" + list.Count + ").");
                    }
                    steamId = null; // el estado de Steam solo se mezcla con los datos de Playnite Achievements
                }
                else if (source == "awnext")
                {
                    if (achSourceLogged != id + "|none")
                    {
                        achSourceLogged = id + "|none";
                        logger.Info("Logros: AW Next no tiene datos de \"" + g.Name + "\" (fuente elegida: solo AW Next); la fila Logros se oculta.");
                    }
                    achCache = null;
                    achFor = id;
                    achStamp = stamp;
                    return null;
                }
                else
                {
                    AchievementReader.Preload(PlayniteApi.Paths.ApplicationPath);
                    list = AchievementReader.Read(PlayniteApi.Paths.ExtensionsDataPath, g.Id, m => logger.Info(m));
                    if (list != null && achSourceLogged != id + "|pa")
                    {
                        achSourceLogged = id + "|pa";
                        logger.Info("Logros: fuente usada para \"" + g.Name + "\": Playnite Achievements (" + list.Count + ").");
                    }
                }
                if (list != null && steamId != null)
                {
                    // Estado local de Steam: refleja logros y contadores al momento, sin esperar al otro plugin.
                    SteamLive.Apply(steamId, list, m => logger.Info(m));
                }
                if (list != null)
                {
                    // Conseguidos (los más recientes primero), luego pendientes y al final los secretos.
                    list = list
                        .OrderBy(a => a.Unlocked ? 0 : (a.Hidden ? 2 : 1))
                        .ThenByDescending(a => a.UnlockTime ?? DateTime.MinValue)
                        .ThenByDescending(a => a.Percent ?? 0)
                        .ToList();
                }
                achCache = list;
                achFor = id;
                achStamp = stamp;
                if (list != null)
                {
                    logger.Info("Logros: leídos " + list.Count + " (conseguidos " + list.Count(x => x.Unlocked) +
                                "), marca " + (stamp == 0 ? "?" : stamp.ToString()));
                }
                return list;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron cargar los logros");
                return null;
            }
        }

        // Nombre del juego y variantes con las que las herramientas de captura suelen nombrar carpetas y archivos.
        // true si otro juego de la biblioteca empieza por ese nombre corto (saga con varios juegos).
        private bool IsSharedNamePrefix(Game g, string prefix)
        {
            try
            {
                string p = prefix.Trim();
                return p.Length > 0 && PlayniteApi.Database.Games.Any(o => o.Id != g.Id && o.Name != null &&
                                                                          o.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        private List<string> CaptureNames(Game g)
        {
            List<string> names = new List<string>();
            names.Add(g.Name);
            foreach (string sep in new[] { ":", " - ", " – ", " — " })
            {
                int i = g.Name.IndexOf(sep, StringComparison.Ordinal);
                if (i >= 4)
                {
                    string shortName = g.Name.Substring(0, i);
                    if (IsSharedNamePrefix(g, shortName))
                    {
                        // Hay otro juego en la biblioteca que empieza igual (p. ej. «SILENT HILL: Townfall» y «SILENT HILL f»):
                        // buscar solo por «SILENT HILL» mezclaría las capturas de los dos.
                        logger.Info("Capturas: se descarta el nombre corto \"" + shortName.Trim() + "\" porque lo comparten otros juegos de la biblioteca.");
                    }
                    else
                    {
                        names.Add(shortName);
                    }
                }
            }
            try
            {
                if (!string.IsNullOrWhiteSpace(g.InstallDirectory))
                {
                    string dir = PlayniteApi.ExpandGameVariables(g, g.InstallDirectory).TrimEnd('\\');
                    names.Add(Path.GetFileName(dir));
                }
                List<int> pids = FindGamePids();
                foreach (int pid in pids)
                {
                    string p = NativeMethods.GetProcessPath(pid);
                    if (!string.IsNullOrEmpty(p))
                    {
                        names.Add(Path.GetFileNameWithoutExtension(p));
                    }
                }
            }
            catch
            {
            }
            string[] generic = { "game", "launcher", "start", "play", "client", "main", "app", "shipping" };
            return names.Where(n => !string.IsNullOrWhiteSpace(n) && Array.IndexOf(generic, n.Trim().ToLowerInvariant()) < 0)
                        .Distinct().ToList();
        }

        private List<string> CaptureRoots()
        {
            List<string> roots = new List<string>();
            if (!string.IsNullOrWhiteSpace(settings.CaptureFolders))
            {
                roots.AddRange(settings.CaptureFolders.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            }
            roots.AddRange(CaptureScanner.DefaultRoots());
            return roots;
        }

        // Carpetas donde se han visto aparecer capturas de este juego (se aprenden solas).
        private string LearnedFile()
        {
            return Path.Combine(GetPluginUserDataPath(), "capture_folders.txt");
        }

        private string lastColorInfo;
        private string lastFontInfo;

        // Imagen que sustituye a la miniatura si el juego no deja verse: su última captura o, si no hay, su fondo.
        private Tuple<ImageSource, bool> LoadPipFallback(ImageSource backdrop)
        {
            try
            {
                List<CaptureItem> caps = GetCaptures();
                CaptureItem best = null;
                if (caps != null)
                {
                    foreach (CaptureItem c in caps)
                    {
                        if (!c.IsVideo && (best == null || c.Time > best.Time))
                        {
                            best = c;
                        }
                    }
                }
                if (best != null && File.Exists(best.Path))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 840;
                    bi.UriSource = new Uri(best.Path);
                    bi.EndInit();
                    bi.Freeze();
                    return Tuple.Create<ImageSource, bool>(bi, true);
                }
            }
            catch (Exception ex)
            {
                logger.Info("No se pudo cargar la última captura: " + ex.Message);
            }
            return backdrop != null ? Tuple.Create(backdrop, false) : null;
        }

        // Lee fullscreenConfig.json de Playnite: "ButtonPrompts" es 0/"Xbox" o 1/"PlayStation". Devuelve null si no está.
        private string PlayniteButtonPrompts()
        {
            try
            {
                string file = Path.Combine(PlayniteApi.Paths.ConfigurationPath, "fullscreenConfig.json");
                if (!File.Exists(file))
                {
                    return null;
                }
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                    File.ReadAllText(file), "\"ButtonPrompts\"\\s*:\\s*\"?(\\w+)\"?");
                if (!m.Success)
                {
                    return null;
                }
                string v = m.Groups[1].Value;
                if (v == "1" || string.Equals(v, "PlayStation", StringComparison.OrdinalIgnoreCase))
                {
                    return "PlayStation";
                }
                if (v == "0" || string.Equals(v, "Xbox", StringComparison.OrdinalIgnoreCase))
                {
                    return "Xbox";
                }
            }
            catch
            {
            }
            return null;
        }

        // "Auto": los iconos que el usuario tiene elegidos en Playnite; si no se pueden leer, según el mando conectado.
        private string ResolveButtonStyle()
        {
            string st = settings.ButtonStyle;
            if (string.Equals(st, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                // 1.º lo que el usuario tiene elegido en Playnite (Ajustes > Pantalla completa > Iconos de los botones);
                // 2.º si no se puede leer, el tipo de mando conectado.
                string fromPlaynite = PlayniteButtonPrompts();
                if (fromPlaynite != null)
                {
                    return fromPlaynite;
                }
                try
                {
                    ControllerBattery.Preload(PlayniteApi.Paths.ApplicationPath);
                    return ControllerBattery.GuessLayout();
                }
                catch
                {
                    return "Xbox";
                }
            }
            return st;
        }

        private List<string> LearnedFolders(string gameId)
        {
            lock (learnLock)
            {
                if (learnedFolders == null)
                {
                    learnedFolders = new Dictionary<string, List<string>>();
                    try
                    {
                        if (File.Exists(LearnedFile()))
                        {
                            foreach (string line in File.ReadAllLines(LearnedFile()))
                            {
                                int i = line.IndexOf('|');
                                if (i <= 0)
                                {
                                    continue;
                                }
                                string id = line.Substring(0, i);
                                if (!learnedFolders.ContainsKey(id))
                                {
                                    learnedFolders[id] = new List<string>();
                                }
                                learnedFolders[id].Add(line.Substring(i + 1));
                            }
                        }
                    }
                    catch
                    {
                    }
                }
                List<string> list;
                return learnedFolders.TryGetValue(gameId, out list) ? new List<string>(list) : new List<string>();
            }
        }

        private void RememberFolder(string gameId, string folder)
        {
            lock (learnLock)
            {
                LearnedFolders(gameId);
                List<string> list;
                if (!learnedFolders.TryGetValue(gameId, out list))
                {
                    list = new List<string>();
                    learnedFolders[gameId] = list;
                }
                if (list.Any(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }
                list.Add(folder);
                try
                {
                    List<string> lines = new List<string>();
                    foreach (KeyValuePair<string, List<string>> kv in learnedFolders)
                    {
                        foreach (string f in kv.Value)
                        {
                            lines.Add(kv.Key + "|" + f);
                        }
                    }
                    File.WriteAllLines(LearnedFile(), lines.ToArray());
                }
                catch
                {
                }
            }
        }

        // Tras pedir una captura, durante unos segundos vigila qué archivo nuevo aparece y en qué carpeta,
        // y se acuerda de ella para este juego. Solo corre esos segundos; luego no hace nada.
        private void LearnCaptureFolder(Game g, DateTime since)
        {
            if (g == null)
            {
                return;
            }
            string id = g.Id.ToString();
            string name = g.Name;
            Task.Run(() =>
            {
                try
                {
                    List<string> roots = CaptureRoots();
                    for (int i = 0; i < 10; i++)
                    {
                        Thread.Sleep(1000);
                        string file = CaptureScanner.FindNewCapture(roots, since);
                        if (file == null)
                        {
                            continue;
                        }
                        string dir = Path.GetDirectoryName(file);
                        bool isRoot = roots.Any(r =>
                        {
                            try
                            {
                                return string.Equals(Path.GetFullPath(r.Trim().Trim('"')).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                            }
                            catch
                            {
                                return false;
                            }
                        });
                        logger.Info("Captura nueva de \"" + name + "\": " + file + (isRoot ? " (carpeta raíz: se reconoce por el nombre del archivo)" : " (carpeta recordada para este juego)"));
                        if (!isRoot && !CaptureScanner.IsJunkPath(dir))
                        {
                            RememberFolder(id, dir);
                        }
                        ShowToast(Loc.T("Captura guardada"), Toast.Kind.Ok);
                        return;
                    }
                    logger.Info("Captura de \"" + name + "\": no ha aparecido ningún archivo nuevo en " + string.Join("; ", roots.Take(8)) +
                                ". Indica en Ajustes la carpeta donde tu programa guarda las capturas.");
                    ShowToast(Loc.T("No se detectó la captura"), Toast.Kind.Warn);
                    Notify(Loc.T("No he detectado ninguna captura nueva. Comprueba en Ajustes el programa de captura, su atajo y la carpeta donde guarda."));
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo localizar la captura nueva");
                }
            });
        }

        // Capturas y clips del juego actual (null si no hay juego). Se buscan una vez por menú.
        private List<CaptureItem> GetCaptures()
        {
            try
            {
                Game g;
                lock (gate)
                {
                    g = currentGame;
                }
                if (g == null)
                {
                    return null;
                }
                string id = g.Id.ToString();
                if (capFor == id)
                {
                    return capCache;
                }
                List<string> roots = CaptureRoots();
                Stopwatch sw = Stopwatch.StartNew();
                List<string> direct = new List<string>();
                if (g.PluginId == new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab"))
                {
                    direct.AddRange(CaptureScanner.SteamFolders(g.GameId));
                }
                List<string> names = CaptureNames(g);
                // Carpetas aprendidas: las que llevan el nombre del juego son suyas enteras; las demás («Playnite», «unknown»...) las
                // comparten varios juegos y solo cuentan los archivos guardados durante una sesión de este.
                List<string> shared = CaptureScanner.SharedFolders(roots);
                foreach (string lf in LearnedFolders(id))
                {
                    if (CaptureScanner.IsJunkPath(lf))
                    {
                        continue;
                    }
                    if (CaptureScanner.IsGameFolder(lf, names))
                    {
                        direct.Add(lf);
                    }
                    else
                    {
                        shared.Add(lf);
                    }
                }
                List<CaptureItem> list = CaptureScanner.Scan(names, roots, 60, direct, shared, SessionsOf(g.Id));
                logger.Info("Capturas de \"" + g.Name + "\": " + list.Count + " encontradas en " + sw.ElapsedMilliseconds + " ms");
                if (list.Count == 0)
                {
                    logger.Info("Capturas: nombres buscados [" + string.Join(" | ", names) + "]. Carpetas en las raíces: " + CaptureScanner.DescribeRoots(roots));
                }
                capCache = list;
                capFor = id;
                return list;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron buscar las capturas");
                return null;
            }
        }

        private void ShowCapturesPage()
        {
            Stopwatch swCap = Stopwatch.StartNew();
            List<CaptureItem> list = GetCaptures();
            Diag.Log("Galería: lista de capturas (" + (list == null ? 0 : list.Count) + ")", swCap.ElapsedMilliseconds);
            if (list == null || list.Count == 0)
            {
                return;
            }
            try
            {
                ShowChoice(null, new List<MenuEntry> { new MenuEntry(null, null) }, 0, 0, true, null, list);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar la galería de capturas");
            }
        }

        private void ShowAchievementsPage()
        {
            achFor = null; // al abrir la página siempre se lee el estado más reciente
            List<AchievementItem> list = GetAchievements();
            if (list == null)
            {
                return;
            }
            try
            {
                ShowChoice(null, new List<MenuEntry> { new MenuEntry(null, null) }, 0, 0, true, list);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar la pantalla de logros");
            }
        }

        private ImageSource SafeCover(Game g)
        {
            try
            {
                return LoadCover(g);
            }
            catch
            {
                return null;
            }
        }

        private bool Confirm(string text)
        {
            return Confirm(text, null, null, null);
        }

        private ConfirmSpec pendingConfirm;   // la pantalla que se va a abrir es una pregunta (tarjeta centrada)

        // Pregunta de confirmación en una tarjeta centrada: icono de la acción, la pregunta, su consecuencia, el juego afectado
        // y dos botones («Cancelar», enfocado por defecto, y la acción). El texto llega entero y se parte por el signo de
        // interrogación: la pregunta es el título y lo demás, la consecuencia.
        private bool Confirm(string text, string glyph, string yesText, string gameName)
        {
            return Confirm(text, glyph, yesText, gameName, null);
        }

        private bool Confirm(string text, string glyph, string yesText, string gameName, ImageSource gameCover)
        {
            if (!settings.ConfirmActions)
            {
                return true;
            }
            if (gameName != null && gameCover == null)
            {
                // Carátula del juego en curso (el que se va a cerrar) para la ficha de la tarjeta.
                try
                {
                    Game cg;
                    lock (gate)
                    {
                        cg = currentGame;
                    }
                    if (cg != null)
                    {
                        gameCover = GetCover(cg);
                    }
                }
                catch
                {
                }
            }
            string title = text ?? "", sub = "";
            int q = title.IndexOfAny(new[] { '?', '？' });
            if (q >= 0 && q < title.Length - 1)
            {
                sub = title.Substring(q + 1).Trim();
                title = title.Substring(0, q + 1).Trim();
            }
            List<MenuEntry> items = new List<MenuEntry>
            {
                new MenuEntry("check", yesText ?? Loc.T("Sí")),
                new MenuEntry("x", Loc.T("Cancelar"))
            };
            pendingConfirm = new ConfirmSpec
            {
                Glyph = glyph ?? "check",
                Title = title,
                Sub = sub,
                GameName = gameName,
                Cover = gameCover,
                YesText = yesText ?? Loc.T("Sí"),
                NoText = Loc.T("Cancelar")
            };
            try
            {
                return Choose(text, Loc.T("Confirmar"), items, 1, 1, false) == 0;
            }
            finally
            {
                pendingConfirm = null;
            }
        }

        // Guardián de foco: mientras hay un juego en marcha (y el menú no está abierto), Playnite no debe
        // quedar delante. Si aparece solo (p. ej. al cerrar el overlay del programa de capturas, porque el
        // juego se minimiza al perder el foco), se minimiza y se devuelve el foco a la ventana anterior
        // (si sigue visible) o al juego.
        private void StartGuardian()
        {
            StopGuardian();
            CancellationTokenSource cts = new CancellationTokenSource();
            guardianCts = cts;
            Task.Run(() => GuardianLoop(cts.Token));
        }

        private void StopGuardian()
        {
            CancellationTokenSource cts = guardianCts;
            guardianCts = null;
            if (cts != null)
            {
                cts.Cancel();
            }
        }

        private DateTime gameStartedAt = DateTime.MinValue;
        private string notPausedReason;
        private readonly Dictionary<string, string> antiCheatCache = new Dictionary<string, string>();
        private List<int> mutedPids = new List<int>(); // procesos del juego silenciados por el menú
        private bool notPaused;      // el menú está abierto con el juego sin pausar
        private bool noFocus;        // el juego es elevado: no se puede pasar el foco ni cerrar el juego
        private string notPausedExe;

        private void GuardianLoop(CancellationToken ct)
        {
            IntPtr lastOther = IntPtr.Zero;
            IntPtr lastSeen = IntPtr.Zero;
            bool seenGame = false;
            bool popped = false;
            DateTime poppedSince = DateTime.MinValue;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (!settings.KeepGameInFront)
                    {
                        Thread.Sleep(1000);
                        continue;
                    }
                    Thread.Sleep(200);
                    Game g;
                    bool skip;
                    lock (gate)
                    {
                        g = currentGame;
                        skip = menuOpen || busy || dialogOpen;
                    }
                    if (g == null || skip || activeMenu != null)
                    {
                        continue;
                    }
                    IntPtr pn = playniteHwnd;
                    if (pn == IntPtr.Zero)
                    {
                        pn = GetPlayniteWindow();
                        if (pn == IntPtr.Zero)
                        {
                            continue;
                        }
                        playniteHwnd = pn;
                    }

                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    if (fg != lastSeen)
                    {
                        logger.Info("Primer plano: " + NativeMethods.Describe(fg));
                        lastSeen = fg;
                    }

                    if (fg == pn)
                    {
                        if (!seenGame)
                        {
                            continue; // el juego aún se está abriendo
                        }
                        // Al abrirse el overlay del programa de capturas, Windows activa un momento Playnite
                        // hasta que el overlay termina de abrirse. No se interviene enseguida (cerraría el overlay):
                        // solo se manda Playnite al fondo y se espera. Si sigue ahí tras la espera, se devuelve el juego.
                        if (poppedSince == DateTime.MinValue)
                        {
                            poppedSince = DateTime.UtcNow;
                            popped = true;
                            NativeMethods.SendToBottom(pn);
                            continue;
                        }
                        // Justo al arrancar el juego no hay ningún overlay abierto: se actúa sin esperar (evita el parpadeo).
                        bool justStarted = (DateTime.UtcNow - gameStartedAt).TotalSeconds < 25;
                        if (!justStarted && (DateTime.UtcNow - poppedSince).TotalMilliseconds < 1200)
                        {
                            continue;
                        }
                        poppedSince = DateTime.MinValue;
                        IntPtr target = lastOther;
                        if (!IsUsableWindow(target, pn))
                        {
                            target = gameHwnd;
                            if (!IsUsableWindowAllowIconic(target))
                            {
                                target = FindMainWindow(FindGamePids());
                            }
                        }
                        if (target == IntPtr.Zero || !NativeMethods.IsWindow(target))
                        {
                            continue; // el juego ya no existe: no se toca nada
                        }
                        logger.Warn("Playnite ha aparecido solo durante el juego; se minimiza y se vuelve a " +
                                    NativeMethods.Describe(target) + ". Orden de ventanas:" + NativeMethods.DescribeZOrder(6));
                        NativeMethods.MinimizeNoActivate(pn);
                        playniteMinimizedByGuard = true;
                        NativeMethods.SendToBottom(pn);
                        NativeMethods.BringToFront(target, false);
                    }
                    else if (fg != IntPtr.Zero)
                    {
                        lastOther = fg;
                        poppedSince = DateTime.MinValue;
                        if (IsForegroundGame(g))
                        {
                            seenGame = true;
                            lastGameFgPid = ProcessGuard.GetForegroundPid();
                            lastGameFgTick = Environment.TickCount;
                        }
                        if ((popped || playniteMinimizedByGuard) && !NativeMethods.IsMinimized(pn) && NativeMethods.IsWindowVisible(pn))
                        {
                            // Playnite quedó visible detrás de la ventana con el foco: se minimiza sin activar nada.
                            logger.Info("Playnite seguía visible detrás de " + NativeMethods.Describe(fg) + "; se minimiza.");
                            NativeMethods.MinimizeNoActivate(pn);
                            playniteMinimizedByGuard = true;
                            popped = false;
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Error en el guardián de foco");
                    Thread.Sleep(1000);
                }
            }
        }

        private static bool IsUsableWindow(IntPtr h, IntPtr playnite)
        {
            if (h == IntPtr.Zero || h == playnite || !NativeMethods.IsWindow(h))
            {
                return false;
            }
            if (!NativeMethods.IsWindowVisible(h) || NativeMethods.IsMinimized(h))
            {
                return false;
            }
            string d = NativeMethods.Describe(h);
            return d.IndexOf("clase=Progman", StringComparison.Ordinal) < 0 &&
                   d.IndexOf("clase=WorkerW", StringComparison.Ordinal) < 0 &&
                   d.IndexOf("clase=Shell_TrayWnd", StringComparison.Ordinal) < 0;
        }

        private static bool IsUsableWindowAllowIconic(IntPtr h)
        {
            return h != IntPtr.Zero && NativeMethods.IsWindow(h);
        }

        // Vuelve al juego (ya hecho) y, cuando tiene el foco, envía el atajo del programa de capturas.
        private void SendCaptureKeys(string keys, string what)
        {
            try
            {
                // Se espera a que el juego tenga el foco (hasta 0,9 s) y después 0,9 s más: la Xbox Game Bar tarda en volver a
                // reconocer el juego tras recuperar el foco; con menos margen abre su panel («Gaming features not available») y no captura.
                IntPtr gw = gameHwnd;
                int waitedFg = 0;
                while (waitedFg < 900 && gw != IntPtr.Zero && NativeMethods.IsWindow(gw) && !NativeMethods.IsForeground(gw))
                {
                    Thread.Sleep(50);
                    waitedFg += 50;
                }
                Thread.Sleep(900);
                bool ok = KeyChord.Send(keys);
                logger.Info("Atajo de " + what + " (" + keys + ") enviado: " + ok +
                            ". Primer plano: " + NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
                // Diagnóstico: si el programa de capturas abre su propio panel en vez de capturar, el primer plano deja de ser el juego.
                Task.Run(() =>
                {
                    try
                    {
                        Thread.Sleep(1000);
                        logger.Info("Atajo de " + what + ": 1 s después, primer plano: " + NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
                    }
                    catch
                    {
                    }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo enviar el atajo de " + what);
            }
        }

        // Clip con el reproductor del sistema (cuando mpv no está o el clip no se puede reproducir en el menú): el menú y el telón
        // se ocultan con el juego aún en pausa, se trae el reproductor al frente y, al cerrarse, vuelve el menú en la misma galería.
        private bool OpenExternalVideo(string path)
        {
            return OpenExternalStart(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private bool OpenExternalStart(ProcessStartInfo psi, bool keepOpen = false, int waitMs = 8000, bool padMouse = false, bool killOnClose = false)
        {
            MenuWindow w = activeMenu;
            if (w == null || extPlayerActive || noFocus)
            {
                return false;
            }
            try
            {
                extPlayerActive = true;
                extPlayerKeepOpen = keepOpen;
                extPlayerHwnd = IntPtr.Zero;
                IntPtr before = NativeMethods.GetForegroundWindow();
                // El menú sigue a la vista mientras la ventana externa arranca: se oculta cuando esa ventana ya está pintada
                // (WatchExternalPlayer). Así no se ve en medio ni Playnite ni el telón con la imagen del juego.
                // El telón se queda arriba del todo mientras la ventana externa se abre (al ocultar el menú, Windows activa
                // Playnite y lo pondría delante de un telón normal). Cuando la ventana externa aparece, el telón pasa justo detrás.
                Process proc = Process.Start(psi);
                if (proc != null && psi.RedirectStandardError)
                {
                    int lines = 0;
                    proc.ErrorDataReceived += (s2, e2) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e2.Data) && lines++ < 15)
                        {
                            logger.Info("Reproductor externo (error): " + e2.Data);
                        }
                    };
                    proc.BeginErrorReadLine();
                }
                extKillProc = killOnClose ? proc : null;
                extWaitCover = killOnClose;
                if (padMouse)
                {
                    PadMouse.Start();
                }
                Task.Run(() => WatchExternalPlayer(w, before, proc, waitMs));
                return true;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo abrir el clip con el reproductor externo");
                extPlayerActive = false;
                PadMouse.Stop();
                try
                {
                    w.ShowAfterExternal();
                }
                catch
                {
                }
                return false;
            }
        }

        private bool IsGamePid(uint pid)
        {
            lock (gate)
            {
                return pausedPids.Contains((int)pid);
            }
        }

        private void WatchExternalPlayer(MenuWindow w, IntPtr before, Process proc = null, int waitMs = 8000)
        {
            IntPtr player = IntPtr.Zero;
            try
            {
                uint own = (uint)Process.GetCurrentProcess().Id;
                Stopwatch sw = Stopwatch.StartNew();
                while (extPlayerActive && sw.ElapsedMilliseconds < waitMs && player == IntPtr.Zero)
                {
                    Thread.Sleep(150);
                    if (proc != null)
                    {
                        try
                        {
                            if (proc.HasExited)
                            {
                                int code = proc.ExitCode;
                                logger.Info("Ventana externa: el proceso terminó con código " + code + " antes de abrir ventana.");
                                if (code != 0)
                                {
                                    break;
                                }
                                // Código 0: un navegador que ya estaba abierto recoge la dirección y este proceso termina. La ventana
                                // se busca entonces por el primer plano.
                                proc = null;
                                continue;
                            }
                            proc.Refresh();
                            if (proc.MainWindowHandle != IntPtr.Zero)
                            {
                                player = proc.MainWindowHandle;
                                break;
                            }
                        }
                        catch
                        {
                        }
                    }
                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    if (fg == IntPtr.Zero || fg == before)
                    {
                        continue;
                    }
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(fg, out pid);
                    if (pid != own && !IsGamePid(pid))
                    {
                        player = fg;
                    }
                }
                if (player == IntPtr.Zero)
                {
                    logger.Info("Reproductor externo: no se detectó su ventana en " + (waitMs / 1000) + " s; se vuelve al menú.");
                }
                else
                {
                    extPlayerHwnd = player;
                    // Mientras la ventana nueva arranca, el menú sigue delante (siempre encima) y la tapa. Se espera a que ocupe
                    // toda la pantalla (los navegadores abren a un tamaño y luego pasan a pantalla completa) y a que se pinte.
                    Stopwatch cover = Stopwatch.StartNew();
                    // Solo con la ventana propia (pantalla completa); el navegador del PC puede ir maximizado y no taparla nunca.
                    while (extWaitCover && extPlayerActive && cover.ElapsedMilliseconds < 4000 && !NativeMethods.CoversScreen(player))
                    {
                        Thread.Sleep(40);
                    }
                    Thread.Sleep(cover.ElapsedMilliseconds < 4000 ? 300 : 0);
                    logger.Info("Ventana externa: ocupa la pantalla = " + NativeMethods.CoversScreen(player) + " tras " + cover.ElapsedMilliseconds + " ms");
                    // Orden de capas, de arriba abajo: ventana externa > menú > telón > Playnite. Primero el menú deja de estar
                    // «siempre encima» (sigue delante de todo lo demás), después la ventana externa pasa al frente y el menú
                    // queda justo detrás de ella. Así lo que se ve debajo del navegador es el menú, no el juego.
                    IntPtr menuHwnd = IntPtr.Zero;
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        w.LowerForExternal();
                        menuHwnd = w.Hwnd;
                    });
                    NativeMethods.BringToFront(player, false);
                    PlayniteApi.MainView.UIDispatcher.Invoke(() => w.PlaceBehindExternal(player));
                    NativeMethods.PlaceBehind(curtainHwnd, menuHwnd);
                    PadMouse.Nudge(); // por si el navegador dejó de pintar mientras el menú lo tapaba
                    logger.Info("Reproductor externo abierto: " + NativeMethods.Describe(player));
                    while (extPlayerActive && NativeMethods.IsWindow(player))
                    {
                        Thread.Sleep(100);
                    }
                    logger.Info("Reproductor externo cerrado, se vuelve al menú.");
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Error vigilando el reproductor externo");
            }
            finally
            {
                extPlayerActive = false;
                extPlayerHwnd = IntPtr.Zero;
                PadMouse.Stop();
                // Ventana propia del navegador: al volver no debe quedar ningún proceso suyo abierto.
                Process kill = extKillProc;
                extKillProc = null;
                if (kill != null)
                {
                    try
                    {
                        if (!kill.HasExited && !kill.WaitForExit(1200))
                        {
                            kill.Kill();
                        }
                    }
                    catch
                    {
                    }
                }
                try
                {
                    if (activeMenu == w)
                    {
                        // El menú, arriba del todo; el telón (si hacía falta crearlo), detrás de él.
                        IntPtr mh = IntPtr.Zero;
                        PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                        {
                            w.ShowAfterExternal();
                            mh = w.Hwnd;
                        });
                        ShowCurtain(gameHwnd);
                        NativeMethods.PlaceBehind(curtainHwnd, mh);
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo volver a mostrar el menú");
                }
            }
        }

        // Tras Win+Alt+G (guardar los últimos segundos): espera hasta 10 s a un archivo nuevo en las carpetas de capturas y,
        // si no aparece, explica el motivo más probable (Game Bar sin grabación en segundo plano, o juego elevado).
        private void WatchNewClip(DateTime since)
        {
            bool elevated = false;
            try
            {
                if (NativeMethods.IsElevated(Process.GetCurrentProcess().Id) == 0)
                {
                    foreach (int gp in FindGamePids())
                    {
                        if (NativeMethods.IsElevated(gp) == 1)
                        {
                            elevated = true;
                            break;
                        }
                    }
                }
            }
            catch
            {
            }
            Task.Run(() =>
            {
                try
                {
                    List<string> roots = CaptureRoots();
                    for (int i = 0; i < 40; i++)
                    {
                        Thread.Sleep(250);
                        string file = CaptureScanner.FindNewCapture(roots, since);
                        if (file != null && !CaptureScanner.IsVideoFile(file))
                        {
                            file = null; // una captura de pantalla (p. ej. Win+Impr Pant) no es el clip
                        }
                        if (file != null)
                        {
                            logger.Info("Clip: archivo nuevo encontrado tras " + ((i + 1) * 250) + " ms: " + file);
                            // Se espera a que el tamaño se estabilice (la Game Bar sigue escribiendo) y se registra la duración real.
                            long last = -1;
                            for (int k = 0; k < 12; k++)
                            {
                                long len = 0;
                                try
                                {
                                    len = new FileInfo(file).Length;
                                }
                                catch
                                {
                                }
                                if (len > 0 && len == last)
                                {
                                    break;
                                }
                                last = len;
                                Thread.Sleep(250);
                            }
                            try
                            {
                                TimeSpan? d = Mp4Info.Duration(file);
                                logger.Info("Clip: duración real " + (d.HasValue ? d.Value.TotalSeconds.ToString("0.0") + " s" : "desconocida") +
                                            ", " + (last / 1024) + " KB.");
                            }
                            catch
                            {
                            }
                            ShowToast(Loc.T("Clip guardado"), Toast.Kind.Ok);
                            return;
                        }
                    }
                    logger.Info("Clip: no apareció ningún archivo nuevo en 10 s" + (elevated ? " (el juego se ejecuta como administrador)" : "") + ".");
                    ShowToast(Loc.T("No se guardó el clip"), Toast.Kind.Warn);
                    Notify(elevated
                        ? Loc.T("El juego se ejecuta como administrador: las teclas del atajo no llegan. Ejecuta Playnite como administrador o quita esa opción al juego.")
                        : (settings.CapturePreset == "Xbox Game Bar" || settings.CapturePreset == "Ninguno"
                            ? Loc.T("La Game Bar no guardó el clip. Activa «Grabar lo que ha pasado» en Configuración › Juegos › Capturas.")
                            : Loc.T("Tu programa de captura no guardó el clip. Comprueba que está abierto, que el atajo coincide con el suyo y que ningún otro programa (p. ej. el de la tarjeta gráfica) usa las mismas teclas.")));
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo comprobar si se guardó el clip");
                }
            });
        }

        // Muestra el menú visual; si no se puede crear la ventana, usa el diálogo de Playnite.
        private int Choose(string message, string caption, List<MenuEntry> items, int defaultIndex, int cancelIndex, bool showGame)
        {
            try
            {
                return ShowChoice(message, items, defaultIndex, cancelIndex, showGame);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Menú visual no disponible; se usa el diálogo de Playnite.");
            }

            List<MessageBoxOption> opts = new List<MessageBoxOption>();
            for (int i = 0; i < items.Count; i++)
            {
                opts.Add(new MessageBoxOption(items[i].Text, i == defaultIndex, i == cancelIndex));
            }
            return Pick(ShowOptions(message, caption, opts), opts);
        }

        private int ShowChoice(string message, List<MenuEntry> items, int defaultIndex, int cancelIndex, bool showGame,
                               List<AchievementItem> achList = null, List<CaptureItem> galList = null)
        {
            lock (gate)
            {
                dialogOpen = true;
            }
            MenuWindow w = null;
            try
            {
                int result = -1;
                using (ManualResetEventSlim evt = new ManualResetEventSlim(false))
                {
                    Action<int> handler = r =>
                    {
                        try
                        {
                            result = r;
                            evt.Set();
                        }
                        catch
                        {
                        }
                    };

                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        Game g;
                        lock (gate)
                        {
                            g = currentGame;
                        }
                        string title = null;
                        string total = null;
                        MenuWindow.StoryFraction = -1;
                        ImageSource cover = null;
                        ImageSource backdrop = null;
                        string text = message;
                        if (showGame && g != null)
                        {
                            title = g.Name;
                            cover = GetCover(g);
                            backdrop = GetBackdrop(g);
                            total = Loc.T("Total {0}", FormatPlaytime(g.Playtime));
                            MenuWindow.StoryFraction = StoryProgress(g);
                            text = null;
                        }
                        Func<string> session = () => Loc.T("Sesión {0}", SessionText());
                        string achSummary = null;
                        string galSummary = null;
                        if (galList != null)
                        {
                            int nv = galList.Count(x => x.IsVideo);
                            galSummary = Loc.T("{0} capturas · {1} clips", galList.Count - nv, nv);
                        }
                        double achFraction = 0;
                        if (achList != null)
                        {
                            int got = achList.Count(x => x.Unlocked);
                            achFraction = achList.Count > 0 ? (double)got / achList.Count : 0;
                            achSummary = Loc.T("{0} de {1} · {2} %", got, achList.Count, (int)Math.Round(achFraction * 100));
                        }

                        w = activeMenu;
                        if (w == null)
                        {
                            string colorInfo;
                            Color? accent = Palette.Choose(settings.MenuColors, cover, backdrop, out colorInfo);
                            if (colorInfo != lastColorInfo)
                            {
                                lastColorInfo = colorInfo;
                                logger.Info("Colores del menú (" + settings.MenuColors + "): " + colorInfo +
                                            (accent != null ? " -> #" + accent.Value.R.ToString("X2") + accent.Value.G.ToString("X2") + accent.Value.B.ToString("X2") : ""));
                            }
                            string fontInfo;
                            FontFamily themeFont = Palette.ChosenFont(settings.MenuFont, out fontInfo);
                            if (themeFont == null)
                            {
                                string themeInfo;
                                themeFont = Palette.ThemeFont(out themeInfo);
                                fontInfo = fontInfo != null ? fontInfo + " | " + themeInfo : themeInfo;
                            }
                            if (fontInfo != lastFontInfo)
                            {
                                lastFontInfo = fontInfo;
                                logger.Info("Tipografía del menú: " + fontInfo);
                            }
                            Stopwatch tm = menuTimer;
                            if (tm != null)
                            {
                                logger.Info("Tiempo: datos listos, creando ventana del menú a los " + tm.ElapsedMilliseconds + " ms");
                            }
                            MenuWindow.NextRecents = pendingRecents;
                            MenuWindow.NextDownload = pendingDownload;
                            MenuWindow.NextDownloadsKey = pendingDownloadsKey;
                            MenuWindow.NextConfirm = pendingConfirm;
                            MenuWindow created = new MenuWindow(title, text, items, defaultIndex, cancelIndex, cover, backdrop,
                                                                session, total, ResolveButtonStyle(), settings.UseGuideButton, accent, themeFont);
                            created.OnChosen = chosenIndex =>
                            {
                                lastClosedOn = created.ClosedOnIndex;
                                handler(chosenIndex);
                            };
                            created.OpenExternalVideo = OpenExternalVideo;
                            created.OpenMusicInline = OpenMusicInline;
                            created.CloseMusicInline = CloseMusicInline;
                            created.MusicVolumeChange = delta => ChangeMusicVolume(created, delta);
                            created.NoFocus = noFocus;
                            created.UserLeft = () =>
                            {
                                try { if (curtain != null) { curtain.Topmost = false; } } catch { }
                            };
                            created.UserBack = () =>
                            {
                                try { if (curtain != null) { curtain.Topmost = true; } } catch { }
                            };
                            created.IsGameProcess = pid =>
                            {
                                lock (gate)
                                {
                                    return pausedPids.Contains(pid);
                                }
                            };
                            created.SwitcherShown = OnTaskSwitcherShown;
                            created.LeftToGame = () =>
                            {
                                if (switching || leavingToGame)
                                {
                                    return;
                                }
                                leavingToGame = true;
                                logger.Info("El usuario pasó a la ventana del juego con el menú abierto: se reanuda el juego.");
                                Task.Run(() =>
                                {
                                    try
                                    {
                                        CoverIfBrowsing();
                                        CloseMenuWindow(true);
                                        ReturnToGame();
                                    }
                                    catch (Exception ex)
                                    {
                                        logger.Warn(ex, "No se pudo volver al juego desde Alt+Tab");
                                    }
                                    finally
                                    {
                                        leavingToGame = false;
                                    }
                                });
                            };
                            created.PipFallbackLoader = () => LoadPipFallback(backdrop);
                            if (settings.ShowLivePreview && gameHwnd != IntPtr.Zero && NativeMethods.IsWindow(gameHwnd))
                            {
                                created.PipSource = gameHwnd;
                                created.PipLive = notPaused;
                            }
                            created.ClipAudio = on =>
                            {
                                // Los clips suenan por Playnite: mientras se reproducen se le quita el silencio del menú.
                                if (on)
                                {
                                    clipWasMuted = clipWasMuted || playniteMuted;
                                    MutePlaynite(false);
                                    int n = 0;
                                    try
                                    {
                                        n = AudioMuter.SetMute(new List<int> { Process.GetCurrentProcess().Id }, false, true);
                                    }
                                    catch
                                    {
                                    }
                                    logger.Info("Audio del clip: sesiones de Playnite con sonido activado = " + n);
                                }
                                else if (clipWasMuted)
                                {
                                    clipWasMuted = false;
                                    MutePlaynite(true);
                                }
                            };
                            if (settings.ShowBattery)
                            {
                                created.BatteryProvider = () =>
                                {
                                    ControllerBattery.Preload(PlayniteApi.Paths.ApplicationPath);
                                    return ControllerBattery.Read();
                                };
                            }
                            if (achList != null)
                            {
                                created.SetAchievements(title, achSummary, achFraction, achList, cover, backdrop);
                            }
                            else if (galList != null)
                            {
                                created.SetGallery(title, galSummary, galList, backdrop);
                            }
                            activeMenu = created;
                            w = created;
                            if (settings.ShowMusic)
                            {
                                ChangeMusicVolume(created, 0f); // lee el volumen actual del reproductor para mostrarlo en la tarjeta
                            }
                            Task.Run(() => UiFeedback.Pulse(90, 0.35));
                            PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    created.ShowDialog();
                                }
                                catch (Exception ex)
                                {
                                    logger.Warn(ex, "Error en la ventana del menú");
                                    handler(-1);
                                }
                            }));
                        }
                        else
                        {
                            w.OnChosen = handler;
                            w.Recents = pendingRecents;
                            w.DownloadText = pendingDownload;
                            w.DownloadsKey = pendingDownloadsKey;
                            w.ConfirmCard = pendingConfirm;
                            if (achList != null)
                            {
                                w.SetAchievements(title, achSummary, achFraction, achList, cover, backdrop);
                            }
                            else if (galList != null)
                            {
                                w.SetGallery(title, galSummary, galList, backdrop);
                            }
                            else
                            {
                                w.SetPage(title, text, items, defaultIndex, cancelIndex, cover, backdrop, session, total);
                            }
                        }
                    });

                    evt.Wait();
                }
                return result;
            }
            finally
            {
                if (w != null)
                {
                    w.OnChosen = null;
                }
                lock (gate)
                {
                    dialogOpen = false;
                }
            }
        }

        // Cierra la ventana del menú (si está abierta). El telón sigue tapando Playnite.
        private void CloseMenuWindow()
        {
            CloseMenuWindow(false);
        }

        private void CloseMenuWindow(bool animate)
        {
            try
            {
                if (activeMenu == null)
                {
                    return;
                }
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    MenuWindow w = activeMenu;
                    activeMenu = null;
                    coverCache = null;
                    coverFor = null;
                    backdropCache = null;
                    backdropFor = null;
                    achCache = null;
                    achFor = null;
                    capCache = null;
                    capFor = null;
                    if (w != null)
                    {
                        if (animate)
                        {
                            w.CloseAnimated();
                        }
                        else
                        {
                            w.Close();
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo cerrar la ventana del menú");
            }
        }

        private ImageSource GetCover(Game g)
        {
            string id = g.Id.ToString();
            if (coverCache != null && coverFor == id)
            {
                return coverCache;
            }
            ImageSource c = LoadCover(g);
            coverCache = c;
            coverFor = c != null ? id : null;
            return c;
        }

        private ImageSource LoadCover(Game g)
        {
            string[] candidates = { g.CoverImage, g.Icon, g.BackgroundImage };
            foreach (string c in candidates)
            {
                ImageSource img = LoadImage(c, 0, 720);
                if (img != null)
                {
                    return img;
                }
            }
            return null;
        }

        // Fondo del menú: la imagen de fondo del juego; si no tiene, la portada
        // decodificada en miniatura (al ampliarla queda difuminada y es muy barata).
        private ImageSource GetBackdrop(Game g)
        {
            string id = g.Id.ToString();
            if (backdropCache != null && backdropFor == id)
            {
                return backdropCache;
            }
            ImageSource b = LoadImage(g.BackgroundImage, 1280, 0);
            if (b == null)
            {
                string[] alt = { g.CoverImage, g.Icon };
                foreach (string c in alt)
                {
                    b = LoadImage(c, 0, 54);
                    if (b != null)
                    {
                        break;
                    }
                }
            }
            backdropCache = b;
            backdropFor = b != null ? id : null;
            return b;
        }

        private ImageSource LoadImage(string dbPath, int pixelWidth, int pixelHeight)
        {
            if (string.IsNullOrEmpty(dbPath))
            {
                return null;
            }
            try
            {
                string path = PlayniteApi.Database.GetFullFilePath(dbPath);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return null;
                }
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                if (pixelWidth > 0)
                {
                    bi.DecodePixelWidth = pixelWidth;
                }
                if (pixelHeight > 0)
                {
                    bi.DecodePixelHeight = pixelHeight;
                }
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo cargar la imagen del juego");
                return null;
            }
        }

        // Plugin «HowLongToBeat» (Id e08cd51f…): un JSON por juego con los tiempos en segundos. Solo se lee; si no está o no trae
        // tiempos de historia, devuelve -1 y no se pinta la barra.
        private sealed class HltbData
        {
            public double MainStoryAverage { get; set; }
            public double MainStoryMedian { get; set; }
            public double MainStoryClassic { get; set; }
        }

        private sealed class HltbItem
        {
            public HltbData GameHltbData { get; set; }
        }

        private sealed class HltbFile
        {
            public List<HltbItem> Items { get; set; }
        }

        private double StoryProgress(Game g)
        {
            try
            {
                string file = Path.Combine(PlayniteApi.Paths.ExtensionsDataPath, "e08cd51f-9c9a-4ee3-a094-fde03b55492f", "HowLongToBeat", g.Id + ".json");
                if (!File.Exists(file))
                {
                    return -1;
                }
                HltbFile f = Serialization.FromJson<HltbFile>(File.ReadAllText(file));
                HltbData d = f != null && f.Items != null && f.Items.Count > 0 ? f.Items[0].GameHltbData : null;
                if (d == null)
                {
                    return -1;
                }
                double target = d.MainStoryAverage > 0 ? d.MainStoryAverage : (d.MainStoryMedian > 0 ? d.MainStoryMedian : d.MainStoryClassic);
                if (target < 1800) // menos de media hora: dato dudoso
                {
                    return -1;
                }
                return Math.Min(1.0, g.Playtime / target);
            }
            catch (Exception ex)
            {
                logger.Info("HowLongToBeat: no se pudo leer los tiempos: " + ex.Message);
                return -1;
            }
        }

        private static string FormatPlaytime(ulong seconds)
        {
            ulong h = seconds / 3600;
            ulong m = (seconds % 3600) / 60;
            if (h > 0)
            {
                return Loc.T("{0} h {1} min", h, m);
            }
            return seconds == 0 ? Loc.T("sin registrar") : Loc.T("{0} min", m);
        }

        private MessageBoxOption ShowOptions(string text, string caption, List<MessageBoxOption> options)
        {
            lock (gate)
            {
                dialogOpen = true;
            }
            try
            {
                MessageBoxOption result = null;
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    result = PlayniteApi.Dialogs.ShowMessage(text, caption, MessageBoxImage.None, options);
                });
                return result;
            }
            finally
            {
                lock (gate)
                {
                    dialogOpen = false;
                }
            }
        }

        private static int Pick(MessageBoxOption result, List<MessageBoxOption> options)
        {
            if (result == null)
            {
                return -1;
            }
            int i = options.IndexOf(result);
            if (i >= 0)
            {
                return i;
            }
            for (int k = 0; k < options.Count; k++)
            {
                if (options[k].Title == result.Title)
                {
                    return k;
                }
            }
            return -1;
        }

        private string GameName()
        {
            Game g;
            lock (gate)
            {
                g = currentGame;
            }
            return g != null ? g.Name : Loc.T("Juego");
        }

        private string SessionText()
        {
            TimeSpan t = DateTime.UtcNow - gameStartUtc;
            if (t.TotalHours >= 1)
            {
                return Loc.T("{0} h {1} min", (int)t.TotalHours, t.Minutes);
            }
            return Loc.T("{0} min", Math.Max(0, (int)t.TotalMinutes));
        }

        // ------------------------------------------------------------------
        // Acciones de energía
        // ------------------------------------------------------------------

        private void DoSleep()
        {
            logger.Info("Suspender equipo.");
            Thread.Sleep(500);
            bool ok = NativeMethods.SetSuspendState(false, false, false);
            logger.Info("Equipo reanudado tras la suspensión: " + ok);
        }

        private void RunPowerCommand(string command, bool hasGame, string message)
        {
            logger.Info("Acción de energía: " + command + (hasGame ? " (se cierra antes el juego)" : ""));
            // Pantalla negra estable con el mensaje: tapa el cierre del juego y el salto a Playnite hasta que el equipo se apaga.
            SwitchSplash splash = null;
            try
            {
                ImageSource none = null;
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    FontFamily font = null;
                    try
                    {
                        string fi;
                        font = Palette.ThemeFont(out fi);
                    }
                    catch
                    {
                    }
                    splash = new SwitchSplash(null, none, font, message);
                    splash.Show();
                });
                Thread.Sleep(150);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar la pantalla de apagado");
            }
            CloseMenuWindow(false);
            try
            {
                if (hasGame)
                {
                    // Un juego pausado impediría que Windows cierre la sesión.
                    EndGameCore();
                }
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + command)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo ejecutar la acción de energía");
                CloseSplashLater(splash, 0);
                return;
            }
            // Si el equipo no se apaga (p. ej. un script propio que falla), la pantalla se retira a los 30 s para no dejar bloqueado el equipo.
            CloseSplashLater(splash, 30000);
        }

        private void CloseSplashLater(SwitchSplash splash, int delayMs)
        {
            if (splash == null)
            {
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    Thread.Sleep(delayMs);
                    PlayniteApi.MainView.UIDispatcher.Invoke(() => splash.FadeAndClose());
                }
                catch
                {
                }
            });
        }

        // ------------------------------------------------------------------
        // Salir al menú: Playnite al frente, luego silenciar y pausar el juego.
        // El orden importa: si el juego se pausara antes, no podría liberar
        // la pantalla completa exclusiva y Playnite no se vería.
        // ------------------------------------------------------------------

        private Stopwatch menuTimer;
        private string lastMusicPlayer;

        private bool EnterMenu()
        {
            Game game;
            lock (gate)
            {
                game = currentGame;
            }
            if (game == null)
            {
                Notify(Loc.T("No hay ningún juego en marcha."));
                return false;
            }

            // Antes de traer Playnite al frente: la ventana en primer plano es, casi seguro, la del juego.
            foregroundPid = CaptureForegroundPid();
            CapturePlaynitePrior();

            List<int> pids = FindGamePids();
            if (pids.Count == 0)
            {
                // Si lo que hay delante es Playnite (menú principal, el juego aún arrancando o ya cerrado) no hay nada que hacer:
                // el plugin solo actúa dentro de un juego. Solo se avisa si hay otra aplicación delante.
                bool inPlaynite = foregroundPid == 0 || foregroundPid == Process.GetCurrentProcess().Id;
                logger.Info("Salir al menú: no se encuentran procesos del juego" + (inPlaynite ? " (Playnite está delante; se ignora)" : ""));
                foregroundPid = 0;
                if (!inPlaynite)
                {
                    Notify(Loc.T("No encuentro los procesos del juego. No se ha pausado nada."));
                }
                return false;
            }

            gameHwnd = FindMainWindow(pids);
            logger.Info("Salir al menú. Juego: " + game.Name + ". PIDs: " + string.Join(",", pids) +
                        ". Ventana: " + NativeMethods.Describe(gameHwnd));

            WaitKeysReleased(2000);

            // Juego elevado (administrador) con un Playnite normal: Windows no deja traer Playnite al frente,
            // pausar ni cerrar el juego. Se resuelve según el ajuste, sin intentos que solo causarían parpadeos.
            notPaused = false;
            noFocus = false;
            notPausedExe = null;
            notPausedReason = null;
            elevatedWhy = null;
            uint mainPidE = 0;
            if (gameHwnd != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(gameHwnd, out mainPidE);
            }
            if (mainPidE == 0)
            {
                mainPidE = (uint)pids[0];
            }
            if (NativeMethods.IsElevated((int)mainPidE) == 1 && NativeMethods.IsElevated(Process.GetCurrentProcess().Id) == 0)
            {
                return EnterElevatedGame(pids, (int)mainPidE);
            }

            // Playnite NO se pone "siempre encima": así el telón y el menú quedan siempre por encima
            // de él (si Playnite fuera "siempre encima", al activarse taparía el telón y parpadearía).
            Stopwatch swOpen = Stopwatch.StartNew();
            // Último fotograma: se copia lo que se ve del juego AHORA, antes de que aparezca ninguna ventana del plugin (telón,
            // menú). El hueco del menú muestra esa copia mientras el juego siga pausado: la miniatura en directo de Windows a
            // veces sale negra al volver de Descargas o de Playnite y el menú pasaba a «Última captura».
            MenuWindow.GoodFrame = null;
            MenuWindow.GoodFrameFor = IntPtr.Zero;
            if (settings.ShowLivePreview && gameHwnd != IntPtr.Zero && NativeMethods.IsForeground(gameHwnd))
            {
                ImageSource frame = MenuWindow.GrabScreenFrame();
                logger.Info("Último fotograma: " + (frame != null ? "copiado de la pantalla" : "la pantalla se ve negra; se usa la miniatura de Windows") +
                            " (" + swOpen.ElapsedMilliseconds + " ms)");
                if (frame != null)
                {
                    MenuWindow.GoodFrame = frame;
                    MenuWindow.GoodFrameFor = gameHwnd;
                }
            }
            ShowCurtain(gameHwnd);
            long tCurtain = swOpen.ElapsedMilliseconds;
            MutePlaynite(true);
            playniteHwnd = GetPlayniteWindow();
            NativeMethods.SetTopmost(playniteHwnd, false);
            long tPre = swOpen.ElapsedMilliseconds;
            bool front = NativeMethods.BringToFront(playniteHwnd, false);
            if (!front)
            {
                // Algunos juegos (Unity, pantalla completa) tardan en soltar el foco y Playnite aparece solo 1-2 s después, cuando el
                // menú ya se había dado por fallido y hacía falta pulsar otra vez. Se espera un poco más y se reintenta una vez.
                Stopwatch swWait = Stopwatch.StartNew();
                bool retried = false;
                while (swWait.ElapsedMilliseconds < 2500)
                {
                    Thread.Sleep(100);
                    if (NativeMethods.IsForeground(playniteHwnd))
                    {
                        front = true;
                        break;
                    }
                    if (!retried && swWait.ElapsedMilliseconds >= 700)
                    {
                        retried = true;
                        front = NativeMethods.BringToFront(playniteHwnd, false);
                        if (front)
                        {
                            break;
                        }
                    }
                }
                logger.Info("Playnite tardó en pasar al frente: " + (front ? "lo consiguió" : "no lo consiguió") + " tras " + swWait.ElapsedMilliseconds + " ms de espera extra.");
            }
            logger.Info("Tiempo: telón " + tCurtain + " ms, preparar " + (tPre - tCurtain) + " ms, traer Playnite " + (swOpen.ElapsedMilliseconds - tPre) + " ms");
            playniteMinimizedByGuard = false;
            RaiseCurtain();
            logger.Info("Playnite al frente: " + front + " (" + NativeMethods.Describe(playniteHwnd) + ")");
            if (!front)
            {
                try
                {
                    uint pnPid;
                    NativeMethods.GetWindowThreadProcessId(playniteHwnd, out pnPid);
                    string ge = "";
                    foreach (int gp in pids)
                    {
                        ge += " " + gp + "=" + NativeMethods.IsElevated(gp);
                    }
                    logger.Warn("Fallo de foco. Elevación (1 sí, 0 no, -1 desconocido/protegido): Playnite=" +
                                NativeMethods.IsElevated((int)pnPid) + ", juego:" + ge +
                                ". Primer plano ahora: " + NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
                    // Diagnóstico y recuperación: ¿el juego sigue congelado (hilos suspendidos o ventana sin responder)?
                    IntPtr fgw = NativeMethods.GetForegroundWindow();
                    logger.Warn("Ventana en primer plano sin responder: " + NativeMethods.IsHung(fgw));
                    foreach (int gp in pids)
                    {
                        int sus = SuspendedThreads(gp);
                        logger.Warn("Juego PID " + gp + ": hilos suspendidos=" + sus);
                        if (sus > 0)
                        {
                            for (int k = 0; k < 4; k++) { NativeMethods.ResumeProcess(gp); }
                            logger.Warn("Juego PID " + gp + ": reanudado a la fuerza; hilos suspendidos ahora=" + SuspendedThreads(gp));
                        }
                    }
                }
                catch
                {
                }
                HideCurtain();
                MutePlaynite(false);
                Notify(Loc.T("No se pudo traer Playnite al frente. El juego NO se ha pausado."));
                return false;
            }

            // Activar de verdad la ventana de Playnite para que reciba teclado y mando.
            ActivatePlayniteWindow();
            RaiseCurtain();
            // Se espera solo lo que haga falta: en cuanto Playnite tiene el foco (suele ser inmediato) se sigue.
            for (int spin = 0; spin < 60 && !NativeMethods.IsForeground(playniteHwnd); spin++)
            {
                Thread.Sleep(10);
            }
            IntPtr fg = NativeMethods.GetForegroundWindow();
            logger.Info("Primer plano tras activar Playnite: " + NativeMethods.Describe(fg) +
                        (fg == playniteHwnd ? " (es la ventana principal de Playnite)" : " (NO es la ventana principal de Playnite)"));

            if (settings.MuteGame)
            {
                mutedPids = new List<int>(pids);
                AudioMuter.SetMute(pids, true);
            }

            try
            {
                File.WriteAllText(RecoveryFile, string.Join(",", pids));
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo escribir el archivo de recuperación");
            }

            uint mainPid = 0;
            if (gameHwnd != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(gameHwnd, out mainPid);
            }

            List<int> done = new List<int>();
            bool allOk = true;
            string noPause = NoPauseReason(game, pids);
            notPausedReason = noPause;
            if (noPause != null)
            {
                logger.Info("No se pausa el juego (" + noPause + "). El menú se abre con el juego en marcha.");
                notPaused = true;
            }
            try
            {
                foreach (int pid in noPause != null ? new List<int>() : pids)
                {
                    string reason;
                    if (PauseTracker.Suspend(pid, out reason))
                    {
                        done.Add(pid);
                    }
                    else
                    {
                        logger.Warn("No se pudo pausar el PID " + pid + " [" +
                                    (NativeMethods.GetProcessPath(pid) ?? "ruta desconocida") + "]: " + reason +
                                    (pid == (int)mainPid ? " (ES EL PROCESO DE LA VENTANA DEL JUEGO)" : ""));
                        if (mainPid == 0 || pid == (int)mainPid)
                        {
                            allOk = false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Error inesperado al pausar; se deshace.");
                allOk = false;
            }

            if (!allOk && settings.ElevatedMode == 0)
            {
                // El juego no se puede pausar (p. ej. se ejecuta como administrador): se abre el menú igualmente,
                // con el juego en marcha detrás y silenciado, y se avisa en el propio menú.
                notPaused = true;
                notPausedExe = mainPid != 0 ? NativeMethods.GetProcessPath((int)mainPid) : null;
                lock (gate)
                {
                    pausedPids = done;
                    menuOpen = true;
                }
                logger.Warn("El juego no se puede pausar; se abre el menú sin pausar. Marca de administrador en HKCU: " +
                            AdminFlag.HasInUser(notPausedExe) + ", en HKLM: " + AdminFlag.HasInMachine(notPausedExe));
                return true;
            }

            if (!allOk)
            {
                foregroundPid = 0;
                Resume(done);
                if (settings.MuteGame)
                {
                    AudioMuter.SetMute(pids, false);
                }
                DeleteRecovery();

                // Dejarlo todo como estaba: quitar "siempre encima" a Playnite y devolver el juego al frente.
                if (playniteHwnd != IntPtr.Zero)
                {
                    NativeMethods.SetTopmost(playniteHwnd, false);
                    NativeMethods.SendToBottom(playniteHwnd);
                }
                IntPtr back = gameHwnd;
                if (back == IntPtr.Zero || !NativeMethods.IsWindow(back))
                {
                    back = FindMainWindow(pids);
                }
                bool restored = NativeMethods.BringToFront(back, false);
                HideCurtain();
                MutePlaynite(false, 1500);
                logger.Warn("No se pudo pausar el juego. Se devuelve al juego: " + restored);
                ShowNotice(Loc.T("Este juego no se puede pausar. Ejecuta Playnite como administrador o cambia la opción en los ajustes de Console Overlay."));
                return false;
            }

            lock (gate)
            {
                pausedPids = done;
                menuOpen = true;
            }
            logger.Info("Juego pausado y silenciado.");
            return true;
        }

        private static readonly string[] AntiCheatMarkers =
        {
            "easyanticheat", "battleye", "beservice", "beclient", "gameguard", "npggnt", "anticheatexpert",
            "ace-base", "ace-service", "xigncode", "punkbuster", "pbsvc", "faceitclient", "eaanticheat", "vanguard"
        };
        private static readonly string[] AntiCheatProcesses =
        {
            "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64", "vgc", "vgtray", "GameGuard", "AntiCheatExpert", "ACE-Service"
        };

        // Motivo por el que NO se debe pausar este juego (null = se puede pausar). Pausar un juego online o con anticheat
        // puede desconectar de la partida o activar sanciones.
        // Motivo por el que NO se debe abrir el menú en este juego (null = se abre). Los emuladores con su propio menú
        // (RetroArch, PCSX2, DuckStation...) usan el botón Guía por su cuenta.
        private string SkipOverlayReason(Game g)
        {
            try
            {
                if (g == null)
                {
                    return null;
                }
                if (g.Tags != null && g.Tags.Any(t => t != null && t.Name != null &&
                    (t.Name.Equals("Sin overlay", StringComparison.OrdinalIgnoreCase) ||
                     t.Name.Equals("NoOverlay", StringComparison.OrdinalIgnoreCase))))
                {
                    return "etiqueta «Sin overlay»";
                }
                if (settings.SkipEmulatedGames && g.GameActions != null &&
                    g.GameActions.Any(a => a != null && a.IsPlayAction && a.Type == GameActionType.Emulator))
                {
                    return "juego de emulador";
                }
            }
            catch
            {
            }
            return null;
        }

        private string NoPauseReason(Game g, List<int> pids)
        {
            try
            {
                if (!settings.PauseGame)
                {
                    return "pausa desactivada en ajustes";
                }
                if (g.Tags != null && g.Tags.Any(t => t != null && t.Name != null &&
                    (t.Name.Equals("No pausar", StringComparison.OrdinalIgnoreCase) ||
                     t.Name.Equals("NoPause", StringComparison.OrdinalIgnoreCase))))
                {
                    return "etiqueta «No pausar»";
                }
                if (!settings.NoPauseAntiCheat)
                {
                    return null;
                }
                foreach (string pn in AntiCheatProcesses)
                {
                    if (Process.GetProcessesByName(pn).Length > 0)
                    {
                        return "anticheat activo";
                    }
                }
                string key = g.Id.ToString();
                string cached;
                if (antiCheatCache.TryGetValue(key, out cached))
                {
                    return cached;
                }
                string reason = null;
                if (!string.IsNullOrWhiteSpace(g.InstallDirectory))
                {
                    string dir = PlayniteApi.ExpandGameVariables(g, g.InstallDirectory);
                    if (Directory.Exists(dir) && FindAntiCheatFile(dir, 0))
                    {
                        reason = "anticheat";
                    }
                }
                antiCheatCache[key] = reason;
                return reason;
            }
            catch
            {
                return null;
            }
        }

        private static bool FindAntiCheatFile(string dir, int depth)
        {
            try
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    string n = Path.GetFileName(entry).ToLowerInvariant();
                    foreach (string m in AntiCheatMarkers)
                    {
                        if (n.Contains(m))
                        {
                            return true;
                        }
                    }
                    if (depth < 2 && Directory.Exists(entry) && FindAntiCheatFile(entry, depth + 1))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        // Juego que se ejecuta como administrador y Playnite normal.
        private bool EnterElevatedGame(List<int> pids, int mainPid)
        {
            string exe = NativeMethods.GetProcessPath(mainPid);
            logger.Warn("Juego elevado (administrador): " + (exe ?? "ruta desconocida") + ". Marca RUNASADMIN en HKCU: " +
                        AdminFlag.HasInUser(exe) + ", en HKLM: " + AdminFlag.HasInMachine(exe) +
                        ". Modo: " + (settings.ElevatedMode == 0 ? "abrir sin pausar" : "solo avisar"));
            if (settings.ElevatedMode != 0)
            {
                foregroundPid = 0;
                ShowNotice(Loc.T("Juego como administrador: no se puede pausar. Ejecuta Playnite también como administrador."));
                return false;
            }
            notPaused = true;
            noFocus = true;
            notPausedExe = exe;
            notPausedReason = "juego como administrador";
            elevatedWhy = ExplainElevation(pids, exe);
            if (elevatedFlagExe != null)
            {
                notPausedExe = elevatedFlagExe;   // la marca que se puede quitar está en este ejecutable
            }
            if (settings.MuteGame)
            {
                mutedPids = new List<int>(pids);
                AudioMuter.SetMute(pids, true);
            }
            lock (gate)
            {
                pausedPids = new List<int>();
                menuOpen = true;
            }
            return true;
        }

        // Averigua (y deja en el log) por qué el juego se ejecuta como administrador: marca de compatibilidad
        // en alguno de sus ejecutables o un proceso padre (Steam, un lanzador...) que ya era administrador.
        private string ExplainElevation(List<int> pids, string mainExe)
        {
            string why = null;
            elevatedFlagExe = null;
            try
            {
                StringBuilder sb = new StringBuilder("Procesos del juego:");
                foreach (int pid in pids)
                {
                    string path = NativeMethods.GetProcessPath(pid);
                    int el = NativeMethods.IsElevated(pid);
                    int ppid = 0;
                    try
                    {
                        using (ManagementObjectSearcher q = new ManagementObjectSearcher(
                            "SELECT ParentProcessId FROM Win32_Process WHERE ProcessId=" + pid))
                        {
                            foreach (ManagementObject o in q.Get())
                            {
                                ppid = Convert.ToInt32(o["ParentProcessId"]);
                            }
                        }
                    }
                    catch
                    {
                    }
                    string ppath = ppid > 0 ? NativeMethods.GetProcessPath(ppid) : null;
                    int pel = ppid > 0 ? NativeMethods.IsElevated(ppid) : -1;
                    sb.Append(" [").Append(pid).Append(" ").Append(path ?? "?").Append(" elevado=").Append(el)
                      .Append(" | padre ").Append(ppid).Append(" ").Append(ppath ?? "?").Append(" elevado=").Append(pel).Append("]");

                    if (el == 1 && path != null && elevatedFlagExe == null && AdminFlag.HasInUser(path))
                    {
                        elevatedFlagExe = path;
                    }
                    if (why == null && el == 1)
                    {
                        if (path != null && (AdminFlag.HasInUser(path) || AdminFlag.HasInMachine(path)))
                        {
                            why = "el juego tiene activado «ejecutar como administrador» en Windows";
                        }
                        else if (ppid > 0 && pel == 1 && ppath != null &&
                                 !string.Equals(Path.GetFileNameWithoutExtension(ppath), "services", StringComparison.OrdinalIgnoreCase))
                        {
                            why = "lo abre «" + Path.GetFileName(ppath) + "», que se ejecuta como administrador";
                        }
                    }
                }
                logger.Info(sb.ToString());
                if (elevatedFlagExe != null)
                {
                    why = "el juego tiene activado «ejecutar como administrador» en Windows";
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo analizar por qué el juego es administrador");
            }
            if (why == null)
            {
                why = "el propio juego pide permisos de administrador al abrirse";
            }
            logger.Info("Juego como administrador: " + why);
            return why;
        }

        // Aviso breve en pantalla (ventana encima del juego, sin quitarle el foco).
        private void ShowNotice(string text)
        {
            logger.Info("Aviso: " + text);
            try
            {
                PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        TextBlock tb = new TextBlock
                        {
                            Text = text,
                            Foreground = Brushes.White,
                            FontSize = 26,
                            TextWrapping = TextWrapping.Wrap,
                            MaxWidth = 1100,
                            Margin = new Thickness(36, 24, 36, 24)
                        };
                        Window w = new Window
                        {
                            WindowStyle = WindowStyle.None,
                            ResizeMode = ResizeMode.NoResize,
                            ShowInTaskbar = false,
                            Topmost = true,
                            ShowActivated = false,
                            Focusable = false,
                            AllowsTransparency = false,
                            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x24)),
                            SizeToContent = SizeToContent.WidthAndHeight,
                            WindowStartupLocation = WindowStartupLocation.Manual,
                            Content = tb
                        };
                        w.Left = (SystemParameters.PrimaryScreenWidth - 1180) / 2;
                        w.Top = SystemParameters.PrimaryScreenHeight - 260;
                        w.Show();
                        DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                        t.Tick += (s, e) =>
                        {
                            t.Stop();
                            try
                            {
                                w.Close();
                            }
                            catch
                            {
                            }
                        };
                        t.Start();
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "No se pudo mostrar el aviso");
                    }
                }));
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------------
        // Volver al juego: reanudar primero, esperar a que se suelten las
        // teclas del atajo y entonces traer la ventana del juego al frente.
        // ------------------------------------------------------------------

        // El usuario está viendo Playnite con el juego pausado (opción "Ir a Playnite").
        private volatile bool browsing;

        // Al volver al juego desde ahí, Playnite sigue visible hasta que el juego pasa al frente: se tapa con el telón
        // antes de cerrar el menú para que no se vea su pantalla ni un instante.
        private void CoverIfBrowsing()
        {
            if (browsing && !noFocus)
            {
                ShowCurtain(gameHwnd);
                // Playnite estaba "siempre encima": al cerrarse el menú Windows lo activaría y lo subiría sobre el telón (un fotograma
                // de su pantalla). Sin "siempre encima" queda por debajo del telón aunque se active.
                if (playniteHwnd != IntPtr.Zero)
                {
                    NativeMethods.SetTopmost(playniteHwnd, false);
                }
            }
        }

        private void ReturnToGame()
        {
            List<int> pids;
            lock (gate)
            {
                pids = new List<int>(pausedPids);
            }

            logger.Info("Volver al juego. PIDs: " + string.Join(",", pids));
            MenuWindow.GoodFrame = null; // el juego sigue: la copia de su último fotograma ya no vale
            MenuWindow.GoodFrameFor = IntPtr.Zero;
            Stopwatch swBack = Stopwatch.StartNew();
            // Se espera a que se suelten los botones del mando (p. ej. la B con la que se cierra el menú) ANTES de reanudar el juego;
            // si no, el juego despierta con el botón aún pulsado y lo lee como una pulsación suya.
            WaitPadReleased(1500);
            Resume(pids);
            Thread.Sleep(50);

            WaitKeysReleased(3000);
            Thread.Sleep(60);

            IntPtr target = gameHwnd;
            if (target == IntPtr.Zero || !NativeMethods.IsWindow(target))
            {
                target = FindMainWindow(pids);
                logger.Info("Ventana del juego buscada de nuevo: " + NativeMethods.Describe(target));
            }

            // Playnite estaba "siempre encima": hay que quitárselo ANTES de traer el juego
            // y mandarlo al fondo. Si no, sigue tapando al juego aunque este tenga el foco.
            // Telón (solo al volver desde Playnite): se queda SIEMPRE ENCIMA de todo, incluido el juego, hasta que el juego
            // esté pintado. Antes de traer el juego se minimiza Playnite (sin activarlo) detrás del telón, así que aunque el
            // juego tarde en repintar nunca puede asomar la pantalla de Playnite. Después el telón se desvanece.
            bool covered = curtainHwnd != IntPtr.Zero && !noFocus;
            if (covered)
            {
                RaiseCurtain();
            }
            if (playniteHwnd != IntPtr.Zero)
            {
                NativeMethods.SetTopmost(playniteHwnd, false);
                NativeMethods.SendToBottom(playniteHwnd);
                if (covered)
                {
                    NativeMethods.MinimizeNoActivate(playniteHwnd);
                }
            }

            bool ok = noFocus || NativeMethods.BringToFront(target, false);
            logger.Info("Juego al frente: " + ok + " (objetivo " + NativeMethods.Describe(target) + ", telón " + covered + ")");
            if (!ok && playniteHwnd != IntPtr.Zero)
            {
                NativeMethods.Minimize(playniteHwnd);
                Thread.Sleep(300);
                ok = NativeMethods.BringToFront(target, false);
                logger.Info("Segundo intento tras minimizar Playnite: " + ok);
            }
            if (!ok && !noFocus && NativeMethods.IsHung(target))
            {
                // El juego muestra «No responde» (suele pasar justo al reanudarlo): se reintenta unos segundos antes de rendirse.
                logger.Info("La ventana del juego no responde; se reintenta hasta 8 s.");
                Stopwatch swHung = Stopwatch.StartNew();
                while (!ok && swHung.ElapsedMilliseconds < 8000 && NativeMethods.IsWindow(target))
                {
                    Thread.Sleep(400);
                    ok = NativeMethods.BringToFront(target, false);
                }
                logger.Info("Reintento por «No responde»: " + ok + " (" + swHung.ElapsedMilliseconds + " ms)");
            }
            Diag.Log("Volver al juego (hasta tenerlo delante)", swBack.ElapsedMilliseconds);
            logger.Info("Primer plano ahora: " + NativeMethods.Describe(NativeMethods.GetForegroundWindow()));
            if (covered && !ok)
            {
                // No se pudo traer el juego: se devuelve Playnite a la vista para no dejar al usuario en un escritorio vacío.
                NativeMethods.BringToFront(playniteHwnd, false);
                HideCurtain();
            }
            else if (covered)
            {
                // El juego pasa al frente por debajo del telón; se espera a que salga de segundo plano y se quita el telón.
                // Si el telón lleva la imagen del juego el corte no se nota y basta un instante; si es oscuro, se espera algo más.
                int waited = 0;
                while (waited < 1500 && (NativeMethods.IsMinimized(target) || !NativeMethods.IsForeground(target)))
                {
                    Thread.Sleep(40);
                    waited += 40;
                }
                int hold = curtainThumb != IntPtr.Zero ? 150 : 450;
                Thread.Sleep(hold);
                logger.Info("Telón: juego al frente tras " + waited + " ms, imagen del juego " + (curtainThumb != IntPtr.Zero) +
                            ", espera " + hold + " ms, Playnite minimizado " + NativeMethods.IsMinimized(playniteHwnd));
                HideCurtain();
            }
            else
            {
                HideCurtain();
            }
            browsing = false;
            MutePlaynite(false, 1500);
            if (!ok)
            {
                // Si la ventana del juego ya no existe y su proceso está terminando (p. ej. se pidió cerrarlo estando pausado y el
                // cierre se aplicó al reanudar), no hay nada que traer al frente: no se avisa.
                bool closing = false;
                if (target == IntPtr.Zero || !NativeMethods.IsWindow(target))
                {
                    for (int wi = 0; wi < 15 && !closing; wi++)
                    {
                        closing = pids.Count == 0 || pids.All(pp => !IsAlive(pp));
                        if (!closing)
                        {
                            Thread.Sleep(100);
                        }
                    }
                }
                if (closing)
                {
                    logger.Info("El juego se está cerrando: no se avisa de que no se pudo traer al frente.");
                }
                else
                {
                    Notify(Loc.T("El juego está reanudado, pero no se pudo traer al frente. Prueba con Alt+Tab."));
                }
            }

            Thread.Sleep(220);
            logger.Info("Tiempo: volver al juego en " + swBack.ElapsedMilliseconds + " ms");
            if (settings.MuteGame)
            {
                List<int> unmute = pids.Union(mutedPids).ToList();
                AudioMuter.SetMute(unmute, false);
                // Si la salida de audio se desconectó mientras el juego estaba en pausa (tele apagada o en reposo), el juego vuelve a
                // abrir su sonido unos segundos después de reanudarse y Windows le devuelve el silencio guardado. Se repite el
                // «quitar silencio» varias veces tras volver, salvo que el menú se haya abierto de nuevo.
                Task.Run(() =>
                {
                    try
                    {
                        foreach (int wait in new[] { 1500, 2500, 4000 })
                        {
                            Thread.Sleep(wait);
                            bool open;
                            lock (gate)
                            {
                                open = menuOpen || currentGame == null;
                            }
                            if (open || browsing)
                            {
                                return;
                            }
                            AudioMuter.SetMute(unmute, false);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "No se pudo repetir el quitar silencio tras volver al juego");
                    }
                });
            }
            mutedPids = new List<int>();
            noFocus = false;
            notPaused = false;

            lock (gate)
            {
                pausedPids.Clear();
                menuOpen = false;
            }
            foregroundPid = 0;
            DeleteRecovery();
            ApplyPlaynitePrior();
        }

        // Finalizar juego: reanuda (un proceso pausado no puede cerrarse solo), cierre limpio y, si no responde, forzado.
        // Estado de la ventana de Playnite antes de que el plugin la traiga al frente (modo Escritorio):
        // 0 = visible, 1 = minimizada en la barra de tareas, 2 = oculta (minimizar a la bandeja del sistema).
        // Al terminar se deja igual que estaba, para respetar la opción «minimizar a la bandeja» de Playnite.
        private volatile int playnitePrior;

        private bool IsDesktopMode()
        {
            try
            {
                return PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Desktop;
            }
            catch
            {
                return false;
            }
        }

        private void CapturePlaynitePrior()
        {
            try
            {
                playnitePrior = 0;
                if (!IsDesktopMode())
                {
                    return;
                }
                IntPtr pn = GetPlayniteWindow();
                if (pn == IntPtr.Zero || !NativeMethods.IsWindow(pn))
                {
                    return;
                }
                playnitePrior = !NativeMethods.IsWindowVisible(pn) ? 2 : (NativeMethods.IsMinimized(pn) ? 1 : 0);
                if (playnitePrior != 0)
                {
                    logger.Info("Playnite estaba " + (playnitePrior == 2 ? "oculto (bandeja del sistema)" : "minimizado") + "; se dejará así al terminar.");
                }
            }
            catch
            {
            }
        }

        private void ApplyPlaynitePrior()
        {
            int prior = playnitePrior;
            playnitePrior = 0;
            if (prior == 0)
            {
                return;
            }
            try
            {
                IntPtr pn = playniteHwnd != IntPtr.Zero && NativeMethods.IsWindow(playniteHwnd) ? playniteHwnd : GetPlayniteWindow();
                if (pn == IntPtr.Zero)
                {
                    return;
                }
                if (prior == 2)
                {
                    // Primero por WPF (así el icono de la bandeja de Playnite lo vuelve a mostrar) y luego por Windows.
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        Window w = Application.Current != null ? Application.Current.MainWindow : null;
                        if (w != null)
                        {
                            w.Hide();
                        }
                    });
                    NativeMethods.ShowWindow(pn, 0);
                }
                else
                {
                    NativeMethods.MinimizeNoActivate(pn);
                }
                logger.Info("Playnite devuelto a su estado anterior (" + (prior == 2 ? "oculto" : "minimizado") + ").");
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo devolver Playnite a su estado anterior");
            }
        }

        // Finalizar el juego detrás de una pantalla oscura con la portada y «Cerrando…»: mientras el juego se cierra y Playnite vuelve
        // a pintarse no se ve el último fotograma congelado ni parpadeos, y la pantalla se desvanece cuando Playnite ya está estable.
        private void EndGameWithSplash()
        {
            Game g;
            bool menuWasOpen;
            lock (gate)
            {
                g = currentGame;
                menuWasOpen = menuOpen;
            }
            if (!menuWasOpen)
            {
                CapturePlaynitePrior();
            }
            bool hadGame = g != null && pausedPidsOrGame();
            SwitchSplash splash = null;
            try
            {
                if (hadGame)
                {
                    ImageSource cov = LoadImage(g.CoverImage, 0, 720) ?? LoadImage(g.Icon, 0, 720);
                    PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                    {
                        FontFamily font = null;
                        try
                        {
                            string fi;
                            font = Palette.ThemeFont(out fi);
                        }
                        catch
                        {
                        }
                        splash = new SwitchSplash(g.Name, cov, font, Loc.T("Cerrando {0}…", g.Name));
                        splash.Show();
                    });
                    Thread.Sleep(150);
                    stoppedSignal.Reset();
                }
                CloseMenuWindow(false);
                EndGameCore();
                if (hadGame)
                {
                    if (!stoppedSignal.Wait(8000))
                    {
                        logger.Warn("Finalizar juego: no llegó el aviso de parada; se continúa igualmente.");
                    }
                    Thread.Sleep(500); // Playnite termina de pintarse detrás de la pantalla
                }
            }
            finally
            {
                try
                {
                    SwitchSplash sp = splash;
                    if (sp != null)
                    {
                        PlayniteApi.MainView.UIDispatcher.Invoke(() => sp.FadeAndClose());
                    }
                }
                catch
                {
                }
            }
        }

        private bool pausedPidsOrGame()
        {
            try
            {
                List<int> pids;
                lock (gate)
                {
                    pids = new List<int>(pausedPids);
                }
                return pids.Union(FindGamePids()).Any();
            }
            catch
            {
                return false;
            }
        }

        private void EndGameCore()
        {
            List<int> pids;
            lock (gate)
            {
                pids = new List<int>(pausedPids);
            }
            pids = pids.Union(FindGamePids()).ToList();
            if (pids.Count == 0)
            {
                Notify(Loc.T("No hay ningún juego que cerrar."));
                return;
            }

            logger.Info("Finalizar juego. PIDs: " + string.Join(",", pids));
            endedByMenu = true;
            Resume(pids);
            Thread.Sleep(200);

            // Juego de administrador con un Playnite normal: Windows no deja cerrarlo desde aquí. Se pide el permiso a Windows
            // (si el usuario tiene el aviso de control de cuentas desactivado, se concede sin preguntar).
            bool selfElevated = NativeMethods.IsElevated(Process.GetCurrentProcess().Id) == 1;
            List<int> needAdmin = selfElevated ? new List<int>() : pids.Where(pid => IsAlive(pid) && NativeMethods.IsElevated(pid) == 1).ToList();
            if (needAdmin.Count > 0)
            {
                ElevatedClose(needAdmin);
                pids = pids.Except(needAdmin).ToList();
            }

            foreach (int pid in pids)
            {
                try
                {
                    using (Process p = Process.GetProcessById(pid))
                    {
                        p.CloseMainWindow();
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "CloseMainWindow falló para el PID " + pid);
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000 && pids.Any(IsAlive))
            {
                Thread.Sleep(200);
            }

            List<int> alive = pids.Where(IsAlive).ToList();
            if (alive.Count > 0)
            {
                logger.Warn("No respondieron al cierre limpio; se fuerzan: " + string.Join(",", alive));
                foreach (int pid in alive)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(pid))
                        {
                            p.Kill();
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, "No se pudo forzar el cierre del PID " + pid + " (¿administrador?)");
                    }
                }
                Thread.Sleep(500);
            }

            List<int> still = pids.Concat(needAdmin).Where(IsAlive).ToList();
            if (still.Count > 0)
            {
                if (settings.MuteGame)
                {
                    AudioMuter.SetMute(still, false);
                }
                Notify(Loc.T("No se pudo cerrar el juego del todo. Revisa extensions.log."));
            }

            lock (gate)
            {
                pausedPids.Clear();
                menuOpen = false;
            }
            foregroundPid = 0;
            DeleteRecovery();
            HideCurtain();
            MutePlaynite(false);
            if (playniteHwnd != IntPtr.Zero)
            {
                NativeMethods.SetTopmost(playniteHwnd, false);
            }
            logger.Info("Finalizar juego terminado. Procesos que siguen vivos: " + still.Count);
            EnsurePlayniteVisible(still.Count == 0);
        }

        // Cierra procesos de administrador pidiendo el permiso a Windows: primero un cierre normal y, si siguen vivos
        // pasados unos segundos, a la fuerza. Todo con una sola petición de permiso.
        private void ElevatedClose(List<int> pids)
        {
            try
            {
                string ids = string.Join(" ", pids.Select(p => "/PID " + p));
                string cmd = "/c taskkill /T " + ids + " >nul 2>&1 & ping -n 6 127.0.0.1 >nul & taskkill /F /T " + ids + " >nul 2>&1";
                logger.Info("Cierre con permiso de administrador: cmd.exe " + cmd);
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmd)
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(90000);
                    }
                }
                Thread.Sleep(500);
            }
            catch (Exception ex)
            {
                // Lo más habitual: el usuario ha rechazado el aviso de Windows.
                logger.Warn(ex, "No se pudo cerrar el juego con permiso de administrador");
            }
        }

        private void WaitPadReleased(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            bool waited = false;
            while (XPad.AnyPressed())
            {
                waited = true;
                if (sw.ElapsedMilliseconds >= timeoutMs)
                {
                    logger.Warn("Los botones del mando siguen pulsados tras " + timeoutMs + " ms; se reanuda igualmente.");
                    return;
                }
                Thread.Sleep(20);
            }
            if (waited)
            {
                Thread.Sleep(80); // margen para que el juego no vea el último evento de soltado como pulsación
                logger.Info("Botones del mando soltados tras " + sw.ElapsedMilliseconds + " ms; se reanuda el juego.");
            }
        }

        private void WaitKeysReleased(int timeoutMs)
        {
            List<int> keys = new List<int> { settings.MenuVk, settings.EndVk };
            if (settings.UseCtrl) keys.Add(0x11);
            if (settings.UseAlt) keys.Add(0x12);
            if (settings.UseShift) keys.Add(0x10);

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                bool down = false;
                foreach (int k in keys)
                {
                    if ((NativeMethods.GetAsyncKeyState(k) & 0x8000) != 0)
                    {
                        down = true;
                        break;
                    }
                }
                if (!down)
                {
                    return;
                }
                Thread.Sleep(30);
            }
            logger.Warn("Las teclas del atajo siguen pulsadas tras " + timeoutMs + " ms.");
        }

        // ------------------------------------------------------------------
        // Utilidades
        // ------------------------------------------------------------------

        private volatile bool endedByMenu;
        private int restoreGen;

        // Tras terminar un juego, Playnite debe quedar visible y con el foco. Si el juego se cerró desde el menú sin haber
        // traído antes a Playnite (juegos de administrador), Playnite se queda minimizado: se restaura aquí con reintentos.
        private void EnsurePlayniteVisible(bool force)
        {
            bool fullscreen = false;
            try
            {
                fullscreen = PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Fullscreen;
            }
            catch
            {
            }
            if (!fullscreen && !endedByMenu)
            {
                return;
            }
            if (!fullscreen && playnitePrior != 0)
            {
                // Modo Escritorio con Playnite minimizado u oculto (bandeja) antes de abrir el menú: no se trae al frente, se deja como estaba.
                endedByMenu = false;
                Task.Run(() =>
                {
                    Thread.Sleep(900);
                    ApplyPlaynitePrior();
                });
                return;
            }
            int gen = Interlocked.Increment(ref restoreGen);
            DateTime startAtCall = gameStartUtc;
            Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < 14 && gen == restoreGen; i++)
                    {
                        Thread.Sleep(i == 0 ? 500 : 700);
                        bool hasGame;
                        bool open;
                        lock (gate)
                        {
                            hasGame = currentGame != null;
                            open = menuOpen;
                        }
                        // Playnite puede tardar en dar el juego por terminado (o no enterarse si era de administrador):
                        // lo que cuenta es que sus procesos sigan vivos.
                        if (open || gameStartUtc != startAtCall || (!force && hasGame && FindGamePids().Any(IsAlive)))
                        {
                            return; // empezó otro juego, sigue en marcha o se abrió el menú: no se toca nada
                        }
                        if (activeMenu != null)
                        {
                            continue;
                        }
                        IntPtr pn = playniteHwnd != IntPtr.Zero && NativeMethods.IsWindow(playniteHwnd) ? playniteHwnd : GetPlayniteWindow();
                        if (pn == IntPtr.Zero)
                        {
                            continue;
                        }
                        playniteHwnd = pn;
                        if (NativeMethods.IsForeground(pn) && !NativeMethods.IsMinimized(pn) && NativeMethods.IsWindowVisible(pn))
                        {
                            if (i > 0)
                            {
                                logger.Info("Playnite restaurado tras cerrar el juego (intento " + i + ").");
                            }
                            endedByMenu = false;
                            return;
                        }
                        NativeMethods.SetTopmost(pn, false);
                        bool ok = NativeMethods.BringToFront(pn, false);
                        ActivatePlayniteWindow();
                        if (i == 0 || i == 5)
                        {
                            logger.Info("Playnite no estaba visible tras cerrar el juego; se restaura (" + ok + "). " + NativeMethods.Describe(pn));
                        }
                    }
                    endedByMenu = false;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo restaurar Playnite tras cerrar el juego");
                }
            });
        }

        // Estado de la ventana de Playnite para el diagnóstico de «Ir a Playnite».
        private string DescribePlaynite()
        {
            try
            {
                IntPtr h = playniteHwnd;
                if (h == IntPtr.Zero)
                {
                    return "sin ventana de Playnite";
                }
                string state = "";
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Window w = Application.Current != null ? Application.Current.MainWindow : null;
                    state = w == null ? "MainWindow nulo" : "WindowState=" + w.WindowState + ", Visible=" + w.IsVisible +
                            ", Opacity=" + w.Opacity + ", Topmost=" + w.Topmost + ", Activa=" + w.IsActive;
                });
                return NativeMethods.Describe(h) + " minimizada=" + NativeMethods.IsMinimized(h) + " [" + state + "]";
            }
            catch (Exception ex)
            {
                return "error: " + ex.Message;
            }
        }

        private void ActivatePlayniteWindow(bool ensureVisible = false)
        {
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Window w = Application.Current != null ? Application.Current.MainWindow : null;
                    if (w == null)
                    {
                        return;
                    }
                    if (w.WindowState == WindowState.Minimized)
                    {
                        w.WindowState = WindowState.Normal;
                    }
                    // En el modo Fullscreen la ventana puede estar oculta para WPF (Visible=False) aunque Windows la dé por
                    // activa: se veía una pantalla negra. Se hace visible antes de activarla.
                    if (ensureVisible && !w.IsVisible)
                    {
                        logger.Info("Ir a Playnite: la ventana no estaba visible; se muestra.");
                        if (w.Visibility != Visibility.Visible)
                        {
                            w.Visibility = Visibility.Visible;
                        }
                        if (!w.IsVisible)
                        {
                            w.Show();
                        }
                    }
                    if (ensureVisible && w.Opacity < 1)
                    {
                        w.Opacity = 1;
                    }
                    w.Activate();
                    w.Focus();
                    if (ensureVisible)
                    {
                        w.InvalidateVisual();
                    }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo activar la ventana de Playnite");
            }
        }

        private static bool IsAlive(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void Resume(List<int> pids)
        {
            PauseTracker.Resume(pids);
        }

        // PID de la ventana en primer plano si puede ser el juego (ni Playnite, ni Windows, ni lista de protegidos).
        private static int CaptureForegroundPid()
        {
            try
            {
                int pid = ProcessGuard.GetForegroundPid();
                if (pid <= 0 || pid == Process.GetCurrentProcess().Id)
                {
                    return 0;
                }
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
                string path = NativeMethods.GetProcessPath(pid);
                if (string.IsNullOrEmpty(path) || path.StartsWith(win, StringComparison.OrdinalIgnoreCase) || IsLauncher(pid))
                {
                    logger.Info("Primer plano antes del menú no válido como juego: " + (path ?? "ruta desconocida"));
                    return 0;
                }
                logger.Info("Primer plano antes del menú: PID " + pid + " [" + path + "]");
                return pid;
            }
            catch
            {
                return 0;
            }
        }

        private void RecoverSuspended()
        {
            try
            {
                string file = RecoveryFile;
                if (!File.Exists(file))
                {
                    return;
                }
                foreach (string s in File.ReadAllText(file).Split(','))
                {
                    int pid;
                    if (int.TryParse(s.Trim(), out pid))
                    {
                        NativeMethods.ResumeProcess(pid);
                    }
                }
                File.Delete(file);
                logger.Warn("Se han reanudado procesos que quedaron pausados en una sesión anterior.");
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo recuperar procesos pausados");
            }
        }

        private void DeleteRecovery()
        {
            try
            {
                string file = RecoveryFile;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
            catch
            {
            }
        }

        // Aviso discreto sobre el juego (pastilla arriba al centro), si está activado en Ajustes.
        private void ShowToast(string text, Toast.Kind kind)
        {
            try
            {
                if (!settings.CaptureToasts)
                {
                    return;
                }
                PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() => Toast.Show(text, kind)));
            }
            catch
            {
            }
        }

        // Estado de la grabación según los atajos enviados: el atajo de grabar alterna (empieza / para). Se pone a cero al cambiar de juego.
        private volatile bool recordingActive;

        private void OnRecordShortcutSent()
        {
            if (recordingActive)
            {
                recordingActive = false;
                ShowToast(Loc.T("Grabación detenida"), Toast.Kind.Ok);
            }
            else
            {
                recordingActive = true;
                ShowToast(Loc.T("Grabación iniciada"), Toast.Kind.Record);
            }
        }

        private void Notify(string text)
        {
            logger.Info("Aviso: " + text);
            try
            {
                PlayniteApi.Notifications.Add(new NotificationMessage(
                    "ConsoleOverlay_" + Guid.NewGuid().ToString("N"), text, NotificationType.Info));
            }
            catch
            {
            }
        }

        private IntPtr GetPlayniteWindow()
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    Window w = Application.Current != null ? Application.Current.MainWindow : null;
                    if (w != null)
                    {
                        handle = new WindowInteropHelper(w).Handle;
                    }
                });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo obtener la ventana principal de Playnite");
            }
            if (handle == IntPtr.Zero)
            {
                handle = Process.GetCurrentProcess().MainWindowHandle;
            }
            return handle;
        }

        private List<int> FindGamePids()
        {
            Game game;
            int sp;
            lock (gate)
            {
                game = currentGame;
                sp = startedPid;
            }

            HashSet<int> result = new HashSet<int>();
            int self = Process.GetCurrentProcess().Id;
            string selfPath = NativeMethods.GetProcessPath(self);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";

            string dir = null;
            if (game != null && !string.IsNullOrWhiteSpace(game.InstallDirectory))
            {
                try
                {
                    dir = PlayniteApi.ExpandGameVariables(game, game.InstallDirectory);
                    dir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                }
                catch
                {
                    dir = null;
                }
            }
            if (dir != null && selfPath != null && selfPath.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
            {
                logger.Warn("La carpeta de instalación contiene a Playnite; se ignora: " + dir);
                dir = null;
            }

            if (dir != null)
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == self)
                        {
                            continue;
                        }
                        string path = NativeMethods.GetProcessPath(p.Id);
                        if (string.IsNullOrEmpty(path) || path.StartsWith(win, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) &&
                            !ProcessGuard.IsDeniedName(p.ProcessName))
                        {
                            result.Add(p.Id);
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }

            if (result.Count == 0 && sp > 0)
            {
                logger.Info("Sin procesos en la carpeta del juego; se usa el PID inicial y sus hijos.");
                List<int> candidates = new List<int> { sp };
                candidates.AddRange(GetDescendants(sp));
                foreach (int pid in candidates)
                {
                    if (pid == self || IsLauncher(pid))
                    {
                        continue;
                    }
                    string path = NativeMethods.GetProcessPath(pid);
                    if (string.IsNullOrEmpty(path) || path.StartsWith(win, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    result.Add(pid);
                }
            }

            // Proceso en primer plano justo antes de abrir el menú: es la mejor pista para juegos
            // lanzados como .exe cuya carpeta o proceso inicial no coinciden.
            int fgp = foregroundPid;
            if (fgp > 0 && !result.Contains(fgp) && IsAlive(fgp))
            {
                bool related = result.Count == 0;
                if (!related && sp > 0)
                {
                    related = GetDescendants(sp).Contains(fgp);
                }
                if (related)
                {
                    logger.Info("Se añade el proceso en primer plano (PID " + fgp + ") a los del juego.");
                    result.Add(fgp);
                    if (result.Count == 1)
                    {
                        foreach (int d in GetDescendants(fgp))
                        {
                            string dpath = NativeMethods.GetProcessPath(d);
                            if (d != self && !IsLauncher(d) && !string.IsNullOrEmpty(dpath) &&
                                !dpath.StartsWith(win, StringComparison.OrdinalIgnoreCase))
                            {
                                result.Add(d);
                            }
                        }
                    }
                }
            }

            if (result.Count > 25)
            {
                logger.Warn("Demasiados procesos (" + result.Count + "); se cancela por seguridad.");
                return new List<int>();
            }
            return result.ToList();
        }

        private static bool IsLauncher(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return LauncherNames.Contains(p.ProcessName.ToLowerInvariant()) ||
                           ProcessGuard.IsDeniedName(p.ProcessName);
                }
            }
            catch
            {
                return true;
            }
        }

        private static List<int> GetDescendants(int rootPid)
        {
            List<int> result = new List<int>();
            try
            {
                Dictionary<int, int> parentOf = new Dictionary<int, int>();
                using (ManagementObjectSearcher searcher =
                    new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process"))
                using (ManagementObjectCollection coll = searcher.Get())
                {
                    foreach (ManagementBaseObject o in coll)
                    {
                        parentOf[Convert.ToInt32(o["ProcessId"])] = Convert.ToInt32(o["ParentProcessId"]);
                        o.Dispose();
                    }
                }

                Queue<int> queue = new Queue<int>();
                HashSet<int> seen = new HashSet<int> { rootPid };
                queue.Enqueue(rootPid);
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    foreach (KeyValuePair<int, int> kv in parentOf)
                    {
                        if (kv.Value == cur && seen.Add(kv.Key))
                        {
                            result.Add(kv.Key);
                            queue.Enqueue(kv.Key);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudieron obtener los procesos hijos");
            }
            return result;
        }

        private static IntPtr FindMainWindow(List<int> pids)
        {
            HashSet<uint> wanted = new HashSet<uint>(pids.Select(p => (uint)p));
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;

            NativeMethods.EnumWindows((h, l) =>
            {
                uint pid;
                NativeMethods.GetWindowThreadProcessId(h, out pid);
                if (!wanted.Contains(pid))
                {
                    return true;
                }
                if (!NativeMethods.IsWindowVisible(h))
                {
                    return true;
                }
                if (NativeMethods.GetWindow(h, 4) != IntPtr.Zero)
                {
                    return true;
                }
                long area = NativeMethods.GetWindowArea(h);
                if (area > bestArea)
                {
                    bestArea = area;
                    best = h;
                }
                return true;
            }, IntPtr.Zero);

            return best;
        }
    }
}
