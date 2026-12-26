using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.Shared.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using WpfVisibility = System.Windows.Visibility;

namespace RevoCAD.UI
{
    public partial class DimPrefixSuffixWindow : Window
    {
        private readonly Document document;
        private readonly ObservableCollection<DimSelectionItem> items = new ObservableCollection<DimSelectionItem>();
        private readonly int initialIgnoredCount;
        private bool initializing = true;

        public DimPrefixSuffixWindow(Document doc, IList<DimSelectionItem> initialItems, int ignoredNonDimensions)
        {
            document = doc;
            initialIgnoredCount = ignoredNonDimensions;

            InitializeComponent();
            ThemeService.Attach(this);
            BrandLogoService.Attach(this, LogoImage);

            string rawName = doc?.Name ?? string.Empty;
            string displayName = string.IsNullOrWhiteSpace(rawName) ? "Untitled.dwg" : Path.GetFileName(rawName);
            ActiveDrawingTextBlock.Text = displayName;
            if (!string.IsNullOrWhiteSpace(rawName))
                ActiveDrawingTextBlock.ToolTip = rawName;

            if (initialItems != null)
            {
                foreach (DimSelectionItem item in initialItems)
                    items.Add(item);
            }

            DimensionsGrid.ItemsSource = items;
            initializing = false;
            RefreshPreview();
        }

        private void ConfigChanged(object sender, EventArgs e)
        {
            if (initializing) return;
            RefreshPreview();
        }

        private DimPrefixSuffixOptions ReadOptions()
        {
            DimTextInputMode prefixMode = ParseMode(PrefixModeCombo);
            DimTextInputMode suffixMode = ParseMode(SuffixModeCombo);
            DimExistingMode existingMode = ParseExistingMode(ExistingModeCombo);

            bool isClear = existingMode == DimExistingMode.ClearPrefixSuffix;
            if (PrefixInputsGrid != null)
                PrefixInputsGrid.IsEnabled = !isClear && prefixMode != DimTextInputMode.None;
            if (SuffixInputsGrid != null)
                SuffixInputsGrid.IsEnabled = !isClear && suffixMode != DimTextInputMode.None;
            if (PrefixStepBox != null)
                PrefixStepBox.IsEnabled = !isClear && prefixMode == DimTextInputMode.Sequence;
            if (SuffixStepBox != null)
                SuffixStepBox.IsEnabled = !isClear && suffixMode == DimTextInputMode.Sequence;

            return new DimPrefixSuffixOptions
            {
                PrefixMode = prefixMode,
                PrefixValue = PrefixValueBox?.Text ?? string.Empty,
                PrefixSeparator = ReadSeparator(PrefixSeparatorCombo, PrefixCustomSeparatorBox),
                PrefixStep = ParseStep(PrefixStepBox?.Text),
                SuffixMode = suffixMode,
                SuffixValue = SuffixValueBox?.Text ?? string.Empty,
                SuffixSeparator = ReadSeparator(SuffixSeparatorCombo, SuffixCustomSeparatorBox),
                SuffixStep = ParseStep(SuffixStepBox?.Text),
                ExistingMode = existingMode,
                SkipManualOverrides = SkipManualCheckBox?.IsChecked == true
            };
        }

        private void RefreshPreview()
        {
            DimPrefixSuffixOptions options = ReadOptions();

            int seqIndex = 0;
            int manualWarnings = 0;
            int readyCount = 0;

            for (int i = 0; i < items.Count; i++)
            {
                DimSelectionItem item = items[i];
                item.Order = i + 1;

                string nextDimText = DimSequenceEngine.BuildDimensionText(
                    item.CurrentDimensionText,
                    options,
                    seqIndex,
                    out bool skippedManual);

                if (skippedManual)
                {
                    manualWarnings++;
                    item.PreviewText = item.CurrentDisplay;
                    item.Status = "Warning: Manual override (skipped)";
                    item.WillModify = false;
                }
                else
                {
                    seqIndex++;
                    item.PreviewText = DimSequenceEngine.FormatPreview(nextDimText, item.MeasuredDisplay);
                    bool changed = !string.Equals(item.CurrentDimensionText ?? string.Empty, nextDimText, StringComparison.Ordinal);
                    item.Status = changed ? "Ready" : "Unchanged";
                    item.WillModify = changed;
                    if (changed) readyCount++;
                }
            }

            UpdateSampleText(options);
            UpdateWarnings(manualWarnings);
            SelectionCountText.Text = items.Count == 0
                ? "RevoCAD · No dimensions selected"
                : $"RevoCAD · {items.Count} selected · {readyCount} to update";

            if (ApplyButton != null)
                ApplyButton.IsEnabled = readyCount > 0;
        }

        private void UpdateSampleText(DimPrefixSuffixOptions options)
        {
            if (SampleSummaryText == null) return;
            if (options.ExistingMode == DimExistingMode.ClearPrefixSuffix)
            {
                SampleSummaryText.Text = "Sample: 1.41, 1.41, 1.41";
                return;
            }

            string s1 = DimSequenceEngine.FormatPreview(
                DimSequenceEngine.BuildDimensionText(string.Empty, options, 0, out _), "1.41");
            string s2 = DimSequenceEngine.FormatPreview(
                DimSequenceEngine.BuildDimensionText(string.Empty, options, 1, out _), "1.41");
            string s3 = DimSequenceEngine.FormatPreview(
                DimSequenceEngine.BuildDimensionText(string.Empty, options, 2, out _), "1.41");

            SampleSummaryText.Text = $"Sample: {s1}, {s2}, {s3}";
        }

        private void UpdateWarnings(int manualWarnings)
        {
            if (WarningBanner == null || WarningBannerText == null) return;
            var messages = new List<string>();

            if (initialIgnoredCount > 0)
                messages.Add($"{initialIgnoredCount} non-dimension object(s) from the initial selection were ignored.");

            if (manualWarnings > 0)
                messages.Add($"{manualWarnings} dimension(s) have manual text overrides without '<>' and will be skipped to protect custom text.");

            if (messages.Count == 0)
            {
                WarningBanner.Visibility = WpfVisibility.Collapsed;
                WarningBannerText.Text = string.Empty;
            }
            else
            {
                WarningBanner.Visibility = WpfVisibility.Visible;
                WarningBannerText.Text = string.Join(" ", messages);
            }
        }

        private void PickOrderButton_Click(object sender, RoutedEventArgs e)
        {
            PickFromAutoCad(pickInOrder: true);
        }

        private void SelectMultiButton_Click(object sender, RoutedEventArgs e)
        {
            PickFromAutoCad(pickInOrder: false);
        }

        private void PickFromAutoCad(bool pickInOrder)
        {
            if (document == null) return;
            var existingIds = new List<ObjectId>();
            foreach (DimSelectionItem item in items)
                existingIds.Add(item.DimensionId);

            Hide();
            try
            {
                List<ObjectId> updatedIds = pickInOrder
                    ? DimSelectionService.PickDimensionsInOrder(document, existingIds)
                    : DimSelectionService.SelectDimensionsMultiple(document, existingIds);

                List<DimSelectionItem> reloaded = DimSelectionService.LoadDimensionItems(document, updatedIds);
                items.Clear();
                foreach (DimSelectionItem item in reloaded)
                    items.Add(item);
            }
            finally
            {
                Show();
                Activate();
                RefreshPreview();
            }
        }

        private void MoveUpButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = DimensionsGrid.SelectedIndex;
            if (idx <= 0 || idx >= items.Count) return;
            items.Move(idx, idx - 1);
            DimensionsGrid.SelectedIndex = idx - 1;
            RefreshPreview();
        }

        private void MoveDownButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = DimensionsGrid.SelectedIndex;
            if (idx < 0 || idx >= items.Count - 1) return;
            items.Move(idx, idx + 1);
            DimensionsGrid.SelectedIndex = idx + 1;
            RefreshPreview();
        }

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = DimensionsGrid.SelectedIndex;
            if (idx < 0 || idx >= items.Count) return;
            items.RemoveAt(idx);
            if (items.Count > 0)
                DimensionsGrid.SelectedIndex = Math.Min(idx, items.Count - 1);
            RefreshPreview();
        }

        private void ClearAllButton_Click(object sender, RoutedEventArgs e)
        {
            items.Clear();
            RefreshPreview();
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            if (items.Count == 0)
            {
                ShowDialogMessage("Dim Prefix / Suffix", "Please select at least one dimension first.", RevoDialogType.Warning);
                return;
            }

            DimPrefixSuffixOptions options = ReadOptions();
            if (options.PrefixMode == DimTextInputMode.Sequence && string.IsNullOrWhiteSpace(options.PrefixValue))
            {
                ShowDialogMessage("Dim Prefix / Suffix", "Please enter a starting value for the Prefix sequence (e.g. A, 1, or A1).", RevoDialogType.Warning);
                return;
            }

            if (options.SuffixMode == DimTextInputMode.Sequence && string.IsNullOrWhiteSpace(options.SuffixValue))
            {
                ShowDialogMessage("Dim Prefix / Suffix", "Please enter a starting value for the Suffix sequence.", RevoDialogType.Warning);
                return;
            }

            try
            {
                DimApplyResult result = DimSelectionService.ApplyChanges(document, items, options);
                string summary = $"Updated {result.ModifiedCount} dimension(s).";
                if (result.SkippedManualCount > 0)
                    summary += $"\nSkipped {result.SkippedManualCount} dimension(s) with manual text overrides.";
                if (result.UnchangedCount > 0)
                    summary += $"\n{result.UnchangedCount} dimension(s) were already up to date.";

                ShowDialogMessage("Dim Prefix / Suffix", summary, RevoDialogType.Success);
                DialogResult = true;
                Close();
            }
            catch (System.Exception ex)
            {
                ShowDialogMessage("Dim Prefix / Suffix", "Unable to update dimensions.\n\n" + ex.Message, RevoDialogType.Error);
            }
        }

        private void ShowDialogMessage(string title, string message, RevoDialogType type)
        {
            var dlg = new RevoDialogWindow(title, message, type, "OK")
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private static DimTextInputMode ParseMode(ComboBox combo)
        {
            var selected = combo?.SelectedItem as ComboBoxItem;
            string tag = Convert.ToString(selected?.Tag);
            if (Enum.TryParse(tag, out DimTextInputMode mode))
                return mode;
            return DimTextInputMode.None;
        }

        private static DimExistingMode ParseExistingMode(ComboBox combo)
        {
            var selected = combo?.SelectedItem as ComboBoxItem;
            string tag = Convert.ToString(selected?.Tag);
            if (Enum.TryParse(tag, out DimExistingMode mode))
                return mode;
            return DimExistingMode.ReplacePrefixSuffix;
        }

        private static string ReadSeparator(ComboBox combo, TextBox customBox)
        {
            if (combo == null) return string.Empty;
            var selected = combo.SelectedItem as ComboBoxItem;
            string tag = Convert.ToString(selected?.Tag) ?? string.Empty;
            bool isCustom = string.Equals(tag, "__CUSTOM__", StringComparison.Ordinal);

            if (customBox != null)
                customBox.Visibility = isCustom ? WpfVisibility.Visible : WpfVisibility.Collapsed;

            return isCustom ? (customBox?.Text ?? string.Empty) : tag;
        }

        private static int ParseStep(string text)
        {
            if (int.TryParse(text, out int step) && step > 0)
                return step;
            return 1;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            var about = new DimPrefixSuffixAboutWindow
            {
                Owner = this
            };
            about.ShowDialog();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
