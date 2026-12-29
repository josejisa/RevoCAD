using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace RevoCAD.Models
{
    public enum DimTextInputMode
    {
        None,
        Fixed,
        Sequence
    }

    public enum DimExistingMode
    {
        ReplacePrefixSuffix,
        AppendToExisting,
        ClearPrefixSuffix
    }

    public sealed class DimPrefixSuffixOptions
    {
        public DimTextInputMode PrefixMode { get; set; } = DimTextInputMode.Sequence;
        public string PrefixValue { get; set; } = "A";
        public string PrefixSeparator { get; set; } = "=";
        public int PrefixStep { get; set; } = 1;

        public DimTextInputMode SuffixMode { get; set; } = DimTextInputMode.None;
        public string SuffixValue { get; set; } = string.Empty;
        public string SuffixSeparator { get; set; } = " ";
        public int SuffixStep { get; set; } = 1;

        public DimExistingMode ExistingMode { get; set; } = DimExistingMode.ReplacePrefixSuffix;
        public bool SkipManualOverrides { get; set; } = true;
    }

    public sealed class DimSelectionItem : INotifyPropertyChanged
    {
        private int order;
        private string previewText;
        private string status;
        private bool willModify;

        public ObjectId DimensionId { get; set; }
        public string DimensionType { get; set; }
        public double MeasuredValue { get; set; }
        public string MeasuredDisplay { get; set; }
        public string CurrentDimensionText { get; set; }
        public bool HasManualOverride { get; set; }

        public int Order
        {
            get => order;
            set { if (order != value) { order = value; OnPropertyChanged(); } }
        }

        public string CurrentDisplay =>
            string.IsNullOrEmpty(CurrentDimensionText)
                ? MeasuredDisplay
                : CurrentDimensionText.Replace("<>", MeasuredDisplay);

        public string PreviewText
        {
            get => previewText;
            set { if (previewText != value) { previewText = value; OnPropertyChanged(); } }
        }

        public string Status
        {
            get => status;
            set { if (status != value) { status = value; OnPropertyChanged(); } }
        }

        public bool WillModify
        {
            get => willModify;
            set { if (willModify != value) { willModify = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
