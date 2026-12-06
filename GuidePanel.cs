using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ConsoleOverlay
{
    // Panel «Ayuda del logro» (estilo consola) para un logro pendiente: guía en vídeo, búsqueda en el navegador y resumen con IA.
    // Cada opción es opcional y la pone el plugin; este archivo solo dibuja el panel y recoge las pulsaciones.
    internal sealed partial class MenuWindow
    {
        internal static bool GuideVideoOn;
        internal static bool GuideAiOn;
        // Los pone el plugin: abrir la búsqueda web y pedir el resumen a la IA (la búsqueda de vídeos está en GuideVideo.cs).
        internal static Func<AchievementItem, bool> GuideBrowserAction;
        internal static Func<AchievementItem, string> GuideAiAction;

        // Fondo de los botones sin seleccionar dentro de un panel de cristal: un tono más oscuro para que se distingan del panel.
        private static readonly Brush PanelInsetBrush = Make("#30000000");

        private Grid achGuide;
        private ScrollViewer guideScroll;   // texto largo (respuesta de la IA): se desplaza con el stick derecho o los gatillos
        private bool achGuideOpen;
        private int guideSel;
        private List<string> guideKeys = new List<string>();
        private AchievementItem guideAch;
        private string guideStatus = "";
        private bool guideBusy;
        private int guideToken;

        private void BuildAchGuide()
        {
            achGuide = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0x00, 0x08, 0x0A, 0x10)) };
            root.Children.Add(achGuide);
        }

        private void CloseAchGuide()
        {
            if (achGuide == null || !achGuideOpen)
            {
                return;
            }
            CloseGuideVideo();
            achGuideOpen = false;
            if (achSide != null)
            {
                achSide.Visibility = Visibility.Visible;
            }
            guideToken++;
            guideBusy = false;
            achGuide.Children.Clear();
            achGuide.Visibility = Visibility.Collapsed;
        }

        // Se abre con aceptar sobre un logro sin conseguir (y no secreto). Si no hay ninguna opción, no pasa nada.
        private void OpenAchGuide()
        {
            if (achGuide == null || ach == null || selected < 0 || selected >= ach.Count)
            {
                return;
            }
            AchievementItem a = ach[selected];
            if (a.Unlocked || (a.Hidden && !a.Unlocked))
            {
                return;
            }
            guideKeys = new List<string>();
            if (GuideVideoOn && GuideVideoSearch != null)
            {
                guideKeys.Add("video");
            }
            if (GuideBrowserAction != null)
            {
                guideKeys.Add("browser");
            }
            if (GuideAiOn && GuideAiAction != null)
            {
                guideKeys.Add("ai");
            }
            if (guideKeys.Count == 0)
            {
                return;
            }
            if (guideKeys.Count == 1 && guideKeys[0] == "browser")
            {
                // Una sola opción: no hace falta panel, se abre la búsqueda directamente.
                UiFeedback.Play(UiFeedback.Kind.Accept);
                try
                {
                    GuideBrowserAction(a);
                }
                catch
                {
                }
                return;
            }
            UiFeedback.Play(UiFeedback.Kind.Accept);
            guideAch = a;
            guideSel = 0;
            guideStatus = "";
            guideBusy = false;
            achGuideOpen = true;
            if (achSide != null)
            {
                achSide.Visibility = Visibility.Hidden;
            }
            RenderAchGuide();
            achGuide.Visibility = Visibility.Visible;
            achGuide.Opacity = 0;
            achGuide.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }

        private void SetGuideStatus(string text, int token)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!achGuideOpen || token != guideToken)
                {
                    return;
                }
                guideStatus = text ?? "";
                RenderAchGuide();
            }));
        }

        private void HandleAchGuide(string action)
        {
            switch (action)
            {
                case "up":
                case "down":
                    if (guideKeys.Count > 1)
                    {
                        guideSel = (guideSel + (action == "up" ? -1 : 1) + guideKeys.Count) % guideKeys.Count;
                        UiFeedback.Play(UiFeedback.Kind.Move);
                        RenderAchGuide();
                    }
                    break;
                case "cancel":
                    UiFeedback.Play(UiFeedback.Kind.Back);
                    CloseAchGuide();
                    break;
                case "volup":
                case "voldown":
                    // Stick derecho arriba/abajo (o los gatillos): desplaza el texto largo, si lo hay.
                    if (guideScroll != null && guideScroll.ScrollableHeight > 0)
                    {
                        double step = action == "volup" ? -90 : 90;
                        guideScroll.ScrollToVerticalOffset(Math.Max(0, Math.Min(guideScroll.ScrollableHeight, guideScroll.VerticalOffset + step)));
                    }
                    break;
                case "accept":
                    RunGuideOption();
                    break;
            }
        }

        private void RunGuideOption()
        {
            if (guideBusy || guideSel < 0 || guideSel >= guideKeys.Count || guideAch == null)
            {
                return;
            }
            UiFeedback.Play(UiFeedback.Kind.Accept);
            AchievementItem a = guideAch;
            int token = guideToken;
            string key = guideKeys[guideSel];
            if (key == "browser")
            {
                try
                {
                    if (!GuideBrowserAction(a))
                    {
                        SetGuideStatus(Loc.T("No se pudo abrir el navegador."), token);
                    }
                }
                catch
                {
                    SetGuideStatus(Loc.T("No se pudo abrir el navegador."), token);
                }
            }
            else if (key == "video")
            {
                guideBusy = true;
                guideStatus = Loc.T("Buscando guía…");
                RenderAchGuide();
                // La búsqueda tarda unos segundos: va en segundo plano. Con resultados se abre el reproductor dentro del menú.
                Task.Run(() =>
                {
                    GuideHelp.VideoSearch found = null;
                    try
                    {
                        found = GuideVideoSearch(a);
                    }
                    catch
                    {
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!achGuideOpen || token != guideToken)
                        {
                            return;
                        }
                        guideBusy = false;
                        if (found == null || found.Hits == null || found.Hits.Count == 0)
                        {
                            guideStatus = found != null && !string.IsNullOrEmpty(found.Error) ? found.Error : Loc.T("No se pudo buscar la guía.");
                            RenderAchGuide();
                            return;
                        }
                        guideStatus = "";
                        RenderAchGuide();
                        OpenGuideVideo(found);
                    }));
                });
            }
            else if (key == "ai")
            {
                guideBusy = true;
                guideStatus = Loc.T("Pensando…");
                RenderAchGuide();
                Task.Run(() =>
                {
                    string text = null;
                    try
                    {
                        text = GuideAiAction(a);
                    }
                    catch
                    {
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!achGuideOpen || token != guideToken)
                        {
                            return;
                        }
                        guideBusy = false;
                        guideStatus = string.IsNullOrEmpty(text) ? Loc.T("IA no disponible ahora.") : text + "\n\n" + Loc.T("Orientación generada por IA; puede equivocarse.");
                        RenderAchGuide();
                    }));
                });
            }
        }

        private void RenderAchGuide()
        {
            if (achGuide == null || guideAch == null)
            {
                return;
            }
            achGuide.Children.Clear();
            guideScroll = null;
            int tier = TrophyTier(guideAch);
            Color tierCol = (Color)ColorConverter.ConvertFromString(TierText[tier]);

            // Panel de cristal a la derecha de la carátula (la lista de logros queda detrás, atenuada).
            StackPanel col = new StackPanel();
            StackPanel head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = Loc.T("LOGRO PENDIENTE"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center });
            col.Children.Add(head);
            col.Children.Add(new TextBlock { Text = guideAch.Name, FontSize = 38, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            if (!string.IsNullOrEmpty(guideAch.Description))
            {
                col.Children.Add(new TextBlock { Text = guideAch.Description, FontSize = 22, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            }
            if (guideAch.Percent.HasValue)
            {
                double pc = guideAch.Percent.Value;
                string rar = pc < 5 ? Loc.T("Muy raro") : (pc < 10 ? Loc.T("Raro") : Loc.T("de jugadores"));
                col.Children.Add(new TextBlock
                {
                    Text = pc.ToString("0.#") + " %  ·  " + rar,
                    FontSize = 24,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(tierCol),
                    Margin = new Thickness(0, 18, 0, 0)
                });
            }
            if (guideAch.ProgressNum.HasValue && guideAch.ProgressDenom.HasValue && guideAch.ProgressDenom.Value > 0)
            {
                col.Children.Add(new TextBlock { Text = guideAch.ProgressNum.Value + " / " + guideAch.ProgressDenom.Value, FontSize = 22, Foreground = MutedBrush, Margin = new Thickness(0, 6, 0, 0) });
            }
            col.Children.Add(new TextBlock { Text = Loc.T("AYUDA"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = MutedBrush, Margin = new Thickness(0, 30, 0, 12) });
            for (int i = 0; i < guideKeys.Count; i++)
            {
                bool sel = i == guideSel;
                string key = guideKeys[i];
                string label = key == "video" ? Loc.T("Ver guía en vídeo") : key == "browser" ? Loc.T("Buscar guía en el navegador") : Loc.T("Resumen rápido con IA");
                string tag = key == "video" ? Loc.T("Experimental") : key == "ai" ? Loc.T("Opcional · puede equivocarse") : "";
                Grid row = new Grid { Margin = new Thickness(28, 0, 30, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Brush fg = sel ? SelTextBrush : TextBrush;
                UIElement icon = SmallIcon(key == "video" ? "play" : key == "browser" ? "search" : "sparkles", fg, 28);
                row.Children.Add(icon);
                TextBlock lb = new TextBlock
                {
                    Text = label,
                    FontSize = 26,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = fg,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(lb, 1);
                row.Children.Add(lb);
                if (tag.Length > 0)
                {
                    TextBlock tb = new TextBlock { Text = tag, FontSize = 18, Foreground = sel ? SelTextBrush : MutedBrush, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                    Grid.SetColumn(tb, 2);
                    row.Children.Add(tb);
                }
                col.Children.Add(new Border
                {
                    Height = 72,
                    CornerRadius = new CornerRadius(36),
                    Margin = new Thickness(0, 0, 0, 14),
                    Background = sel ? SelBrush : PanelInsetBrush,
                    BorderBrush = sel ? null : GlassEdge,
                    BorderThickness = new Thickness(sel ? 0 : 1),
                    Opacity = guideBusy && !sel ? 0.5 : 1.0,
                    Child = row
                });
            }
            // Debajo de las opciones: el resultado (buscando, respuesta de la IA, error) o, sin nada que decir, cómo se maneja la opción elegida.
            string note = guideStatus;
            bool isStatus = !string.IsNullOrEmpty(note);
            if (!isStatus && guideSel >= 0 && guideSel < guideKeys.Count)
            {
                string k = guideKeys[guideSel];
                note = k == "browser"
                    ? PadText(Loc.T("En el navegador: el stick izquierdo mueve el puntero, {A} pulsa, el stick derecho o la cruceta desplazan, {L1} / {R1} van atrás y adelante y {B} lo cierra."))
                    : k == "video"
                        ? PadText(Loc.T("El vídeo se ve aquí mismo, sin anuncios. {X} lo amplía a pantalla completa."))
                        : Loc.T("Solo se envían el nombre del juego, el del logro y su descripción.");
            }
            if (!string.IsNullOrEmpty(note))
            {
                guideScroll = null;
                TextBlock noteText = new TextBlock
                {
                    Text = note,
                    FontSize = isStatus ? 21 : 18,
                    Foreground = isStatus ? TextBrush : MutedBrush,
                    TextWrapping = TextWrapping.Wrap
                };
                if (isStatus && note.Length > 80)
                {
                    // Texto largo (la respuesta de la IA): sobre un recuadro más oscuro, para que se lea bien con cualquier fondo de juego.
                    // Si no cabe, se desplaza con el stick derecho; un aviso pequeño lo indica y un degradado abajo marca que sigue.
                    guideScroll = new ScrollViewer
                    {
                        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        MaxHeight = 280,
                        Focusable = false,
                        Content = noteText
                    };
                    TextBlock more = new TextBlock
                    {
                        Text = PadText(Loc.T("Stick derecho: desplazar el texto")),
                        FontSize = 16,
                        Foreground = MutedBrush,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 8, 0, 0),
                        Visibility = Visibility.Collapsed
                    };
                    ScrollViewer sv = guideScroll;
                    sv.ScrollChanged += (s3, e3) =>
                    {
                        bool canScroll = sv.ScrollableHeight > 1;
                        more.Visibility = canScroll ? Visibility.Visible : Visibility.Collapsed;
                        // Degradado abajo mientras quede texto por ver.
                        if (canScroll && sv.VerticalOffset < sv.ScrollableHeight - 1)
                        {
                            LinearGradientBrush mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                            mask.GradientStops.Add(new GradientStop(Colors.Black, 0));
                            mask.GradientStops.Add(new GradientStop(Colors.Black, 0.82));
                            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
                            sv.OpacityMask = mask;
                        }
                        else
                        {
                            sv.OpacityMask = null;
                        }
                    };
                    StackPanel box = new StackPanel();
                    box.Children.Add(sv);
                    box.Children.Add(more);
                    col.Children.Add(new Border
                    {
                        Background = Make("#8C0A0D14"),
                        CornerRadius = new CornerRadius(18),
                        Padding = new Thickness(22, 16, 22, 14),
                        Margin = new Thickness(0, 8, 0, 0),
                        Child = box
                    });
                }
                else
                {
                    noteText.Margin = new Thickness(6, 6, 6, 0);
                    noteText.TextTrimming = TextTrimming.CharacterEllipsis;
                    noteText.MaxHeight = 300;
                    col.Children.Add(noteText);
                }
            }
            achGuide.Children.Add(new Border
            {
                Margin = new Thickness(960, 150, 96, 0),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(40, 36, 40, 32),
                // Mismo cristal que la tarjeta «Ahora jugando» y las filas: todas las ventanas del menú comparten fondo y borde.
                CornerRadius = new CornerRadius(28),
                Background = RowBrush,
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5),
                Child = col
            });
        }
    }
}
