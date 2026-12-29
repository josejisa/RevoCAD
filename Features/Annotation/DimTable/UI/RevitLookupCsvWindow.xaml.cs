using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.Shared.UI;
using WpfVisibility = System.Windows.Visibility;

namespace RevoCAD.UI
{
    public partial class RevitLookupCsvWindow : Window
    {
        private readonly ObservableCollection<RevitLookupColumnItem> columns = new ObservableCollection<RevitLookupColumnItem>();
        private readonly string defaultFileName;
        private bool initializing = true;
        private RevitLookupCsvSchemaCheck lastSchemaCheck;

        public RevitLookupCsvWindow(string drawingName, IList<DimTableRowItem> tableRows)
        {
            InitializeComponent();
            ThemeService.Attach(this);
            BrandLogoService.Attach(this, LogoImage);

            string baseName = string.IsNullOrWhiteSpace(drawingName)
                ? "RevitLookupTable"
                : Path.GetFileNameWithoutExtension(drawingName);
            defaultFileName = baseName + "_Lookup.csv";

            LookupKeyTypeCombo.ItemsSource = RevitLookupColumnItem.AllDataTypes;
            LookupKeyTypeCombo.SelectedItem = "length";
            RefreshKeyUnitCombo("length");

            List<RevitLookupColumnItem> initial = RevitLookupCsvService.BuildInitialColumns(tableRows);
            foreach (RevitLookupColumnItem col in initial)
                columns.Add(col);

            LookupColumnsGrid.ItemsSource = columns;

            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            FilePathBox.Text = Path.Combine(docs, defaultFileName);

            if (File.Exists(FilePathBox.Text) && ExportModeCombo.Items.Count > 1)
                ExportModeCombo.SelectedIndex = 1;

            initializing = false;
            RefreshPreviewAndSchema();
        }

        private bool IsAppendMode =>
            string.Equals(Convert.ToString((ExportModeCombo?.SelectedItem as ComboBoxItem)?.Tag), "Append", StringComparison.Ordinal);

        private void RefreshKeyUnitCombo(string dataType)
        {
            IReadOnlyList<string> units = RevitLookupColumnItem.GetUnitsForType(dataType);
            LookupKeyUnitCombo.ItemsSource = units;
            if (units.Count > 0)
                LookupKeyUnitCombo.SelectedIndex = 0;
        }

        private void LookupKeyTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing) return;
            string type = Convert.ToString(LookupKeyTypeCombo.SelectedItem) ?? "length";
            RefreshKeyUnitCombo(type);
            RefreshPreviewAndSchema();
        }

        private void KeyConfig_Changed(object sender, EventArgs e)
        {
            if (initializing) return;

            bool includeKey = IncludeLookupKeyCheckBox?.IsChecked == true;
            if (LookupKeyNameBox != null) LookupKeyNameBox.IsEnabled = includeKey;
            if (LookupKeyTypeCombo != null) LookupKeyTypeCombo.IsEnabled = includeKey;
            if (LookupKeyUnitCombo != null) LookupKeyUnitCombo.IsEnabled = includeKey;
            if (LookupKeyValueBox != null) LookupKeyValueBox.IsEnabled = includeKey;

            RefreshPreviewAndSchema();
        }

        private void ExportModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing) return;
            RefreshPreviewAndSchema();
        }

        private void FilePathBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (initializing) return;
            RefreshPreviewAndSchema();
        }

        private void RowTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing) return;
            var combo = sender as ComboBox;
            var item = combo?.DataContext as RevitLookupColumnItem;
            if (item == null) return;

            IReadOnlyList<string> units = RevitLookupColumnItem.GetUnitsForType(item.DataType);
            if (units.Count > 0)
            {
                bool found = false;
                foreach (string u in units)
                {
                    if (string.Equals(u, item.Unit, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    item.Unit = units[0];
            }

            RefreshPreviewAndSchema();
        }

        private void RowUnitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (initializing) return;
            RefreshPreviewAndSchema();
        }

        private void LookupColumnsGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RefreshPreviewAndSchema));
        }

        private RevitLookupColumnItem GetActiveLookupKeyColumn()
        {
            if (IncludeLookupKeyCheckBox?.IsChecked != true)
                return null;

            return new RevitLookupColumnItem
            {
                Order = 0,
                IsLookupKey = true,
                ParameterName = string.IsNullOrWhiteSpace(LookupKeyNameBox?.Text) ? "DN" : LookupKeyNameBox.Text.Trim(),
                DataType = Convert.ToString(LookupKeyTypeCombo?.SelectedItem) ?? "length",
                Unit = Convert.ToString(LookupKeyUnitCombo?.SelectedItem) ?? string.Empty,
                Value = LookupKeyValueBox?.Text ?? string.Empty
            };
        }

        private List<RevitLookupColumnItem> BuildExportColumnsList()
        {
            var list = new List<RevitLookupColumnItem>();
            RevitLookupColumnItem keyCol = GetActiveLookupKeyColumn();
            if (keyCol != null)
                list.Add(keyCol);

            for (int i = 0; i < columns.Count; i++)
            {
                columns[i].Order = i + 1;
                list.Add(columns[i]);
            }

            return list;
        }

        private void RefreshPreviewAndSchema()
        {
            List<RevitLookupColumnItem> exportCols = BuildExportColumnsList();
            string rowLabel = RowLabelBox?.Text ?? string.Empty;

            if (CsvPreviewBox != null)
                CsvPreviewBox.Text = RevitLookupCsvService.BuildPreviewText(rowLabel, exportCols);

            if (ColumnCountText != null)
                ColumnCountText.Text = $"RevoCAD · {exportCols.Count} Revit parameter column(s)";

            UpdateSchemaBanner(exportCols, rowLabel);

            if (ExportButton != null)
            {
                if (!IsAppendMode)
                    ExportButton.Content = "Export CSV";
                else if (lastSchemaCheck?.IsValid == true && lastSchemaCheck.HasExistingRowMatch)
                    ExportButton.Content = "Update Row";
                else
                    ExportButton.Content = "Append Row";
            }
        }

        private void UpdateSchemaBanner(IList<RevitLookupColumnItem> exportCols, string rowLabel)
        {
            if (SchemaBanner == null || SchemaBannerText == null) return;

            string path = FilePathBox?.Text?.Trim();

            if (!IsAppendMode)
            {
                lastSchemaCheck = null;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    SchemaBanner.Visibility = WpfVisibility.Visible;
                    SchemaBannerText.Text = "Existing CSV file detected at this path. Exporting in 'Create New CSV' mode will overwrite it completely; switch to 'Update / Append Existing CSV' to update matching rows or append safely.";
                }
                else
                {
                    SchemaBanner.Visibility = WpfVisibility.Collapsed;
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                SchemaBanner.Visibility = WpfVisibility.Visible;
                SchemaBannerText.Text = "Select an existing Revit Lookup .csv file to check column alignment and update/append this row.";
                lastSchemaCheck = null;
                return;
            }

            lastSchemaCheck = RevitLookupCsvService.InspectExistingCsv(path, exportCols, rowLabel, GetActiveLookupKeyColumn());
            SchemaBanner.Visibility = WpfVisibility.Visible;

            if (!lastSchemaCheck.IsValid)
            {
                SchemaBannerText.Text = "Invalid CSV: " + lastSchemaCheck.ErrorMessage;
                return;
            }

            var parts = new List<string>();

            if (lastSchemaCheck.HasExistingRowMatch)
            {
                if (!lastSchemaCheck.HasValueChangesInMatchedRow)
                {
                    parts.Add($"Duplicate detected: {lastSchemaCheck.MatchedByDescription} already exists at CSV row {lastSchemaCheck.FirstMatchingRowNumber} with identical values. Exporting will update row {lastSchemaCheck.FirstMatchingRowNumber} in place (no duplicate row will be added).");
                }
                else
                {
                    var previewChanges = new List<string>();
                    int maxShow = Math.Min(4, lastSchemaCheck.ChangedColumnSummaries.Count);
                    for (int i = 0; i < maxShow; i++)
                        previewChanges.Add(lastSchemaCheck.ChangedColumnSummaries[i]);
                    string suffix = lastSchemaCheck.ChangedColumnSummaries.Count > maxShow
                        ? $" (+{lastSchemaCheck.ChangedColumnSummaries.Count - maxShow} more)"
                        : string.Empty;

                    parts.Add($"Existing row detected: {lastSchemaCheck.MatchedByDescription} at CSV row {lastSchemaCheck.FirstMatchingRowNumber} will be updated in place ({string.Join(", ", previewChanges)}{suffix}).");
                }

                if (lastSchemaCheck.MatchingCsvRowNumbers.Count > 1)
                    parts.Add($"Note: {lastSchemaCheck.MatchingCsvRowNumbers.Count} matching rows exist in CSV (rows {string.Join(", ", lastSchemaCheck.MatchingCsvRowNumbers)}); row {lastSchemaCheck.FirstMatchingRowNumber} will be updated.");
            }
            else if (lastSchemaCheck.RowLabelOnlyMatchRowNumber > 0)
            {
                string currentKey = LookupKeyValueBox?.Text?.Trim();
                parts.Add($"Row Name '{(rowLabel ?? string.Empty).Trim()}' already exists at CSV row {lastSchemaCheck.RowLabelOnlyMatchRowNumber} (key '{lastSchemaCheck.RowLabelOnlyExistingKeyValue}'), while current key is '{currentKey}'. Exporting will append a new row below.");
            }
            else if (lastSchemaCheck.ExactMatch)
            {
                parts.Add($"Exact column match ({lastSchemaCheck.ExistingRowCount} existing row(s)). No duplicate found — new row will be appended cleanly below.");
            }

            if (!lastSchemaCheck.ExactMatch)
            {
                if (lastSchemaCheck.NewColumnsAddedAtEnd.Count > 0)
                    parts.Add("New columns added at the end: " + string.Join(", ", lastSchemaCheck.NewColumnsAddedAtEnd) + ".");
                if (lastSchemaCheck.MissingExistingColumns.Count > 0)
                    parts.Add("Existing CSV columns not in this row (preserved on update / left blank on append): " + string.Join(", ", lastSchemaCheck.MissingExistingColumns) + ".");
            }

            SchemaBannerText.Text = string.Join(" ", parts);
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string initialDir = string.Empty;
            try
            {
                if (!string.IsNullOrWhiteSpace(FilePathBox.Text))
                    initialDir = Path.GetDirectoryName(FilePathBox.Text);
            }
            catch (Exception) { }

            if (IsAppendMode)
            {
                var ofd = new OpenFileDialog
                {
                    Title = "Select Existing Revit Lookup Table (.csv)",
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    InitialDirectory = Directory.Exists(initialDir) ? initialDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (ofd.ShowDialog(this) == true)
                    FilePathBox.Text = ofd.FileName;
            }
            else
            {
                var sfd = new SaveFileDialog
                {
                    Title = "Save Revit Lookup Table (.csv)",
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    FileName = defaultFileName,
                    InitialDirectory = Directory.Exists(initialDir) ? initialDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (sfd.ShowDialog(this) == true)
                    FilePathBox.Text = sfd.FileName;
            }
        }

        private void AddColumnButton_Click(object sender, RoutedEventArgs e)
        {
            columns.Add(new RevitLookupColumnItem
            {
                Order = columns.Count + 1,
                ParameterName = "PARAM" + (columns.Count + 1),
                DataType = "number",
                Unit = "integer",
                Value = "0"
            });
            RefreshPreviewAndSchema();
        }

        private void MoveColUpButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = LookupColumnsGrid.SelectedIndex;
            if (idx <= 0 || idx >= columns.Count) return;
            columns.Move(idx, idx - 1);
            LookupColumnsGrid.SelectedIndex = idx - 1;
            RefreshPreviewAndSchema();
        }

        private void MoveColDownButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = LookupColumnsGrid.SelectedIndex;
            if (idx < 0 || idx >= columns.Count - 1) return;
            columns.Move(idx, idx + 1);
            LookupColumnsGrid.SelectedIndex = idx + 1;
            RefreshPreviewAndSchema();
        }

        private void RemoveColButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = LookupColumnsGrid.SelectedIndex;
            if (idx < 0 || idx >= columns.Count) return;
            columns.RemoveAt(idx);
            if (columns.Count > 0)
                LookupColumnsGrid.SelectedIndex = Math.Min(idx, columns.Count - 1);
            RefreshPreviewAndSchema();
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            List<RevitLookupColumnItem> exportCols = BuildExportColumnsList();
            if (exportCols.Count == 0)
            {
                ShowDialog("Revit Lookup CSV", "Please include at least one parameter column before exporting.", RevoDialogType.Warning, "OK");
                return;
            }

            foreach (RevitLookupColumnItem col in exportCols)
            {
                if (string.IsNullOrWhiteSpace(col.ParameterName))
                {
                    ShowDialog("Revit Lookup CSV", "Every exported column must have a Parameter Name.", RevoDialogType.Warning, "OK");
                    return;
                }
            }

            string path = FilePathBox?.Text?.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                ShowDialog("Revit Lookup CSV", "Please specify a valid output .csv file path.", RevoDialogType.Warning, "OK");
                return;
            }

            try
            {
                string rowLabel = RowLabelBox?.Text ?? string.Empty;

                if (IsAppendMode)
                {
                    if (!File.Exists(path))
                    {
                        ShowDialog("Revit Lookup CSV", "Target CSV file does not exist. Select an existing file or switch to Create New CSV.", RevoDialogType.Warning, "OK");
                        return;
                    }

                    RevitLookupColumnItem lookupKeyCol = GetActiveLookupKeyColumn();
                    RevitLookupCsvSchemaCheck check = RevitLookupCsvService.InspectExistingCsv(path, exportCols, rowLabel, lookupKeyCol);
                    if (!check.IsValid)
                    {
                        ShowDialog("Revit Lookup CSV", check.ErrorMessage, RevoDialogType.Error, "OK");
                        return;
                    }

                    if (check.HasExistingRowMatch || !check.ExactMatch || check.RowLabelOnlyMatchRowNumber > 0)
                    {
                        var msgParts = new List<string>();
                        string dialogTitle;
                        string confirmLabel;
                        RevoDialogType dialogType;

                        if (check.HasExistingRowMatch)
                        {
                            confirmLabel = "Update Row";
                            if (!check.HasValueChangesInMatchedRow)
                            {
                                dialogTitle = "Row Already Exists (No Changes)";
                                dialogType = RevoDialogType.Warning;
                                msgParts.Add($"{check.MatchedByDescription} already exists at CSV row #{check.FirstMatchingRowNumber} with identical values.");
                            }
                            else
                            {
                                dialogTitle = "Update Existing CSV Row";
                                dialogType = RevoDialogType.Question;
                                msgParts.Add($"{check.MatchedByDescription} already exists at CSV row #{check.FirstMatchingRowNumber}.");

                                int maxChanges = Math.Min(8, check.ChangedColumnSummaries.Count);
                                var changeLines = new List<string>();
                                for (int i = 0; i < maxChanges; i++)
                                    changeLines.Add("• " + check.ChangedColumnSummaries[i]);
                                if (check.ChangedColumnSummaries.Count > maxChanges)
                                    changeLines.Add($"• ...and {check.ChangedColumnSummaries.Count - maxChanges} more change(s)");

                                msgParts.Add("Changes to apply:\n" + string.Join("\n", changeLines));
                            }

                            if (check.MatchingCsvRowNumbers.Count > 1)
                            {
                                msgParts.Add($"Note: {check.MatchingCsvRowNumbers.Count} matching rows were found in the CSV (rows {string.Join(", ", check.MatchingCsvRowNumbers)}). Only row #{check.FirstMatchingRowNumber} will be updated.");
                            }
                        }
                        else if (check.RowLabelOnlyMatchRowNumber > 0)
                        {
                            dialogTitle = "Row Name Already Exists";
                            dialogType = RevoDialogType.Warning;
                            confirmLabel = "Append Row";
                            msgParts.Add($"Row Name '{rowLabel.Trim()}' already exists at CSV row #{check.RowLabelOnlyMatchRowNumber} with key '{check.RowLabelOnlyExistingKeyValue}', while your current key is '{lookupKeyCol?.Value?.Trim()}'.");
                        }
                        else
                        {
                            dialogTitle = "Column Mismatch Warning";
                            dialogType = RevoDialogType.Warning;
                            confirmLabel = "Append Row";
                            msgParts.Add("The existing CSV columns do not match all parameters in this row.");
                        }

                        if (!check.ExactMatch)
                        {
                            var schemaLines = new List<string>();
                            if (check.NewColumnsAddedAtEnd.Count > 0)
                                schemaLines.Add("• New columns will be added at the end: " + string.Join(", ", check.NewColumnsAddedAtEnd));
                            if (check.MissingExistingColumns.Count > 0)
                                schemaLines.Add("• Existing columns missing here will be " + (check.HasExistingRowMatch ? "preserved" : "left blank") + ": " + string.Join(", ", check.MissingExistingColumns));
                            msgParts.Add(string.Join("\n", schemaLines));
                        }

                        msgParts.Add(check.HasExistingRowMatch
                            ? $"Update CSV row #{check.FirstMatchingRowNumber} in place? (No duplicate row will be added.)"
                            : "Append as a new row below existing rows?");

                        var confirmDlg = new RevoDialogWindow(
                            dialogTitle,
                            string.Join("\n\n", msgParts),
                            dialogType,
                            confirmLabel,
                            "Cancel")
                        {
                            Owner = this
                        };

                        if (confirmDlg.ShowDialog() != true)
                            return;
                    }

                    RevitLookupCsvService.UpsertRowToExistingCsv(path, rowLabel, exportCols, lookupKeyCol, out int updatedRowNumber);
                    string doneMsg = updatedRowNumber > 0
                        ? $"Existing CSV row #{updatedRowNumber} updated in place (no duplicate created):\n{path}"
                        : $"New row appended successfully to:\n{path}";
                    ShowDialog("Revit Lookup CSV", doneMsg, RevoDialogType.Success, "OK");
                }
                else
                {
                    if (File.Exists(path))
                    {
                        var overwrite = new RevoDialogWindow(
                            "Overwrite Existing File",
                            "The file already exists:\n" + path + "\n\nOverwrite it with a new single-row Revit Lookup CSV?\n(Tip: Choose Cancel and switch Export Mode to 'Update / Append Existing CSV' to preserve existing rows.)",
                            RevoDialogType.Question,
                            "Overwrite",
                            "Cancel")
                        {
                            Owner = this
                        };
                        if (overwrite.ShowDialog() != true)
                            return;
                    }

                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    RevitLookupCsvService.WriteNewCsv(path, rowLabel, exportCols);
                    ShowDialog("Revit Lookup CSV", "Revit Lookup Table exported successfully:\n" + path, RevoDialogType.Success, "OK");
                }

                Close();
            }
            catch (Exception ex)
            {
                ShowDialog("Revit Lookup CSV", "Unable to write CSV file.\n\n" + ex.Message, RevoDialogType.Error, "OK");
            }
        }

        private void ShowDialog(string title, string message, RevoDialogType type, string primaryText)
        {
            var dlg = new RevoDialogWindow(title, message, type, primaryText)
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

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
