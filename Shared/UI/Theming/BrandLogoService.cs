using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace RevoCAD.Shared.UI
{
    /// <summary>
    /// Switches embedded brand artwork for the effective RevoCAD theme.
    /// </summary>
    public static class BrandLogoService
    {
        private const string LightName =
            "RevoCAD.Resources.logo_RevoCAD_Horizontal.png";
        private const string DarkName =
            "RevoCAD.Resources.logo_RevoCAD_Horizontal_Dark.png";

        private static bool loaded;
        private static BitmapSource lightLogo;
        private static BitmapSource darkLogo;

        public static void Attach(Window window, Image logo)
        {
            if (window == null || logo == null) return;

            EventHandler changed = (sender, args) => Update(logo);
            EventHandler closed = null;
            closed = (sender, args) =>
            {
                ThemeService.AppearanceChanged -= changed;
                window.Closed -= closed;
            };

            ThemeService.AppearanceChanged += changed;
            window.Closed += closed;
            Update(logo);
        }

        private static void Update(Image logo)
        {
            if (!loaded)
            {
                lightLogo = LoadEmbeddedImage(LightName);
                darkLogo = LoadEmbeddedImage(DarkName);
                loaded = true;
            }

            BitmapSource source = ThemeService.EffectiveDark
                ? (darkLogo ?? lightLogo)
                : (lightLogo ?? darkLogo);

            logo.Source = source;
            logo.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private static BitmapSource LoadEmbeddedImage(string resourceName)
        {
            try
            {
                using (Stream stream = typeof(BrandLogoService).Assembly
                    .GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = stream;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
