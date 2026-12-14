using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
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
            RevoCAD.Shared.UI.ThemeService.Attach(this);

            TitleTextBlock.Text =
                string.IsNullOrWhiteSpace(title)
                    ? "RevoCAD"
                    : title;

            MessageTextBlock.Text =
                message ?? string.Empty;

            PrimaryButton.Content =
                string.IsNullOrWhiteSpace(primaryButtonText)
                    ? "OK"
                    : primaryButtonText;

            ConfigureSecondaryButton(
                secondaryButtonText);

            ConfigureAppearance(
                dialogType);
        }

        // Only the Create confirmation uses this compact, theme-aware summary.
        // The generic dialog constructor and its other callers remain unchanged.
        public sealed class ExportFormatSummaryRow
        {
            public string Format { get; set; }
            public string Count { get; set; }
        }

        public void SetExportSummary(
            IEnumerable<KeyValuePair<string, int>> counts,
            string outputFolder,
            int pendingCount)
        {
            var rows = new List<ExportFormatSummaryRow>();
            int total = 0;
            foreach (KeyValuePair<string, int> item in counts)
            {
                int quantity = Math.Max(0, item.Value);
                total += quantity;
                // Zero-count formats remain in the execution plan; the confirmation
                // only omits their read-only display rows.
                if (quantity == 0)
                    continue;
                rows.Add(new ExportFormatSummaryRow
                {
                    Format = item.Key,
                    Count = quantity.ToString()
                });
            }

            ExportTotalTextBlock.Text = total == 1
                ? "1 file will be created"
                : total + " files will be created";
            ExportFormatItemsControl.ItemsSource = rows;
            // Only the Create confirmation swaps the question mark for a file icon.
            IconTextBlock.Visibility = WpfVisibility.Collapsed;
            ExportFilesIconPath.Visibility = WpfVisibility.Visible;
            ExportFolderTextBlock.Text = outputFolder ?? string.Empty;
            ExportPendingTextBlock.Visibility = pendingCount > 0
                ? WpfVisibility.Visible
                : WpfVisibility.Collapsed;
            if (pendingCount > 0)
                ExportPendingTextBlock.Text = pendingCount +
                    (pendingCount == 1
                        ? " file in another format remains pending."
                        : " files in other formats remain pending.");
            DialogMessageScrollViewer.MaxHeight = 256;
            MessageTextBlock.Visibility = WpfVisibility.Collapsed;
            ExportSummaryPanel.Visibility = WpfVisibility.Visible;
        }

        private void ConfigureSecondaryButton(
            string secondaryButtonText)
        {
            if (string.IsNullOrWhiteSpace(
                    secondaryButtonText))
            {
                SecondaryButton.Visibility =
                    WpfVisibility.Collapsed;

                SecondaryButton.IsCancel =
                    false;

                return;
            }

            SecondaryButton.Content =
                secondaryButtonText;

            SecondaryButton.Visibility =
                WpfVisibility.Visible;

            SecondaryButton.IsCancel =
                true;
        }

        private void ConfigureAppearance(
            RevoDialogType dialogType)
        {
            SolidColorBrush accentBrush;

            switch (dialogType)
            {
                case RevoDialogType.Success:

                    accentBrush =
                        CreateBrush(
                            46,
                            125,
                            50);

                    IconTextBlock.Text =
                        "\u2713";

                    break;

                case RevoDialogType.Warning:

                    accentBrush =
                        CreateBrush(
                            230,
                            149,
                            0);

                    IconTextBlock.Text =
                        "!";

                    break;

                case RevoDialogType.Error:

                    accentBrush =
                        CreateBrush(
                            198,
                            40,
                            40);

                    IconTextBlock.Text =
                        "!";

                    break;

                case RevoDialogType.Question:

                    accentBrush =
                        CreateBrush(
                            47,
                            128,
                            237);

                    IconTextBlock.Text =
                        "?";

                    break;

                case RevoDialogType.Destructive:

                    accentBrush =
                        CreateBrush(
                            198,
                            40,
                            40);

                    IconTextBlock.Text =
                        "!";

                    break;

                case RevoDialogType.Information:

                default:

                    accentBrush =
                        CreateBrush(
                            47,
                            128,
                            237);

                    IconTextBlock.Text =
                        "i";

                    break;
            }

            IconCircleBorder.Background =
                accentBrush;

            PrimaryButton.Background =
                accentBrush;

            PrimaryButton.BorderBrush =
                accentBrush;

            PrimaryButton.Foreground =
                Brushes.White;
        }

        private static SolidColorBrush CreateBrush(
            byte red,
            byte green,
            byte blue)
        {
            SolidColorBrush brush =
                new SolidColorBrush(
                    Color.FromRgb(
                        red,
                        green,
                        blue));

            brush.Freeze();

            return brush;
        }

        private void Header_MouseLeftButtonDown(
            object sender,
            MouseButtonEventArgs e)
        {
            if (e.ChangedButton !=
                MouseButton.Left)
            {
                return;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void PrimaryButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            DialogResult =
                true;
        }

        private void SecondaryButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            DialogResult =
                false;
        }

        private void TopCloseButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            DialogResult =
                false;
        }
    }
}