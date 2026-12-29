using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RevoCAD.Models
{
    public sealed class RevitLookupColumnItem : INotifyPropertyChanged
    {
        private int order;
        private string parameterName;
        private string dataType;
        private string unit;
        private string value;
        private bool isLookupKey;

        public int Order
        {
            get => order;
            set { if (order != value) { order = value; OnPropertyChanged(); } }
        }

        public string ParameterName
        {
            get => parameterName;
            set
            {
                if (parameterName != value)
                {
                    parameterName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CsvHeader));
                }
            }
        }

        public string DataType
        {
            get => dataType;
            set
            {
                if (dataType != value)
                {
                    dataType = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(AvailableUnits));
                    OnPropertyChanged(nameof(CsvHeader));
                }
            }
        }

        public string Unit
        {
            get => unit;
            set
            {
                if (unit != value)
                {
                    unit = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CsvHeader));
                }
            }
        }

        public string Value
        {
            get => value;
            set { if (this.value != value) { this.value = value; OnPropertyChanged(); } }
        }

        public bool IsLookupKey
        {
            get => isLookupKey;
            set { if (isLookupKey != value) { isLookupKey = value; OnPropertyChanged(); } }
        }

        public IReadOnlyList<string> AvailableUnits => GetUnitsForType(DataType);

        public IReadOnlyList<string> DataTypeOptions => AllDataTypes;

        public string CsvHeader
        {
            get
            {
                string name = (ParameterName ?? string.Empty).Trim();
                string type = (DataType ?? "other").Trim().ToLowerInvariant();
                string u = (Unit ?? string.Empty).Trim().ToLowerInvariant();
                if (type == "other") u = string.Empty;
                return $"{name}##{type}##{u}";
            }
        }

        public static IReadOnlyList<string> AllDataTypes { get; } = new[]
        {
            "length",
            "angle",
            "number",
            "area",
            "volume",
            "other"
        };

        public static IReadOnlyList<string> GetUnitsForType(string dataType)
        {
            switch ((dataType ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "length":
                    return new[] { "inches", "feet", "millimeters", "centimeters", "meters" };
                case "angle":
                    return new[] { "degrees", "radians" };
                case "number":
                    return new[] { "general", "integer", "percentage" };
                case "area":
                    return new[] { "square_inches", "square_feet", "square_millimeters", "square_centimeters", "square_meters" };
                case "volume":
                    return new[] { "cubic_inches", "cubic_feet", "cubic_millimeters", "cubic_centimeters", "cubic_meters" };
                case "other":
                default:
                    return new[] { string.Empty };
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class RevitLookupExistingRowSummary
    {
        public int CsvRowNumber { get; set; }
        public string RowLabel { get; set; }
        public string LookupKeyValue { get; set; }
        public string DisplayText { get; set; }

        public override string ToString() => DisplayText ?? RowLabel ?? string.Empty;
    }

    public sealed class RevitLookupCsvSchemaCheck
    {
        public bool FileExists { get; set; }
        public bool IsValid { get; set; }
        public bool ExactMatch { get; set; }
        public int ExistingRowCount { get; set; }
        public List<string> ExistingHeaders { get; set; } = new List<string>();
        public List<string> NewColumnsAddedAtEnd { get; set; } = new List<string>();
        public List<string> MissingExistingColumns { get; set; } = new List<string>();
        public List<int> MatchingCsvRowNumbers { get; set; } = new List<int>();
        public bool HasExistingRowMatch => MatchingCsvRowNumbers.Count > 0;
        public int FirstMatchingRowNumber => MatchingCsvRowNumbers.Count > 0 ? MatchingCsvRowNumbers[0] : -1;
        public bool HasValueChangesInMatchedRow { get; set; }
        public bool MatchedByPrincipalWithDifferentKey { get; set; }
        public string MatchedByDescription { get; set; }
        public List<string> ChangedColumnSummaries { get; set; } = new List<string>();
        public int RowLabelOnlyMatchRowNumber { get; set; } = -1;
        public string RowLabelOnlyExistingKeyValue { get; set; }
        public bool CsvHasSeparateLookupKey { get; set; }
        public string DetectedLookupKeyHeader { get; set; }
        public string DetectedLookupKeyName { get; set; }
        public string DetectedLookupKeyType { get; set; }
        public string DetectedLookupKeyUnit { get; set; }
        public List<RevitLookupExistingRowSummary> ExistingRowSummaries { get; set; } = new List<RevitLookupExistingRowSummary>();
        public string ErrorMessage { get; set; }
    }
}
