using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.Shared.UI;
using WpfVisibility = System.Windows.Visibility;

namespace RevoCAD.UI
{
    public partial class DimTableWindow : Window
    {
        private readonly Document document;
        private readonly ObservableCollection<DimTableRowItem> rows = new ObservableCollection<DimTableRowItem>();
        private readonly int initialIgnoredCount;
        private bool initializing = true;

        public DimTableWindow(Document doc, IList<DimTableRowItem> initialRows, int ignoredNonDimensions)
        {
            document = doc;
            initialIgnoredCount = ignoredNonDimensions;

            InitializeComponent();
            ThemeService.Attach(this);
            BrandLogoService.Attach(this, LogoImage);

            string rawName = doc?.Name ?? string.Empty;
            ActiveDrawingTextBlock.Text = string.IsNullOrWhiteSpace(rawName) ? "Untitled.dwg" : Path.GetFileName(rawName);
            if (!string.IsNullOrWhiteSpace(rawName))
                ActiveDrawingTextBlock.ToolTip = rawName;

            List<string> fonts = DimTableService.GetAvailableFonts();
            FontComboBox.ItemsSource = fonts;
            FontComboBox.SelectedItem = fonts.Contains("Arial") ? "Arial" : fonts[0];

            double defaultHeight = DimTableService.GetDefaultTextHeight(doc);
            TextHeightBox.Text = defaultHeight.ToString("0.####", CultureInfo.InvariantCulture);

            if (initialRows != null)
            {
                foreach (DimTableRowItem row in initialRows)
                    rows.Add(row);
            }

            TablePreviewGrid.ItemsSource = rows;
            initializing = false;
            SyncColumnsAndSummary();
        }

        private void ColumnConfig_Changed(object sender, EventArgs e)
        {
            if (initializing) return;
            SyncColumnsAndSummary();
        }

        private void UnitModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing) return;
            string mode = GetUnitMode();
            foreach (DimTableRowItem row in rows)
                row.Unit = DimTableService.ResolveUnit(mode, row.AutoUnit, row.IsAngular);
        }

        private void SyncColumnsAndSummary()
        {
            bool showUnit = ShowUnitCheckBox?.IsChecked == true;
            bool showType = ShowTypeCheckBox?.IsChecked == true;

            if (UnitHeaderBox != null) UnitHeaderBox.IsEnabled = showUnit;
            if (TypeHeaderBox != null) TypeHeaderBox.IsEnabled = showType;

            if (ColVariable != null)
                ColVariable.Header = string.IsNullOrWhiteSpace(VariableHeaderBox?.Text) ? "VARIABLE" : VariableHeaderBox.Text.Trim();
            if (ColValue != null)
                ColValue.Header = string.IsNullOrWhiteSpace(ValueHeaderBox?.Text) ? "VALUE" : ValueHeaderBox.Text.Trim();
            if (ColUnit != null)
            {
                ColUnit.Header = string.IsNullOrWhiteSpace(UnitHeaderBox?.Text) ? "UNIT" : UnitHeaderBox.Text.Trim();
                ColUnit.Visibility = showUnit ? WpfVisibility.Visible : WpfVisibility.Collapsed;
            }
            if (ColType != null)
            {
                ColType.Header = string.IsNullOrWhiteSpace(TypeHeaderBox?.Text) ? "TYPE" : TypeHeaderBox.Text.Trim();
                ColType.Visibility = showType ? WpfVisibility.Visible : WpfVisibility.Collapsed;
            }

            for (int i = 0; i < rows.Count; i++)
                rows[i].Order = i + 1;

            if (initialIgnoredCount > 0)
            {
                WarningBanner.Visibility = WpfVisibility.Visible;
                WarningBannerText.Text = $"{initialIgnoredCount} non-dimension object(s) from the initial selection were ignored.";
            }
            else
            {
                WarningBanner.Visibility = WpfVisibility.Collapsed;
                WarningBannerText.Text = string.Empty;
            }

            RowCountText.Text = rows.Count == 0
                ? "RevoCAD · No dimensions selected"
                : $"RevoCAD · {rows.Count} dimension(s) ready";

            if (InsertTableButton != null)
                InsertTableButton.IsEnabled = rows.Count > 0;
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
            foreach (DimTableRowItem row in rows)
                existingIds.Add(row.DimensionId);

            Hide();
            try
            {
                List<ObjectId> updatedIds = pickInOrder
                    ? DimSelectionService.PickDimensionsInOrder(document, existingIds)
                    : DimSelectionService.SelectDimensionsMultiple(document, existingIds);

                List<DimTableRowItem> reloaded = DimTableService.LoadTableRows(document, updatedIds, GetUnitMode());
                rows.Clear();
                foreach (DimTableRowItem item in reloaded)
                    rows.Add(item);
            }
            finally
            {
                Show();
                Activate();
                SyncColumnsAndSummary();
            }
        }

        private void MoveUpButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = TablePreviewGrid.SelectedIndex;
            if (idx <= 0 || idx >= rows.Count) return;
            rows.Move(idx, idx - 1);
            TablePreviewGrid.SelectedIndex = idx - 1;
            SyncColumnsAndSummary();
        }

        private void MoveDownButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = TablePreviewGrid.SelectedIndex;
            if (idx < 0 || idx >= rows.Count - 1) return;
            rows.Move(idx, idx + 1);
            TablePreviewGrid.SelectedIndex = idx + 1;
            SyncColumnsAndSummary();
        }

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = TablePreviewGrid.SelectedIndex;
            if (idx < 0 || idx >= rows.Count) return;
            rows.RemoveAt(idx);
            if (rows.Count > 0)
                TablePreviewGrid.SelectedIndex = Math.Min(idx, rows.Count - 1);
            SyncColumnsAndSummary();
        }

        private void ClearAllButton_Click(object sender, RoutedEventArgs e)
        {
            rows.Clear();
            SyncColumnsAndSummary();
        }

        private void InsertTableButton_Click(object sender, RoutedEventArgs e)
        {
            if (rows.Count == 0)
            {
                ShowDialogMessage("Dim Table", "Please select at least one dimension first.", RevoDialogType.Warning);
                return;
            }

            if (!double.TryParse(TextHeightBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double textHeight) || textHeight <= 0.0)
            {
                ShowDialogMessage("Dim Table", "Please enter a valid positive Text Height (e.g. 0.18 or 2.5).", RevoDialogType.Warning);
                return;
            }

            var options = new DimTableOptions
            {
                TableTitle = TableTitleBox.Text?.Trim(),
                VariableHeader = VariableHeaderBox.Text?.Trim(),
                ValueHeader = ValueHeaderBox.Text?.Trim(),
                UnitHeader = UnitHeaderBox.Text?.Trim(),
                TypeHeader = TypeHeaderBox.Text?.Trim(),
                ShowUnitColumn = ShowUnitCheckBox.IsChecked == true,
                ShowTypeColumn = ShowTypeCheckBox.IsChecked == true,
                FontFamilyName = Convert.ToString(FontComboBox.SelectedItem),
                TextHeight = textHeight,
                UnitMode = GetUnitMode()
            };

            Hide();
            try
            {
                if (!DimTableService.PromptInsertionPoint(document, out Point3d insertionPoint))
                {
                    Show();
                    Activate();
                    return;
                }

                DimTableService.CreateDimensionTable(document, insertionPoint, rows, options);
                Show();
                Activate();
                ShowDialogMessage("Dim Table", $"Inserted dimension table with {rows.Count} row(s).", RevoDialogType.Success);
                Close();
            }
            catch (System.Exception ex)
            {
                Show();
                Activate();
                ShowDialogMessage("Dim Table", "Unable to insert dimension table.\n\n" + ex.Message, RevoDialogType.Error);
            }
        }

        private string GetUnitMode()
        {
            var item = UnitModeCombo?.SelectedItem as ComboBoxItem;
            return Convert.ToString(item?.Tag) ?? "Auto";
        }

        private void ShowDialogMessage(string title, string message, RevoDialogType type)
        {
            var dlg = new RevoDialogWindow(title, message, type, "OK")
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            var about = new DimTableAboutWindow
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
