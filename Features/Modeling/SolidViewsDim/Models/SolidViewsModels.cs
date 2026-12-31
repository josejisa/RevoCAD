using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace RevoCAD.Models
{
    public sealed class SolidVariantItem : INotifyPropertyChanged
    {
        private int order;
        private string variantName = string.Empty;
        private string lookupKeyValue = string.Empty;
        private string sourceSummary = string.Empty;
        private string boundsSummary = string.Empty;
        private string viewsStatus = "Pending";
        private string dimStatus = "—";
        private bool isMaster;
        private ObjectId sectionViewId = ObjectId.Null;
        private ObjectId planViewId = ObjectId.Null;

        public int Order
        {
            get => order;
            set
            {
                if (order != value)
                {
                    order = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MasterDisplayLabel));
                }
            }
        }

        public string VariantName
        {
            get => variantName;
            set
            {
                if (variantName != value)
                {
                    variantName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MasterDisplayLabel));
                }
            }
        }

        public bool IsMaster
        {
            get => isMaster;
            set
            {
                if (isMaster != value)
                {
                    isMaster = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(RoleLabel));
                    OnPropertyChanged(nameof(MasterDisplayLabel));
                }
            }
        }

        public string RoleLabel => IsMaster ? "MASTER" : "Target";

        public string MasterDisplayLabel => IsMaster
            ? $"#{Order} · {VariantName} (Master)"
            : $"#{Order} · {VariantName}";

        public string LookupKeyValue
        {
            get => lookupKeyValue;
            set { if (lookupKeyValue != value) { lookupKeyValue = value; OnPropertyChanged(); } }
        }

        public List<ObjectId> SourceEntityIds { get; set; } = new List<ObjectId>();

        public string SourceSummary
        {
            get => sourceSummary;
            set { if (sourceSummary != value) { sourceSummary = value; OnPropertyChanged(); } }
        }

        public string BoundsSummary
        {
            get => boundsSummary;
            set { if (boundsSummary != value) { boundsSummary = value; OnPropertyChanged(); } }
        }

        public string ViewsStatus
        {
            get => viewsStatus;
            set { if (viewsStatus != value) { viewsStatus = value; OnPropertyChanged(); } }
        }

        public string DimStatus
        {
            get => dimStatus;
            set { if (dimStatus != value) { dimStatus = value; OnPropertyChanged(); } }
        }

        public ObjectId SectionViewId
        {
            get => sectionViewId;
            set { if (sectionViewId != value) { sectionViewId = value; OnPropertyChanged(); } }
        }

        public ObjectId PlanViewId
        {
            get => planViewId;
            set { if (planViewId != value) { planViewId = value; OnPropertyChanged(); } }
        }

        public double BoxWidth { get; set; }
        public double BoxDepth { get; set; }
        public double BoxHeight { get; set; }
        public Point3d SourceCenter { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class ViewGenerationOptions
    {
        public bool GenerateSideSection { get; set; } = true;
        public bool GenerateFloorPlan { get; set; } = true;
        public bool IncludeSectionHatch { get; set; } = true;
        public bool ShowHiddenLines { get; set; } = true;
        public bool FlipViewHorizontal { get; set; } = false;
        public bool GroupViewsAsBlocks { get; set; } = true;
        public bool AddViewLabels { get; set; } = true;

        // "FrontXY" (Y-Up profile in X-Y, cut Z), "FrontXZ" (Z-Up cut Y), or "LeftYZ" (Z-Up cut X)
        public string SectionDirection { get; set; } = "FrontXY";

        // 0.0 .. 1.0 relative cut offset across solid thickness (0.50 = centerline)
        public double SectionCutOffsetRatio { get; set; } = 0.50;

        // "TopProjection" (outside solid looking down) or "MidCut" (cut at 50%)
        public string PlanMode { get; set; } = "TopProjection";
        public double PlanCutOffsetRatio { get; set; } = 0.50;

        // Spacing between generated columns (variants) and rows (Section vs Plan)
        public double ColumnGapFactor { get; set; } = 0.65;
        public double RowGapFactor { get; set; } = 0.85;
    }

    public enum AnchorFeatureKind
    {
        OuterBoundaryEdge = 0,
        SymmetryAxis = 1,
        CircleCenter = 2,
        CircleQuadrant = 3,
        CornerVertex = 4,
        SegmentProjection = 5,
        NormalizedFallback = 6
    }

    public sealed class DimAnchorSignature
    {
        public double U { get; set; }
        public double V { get; set; }
        public double AbsOffsetLeft { get; set; }
        public double AbsOffsetRight { get; set; }
        public double AbsOffsetBottom { get; set; }
        public double AbsOffsetTop { get; set; }
        public AnchorFeatureKind Kind { get; set; }
        public string FeatureLayerKind { get; set; } = "Visible"; // Cut, Visible, Hidden
        public string BoundarySide { get; set; } = string.Empty; // Left, Right, Bottom, Top
        public string QuadrantName { get; set; } = string.Empty; // Left, Right, Bottom, Top
        public double RelativeCircleRadius { get; set; }
        public bool IsHorizontalAxis { get; set; }
        public bool IsVerticalAxis { get; set; }
        public bool CornerHasH { get; set; }
        public bool CornerHasV { get; set; }
        public bool CornerPosX { get; set; }
        public bool CornerNegX { get; set; }
        public bool CornerPosY { get; set; }
        public bool CornerNegY { get; set; }
        public int RankAlongXBand { get; set; } = -1;
        public int CountInXBand { get; set; }
        public int RankAlongYBand { get; set; } = -1;
        public int CountInYBand { get; set; }
        public double SegSpanStartNorm { get; set; }
        public double SegSpanEndNorm { get; set; }
        public int SegBandRank { get; set; } = -1;
        public int SegBandCount { get; set; }
    }

    public sealed class MasterDimensionTemplate
    {
        public ObjectId SourceDimensionId { get; set; }
        public string ViewKind { get; set; } = "Section"; // "Section" or "Plan"
        public string DimType { get; set; } = string.Empty; // Rotated, Aligned, Radial, Diametric, Angular
        public string VariableName { get; set; } = string.Empty;
        public string DimensionTextTemplate { get; set; } = string.Empty;
        public ObjectId DimensionStyleId { get; set; }
        public string Layer { get; set; } = string.Empty;
        public double Rotation { get; set; }
        public double LeaderLength { get; set; }
        public bool DimLineHorizontal { get; set; }
        public string DimLinePlacementSide { get; set; } = "Top"; // Top, Bottom, Left, Right, Inside
        public double DimLineClearance { get; set; }
        public double DimLineU { get; set; }
        public double DimLineV { get; set; }
        public double ExpectedDxNorm { get; set; }
        public double ExpectedDyNorm { get; set; }
        public double ExpectedDistNorm { get; set; }
        public bool SameXLine { get; set; }
        public bool SameYLine { get; set; }

        public DimAnchorSignature Anchor1 { get; set; }
        public DimAnchorSignature Anchor2 { get; set; }
        public DimAnchorSignature AnchorCenter { get; set; }
    }

    public sealed class ReplicatedDimResultItem : INotifyPropertyChanged
    {
        private int variantOrder;
        private string variantName = string.Empty;
        private string viewKind = string.Empty;
        private string variableName = string.Empty;
        private string measuredValue = string.Empty;
        private string confidence = "High";
        private string matchNote = string.Empty;

        public int VariantOrder
        {
            get => variantOrder;
            set { if (variantOrder != value) { variantOrder = value; OnPropertyChanged(); } }
        }

        public string VariantName
        {
            get => variantName;
            set { if (variantName != value) { variantName = value; OnPropertyChanged(); } }
        }

        public string ViewKind
        {
            get => viewKind;
            set { if (viewKind != value) { viewKind = value; OnPropertyChanged(); } }
        }

        public string VariableName
        {
            get => variableName;
            set { if (variableName != value) { variableName = value; OnPropertyChanged(); } }
        }

        public string MeasuredValue
        {
            get => measuredValue;
            set { if (measuredValue != value) { measuredValue = value; OnPropertyChanged(); } }
        }

        public string Confidence
        {
            get => confidence;
            set { if (confidence != value) { confidence = value; OnPropertyChanged(); } }
        }

        public string MatchNote
        {
            get => matchNote;
            set { if (matchNote != value) { matchNote = value; OnPropertyChanged(); } }
        }

        public ObjectId DimensionId { get; set; } = ObjectId.Null;
        public bool IsAngular { get; set; }
        public double RawMeasurement { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
