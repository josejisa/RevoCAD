using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using RevoCAD.Models;

namespace RevoCAD.Services
{
    public static class DimTableService
    {
        private static readonly string[] PreferredFonts =
        {
            "Arial",
            "Calibri",
            "Segoe UI",
            "Tahoma",
            "Verdana",
            "Times New Roman",
            "ISOCPEUR",
            "Century Gothic",
            "Consolas"
        };

        public static List<string> GetAvailableFonts()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();

            foreach (FontFamily ff in Fonts.SystemFontFamilies)
            {
                if (!string.IsNullOrWhiteSpace(ff.Source))
                    set.Add(ff.Source);
            }

            foreach (string preferred in PreferredFonts)
            {
                if (set.Contains(preferred))
                {
                    result.Add(preferred);
                    set.Remove(preferred);
                }
            }

            var remaining = new List<string>(set);
            remaining.Sort(StringComparer.OrdinalIgnoreCase);
            result.AddRange(remaining);

            if (result.Count == 0)
                result.Add("Arial");

            return result;
        }

        public static double GetDefaultTextHeight(Document doc)
        {
            if (doc == null) return 0.18;
            try
            {
                double dimtxt = doc.Database.Dimtxt;
                if (dimtxt > 0.0) return Math.Round(dimtxt, 4);
            }
            catch (System.Exception) { }
            return 0.18;
        }

        public static string GetDrawingUnitLabel(Database db)
        {
            if (db == null) return "Units";
            switch (db.Insunits)
            {
                case UnitsValue.Inches: return "Inches";
                case UnitsValue.Feet: return "Feet";
                case UnitsValue.Millimeters: return "mm";
                case UnitsValue.Centimeters: return "cm";
                case UnitsValue.Meters: return "m";
                default: return "Units";
            }
        }

        public static List<DimTableRowItem> LoadTableRows(Document doc, IEnumerable<ObjectId> ids, string unitMode)
        {
            var rows = new List<DimTableRowItem>();
            if (doc == null || ids == null) return rows;

            string drawingUnit = GetDrawingUnitLabel(doc.Database);

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                int order = 1;
                foreach (ObjectId id in ids)
                {
                    if (id.IsNull || id.IsErased) continue;
                    var dim = tr.GetObject(id, OpenMode.ForRead, false) as Dimension;
                    if (dim == null) continue;

                    bool isAngular = dim is LineAngularDimension2 || dim is Point3AngularDimension;
                    int decimals = ResolveDecimals(dim, doc.Database);
                    double rawVal = isAngular ? dim.Measurement * (180.0 / Math.PI) : dim.Measurement;
                    string formattedValue = rawVal.ToString("F" + decimals, CultureInfo.InvariantCulture);
                    string autoUnit = isAngular ? "Degrees" : drawingUnit;
                    string resolvedUnit = ResolveUnit(unitMode, autoUnit, isAngular);

                    rows.Add(new DimTableRowItem
                    {
                        Order = order++,
                        DimensionId = id,
                        RawMeasurement = rawVal,
                        Decimals = decimals,
                        IsAngular = isAngular,
                        AutoUnit = autoUnit,
                        Variable = ExtractVariable(dim.DimensionText),
                        Value = formattedValue,
                        Unit = resolvedUnit,
                        Type = GetFriendlyDimensionType(dim)
                    });
                }
                tr.Commit();
            }

            return rows;
        }

        public static string ResolveUnit(string unitMode, string autoUnit, bool isAngular)
        {
            if (isAngular) return "Degrees";
            if (string.IsNullOrWhiteSpace(unitMode) || string.Equals(unitMode, "Auto", StringComparison.OrdinalIgnoreCase))
                return autoUnit;
            return unitMode;
        }

        public static string ExtractVariable(string dimensionText)
        {
            if (string.IsNullOrWhiteSpace(dimensionText))
                return string.Empty;

            int idx = dimensionText.IndexOf("<>", StringComparison.Ordinal);
            if (idx <= 0)
                return string.Empty;

            string prefix = dimensionText.Substring(0, idx).Trim();
            prefix = prefix.TrimEnd('=', ':', '-', '.', ' ');
            return prefix;
        }

        public static bool PromptInsertionPoint(Document doc, out Point3d point)
        {
            point = Point3d.Origin;
            if (doc == null) return false;

            var opts = new PromptPointOptions("\nSpecify table insertion point: ")
            {
                AllowNone = false
            };

            PromptPointResult ppr = doc.Editor.GetPoint(opts);
            if (ppr.Status != PromptStatus.OK)
                return false;

            point = ppr.Value;
            return true;
        }

        public static ObjectId CreateDimensionTable(
            Document doc,
            Point3d insertionPoint,
            IList<DimTableRowItem> rows,
            DimTableOptions options)
        {
            if (doc == null || rows == null || rows.Count == 0 || options == null)
                return ObjectId.Null;

            Database db = doc.Database;
            double th = options.TextHeight > 0.001 ? options.TextHeight : 0.18;
            string font = string.IsNullOrWhiteSpace(options.FontFamilyName) ? "Arial" : options.FontFamilyName;

            var headers = new List<string>
            {
                string.IsNullOrWhiteSpace(options.VariableHeader) ? "VARIABLE" : options.VariableHeader,
                string.IsNullOrWhiteSpace(options.ValueHeader) ? "VALUE" : options.ValueHeader
            };
            if (options.ShowUnitColumn)
                headers.Add(string.IsNullOrWhiteSpace(options.UnitHeader) ? "UNIT" : options.UnitHeader);
            if (options.ShowTypeColumn)
                headers.Add(string.IsNullOrWhiteSpace(options.TypeHeader) ? "TYPE" : options.TypeHeader);

            int colCount = headers.Count;
            int rowCount = 2 + rows.Count;

            ObjectId createdId;
            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var table = new Table
                {
                    TableStyle = db.Tablestyle,
                    Position = insertionPoint
                };
                table.SetSize(rowCount, colCount);

                // Merge title row across all columns
                table.MergeCells(CellRange.Create(table, 0, 0, 0, colCount - 1));

                // Title row (Row 0) - Always Bold via MText formatting without creating a new TextStyle
                table.Rows[0].Height = th * 2.3;
                string titleText = string.IsNullOrWhiteSpace(options.TableTitle) ? "DIMENSION DATA" : options.TableTitle;
                Cell titleCell = table.Cells[0, 0];
                titleCell.Alignment = CellAlignment.MiddleCenter;
                titleCell.TextHeight = th * 1.15;
                titleCell.TextString = FormatMText(font, bold: true, titleText);

                // Header row (Row 1) - Always Bold via MText formatting without creating a new TextStyle
                table.Rows[1].Height = th * 2.0;
                int[] maxChars = new int[colCount];
                for (int c = 0; c < colCount; c++)
                {
                    maxChars[c] = Math.Max(4, headers[c].Length);
                    Cell headerCell = table.Cells[1, c];
                    headerCell.Alignment = CellAlignment.MiddleCenter;
                    headerCell.TextHeight = th;
                    headerCell.TextString = FormatMText(font, bold: true, headers[c]);
                }

                // Data rows (Row 2+)
                for (int r = 0; r < rows.Count; r++)
                {
                    int tableRow = r + 2;
                    table.Rows[tableRow].Height = th * 1.85;
                    DimTableRowItem item = rows[r];

                    var values = new List<string>
                    {
                        item.Variable ?? string.Empty,
                        item.Value ?? string.Empty
                    };
                    if (options.ShowUnitColumn)
                        values.Add(item.Unit ?? string.Empty);
                    if (options.ShowTypeColumn)
                        values.Add(item.Type ?? string.Empty);

                    for (int c = 0; c < colCount; c++)
                    {
                        string cellVal = values[c];
                        if (cellVal.Length > maxChars[c])
                            maxChars[c] = cellVal.Length;

                        Cell dataCell = table.Cells[tableRow, c];
                        dataCell.Alignment = CellAlignment.MiddleCenter;
                        dataCell.TextHeight = th;
                        dataCell.TextString = FormatMText(font, bold: false, cellVal);
                    }
                }

                for (int c = 0; c < colCount; c++)
                {
                    double width = Math.Max(th * 6.0, maxChars[c] * th * 0.95 + th * 2.4);
                    table.Columns[c].Width = width;
                }

                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                createdId = space.AppendEntity(table);
                tr.AddNewlyCreatedDBObject(table, true);
                table.GenerateLayout();
                tr.Commit();
            }

            return createdId;
        }

        private static string FormatMText(string fontFamily, bool bold, string text)
        {
            string safe = EscapeMText(text ?? string.Empty);
            int b = bold ? 1 : 0;
            return $"{{\\f{fontFamily}|b{b}|i0|c0|p0;{safe}}}";
        }

        private static string EscapeMText(string text)
        {
            return text
                .Replace("\\", "\\\\")
                .Replace("{", "\\{")
                .Replace("}", "\\}");
        }

        private static int ResolveDecimals(Dimension dim, Database db)
        {
            try
            {
                int dimdec = dim.Dimdec;
                if (dimdec >= 0 && dimdec <= 8) return dimdec;
            }
            catch (System.Exception) { }
            return Math.Max(0, Math.Min(8, db.Luprec));
        }

        private static string GetFriendlyDimensionType(Dimension dim)
        {
            if (dim is AlignedDimension) return "Aligned";
            if (dim is RotatedDimension) return "Linear";
            if (dim is RadialDimension) return "Radial";
            if (dim is DiametricDimension) return "Diameter";
            if (dim is ArcDimension) return "Arc";
            if (dim is LineAngularDimension2 || dim is Point3AngularDimension) return "Angular";
            if (dim is OrdinateDimension) return "Ordinate";
            return "Dimension";
        }
    }
}
