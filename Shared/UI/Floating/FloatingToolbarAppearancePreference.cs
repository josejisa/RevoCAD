using System;
using System.IO;
using System.Windows.Controls;

namespace RevoCAD.Shared.UI
{
    /// <summary>
    /// Preferencia global por usuario para transparencia de fondo (0 a 30 %, default 6 %)
    /// en barras/paletas flotantes modeless. Afecta SOLO el Border de fondo, nunca bordes,
    /// sombras, botones, iconos ni texto.
    /// </summary>
    public static class FloatingToolbarAppearancePreference
    {
        public const int DefaultTransparencyPercent = 6;
        public const int MinimumTransparencyPercent = 0;
        public const int MaximumTransparencyPercent = 30;

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ThemeService.AppDataFolderName, "floating-toolbar-transparency.txt");
        private static bool initialized;
        private static int transparencyPercent = DefaultTransparencyPercent;

        public static event EventHandler Changed;

        public static int TransparencyPercent
        {
            get
            {
                if (!initialized)
                {
                    initialized = true;
                    try
                    {
                        if (File.Exists(FilePath))
                        {
                            int stored;
                            if (int.TryParse(File.ReadAllText(FilePath).Trim(), out stored))
                                transparencyPercent = Clamp(stored);
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return transparencyPercent;
            }
        }

        public static double BackgroundOpacity => 1.0 - TransparencyPercent / 100.0;

        public static bool SetTransparencyPercent(int value)
        {
            value = Clamp(value);
            if (TransparencyPercent == value) return true;
            transparencyPercent = value;
            bool saved;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                saved = true;
            }
            catch (IOException) { saved = false; }
            catch (UnauthorizedAccessException) { saved = false; }
            Changed?.Invoke(null, EventArgs.Empty);
            return saved;
        }

        public static void ApplyBackgroundOpacity(Border backgroundLayer)
        {
            if (backgroundLayer != null)
                backgroundLayer.Opacity = BackgroundOpacity;
        }

        private static int Clamp(int value)
        {
            return Math.Max(MinimumTransparencyPercent,
                Math.Min(MaximumTransparencyPercent, value));
        }
    }
}
