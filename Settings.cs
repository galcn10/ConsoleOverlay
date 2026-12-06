using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace ConsoleOverlay
{
    public class ConsoleOverlaySettings : ObservableObject, ISettings
    {
        private readonly ConsoleOverlayPlugin plugin;
        private ConsoleOverlaySettings editingClone;

        private string menuKey = "F10";
        private string endKey = "F11";
        private bool useCtrl = true;
        private bool useAlt = true;
        private bool useShift = false;
        private int longPressMs = 600;
        private bool confirmActions = true;
        private bool muteGame = true;
        private string restartCommand = "shutdown /r /t 0";
        private string shutdownCommand = "shutdown /s /t 0";
        private bool useGuideButton = true;
        private bool useChordButton = false;
        private bool useCloseChord = false;
        private bool firstRunDone = false;
        private string buttonStyle = "Auto";
        private string language = "auto";
        private string menuColors = "theme";
        private string capturePreset = "Ninguno";
        private string screenshotKeys = "";
        private string clipKeys = "";
        private string recordKeys = "";
        private string galleryKeys = "";
        private bool showBattery = true;
        private bool showLivePreview = true;
        private bool rememberPosition;
        private bool powerMenuOutsideGame = false;
        private int elevatedMode = 0;
        private bool pauseGame = true;
        private bool showMusic = true;
        private bool alwaysShowDownloads = false;
        private bool downloadsDefault140;   // ya se aplicó una vez el nuevo valor por defecto de «Mostrar siempre Descargas» (1.4.0) // la fila solo aparece si Console Update Center está instalado
        private bool captureToasts = true;
        private bool unlockToast;
        private bool guideVideo;
        private bool guideAi;
        private string guideBrowser = "playnite";
        private string guideBrowserPath = "";
        private string aiUrl = "https://co-guia-ia.carlos-galcan.workers.dev/";
        private string ytDlpPath = "";
        private bool askSwitchGame = true;
        private bool showRecents = true;
        private bool skipEmulatedGames = false;
        private string musicPlayer = "";
        private string musicApps = "";
        private bool noPauseAntiCheat = true;
        private bool autoRemoveAdmin = false;
        private string captureFolders = "";
        private bool keepGameInFront = true;
        private bool animationsEnabled = true;
        private bool soundsEnabled = true;
        private int soundVolume = 60;
        private bool vibrationEnabled = true;
        private bool applying;

        public string MenuKey { get => menuKey; set => SetValue(ref menuKey, value); }
        public string EndKey { get => endKey; set => SetValue(ref endKey, value); }
        public bool UseCtrl { get => useCtrl; set => SetValue(ref useCtrl, value); }
        public bool UseAlt { get => useAlt; set => SetValue(ref useAlt, value); }
        public bool UseShift { get => useShift; set => SetValue(ref useShift, value); }
        public int LongPressMs { get => longPressMs; set => SetValue(ref longPressMs, value); }
        public bool ConfirmActions { get => confirmActions; set => SetValue(ref confirmActions, value); }
        public bool MuteGame { get => muteGame; set => SetValue(ref muteGame, value); }
        public string RestartCommand { get => restartCommand; set => SetValue(ref restartCommand, value); }
        public string ShutdownCommand { get => shutdownCommand; set => SetValue(ref shutdownCommand, value); }
        public bool UseGuideButton { get => useGuideButton; set => SetValue(ref useGuideButton, value); }
        // Select/Back + Start mantenidos ~1 s: segunda forma de abrir el menú con el mando (sin botón Guía).
        public bool UseChordButton { get => useChordButton; set => SetValue(ref useChordButton, value); }
        // Start + LB mantenidos 1,5 s: cierra el juego (como Finalizar juego, sin confirmación). Desactivado por defecto.
        public bool UseCloseChord { get => useCloseChord; set => SetValue(ref useCloseChord, value); }
        // Aviso de versión nueva: una consulta al día al installer.yaml del proyecto en GitHub. Solo avisa, no descarga nada.
        public bool CheckForUpdates { get => checkForUpdates; set => SetValue(ref checkForUpdates, value); }
        private bool checkForUpdates = true;
        public long LastUpdateCheckTicks { get; set; }
        public string LastNotifiedVersion { get; set; } = "";
        // Ruta de mpv.exe (opcional): si está vacía se busca solo.
        public string MpvPath
        {
            get => mpvPath;
            set
            {
                SetValue(ref mpvPath, value ?? "");
                OnPropertyChanged(nameof(MpvStatus));
            }
        }
        private string mpvPath = "";

        [DontSerialize]
        public string MpvStatus
        {
            get
            {
                string found = ClipPlayer.Find(mpvPath);
                return found != null
                    ? Loc.T("mpv encontrado: {0}", found)
                    : Loc.T("mpv no encontrado: los clips se abrirán con el reproductor de Windows. Descárgalo de mpv.io y elige aquí su mpv.exe.");
            }
        }
        // Fuente de logros: "auto" (AW Next si responde y conoce el juego; si no, Playnite Achievements), "awnext", "playnite" o "none".
        public string AchievementSource
        {
            get => achievementSource;
            set
            {
                SetValue(ref achievementSource, string.IsNullOrEmpty(value) ? "auto" : value);
                OnPropertyChanged(nameof(AwStatus));
            }
        }
        private string achievementSource = "auto";
        public int AwPort { get => awPort; set => SetValue(ref awPort, value < 1 || value > 65535 ? 8082 : value); }
        private int awPort = 8082;
        public string AwLogin { get => awLogin; set => SetValue(ref awLogin, value ?? ""); }
        private string awLogin = "";

        [DontSerialize]
        public List<LangOption> AchievementSourceOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "auto", Name = Loc.T("Automático") },
                    new LangOption { Code = "awnext", Name = "Achievement Watcher Next" },
                    new LangOption { Code = "playnite", Name = "Playnite Achievements" },
                    new LangOption { Code = "none", Name = Loc.T("Ninguna") }
                };
            }
        }

        [DontSerialize]
        public string AwStatus
        {
            get
            {
                if (achievementSource == "none")
                {
                    return Loc.T("Logros desactivados");
                }
                if (achievementSource == "playnite")
                {
                    return Loc.T("Se usa Playnite Achievements");
                }
                if (AwNextClient.Instance.State == AwState.Connected)
                {
                    return Loc.T("Conectado a AW Next");
                }
                string t = Loc.T("No detectado");
                return achievementSource == "auto" ? t + " · " + Loc.T("Se usa Playnite Achievements") : t;
            }
        }

        public void RefreshAwStatus()
        {
            OnPropertyChanged(nameof(AwStatus));
        }

        // Antiguo interruptor «Select + RB = clip»: al cargar se convierte en ClipChord = «rb» y se apaga.
        public bool UseClipChord { get => useClipChord; set => SetValue(ref useClipChord, value); }
        private bool useClipChord = false;

        // Combinaciones de mando (Select + botón, mantenido 0,7 s) que lanzan capturas sin abrir el menú ni pausar el juego.
        // Valores: "" (ninguna), "rb", "lb", "x" o "y".
        public string ClipChord { get => clipChord; set => SetValue(ref clipChord, NormChord(value)); }
        private string clipChord = "";
        public string RecordChord { get => recordChord; set => SetValue(ref recordChord, NormChord(value)); }
        private string recordChord = "";
        public string ScreenshotChord { get => screenshotChord; set => SetValue(ref screenshotChord, NormChord(value)); }
        private string screenshotChord = "";

        private static string NormChord(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            return v == "rb" || v == "lb" || v == "x" || v == "y" ? v : "";
        }

        [DontSerialize]
        public List<LangOption> PadChordOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "", Name = Loc.T("Ninguno") },
                    new LangOption { Code = "rb", Name = "Select + RB" },
                    new LangOption { Code = "lb", Name = "Select + LB" },
                    new LangOption { Code = "x", Name = "Select + X" },
                    new LangOption { Code = "y", Name = "Select + Y" }
                };
            }
        }

        // ---------- Aspecto del menú (1.4.0) ----------
        // Perfil de filas: «full» (todas), «minimal» (solo lo básico) o «custom» (lo que se haya elegido a mano).
        public string MenuProfile
        {
            get => menuProfile;
            set
            {
                string old = menuProfile;
                SetValue(ref menuProfile, string.IsNullOrEmpty(value) ? "full" : value);
                if (!applying && menuProfile != old)
                {
                    ApplyRowProfile(menuProfile);
                }
            }
        }
        private string menuProfile = "full";
        // Orden y filas ocultas, como listas de identificadores (no de posiciones).
        public List<string> MenuRowOrder { get; set; } = new List<string>();
        public List<string> MenuRowHidden { get; set; } = new List<string>();
        // «minimal» = solo la fila enfocada lleva pastilla (por defecto); «cards» = tarjetas como en versiones anteriores.
        public string MenuRowStyle { get => menuRowStyle; set => SetValue(ref menuRowStyle, value == "cards" ? "cards" : "minimal"); }
        private string menuRowStyle = "minimal";
        // «rows» = un color por fila; blue, violet, green, orange, pink, teal, white = un único acento.
        public string MenuRowAccent { get => menuRowAccent; set => SetValue(ref menuRowAccent, string.IsNullOrEmpty(value) ? "rows" : value); }
        private string menuRowAccent = "rows";
        public string MenuTextSize { get => menuTextSize; set => SetValue(ref menuTextSize, string.IsNullOrEmpty(value) ? "normal" : value); }
        private string menuTextSize = "normal";
        public string MenuListWidth { get => menuListWidth; set => SetValue(ref menuListWidth, string.IsNullOrEmpty(value) ? "narrow" : value); }
        private string menuListWidth = "narrow";
        public bool MenuShowDesc { get => menuShowDesc; set => SetValue(ref menuShowDesc, value); }
        private bool menuShowDesc = true;
        public bool MenuSeparators { get => menuSeparators; set => SetValue(ref menuSeparators, value); }
        private bool menuSeparators = true;
        public bool MenuReducedMotion { get => menuReducedMotion; set => SetValue(ref menuReducedMotion, value); }
        private bool menuReducedMotion = false;

        [DontSerialize]
        public ObservableCollection<MenuRowItem> MenuRows { get; } = new ObservableCollection<MenuRowItem>();
        private bool rowsBusy;

        [DontSerialize]
        public List<LangOption> MenuProfileOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "full", Name = Loc.T("Completo") },
                    new LangOption { Code = "minimal", Name = Loc.T("Mínimo") },
                    new LangOption { Code = "custom", Name = Loc.T("Personalizado") }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> MenuRowStyleOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "minimal", Name = Loc.T("Minimalista") },
                    new LangOption { Code = "cards", Name = Loc.T("Tarjetas") }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> MenuRowAccentOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "rows", Name = Loc.T("Un color por fila") },
                    new LangOption { Code = "blue", Name = Loc.T("Azul") },
                    new LangOption { Code = "violet", Name = Loc.T("Violeta") },
                    new LangOption { Code = "green", Name = Loc.T("Verde") },
                    new LangOption { Code = "orange", Name = Loc.T("Naranja") },
                    new LangOption { Code = "pink", Name = Loc.T("Rosa") },
                    new LangOption { Code = "teal", Name = Loc.T("Turquesa") },
                    new LangOption { Code = "white", Name = Loc.T("Gris") },
                    new LangOption { Code = "classic", Name = Loc.T("Blanco (clásico)") }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> MenuTextSizeOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "normal", Name = Loc.T("Normal") },
                    new LangOption { Code = "large", Name = Loc.T("Grande") },
                    new LangOption { Code = "xlarge", Name = Loc.T("Muy grande") }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> MenuListWidthOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "narrow", Name = Loc.T("Estrecho") },
                    new LangOption { Code = "normal", Name = Loc.T("Normal") },
                    new LangOption { Code = "wide", Name = Loc.T("Ancho") }
                };
            }
        }

        // Vuelve a llenar la lista editable a partir de los identificadores guardados.
        internal void RebuildRows()
        {
            rowsBusy = true;
            try
            {
                MenuRows.Clear();
                List<string> hidden = MenuRowHidden ?? new List<string>();
                foreach (string id in MenuLook.EffectiveOrder(MenuRowOrder))
                {
                    MenuRowDef d = MenuLook.Def(id);
                    MenuRows.Add(new MenuRowItem(this, d.Id, Loc.T(d.Name), d.CanHide, !d.CanHide || !hidden.Contains(id)));
                }
            }
            finally
            {
                rowsBusy = false;
            }
        }

        // Tras tocar la lista a mano: se guardan los identificadores y el perfil pasa a «Personalizado».
        internal void RowsEdited()
        {
            if (rowsBusy)
            {
                return;
            }
            MenuRowOrder = MenuRows.Select(r => r.Id).ToList();
            MenuRowHidden = MenuRows.Where(r => r.CanHide && !r.Visible).Select(r => r.Id).ToList();
            bool was = applying;
            applying = true;
            try
            {
                MenuProfile = "custom";
            }
            finally
            {
                applying = was;
            }
        }

        public void MoveRow(MenuRowItem item, int delta)
        {
            int i = MenuRows.IndexOf(item);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= MenuRows.Count)
            {
                return;
            }
            MenuRows.Move(i, j);
            RowsEdited();
        }

        private void ApplyRowProfile(string profile)
        {
            if (profile == "full")
            {
                MenuRowOrder = MenuLook.Rows.Select(r => r.Id).ToList();
                MenuRowHidden = new List<string>();
            }
            else if (profile == "minimal")
            {
                MenuRowOrder = MenuLook.Rows.Select(r => r.Id).ToList();
                MenuRowHidden = MenuLook.Rows.Where(r => r.CanHide && !r.InMinimal).Select(r => r.Id).ToList();
            }
            else
            {
                return;
            }
            RebuildRows();
        }
        // Aviso de "así se abre el menú" ya mostrado.
        public bool FirstRunDone { get => firstRunDone; set => SetValue(ref firstRunDone, value); }
        public string ButtonStyle { get => buttonStyle; set => SetValue(ref buttonStyle, value); }
        public string Language { get => language; set => SetValue(ref language, string.IsNullOrEmpty(value) ? "auto" : value); }

        // Colores del fondo del menú: "theme" (los del tema de Playnite), "game" (los de la carátula) o "neutral".
        public string MenuColors { get => menuColors; set => SetValue(ref menuColors, string.IsNullOrEmpty(value) ? "theme" : value); }

        // Tipografía del menú: "theme" (la del tema de Playnite), "system" (Segoe UI), "inter" o "nunito" (incluidas con el plugin).
        public string MenuFont { get => menuFont; set => SetValue(ref menuFont, string.IsNullOrEmpty(value) ? "theme" : value); }
        private string menuFont = "theme";

        [DontSerialize]
        public List<LangOption> MenuFontOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "theme", Name = Loc.T("Tema de Playnite") },
                    new LangOption { Code = "system", Name = "Segoe UI" },
                    new LangOption { Code = "inter", Name = "Inter" },
                    new LangOption { Code = "nunito", Name = "Nunito" }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> MenuColorOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "theme", Name = Loc.T("Tema de Playnite") },
                    new LangOption { Code = "game", Name = Loc.T("Color del juego") },
                    new LangOption { Code = "neutral", Name = Loc.T("Neutro") }
                };
            }
        }

        [DontSerialize]
        public List<LangOption> LanguageOptions
        {
            get
            {
                List<LangOption> l = new List<LangOption> { new LangOption { Code = "auto", Name = Loc.T("Automático (idioma de Playnite)") } };
                foreach (string[] x in Loc.Languages)
                {
                    l.Add(new LangOption { Code = x[0], Name = x[1] });
                }
                return l;
            }
        }
        public string CaptureFolders { get => captureFolders; set => SetValue(ref captureFolders, value); }
        // Juegos que se ejecutan como administrador (no se pueden pausar ni pasar el foco desde un Playnite normal):
        // 0 = abrir el menú encima del juego sin pausarlo, 1 = solo avisar en pantalla.
        // false = el menú se abre encima del juego sin pausarlo (en ningún juego).
        // Muestra la música que suena (reproductor del sistema) en el menú. MusicPlayer: nombre (o parte) del reproductor preferido.
        // true = no abrir el menú en juegos que Playnite lanza con un emulador (RetroArch, PCSX2, DuckStation... ya tienen el suyo).
        public bool SkipEmulatedGames { get => skipEmulatedGames; set => SetValue(ref skipEmulatedGames, value); }
        // Panel «Cambiar a» (los 3 últimos juegos) al seleccionar «Finalizar juego».
        public bool ShowRecents { get => showRecents; set => SetValue(ref showRecents, value); }
        public bool ShowMusic { get => showMusic; set => SetValue(ref showMusic, value); }
        // Mostrar siempre la fila «Descargas» (Console Update Center), aunque no haya nada en curso ni pendiente.
        // Aviso discreto arriba al centro al grabar, guardar un clip o capturar la pantalla.
        // Aviso propio al desbloquear un logro (con Achievement Watcher Next). Desactivado: Playnite Achievements ya puede mostrar el suyo.
        public bool UnlockToast { get => unlockToast; set => SetValue(ref unlockToast, value); }
        // Ayuda en logros pendientes (todo opcional y desactivado): guía en vídeo con yt-dlp + mpv, y resumen con IA.
        public bool GuideVideo { get => guideVideo; set => SetValue(ref guideVideo, value); }
        public bool GuideAi { get => guideAi; set => SetValue(ref guideAi, value); }
        // Navegador de la búsqueda de ayuda: «playnite» (por defecto; hoy es una ventana propia de Edge o Chrome, el código se conserva
        // por compatibilidad con ajustes guardados) o «system» (el del PC, con ruta propia opcional).
        public string GuideBrowser { get => guideBrowser; set => SetValue(ref guideBrowser, value == "system" ? "system" : "playnite"); }
        public string GuideBrowserPath { get => guideBrowserPath; set => SetValue(ref guideBrowserPath, value ?? ""); }

        [DontSerialize]
        public List<LangOption> GuideBrowserOptions
        {
            get
            {
                return new List<LangOption>
                {
                    new LangOption { Code = "playnite", Name = Loc.T("Ventana propia (Edge o Chrome)") },
                    new LangOption { Code = "system", Name = Loc.T("Navegador del PC") }
                };
            }
        }
        public string AiUrl { get => aiUrl; set => SetValue(ref aiUrl, value ?? ""); }
        public string YtDlpPath
        {
            get => ytDlpPath;
            set
            {
                SetValue(ref ytDlpPath, value ?? "");
                OnPropertyChanged(nameof(YtDlpStatus));
            }
        }

        [DontSerialize]
        public string YtDlpStatus
        {
            get
            {
                string found = GuideHelp.FindYtDlp(ClipPlayer.Find(mpvPath), ytDlpPath);
                return found != null
                    ? Loc.T("yt-dlp encontrado: {0}", found)
                    : Loc.T("yt-dlp no encontrado. Instálalo con «winget install yt-dlp» o elige aquí su yt-dlp.exe.");
            }
        }
        // Al abrir otro juego desde Playnite con uno ya abierto, pregunta si se cierra el anterior.
        public bool AskSwitchGame { get => askSwitchGame; set => SetValue(ref askSwitchGame, value); }
        public bool CaptureToasts { get => captureToasts; set => SetValue(ref captureToasts, value); }
        public bool AlwaysShowDownloads { get => alwaysShowDownloads; set => SetValue(ref alwaysShowDownloads, value); }
        public bool DownloadsDefault140 { get => downloadsDefault140; set => SetValue(ref downloadsDefault140, value); }
        private bool downloadsStartKey140;
        public bool DownloadsStartKey140 { get => downloadsStartKey140; set => SetValue(ref downloadsStartKey140, value); }
        // Reproductores que se pueden abrir desde el menú cuando no suena nada. Una línea por reproductor: Nombre|ruta o enlace (spotify:).
        public string MusicApps { get => musicApps; set => SetValue(ref musicApps, value ?? ""); }

        // Reproductores de la Tienda que el plugin ha visto sonando ("Nombre|shell:AppsFolder\id" por línea).
        public string LearnedMusicApps { get => learnedMusicApps; set => SetValue(ref learnedMusicApps, value ?? ""); }
        private string learnedMusicApps = "";
        // Reproductores que no se quieren ver en la lista de «Abrir música» (nombres, uno por línea).
        public string HiddenMusicApps { get => hiddenMusicApps; set => SetValue(ref hiddenMusicApps, value ?? ""); }
        private string hiddenMusicApps = "";
        // Registra en el log cuánto tardan las acciones principales (para detectar lentitud).
        public bool Diagnostics { get => diagnostics; set => SetValue(ref diagnostics, value); }
        private bool diagnostics;
        public string MusicPlayer { get => musicPlayer; set => SetValue(ref musicPlayer, value ?? ""); }
        public bool PauseGame { get => pauseGame; set => SetValue(ref pauseGame, value); }
        public bool NoPauseAntiCheat { get => noPauseAntiCheat; set => SetValue(ref noPauseAntiCheat, value); }
        public bool AutoRemoveAdmin { get => autoRemoveAdmin; set => SetValue(ref autoRemoveAdmin, value); }
        public int ElevatedMode { get => elevatedMode; set => SetValue(ref elevatedMode, value < 0 || value > 1 ? 0 : value); }
        public bool PowerMenuOutsideGame { get => powerMenuOutsideGame; set => SetValue(ref powerMenuOutsideGame, value); }
        public bool ShowBattery { get => showBattery; set => SetValue(ref showBattery, value); }
        public bool ShowLivePreview { get => showLivePreview; set => SetValue(ref showLivePreview, value); }
        public bool RememberPosition { get => rememberPosition; set => SetValue(ref rememberPosition, value); }
        public bool KeepGameInFront { get => keepGameInFront; set => SetValue(ref keepGameInFront, value); }

        // Movimiento y sonido del menú. Se pueden apagar por separado.
        public bool AnimationsEnabled { get => animationsEnabled; set => SetValue(ref animationsEnabled, value); }
        public bool SoundsEnabled { get => soundsEnabled; set => SetValue(ref soundsEnabled, value); }
        public int SoundVolume { get => soundVolume; set => SetValue(ref soundVolume, value < 0 ? 0 : value > 100 ? 100 : value); }
        public bool VibrationEnabled { get => vibrationEnabled; set => SetValue(ref vibrationEnabled, value); }

        public string CapturePreset
        {
            get => capturePreset;
            set
            {
                string old = capturePreset;
                SetValue(ref capturePreset, value);
                if (!applying && value != old)
                {
                    ApplyPreset(value);
                }
            }
        }
        public string ScreenshotKeys { get => screenshotKeys; set => SetValue(ref screenshotKeys, value); }
        public string ClipKeys { get => clipKeys; set => SetValue(ref clipKeys, value); }
        public string RecordKeys { get => recordKeys; set => SetValue(ref recordKeys, value); }
        public string GalleryKeys { get => galleryKeys; set => SetValue(ref galleryKeys, value); }

        [DontSerialize]
        public List<LangOption> PresetOptions
        {
            get
            {
                // Code = valor que se guarda (no cambia entre versiones); Name = lo que se ve, ya traducido.
                return new List<LangOption>
                {
                    new LangOption { Code = "Ninguno", Name = Loc.T("Ninguno") },
                    new LangOption { Code = "GameHQ", Name = "GameHQ" },
                    new LangOption { Code = "NVIDIA App", Name = "NVIDIA App" },
                    new LangOption { Code = "Steam", Name = "Steam" },
                    new LangOption { Code = "Xbox Game Bar", Name = "Xbox Game Bar" },
                    new LangOption { Code = "Personalizado", Name = Loc.T("Personalizado") }
                };
            }
        }

        // Atajos habituales de cada programa. Son editables: cada usuario puede haberlos cambiado.
        private void ApplyPreset(string preset)
        {
            switch (preset)
            {
                case "GameHQ":
                    ScreenshotKeys = "Ctrl+Shift+S";
                    ClipKeys = "Ctrl+Shift+E";
                    RecordKeys = "";
                    GalleryKeys = "Ctrl+Shift+G";
                    break;
                case "NVIDIA App":
                    ScreenshotKeys = "Alt+F1";
                    ClipKeys = "Alt+F10";
                    RecordKeys = "Alt+F9";
                    GalleryKeys = "";
                    break;
                case "Steam":
                    ScreenshotKeys = "F12";
                    ClipKeys = "";
                    RecordKeys = "";
                    GalleryKeys = "";
                    break;
                case "Xbox Game Bar":
                    ScreenshotKeys = "Win+Alt+PrtScn";
                    ClipKeys = "Win+Alt+G";
                    RecordKeys = "Win+Alt+R";
                    GalleryKeys = "";
                    break;
                case "Ninguno":
                    ScreenshotKeys = "";
                    ClipKeys = "";
                    RecordKeys = "";
                    GalleryKeys = "";
                    break;
            }
        }

        [DontSerialize]
        public List<string> ButtonStyleOptions { get; } = new List<string> { "Auto", "Xbox", "PlayStation", "Nintendo" };

        [DontSerialize]
        public List<string> KeyOptions { get; } = new List<string>
        {
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"
        };

        [DontSerialize]
        public int MenuVk => KeyToVk(MenuKey);

        [DontSerialize]
        public int EndVk => KeyToVk(EndKey);

        // Constructor sin parámetros: lo necesita el sistema de guardado de Playnite.
        public ConsoleOverlaySettings()
        {
        }

        public ConsoleOverlaySettings(ConsoleOverlayPlugin plugin)
        {
            this.plugin = plugin;
            ConsoleOverlaySettings saved = plugin.LoadPluginSettings<ConsoleOverlaySettings>();
            bool migrated = false;
            if (saved != null)
            {
                CopyFrom(saved);
                // 1.4.0: sin descargas, Descargas se abre con Start y la fila ya no hace falta. Una compilación previa de la 1.4.0
                // dejó «Mostrar siempre Descargas» activado a la fuerza (DownloadsDefault140); se deshace una sola vez.
                if (DownloadsDefault140 && !DownloadsStartKey140)
                {
                    AlwaysShowDownloads = false;
                    migrated = true;
                }
                if (!DownloadsStartKey140)
                {
                    DownloadsStartKey140 = true;
                    migrated = true;
                }
            }
            else
            {
                DownloadsStartKey140 = true;
            }
            RebuildRows();
            if (migrated)
            {
                try
                {
                    plugin.SavePluginSettings(this);
                }
                catch
                {
                }
            }
        }

        public static int KeyToVk(string key)
        {
            int n;
            if (!string.IsNullOrEmpty(key) && key.StartsWith("F") &&
                int.TryParse(key.Substring(1), out n) && n >= 1 && n <= 12)
            {
                return 0x6F + n;
            }
            return 0x79;
        }

        public string Combo(string key)
        {
            string s = "";
            if (UseCtrl) s += "Ctrl+";
            if (UseAlt) s += "Alt+";
            if (UseShift) s += Loc.T("Mayús") + "+";
            return s + key;
        }

        private void CopyFrom(ConsoleOverlaySettings o)
        {
            MenuKey = o.MenuKey;
            EndKey = o.EndKey;
            UseCtrl = o.UseCtrl;
            UseAlt = o.UseAlt;
            UseShift = o.UseShift;
            LongPressMs = o.LongPressMs;
            ConfirmActions = o.ConfirmActions;
            MuteGame = o.MuteGame;
            ShowBattery = o.ShowBattery;
            ShowLivePreview = o.ShowLivePreview;
            RememberPosition = o.RememberPosition;
            PowerMenuOutsideGame = o.PowerMenuOutsideGame;
            ElevatedMode = o.ElevatedMode;
            PauseGame = o.PauseGame;
            ShowMusic = o.ShowMusic;
            AlwaysShowDownloads = o.AlwaysShowDownloads;
            DownloadsDefault140 = o.DownloadsDefault140;
            DownloadsStartKey140 = o.DownloadsStartKey140;
            CaptureToasts = o.CaptureToasts;
            UnlockToast = o.UnlockToast;
            GuideVideo = o.GuideVideo;
            GuideAi = o.GuideAi;
            GuideBrowser = o.GuideBrowser;
            GuideBrowserPath = o.GuideBrowserPath ?? "";
            AiUrl = o.AiUrl ?? "";
            YtDlpPath = o.YtDlpPath ?? "";
            AskSwitchGame = o.AskSwitchGame;
            ShowRecents = o.ShowRecents;
            SkipEmulatedGames = o.SkipEmulatedGames;
            MusicPlayer = o.MusicPlayer ?? "";
            MusicApps = o.MusicApps ?? "";
            LearnedMusicApps = o.LearnedMusicApps ?? "";
            HiddenMusicApps = o.HiddenMusicApps ?? "";
            Diagnostics = o.Diagnostics;
            NoPauseAntiCheat = o.NoPauseAntiCheat;
            AutoRemoveAdmin = o.AutoRemoveAdmin;
            CaptureFolders = o.CaptureFolders ?? "";
            KeepGameInFront = o.KeepGameInFront;
            AnimationsEnabled = o.AnimationsEnabled;
            SoundsEnabled = o.SoundsEnabled;
            SoundVolume = o.SoundVolume;
            VibrationEnabled = o.VibrationEnabled;
            RestartCommand = o.RestartCommand;
            ShutdownCommand = o.ShutdownCommand;
            UseGuideButton = o.UseGuideButton;
            UseChordButton = o.UseChordButton;
            UseCloseChord = o.UseCloseChord;
            UseClipChord = o.UseClipChord;
            ClipChord = o.ClipChord;
            RecordChord = o.RecordChord;
            ScreenshotChord = o.ScreenshotChord;
            if (UseClipChord)
            {
                // Migración del interruptor antiguo.
                if (string.IsNullOrEmpty(ClipChord))
                {
                    ClipChord = "rb";
                }
                UseClipChord = false;
            }
            AchievementSource = o.AchievementSource;
            AwPort = o.AwPort;
            AwLogin = o.AwLogin ?? "";
            MpvPath = o.MpvPath ?? "";
            CheckForUpdates = o.CheckForUpdates;
            LastUpdateCheckTicks = o.LastUpdateCheckTicks;
            LastNotifiedVersion = o.LastNotifiedVersion ?? "";
            FirstRunDone = o.FirstRunDone;
            ButtonStyle = string.IsNullOrEmpty(o.ButtonStyle) ? "Auto" : o.ButtonStyle;
            Language = o.Language;
            MenuColors = o.MenuColors;
            MenuFont = o.MenuFont;
            MenuRowOrder = new List<string>(o.MenuRowOrder ?? new List<string>());
            MenuRowHidden = new List<string>(o.MenuRowHidden ?? new List<string>());
            MenuRowStyle = o.MenuRowStyle;
            MenuRowAccent = o.MenuRowAccent;
            MenuTextSize = o.MenuTextSize;
            MenuListWidth = o.MenuListWidth;
            MenuShowDesc = o.MenuShowDesc;
            MenuSeparators = o.MenuSeparators;
            MenuReducedMotion = o.MenuReducedMotion;
            applying = true;
            try
            {
                MenuProfile = o.MenuProfile;
                CapturePreset = string.IsNullOrEmpty(o.CapturePreset) ? "Ninguno" : o.CapturePreset;
                ScreenshotKeys = o.ScreenshotKeys ?? "";
                ClipKeys = o.ClipKeys ?? "";
                RecordKeys = o.RecordKeys ?? "";
                GalleryKeys = o.GalleryKeys ?? "";
            }
            finally
            {
                applying = false;
            }
            RebuildRows();
        }

        public void BeginEdit()
        {
            RebuildRows(); // los nombres se traducen al idioma actual
            editingClone = new ConsoleOverlaySettings();
            editingClone.CopyFrom(this);
        }

        public void CancelEdit()
        {
            if (editingClone != null)
            {
                CopyFrom(editingClone);
            }
        }

        public void EndEdit()
        {
            plugin.SavePluginSettings(this);
            plugin.ApplySettings();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (LongPressMs < 300 || LongPressMs > 3000)
            {
                errors.Add(Loc.T("La pulsación larga debe estar entre 300 y 3000 ms."));
            }
            if (MenuKey == EndKey)
            {
                errors.Add(Loc.T("La tecla del menú y la de finalizar juego no pueden ser la misma."));
            }
            if (!string.IsNullOrWhiteSpace(ScreenshotKeys) && !KeyChord.IsValid(ScreenshotKeys))
            {
                errors.Add(Loc.T("El atajo de captura no es válido. Ejemplo: Ctrl+Shift+S."));
            }
            if (!string.IsNullOrWhiteSpace(ClipKeys) && !KeyChord.IsValid(ClipKeys))
            {
                errors.Add(Loc.T("El atajo de guardar clip no es válido. Ejemplo: Ctrl+Shift+E."));
            }
            if (!string.IsNullOrWhiteSpace(RecordKeys) && !KeyChord.IsValid(RecordKeys))
            {
                errors.Add(Loc.T("El atajo de grabación no es válido. Ejemplo: Win+Alt+R."));
            }
            if (!string.IsNullOrWhiteSpace(GalleryKeys) && !KeyChord.IsValid(GalleryKeys))
            {
                errors.Add(Loc.T("El atajo de ver capturas no es válido. Ejemplo: Ctrl+Shift+G."));
            }
            if (string.IsNullOrWhiteSpace(RestartCommand) || string.IsNullOrWhiteSpace(ShutdownCommand))
            {
                errors.Add(Loc.T("Los comandos de reiniciar y apagar no pueden estar vacíos."));
            }
            return errors.Count == 0;
        }
    }

    // Una fila de la lista editable «Filas del menú» (casilla de visibilidad y orden).
    public sealed class MenuRowItem : ObservableObject
    {
        private readonly ConsoleOverlaySettings owner;
        private bool visible;
        public string Id { get; private set; }
        public string Name { get; private set; }
        public bool CanHide { get; private set; }

        public bool Visible
        {
            get => visible;
            set
            {
                if (visible == value)
                {
                    return;
                }
                SetValue(ref visible, value);
                owner.RowsEdited();
            }
        }

        public MenuRowItem(ConsoleOverlaySettings owner, string id, string name, bool canHide, bool visible)
        {
            this.owner = owner;
            Id = id;
            Name = name;
            CanHide = canHide;
            this.visible = visible;
        }
    }
}
