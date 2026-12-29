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

        private List<RevitLookupColumnItem> BuildExportColumnsList()
        {
            var list = new List<RevitLookupColumnItem>();
            if (IncludeLookupKeyCheckBox?.IsChecked == true)
            {
                list.Add(new RevitLookupColumnItem
                {
                    Order = 0,
                    IsLookupKey = true,
                    ParameterName = string.IsNullOrWhiteSpace(LookupKeyNameBox?.Text) ? "DN" : LookupKeyNameBox.Text.Trim(),
                    DataType = Convert.ToString(LookupKeyTypeCombo?.SelectedItem) ?? "length",
                    Unit = Convert.ToString(LookupKeyUnitCombo?.SelectedItem) ?? string.Empty,
                    Value = LookupKeyValueBox?.Text ?? string.Empty
                });
            }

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

            if (ExportButton != null)
                ExportButton.Content = IsAppendMode ? "Append Row" : "Export CSV";

            UpdateSchemaBanner(exportCols);
        }

        private void UpdateSchemaBanner(IList<RevitLookupColumnItem> exportCols)
        {
            if (SchemaBanner == null || SchemaBannerText == null) return;

            if (!IsAppendMode)
            {
                SchemaBanner.Visibility = WpfVisibility.Collapsed;
                lastSchemaCheck = null;
                return;
            }

            string path = FilePathBox?.Text?.Trim();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                SchemaBanner.Visibility = WpfVisibility.Visible;
                SchemaBannerText.Text = "Select an existing Revit Lookup .csv file to check column alignment and append this row.";
                lastSchemaCheck = null;
                return;
            }

            lastSchemaCheck = RevitLookupCsvService.InspectExistingCsv(path, exportCols);
            SchemaBanner.Visibility = WpfVisibility.Visible;

            if (!lastSchemaCheck.IsValid)
            {
                SchemaBannerText.Text = "Invalid CSV: " + lastSchemaCheck.ErrorMessage;
                return;
            }

            if (lastSchemaCheck.ExactMatch)
            {
                SchemaBannerText.Text = $"Exact column match with existing CSV ({lastSchemaCheck.ExistingRowCount} existing row(s)). New row will be placed cleanly below existing rows.";
            }
            else
            {
                var parts = new List<string>
                {
                    $"Schema difference detected ({lastSchemaCheck.ExistingRowCount} existing row(s)):"
                };
                if (lastSchemaCheck.NewColumnsAddedAtEnd.Count > 0)
                    parts.Add("New columns added at the end: " + string.Join(", ", lastSchemaCheck.NewColumnsAddedAtEnd) + ".");
                if (lastSchemaCheck.MissingExistingColumns.Count > 0)
                    parts.Add("Existing columns not in this row (left blank): " + string.Join(", ", lastSchemaCheck.MissingExistingColumns) + ".");
                SchemaBannerText.Text = string.Join(" ", parts);
            }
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

                    RevitLookupCsvSchemaCheck check = RevitLookupCsvService.InspectExistingCsv(path, exportCols);
                    if (!check.IsValid)
                    {
                        ShowDialog("Revit Lookup CSV", check.ErrorMessage, RevoDialogType.Error, "OK");
                        return;
                    }

                    if (!check.ExactMatch)
                    {
                        var warn = new RevoDialogWindow(
                            "Column Mismatch Warning",
                            "The existing CSV columns do not match all parameters in this row.\n\n" +
                            (check.NewColumnsAddedAtEnd.Count > 0
                                ? "• New columns will be placed at the end: " + string.Join(", ", check.NewColumnsAddedAtEnd) + "\n"
                                : string.Empty) +
                            (check.MissingExistingColumns.Count > 0
                                ? "• Missing columns in this row will stay blank: " + string.Join(", ", check.MissingExistingColumns) + "\n"
                                : string.Empty) +
                            "\nAppend row anyway?",
                            RevoDialogType.Warning,
                            "Append Row",
                            "Cancel")
                        {
                            Owner = this
                        };

                        if (warn.ShowDialog() != true)
                            return;
                    }

                    RevitLookupCsvService.AppendRowToExistingCsv(path, rowLabel, exportCols);
                    ShowDialog("Revit Lookup CSV", "Row appended successfully to:\n" + path, RevoDialogType.Success, "OK");
                }
                else
                {
                    if (File.Exists(path))
                    {
                        var overwrite = new RevoDialogWindow(
                            "Overwrite Existing File",
                            "The file already exists:\n" + path + "\n\nOverwrite it with a new Revit Lookup CSV?",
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
