using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using RevoCAD.Models;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace RevoCAD.Services
{
    public static class SolidViewGeneratorService
    {
        public const string RegAppName = "REVOCAD_SOLIDVIEWS";
        private const string CutLayerName = "REVOCAD-VIEW-CUT";
        private const string VisibleLayerName = "REVOCAD-VIEW-VISIBLE";
        private const string HiddenLayerName = "REVOCAD-VIEW-HIDDEN";
        private const string HatchLayerName = "REVOCAD-VIEW-HATCH";
        private const string LabelLayerName = "REVOCAD-VIEW-LABEL";
        private const string HiddenLinetypeName = "HIDDEN";

        public static List<SolidVariantItem> GetImpliedVariants(Document doc)
        {
            var result = new List<SolidVariantItem>();
            if (doc == null) return result;

            PromptSelectionResult implied = doc.Editor.SelectImplied();
            if (implied.Status != PromptStatus.OK || implied.Value == null)
                return result;

            var candidateIds = new List<ObjectId>();
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject sel in implied.Value)
                {
                    if (sel == null) continue;
                    Entity ent = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Entity;
                    if (IsValidSourceEntity(tr, ent))
                        candidateIds.Add(sel.ObjectId);
                }
                tr.Commit();
            }

            if (candidateIds.Count == 0)
                return result;

            return BuildVariantsOrderedLeftToRight(doc, candidateIds);
        }

        public static List<SolidVariantItem> PickVariantsInOrder(Document doc, IList<SolidVariantItem> existing)
        {
            var result = new List<SolidVariantItem>();
            if (doc == null) return result;

            var usedIds = new HashSet<ObjectId>();
            if (existing != null)
            {
                foreach (SolidVariantItem item in existing)
                {
                    result.Add(item);
                    foreach (ObjectId id in item.SourceEntityIds)
                        usedIds.Add(id);
                }
            }

            HighlightVariantEntities(doc, result, true);
            try
            {
                while (true)
                {
                    int nextNum = result.Count + 1;
                    var opts = new PromptEntityOptions($"\nSelect 3D Solid or Block for Variant #{nextNum} (Enter/Esc to finish): ");
                    opts.SetRejectMessage("\nOnly Solid3d or BlockReference entities containing 3D solids are allowed.");
                    opts.AddAllowedClass(typeof(Solid3d), false);
                    opts.AddAllowedClass(typeof(BlockReference), false);
                    opts.AllowNone = true;

                    PromptEntityResult per = doc.Editor.GetEntity(opts);
                    if (per.Status != PromptStatus.OK)
                        break;

                    if (usedIds.Contains(per.ObjectId))
                    {
                        doc.Editor.WriteMessage("\nThat entity is already assigned to a variant.");
                        continue;
                    }

                    using (Transaction tr = doc.TransactionManager.StartTransaction())
                    {
                        Entity ent = tr.GetObject(per.ObjectId, OpenMode.ForRead, false) as Entity;
                        if (!IsValidSourceEntity(tr, ent))
                        {
                            doc.Editor.WriteMessage("\nSelected block contains no Solid3d geometry.");
                            tr.Commit();
                            continue;
                        }

                        SolidVariantItem item = CreateVariantFromEntityIds(tr, new List<ObjectId> { per.ObjectId }, result.Count + 1);
                        tr.Commit();
                        if (item != null)
                        {
                            usedIds.Add(per.ObjectId);
                            result.Add(item);
                            HighlightVariantEntities(doc, new[] { item }, true);
                            doc.Editor.WriteMessage($"\nAdded Variant #{item.Order}: {item.SourceSummary}");
                        }
                    }
                }
            }
            finally
            {
                HighlightVariantEntities(doc, result, false);
            }

            return result;
        }

        public static SolidVariantItem PickMultiSolidVariant(Document doc, int nextOrder)
        {
            if (doc == null) return null;

            var pso = new PromptSelectionOptions
            {
                MessageForAdding = $"\nSelect all 3D Solids / Blocks belonging to Variant #{nextOrder}: "
            };
            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Operator, "<OR"),
                new TypedValue((int)DxfCode.Start, "3DSOLID"),
                new TypedValue((int)DxfCode.Start, "INSERT"),
                new TypedValue((int)DxfCode.Operator, "OR>")
            });

            PromptSelectionResult psr = doc.Editor.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK || psr.Value == null)
                return null;

            var ids = new List<ObjectId>();
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject sel in psr.Value)
                {
                    if (sel == null) continue;
                    Entity ent = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Entity;
                    if (IsValidSourceEntity(tr, ent))
                        ids.Add(sel.ObjectId);
                }

                if (ids.Count == 0)
                {
                    tr.Commit();
                    return null;
                }

                SolidVariantItem item = CreateVariantFromEntityIds(tr, ids, nextOrder);
                tr.Commit();
                return item;
            }
        }

        public static List<SolidVariantItem> SelectMultipleVariantsAutoOrder(Document doc)
        {
            var result = new List<SolidVariantItem>();
            if (doc == null) return result;

            var pso = new PromptSelectionOptions
            {
                MessageForAdding = "\nWindow-select 3D Solids or Blocks (auto-sorted Left-to-Right): "
            };
            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Operator, "<OR"),
                new TypedValue((int)DxfCode.Start, "3DSOLID"),
                new TypedValue((int)DxfCode.Start, "INSERT"),
                new TypedValue((int)DxfCode.Operator, "OR>")
            });

            PromptSelectionResult psr = doc.Editor.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK || psr.Value == null)
                return result;

            var ids = new List<ObjectId>();
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject sel in psr.Value)
                {
                    if (sel == null) continue;
                    Entity ent = tr.GetObject(sel.ObjectId, OpenMode.ForRead, false) as Entity;
                    if (IsValidSourceEntity(tr, ent))
                        ids.Add(sel.ObjectId);
                }
                tr.Commit();
            }

            return BuildVariantsOrderedLeftToRight(doc, ids);
        }

        private static List<SolidVariantItem> BuildVariantsOrderedLeftToRight(Document doc, IList<ObjectId> entityIds)
        {
            var rawItems = new List<SolidVariantItem>();
            if (doc == null || entityIds == null || entityIds.Count == 0)
                return rawItems;

            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in entityIds)
                {
                    SolidVariantItem item = CreateVariantFromEntityIds(tr, new List<ObjectId> { id }, rawItems.Count + 1);
                    if (item != null)
                        rawItems.Add(item);
                }
                tr.Commit();
            }

            rawItems.Sort((a, b) =>
            {
                int cmpX = a.SourceCenter.X.CompareTo(b.SourceCenter.X);
                if (Math.Abs(a.SourceCenter.X - b.SourceCenter.X) > 1e-3)
                    return cmpX;
                return a.SourceCenter.Y.CompareTo(b.SourceCenter.Y);
            });

            for (int i = 0; i < rawItems.Count; i++)
            {
                rawItems[i].Order = i + 1;
                rawItems[i].VariantName = $"Size {i + 1}";
                rawItems[i].IsMaster = (i == 0);
                rawItems[i].DimStatus = (i == 0) ? "Master (awaiting dims)" : "Pending";
            }

            return rawItems;
        }

        private static SolidVariantItem CreateVariantFromEntityIds(Transaction tr, List<ObjectId> ids, int order)
        {
            if (ids == null || ids.Count == 0) return null;

            List<Solid3d> clones = CollectTransformedSolidClones(tr, ids);
            try
            {
                if (clones.Count == 0)
                    return null;

                Extents3d combined = ComputeCombinedExtents(clones);
                double w = Math.Max(0.0, combined.MaxPoint.X - combined.MinPoint.X);
                double d = Math.Max(0.0, combined.MaxPoint.Y - combined.MinPoint.Y);
                double h = Math.Max(0.0, combined.MaxPoint.Z - combined.MinPoint.Z);
                var center = new Point3d(
                    (combined.MinPoint.X + combined.MaxPoint.X) * 0.5,
                    (combined.MinPoint.Y + combined.MaxPoint.Y) * 0.5,
                    (combined.MinPoint.Z + combined.MaxPoint.Z) * 0.5);

                string summary = ids.Count == 1
                    ? (clones.Count == 1 ? "1 Solid3d" : $"Block ({clones.Count} solids)")
                    : $"{ids.Count} Solids grouped";

                return new SolidVariantItem
                {
                    Order = order,
                    VariantName = $"Size {order}",
                    IsMaster = order == 1,
                    SourceEntityIds = new List<ObjectId>(ids),
                    SourceSummary = summary,
                    BoundsSummary = $"{w:0.##} x {d:0.##} x {h:0.##}",
                    BoxWidth = w,
                    BoxDepth = d,
                    BoxHeight = h,
                    SourceCenter = center,
                    ViewsStatus = "Pending",
                    DimStatus = order == 1 ? "Master (awaiting dims)" : "Pending"
                };
            }
            finally
            {
                foreach (Solid3d s in clones)
                    s.Dispose();
            }
        }

        public static Point3d? PromptPlacementOrigin(Document doc, Point3d suggestedOrigin)
        {
            if (doc == null) return null;
            var ppo = new PromptPointOptions("\nPick top-left insertion point for generated 2D views (Enter for auto below solids): ")
            {
                AllowNone = true,
                UseBasePoint = false
            };

            PromptPointResult ppr = doc.Editor.GetPoint(ppo);
            if (ppr.Status == PromptStatus.OK)
                return ppr.Value;
            if (ppr.Status == PromptStatus.None)
                return suggestedOrigin;
            return null;
        }

        public static int GenerateViewsForVariants(
            Document doc,
            IList<SolidVariantItem> variants,
            ViewGenerationOptions options,
            Point3d originPoint,
            out string statusMessage)
        {
            statusMessage = string.Empty;
            if (doc == null || variants == null || variants.Count == 0)
                return 0;

            int generatedViews = 0;
            object oldFacetRes = null;
            try { oldFacetRes = AcadApp.GetSystemVariable("FACETRES"); }
            catch (System.Exception) { }

            try
            {
                try { AcadApp.SetSystemVariable("FACETRES", 8.0); }
                catch (System.Exception) { }

                using (doc.LockDocument())
                using (Transaction tr = doc.TransactionManager.StartTransaction())
                {
                    Database db = doc.Database;
                    EnsureRegApp(db, tr, RegAppName);
                    string hiddenLt = EnsureHiddenLinetype(db, tr);
                    EnsureLayer(db, tr, CutLayerName, 7);
                    EnsureLayer(db, tr, VisibleLayerName, 7);
                    EnsureLayer(db, tr, HiddenLayerName, 1, hiddenLt);
                    EnsureLayer(db, tr, HatchLayerName, 252);
                    EnsureLayer(db, tr, LabelLayerName, 7);

                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    double maxSpanX = 1.0;
                    double maxSectionH = 1.0;
                    double maxPlanH = 1.0;

                    bool isFrontXY = string.Equals(options.SectionDirection, "FrontXY", StringComparison.OrdinalIgnoreCase);
                    bool isLeftYZ = string.Equals(options.SectionDirection, "LeftYZ", StringComparison.OrdinalIgnoreCase);

                    foreach (SolidVariantItem v in variants)
                    {
                        if (v.SourceEntityIds.Count == 0 && (!v.SectionViewId.IsNull || !v.PlanViewId.IsNull))
                            continue;

                        double viewW = isLeftYZ ? Math.Max(v.BoxDepth, v.BoxWidth) : v.BoxWidth;
                        double secH = isFrontXY ? v.BoxDepth : v.BoxHeight;
                        double planH = isFrontXY ? v.BoxHeight : v.BoxDepth;

                        maxSpanX = Math.Max(maxSpanX, viewW);
                        maxSectionH = Math.Max(maxSectionH, secH);
                        maxPlanH = Math.Max(maxPlanH, planH);
                    }

                    double stepX = maxSpanX * (1.0 + Math.Max(0.25, options.ColumnGapFactor));
                    double rowGap = Math.Max(maxSectionH, maxPlanH) * Math.Max(0.35, options.RowGapFactor);
                    double sectionCenterY = originPoint.Y - maxSectionH * 0.5;
                    double planCenterY = options.GenerateSideSection
                        ? originPoint.Y - maxSectionH - rowGap - maxPlanH * 0.5
                        : originPoint.Y - maxPlanH * 0.5;

                    string batchStamp = DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);

                int colIdx = 0;
                var failedVariants = new List<string>();
                for (int i = 0; i < variants.Count; i++)
                {
                    SolidVariantItem variant = variants[i];
                    if (variant.SourceEntityIds.Count == 0 && (!variant.SectionViewId.IsNull || !variant.PlanViewId.IsNull))
                        continue;

                    List<Solid3d> clones = CollectTransformedSolidClones(tr, variant.SourceEntityIds);
                    if (clones.Count == 0)
                    {
                        variant.ViewsStatus = "No Solid3d";
                        failedVariants.Add($"#{variant.Order} {variant.VariantName} (No Solid3d)");
                        continue;
                    }

                    Extents3d bounds = ComputeCombinedExtents(clones);
                    double colCenterX = originPoint.X + colIdx * stepX + maxSpanX * 0.5;
                    colIdx++;

                    bool hasSection = false;
                    bool hasPlan = false;

                    var sourceSolidIds = new List<ObjectId>();
                    var tempDbSolidIds = new List<ObjectId>();
                    bool canUseDirectDbSolid = false;
                    bool hadMultipleClones = clones.Count > 1;

                    if (variant.SourceEntityIds.Count == 1 && !variant.SourceEntityIds[0].IsNull && !variant.SourceEntityIds[0].IsErased)
                    {
                        var directSolid = tr.GetObject(variant.SourceEntityIds[0], OpenMode.ForRead, false) as Solid3d;
                        if (directSolid != null)
                        {
                            canUseDirectDbSolid = true;
                            sourceSolidIds.Add(directSolid.ObjectId);
                            foreach (Solid3d c in clones)
                                c.Dispose();
                            clones.Clear();
                        }
                    }

                    try
                    {
                        if (!canUseDirectDbSolid)
                        {
                            List<Solid3d> preparedSolids = PrepareUnifiedOrIndividualSolids(clones);
                            foreach (Solid3d s in preparedSolids)
                            {
                                ObjectId id = ms.AppendEntity(s);
                                tr.AddNewlyCreatedDBObject(s, true);
                                tempDbSolidIds.Add(id);
                                sourceSolidIds.Add(id);
                            }
                        }

                        List<Entity> secEnts = options.GenerateSideSection
                            ? ExtractSection2dEntities(doc, tr, ms, sourceSolidIds, bounds, isPlanView: false, options: options)
                            : new List<Entity>();

                        List<Entity> planEnts = options.GenerateFloorPlan
                            ? ExtractSection2dEntities(doc, tr, ms, sourceSolidIds, bounds, isPlanView: true, options: options)
                            : new List<Entity>();

                        // If Boolean union across a multi-solid assembly caused ACIS Section2d to fail, retry on raw un-unioned solids
                        bool needRetryUnunioned = hadMultipleClones &&
                            ((options.GenerateSideSection && secEnts.Count == 0) ||
                             (options.GenerateFloorPlan && planEnts.Count == 0));

                        if (needRetryUnunioned)
                        {
                            List<Solid3d> rawClones = CollectTransformedSolidClones(tr, variant.SourceEntityIds);
                            var rawIds = new List<ObjectId>();
                            foreach (Solid3d s in rawClones)
                            {
                                ObjectId id = ms.AppendEntity(s);
                                tr.AddNewlyCreatedDBObject(s, true);
                                tempDbSolidIds.Add(id);
                                rawIds.Add(id);
                            }

                            if (options.GenerateSideSection && secEnts.Count == 0)
                                secEnts = ExtractSection2dEntities(doc, tr, ms, rawIds, bounds, isPlanView: false, options: options);
                            if (options.GenerateFloorPlan && planEnts.Count == 0)
                                planEnts = ExtractSection2dEntities(doc, tr, ms, rawIds, bounds, isPlanView: true, options: options);
                        }

                        if (options.GenerateSideSection && secEnts.Count > 0)
                        {
                            ObjectId viewId = PlaceGeneratedView(
                                tr,
                                bt,
                                ms,
                                secEnts,
                                new Point3d(colCenterX, sectionCenterY, 0.0),
                                $"REVO_V{variant.Order}_SEC_{batchStamp}",
                                variant,
                                "Section",
                                options);
                            variant.SectionViewId = viewId;
                            hasSection = !viewId.IsNull;
                            if (hasSection) generatedViews++;
                        }

                        if (options.GenerateFloorPlan && planEnts.Count > 0)
                        {
                            ObjectId viewId = PlaceGeneratedView(
                                tr,
                                bt,
                                ms,
                                planEnts,
                                new Point3d(colCenterX, planCenterY, 0.0),
                                $"REVO_V{variant.Order}_PLAN_{batchStamp}",
                                variant,
                                "Plan",
                                options);
                            variant.PlanViewId = viewId;
                            hasPlan = !viewId.IsNull;
                            if (hasPlan) generatedViews++;
                        }
                    }
                    finally
                    {
                        foreach (ObjectId tid in tempDbSolidIds)
                        {
                            if (!tid.IsNull && !tid.IsErased)
                            {
                                var ent = tr.GetObject(tid, OpenMode.ForWrite, false) as Entity;
                                ent?.Erase(true);
                            }
                        }
                    }

                    if (hasSection && hasPlan) variant.ViewsStatus = "Section + Plan";
                    else if (hasSection) variant.ViewsStatus = "Section Only";
                    else if (hasPlan) variant.ViewsStatus = "Plan Only";
                    else
                    {
                        variant.ViewsStatus = "Failed";
                        failedVariants.Add($"#{variant.Order} {variant.VariantName}");
                    }
                }

                    tr.Commit();
                    doc.Editor.Regen();
                    statusMessage = failedVariants.Count == 0
                        ? $"Generated {generatedViews} 2D view(s) across {variants.Count} variant(s)."
                        : $"Generated {generatedViews} 2D view(s), but {failedVariants.Count} variant(s) failed Section2d: {string.Join(", ", failedVariants)}";
                }
            }
            finally
            {
                if (oldFacetRes != null)
                {
                    try { AcadApp.SetSystemVariable("FACETRES", oldFacetRes); }
                    catch (System.Exception) { }
                }
            }

            return generatedViews;
        }

        private static List<Entity> ExtractSection2dEntities(
            Document doc,
            Transaction tr,
            BlockTableRecord ms,
            List<ObjectId> sourceSolidIds,
            Extents3d bounds,
            bool isPlanView,
            ViewGenerationOptions options)
        {
            var collected = new List<Entity>();
            if (sourceSolidIds.Count == 0) return collected;

            bool isFrontXY = string.Equals(options.SectionDirection, "FrontXY", StringComparison.OrdinalIgnoreCase);
            bool isLeftYZ = string.Equals(options.SectionDirection, "LeftYZ", StringComparison.OrdinalIgnoreCase);

            foreach (ObjectId solidId in sourceSolidIds)
            {
                var solid = tr.GetObject(solidId, OpenMode.ForRead, false) as Solid3d;
                if (solid == null) continue;

                Extents3d sb = bounds;
                try { sb = solid.GeometricExtents; }
                catch (System.Exception) { }

                double dx = Math.Max(0.1, sb.MaxPoint.X - sb.MinPoint.X);
                double dy = Math.Max(0.1, sb.MaxPoint.Y - sb.MinPoint.Y);
                double dz = Math.Max(0.1, sb.MaxPoint.Z - sb.MinPoint.Z);
                double maxDim = Math.Max(dx, Math.Max(dy, dz));
                double hiddenLtScale = Math.Max(0.04, maxDim * 0.05);

                double baseRatio = isPlanView
                    ? Clamp01(options.PlanCutOffsetRatio)
                    : Clamp01(options.SectionCutOffsetRatio);

                double[] ratioAttempts = { baseRatio, Clamp01(baseRatio + 0.011), Clamp01(baseRatio - 0.011) };
                List<Entity> pass = null;

                // Stage 1: requested hidden-line mode + tangency lines (try exact, flipped, and nudged cut)
                foreach (double r in ratioAttempts)
                {
                    foreach (bool flipDir in new[] { false, true })
                    {
                        BuildCutSpecification(
                            sb, isFrontXY, isLeftYZ, isPlanView, options, r, flipDir,
                            out Point3dCollection pts, out Vector3d verticalDir,
                            out double depthAbove, out double depthBelow,
                            out bool includeCutBoundary, out bool includeCutHatch);

                        pass = RunSection2dOnce(
                            doc, tr, ms, solid, solidId, pts, verticalDir,
                            depthAbove, depthBelow,
                            includeCutBoundary, includeCutHatch,
                            options.ShowHiddenLines, true, hiddenLtScale);

                        if (pass.Count > 0) break;
                    }
                    if (pass != null && pass.Count > 0) break;
                }

                // Stage 2: retry without Hidden Lines (prevents ACIS HLR modeling failures on complex blends)
                if ((pass == null || pass.Count == 0) && options.ShowHiddenLines)
                {
                    foreach (double r in new[] { baseRatio, Clamp01(baseRatio + 0.011) })
                    {
                        foreach (bool flipDir in new[] { false, true })
                        {
                            BuildCutSpecification(
                                sb, isFrontXY, isLeftYZ, isPlanView, options, r, flipDir,
                                out Point3dCollection pts, out Vector3d verticalDir,
                                out double depthAbove, out double depthBelow,
                                out bool includeCutBoundary, out bool includeCutHatch);

                            pass = RunSection2dOnce(
                                doc, tr, ms, solid, solidId, pts, verticalDir,
                                depthAbove, depthBelow,
                                includeCutBoundary, includeCutHatch,
                                false, true, hiddenLtScale);

                            if (pass.Count > 0) break;
                        }
                        if (pass != null && pass.Count > 0) break;
                    }
                }

                // Stage 3: retry without CurveTangencyLines (handles ACIS tangency edge exceptions)
                if (pass == null || pass.Count == 0)
                {
                    foreach (double r in new[] { baseRatio, Clamp01(baseRatio + 0.011) })
                    {
                        BuildCutSpecification(
                            sb, isFrontXY, isLeftYZ, isPlanView, options, r, false,
                            out Point3dCollection pts, out Vector3d verticalDir,
                            out double depthAbove, out double depthBelow,
                            out bool includeCutBoundary, out bool includeCutHatch);

                        pass = RunSection2dOnce(
                            doc, tr, ms, solid, solidId, pts, verticalDir,
                            depthAbove, depthBelow,
                            includeCutBoundary, includeCutHatch,
                            false, false, hiddenLtScale);

                        if (pass.Count > 0) break;
                    }
                }

                // Stage 4: exact ACIS GetSection(Plane) boundary fallback (Section or Plan mid-slice)
                if (pass == null || pass.Count == 0)
                {
                    pass = new List<Entity>();
                    double sliceRatio = isPlanView ? 0.50 : baseRatio;
                    BuildCutSpecification(
                        sb, isFrontXY, isLeftYZ, isPlanView, options, sliceRatio, false,
                        out Point3dCollection pts, out Vector3d verticalDir,
                        out _, out _, out _, out _);

                    try
                    {
                        Vector3d lineDir = (pts[1] - pts[0]).GetNormal();
                        Vector3d planeNormal = lineDir.CrossProduct(verticalDir).GetNormal();
                        Point3d sliceOrigin = pts[0];
                        if (isPlanView && !string.Equals(options.PlanMode, "MidCut", StringComparison.OrdinalIgnoreCase))
                        {
                            sliceOrigin = isFrontXY
                                ? new Point3d(sb.MinPoint.X, sb.MinPoint.Y + dy * 0.50, sb.MinPoint.Z)
                                : new Point3d(sb.MinPoint.X, sb.MinPoint.Y, sb.MinPoint.Z + dz * 0.50);
                        }

                        var cutPlane = new Plane(sliceOrigin, planeNormal);
                        using (Region reg = solid.GetSection(cutPlane))
                        {
                            if (reg != null)
                                ExplodeRegionRecursive(reg, CutLayerName, pass);
                        }
                    }
                    catch (System.Exception ex)
                    {
                        doc?.Editor?.WriteMessage($"\nRevoCAD GetSection fallback skipped: {ex.Message}");
                    }
                }

                collected.AddRange(pass);
            }

            FlattenEntitiesToXYAndCenter(collected);

            if (options.FlipViewHorizontal && collected.Count > 0)
            {
                Matrix3d mirrorX = Matrix3d.Mirroring(new Line3d(Point3d.Origin, Vector3d.YAxis));
                foreach (Entity ent in collected)
                {
                    try { ent.TransformBy(mirrorX); }
                    catch (System.Exception) { }
                }
            }

            return collected;
        }

        private static void BuildCutSpecification(
            Extents3d sb,
            bool isFrontXY,
            bool isLeftYZ,
            bool isPlanView,
            ViewGenerationOptions options,
            double ratio,
            bool flipDirection,
            out Point3dCollection pts,
            out Vector3d verticalDir,
            out double depthAbove,
            out double depthBelow,
            out bool includeCutBoundary,
            out bool includeCutHatch)
        {
            double dx = Math.Max(0.1, sb.MaxPoint.X - sb.MinPoint.X);
            double dy = Math.Max(0.1, sb.MaxPoint.Y - sb.MinPoint.Y);
            double dz = Math.Max(0.1, sb.MaxPoint.Z - sb.MinPoint.Z);
            double pad = Math.Max(dx, Math.Max(dy, dz)) * 0.25 + 0.5;
            double cy = (sb.MinPoint.Y + sb.MaxPoint.Y) * 0.5;
            double cz = (sb.MinPoint.Z + sb.MaxPoint.Z) * 0.5;

            pts = new Point3dCollection();

            if (!isPlanView)
            {
                includeCutBoundary = true;
                includeCutHatch = options.IncludeSectionHatch;

                if (isFrontXY)
                {
                    double cutZ = sb.MinPoint.Z + dz * ratio;
                    pts.Add(new Point3d(sb.MinPoint.X - pad, cy, cutZ));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cy, cutZ));
                    verticalDir = Vector3d.YAxis;
                    depthAbove = dz * 2.0 + 1.0;
                    depthBelow = dz * 2.0 + 1.0;
                }
                else if (isLeftYZ)
                {
                    double cutX = sb.MinPoint.X + dx * ratio;
                    pts.Add(new Point3d(cutX, sb.MinPoint.Y - pad, cz));
                    pts.Add(new Point3d(cutX, sb.MaxPoint.Y + pad, cz));
                    verticalDir = Vector3d.ZAxis;
                    depthAbove = dx * 2.0 + 1.0;
                    depthBelow = dx * 2.0 + 1.0;
                }
                else
                {
                    double cutY = sb.MinPoint.Y + dy * ratio;
                    pts.Add(new Point3d(sb.MinPoint.X - pad, cutY, cz));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cutY, cz));
                    verticalDir = Vector3d.ZAxis;
                    depthAbove = dy * 2.0 + 1.0;
                    depthBelow = dy * 2.0 + 1.0;
                }
            }
            else
            {
                bool isMidCut = string.Equals(options.PlanMode, "MidCut", StringComparison.OrdinalIgnoreCase);

                if (isFrontXY)
                {
                    double cutY = isMidCut
                        ? sb.MinPoint.Y + dy * ratio
                        : (flipDirection ? sb.MinPoint.Y - 0.05 : sb.MaxPoint.Y + 0.05);

                    pts.Add(new Point3d(sb.MinPoint.X - pad, cutY, cz));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cutY, cz));
                    verticalDir = Vector3d.ZAxis;
                    depthAbove = dy * 2.0 + 1.0;
                    depthBelow = dy * 2.0 + 1.0;
                }
                else
                {
                    double cutZ = isMidCut
                        ? sb.MinPoint.Z + dz * ratio
                        : (flipDirection ? sb.MinPoint.Z - 0.05 : sb.MaxPoint.Z + 0.05);

                    pts.Add(new Point3d(sb.MinPoint.X - pad, cy, cutZ));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cy, cutZ));
                    verticalDir = Vector3d.YAxis;
                    depthAbove = dz * 2.0 + 1.0;
                    depthBelow = dz * 2.0 + 1.0;
                }

                includeCutBoundary = isMidCut;
                includeCutHatch = isMidCut && options.IncludeSectionHatch;
            }

            if (flipDirection && pts.Count >= 2)
            {
                Point3d p0 = pts[0];
                Point3d p1 = pts[1];
                pts = new Point3dCollection { p1, p0 };
            }
        }

        private static void ExplodeRegionRecursive(Region reg, string layerName, List<Entity> target)
        {
            if (reg == null) return;
            var exploded = new DBObjectCollection();
            try { reg.Explode(exploded); }
            catch (System.Exception) { return; }

            foreach (DBObject obj in exploded)
            {
                if (obj is Region subReg)
                {
                    ExplodeRegionRecursive(subReg, layerName, target);
                    subReg.Dispose();
                }
                else if (obj is Entity ent)
                {
                    ent.Layer = layerName;
                    ent.ColorIndex = 256;
                    target.Add(ent);
                }
                else
                {
                    obj.Dispose();
                }
            }
        }

        private static List<Entity> RunSection2dOnce(
            Document doc,
            Transaction tr,
            BlockTableRecord ms,
            Solid3d solid,
            ObjectId solidId,
            Point3dCollection pts,
            Vector3d verticalDir,
            double depthAbove,
            double depthBelow,
            bool includeCutBoundary,
            bool includeCutHatch,
            bool showHiddenLines,
            bool includeTangencyLines,
            double hiddenLinetypeScale)
        {
            var result = new List<Entity>();
            var sec = new Section(pts, verticalDir)
            {
                State = SectionState.Plane
            };
            ms.AppendEntity(sec);
            tr.AddNewlyCreatedDBObject(sec, true);

            try
            {
                try
                {
                    sec.SetHeight(SectionHeight.HeightAboveSectionLine, depthAbove);
                    sec.SetHeight(SectionHeight.HeightBelowSectionLine, depthBelow);
                }
                catch (System.Exception) { }

                var ss = (SectionSettings)tr.GetObject(sec.Settings, OpenMode.ForWrite);
                ss.CurrentSectionType = SectionType.Section2d;

                var oic = new ObjectIdCollection { solidId };
                ss.SetSourceObjects(SectionType.Section2d, oic);

                TrySetSectionVisibility(ss, SectionGeometry.IntersectionBoundary, includeCutBoundary);
                TrySetSectionVisibility(ss, SectionGeometry.IntersectionFill, includeCutHatch);
                TrySetSectionVisibility(ss, SectionGeometry.BackgroundGeometry, true);
                TrySetSectionHiddenLine(ss, SectionGeometry.BackgroundGeometry, showHiddenLines);
                TrySetSectionVisibility(ss, SectionGeometry.CurveTangencyLines, includeTangencyLines);

                ss.SetGenerationOptions(
                    SectionType.Section2d,
                    SectionGeneration.SourceSelectedObjects | SectionGeneration.DestinationFile);

                Array flEnts, bgEnts, fgEnts, ftEnts, ctEnts;
                sec.GenerateSectionGeometry(solid, out flEnts, out bgEnts, out fgEnts, out ftEnts, out ctEnts);

                CollectArrayEntities(flEnts, CutLayerName, result, showHiddenLines, hiddenLinetypeScale, out _);

                var bgList = new List<Entity>();
                bool anyAutoTaggedHidden = false;
                CollectArrayEntities(bgEnts, VisibleLayerName, bgList, showHiddenLines, hiddenLinetypeScale, out anyAutoTaggedHidden);

                if (showHiddenLines && bgList.Count > 0 && !anyAutoTaggedHidden)
                {
                    // AutoCAD left hidden entities on default linetype/color; diff against visible-only pass
                    TrySetSectionHiddenLine(ss, SectionGeometry.BackgroundGeometry, false);
                    Array fl2, bg2, fg2, ft2, ct2;
                    try
                    {
                        sec.GenerateSectionGeometry(solid, out fl2, out bg2, out fg2, out ft2, out ct2);
                        var visibleOnly = new List<Entity>();
                        CollectArrayEntities(bg2, VisibleLayerName, visibleOnly, false, hiddenLinetypeScale, out _);
                        DisposeRawEntityArray(fl2);
                        DisposeRawEntityArray(fg2);
                        DisposeRawEntityArray(ft2);
                        DisposeRawEntityArray(ct2);

                        var visibleSigs = new HashSet<string>(StringComparer.Ordinal);
                        foreach (Entity ve in visibleOnly)
                        {
                            string sig = BuildEntityGeometrySignature(ve);
                            if (!string.IsNullOrEmpty(sig))
                                visibleSigs.Add(sig);
                            ve.Dispose();
                        }

                        if (visibleSigs.Count > 0 && bgList.Count > visibleSigs.Count)
                        {
                            foreach (Entity be in bgList)
                            {
                                if (be is Hatch) continue;
                                string sig = BuildEntityGeometrySignature(be);
                                if (!string.IsNullOrEmpty(sig) && !visibleSigs.Contains(sig))
                                    MarkAsHiddenLineEntity(be, hiddenLinetypeScale);
                            }
                        }
                    }
                    catch (System.Exception) { }
                }

                result.AddRange(bgList);
                CollectArrayEntities(fgEnts, VisibleLayerName, result, showHiddenLines, hiddenLinetypeScale, out _);
                CollectArrayEntities(ftEnts, HatchLayerName, result, false, hiddenLinetypeScale, out _);
                CollectArrayEntities(ctEnts, VisibleLayerName, result, showHiddenLines, hiddenLinetypeScale, out _);
            }
            catch (System.Exception ex)
            {
                doc?.Editor?.WriteMessage($"\nRevoCAD Section2d warning: {ex.Message}");
                foreach (Entity e in result)
                    e.Dispose();
                result.Clear();
            }
            finally
            {
                if (!sec.IsErased)
                    sec.Erase(true);
            }

            return result;
        }

        private static void DisposeRawEntityArray(Array arr)
        {
            if (arr == null) return;
            foreach (object obj in arr)
            {
                if (obj is DBObject dbo)
                {
                    try { dbo.Dispose(); }
                    catch (System.Exception) { }
                }
            }
        }

        private static void TrySetSectionVisibility(SectionSettings ss, SectionGeometry geom, bool visible)
        {
            try { ss.SetVisibility(SectionType.Section2d, geom, visible); }
            catch (System.Exception) { }
        }

        private static void TrySetSectionHiddenLine(SectionSettings ss, SectionGeometry geom, bool hiddenLine)
        {
            try { ss.SetHiddenLine(SectionType.Section2d, geom, hiddenLine); }
            catch (System.Exception) { }
        }

        private static void CollectArrayEntities(
            Array arr,
            string defaultLayer,
            List<Entity> target,
            bool detectAutoHidden,
            double hiddenLinetypeScale,
            out bool foundAutoHidden)
        {
            foundAutoHidden = false;
            if (arr == null) return;
            foreach (object obj in arr)
            {
                if (!(obj is Entity ent)) continue;

                if (ent is BlockReference br)
                {
                    var exploded = new DBObjectCollection();
                    try { br.Explode(exploded); }
                    catch (System.Exception) { }
                    br.Dispose();

                    foreach (DBObject sub in exploded)
                    {
                        if (sub is Entity subEnt)
                        {
                            if (AssignViewEntityStyle(subEnt, defaultLayer, detectAutoHidden, hiddenLinetypeScale))
                                foundAutoHidden = true;
                            target.Add(subEnt);
                        }
                        else
                        {
                            sub.Dispose();
                        }
                    }
                }
                else
                {
                    if (AssignViewEntityStyle(ent, defaultLayer, detectAutoHidden, hiddenLinetypeScale))
                        foundAutoHidden = true;
                    target.Add(ent);
                }
            }
        }

        private static bool AssignViewEntityStyle(
            Entity ent,
            string defaultLayer,
            bool detectAutoHidden,
            double hiddenLinetypeScale)
        {
            if (ent is Hatch)
            {
                ent.Layer = HatchLayerName;
                ent.ColorIndex = 252;
                return false;
            }

            if (detectAutoHidden && IsAutoHiddenLineEntity(ent))
            {
                MarkAsHiddenLineEntity(ent, hiddenLinetypeScale);
                return true;
            }

            ent.Layer = defaultLayer;
            ent.ColorIndex = 256; // ByLayer
            return false;
        }

        private static bool IsAutoHiddenLineEntity(Entity ent)
        {
            string lt = ent.Linetype ?? string.Empty;
            if (lt.IndexOf("HID", StringComparison.OrdinalIgnoreCase) >= 0 ||
                lt.IndexOf("DASH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                lt.IndexOf("ISO", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return ent.ColorIndex == 1;
        }

        private static void MarkAsHiddenLineEntity(Entity ent, double hiddenLinetypeScale)
        {
            ent.Layer = HiddenLayerName;
            ent.ColorIndex = 256; // ByLayer (Red)
            try { ent.Linetype = "ByLayer"; }
            catch (System.Exception) { }
            try { ent.LinetypeScale = hiddenLinetypeScale; }
            catch (System.Exception) { }
        }

        private static string BuildEntityGeometrySignature(Entity ent)
        {
            try
            {
                string type = ent.GetType().Name;
                if (ent is Circle c)
                {
                    return $"{type}|{c.Center.X:F3},{c.Center.Y:F3},{c.Center.Z:F3}|{c.Radius:F3}";
                }
                if (ent is Curve cv)
                {
                    Point3d p0 = cv.StartPoint;
                    Point3d p1 = cv.EndPoint;
                    Point3d pm = p0;
                    try
                    {
                        double midParam = (cv.StartParam + cv.EndParam) * 0.5;
                        pm = cv.GetPointAtParameter(midParam);
                    }
                    catch (System.Exception) { }

                    string s0 = $"{p0.X:F2},{p0.Y:F2},{p0.Z:F2}";
                    string s1 = $"{p1.X:F2},{p1.Y:F2},{p1.Z:F2}";
                    if (string.CompareOrdinal(s0, s1) > 0)
                    {
                        string tmp = s0;
                        s0 = s1;
                        s1 = tmp;
                    }
                    return $"{type}|{s0}|{s1}|{pm.X:F2},{pm.Y:F2},{pm.Z:F2}";
                }
            }
            catch (System.Exception) { }
            return string.Empty;
        }

        private static void FlattenEntitiesToXYAndCenter(List<Entity> entities)
        {
            if (entities == null || entities.Count == 0) return;

            Extents3d? rawBounds = TryGetCombinedExtents(entities);
            if (!rawBounds.HasValue) return;

            double dx = rawBounds.Value.MaxPoint.X - rawBounds.Value.MinPoint.X;
            double dy = rawBounds.Value.MaxPoint.Y - rawBounds.Value.MinPoint.Y;
            double dz = rawBounds.Value.MaxPoint.Z - rawBounds.Value.MinPoint.Z;

            Matrix3d toXY = Matrix3d.Identity;
            if (dz <= 1e-4)
            {
                // Already flat in XY
                toXY = Matrix3d.Displacement(new Vector3d(0, 0, -rawBounds.Value.MinPoint.Z));
            }
            else if (dy <= 1e-4)
            {
                // Lies in XZ plane -> map (X, Z, -Y) onto (X, Y, Z)
                toXY = Matrix3d.AlignCoordinateSystem(
                    new Point3d(0, rawBounds.Value.MinPoint.Y, 0),
                    Vector3d.XAxis,
                    Vector3d.ZAxis,
                    -Vector3d.YAxis,
                    Point3d.Origin,
                    Vector3d.XAxis,
                    Vector3d.YAxis,
                    Vector3d.ZAxis);
            }
            else if (dx <= 1e-4)
            {
                // Lies in YZ plane -> map (Y, Z, X) onto (X, Y, Z)
                toXY = Matrix3d.AlignCoordinateSystem(
                    new Point3d(rawBounds.Value.MinPoint.X, 0, 0),
                    Vector3d.YAxis,
                    Vector3d.ZAxis,
                    Vector3d.XAxis,
                    Point3d.Origin,
                    Vector3d.XAxis,
                    Vector3d.YAxis,
                    Vector3d.ZAxis);
            }

            if (!toXY.IsEqualTo(Matrix3d.Identity))
            {
                foreach (Entity ent in entities)
                {
                    try { ent.TransformBy(toXY); }
                    catch (System.Exception) { }
                }
            }

            Extents3d? xyBounds = TryGetCombinedExtents(entities);
            if (!xyBounds.HasValue) return;

            double cx = (xyBounds.Value.MinPoint.X + xyBounds.Value.MaxPoint.X) * 0.5;
            double cy = (xyBounds.Value.MinPoint.Y + xyBounds.Value.MaxPoint.Y) * 0.5;
            double cz = xyBounds.Value.MinPoint.Z;

            Matrix3d centerToOrigin = Matrix3d.Displacement(new Vector3d(-cx, -cy, -cz));
            foreach (Entity ent in entities)
            {
                try { ent.TransformBy(centerToOrigin); }
                catch (System.Exception) { }
            }
        }

        private static ObjectId PlaceGeneratedView(
            Transaction tr,
            BlockTable bt,
            BlockTableRecord ms,
            List<Entity> centeredEntities,
            Point3d insertCenter,
            string blockName,
            SolidVariantItem variant,
            string viewKind,
            ViewGenerationOptions options)
        {
            if (centeredEntities == null || centeredEntities.Count == 0)
                return ObjectId.Null;

            Extents3d? localBounds = TryGetCombinedExtents(centeredEntities);
            double localMinY = localBounds?.MinPoint.Y ?? 0.0;
            double localHeight = localBounds.HasValue
                ? Math.Max(0.1, localBounds.Value.MaxPoint.Y - localBounds.Value.MinPoint.Y)
                : 1.0;
            double localWidth = localBounds.HasValue
                ? Math.Max(0.1, localBounds.Value.MaxPoint.X - localBounds.Value.MinPoint.X)
                : 1.0;

            if (options.GroupViewsAsBlocks)
            {
                string uniqueName = EnsureUniqueBlockName(bt, blockName);
                var btr = new BlockTableRecord { Name = uniqueName };
                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);

                foreach (Entity ent in centeredEntities)
                {
                    btr.AppendEntity(ent);
                    tr.AddNewlyCreatedDBObject(ent, true);
                }

                var br = new BlockReference(insertCenter, btrId);
                ObjectId brId = ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);

                AttachViewXData(br, variant.Order, variant.VariantName, viewKind);

                if (options.AddViewLabels)
                {
                    double textH = Math.Max(0.05, Math.Min(localHeight * 0.11, localWidth * 0.055));
                    var label = new DBText
                    {
                        TextString = $"{variant.Order}. {variant.VariantName} · {viewKind.ToUpperInvariant()}",
                        Height = textH,
                        Layer = LabelLayerName,
                        HorizontalMode = TextHorizontalMode.TextCenter,
                        VerticalMode = TextVerticalMode.TextTop,
                        Position = new Point3d(insertCenter.X, insertCenter.Y + localMinY - textH * 1.6, 0.0),
                        AlignmentPoint = new Point3d(insertCenter.X, insertCenter.Y + localMinY - textH * 1.6, 0.0)
                    };
                    label.AdjustAlignment(bt.Database);
                    ms.AppendEntity(label);
                    tr.AddNewlyCreatedDBObject(label, true);
                }

                return brId;
            }
            else
            {
                Matrix3d move = Matrix3d.Displacement(insertCenter.GetAsVector());
                foreach (Entity ent in centeredEntities)
                {
                    ent.TransformBy(move);
                    ms.AppendEntity(ent);
                    tr.AddNewlyCreatedDBObject(ent, true);
                }
                return ObjectId.Null;
            }
        }

        private static string EnsureUniqueBlockName(BlockTable bt, string baseName)
        {
            string clean = SanitizeSymbolName(baseName);
            if (!bt.Has(clean)) return clean;
            int idx = 2;
            while (bt.Has(clean + "_" + idx))
                idx++;
            return clean + "_" + idx;
        }

        private static string SanitizeSymbolName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "REVO_VIEW";
            var chars = new char[raw.Length];
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                chars[i] = char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_';
            }
            return new string(chars);
        }

        private static void AttachViewXData(Entity ent, int order, string variantName, string viewKind)
        {
            try
            {
                ent.XData = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppName),
                    new TypedValue((int)DxfCode.ExtendedDataInteger32, order),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, variantName ?? string.Empty),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, viewKind ?? string.Empty));
            }
            catch (System.Exception) { }
        }

        public static bool TryReadViewXData(Entity ent, out int order, out string variantName, out string viewKind)
        {
            order = 0;
            variantName = string.Empty;
            viewKind = string.Empty;
            if (ent?.XData == null) return false;

            TypedValue[] vals = ent.XData.AsArray();
            for (int i = 0; i < vals.Length; i++)
            {
                if (vals[i].TypeCode == (int)DxfCode.ExtendedDataRegAppName &&
                    string.Equals(Convert.ToString(vals[i].Value), RegAppName, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < vals.Length) order = Convert.ToInt32(vals[i + 1].Value);
                    if (i + 2 < vals.Length) variantName = Convert.ToString(vals[i + 2].Value) ?? string.Empty;
                    if (i + 3 < vals.Length) viewKind = Convert.ToString(vals[i + 3].Value) ?? string.Empty;
                    return true;
                }
            }
            return false;
        }

        private static List<Solid3d> PrepareUnifiedOrIndividualSolids(List<Solid3d> clones)
        {
            var prepared = new List<Solid3d>();
            if (clones.Count == 0) return prepared;

            if (clones.Count == 1)
            {
                prepared.Add(clones[0]);
                return prepared;
            }

            // Only boolean-unite solids whose bounding boxes touch or overlap; keep disjoint solids separate
            Solid3d master = clones[0];
            Extents3d masterExt = master.GeometricExtents;
            var remaining = new List<Solid3d>();

            for (int i = 1; i < clones.Count; i++)
            {
                bool overlaps = false;
                try
                {
                    Extents3d cExt = clones[i].GeometricExtents;
                    overlaps = ExtentsOverlap(masterExt, cExt, 0.05);
                }
                catch (System.Exception) { }

                if (!overlaps)
                {
                    remaining.Add(clones[i]);
                    continue;
                }

                try
                {
                    master.BooleanOperation(BooleanOperationType.BoolUnite, clones[i]);
                    masterExt = master.GeometricExtents;
                    clones[i].Dispose();
                }
                catch (System.Exception)
                {
                    remaining.Add(clones[i]);
                }
            }

            prepared.Add(master);
            prepared.AddRange(remaining);
            return prepared;
        }

        public static bool AreEntitiesSpatiallySeparated(Document doc, IList<ObjectId> ids)
        {
            if (doc == null || ids == null || ids.Count < 2) return false;
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                var boxes = new List<Extents3d>();
                foreach (ObjectId id in ids)
                {
                    if (id.IsNull || id.IsErased) continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    if (ent == null) continue;
                    try { boxes.Add(ent.GeometricExtents); }
                    catch (System.Exception) { }
                }
                tr.Commit();

                if (boxes.Count < 2) return false;
                for (int i = 0; i < boxes.Count; i++)
                {
                    bool touchesAny = false;
                    for (int j = 0; j < boxes.Count; j++)
                    {
                        if (i == j) continue;
                        if (ExtentsOverlap(boxes[i], boxes[j], 0.1))
                        {
                            touchesAny = true;
                            break;
                        }
                    }
                    if (!touchesAny)
                        return true;
                }
                return false;
            }
        }

        public static List<SolidVariantItem> SplitEntitiesLeftToRight(Document doc, IList<ObjectId> ids)
        {
            return BuildVariantsOrderedLeftToRight(doc, ids);
        }

        private static bool ExtentsOverlap(Extents3d a, Extents3d b, double tolerance)
        {
            return a.MinPoint.X - tolerance <= b.MaxPoint.X && a.MaxPoint.X + tolerance >= b.MinPoint.X &&
                   a.MinPoint.Y - tolerance <= b.MaxPoint.Y && a.MaxPoint.Y + tolerance >= b.MinPoint.Y &&
                   a.MinPoint.Z - tolerance <= b.MaxPoint.Z && a.MaxPoint.Z + tolerance >= b.MinPoint.Z;
        }

        private static List<Solid3d> CollectTransformedSolidClones(Transaction tr, IList<ObjectId> ids)
        {
            var result = new List<Solid3d>();
            if (ids == null) return result;

            foreach (ObjectId id in ids)
            {
                if (id.IsNull || id.IsErased) continue;
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                CollectSolidsRecursive(tr, ent, Matrix3d.Identity, result);
            }
            return result;
        }

        private static void CollectSolidsRecursive(Transaction tr, Entity ent, Matrix3d transform, List<Solid3d> result)
        {
            if (ent == null || !ent.Visible) return;

            if (ent is Solid3d solid)
            {
                var clone = solid.Clone() as Solid3d;
                if (clone != null)
                {
                    if (!transform.IsEqualTo(Matrix3d.Identity))
                    {
                        try
                        {
                            clone.TransformBy(transform);
                        }
                        catch (System.Exception)
                        {
                            CoordinateSystem3d cs = transform.CoordinateSystem3d;
                            double avgScale = Math.Max(1e-6, (cs.Xaxis.Length + cs.Yaxis.Length + cs.Zaxis.Length) / 3.0);
                            Vector3d xU = cs.Xaxis.GetNormal() * avgScale;
                            Vector3d yU = cs.Yaxis.GetNormal() * avgScale;
                            Vector3d zU = cs.Zaxis.GetNormal() * avgScale;
                            var safeXform = Matrix3d.AlignCoordinateSystem(
                                Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
                                cs.Origin, xU, yU, zU);
                            try { clone.TransformBy(safeXform); }
                            catch (System.Exception) { }
                        }
                    }
                    result.Add(clone);
                }
                return;
            }

            if (ent is BlockReference br)
            {
                Matrix3d nextXform = transform * br.BlockTransform;
                var btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return;

                foreach (ObjectId subId in btr)
                {
                    Entity sub = tr.GetObject(subId, OpenMode.ForRead, false) as Entity;
                    CollectSolidsRecursive(tr, sub, nextXform, result);
                }
            }
        }

        private static bool IsValidSourceEntity(Transaction tr, Entity ent)
        {
            if (ent == null || !ent.Visible) return false;
            if (ent is Solid3d) return true;
            if (ent is BlockReference br)
            {
                var btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return false;
                foreach (ObjectId subId in btr)
                {
                    Entity sub = tr.GetObject(subId, OpenMode.ForRead, false) as Entity;
                    if (IsValidSourceEntity(tr, sub))
                        return true;
                }
            }
            return false;
        }

        private static Extents3d ComputeCombinedExtents(IList<Solid3d> solids)
        {
            Extents3d ext = solids[0].GeometricExtents;
            for (int i = 1; i < solids.Count; i++)
                ext.AddExtents(solids[i].GeometricExtents);
            return ext;
        }

        private static Extents3d? TryGetCombinedExtents(IList<Entity> entities)
        {
            Extents3d? combined = null;
            foreach (Entity ent in entities)
            {
                try
                {
                    Extents3d e = ent.GeometricExtents;
                    if (!combined.HasValue)
                        combined = e;
                    else
                    {
                        Extents3d tmp = combined.Value;
                        tmp.AddExtents(e);
                        combined = tmp;
                    }
                }
                catch (System.Exception) { }
            }
            return combined;
        }

        private static void EnsureRegApp(Database db, Transaction tr, string regAppName)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(regAppName)) return;
            rat.UpgradeOpen();
            var record = new RegAppTableRecord { Name = regAppName };
            rat.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
        }

        private static string EnsureHiddenLinetype(Database db, Transaction tr)
        {
            var ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            string[] candidates = { HiddenLinetypeName, "DASHED", "ACAD_ISO02W100" };
            foreach (string name in candidates)
            {
                if (ltt.Has(name))
                    return name;
            }

            foreach (string linFile in new[] { "acad.lin", "acadiso.lin" })
            {
                try
                {
                    db.LoadLineTypeFile(HiddenLinetypeName, linFile);
                    ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                    if (ltt.Has(HiddenLinetypeName))
                        return HiddenLinetypeName;
                }
                catch (System.Exception) { }
            }

            try
            {
                ltt.UpgradeOpen();
                var ltr = new LinetypeTableRecord
                {
                    Name = HiddenLinetypeName,
                    AsciiDescription = "Hidden __ __ __ __ __ __",
                    PatternLength = 0.375,
                    NumDashes = 2
                };
                ltr.SetDashLengthAt(0, 0.25);
                ltr.SetDashLengthAt(1, -0.125);
                ltt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
                return HiddenLinetypeName;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex, string linetypeName = null)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            ObjectId ltId = ObjectId.Null;
            if (!string.IsNullOrWhiteSpace(linetypeName))
            {
                var ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                if (ltt.Has(linetypeName))
                    ltId = ltt[linetypeName];
            }

            if (lt.Has(layerName))
            {
                var existing = (LayerTableRecord)tr.GetObject(lt[layerName], OpenMode.ForRead);
                bool needLt = !ltId.IsNull && existing.LinetypeObjectId != ltId;
                bool needColor = string.Equals(layerName, LabelLayerName, StringComparison.OrdinalIgnoreCase) &&
                                 existing.Color != null && existing.Color.ColorIndex == 4;

                if (needLt || needColor)
                {
                    existing.UpgradeOpen();
                    if (needLt) existing.LinetypeObjectId = ltId;
                    if (needColor)
                        existing.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, colorIndex);
                }
                return;
            }

            lt.UpgradeOpen();
            var ltr = new LayerTableRecord
            {
                Name = layerName,
                Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, colorIndex)
            };
            if (!ltId.IsNull)
                ltr.LinetypeObjectId = ltId;

            lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
        }

        public static void HighlightVariantEntities(Document doc, IEnumerable<SolidVariantItem> items, bool highlight)
        {
            if (doc == null || items == null) return;
            using (Transaction tr = doc.TransactionManager.StartTransaction())
            {
                foreach (SolidVariantItem item in items)
                {
                    foreach (ObjectId id in item.SourceEntityIds)
                    {
                        if (id.IsNull || id.IsErased) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                        if (ent == null) continue;
                        if (highlight) ent.Highlight();
                        else ent.Unhighlight();
                    }
                }
                tr.Commit();
            }
            doc.Editor.UpdateScreen();
        }

        private static double Clamp01(double value)
        {
            if (value < 0.02) return 0.02;
            if (value > 0.98) return 0.98;
            return value;
        }
    }
}
