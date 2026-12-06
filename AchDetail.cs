using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ConsoleOverlay
{
    // Panel de detalle de un logro (estilo consola): icono grande con el color del trofeo, nombre, descripción, rareza, fecha y,
    // si Playnite Achievements guardó una captura del momento, la imagen sale del icono y se abre debajo.
    internal sealed partial class MenuWindow
    {
        // Busca la captura de un logro (la pone el plugin). Se llama en segundo plano; devuelve la ruta o null.
        internal static Func<AchievementItem, string> AchShotResolver;

        private Grid achDetail;
        private bool achDetailOpen;
        private int achDetailToken;

        private void BuildAchDetail()
        {
            achDetail = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x08, 0x0A, 0x10)) };
            root.Children.Add(achDetail);
        }

        private void CloseAchDetail()
        {
            if (achDetail == null || !achDetailOpen)
            {
                return;
            }
            achDetailOpen = false;
            achDetailToken++;
            achDetail.Children.Clear();
            achDetail.Visibility = Visibility.Collapsed;
        }

        // Solo se abre si el logro tiene captura: sin captura no hay nada que enseñar y no pasa nada. La búsqueda va en segundo plano.
        private int achOpenToken;

        private void OpenAchDetail()
        {
            if (achDetail == null || ach == null || selected < 0 || selected >= ach.Count || AchShotResolver == null)
            {
                return;
            }
            AchievementItem a = ach[selected];
            if (!a.Unlocked)
            {
                return;
            }
            int token = ++achOpenToken;
            int sel = selected;
            Task.Run(() =>
            {
                string path = null;
                try
                {
                    path = AchShotResolver(a);
                }
                catch
                {
                }
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (token != achOpenToken || achDetailOpen || done || selected != sel)
                    {
                        return;
                    }
                    UiFeedback.Play(UiFeedback.Kind.Accept);
                    achDetailOpen = true;
                    ShowAchDetail(true);
                    achDetail.Visibility = Visibility.Visible;
                }));
            });
        }

        // Pasos del panel abierto: arriba / abajo cambia de logro, aceptar o volver lo cierra.
        private void HandleAchDetail(string action)
        {
            switch (action)
            {
                case "up":
                case "down":
                    int before = selected;
                    Move(action == "up" ? -1 : 1);
                    if (selected != before)
                    {
                        UiFeedback.Play(UiFeedback.Kind.Move);
                        ShowAchDetail(false);
                    }
                    break;
                case "accept":
                case "cancel":
                    UiFeedback.Play(UiFeedback.Kind.Back);
                    CloseAchDetail();
                    break;
            }
        }

        private void ShowAchDetail(bool animateCard)
        {
            AchievementItem a = ach[selected];
            int token = ++achDetailToken;
            bool secret = a.Hidden && !a.Unlocked;
            int tier = TrophyTier(a);
            Color tierCol = (Color)ColorConverter.ConvertFromString(TierText[tier]);

            achDetail.Children.Clear();

            // Icono grande con halo del color del trofeo.
            ImageSource iconSrc = secret ? null : LoadIcon(a.IconPath);
            FrameworkElement iconEl;
            if (iconSrc != null)
            {
                Image im = new Image { Source = a.Unlocked ? iconSrc : Grayscale(iconSrc), Width = 104, Height = 104, Stretch = Stretch.Uniform, Opacity = a.Unlocked ? 1.0 : 0.5 };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                iconEl = im;
            }
            else
            {
                iconEl = new Border { Width = 104, Height = 104, CornerRadius = new CornerRadius(18), Background = BadgeBrush, Child = TrophyIcon(tier, a.Unlocked && !secret, false, 88) };
            }
            Border iconHolder = new Border
            {
                Width = 124,
                Height = 124,
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(2.5),
                BorderBrush = new SolidColorBrush(Color.FromArgb(a.Unlocked ? (byte)0xFF : (byte)0x55, tierCol.R, tierCol.G, tierCol.B)),
                Background = new SolidColorBrush(Color.FromArgb(0x30, tierCol.R, tierCol.G, tierCol.B)),
                Child = iconEl,
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1)
            };
            iconEl.HorizontalAlignment = HorizontalAlignment.Center;
            iconEl.VerticalAlignment = VerticalAlignment.Center;

            // Textos.
            StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40, 0, 0, 0) };
            texts.Children.Add(new TextBlock
            {
                Text = secret ? Loc.T("Logro secreto") : a.Name,
                FontSize = 40,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 1100
            });
            if (!secret && !string.IsNullOrEmpty(a.Description))
            {
                texts.Children.Add(new TextBlock { Text = a.Description, FontSize = 24, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 1100, Margin = new Thickness(0, 8, 0, 0) });
            }
            StackPanel facts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
            if (!secret && a.Percent.HasValue)
            {
                facts.Children.Add(new TextBlock
                {
                    Text = Loc.T("{0} % de los jugadores", a.Percent.Value.ToString("0.#", CultureInfo.CurrentCulture)),
                    FontSize = 26,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(tierCol),
                    Margin = new Thickness(0, 0, 36, 0)
                });
            }
            facts.Children.Add(new TextBlock
            {
                Text = a.Unlocked ? (a.UnlockTime.HasValue ? Loc.T("Conseguido el {0}", a.UnlockTime.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : Loc.T("Conseguido")) : Loc.T("Aún sin conseguir"),
                FontSize = 26,
                Foreground = a.Unlocked ? (Brush)new SolidColorBrush(tierCol) : MutedBrush
            });
            if (a.ProgressNum.HasValue && a.ProgressDenom.HasValue && a.ProgressDenom.Value > 0 && !a.Unlocked)
            {
                facts.Children.Add(new TextBlock { Text = "   " + a.ProgressNum.Value + " / " + a.ProgressDenom.Value, FontSize = 26, Foreground = MutedBrush });
            }
            texts.Children.Add(facts);
            texts.Margin = new Thickness(32, 0, 0, 0);

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            header.Children.Add(iconHolder);
            header.Children.Add(texts);

            // Zona de la captura: se rellena cuando el plugin la encuentra.
            Border shotHost = new Border
            {
                Width = 960,
                Height = 540,
                CornerRadius = new CornerRadius(22),
                Margin = new Thickness(0, 34, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, tierCol.R, tierCol.G, tierCol.B)),
                ClipToBounds = true,
                RenderTransformOrigin = new Point(0.1, 0.0),
                RenderTransform = new ScaleTransform(0.2, 0.2)
            };

            string acc, back;
            ButtonLabels(out acc, out back);
            TextBlock hint = new TextBlock
            {
                Text = Loc.T("▲ ▼ Otro logro     {0} Cerrar", back),
                FontSize = 22,
                Foreground = MutedBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 36)
            };

            StackPanel column = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 40) };
            column.Children.Add(header);
            column.Children.Add(shotHost);
            achDetail.Children.Add(column);
            achDetail.Children.Add(hint);

            if (animateCard)
            {
                column.Opacity = 0;
                column.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            }

            // Captura del logro (si la hay): se busca en segundo plano y sale del icono con un pequeño rebote.
            if (!secret && a.Unlocked && AchShotResolver != null)
            {
                Task.Run(() =>
                {
                    string path = null;
                    try
                    {
                        path = AchShotResolver(a);
                    }
                    catch
                    {
                    }
                    if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    {
                        return;
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!achDetailOpen || token != achDetailToken)
                            {
                                return;
                            }
                            BitmapImage bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.DecodePixelWidth = 1920;
                            bi.UriSource = new Uri(path);
                            bi.EndInit();
                            bi.Freeze();
                            Image shot = new Image { Source = bi, Stretch = Stretch.UniformToFill };
                            RenderOptions.SetBitmapScalingMode(shot, BitmapScalingMode.HighQuality);
                            shotHost.Child = shot;
                            shotHost.Visibility = Visibility.Visible;
                            ScaleTransform st = (ScaleTransform)shotHost.RenderTransform;
                            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                            TimeSpan t = TimeSpan.FromMilliseconds(560);
                            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.2, 1, t) { EasingFunction = ease });
                            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.2, 1, t) { EasingFunction = ease });
                            shotHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));
                            // El icono hace un pequeño pulso al «soltar» la captura.
                            ScaleTransform it = (ScaleTransform)iconHolder.RenderTransform;
                            DoubleAnimation pulse = new DoubleAnimation(1, 1.12, TimeSpan.FromMilliseconds(220)) { AutoReverse = true, EasingFunction = ease };
                            it.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
                            it.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, "No se pudo mostrar la captura del logro");
                        }
                    }));
                });
            }
        }
    }
}
