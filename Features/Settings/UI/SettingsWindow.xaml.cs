using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RevoCAD.Shared.UI;

namespace RevoCAD.UI
{
    public partial class SettingsWindow : Window
    {
        private bool initializing = true;

        public SettingsWindow()
        {
            InitializeComponent();
            ThemeService.Attach(this);
            BrandLogoService.Attach(this, LogoImage);

            switch (ThemeService.Preference)
            {
                case ThemeService.AppearanceMode.Dark: DarkRadio.IsChecked = true; break;
                case ThemeService.AppearanceMode.Light: LightRadio.IsChecked = true; break;
                default: FollowAutoCadRadio.IsChecked = true; break;
            }

            initializing = false;
            UpdateThemeLabel();
            ThemeService.AppearanceChanged += ThemeService_AppearanceChanged;
            Closed += SettingsWindow_Closed;
        }

        private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (initializing) return;
            var choice = sender as RadioButton;
            ThemeService.AppearanceMode mode;
            if (choice == null || !Enum.TryParse(Convert.ToString(choice.Tag), out mode)) return;
            bool persisted = ThemeService.SetPreference(mode);
            SaveStatusText.Text = persisted
                ? "Preference saved for this Windows user."
                : "Theme applied for this session, but the preference could not be saved.";
            UpdateThemeLabel();
        }

        private void ThemeService_AppearanceChanged(object sender, EventArgs e)
        {
            UpdateThemeLabel();
        }

        private void UpdateThemeLabel()
        {
            ActiveThemeText.Text = "Active RevoCAD theme: " + ThemeService.ActiveThemeDescription;
        }

        private void SettingsWindow_Closed(object sender, EventArgs e)
        {
            ThemeService.AppearanceChanged -= ThemeService_AppearanceChanged;
            Closed -= SettingsWindow_Closed;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
