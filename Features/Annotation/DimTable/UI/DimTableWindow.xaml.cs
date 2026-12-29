using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        private ObjectId targetTableId = ObjectId.Null;
        private List<DimTableRowItem> existingTableRows = new List<DimTableRowItem>();
        private bool initializing = true;

        public DimTableWindow(Document doc, IList<DimTableRowItem> initialRows, int ignoredNonDimensions, DimTableOptions initialOptions = null)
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

            List<DwgTextStyleOption> styles = DimTableService.GetDrawingTextStyles(doc);
            TextStyleComboBox.ItemsSource = styles;
            if (styles.Count > 0)
            {
                DwgTextStyleOption current = styles.Find(s => doc != null && s.StyleId == doc.Database.Textstyle);
                TextStyleComboBox.SelectedItem = current ?? styles[0];
            }

            if (initialOptions != null)
                ApplyDetectedOptions(initialOptions);

            if (initialRows != null)
            {
                foreach (DimTableRowItem row in initialRows)
                    rows.Add(row);
                DimTableService.SortRowsByVariable(rows);
            }

            TablePreviewGrid.ItemsSource = rows;
            initializing = false;
            SyncColumnsAndSummary();
        }

        private void ApplyDetectedOptions(DimTableOptions detected)
        {
            if (detected == null) return;
            if (!string.IsNullOrWhiteSpace(detected.TableTitle)) TableTitleBox.Text = detected.TableTitle;
            if (!string.IsNullOrWhiteSpace(detected.VariableHeader)) VariableHeaderBox.Text = detected.VariableHeader;
            if (!string.IsNullOrWhiteSpace(detected.ValueHeader)) ValueHeaderBox.Text = detected.ValueHeader;
            ShowUnitCheckBox.IsChecked = detected.ShowUnitColumn;
            ShowTypeCheckBox.IsChecked = detected.ShowTypeColumn;
            if (detected.ShowUnitColumn && !string.IsNullOrWhiteSpace(detected.UnitHeader)) UnitHeaderBox.Text = detected.UnitHeader;
            if (detected.ShowTypeColumn && !string.IsNullOrWhiteSpace(detected.TypeHeader)) TypeHeaderBox.Text = detected.TypeHeader;
        }

        private bool IsUpdateMode => !targetTableId.IsNull;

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

        private void UnselectedBehaviorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing || !IsUpdateMode) return;
            UnselectedTableRowsBehavior behavior = GetUnselectedBehavior();
            foreach (DimTableRowItem row in rows)
            {
                if (row.IsFromExistingTable && !row.IsMatchedInSelection)
                {
                    row.SyncStatus = behavior == UnselectedTableRowsBehavior.RemoveUnselected
                        ? "Will Remove"
                        : "Unselected (Skipped)";
                }
            }
            SyncColumnsAndSummary();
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

            if (UpdateModeBanner != null)
                UpdateModeBanner.Visibility = IsUpdateMode ? WpfVisibility.Visible : WpfVisibility.Collapsed;

            if (InsertTableButton != null)
            {
                InsertTableButton.Content = IsUpdateMode ? "Apply Update" : "Insert Table";
                InsertTableButton.IsEnabled = rows.Count > 0;
            }

            if (ExportCsvButton != null)
            {
                ExportCsvButton.IsEnabled = true;
            }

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
                : $"RevoCAD · {rows.Count} row(s)";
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
            {
                if (!row.DimensionId.IsNull)
                    existingIds.Add(row.DimensionId);
            }

            Hide();
            try
            {
                List<ObjectId> updatedIds = DimTableService.PickDimensionsWithSpaceSupport(document, existingIds, pickInOrder);
                List<DimTableRowItem> loaded = DimTableService.LoadTableRows(document, updatedIds, GetUnitMode());

                if (IsUpdateMode)
                {
                    ApplyReconciliation(loaded);
                }
                else
                {
                    rows.Clear();
                    foreach (DimTableRowItem item in loaded)
                        rows.Add(item);
                    DimTableService.SortRowsByVariable(rows);
                }
            }
            finally
            {
                Show();
                Activate();
                SyncColumnsAndSummary();
            }
        }

        private void LoadUpdateTableButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null) return;

            Hide();
            try
            {
                ObjectId selectedTable = DimTableService.PromptExistingTable(document);
                if (selectedTable.IsNull)
                    return;

                List<DimTableRowItem> existing = DimTableService.ReadExistingTableRows(document, selectedTable, out DimTableOptions detected);

                // Prompt user to pick dimensions to reconcile against the table
                List<ObjectId> pickedIds = DimTableService.PickDimensionsWithSpaceSupport(document, null, pickInOrder: false);
                List<DimTableRowItem> selectedDimRows = DimTableService.LoadTableRows(document, pickedIds, GetUnitMode());

                targetTableId = selectedTable;
                existingTableRows = existing;

                initializing = true;
                if (!string.IsNullOrWhiteSpace(detected.TableTitle)) TableTitleBox.Text = detected.TableTitle;
                if (!string.IsNullOrWhiteSpace(detected.VariableHeader)) VariableHeaderBox.Text = detected.VariableHeader;
                if (!string.IsNullOrWhiteSpace(detected.ValueHeader)) ValueHeaderBox.Text = detected.ValueHeader;
                ShowUnitCheckBox.IsChecked = detected.ShowUnitColumn;
                ShowTypeCheckBox.IsChecked = detected.ShowTypeColumn;
                if (detected.ShowUnitColumn && !string.IsNullOrWhiteSpace(detected.UnitHeader)) UnitHeaderBox.Text = detected.UnitHeader;
                if (detected.ShowTypeColumn && !string.IsNullOrWhiteSpace(detected.TypeHeader)) TypeHeaderBox.Text = detected.TypeHeader;
                initializing = false;

                ApplyReconciliation(selectedDimRows);
            }
            finally
            {
                Show();
                Activate();
                SyncColumnsAndSummary();
            }
        }

        private void ApplyReconciliation(IList<DimTableRowItem> selectedDimRows)
        {
            UnselectedTableRowsBehavior behavior = GetUnselectedBehavior();
            List<DimTableRowItem> merged = DimTableService.ReconcileTableRows(
                existingTableRows,
                selectedDimRows,
                behavior,
                out int unselectedCount);

            rows.Clear();
            foreach (DimTableRowItem item in merged)
                rows.Add(item);

            UpdateModeSummaryText.Text = $"Update Mode · {existingTableRows.Count} existing · {unselectedCount} unselected";

            if (unselectedCount > 0)
            {
                var ask = new RevoDialogWindow(
                    "Unselected Table Rows",
                    $"{unselectedCount} existing row(s) in the table were not selected.\n\nKeep & Skip them (preserve existing values) or Remove them from the table?",
                    RevoDialogType.Question,
                    "Keep & Skip",
                    "Remove Unselected")
                {
                    Owner = this
                };
                bool? keep = ask.ShowDialog();
                UnselectedBehaviorCombo.SelectedIndex = keep == true ? 0 : 1;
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
            targetTableId = ObjectId.Null;
            existingTableRows.Clear();
            SyncColumnsAndSummary();
        }

        private void InsertTableButton_Click(object sender, RoutedEventArgs e)
        {
            if (rows.Count == 0)
            {
                ShowDialogMessage("Dim Table", "Please select at least one dimension first.", RevoDialogType.Warning);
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
                TextStyle = TextStyleComboBox.SelectedItem as DwgTextStyleOption,
                UnitMode = GetUnitMode()
            };

            if (IsUpdateMode)
            {
                try
                {
                    UnselectedTableRowsBehavior behavior = GetUnselectedBehavior();
                    DimTableService.UpdateDimensionTable(document, targetTableId, rows, options, behavior);
                    ShowDialogMessage("Dim Table", "Dimension table updated successfully.", RevoDialogType.Success);
                    Close();
                }
                catch (System.Exception ex)
                {
                    ShowDialogMessage("Dim Table", "Unable to update dimension table.\n\n" + ex.Message, RevoDialogType.Error);
                }
                return;
            }

            Hide();
            try
            {
                if (!DimTableService.PromptInsertionPointWithJig(document, rows, options, out Point3d insertionPoint))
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

        private UnselectedTableRowsBehavior GetUnselectedBehavior()
        {
            var item = UnselectedBehaviorCombo?.SelectedItem as ComboBoxItem;
            string tag = Convert.ToString(item?.Tag);
            return string.Equals(tag, "RemoveUnselected", StringComparison.Ordinal)
                ? UnselectedTableRowsBehavior.RemoveUnselected
                : UnselectedTableRowsBehavior.KeepAndSkip;
        }

        private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
        {
            if (rows.Count == 0)
            {
                if (document == null) return;

                ObjectId selectedTable = ObjectId.Null;
                List<DimTableRowItem> existing = null;
                DimTableOptions detected = null;

                Hide();
                try
                {
                    selectedTable = DimTableService.PromptExistingTable(
                        document,
                        "\nSelect existing AutoCAD Table to export to CSV: ");

                    if (!selectedTable.IsNull)
                    {
                        existing = DimTableService.ReadExistingTableRows(document, selectedTable, out detected);
                        if (existing != null && existing.Count > 0)
                        {
                            initializing = true;
                            ApplyDetectedOptions(detected);
                            initializing = false;

                            rows.Clear();
                            foreach (DimTableRowItem item in existing)
                            {
                                item.SyncStatus = "Loaded from Table";
                                rows.Add(item);
                            }
                        }
                    }
                }
                finally
                {
                    Show();
                    Activate();
                    SyncColumnsAndSummary();
                }

                if (selectedTable.IsNull)
                    return;

                if (rows.Count == 0)
                {
                    ShowDialogMessage("Export CSV", "The selected AutoCAD Table has no dimension rows to export.", RevoDialogType.Warning);
                    return;
                }
            }

            TablePreviewGrid?.CommitEdit(DataGridEditingUnit.Cell, true);
            TablePreviewGrid?.CommitEdit(DataGridEditingUnit.Row, true);

            var exportWin = new RevitLookupCsvWindow(ActiveDrawingTextBlock.Text, new List<DimTableRowItem>(rows))
            {
                Owner = this
            };
            exportWin.ShowDialog();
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
