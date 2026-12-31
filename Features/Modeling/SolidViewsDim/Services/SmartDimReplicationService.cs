using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using RevoCAD.Models;

namespace RevoCAD.Services
{
    public static class SmartDimReplicationService
    {
        private static readonly Regex VarPrefixRegex = new Regex(@"^\s*([A-Za-z0-9_]+)\s*(?:=|:|-)?\s*R?<>", RegexOptions.Compiled);

        private sealed class Segment2d
        {
            public Point2d A;
            public Point2d B;
            public bool IsHorizontal;
            public bool IsVertical;
            public double Length;
            public double MidX => (A.X + B.X) * 0.5;
            public double MidY => (A.Y + B.Y) * 0.5;
        }

        private sealed class CircleFeature2d
        {
            public Point2d Center;
            public double Radius;
            public bool IsFullCircle;

            public Point2d Top => new Point2d(Center.X, Center.Y + Radius);
            public Point2d Bottom => new Point2d(Center.X, Center.Y - Radius);
            public Point2d Left => new Point2d(Center.X - Radius, Center.Y);
            public Point2d Right => new Point2d(Center.X + Radius, Center.Y);
        }

        private sealed class CornerFeature2d
        {
            public Point2d Point;
            public bool HasHorizontal;
            public bool HasVertical;
        }

        private sealed class ViewFeatureSet
        {
            public double MinX;
            public double MinY;
            public double MaxX;
            public double MaxY;
            public double Width => Math.Max(1e-4, MaxX - MinX);
            public double Height => Math.Max(1e-4, MaxY - MinY);
            public double CenterX => (MinX + MaxX) * 0.5;
            public double CenterY => (MinY + MaxY) * 0.5;

            public List<Segment2d> HSegments { get; } = new List<Segment2d>();
            public List<Segment2d> VSegments { get; } = new List<Segment2d>();
            public List<CornerFeature2d> Corners { get; } = new List<CornerFeature2d>();
            public List<CircleFeature2d> Circles { get; } = new List<CircleFeature2d>();
        }

        public static List<SolidVariantItem> PickExistingViewsAsVariants(
            Document doc,
            IList<SolidVariantItem> existingVariants,
            string viewKind)
        {
            var result = existingVariants != null
                ? new List<SolidVariantItem>(existingVariants)
                : new List<SolidVariantItem>();
            if (doc == null) return result;

            var pso = new PromptSelectionOptions
            {
                MessageForAdding = $"\nWindow-select existing 2D {viewKind} view Blocks (sorted Left-to-Right): "
            };
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") });

            PromptSelectionResult psr = doc.Editor.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK || psr.Value == null)
                return result;

            var picked = new List<(ObjectId Id, double CenterX, double CenterY)>();
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject sel in psr.Value)
                {
                    if (sel == null) continue;
                    var br = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    try
                    {
                        Extents3d ext = br.GeometricExtents;
                        double cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5;
                        double cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5;
                        picked.Add((sel.ObjectId, cx, cy));
                    }
                    catch (System.Exception)
                    {
                        picked.Add((sel.ObjectId, br.Position.X, br.Position.Y));
                    }
                }
                tr.Commit();
            }

            if (picked.Count == 0)
                return result;

            picked.Sort((a, b) => a.CenterX.CompareTo(b.CenterX));

            for (int i = 0; i < picked.Count; i++)
            {
                if (i >= result.Count)
                {
                    result.Add(new SolidVariantItem
                    {
                        Order = i + 1,
                        VariantName = i == 0 ? "Size 1 (Master)" : $"Size {i + 1}",
                        SourceSummary = "Existing 2D View",
                        BoundsSummary = "2D Block",
                        ViewsStatus = viewKind + " Only",
                        DimStatus = i == 0 ? "Master (awaiting dims)" : "Pending"
                    });
                }

                if (string.Equals(viewKind, "Section", StringComparison.OrdinalIgnoreCase))
                    result[i].SectionViewId = picked[i].Id;
                else
                    result[i].PlanViewId = picked[i].Id;

                bool hasSec = !result[i].SectionViewId.IsNull;
                bool hasPlan = !result[i].PlanViewId.IsNull;
                if (hasSec && hasPlan) result[i].ViewsStatus = "Section + Plan";
                else if (hasSec) result[i].ViewsStatus = "Section Only";
                else if (hasPlan) result[i].ViewsStatus = "Plan Only";
            }

            return result;
        }

        public static List<MasterDimensionTemplate> PickAndAnalyzeMasterDimensions(
            Document doc,
            SolidVariantItem masterVariant,
            out string summaryMessage)
        {
            summaryMessage = string.Empty;
            var templates = new List<MasterDimensionTemplate>();
            if (doc == null || masterVariant == null)
                return templates;

            var pso = new PromptSelectionOptions
            {
                MessageForAdding = "\nSelect all Master dimensions on Variant #1 (Section and/or Plan): "
            };
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "DIMENSION") });

            PromptSelectionResult psr = doc.Editor.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK || psr.Value == null)
                return templates;

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                ViewFeatureSet secFeatures = !masterVariant.SectionViewId.IsNull
                    ? ExtractViewFeatures(tr, masterVariant.SectionViewId)
                    : null;
                ViewFeatureSet planFeatures = !masterVariant.PlanViewId.IsNull
                    ? ExtractViewFeatures(tr, masterVariant.PlanViewId)
                    : null;

                if (secFeatures == null && planFeatures == null)
                {
                    tr.Commit();
                    summaryMessage = "Variant #1 has no Section or Plan 2D view assigned yet.";
                    return templates;
                }

                int secCount = 0;
                int planCount = 0;

                foreach (SelectedObject sel in psr.Value)
                {
                    if (sel == null) continue;
                    var dim = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Dimension;
                    if (dim == null) continue;

                    string viewKind = ClassifyDimensionView(dim, secFeatures, planFeatures);
                    ViewFeatureSet targetFeatureSet = string.Equals(viewKind, "Plan", StringComparison.OrdinalIgnoreCase)
                        ? planFeatures
                        : secFeatures;

                    if (targetFeatureSet == null) continue;

                    MasterDimensionTemplate tpl = BuildMasterTemplate(dim, viewKind, targetFeatureSet);
                    if (tpl != null)
                    {
                        templates.Add(tpl);
                        if (string.Equals(viewKind, "Plan", StringComparison.OrdinalIgnoreCase)) planCount++;
                        else secCount++;
                    }
                }

                tr.Commit();
                summaryMessage = $"Master captured: {templates.Count} dimension(s) ({secCount} Section, {planCount} Plan).";
            }

            return templates;
        }

        public static List<ReplicatedDimResultItem> ReplicateDimensionsToVariants(
            Document doc,
            IList<SolidVariantItem> variants,
            IList<MasterDimensionTemplate> masterTemplates,
            bool highlightUncertainDims,
            out List<ObjectId> createdDimensionIds)
        {
            var results = new List<ReplicatedDimResultItem>();
            createdDimensionIds = new List<ObjectId>();

            if (doc == null || variants == null || variants.Count < 2 || masterTemplates == null || masterTemplates.Count == 0)
                return results;

            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                Database db = doc.Database;
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                // First include Variant #1 (Master) live values in the results table for completeness & CSV batching
                SolidVariantItem master = variants[0];
                foreach (MasterDimensionTemplate tpl in masterTemplates)
                {
                    var mDim = tr.GetObject(tpl.SourceDimensionId, OpenMode.ForRead, false) as Dimension;
                    if (mDim == null) continue;

                    bool isAng = string.Equals(tpl.DimType, "Angular", StringComparison.OrdinalIgnoreCase);
                    double rawVal = isAng ? mDim.Measurement * (180.0 / Math.PI) : mDim.Measurement;
                    results.Add(new ReplicatedDimResultItem
                    {
                        VariantOrder = master.Order,
                        VariantName = master.VariantName,
                        ViewKind = tpl.ViewKind,
                        VariableName = tpl.VariableName,
                        MeasuredValue = rawVal.ToString("0.###", CultureInfo.InvariantCulture),
                        Confidence = "Master",
                        MatchNote = "Master reference dimension",
                        DimensionId = mDim.ObjectId,
                        IsAngular = isAng,
                        RawMeasurement = rawVal
                    });
                }
                master.DimStatus = $"Master ({masterTemplates.Count} dims)";

                for (int v = 1; v < variants.Count; v++)
                {
                    SolidVariantItem variant = variants[v];
                    ViewFeatureSet secFeatures = !variant.SectionViewId.IsNull
                        ? ExtractViewFeatures(tr, variant.SectionViewId)
                        : null;
                    ViewFeatureSet planFeatures = !variant.PlanViewId.IsNull
                        ? ExtractViewFeatures(tr, variant.PlanViewId)
                        : null;

                    int highCount = 0;
                    int reviewCount = 0;
                    int failedCount = 0;

                    foreach (MasterDimensionTemplate tpl in masterTemplates)
                    {
                        ViewFeatureSet target = string.Equals(tpl.ViewKind, "Plan", StringComparison.OrdinalIgnoreCase)
                            ? planFeatures
                            : secFeatures;

                        if (target == null)
                        {
                            failedCount++;
                            results.Add(new ReplicatedDimResultItem
                            {
                                VariantOrder = variant.Order,
                                VariantName = variant.VariantName,
                                ViewKind = tpl.ViewKind,
                                VariableName = tpl.VariableName,
                                MeasuredValue = "—",
                                Confidence = "Failed",
                                MatchNote = $"Missing {tpl.ViewKind} 2D view"
                            });
                            continue;
                        }

                        var masterDim = tr.GetObject(tpl.SourceDimensionId, OpenMode.ForRead, false) as Dimension;
                        Dimension created = CreateReplicatedDimension(
                            tpl,
                            masterDim,
                            target,
                            out string confidence,
                            out string note);

                        if (created == null)
                        {
                            failedCount++;
                            results.Add(new ReplicatedDimResultItem
                            {
                                VariantOrder = variant.Order,
                                VariantName = variant.VariantName,
                                ViewKind = tpl.ViewKind,
                                VariableName = tpl.VariableName,
                                MeasuredValue = "—",
                                Confidence = "Failed",
                                MatchNote = note
                            });
                            continue;
                        }

                        if (highlightUncertainDims)
                        {
                            if (string.Equals(confidence, "Review", StringComparison.OrdinalIgnoreCase))
                                created.ColorIndex = 30; // Orange highlight for review
                            else if (string.Equals(confidence, "Medium", StringComparison.OrdinalIgnoreCase))
                                created.ColorIndex = 2; // Yellow highlight
                        }

                        ObjectId createdId = ms.AppendEntity(created);
                        tr.AddNewlyCreatedDBObject(created, true);
                        created.GenerateLayout();
                        createdDimensionIds.Add(createdId);

                        if (string.Equals(confidence, "High", StringComparison.OrdinalIgnoreCase)) highCount++;
                        else reviewCount++;

                        bool isAng = created is Point3AngularDimension;
                        double val = isAng ? created.Measurement * (180.0 / Math.PI) : created.Measurement;

                        results.Add(new ReplicatedDimResultItem
                        {
                            VariantOrder = variant.Order,
                            VariantName = variant.VariantName,
                            ViewKind = tpl.ViewKind,
                            VariableName = tpl.VariableName,
                            MeasuredValue = val.ToString("0.###", CultureInfo.InvariantCulture),
                            Confidence = confidence,
                            MatchNote = note,
                            DimensionId = createdId,
                            IsAngular = isAng,
                            RawMeasurement = val
                        });
                    }

                    if (failedCount > 0)
                        variant.DimStatus = $"{highCount} High · {reviewCount} Review · {failedCount} Failed";
                    else if (reviewCount > 0)
                        variant.DimStatus = $"{highCount} High · {reviewCount} Review";
                    else
                        variant.DimStatus = $"{highCount}/{masterTemplates.Count} High";
                }

                tr.Commit();
            }

            doc.Editor.Regen();
            return results;
        }

        public static int EraseCreatedDimensions(Document doc, IList<ObjectId> dimIds)
        {
            if (doc == null || dimIds == null || dimIds.Count == 0) return 0;
            int erased = 0;

            using (doc.LockDocument())
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in dimIds)
                {
                    if (id.IsNull || id.IsErased) continue;
                    var ent = tr.GetObject(id, OpenMode.ForWrite, false) as Entity;
                    if (ent != null)
                    {
                        ent.Erase(true);
                        erased++;
                    }
                }
                tr.Commit();
            }

            doc.Editor.Regen();
            return erased;
        }

        public static void RefreshLiveMeasurements(Document doc, IList<ReplicatedDimResultItem> items)
        {
            if (doc == null || items == null || items.Count == 0) return;
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (ReplicatedDimResultItem item in items)
                {
                    if (item.DimensionId.IsNull || item.DimensionId.IsErased) continue;
                    var dim = tr.GetObject(item.DimensionId, OpenMode.ForRead, false) as Dimension;
                    if (dim == null) continue;
                    bool isAng = dim is Point3AngularDimension;
                    double val = isAng ? dim.Measurement * (180.0 / Math.PI) : dim.Measurement;
                    item.IsAngular = isAng;
                    item.RawMeasurement = val;
                    item.MeasuredValue = val.ToString("0.###", CultureInfo.InvariantCulture);
                }
                tr.Commit();
            }
        }

        private static string ClassifyDimensionView(Dimension dim, ViewFeatureSet sec, ViewFeatureSet plan)
        {
            if (sec == null) return "Plan";
            if (plan == null) return "Section";

            Point3d refPt = GetDimensionPrimaryAnchor(dim);
            double dSec = DistanceToBox(new Point2d(refPt.X, refPt.Y), sec);
            double dPlan = DistanceToBox(new Point2d(refPt.X, refPt.Y), plan);
            return dPlan < dSec ? "Plan" : "Section";
        }

        private static Point3d GetDimensionPrimaryAnchor(Dimension dim)
        {
            if (dim is RotatedDimension rot) return rot.XLine1Point;
            if (dim is AlignedDimension aln) return aln.XLine1Point;
            if (dim is RadialDimension rad) return rad.Center;
            if (dim is DiametricDimension dia) return dia.ChordPoint;
            if (dim is Point3AngularDimension ang) return ang.CenterPoint;
            return dim.TextPosition;
        }

        private static double DistanceToBox(Point2d pt, ViewFeatureSet box)
        {
            double dx = 0.0;
            if (pt.X < box.MinX) dx = box.MinX - pt.X;
            else if (pt.X > box.MaxX) dx = pt.X - box.MaxX;

            double dy = 0.0;
            if (pt.Y < box.MinY) dy = box.MinY - pt.Y;
            else if (pt.Y > box.MaxY) dy = pt.Y - box.MaxY;

            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static MasterDimensionTemplate BuildMasterTemplate(Dimension dim, string viewKind, ViewFeatureSet features)
        {
            string dimText = dim.DimensionText ?? string.Empty;
            string varName = ExtractVariableName(dimText);
            if (string.IsNullOrWhiteSpace(varName))
                varName = "VAR_" + dim.Handle.ToString();

            var tpl = new MasterDimensionTemplate
            {
                SourceDimensionId = dim.ObjectId,
                ViewKind = viewKind,
                VariableName = varName,
                DimensionTextTemplate = dimText,
                DimensionStyleId = dim.DimensionStyle,
                Layer = dim.Layer,
                DimType = "Rotated"
            };

            if (dim is RotatedDimension rot)
            {
                tpl.DimType = "Rotated";
                tpl.Rotation = rot.Rotation;
                tpl.Anchor1 = BuildAnchorSignature(new Point2d(rot.XLine1Point.X, rot.XLine1Point.Y), features);
                tpl.Anchor2 = BuildAnchorSignature(new Point2d(rot.XLine2Point.X, rot.XLine2Point.Y), features);
                tpl.DimLineHorizontal = Math.Abs(Math.Sin(rot.Rotation)) < 0.7071;
                RecordDimLinePlacement(tpl, new Point2d(rot.DimLinePoint.X, rot.DimLinePoint.Y), features);
                return tpl;
            }

            if (dim is AlignedDimension aln)
            {
                tpl.DimType = "Aligned";
                tpl.Anchor1 = BuildAnchorSignature(new Point2d(aln.XLine1Point.X, aln.XLine1Point.Y), features);
                tpl.Anchor2 = BuildAnchorSignature(new Point2d(aln.XLine2Point.X, aln.XLine2Point.Y), features);
                double dx = Math.Abs(aln.XLine2Point.X - aln.XLine1Point.X);
                double dy = Math.Abs(aln.XLine2Point.Y - aln.XLine1Point.Y);
                tpl.DimLineHorizontal = dx >= dy;
                RecordDimLinePlacement(tpl, new Point2d(aln.DimLinePoint.X, aln.DimLinePoint.Y), features);
                return tpl;
            }

            if (dim is RadialDimension rad)
            {
                tpl.DimType = "Radial";
                tpl.LeaderLength = rad.LeaderLength;
                tpl.Anchor1 = BuildAnchorSignature(new Point2d(rad.Center.X, rad.Center.Y), features);
                tpl.Anchor2 = BuildAnchorSignature(new Point2d(rad.ChordPoint.X, rad.ChordPoint.Y), features);
                return tpl;
            }

            if (dim is DiametricDimension dia)
            {
                tpl.DimType = "Diametric";
                tpl.LeaderLength = dia.LeaderLength;
                tpl.Anchor1 = BuildAnchorSignature(new Point2d(dia.ChordPoint.X, dia.ChordPoint.Y), features);
                tpl.Anchor2 = BuildAnchorSignature(new Point2d(dia.FarChordPoint.X, dia.FarChordPoint.Y), features);
                return tpl;
            }

            if (dim is Point3AngularDimension ang)
            {
                tpl.DimType = "Angular";
                tpl.AnchorCenter = BuildAnchorSignature(new Point2d(ang.CenterPoint.X, ang.CenterPoint.Y), features);
                tpl.Anchor1 = BuildAnchorSignature(new Point2d(ang.XLine1Point.X, ang.XLine1Point.Y), features);
                tpl.Anchor2 = BuildAnchorSignature(new Point2d(ang.XLine2Point.X, ang.XLine2Point.Y), features);
                RecordDimLinePlacement(tpl, new Point2d(ang.ArcPoint.X, ang.ArcPoint.Y), features);
                return tpl;
            }

            return null;
        }

        private static string ExtractVariableName(string dimText)
        {
            if (string.IsNullOrWhiteSpace(dimText)) return string.Empty;
            Match m = VarPrefixRegex.Match(dimText);
            if (m.Success)
                return m.Groups[1].Value.Trim();

            string trimmed = dimText.Replace("<>", string.Empty).Trim(' ', '=', ':');
            if (trimmed.Length > 0 && trimmed.Length <= 18)
                return trimmed;

            return string.Empty;
        }

        private static void RecordDimLinePlacement(MasterDimensionTemplate tpl, Point2d dimPt, ViewFeatureSet box)
        {
            tpl.DimLineU = (dimPt.X - box.MinX) / box.Width;
            tpl.DimLineV = (dimPt.Y - box.MinY) / box.Height;

            if (dimPt.Y > box.MaxY)
            {
                tpl.DimLinePlacementSide = "Top";
                tpl.DimLineClearance = dimPt.Y - box.MaxY;
            }
            else if (dimPt.Y < box.MinY)
            {
                tpl.DimLinePlacementSide = "Bottom";
                tpl.DimLineClearance = box.MinY - dimPt.Y;
            }
            else if (dimPt.X < box.MinX)
            {
                tpl.DimLinePlacementSide = "Left";
                tpl.DimLineClearance = box.MinX - dimPt.X;
            }
            else if (dimPt.X > box.MaxX)
            {
                tpl.DimLinePlacementSide = "Right";
                tpl.DimLineClearance = dimPt.X - box.MaxX;
            }
            else
            {
                tpl.DimLinePlacementSide = "Inside";
                tpl.DimLineClearance = 0.0;
            }
        }

        private static DimAnchorSignature BuildAnchorSignature(Point2d pt, ViewFeatureSet box)
        {
            double tol = Math.Max(0.005, Math.Min(box.Width, box.Height) * 0.025);
            double minDim = Math.Min(box.Width, box.Height);

            var sig = new DimAnchorSignature
            {
                U = (pt.X - box.MinX) / box.Width,
                V = (pt.Y - box.MinY) / box.Height,
                AbsOffsetLeft = pt.X - box.MinX,
                AbsOffsetRight = box.MaxX - pt.X,
                AbsOffsetBottom = pt.Y - box.MinY,
                AbsOffsetTop = box.MaxY - pt.Y
            };

            // 1. Check Circle Center or Quadrant
            CircleFeature2d bestCircle = null;
            string bestCircRole = null;
            double bestCircDist = tol * 1.5;

            foreach (CircleFeature2d c in box.Circles)
            {
                double dc = pt.GetDistanceTo(c.Center);
                if (dc < bestCircDist)
                {
                    bestCircDist = dc;
                    bestCircle = c;
                    bestCircRole = "Center";
                }

                (string qName, Point2d qPt)[] quads =
                {
                    ("Top", c.Top),
                    ("Bottom", c.Bottom),
                    ("Left", c.Left),
                    ("Right", c.Right)
                };

                foreach (var q in quads)
                {
                    double dq = pt.GetDistanceTo(q.qPt);
                    if (dq < bestCircDist)
                    {
                        bestCircDist = dq;
                        bestCircle = c;
                        bestCircRole = q.qName;
                    }
                }
            }

            if (bestCircle != null)
            {
                sig.RelativeCircleRadius = bestCircle.Radius / Math.Max(1e-4, minDim);
                if (bestCircRole == "Center")
                {
                    sig.Kind = AnchorFeatureKind.CircleCenter;
                }
                else
                {
                    sig.Kind = AnchorFeatureKind.CircleQuadrant;
                    sig.QuadrantName = bestCircRole;
                }
                return sig;
            }

            // 2. Check Corner Vertex (exact snap point of lines/polylines/arcs)
            CornerFeature2d bestCorner = null;
            double bestCornerDist = tol;
            foreach (CornerFeature2d corner in box.Corners)
            {
                double d = pt.GetDistanceTo(corner.Point);
                if (d < bestCornerDist)
                {
                    bestCornerDist = d;
                    bestCorner = corner;
                }
            }

            // Check outer boundary edge first if point lies right on view bounding box extreme
            if (Math.Abs(pt.X - box.MinX) <= tol * 0.6) { sig.Kind = AnchorFeatureKind.OuterBoundaryEdge; sig.BoundarySide = "Left"; }
            else if (Math.Abs(box.MaxX - pt.X) <= tol * 0.6) { sig.Kind = AnchorFeatureKind.OuterBoundaryEdge; sig.BoundarySide = "Right"; }
            else if (Math.Abs(pt.Y - box.MinY) <= tol * 0.6) { sig.Kind = AnchorFeatureKind.OuterBoundaryEdge; sig.BoundarySide = "Bottom"; }
            else if (Math.Abs(box.MaxY - pt.Y) <= tol * 0.6) { sig.Kind = AnchorFeatureKind.OuterBoundaryEdge; sig.BoundarySide = "Top"; }

            if (bestCorner != null)
            {
                // Preserve boundary side hint if any, while prioritizing vertex snaps when internal
                if (sig.Kind != AnchorFeatureKind.OuterBoundaryEdge ||
                    Math.Abs(sig.V - 0.5) < 0.02 || Math.Abs(sig.U - 0.5) < 0.02)
                {
                    sig.Kind = AnchorFeatureKind.CornerVertex;
                    sig.CornerHasH = bestCorner.HasHorizontal;
                    sig.CornerHasV = bestCorner.HasVertical;
                    return sig;
                }
                return sig;
            }

            if (sig.Kind == AnchorFeatureKind.OuterBoundaryEdge)
                return sig;

            // 3. Symmetry Axis (0.5)
            if (Math.Abs(sig.U - 0.5) < 0.018 || Math.Abs(sig.V - 0.5) < 0.018)
            {
                sig.Kind = AnchorFeatureKind.SymmetryAxis;
                sig.IsVerticalAxis = Math.Abs(sig.U - 0.5) < 0.018;
                sig.IsHorizontalAxis = Math.Abs(sig.V - 0.5) < 0.018;
                return sig;
            }

            // 4. Segment Projection (H or V segment)
            double minSegDist = tol * 1.4;
            bool matchedSeg = false;
            foreach (Segment2d s in box.HSegments)
            {
                double d = Math.Abs(pt.Y - s.MidY);
                if (d < minSegDist && pt.X >= Math.Min(s.A.X, s.B.X) - tol && pt.X <= Math.Max(s.A.X, s.B.X) + tol)
                {
                    minSegDist = d;
                    sig.IsHorizontalAxis = true;
                    sig.IsVerticalAxis = false;
                    matchedSeg = true;
                }
            }
            foreach (Segment2d s in box.VSegments)
            {
                double d = Math.Abs(pt.X - s.MidX);
                if (d < minSegDist && pt.Y >= Math.Min(s.A.Y, s.B.Y) - tol && pt.Y <= Math.Max(s.A.Y, s.B.Y) + tol)
                {
                    minSegDist = d;
                    sig.IsVerticalAxis = true;
                    sig.IsHorizontalAxis = false;
                    matchedSeg = true;
                }
            }

            sig.Kind = matchedSeg ? AnchorFeatureKind.SegmentProjection : AnchorFeatureKind.NormalizedFallback;
            return sig;
        }

        private static Dimension CreateReplicatedDimension(
            MasterDimensionTemplate tpl,
            Dimension masterDim,
            ViewFeatureSet targetBox,
            out string confidence,
            out string note)
        {
            Point2d p1 = ResolveTargetAnchor(tpl.Anchor1, targetBox, out string c1, out string n1);
            Point2d p2 = ResolveTargetAnchor(tpl.Anchor2, targetBox, out string c2, out string n2);

            confidence = CombineConfidence(c1, c2);
            note = $"{n1} -> {n2}";

            Point2d dimPt2d = ComputeTargetDimLinePoint(tpl, p1, p2, targetBox);

            Dimension created = null;
            ObjectId dimStyle = masterDim != null ? masterDim.DimensionStyle : tpl.DimensionStyleId;
            string dimText = masterDim != null ? masterDim.DimensionText : tpl.DimensionTextTemplate;

            if (string.Equals(tpl.DimType, "Rotated", StringComparison.OrdinalIgnoreCase))
            {
                if (p1.GetDistanceTo(p2) < 1e-4)
                {
                    confidence = "Failed";
                    note = "Endpoints collapsed to same point";
                    return null;
                }

                created = new RotatedDimension(
                    tpl.Rotation,
                    new Point3d(p1.X, p1.Y, 0.0),
                    new Point3d(p2.X, p2.Y, 0.0),
                    new Point3d(dimPt2d.X, dimPt2d.Y, 0.0),
                    dimText,
                    dimStyle);
            }
            else if (string.Equals(tpl.DimType, "Aligned", StringComparison.OrdinalIgnoreCase))
            {
                if (p1.GetDistanceTo(p2) < 1e-4)
                {
                    confidence = "Failed";
                    note = "Endpoints collapsed to same point";
                    return null;
                }

                created = new AlignedDimension(
                    new Point3d(p1.X, p1.Y, 0.0),
                    new Point3d(p2.X, p2.Y, 0.0),
                    new Point3d(dimPt2d.X, dimPt2d.Y, 0.0),
                    dimText,
                    dimStyle);
            }
            else if (string.Equals(tpl.DimType, "Radial", StringComparison.OrdinalIgnoreCase))
            {
                if (p1.GetDistanceTo(p2) < 1e-4)
                {
                    confidence = "Failed";
                    note = "Zero radius resolved";
                    return null;
                }

                created = new RadialDimension(
                    new Point3d(p1.X, p1.Y, 0.0),
                    new Point3d(p2.X, p2.Y, 0.0),
                    tpl.LeaderLength,
                    dimText,
                    dimStyle);
            }
            else if (string.Equals(tpl.DimType, "Diametric", StringComparison.OrdinalIgnoreCase))
            {
                if (p1.GetDistanceTo(p2) < 1e-4)
                {
                    confidence = "Failed";
                    note = "Zero diameter resolved";
                    return null;
                }

                created = new DiametricDimension(
                    new Point3d(p1.X, p1.Y, 0.0),
                    new Point3d(p2.X, p2.Y, 0.0),
                    tpl.LeaderLength,
                    dimText,
                    dimStyle);
            }
            else if (string.Equals(tpl.DimType, "Angular", StringComparison.OrdinalIgnoreCase))
            {
                Point2d pc = ResolveTargetAnchor(tpl.AnchorCenter, targetBox, out string cc, out string nc);
                confidence = CombineConfidence(confidence, cc);
                note = $"{nc} · {note}";

                created = new Point3AngularDimension(
                    new Point3d(pc.X, pc.Y, 0.0),
                    new Point3d(p1.X, p1.Y, 0.0),
                    new Point3d(p2.X, p2.Y, 0.0),
                    new Point3d(dimPt2d.X, dimPt2d.Y, 0.0),
                    dimText,
                    dimStyle);
            }

            if (created != null && masterDim != null)
            {
                created.Layer = masterDim.Layer;
                created.ColorIndex = masterDim.ColorIndex;
            }

            return created;
        }

        private static Point2d ResolveTargetAnchor(
            DimAnchorSignature sig,
            ViewFeatureSet box,
            out string confidence,
            out string note)
        {
            if (sig == null)
            {
                confidence = "Review";
                note = "Missing signature";
                return new Point2d(box.CenterX, box.CenterY);
            }

            var guess = new Point2d(
                box.MinX + sig.U * box.Width,
                box.MinY + sig.V * box.Height);

            double minDim = Math.Min(box.Width, box.Height);
            double maxDim = Math.Max(box.Width, box.Height);

            // 1. Outer boundary extreme edge
            if (sig.Kind == AnchorFeatureKind.OuterBoundaryEdge)
            {
                double x = guess.X;
                double y = guess.Y;
                if (sig.BoundarySide == "Left") x = box.MinX;
                else if (sig.BoundarySide == "Right") x = box.MaxX;
                else if (sig.BoundarySide == "Bottom") y = box.MinY;
                else if (sig.BoundarySide == "Top") y = box.MaxY;

                // Try snapping orthogonal axis to nearest corner along that boundary
                Point2d snapped = SnapAlongEdgeToCorner(new Point2d(x, y), sig.BoundarySide, box, maxDim * 0.16, out bool hitCorner);
                confidence = "High";
                note = hitCorner ? $"{sig.BoundarySide} edge corner" : $"{sig.BoundarySide} outer edge";
                return snapped;
            }

            // 2. Circle Center or Quadrant
            if (sig.Kind == AnchorFeatureKind.CircleCenter || sig.Kind == AnchorFeatureKind.CircleQuadrant)
            {
                CircleFeature2d bestCircle = null;
                double bestScore = double.MaxValue;

                foreach (CircleFeature2d c in box.Circles)
                {
                    double cu = (c.Center.X - box.MinX) / box.Width;
                    double cv = (c.Center.Y - box.MinY) / box.Height;
                    double duv = Math.Sqrt((cu - sig.U) * (cu - sig.U) + (cv - sig.V) * (cv - sig.V));

                    double cRelR = c.Radius / Math.Max(1e-4, minDim);
                    double dr = Math.Abs(cRelR - sig.RelativeCircleRadius);

                    // For quadrant anchor, also check distance from target quadrant to guess
                    Point2d cPt = c.Center;
                    if (sig.Kind == AnchorFeatureKind.CircleQuadrant)
                    {
                        if (sig.QuadrantName == "Top") cPt = c.Top;
                        else if (sig.QuadrantName == "Bottom") cPt = c.Bottom;
                        else if (sig.QuadrantName == "Left") cPt = c.Left;
                        else if (sig.QuadrantName == "Right") cPt = c.Right;
                    }

                    double qu = (cPt.X - box.MinX) / box.Width;
                    double qv = (cPt.Y - box.MinY) / box.Height;
                    double dQuadUv = Math.Sqrt((qu - sig.U) * (qu - sig.U) + (qv - sig.V) * (qv - sig.V));

                    double score = dQuadUv * 1.4 + duv * 0.4 + dr * 0.6;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestCircle = c;
                    }
                }

                if (bestCircle != null && bestScore < 0.35)
                {
                    Point2d res = bestCircle.Center;
                    if (sig.Kind == AnchorFeatureKind.CircleQuadrant)
                    {
                        if (sig.QuadrantName == "Top") res = bestCircle.Top;
                        else if (sig.QuadrantName == "Bottom") res = bestCircle.Bottom;
                        else if (sig.QuadrantName == "Left") res = bestCircle.Left;
                        else if (sig.QuadrantName == "Right") res = bestCircle.Right;
                    }

                    confidence = bestScore < 0.16 ? "High" : "Medium";
                    note = sig.Kind == AnchorFeatureKind.CircleCenter
                        ? "Circle center"
                        : $"Circle {sig.QuadrantName} quadrant";
                    return res;
                }

                confidence = "Review";
                note = "No matching arc/circle found";
                return guess;
            }

            // 3. Symmetry Axis (centerline)
            if (sig.Kind == AnchorFeatureKind.SymmetryAxis)
            {
                double x = sig.IsVerticalAxis ? box.CenterX : guess.X;
                double y = sig.IsHorizontalAxis ? box.CenterY : guess.Y;
                confidence = "High";
                note = "Symmetry axis";
                return new Point2d(x, y);
            }

            // 4. Corner Vertex (also checks normalized vs absolute-wall-thickness hint!)
            if (sig.Kind == AnchorFeatureKind.CornerVertex)
            {
                CornerFeature2d best = null;
                double bestScore = double.MaxValue;

                // Blend normalized guess with wall-offset guess if very close to a side (<12%)
                Point2d wallHint = guess;
                if (sig.U < 0.12) wallHint = new Point2d(box.MinX + sig.AbsOffsetLeft, wallHint.Y);
                else if (sig.U > 0.88) wallHint = new Point2d(box.MaxX - sig.AbsOffsetRight, wallHint.Y);
                if (sig.V < 0.12) wallHint = new Point2d(wallHint.X, box.MinY + sig.AbsOffsetBottom);
                else if (sig.V > 0.88) wallHint = new Point2d(wallHint.X, box.MaxY - sig.AbsOffsetTop);

                foreach (CornerFeature2d corner in box.Corners)
                {
                    double cu = (corner.Point.X - box.MinX) / box.Width;
                    double cv = (corner.Point.Y - box.MinY) / box.Height;
                    double dNorm = Math.Sqrt((cu - sig.U) * (cu - sig.U) + (cv - sig.V) * (cv - sig.V));

                    double wu = (wallHint.X - box.MinX) / box.Width;
                    double wv = (wallHint.Y - box.MinY) / box.Height;
                    double dWall = Math.Sqrt((cu - wu) * (cu - wu) + (cv - wv) * (cv - wv));

                    double score = Math.Min(dNorm, dWall * 0.92);
                    if (sig.CornerHasH && !corner.HasHorizontal) score += 0.04;
                    if (sig.CornerHasV && !corner.HasVertical) score += 0.04;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = corner;
                    }
                }

                if (best != null && bestScore < 0.22)
                {
                    confidence = bestScore < 0.10 ? "High" : "Medium";
                    note = "Corner vertex";
                    return best.Point;
                }

                confidence = "Review";
                note = "Corner approximated";
                return guess;
            }

            // 5. Segment projection
            if (sig.Kind == AnchorFeatureKind.SegmentProjection)
            {
                if (sig.IsHorizontalAxis && box.HSegments.Count > 0)
                {
                    Segment2d bestH = null;
                    double bestDist = double.MaxValue;
                    foreach (Segment2d s in box.HSegments)
                    {
                        double sv = (s.MidY - box.MinY) / box.Height;
                        double d = Math.Abs(sv - sig.V);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestH = s;
                        }
                    }

                    if (bestH != null && bestDist < 0.18)
                    {
                        double clampedX = Math.Max(Math.Min(bestH.A.X, bestH.B.X), Math.Min(guess.X, Math.Max(bestH.A.X, bestH.B.X)));
                        confidence = bestDist < 0.08 ? "High" : "Medium";
                        note = "Horizontal edge";
                        return new Point2d(clampedX, bestH.MidY);
                    }
                }
                else if (sig.IsVerticalAxis && box.VSegments.Count > 0)
                {
                    Segment2d bestV = null;
                    double bestDist = double.MaxValue;
                    foreach (Segment2d s in box.VSegments)
                    {
                        double su = (s.MidX - box.MinX) / box.Width;
                        double d = Math.Abs(su - sig.U);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestV = s;
                        }
                    }

                    if (bestV != null && bestDist < 0.18)
                    {
                        double clampedY = Math.Max(Math.Min(bestV.A.Y, bestV.B.Y), Math.Min(guess.Y, Math.Max(bestV.A.Y, bestV.B.Y)));
                        confidence = bestDist < 0.08 ? "High" : "Medium";
                        note = "Vertical edge";
                        return new Point2d(bestV.MidX, clampedY);
                    }
                }
            }

            confidence = "Review";
            note = "Normalized estimate";
            return guess;
        }

        private static Point2d SnapAlongEdgeToCorner(
            Point2d edgePt,
            string boundarySide,
            ViewFeatureSet box,
            double maxSearch,
            out bool hitCorner)
        {
            hitCorner = false;
            double tol = Math.Max(0.005, Math.Min(box.Width, box.Height) * 0.02);
            CornerFeature2d best = null;
            double bestDist = maxSearch;

            foreach (CornerFeature2d c in box.Corners)
            {
                bool onSide =
                    (boundarySide == "Left" && Math.Abs(c.Point.X - box.MinX) <= tol) ||
                    (boundarySide == "Right" && Math.Abs(c.Point.X - box.MaxX) <= tol) ||
                    (boundarySide == "Bottom" && Math.Abs(c.Point.Y - box.MinY) <= tol) ||
                    (boundarySide == "Top" && Math.Abs(c.Point.Y - box.MaxY) <= tol);

                if (!onSide) continue;

                double d = edgePt.GetDistanceTo(c.Point);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }

            if (best != null)
            {
                hitCorner = true;
                return best.Point;
            }

            return edgePt;
        }

        private static Point2d ComputeTargetDimLinePoint(
            MasterDimensionTemplate tpl,
            Point2d p1,
            Point2d p2,
            ViewFeatureSet box)
        {
            double clearance = Math.Max(0.15, tpl.DimLineClearance);
            double midX = (p1.X + p2.X) * 0.5;
            double midY = (p1.Y + p2.Y) * 0.5;

            switch (tpl.DimLinePlacementSide)
            {
                case "Top":
                    return new Point2d(midX, box.MaxY + clearance);
                case "Bottom":
                    return new Point2d(midX, box.MinY - clearance);
                case "Left":
                    return new Point2d(box.MinX - clearance, midY);
                case "Right":
                    return new Point2d(box.MaxX + clearance, midY);
                default:
                    return new Point2d(box.MinX + tpl.DimLineU * box.Width, box.MinY + tpl.DimLineV * box.Height);
            }
        }

        private static string CombineConfidence(string a, string b)
        {
            if (a == "Failed" || b == "Failed") return "Failed";
            if (a == "Review" || b == "Review") return "Review";
            if (a == "Medium" || b == "Medium") return "Medium";
            return "High";
        }

        private static ViewFeatureSet ExtractViewFeatures(Transaction tr, ObjectId viewId)
        {
            if (viewId.IsNull || viewId.IsErased) return null;
            Entity root = tr.GetObject(viewId, OpenMode.ForRead, false) as Entity;
            if (root == null) return null;

            var set = new ViewFeatureSet();
            var rawPoints = new List<(Point2d Pt, bool HasH, bool HasV)>();
            bool hasExtents = false;

            try
            {
                Extents3d ext = root.GeometricExtents;
                set.MinX = ext.MinPoint.X;
                set.MinY = ext.MinPoint.Y;
                set.MaxX = ext.MaxPoint.X;
                set.MaxY = ext.MaxPoint.Y;
                hasExtents = true;
            }
            catch (System.Exception) { }

            CollectFeaturesRecursive(tr, root, Matrix3d.Identity, set, rawPoints);

            if (!hasExtents && rawPoints.Count > 0)
            {
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                foreach (var rp in rawPoints)
                {
                    if (rp.Pt.X < minX) minX = rp.Pt.X;
                    if (rp.Pt.Y < minY) minY = rp.Pt.Y;
                    if (rp.Pt.X > maxX) maxX = rp.Pt.X;
                    if (rp.Pt.Y > maxY) maxY = rp.Pt.Y;
                }
                set.MinX = minX;
                set.MinY = minY;
                set.MaxX = maxX;
                set.MaxY = maxY;
            }

            // Merge nearby duplicate vertices cleanly
            double mergeTol = Math.Max(1e-4, Math.Min(set.Width, set.Height) * 0.002);
            foreach (var rp in rawPoints)
            {
                CornerFeature2d existing = null;
                foreach (CornerFeature2d c in set.Corners)
                {
                    if (c.Point.GetDistanceTo(rp.Pt) <= mergeTol)
                    {
                        existing = c;
                        break;
                    }
                }

                if (existing != null)
                {
                    existing.HasHorizontal |= rp.HasH;
                    existing.HasVertical |= rp.HasV;
                }
                else
                {
                    set.Corners.Add(new CornerFeature2d
                    {
                        Point = rp.Pt,
                        HasHorizontal = rp.HasH,
                        HasVertical = rp.HasV
                    });
                }
            }

            return set;
        }

        private static void CollectFeaturesRecursive(
            Transaction tr,
            Entity ent,
            Matrix3d transform,
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV)> rawPoints)
        {
            if (ent == null || !ent.Visible) return;

            if (ent is BlockReference br)
            {
                Matrix3d next = transform * br.BlockTransform;
                var btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return;
                foreach (ObjectId id in btr)
                {
                    Entity sub = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    CollectFeaturesRecursive(tr, sub, next, set, rawPoints);
                }
                return;
            }

            if (ent is Line line)
            {
                Point3d p1 = line.StartPoint.TransformBy(transform);
                Point3d p2 = line.EndPoint.TransformBy(transform);
                AddSegmentFeature(new Point2d(p1.X, p1.Y), new Point2d(p2.X, p2.Y), set, rawPoints);
                return;
            }

            if (ent is Polyline pl)
            {
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    int nextIdx = (i + 1) % pl.NumberOfVertices;
                    if (!pl.Closed && i == pl.NumberOfVertices - 1) break;

                    Point3d p1 = pl.GetPoint3dAt(i).TransformBy(transform);
                    Point3d p2 = pl.GetPoint3dAt(nextIdx).TransformBy(transform);
                    AddSegmentFeature(new Point2d(p1.X, p1.Y), new Point2d(p2.X, p2.Y), set, rawPoints);
                }

                if (pl.Closed && TryFitCircle(pl, transform, out Point2d cCenter, out double cRadius))
                {
                    set.Circles.Add(new CircleFeature2d
                    {
                        Center = cCenter,
                        Radius = cRadius,
                        IsFullCircle = true
                    });
                }
                return;
            }

            if (ent is Circle circ)
            {
                Point3d c3 = circ.Center.TransformBy(transform);
                double scale = transform.GetScaleFactorsCompat();
                set.Circles.Add(new CircleFeature2d
                {
                    Center = new Point2d(c3.X, c3.Y),
                    Radius = circ.Radius * scale,
                    IsFullCircle = true
                });
                return;
            }

            if (ent is Arc arc)
            {
                Point3d c3 = arc.Center.TransformBy(transform);
                Point3d s3 = arc.StartPoint.TransformBy(transform);
                Point3d e3 = arc.EndPoint.TransformBy(transform);
                double scale = transform.GetScaleFactorsCompat();

                set.Circles.Add(new CircleFeature2d
                {
                    Center = new Point2d(c3.X, c3.Y),
                    Radius = arc.Radius * scale,
                    IsFullCircle = false
                });
                rawPoints.Add((new Point2d(s3.X, s3.Y), false, false));
                rawPoints.Add((new Point2d(e3.X, e3.Y), false, false));
                return;
            }

            if (ent is Curve curve)
            {
                try
                {
                    if (curve.Closed && TryFitCircle(curve, transform, out Point2d fitC, out double fitR))
                    {
                        set.Circles.Add(new CircleFeature2d
                        {
                            Center = fitC,
                            Radius = fitR,
                            IsFullCircle = true
                        });
                    }
                    else
                    {
                        Point3d s3 = curve.StartPoint.TransformBy(transform);
                        Point3d e3 = curve.EndPoint.TransformBy(transform);
                        rawPoints.Add((new Point2d(s3.X, s3.Y), false, false));
                        rawPoints.Add((new Point2d(e3.X, e3.Y), false, false));
                    }
                }
                catch (System.Exception) { }
            }
        }

        private static void AddSegmentFeature(
            Point2d a,
            Point2d b,
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV)> rawPoints)
        {
            double len = a.GetDistanceTo(b);
            if (len < 1e-5) return;

            double dx = Math.Abs(b.X - a.X);
            double dy = Math.Abs(b.Y - a.Y);
            bool isH = dy <= len * 0.015;
            bool isV = dx <= len * 0.015;

            var seg = new Segment2d
            {
                A = a,
                B = b,
                IsHorizontal = isH,
                IsVertical = isV,
                Length = len
            };

            if (isH) set.HSegments.Add(seg);
            if (isV) set.VSegments.Add(seg);

            rawPoints.Add((a, isH, isV));
            rawPoints.Add((b, isH, isV));
        }

        private static bool TryFitCircle(Curve curve, Matrix3d transform, out Point2d center, out double radius)
        {
            center = Point2d.Origin;
            radius = 0.0;

            try
            {
                double startP = curve.StartParam;
                double endP = curve.EndParam;
                double span = endP - startP;
                if (span <= 1e-6) return false;

                const int sampleCount = 16;
                var pts = new Point2d[sampleCount];
                double sumX = 0.0, sumY = 0.0;

                for (int i = 0; i < sampleCount; i++)
                {
                    double p = startP + span * i / sampleCount;
                    Point3d wPt = curve.GetPointAtParameter(p).TransformBy(transform);
                    pts[i] = new Point2d(wPt.X, wPt.Y);
                    sumX += wPt.X;
                    sumY += wPt.Y;
                }

                center = new Point2d(sumX / sampleCount, sumY / sampleCount);
                double sumR = 0.0;
                for (int i = 0; i < sampleCount; i++)
                    sumR += pts[i].GetDistanceTo(center);

                radius = sumR / sampleCount;
                if (radius < 1e-4) return false;

                double maxDev = Math.Max(0.004, radius * 0.025);
                for (int i = 0; i < sampleCount; i++)
                {
                    if (Math.Abs(pts[i].GetDistanceTo(center) - radius) > maxDev)
                        return false;
                }

                return true;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        private static double GetScaleFactorsCompat(this Matrix3d m)
        {
            Vector3d x = m.CoordinateSystem3d.Xaxis;
            return Math.Max(1e-6, x.Length);
        }
    }
}
