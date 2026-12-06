using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shapes = System.Windows.Shapes;

namespace ConsoleOverlay
{
    // Tarjeta «Ahora jugando» de la pantalla principal (columna izquierda, como en el boceto de la 1.4.0).
    internal sealed partial class MenuWindow
    {
        // Columna izquierda: tarjeta del juego arriba y «Cambiar a» / música debajo, con la miniatura en el hueco entre las dos.
        private static bool audioLogged;
        private const double CardX = 96, CardY = 130, CardW = 700, CardH = 277;

        // Progreso hacia el final de la historia (del plugin HowLongToBeat, si está instalado y trae datos): -1 = sin dato.
        internal static double StoryFraction = -1;

        private UIElement BuildInfoCard(string title, ImageSource cover, string totalText)
        {
            Border card = new Border
            {
                Width = CardW,
                Height = CardH,
                Margin = new Thickness(CardX, CardY, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(28),
                Background = RowBrush,
                BorderBrush = GlassEdge,
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(26)
            };
            Grid g = new Grid();
            if (cover != null)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            }
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int textCol = 0;
            if (cover != null)
            {
                textCol = 1;
                Image img = new Image { Source = cover, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                coverShift = new TranslateTransform(0, 0);
                Border frame = new Border
                {
                    Width = 150,
                    Height = 225,
                    CornerRadius = new CornerRadius(16),
                    ClipToBounds = true,
                    VerticalAlignment = VerticalAlignment.Center,
                    RenderTransform = coverShift,
                    Child = img,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Opacity = 0.55, Color = Colors.Black }
                };
                g.Children.Add(frame);
            }

            StackPanel text = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(cover != null ? 26 : 0, 0, 0, 0)
            };
            text.Children.Add(new TextBlock
            {
                Text = Loc.T("AHORA JUGANDO"),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = MutedBrush
            });
            // Título en una sola línea: si no cabe a tamaño normal se reduce (hasta 27); solo los muy largos pasan a dos líneas.
            double titleSize = 36;
            try
            {
                double avail = CardW - 2 * 26 - 3 - (cover != null ? 150 + 26 : 0);
                FormattedText ft = new FormattedText(title ?? "", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 36, Brushes.White);
                if (ft.WidthIncludingTrailingWhitespace > avail)
                {
                    titleSize = Math.Max(27, Math.Floor(36 * avail / ft.WidthIncludingTrailingWhitespace * 0.98));
                }
            }
            catch
            {
            }
            double titleLine = Math.Round(titleSize * 1.17);
            text.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = titleSize,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = titleLine * 2,
                LineHeight = titleLine,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, 4, 0, 0)
            });
            StackPanel info = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 10) };
            if (!string.IsNullOrEmpty(totalText))
            {
                info.Children.Add(new TextBlock { Text = totalText + "  ·  ", FontSize = 21, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center });
            }
            sessionLine = new TextBlock { FontSize = 21, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(sessionLine);
            text.Children.Add(info);

            // Barra de logros (la fila «Logros» ya trae «conseguidos / total»).
            MenuEntry achEntry = entries != null ? entries.FirstOrDefault(x => x.Glyph == "trophy") : null;
            if (achEntry != null && !string.IsNullOrEmpty(achEntry.Right))
            {
                string[] parts = achEntry.Right.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                int gotN, totN;
                if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out gotN) && int.TryParse(parts[1].Trim(), out totN) && totN > 0)
                {
                    double fr = Math.Max(0, Math.Min(1, (double)gotN / totN));
                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Shapes.Path star = MakeIcon("trophy");
                    star.Stroke = new SolidColorBrush(Color.FromRgb(0xF5, 0xC5, 0x42));
                    Viewbox starBox = new Viewbox { Width = 26, Height = 26, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { star } } };
                    Grid.SetColumn(starBox, 0);
                    row.Children.Add(starBox);
                    Grid track = new Grid { Height = 10, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                    track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, fr), GridUnitType.Star) });
                    track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - fr), GridUnitType.Star) });
                    Border bg = new Border { Background = PillBrush, CornerRadius = new CornerRadius(5) };
                    Grid.SetColumnSpan(bg, 2);
                    track.Children.Add(bg);
                    if (fr > 0)
                    {
                        track.Children.Add(new Border
                        {
                            CornerRadius = new CornerRadius(5),
                            Background = new LinearGradientBrush(Color.FromRgb(0xF5, 0xC5, 0x42), Color.FromRgb(0xE8, 0xA3, 0x17), 0)
                        });
                    }
                    Grid.SetColumn(track, 1);
                    row.Children.Add(track);
                    TextBlock count = new TextBlock { Text = gotN + " / " + totN, FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(count, 2);
                    row.Children.Add(count);
                    text.Children.Add(row);
                }
            }
            if (StoryFraction >= 0)
            {
                double sf = Math.Max(0, Math.Min(1, StoryFraction));
                Grid row2 = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Color blue = Color.FromRgb(0x8F, 0xB4, 0xFF);
                Shapes.Path clock = new Shapes.Path
                {
                    Stroke = MutedBrush,
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Fill = Brushes.Transparent,
                    Data = Geometry.Parse("M 12 5 a 8 8 0 1 0 0.001 0 z M 12 9 v 4 l 3 2 M 9 2 h 6")
                };
                Viewbox clockBox = new Viewbox { Width = 26, Height = 26, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { clock } } };
                Grid.SetColumn(clockBox, 0);
                row2.Children.Add(clockBox);
                Grid track2 = new Grid { Height = 10, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                track2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, sf), GridUnitType.Star) });
                track2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - sf), GridUnitType.Star) });
                Border bg2 = new Border { Background = PillBrush, CornerRadius = new CornerRadius(5) };
                Grid.SetColumnSpan(bg2, 2);
                track2.Children.Add(bg2);
                if (sf > 0)
                {
                    track2.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(blue) });
                }
                Grid.SetColumn(track2, 1);
                row2.Children.Add(track2);
                TextBlock lbl = new TextBlock { Text = Loc.T("Historia ~{0} %", (int)Math.Round(sf * 100)), FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(lbl, 2);
                row2.Children.Add(lbl);
                text.Children.Add(row2);
            }
            Grid.SetColumn(text, textCol);
            g.Children.Add(text);
            card.Child = g;
            Grid.SetRowSpan(card, 3);
            return card;
        }
    }
}
