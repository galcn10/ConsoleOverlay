using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ConsoleOverlay
{
    // Aviso discreto encima del juego: una pastilla oscura arriba al centro con un punto de color y una línea de texto.
    // No toma el foco ni los clics (el juego sigue funcionando), aparece y se desvanece solo. Solo hay uno a la vez.
    internal static class Toast
    {
        internal enum Kind { Info, Record, Ok, Warn }

        private static Window current;
        private static DispatcherTimer timer;

        private static Color DotColor(Kind kind)
        {
            switch (kind)
            {
                case Kind.Record: return Color.FromRgb(0xFF, 0x4D, 0x4D);
                case Kind.Ok: return Color.FromRgb(0x3D, 0xDC, 0x84);
                case Kind.Warn: return Color.FromRgb(0xFF, 0xB8, 0x4D);
                default: return Color.FromRgb(0x7F, 0xB4, 0xFF);
            }
        }

        // Se debe llamar desde el hilo de la interfaz (dispatcher de Playnite).
        internal static void Show(string text, Kind kind, double seconds = 2.4)
        {
            try
            {
                Close();
                Color dot = DotColor(kind);
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(new Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = new SolidColorBrush(dot),
                    Margin = new Thickness(0, 0, 14, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Children.Add(new TextBlock
                {
                    Text = text,
                    Foreground = Brushes.White,
                    FontSize = 24,
                    FontFamily = new FontFamily("Segoe UI"),
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 900,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Border pill = new Border
                {
                    CornerRadius = new CornerRadius(30),
                    Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x14, 0x18, 0x24)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(26, 12, 30, 13),
                    Child = row
                };
                ShowPill(pill, seconds);
            }
            catch
            {
            }
        }

        private static void ShowPill(Border pill, double seconds)
        {
            try
            {
                Window w = new Window
                {
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    Topmost = true,
                    ShowActivated = false,
                    Focusable = false,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    SizeToContent = SizeToContent.WidthAndHeight,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Content = pill,
                    Opacity = 0,
                    Left = -20000,
                    Top = 0
                };
                w.SourceInitialized += (s, e) =>
                {
                    try
                    {
                        NativeMethods.MakeClickThrough(new WindowInteropHelper(w).Handle);
                    }
                    catch
                    {
                    }
                };
                w.Show();
                w.UpdateLayout();
                w.Left = Math.Max(0, (SystemParameters.PrimaryScreenWidth - w.ActualWidth) / 2);
                w.Top = 36;
                try
                {
                    NativeMethods.RaiseTopmostNoActivate(new WindowInteropHelper(w).Handle);
                }
                catch
                {
                }
                w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
                current = w;
                timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    Window old = w;
                    try
                    {
                        DoubleAnimation fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(320));
                        fade.Completed += (s2, e2) =>
                        {
                            try
                            {
                                old.Close();
                            }
                            catch
                            {
                            }
                            if (ReferenceEquals(current, old))
                            {
                                current = null;
                            }
                        };
                        old.BeginAnimation(UIElement.OpacityProperty, fade);
                    }
                    catch
                    {
                        try
                        {
                            old.Close();
                        }
                        catch
                        {
                        }
                    }
                };
                timer.Start();
            }
            catch
            {
            }
        }

        // Aviso de logro desbloqueado al estilo de las consolas: pastilla dorada con el icono, el título y el nombre del logro.
        internal static void ShowTrophy(string title, string name, string iconPath, int tier)
        {
            try
            {
                Close();
                Color[] tiers = { Color.FromRgb(0xC9, 0x8A, 0x5A), Color.FromRgb(0xC8, 0xD0, 0xDC), Color.FromRgb(0xF5, 0xC5, 0x42), Color.FromRgb(0x9F, 0xE6, 0xFF) };
                Color gold = tiers[Math.Max(0, Math.Min(3, tier))];
                FrameworkElement icon;
                try
                {
                    if (!string.IsNullOrEmpty(iconPath) && System.IO.File.Exists(iconPath))
                    {
                        BitmapImage bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.DecodePixelWidth = 112;
                        bi.UriSource = new Uri(iconPath);
                        bi.EndInit();
                        bi.Freeze();
                        icon = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill } };
                    }
                    else
                    {
                        icon = new Ellipse { Width = 40, Height = 40, Fill = new SolidColorBrush(gold) };
                    }
                }
                catch
                {
                    icon = new Ellipse { Width = 40, Height = 40, Fill = new SolidColorBrush(gold) };
                }
                icon.Margin = new Thickness(0, 0, 18, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock { Text = title, Foreground = new SolidColorBrush(gold), FontSize = 17, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI") });
                texts.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 25, FontFamily = new FontFamily("Segoe UI"), MaxWidth = 820, TextTrimming = TextTrimming.CharacterEllipsis });
                StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(icon);
                row.Children.Add(texts);
                Border pill = new Border
                {
                    CornerRadius = new CornerRadius(36),
                    Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x14, 0x18, 0x24)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, gold.R, gold.G, gold.B)),
                    BorderThickness = new Thickness(2),
                    Padding = new Thickness(22, 14, 40, 14),
                    Child = row
                };
                ShowPill(pill, 4.5);
            }
            catch
            {
            }
        }

        internal static void Close()
        {
            try
            {
                if (timer != null)
                {
                    timer.Stop();
                    timer = null;
                }
                if (current != null)
                {
                    current.Close();
                    current = null;
                }
            }
            catch
            {
            }
        }
    }
}
