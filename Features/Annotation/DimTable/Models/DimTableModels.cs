using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace RevoCAD.Models
{
    public enum UnselectedTableRowsBehavior
    {
        KeepAndSkip,
        RemoveUnselected
    }

    public sealed class DwgTextStyleOption
    {
        public ObjectId StyleId { get; set; }
        public string Name { get; set; }
        public string TypeFace { get; set; }
        public string ShxFileName { get; set; }
        public double TextSize { get; set; }
        public bool IsAnnotative { get; set; }
        public bool SupportsBoldMText { get; set; }

        public override string ToString() => Name ?? string.Empty;
    }

    public sealed class DimTableOptions
    {
        public string TableTitle { get; set; } = "DIMENSION DATA";
        public string VariableHeader { get; set; } = "VARIABLE";
        public string ValueHeader { get; set; } = "VALUE";
        public string UnitHeader { get; set; } = "UNIT";
        public string TypeHeader { get; set; } = "TYPE";
        public bool ShowUnitColumn { get; set; } = true;
        public bool ShowTypeColumn { get; set; } = true;
        public DwgTextStyleOption TextStyle { get; set; }
        public string UnitMode { get; set; } = "Auto";
    }

    public sealed class DimTableRowItem : INotifyPropertyChanged
    {
        private int order;
        private string variable;
        private string value;
        private string unit;
        private string type;
        private string syncStatus;
        private bool isFromExistingTable;
        private bool isMatchedInSelection;

        public ObjectId DimensionId { get; set; }
        public double RawMeasurement { get; set; }
        public int Decimals { get; set; }
        public bool IsAngular { get; set; }
        public string AutoUnit { get; set; }

        public int Order
        {
            get => order;
            set { if (order != value) { order = value; OnPropertyChanged(); } }
        }

        public string Variable
        {
            get => variable;
            set { if (variable != value) { variable = value; OnPropertyChanged(); } }
        }

        public string Value
        {
            get => value;
            set { if (this.value != value) { this.value = value; OnPropertyChanged(); } }
        }

        public string Unit
        {
            get => unit;
            set { if (unit != value) { unit = value; OnPropertyChanged(); } }
        }

        public string Type
        {
            get => type;
            set { if (type != value) { type = value; OnPropertyChanged(); } }
        }

        public string SyncStatus
        {
            get => syncStatus;
            set { if (syncStatus != value) { syncStatus = value; OnPropertyChanged(); } }
        }

        public bool IsFromExistingTable
        {
            get => isFromExistingTable;
            set { if (isFromExistingTable != value) { isFromExistingTable = value; OnPropertyChanged(); } }
        }

        public bool IsMatchedInSelection
        {
            get => isMatchedInSelection;
            set { if (isMatchedInSelection != value) { isMatchedInSelection = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
