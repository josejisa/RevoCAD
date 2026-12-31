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
                // 2.0 gives crisp curved profiles without triggering ACIS HLR tessellation failures seen at 8.0
                try { AcadApp.SetSystemVariable("FACETRES", 2.0); }
                catch (System.Exception) { }

                using (doc.LockDocument())
                {
                    Database db = doc.Database;

                    using (Transaction setupTr = db.TransactionManager.StartTransaction())
                    {
                        EnsureRegApp(db, setupTr, RegAppName);
                        string hiddenLt = EnsureHiddenLinetype(db, setupTr);
                        EnsureLayer(db, setupTr, CutLayerName, 7);
                        EnsureLayer(db, setupTr, VisibleLayerName, 7);
                        EnsureLayer(db, setupTr, HiddenLayerName, 1, hiddenLt);
                        EnsureLayer(db, setupTr, HatchLayerName, 252);
                        EnsureLayer(db, setupTr, LabelLayerName, 8);
                        setupTr.Commit();
                    }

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

                        double colCenterX = originPoint.X + colIdx * stepX + maxSpanX * 0.5;
                        colIdx++;

                        List<Solid3d> rawClones;
                        using (Transaction readTr = db.TransactionManager.StartTransaction())
                        {
                            rawClones = CollectTransformedSolidClones(readTr, variant.SourceEntityIds);
                            readTr.Commit();
                        }

                        if (rawClones.Count == 0)
                        {
                            variant.ViewsStatus = "No Solid3d";
                            failedVariants.Add($"#{variant.Order} {variant.VariantName} (No Solid3d)");
                            continue;
                        }

                        bool hadMultipleClones = rawClones.Count > 1;
                        List<Solid3d> workSolids = hadMultipleClones
                            ? PrepareUnifiedOrIndividualSolids(rawClones)
                            : rawClones;

                        CenterSolidsAtOrigin(workSolids);
                        Extents3d bounds = ComputeCombinedExtents(workSolids);

                        List<Entity> secEnts = new List<Entity>();
                        List<Entity> planEnts = new List<Entity>();

                        try
                        {
                            if (options.GenerateSideSection)
                                secEnts = ExtractSection2dEntities(doc, workSolids, bounds, isPlanView: false, options: options);

                            if (options.GenerateFloorPlan)
                                planEnts = ExtractSection2dEntities(doc, workSolids, bounds, isPlanView: true, options: options);
                        }
                        finally
                        {
                            DisposeSolidList(workSolids);
                        }

                        // If Boolean union across a multi-solid assembly caused Section2d to miss, retry on raw un-unioned solids
                        bool needRetryUnunioned = hadMultipleClones &&
                            ((options.GenerateSideSection && secEnts.Count == 0) ||
                             (options.GenerateFloorPlan && planEnts.Count == 0));

                        if (needRetryUnunioned)
                        {
                            List<Solid3d> ununionedClones;
                            using (Transaction readTr = db.TransactionManager.StartTransaction())
                            {
                                ununionedClones = CollectTransformedSolidClones(readTr, variant.SourceEntityIds);
                                readTr.Commit();
                            }

                            if (ununionedClones.Count > 0)
                            {
                                CenterSolidsAtOrigin(ununionedClones);
                                Extents3d rawBounds = ComputeCombinedExtents(ununionedClones);
                                try
                                {
                                    if (options.GenerateSideSection && secEnts.Count == 0)
                                        secEnts = ExtractSection2dEntities(doc, ununionedClones, rawBounds, isPlanView: false, options: options);
                                    if (options.GenerateFloorPlan && planEnts.Count == 0)
                                        planEnts = ExtractSection2dEntities(doc, ununionedClones, rawBounds, isPlanView: true, options: options);
                                }
                                finally
                                {
                                    DisposeSolidList(ununionedClones);
                                }
                            }
                        }

                        bool hasSection = false;
                        bool hasPlan = false;

                        using (Transaction placeTr = db.TransactionManager.StartTransaction())
                        {
                            var bt = (BlockTable)placeTr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                            var ms = (BlockTableRecord)placeTr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            if (options.GenerateSideSection && secEnts.Count > 0)
                            {
                                ObjectId viewId = PlaceGeneratedView(
                                    placeTr,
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
                            else
                            {
                                DisposeEntityList(secEnts);
                            }

                            if (options.GenerateFloorPlan && planEnts.Count > 0)
                            {
                                ObjectId viewId = PlaceGeneratedView(
                                    placeTr,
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
                            else
                            {
                                DisposeEntityList(planEnts);
                            }

                            placeTr.Commit();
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

        private static void CenterSolidsAtOrigin(IList<Solid3d> solids)
        {
            if (solids == null || solids.Count == 0) return;
            Extents3d ext = ComputeCombinedExtents(solids);
            var center = new Point3d(
                (ext.MinPoint.X + ext.MaxPoint.X) * 0.5,
                (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5,
                (ext.MinPoint.Z + ext.MaxPoint.Z) * 0.5);
            Vector3d shift = Point3d.Origin - center;
            if (shift.Length <= 1e-6) return;

            Matrix3d disp = Matrix3d.Displacement(shift);
            foreach (Solid3d s in solids)
            {
                try { s.TransformBy(disp); }
                catch (System.Exception) { }
            }
        }

        private static void DisposeSolidList(IList<Solid3d> solids)
        {
            if (solids == null) return;
            foreach (Solid3d s in solids)
            {
                try { s?.Dispose(); }
                catch (System.Exception) { }
            }
        }

        private static void DisposeEntityList(IList<Entity> ents)
        {
            if (ents == null) return;
            foreach (Entity e in ents)
            {
                try { e?.Dispose(); }
                catch (System.Exception) { }
            }
            ents.Clear();
        }

        private static List<Entity> ExtractSection2dEntities(
            Document doc,
            IList<Solid3d> workSolids,
            Extents3d bounds,
            bool isPlanView,
            ViewGenerationOptions options)
        {
            var collected = new List<Entity>();
            if (workSolids == null || workSolids.Count == 0) return collected;

            bool isFrontXY = string.Equals(options.SectionDirection, "FrontXY", StringComparison.OrdinalIgnoreCase);
            bool isLeftYZ = string.Equals(options.SectionDirection, "LeftYZ", StringComparison.OrdinalIgnoreCase);
            bool isTopProjectionPlan = isPlanView && !string.Equals(options.PlanMode, "MidCut", StringComparison.OrdinalIgnoreCase);

            foreach (Solid3d solid in workSolids)
            {
                if (solid == null) continue;

                Extents3d sb = bounds;
                try { sb = solid.GeometricExtents; }
                catch (System.Exception) { }

                double dx = Math.Max(0.1, sb.MaxPoint.X - sb.MinPoint.X);
                double dy = Math.Max(0.1, sb.MaxPoint.Y - sb.MinPoint.Y);
                double dz = Math.Max(0.1, sb.MaxPoint.Z - sb.MinPoint.Z);
                double maxDim = Math.Max(dx, Math.Max(dy, dz));
                double hiddenLtScale = Math.Max(0.04, maxDim * 0.05);

                List<Entity> pass = isTopProjectionPlan
                    ? ExtractTopProjectionEntities(doc, solid, sb, isFrontXY, options, hiddenLtScale)
                    : ExtractCrossSectionEntities(doc, solid, sb, isFrontXY, isLeftYZ, isPlanView, options, hiddenLtScale);

                if (pass != null && pass.Count > 0)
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

        private static List<Entity> ExtractCrossSectionEntities(
            Document doc,
            Solid3d solid,
            Extents3d sb,
            bool isFrontXY,
            bool isLeftYZ,
            bool isPlanView,
            ViewGenerationOptions options,
            double hiddenLtScale)
        {
            double baseRatio = isPlanView
                ? Clamp01(options.PlanCutOffsetRatio)
                : Clamp01(options.SectionCutOffsetRatio);

            double[] ratios = { baseRatio, Clamp01(baseRatio + 0.007), Clamp01(baseRatio - 0.007) };
            List<Entity> pass = null;

            // Stage 1: FACETRES 2.0 with requested Hidden Lines + Tangency
            foreach (double r in ratios)
            {
                BuildCutSpecification(
                    sb, isFrontXY, isLeftYZ, isPlanView, isMidCutPlan: true, topPlaneMode: 0, ratio: r, flipDirection: false,
                    out Point3dCollection pts, out Vector3d verticalDir,
                    out double depthAbove, out double depthBelow,
                    out bool includeCutBoundary, out bool includeCutHatch);

                pass = RunSection2dIsolated(
                    doc, solid, pts, verticalDir, depthAbove, depthBelow,
                    includeCutBoundary, options.IncludeSectionHatch && includeCutHatch,
                    options.ShowHiddenLines, true, hiddenLtScale, null);

                if (pass.Count > 0) return pass;
            }

            // Stage 2: Flip viewing direction at baseRatio
            BuildCutSpecification(
                sb, isFrontXY, isLeftYZ, isPlanView, isMidCutPlan: true, topPlaneMode: 0, ratio: baseRatio, flipDirection: true,
                out Point3dCollection fPts, out Vector3d fVert,
                out double fAbove, out double fBelow,
                out bool fBoundary, out bool fHatch);

            pass = RunSection2dIsolated(
                doc, solid, fPts, fVert, fAbove, fBelow,
                fBoundary, options.IncludeSectionHatch && fHatch,
                options.ShowHiddenLines, true, hiddenLtScale, null);
            if (pass.Count > 0) return pass;

            // Stage 3: Drop FACETRES to 0.5 and disable tangency / hidden lines to bypass ACIS HLR failures
            try
            {
                try { AcadApp.SetSystemVariable("FACETRES", 0.5); }
                catch (System.Exception) { }

                foreach (double r in new[] { baseRatio, Clamp01(baseRatio + 0.007) })
                {
                    BuildCutSpecification(
                        sb, isFrontXY, isLeftYZ, isPlanView, isMidCutPlan: true, topPlaneMode: 0, ratio: r, flipDirection: false,
                        out Point3dCollection pts, out Vector3d verticalDir,
                        out double depthAbove, out double depthBelow,
                        out bool includeCutBoundary, out bool includeCutHatch);

                    if (options.ShowHiddenLines)
                    {
                        pass = RunSection2dIsolated(
                            doc, solid, pts, verticalDir, depthAbove, depthBelow,
                            includeCutBoundary, options.IncludeSectionHatch && includeCutHatch,
                            true, false, hiddenLtScale, null);
                        if (pass.Count > 0) return pass;
                    }

                    pass = RunSection2dIsolated(
                        doc, solid, pts, verticalDir, depthAbove, depthBelow,
                        includeCutBoundary, options.IncludeSectionHatch && includeCutHatch,
                        false, false, hiddenLtScale, null);
                    if (pass.Count > 0) return pass;
                }
            }
            finally
            {
                try { AcadApp.SetSystemVariable("FACETRES", 2.0); }
                catch (System.Exception) { }
            }

            // Stage 4: Exact ACIS GetSection(Plane) boundary slice fallback (cut section only)
            pass = new List<Entity>();
            foreach (double r in ratios)
            {
                BuildCutSpecification(
                    sb, isFrontXY, isLeftYZ, isPlanView, isMidCutPlan: true, topPlaneMode: 0, ratio: r, flipDirection: false,
                    out Point3dCollection pts, out Vector3d verticalDir,
                    out _, out _, out _, out _);

                try
                {
                    Vector3d lineDir = (pts[1] - pts[0]).GetNormal();
                    Vector3d planeNormal = lineDir.CrossProduct(verticalDir).GetNormal();
                    var cutPlane = new Plane(pts[0], planeNormal);
                    using (Region reg = solid.GetSection(cutPlane))
                    {
                        if (reg != null)
                        {
                            ExplodeRegionRecursive(reg, CutLayerName, pass);
                            if (pass.Count > 0) return pass;
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    doc?.Editor?.WriteMessage($"\nRevoCAD GetSection fallback skipped: {ex.Message}");
                }
            }

            return pass;
        }

        private static List<Entity> ExtractTopProjectionEntities(
            Document doc,
            Solid3d solid,
            Extents3d sb,
            bool isFrontXY,
            ViewGenerationOptions options,
            double hiddenLtScale)
        {
            List<Entity> pass = null;

            // Mode 0: Plane slightly above solid (+0.02)
            // Mode 1: Plane tangent to top face (+0.00)
            // Mode 2: Plane 0.4% just inside top skin (guarantees plane intersects solid while projecting full body below!)
            int[] modes = { 0, 1, 2 };
            foreach (int mode in modes)
            {
                BuildCutSpecification(
                    sb, isFrontXY, isLeftYZ: false, isPlanView: true, isMidCutPlan: false, topPlaneMode: mode, ratio: 0.5, flipDirection: false,
                    out Point3dCollection pts, out Vector3d verticalDir,
                    out double depthAbove, out double depthBelow,
                    out _, out _);

                bool intersectTopRim = (mode == 2);
                pass = RunSection2dIsolated(
                    doc, solid, pts, verticalDir, depthAbove, depthBelow,
                    includeCutBoundary: intersectTopRim,
                    includeCutHatch: false,
                    showHiddenLines: options.ShowHiddenLines,
                    includeTangencyLines: true,
                    hiddenLinetypeScale: hiddenLtScale,
                    cutBoundaryLayerOverride: VisibleLayerName);

                if (pass.Count > 0) return pass;
            }

            // Retry with FACETRES 0.5 and simplified settings on guaranteed-intersecting Mode 2 -> Mode 0
            try
            {
                try { AcadApp.SetSystemVariable("FACETRES", 0.5); }
                catch (System.Exception) { }

                foreach (int mode in new[] { 2, 0 })
                {
                    BuildCutSpecification(
                        sb, isFrontXY, isLeftYZ: false, isPlanView: true, isMidCutPlan: false, topPlaneMode: mode, ratio: 0.5, flipDirection: false,
                        out Point3dCollection pts, out Vector3d verticalDir,
                        out double depthAbove, out double depthBelow,
                        out _, out _);

                    bool intersectTopRim = (mode == 2);
                    if (options.ShowHiddenLines)
                    {
                        pass = RunSection2dIsolated(
                            doc, solid, pts, verticalDir, depthAbove, depthBelow,
                            includeCutBoundary: intersectTopRim,
                            includeCutHatch: false,
                            showHiddenLines: true,
                            includeTangencyLines: false,
                            hiddenLinetypeScale: hiddenLtScale,
                            cutBoundaryLayerOverride: VisibleLayerName);
                        if (pass.Count > 0) return pass;
                    }

                    pass = RunSection2dIsolated(
                        doc, solid, pts, verticalDir, depthAbove, depthBelow,
                        includeCutBoundary: intersectTopRim,
                        includeCutHatch: false,
                        showHiddenLines: false,
                        includeTangencyLines: false,
                        hiddenLinetypeScale: hiddenLtScale,
                        cutBoundaryLayerOverride: VisibleLayerName);
                    if (pass.Count > 0) return pass;
                }
            }
            finally
            {
                try { AcadApp.SetSystemVariable("FACETRES", 2.0); }
                catch (System.Exception) { }
            }

            // True Full Top Projection Fallback (B-Rep planar edge projection + multi-height slices; NEVER a hollow single MidCut slice)
            return ExtractTopProjectionBrepAndSlices(solid, sb, isFrontXY);
        }

        private static List<Entity> ExtractTopProjectionBrepAndSlices(Solid3d solid, Extents3d sb, bool isFrontXY)
        {
            var result = new List<Entity>();
            var seenSigs = new HashSet<string>(StringComparer.Ordinal);
            if (solid == null) return result;

            Vector3d viewNormal = isFrontXY ? Vector3d.YAxis : Vector3d.ZAxis;
            Point3d projOrigin = isFrontXY ? new Point3d(0.0, sb.MaxPoint.Y, 0.0) : new Point3d(0.0, 0.0, sb.MaxPoint.Z);
            var targetPlane = new Plane(projOrigin, viewNormal);

            // 1. Project planar face edges from exploded Regions
            try
            {
                using (Solid3d copy = (Solid3d)solid.Clone())
                {
                    var rawCurves = new List<Entity>();
                    ExplodeSolidCurvesRecursive(copy, rawCurves);
                    foreach (Entity raw in rawCurves)
                    {
                        if (raw is Curve cv)
                        {
                            try
                            {
                                Curve proj = cv.GetOrthoProjectedCurve(targetPlane);
                                if (proj != null)
                                {
                                    proj.Layer = VisibleLayerName;
                                    proj.ColorIndex = 256;
                                    AddUniqueEntity(proj, result, seenSigs);
                                }
                            }
                            catch (System.Exception) { }
                        }
                        raw.Dispose();
                    }
                }
            }
            catch (System.Exception) { }

            // 2. Capture horizontal cross-sections across key depths so cylindrical/hub silhouettes appear cleanly
            double minAxis = isFrontXY ? sb.MinPoint.Y : sb.MinPoint.Z;
            double span = Math.Max(0.1, isFrontXY ? (sb.MaxPoint.Y - sb.MinPoint.Y) : (sb.MaxPoint.Z - sb.MinPoint.Z));
            double[] sliceFractions = { 0.04, 0.14, 0.30, 0.50, 0.72, 0.88, 0.96 };

            foreach (double frac in sliceFractions)
            {
                double coord = minAxis + span * frac;
                Point3d origin = isFrontXY
                    ? new Point3d(0.0, coord, 0.0)
                    : new Point3d(0.0, 0.0, coord);

                try
                {
                    using (Region reg = solid.GetSection(new Plane(origin, viewNormal)))
                    {
                        if (reg == null) continue;
                        var sliceEnts = new List<Entity>();
                        ExplodeRegionRecursive(reg, VisibleLayerName, sliceEnts);
                        foreach (Entity ent in sliceEnts)
                        {
                            if (ent is Curve cv)
                            {
                                try
                                {
                                    Curve proj = cv.GetOrthoProjectedCurve(targetPlane);
                                    if (proj != null)
                                    {
                                        proj.Layer = VisibleLayerName;
                                        proj.ColorIndex = 256;
                                        AddUniqueEntity(proj, result, seenSigs);
                                    }
                                }
                                catch (System.Exception) { }
                            }
                            ent.Dispose();
                        }
                    }
                }
                catch (System.Exception) { }
            }

            return result;
        }

        private static void ExplodeSolidCurvesRecursive(Entity source, List<Entity> target)
        {
            if (source == null) return;
            var exploded = new DBObjectCollection();
            try { source.Explode(exploded); }
            catch (System.Exception) { return; }

            foreach (DBObject obj in exploded)
            {
                if (obj is Curve cv)
                {
                    target.Add(cv);
                }
                else if (obj is Entity subEnt && (obj is Region || obj is Body || obj is Autodesk.AutoCAD.DatabaseServices.Surface))
                {
                    ExplodeSolidCurvesRecursive(subEnt, target);
                    subEnt.Dispose();
                }
                else
                {
                    obj.Dispose();
                }
            }
        }

        private static void AddUniqueEntity(Entity ent, List<Entity> target, HashSet<string> seenSigs)
        {
            if (ent == null) return;
            if (ent is Curve cv && !cv.Closed)
            {
                try
                {
                    if (cv.StartPoint.DistanceTo(cv.EndPoint) < 1e-5)
                    {
                        ent.Dispose();
                        return;
                    }
                }
                catch (System.Exception) { }
            }
            string sig = BuildEntityGeometrySignature(ent);
            if (!string.IsNullOrEmpty(sig))
            {
                if (!seenSigs.Add(sig))
                {
                    ent.Dispose();
                    return;
                }
            }
            target.Add(ent);
        }

        private static void BuildCutSpecification(
            Extents3d sb,
            bool isFrontXY,
            bool isLeftYZ,
            bool isPlanView,
            bool isMidCutPlan,
            int topPlaneMode,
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
                includeCutHatch = true;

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
                if (isFrontXY)
                {
                    double cutY;
                    if (isMidCutPlan)
                        cutY = sb.MinPoint.Y + dy * ratio;
                    else if (topPlaneMode == 0)
                        cutY = sb.MaxPoint.Y + 0.02;
                    else if (topPlaneMode == 1)
                        cutY = sb.MaxPoint.Y;
                    else
                        cutY = sb.MaxPoint.Y - Math.Min(0.015, dy * 0.004);

                    pts.Add(new Point3d(sb.MinPoint.X - pad, cutY, cz));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cutY, cz));
                    verticalDir = Vector3d.ZAxis;
                    depthAbove = dy * 2.0 + 1.0;
                    depthBelow = dy * 2.0 + 1.0;
                }
                else
                {
                    double cutZ;
                    if (isMidCutPlan)
                        cutZ = sb.MinPoint.Z + dz * ratio;
                    else if (topPlaneMode == 0)
                        cutZ = sb.MaxPoint.Z + 0.02;
                    else if (topPlaneMode == 1)
                        cutZ = sb.MaxPoint.Z;
                    else
                        cutZ = sb.MaxPoint.Z - Math.Min(0.015, dz * 0.004);

                    pts.Add(new Point3d(sb.MinPoint.X - pad, cy, cutZ));
                    pts.Add(new Point3d(sb.MaxPoint.X + pad, cy, cutZ));
                    verticalDir = Vector3d.YAxis;
                    depthAbove = dz * 2.0 + 1.0;
                    depthBelow = dz * 2.0 + 1.0;
                }

                includeCutBoundary = isMidCutPlan;
                includeCutHatch = isMidCutPlan;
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

        private static List<Entity> RunSection2dIsolated(
            Document doc,
            Solid3d sourceSolid,
            Point3dCollection pts,
            Vector3d verticalDir,
            double depthAbove,
            double depthBelow,
            bool includeCutBoundary,
            bool includeCutHatch,
            bool showHiddenLines,
            bool includeTangencyLines,
            double hiddenLinetypeScale,
            string cutBoundaryLayerOverride)
        {
            bool anyAutoTaggedHidden;
            List<Entity> bgList;
            List<Entity> result = RunSection2dSingleTransactionPass(
                doc, sourceSolid, pts, verticalDir, depthAbove, depthBelow,
                includeCutBoundary, includeCutHatch, showHiddenLines, includeTangencyLines,
                hiddenLinetypeScale, cutBoundaryLayerOverride,
                out anyAutoTaggedHidden, out bgList);

            if (showHiddenLines && bgList.Count > 0 && !anyAutoTaggedHidden)
            {
                // Run visible-only diff in a separate fresh transaction so SectionSettings is never mutated mid-section
                bool unused;
                List<Entity> visBgList;
                List<Entity> visAll = RunSection2dSingleTransactionPass(
                    doc, sourceSolid, pts, verticalDir, depthAbove, depthBelow,
                    includeCutBoundary, includeCutHatch, false, includeTangencyLines,
                    hiddenLinetypeScale, cutBoundaryLayerOverride,
                    out unused, out visBgList);

                var visibleSigs = new HashSet<string>(StringComparer.Ordinal);
                foreach (Entity ve in visBgList)
                {
                    string sig = BuildEntityGeometrySignature(ve);
                    if (!string.IsNullOrEmpty(sig))
                        visibleSigs.Add(sig);
                }
                DisposeEntityList(visAll);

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

            return result;
        }

        private static List<Entity> RunSection2dSingleTransactionPass(
            Document doc,
            Solid3d sourceSolid,
            Point3dCollection pts,
            Vector3d verticalDir,
            double depthAbove,
            double depthBelow,
            bool includeCutBoundary,
            bool includeCutHatch,
            bool showHiddenLines,
            bool includeTangencyLines,
            double hiddenLinetypeScale,
            string cutBoundaryLayerOverride,
            out bool anyAutoTaggedHidden,
            out List<Entity> bgOnlyList)
        {
            anyAutoTaggedHidden = false;
            bgOnlyList = new List<Entity>();
            var result = new List<Entity>();

            Database db = doc.Database;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    var tempSolid = (Solid3d)sourceSolid.Clone();
                    ObjectId solidId = ms.AppendEntity(tempSolid);
                    tr.AddNewlyCreatedDBObject(tempSolid, true);

                    var sec = new Section(pts, verticalDir)
                    {
                        State = SectionState.Plane
                    };
                    ms.AppendEntity(sec);
                    tr.AddNewlyCreatedDBObject(sec, true);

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
                    sec.GenerateSectionGeometry(tempSolid, out flEnts, out bgEnts, out fgEnts, out ftEnts, out ctEnts);

                    string flLayer = string.IsNullOrEmpty(cutBoundaryLayerOverride) ? CutLayerName : cutBoundaryLayerOverride;
                    CollectClonedEntities(flEnts, flLayer, result, showHiddenLines, hiddenLinetypeScale, out _);
                    CollectClonedEntities(bgEnts, VisibleLayerName, bgOnlyList, showHiddenLines, hiddenLinetypeScale, out anyAutoTaggedHidden);
                    result.AddRange(bgOnlyList);
                    CollectClonedEntities(fgEnts, VisibleLayerName, result, showHiddenLines, hiddenLinetypeScale, out _);
                    CollectClonedEntities(ftEnts, HatchLayerName, result, false, hiddenLinetypeScale, out _);
                    CollectClonedEntities(ctEnts, VisibleLayerName, result, showHiddenLines, hiddenLinetypeScale, out _);
                }
                catch (System.Exception ex)
                {
                    doc?.Editor?.WriteMessage($"\nRevoCAD Section2d warning: {ex.Message}");
                    DisposeEntityList(result);
                    bgOnlyList.Clear();
                }
                finally
                {
                    // Always abort cleanly so temporary Section/Solid objects leave zero trace or dirty ACIS state
                    try { tr.Abort(); }
                    catch (System.Exception) { }
                }
            }

            return result;
        }

        private static void CollectClonedEntities(
            Array arr,
            string defaultLayer,
            List<Entity> target,
            bool detectAutoHidden,
            double hiddenLinetypeScale,
            out bool foundAutoHidden)
        {
            var raw = new List<Entity>();
            CollectArrayEntities(arr, defaultLayer, raw, detectAutoHidden, hiddenLinetypeScale, out foundAutoHidden);

            foreach (Entity ent in raw)
            {
                if (ent == null) continue;
                try
                {
                    Entity copy = ent.Clone() as Entity;
                    if (copy != null)
                    {
                        copy.Layer = ent.Layer;
                        copy.ColorIndex = ent.ColorIndex;
                        if (!string.IsNullOrEmpty(ent.Linetype))
                        {
                            try { copy.Linetype = ent.Linetype; }
                            catch (System.Exception) { }
                        }
                        try { copy.LinetypeScale = ent.LinetypeScale; }
                        catch (System.Exception) { }
                        target.Add(copy);
                        ent.Dispose();
                    }
                    else
                    {
                        target.Add(ent);
                    }
                }
                catch (System.Exception)
                {
                    target.Add(ent);
                }
            }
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
                    AppendViewLabel(tr, bt.Database, ms, insertCenter, localMinY, localHeight, localWidth, variant, viewKind);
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

                if (options.AddViewLabels)
                {
                    AppendViewLabel(tr, bt.Database, ms, insertCenter, localMinY, localHeight, localWidth, variant, viewKind);
                }

                return ObjectId.Null;
            }
        }

        private static void AppendViewLabel(
            Transaction tr,
            Database db,
            BlockTableRecord ms,
            Point3d insertCenter,
            double localMinY,
            double localHeight,
            double localWidth,
            SolidVariantItem variant,
            string viewKind)
        {
            double textH = Math.Max(0.035, Math.Min(localHeight * 0.055, localWidth * 0.028));
            double yPos = insertCenter.Y + localMinY - textH * 1.9;
            var label = new DBText
            {
                TextString = $"{variant.Order}. {variant.VariantName} - {viewKind.ToUpperInvariant()}",
                Height = textH,
                WidthFactor = 0.88,
                Layer = LabelLayerName,
                ColorIndex = 256,
                HorizontalMode = TextHorizontalMode.TextCenter,
                VerticalMode = TextVerticalMode.TextTop,
                Position = new Point3d(insertCenter.X, yPos, 0.0),
                AlignmentPoint = new Point3d(insertCenter.X, yPos, 0.0)
            };
            label.AdjustAlignment(db);
            ms.AppendEntity(label);
            tr.AddNewlyCreatedDBObject(label, true);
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
                                 existing.Color != null && existing.Color.ColorIndex != colorIndex;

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
