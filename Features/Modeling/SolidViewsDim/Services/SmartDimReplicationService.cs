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
            public string LayerKind = "Visible";
            public double MinX => Math.Min(A.X, B.X);
            public double MaxX => Math.Max(A.X, B.X);
            public double MinY => Math.Min(A.Y, B.Y);
            public double MaxY => Math.Max(A.Y, B.Y);
            public double MidX => (A.X + B.X) * 0.5;
            public double MidY => (A.Y + B.Y) * 0.5;
        }

        private sealed class CircleFeature2d
        {
            public Point2d Center;
            public double Radius;
            public bool IsFullCircle;
            public string LayerKind = "Visible";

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
            public bool HasAngledOrArc;
            public bool PosX;
            public bool NegX;
            public bool PosY;
            public bool NegY;
            public string LayerKind = "Visible";
        }

        private sealed class AnchorCandidate
        {
            public Point2d Point;
            public double Score;
            public string Confidence = "High";
            public string Note = string.Empty;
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

        public static SolidVariantItem GetMasterVariant(IList<SolidVariantItem> variants)
        {
            if (variants == null || variants.Count == 0) return null;
            foreach (SolidVariantItem v in variants)
            {
                if (v != null && v.IsMaster)
                    return v;
            }
            return variants[0];
        }

        public static List<SolidVariantItem> PickExistingViewsAsVariants(
            Document doc,
            IList<SolidVariantItem> existingVariants,
            string viewKind,
            bool appendAsNew = false)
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

            bool isSection = string.Equals(viewKind, "Section", StringComparison.OrdinalIgnoreCase);
            bool hasMasterAlready = false;
            foreach (SolidVariantItem v in result)
            {
                if (v.IsMaster) { hasMasterAlready = true; break; }
            }

            int startIdx = result.Count;
            if (!appendAsNew)
            {
                startIdx = result.Count;
                for (int k = 0; k < result.Count; k++)
                {
                    bool missing = isSection ? result[k].SectionViewId.IsNull : result[k].PlanViewId.IsNull;
                    if (missing)
                    {
                        startIdx = k;
                        break;
                    }
                }
            }

            for (int i = 0; i < picked.Count; i++)
            {
                int targetIdx = startIdx + i;
                if (targetIdx >= result.Count)
                {
                    bool makeMaster = !hasMasterAlready && result.Count == 0;
                    if (makeMaster) hasMasterAlready = true;

                    int newOrd = result.Count + 1;
                    result.Add(new SolidVariantItem
                    {
                        Order = newOrd,
                        VariantName = $"Size {newOrd}",
                        IsMaster = makeMaster,
                        SourceSummary = "Existing 2D View",
                        BoundsSummary = "2D Block",
                        ViewsStatus = viewKind + " Only",
                        DimStatus = makeMaster ? "Master (awaiting dims)" : "Pending"
                    });
                }

                SolidVariantItem item = result[targetIdx];
                if (isSection)
                    item.SectionViewId = picked[i].Id;
                else
                    item.PlanViewId = picked[i].Id;

                bool hasSec = !item.SectionViewId.IsNull;
                bool hasPlan = !item.PlanViewId.IsNull;
                if (hasSec && hasPlan) item.ViewsStatus = "Section + Plan";
                else if (hasSec) item.ViewsStatus = "Section Only";
                else if (hasPlan) item.ViewsStatus = "Plan Only";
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

                // First include designated Master live values in the results table for completeness & CSV batching
                SolidVariantItem master = GetMasterVariant(variants);
                if (master == null)
                {
                    tr.Commit();
                    return results;
                }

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

                for (int v = 0; v < variants.Count; v++)
                {
                    SolidVariantItem variant = variants[v];
                    if (ReferenceEquals(variant, master))
                        continue;

                    ViewFeatureSet secFeatures = !variant.SectionViewId.IsNull
                        ? ExtractViewFeatures(tr, variant.SectionViewId)
                        : null;
                    ViewFeatureSet planFeatures = !variant.PlanViewId.IsNull
                        ? ExtractViewFeatures(tr, variant.PlanViewId)
                        : null;

                    int highCount = 0;
                    int reviewCount = 0;
                    int failedCount = 0;

                    var claimedSecPairs = new List<(Point2d P1, Point2d P2)>();
                    var claimedPlanPairs = new List<(Point2d P1, Point2d P2)>();
                    var orderedResults = new ReplicatedDimResultItem[masterTemplates.Count];

                    // Solve widest/outermost dimensions first so nested concentric dimensions don't collide
                    var solveIndices = new List<int>(masterTemplates.Count);
                    for (int idx = 0; idx < masterTemplates.Count; idx++)
                        solveIndices.Add(idx);
                    solveIndices.Sort((a, b) => masterTemplates[b].ExpectedDistNorm.CompareTo(masterTemplates[a].ExpectedDistNorm));

                    foreach (int idx in solveIndices)
                    {
                        MasterDimensionTemplate tpl = masterTemplates[idx];
                        bool isPlan = string.Equals(tpl.ViewKind, "Plan", StringComparison.OrdinalIgnoreCase);
                        ViewFeatureSet target = isPlan ? planFeatures : secFeatures;
                        List<(Point2d P1, Point2d P2)> claimed = isPlan ? claimedPlanPairs : claimedSecPairs;

                        if (target == null)
                        {
                            failedCount++;
                            orderedResults[idx] = new ReplicatedDimResultItem
                            {
                                VariantOrder = variant.Order,
                                VariantName = variant.VariantName,
                                ViewKind = tpl.ViewKind,
                                VariableName = tpl.VariableName,
                                MeasuredValue = "—",
                                Confidence = "Failed",
                                MatchNote = $"Missing {tpl.ViewKind} 2D view"
                            };
                            continue;
                        }

                        var masterDim = tr.GetObject(tpl.SourceDimensionId, OpenMode.ForRead, false) as Dimension;
                        Dimension created = CreateReplicatedDimension(
                            tpl,
                            masterDim,
                            target,
                            claimed,
                            out string confidence,
                            out string note);

                        if (created == null)
                        {
                            failedCount++;
                            orderedResults[idx] = new ReplicatedDimResultItem
                            {
                                VariantOrder = variant.Order,
                                VariantName = variant.VariantName,
                                ViewKind = tpl.ViewKind,
                                VariableName = tpl.VariableName,
                                MeasuredValue = "—",
                                Confidence = "Failed",
                                MatchNote = note
                            };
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

                        orderedResults[idx] = new ReplicatedDimResultItem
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
                        };
                    }

                    for (int idx = 0; idx < orderedResults.Length; idx++)
                    {
                        if (orderedResults[idx] != null)
                            results.Add(orderedResults[idx]);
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
                var p1 = new Point2d(rot.XLine1Point.X, rot.XLine1Point.Y);
                var p2 = new Point2d(rot.XLine2Point.X, rot.XLine2Point.Y);
                tpl.DimType = "Rotated";
                tpl.Rotation = rot.Rotation;
                tpl.Anchor1 = BuildAnchorSignature(p1, features);
                tpl.Anchor2 = BuildAnchorSignature(p2, features);
                tpl.DimLineHorizontal = Math.Abs(Math.Sin(rot.Rotation)) < 0.7071;
                RecordDimLinePlacement(tpl, new Point2d(rot.DimLinePoint.X, rot.DimLinePoint.Y), features);
                RecordPairGeometry(tpl, p1, p2, features);
                return tpl;
            }

            if (dim is AlignedDimension aln)
            {
                var p1 = new Point2d(aln.XLine1Point.X, aln.XLine1Point.Y);
                var p2 = new Point2d(aln.XLine2Point.X, aln.XLine2Point.Y);
                tpl.DimType = "Aligned";
                tpl.Anchor1 = BuildAnchorSignature(p1, features);
                tpl.Anchor2 = BuildAnchorSignature(p2, features);
                double dx = Math.Abs(p2.X - p1.X);
                double dy = Math.Abs(p2.Y - p1.Y);
                tpl.DimLineHorizontal = dx >= dy;
                RecordDimLinePlacement(tpl, new Point2d(aln.DimLinePoint.X, aln.DimLinePoint.Y), features);
                RecordPairGeometry(tpl, p1, p2, features);
                return tpl;
            }

            if (dim is RadialDimension rad)
            {
                var p1 = new Point2d(rad.Center.X, rad.Center.Y);
                var p2 = new Point2d(rad.ChordPoint.X, rad.ChordPoint.Y);
                tpl.DimType = "Radial";
                tpl.LeaderLength = rad.LeaderLength;
                tpl.Anchor1 = BuildAnchorSignature(p1, features);
                tpl.Anchor2 = BuildAnchorSignature(p2, features);
                RecordPairGeometry(tpl, p1, p2, features);
                return tpl;
            }

            if (dim is DiametricDimension dia)
            {
                var p1 = new Point2d(dia.ChordPoint.X, dia.ChordPoint.Y);
                var p2 = new Point2d(dia.FarChordPoint.X, dia.FarChordPoint.Y);
                tpl.DimType = "Diametric";
                tpl.LeaderLength = dia.LeaderLength;
                tpl.Anchor1 = BuildAnchorSignature(p1, features);
                tpl.Anchor2 = BuildAnchorSignature(p2, features);
                RecordPairGeometry(tpl, p1, p2, features);
                return tpl;
            }

            if (dim is Point3AngularDimension ang)
            {
                var p1 = new Point2d(ang.XLine1Point.X, ang.XLine1Point.Y);
                var p2 = new Point2d(ang.XLine2Point.X, ang.XLine2Point.Y);
                tpl.DimType = "Angular";
                tpl.AnchorCenter = BuildAnchorSignature(new Point2d(ang.CenterPoint.X, ang.CenterPoint.Y), features);
                tpl.Anchor1 = BuildAnchorSignature(p1, features);
                tpl.Anchor2 = BuildAnchorSignature(p2, features);
                RecordDimLinePlacement(tpl, new Point2d(ang.ArcPoint.X, ang.ArcPoint.Y), features);
                RecordPairGeometry(tpl, p1, p2, features);
                return tpl;
            }

            return null;
        }

        private static void RecordPairGeometry(MasterDimensionTemplate tpl, Point2d p1, Point2d p2, ViewFeatureSet box)
        {
            double tol = Math.Max(1e-3, Math.Min(box.Width, box.Height) * 0.008);
            double diag = Math.Max(1e-4, Math.Sqrt(box.Width * box.Width + box.Height * box.Height));
            tpl.ExpectedDxNorm = (p2.X - p1.X) / box.Width;
            tpl.ExpectedDyNorm = (p2.Y - p1.Y) / box.Height;
            tpl.ExpectedDistNorm = p1.GetDistanceTo(p2) / diag;
            tpl.SameXLine = Math.Abs(p2.X - p1.X) <= tol;
            tpl.SameYLine = Math.Abs(p2.Y - p1.Y) <= tol;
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

        private static int GetLayerPriority(string layerKind)
        {
            if (string.Equals(layerKind, "Cut", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(layerKind, "Hidden", StringComparison.OrdinalIgnoreCase)) return 0;
            return 1;
        }

        private static string GetEntityLayerKind(Entity ent, string inheritedKind = "Visible")
        {
            if (ent == null) return inheritedKind;
            string layer = ent.Layer ?? string.Empty;
            if (string.Equals(layer, "0", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(inheritedKind))
                return inheritedKind;

            if (layer.IndexOf("CUT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                layer.IndexOf("BOUNDARY", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Cut";

            string lt = ent.Linetype ?? string.Empty;
            if (layer.IndexOf("HID", StringComparison.OrdinalIgnoreCase) >= 0 ||
                layer.IndexOf("DASH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                lt.IndexOf("HID", StringComparison.OrdinalIgnoreCase) >= 0 ||
                lt.IndexOf("DASH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                lt.IndexOf("ISO", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Hidden";

            if (layer.IndexOf("VISIBLE", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Visible";

            return inheritedKind;
        }

        private static DimAnchorSignature BuildAnchorSignature(Point2d pt, ViewFeatureSet box)
        {
            double minDim = Math.Min(box.Width, box.Height);
            double exactTol = Math.Max(1e-3, minDim * 0.004);
            double looseTol = Math.Max(0.008, minDim * 0.022);
            double edgeTol = Math.Max(1e-3, minDim * 0.006);

            var sig = new DimAnchorSignature
            {
                U = (pt.X - box.MinX) / box.Width,
                V = (pt.Y - box.MinY) / box.Height,
                AbsOffsetLeft = pt.X - box.MinX,
                AbsOffsetRight = box.MaxX - pt.X,
                AbsOffsetBottom = pt.Y - box.MinY,
                AbsOffsetTop = box.MaxY - pt.Y
            };

            if (Math.Abs(pt.X - box.MinX) <= edgeTol) sig.BoundarySide = "Left";
            else if (Math.Abs(box.MaxX - pt.X) <= edgeTol) sig.BoundarySide = "Right";
            else if (Math.Abs(pt.Y - box.MinY) <= edgeTol) sig.BoundarySide = "Bottom";
            else if (Math.Abs(box.MaxY - pt.Y) <= edgeTol) sig.BoundarySide = "Top";

            double[] tolerances = { exactTol, looseTol };
            foreach (double tol in tolerances)
            {
                // 1. Circle Center
                if (TryFindCircleMatch(pt, box, tol, centerOnly: true, out CircleFeature2d cCenter, out string cRole))
                {
                    sig.Kind = AnchorFeatureKind.CircleCenter;
                    sig.FeatureLayerKind = cCenter.LayerKind;
                    sig.RelativeCircleRadius = cCenter.Radius / Math.Max(1e-4, minDim);
                    return sig;
                }

                // 2. Corner Vertex (preserving BoundarySide as hint instead of discarding corner topology)
                if (TryFindCornerMatch(pt, box, tol, out CornerFeature2d corner))
                {
                    sig.Kind = AnchorFeatureKind.CornerVertex;
                    sig.FeatureLayerKind = corner.LayerKind;
                    sig.CornerHasH = corner.HasHorizontal;
                    sig.CornerHasV = corner.HasVertical;
                    sig.CornerPosX = corner.PosX;
                    sig.CornerNegX = corner.NegX;
                    sig.CornerPosY = corner.PosY;
                    sig.CornerNegY = corner.NegY;

                    ComputeCornerBandRanks(
                        corner,
                        box,
                        out int rankX,
                        out int countX,
                        out int rankY,
                        out int countY);
                    sig.RankAlongXBand = rankX;
                    sig.CountInXBand = countX;
                    sig.RankAlongYBand = rankY;
                    sig.CountInYBand = countY;
                    return sig;
                }

                // 3. Circle Quadrant
                if (TryFindCircleMatch(pt, box, tol * 1.15, centerOnly: false, out CircleFeature2d cQuad, out string quadName))
                {
                    sig.Kind = AnchorFeatureKind.CircleQuadrant;
                    sig.FeatureLayerKind = cQuad.LayerKind;
                    sig.QuadrantName = quadName;
                    sig.RelativeCircleRadius = cQuad.Radius / Math.Max(1e-4, minDim);
                    return sig;
                }

                // 4. Segment Projection (H or V segment)
                if (TryFindSegmentMatch(pt, box, tol * 1.25, out Segment2d bestSeg, out bool isH))
                {
                    sig.Kind = AnchorFeatureKind.SegmentProjection;
                    sig.FeatureLayerKind = bestSeg.LayerKind;
                    sig.IsHorizontalAxis = isH;
                    sig.IsVerticalAxis = !isH;
                    if (isH)
                    {
                        sig.SegSpanStartNorm = (bestSeg.MinX - box.MinX) / box.Width;
                        sig.SegSpanEndNorm = (bestSeg.MaxX - box.MinX) / box.Width;
                        ComputeSegmentBandRank(true, bestSeg, pt.X, box, out int rank, out int count);
                        sig.SegBandRank = rank;
                        sig.SegBandCount = count;
                    }
                    else
                    {
                        sig.SegSpanStartNorm = (bestSeg.MinY - box.MinY) / box.Height;
                        sig.SegSpanEndNorm = (bestSeg.MaxY - box.MinY) / box.Height;
                        ComputeSegmentBandRank(false, bestSeg, pt.Y, box, out int rank, out int count);
                        sig.SegBandRank = rank;
                        sig.SegBandCount = count;
                    }
                    return sig;
                }
            }

            if (!string.IsNullOrEmpty(sig.BoundarySide))
            {
                sig.Kind = AnchorFeatureKind.OuterBoundaryEdge;
                return sig;
            }

            // 5. Symmetry Axis (0.5)
            if (Math.Abs(sig.U - 0.5) < 0.018 || Math.Abs(sig.V - 0.5) < 0.018)
            {
                sig.Kind = AnchorFeatureKind.SymmetryAxis;
                sig.IsVerticalAxis = Math.Abs(sig.U - 0.5) < 0.018;
                sig.IsHorizontalAxis = Math.Abs(sig.V - 0.5) < 0.018;
                return sig;
            }

            sig.Kind = AnchorFeatureKind.NormalizedFallback;
            return sig;
        }

        private static bool TryFindCircleMatch(
            Point2d pt,
            ViewFeatureSet box,
            double tol,
            bool centerOnly,
            out CircleFeature2d bestCircle,
            out string bestRole)
        {
            bestCircle = null;
            bestRole = null;
            double bestScore = double.MaxValue;

            foreach (CircleFeature2d c in box.Circles)
            {
                int prio = GetLayerPriority(c.LayerKind);
                double dc = pt.GetDistanceTo(c.Center);
                if (dc <= tol)
                {
                    double score = dc - prio * (tol * 0.05);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestCircle = c;
                        bestRole = "Center";
                    }
                }

                if (centerOnly) continue;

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
                    if (dq <= tol)
                    {
                        double score = dq - prio * (tol * 0.05);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestCircle = c;
                            bestRole = q.qName;
                        }
                    }
                }
            }

            return bestCircle != null;
        }

        private static bool TryFindCornerMatch(
            Point2d pt,
            ViewFeatureSet box,
            double tol,
            out CornerFeature2d bestCorner)
        {
            bestCorner = null;
            double bestScore = double.MaxValue;

            foreach (CornerFeature2d corner in box.Corners)
            {
                double d = pt.GetDistanceTo(corner.Point);
                if (d > tol) continue;

                int prio = GetLayerPriority(corner.LayerKind);
                double score = d - prio * (tol * 0.12);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCorner = corner;
                }
            }

            return bestCorner != null;
        }

        private static bool TryFindSegmentMatch(
            Point2d pt,
            ViewFeatureSet box,
            double tol,
            out Segment2d bestSeg,
            out bool isHorizontal)
        {
            bestSeg = null;
            isHorizontal = true;
            double bestScore = double.MaxValue;

            foreach (Segment2d s in box.HSegments)
            {
                double d = Math.Abs(pt.Y - s.MidY);
                if (d > tol) continue;
                if (pt.X < s.MinX - tol || pt.X > s.MaxX + tol) continue;

                int prio = GetLayerPriority(s.LayerKind);
                double score = d - prio * (tol * 0.20);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestSeg = s;
                    isHorizontal = true;
                }
            }

            foreach (Segment2d s in box.VSegments)
            {
                double d = Math.Abs(pt.X - s.MidX);
                if (d > tol) continue;
                if (pt.Y < s.MinY - tol || pt.Y > s.MaxY + tol) continue;

                int prio = GetLayerPriority(s.LayerKind);
                double score = d - prio * (tol * 0.20);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestSeg = s;
                    isHorizontal = false;
                }
            }

            return bestSeg != null;
        }

        private static void ComputeCornerBandRanks(
            CornerFeature2d target,
            ViewFeatureSet box,
            out int rankX,
            out int countX,
            out int rankY,
            out int countY)
        {
            rankX = -1;
            countX = 0;
            rankY = -1;
            countY = 0;
            if (target == null || box == null) return;

            bool targetHidden = string.Equals(target.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
            double bandTolX = Math.Max(1e-3, box.Width * 0.008);
            double bandTolY = Math.Max(1e-3, box.Height * 0.008);

            var xBand = new List<CornerFeature2d>();
            var yBand = new List<CornerFeature2d>();

            foreach (CornerFeature2d c in box.Corners)
            {
                bool cHidden = string.Equals(c.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                if (targetHidden != cHidden) continue;

                if (Math.Abs(c.Point.X - target.Point.X) <= bandTolX)
                    xBand.Add(c);
                if (Math.Abs(c.Point.Y - target.Point.Y) <= bandTolY)
                    yBand.Add(c);
            }

            xBand.Sort((a, b) => b.Point.Y.CompareTo(a.Point.Y)); // Top -> Bottom
            countX = xBand.Count;
            for (int i = 0; i < xBand.Count; i++)
            {
                if (ReferenceEquals(xBand[i], target) || xBand[i].Point.GetDistanceTo(target.Point) < 1e-5)
                {
                    rankX = i;
                    break;
                }
            }

            yBand.Sort((a, b) => a.Point.X.CompareTo(b.Point.X)); // Left -> Right
            countY = yBand.Count;
            for (int i = 0; i < yBand.Count; i++)
            {
                if (ReferenceEquals(yBand[i], target) || yBand[i].Point.GetDistanceTo(target.Point) < 1e-5)
                {
                    rankY = i;
                    break;
                }
            }
        }

        private static void ComputeSegmentBandRank(
            bool isH,
            Segment2d target,
            double refCoord,
            ViewFeatureSet box,
            out int rank,
            out int count)
        {
            rank = -1;
            count = 0;
            if (target == null || box == null) return;

            bool targetHidden = string.Equals(target.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
            double spanTol = Math.Max(1e-3, (isH ? box.Width : box.Height) * 0.01);
            double dupTol = Math.Max(1e-3, (isH ? box.Height : box.Width) * 0.004);

            var list = new List<double>();
            var source = isH ? box.HSegments : box.VSegments;
            foreach (Segment2d s in source)
            {
                bool sHidden = string.Equals(s.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                if (targetHidden != sHidden) continue;

                bool covers = isH
                    ? (refCoord >= s.MinX - spanTol && refCoord <= s.MaxX + spanTol)
                    : (refCoord >= s.MinY - spanTol && refCoord <= s.MaxY + spanTol);
                if (!covers) continue;

                double coord = isH ? s.MidY : s.MidX;
                bool dup = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (Math.Abs(list[i] - coord) <= dupTol)
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup) list.Add(coord);
            }

            if (isH) list.Sort((a, b) => b.CompareTo(a)); // Top -> Bottom
            else list.Sort(); // Left -> Right

            count = list.Count;
            double targetCoord = isH ? target.MidY : target.MidX;
            double bestD = double.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                double d = Math.Abs(list[i] - targetCoord);
                if (d < bestD)
                {
                    bestD = d;
                    rank = i;
                }
            }
        }

        private static Dimension CreateReplicatedDimension(
            MasterDimensionTemplate tpl,
            Dimension masterDim,
            ViewFeatureSet targetBox,
            List<(Point2d P1, Point2d P2)> claimedPairs,
            out string confidence,
            out string note)
        {
            SolveDimensionPair(tpl, masterDim, targetBox, claimedPairs, out Point2d p1, out Point2d p2, out confidence, out note);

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

            if (created != null && claimedPairs != null)
                claimedPairs.Add((p1, p2));

            return created;
        }

        private static void SolveDimensionPair(
            MasterDimensionTemplate tpl,
            Dimension masterDim,
            ViewFeatureSet box,
            List<(Point2d P1, Point2d P2)> claimedPairs,
            out Point2d bestP1,
            out Point2d bestP2,
            out string confidence,
            out string note)
        {
            List<AnchorCandidate> cands1 = ResolveAnchorCandidates(tpl.Anchor1, box, 8);
            List<AnchorCandidate> cands2 = ResolveAnchorCandidates(tpl.Anchor2, box, 8);

            double minDim = Math.Min(box.Width, box.Height);
            double diag = Math.Max(1e-4, Math.Sqrt(box.Width * box.Width + box.Height * box.Height));
            double collapseTol = Math.Max(1e-4, minDim * 0.002);
            double alignTol = Math.Max(1e-3, minDim * 0.01);
            bool enforceAxis = string.Equals(tpl.DimType, "Rotated", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(tpl.DimType, "Aligned", StringComparison.OrdinalIgnoreCase);

            AnchorCandidate best1 = cands1[0];
            AnchorCandidate best2 = cands2[0];
            double bestPairScore = double.MaxValue;
            double bestPairPenalty = 0.0;

            foreach (AnchorCandidate a in cands1)
            {
                foreach (AnchorCandidate b in cands2)
                {
                    double dist = a.Point.GetDistanceTo(b.Point);
                    if (dist < collapseTol && (tpl.ExpectedDistNorm > 1e-4 || (masterDim != null && masterDim.Measurement > 1e-3)))
                        continue;

                    double penalty = 0.0;

                    if (enforceAxis)
                    {
                        if (tpl.SameXLine)
                        {
                            double dx = Math.Abs(b.Point.X - a.Point.X);
                            if (dx > alignTol)
                                penalty += 0.45 * Math.Min(1.0, dx / Math.Max(1e-3, box.Width * 0.15));
                        }
                        if (tpl.SameYLine)
                        {
                            double dy = Math.Abs(b.Point.Y - a.Point.Y);
                            if (dy > alignTol)
                                penalty += 0.45 * Math.Min(1.0, dy / Math.Max(1e-3, box.Height * 0.15));
                        }

                        if (tpl.ExpectedDxNorm > 0.02 && b.Point.X <= a.Point.X + 1e-4) penalty += 0.50;
                        else if (tpl.ExpectedDxNorm < -0.02 && b.Point.X >= a.Point.X - 1e-4) penalty += 0.50;

                        if (tpl.ExpectedDyNorm > 0.02 && b.Point.Y <= a.Point.Y + 1e-4) penalty += 0.50;
                        else if (tpl.ExpectedDyNorm < -0.02 && b.Point.Y >= a.Point.Y - 1e-4) penalty += 0.50;
                    }

                    if (tpl.ExpectedDistNorm > 1e-3)
                    {
                        double tDistNorm = dist / diag;
                        double ratio = tDistNorm / tpl.ExpectedDistNorm;
                        if (ratio < 0.40 || ratio > 2.50)
                            penalty += 0.25 * Math.Min(2.0, Math.Abs(Math.Log(Math.Max(0.05, ratio))));
                    }

                    if (claimedPairs != null)
                    {
                        foreach (var cp in claimedPairs)
                        {
                            bool sameOrder = a.Point.GetDistanceTo(cp.P1) <= collapseTol && b.Point.GetDistanceTo(cp.P2) <= collapseTol;
                            bool revOrder = a.Point.GetDistanceTo(cp.P2) <= collapseTol && b.Point.GetDistanceTo(cp.P1) <= collapseTol;
                            if (sameOrder || revOrder)
                            {
                                penalty += 0.55;
                                break;
                            }
                        }
                    }

                    double totalScore = a.Score + b.Score + penalty;
                    if (totalScore < bestPairScore)
                    {
                        bestPairScore = totalScore;
                        bestPairPenalty = penalty;
                        best1 = a;
                        best2 = b;
                    }
                }
            }

            bestP1 = best1.Point;
            bestP2 = best2.Point;

            confidence = CombineConfidence(best1.Confidence, best2.Confidence);
            if (bestPairPenalty > 0.30)
                confidence = "Review";
            else if (bestPairPenalty > 0.12 && confidence == "High")
                confidence = "Medium";

            note = $"{best1.Note} -> {best2.Note}";
        }

        private static Point2d ResolveTargetAnchor(
            DimAnchorSignature sig,
            ViewFeatureSet box,
            out string confidence,
            out string note,
            Point2d? excludePoint = null)
        {
            List<AnchorCandidate> cands = ResolveAnchorCandidates(sig, box, 4, excludePoint);
            confidence = cands[0].Confidence;
            note = cands[0].Note;
            return cands[0].Point;
        }

        private static List<AnchorCandidate> ResolveAnchorCandidates(
            DimAnchorSignature sig,
            ViewFeatureSet box,
            int maxCount,
            Point2d? excludePoint = null)
        {
            var candidates = new List<AnchorCandidate>();

            if (sig == null)
            {
                candidates.Add(new AnchorCandidate
                {
                    Point = new Point2d(box.CenterX, box.CenterY),
                    Score = 1.0,
                    Confidence = "Review",
                    Note = "Missing signature"
                });
                return candidates;
            }

            var guess = new Point2d(
                box.MinX + sig.U * box.Width,
                box.MinY + sig.V * box.Height);

            double minDim = Math.Min(box.Width, box.Height);
            double maxDim = Math.Max(box.Width, box.Height);
            double excludeTol = Math.Max(1e-4, minDim * 0.002);

            Point2d wallHint = guess;
            if (sig.U < 0.14) wallHint = new Point2d(box.MinX + sig.AbsOffsetLeft, wallHint.Y);
            else if (sig.U > 0.86) wallHint = new Point2d(box.MaxX - sig.AbsOffsetRight, wallHint.Y);
            if (sig.V < 0.14) wallHint = new Point2d(wallHint.X, box.MinY + sig.AbsOffsetBottom);
            else if (sig.V > 0.86) wallHint = new Point2d(wallHint.X, box.MaxY - sig.AbsOffsetTop);

            // 1. Outer boundary extreme edge
            if (sig.Kind == AnchorFeatureKind.OuterBoundaryEdge)
            {
                double x = guess.X;
                double y = guess.Y;
                if (sig.BoundarySide == "Left") x = box.MinX;
                else if (sig.BoundarySide == "Right") x = box.MaxX;
                else if (sig.BoundarySide == "Bottom") y = box.MinY;
                else if (sig.BoundarySide == "Top") y = box.MaxY;

                Point2d snapped = SnapAlongEdgeToCorner(new Point2d(x, y), sig.BoundarySide, box, maxDim * 0.16, out bool hitCorner, excludePoint);
                candidates.Add(new AnchorCandidate
                {
                    Point = snapped,
                    Score = hitCorner ? 0.02 : 0.08,
                    Confidence = "High",
                    Note = hitCorner ? $"{sig.BoundarySide} edge corner" : $"{sig.BoundarySide} outer edge"
                });
                return candidates;
            }

            // 2. Circle Center or Quadrant
            if (sig.Kind == AnchorFeatureKind.CircleCenter || sig.Kind == AnchorFeatureKind.CircleQuadrant)
            {
                bool sigHidden = string.Equals(sig.FeatureLayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);

                foreach (CircleFeature2d c in box.Circles)
                {
                    Point2d cPt = c.Center;
                    if (sig.Kind == AnchorFeatureKind.CircleQuadrant)
                    {
                        if (sig.QuadrantName == "Top") cPt = c.Top;
                        else if (sig.QuadrantName == "Bottom") cPt = c.Bottom;
                        else if (sig.QuadrantName == "Left") cPt = c.Left;
                        else if (sig.QuadrantName == "Right") cPt = c.Right;
                    }

                    if (excludePoint.HasValue && cPt.GetDistanceTo(excludePoint.Value) <= excludeTol)
                        continue;

                    double cu = (c.Center.X - box.MinX) / box.Width;
                    double cv = (c.Center.Y - box.MinY) / box.Height;
                    double duv = Math.Sqrt((cu - sig.U) * (cu - sig.U) + (cv - sig.V) * (cv - sig.V));

                    double cRelR = c.Radius / Math.Max(1e-4, minDim);
                    double dr = Math.Abs(cRelR - sig.RelativeCircleRadius);

                    double qu = (cPt.X - box.MinX) / box.Width;
                    double qv = (cPt.Y - box.MinY) / box.Height;
                    double dQuadUv = Math.Sqrt((qu - sig.U) * (qu - sig.U) + (qv - sig.V) * (qv - sig.V));

                    double score = dQuadUv * 1.4 + duv * 0.4 + dr * 0.6;
                    bool cHidden = string.Equals(c.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                    if (sigHidden != cHidden) score += 0.18;

                    if (score < 0.48)
                    {
                        candidates.Add(new AnchorCandidate
                        {
                            Point = cPt,
                            Score = score,
                            Confidence = score < 0.18 ? "High" : (score < 0.36 ? "Medium" : "Review"),
                            Note = sig.Kind == AnchorFeatureKind.CircleCenter
                                ? "Circle center"
                                : $"Circle {sig.QuadrantName} quadrant"
                        });
                    }
                }

                if (candidates.Count > 0)
                {
                    candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
                    if (candidates.Count > maxCount)
                        candidates.RemoveRange(maxCount, candidates.Count - maxCount);
                    return candidates;
                }

                candidates.Add(new AnchorCandidate
                {
                    Point = guess,
                    Score = 0.85,
                    Confidence = "Review",
                    Note = "No matching arc/circle found"
                });
                return candidates;
            }

            // 3. Symmetry Axis (centerline)
            if (sig.Kind == AnchorFeatureKind.SymmetryAxis)
            {
                double x = sig.IsVerticalAxis ? box.CenterX : guess.X;
                double y = sig.IsHorizontalAxis ? box.CenterY : guess.Y;
                candidates.Add(new AnchorCandidate
                {
                    Point = new Point2d(x, y),
                    Score = 0.03,
                    Confidence = "High",
                    Note = "Symmetry axis"
                });
                return candidates;
            }

            // 4. Corner Vertex (topological 4-way rays + layer priority + X/Y band rank + wall offset hint)
            if (sig.Kind == AnchorFeatureKind.CornerVertex)
            {
                bool sigHidden = string.Equals(sig.FeatureLayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                bool sigHasRays = sig.CornerPosX || sig.CornerNegX || sig.CornerPosY || sig.CornerNegY;
                double edgeTol = Math.Max(1e-3, minDim * 0.008);

                foreach (CornerFeature2d corner in box.Corners)
                {
                    if (excludePoint.HasValue && corner.Point.GetDistanceTo(excludePoint.Value) <= excludeTol)
                        continue;

                    double cu = (corner.Point.X - box.MinX) / box.Width;
                    double cv = (corner.Point.Y - box.MinY) / box.Height;
                    double dNorm = Math.Sqrt((cu - sig.U) * (cu - sig.U) + (cv - sig.V) * (cv - sig.V));

                    double wu = (wallHint.X - box.MinX) / box.Width;
                    double wv = (wallHint.Y - box.MinY) / box.Height;
                    double dWall = Math.Sqrt((cu - wu) * (cu - wu) + (cv - wv) * (cv - wv));

                    double score = Math.Min(dNorm, dWall * 0.92);

                    bool cHidden = string.Equals(corner.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                    if (!sigHidden && cHidden) score += 0.28;
                    else if (sigHidden && !cHidden) score += 0.20;
                    else if (!string.Equals(sig.FeatureLayerKind, corner.LayerKind, StringComparison.OrdinalIgnoreCase)) score += 0.05;

                    if (sigHasRays && (corner.PosX || corner.NegX || corner.PosY || corner.NegY))
                    {
                        if (sig.CornerPosX != corner.PosX) score += 0.13;
                        if (sig.CornerNegX != corner.NegX) score += 0.13;
                        if (sig.CornerPosY != corner.PosY) score += 0.13;
                        if (sig.CornerNegY != corner.NegY) score += 0.13;
                    }
                    else
                    {
                        if (sig.CornerHasH && !corner.HasHorizontal) score += 0.08;
                        if (sig.CornerHasV && !corner.HasVertical) score += 0.08;
                    }

                    if (!string.IsNullOrEmpty(sig.BoundarySide))
                    {
                        bool onExpectedSide =
                            (sig.BoundarySide == "Left" && Math.Abs(corner.Point.X - box.MinX) <= edgeTol) ||
                            (sig.BoundarySide == "Right" && Math.Abs(box.MaxX - corner.Point.X) <= edgeTol) ||
                            (sig.BoundarySide == "Bottom" && Math.Abs(corner.Point.Y - box.MinY) <= edgeTol) ||
                            (sig.BoundarySide == "Top" && Math.Abs(box.MaxY - corner.Point.Y) <= edgeTol);

                        if (!onExpectedSide) score += 0.25;
                    }

                    if (sig.CountInXBand >= 2 || sig.CountInYBand >= 2)
                    {
                        ComputeCornerBandRanks(corner, box, out int tRankX, out int tCountX, out int tRankY, out int tCountY);
                        if (sig.CountInXBand >= 2 && tCountX == sig.CountInXBand)
                            score += (tRankX == sig.RankAlongXBand) ? -0.08 : 0.14;
                        if (sig.CountInYBand >= 2 && tCountY == sig.CountInYBand)
                            score += (tRankY == sig.RankAlongYBand) ? -0.08 : 0.14;
                    }

                    if (score < 0.55)
                    {
                        candidates.Add(new AnchorCandidate
                        {
                            Point = corner.Point,
                            Score = score,
                            Confidence = score < 0.14 ? "High" : (score < 0.34 ? "Medium" : "Review"),
                            Note = "Corner vertex"
                        });
                    }
                }

                if (candidates.Count > 0)
                {
                    candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
                    if (candidates.Count > maxCount)
                        candidates.RemoveRange(maxCount, candidates.Count - maxCount);
                    return candidates;
                }

                candidates.Add(new AnchorCandidate
                {
                    Point = guess,
                    Score = 0.85,
                    Confidence = "Review",
                    Note = "Corner approximated"
                });
                return candidates;
            }

            // 5. Segment projection (layer priority + X/Y span coverage + band rank)
            if (sig.Kind == AnchorFeatureKind.SegmentProjection)
            {
                bool sigHidden = string.Equals(sig.FeatureLayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);

                if (sig.IsHorizontalAxis && box.HSegments.Count > 0)
                {
                    double spanTol = Math.Max(0.01, box.Width * 0.03);
                    double refX = (sig.U < 0.14 || sig.U > 0.86) ? wallHint.X : guess.X;

                    foreach (Segment2d s in box.HSegments)
                    {
                        double sv = (s.MidY - box.MinY) / box.Height;
                        double wv = (wallHint.Y - box.MinY) / box.Height;
                        double score = Math.Min(Math.Abs(sv - sig.V), Math.Abs(sv - wv) * 0.94);

                        if (refX < s.MinX - spanTol || refX > s.MaxX + spanTol)
                            score += 0.30;

                        double sStartU = (s.MinX - box.MinX) / box.Width;
                        double sEndU = (s.MaxX - box.MinX) / box.Width;
                        double overlap = Math.Max(0.0, Math.Min(sEndU, sig.SegSpanEndNorm) - Math.Max(sStartU, sig.SegSpanStartNorm));
                        double expectedSpan = Math.Max(1e-4, sig.SegSpanEndNorm - sig.SegSpanStartNorm);
                        score += (1.0 - Math.Min(1.0, overlap / expectedSpan)) * 0.08;

                        bool sHidden = string.Equals(s.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                        if (!sigHidden && sHidden) score += 0.35;
                        else if (sigHidden && !sHidden) score += 0.25;
                        else if (!string.Equals(sig.FeatureLayerKind, s.LayerKind, StringComparison.OrdinalIgnoreCase)) score += 0.08;

                        if (sig.SegBandCount >= 2 && refX >= s.MinX - spanTol && refX <= s.MaxX + spanTol)
                        {
                            ComputeSegmentBandRank(true, s, refX, box, out int tRank, out int tCount);
                            if (tCount == sig.SegBandCount)
                                score += (tRank == sig.SegBandRank) ? -0.08 : 0.14;
                        }

                        if (excludePoint.HasValue && Math.Abs(s.MidY - excludePoint.Value.Y) <= excludeTol)
                            score += 0.25;

                        if (score < 0.45)
                        {
                            double clampedX = Math.Max(s.MinX, Math.Min(refX, s.MaxX));
                            candidates.Add(new AnchorCandidate
                            {
                                Point = new Point2d(clampedX, s.MidY),
                                Score = score,
                                Confidence = score < 0.12 ? "High" : (score < 0.30 ? "Medium" : "Review"),
                                Note = $"{s.LayerKind} horizontal edge"
                            });
                        }
                    }
                }
                else if (sig.IsVerticalAxis && box.VSegments.Count > 0)
                {
                    double spanTol = Math.Max(0.01, box.Height * 0.03);
                    double refY = (sig.V < 0.14 || sig.V > 0.86) ? wallHint.Y : guess.Y;

                    foreach (Segment2d s in box.VSegments)
                    {
                        double su = (s.MidX - box.MinX) / box.Width;
                        double wu = (wallHint.X - box.MinX) / box.Width;
                        double score = Math.Min(Math.Abs(su - sig.U), Math.Abs(su - wu) * 0.94);

                        if (refY < s.MinY - spanTol || refY > s.MaxY + spanTol)
                            score += 0.30;

                        double sStartV = (s.MinY - box.MinY) / box.Height;
                        double sEndV = (s.MaxY - box.MinY) / box.Height;
                        double overlap = Math.Max(0.0, Math.Min(sEndV, sig.SegSpanEndNorm) - Math.Max(sStartV, sig.SegSpanStartNorm));
                        double expectedSpan = Math.Max(1e-4, sig.SegSpanEndNorm - sig.SegSpanStartNorm);
                        score += (1.0 - Math.Min(1.0, overlap / expectedSpan)) * 0.08;

                        bool sHidden = string.Equals(s.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                        if (!sigHidden && sHidden) score += 0.35;
                        else if (sigHidden && !sHidden) score += 0.25;
                        else if (!string.Equals(sig.FeatureLayerKind, s.LayerKind, StringComparison.OrdinalIgnoreCase)) score += 0.08;

                        if (sig.SegBandCount >= 2 && refY >= s.MinY - spanTol && refY <= s.MaxY + spanTol)
                        {
                            ComputeSegmentBandRank(false, s, refY, box, out int tRank, out int tCount);
                            if (tCount == sig.SegBandCount)
                                score += (tRank == sig.SegBandRank) ? -0.08 : 0.14;
                        }

                        if (excludePoint.HasValue && Math.Abs(s.MidX - excludePoint.Value.X) <= excludeTol)
                            score += 0.25;

                        if (score < 0.45)
                        {
                            double clampedY = Math.Max(s.MinY, Math.Min(refY, s.MaxY));
                            candidates.Add(new AnchorCandidate
                            {
                                Point = new Point2d(s.MidX, clampedY),
                                Score = score,
                                Confidence = score < 0.12 ? "High" : (score < 0.30 ? "Medium" : "Review"),
                                Note = $"{s.LayerKind} vertical edge"
                            });
                        }
                    }
                }

                if (candidates.Count > 0)
                {
                    candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
                    if (candidates.Count > maxCount)
                        candidates.RemoveRange(maxCount, candidates.Count - maxCount);
                    return candidates;
                }
            }

            candidates.Add(new AnchorCandidate
            {
                Point = guess,
                Score = 0.90,
                Confidence = "Review",
                Note = "Normalized estimate"
            });
            return candidates;
        }

        private static Point2d SnapAlongEdgeToCorner(
            Point2d edgePt,
            string boundarySide,
            ViewFeatureSet box,
            double maxSearch,
            out bool hitCorner,
            Point2d? excludePoint = null)
        {
            hitCorner = false;
            double tol = Math.Max(0.005, Math.Min(box.Width, box.Height) * 0.02);
            double excludeTol = Math.Max(1e-4, Math.Min(box.Width, box.Height) * 0.002);
            CornerFeature2d best = null;
            double bestDist = maxSearch;

            foreach (CornerFeature2d c in box.Corners)
            {
                if (excludePoint.HasValue && c.Point.GetDistanceTo(excludePoint.Value) <= excludeTol)
                    continue;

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
            var rawPoints = new List<(Point2d Pt, bool HasH, bool HasV, bool HasAngledOrArc, string LayerKind)>();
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

            CollectFeaturesRecursive(tr, root, Matrix3d.Identity, "Visible", set, rawPoints);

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

            double minDim = Math.Min(set.Width, set.Height);
            double mergeTol = Math.Max(1e-4, minDim * 0.0018);

            // 1. Merge split/paired concentric arcs (e.g. two 180-deg arcs) into full circles
            MergeConcentricArcsToCircles(set, mergeTol * 2.0);

            // 2. Merge fragmented colinear H/V edges on the same layer kind
            MergeColinearSegments(set.HSegments, isHorizontal: true, mergeTol * 2.0);
            MergeColinearSegments(set.VSegments, isHorizontal: false, mergeTol * 2.0);

            // 3. Project sharp virtual corners for small corner fillets connecting H and V walls
            AddVirtualFilletCorners(set, rawPoints, minDim);

            // 4. Detect T-junctions / crossings between non-Hidden H and V segments
            double tTol = Math.Max(2e-4, minDim * 0.0025);
            foreach (Segment2d h in set.HSegments)
            {
                if (string.Equals(h.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (Segment2d v in set.VSegments)
                {
                    if (string.Equals(v.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase)) continue;
                    if (v.MidX >= h.MinX - tTol && v.MidX <= h.MaxX + tTol &&
                        h.MidY >= v.MinY - tTol && h.MidY <= v.MaxY + tTol)
                    {
                        string kind = GetLayerPriority(h.LayerKind) >= GetLayerPriority(v.LayerKind)
                            ? h.LayerKind
                            : v.LayerKind;
                        rawPoints.Add((new Point2d(v.MidX, h.MidY), true, true, false, kind));
                    }
                }
            }

            // 5. Merge nearby duplicate vertices cleanly, preserving highest layer priority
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
                    existing.HasAngledOrArc |= rp.HasAngledOrArc;
                    if (GetLayerPriority(rp.LayerKind) > GetLayerPriority(existing.LayerKind))
                        existing.LayerKind = rp.LayerKind;
                }
                else
                {
                    set.Corners.Add(new CornerFeature2d
                    {
                        Point = rp.Pt,
                        HasHorizontal = rp.HasH,
                        HasVertical = rp.HasV,
                        HasAngledOrArc = rp.HasAngledOrArc,
                        LayerKind = rp.LayerKind
                    });
                }
            }

            // 6. Populate 4-way outgoing ray directions (+X, -X, +Y, -Y) per corner
            double rayTol = Math.Max(2e-4, minDim * 0.003);
            double minRayExtend = rayTol * 1.5;
            foreach (CornerFeature2d c in set.Corners)
            {
                bool cornerIsHidden = string.Equals(c.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);

                foreach (Segment2d h in set.HSegments)
                {
                    bool segIsHidden = string.Equals(h.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                    if (!cornerIsHidden && segIsHidden) continue;

                    if (Math.Abs(h.MidY - c.Point.Y) <= rayTol)
                    {
                        if (h.MinX <= c.Point.X + rayTol && h.MaxX >= c.Point.X + minRayExtend)
                        {
                            c.PosX = true;
                            c.HasHorizontal = true;
                        }
                        if (h.MaxX >= c.Point.X - rayTol && h.MinX <= c.Point.X - minRayExtend)
                        {
                            c.NegX = true;
                            c.HasHorizontal = true;
                        }
                    }
                }

                foreach (Segment2d v in set.VSegments)
                {
                    bool segIsHidden = string.Equals(v.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase);
                    if (!cornerIsHidden && segIsHidden) continue;

                    if (Math.Abs(v.MidX - c.Point.X) <= rayTol)
                    {
                        if (v.MinY <= c.Point.Y + rayTol && v.MaxY >= c.Point.Y + minRayExtend)
                        {
                            c.PosY = true;
                            c.HasVertical = true;
                        }
                        if (v.MaxY >= c.Point.Y - rayTol && v.MinY <= c.Point.Y - minRayExtend)
                        {
                            c.NegY = true;
                            c.HasVertical = true;
                        }
                    }
                }
            }

            // 7. Prune pure colinear mid-line split vertices so edge fragmentation never alters band counts
            for (int i = set.Corners.Count - 1; i >= 0; i--)
            {
                CornerFeature2d c = set.Corners[i];
                if (c.HasAngledOrArc) continue;
                bool pureHorizontalSplit = c.PosX && c.NegX && !c.PosY && !c.NegY;
                bool pureVerticalSplit = c.PosY && c.NegY && !c.PosX && !c.NegX;
                if (pureHorizontalSplit || pureVerticalSplit)
                    set.Corners.RemoveAt(i);
            }

            return set;
        }

        private static void MergeConcentricArcsToCircles(ViewFeatureSet set, double tol)
        {
            if (set.Circles.Count < 2) return;
            var merged = new List<CircleFeature2d>();
            var consumed = new bool[set.Circles.Count];

            for (int i = 0; i < set.Circles.Count; i++)
            {
                if (consumed[i]) continue;
                CircleFeature2d ci = set.Circles[i];
                if (ci.IsFullCircle)
                {
                    merged.Add(ci);
                    continue;
                }

                bool foundMate = false;
                for (int j = i + 1; j < set.Circles.Count; j++)
                {
                    if (consumed[j]) continue;
                    CircleFeature2d cj = set.Circles[j];
                    if (ci.Center.GetDistanceTo(cj.Center) <= tol &&
                        Math.Abs(ci.Radius - cj.Radius) <= tol)
                    {
                        consumed[j] = true;
                        foundMate = true;
                    }
                }

                if (foundMate)
                {
                    merged.Add(new CircleFeature2d
                    {
                        Center = ci.Center,
                        Radius = ci.Radius,
                        IsFullCircle = true,
                        LayerKind = ci.LayerKind
                    });
                }
                else
                {
                    merged.Add(ci);
                }
            }

            set.Circles.Clear();
            set.Circles.AddRange(merged);
        }

        private static void MergeColinearSegments(List<Segment2d> segments, bool isHorizontal, double tol)
        {
            if (segments == null || segments.Count < 2) return;

            segments.Sort((a, b) =>
            {
                int cmpLayer = string.CompareOrdinal(a.LayerKind, b.LayerKind);
                if (cmpLayer != 0) return cmpLayer;
                double ca = isHorizontal ? a.MidY : a.MidX;
                double cb = isHorizontal ? b.MidY : b.MidX;
                int cmpCoord = ca.CompareTo(cb);
                if (cmpCoord != 0) return cmpCoord;
                double sa = isHorizontal ? a.MinX : a.MinY;
                double sb = isHorizontal ? b.MinX : b.MinY;
                return sa.CompareTo(sb);
            });

            var merged = new List<Segment2d>(segments.Count);
            Segment2d cur = segments[0];

            for (int i = 1; i < segments.Count; i++)
            {
                Segment2d next = segments[i];
                bool sameLayer = string.Equals(cur.LayerKind, next.LayerKind, StringComparison.OrdinalIgnoreCase);
                double curOrth = isHorizontal ? cur.MidY : cur.MidX;
                double nextOrth = isHorizontal ? next.MidY : next.MidX;

                if (sameLayer && Math.Abs(curOrth - nextOrth) <= tol)
                {
                    double curMin = isHorizontal ? cur.MinX : cur.MinY;
                    double curMax = isHorizontal ? cur.MaxX : cur.MaxY;
                    double nextMin = isHorizontal ? next.MinX : next.MinY;
                    double nextMax = isHorizontal ? next.MaxX : next.MaxY;

                    if (nextMin <= curMax + tol)
                    {
                        double newMin = Math.Min(curMin, nextMin);
                        double newMax = Math.Max(curMax, nextMax);
                        double avgOrth = (curOrth + nextOrth) * 0.5;
                        cur = new Segment2d
                        {
                            A = isHorizontal ? new Point2d(newMin, avgOrth) : new Point2d(avgOrth, newMin),
                            B = isHorizontal ? new Point2d(newMax, avgOrth) : new Point2d(avgOrth, newMax),
                            IsHorizontal = isHorizontal,
                            IsVertical = !isHorizontal,
                            Length = newMax - newMin,
                            LayerKind = cur.LayerKind
                        };
                        continue;
                    }
                }

                merged.Add(cur);
                cur = next;
            }

            merged.Add(cur);
            segments.Clear();
            segments.AddRange(merged);
        }

        private static void AddVirtualFilletCorners(
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV, bool HasAngledOrArc, string LayerKind)> rawPoints,
            double minDim)
        {
            double maxFilletRadius = minDim * 0.14;
            double tol = Math.Max(5e-4, minDim * 0.008);

            foreach (CircleFeature2d c in set.Circles)
            {
                if (c.IsFullCircle || c.Radius <= 1e-4 || c.Radius > maxFilletRadius)
                    continue;
                if (string.Equals(c.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase))
                    continue;

                Segment2d nearH = null;
                Segment2d nearV = null;
                double bestH = tol + c.Radius * 0.25;
                double bestV = tol + c.Radius * 0.25;

                foreach (Segment2d h in set.HSegments)
                {
                    if (string.Equals(h.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase)) continue;
                    double dy = Math.Abs(Math.Abs(c.Center.Y - h.MidY) - c.Radius);
                    if (dy <= bestH && c.Center.X >= h.MinX - c.Radius * 1.5 && c.Center.X <= h.MaxX + c.Radius * 1.5)
                    {
                        bestH = dy;
                        nearH = h;
                    }
                }

                foreach (Segment2d v in set.VSegments)
                {
                    if (string.Equals(v.LayerKind, "Hidden", StringComparison.OrdinalIgnoreCase)) continue;
                    double dx = Math.Abs(Math.Abs(c.Center.X - v.MidX) - c.Radius);
                    if (dx <= bestV && c.Center.Y >= v.MinY - c.Radius * 1.5 && c.Center.Y <= v.MaxY + c.Radius * 1.5)
                    {
                        bestV = dx;
                        nearV = v;
                    }
                }

                if (nearH != null && nearV != null)
                {
                    var virtualCorner = new Point2d(nearV.MidX, nearH.MidY);
                    if (virtualCorner.GetDistanceTo(c.Center) <= c.Radius * 2.2)
                    {
                        string kind = GetLayerPriority(nearH.LayerKind) >= GetLayerPriority(nearV.LayerKind)
                            ? nearH.LayerKind
                            : nearV.LayerKind;
                        rawPoints.Add((virtualCorner, true, true, true, kind));
                    }
                }
            }
        }

        private static void CollectFeaturesRecursive(
            Transaction tr,
            Entity ent,
            Matrix3d transform,
            string inheritedLayerKind,
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV, bool HasAngledOrArc, string LayerKind)> rawPoints)
        {
            if (ent == null || !ent.Visible) return;
            string layerKind = GetEntityLayerKind(ent, inheritedLayerKind);

            if (ent is BlockReference br)
            {
                Matrix3d next = transform * br.BlockTransform;
                var btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return;
                foreach (ObjectId id in btr)
                {
                    Entity sub = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    CollectFeaturesRecursive(tr, sub, next, layerKind, set, rawPoints);
                }
                return;
            }

            if (ent is Line line)
            {
                Point3d p1 = line.StartPoint.TransformBy(transform);
                Point3d p2 = line.EndPoint.TransformBy(transform);
                AddSegmentFeature(new Point2d(p1.X, p1.Y), new Point2d(p2.X, p2.Y), layerKind, set, rawPoints);
                return;
            }

            if (ent is Polyline pl)
            {
                double scale = transform.GetScaleFactorsCompat();
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    int nextIdx = (i + 1) % pl.NumberOfVertices;
                    if (!pl.Closed && i == pl.NumberOfVertices - 1) break;

                    if (pl.GetSegmentType(i) == SegmentType.Arc)
                    {
                        try
                        {
                            CircularArc2d arc2d = pl.GetArcSegment2dAt(i);
                            Point3d c3 = new Point3d(arc2d.Center.X, arc2d.Center.Y, pl.Elevation).TransformBy(transform);
                            Point3d s3 = pl.GetPoint3dAt(i).TransformBy(transform);
                            Point3d e3 = pl.GetPoint3dAt(nextIdx).TransformBy(transform);

                            set.Circles.Add(new CircleFeature2d
                            {
                                Center = new Point2d(c3.X, c3.Y),
                                Radius = arc2d.Radius * scale,
                                IsFullCircle = false,
                                LayerKind = layerKind
                            });
                            rawPoints.Add((new Point2d(s3.X, s3.Y), false, false, true, layerKind));
                            rawPoints.Add((new Point2d(e3.X, e3.Y), false, false, true, layerKind));
                            continue;
                        }
                        catch (System.Exception) { }
                    }

                    Point3d p1 = pl.GetPoint3dAt(i).TransformBy(transform);
                    Point3d p2 = pl.GetPoint3dAt(nextIdx).TransformBy(transform);
                    AddSegmentFeature(new Point2d(p1.X, p1.Y), new Point2d(p2.X, p2.Y), layerKind, set, rawPoints);
                }

                if (pl.Closed)
                {
                    if (TryFitCircle(pl, transform, out Point2d cCenter, out double cRadius))
                    {
                        set.Circles.Add(new CircleFeature2d
                        {
                            Center = cCenter,
                            Radius = cRadius,
                            IsFullCircle = true,
                            LayerKind = layerKind
                        });
                    }
                    else
                    {
                        ExtractClosedLoopExtremes(pl, transform, layerKind, set, rawPoints);
                    }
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
                    IsFullCircle = true,
                    LayerKind = layerKind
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
                    IsFullCircle = false,
                    LayerKind = layerKind
                });
                rawPoints.Add((new Point2d(s3.X, s3.Y), false, false, true, layerKind));
                rawPoints.Add((new Point2d(e3.X, e3.Y), false, false, true, layerKind));
                return;
            }

            if (ent is Ellipse ell)
            {
                Point3d c3 = ell.Center.TransformBy(transform);
                double scale = transform.GetScaleFactorsCompat();
                set.Circles.Add(new CircleFeature2d
                {
                    Center = new Point2d(c3.X, c3.Y),
                    Radius = (ell.MajorRadius + ell.MinorRadius) * 0.5 * scale,
                    IsFullCircle = ell.Closed,
                    LayerKind = layerKind
                });
                Point3d[] ellQuads =
                {
                    (ell.Center + ell.MajorAxis).TransformBy(transform),
                    (ell.Center - ell.MajorAxis).TransformBy(transform),
                    (ell.Center + ell.MinorAxis).TransformBy(transform),
                    (ell.Center - ell.MinorAxis).TransformBy(transform)
                };
                foreach (Point3d qp in ellQuads)
                    rawPoints.Add((new Point2d(qp.X, qp.Y), false, false, true, layerKind));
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
                            IsFullCircle = true,
                            LayerKind = layerKind
                        });
                    }
                    else if (curve.Closed)
                    {
                        ExtractClosedLoopExtremes(curve, transform, layerKind, set, rawPoints);
                    }
                    else
                    {
                        Point3d s3 = curve.StartPoint.TransformBy(transform);
                        Point3d e3 = curve.EndPoint.TransformBy(transform);
                        rawPoints.Add((new Point2d(s3.X, s3.Y), false, false, true, layerKind));
                        rawPoints.Add((new Point2d(e3.X, e3.Y), false, false, true, layerKind));
                    }
                }
                catch (System.Exception) { }
            }
        }

        private static void ExtractClosedLoopExtremes(
            Curve curve,
            Matrix3d transform,
            string layerKind,
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV, bool HasAngledOrArc, string LayerKind)> rawPoints)
        {
            try
            {
                double startP = curve.StartParam;
                double endP = curve.EndParam;
                double span = endP - startP;
                if (span <= 1e-6) return;

                const int sampleCount = 48;
                Point2d minXPt = Point2d.Origin, maxXPt = Point2d.Origin;
                Point2d minYPt = Point2d.Origin, maxYPt = Point2d.Origin;
                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;

                for (int i = 0; i < sampleCount; i++)
                {
                    double p = startP + span * i / sampleCount;
                    Point3d w = curve.GetPointAtParameter(p).TransformBy(transform);
                    var pt = new Point2d(w.X, w.Y);
                    if (pt.X < minX) { minX = pt.X; minXPt = pt; }
                    if (pt.X > maxX) { maxX = pt.X; maxXPt = pt; }
                    if (pt.Y < minY) { minY = pt.Y; minYPt = pt; }
                    if (pt.Y > maxY) { maxY = pt.Y; maxYPt = pt; }
                }

                rawPoints.Add((minXPt, false, false, true, layerKind));
                rawPoints.Add((maxXPt, false, false, true, layerKind));
                rawPoints.Add((minYPt, false, false, true, layerKind));
                rawPoints.Add((maxYPt, false, false, true, layerKind));

                double wSpan = maxX - minX;
                double hSpan = maxY - minY;
                if (wSpan > 1e-4 && hSpan > 1e-4)
                {
                    set.Circles.Add(new CircleFeature2d
                    {
                        Center = new Point2d((minX + maxX) * 0.5, (minY + maxY) * 0.5),
                        Radius = Math.Min(wSpan, hSpan) * 0.5,
                        IsFullCircle = false,
                        LayerKind = layerKind
                    });
                }
            }
            catch (System.Exception) { }
        }

        private static void AddSegmentFeature(
            Point2d a,
            Point2d b,
            string layerKind,
            ViewFeatureSet set,
            List<(Point2d Pt, bool HasH, bool HasV, bool HasAngledOrArc, string LayerKind)> rawPoints)
        {
            double len = a.GetDistanceTo(b);
            if (len < 1e-5) return;

            double dx = Math.Abs(b.X - a.X);
            double dy = Math.Abs(b.Y - a.Y);
            bool isH = dy <= len * 0.015;
            bool isV = dx <= len * 0.015;
            bool isAngled = !isH && !isV;

            var seg = new Segment2d
            {
                A = a,
                B = b,
                IsHorizontal = isH,
                IsVertical = isV,
                Length = len,
                LayerKind = layerKind
            };

            if (isH) set.HSegments.Add(seg);
            if (isV) set.VSegments.Add(seg);

            rawPoints.Add((a, isH, isV, isAngled, layerKind));
            rawPoints.Add((b, isH, isV, isAngled, layerKind));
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
