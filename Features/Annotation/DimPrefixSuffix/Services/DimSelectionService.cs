using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.Models;

namespace RevoCAD.Services
{
    public sealed class DimApplyResult
    {
        public int ModifiedCount { get; set; }
        public int SkippedManualCount { get; set; }
        public int SkippedUnreadableCount { get; set; }
        public int UnchangedCount { get; set; }
    }

    public static class DimSelectionService
    {
        public static List<DimSelectionItem> GetImpliedDimensions(Document doc, out int ignoredCount)
        {
            ignoredCount = 0;
            var ids = new List<ObjectId>();
            if (doc == null) return new List<DimSelectionItem>();

            Editor ed = doc.Editor;
            PromptSelectionResult implied = ed.SelectImplied();
            var sortable = new List<(ObjectId Id, double X, double Y)>();
            if (implied.Status == PromptStatus.OK && implied.Value != null)
            {
                var seen = new HashSet<ObjectId>();
                using (Transaction tr = doc.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject sel in implied.Value)
                    {
                        if (sel == null) continue;
                        var ent = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Dimension;
                        if (ent != null)
                        {
                            if (seen.Add(sel.ObjectId))
                            {
                                (double x, double y) = GetDimensionAnchor(ent);
                                sortable.Add((sel.ObjectId, x, y));
                            }
                        }
                        else
                        {
                            ignoredCount++;
                        }
                    }
                    tr.Commit();
                }
            }

            sortable.Sort(CompareSpatialOrder);
            foreach (var entry in sortable)
                ids.Add(entry.Id);

            return LoadDimensionItems(doc, ids);
        }

        public static List<ObjectId> PickDimensionsInOrder(Document doc, IEnumerable<ObjectId> existingIds)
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

            HighlightEntities(doc, result, highlight: true);
            try
            {
                while (true)
                {
                    int nextIndex = result.Count + 1;
                    var opts = new PromptEntityOptions($"\nSelect dimension #{nextIndex} in order (Enter or Esc to finish): ");
                    opts.SetRejectMessage("\nOnly Dimension objects are allowed.");
                    opts.AddAllowedClass(typeof(Dimension), false);
                    opts.AllowNone = true;

                    PromptEntityResult per = ed.GetEntity(opts);
                    if (per.Status != PromptStatus.OK)
                        break;

                    if (seen.Add(per.ObjectId))
                    {
                        result.Add(per.ObjectId);
                        HighlightEntities(doc, new[] { per.ObjectId }, highlight: true);
                        ed.WriteMessage($"\nAdded dimension #{result.Count}.");
                    }
                    else
                    {
                        ed.WriteMessage("\nDimension already in selection order.");
                    }
                }
            }
            finally
            {
                HighlightEntities(doc, result, highlight: false);
            }

            return result;
        }

        private static void HighlightEntities(Document doc, IEnumerable<ObjectId> ids, bool highlight)
        {
            if (doc == null || ids == null) return;
            try
            {
                using (Transaction tr = doc.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId id in ids)
                    {
                        if (id.IsNull || id.IsErased) continue;
                        var ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                        if (ent == null) continue;
                        if (highlight)
                            ent.Highlight();
                        else
                            ent.Unhighlight();
                    }
                    tr.Commit();
                }
                doc.Editor.UpdateScreen();
            }
            catch (System.Exception)
            {
                // Visual highlight is best-effort and must never interrupt picking.
            }
        }

        public static List<ObjectId> SelectDimensionsMultiple(Document doc, IEnumerable<ObjectId> existingIds)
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

            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "DIMENSION")
            });

            var opts = new PromptSelectionOptions
            {
                MessageForAdding = "\nSelect dimensions (window/crossing or click): ",
                AllowDuplicates = false
            };

            PromptSelectionResult psr = ed.GetSelection(opts, filter);
            if (psr.Status == PromptStatus.OK && psr.Value != null)
            {
                var newlySelected = new List<(ObjectId Id, double X, double Y)>();
                using (Transaction tr = doc.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject sel in psr.Value)
                    {
                        if (sel != null && seen.Add(sel.ObjectId))
                        {
                            var dim = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Dimension;
                            if (dim != null)
                            {
                                (double x, double y) = GetDimensionAnchor(dim);
                                newlySelected.Add((sel.ObjectId, x, y));
                            }
                        }
                    }
                    tr.Commit();
                }

                newlySelected.Sort(CompareSpatialOrder);
                foreach (var entry in newlySelected)
                    result.Add(entry.Id);
            }

            return result;
        }

        private static (double X, double Y) GetDimensionAnchor(Dimension dim)
        {
            try
            {
                return (dim.TextPosition.X, dim.TextPosition.Y);
            }
            catch (System.Exception)
            {
                return (0.0, 0.0);
            }
        }

        private static int CompareSpatialOrder((ObjectId Id, double X, double Y) a, (ObjectId Id, double X, double Y) b)
        {
            double ax = Math.Round(a.X, 3);
            double bx = Math.Round(b.X, 3);
            int cmpX = ax.CompareTo(bx);
            if (cmpX != 0) return cmpX;

            double ay = Math.Round(a.Y, 3);
            double by = Math.Round(b.Y, 3);
            return ay.CompareTo(by);
        }

        public static List<DimSelectionItem> LoadDimensionItems(Document doc, IEnumerable<ObjectId> ids)
        {
            var items = new List<DimSelectionItem>();
            if (doc == null || ids == null) return items;

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                int order = 1;
                foreach (ObjectId id in ids)
                {
                    if (id.IsNull || id.IsErased) continue;
                    var dim = tr.GetObject(id, OpenMode.ForRead, false) as Dimension;
                    if (dim == null) continue;

                    string currentText = dim.DimensionText ?? string.Empty;
                    bool hasManualOverride = !string.IsNullOrEmpty(currentText) && !currentText.Contains("<>");
                    string measuredDisplay = FormatMeasurement(dim);

                    items.Add(new DimSelectionItem
                    {
                        Order = order++,
                        DimensionId = id,
                        DimensionType = GetFriendlyDimensionType(dim),
                        MeasuredValue = dim.Measurement,
                        MeasuredDisplay = measuredDisplay,
                        CurrentDimensionText = currentText,
                        HasManualOverride = hasManualOverride,
                        Status = hasManualOverride ? "Warning: Manual override" : "Ready",
                        WillModify = !hasManualOverride
                    });
                }
                tr.Commit();
            }

            return items;
        }

        public static DimApplyResult ApplyChanges(
            Document doc,
            IList<DimSelectionItem> items,
            DimPrefixSuffixOptions options)
        {
            var result = new DimApplyResult();
            if (doc == null || items == null || items.Count == 0)
                return result;

            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                int seqIndex = 0;
                foreach (DimSelectionItem item in items)
                {
                    if (item.DimensionId.IsNull || item.DimensionId.IsErased)
                    {
                        result.SkippedUnreadableCount++;
                        continue;
                    }

                    var dim = tr.GetObject(item.DimensionId, OpenMode.ForWrite, false) as Dimension;
                    if (dim == null)
                    {
                        result.SkippedUnreadableCount++;
                        continue;
                    }

                    string current = dim.DimensionText ?? string.Empty;
                    string nextText = DimSequenceEngine.BuildDimensionText(
                        current,
                        options,
                        seqIndex,
                        out bool skippedManual);

                    if (skippedManual)
                    {
                        result.SkippedManualCount++;
                        continue;
                    }

                    seqIndex++;

                    if (string.Equals(current, nextText, StringComparison.Ordinal))
                    {
                        result.UnchangedCount++;
                        continue;
                    }

                    dim.DimensionText = nextText;
                    result.ModifiedCount++;
                }

                tr.Commit();
            }

            return result;
        }

        private static string FormatMeasurement(Dimension dim)
        {
            try
            {
                bool isAngular = dim is LineAngularDimension2 || dim is Point3AngularDimension;
                if (isAngular)
                {
                    double degrees = dim.Measurement * (180.0 / Math.PI);
                    return degrees.ToString("0.##") + "\u00B0";
                }

                return Converter.DistanceToString(dim.Measurement);
            }
            catch (System.Exception)
            {
                return dim.Measurement.ToString("0.###");
            }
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
