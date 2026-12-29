using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RevoCAD.Models;

namespace RevoCAD.Services
{
    public static class RevitLookupCsvService
    {
        public static List<RevitLookupColumnItem> BuildInitialColumns(IList<DimTableRowItem> tableRows)
        {
            var columns = new List<RevitLookupColumnItem>();
            if (tableRows == null) return columns;

            int order = 1;
            foreach (DimTableRowItem row in tableRows)
            {
                string paramName = string.IsNullOrWhiteSpace(row.Variable)
                    ? "DIM" + order
                    : row.Variable.Trim();

                string type = row.IsAngular || string.Equals(row.Type, "Angular", StringComparison.OrdinalIgnoreCase)
                    ? "angle"
                    : "length";

                string unit = MapCadUnitToRevitUnit(row.Unit, type);

                columns.Add(new RevitLookupColumnItem
                {
                    Order = order++,
                    ParameterName = paramName,
                    DataType = type,
                    Unit = unit,
                    Value = row.Value ?? string.Empty,
                    IsLookupKey = false
                });
            }

            return columns;
        }

        public static string MapCadUnitToRevitUnit(string cadUnit, string revitType)
        {
            if (string.Equals(revitType, "angle", StringComparison.OrdinalIgnoreCase))
                return "degrees";

            if (string.Equals(revitType, "number", StringComparison.OrdinalIgnoreCase))
                return "general";

            if (string.Equals(revitType, "other", StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            switch ((cadUnit ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "mm":
                case "millimeter":
                case "millimeters":
                    return "millimeters";
                case "cm":
                case "centimeter":
                case "centimeters":
                    return "centimeters";
                case "m":
                case "meter":
                case "meters":
                    return "meters";
                case "ft":
                case "foot":
                case "feet":
                    return "feet";
                case "deg":
                case "degree":
                case "degrees":
                    return "degrees";
                case "in":
                case "inch":
                case "inches":
                default:
                    return "inches";
            }
        }

        public static RevitLookupCsvSchemaCheck InspectExistingCsv(
            string filePath,
            IList<RevitLookupColumnItem> activeColumns,
            string rowLabel = null,
            RevitLookupColumnItem lookupKeyColumn = null)
        {
            var check = new RevitLookupCsvSchemaCheck();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return check;

            check.FileExists = true;

            try
            {
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                var existingRows = new List<List<string>>();
                foreach (string line in lines)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        existingRows.Add(ParseCsvLine(line));
                }

                if (existingRows.Count == 0)
                {
                    check.IsValid = false;
                    check.ErrorMessage = "The selected CSV file is empty.";
                    return check;
                }

                List<string> headers = existingRows[0];
                if (headers.Count < 2)
                {
                    check.IsValid = false;
                    check.ErrorMessage = "CSV header must contain the blank first column plus at least one parameter column.";
                    return check;
                }

                check.IsValid = true;
                check.ExistingRowCount = existingRows.Count - 1;
                check.ExistingHeaders = headers;

                // Compare parameter headers starting at column index 1 (column 0 is Revit's blank row label column)
                var headerIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < headers.Count; i++)
                {
                    string h = headers[i].Trim();
                    if (!string.IsNullOrEmpty(h) && !headerIndexByName.ContainsKey(h))
                        headerIndexByName[h] = i;
                }

                var activeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (activeColumns != null)
                {
                    foreach (RevitLookupColumnItem col in activeColumns)
                    {
                        string h = col.CsvHeader;
                        activeSet.Add(h);
                        if (!headerIndexByName.ContainsKey(h))
                            check.NewColumnsAddedAtEnd.Add(h);
                    }
                }

                foreach (string existingHeader in headerIndexByName.Keys)
                {
                    if (!activeSet.Contains(existingHeader))
                        check.MissingExistingColumns.Add(existingHeader);
                }

                check.ExactMatch = check.NewColumnsAddedAtEnd.Count == 0 && check.MissingExistingColumns.Count == 0;

                // Detect whether column 1 in the CSV is a separate primary lookup key column (e.g. DN##length##inches)
                var nonKeyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (activeColumns != null)
                {
                    foreach (RevitLookupColumnItem col in activeColumns)
                    {
                        if (!col.IsLookupKey && !string.IsNullOrWhiteSpace(col.ParameterName))
                            nonKeyNames.Add(col.ParameterName.Trim());
                    }
                }

                string col1Header = headers[1].Trim();
                ParseCsvParameterHeader(col1Header, out string col1Name, out string col1Type, out string col1Unit);
                if (!string.IsNullOrWhiteSpace(col1Name) && !nonKeyNames.Contains(col1Name))
                {
                    check.CsvHasSeparateLookupKey = true;
                    check.DetectedLookupKeyHeader = col1Header;
                    check.DetectedLookupKeyName = col1Name;
                    check.DetectedLookupKeyType = col1Type;
                    check.DetectedLookupKeyUnit = col1Unit;
                }
                else
                {
                    check.CsvHasSeparateLookupKey = false;
                    check.DetectedLookupKeyHeader = string.Empty;
                }

                int summaryKeyColIdx = -1;
                string summaryKeyColName = string.Empty;
                if (check.CsvHasSeparateLookupKey)
                {
                    summaryKeyColIdx = 1;
                    summaryKeyColName = check.DetectedLookupKeyName;
                }
                else if (lookupKeyColumn != null && headerIndexByName.TryGetValue(lookupKeyColumn.CsvHeader, out int foundKeyCol))
                {
                    summaryKeyColIdx = foundKeyCol;
                    summaryKeyColName = lookupKeyColumn.ParameterName;
                }

                for (int r = 1; r < existingRows.Count; r++)
                {
                    List<string> row = existingRows[r];
                    string lbl = row.Count > 0 ? (row[0] ?? string.Empty).Trim() : string.Empty;
                    string kval = summaryKeyColIdx > 0 && summaryKeyColIdx < row.Count
                        ? (row[summaryKeyColIdx] ?? string.Empty).Trim()
                        : string.Empty;

                    string display;
                    if (!string.IsNullOrEmpty(lbl) && !string.IsNullOrEmpty(kval))
                        display = $"{lbl}  ({summaryKeyColName} = {kval})  [Row {r + 1}]";
                    else if (!string.IsNullOrEmpty(lbl))
                        display = $"{lbl}  [Row {r + 1}]";
                    else if (!string.IsNullOrEmpty(kval))
                        display = $"(Blank)  ({summaryKeyColName} = {kval})  [Row {r + 1}]";
                    else
                        display = $"(Empty Row)  [Row {r + 1}]";

                    check.ExistingRowSummaries.Add(new RevitLookupExistingRowSummary
                    {
                        CsvRowNumber = r + 1,
                        RowLabel = lbl,
                        LookupKeyValue = kval,
                        DisplayText = display
                    });
                }

                // Detect existing rows matching Principal Row Name and/or Lookup Key to avoid creating duplicate rows
                List<int> matchIndices = FindMatchingRowIndices(
                    existingRows,
                    headerIndexByName,
                    rowLabel,
                    lookupKeyColumn,
                    out string matchedBy,
                    out bool matchedPrincipalDiffKey,
                    out int labelOnlyIdx,
                    out string labelOnlyKeyVal);

                check.MatchedByDescription = matchedBy;
                check.MatchedByPrincipalWithDifferentKey = matchedPrincipalDiffKey;
                check.RowLabelOnlyMatchRowNumber = labelOnlyIdx > 0 ? labelOnlyIdx + 1 : -1;
                check.RowLabelOnlyExistingKeyValue = labelOnlyKeyVal;

                foreach (int idx in matchIndices)
                    check.MatchingCsvRowNumbers.Add(idx + 1);

                if (matchIndices.Count > 0 && activeColumns != null)
                {
                    List<string> existingRow = existingRows[matchIndices[0]];
                    bool anyDiff = false;

                    string trimmedNewLabel = (rowLabel ?? string.Empty).Trim();
                    string oldLabel = existingRow.Count > 0 ? (existingRow[0] ?? string.Empty).Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(trimmedNewLabel) &&
                        !string.Equals(oldLabel, trimmedNewLabel, StringComparison.OrdinalIgnoreCase))
                    {
                        anyDiff = true;
                        check.ChangedColumnSummaries.Add($"Row Name: '{oldLabel}' -> '{trimmedNewLabel}'");
                    }

                    foreach (RevitLookupColumnItem col in activeColumns)
                    {
                        string newVal = (col.Value ?? string.Empty).Trim();
                        if (headerIndexByName.TryGetValue(col.CsvHeader, out int colIdx))
                        {
                            string oldVal = colIdx < existingRow.Count ? (existingRow[colIdx] ?? string.Empty).Trim() : string.Empty;
                            if (!ValuesEquivalent(oldVal, newVal))
                            {
                                anyDiff = true;
                                check.ChangedColumnSummaries.Add($"{col.ParameterName}: '{oldVal}' -> '{newVal}'");
                            }
                        }
                        else if (!string.IsNullOrEmpty(newVal))
                        {
                            anyDiff = true;
                            check.ChangedColumnSummaries.Add($"{col.ParameterName} (new column): '{newVal}'");
                        }
                    }

                    check.HasValueChangesInMatchedRow = anyDiff;
                }
            }
            catch (Exception ex)
            {
                check.IsValid = false;
                check.ErrorMessage = ex.Message;
            }

            return check;
        }

        public static void WriteNewCsv(
            string filePath,
            string rowLabel,
            IList<RevitLookupColumnItem> columns)
        {
            var headerCells = new List<string> { string.Empty };
            var valueCells = new List<string> { rowLabel ?? string.Empty };

            foreach (RevitLookupColumnItem col in columns)
            {
                headerCells.Add(col.CsvHeader);
                valueCells.Add(col.Value ?? string.Empty);
            }

            var lines = new List<string>
            {
                BuildCsvLine(headerCells),
                BuildCsvLine(valueCells)
            };

            // UTF-8 with BOM is required by Revit 2021.1+ for proper encoding detection.
            File.WriteAllLines(filePath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public static void AppendRowToExistingCsv(
            string filePath,
            string rowLabel,
            IList<RevitLookupColumnItem> columns)
        {
            UpsertRowToExistingCsv(filePath, rowLabel, columns, null, out _);
        }

        public static void UpsertRowToExistingCsv(
            string filePath,
            string rowLabel,
            IList<RevitLookupColumnItem> columns,
            RevitLookupColumnItem lookupKeyColumn,
            out int updatedCsvRowNumber)
        {
            updatedCsvRowNumber = -1;

            string[] rawLines = File.ReadAllLines(filePath, Encoding.UTF8);
            var existingRows = new List<List<string>>();
            foreach (string line in rawLines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    existingRows.Add(ParseCsvLine(line));
            }

            if (existingRows.Count == 0)
            {
                WriteNewCsv(filePath, rowLabel, columns);
                return;
            }

            List<string> headers = existingRows[0];
            if (headers.Count == 0)
                headers.Add(string.Empty);
            else
                headers[0] = string.Empty;

            var headerIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < headers.Count; i++)
            {
                string h = headers[i].Trim();
                if (!string.IsNullOrEmpty(h) && !headerIndexByName.ContainsKey(h))
                    headerIndexByName[h] = i;
            }

            List<int> matches = FindMatchingRowIndices(
                existingRows,
                headerIndexByName,
                rowLabel,
                lookupKeyColumn,
                out _,
                out _,
                out _,
                out _);

            var valueByHeader = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RevitLookupColumnItem col in columns)
            {
                string h = col.CsvHeader;
                if (!valueByHeader.ContainsKey(h))
                    valueByHeader[h] = col.Value ?? string.Empty;
            }

            // Any new columns not already present in the CSV are appended at the end
            // so existing column indices and values stay intact.
            foreach (RevitLookupColumnItem col in columns)
            {
                string h = col.CsvHeader;
                if (!headerIndexByName.ContainsKey(h))
                {
                    headerIndexByName[h] = headers.Count;
                    headers.Add(h);
                }
            }

            int totalCols = headers.Count;
            int matchRowIndex = matches.Count > 0 ? matches[0] : -1;

            var outputLines = new List<string> { BuildCsvLine(headers) };

            for (int r = 1; r < existingRows.Count; r++)
            {
                List<string> row = existingRows[r];
                while (row.Count < totalCols)
                    row.Add(string.Empty);

                if (r == matchRowIndex)
                {
                    if (!string.IsNullOrWhiteSpace(rowLabel))
                        row[0] = rowLabel.Trim();

                    for (int c = 1; c < totalCols; c++)
                    {
                        string header = headers[c].Trim();
                        if (valueByHeader.TryGetValue(header, out string newVal))
                            row[c] = newVal;
                    }

                    updatedCsvRowNumber = r + 1;
                }

                outputLines.Add(BuildCsvLine(row));
            }

            if (matchRowIndex < 0)
            {
                var newRow = new List<string>(totalCols) { rowLabel ?? string.Empty };
                for (int c = 1; c < totalCols; c++)
                {
                    string header = headers[c].Trim();
                    newRow.Add(valueByHeader.TryGetValue(header, out string val) ? val : string.Empty);
                }
                outputLines.Add(BuildCsvLine(newRow));
            }

            File.WriteAllLines(filePath, outputLines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        private static void ParseCsvParameterHeader(string header, out string name, out string dataType, out string unit)
        {
            name = string.Empty;
            dataType = "other";
            unit = string.Empty;

            if (string.IsNullOrWhiteSpace(header)) return;
            string[] parts = header.Split(new[] { "##" }, StringSplitOptions.None);
            name = parts.Length > 0 ? parts[0].Trim() : string.Empty;
            if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]))
                dataType = parts[1].Trim().ToLowerInvariant();
            if (parts.Length > 2)
                unit = parts[2].Trim().ToLowerInvariant();
        }

        private static List<int> FindMatchingRowIndices(
            List<List<string>> existingRows,
            Dictionary<string, int> headerIndexByName,
            string rowLabel,
            RevitLookupColumnItem lookupKeyColumn,
            out string matchedByDescription,
            out bool matchedByPrincipalWithDifferentKey,
            out int labelOnlyMatchIdx,
            out string labelOnlyExistingKeyValue)
        {
            var exactMatches = new List<int>();
            var labelMatches = new List<int>();
            var keyMatches = new List<int>();

            matchedByDescription = string.Empty;
            matchedByPrincipalWithDifferentKey = false;
            labelOnlyMatchIdx = -1;
            labelOnlyExistingKeyValue = string.Empty;

            string targetLabel = (rowLabel ?? string.Empty).Trim();
            bool hasLabel = !string.IsNullOrEmpty(targetLabel);

            int lookupColIdx = -1;
            string targetKeyVal = string.Empty;
            if (lookupKeyColumn != null &&
                !string.IsNullOrWhiteSpace(lookupKeyColumn.Value) &&
                headerIndexByName.TryGetValue(lookupKeyColumn.CsvHeader, out int foundColIdx))
            {
                lookupColIdx = foundColIdx;
                targetKeyVal = lookupKeyColumn.Value.Trim();
            }
            bool hasKey = lookupColIdx > 0 && !string.IsNullOrEmpty(targetKeyVal);

            if (!hasLabel && !hasKey)
                return exactMatches;

            for (int r = 1; r < existingRows.Count; r++)
            {
                List<string> row = existingRows[r];
                string existingLabel = row.Count > 0 ? (row[0] ?? string.Empty).Trim() : string.Empty;
                bool labelMatch = hasLabel && string.Equals(existingLabel, targetLabel, StringComparison.OrdinalIgnoreCase);
                bool keyMatch = hasKey && row.Count > lookupColIdx && ValuesEquivalent(row[lookupColIdx], targetKeyVal);

                if (labelMatch)
                    labelMatches.Add(r);
                if (keyMatch)
                    keyMatches.Add(r);
                if (labelMatch && keyMatch)
                    exactMatches.Add(r);
            }

            if (hasLabel && hasKey)
            {
                if (exactMatches.Count > 0)
                {
                    matchedByDescription = $"Row Name '{targetLabel}' & {lookupKeyColumn.ParameterName} = '{targetKeyVal}'";
                    return exactMatches;
                }

                // Principal value (Row Name) takes priority when unique in the CSV so changing Key Value updates instead of duplicating
                if (labelMatches.Count == 1)
                {
                    int idx = labelMatches[0];
                    matchedByPrincipalWithDifferentKey = true;
                    matchedByDescription = $"Principal Row Name '{targetLabel}'";
                    labelOnlyMatchIdx = idx;
                    labelOnlyExistingKeyValue = existingRows[idx].Count > lookupColIdx
                        ? (existingRows[idx][lookupColIdx] ?? string.Empty).Trim()
                        : string.Empty;
                    return labelMatches;
                }

                if (labelMatches.Count > 1)
                {
                    int idx = labelMatches[0];
                    labelOnlyMatchIdx = idx;
                    labelOnlyExistingKeyValue = existingRows[idx].Count > lookupColIdx
                        ? (existingRows[idx][lookupColIdx] ?? string.Empty).Trim()
                        : string.Empty;
                }

                matchedByDescription = $"Row Name '{targetLabel}' & {lookupKeyColumn.ParameterName} = '{targetKeyVal}'";
                return exactMatches;
            }

            if (hasLabel)
            {
                matchedByDescription = $"Row Name '{targetLabel}'";
                return labelMatches;
            }

            matchedByDescription = $"{lookupKeyColumn.ParameterName} = '{targetKeyVal}'";
            return keyMatches;
        }

        private static bool ValuesEquivalent(string a, string b)
        {
            string sa = (a ?? string.Empty).Trim();
            string sb = (b ?? string.Empty).Trim();
            if (string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase))
                return true;

            if (double.TryParse(sa, NumberStyles.Float, CultureInfo.InvariantCulture, out double da) &&
                double.TryParse(sb, NumberStyles.Float, CultureInfo.InvariantCulture, out double db))
            {
                return Math.Abs(da - db) <= 1e-6;
            }

            return false;
        }

        public static string BuildPreviewText(string rowLabel, IList<RevitLookupColumnItem> columns)
        {
            var headerCells = new List<string> { string.Empty };
            var valueCells = new List<string> { rowLabel ?? string.Empty };
            foreach (RevitLookupColumnItem col in columns)
            {
                headerCells.Add(col.CsvHeader);
                valueCells.Add(col.Value ?? string.Empty);
            }
            return BuildCsvLine(headerCells) + Environment.NewLine + BuildCsvLine(valueCells);
        }

        private static string BuildCsvLine(IList<string> cells)
        {
            var escaped = new string[cells.Count];
            for (int i = 0; i < cells.Count; i++)
                escaped[i] = EscapeCsvCell(cells[i]);
            return string.Join(",", escaped);
        }

        private static string EscapeCsvCell(string value)
        {
            string s = value ?? string.Empty;
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static List<string> ParseCsvLine(string line)
        {
            var cells = new List<string>();
            if (line == null) return cells;

            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    if (ch == '"')
                    {
                        inQuotes = true;
                    }
                    else if (ch == ',')
                    {
                        cells.Add(sb.ToString());
                        sb.Clear();
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }
            }

            cells.Add(sb.ToString());
            return cells;
        }
    }
}
