using System;
using System.Collections.Generic;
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
            IList<RevitLookupColumnItem> activeColumns)
        {
            var check = new RevitLookupCsvSchemaCheck();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return check;

            check.FileExists = true;

            try
            {
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                var nonEmptyLines = new List<string>();
                foreach (string line in lines)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        nonEmptyLines.Add(line);
                }

                if (nonEmptyLines.Count == 0)
                {
                    check.IsValid = false;
                    check.ErrorMessage = "The selected CSV file is empty.";
                    return check;
                }

                List<string> headers = ParseCsvLine(nonEmptyLines[0]);
                if (headers.Count < 2)
                {
                    check.IsValid = false;
                    check.ErrorMessage = "CSV header must contain the blank first column plus at least one parameter column.";
                    return check;
                }

                check.IsValid = true;
                check.ExistingRowCount = nonEmptyLines.Count - 1;
                check.ExistingHeaders = headers;

                // Compare parameter headers starting at column index 1 (column 0 is Revit's blank row label column)
                var existingSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < headers.Count; i++)
                {
                    string h = headers[i].Trim();
                    if (!string.IsNullOrEmpty(h))
                        existingSet.Add(h);
                }

                var activeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (RevitLookupColumnItem col in activeColumns)
                {
                    string h = col.CsvHeader;
                    activeSet.Add(h);
                    if (!existingSet.Contains(h))
                        check.NewColumnsAddedAtEnd.Add(h);
                }

                for (int i = 1; i < headers.Count; i++)
                {
                    string h = headers[i].Trim();
                    if (!string.IsNullOrEmpty(h) && !activeSet.Contains(h))
                        check.MissingExistingColumns.Add(h);
                }

                check.ExactMatch = check.NewColumnsAddedAtEnd.Count == 0 && check.MissingExistingColumns.Count == 0;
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

            var valueByHeader = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RevitLookupColumnItem col in columns)
            {
                string h = col.CsvHeader;
                if (!valueByHeader.ContainsKey(h))
                    valueByHeader[h] = col.Value ?? string.Empty;
            }

            var existingHeaderSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < headers.Count; i++)
                existingHeaderSet.Add(headers[i].Trim());

            // Any new columns not already present in the CSV are appended at the end
            // so existing column indices and values stay intact.
            foreach (RevitLookupColumnItem col in columns)
            {
                string h = col.CsvHeader;
                if (!existingHeaderSet.Contains(h))
                {
                    headers.Add(h);
                    existingHeaderSet.Add(h);
                }
            }

            int totalCols = headers.Count;
            var outputLines = new List<string> { BuildCsvLine(headers) };

            for (int r = 1; r < existingRows.Count; r++)
            {
                List<string> row = existingRows[r];
                while (row.Count < totalCols)
                    row.Add(string.Empty);
                outputLines.Add(BuildCsvLine(row));
            }

            var newRow = new List<string>(totalCols) { rowLabel ?? string.Empty };
            for (int c = 1; c < totalCols; c++)
            {
                string header = headers[c].Trim();
                newRow.Add(valueByHeader.TryGetValue(header, out string val) ? val : string.Empty);
            }
            outputLines.Add(BuildCsvLine(newRow));

            File.WriteAllLines(filePath, outputLines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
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
