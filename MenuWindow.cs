using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;
using System.Windows.Threading;
using Playnite.SDK;

namespace ConsoleOverlay
{
    // Pregunta de confirmación (apagar, reiniciar, finalizar el juego…): tarjeta centrada con el icono de la acción, la pregunta,
    // su consecuencia y dos botones en horizontal. Las opciones siguen siendo las dos filas de siempre (0 = sí, 1 = no).
    internal sealed class ConfirmSpec
    {
        public string Glyph;      // icono de la acción
        public string Title;      // la pregunta
        public string Sub;        // qué pasará (puede ir vacío)
        public string GameName;   // juego afectado (null = no se muestra)
        public ImageSource Cover; // su carátula (null = la del juego en curso, si la hay)
        public string YesText;    // botón de la acción («Apagar»)
        public string NoText;     // botón de cancelar
    }

    internal sealed class MenuEntry
    {
        public string Glyph;
        public string Text;
        public bool Danger;
        public string Right;
        public string Desc;
        // Fila de música que solo abre un reproductor (no hay nada sonando): sin tarjeta ni control de pista.
        public bool OpenOnly;
        // Fila de música de la pantalla principal (la que cambia en el sitio entre «Abrir música» y «Música»).
        public bool MainMusic;
        // Icono propio de una aplicación y su color (filas de reproductores).
        public ImageSource Image;
        public Color? AccentColor;
        // «Logros» con el platino (o todos los trofeos): trofeo de platino grande en la insignia.
        public bool Platinum;
        public Brush PlateBrush;
        // Pantalla principal: identificador de la fila, grupo (0 juego, 1 información, 2 sistema) y fila discreta (sin nada en curso).
        public string Id;
        public int Group;
        public bool Compact = false;

        public MenuEntry(string glyph, string text)
        {
            Glyph = glyph;
            Text = text;
        }
    }

    // Un juego reciente del panel «Cambiar a».
    internal sealed class MenuRecent
    {
        public string Id;
        public string Name;
        public string When;
        public ImageSource Image;
    }

    // ----------------------------------------------------------------------
    // Ventana del menú (a pantalla completa, diseñada sobre un lienzo de
    // 1920x1080 que se escala). Se maneja con el mando, el teclado o el ratón.
    // ----------------------------------------------------------------------
    internal sealed partial class MenuWindow : Window
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static Brush Make(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        private static readonly Brush AppBadgeBrush = Make("#F01A1F2B");
        private static Brush BackBrush = Make("#0D0F14");
        private static Brush RowBrush = Make("#12151D");
        private static Brush SelBrush = Make("#F7F8FB");
        private static readonly Brush TextBrush = Make("#F2F4F8");
        private static readonly Brush SelTextBrush = Make("#0D0F14");
        private static readonly Brush ClassicDescBrush = Make("#5B6272");   // descripción sobre la fila blanca del estilo clásico
        private static Brush MutedBrush = Make("#B4BBCF");
        private static Brush PillBrush = Make("#232838");
        private static readonly Brush DangerBrush = Make("#FF8A80");
        private static Brush BadgeBrush = Make("#262C3D");
        private static Brush BadgeSelBrush = Make("#E3E6F0");
        private static readonly Color BaseDark = (Color)ColorConverter.ConvertFromString("#0D0F14");
        private Color tintDark = BaseDark;
        private Color? accent;

        private static Brush Frozen(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // Pinta el menú con el color de acento (del tema de Playnite o de la carátula). Sin acento, los colores neutros de siempre.
        private void ApplyStyle(Color? acc)
        {
            accent = acc;
            Color a = acc ?? Color.FromRgb(0x8A, 0x93, 0xB0);
            double k = acc == null ? 0 : 1;
            // El color de acento (tema o juego) ya no tiñe tanto: con temas o juegos cálidos todo acababa marrón.
            // El fondo queda casi neutro (un punto frío, como en consola) y el color solo da un matiz.
            tintDark = Palette.Mix(BaseDark, a, 0.04 * k);
            BackBrush = Frozen(tintDark);
            Color row = Palette.Mix(Color.FromRgb(0x12, 0x15, 0x1D), a, 0.12 * k);
            // Cristal: degradado vertical (más claro arriba) teñido con el acento. Es un pincel, no un efecto: no cuesta nada al dibujar.
            Color gTop = Palette.Mix(Colors.White, a, 0.12 * k);
            Color gMid = Palette.Mix(Color.FromRgb(0x12, 0x15, 0x1D), a, 0.07 * k);
            Color gBot = Palette.Mix(Color.FromRgb(0x12, 0x15, 0x1D), a, 0.11 * k);
            LinearGradientBrush glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(70, gTop.R, gTop.G, gTop.B), 0.0));
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(120, gMid.R, gMid.G, gMid.B), 0.55));
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(140, gBot.R, gBot.G, gBot.B), 1.0));
            glass.Freeze();
            RowBrush = glass;
            // Gris secundario: más claro y teñido con el acento (antes un gris azulado fijo que desentonaba en temas cálidos).
            MutedBrush = Frozen(Palette.Mix(Color.FromRgb(0xC2, 0xC8, 0xD8), a, 0.08 * k));
            PillBrush = Frozen(Palette.Mix(Color.FromRgb(0x23, 0x28, 0x38), a, 0.10 * k));
            BadgeBrush = Frozen(Palette.Mix(Color.FromRgb(0x26, 0x2C, 0x3D), a, 0.15 * k));
            BadgeSelBrush = Frozen(Palette.Mix(Color.FromRgb(0xE3, 0xE6, 0xF0), a, 0.12 * k));
            SelBrush = Frozen(Palette.Mix(Color.FromRgb(0xF7, 0xF8, 0xFB), a, 0.03 * k));
        }

        // Borde de cristal: brillante arriba y casi invisible abajo.
        private static readonly Brush GlassEdge = MakeEdge();
        private static Brush MakeEdge()
        {
            LinearGradientBrush e = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            e.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0.0));
            e.GradientStops.Add(new GradientStop(Color.FromArgb(40, 255, 255, 255), 0.5));
            e.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 1.0));
            e.Freeze();
            return e;
        }

        // Degradados de una opción con color (se calculan una vez por color).
        private static readonly Dictionary<Color, Brush> badgeGrad = new Dictionary<Color, Brush>();
        private static readonly Dictionary<Color, Brush> selGrad = new Dictionary<Color, Brush>();

        private static Color SolidColorOf(Brush b)
        {
            SolidColorBrush sb = b as SolidColorBrush;
            return sb != null ? sb.Color : Colors.Gray;
        }

        // Recuadro del icono: claro arriba, color en medio y más oscuro abajo.
        private static Brush BadgeGradient(Brush solid)
        {
            Color c = SolidColorOf(solid);
            Brush r;
            if (!badgeGrad.TryGetValue(c, out r))
            {
                LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0.2, 0), EndPoint = new Point(0.8, 1) };
                g.GradientStops.Add(new GradientStop(Palette.Mix(c, Colors.White, 0.32), 0.0));
                g.GradientStops.Add(new GradientStop(c, 0.55));
                g.GradientStops.Add(new GradientStop(Palette.Mix(c, Colors.Black, 0.22), 1.0));
                g.Freeze();
                r = g;
                badgeGrad[c] = r;
            }
            return r;
        }

        // Fila seleccionada con color: degradado del color de la acción, lo bastante oscuro para leer texto blanco.
        private static Brush SelGradient(Brush solid)
        {
            Color c = SolidColorOf(solid);
            Brush r;
            if (!selGrad.TryGetValue(c, out r))
            {
                LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                g.GradientStops.Add(new GradientStop(Palette.Mix(c, Colors.Black, 0.28), 0.0));
                g.GradientStops.Add(new GradientStop(Palette.Mix(c, Color.FromRgb(0x14, 0x17, 0x22), 0.62), 1.0));
                g.Freeze();
                r = g;
                selGrad[c] = r;
            }
            return r;
        }

        private static readonly Brush SelDescBrush = Make("#E9EEFB");
        private static readonly Brush BarWhite = Make("#F2FFFFFF");

        private List<MenuEntry> entries;
        private int cancelIndex;
        private Func<string> sessionProvider;
        private readonly Viewbox box;
        private readonly string buttonStyle;
        private readonly bool guideEnabled;
        private readonly List<Border> rows = new List<Border>();
        private readonly List<Shapes.Path> icons = new List<Shapes.Path>();
        private readonly List<TextBlock> labels = new List<TextBlock>();
        private readonly List<TextBlock> descs = new List<TextBlock>();
        private readonly List<Border> accents = new List<Border>();
        private List<AchievementItem> achAll;
        private int achFilter;
        private readonly List<UIElement> achCache = new List<UIElement>();
        private int achCacheStart = -1;
        private int achCacheEnd = -1;
        private int achCacheSel = -1;
        private StackPanel achTabs;         // pestañas Todos / Conseguidos / Pendientes (pastillas)
        private readonly List<Border> badges = new List<Border>();
        private readonly List<TextBlock> rights = new List<TextBlock>();
        private readonly Grid root;
        private readonly Image backdropImage;
        private readonly Grid pageHost;
        private DateTime shownAt = DateTime.UtcNow;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private TextBlock clockText;
        private StackPanel batteryHost;
        private List<BatteryInfo> lastBattery;
        private static List<BatteryInfo> lastBatteryAll;   // última lectura de cualquier menú: el siguiente la muestra desde el primer fotograma
        private int refreshTicks;
        // Lector de la batería del mando (null = no mostrar).
        public Func<List<BatteryInfo>> BatteryProvider;
        public static List<MenuRecent> NextRecents;   // lo lee el constructor antes de construir la primera pantalla
        public List<MenuRecent> Recents;     // juegos recientes para «Cambiar a» (null = sin panel)
        public static string NextDownload;   // texto de la píldora de descargas (lo lee el constructor)
        public string DownloadText;          // píldora de descargas arriba a la derecha (null = no se muestra)
        // Botón Start (≡ / Options / +) abre Descargas desde la pantalla principal (solo con Console Update Center instalado).
        public static bool NextDownloadsKey;
        public bool DownloadsKey;
        public static ConfirmSpec NextConfirm;   // la pantalla que se va a abrir es una pregunta de confirmación
        public ConfirmSpec ConfirmCard;
        private bool cfMode;
        private Border cfYes, cfNo;
        private TextBlock cfYesText, cfNoText;
        private Shapes.Path cfYesIcon, cfNoIcon;
        public const int DownloadsChoice = 100000;  // resultado especial: «abrir Descargas»
        public IntPtr PipSource;            // ventana del juego de la que se muestra la miniatura (0 = sin miniatura)
        public bool PipLive;                // true: el juego sigue en marcha (miniatura en directo)
        private IntPtr pipThumb;
        private int pipSrcW, pipSrcH;
        private Border pipFrame;
        private TextBlock pipLabel;
        private Border pipFallbackHost;
        public ImageSource PipFallback;     // imagen alternativa si la miniatura sale negra (última captura o fondo del juego)
        public bool PipFallbackIsCapture;
        // Último fotograma bueno del juego pausado, copiado de la pantalla cuando la miniatura sí tenía imagen. Al volver de otra
        // pantalla (Descargas, Playnite) la miniatura del juego a veces sale negra: entonces se usa esta copia en lugar de la
        // última captura. El plugin la borra al volver al juego.
        public static ImageSource GoodFrame;
        public static IntPtr GoodFrameFor;
        private bool pipFromGoodFrame;
        public Func<Tuple<ImageSource, bool>> PipFallbackLoader;   // se llama solo si hace falta (imagen, es una captura)
        private bool pipKnownBlack;
        private bool pipChecked;
        private bool pipUsingFallback;
        private DispatcherTimer pipCheckTimer;
        private int pipRectX, pipRectY, pipRectW, pipRectH;
        private bool canvasHasGame;
        private bool audioUnsupported;
        public Action<bool> ClipAudio;      // true: se está reproduciendo un clip (hay que dejar sonar a Playnite)
        private bool clipAudioOn;
        private string viewCaptionBase = "";
        private bool batteryBusy;

        // El juego tiene el foco y Windows no deja quitárselo (juego elevado): el menú se muestra encima sin pedir el foco.
        public bool NoFocus;
        private TextBlock sessionLine;
        private int selected;
        private bool achMode;
        private List<AchievementItem> ach;
        private StackPanel achPanel;
        private UIElement achSide;           // columna de la carátula en logros (se oculta con el panel de ayuda delante)
        private UIElement achHintsBar;       // ayudas de botones de la pantalla de logros (se ocultan con la guía en vídeo delante)
        private TextBlock achPos;
        private static readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>();
        private const int AchVisible = 7;
        private bool galMode;
        private List<CaptureItem> gal;
        private Grid galGrid;
        private TextBlock galPos;
        private const int GalCols = 4;
        private const int GalRows = 3;
        private static readonly Dictionary<string, ImageSource> thumbCache = new Dictionary<string, ImageSource>();
        private static readonly HashSet<string> thumbPending = new HashSet<string>();
        private Grid viewer;
        private Image viewImg;
        private ClipPlayer viewMedia;
        private TextBlock viewCaption;
        private TextBlock viewHint;
        private Border viewProgressFill;
        private StackPanel viewNoAudio;
        private static readonly Dictionary<string, string> durCache = new Dictionary<string, string>();
        private bool viewing;
        private bool mediaFailed;
        private bool mediaPlaying;
        private bool done;
        private string lastAction;
        private DateTime lastAt = DateTime.MinValue;

        public int Result = -1;

        // Quien espera la elección de la pantalla actual. La ventana no se cierra al elegir:
        // el plugin cambia el contenido con SetPage, así no hay parpadeo entre pantallas.
        public Action<int> OnChosen;

        public MenuWindow(string title, string message, List<MenuEntry> entries, int defaultIndex, int cancelIndex,
                          ImageSource cover, ImageSource backdrop, Func<string> sessionProvider, string totalText,
                          string buttonStyle, bool guideEnabled, Color? accent = null, FontFamily themeFont = null)
        {
            ApplyStyle(accent);
            if (themeFont != null)
            {
                FontFamily = themeFont; // los textos heredan la tipografía del tema de Playnite
            }
            Recents = NextRecents;
            NextRecents = null;
            DownloadText = NextDownload;
            NextDownload = null;
            DownloadsKey = NextDownloadsKey;
            NextDownloadsKey = false;
            ConfirmCard = NextConfirm;
            NextConfirm = null;
            quietOpen = NextQuiet;
            NextQuiet = false;
            this.entries = entries;
            this.cancelIndex = cancelIndex;
            this.sessionProvider = sessionProvider;
            this.buttonStyle = buttonStyle;
            this.guideEnabled = guideEnabled;
            selected = Math.Max(0, Math.Min(defaultIndex, entries.Count - 1));

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = BackBrush;
            WindowStartupLocation = WindowStartupLocation.Manual;
            // Nace fuera de pantalla y entra cuando ya está pintada (ver Reveal): así no se ve un fondo liso mientras se prepara.
            Left = -20000;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            root = new Grid { Width = 1920, Height = 1080, Background = BackBrush, ClipToBounds = true };
            // Fondo: la imagen del juego muy difuminada (se guarda en caché: se dibuja una sola vez), un tinte oscuro del color
            // de acento, un resplandor suave del mismo color arriba a la derecha y una sombra abajo para leer las ayudas.
            backdropImage = new Image
            {
                Stretch = Stretch.UniformToFill,
                Opacity = 1.0,
                Margin = new Thickness(-40),
                Effect = new System.Windows.Media.Effects.BlurEffect
                {
                    // Desenfoque ligero: se reconoce el arte del juego (más nítido y con su color), pero no compite con el texto.
                    Radius = 10,
                    KernelType = System.Windows.Media.Effects.KernelType.Gaussian,
                    RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                },
                CacheMode = new BitmapCache()
            };
            RenderOptions.SetBitmapScalingMode(backdropImage, BitmapScalingMode.Linear);
            backdropShift = new TranslateTransform(0, 0);
            backdropImage.RenderTransform = backdropShift;
            root.Children.Add(backdropImage);
            Color td = tintDark;
            LinearGradientBrush shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            // Velo oscuro: más denso a la izquierda (tarjetas) y a la derecha (lista), más ligero en el centro, donde luce el arte.
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(200, td.R, td.G, td.B), 0.0));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(120, td.R, td.G, td.B), 0.48));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(205, td.R, td.G, td.B), 0.82));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(215, td.R, td.G, td.B), 1.0));
            shade.Freeze();
            root.Children.Add(new Border { Background = shade });
            if (accent != null)
            {
                Color ac = accent.Value;
                RadialGradientBrush glow = new RadialGradientBrush
                {
                    Center = new Point(0.86, 0.18),
                    GradientOrigin = new Point(0.86, 0.18),
                    RadiusX = 0.62,
                    RadiusY = 0.85
                };
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(55, ac.R, ac.G, ac.B), 0.0));
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, ac.R, ac.G, ac.B), 1.0));
                glow.Freeze();
                root.Children.Add(new Border { Background = glow, IsHitTestVisible = false });
            }
            // El foco de luz que seguía a la selección se ha quitado (se notaba como un brillo raro y animaba un degradado a pantalla completa).
            LinearGradientBrush floor = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            floor.GradientStops.Add(new GradientStop(Color.FromArgb(0, td.R, td.G, td.B), 0.62));
            floor.GradientStops.Add(new GradientStop(Color.FromArgb(235, td.R, td.G, td.B), 1.0));
            floor.Freeze();
            root.Children.Add(new Border { Background = floor, IsHitTestVisible = false });
            pageHost = new Grid();
            root.Children.Add(pageHost);
            SetBackdrop(backdrop);
            pageHost.Children.Add(BuildCanvas(title, message, cover, totalText, buttonStyle, guideEnabled));
            BuildViewer();
            BuildAchDetail();
            BuildAchGuide();
            BuildGuideVideo();
            BuildDeleteDialog();

            box = new Viewbox { Stretch = Stretch.Uniform };
            box.Child = root;
            Content = box;

            // Aparición suave solo al abrir el menú (no al cambiar de pantalla).
            // Al volver de Descargas el menú entra sin fundido: se pinta ya opaco fuera de pantalla (si no, el primer fotograma en
            // pantalla sería el fondo liso y se notaría un parpadeo).
            root.Opacity = quietOpen ? 1 : 0;
            Loaded += (s, e) =>
            {
                // La miniatura del juego se prepara antes del primer pintado: así entra con el menú y no un instante después.
                try
                {
                    UpdatePip();
                }
                catch
                {
                }
                // Red de seguridad: si el primer fotograma no llegara, el menú entra igualmente.
                DispatcherTimer safety = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                safety.Tick += (s2, e2) =>
                {
                    safety.Stop();
                    Reveal();
                };
                safety.Start();
            };

            PreviewKeyDown += OnKeyDown;
            PreviewMouseMove += OnRealMouseMove;
            Deactivated += OnMenuDeactivated;
            Activated += OnMenuActivated;
            ContentRendered += OnRendered;
            Closed += (s, e) =>
            {
                timer.Stop();
                try
                {
                    MusicWatcher.Instance.Changed -= OnMusicChanged;
                }
                catch
                {
                }
                HidePip();
                CloseViewer();
                Action<int> h = OnChosen;
                if (h != null)
                {
                    try
                    {
                        h(-1);
                    }
                    catch
                    {
                    }
                }
            };

            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += (s, e) => RefreshTexts();
            timer.Start();
            RefreshTexts();
            UpdateSelection();
        }

        private bool revealed;
        public bool IsRevealed { get { return revealed; } }   // el menú ya está en pantalla (no solo creado fuera de ella)
        // El menú vuelve de otra pantalla (Descargas) y debajo ya se ve una imagen fija de él: entra sin fundido ni sonido.
        public static bool NextQuiet;
        private readonly bool quietOpen;

        // Mueve la ventana (ya pintada) a la pantalla y empieza el fundido de entrada.
        private void Reveal()
        {
            if (revealed)
            {
                return;
            }
            revealed = true;
            Left = 0;
            Top = 0;
            if (quietOpen)
            {
                root.Opacity = 1;
                return;
            }
            UiFeedback.Play(UiFeedback.Kind.Open);
            if (!UiFeedback.Animations)
            {
                root.Opacity = 1;
                return;
            }
            root.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        // Cierre con animación: el menú se desvanece y entonces se cierra la ventana (solo opacidad: es lo más barato).
        public void CloseAnimated()
        {
            try
            {
                if (closing)
                {
                    return;
                }
                closing = true;
                if (!UiFeedback.Animations)
                {
                    Close();
                    return;
                }
                DoubleAnimation fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                fade.Completed += (s, e) =>
                {
                    try
                    {
                        Close();
                    }
                    catch
                    {
                    }
                };
                root.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            catch
            {
                Close();
            }
        }

        private bool closing;

        private DateTime lastMouseMoveAt = DateTime.MinValue;
        private Point lastMousePos = new Point(-1, -1);

        private void OnRealMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - lastMousePos.X) + Math.Abs(p.Y - lastMousePos.Y) >= 3)
            {
                lastMousePos = p;
                lastMouseMoveAt = DateTime.UtcNow;
            }
        }

        // Cambia el contenido de la ventana (otra pantalla del menú) sin cerrarla.
        public void SetPage(string title, string message, List<MenuEntry> newEntries, int defaultIndex, int newCancelIndex,
                            ImageSource cover, ImageSource backdrop, Func<string> newSessionProvider, string totalText)
        {
            achMode = false;
            ach = null;
            galMode = false;
            CloseViewer();
            entries = newEntries;
            cancelIndex = newCancelIndex;
            sessionProvider = newSessionProvider;
            rows.Clear();
            descs.Clear();
            accents.Clear();
            icons.Clear();
            labels.Clear();
            badges.Clear();
            rights.Clear();
            selected = Math.Max(0, Math.Min(defaultIndex, entries.Count - 1));
            done = false;
            lastAction = null;
            shownAt = DateTime.UtcNow;
            if (backdrop != null)
            {
                SetBackdrop(backdrop);
            }
            pageHost.Children.Clear();
            pageSlide = true;
            pageHost.Children.Add(BuildCanvas(title, message, cover, totalText, buttonStyle, guideEnabled));
            RefreshTexts();
            UpdateSelection();
            HidePip();
            Dispatcher.BeginInvoke(new Action(UpdatePip), DispatcherPriority.Loaded);
        }

        // Parte derecha de la cabecera: batería del mando (si hay) y hora.
        private UIElement BuildHeaderRight()
        {
            StackPanel p = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            batteryHost = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 40, 0),
                Visibility = Visibility.Collapsed
            };
            clockText = new TextBlock
            {
                FontSize = 40,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrEmpty(DownloadText))
            {
                // Píldora informativa de descargas (Console Update Center): visible mientras hay algo descargándose.
                StackPanel dp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                dp.Children.Add(SmallIcon("download", Make("#38BDF8"), 30));
                dp.Children.Add(new TextBlock
                {
                    Text = DownloadText,
                    FontSize = 22,
                    Foreground = TextBrush,
                    Margin = new Thickness(10, 0, 0, 0),
                    MaxWidth = 560,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                p.Children.Add(new Border
                {
                    Background = Make("#240EA5E9"),
                    BorderBrush = Make("#660EA5E9"),
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(30),
                    Padding = new Thickness(14, 4, 18, 4),
                    Margin = new Thickness(0, 0, 36, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = dp
                });
            }
            p.Children.Add(batteryHost);
            p.Children.Add(clockText);
            ShowBattery(lastBattery ?? lastBatteryAll);
            return p;
        }

        private UIElement SmallIcon(string key, Brush stroke, double size)
        {
            Shapes.Path path = MakeIcon(key);
            path.Stroke = stroke;
            return new Viewbox
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas { Width = 24, Height = 24, Children = { path } }
            };
        }

        // Color de cada mando según su posición (como los LED de jugador de una consola): 1 azul, 2 rojo, 3 verde, 4 amarillo.
        private static readonly string[] PadColors = { "5AA2FF", "FF6B6B", "4FDC95", "FFC857" };

        private static readonly Brush OkBrush = Make("#7DDC9A");
        private static readonly Brush MidBrush = Make("#FFD479");

        private void ShowBattery(List<BatteryInfo> list)
        {
            lastBattery = list;
            lastBatteryAll = list;
            if (batteryHost == null)
            {
                return;
            }
            batteryHost.Children.Clear();
            if (list == null || list.Count == 0)
            {
                batteryHost.Visibility = Visibility.Collapsed;
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                BatteryInfo b = list[i];
                StackPanel one = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                string key = b.Wired ? "battery-charging" : (b.Level >= 3 ? "battery-full" : (b.Level == 2 ? "battery-medium" : (b.Level == 1 ? "battery-low" : "battery")));
                Brush color = b.Wired ? OkBrush : (b.Level <= 1 ? DangerBrush : (b.Level == 2 ? MidBrush : OkBrush));
                // Cada mando lleva su color (mando y número) y una pastilla suave de ese color, también con uno solo;
                // la batería y el porcentaje mantienen el color del nivel.
                string padHex = PadColors[Math.Max(0, b.Index - 1) % PadColors.Length];
                Brush padBrush = Make("#" + padHex);
                one.Children.Add(SmallIcon("gamepad-2", padBrush, 34));
                {
                    one.Children.Add(new TextBlock
                    {
                        Text = Math.Max(1, b.Index).ToString(),
                        FontSize = 24,
                        FontWeight = FontWeights.Bold,
                        Foreground = padBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(4, 0, 0, 0)
                    });
                }
                UIElement bat = SmallIcon(key, color, 40);
                ((FrameworkElement)bat).Margin = new Thickness(10, 0, 0, 0);
                one.Children.Add(bat);
                string txt;
                if (b.Percent >= 0)
                {
                    txt = b.Percent + " %";
                }
                else
                {
                    txt = b.Level >= 3 ? ">70 %" : (b.Level == 2 ? "~45 %" : (b.Level == 1 ? "~15 %" : "<5 %"));
                }
                if (b.Wired)
                {
                    txt = ""; // enchufado: solo el rayo (el porcentaje que informan muchos mandos al cargar no es fiable)
                }
                one.Children.Add(new TextBlock
                {
                    Text = txt,
                    FontSize = 26,
                    Foreground = color,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                });
                Border pill = new Border
                {
                    Background = Make("#22" + padHex),
                    BorderBrush = Make("#66" + padHex),
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(30),
                    Padding = new Thickness(12, 4, 18, 4),
                    Margin = new Thickness(i == 0 ? 0 : 20, 0, 0, 0),
                    Child = one
                };
                batteryHost.Children.Add(pill);
            }
            batteryHost.Visibility = Visibility.Visible;
        }

        private void SetBackdrop(ImageSource backdrop)
        {
            if (backdrop != null && !ReferenceEquals(backdropKey, backdrop))
            {
                backdropKey = backdrop;
                backdropImage.Source = Desaturate(backdrop);
            }
        }

        private ImageSource backdropKey;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, ImageSource> desatCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, ImageSource>();

        // Fondo del juego con algo menos de color (80 %): conserva su ambiente sin teñir todo el menú de un tono.
        // Se trabaja una vez sobre una copia de hasta 1920 px de ancho y se guarda en caché.
        private static ImageSource Desaturate(ImageSource src)
        {
            try
            {
                ImageSource done;
                if (desatCache.TryGetValue(src, out done))
                {
                    return done;
                }
                BitmapSource bs = src as BitmapSource;
                if (bs == null || bs.PixelWidth < 2 || bs.PixelHeight < 2)
                {
                    return src;
                }
                double scale = Math.Min(1.0, 1920.0 / bs.PixelWidth);
                BitmapSource small = scale < 1.0 ? new TransformedBitmap(bs, new ScaleTransform(scale, scale)) : bs;
                FormatConvertedBitmap bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
                byte[] px = new byte[stride * h];
                bgra.CopyPixels(px, stride, 0);
                for (int i = 0; i < px.Length; i += 4)
                {
                    int b = px[i], g = px[i + 1], r = px[i + 2];
                    int y = (r * 299 + g * 587 + b * 114) / 1000;
                    // 80 % del color original: conserva el ambiente del juego sin teñir de un solo tono todo el menú.
                    px[i] = (byte)((b * 4 + y) / 5);
                    px[i + 1] = (byte)((g * 4 + y) / 5);
                    px[i + 2] = (byte)((r * 4 + y) / 5);
                }
                WriteableBitmap wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                wb.WritePixels(new Int32Rect(0, 0, w, h), px, stride, 0);
                wb.Freeze();
                desatCache.Add(src, wb);
                return wb;
            }
            catch (Exception ex)
            {
                logger.Info("Fondo: no se pudo suavizar el color (" + ex.Message + ")");
                return src;
            }
        }

        // Tarjeta de la miniatura: a la derecha de la lista, con un margen amplio respecto a los botones.
        private const double PipX = 104, PipY = 443, PipW = 384, PipH = 216;
        // Tamaño grande (mismo ancho que la tarjeta del juego): solo cuando debajo no hay tarjeta de música ni panel «Cambiar a».
        private const double PipBigX = 96, PipBigY = 431, PipBigW = 700, PipBigH = 394;
        private double pipX = PipX, pipY = PipY, pipW = PipW, pipH = PipH; // hueco actual de la miniatura (se anima)
        private double pipFromX, pipFromY, pipFromW, pipFromH;
        private bool pipIsBig;
        private DispatcherTimer pipSizeTimer;
        private DateTime pipSizeStart;
        private const double PipSizeMs = 280;

        private bool PipShouldBeBig()
        {
            return canvasHasGame && pipFrame != null &&
                   !(recPanel != null && recPanel.Visibility == Visibility.Visible) &&
                   !(musicCard != null && musicCard.Visibility == Visibility.Visible);
        }

        // Coloca el marco, la imagen alternativa, el rótulo y la miniatura de Windows en el hueco actual.
        private void LayoutPip()
        {
            if (pipFrame == null)
            {
                return;
            }
            pipFrame.Width = pipW + 16;
            pipFrame.Height = pipH + 16;
            pipFrame.Margin = new Thickness(pipX - 8, pipY - 8, 0, 0);
            if (pipFallbackHost != null)
            {
                pipFallbackHost.Width = pipW;
                pipFallbackHost.Height = pipH;
                pipFallbackHost.Margin = new Thickness(pipX, pipY, 0, 0);
            }
            if (pipLabel != null)
            {
                // Pequeña: el rótulo va a la derecha. Grande: debajo, en pequeño.
                pipLabel.FontSize = pipIsBig ? 18 : 20;
                pipLabel.Margin = pipIsBig
                    ? new Thickness(pipX + 6, pipY + pipH + 14, 0, 0)
                    : new Thickness(pipX + pipW + 30, pipY + pipH / 2 - 14, 0, 0);
            }
            try
            {
                PlacePipThumb();
            }
            catch
            {
            }
        }

        private void PlacePipThumb()
        {
            if (pipThumb == IntPtr.Zero || pipSrcW <= 0 || pipSrcH <= 0)
            {
                return;
            }
            double scale = Math.Min(pipW / pipSrcW, pipH / pipSrcH);
            double w = pipSrcW * scale, hh = pipSrcH * scale;
            double x = pipX + (pipW - w) / 2, y = pipY + (pipH - hh) / 2;
            Point tl = root.TransformToVisual(this).Transform(new Point(x, y));
            Point br = root.TransformToVisual(this).Transform(new Point(x + w, y + hh));
            PresentationSource ps = PresentationSource.FromVisual(this);
            double sx = ps != null ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy = ps != null ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            pipRectX = (int)Math.Round(tl.X * sx);
            pipRectY = (int)Math.Round(tl.Y * sy);
            pipRectW = (int)Math.Round(br.X * sx) - pipRectX;
            pipRectH = (int)Math.Round(br.Y * sy) - pipRectY;
            DwmThumb.Place(pipThumb, pipRectX, pipRectY, pipRectX + pipRectW, pipRectY + pipRectH, true);
        }

        // Elige el tamaño de la miniatura según lo que haya debajo y pasa de uno a otro con una animación suave
        // (crece y encoge desde su esquina, con frenado al final). Sin animaciones, cambia de golpe.
        private void UpdatePipSize(bool animate)
        {
            try
            {
                if (pipFrame == null)
                {
                    return;
                }
                bool big = PipShouldBeBig();
                if (big == pipIsBig && animate)
                {
                    return;
                }
                pipIsBig = big;
                double tx = big ? PipBigX : PipX, ty = big ? PipBigY : PipY, tw = big ? PipBigW : PipW, th = big ? PipBigH : PipH;
                if (!animate || !UiFeedback.Animations || MenuLook.Reduced || achMode || galMode || pipFrame.Visibility != Visibility.Visible)
                {
                    if (pipSizeTimer != null)
                    {
                        pipSizeTimer.Stop();
                    }
                    pipX = tx; pipY = ty; pipW = tw; pipH = th;
                    LayoutPip();
                    EnsurePipLabelShown();
                    return;
                }
                pipFromX = pipX; pipFromY = pipY; pipFromW = pipW; pipFromH = pipH;
                pipSizeStart = DateTime.UtcNow;
                if (pipLabel != null)
                {
                    // El rótulo cambia de sitio: se desvanece y vuelve a aparecer al terminar.
                    pipLabel.BeginAnimation(UIElement.OpacityProperty, null);
                    pipLabel.Opacity = 0;
                }
                if (pipSizeTimer == null)
                {
                    pipSizeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
                    pipSizeTimer.Tick += (s2, e2) => PipSizeTick();
                }
                pipSizeTimer.Start();
            }
            catch (Exception ex)
            {
                logger.Info("Miniatura: no se pudo cambiar de tamaño: " + ex.Message);
            }
        }

        // Si no hay un cambio de tamaño en curso, el rótulo tiene que verse entero. (Al volver de otra pantalla podía quedarse
        // transparente: el fundido de un cambio de tamaño anterior no llegaba a terminar en el rótulo nuevo.)
        private void EnsurePipLabelShown()
        {
            if (pipLabel == null || (pipSizeTimer != null && pipSizeTimer.IsEnabled))
            {
                return;
            }
            pipLabel.BeginAnimation(UIElement.OpacityProperty, null);
            pipLabel.Opacity = 1;
        }

        private void PipSizeTick()
        {
            double tx = pipIsBig ? PipBigX : PipX, ty = pipIsBig ? PipBigY : PipY, tw = pipIsBig ? PipBigW : PipW, th = pipIsBig ? PipBigH : PipH;
            double k = Math.Min(1.0, (DateTime.UtcNow - pipSizeStart).TotalMilliseconds / PipSizeMs);
            double e = 1 - Math.Pow(1 - k, 3); // frenado suave al final
            pipX = pipFromX + (tx - pipFromX) * e;
            pipY = pipFromY + (ty - pipFromY) * e;
            pipW = pipFromW + (tw - pipFromW) * e;
            pipH = pipFromH + (th - pipFromH) * e;
            LayoutPip();
            if (k >= 1.0)
            {
                pipSizeTimer.Stop();
                if (pipLabel != null)
                {
                    pipLabel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
                }
            }
        }

        // Miniatura del juego: la compone Windows (DWM) sobre este hueco. Casi no usa CPU ni GPU.
        private void UpdatePip()
        {
            try
            {
                bool want = PipSource != IntPtr.Zero && pipFrame != null && canvasHasGame && !galMode && !achMode && !viewing && !done;
                if (!want)
                {
                    HidePip();
                    return;
                }
                if (!PipLive && !pipUsingFallback && GoodFrame != null && GoodFrameFor == PipSource)
                {
                    // El juego sigue pausado desde la última vez: su imagen no ha cambiado y la copia está a la vista al instante.
                    UseGoodFrame();
                }
                if (pipKnownBlack || pipUsingFallback)
                {
                    ShowPipFallback();
                    return;
                }
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero)
                {
                    return;
                }
                if (pipThumb == IntPtr.Zero)
                {
                    pipThumb = DwmThumb.Register(h, PipSource, out pipSrcW, out pipSrcH);
                    if (pipThumb == IntPtr.Zero)
                    {
                        logger.Info("Miniatura del juego: no disponible para esta ventana.");
                        PipSource = IntPtr.Zero;
                        pipKnownBlack = true;
                        ShowPipFallback();
                        return;
                    }
                    logger.Info("Miniatura del juego: " + pipSrcW + "x" + pipSrcH + (PipLive ? " (en directo)" : " (juego pausado)"));
                }
                PlacePipThumb();
                pipFrame.Visibility = Visibility.Visible;
                pipFallbackHost.Visibility = Visibility.Collapsed;
                SetPipLabel(PipLive ? Loc.T("● En directo") : Loc.T("Último fotograma"), PipLive ? OkBrush : MutedBrush);
                if (!pipChecked)
                {
                    // Algunos juegos (pantalla completa exclusiva, protección de contenido) no dejan ver su imagen y la
                    // miniatura sale negra: pasado un momento se comprueba lo que se ve y, si es negro, se usa otra imagen.
                    pipChecked = true;
                    if (pipCheckTimer == null)
                    {
                        pipCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                        pipCheckTimer.Tick += (s2, e2) =>
                        {
                            pipCheckTimer.Stop();
                            CheckPipBlack();
                        };
                    }
                    pipCheckTimer.Stop();
                    pipCheckTimer.Start();
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "No se pudo mostrar la miniatura del juego");
            }
        }

        private void SetPipLabel(string text, Brush color)
        {
            if (pipLabel == null)
            {
                return;
            }
            pipLabel.Text = text;
            pipLabel.Foreground = color;
            pipLabel.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            EnsurePipLabelShown();
        }

        // Mira, en la pantalla, la zona donde Windows dibuja la miniatura (es lo que ve el usuario).
        private void CheckPipBlack()
        {
            try
            {
                if (pipThumb == IntPtr.Zero || pipKnownBlack || done || pipRectW < 16 || pipRectH < 16)
                {
                    return;
                }
                Point o = PointToScreen(new Point(0, 0));
                bool black = RegionIsBlack((int)Math.Round(o.X) + pipRectX, (int)Math.Round(o.Y) + pipRectY, pipRectW, pipRectH);
                logger.Info("Miniatura del juego: " + (black ? "se ve negra; se usa otra imagen" : "con imagen"));
                if (!black && !PipLive)
                {
                    ImageSource copy = GrabRegion((int)Math.Round(o.X) + pipRectX, (int)Math.Round(o.Y) + pipRectY, pipRectW, pipRectH);
                    if (copy != null)
                    {
                        GoodFrame = copy;
                        GoodFrameFor = PipSource;
                    }
                }
                if (black && GoodFrame != null && GoodFrameFor == PipSource)
                {
                    UseGoodFrame();
                }
                if (black)
                {
                    pipKnownBlack = true;
                    HidePipThumb();
                    ShowPipFallback();
                }
            }
            catch (Exception ex)
            {
                logger.Info("No se pudo comprobar la miniatura: " + ex.Message);
            }
        }

        private void UseGoodFrame()
        {
            PipFallback = GoodFrame;
            PipFallbackIsCapture = false;
            PipFallbackLoader = null;
            pipFromGoodFrame = true;
            pipKnownBlack = true;
            HidePipThumb();
        }

        // Copia reducida de toda la pantalla (lo que se ve del juego en el instante de pulsar el botón, antes de que aparezca
        // ninguna ventana del plugin). La reducción la hace Windows al copiar (StretchBlt), así que es rápida aunque la pantalla
        // sea 4K, y no usa el hilo de la interfaz. Null si se ve negra (juegos que no dejan copiar su imagen): entonces se usa
        // la miniatura en directo de Windows.
        public static ImageSource GrabScreenFrame()
        {
            IntPtr screen = IntPtr.Zero;
            try
            {
                int sw = NativeMethods.ScreenWidth(), sh = NativeMethods.ScreenHeight();
                if (sw < 64 || sh < 64)
                {
                    return null;
                }
                double k = Math.Min(1.0, 1600.0 / sw);
                int dw = Math.Max(1, (int)Math.Round(sw * k)), dh = Math.Max(1, (int)Math.Round(sh * k));
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(dw, dh, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    screen = NativeMethods.GetDC(IntPtr.Zero);
                    if (screen == IntPtr.Zero)
                    {
                        return null;
                    }
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            NativeMethods.SetStretchBltMode(hdc, 4); // HALFTONE: reducción suave
                            NativeMethods.StretchBlt(hdc, 0, 0, dw, dh, screen, 0, 0, sw, sh, 0x00CC0020);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                    }
                    System.Drawing.Imaging.BitmapData d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, dw, dh),
                        System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    try
                    {
                        byte[] buf = new byte[d.Stride * dh];
                        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                        int total = 0, bright = 0;
                        for (int row = 0; row < dh; row += 4)
                        {
                            int line = row * d.Stride;
                            for (int col = 0; col < dw; col += 4)
                            {
                                int i = line + col * 4;
                                total++;
                                if (Math.Max(buf[i], Math.Max(buf[i + 1], buf[i + 2])) > 28)
                                {
                                    bright++;
                                }
                            }
                        }
                        if (total == 0 || bright < total * 0.004)
                        {
                            return null;
                        }
                        BitmapSource src = BitmapSource.Create(dw, dh, 96, 96, PixelFormats.Bgr32, null, buf, d.Stride);
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        bmp.UnlockBits(d);
                    }
                }
            }
            catch
            {
                return null;
            }
            finally
            {
                if (screen != IntPtr.Zero)
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, screen);
                }
            }
        }

        // Copia de la pantalla de una zona (lo que se ve en la miniatura).
        private static ImageSource GrabRegion(int x, int y, int w, int h)
        {
            try
            {
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
                    }
                    System.Drawing.Imaging.BitmapData d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h),
                        System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try
                    {
                        BitmapSource src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, d.Scan0, d.Stride * h, d.Stride);
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        bmp.UnlockBits(d);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool RegionIsBlack(int x, int y, int w, int h)
        {
            using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
                }
                System.Drawing.Imaging.BitmapData d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    byte[] buf = new byte[d.Stride * h];
                    System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
                    int total = 0, bright = 0;
                    for (int row = 0; row < h; row += 2)
                    {
                        int line = row * d.Stride;
                        for (int col = 0; col < w; col += 2)
                        {
                            int i = line + col * 4;
                            int max = Math.Max(buf[i], Math.Max(buf[i + 1], buf[i + 2]));
                            total++;
                            if (max > 28)
                            {
                                bright++;
                            }
                        }
                    }
                    return total > 0 && bright < total * 0.004;
                }
                finally
                {
                    bmp.UnlockBits(d);
                }
            }
        }

        // Imagen alternativa en el hueco de la miniatura: última captura del juego o, si no hay, su fondo.
        private void ShowPipFallback()
        {
            if (pipFrame == null || pipFallbackHost == null)
            {
                return;
            }
            if (PipFallback == null && PipFallbackLoader != null)
            {
                try
                {
                    Tuple<ImageSource, bool> r = PipFallbackLoader();
                    PipFallbackLoader = null;
                    if (r != null)
                    {
                        PipFallback = r.Item1;
                        PipFallbackIsCapture = r.Item2;
                    }
                }
                catch (Exception ex)
                {
                    logger.Info("No se pudo cargar la imagen alternativa de la miniatura: " + ex.Message);
                }
            }
            if (PipFallback == null)
            {
                pipFrame.Visibility = Visibility.Collapsed;
                pipFallbackHost.Visibility = Visibility.Collapsed;
                SetPipLabel("", MutedBrush);
                return;
            }
            pipUsingFallback = true;
            ImageBrush ib = new ImageBrush(PipFallback) { Stretch = Stretch.UniformToFill };
            ib.Freeze();
            pipFallbackHost.Background = ib;
            pipFrame.Visibility = Visibility.Visible;
            pipFallbackHost.Visibility = Visibility.Visible;
            SetPipLabel(pipFromGoodFrame ? Loc.T("Último fotograma") : (PipFallbackIsCapture ? Loc.T("Última captura") : ""), MutedBrush);
        }

        private void HidePipThumb()
        {
            if (pipThumb != IntPtr.Zero)
            {
                DwmThumb.Unregister(pipThumb);
                pipThumb = IntPtr.Zero;
            }
        }

        private void HidePip()
        {
            HidePipThumb();
            if (pipCheckTimer != null)
            {
                pipCheckTimer.Stop();
            }
            pipChecked = false;
            if (pipFrame != null)
            {
                pipFrame.Visibility = Visibility.Collapsed;
            }
            if (pipFallbackHost != null)
            {
                pipFallbackHost.Visibility = Visibility.Collapsed;
            }
            if (pipLabel != null)
            {
                pipLabel.Visibility = Visibility.Collapsed;
            }
        }

        private Grid BuildCanvas(string title, string message, ImageSource cover, string totalText,
                                 string buttonStyle, bool guideEnabled)
        {
            bool hasGame = title != null;
            coverShift = null;

            Grid canvas = new Grid { Width = 1920, Height = 1080 };
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });

            // Cabecera: nombre y hora.
            Grid header = new Grid { Margin = new Thickness(96, 34, 96, 0) };
            TextBlock brand = new TextBlock
            {
                Text = "", // sin marca: la cabecera solo muestra la hora y el estado del mando
                FontSize = 24,
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(brand);
            header.Children.Add(BuildHeaderRight());
            Grid.SetRow(header, 0);
            canvas.Children.Add(header);

            // Cuerpo: solo la lista, a la derecha (la tarjeta del juego, «Cambiar a» y la miniatura van en la columna izquierda).
            Grid body = new Grid { Margin = hasGame ? new Thickness(0, 0, 96, 0) : new Thickness(120, 0, 120, 0) };
            Grid.SetRow(body, 1);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Las pantallas con un texto largo encima de las filas (p. ej. Energía) mantienen el ancho de siempre.
            listW = !string.IsNullOrEmpty(message) ? Math.Max(640, MenuLook.ListWidth) : MenuLook.ListWidth;
            StackPanel right = new StackPanel
            {
                VerticalAlignment = hasGame ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = hasGame ? new Thickness(0, 6, 0, 0) : new Thickness(0),
                Width = listW,
                HorizontalAlignment = hasGame ? HorizontalAlignment.Right : HorizontalAlignment.Center
            };
            if (!string.IsNullOrEmpty(message))
            {
                right.Children.Add(new TextBlock
                {
                    Text = message,
                    FontSize = 26,
                    Foreground = TextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 28)
                });
            }
            listHost = new Canvas { Width = listW };
            listPill = null;
            for (int i = 0; i < entries.Count; i++)
            {
                listHost.Children.Add(BuildRow(i));
            }
            if (MenuLook.Minimal && entries.Count > 0)
            {
                // La «píldora» de la selección: una sola, que se desliza de una fila a otra por detrás de las filas.
                listPill = new Border
                {
                    Width = listW,
                    CornerRadius = new CornerRadius(20),
                    BorderThickness = new Thickness(1),
                    BorderBrush = GlassEdge,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0, 0.5),
                    RenderTransform = new ScaleTransform(1, 1)
                };
                listHost.Children.Insert(0, listPill);
            }
            double listH = ListMaxHeight();
            listHost.Height = listH;
            LayoutRows(false);
            right.Children.Add(listHost);
            // Con muchas filas (música, administrador...) la lista no cabe: se reduce lo justo para que se vean todas enteras,
            // dejando un margen libre entre la última fila y las ayudas de botones de abajo.
            double need = listH + (string.IsNullOrEmpty(message) ? 0 : 90) + 10;
            if (need > 760)
            {
                double k = Math.Max(0.55, 760 / need);
                right.LayoutTransform = new ScaleTransform(k, k);
            }
            spotInit = false;
            if (pageSlide && UiFeedback.Animations && !MenuLook.Reduced)
            {
                // Cambio de pantalla: la lista nueva entra deslizándose desde la derecha.
                TranslateTransform slide = new TranslateTransform(44, 0);
                right.RenderTransform = slide;
                slide.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(44, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            pageSlide = false;
            if (quietOpen && !revealed)
            {
                // Vuelve de Descargas: las filas ya están en su sitio (debajo se ve la imagen fija del mismo menú).
                foreach (Border r in rows)
                {
                    r.Opacity = 1;
                }
                if (listPill != null)
                {
                    listPill.Opacity = 1;
                }
            }
            else
            {
                AnimateRowsIn();
            }
            Grid.SetColumn(right, 0);
            body.Children.Add(right);
            canvas.Children.Add(body);
            if (hasGame)
            {
                canvas.Children.Add(BuildInfoCard(title, cover, totalText));
            }
            cfMode = ConfirmCard != null && entries.Count == 2;
            if (cfMode)
            {
                // Las dos filas siguen existiendo (no se ven): la tarjeta solo las dibuja de otra forma.
                right.Opacity = 0;
                right.IsHitTestVisible = false;
                UIElement card = BuildConfirmCard(cover);
                Grid.SetRowSpan(card, 3);
                canvas.Children.Add(card);
            }

            canvasHasGame = hasGame;
            if (pipSizeTimer != null)
            {
                pipSizeTimer.Stop();
            }
            if (pipLabel != null)
            {
                pipLabel.BeginAnimation(UIElement.OpacityProperty, null);
            }
            pipIsBig = false;
            pipX = PipX; pipY = PipY; pipW = PipW; pipH = PipH;
            pipFrame = null;
            pipLabel = null;
            pipFallbackHost = null;
            if (hasGame)
            {
                // Tarjeta de la miniatura del juego (a la derecha de la lista). La imagen la dibuja Windows encima.
                pipFrame = new Border
                {
                    Width = PipW + 16,
                    Height = PipH + 16,
                    Margin = new Thickness(PipX - 8, PipY - 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(18),
                    Background = new SolidColorBrush(Color.FromArgb(215, 6, 7, 10)),
                    BorderBrush = GlassEdge,
                    BorderThickness = new Thickness(1.5),
                    Visibility = Visibility.Collapsed
                };
                Grid.SetRowSpan(pipFrame, 3);
                canvas.Children.Add(pipFrame);
                pipFallbackHost = new Border
                {
                    Width = PipW,
                    Height = PipH,
                    Margin = new Thickness(PipX, PipY, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(12),
                    Visibility = Visibility.Collapsed
                };
                Grid.SetRowSpan(pipFallbackHost, 3);
                canvas.Children.Add(pipFallbackHost);
                pipLabel = new TextBlock
                {
                    FontSize = 20,
                    Foreground = MutedBrush,
                    Margin = new Thickness(PipX + PipW + 30, PipY + PipH / 2 - 14, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Visibility = Visibility.Collapsed
                };
                Grid.SetRowSpan(pipLabel, 3);
                canvas.Children.Add(pipLabel);
            }

            // Tarjeta de música (debajo de la miniatura): solo si el menú trae la fila «Música».
            musicCard = null;
            if (hasGame && entries != null && entries.Any(x => x.Glyph == "music"))
            {
                UIElement mc = BuildMusicCard();
                Grid.SetRowSpan(mc, 3);
                canvas.Children.Add(mc);
                // Chuleta de botones bajo la tarjeta (en la fila no cabe todo el texto).
                TextBlock hint = new TextBlock
                {
                    Text = PadText(Loc.T("←/→ ±10 s · {L2}/{R2} volumen · {Y} aleatorio · {R3} repetir")),
                    FontSize = 17,
                    Foreground = MutedBrush,
                    Width = MusicW,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(CardX, MusicY + MusicH + 10, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false,
                    Visibility = musicCard.Visibility
                };
                Grid.SetRowSpan(hint, 3);
                canvas.Children.Add(hint);
                musicCard.IsVisibleChanged += (s3, e3) => hint.Visibility = musicCard.Visibility;
                UpdateMusic();
            }

            // Panel «Cambiar a»: ocupa el hueco de la tarjeta de música cuando la selección está en «Finalizar juego».
            recPanel = null;
            recFocus = -1;
            if (hasGame && Recents != null && Recents.Count > 0 && entries != null && entries.Any(x => x.Glyph == "circle-x"))
            {
                Canvas rp = BuildRecentsPanel(cover);
                Grid.SetRowSpan(rp, 3);
                canvas.Children.Add(rp);
            }

            UpdatePipSize(false);

            StackPanel hints = BuildHints(buttonStyle, guideEnabled, true);
            if (DownloadsKey)
            {
                hints.Children.Insert(1, Hint(StartLabel(), Loc.T("Descargas")));
            }
            hints.Margin = new Thickness(96, 0, 60, 44);
            hints.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(hints, 2);
            canvas.Children.Add(hints);

            // Pie: dispositivo de audio de salida (como en consola, para saber por dónde suena).
            if (hasGame)
            {
                string audioName = null;
                try
                {
                    audioName = AudioMuter.DefaultAudioDeviceName();
                }
                catch
                {
                }
                if (!audioLogged)
                {
                    audioLogged = true;
                    logger.Info("Audio de salida: " + (string.IsNullOrEmpty(audioName) ? "no se pudo leer el nombre del dispositivo" : audioName));
                }
                if (!string.IsNullOrEmpty(audioName))
                {
                    // Nombre corto: sin el número de salida («3 - ») ni el fabricante entre paréntesis.
                    string shortName = audioName;
                    int par = shortName.IndexOf(" (", StringComparison.Ordinal);
                    if (par > 0)
                    {
                        shortName = shortName.Substring(0, par);
                    }
                    System.Text.RegularExpressions.Match num = System.Text.RegularExpressions.Regex.Match(shortName, @"^\s*\d+\s*-\s*(.+)$");
                    if (num.Success)
                    {
                        shortName = num.Groups[1].Value;
                    }
                    StackPanel audio = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(100, 0, 0, 50),
                        Opacity = 0.8,
                        IsHitTestVisible = false
                    };
                    audio.Children.Add(SmallIcon("volume-2", MutedBrush, 24));
                    audio.Children.Add(new TextBlock
                    {
                        Text = shortName.Trim(),
                        FontSize = 19,
                        Foreground = MutedBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 520,
                        Margin = new Thickness(10, 0, 0, 0)
                    });
                    Grid.SetRow(audio, 2);
                    canvas.Children.Add(audio);
                }
            }

            return canvas;
        }

        // ---------- Panel «Cambiar a» ----------

        private Canvas recPanel;
        private int recFocus = -1;
        private int recFocusDrawn = -2;    // última selección dibujada en «Cambiar a» (para animar solo cuando cambia)
        private List<Border> recTiles;
        private List<ScaleTransform> recScales;
        private List<bool> recOn;
        private TextBlock recName, recWhen;

        private Canvas BuildRecentsPanel(ImageSource cover)
        {
            bool portrait = cover != null && cover.Height > cover.Width * 1.25;
            double tw = portrait ? 92 : 112, th = portrait ? 138 : 112, gap = 18, top = 58;
            double left0 = 26;
            double textX = left0 + 3 * tw + 2 * gap + 34;
            double cardH = top + th + 26;
            recTiles = new List<Border>();
            recScales = new List<ScaleTransform>();
            recOn = new List<bool>();
            Canvas c = new Canvas
            {
                Width = MusicW,
                Height = cardH,
                Margin = new Thickness(CardX, MusicY, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed
            };
            Border glassCard = new Border
            {
                Width = MusicW,
                Height = cardH,
                CornerRadius = new CornerRadius(24),
                Background = RowBrush,
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5)
            };
            c.Children.Add(glassCard);
            TextBlock head = new TextBlock { Text = Loc.T("Cambiar a").ToUpperInvariant(), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = MutedBrush };
            Canvas.SetLeft(head, 26);
            Canvas.SetTop(head, 20);
            c.Children.Add(head);
            for (int i = 0; i < Recents.Count && i < 3; i++)
            {
                MenuRecent r = Recents[i];
                ScaleTransform sc = new ScaleTransform(1, 1);
                Border tile = new Border
                {
                    Width = tw,
                    Height = th,
                    CornerRadius = new CornerRadius(14),
                    BorderThickness = new Thickness(2.5),
                    BorderBrush = Brushes.Transparent,
                    Opacity = 0.62,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = sc
                };
                if (r.Image != null)
                {
                    ImageBrush ib = new ImageBrush(r.Image) { Stretch = Stretch.UniformToFill };
                    ib.Freeze();
                    tile.Background = ib;
                }
                else
                {
                    tile.Background = BadgeBrush;
                    tile.Child = new TextBlock
                    {
                        Text = r.Name,
                        Foreground = TextBrush,
                        FontSize = 15,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(6)
                    };
                }
                Canvas.SetLeft(tile, left0 + i * (tw + gap));
                Canvas.SetTop(tile, top);
                c.Children.Add(tile);
                recTiles.Add(tile);
                recScales.Add(sc);
                recOn.Add(false);
            }
            recName = new TextBlock
            {
                FontSize = 21,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 54,
                LineHeight = 26,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Width = MusicW - textX - 26
            };
            Canvas.SetLeft(recName, textX);
            Canvas.SetTop(recName, top + th / 2 - 34);
            c.Children.Add(recName);
            recWhen = new TextBlock { FontSize = 17, Foreground = MutedBrush, Width = MusicW - textX - 26, TextWrapping = TextWrapping.Wrap };
            Canvas.SetLeft(recWhen, textX);
            Canvas.SetTop(recWhen, top + th / 2 + 24);
            c.Children.Add(recWhen);
            recPanel = c;
            return c;
        }

        private bool IsEndRow()
        {
            return !achMode && !galMode && entries != null && selected >= 0 && selected < entries.Count && entries[selected].Glyph == "circle-x";
        }

        // Muestra u oculta el panel y mueve el foco entre pósters (solo escala y opacidad: barato y fluido).
        private void UpdateRecents()
        {
            if (recPanel == null)
            {
                UpdatePipSize(true);
                return;
            }
            // Solo al enfocar «Finalizar juego»: el resto del tiempo el hueco es de la miniatura y de la música (pantalla más limpia).
            bool show = IsEndRow();
            if (!IsEndRow())
            {
                recFocus = -1;
            }
            bool wasShown = recPanel.Visibility == Visibility.Visible;
            recPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (musicCard != null)
            {
                musicCard.Visibility = show ? Visibility.Collapsed : (MusicWatcher.Instance.Current.HasSession ? Visibility.Visible : Visibility.Collapsed);
            }
            if (show && !wasShown)
            {
                // El panel entra con un fundido que empieza cuando la miniatura ya ha encogido casi del todo (no se pisan).
                bool wasBig = pipIsBig;
                recPanel.BeginAnimation(UIElement.OpacityProperty, null);
                if (UiFeedback.Animations && !MenuLook.Reduced)
                {
                    recPanel.Opacity = 0;
                    recPanel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
                    {
                        BeginTime = TimeSpan.FromMilliseconds(wasBig ? 170 : 0)
                    });
                }
                else
                {
                    recPanel.Opacity = 1;
                }
            }
            UpdatePipSize(true);
            double big = recTiles.Count > 0 && recTiles[0].Height > 120 ? 1.10 : 1.13;
            for (int i = 0; i < recTiles.Count; i++)
            {
                bool f = i == recFocus;
                if (recOn[i] == f)
                {
                    continue;
                }
                recOn[i] = f;
                // Elegido: crece con un pequeño rebote, se ilumina y lleva un halo blanco suave. Los demás se apagan un poco.
                recTiles[i].BorderBrush = f ? new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)) : Brushes.Transparent;
                recTiles[i].Effect = f
                    ? new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.White, BlurRadius = 26, ShadowDepth = 0, Opacity = 0.45 }
                    : new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 3, Opacity = 0.35 };
                Panel.SetZIndex(recTiles[i], f ? 2 : 1);
                double sTo = f ? big : 1.0;
                double oTo = recFocus >= 0 ? (f ? 1.0 : 0.5) : 0.62;
                if (UiFeedback.Animations && !MenuLook.Reduced)
                {
                    TimeSpan t = TimeSpan.FromMilliseconds(f ? 220 : 160);
                    IEasingFunction ease = f ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
                                             : new CubicEase { EasingMode = EasingMode.EaseOut };
                    recScales[i].BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sTo, t) { EasingFunction = ease });
                    recScales[i].BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sTo, t) { EasingFunction = ease });
                    recTiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(oTo, TimeSpan.FromMilliseconds(180)));
                }
                else
                {
                    recScales[i].BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    recScales[i].BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    recTiles[i].BeginAnimation(UIElement.OpacityProperty, null);
                    recScales[i].ScaleX = sTo;
                    recScales[i].ScaleY = sTo;
                    recTiles[i].Opacity = oTo;
                }
            }
            bool focusChanged = recFocus != recFocusDrawn;
            recFocusDrawn = recFocus;
            // Al entrar o salir del panel cambia el brillo de los no elegidos: se reajustan todos.
            for (int i = 0; i < recTiles.Count && focusChanged; i++)
            {
                if (i == recFocus)
                {
                    continue;
                }
                double want = recFocus >= 0 ? 0.5 : 0.62;
                if (Math.Abs(recTiles[i].Opacity - want) > 0.01 && !(UiFeedback.Animations && !MenuLook.Reduced))
                {
                    recTiles[i].Opacity = want;
                }
                else if (UiFeedback.Animations && !MenuLook.Reduced)
                {
                    recTiles[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(want, TimeSpan.FromMilliseconds(180)));
                }
            }
            // El nombre aparece con un fundido corto al cambiar.
            if (focusChanged && UiFeedback.Animations && !MenuLook.Reduced)
            {
                recName.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(180)));
                recWhen.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(220)));
            }
            if (recFocus >= 0 && recFocus < Recents.Count)
            {
                recName.Text = Recents[recFocus].Name;
                recName.Foreground = TextBrush;
                recWhen.Text = Recents[recFocus].When ?? "";
            }
            else
            {
                recName.Text = Loc.T("← elegir otro juego");
                recName.Foreground = MutedBrush;
                recWhen.Text = "";
            }
        }

        // ---------- Tarjeta de música ----------

        private Border musicCard;
        private Border musicArt;
        private UIElement musicArtIcon;
        private StackPanel musicVol;
        private Shapes.Path musicArtPath, musicShufPath, musicRepPath;
        private UIElement musicShufBox, musicRepBox;
        private static readonly Geometry GeoRepeat = FrozenGeo("M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z");
        private static readonly Geometry GeoRepeatOne = FrozenGeo("M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4zM13 15V9h-1l-2 1v1h1.5v4H13z");
        private Border musicVolFill;
        private Image musicMark;
        private TextBlock musicSrc, musicTitle, musicArtist, musicCur, musicDur;
        private Border musicFill;
        private Shapes.Path musicPlayIcon;
        private BitmapSource musicArtShown;
        private bool musicHooked;
        private const double MusicY = 712, MusicH = 172, MusicW = CardW;
        private static readonly Brush MusicGreen = Make("#22C55E");
        private Brush musicAccent;
        private Color? musicAccentFor;

        // Color de la app de música para la tarjeta; si es gris, blanco o muy oscuro se usa el verde de siempre.
        private Brush MusicAccentBrush()
        {
            Color? c = null;
            if (entries != null)
            {
                foreach (MenuEntry me in entries)
                {
                    if (me.MainMusic && me.Image != null)
                    {
                        c = me.AccentColor;
                        break;
                    }
                }
            }
            if (!c.HasValue)
            {
                return MusicGreen;
            }
            if (musicAccent != null && musicAccentFor.HasValue && musicAccentFor.Value == c.Value)
            {
                return musicAccent;
            }
            double r = c.Value.R / 255.0, g = c.Value.G / 255.0, b = c.Value.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double sat = max <= 0 ? 0 : (max - min) / max;
            if (sat < 0.28)
            {
                return MusicGreen;
            }
            // Se aviva y se ajusta el brillo para que se lea sobre el cristal.
            double scale = 1.0;
            if (max < 0.62)
            {
                scale = 0.62 / Math.Max(max, 0.01);
            }
            else if (max > 0.95)
            {
                scale = 0.95 / max;
            }
            Func<double, byte> f = v => (byte)Math.Max(0, Math.Min(255, Math.Round(v * scale * 255)));
            SolidColorBrush br = new SolidColorBrush(Color.FromRgb(f(r), f(g), f(b)));
            br.Freeze();
            musicAccent = br;
            musicAccentFor = c;
            return br;
        }

        private void ApplyMusicAccent()
        {
            if (musicSrc == null)
            {
                return;
            }
            Brush a = MusicAccentBrush();
            musicSrc.Foreground = a;
            if (musicArtPath != null)
            {
                musicArtPath.Stroke = a;
            }
            if (musicVolFill != null)
            {
                musicVolFill.Background = a;
            }
            if (musicCard != null && IsMusicRow())
            {
                musicCard.BorderBrush = a;
            }
        }
        private static readonly Brush MusicTrack = Make("#38FFFFFF");
        private static readonly Geometry GeoPlay = FrozenGeo("M7 4v16l13-8z");
        private static readonly Geometry GeoPause = FrozenGeo("M6 5h4v14H6zM14 5h4v14h-4z");

        private static Geometry FrozenGeo(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        private static UIElement FilledIcon(string data, double size, out Shapes.Path path)
        {
            path = new Shapes.Path { Data = FrozenGeo(data), Fill = Brushes.White };
            return new Viewbox
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas { Width = 24, Height = 24, Children = { path } }
            };
        }

        private UIElement BuildMusicCard()
        {
            if (!musicHooked)
            {
                MusicWatcher.Instance.Changed += OnMusicChanged;
                musicHooked = true;
            }
            musicCard = new Border
            {
                Width = MusicW,
                Height = MusicH,
                Margin = new Thickness(CardX, MusicY, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(0),
                Background = RowBrush,
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5),
                Visibility = Visibility.Collapsed
            };
            StackPanel col = new StackPanel { Margin = new Thickness(14) };

            Grid top = new Grid { Height = 84 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            musicArt = new Border { Width = 84, Height = 84, CornerRadius = new CornerRadius(14), Background = BadgeBrush };
            musicArtPath = MakeIcon("music");
            musicArtPath.Stroke = MusicGreen;
            musicArtIcon = new Viewbox { Width = 36, Height = 36, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { musicArtPath } } };
            Grid artHost = new Grid { Width = 84, Height = 84 };
            artHost.Children.Add(musicArt);
            artHost.Children.Add(musicArtIcon);
            musicArtShown = null;
            Grid.SetColumn(artHost, 0);
            top.Children.Add(artHost);

            StackPanel info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            musicSrc = new TextBlock { FontSize = 15, Foreground = MusicGreen, FontWeight = FontWeights.SemiBold };
            musicTitle = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) };
            musicArtist = new TextBlock { FontSize = 18, Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
            musicSrc.VerticalAlignment = VerticalAlignment.Center;
            Shapes.Path volPath;
            UIElement volGlyph = FilledIcon("M3 9v6h4l5 5V4L7 9H3zM16.5 12A4.5 4.5 0 0 0 14 8v8a4.5 4.5 0 0 0 2.5-4z", 18, out volPath);
            volPath.Fill = MutedBrush;
            musicVolFill = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = MusicGreen, HorizontalAlignment = HorizontalAlignment.Left };
            Grid volTrack = new Grid { Width = 64, Height = 4, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            volTrack.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = MusicTrack });
            volTrack.Children.Add(musicVolFill);
            musicVol = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            musicVol.Children.Add(volGlyph);
            musicVol.Children.Add(volTrack);
            Grid srcLine = new Grid();
            srcLine.Children.Add(musicSrc);
            srcLine.Children.Add(musicVol);
            info.Children.Add(srcLine);
            info.Children.Add(musicTitle);
            info.Children.Add(musicArtist);
            Grid.SetColumn(info, 1);
            top.Children.Add(info);
            col.Children.Add(top);

            Grid bar = new Grid { Height = 6, Margin = new Thickness(0, 12, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = MusicTrack });
            musicFill = new Border { CornerRadius = new CornerRadius(3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Children.Add(musicFill);
            col.Children.Add(bar);

            Grid ctl = new Grid { Height = 34, Margin = new Thickness(0, 6, 0, 0) };
            ctl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ctl.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ctl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            musicCur = new TextBlock { FontSize = 15, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center };
            musicDur = new TextBlock { FontSize = 15, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Shapes.Path dummy;
            UIElement prev = FilledIcon("M6 6h2v12H6zM20 6v12L10 12z", 24, out dummy);
            UIElement play = FilledIcon("M7 4v16l13-8z", 28, out musicPlayIcon);
            UIElement next = FilledIcon("M16 6h2v12h-2zM4 6v12l10-6z", 24, out dummy);
            ((FrameworkElement)play).Margin = new Thickness(22, 0, 22, 0);
            musicShufBox = FilledIcon("M10.59 9.17L5.41 4 4 5.41l5.17 5.17 1.42-1.41zM14.5 4l2.04 2.04L4 18.59 5.41 20 17.96 7.46 20 9.5V4h-5.5zm.33 9.41l-1.41 1.41 3.13 3.13L14.5 20H20v-5.5l-2.04 2.04-3.13-3.13z", 20, out musicShufPath);
            musicRepBox = FilledIcon("M7 7h10v3l4-4-4-4v3H5v6h2V7zm10 10H7v-3l-4 4 4 4v-3h12v-6h-2v4z", 20, out musicRepPath);
            ((FrameworkElement)musicShufBox).Margin = new Thickness(0, 0, 22, 0);
            ((FrameworkElement)musicRepBox).Margin = new Thickness(22, 0, 0, 0);
            musicShufBox.Visibility = Visibility.Collapsed;
            musicRepBox.Visibility = Visibility.Collapsed;
            buttons.Children.Add(musicShufBox);
            buttons.Children.Add(prev);
            buttons.Children.Add(play);
            buttons.Children.Add(next);
            buttons.Children.Add(musicRepBox);
            Grid.SetColumn(musicCur, 0);
            Grid.SetColumn(buttons, 1);
            Grid.SetColumn(musicDur, 2);
            ctl.Children.Add(musicCur);
            ctl.Children.Add(buttons);
            ctl.Children.Add(musicDur);
            col.Children.Add(ctl);

            // Logo de la app como marca de agua difuminada en la esquina superior derecha.
            musicMark = new Image
            {
                Width = 150,
                Height = 150,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -34, -34, 0),
                Opacity = 0.30,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            // Máscara circular: el centro del logo se ve y los bordes se funden. Así no queda la franja recta del fondo cuadrado
            // que traen algunos iconos (el de Spotify es un cuadrado verde).
            RadialGradientBrush fade = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.5));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.92));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            fade.Freeze();
            musicMark.OpacityMask = fade;
            RenderOptions.SetBitmapScalingMode(musicMark, BitmapScalingMode.HighQuality);
            Grid cardRoot = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, MusicW - 3, MusicH - 3), 18.5, 18.5) };
            cardRoot.Children.Add(musicMark);
            cardRoot.Children.Add(col);
            musicCard.Child = cardRoot;
            return musicCard;
        }

        private void OnMusicChanged()
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(UpdateMusic));
            }
            catch
            {
            }
        }

        private static string FormatTime(double sec)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, sec));
            return t.TotalHours >= 1
                ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00")
                : t.Minutes + ":" + t.Seconds.ToString("00");
        }

        private void UpdateMusic()
        {
            if (musicCard == null)
            {
                return;
            }
            MusicInfo m = MusicWatcher.Instance.Current;
            musicCard.Visibility = m.HasSession && MusicRowLive() && !(recPanel != null && recPanel.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
            UpdatePipSize(true);
            if (!m.HasSession)
            {
                return;
            }
            musicSrc.Text = (m.Source ?? "").ToUpperInvariant();
            musicVol.Visibility = musicVolOn && musicVolume >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (musicVolume >= 0)
            {
                musicVolFill.Width = 64 * Math.Max(0, Math.Min(1, musicVolume));
            }
            ImageSource appImg = null;
            if (entries != null)
            {
                foreach (MenuEntry me in entries)
                {
                    if (me.MainMusic && me.Image != null)
                    {
                        appImg = me.Image;
                        break;
                    }
                }
            }
            if (appImg != null)
            {
                musicMark.Source = appImg;
                musicMark.Visibility = Visibility.Visible;
            }
            else
            {
                musicMark.Visibility = Visibility.Collapsed;
            }
            ApplyMusicAccent();
            musicTitle.Text = string.IsNullOrEmpty(m.Title) ? "-" : m.Title;
            musicArtist.Text = m.Artist ?? "";
            if (!ReferenceEquals(m.Art, musicArtShown))
            {
                musicArtShown = m.Art;
                if (m.Art != null)
                {
                    ImageBrush ib = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
                    ib.Freeze();
                    musicArt.Background = ib;
                    musicArtIcon.Visibility = Visibility.Collapsed;
                }
                else
                {
                    musicArt.Background = BadgeBrush;
                    musicArtIcon.Visibility = Visibility.Visible;
                }
            }
            musicPlayIcon.Data = m.Playing ? GeoPause : GeoPlay;
            Brush accentNow = MusicAccentBrush();
            musicShufBox.Visibility = m.CanShuffle ? Visibility.Visible : Visibility.Collapsed;
            musicShufPath.Fill = m.Shuffle ? accentNow : MutedBrush;
            musicRepBox.Visibility = m.CanRepeat ? Visibility.Visible : Visibility.Collapsed;
            musicRepPath.Data = m.Repeat == 2 ? GeoRepeatOne : GeoRepeat;
            musicRepPath.Fill = m.Repeat > 0 ? accentNow : MutedBrush;
            UpdateMusicProgress();
        }

        // Una vez por segundo (junto al reloj): la posición se calcula sola, sin preguntar al reproductor.
        private void UpdateMusicProgress()
        {
            if (musicCard == null || musicCard.Visibility != Visibility.Visible)
            {
                return;
            }
            MusicInfo m = MusicWatcher.Instance.Current;
            double pos = m.PositionNow();
            musicCur.Text = m.DurationSec > 0 ? FormatTime(pos) : "";
            musicDur.Text = m.DurationSec > 0 ? FormatTime(m.DurationSec) : "";
            musicFill.Width = m.DurationSec > 0 ? Math.Max(0, Math.Min(1, pos / m.DurationSec)) * (MusicW - 28) : 0;
        }

        private bool MusicRowLive()
        {
            return entries != null && entries.Any(x => x.Glyph == "music" && !x.OpenOnly);
        }

        // Cambia la fila de música entre «Abrir música» y «Música» sin reconstruir el menú (sin parpadeo ni salto del cursor).
        // Cambia el icono de la fila de música en el sitio (img null = vuelve a la nota).
        private void SetRowImage(int i, ImageSource img, Color? accent)
        {
            try
            {
                if (i >= badges.Count || !(badges[i].Child is Viewbox))
                {
                    return;
                }
                Viewbox vb = (Viewbox)badges[i].Child;
                entries[i].Image = img;
                entries[i].AccentColor = accent;
                if (img == null)
                {
                    // Nota de siempre: se crea de nuevo (reutilizar el elemento anterior da error de «ya tiene padre»).
                    Shapes.Path np = MakeIcon(entries[i].Glyph);
                    vb.Child = null;
                    vb.Width = IconSz(entries[i]);
                    vb.Height = IconSz(entries[i]);
                    vb.Child = new Canvas { Width = 24, Height = 24, Children = { np } };
                    if (i < icons.Count)
                    {
                        icons[i] = np;
                    }
                    entries[i].PlateBrush = null;
                    badges[i].Clip = null;
                    badges[i].Tag = RowColor(entries[i]);
                    return;
                }
                if (!AppIcon.IsFullBleed(img))
                {
                    Color? pc = AppIcon.PlateColor(img);
                    SolidColorBrush pb = pc.HasValue ? new SolidColorBrush(pc.Value) : new SolidColorBrush(Color.FromRgb(0x1A, 0x1F, 0x2B));
                    pb.Freeze();
                    entries[i].PlateBrush = pb;
                }
                else
                {
                    entries[i].PlateBrush = Brushes.Transparent;
                }
                double bsz = BadgeSz(entries[i]);
                Image im = new Image { Source = img, Width = bsz, Height = bsz, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                vb.Child = null;
                vb.Width = bsz;
                vb.Height = bsz;
                vb.Child = im;
                badges[i].Clip = new RectangleGeometry(new Rect(0, 0, bsz, bsz), 16 * bsz / 56, 16 * bsz / 56);
                if (accent.HasValue)
                {
                    SolidColorBrush ab = new SolidColorBrush(accent.Value);
                    ab.Freeze();
                    badges[i].Tag = ab;
                }
            }
            catch
            {
            }
        }

        public void SetMusicRow(bool live, string label, string desc, string right, ImageSource img = null, Color? accent = null, bool setImage = false)
        {
            if (entries == null || achMode || galMode)
            {
                return;
            }
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].MainMusic)
                {
                    continue;
                }
                entries[i].OpenOnly = !live;
                entries[i].Text = label;
                entries[i].Desc = desc;
                entries[i].Right = right;
                if (setImage)
                {
                    SetRowImage(i, img, accent);
                }
                if (i < labels.Count)
                {
                    labels[i].Text = label;
                }
                if (i < descs.Count && descs[i] != null)
                {
                    descs[i].Text = PadText(desc ?? "");
                }
                if (i < rights.Count && rights[i] != null)
                {
                    rights[i].Text = right ?? "";
                }
                break;
            }
            UpdateMusic();
            UpdateSelection();
        }

        // Acciones de música que resuelve el plugin sin cerrar el menú.
        public Func<bool> OpenMusicInline;
        // Sube o baja el volumen del reproductor (±0,05); el plugin responde con ShowMusicVolume.
        public Action<float> MusicVolumeChange;
        private float musicVolume = -1;
        private bool musicVolOn, musicVolFlash;
        private System.Windows.Threading.DispatcherTimer musicVolTimer;

        public void ShowMusicVolume(float v)
        {
            if (v < 0)
            {
                return;
            }
            musicVolume = v;
            if (musicVolFlash)
            {
                // Solo se muestra cuando el usuario lo toca, y se oculta solo a los pocos segundos.
                musicVolFlash = false;
                musicVolOn = true;
                if (musicVolTimer == null)
                {
                    musicVolTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                    musicVolTimer.Tick += (s2, e2) =>
                    {
                        musicVolTimer.Stop();
                        musicVolOn = false;
                        UpdateMusic();
                    };
                }
                musicVolTimer.Stop();
                musicVolTimer.Start();
            }
            UpdateMusic();
        }
        public Action CloseMusicInline;

        private bool IsMusicRow()
        {
            return !achMode && !galMode && entries != null && selected >= 0 && selected < entries.Count && entries[selected].Glyph == "music" && !entries[selected].OpenOnly;
        }

        // Etiqueta redondeada para datos cortos (sesión, tiempo total...).
        private UIElement Chip(UIElement content)
        {
            return new Border
            {
                Background = PillBrush,
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(16, 6, 16, 7),
                Margin = new Thickness(0, 0, 10, 10),
                Child = content
            };
        }

        // Pie con las ayudas de botones.
        private string YLabel()
        {
            if (string.Equals(buttonStyle, "PlayStation", StringComparison.OrdinalIgnoreCase))
            {
                return "△";
            }
            return string.Equals(buttonStyle, "Nintendo", StringComparison.OrdinalIgnoreCase) ? "X" : "Y";
        }

        // Botón Start según el mando: ≡ (Xbox y PlayStation: Menú / Options) o + (Nintendo).
        private string StartLabel()
        {
            return string.Equals(buttonStyle, "Nintendo", StringComparison.OrdinalIgnoreCase) ? "+" : "≡";
        }

        private StackPanel BuildHints(string buttonStyle, bool guideEnabled, bool showAccept, bool showDelete = false)
        {
            StackPanel hints = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(120, 0, 120, 44),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            string accept = "A";
            string back = "B";
            string guide = "Xbox";
            if (string.Equals(buttonStyle, "PlayStation", StringComparison.OrdinalIgnoreCase))
            {
                accept = "✕";
                back = "○";
                guide = "PS";
            }
            else if (string.Equals(buttonStyle, "Nintendo", StringComparison.OrdinalIgnoreCase))
            {
                accept = "B";
                back = "A";
                guide = "Home";
            }
            if (showAccept)
            {
                hints.Children.Add(Hint(accept, Loc.T("Seleccionar")));
            }
            if (showDelete)
            {
                hints.Children.Add(Hint(YLabel(), Loc.T("Borrar")));
            }
            hints.Children.Add(Hint(back, Loc.T("Volver")));
            if (guideEnabled)
            {
                hints.Children.Add(Hint(guide, Loc.T("Cerrar menú")));
            }
            return hints;
        }

        // Pantalla de logros (lista tipo PS5, con ventana de 6 filas alrededor de la selección).
        private string achTitleKeep;
        private ImageSource achCoverKeep;
        private ImageSource achBackdropKeep;

        public bool InAchievements { get { return achMode && !done; } }

        // Llegó una lista nueva de logros con la pantalla abierta (p. ej. un desbloqueo en vivo): se vuelve a pintar manteniendo
        // el filtro y, si se indica, se coloca el cursor en el logro nuevo (que sale con el resalte dorado).
        public void RefreshAchievements(List<AchievementItem> list, string summary, double fraction, string focusApi)
        {
            if (!achMode || done || list == null || achTitleKeep == null)
            {
                return;
            }
            int keep = achFilter;
            SetAchievements(achTitleKeep, summary, fraction, list, achCoverKeep, achBackdropKeep);
            if (keep != 0)
            {
                achFilter = keep;
                ApplyAchFilter();
            }
            if (!string.IsNullOrEmpty(focusApi) && ach != null)
            {
                int idx = ach.FindIndex(a => a.Api == focusApi);
                if (idx >= 0)
                {
                    selected = idx;
                    UpdateSelection();
                }
            }
        }

        public void SetAchievements(string title, string summary, double fraction, List<AchievementItem> list,
                                    ImageSource cover, ImageSource backdrop)
        {
            achTitleKeep = title;
            achCoverKeep = cover;
            achBackdropKeep = backdrop;
            HidePip();
            achMode = true;
            galMode = false;
            CloseViewer();
            // Conseguidos primero (los más recientes arriba) y después los pendientes, como en las listas de trofeos.
            list = list.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.UnlockTime ?? DateTime.MinValue).ToList();
            ach = list;
            achAll = list;
            achFilter = 0;
            achCache.Clear();
            achCacheStart = -1;
            achCacheEnd = -1;
            achCacheSel = -1;
            entries = new List<MenuEntry>();
            for (int i = 0; i < list.Count; i++)
            {
                entries.Add(new MenuEntry(null, null));
            }
            cancelIndex = 0;
            rows.Clear();
            descs.Clear();
            accents.Clear();
            icons.Clear();
            labels.Clear();
            badges.Clear();
            rights.Clear();
            selected = 0;
            done = false;
            lastAction = null;
            shownAt = DateTime.UtcNow;
            if (backdrop != null)
            {
                SetBackdrop(backdrop);
            }
            pageHost.Children.Clear();
            pageHost.Children.Add(BuildAchCanvas(title, summary, fraction, cover));
            RefreshTexts();
            UpdateSelection();
        }

        private Grid BuildAchCanvas(string title, string summary, double fraction, ImageSource cover)
        {
            Grid canvas = new Grid { Width = 1920, Height = 1080 };
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });

            Grid header = new Grid { Margin = new Thickness(96, 56, 96, 0) };
            StackPanel headTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            headTitle.Children.Add(new TextBlock { Text = Loc.T("Logros"), FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom });
            int gotAll = achAll != null ? achAll.Count(x => x.Unlocked) : 0;
            headTitle.Children.Add(new TextBlock
            {
                Text = achAll != null ? gotAll + " / " + achAll.Count : "",
                FontSize = 28,
                Foreground = MutedBrush,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(24, 0, 0, 5)
            });
            header.Children.Add(headTitle);
            header.Children.Add(BuildHeaderRight());
            Grid.SetRow(header, 0);
            canvas.Children.Add(header);
            sessionLine = null;

            Grid body = new Grid { Margin = new Thickness(96, 0, 96, 0) };
            Grid.SetRow(body, 1);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(800) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Carátula, título, resumen y barra comparten el mismo eje: todo centrado en una columna de 360.
            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 360, HorizontalAlignment = HorizontalAlignment.Center };
            if (cover != null)
            {
                Image img = new Image { Source = cover, Stretch = Stretch.Uniform, MaxWidth = 360, MaxHeight = 440, HorizontalAlignment = HorizontalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                left.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(14),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = img,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
                });
            }
            left.Children.Add(new TextBlock
            {
                Text = title ?? "",
                FontSize = 30,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 22, 0, 8)
            });
            left.Children.Add(new TextBlock
            {
                Text = summary,
                FontSize = 22,
                Foreground = TextBrush,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 12)
            });
            Grid track = new Grid { Width = 360, Height = 10, HorizontalAlignment = HorizontalAlignment.Center };
            track.Children.Add(new Border { Background = PillBrush, CornerRadius = new CornerRadius(5) });
            double f = Math.Max(0, Math.Min(1, fraction));
            track.Children.Add(new Border
            {
                Background = new LinearGradientBrush(Color.FromRgb(0xF5, 0xC5, 0x42), Color.FromRgb(0xE8, 0xA3, 0x17), 0),
                CornerRadius = new CornerRadius(5),
                Width = Math.Max(10, 360 * f),
                HorizontalAlignment = HorizontalAlignment.Left,
                Visibility = f > 0 ? Visibility.Visible : Visibility.Collapsed
            });
            left.Children.Add(track);
            Grid.SetColumn(left, 1);
            achSide = left;
            body.Children.Add(left);

            Grid right = new Grid { VerticalAlignment = VerticalAlignment.Center, Width = 800, HorizontalAlignment = HorizontalAlignment.Left };
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            achPos = new TextBlock
            {
                FontSize = 18,
                Foreground = MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 4, 10)
            };
            // Altura fija de una página completa (7 filas de 96 + 10): con menos logros (filtros) la cabecera no se mueve.
            achPanel = new StackPanel { MinHeight = AchVisible * 106 };
            Grid.SetRow(achPanel, 1);
            achTabs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 12),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            Grid achHead = new Grid();
            achHead.Children.Add(achTabs);
            // Trofeos conseguidos por tipo (platino, oro, plata, bronce).
            int[] got = new int[4];
            foreach (AchievementItem x in achAll ?? new List<AchievementItem>())
            {
                if (x.Unlocked)
                {
                    got[TrophyTier(x)]++;
                }
            }
            StackPanel counts = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 22, 0, 0)
            };
            for (int t = 3; t >= 0; t--)
            {
                counts.Children.Add(TrophyIcon(t, true, false, 48));
                counts.Children.Add(new TextBlock
                {
                    Text = got[t].ToString(),
                    FontSize = 24,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TextBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, t == 0 ? 0 : 22, 0)
                });
            }
            left.Children.Add(counts);
            achHead.Children.Add(achPos);
            Grid.SetRow(achHead, 0);
            right.Children.Add(achHead);
            right.Children.Add(achPanel);
            Grid.SetColumn(right, 0);
            body.Children.Add(right);
            canvas.Children.Add(body);

            StackPanel hints = BuildHints(buttonStyle, guideEnabled, false);
            hints.Margin = new Thickness(96, 0, 60, 44);
            hints.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(hints, 2);
            canvas.Children.Add(hints);
            achHintsBar = hints;
            return canvas;
        }

        // ---------------- Galería de capturas y clips ----------------

        public void SetGallery(string title, string summary, List<CaptureItem> list, ImageSource backdrop)
        {
            HidePip();
            galMode = true;
            achMode = false;
            gal = list;
            CloseViewer();
            entries = new List<MenuEntry>();
            for (int i = 0; i < list.Count; i++)
            {
                entries.Add(new MenuEntry(null, null));
            }
            cancelIndex = 0;
            rows.Clear();
            descs.Clear();
            accents.Clear();
            icons.Clear();
            labels.Clear();
            badges.Clear();
            rights.Clear();
            selected = 0;
            done = false;
            lastAction = null;
            shownAt = DateTime.UtcNow;
            if (backdrop != null)
            {
                SetBackdrop(backdrop);
            }
            pageHost.Children.Clear();
            pageHost.Children.Add(BuildGalCanvas(title, summary));
            RefreshTexts();
            UpdateSelection();
        }

        private Grid BuildGalCanvas(string title, string summary)
        {
            Grid canvas = new Grid { Width = 1920, Height = 1080 };
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });

            // Cabecera como la de Logros: título grande y, al lado, el recuento.
            Grid header = new Grid { Margin = new Thickness(128, 56, 96, 0) };
            StackPanel galTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            galTitle.Children.Add(new TextBlock { Text = Loc.T("Capturas"), FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom });
            if (!string.IsNullOrEmpty(summary))
            {
                galTitle.Children.Add(new TextBlock { Text = summary, FontSize = 28, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 5) });
            }
            header.Children.Add(galTitle);
            header.Children.Add(BuildHeaderRight());
            Grid.SetRow(header, 0);
            canvas.Children.Add(header);

            StackPanel body = new StackPanel { Margin = new Thickness(120, 0, 120, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid top = new Grid { Margin = new Thickness(8, 0, 8, 12) };
            // Debajo, el juego (el recuento ya va en la cabecera).
            top.Children.Add(new TextBlock
            {
                Text = title ?? "",
                FontSize = 24,
                Foreground = MutedBrush,
                FontWeight = FontWeights.SemiBold
            });
            // Alineado con el borde derecho del contenido (mismo margen de 120 que la cabecera y las ayudas) y con la línea de las ayudas.
            galPos = new TextBlock { FontSize = 22, Foreground = MutedBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(128, 0, 0, 50) };
            body.Children.Add(top);

            galGrid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            for (int c = 0; c < GalCols; c++)
            {
                galGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(408) });
            }
            for (int r = 0; r < GalRows; r++)
            {
                galGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(240) });
            }
            body.Children.Add(galGrid);
            Grid.SetRow(body, 1);
            canvas.Children.Add(body);

            StackPanel hints = BuildHints(buttonStyle, guideEnabled, true, true);
            hints.Margin = new Thickness(120, 0, 84, 44);
            hints.HorizontalAlignment = HorizontalAlignment.Right;
            Grid bottom = new Grid();
            bottom.Children.Add(hints);
            bottom.Children.Add(galPos);
            Grid.SetRow(bottom, 2);
            canvas.Children.Add(bottom);
            return canvas;
        }

        // Ancho en píxeles de una imagen sin decodificarla entera (0 si no se puede saber).
        private static int SourceWidth(string path)
        {
            try
            {
                BitmapDecoder dec = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                return dec.Frames.Count > 0 ? dec.Frames[0].PixelWidth : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static ImageSource LoadThumb(string path)
        {
            ImageSource img;
            if (thumbCache.TryGetValue(path, out img))
            {
                return img;
            }
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                // El lienzo de 1920x1080 se escala en pantallas 4K: 440 px se veían borrosas. 720 px equilibran nitidez y memoria.
                bi.DecodePixelWidth = 720;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
            catch
            {
                img = null;
            }
            if (thumbCache.Count > 100)
            {
                thumbCache.Clear();
            }
            thumbCache[path] = img;
            return img;
        }

        // Miniatura de un clip: la da el propio Windows. Se pide en segundo plano y, al llegar, se repinta la cuadrícula.
        private ImageSource VideoThumb(string path)
        {
            ImageSource img;
            if (thumbCache.TryGetValue(path, out img))
            {
                return img;
            }
            if (!thumbPending.Add(path))
            {
                return null;
            }
            System.Threading.Thread t = new System.Threading.Thread(() =>
            {
                ImageSource r = null;
                try
                {
                    r = ShellThumb.Get(path, 440, 248);
                }
                catch
                {
                }
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        thumbPending.Remove(path);
                        thumbCache[path] = r;
                        if (r != null && galMode && !viewing && !done)
                        {
                            RenderGallery();
                        }
                    }));
                }
                catch
                {
                }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return null;
        }

        private void RenderGallery()
        {
            if (galGrid == null || gal == null)
            {
                return;
            }
            galGrid.Children.Clear();
            int n = gal.Count;
            int totalRows = (n + GalCols - 1) / GalCols;
            int selRow = selected / GalCols;
            int startRow = Math.Max(0, Math.Min(selRow - 1, totalRows - GalRows));
            for (int r = 0; r < GalRows; r++)
            {
                for (int c = 0; c < GalCols; c++)
                {
                    int idx = (startRow + r) * GalCols + c;
                    if (idx >= n)
                    {
                        continue;
                    }
                    UIElement tile = BuildTile(gal[idx], idx == selected);
                    Grid.SetRow(tile, r);
                    Grid.SetColumn(tile, c);
                    galGrid.Children.Add(tile);
                }
            }
            if (galPos != null)
            {
                galPos.Text = (selected + 1) + " / " + n;
            }
        }

        private static string ClipDuration(string path)
        {
            string s;
            if (durCache.TryGetValue(path, out s))
            {
                return s;
            }
            TimeSpan? d = Mp4Info.Duration(path);
            if (d.HasValue)
            {
                s = d.Value.TotalHours >= 1 ? d.Value.ToString(@"h\:mm\:ss") : d.Value.ToString(@"m\:ss");
            }
            else
            {
                s = "";
            }
            durCache[path] = s;
            return s;
        }

        private UIElement BuildTile(CaptureItem item, bool sel)
        {
            Border outer = new Border
            {
                Margin = new Thickness(8),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(4),
                BorderBrush = sel ? Brushes.White : Brushes.Transparent,
                Background = RowBrush
            };
            Grid g = new Grid();
            Border pic = new Border { CornerRadius = new CornerRadius(10) };
            ImageSource thumb = item.IsVideo ? VideoThumb(item.Path) : LoadThumb(item.Path);
            if (thumb != null)
            {
                ImageBrush ib = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill };
                pic.Background = ib;
            }
            else
            {
                pic.Background = BadgeBrush;
                pic.Child = SmallIcon(item.IsVideo ? "video" : "images", MutedBrush, 64);
            }
            g.Children.Add(pic);
            if (item.IsVideo)
            {
                // Símbolo de play para distinguir los clips de las capturas.
                Border badge = new Border
                {
                    Width = 76,
                    Height = 76,
                    CornerRadius = new CornerRadius(38),
                    Background = new SolidColorBrush(Color.FromArgb(185, 0, 0, 0)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                    BorderThickness = new Thickness(3),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(6, 0, 0, 0),
                    Child = SmallIcon("play", Brushes.White, 40)
                };
                g.Children.Add(badge);
            }
            if (item.IsVideo)
            {
                string dur = ClipDuration(item.Path);
                if (!string.IsNullOrEmpty(dur))
                {
                    g.Children.Add(new Border
                    {
                        Margin = new Thickness(0, 10, 12, 0),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
                        Padding = new Thickness(8, 2, 8, 3),
                        Child = new TextBlock { Text = dur, FontSize = 16, Foreground = Brushes.White }
                    });
                }
            }
            Border cap = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(0, 0, 10, 10),
                Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
                Padding = new Thickness(12, 6, 12, 6)
            };
            cap.Child = new TextBlock
            {
                Text = (item.IsVideo ? Loc.T("Clip · ") : "") + item.Time.ToString("g"),
                FontSize = 17,
                Foreground = Brushes.White
            };
            g.Children.Add(cap);
            outer.Child = g;
            return outer;
        }

        private void MoveGrid(int delta)
        {
            if (gal == null || gal.Count == 0)
            {
                return;
            }
            int ni = selected + delta;
            if (ni < 0 || ni >= gal.Count)
            {
                return;
            }
            selected = ni;
            UpdateSelection();
        }

        // ---------------- Borrar una captura o un clip (a la Papelera de reciclaje, con confirmación) ----------------

        private Grid delOverlay;
        private TextBlock delTitle, delBody, delCancelText, delOkText;
        private Border delCancelBtn, delOkBtn;
        private bool delConfirm;
        private bool delFocusOk;
        private bool delFailed;
        private bool delHiddenVideo;   // el vídeo (mpv) se pinta por encima de todo: se oculta mientras se ve el diálogo

        private void BuildDeleteDialog()
        {
            delOverlay = new Grid { Background = new SolidColorBrush(Color.FromArgb(215, 5, 6, 9)), Visibility = Visibility.Collapsed };
            StackPanel card = new StackPanel { Width = 820 };
            delTitle = new TextBlock { FontSize = 38, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
            delBody = new TextBlock { FontSize = 24, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 34) };
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
            delCancelText = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            delOkText = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            delCancelBtn = new Border { Width = 260, Height = 76, CornerRadius = new CornerRadius(20), Child = delCancelText, Cursor = Cursors.Hand };
            delOkBtn = new Border { Width = 260, Height = 76, CornerRadius = new CornerRadius(20), Margin = new Thickness(20, 0, 0, 0), Child = delOkText, Cursor = Cursors.Hand };
            delCancelBtn.MouseLeftButtonUp += (s, e) => { delFocusOk = false; HandleDeleteDialog("accept"); };
            delOkBtn.MouseLeftButtonUp += (s, e) => { delFocusOk = true; HandleDeleteDialog("accept"); };
            buttons.Children.Add(delCancelBtn);
            buttons.Children.Add(delOkBtn);
            card.Children.Add(delTitle);
            card.Children.Add(delBody);
            card.Children.Add(buttons);
            Border panel = new Border
            {
                Background = Make("#F2151922"),
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(26),
                Padding = new Thickness(54, 44, 54, 46),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = card
            };
            delOverlay.Children.Add(panel);
            root.Children.Add(delOverlay);
        }

        private void PaintDeleteDialog()
        {
            // La opción enfocada va clara; «Borrar» enfocada va en rojo.
            Brush idle = Make("#2A3040");
            delCancelText.Text = delFailed ? Loc.T("Entendido") : Loc.T("Cancelar");
            delOkText.Text = Loc.T("Borrar");
            delOkBtn.Visibility = delFailed ? Visibility.Collapsed : Visibility.Visible;
            bool okOn = delFocusOk && !delFailed;
            delCancelBtn.Background = okOn ? idle : SelBrush;
            delCancelText.Foreground = okOn ? Brushes.White : SelTextBrush;
            delOkBtn.Background = okOn ? Make("#E5484D") : idle;
            delOkText.Foreground = Brushes.White;
        }

        private void AskDelete()
        {
            if (gal == null || gal.Count == 0 || selected < 0 || selected >= gal.Count || delOverlay == null)
            {
                return;
            }
            CaptureItem item = gal[selected];
            delFailed = false;
            delFocusOk = false;   // por defecto, «Cancelar»: un toque de más no borra nada
            delTitle.Text = item.IsVideo ? Loc.T("¿Borrar este clip?") : Loc.T("¿Borrar esta captura?");
            delBody.Text = Loc.T("Se enviará a la Papelera de reciclaje.") + "\n" + item.Name;
            delConfirm = true;
            HideVideoForDialog();
            delOverlay.Visibility = Visibility.Visible;
            PaintDeleteDialog();
        }

        private void HideVideoForDialog()
        {
            try
            {
                if (viewing && viewMedia != null && viewMedia.Visibility == Visibility.Visible)
                {
                    viewMedia.Pause();
                    mediaPlaying = false;
                    viewMedia.Visibility = Visibility.Collapsed;
                    delHiddenVideo = true;
                }
            }
            catch
            {
            }
        }

        private void CloseDeleteDialog()
        {
            delConfirm = false;
            delFailed = false;
            if (delHiddenVideo)
            {
                delHiddenVideo = false;
                if (viewing && viewMedia != null)
                {
                    viewMedia.Visibility = Visibility.Visible;
                }
            }
            if (delOverlay != null)
            {
                delOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void HandleDeleteDialog(string action)
        {
            switch (action)
            {
                case "left":
                case "right":
                    if (!delFailed)
                    {
                        delFocusOk = action == "right";
                        PaintDeleteDialog();
                    }
                    break;
                case "accept":
                    if (delFailed || !delFocusOk)
                    {
                        CloseDeleteDialog();
                    }
                    else
                    {
                        DoDelete();
                    }
                    break;
                case "cancel":
                case "close":
                    CloseDeleteDialog();
                    break;
            }
        }

        private void DoDelete()
        {
            if (gal == null || selected < 0 || selected >= gal.Count)
            {
                CloseDeleteDialog();
                return;
            }
            CaptureItem item = gal[selected];
            bool wasViewing = viewing;
            if (wasViewing)
            {
                CloseViewer(); // suelta el archivo (un clip en reproducción lo tiene abierto)
            }
            string err = null;
            bool ok = false;
            for (int attempt = 0; attempt < 4 && !ok; attempt++)
            {
                ok = RecycleBin.Delete(item.Path, out err);
                if (!ok)
                {
                    System.Threading.Thread.Sleep(150);
                }
            }
            if (!ok)
            {
                logger.Warn("Galería: no se pudo borrar " + item.Name + " (" + err + ")");
                if (wasViewing)
                {
                    OpenViewer();
                    HideVideoForDialog();
                }
                delFailed = true;
                delBody.Text = Loc.T("No se pudo borrar el archivo. Puede que esté en uso.");
                PaintDeleteDialog();
                return;
            }
            logger.Info("Galería: " + (item.IsVideo ? "clip" : "captura") + " enviado a la Papelera: " + item.Name);
            thumbCache.Remove(item.Path);
            durCache.Remove(item.Path);
            gal.Remove(item); // es la misma lista que guarda el plugin: la cuenta del menú se actualiza sola
            CloseDeleteDialog();
            if (gal.Count == 0)
            {
                Cancel();
                return;
            }
            selected = Math.Min(selected, gal.Count - 1);
            if (wasViewing)
            {
                OpenViewer();
            }
            else
            {
                UpdateSelection();
            }
        }

        // ---------------- Visor (imagen o clip a pantalla completa) ----------------

        // Sustituye {A} {X} {Y} {L1} {R1} {L2} {R2} {R3} por los nombres de botón del estilo elegido (Xbox, PlayStation o Nintendo).
        private string PadText(string t)
        {
            if (string.IsNullOrEmpty(t) || t.IndexOf('{') < 0)
            {
                return t;
            }
            string a = "A", b = "B", x = "X", y = "Y", l1 = "LB", r1 = "RB", l2 = "LT", r2 = "RT", r3 = "RS";
            if (string.Equals(buttonStyle, "PlayStation", StringComparison.OrdinalIgnoreCase))
            {
                a = "✕"; b = "○"; x = "□"; y = "△"; l1 = "L1"; r1 = "R1"; l2 = "L2"; r2 = "R2"; r3 = "R3";
            }
            else if (string.Equals(buttonStyle, "Nintendo", StringComparison.OrdinalIgnoreCase))
            {
                a = "B"; b = "A"; x = "Y"; y = "X"; l1 = "L"; r1 = "R"; l2 = "ZL"; r2 = "ZR"; r3 = "R3";
            }
            return t.Replace("{A}", a).Replace("{B}", b).Replace("{X}", x).Replace("{Y}", y).Replace("{L1}", l1).Replace("{R1}", r1)
                    .Replace("{L2}", l2).Replace("{R2}", r2).Replace("{R3}", r3);
        }

        private void ButtonLabels(out string accept, out string back)
        {
            accept = "A";
            back = "B";
            if (string.Equals(buttonStyle, "PlayStation", StringComparison.OrdinalIgnoreCase))
            {
                accept = "✕";
                back = "○";
            }
            else if (string.Equals(buttonStyle, "Nintendo", StringComparison.OrdinalIgnoreCase))
            {
                accept = "B";
                back = "A";
            }
        }

        private void BuildViewer()
        {
            viewer = new Grid { Background = new SolidColorBrush(Color.FromArgb(245, 5, 6, 9)), Visibility = Visibility.Collapsed };
            viewImg = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(60, 60, 60, 140) };
            RenderOptions.SetBitmapScalingMode(viewImg, BitmapScalingMode.HighQuality);
            viewMedia = new ClipPlayer
            {
                Margin = new Thickness(60, 60, 60, 140),
                Visibility = Visibility.Collapsed
            };
            viewMedia.Volume = 1.0;
            viewMedia.ScrubbingEnabled = true;
            RenderOptions.SetBitmapScalingMode(viewMedia, BitmapScalingMode.LowQuality);
            viewMedia.MediaOpened += (s, e) =>
            {
                // La sesión de audio del clip se crea al empezar a sonar: se vuelve a quitar el silencio ya con el clip en marcha.
                KickClipAudio();
                AnalyzeClipAudio();
                try
                {
                    logger.Info("Clip abierto: " + viewMedia.NaturalVideoWidth + "x" + viewMedia.NaturalVideoHeight +
                                ", duración " + (viewMedia.NaturalDuration.HasTimeSpan ? viewMedia.NaturalDuration.TimeSpan.ToString() : "?") +
                                ", audio: " + viewMedia.HasAudio);
                }
                catch
                {
                }
            };
            viewMedia.MediaFailed += (s, e) =>
            {
                mediaFailed = true;
                mediaPlaying = false;
                viewHint.Text = Loc.T("No se puede reproducir este clip aquí. Pulsa aceptar para abrirlo con el reproductor de Windows.");
            };
            viewMedia.MediaEnded += (s, e) =>
            {
                viewMedia.Pause();
                mediaPlaying = false;
            };
            viewCaption = new TextBlock
            {
                FontSize = 24,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(80, 0, 80, 84)
            };
            viewHint = new TextBlock
            {
                FontSize = 22,
                Foreground = MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(80, 0, 80, 40)
            };
            viewer.Children.Add(viewImg);
            viewer.Children.Add(viewMedia);
            viewer.Children.Add(viewCaption);
            viewer.Children.Add(viewHint);
            Grid track = new Grid { Width = 1760, Height = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 128) };
            track.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
            viewProgressFill = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Children.Add(viewProgressFill);
            viewer.Children.Add(track);
            viewNoAudio = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 40, 0), Visibility = Visibility.Collapsed, ToolTip = Loc.T("Este clip no tiene pista de audio") };
            viewNoAudio.Children.Add(SmallIcon("volume-x", MutedBrush, 36));
            viewer.Children.Add(viewNoAudio);
            root.Children.Add(viewer);
        }

        private void OpenViewer()
        {
            if (gal == null || gal.Count == 0)
            {
                return;
            }
            viewing = true;
            viewer.Visibility = Visibility.Visible;
            ShowViewerItem();
        }

        private void ShowViewerItem()
        {
            CaptureItem item = gal[selected];
            string acc, back;
            ButtonLabels(out acc, out back);
            viewCaptionBase = item.Name + "   ·   " + item.Time.ToString("g") + "   ·   " + (selected + 1) + " / " + gal.Count;
            viewCaption.Text = viewCaptionBase;
            mediaFailed = false;
            audioUnsupported = false;
            if (viewNoAudio != null)
            {
                viewNoAudio.Visibility = Visibility.Collapsed;
            }
            try
            {
                viewMedia.Stop();
            }
            catch
            {
            }
            if (item.IsVideo)
            {
                viewImg.Source = null;
                viewMedia.Visibility = Visibility.Visible;
                viewHint.Text = Loc.T("◀ ▶ Retroceder / adelantar 10 s     ▲ ▼ Clip anterior / siguiente     {0} Pausa / Reanudar     {1} Cerrar", acc, back)
                                + "     " + Loc.T("{0} Borrar", YLabel());
                try
                {
                    // El audio del clip sale de mpv (otro proceso): Playnite se queda silenciado.
                    SetClipAudio(false);
                    viewMedia.Source = new Uri(item.Path);
                    viewMedia.Play();
                    mediaPlaying = true;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo reproducir el clip");
                    mediaFailed = true;
                }
            }
            else
            {
                viewMedia.Visibility = Visibility.Collapsed;
                viewMedia.Source = null;
                SetClipAudio(false);
                viewHint.Text = Loc.T("◀ ▶ Cambiar     {0} Cerrar", back) + "     " + Loc.T("{0} Borrar", YLabel());
                try
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    // Resolución original (hasta 3840 px de ancho): a 1920 se veía borrosa en pantallas 4K.
                    if (SourceWidth(item.Path) > 3840)
                    {
                        bi.DecodePixelWidth = 3840;
                    }
                    bi.UriSource = new Uri(item.Path);
                    bi.EndInit();
                    bi.Freeze();
                    viewImg.Source = bi;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo abrir la captura");
                    viewImg.Source = null;
                }
            }
        }

        private void CloseViewer()
        {
            CloseAchDetail();
            CloseAchGuide();
            if (viewer == null)
            {
                return;
            }
            viewing = false;
            try
            {
                viewMedia.Stop();
                viewMedia.Source = null;
            }
            catch
            {
            }
            SetClipAudio(false);
            viewImg.Source = null;
            viewer.Visibility = Visibility.Collapsed;
        }

        // Comprueba qué pistas trae el clip y qué entiende de ellas el reproductor de WPF, para avisar si falta el sonido.
        private void AnalyzeClipAudio()
        {
            if (gal == null || selected < 0 || selected >= gal.Count)
            {
                return;
            }
            string path = gal[selected].Path;
            bool wpfAudio = false;
            try
            {
                wpfAudio = viewMedia.HasAudio;
            }
            catch
            {
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                string desc;
                bool hasTrack = Mp4Info.HasAudioTrack(path, out desc);
                logger.Info("Clip pistas: " + desc + " | el visor detecta audio: " + wpfAudio);
                if (wpfAudio)
                {
                    return;
                }
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!viewing || gal == null || selected >= gal.Count || gal[selected].Path != path)
                        {
                            return;
                        }
                        string acc, back;
                        ButtonLabels(out acc, out back);
                        if (hasTrack)
                        {
                            audioUnsupported = true;
                            viewHint.Text = Loc.T("◀ ▶ Retroceder / adelantar 10 s     ▲ ▼ Clip anterior / siguiente     {0} Abrir con el reproductor de Windows (con sonido)     {1} Cerrar", acc, back);
                        }
                        else if (desc.IndexOf("no mp4", StringComparison.Ordinal) < 0)
                        {
                            // Sin pista de audio no hay nada que oír: no se quita el silencio de Playnite (su música).
                            SetClipAudio(false);
                            if (viewNoAudio != null)
                            {
                                viewNoAudio.Visibility = Visibility.Visible;
                            }
                            UpdateClipClock();
                        }
                    }));
                }
                catch
                {
                }
            });
        }

        private void KickClipAudio()
        {
            try
            {
                Action<bool> h = ClipAudio;
                if (h != null && clipAudioOn)
                {
                    h(true);
                    DispatcherTimer once = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                    once.Tick += (s2, e2) =>
                    {
                        once.Stop();
                        if (clipAudioOn)
                        {
                            h(true);
                        }
                    };
                    once.Start();
                }
            }
            catch
            {
            }
        }

        private void SetClipAudio(bool on)
        {
            if (clipAudioOn == on)
            {
                return;
            }
            clipAudioOn = on;
            try
            {
                Action<bool> h = ClipAudio;
                if (h != null)
                {
                    h(on);
                }
            }
            catch
            {
            }
        }

        // Izquierda/derecha: en un clip salta 10 s; en una captura pasa a la anterior/siguiente.
        private void ViewSeek(int dir)
        {
            if (gal == null || selected < 0 || selected >= gal.Count)
            {
                return;
            }
            if (!gal[selected].IsVideo)
            {
                ViewStep(dir);
                return;
            }
            if (mediaFailed)
            {
                return;
            }
            try
            {
                TimeSpan pos = viewMedia.Position + TimeSpan.FromSeconds(10 * dir);
                if (pos < TimeSpan.Zero)
                {
                    pos = TimeSpan.Zero;
                }
                if (viewMedia.NaturalDuration.HasTimeSpan && pos > viewMedia.NaturalDuration.TimeSpan)
                {
                    pos = viewMedia.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(200);
                    if (pos < TimeSpan.Zero)
                    {
                        pos = TimeSpan.Zero;
                    }
                }
                viewMedia.Position = pos;
                if (!mediaPlaying && dir < 0)
                {
                    // Si el clip había terminado, retroceder lo deja listo para verse de nuevo.
                    viewMedia.Play();
                    mediaPlaying = true;
                }
                UpdateClipClock();
            }
            catch
            {
            }
        }

        private void UpdateClipClock()
        {
            if (!viewing || gal == null || selected < 0 || selected >= gal.Count || !gal[selected].IsVideo || mediaFailed)
            {
                return;
            }
            try
            {
                string cur = viewMedia.Position.ToString(@"mm\:ss");
                string tot = viewMedia.NaturalDuration.HasTimeSpan ? viewMedia.NaturalDuration.TimeSpan.ToString(@"mm\:ss") : "--:--";
                viewCaption.Text = viewCaptionBase + "   ·   " + cur + " / " + tot;
                double total = viewMedia.NaturalDuration.HasTimeSpan ? viewMedia.NaturalDuration.TimeSpan.TotalSeconds : 0;
                double ratio = total > 0 ? Math.Max(0, Math.Min(1, viewMedia.Position.TotalSeconds / total)) : 0;
                viewProgressFill.Width = 1760 * ratio;
            }
            catch
            {
            }
        }

        private void ViewStep(int d)
        {
            if (gal == null)
            {
                return;
            }
            int ni = selected + d;
            if (ni < 0 || ni >= gal.Count)
            {
                return;
            }
            selected = ni;
            ShowViewerItem();
        }

        private void ViewAccept()
        {
            CaptureItem item = gal[selected];
            if (!item.IsVideo)
            {
                return;
            }
            if (mediaFailed || audioUnsupported)
            {
                try
                {
                    if (audioUnsupported)
                    {
                        viewMedia.Pause();
                        mediaPlaying = false;
                    }
                    Func<string, bool> ext = OpenExternalVideo;
                    if (ext == null || !ext(item.Path))
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Path) { UseShellExecute = true });
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "No se pudo abrir el clip con el reproductor");
                }
                return;
            }
            if (mediaPlaying)
            {
                viewMedia.Pause();
                mediaPlaying = false;
            }
            else
            {
                viewMedia.Play();
                mediaPlaying = true;
            }
        }

        private void RenderAchWindow()
        {
            if (achPanel == null || ach == null)
            {
                return;
            }
            int n = ach.Count;
            int start = Math.Max(0, Math.Min(selected - AchVisible / 2, n - AchVisible));
            int end = Math.Min(n, start + AchVisible);
            if (start != achCacheStart || end != achCacheEnd || achCache.Count != end - start)
            {
                // Cambia la ventana visible: se reconstruyen las filas (a 6 por página, es barato).
                achPanel.Children.Clear();
                achCache.Clear();
                for (int i = start; i < end; i++)
                {
                    UIElement r = BuildAchRow(ach[i], i == selected);
                    achCache.Add(r);
                    achPanel.Children.Add(r);
                }
                achCacheStart = start;
                achCacheEnd = end;
                achCacheSel = selected;
            }
            else if (achCacheSel != selected)
            {
                // Solo cambia la selección: se reconstruyen las dos filas afectadas, no las seis.
                int oldSlot = achCacheSel - start;
                int newSlot = selected - start;
                if (oldSlot >= 0 && oldSlot < achCache.Count)
                {
                    ReplaceAchRow(oldSlot, start + oldSlot, false);
                }
                if (newSlot >= 0 && newSlot < achCache.Count)
                {
                    ReplaceAchRow(newSlot, start + newSlot, true);
                }
                achCacheSel = selected;
            }
            if (achPos != null)
            {
                achPos.Text = n == 0 ? "0 / 0" : (selected + 1) + " / " + n;
            }
            RenderAchTabs();
        }

        private void ReplaceAchRow(int slot, int index, bool sel)
        {
            UIElement r = BuildAchRow(ach[index], sel);
            int pos = achPanel.Children.IndexOf(achCache[slot]);
            if (pos < 0)
            {
                return;
            }
            achPanel.Children.RemoveAt(pos);
            achPanel.Children.Insert(pos, r);
            achCache[slot] = r;
        }

        private void RenderAchTabs()
        {
            if (achTabs == null || achAll == null)
            {
                return;
            }
            int got = achAll.Count(a => a.Unlocked);
            string[] names =
            {
                Loc.T("Todos") + " " + achAll.Count,
                Loc.T("Conseguidos") + " " + got,
                Loc.T("Pendientes") + " " + (achAll.Count - got)
            };
            achTabs.Children.Clear();
            for (int i = 0; i < names.Length; i++)
            {
                bool on = i == achFilter;
                // La pestaña activa, en pastilla clara (como la fila elegida); las demás, en cristal con el texto apagado.
                achTabs.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(22),
                    Height = 44,
                    Padding = new Thickness(22, 0, 22, 0),
                    Margin = new Thickness(0, 0, 12, 0),
                    Background = on ? SelBrush : RowBrush,
                    BorderBrush = on ? null : GlassEdge,
                    BorderThickness = new Thickness(on ? 0 : 1),
                    Child = new TextBlock
                    {
                        Text = names[i],
                        FontSize = 21,
                        FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = on ? SelTextBrush : MutedBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
        }

        // Izquierda / derecha en logros: cambia entre Todos, Conseguidos y Pendientes.
        private void CycleAchFilter(int delta)
        {
            achFilter = (achFilter + delta + 3) % 3;
            ApplyAchFilter();
        }

        private void ApplyAchFilter()
        {
            if (achAll == null)
            {
                return;
            }
            int f = achFilter;
            ach = f == 0 ? achAll : achAll.Where(a => f == 1 ? a.Unlocked : !a.Unlocked).ToList();
            entries = new List<MenuEntry>();
            for (int i = 0; i < ach.Count; i++)
            {
                entries.Add(new MenuEntry(null, null));
            }
            selected = 0;
            achCache.Clear();
            achCacheStart = -1;
            achCacheEnd = -1;
            achCacheSel = -1;
            if (achPanel != null)
            {
                achPanel.Children.Clear();
            }
            UpdateSelection();
        }

        // Convierte el icono a escala de grises (sin efectos de GPU, que aquí no están disponibles).
        private static ImageSource Grayscale(ImageSource src)
        {
            BitmapSource bs = src as BitmapSource;
            if (bs == null)
            {
                return src;
            }
            FormatConvertedBitmap g = new FormatConvertedBitmap(bs, PixelFormats.Gray8, null, 0);
            g.Freeze();
            return g;
        }

        private static ImageSource LoadIcon(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            ImageSource img;
            if (iconCache.TryGetValue(path, out img))
            {
                return img;
            }
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 144;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
            catch
            {
                img = null;
            }
            iconCache[path] = img;
            return img;
        }

        private UIElement BuildAchRow(AchievementItem a, bool sel)
        {
            bool secret = a.Hidden && !a.Unlocked;
            // Logro conseguido y seleccionado: fila blanca con tinte crema, borde dorado y una pasada de luz al llegar.
            bool gold = sel && a.Unlocked && !secret;
            Brush main = sel ? SelTextBrush : TextBrush;
            Brush muted = gold ? GoldMuted : (sel ? Make("#4A5168") : MutedBrush);

            Border b = new Border
            {
                CornerRadius = new CornerRadius(16),
                Padding = gold ? new Thickness(10) : new Thickness(12),
                BorderThickness = gold ? new Thickness(2) : new Thickness(0),
                BorderBrush = gold ? GoldEdge : null,
                Margin = new Thickness(0, 0, 0, 10),
                Background = gold ? GoldRow : (sel ? SelBrush : RowBrush),
                Height = 96
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            ImageSource icon = secret ? null : LoadIcon(a.IconPath);
            UIElement iconEl;
            if (icon != null)
            {
                // Pendiente: icono apagado; sobre la fila enfocada (clara) se apaga menos para que no desaparezca.
                Image im = new Image { Source = icon, Width = 64, Height = 64, Stretch = Stretch.Uniform, Opacity = a.Unlocked ? 1.0 : (sel ? 0.75 : 0.38) };
                if (!a.Unlocked)
                {
                    // Los iconos de logros pendientes vienen en color: se pasan a gris de verdad.
                    im.Source = Grayscale(icon);
                }
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                iconEl = im;
            }
            else
            {
                Shapes.Path p = MakeIcon(secret ? "lock" : "trophy");
                p.Stroke = gold ? Brushes.White : (sel ? SelTextBrush : MutedBrush);
                iconEl = new Border
                {
                    Width = 64,
                    Height = 64,
                    CornerRadius = new CornerRadius(14),
                    Background = gold ? GoldBadge : (sel ? BadgeSelBrush : BadgeBrush),
                    Child = new Viewbox
                    {
                        Width = 30,
                        Height = 30,
                        Child = new Canvas { Width = 24, Height = 24, Children = { p } }
                    }
                };
            }
            Grid.SetColumn(iconEl, 0);
            g.Children.Add(iconEl);

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 16, 0) };
            text.Children.Add(new TextBlock
            {
                Text = secret ? Loc.T("Logro secreto") : a.Name,
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                Foreground = main,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            string desc = secret ? Loc.T("Sigue jugando para descubrirlo.") : a.Description;
            if (!string.IsNullOrWhiteSpace(desc))
            {
                text.Children.Add(new TextBlock
                {
                    Text = desc,
                    FontSize = 16,
                    Foreground = muted,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 42,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            string extra = null;
            if (a.Unlocked)
            {
                extra = a.UnlockTime.HasValue ? Loc.T("Conseguido el {0}", a.UnlockTime.Value.ToShortDateString()) : Loc.T("Conseguido");
            }
            if (extra != null)
            {
                text.Children.Add(new TextBlock
                {
                    Text = extra,
                    FontSize = 16,
                    Foreground = gold ? GoldText : muted,
                    FontWeight = gold ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            if (!secret && a.Percent.HasValue)
            {
                StackPanel rarity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                bool rare = a.Percent.Value < 10;
                bool veryRare = a.Percent.Value < 5;
                rarity.Children.Add(new TextBlock
                {
                    Text = a.Percent.Value.ToString("0.#") + " %",
                    FontSize = 22,
                    FontWeight = FontWeights.SemiBold,
                    // Mismo color que el trofeo del logro (bronce, plata, oro o platino).
                    Foreground = Make(sel ? TierOnLight[TrophyTier(a)] : TierText[TrophyTier(a)]),
                    Opacity = a.Unlocked || sel ? 1.0 : 0.85,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                rarity.Children.Add(new TextBlock
                {
                    Text = veryRare ? Loc.T("Muy raro") : (rare ? Loc.T("Raro") : Loc.T("de jugadores")),
                    FontSize = 15,
                    Foreground = muted,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                Grid.SetColumn(rarity, 2);
                g.Children.Add(rarity);
            }
            // Barra de progreso (logros por etapas, p. ej. 210 / 666) a la derecha, con el número debajo.
            if (!secret && !a.Unlocked && a.ProgressDenom.HasValue && a.ProgressDenom.Value > 0)
            {
                double frac = Math.Max(0, Math.Min(1, (double)(a.ProgressNum ?? 0) / a.ProgressDenom.Value));
                StackPanel prog = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 18, 0), Width = 170 };
                Grid bar = new Grid { Height = 9 };
                bar.Children.Add(new Border { Background = sel ? Make("#22000000") : Make("#33FFFFFF"), CornerRadius = new CornerRadius(4.5) });
                if (frac > 0)
                {
                    bar.Children.Add(new Border
                    {
                        Background = Make("#E6A82B"),
                        CornerRadius = new CornerRadius(4.5),
                        Width = Math.Max(9, 170 * frac),
                        HorizontalAlignment = HorizontalAlignment.Left
                    });
                }
                prog.Children.Add(bar);
                prog.Children.Add(new TextBlock
                {
                    Text = (a.ProgressNum ?? 0) + " / " + a.ProgressDenom.Value,
                    FontSize = 17,
                    Foreground = muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 5, 0, 0)
                });
                Grid.SetColumn(prog, 3);
                g.Children.Add(prog);
            }

            // Trofeo según lo raro que sea el logro: color si está conseguido, gris apagado si no.
            // Conseguido: copa de su color. Pendiente: también de su color (se ve qué grado falta), pero apagada.
            // Secreto: copa gris, sin pistas.
            UIElement trophy = TrophyIcon(TrophyTier(a), !secret, sel, 54);
            trophy.Opacity = a.Unlocked ? 1 : (secret ? 0.85 : (sel ? 0.8 : 0.42));
            Grid.SetColumn(trophy, 4);
            g.Children.Add(trophy);
            b.Child = g;
            return b;
        }

        // Tipo de trofeo: 0 bronce, 1 plata, 2 oro, 3 platino. Se usa el del plugin de logros; si no lo trae,
        // estos umbrales del % global de jugadores.
        // Mismos límites que usa el plugin de logros: ultra raro hasta 5 %, raro hasta 20 %, poco común hasta 50 %.
        private const double SilverBelow = 50, GoldBelow = 20, PlatinumBelow = 5;

        internal static int TrophyTier(AchievementItem a)
        {
            // El tipo de trofeo lo define el plugin de logros para cada juego; el % solo se usa si no hay dato.
            if (a.Trophy.HasValue)
            {
                return Math.Max(0, Math.Min(3, a.Trophy.Value));
            }
            if (!a.Percent.HasValue)
            {
                return 0;
            }
            double p = a.Percent.Value;
            return p <= PlatinumBelow ? 3 : (p <= GoldBelow ? 2 : (p <= SilverBelow ? 1 : 0));
        }

        private static readonly string[] TierColor = { "#D98A3D", "#C5CEDB", "#FFC83D", "#8FD3FF" };
        private static readonly string[] TierColorSel = { "#B8651B", "#8A97A8", "#D9A000", "#3B9BD6" };

        // Copa rellena con degradado del color del nivel (bronce, plata, oro, platino). Pinceles congelados, se crean una vez.
        private static readonly string[] TierLight = { "#E8A25F", "#D3DAE6", "#FFD95A", "#9ADCFF" };
        private static readonly string[] TierText = { "#F0A560", "#D3DAE6", "#FFD95A", "#7FD0FF" };
        private static readonly string[] TierDark = { "#B8651B", "#8A97A8", "#D9A000", "#3B9BD6" };
        // Los mismos grados, oscuros, para leerse sobre la fila enfocada (blanca o crema).
        private static readonly string[] TierOnLight = { "#8A4A14", "#4A5568", "#8A6400", "#1F6FA8" };
        private static readonly Brush[] TierFill = MakeTierFills();

        private static Brush[] MakeTierFills()
        {
            Brush[] r = new Brush[4];
            for (int i = 0; i < 4; i++)
            {
                r[i] = MakeVertical(TierLight[i], TierDark[i]);
            }
            return r;
        }

        // Copa de trofeo estilo consola: cáliz ancho con borde claro, asas curvas, pie y peana. Con color (bronce, plata, oro,
        // platino) lleva degradado, brillo y una sombra suave del propio color; sin conseguir, queda en gris liso.
        // Imágenes de los trofeos (carpeta «trophies» de la extensión): bronce, plata, oro, platino y pendiente. Se cargan una vez.
        private static readonly string[] TrophyFiles = { "bronze.png", "silver.png", "gold.png", "platinum.png", "locked.png" };
        private static ImageSource[] trophyImages;

        private static ImageSource TrophyImage(int index)
        {
            if (trophyImages == null)
            {
                ImageSource[] imgs = new ImageSource[TrophyFiles.Length];
                try
                {
                    string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(MenuWindow).Assembly.Location) ?? "", "trophies");
                    for (int i = 0; i < TrophyFiles.Length; i++)
                    {
                        string file = System.IO.Path.Combine(dir, TrophyFiles[i]);
                        if (!System.IO.File.Exists(file))
                        {
                            continue;
                        }
                        BitmapImage bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.UriSource = new Uri(file);
                        bi.EndInit();
                        bi.Freeze();
                        imgs[i] = bi;
                    }
                }
                catch (Exception ex)
                {
                    logger.Info("Trofeos: no se pudieron cargar las imágenes (" + ex.Message + "); se usan los dibujados.");
                }
                trophyImages = imgs;
            }
            return index >= 0 && index < trophyImages.Length ? trophyImages[index] : null;
        }

        private UIElement TrophyIcon(int tier, bool colored, bool sel, double size)
        {
            // Trofeo metálico (imagen). Si falta el archivo, se dibuja la copa de siempre.
            ImageSource pic = TrophyImage(colored ? Math.Max(0, Math.Min(3, tier)) : 4);
            if (pic != null)
            {
                Image im = new Image { Source = pic, Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                return im;
            }
            Brush fill = colored ? TierFill[tier] : (sel ? Make("#B3BAC8") : MutedBrush);
            Brush dark = colored ? Make(TierDark[tier]) : (sel ? Make("#8A93A6") : MutedBrush);
            Brush light = colored ? Make(TierLight[tier]) : fill;
            Shapes.Path handles = new Shapes.Path
            {
                Stroke = dark,
                StrokeThickness = 3.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = Geometry.Parse("M 13 9 H 8.5 C 5.5 9 5 12 6 15 C 7.2 18.6 10.5 20.8 14.6 21.4 M 35 9 H 39.5 C 42.5 9 43 12 42 15 C 40.8 18.6 37.5 20.8 33.4 21.4")
            };
            Shapes.Path bowl = new Shapes.Path { Fill = fill, Data = Geometry.Parse("M 12 5 H 36 V 13 C 36 21.5 31 27.5 24 27.5 C 17 27.5 12 21.5 12 13 Z") };
            Shapes.Path rim = new Shapes.Path { Fill = light, Data = Geometry.Parse("M 11 4 H 37 A 1.5 1.5 0 0 1 37 7 H 11 A 1.5 1.5 0 0 1 11 4 Z") };
            Shapes.Path stem = new Shapes.Path { Fill = dark, Data = Geometry.Parse("M 21.5 27 H 26.5 L 27.5 34 H 20.5 Z") };
            Shapes.Path foot = new Shapes.Path { Fill = fill, Data = Geometry.Parse("M 17 34 H 31 C 32.5 34 33.5 35 33.5 36.5 V 38 H 14.5 V 36.5 C 14.5 35 15.5 34 17 34 Z") };
            Shapes.Path plinth = new Shapes.Path { Fill = dark, Data = Geometry.Parse("M 13 38 H 35 A 2 2 0 0 1 37 40 V 42 A 2 2 0 0 1 35 44 H 13 A 2 2 0 0 1 11 42 V 40 A 2 2 0 0 1 13 38 Z") };
            Shapes.Path shine = new Shapes.Path
            {
                Stroke = Brushes.White,
                Opacity = colored ? 0.6 : 0.25,
                StrokeThickness = 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = Geometry.Parse("M 17 10 V 14 C 17 17 18 19.5 19.8 21.5")
            };
            Canvas art = new Canvas { Width = 48, Height = 48, Children = { handles, bowl, rim, stem, foot, plinth, shine } };
            if (colored && size >= 36)
            {
                // Resplandor del color del trofeo (solo en tamaños grandes: en los pequeños emborrona).
                art.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = (Color)ColorConverter.ConvertFromString(TierColor[tier]),
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.45
                };
            }
            return new Viewbox
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Child = art
            };
        }

        // Pasos del dorado de los logros conseguidos (pinceles congelados, se crean una vez).
        private static readonly Brush GoldEdge = Make("#F0C24F");
        private static readonly Brush GoldText = Make("#9A6A0A");
        private static readonly Brush GoldMuted = Make("#6B5A2A");
        private static readonly Brush GoldRow = MakeVertical("#FFFDF6", "#F6ECD2");
        private static readonly Brush GoldBadge = MakeDiagonal("#FFD76A", "#D99A1C");
        private static readonly Brush GoldStreak = MakeStreak();

        private static Brush MakeVertical(string top, string bottom)
        {
            LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(top), 0));
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(bottom), 1));
            g.Freeze();
            return g;
        }

        private static Brush MakeDiagonal(string a, string b)
        {
            LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(a), 0));
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(b), 1));
            g.Freeze();
            return g;
        }

        private static Brush MakeStreak()
        {
            LinearGradientBrush g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 196, 64), 0.0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(150, 255, 196, 64), 0.5));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 196, 64), 1.0));
            g.Freeze();
            return g;
        }

        // Una franja de luz dorada que cruza la fila una sola vez (unos 0,6 s). Sin animaciones continuas.
        private UIElement BuildGoldSweep()
        {
            TranslateTransform move = new TranslateTransform(-220, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(new SkewTransform(-20, 0));
            tg.Children.Add(move);
            Border streak = new Border
            {
                Width = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = GoldStreak,
                RenderTransform = tg,
                IsHitTestVisible = false
            };
            Grid.SetColumnSpan(streak, 3);
            if (UiFeedback.Animations)
            {
                move.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(-220, 1500, TimeSpan.FromMilliseconds(650)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            }
            else
            {
                streak.Visibility = Visibility.Collapsed;
            }
            return streak;
        }

        // Color de cada tipo de acción (boceto A2).
        // Color de una fila: el suyo propio o, si se eligió un único acento, ese (menos «Finalizar juego» y lo peligroso, siempre en rojo).
        private static Brush RowColor(MenuEntry e)
        {
            Color? single = MenuLook.SingleAccent();
            if (single == null || e == null || e.Glyph == null)
            {
                return ActionColor(e != null ? e.Glyph : null);
            }
            if (e.Glyph == "circle-x" || e.Glyph == "x" || e.Danger)
            {
                return Make("#EF4444");
            }
            return Frozen(single.Value);
        }

        private static Brush ActionColor(string glyph)
        {
            switch (glyph)
            {
                case "play": return Make("#3F8CFF");
                case "camera": return Make("#1FB5A0");
                case "video": return Make("#8B5CF6");
                case "images": return Make("#F59E0B");
                case "trophy": return Make("#EAB308");
                case "house":
                case "lock": return Make("#64748B");
                case "circle-x": return Make("#EF4444");
                case "power": return Make("#EC4899");
                case "music": return Make("#22C55E");
                case "check": return Make("#22C55E");
                case "download": return Make("#0EA5E9");
                case "record": return Make("#F43F5E");
                case "x": return Make("#EF4444");
                case "arrow-left": return Make("#64748B");
                case "moon": return Make("#6366F1");
                case "refresh-cw": return Make("#F59E0B");
                default: return null;
            }
        }

        // Medidas de las filas según el tamaño de texto elegido (y las filas discretas, más pequeñas).
        private static double BadgeSz(MenuEntry e)
        {
            return 56 * MenuLook.TextScale * (e != null && e.Compact ? 0.72 : 1.0);
        }

        private static double IconSz(MenuEntry e)
        {
            return 32 * MenuLook.TextScale * (e != null && e.Compact ? 0.72 : 1.0);
        }

        private UIElement BuildRow(int index)
        {
            MenuEntry e = entries[index];
            double ts = MenuLook.TextScale;
            double cs = e.Compact ? 0.82 : 1.0;
            double bsz = BadgeSz(e);
            Border b = new Border
            {
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(14, e.Compact ? 3 : 8, 22, e.Compact ? 3 : 8),
                BorderThickness = new Thickness(1),
                BorderBrush = MenuLook.Minimal ? Brushes.Transparent : GlassEdge,
                Background = MenuLook.Minimal ? Brushes.Transparent : null,
                Cursor = Cursors.Hand,
                Width = listW,
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform(0, 0) } }
            };
            Grid g = new Grid { ClipToBounds = true };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(bsz + 20 * ts) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Shapes.Path icon = MakeIcon(e.Glyph);
            Viewbox iconBox = new Viewbox
            {
                Width = IconSz(e),
                Height = IconSz(e),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas { Width = 24, Height = 24, Children = { icon } }
            };
            bool fullBleed = false;
            if (e.Image != null)
            {
                // El logo llena toda la insignia (esquinas redondeadas). Si no trae cuadrado propio, la base toma su color.
                fullBleed = true;
                if (!AppIcon.IsFullBleed(e.Image))
                {
                    Color? pc = AppIcon.PlateColor(e.Image);
                    SolidColorBrush pb = pc.HasValue ? new SolidColorBrush(pc.Value) : new SolidColorBrush(Color.FromRgb(0x1A, 0x1F, 0x2B));
                    pb.Freeze();
                    e.PlateBrush = pb;
                }
                else
                {
                    e.PlateBrush = Brushes.Transparent;
                }
                Image appIcon = new Image { Source = e.Image, Width = bsz, Height = bsz, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(appIcon, BitmapScalingMode.HighQuality);
                iconBox.Width = bsz;
                iconBox.Height = bsz;
                iconBox.Child = appIcon;
            }
            if (e.Platinum)
            {
                iconBox.Width = 48 * ts;
                iconBox.Height = 48 * ts;
                iconBox.Child = TrophyIcon(3, true, false, 48 * ts);
            }
            Border badge = new Border
            {
                Width = bsz,
                Height = bsz,
                CornerRadius = new CornerRadius(16 * bsz / 56),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = fullBleed,
                Child = iconBox
            };
            if (fullBleed)
            {
                badge.Clip = new RectangleGeometry(new Rect(0, 0, bsz, bsz), 16 * bsz / 56, 16 * bsz / 56);
            }
            TextBlock label = new TextBlock
            {
                FontSize = 27 * ts * cs,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.Text = e.Text ?? "";
            TextBlock descBlock = new TextBlock
            {
                Text = PadText(e.Desc ?? ""),
                FontSize = (e.MainMusic && !e.OpenOnly ? 16 : 19) * ts,
                Foreground = MutedBrush,
                Visibility = Visibility.Collapsed,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            };
            descs.Add(string.IsNullOrEmpty(e.Desc) ? null : descBlock);
            StackPanel textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textPanel.Children.Add(label);
            textPanel.Children.Add(descBlock);
            Grid.SetColumn(badge, 0);
            Grid.SetColumn(textPanel, 1);
            Brush accent = RowColor(e);
            if (e.Platinum && !e.AccentColor.HasValue)
            {
                e.AccentColor = (Color)ColorConverter.ConvertFromString("#5BB8EE");
            }
            if (e.AccentColor.HasValue)
            {
                SolidColorBrush ab = new SolidColorBrush(e.AccentColor.Value);
                ab.Freeze();
                accent = ab;
            }
            badge.Background = accent != null ? BadgeGradient(accent) : BadgeBrush;
            badge.Tag = accent;
            // Franja de color en el borde izquierdo de la fila (estilo «Tarjetas»): sigue la curva de las esquinas
            // y solo se ve en la opción activa. Cubre el relleno de la fila con márgenes negativos.
            Border bar = new Border
            {
                CornerRadius = new CornerRadius(20),
                BorderThickness = new Thickness(6, 0, 0, 0),
                BorderBrush = accent != null ? BarWhite : SelTextBrush,
                Margin = new Thickness(-15, e.Compact ? -4 : -9, -23, e.Compact ? -4 : -9),
                Opacity = 0,
                IsHitTestVisible = false
            };
            accents.Add(MenuLook.Minimal ? null : bar);
            g.Children.Add(badge);
            g.Children.Add(textPanel);
            if (!string.IsNullOrEmpty(e.Right))
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock right = new TextBlock
                {
                    Text = e.Right,
                    FontSize = 22 * ts * cs,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(16, 0, 6, 0)
                };
                Grid.SetColumn(right, 2);
                g.Children.Add(right);
                rights.Add(right);
            }
            else
            {
                rights.Add(null);
            }
            Grid wrap = new Grid();
            wrap.Children.Add(g);
            if (!MenuLook.Minimal)
            {
                wrap.Children.Add(bar);
            }
            // Separador de grupo: una línea fina en el hueco que queda encima de la primera fila de cada grupo.
            if (MenuLook.Separators && index > 0 && entries[index - 1].Group != e.Group)
            {
                wrap.Children.Add(new Border
                {
                    Height = 1,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(-4, -(RowGapBase() + RowGapSep()) / 2 - 9, 6, 0),
                    Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                    IsHitTestVisible = false
                });
            }
            b.Child = wrap;

            int captured = index;
            b.MouseLeftButtonUp += (s, ev) =>
            {
                selected = captured;
                UpdateSelection();
                Accept();
            };
            b.MouseEnter += (s, ev) =>
            {
                // Solo si el ratón se ha movido de verdad hace un momento: al reconstruir la pantalla, Windows avisa de
                // «ratón encima» a la fila que queda bajo un puntero parado y el cursor saltaba a ella.
                if ((DateTime.UtcNow - lastMouseMoveAt).TotalMilliseconds > 400)
                {
                    return;
                }
                selected = captured;
                UpdateSelection();
            };

            rows.Add(b);
            icons.Add(icon);
            labels.Add(label);
            badges.Add(badge);
            return b;
        }

        // ---------- Colocación de las filas (lienzo): alturas y huecos calculados, para animar la píldora y las filas a la vez ----------

        private Canvas listHost;
        private Border listPill;
        private double listW = 540;

        private static double RowGapBase() { return 10 * MenuLook.TextScale; }
        private static double RowGapSep() { return MenuLook.Separators ? 20 * MenuLook.TextScale : 0; }

        private double RowH(int i, bool isSel)
        {
            MenuEntry e = entries[i];
            double hb = 76 * MenuLook.TextScale;
            if (e.Compact)
            {
                return hb * 0.74;
            }
            if (isSel && MenuLook.ShowDesc && !string.IsNullOrEmpty(e.Desc))
            {
                return hb + 22 * MenuLook.TextScale;
            }
            return hb;
        }

        private double[] RowTops(int sel, out double total)
        {
            double[] t = new double[entries.Count];
            double y = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0)
                {
                    y += RowGapBase();
                    if (MenuLook.Separators && entries[i].Group != entries[i - 1].Group)
                    {
                        y += RowGapSep();
                    }
                }
                t[i] = y;
                y += RowH(i, i == sel);
            }
            total = y;
            return t;
        }

        // Altura que ocupa la lista con la fila de mayor altura posible (así no se mueve al cambiar de fila).
        private double ListMaxHeight()
        {
            double total;
            RowTops(-1, out total);
            if (MenuLook.ShowDesc && entries.Any(x => !x.Compact && !string.IsNullOrEmpty(x.Desc)))
            {
                total += 22 * MenuLook.TextScale;
            }
            return total;
        }

        private static void SetLen(DependencyObject o, DependencyProperty p, double v, bool anim, TimeSpan dur)
        {
            IAnimatable a = (IAnimatable)o;
            if (anim)
            {
                // Lo que ya está en su sitio no se anima: menos relojes y menos recálculos de diseño por pulsación.
                double cur = (double)o.GetValue(p);
                if (!double.IsNaN(cur) && Math.Abs(cur - v) < 0.01)
                {
                    return;
                }
                a.BeginAnimation(p, new DoubleAnimation(v, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else
            {
                a.BeginAnimation(p, null);
                o.SetValue(p, v);
            }
        }

        // Coloca las filas y la píldora de la selección. Con animación, todo se desliza a la vez con la misma curva.
        private void LayoutRows(bool animate)
        {
            if (listHost == null || entries == null || rows.Count != entries.Count || rows.Count == 0)
            {
                return;
            }
            double total;
            double[] tops = RowTops(selected, out total);
            bool anim = animate && UiFeedback.Animations;
            TimeSpan dur = TimeSpan.FromMilliseconds(MenuLook.Reduced ? 90 : 160);
            for (int i = 0; i < rows.Count; i++)
            {
                SetLen(rows[i], Canvas.TopProperty, tops[i], anim, dur);
                SetLen(rows[i], FrameworkElement.HeightProperty, RowH(i, i == selected), anim, dur);
            }
            if (listPill != null && selected >= 0 && selected < rows.Count)
            {
                SetLen(listPill, Canvas.TopProperty, tops[selected], anim, dur);
                SetLen(listPill, FrameworkElement.HeightProperty, RowH(selected, true), anim, dur);
            }
        }

        private static Shapes.Path MakeIcon(string key)
        {
            Shapes.Path p = new Shapes.Path
            {
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent
            };
            string data;
            if (key != null && IconData.Paths.TryGetValue(key, out data))
            {
                try
                {
                    p.Data = Geometry.Parse(data);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Icono no válido: " + key);
                }
            }
            return p;
        }

        private UIElement Hint(string key, string text)
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 36, 0) };
            Border pill = new Border
            {
                Background = PillBrush,
                CornerRadius = new CornerRadius(18),
                MinWidth = 36,
                Height = 36,
                Padding = new Thickness(12, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            pill.Child = new TextBlock
            {
                Text = key,
                FontFamily = new FontFamily("Segoe UI Symbol"),
                FontSize = 20,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            p.Children.Add(pill);
            p.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 22,
                Foreground = MutedBrush,
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            return p;
        }

        // Foco de la fila seleccionada, al estilo de los launchers de Android TV: la tarjeta se "eleva" con una sombra oscura y suave
        // debajo, un aro fino casi transparente la perfila y el resto de filas quedan algo atenuadas. Sin brillos ni destellos.
        // El efecto solo existe en la fila seleccionada y no hay animaciones continuas: en reposo no cuesta nada.
        private void SetRowGlow(Border row, bool on)
        {
            bool lit = row.Tag is bool && (bool)row.Tag;
            if (row.Tag == null && !on)
            {
                // Primera vez y sin foco: se deja atenuada de entrada, sin animar.
                row.Tag = false;
                if (row.Child != null)
                {
                    row.Child.Opacity = 0.76;
                }
                return;
            }
            if (on == lit)
            {
                return;
            }
            row.Tag = on;
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            // Elevación: sombra oscura hacia abajo.
            System.Windows.Media.Effects.DropShadowEffect fx = row.Effect as System.Windows.Media.Effects.DropShadowEffect;
            if (on)
            {
                if (fx == null)
                {
                    fx = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 34,
                        ShadowDepth = 12,
                        Direction = 270,
                        Opacity = 0.55,
                        RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                    };
                    row.Effect = fx;
                }
            }
            else if (fx != null)
            {
                // Sin animación: la sombra se quita al instante (animarla obligaba a redibujarla en cada cambio de fila).
                row.Effect = null;
            }

            // Aro blanco: al ganar el foco un destello le da la vuelta entera y se queda un aro fino; al perderlo se apaga.
            Grid gr = row.Child as Grid;
            Border halo = gr != null ? gr.Tag as Border : null;
            if (halo != null)
            {
                if (on)
                {
                    RotateTransform rot = new RotateTransform(0, 0.5, 0.5);
                    LinearGradientBrush sweep = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0.5),
                        EndPoint = new Point(1, 0.5),
                        RelativeTransform = rot
                    };
                    Color faint = Color.FromArgb(55, 255, 255, 255);
                    sweep.GradientStops.Add(new GradientStop(faint, 0.0));
                    sweep.GradientStops.Add(new GradientStop(faint, 0.36));
                    sweep.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.5));
                    sweep.GradientStops.Add(new GradientStop(faint, 0.64));
                    sweep.GradientStops.Add(new GradientStop(faint, 1.0));
                    halo.BorderBrush = sweep;
                    halo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
                    DoubleAnimation turn = new DoubleAnimation(0, 180, TimeSpan.FromMilliseconds(650))
                    {
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    turn.Completed += (s2, e2) =>
                    {
                        if (ReferenceEquals(halo.BorderBrush, sweep))
                        {
                            halo.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
                        }
                    };
                    rot.BeginAnimation(RotateTransform.AngleProperty, turn);
                }
                else
                {
                    halo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
                }
            }

            // Las filas sin foco se atenúan un poco (solo el contenido, para no interferir con la entrada escalonada).
            UIElement inner = row.Child;
            if (inner != null)
            {
                inner.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(on ? 1.0 : 0.76, TimeSpan.FromMilliseconds(on ? 200 : 160)) { EasingFunction = ease });
            }
        }

        // Foco de luz suave detrás de la lista que sigue a la selección.
        private Border spot = null;
        private RadialGradientBrush spotBrush = null;
        private bool spotInit;

        private void MoveSpot(bool animate)
        {
            try
            {
                if (spotBrush == null || selected < 0 || selected >= rows.Count)
                {
                    return;
                }
                Border r = rows[selected];
                if (listHost == null || !listHost.IsLoaded || !r.IsLoaded)
                {
                    return;
                }
                double tot;
                double[] tp = RowTops(selected, out tot);
                Point c = listHost.TransformToVisual(root).Transform(new Point(listHost.Width / 2, tp[selected] + RowH(selected, true) / 2));
                Point target = new Point(0.52, Math.Max(0.05, Math.Min(0.95, c.Y / 1080.0)));
                if (!animate)
                {
                    spotBrush.BeginAnimation(RadialGradientBrush.CenterProperty, null);
                    spotBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, null);
                    spotBrush.Center = target;
                    spotBrush.GradientOrigin = target;
                    spotInit = true;
                    return;
                }
                PointAnimation pa = new PointAnimation(target, TimeSpan.FromMilliseconds(340))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                spotBrush.BeginAnimation(RadialGradientBrush.CenterProperty, pa);
                spotBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, pa);
            }
            catch (Exception ex)
            {
                logger.Info("No se pudo mover el foco de luz: " + ex.Message);
            }
        }

        // Entrada escalonada de las filas al abrir el menú o cambiar de pantalla: aparecen y se deslizan una tras otra
        // (24 ms de diferencia entre filas y 18 px de recorrido). Con «movimiento reducido» solo hay un fundido.
        private void AnimateRowsIn()
        {
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (!UiFeedback.Animations)
            {
                foreach (Border r in rows)
                {
                    r.Opacity = 1;
                }
                if (listPill != null)
                {
                    listPill.Opacity = 1;
                }
                return;
            }
            bool reduced = MenuLook.Reduced;
            for (int i = 0; i < rows.Count; i++)
            {
                Border row = rows[i];
                TransformGroup tg = row.RenderTransform as TransformGroup;
                TranslateTransform tt = tg != null ? tg.Children[1] as TranslateTransform : null;
                TimeSpan delay = reduced ? TimeSpan.Zero : TimeSpan.FromMilliseconds(24 * i);
                row.Opacity = 0;
                row.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(reduced ? 160 : 260)) { BeginTime = delay, EasingFunction = ease });
                if (tt != null && !reduced)
                {
                    tt.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(-18, 0, TimeSpan.FromMilliseconds(320)) { BeginTime = delay, EasingFunction = ease });
                }
            }
            if (listPill != null)
            {
                listPill.Opacity = 0;
                listPill.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(reduced ? 160 : 260)) { EasingFunction = ease });
            }
        }

        private bool pageSlide;
        private TranslateTransform coverShift;
        private TranslateTransform backdropShift;

        // Paralaje muy leve: al cambiar de fila el fondo (no la carátula) se desplaza unos píxeles.
        private void ShiftParallax()
        {
            try
            {
                // Desactivado: mover un fondo con desenfoque (efecto por software) en cada pulsación lo repinta entero y da sensación de pesadez.
                if (true || !UiFeedback.Animations || MenuLook.Reduced || entries == null || entries.Count < 2)
                {
                    return;
                }
                double f = (double)selected / (entries.Count - 1) - 0.5;
                TimeSpan t = TimeSpan.FromMilliseconds(300);
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                if (backdropShift != null)
                {
                    backdropShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-f * 22, t) { EasingFunction = ease });
                }
            }
            catch
            {
            }
        }

        // Brillo que recorre las letras de la fila seleccionada (como el de Claude mientras trabaja): una pasada suave de izquierda a
        // derecha cada vez que cambia la selección. Solo anima un texto durante menos de un segundo; después no cuesta nada.

        private void StartShimmer(TextBlock label)
        {
            try
            {
                Color baseC = Color.FromRgb(0x0D, 0x0F, 0x14);
                Color hl = accent != null ? Palette.Mix(accent.Value, Colors.Black, 0.30) : Color.FromRgb(0x6A, 0x78, 0xB0);
                TranslateTransform tt = new TranslateTransform(-1, 0);
                LinearGradientBrush br = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 0),
                    RelativeTransform = tt
                };
                br.GradientStops.Add(new GradientStop(baseC, 0.0));
                br.GradientStops.Add(new GradientStop(baseC, 0.30));
                br.GradientStops.Add(new GradientStop(hl, 0.50));
                br.GradientStops.Add(new GradientStop(baseC, 0.70));
                br.GradientStops.Add(new GradientStop(baseC, 1.0));
                label.Foreground = br;
                DoubleAnimation sweep = new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(950))
                {
                    BeginTime = TimeSpan.FromMilliseconds(60),
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                sweep.Completed += (s2, e2) =>
                {
                    if (ReferenceEquals(label.Foreground, br))
                    {
                        label.Foreground = SelTextBrush;
                    }
                };
                tt.BeginAnimation(TranslateTransform.XProperty, sweep);
            }
            catch
            {
                label.Foreground = SelTextBrush;
            }
        }

        // ---------------- Tarjeta de confirmación ----------------

        private UIElement BuildConfirmCard(ImageSource cover)
        {
            ConfirmSpec c = ConfirmCard;
            if (c.Cover != null)
            {
                cover = c.Cover;
            }
            Brush accent = ActionColor(c.Glyph ?? "power");
            Grid layer = new Grid();
            // Velo: el fondo se oscurece algo más que en el menú para que se lea como una pregunta, no como otra pantalla.
            layer.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(70, 4, 6, 10)), IsHitTestVisible = false });

            StackPanel col = new StackPanel { Width = 740 };
            Border badge = new Border
            {
                Width = 120,
                Height = 120,
                CornerRadius = new CornerRadius(36),
                Background = BadgeGradient(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 30),
                Child = new Viewbox { Width = 62, Height = 62, Child = new Canvas { Width = 24, Height = 24, Children = { StrokeIcon(c.Glyph ?? "power", Brushes.White) } } }
            };
            col.Children.Add(badge);
            col.Children.Add(new TextBlock
            {
                Text = c.Title ?? "",
                FontSize = 48,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrEmpty(c.Sub))
            {
                col.Children.Add(new TextBlock
                {
                    Text = c.Sub,
                    FontSize = 26,
                    Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)),
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 36,
                    Margin = new Thickness(0, 16, 0, 0)
                });
            }
            if (!string.IsNullOrEmpty(c.GameName))
            {
                StackPanel chip = new StackPanel { Orientation = Orientation.Horizontal };
                if (cover != null)
                {
                    chip.Children.Add(new Border
                    {
                        Width = 60,
                        Height = 60,
                        CornerRadius = new CornerRadius(14),
                        Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill },
                        Margin = new Thickness(0, 0, 16, 0)
                    });
                }
                chip.Children.Add(new TextBlock
                {
                    Text = c.GameName,
                    FontSize = 24,
                    Foreground = TextBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 560,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                col.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(72, 0, 0, 0)),
                    CornerRadius = new CornerRadius(22),
                    Padding = cover != null ? new Thickness(12, 12, 26, 12) : new Thickness(26, 16, 26, 16),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 30, 0, 0),
                    Child = chip
                });
            }

            Grid buttons = new Grid { Margin = new Thickness(0, 40, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cfNo = ConfirmButton("x", c.NoText ?? Loc.T("Cancelar"), out cfNoText, out cfNoIcon);
            cfYes = ConfirmButton(c.Glyph ?? "check", c.YesText ?? Loc.T("Sí"), out cfYesText, out cfYesIcon);
            cfNo.MouseLeftButtonUp += (s, e) => { selected = 1; PaintConfirm(); Act("ratón", "accept"); };
            cfYes.MouseLeftButtonUp += (s, e) => { selected = 0; PaintConfirm(); Act("ratón", "accept"); };
            Grid.SetColumn(cfNo, 0);
            Grid.SetColumn(cfYes, 2);
            buttons.Children.Add(cfNo);
            buttons.Children.Add(cfYes);
            col.Children.Add(buttons);

            LinearGradientBrush glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(250, 38, 42, 55), 0));
            glass.GradientStops.Add(new GradientStop(Color.FromArgb(250, 20, 23, 32), 1));
            glass.Freeze();
            Border panel = new Border
            {
                Background = glass,
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(44),
                Padding = new Thickness(60, 54, 60, 50),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = col,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            if (UiFeedback.Animations)
            {
                // Entra creciendo un poco, con fundido.
                ScaleTransform st = new ScaleTransform(MenuLook.Reduced ? 1 : 0.96, MenuLook.Reduced ? 1 : 0.96);
                panel.RenderTransform = st;
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                if (!MenuLook.Reduced)
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                }
                panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            }
            layer.Children.Add(panel);
            return layer;
        }

        private Shapes.Path StrokeIcon(string key, Brush stroke)
        {
            Shapes.Path p = MakeIcon(key);
            p.Stroke = stroke;
            return p;
        }

        private Border ConfirmButton(string glyph, string text, out TextBlock label, out Shapes.Path icon)
        {
            icon = StrokeIcon(glyph, Brushes.White);
            label = new TextBlock
            {
                Text = text,
                FontSize = 29,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Viewbox { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { icon } } });
            sp.Children.Add(label);
            return new Border
            {
                Height = 92,
                CornerRadius = new CornerRadius(28),
                BorderThickness = new Thickness(1.5),
                Child = sp,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1)
            };
        }

        // Botón enfocado: «Cancelar» en azul, la acción en rojo. El otro queda de cristal (la acción, con el texto en rojo claro).
        private void PaintConfirm()
        {
            if (!cfMode || cfYes == null || cfNo == null)
            {
                return;
            }
            bool yes = selected == 0;
            Brush idle = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            Brush idleEdge = new SolidColorBrush(Color.FromArgb(105, 255, 255, 255));
            Brush focusEdge = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
            Brush soft = Make("#FF8F8F");
            cfNo.Background = yes ? idle : SelGradient(Make("#4C7DFF"));
            cfNo.BorderBrush = yes ? idleEdge : focusEdge;
            cfNoText.Foreground = Brushes.White;
            cfNoIcon.Stroke = Brushes.White;
            cfYes.Background = yes ? SelGradient(Make("#E5484D")) : idle;
            cfYes.BorderBrush = yes ? focusEdge : idleEdge;
            cfYesText.Foreground = yes ? Brushes.White : soft;
            cfYesIcon.Stroke = yes ? Brushes.White : soft;
            bool anim = UiFeedback.Animations && !MenuLook.Reduced;
            ScaleConfirm(cfNo, yes ? 1.0 : 1.03, anim);
            ScaleConfirm(cfYes, yes ? 1.03 : 1.0, anim);
        }

        private static void ScaleConfirm(Border b, double to, bool anim)
        {
            ScaleTransform st = b.RenderTransform as ScaleTransform;
            if (st == null)
            {
                return;
            }
            if (!anim)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = to;
                st.ScaleY = to;
                return;
            }
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }

        private void UpdateSelection()
        {
            if (cfMode && !achMode && !galMode)
            {
                if (spot != null)
                {
                    spot.Opacity = 0;
                }
                PaintConfirm();
                return;
            }
            if (achMode)
            {
                if (spot != null)
                {
                    spot.Opacity = 0;
                }
                RenderAchWindow();
                return;
            }
            if (galMode)
            {
                if (spot != null)
                {
                    spot.Opacity = 0;
                }
                RenderGallery();
                return;
            }
            if (spot != null)
            {
                spot.Opacity = 1;
                Dispatcher.BeginInvoke(new Action(() => MoveSpot(spotInit)), DispatcherPriority.Loaded);
            }
            bool mini = MenuLook.Minimal;
            bool zoom = UiFeedback.Animations && !MenuLook.Reduced;
            for (int i = 0; i < rows.Count; i++)
            {
                bool sel = i == selected;
                Brush tag = badges[i].Tag as Brush;
                bool colored = tag != null;
                // Con color: fila de cristal teñida del color de la acción y texto blanco. Sin color: tarjeta clara de siempre.
                // En estilo minimalista las filas no llevan fondo: lo pone la píldora deslizante de la fila enfocada.
                // «Blanco (clásico)»: la fila enfocada es blanca con texto oscuro aunque el icono lleve color.
                bool tint = colored && !MenuLook.WhiteSelect;
                Brush selBg = tint ? SelGradient(tag) : SelBrush;
                rows[i].Background = mini ? Brushes.Transparent : (sel ? selBg : RowBrush);
                if (mini && sel && listPill != null)
                {
                    listPill.Background = selBg;
                }
                badges[i].Background = entries[i].Image != null ? (entries[i].PlateBrush ?? AppBadgeBrush) : (colored ? BadgeGradient(tag) : (sel && !mini ? BadgeSelBrush : BadgeBrush));
                icons[i].Stroke = colored ? Brushes.White : (sel ? SelTextBrush : (entries[i].Danger ? DangerBrush : TextBrush));
                labels[i].Foreground = sel ? (tint ? Brushes.White : SelTextBrush) : TextBrush;
                if (i < descs.Count && descs[i] != null)
                {
                    descs[i].Visibility = sel && MenuLook.ShowDesc ? Visibility.Visible : Visibility.Collapsed;
                    descs[i].Foreground = tint ? SelDescBrush : (MenuLook.WhiteSelect ? ClassicDescBrush : MutedBrush);
                }
                if (i < accents.Count && accents[i] != null)
                {
                    accents[i].Opacity = sel ? 1 : 0;
                }
                if (rights[i] != null)
                {
                    rights[i].Foreground = sel ? (tint ? Brushes.White : SelTextBrush) : MutedBrush;
                }
                if (rows[i].Child != null)
                {
                    rows[i].Child.Opacity = entries[i].Compact && !sel ? 0.55 : 1.0;
                }
                // La fila enfocada crece un 3 % (desde el borde izquierdo); la píldora lo hace igual para que coincidan.
                TransformGroup tg = rows[i].RenderTransform as TransformGroup;
                ScaleTransform st = tg != null ? tg.Children[0] as ScaleTransform : null;
                if (st != null)
                {
                    double to = sel && zoom ? 1.03 : 1.0;
                    if (zoom)
                    {
                        DoubleAnimation za = new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, za);
                        st.BeginAnimation(ScaleTransform.ScaleYProperty, za);
                    }
                    else
                    {
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                        st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                        st.ScaleX = 1;
                        st.ScaleY = 1;
                    }
                }
            }
            if (listPill != null)
            {
                ScaleTransform ps = listPill.RenderTransform as ScaleTransform;
                if (ps != null)
                {
                    double pto = zoom ? 1.03 : 1.0;
                    ps.ScaleX = pto;
                    ps.ScaleY = pto;
                }
            }
            LayoutRows(true);
            ShiftParallax();
            if (musicCard != null)
            {
                musicCard.BorderBrush = IsMusicRow() ? MusicAccentBrush() : GlassEdge;
            }
            UpdateRecents();
        }

        private void RefreshTexts()
        {
            if (clockText != null)
            {
                clockText.Text = DateTime.Now.ToShortTimeString();
            }
            UpdateClipClock();
            UpdateMusicProgress();
            Func<List<BatteryInfo>> bp = BatteryProvider;
            if (bp != null && !batteryBusy && refreshTicks++ % 3 == 0)
            {
                // La lectura (HID/SDL) se hace fuera del hilo de la interfaz para no bloquear el menú.
                batteryBusy = true;
                System.Threading.Tasks.Task.Run(() =>
                {
                    List<BatteryInfo> r = null;
                    try
                    {
                        r = bp();
                    }
                    catch
                    {
                    }
                    try
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            batteryBusy = false;
                            ShowBattery(r);
                        }));
                    }
                    catch
                    {
                        batteryBusy = false;
                    }
                });
            }
            if (sessionLine != null && sessionProvider != null)
            {
                try
                {
                    sessionLine.Text = sessionProvider();
                }
                catch
                {
                }
            }
        }

        // Llamado desde el plugin con el nombre del botón del mando (DPadUp, A, B...).
        public void HandleButton(string name)
        {
            switch (name)
            {
                case "DPadUp":
                case "LeftStickUp":
                    Act("mando", "up");
                    break;
                case "DPadDown":
                case "LeftStickDown":
                    Act("mando", "down");
                    break;
                case "DPadLeft":
                case "LeftStickLeft":
                    Act("mando", "left");
                    break;
                case "DPadRight":
                case "LeftStickRight":
                    Act("mando", "right");
                    break;
                case "A":
                    Act("mando", "accept");
                    break;
                case "B":
                    Act("mando", "cancel");
                    break;
                case "X":
                    Act("mando", "close");
                    break;
                case "Y":
                    Act("mando", "shuffle");
                    break;
                case "StartTap":
                    Act("mando", "downloads");
                    break;
                case "RightStick":
                    Act("mando", "repeat");
                    break;
                case "TriggerRight":
                case "RightStickUp":
                    Act("mando", "volup");
                    break;
                case "TriggerLeft":
                case "RightStickDown":
                    Act("mando", "voldown");
                    break;
                case "RightShoulder":
                    Act("mando", "skipnext");
                    break;
                case "LeftShoulder":
                    Act("mando", "skipprev");
                    break;
            }
        }

        // Todas las entradas (mando, teclado) pasan por aquí. Se ignoran las que llegan
        // justo al abrir la ventana y las repetidas casi a la vez (la misma pulsación
        // puede llegar por dos caminos).
        private void Act(string source, string action)
        {
            if (done)
            {
                return;
            }
            DateTime now = DateTime.UtcNow;
            if ((now - shownAt).TotalMilliseconds < 350 ||
                (action == lastAction && (now - lastAt).TotalMilliseconds < ((action == "up" || action == "down") ? 60 : 150)))
            {
                logger.Info("Menú: " + action + " (" + source + ") ignorado");
                return;
            }
            lastAction = action;
            lastAt = now;
            logger.Info("Menú: " + action + " (" + source + ")");
            if (delConfirm)
            {
                HandleDeleteDialog(action);
                return;
            }
            if (gvOpen)
            {
                HandleGuideVideo(action);
                return;
            }
            if (achGuideOpen)
            {
                HandleAchGuide(action);
                return;
            }
            if (achDetailOpen)
            {
                HandleAchDetail(action);
                return;
            }
            if (cfMode && !achMode && !galMode && (action == "left" || action == "right" || action == "up" || action == "down"))
            {
                // Tarjeta de confirmación: «Cancelar» a la izquierda (fila 1), la acción a la derecha (fila 0).
                int ns = action == "left" ? 1 : (action == "right" ? 0 : 1 - selected);
                if (ns != selected)
                {
                    selected = ns;
                    UiFeedback.Play(UiFeedback.Kind.Move);
                    PaintConfirm();
                }
                return;
            }
            switch (action)
            {
                case "accept":
                    if (achMode)
                    {
                        // Conseguido: detalle con captura (solo si la hay). Pendiente: panel de ayuda (guía en vídeo / web / IA).
                        if (selected >= 0 && ach != null && selected < ach.Count && !ach[selected].Unlocked)
                        {
                            OpenAchGuide();
                        }
                        else
                        {
                            OpenAchDetail();
                        }
                    }
                    else
                    {
                        UiFeedback.Play(UiFeedback.Kind.Accept);
                    }
                    break;
                case "cancel":
                    UiFeedback.Play(UiFeedback.Kind.Back);
                    break;
            }
            // El sonido de movimiento solo suena si algo cambió de verdad (en los extremos de una lista o una cuadrícula no hay acción, no hay sonido).
            bool isMove = action == "up" || action == "down" || action == "left" || action == "right";
            int selBefore = selected, recBefore = recFocus, filterBefore = achFilter;
            long posBefore = isMove ? ViewPosTicks() : 0;
            musicSeeked = false;
            switch (action)
            {
                case "up":
                    if (galMode) { if (viewing) ViewStep(-1); else MoveGrid(-GalCols); } else { recFocus = -1; Move(-1); }
                    break;
                case "down":
                    if (galMode) { if (viewing) ViewStep(1); else MoveGrid(GalCols); } else { recFocus = -1; Move(1); }
                    break;
                case "left":
                    if (galMode) { if (viewing) ViewSeek(-1); else MoveGrid(-1); }
                    else if (achMode) { CycleAchFilter(-1); }
                    else if (recPanel != null && (recFocus >= 0 || IsEndRow()))
                    {
                        // El panel está a la izquierda de la lista: «Finalizar juego» + izquierda entra en el primero (el último jugado);
                        // dentro, izquierda va hacia la izquierda.
                        recFocus = recFocus < 0 ? 0 : Math.Max(0, recFocus - 1);
                        UpdateRecents();
                    }
                    else if (IsMusicRow()) { MusicWatcher.Instance.Seek(-10); musicSeeked = true; }
                    break;
                case "right":
                    if (galMode) { if (viewing) ViewSeek(1); else MoveGrid(1); }
                    else if (achMode) { CycleAchFilter(1); }
                    else if (recFocus >= 0)
                    {
                        // Derecha avanza hacia la lista; desde el último póster sale del panel.
                        recFocus = recFocus >= Recents.Count - 1 ? -1 : recFocus + 1;
                        UpdateRecents();
                    }
                    else if (IsMusicRow()) { MusicWatcher.Instance.Seek(10); musicSeeked = true; }
                    break;
                case "accept":
                    if (galMode)
                    {
                        if (viewing) ViewAccept(); else OpenViewer();
                    }
                    else
                    {
                        Accept();
                    }
                    break;
                case "volup":
                case "voldown":
                    if (!galMode && !achMode && MusicRowLive() && MusicWatcher.Instance.Current.HasSession && MusicVolumeChange != null)
                    {
                        musicVolFlash = true;
                        MusicVolumeChange(action == "volup" ? 0.05f : -0.05f);
                    }
                    break;
                case "skipnext":
                case "skipprev":
                    if (achMode)
                    {
                        // En logros, L1 / R1 cambian de pestaña (Todos, Conseguidos, Pendientes).
                        CycleAchFilter(action == "skipnext" ? 1 : -1);
                        break;
                    }
                    // R1 / L1: siguiente o anterior desde cualquier fila mientras la tarjeta de música está a la vista.
                    if (!galMode && !achMode && MusicRowLive() && MusicWatcher.Instance.Current.HasSession)
                    {
                        if (action == "skipnext") MusicWatcher.Instance.Next(); else MusicWatcher.Instance.Previous();
                    }
                    break;
                case "delete":
                    if (galMode)
                    {
                        AskDelete();
                    }
                    break;
                case "shuffle":
                case "repeat":
                    if (galMode)
                    {
                        // En la galería, Y (el mando) borra la captura o el clip; el teclado usa Supr.
                        if (action == "shuffle" && source == "mando")
                        {
                            AskDelete();
                        }
                        break;
                    }
                    if (!galMode && !achMode && MusicRowLive() && MusicWatcher.Instance.Current.HasSession)
                    {
                        if (action == "shuffle") MusicWatcher.Instance.ToggleShuffle(); else MusicWatcher.Instance.CycleRepeat();
                    }
                    break;
                case "downloads":
                    if (DownloadsKey && !galMode && !achMode)
                    {
                        UiFeedback.Play(UiFeedback.Kind.Accept);
                        recFocus = -1;
                        Choose(DownloadsChoice);
                    }
                    break;
                case "close":
                    if (IsMusicRow() && CloseMusicInline != null)
                    {
                        CloseMusicInline();
                    }
                    break;
                case "cancel":
                    if (galMode && viewing)
                    {
                        CloseViewer();
                        UpdateSelection();
                    }
                    else
                    {
                        Cancel();
                    }
                    break;
            }
            if (isMove && !done && (selected != selBefore || recFocus != recBefore || achFilter != filterBefore || musicSeeked || ViewPosTicks() != posBefore))
            {
                UiFeedback.Play(UiFeedback.Kind.Move);
            }
        }

        private bool musicSeeked;

        // Posición del clip en el visor (para saber si saltar 10 s cambió algo).
        private long ViewPosTicks()
        {
            try
            {
                if (viewing && viewMedia != null && gal != null && selected >= 0 && selected < gal.Count && gal[selected].IsVideo && !mediaFailed)
                {
                    return viewMedia.Position.Ticks;
                }
            }
            catch
            {
            }
            return 0;
        }

        private void Move(int delta)
        {
            if (entries.Count == 0)
            {
                return;
            }
            selected = (selected + delta + entries.Count) % entries.Count;
            UpdateSelection();
        }

        // Momento en que se mostró la página actual (para ignorar pulsaciones que llegan justo después).
        public DateTime ShownAtUtc { get { return shownAt; } }

        public void Accept()
        {
            if (achMode)
            {
                return;
            }
            if (recFocus >= 0 && Recents != null && recFocus < Recents.Count)
            {
                // Elegido un juego reciente: el índice va después de las filas del menú.
                Choose(entries.Count + recFocus);
                return;
            }
            if (!achMode && !galMode && selected >= 0 && selected < entries.Count && entries[selected].Glyph == "music" &&
                entries[selected].OpenOnly && OpenMusicInline != null && OpenMusicInline())
            {
                return;
            }
            if (IsMusicRow())
            {
                // Pausa o reanuda la música sin cerrar el menú.
                MusicWatcher.Instance.PlayPause();
                return;
            }
            Choose(selected);
        }

        public void Cancel()
        {
            if (recFocus >= 0)
            {
                // Dentro del panel «Cambiar a», atrás solo sale del panel.
                recFocus = -1;
                UpdateRecents();
                return;
            }
            Choose(cancelIndex);
        }

        private void Choose(int index)
        {
            Action<int> h = OnChosen;
            if (done || h == null)
            {
                return;
            }
            done = true;
            Result = index;
            ClosedOnIndex = recFocus >= 0 ? -1 : selected;
            h(index);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Up:
                    Act("teclado", "up");
                    e.Handled = true;
                    break;
                case Key.Down:
                    Act("teclado", "down");
                    e.Handled = true;
                    break;
                case Key.Left:
                    Act("teclado", "left");
                    e.Handled = true;
                    break;
                case Key.Right:
                    Act("teclado", "right");
                    e.Handled = true;
                    break;
                case Key.Enter:
                case Key.Space:
                    Act("teclado", "accept");
                    e.Handled = true;
                    break;
                case Key.OemPlus:
                case Key.Add:
                    Act("teclado", "volup");
                    e.Handled = true;
                    break;
                case Key.OemMinus:
                case Key.Subtract:
                    Act("teclado", "voldown");
                    e.Handled = true;
                    break;
                case Key.X:
                    Act("teclado", "close");
                    e.Handled = true;
                    break;
                case Key.S:
                    Act("teclado", "shuffle");
                    e.Handled = true;
                    break;
                case Key.R:
                    Act("teclado", "repeat");
                    e.Handled = true;
                    break;
                case Key.Delete:
                    Act("teclado", "delete");
                    e.Handled = true;
                    break;
                case Key.Escape:
                case Key.Back:
                    Act("teclado", "cancel");
                    e.Handled = true;
                    break;
            }
        }

        // Mantiene el menú delante cuando otra app (p. ej. Spotify al abrirse o cerrarse) reparte el foco: sin esto el menú
        // desaparecía un instante hasta la siguiente reactivación.
        // Alt+Tab (o cualquier cambio de ventana) con el menú abierto: la ventana es «siempre encima» y tapaba lo que el
        // usuario elegía. Si el foco pasa a otra aplicación (o al juego), el menú se baja para dejarla ver y vuelve delante
        // cuando se activa de nuevo (con Guía se cierra y se vuelve al juego como siempre).
        private bool loweredByUser;
        public Action UserLeft;   // el usuario pasó a otra ventana: el plugin baja también el telón
        public Action UserBack;   // el menú vuelve a estar activo: el plugin sube el telón de nuevo
        public int ClosedOnIndex = -1;          // fila de la pantalla principal en la que estaba el cursor al cerrarse el menú
        public Func<string, bool> OpenExternalVideo; // abre un clip en el reproductor del sistema (el plugin oculta el menú mientras tanto)
        // Con una ventana externa (navegador, reproductor) delante, el menú se queda justo detrás de ella, sin «siempre encima»:
        // lo que hay debajo del navegador es el propio menú, así que al abrirlo o cerrarlo nunca se ve el juego ni Playnite.
        public bool ExternalOpen;

        public void LowerForExternal()
        {
            ExternalOpen = true;
            Topmost = false;
        }

        public void PlaceBehindExternal(IntPtr external)
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            NativeMethods.PlaceBehind(h, external);
        }

        public IntPtr Hwnd
        {
            get { return new WindowInteropHelper(this).Handle; }
        }

        // Hueco de la miniatura del juego en pantalla (píxeles), si ahora se ve en directo. La imagen fija no la recoge.
        public bool PipScreenRect(out int x, out int y, out int w, out int h)
        {
            x = pipRectX;
            y = pipRectY;
            w = pipRectW;
            h = pipRectH;
            return pipThumb != IntPtr.Zero && !pipUsingFallback && w > 0 && h > 0;
        }

        // Imagen fija del menú tal como se ve ahora (a resolución de pantalla). La usa el telón para que, al pasar del menú a
        // otra pantalla de Playnite (Descargas) y al volver, lo que se ve en medio sea el propio menú y no el juego.
        public ImageSource Snapshot()
        {
            try
            {
                FrameworkElement root = Content as FrameworkElement;
                if (root == null || root.ActualWidth < 1 || root.ActualHeight < 1)
                {
                    return null;
                }
                double sx = 1, sy = 1;
                PresentationSource ps = PresentationSource.FromVisual(this);
                if (ps != null && ps.CompositionTarget != null)
                {
                    sx = ps.CompositionTarget.TransformToDevice.M11;
                    sy = ps.CompositionTarget.TransformToDevice.M22;
                }
                int pw = (int)Math.Round(root.ActualWidth * sx), ph = (int)Math.Round(root.ActualHeight * sy);
                RenderTargetBitmap bmp = new RenderTargetBitmap(pw, ph, 96 * sx, 96 * sy, PixelFormats.Pbgra32);
                bmp.Render(root);
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        // (Ya no se usa para el navegador.) El menú se aparta fuera de la pantalla en vez de ocultarse: así Windows conserva su imagen y, al volver, aparece al
        // instante (ocultándolo, al volver se veía un momento una ventana en blanco con un icono).
        private bool parkedOut;
        public void HideForExternal()
        {
            if (parkedOut)
            {
                return;
            }
            parkedOut = true;
            Left = -20000;
        }

        public void ShowAfterExternal()
        {
            ExternalOpen = false;
            if (Visibility != Visibility.Visible)
            {
                Visibility = Visibility.Visible;
            }
            if (parkedOut)
            {
                parkedOut = false;
                Left = 0;
                Top = 0;
            }
            Topmost = false;
            Topmost = true;
            Activate();
        }
        public Func<int, bool> IsGameProcess; // true si el PID es del juego pausado
        public Action LeftToGame;             // el usuario pasó a la ventana del propio juego: se reanuda y se cierra el menú
        public Action SwitcherShown;          // se abrió el conmutador de tareas (Alt+Tab) con el juego pausado

        private void OnMenuActivated(object sender, EventArgs e)
        {
            try
            {
                if (loweredByUser)
                {
                    loweredByUser = false;
                    Action back = UserBack;
                    if (back != null)
                    {
                        back();
                    }
                    Topmost = false;
                    Topmost = true; // queda por encima del telón
                }
            }
            catch
            {
            }
        }

        private void OnMenuDeactivated(object sender, EventArgs e)
        {
            try
            {
                if (NoFocus || !IsLoaded || ExternalOpen)
                {
                    return; // con el navegador o el reproductor delante, perder el foco es lo esperado
                }
                DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                t.Tick += (s2, e2) =>
                {
                    t.Stop();
                    try
                    {
                        if (IsActive || !IsVisible || ExternalOpen)
                        {
                            return;
                        }
                        int pid = ProcessGuard.GetForegroundPid();
                        if (pid == 0 || pid == System.Diagnostics.Process.GetCurrentProcess().Id)
                        {
                            return; // otra ventana del propio Playnite o del plugin
                        }
                        Func<int, bool> isGame = IsGameProcess;
                        Action toGame = LeftToGame;
                        if (isGame != null && toGame != null && isGame(pid))
                        {
                            // El juego está suspendido: no puede procesar nada (ni cerrarse con la X). Si el usuario pasa a su
                            // ventana, se entiende como «volver al juego».
                            toGame();
                            return;
                        }
                        if (NativeMethods.IsTaskSwitcher(NativeMethods.GetForegroundWindow()))
                        {
                            // Con el juego suspendido, la X del conmutador no puede cerrarlo: el plugin lo reanuda mientras
                            // el conmutador está delante y lo vuelve a pausar si el usuario regresa al menú.
                            Action sw = SwitcherShown;
                            if (sw != null)
                            {
                                sw();
                            }
                        }
                        if (Topmost)
                        {
                            loweredByUser = true;
                            Action left = UserLeft;
                            if (left != null)
                            {
                                left();
                            }
                            Topmost = false;
                        }
                    }
                    catch
                    {
                    }
                };
                t.Start();
            }
            catch
            {
            }
        }

        public void KeepOnTop()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero || ExternalOpen)
                {
                    return;
                }
                NativeMethods.RaiseTopmostNoActivate(h);
                if (!NoFocus && !NativeMethods.IsForeground(h))
                {
                    Activate();
                }
            }
            catch
            {
            }
        }

        private void OnRendered(object sender, EventArgs e)
        {
            Diag.Done("Menú visible desde que se pulsa el botón");
            Reveal();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    UpdatePip();
                    IntPtr h = new WindowInteropHelper(this).Handle;
                    if (NoFocus)
                    {
                        // Sin pedir el foco (Windows lo rechazaría): solo se asegura de que quede encima.
                        if (h != IntPtr.Zero)
                        {
                            NativeMethods.RaiseTopmostNoActivate(h);
                        }
                        return;
                    }
                    Activate();
                    Focus();
                    if (h != IntPtr.Zero)
                    {
                        NativeMethods.BringToFront(h, true);
                    }
                }
                catch
                {
                }
            }), DispatcherPriority.Background);
        }
    }
}
