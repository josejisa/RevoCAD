using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RevoCAD.Shared.UI;
using WpfVisibility = System.Windows.Visibility;

namespace RevoCAD.UI
{
    public enum RevoDialogType
    {
        Information,
        Success,
        Warning,
        Error,
        Question,
        Destructive
    }

    public partial class RevoDialogWindow : Window
    {
        public RevoDialogWindow(
            string title,
            string message,
            RevoDialogType dialogType,
            string primaryButtonText,
            string secondaryButtonText = null)
        {
            InitializeComponent();
            ThemeService.Attach(this);

            TitleTextBlock.Text = string.IsNullOrWhiteSpace(title) ? "RevoCAD" : title;
            MessageTextBlock.Text = message ?? string.Empty;
            PrimaryButton.Content = string.IsNullOrWhiteSpace(primaryButtonText) ? "OK" : primaryButtonText;

            ConfigureSecondaryButton(secondaryButtonText);
            ConfigureAppearance(dialogType);
        }

        private void ConfigureSecondaryButton(string secondaryButtonText)
        {
            if (string.IsNullOrWhiteSpace(secondaryButtonText))
            {
                SecondaryButton.Visibility = WpfVisibility.Collapsed;
                SecondaryButton.IsCancel = false;
                PrimaryButton.IsCancel = true;
                return;
            }

            SecondaryButton.Content = secondaryButtonText;
            SecondaryButton.Visibility = WpfVisibility.Visible;
            SecondaryButton.IsCancel = true;
            PrimaryButton.IsCancel = false;
        }

        private void ConfigureAppearance(RevoDialogType dialogType)
        {
            SolidColorBrush accentBrush;

            switch (dialogType)
            {
                case RevoDialogType.Success:
                    accentBrush = CreateBrush(46, 125, 50);
                    IconTextBlock.Text = "\u2713";
                    break;
                case RevoDialogType.Warning:
                    accentBrush = CreateBrush(230, 149, 0);
                    IconTextBlock.Text = "!";
                    break;
                case RevoDialogType.Error:
                case RevoDialogType.Destructive:
                    accentBrush = CreateBrush(198, 40, 40);
                    IconTextBlock.Text = "!";
                    break;
                case RevoDialogType.Question:
                    accentBrush = CreateBrush(47, 128, 237);
                    IconTextBlock.Text = "?";
                    break;
                case RevoDialogType.Information:
                default:
                    accentBrush = CreateBrush(47, 128, 237);
                    IconTextBlock.Text = "i";
                    break;
            }

            IconBadge.Background = accentBrush;
            if (dialogType == RevoDialogType.Destructive)
            {
                PrimaryButton.Background = accentBrush;
                PrimaryButton.BorderBrush = accentBrush;
            }
        }

        private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void PrimaryButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void SecondaryButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
