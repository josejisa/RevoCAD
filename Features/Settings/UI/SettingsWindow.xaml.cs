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
            FloatingTransparencySlider.Value = FloatingToolbarAppearancePreference.TransparencyPercent;
            TransparencyPercentText.Text = FloatingToolbarAppearancePreference.TransparencyPercent + "%";
            ShowSettingsSection(false);
            initializing = false;
            UpdateThemeLabel();
            ThemeService.AppearanceChanged += ThemeService_AppearanceChanged;
            Closed += SettingsWindow_Closed;
        }

        private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (initializing) return;
            RadioButton choice = sender as RadioButton;
            ThemeService.AppearanceMode mode;
            if (choice == null || !Enum.TryParse(Convert.ToString(choice.Tag), out mode)) return;
            bool persisted = ThemeService.SetPreference(mode);
            SaveStatusText.Text = persisted ? "Preference saved for this Windows user."
                : "Theme applied for this session, but the preference could not be saved.";
            UpdateThemeLabel();
        }

        private void ShowSettingsSection(bool floating)
        {
            AppearancePage.Visibility = floating ? Visibility.Collapsed : Visibility.Visible;
            FloatingToolsPage.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
            ApplyNavigationVisual(AppearanceNavigationItem, !floating);
            ApplyNavigationVisual(FloatingNavigationItem, floating);
        }

        private static void ApplyNavigationVisual(Border item, bool selected)
        {
            item.BorderThickness = selected ? new Thickness(0, 0, 3, 0) : new Thickness(0);
            item.SetResourceReference(Border.BackgroundProperty,
                selected ? "RevoTheme_Settings_SelectedSurface" : "RevoTheme_Settings_SidebarSurface");
            item.SetResourceReference(Border.BorderBrushProperty,
                selected ? "RevoTheme_Settings_SelectedBorder" : "RevoTheme_Settings_SidebarSurface");
        }

        private void AppearanceNavigation_Click(object sender, MouseButtonEventArgs e)
        {
            ShowSettingsSection(false);
            AppearanceNavigationItem.Focus();
            e.Handled = true;
        }

        private void FloatingNavigation_Click(object sender, MouseButtonEventArgs e)
        {
            ShowSettingsSection(true);
            FloatingNavigationItem.Focus();
            e.Handled = true;
        }

        private void AppearanceNavigation_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Space) return;
            ShowSettingsSection(false);
            e.Handled = true;
        }

        private void FloatingNavigation_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Space) return;
            ShowSettingsSection(true);
            e.Handled = true;
        }

        private void FloatingTransparencySlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (initializing || FloatingTransparencySlider == null) return;
            int value = (int)Math.Round(FloatingTransparencySlider.Value,
                MidpointRounding.AwayFromZero);
            TransparencyPercentText.Text = value + "%";
            bool saved = FloatingToolbarAppearancePreference.SetTransparencyPercent(value);
            SetFloatingStatus(saved
                ? "Floating background transparency saved for this Windows user."
                : "Transparency applied for this session, but the preference could not be saved.");
        }

        private void ResetFloatingTransparency_Click(object sender, RoutedEventArgs e)
        {
            FloatingTransparencySlider.Value = FloatingToolbarAppearancePreference.DefaultTransparencyPercent;
        }

        private void SetFloatingStatus(string message)
        {
            FloatingSaveStatusText.Text = message;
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
