using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ConsoleOverlay
{
    // Guía en vídeo de un logro pendiente, DENTRO del menú: el vídeo lo dibuja mpv incrustado (el mismo reproductor de los clips),
    // así que no se abre ninguna ventana aparte, no hay cambios de foco y el mando lo lleva siempre el menú.
    // Dos tamaños: panel a la derecha (con la lista de resultados) y ampliado a casi toda la pantalla.
    internal sealed partial class MenuWindow
    {
        // Lo pone el plugin: busca los vídeos (tarda unos segundos; se llama fuera del hilo de la interfaz).
        internal static Func<AchievementItem, GuideHelp.VideoSearch> GuideVideoSearch;
        // Carpeta de datos del complemento (para el registro de mpv de la guía).
        internal static string GuideDataDir = "";

        private Grid gvRoot;
        private Canvas gvChrome;
        private ClipPlayer gvPlayer;
        private DispatcherTimer gvTimer;
        private bool gvOpen;
        private bool gvBig;
        private bool gvPaused;
        private bool gvLoading;
        private bool gvFailed;
        private bool gvEnded;
        private bool gvSubs;
        private List<GuideHelp.VideoHit> gvHits = new List<GuideHelp.VideoHit>();
        private int gvIndex;
        private string gvYtDlp = "";
        private readonly Stopwatch gvLoadClock = new Stopwatch();
        private TextBlock gvCur;
        private TextBlock gvTot;
        private Border gvFill;
        private double gvTrackW;
        private TextBlock gvStageText;

        // Rectángulo del vídeo en cada tamaño (coordenadas del lienzo de 1920x1080).
        private const double GvPanelX = 1064, GvPanelY = 150, GvPanelW = 760;
        private const double GvSmallX = 1084, GvSmallY = 206, GvSmallW = 720, GvSmallH = 405;
        private const double GvBigX = 160, GvBigY = 76, GvBigW = 1600, GvBigH = 900;
        private const int GvLoadTimeoutMs = 30000;

        private void BuildGuideVideo()
        {
            gvRoot = new Grid { Visibility = Visibility.Collapsed };
            gvChrome = new Canvas { Width = 1920, Height = 1080 };
            gvRoot.Children.Add(gvChrome);
            root.Children.Add(gvRoot);
        }

        // Abre el panel con los resultados y empieza a reproducir el primero.
        private void OpenGuideVideo(GuideHelp.VideoSearch found)
        {
            if (gvRoot == null || found == null || found.Hits == null || found.Hits.Count == 0)
            {
                return;
            }
            gvHits = found.Hits;
            gvYtDlp = found.YtDlp ?? "";
            gvIndex = 0;
            gvBig = false;
            gvOpen = true;
            if (achGuide != null)
            {
                achGuide.Visibility = Visibility.Collapsed; // el panel de ayuda vuelve al cerrar el vídeo
            }
            if (achHintsBar != null)
            {
                achHintsBar.Visibility = Visibility.Hidden;
            }
            EnsureGuidePlayer();
            gvRoot.Visibility = Visibility.Visible;
            if (gvTimer == null)
            {
                gvTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                gvTimer.Tick += (s, e) => GuideVideoTick();
            }
            gvTimer.Start();
            LoadGuideHit(0);
        }

        private void EnsureGuidePlayer()
        {
            if (gvPlayer != null)
            {
                return;
            }
            // Calidad hasta 1080p (primero H.264, que cualquier gráfica decodifica por hardware) y un búfer generoso para que no se corte.
            string args = "--ytdl=yes \"--ytdl-format=bestvideo[height<=1080][vcodec^=avc1]+bestaudio/bestvideo[height<=1080]+bestaudio/best[height<=1080]/best\"" +
                          " --cache=yes --demuxer-max-bytes=96MiB --demuxer-readahead-secs=20";
            if (!string.IsNullOrEmpty(gvYtDlp))
            {
                args += " \"--script-opts=ytdl_hook-ytdl_path=" + gvYtDlp + "\"";
            }
            // Subtítulos en el idioma del menú (los de YouTube, también los traducidos automáticamente): si el vídeo está en otro
            // idioma, se entiende igual. Se pueden quitar y poner con Y.
            string subLang = GuideHelp.SubtitleLang();
            if (subLang != null)
            {
                args += " \"--ytdl-raw-options=write-subs=,write-auto-subs=,sub-langs=" + subLang + "\" --slang=" + subLang.Replace(".*", "") + " --sub-auto=no --sub-font-size=44";
            }
            if (!string.IsNullOrEmpty(GuideDataDir))
            {
                // Registro propio de mpv: si un vídeo no arranca, aquí queda el motivo.
                args += " \"--log-file=" + System.IO.Path.Combine(GuideDataDir, "mpv-guide.log") + "\"";
            }
            gvPlayer = new ClipPlayer
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(GvSmallX, GvSmallY, 0, 0),
                Width = GvSmallW,
                Height = GvSmallH,
                Visibility = Visibility.Hidden,
                ExtraArgs = args
            };
            gvPlayer.MediaOpened += (s, e) =>
            {
                if (!gvOpen)
                {
                    return;
                }
                gvLoading = false;
                gvFailed = false;
                gvLoadClock.Stop();
                gvPlayer.Visibility = Visibility.Visible;
                try
                {
                    logger.Info("Guía en vídeo: abierto " + gvPlayer.NaturalVideoWidth + "x" + gvPlayer.NaturalVideoHeight +
                                ", duración " + (gvPlayer.NaturalDuration.HasTimeSpan ? gvPlayer.NaturalDuration.TimeSpan.ToString() : "?") +
                                ", capítulos " + gvPlayer.Chapters);
                }
                catch
                {
                }
                // Ya se sabe si el vídeo tiene capítulos: se vuelven a pintar las ayudas.
                RenderGuideVideo();
            };
            gvPlayer.MediaFailed += (s, e) =>
            {
                // Al cambiar de resultado, mpv puede avisar del fin (con error) del vídeo anterior justo al empezar el nuevo: se ignora.
                if (gvLoading && gvLoadClock.ElapsedMilliseconds < 600)
                {
                    return;
                }
                GuideVideoFailed("mpv no pudo abrir el vídeo");
            };
            gvPlayer.MediaEnded += (s, e) =>
            {
                gvEnded = true;
                gvPaused = true;
            };
            gvRoot.Children.Add(gvPlayer);
        }

        private void GuideVideoFailed(string why)
        {
            if (!gvOpen || gvFailed)
            {
                return;
            }
            logger.Info("Guía en vídeo: " + why + " (resultado " + (gvIndex + 1) + " de " + gvHits.Count + "). Detalles en mpv-guide.log, en la carpeta de datos del complemento.");
            gvFailed = true;
            gvLoading = false;
            gvLoadClock.Stop();
            if (gvPlayer != null)
            {
                gvPlayer.Visibility = Visibility.Hidden;
            }
            RenderGuideVideo();
        }

        private void LoadGuideHit(int index)
        {
            if (index < 0 || index >= gvHits.Count || gvPlayer == null)
            {
                return;
            }
            gvIndex = index;
            gvLoading = true;
            gvFailed = false;
            gvEnded = false;
            gvPaused = false;
            gvLoadClock.Restart();
            gvPlayer.Visibility = Visibility.Hidden; // mientras carga se ve la miniatura; el vídeo aparece cuando ya hay imagen
            RenderGuideVideo();
            try
            {
                gvPlayer.Open("https://www.youtube.com/watch?v=" + gvHits[index].Id);
                gvPlayer.Play();
                // Subtítulos: puestos si el vídeo no está en el idioma del menú; con uno en ese idioma sobran.
                gvSubs = !gvHits[index].Local;
                gvPlayer.Raw("{\"command\":[\"set\",\"sub-visibility\",\"" + (gvSubs ? "yes" : "no") + "\"]}");
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Guía en vídeo: no se pudo iniciar la reproducción");
                GuideVideoFailed("error al iniciar mpv");
            }
        }

        private void CloseGuideVideo()
        {
            if (!gvOpen)
            {
                return;
            }
            gvOpen = false;
            if (gvTimer != null)
            {
                gvTimer.Stop();
            }
            try
            {
                if (gvPlayer != null)
                {
                    gvPlayer.Stop();
                    gvPlayer.Visibility = Visibility.Hidden;
                }
            }
            catch
            {
            }
            gvChrome.Children.Clear();
            gvRoot.Visibility = Visibility.Collapsed;
            if (achHintsBar != null)
            {
                achHintsBar.Visibility = Visibility.Visible;
            }
            if (achGuide != null && achGuideOpen)
            {
                achGuide.Visibility = Visibility.Visible;
            }
        }

        private void HandleGuideVideo(string action)
        {
            switch (action)
            {
                case "cancel":
                    UiFeedback.Play(UiFeedback.Kind.Back);
                    CloseGuideVideo();
                    break;
                case "close":
                    // X: ampliar / reducir.
                    UiFeedback.Play(UiFeedback.Kind.Accept);
                    gvBig = !gvBig;
                    RenderGuideVideo();
                    break;
                case "accept":
                    if (gvFailed)
                    {
                        LoadGuideHit(gvIndex); // reintentar
                    }
                    else if (!gvLoading && gvPlayer != null)
                    {
                        if (gvEnded)
                        {
                            gvEnded = false;
                            gvPlayer.Position = TimeSpan.Zero;
                            gvPlayer.Play();
                            gvPaused = false;
                        }
                        else if (gvPaused)
                        {
                            gvPlayer.Play();
                            gvPaused = false;
                        }
                        else
                        {
                            gvPlayer.Pause();
                            gvPaused = true;
                        }
                    }
                    break;
                case "left":
                case "right":
                    GuideVideoSeek(action == "left" ? -10 : 10);
                    break;
                case "up":
                case "down":
                    if (gvHits.Count > 1)
                    {
                        UiFeedback.Play(UiFeedback.Kind.Move);
                        LoadGuideHit((gvIndex + (action == "up" ? -1 : 1) + gvHits.Count) % gvHits.Count);
                    }
                    break;
                case "skipnext":
                case "skipprev":
                    if (!gvLoading && !gvFailed && gvPlayer != null)
                    {
                        gvPlayer.Raw("{\"command\":[\"add\",\"chapter\"," + (action == "skipnext" ? "1" : "-1") + "]}");
                    }
                    break;
                case "shuffle":
                    // Y: subtítulos sí / no.
                    if (gvPlayer != null && GuideHelp.SubtitleLang() != null)
                    {
                        gvSubs = !gvSubs;
                        gvPlayer.Raw("{\"command\":[\"set\",\"sub-visibility\",\"" + (gvSubs ? "yes" : "no") + "\"]}");
                    }
                    break;
                case "volup":
                case "voldown":
                    if (gvPlayer != null)
                    {
                        gvPlayer.Raw("{\"command\":[\"add\",\"volume\"," + (action == "volup" ? "5" : "-5") + "]}");
                    }
                    break;
            }
        }

        private void GuideVideoSeek(int seconds)
        {
            if (gvLoading || gvFailed || gvPlayer == null)
            {
                return;
            }
            try
            {
                double total = gvPlayer.NaturalDuration.HasTimeSpan ? gvPlayer.NaturalDuration.TimeSpan.TotalSeconds : 0;
                double pos = gvPlayer.Position.TotalSeconds + seconds;
                if (total > 0 && pos > total - 1)
                {
                    pos = total - 1;
                }
                if (pos < 0)
                {
                    pos = 0;
                }
                gvPlayer.Position = TimeSpan.FromSeconds(pos);
                if (gvEnded && seconds < 0)
                {
                    gvEnded = false;
                    gvPlayer.Play();
                    gvPaused = false;
                }
                GuideVideoTick();
            }
            catch
            {
            }
        }

        private static string GvClock(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                seconds = 0;
            }
            TimeSpan t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1
                ? ((int)t.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00")
                : t.Minutes.ToString(CultureInfo.InvariantCulture) + ":" + t.Seconds.ToString("00");
        }

        // Cada 250 ms: reloj, barra de progreso y aviso si el vídeo no llega a cargar.
        private void GuideVideoTick()
        {
            if (!gvOpen || gvPlayer == null)
            {
                return;
            }
            if (gvLoading && gvLoadClock.ElapsedMilliseconds > GvLoadTimeoutMs)
            {
                GuideVideoFailed("el vídeo no cargó en " + (GvLoadTimeoutMs / 1000) + " s");
                return;
            }
            try
            {
                double total = gvPlayer.NaturalDuration.HasTimeSpan ? gvPlayer.NaturalDuration.TimeSpan.TotalSeconds : 0;
                if (total <= 0 && gvIndex >= 0 && gvIndex < gvHits.Count)
                {
                    total = gvHits[gvIndex].Duration;
                }
                double pos = gvLoading || gvFailed ? 0 : gvPlayer.Position.TotalSeconds;
                if (gvCur != null)
                {
                    gvCur.Text = GvClock(pos);
                }
                if (gvTot != null)
                {
                    gvTot.Text = total > 0 ? GvClock(total) : "--:--";
                }
                if (gvFill != null)
                {
                    gvFill.Width = total > 0 ? gvTrackW * Math.Max(0, Math.Min(1, pos / total)) : 0;
                }
            }
            catch
            {
            }
        }

        private static void GvPlace(UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
        }

        // Miniatura del vídeo (la sirve YouTube): se ve mientras mpv prepara la reproducción. Si no llega, queda el fondo oscuro.
        private static ImageSource GvThumb(string id)
        {
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.DecodePixelWidth = 720;
                bi.UriSource = new Uri("https://i.ytimg.com/vi/" + id + "/hqdefault.jpg");
                bi.EndInit();
                return bi;
            }
            catch
            {
                return null;
            }
        }

        // Dibuja todo menos el vídeo (que es una ventana de mpv encima del hueco): fondo, panel, título, barra, lista y ayudas.
        private void RenderGuideVideo()
        {
            if (gvChrome == null || !gvOpen || gvIndex < 0 || gvIndex >= gvHits.Count)
            {
                return;
            }
            gvChrome.Children.Clear();
            GuideHelp.VideoHit hit = gvHits[gvIndex];
            double vx = gvBig ? GvBigX : GvSmallX, vy = gvBig ? GvBigY : GvSmallY, vw = gvBig ? GvBigW : GvSmallW, vh = gvBig ? GvBigH : GvSmallH;

            // Fondo: atenúa la lista de logros (pequeño) o lo tapa casi todo (ampliado).
            gvChrome.Children.Add(new Border
            {
                Width = 1920,
                Height = 1080,
                Background = new SolidColorBrush(gvBig ? Color.FromArgb(0xF7, 0x05, 0x06, 0x09) : Color.FromArgb(0x70, 0x08, 0x0A, 0x10))
            });

            if (!gvBig)
            {
                // Alto justo para el vídeo, la barra, el título y las filas de resultados que haya (de una a tres).
                int rows = Math.Max(1, Math.Min(3, gvHits.Count));
                double panelH = (GvSmallY - GvPanelY) + GvSmallH + 16 + 22 + 72 + rows * 60 + 24 + 18; // +24: el resultado elegido ocupa dos líneas
                Border panel = new Border
                {
                    Width = GvPanelW,
                    Height = panelH,
                    CornerRadius = new CornerRadius(28),
                    Background = RowBrush,
                    BorderBrush = GlassEdge,
                    BorderThickness = new Thickness(1.5)
                };
                GvPlace(panel, GvPanelX, GvPanelY);
                gvChrome.Children.Add(panel);
                TextBlock head = new TextBlock { Text = Loc.T("GUÍA EN VÍDEO"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = MutedBrush };
                GvPlace(head, GvSmallX, GvPanelY + 22);
                gvChrome.Children.Add(head);
            }
            else
            {
                TextBlock bigTitle = new TextBlock
                {
                    Text = hit.Title ?? "",
                    FontSize = 28,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    Width = 1728,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                GvPlace(bigTitle, 96, 22);
                gvChrome.Children.Add(bigTitle);
            }

            // Hueco del vídeo: miniatura y, mientras carga o si falla, un texto. mpv se dibuja encima cuando ya tiene imagen.
            Grid stage = new Grid { Width = vw, Height = vh, ClipToBounds = true, Background = Brushes.Black };
            ImageSource thumb = GvThumb(hit.Id);
            if (thumb != null)
            {
                stage.Children.Add(new Image { Source = thumb, Stretch = Stretch.UniformToFill, Opacity = 0.55 });
            }
            gvStageText = new TextBlock
            {
                Text = gvFailed ? Loc.T("No se pudo reproducir este vídeo. Prueba con otro resultado.") : Loc.T("Cargando vídeo…"),
                FontSize = gvBig ? 30 : 24,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(40, 0, 40, 0)
            };
            stage.Children.Add(gvStageText);
            GvPlace(stage, vx, vy);
            gvChrome.Children.Add(stage);

            // Reloj y barra de progreso, debajo del vídeo.
            double barY = vy + vh + (gvBig ? 18 : 16);
            double curW = 84;
            gvTrackW = vw - 2 * curW;
            gvCur = new TextBlock { FontSize = gvBig ? 20 : 17, Foreground = TextBrush, Width = curW, Text = "0:00" };
            GvPlace(gvCur, vx, barY - (gvBig ? 12 : 10));
            gvChrome.Children.Add(gvCur);
            gvTot = new TextBlock { FontSize = gvBig ? 20 : 17, Foreground = TextBrush, Width = curW, TextAlignment = TextAlignment.Right, Text = "--:--" };
            GvPlace(gvTot, vx + vw - curW, barY - (gvBig ? 12 : 10));
            gvChrome.Children.Add(gvTot);
            Grid track = new Grid { Width = gvTrackW, Height = 6 };
            track.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), CornerRadius = new CornerRadius(3) });
            gvFill = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Children.Add(gvFill);
            GvPlace(track, vx + curW, barY);
            gvChrome.Children.Add(track);

            if (!gvBig)
            {
                double ty = barY + 22;
                TextBlock title = new TextBlock
                {
                    Text = hit.Title ?? "",
                    FontSize = 23,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    Width = GvSmallW,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                GvPlace(title, GvSmallX, ty);
                gvChrome.Children.Add(title);
                string channel = string.IsNullOrWhiteSpace(hit.Channel) ? "" : hit.Channel.Trim() + "  ·  ";
                TextBlock sub = new TextBlock
                {
                    Text = channel + Loc.T("Resultado {0} de {1} · sin anuncios", gvIndex + 1, gvHits.Count),
                    FontSize = 17,
                    Foreground = MutedBrush,
                    Width = GvSmallW,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                GvPlace(sub, GvSmallX, ty + 34);
                gvChrome.Children.Add(sub);

                // Lista de resultados (hasta tres): el que se está viendo va resaltado.
                double ly = ty + 72;
                for (int i = 0; i < gvHits.Count && i < 3; i++)
                {
                    bool sel = i == gvIndex;
                    Grid row = new Grid { Margin = new Thickness(18, 0, 18, 0) };
                    // Con dos líneas, número y duración arriba (alineados con la primera línea).
                    VerticalAlignment rowAlign = sel ? VerticalAlignment.Top : VerticalAlignment.Center;
                    if (sel)
                    {
                        row.Margin = new Thickness(18, 13, 18, 0);
                    }
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(new TextBlock
                    {
                        Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                        FontSize = 20,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = sel ? Brushes.White : MutedBrush,
                        VerticalAlignment = rowAlign
                    });
                    // El resultado elegido muestra el título en hasta dos líneas; los demás, en una.
                    TextBlock name = new TextBlock
                    {
                        Text = gvHits[i].Title ?? "",
                        FontSize = 20,
                        FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = sel ? Brushes.White : TextBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextWrapping = sel ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        MaxHeight = sel ? 56 : 30,
                        LineHeight = 26,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                        VerticalAlignment = rowAlign,
                        Margin = new Thickness(0, 0, 16, 0)
                    };
                    Grid.SetColumn(name, 1);
                    row.Children.Add(name);
                    TextBlock dur = new TextBlock
                    {
                        Text = gvHits[i].Duration > 0 ? GvClock(gvHits[i].Duration) : "",
                        FontSize = 18,
                        Foreground = sel ? Brushes.White : MutedBrush,
                        VerticalAlignment = rowAlign,
                        Margin = new Thickness(0, sel ? 2 : 0, 0, 0)
                    };
                    Grid.SetColumn(dur, 2);
                    row.Children.Add(dur);
                    Border rb = new Border
                    {
                        Width = GvSmallW,
                        Height = sel ? 80 : 56,
                        CornerRadius = new CornerRadius(14),
                        Background = sel ? new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent,
                        Child = row
                    };
                    GvPlace(rb, GvSmallX, ly);
                    gvChrome.Children.Add(rb);
                    ly += sel ? 84 : 60;
                }
            }

            // Ayudas de botones, abajo, con las mismas pastillas que el resto del menú.
            StackPanel hints = new StackPanel { Orientation = Orientation.Horizontal };
            hints.Children.Add(Hint(PadText("{A}"), Loc.T("Pausa")));
            hints.Children.Add(Hint("◀ ▶", Loc.T("Saltar 10 s")));
            if (gvHits.Count > 1)
            {
                hints.Children.Add(Hint("▲ ▼", Loc.T("Otro resultado")));
            }
            // «Capítulo» solo si el vídeo tiene capítulos (se sabe al cargarlo).
            if (gvPlayer != null && gvPlayer.Chapters > 1 && !gvLoading && !gvFailed)
            {
                hints.Children.Add(Hint(PadText("{L1} {R1}"), Loc.T("Capítulo")));
            }
            // «Subtítulos» solo si se pidieron (menú en otro idioma) y el vídeo no está ya en ese idioma.
            if (GuideHelp.SubtitleLang() != null && gvIndex >= 0 && gvIndex < gvHits.Count && !gvHits[gvIndex].Local)
            {
                hints.Children.Add(Hint(PadText("{Y}"), Loc.T("Subtítulos")));
            }
            hints.Children.Add(Hint(PadText("{X}"), gvBig ? Loc.T("Reducir") : Loc.T("Ampliar")));
            hints.Children.Add(Hint(PadText("{B}"), Loc.T("Cerrar y volver")));
            // A la derecha, como las ayudas de todas las pantallas.
            Canvas.SetRight(hints, 60);
            Canvas.SetTop(hints, gvBig ? 1022 : 1000);
            gvChrome.Children.Add(hints);

            // El vídeo (ventana de mpv) se coloca en el hueco del tamaño actual.
            if (gvPlayer != null)
            {
                gvPlayer.Margin = new Thickness(vx, vy, 0, 0);
                gvPlayer.Width = vw;
                gvPlayer.Height = vh;
            }
            GuideVideoTick();
        }
    }
}
