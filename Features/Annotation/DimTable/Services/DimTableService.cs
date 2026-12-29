using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using RevoCAD.Models;
using DbViewport = Autodesk.AutoCAD.DatabaseServices.Viewport;

namespace RevoCAD.Services
{
    public static class DimTableService
    {
        private static readonly Regex MTextPrefixRegex = new Regex(@"^\{\\[fF][^;]*;(.*)\}$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex NaturalTokenRegex = new Regex(@"(\d+|\D+)", RegexOptions.Compiled);
        private static readonly Regex StyleFractionRegex = new Regex(@"(\d+)\s*[-/]\s*(\d+)", RegexOptions.Compiled);

        public static List<DwgTextStyleOption> GetDrawingTextStyles(Document doc)
        {
            var result = new List<DwgTextStyleOption>();
            if (doc == null) return result;

            Database db = doc.Database;
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
                foreach (ObjectId id in tst)
                {
                    var tsr = tr.GetObject(id, OpenMode.ForRead, false) as TextStyleTableRecord;
                    if (tsr == null || tsr.IsErased || string.IsNullOrWhiteSpace(tsr.Name))
                        continue;
                    if (tsr.Name.Contains("|"))
                        continue;

                    string typeFace = tsr.Font.TypeFace ?? string.Empty;
                    string shxFile = tsr.FileName ?? string.Empty;
                    double size = tsr.TextSize > 0.0
                        ? tsr.TextSize
                        : (TryParseFractionHeight(tsr.Name, out double parsed) ? parsed : (db.Textsize > 0.0 ? db.Textsize : (db.Dimtxt > 0.0 ? db.Dimtxt : 0.125)));
                    bool isAnnotative = tsr.Annotative == AnnotativeStates.True;

                    result.Add(new DwgTextStyleOption
                    {
                        StyleId = id,
                        Name = tsr.Name,
                        TypeFace = typeFace,
                        ShxFileName = shxFile,
                        TextSize = size,
                        IsAnnotative = isAnnotative,
                        SupportsBoldMText = !string.IsNullOrWhiteSpace(typeFace)
                    });
                }
                tr.Commit();
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static bool TryParseFractionHeight(string styleName, out double height)
        {
            height = 0.0;
            if (string.IsNullOrWhiteSpace(styleName)) return false;
            Match m = StyleFractionRegex.Match(styleName);
            if (!m.Success) return false;
            if (double.TryParse(m.Groups[1].Value, out double num) &&
                double.TryParse(m.Groups[2].Value, out double den) &&
                den > 0.0)
            {
                double val = num / den;
                if (val > 0.001 && val < 10.0)
                {
                    height = val;
                    return true;
                }
            }
            return false;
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
                        DimensionId = id,
                        RawMeasurement = rawVal,
                        Decimals = decimals,
                        IsAngular = isAngular,
                        AutoUnit = autoUnit,
                        Variable = ExtractVariable(dim.DimensionText),
                        Value = formattedValue,
                        Unit = resolvedUnit,
                        Type = GetFriendlyDimensionType(dim),
                        SyncStatus = "New",
                        IsMatchedInSelection = true
                    });
                }
                tr.Commit();
            }

            SortRowsByVariable(rows);
            return rows;
        }

        public static void SortRowsByVariable(IList<DimTableRowItem> rows)
        {
            if (rows == null || rows.Count <= 1)
            {
                if (rows != null && rows.Count == 1) rows[0].Order = 1;
                return;
            }

            var list = new List<DimTableRowItem>(rows);
            list.Sort((a, b) => CompareNatural(a.Variable, b.Variable));
            rows.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                list[i].Order = i + 1;
                rows.Add(list[i]);
            }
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

        /// <summary>
        /// Supports selecting dimensions in Paper Space OR selecting Viewports directly in Layout
        /// to extract all visible Model Space dimensions inside them, plus auto-switching Viewports in Pick in Order.
        /// </summary>
        public static List<ObjectId> PickDimensionsWithSpaceSupport(Document doc, IEnumerable<ObjectId> existingIds, bool pickInOrder)
        {
            var result = new List<ObjectId>();
            var seen = new HashSet<ObjectId>();
            if (existingIds != null)
            {
                foreach (ObjectId id in existingIds)
                {
                    if (!id.IsNull && seen.Add(id))
                        result.Add(id);
                }
            }

            if (doc == null) return result;
            Editor ed = doc.Editor;

            if (!pickInOrder)
            {
                var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "DIMENSION,VIEWPORT") });
                var opts = new PromptSelectionOptions
                {
                    MessageForAdding = "\nSelect dimensions and/or Layout Viewports: ",
                    AllowDuplicates = false
                };

                PromptSelectionResult psr = ed.GetSelection(opts, filter);
                if (psr.Status == PromptStatus.OK && psr.Value != null)
                {
                    using (Transaction tr = doc.TransactionManager.StartTransaction())
                    {
                        foreach (SelectedObject sel in psr.Value)
                        {
                            if (sel == null) continue;
                            DBObject obj = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false);
                            if (obj is Dimension)
                            {
                                if (seen.Add(sel.ObjectId))
                                    result.Add(sel.ObjectId);
                            }
                            else if (obj is DbViewport vp && vp.Number > 1)
                            {
                                ExtractDimensionsInViewport(doc.Database, tr, vp, seen, result);
                            }
                        }
                        tr.Commit();
                    }
                }
                return result;
            }

            while (true)
            {
                int nextIndex = result.Count + 1;
                var opts = new PromptEntityOptions($"\nSelect dimension #{nextIndex} (or click a Viewport) [SwitchSpace] (Enter/Esc to finish): ");
                opts.SetRejectMessage("\nSelect a Dimension or a Viewport border.");
                opts.AddAllowedClass(typeof(Dimension), false);
                opts.AddAllowedClass(typeof(DbViewport), false);
                opts.Keywords.Add("SwitchSpace", "SWitch", "SwitchSpace");
                opts.AllowNone = true;

                PromptEntityResult per = ed.GetEntity(opts);
                if (per.Status == PromptStatus.Keyword && per.StringResult == "SwitchSpace")
                {
                    ToggleLayoutViewportSpace(doc);
                    continue;
                }

                if (per.Status != PromptStatus.OK)
                    break;

                using (Transaction tr = doc.TransactionManager.StartTransaction())
                {
                    DBObject picked = tr.GetObject(per.ObjectId, OpenMode.ForRead, false);
                    if (picked is DbViewport vp && vp.Number > 1)
                    {
                        tr.Commit();
                        ActivateViewport(doc, vp.Number);
                        continue;
                    }
                    tr.Commit();
                }

                if (seen.Add(per.ObjectId))
                {
                    result.Add(per.ObjectId);
                    ed.WriteMessage($"\nAdded dimension #{result.Count}.");
                }
                else
                {
                    ed.WriteMessage("\nDimension already in selection.");
                }
            }

            return result;
        }

        private static void ActivateViewport(Document doc, int vpNumber)
        {
            try
            {
                if (!doc.Database.TileMode)
                {
                    doc.Editor.SwitchToModelSpace();
                    Autodesk.AutoCAD.ApplicationServices.Application.SetSystemVariable("CVPORT", vpNumber);
                }
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\nUnable to activate viewport: " + ex.Message);
            }
        }

        private static void ExtractDimensionsInViewport(
            Database db,
            Transaction tr,
            DbViewport vp,
            HashSet<ObjectId> seen,
            List<ObjectId> result)
        {
            if (vp.ViewHeight <= 0.0 || vp.Height <= 0.0 || vp.Width <= 0.0)
                return;

            double aspect = vp.Width / vp.Height;
            double halfH = vp.ViewHeight * 0.5;
            double halfW = halfH * aspect;
            double minX = vp.ViewCenter.X - halfW;
            double maxX = vp.ViewCenter.X + halfW;
            double minY = vp.ViewCenter.Y - halfH;
            double maxY = vp.ViewCenter.Y + halfH;

            Matrix3d wcsToDcs = BuildWcsToDcsMatrix(vp);

            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            foreach (ObjectId id in ms)
            {
                if (id.IsNull || id.IsErased || seen.Contains(id)) continue;
                var dim = tr.GetObject(id, OpenMode.ForRead, false) as Dimension;
                if (dim == null || !dim.Visible) continue;

                var layer = tr.GetObject(dim.LayerId, OpenMode.ForRead, false) as LayerTableRecord;
                if (layer != null && (layer.IsOff || layer.IsFrozen)) continue;
                if (vp.IsLayerFrozenInViewport(dim.LayerId)) continue;

                Point3d ptDcs = dim.TextPosition.TransformBy(wcsToDcs);
                if (ptDcs.X >= minX && ptDcs.X <= maxX && ptDcs.Y >= minY && ptDcs.Y <= maxY)
                {
                    if (seen.Add(id))
                        result.Add(id);
                }
            }
        }

        private static Matrix3d BuildWcsToDcsMatrix(DbViewport vp)
        {
            Vector3d zAxis = vp.ViewDirection.GetNormal();
            Vector3d xAxis = Math.Abs(zAxis.DotProduct(Vector3d.ZAxis)) > 0.999999
                ? (zAxis.Z >= 0 ? Vector3d.XAxis : -Vector3d.XAxis)
                : Vector3d.ZAxis.CrossProduct(zAxis).GetNormal();
            Vector3d yAxis = zAxis.CrossProduct(xAxis).GetNormal();

            Matrix3d dcsToWcs = Matrix3d.AlignCoordinateSystem(
                Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
                vp.ViewTarget, xAxis, yAxis, zAxis);

            Matrix3d wcsToDcs = dcsToWcs.Inverse();
            if (Math.Abs(vp.TwistAngle) > 1e-9)
                wcsToDcs = Matrix3d.Rotation(vp.TwistAngle, Vector3d.ZAxis, Point3d.Origin) * wcsToDcs;

            return wcsToDcs;
        }

        public static void ToggleLayoutViewportSpace(Document doc)
        {
            if (doc == null) return;
            try
            {
                if (doc.Database.TileMode)
                {
                    doc.Editor.WriteMessage("\nAlready in Model tab.");
                    return;
                }

                short cvport = Convert.ToInt16(Autodesk.AutoCAD.ApplicationServices.Application.GetSystemVariable("CVPORT"));
                if (cvport == 1)
                    doc.Editor.SwitchToModelSpace();
                else
                    doc.Editor.SwitchToPaperSpace();
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\nUnable to switch space: " + ex.Message);
            }
        }

        public static void EnsurePaperSpaceIfInLayout(Document doc)
        {
            if (doc == null || doc.Database.TileMode) return;
            try
            {
                short cvport = Convert.ToInt16(Autodesk.AutoCAD.ApplicationServices.Application.GetSystemVariable("CVPORT"));
                if (cvport != 1)
                    doc.Editor.SwitchToPaperSpace();
            }
            catch (System.Exception) { }
        }

        public static ObjectId GetFirstImpliedTable(Document doc)
        {
            if (doc == null) return ObjectId.Null;
            PromptSelectionResult implied = doc.Editor.SelectImplied();
            if (implied.Status != PromptStatus.OK || implied.Value == null)
                return ObjectId.Null;

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject sel in implied.Value)
                {
                    if (sel == null) continue;
                    var table = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Table;
                    if (table != null)
                    {
                        tr.Commit();
                        return sel.ObjectId;
                    }
                }
                tr.Commit();
            }

            return ObjectId.Null;
        }

        public static ObjectId PromptExistingTable(Document doc, string promptMessage = null)
        {
            if (doc == null) return ObjectId.Null;
            EnsurePaperSpaceIfInLayout(doc);

            string msg = string.IsNullOrWhiteSpace(promptMessage)
                ? "\nSelect existing AutoCAD Table to update: "
                : promptMessage;

            var opts = new PromptEntityOptions(msg);
            opts.SetRejectMessage("\nOnly AutoCAD Table objects are allowed.");
            opts.AddAllowedClass(typeof(Table), false);

            PromptEntityResult per = doc.Editor.GetEntity(opts);
            return per.Status == PromptStatus.OK ? per.ObjectId : ObjectId.Null;
        }

        public static List<DimTableRowItem> ReadExistingTableRows(Document doc, ObjectId tableId, out DimTableOptions detectedOptions)
        {
            detectedOptions = new DimTableOptions();
            var existingRows = new List<DimTableRowItem>();
            if (doc == null || tableId.IsNull) return existingRows;

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var table = tr.GetObject(tableId, OpenMode.ForRead, false) as Table;
                if (table == null || table.Rows.Count < 2 || table.Columns.Count < 2)
                {
                    tr.Commit();
                    return existingRows;
                }

                detectedOptions.TableTitle = StripMText(table.Cells[0, 0].TextString);
                detectedOptions.VariableHeader = StripMText(table.Cells[1, 0].TextString);
                detectedOptions.ValueHeader = StripMText(table.Cells[1, 1].TextString);
                detectedOptions.ShowUnitColumn = table.Columns.Count >= 3;
                detectedOptions.ShowTypeColumn = table.Columns.Count >= 4;
                if (detectedOptions.ShowUnitColumn)
                    detectedOptions.UnitHeader = StripMText(table.Cells[1, 2].TextString);
                if (detectedOptions.ShowTypeColumn)
                    detectedOptions.TypeHeader = StripMText(table.Cells[1, 3].TextString);

                for (int r = 2; r < table.Rows.Count; r++)
                {
                    string varName = StripMText(table.Cells[r, 0].TextString);
                    string valStr = StripMText(table.Cells[r, 1].TextString);
                    if (string.IsNullOrWhiteSpace(varName) && string.IsNullOrWhiteSpace(valStr))
                        continue;

                    string unitStr = table.Columns.Count >= 3 ? StripMText(table.Cells[r, 2].TextString) : string.Empty;
                    string typeStr = table.Columns.Count >= 4 ? StripMText(table.Cells[r, 3].TextString) : string.Empty;

                    existingRows.Add(new DimTableRowItem
                    {
                        Order = existingRows.Count + 1,
                        Variable = varName,
                        Value = valStr,
                        Unit = unitStr,
                        Type = typeStr,
                        IsFromExistingTable = true,
                        IsMatchedInSelection = false,
                        SyncStatus = "Unselected (Kept)"
                    });
                }

                tr.Commit();
            }

            SortRowsByVariable(existingRows);
            return existingRows;
        }

        public static List<DimTableRowItem> ReconcileTableRows(
            IList<DimTableRowItem> existingRows,
            IList<DimTableRowItem> newlySelectedRows,
            UnselectedTableRowsBehavior unselectedBehavior,
            out int unselectedCount)
        {
            unselectedCount = 0;
            var merged = new List<DimTableRowItem>();
            var existingByVar = new Dictionary<string, DimTableRowItem>(StringComparer.OrdinalIgnoreCase);

            if (existingRows != null)
            {
                foreach (DimTableRowItem ex in existingRows)
                {
                    string key = (ex.Variable ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(key) && !existingByVar.ContainsKey(key))
                        existingByVar[key] = ex;
                }
            }

            var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (newlySelectedRows != null)
            {
                foreach (DimTableRowItem sel in newlySelectedRows)
                {
                    string key = (sel.Variable ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(key) && existingByVar.TryGetValue(key, out DimTableRowItem old))
                    {
                        matchedKeys.Add(key);
                        bool changed = !string.Equals(old.Value, sel.Value, StringComparison.Ordinal) ||
                                       !string.Equals(old.Unit, sel.Unit, StringComparison.Ordinal) ||
                                       !string.Equals(old.Type, sel.Type, StringComparison.Ordinal);

                        sel.IsFromExistingTable = true;
                        sel.IsMatchedInSelection = true;
                        sel.SyncStatus = changed ? "Updated" : "Unchanged";
                    }
                    else
                    {
                        sel.IsFromExistingTable = false;
                        sel.IsMatchedInSelection = true;
                        sel.SyncStatus = "New";
                    }
                    merged.Add(sel);
                }
            }

            if (existingRows != null)
            {
                foreach (DimTableRowItem ex in existingRows)
                {
                    string key = (ex.Variable ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(key) && matchedKeys.Contains(key))
                        continue;

                    unselectedCount++;
                    ex.IsFromExistingTable = true;
                    ex.IsMatchedInSelection = false;
                    ex.SyncStatus = unselectedBehavior == UnselectedTableRowsBehavior.RemoveUnselected
                        ? "Will Remove"
                        : "Unselected (Skipped)";
                    merged.Add(ex);
                }
            }

            SortRowsByVariable(merged);
            return merged;
        }

        public static bool PromptInsertionPointWithJig(
            Document doc,
            IList<DimTableRowItem> rows,
            DimTableOptions options,
            out Point3d insertionPoint)
        {
            insertionPoint = Point3d.Origin;
            if (doc == null || rows == null || rows.Count == 0) return false;

            EnsurePaperSpaceIfInLayout(doc);
            ComputeTableDimensions(doc.Database, rows, options, out double totalWidth, out double totalHeight, out double titleHeight, out double headerHeight);

            var jig = new TableTopLeftJig(totalWidth, totalHeight, titleHeight, headerHeight);
            PromptResult pr = doc.Editor.Drag(jig);
            if (pr.Status != PromptStatus.OK)
                return false;

            insertionPoint = jig.CurrentPoint;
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

            EnsurePaperSpaceIfInLayout(doc);
            Database db = doc.Database;
            ObjectId createdId;

            int colCount = 2 + (options.ShowUnitColumn ? 1 : 0) + (options.ShowTypeColumn ? 1 : 0);
            int rowCount = 2 + rows.Count;

            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var table = new Table();
                table.SetDatabaseDefaults(db);
                table.TableStyle = db.Tablestyle;
                table.SetSize(rowCount, colCount);
                table.Position = insertionPoint;

                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                createdId = space.AppendEntity(table);
                tr.AddNewlyCreatedDBObject(table, true);

                PopulateTableContents(db, table, rows, options);
                table.GenerateLayout();
                tr.Commit();
            }

            return createdId;
        }

        public static void UpdateDimensionTable(
            Document doc,
            ObjectId tableId,
            IList<DimTableRowItem> rows,
            DimTableOptions options,
            UnselectedTableRowsBehavior unselectedBehavior)
        {
            if (doc == null || tableId.IsNull || rows == null || options == null)
                return;

            var finalRows = new List<DimTableRowItem>();
            foreach (DimTableRowItem row in rows)
            {
                if (unselectedBehavior == UnselectedTableRowsBehavior.RemoveUnselected &&
                    row.IsFromExistingTable && !row.IsMatchedInSelection)
                {
                    continue;
                }
                finalRows.Add(row);
            }

            if (finalRows.Count == 0) return;
            SortRowsByVariable(finalRows);

            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var table = tr.GetObject(tableId, OpenMode.ForWrite, false) as Table;
                if (table != null)
                {
                    table.SuppressRegenerateTable(true);
                    try
                    {
                        try
                        {
                            if (table.Rows.Count > 0 && table.Columns.Count > 1)
                                table.UnmergeCells(CellRange.Create(table, 0, 0, 0, table.Columns.Count - 1));
                        }
                        catch (System.Exception) { }

                        PopulateTableContents(doc.Database, table, finalRows, options);
                    }
                    finally
                    {
                        table.SuppressRegenerateTable(false);
                    }

                    table.GenerateLayout();
                    table.RecomputeTableBlock(true);
                    table.RecordGraphicsModified(true);
                }
                tr.Commit();
            }

            doc.Editor.Regen();
        }

        private static void ComputeTableDimensions(
            Database db,
            IList<DimTableRowItem> rows,
            DimTableOptions options,
            out double totalWidth,
            out double totalHeight,
            out double titleHeight,
            out double headerHeight)
        {
            DwgTextStyleOption style = options?.TextStyle;
            double th = style != null && style.TextSize > 0.001 ? style.TextSize : (db.Dimtxt > 0.001 ? db.Dimtxt : 0.125);
            titleHeight = th * 2.3;
            headerHeight = th * 2.0;
            double dataHeight = th * 1.85;
            totalHeight = titleHeight + headerHeight + (rows.Count * dataHeight);

            int colCount = 2 + (options?.ShowUnitColumn == true ? 1 : 0) + (options?.ShowTypeColumn == true ? 1 : 0);
            totalWidth = colCount * (th * 10.0);
        }

        private static void ResizeExistingTable(Table table, int targetRows, int targetCols, double defaultRowHeight, double defaultColWidth)
        {
            if (table.Columns.Count > targetCols)
            {
                table.DeleteColumns(targetCols, table.Columns.Count - targetCols);
            }
            else if (table.Columns.Count < targetCols)
            {
                table.InsertColumns(table.Columns.Count, defaultColWidth, targetCols - table.Columns.Count);
            }

            if (table.Rows.Count > targetRows)
            {
                table.DeleteRows(targetRows, table.Rows.Count - targetRows);
            }
            else if (table.Rows.Count < targetRows)
            {
                table.InsertRows(table.Rows.Count, defaultRowHeight, targetRows - table.Rows.Count);
            }
        }

        private static void PopulateTableContents(Database db, Table table, IList<DimTableRowItem> rows, DimTableOptions options)
        {
            DwgTextStyleOption style = options.TextStyle;
            double th = style != null && style.TextSize > 0.001 ? style.TextSize : (db.Dimtxt > 0.001 ? db.Dimtxt : 0.125);
            ObjectId styleId = style != null && !style.StyleId.IsNull && !style.IsAnnotative ? style.StyleId : ObjectId.Null;
            bool useBoldMText = style != null && style.SupportsBoldMText;
            bool useRegularTtfMText = useBoldMText && style.IsAnnotative;
            bool useShxMText = style != null && !style.SupportsBoldMText && style.IsAnnotative && !string.IsNullOrWhiteSpace(style.ShxFileName);
            string typeFace = style?.TypeFace ?? string.Empty;
            string shxFile = style?.ShxFileName ?? string.Empty;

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

            if (table.Rows.Count != rowCount || table.Columns.Count != colCount)
            {
                if (table.Rows.Count > 0 && table.Columns.Count > 0)
                    ResizeExistingTable(table, rowCount, colCount, th * 1.85, th * 8.0);
                else
                    table.SetSize(rowCount, colCount);
            }

            double vMargin = Math.Min(0.06, th * 0.40);
            double hMargin = Math.Min(0.06, th * 0.50);

            // Prepare every cell in Row 0 before merging so no stale cell height clamps Row 0.
            string titleText = string.IsNullOrWhiteSpace(options.TableTitle) ? "DIMENSION DATA" : options.TableTitle;
            string formattedTitle = useBoldMText
                ? FormatMText(typeFace, bold: true, titleText)
                : (useShxMText ? FormatShxMText(shxFile, titleText) : titleText);

            for (int c = 0; c < colCount; c++)
            {
                SetCellValueAndFormat(
                    table.Cells[0, c],
                    c == 0 ? formattedTitle : string.Empty,
                    th * 1.15,
                    vMargin,
                    hMargin,
                    styleId);
            }

            if (colCount > 1)
            {
                try
                {
                    table.MergeCells(CellRange.Create(table, 0, 0, 0, colCount - 1));
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // Title row is already merged by the active TableStyle.
                }
            }

            // Header Row (Row 1) - Bold
            int[] maxChars = new int[colCount];
            for (int c = 0; c < colCount; c++)
            {
                maxChars[c] = Math.Max(4, headers[c].Length);
                string formattedHeader = useBoldMText
                    ? FormatMText(typeFace, bold: true, headers[c])
                    : (useShxMText ? FormatShxMText(shxFile, headers[c]) : headers[c]);

                SetCellValueAndFormat(
                    table.Cells[1, c],
                    formattedHeader,
                    th,
                    vMargin,
                    hMargin,
                    styleId);
            }

            // Data Rows (Row 2+)
            for (int r = 0; r < rows.Count; r++)
            {
                int tableRow = r + 2;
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

                    string formattedCell = useRegularTtfMText
                        ? FormatMText(typeFace, bold: false, cellVal)
                        : (useShxMText ? FormatShxMText(shxFile, cellVal) : cellVal);

                    SetCellValueAndFormat(
                        table.Cells[tableRow, c],
                        formattedCell,
                        th,
                        vMargin,
                        hMargin,
                        styleId);
                }
            }

            // Apply Row heights and Column widths AFTER all cell text heights and margins are updated
            // so AutoCAD does not clamp shrinking rows against stale cell heights.
            table.Rows[0].Height = th * 2.3;
            table.Rows[1].Height = th * 2.0;
            for (int r = 0; r < rows.Count; r++)
            {
                table.Rows[r + 2].Height = th * 1.85;
            }

            for (int c = 0; c < colCount; c++)
            {
                double width = Math.Max(th * 6.0, maxChars[c] * th * 0.95 + th * 2.4);
                table.Columns[c].Width = width;
            }
        }

        private static void SetCellValueAndFormat(
            Cell cell,
            string text,
            double textHeight,
            double verticalMargin,
            double horizontalMargin,
            ObjectId nonAnnotativeStyleId)
        {
            cell.TextString = text ?? string.Empty;
            cell.Alignment = CellAlignment.MiddleCenter;
            cell.TextHeight = textHeight;

            if (cell.Contents != null && cell.Contents.Count > 0)
                cell.Contents[0].TextHeight = textHeight;

            try
            {
                cell.Borders.Top.Margin = verticalMargin;
                cell.Borders.Bottom.Margin = verticalMargin;
                cell.Borders.Left.Margin = horizontalMargin;
                cell.Borders.Right.Margin = horizontalMargin;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }

            if (!nonAnnotativeStyleId.IsNull)
            {
                try
                {
                    cell.TextStyleId = nonAnnotativeStyleId;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // Keep table's default TextStyle if AutoCAD rejects a per-cell style override.
                }
            }
        }

        private static string FormatMText(string typeFace, bool bold, string text)
        {
            string safe = EscapeMTextText(text);
            int b = bold ? 1 : 0;
            return $"{{\\f{typeFace}|b{b}|i0|c0|p0;{safe}}}";
        }

        private static string FormatShxMText(string shxFileName, string text)
        {
            string safe = EscapeMTextText(text);
            return $"{{\\F{shxFileName};{safe}}}";
        }

        private static string EscapeMTextText(string text)
        {
            return (text ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("{", "\\{")
                .Replace("}", "\\}");
        }

        private static string StripMText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            Match m = MTextPrefixRegex.Match(raw.Trim());
            string inner = m.Success ? m.Groups[1].Value : raw.Trim();
            return inner.Replace("\\{", "{").Replace("\\}", "}").Replace("\\\\", "\\");
        }

        private static int CompareNatural(string a, string b)
        {
            string sa = a ?? string.Empty;
            string sb = b ?? string.Empty;
            if (string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.IsNullOrEmpty(sa)) return 1;
            if (string.IsNullOrEmpty(sb)) return -1;

            MatchCollection ma = NaturalTokenRegex.Matches(sa);
            MatchCollection mb = NaturalTokenRegex.Matches(sb);
            int count = Math.Min(ma.Count, mb.Count);

            for (int i = 0; i < count; i++)
            {
                string ta = ma[i].Value;
                string tb = mb[i].Value;
                if (long.TryParse(ta, out long na) && long.TryParse(tb, out long nb))
                {
                    int cmp = na.CompareTo(nb);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    int cmp = string.Compare(ta, tb, StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;
                }
            }

            return ma.Count.CompareTo(mb.Count);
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

        private sealed class TableTopLeftJig : DrawJig
        {
            private readonly double width;
            private readonly double height;
            private readonly double titleHeight;
            private readonly double headerHeight;
            public Point3d CurrentPoint { get; private set; } = Point3d.Origin;

            public TableTopLeftJig(double width, double height, double titleHeight, double headerHeight)
            {
                this.width = width;
                this.height = height;
                this.titleHeight = titleHeight;
                this.headerHeight = headerHeight;
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                var opts = new JigPromptPointOptions("\nSpecify table top-left insertion point: ")
                {
                    UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted
                };
                PromptPointResult ppr = prompts.AcquirePoint(opts);
                if (ppr.Status != PromptStatus.OK)
                    return SamplerStatus.Cancel;

                if (ppr.Value.DistanceTo(CurrentPoint) < 1e-6)
                    return SamplerStatus.NoChange;

                CurrentPoint = ppr.Value;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                if (draw == null) return false;
                Point3d tl = CurrentPoint;
                Point3d tr = new Point3d(tl.X + width, tl.Y, tl.Z);
                Point3d br = new Point3d(tl.X + width, tl.Y - height, tl.Z);
                Point3d bl = new Point3d(tl.X, tl.Y - height, tl.Z);

                var pts = new Point3dCollection { tl, tr, br, bl, tl };
                draw.Geometry.Polyline(pts, Vector3d.ZAxis, IntPtr.Zero);

                Point3d t1 = new Point3d(tl.X, tl.Y - titleHeight, tl.Z);
                Point3d t2 = new Point3d(tl.X + width, tl.Y - titleHeight, tl.Z);
                draw.Geometry.WorldLine(t1, t2);

                Point3d h1 = new Point3d(tl.X, tl.Y - titleHeight - headerHeight, tl.Z);
                Point3d h2 = new Point3d(tl.X + width, tl.Y - titleHeight - headerHeight, tl.Z);
                draw.Geometry.WorldLine(h1, h2);

                return true;
            }
        }
    }
}
