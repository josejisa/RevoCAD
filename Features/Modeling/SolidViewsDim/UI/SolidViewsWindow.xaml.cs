using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Microsoft.Win32;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.Shared.UI;
using WpfVisibility = System.Windows.Visibility;

namespace RevoCAD.UI
{
    public partial class SolidViewsWindow : Window
    {
        private readonly Document document;
        private readonly ObservableCollection<SolidVariantItem> variants = new ObservableCollection<SolidVariantItem>();
        private readonly ObservableCollection<ReplicatedDimResultItem> results = new ObservableCollection<ReplicatedDimResultItem>();
        private List<MasterDimensionTemplate> masterTemplates = new List<MasterDimensionTemplate>();
        private List<ObjectId> lastCreatedDimIds = new List<ObjectId>();
        private bool isStep2Active;
        private bool isSyncingMasterCombo;

        public SolidViewsWindow(Document doc, IList<SolidVariantItem> initialVariants)
        {
            document = doc;
            InitializeComponent();
            ThemeService.Attach(this);
            BrandLogoService.Attach(this, LogoImage);

            string rawName = doc?.Name ?? string.Empty;
            ActiveDrawingTextBlock.Text = string.IsNullOrWhiteSpace(rawName) ? "Untitled.dwg" : Path.GetFileName(rawName);
            if (!string.IsNullOrWhiteSpace(rawName))
                ActiveDrawingTextBlock.ToolTip = rawName;

            if (initialVariants != null)
            {
                foreach (SolidVariantItem item in initialVariants)
                    variants.Add(item);
            }

            VariantsGrid.ItemsSource = variants;
            MasterVariantCombo.ItemsSource = variants;
            ResultsGrid.ItemsSource = results;
            UpdateStepUI(step2: false);
            RefreshCounts();
        }

        private void UpdateStepUI(bool step2)
        {
            isStep2Active = step2;
            Step1Panel.Visibility = step2 ? WpfVisibility.Collapsed : WpfVisibility.Visible;
            Step2Panel.Visibility = step2 ? WpfVisibility.Visible : WpfVisibility.Collapsed;

            TabViewsButton.Style = (Style)FindResource(step2 ? "RevoSecondaryButtonStyle" : "RevoPrimaryButtonStyle");
            TabDimButton.Style = (Style)FindResource(step2 ? "RevoPrimaryButtonStyle" : "RevoSecondaryButtonStyle");

            RefreshCounts();
        }

        private SolidVariantItem EnsureMasterAssigned()
        {
            if (variants.Count == 0) return null;

            SolidVariantItem master = null;
            foreach (SolidVariantItem v in variants)
            {
                if (v.IsMaster)
                {
                    if (master == null) master = v;
                    else v.IsMaster = false;
                }
            }

            if (master == null)
            {
                master = variants[0];
                master.IsMaster = true;
                if (string.IsNullOrWhiteSpace(master.DimStatus) || master.DimStatus == "Pending" || master.DimStatus == "—")
                    master.DimStatus = "Master (awaiting dims)";
            }

            return master;
        }

        private void SetActiveMaster(SolidVariantItem newMaster)
        {
            if (newMaster == null || variants.Count == 0) return;

            SolidVariantItem prevMaster = SmartDimReplicationService.GetMasterVariant(variants);
            bool changed = !ReferenceEquals(prevMaster, newMaster);

            foreach (SolidVariantItem v in variants)
            {
                bool isM = ReferenceEquals(v, newMaster);
                v.IsMaster = isM;
                if (changed)
                {
                    if (isM)
                        v.DimStatus = "Master (awaiting dims)";
                    else if (v.DimStatus.StartsWith("Master", StringComparison.OrdinalIgnoreCase))
                        v.DimStatus = "Pending";
                }
            }

            if (changed)
            {
                masterTemplates.Clear();
                MasterSummaryText.Text = $"Master (#{newMaster.Order} {newMaster.VariantName}): No dims captured yet";
            }

            RefreshCounts();
        }

        private void RefreshCounts()
        {
            for (int i = 0; i < variants.Count; i++)
                variants[i].Order = i + 1;

            SolidVariantItem master = EnsureMasterAssigned();

            isSyncingMasterCombo = true;
            try
            {
                if (MasterVariantCombo != null)
                {
                    MasterVariantCombo.Items.Refresh();
                    MasterVariantCombo.SelectedItem = master;
                }
                if (PickMasterDimsButton != null)
                {
                    PickMasterDimsButton.Content = master != null
                        ? $"Pick Master Dims (#{master.Order})"
                        : "Pick Master Dims";
                }
            }
            finally
            {
                isSyncingMasterCombo = false;
            }

            if (!isStep2Active)
            {
                PrimaryActionButton.Content = "Generate 2D Views";
                PrimaryActionButton.IsEnabled = variants.Count > 0;
                FooterSummaryText.Text = variants.Count == 0
                    ? "RevoCAD · Select 3D solids or load existing 2D views"
                    : $"RevoCAD · {variants.Count} variant(s) · Master: #{master?.Order} {master?.VariantName}";
            }
            else
            {
                PrimaryActionButton.Content = "Replicate Master Dims";
                PrimaryActionButton.IsEnabled = variants.Count >= 2 && masterTemplates.Count > 0;
                FooterSummaryText.Text = $"RevoCAD · {variants.Count} variant(s) · Master #{master?.Order} ({masterTemplates.Count} dim(s))";
            }

            BatchExportCsvButton.IsEnabled = results.Count > 0;
        }

        private void TabViewsButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateStepUI(step2: false);
        }

        private void TabDimButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateStepUI(step2: true);
        }

        private void PickSolidsOrderButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null) return;
            Hide();
            try
            {
                List<SolidVariantItem> updated = SolidViewGeneratorService.PickVariantsInOrder(document, variants);
                variants.Clear();
                foreach (SolidVariantItem item in updated)
                    variants.Add(item);
            }
            finally
            {
                Show();
                Activate();
                RefreshCounts();
            }
        }

        private void PickMultiSolidButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null) return;
            SolidVariantItem item = null;
            bool separated = false;

            Hide();
            try
            {
                item = SolidViewGeneratorService.PickMultiSolidVariant(document, variants.Count + 1);
                if (item != null && item.SourceEntityIds.Count > 1)
                    separated = SolidViewGeneratorService.AreEntitiesSpatiallySeparated(document, item.SourceEntityIds);
            }
            finally
            {
                Show();
                Activate();
            }

            if (item == null)
            {
                RefreshCounts();
                return;
            }

            if (separated)
            {
                var ask = new RevoDialogWindow(
                    "Separated Solids Detected",
                    $"You selected {item.SourceEntityIds.Count} separated solids (total span {item.BoundsSummary}).\n\n" +
                    $"• Split into {item.SourceEntityIds.Count} separate size variants (Left-to-Right)?\n" +
                    $"• Or keep all {item.SourceEntityIds.Count} grouped as ONE single assembly variant?",
                    RevoDialogType.Question,
                    $"Split L->R ({item.SourceEntityIds.Count})",
                    "Group as 1 Variant")
                {
                    Owner = this
                };

                if (ask.ShowDialog() == true)
                {
                    List<SolidVariantItem> split = SolidViewGeneratorService.SplitEntitiesLeftToRight(document, item.SourceEntityIds);
                    foreach (SolidVariantItem v in split)
                        variants.Add(v);
                    RefreshCounts();
                    return;
                }
            }

            variants.Add(item);
            RefreshCounts();
        }

        private void SelectMultiSolidsButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null) return;
            List<SolidVariantItem> loaded = null;
            Hide();
            try
            {
                loaded = SolidViewGeneratorService.SelectMultipleVariantsAutoOrder(document);
            }
            finally
            {
                Show();
                Activate();
            }

            if (loaded == null || loaded.Count == 0)
            {
                RefreshCounts();
                return;
            }

            bool append = false;
            if (variants.Count > 0)
            {
                var ask = new RevoDialogWindow(
                    "Variants Already Loaded",
                    $"You already have {variants.Count} variant(s) in the list.\n\n• Append the {loaded.Count} newly selected solid(s)?\n• Or Replace the entire list?",
                    RevoDialogType.Question,
                    $"Append ({loaded.Count})",
                    "Replace List")
                {
                    Owner = this
                };
                bool? choice = ask.ShowDialog();
                if (choice == null)
                {
                    RefreshCounts();
                    return;
                }
                append = choice == true;
            }

            if (!append)
            {
                variants.Clear();
                foreach (SolidVariantItem item in loaded)
                    variants.Add(item);
            }
            else
            {
                foreach (SolidVariantItem item in loaded)
                {
                    item.IsMaster = false;
                    item.DimStatus = "Pending";
                    item.VariantName = $"Size {variants.Count + 1}";
                    variants.Add(item);
                }
            }

            RefreshCounts();
        }

        private void SetMasterButton_Click(object sender, RoutedEventArgs e)
        {
            if (VariantsGrid?.SelectedItem is SolidVariantItem selected)
            {
                SetActiveMaster(selected);
            }
            else
            {
                ShowDialogMessage("Set Master", "Select a variant row in the table first, then click 'Set as Master'.", RevoDialogType.Information);
            }
        }

        private void MoveUpButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = VariantsGrid.SelectedIndex;
            if (idx <= 0 || idx >= variants.Count) return;
            variants.Move(idx, idx - 1);
            VariantsGrid.SelectedIndex = idx - 1;
            RefreshCounts();
        }

        private void MoveDownButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = VariantsGrid.SelectedIndex;
            if (idx < 0 || idx >= variants.Count - 1) return;
            variants.Move(idx, idx + 1);
            VariantsGrid.SelectedIndex = idx + 1;
            RefreshCounts();
        }

        private void RemoveVariantButton_Click(object sender, RoutedEventArgs e)
        {
            int idx = VariantsGrid.SelectedIndex;
            if (idx < 0 || idx >= variants.Count) return;
            variants.RemoveAt(idx);
            if (variants.Count > 0)
                VariantsGrid.SelectedIndex = Math.Min(idx, variants.Count - 1);
            RefreshCounts();
        }

        private void ClearVariantsButton_Click(object sender, RoutedEventArgs e)
        {
            variants.Clear();
            masterTemplates.Clear();
            results.Clear();
            lastCreatedDimIds.Clear();
            MasterSummaryText.Text = "Master: No dimensions selected yet";
            RefreshCounts();
        }

        private ViewGenerationOptions ReadViewOptions()
        {
            double cutPct = 50.0;
            if (double.TryParse(SectionOffsetBox?.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedPct))
                cutPct = Math.Max(2.0, Math.Min(98.0, parsedPct));

            double gap = 0.65;
            if (double.TryParse(ColumnGapBox?.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedGap))
                gap = Math.Max(0.25, Math.Min(3.0, parsedGap));

            string secDir = Convert.ToString((SectionDirCombo?.SelectedItem as ComboBoxItem)?.Tag);
            if (string.IsNullOrWhiteSpace(secDir)) secDir = "FrontXY";

            string planMode = Convert.ToString((PlanModeCombo?.SelectedItem as ComboBoxItem)?.Tag);
            if (string.IsNullOrWhiteSpace(planMode)) planMode = "TopProjection";

            return new ViewGenerationOptions
            {
                GenerateSideSection = GenerateSectionCheck?.IsChecked == true,
                GenerateFloorPlan = GeneratePlanCheck?.IsChecked == true,
                IncludeSectionHatch = IncludeHatchCheck?.IsChecked == true,
                ShowHiddenLines = ShowHiddenLinesCheck?.IsChecked == true,
                FlipViewHorizontal = FlipHorizontalCheck?.IsChecked == true,
                GroupViewsAsBlocks = GroupAsBlocksCheck?.IsChecked == true,
                AddViewLabels = AddViewLabelsCheck?.IsChecked == true,
                SectionDirection = secDir,
                SectionCutOffsetRatio = cutPct / 100.0,
                PlanMode = planMode,
                ColumnGapFactor = gap
            };
        }

        private Point3d ComputeSuggestedOrigin()
        {
            if (variants.Count == 0) return Point3d.Origin;

            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxD = 1.0;

            foreach (SolidVariantItem v in variants)
            {
                double left = v.SourceCenter.X - v.BoxWidth * 0.5;
                double front = v.SourceCenter.Y - v.BoxDepth * 0.5;
                if (left < minX) minX = left;
                if (front < minY) minY = front;
                if (v.BoxDepth > maxD) maxD = v.BoxDepth;
            }

            return new Point3d(minX, minY - Math.Max(2.0, maxD * 2.0), 0.0);
        }

        private void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (!isStep2Active)
                ExecuteGenerateViews();
            else
                ExecuteReplicateDimensions();
        }

        private void ExecuteGenerateViews()
        {
            if (document == null || variants.Count == 0) return;

            VariantsGrid?.CommitEdit(DataGridEditingUnit.Cell, true);
            VariantsGrid?.CommitEdit(DataGridEditingUnit.Row, true);

            ViewGenerationOptions options = ReadViewOptions();
            if (!options.GenerateSideSection && !options.GenerateFloorPlan)
            {
                ShowDialogMessage("2D View Generation", "Enable at least Side Section or Floor Plan before generating views.", RevoDialogType.Warning);
                return;
            }

            int generatedCount = 0;
            string msg = string.Empty;
            bool canceled = false;

            Hide();
            try
            {
                Point3d suggested = ComputeSuggestedOrigin();
                Point3d? origin = SolidViewGeneratorService.PromptPlacementOrigin(document, suggested);
                if (!origin.HasValue)
                {
                    canceled = true;
                    return;
                }

                generatedCount = SolidViewGeneratorService.GenerateViewsForVariants(
                    document,
                    variants,
                    options,
                    origin.Value,
                    out msg);
            }
            catch (Exception ex)
            {
                msg = "Error generating 2D views:\n\n" + ex.Message;
                generatedCount = -1;
            }
            finally
            {
                Show();
                Activate();
                RefreshCounts();
            }

            if (canceled) return;

            if (generatedCount < 0)
            {
                ShowDialogMessage("2D View Generation", msg, RevoDialogType.Error);
                return;
            }

            if (generatedCount == 0)
            {
                ShowDialogMessage("2D View Generation", "No 2D geometry could be generated from the selected solids.", RevoDialogType.Warning);
                return;
            }

            bool hasFailures = !string.IsNullOrEmpty(msg) && msg.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0;
            SolidVariantItem master = SmartDimReplicationService.GetMasterVariant(variants);
            string masterLabel = master != null ? $"#{master.Order} ({master.VariantName})" : "#1";
            ShowDialogMessage(
                hasFailures ? "2D Views Generated (With Warnings)" : "2D Views Generated",
                $"{msg}\n\nNext step:\n1. Dimension ONLY your Master variant ({masterLabel}) in AutoCAD (using REVODIMTEXT for A, B, C...).\n2. Switch to Step 2, confirm Master Variant, and click 'Pick Master Dims' to replicate across all targets.",
                hasFailures ? RevoDialogType.Warning : RevoDialogType.Success);
            UpdateStepUI(step2: true);
        }

        private void MasterVariantCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isSyncingMasterCombo) return;
            if (MasterVariantCombo?.SelectedItem is SolidVariantItem selected)
                SetActiveMaster(selected);
        }

        private void PickExistingSectionViewsButton_Click(object sender, RoutedEventArgs e)
        {
            PickExistingViews("Section");
        }

        private void PickExistingPlanViewsButton_Click(object sender, RoutedEventArgs e)
        {
            PickExistingViews("Plan");
        }

        private void PickExistingViews(string viewKind)
        {
            if (document == null) return;

            bool isSection = string.Equals(viewKind, "Section", StringComparison.OrdinalIgnoreCase);
            bool hasAnyMissing = false;
            foreach (SolidVariantItem v in variants)
            {
                bool missing = isSection ? v.SectionViewId.IsNull : v.PlanViewId.IsNull;
                if (missing)
                {
                    hasAnyMissing = true;
                    break;
                }
            }

            bool appendAsNew = false;
            bool replaceAll = false;
            if (variants.Count > 0 && !hasAnyMissing)
            {
                var ask = new RevoDialogWindow(
                    $"Existing {viewKind} Views",
                    $"All {variants.Count} current variant(s) already have a {viewKind} view linked.\n\n• Append newly picked {viewKind} view(s) (e.g. bring in an existing Master)?\n• Or Replace the variant list?",
                    RevoDialogType.Question,
                    "Append to List",
                    "Replace List")
                {
                    Owner = this
                };
                bool? choice = ask.ShowDialog();
                if (choice == null) return;
                appendAsNew = choice == true;
                replaceAll = choice == false;
            }

            Hide();
            try
            {
                IList<SolidVariantItem> baseList = replaceAll ? new List<SolidVariantItem>() : (IList<SolidVariantItem>)variants;
                List<SolidVariantItem> updated = SmartDimReplicationService.PickExistingViewsAsVariants(document, baseList, viewKind, appendAsNew);
                if (updated.Count > 0)
                {
                    variants.Clear();
                    foreach (SolidVariantItem item in updated)
                        variants.Add(item);
                }
            }
            finally
            {
                Show();
                Activate();
                RefreshCounts();
            }
        }

        private void PickMasterDimsButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null) return;
            if (variants.Count == 0)
            {
                ShowDialogMessage("Pick Master Dims", "Add variants (or pick existing 2D views) before selecting Master dimensions.", RevoDialogType.Warning);
                return;
            }

            SolidVariantItem master = SmartDimReplicationService.GetMasterVariant(variants);
            if (master == null || (master.SectionViewId.IsNull && master.PlanViewId.IsNull))
            {
                ShowDialogMessage("Pick Master Dims", $"Master variant #{master?.Order} has no 2D views linked yet. Generate views in Step 1 or pick existing 2D view blocks first.", RevoDialogType.Warning);
                return;
            }

            string summary = string.Empty;
            Hide();
            try
            {
                masterTemplates = SmartDimReplicationService.PickAndAnalyzeMasterDimensions(document, master, out summary);
            }
            finally
            {
                Show();
                Activate();
                MasterSummaryText.Text = string.IsNullOrWhiteSpace(summary)
                    ? $"Master (#{master.Order}): No dimensions selected"
                    : $"#{master.Order} {master.VariantName} · {summary}";
                RefreshCounts();
            }
        }

        private void ExecuteReplicateDimensions()
        {
            if (document == null || variants.Count < 2 || masterTemplates.Count == 0) return;

            bool highlightReview = HighlightReviewCheck?.IsChecked == true;
            List<ReplicatedDimResultItem> replicated = SmartDimReplicationService.ReplicateDimensionsToVariants(
                document,
                variants,
                masterTemplates,
                highlightReview,
                out List<ObjectId> createdIds);

            lastCreatedDimIds.AddRange(createdIds);
            results.Clear();
            foreach (ReplicatedDimResultItem r in replicated)
                results.Add(r);

            RefreshCounts();

            int high = 0, medium = 0, review = 0, failed = 0;
            foreach (ReplicatedDimResultItem r in replicated)
            {
                if (r.Confidence == "High") high++;
                else if (r.Confidence == "Medium") medium++;
                else if (r.Confidence == "Review") review++;
                else if (r.Confidence == "Failed") failed++;
            }

            ShowDialogMessage(
                "Smart Dim Replication Complete",
                $"Created {createdIds.Count} dimension(s) across {variants.Count - 1} target variant(s):\n\n" +
                $"• High confidence: {high}\n" +
                $"• Medium confidence: {medium}\n" +
                $"• Needs Review (orange): {review}\n" +
                $"• Failed: {failed}\n\n" +
                (review + medium > 0
                    ? "Tip: Inspect orange/yellow dimensions in AutoCAD, adjust grips if needed, then click 'Refresh Live Measurements' before Batch Export CSV."
                    : "All replicated dimensions matched with High confidence! Ready for 'Batch Export CSV...'."),
                failed > 0 || review > 0 ? RevoDialogType.Warning : RevoDialogType.Success);
        }

        private void RefreshMeasureButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null || results.Count == 0) return;
            SmartDimReplicationService.RefreshLiveMeasurements(document, results);
            ShowDialogMessage("Measurements Refreshed", "Updated all measured values directly from AutoCAD.", RevoDialogType.Information);
        }

        private void EraseReplicatedButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null || lastCreatedDimIds.Count == 0) return;

            SolidVariantItem master = SmartDimReplicationService.GetMasterVariant(variants);
            var ask = new RevoDialogWindow(
                "Undo Replicated Dimensions",
                $"Erase {lastCreatedDimIds.Count} replicated dimension(s) created by Smart Dim? (Master variant #{master?.Order} dimensions will NOT be deleted.)",
                RevoDialogType.Question,
                "Erase",
                "Cancel")
            {
                Owner = this
            };

            if (ask.ShowDialog() != true)
                return;

            int erased = SmartDimReplicationService.EraseCreatedDimensions(document, lastCreatedDimIds);
            lastCreatedDimIds.Clear();
            results.Clear();
            foreach (SolidVariantItem v in variants)
            {
                if (!ReferenceEquals(v, master))
                    v.DimStatus = "Pending";
            }

            RefreshCounts();
            ShowDialogMessage("Undo Complete", $"Erased {erased} replicated dimension(s).", RevoDialogType.Information);
        }

        private void BatchExportCsvButton_Click(object sender, RoutedEventArgs e)
        {
            if (document == null || results.Count == 0) return;

            VariantsGrid?.CommitEdit(DataGridEditingUnit.Cell, true);
            VariantsGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            SmartDimReplicationService.RefreshLiveMeasurements(document, results);

            string baseName = string.IsNullOrWhiteSpace(document.Name)
                ? "RevitLookupTable"
                : Path.GetFileNameWithoutExtension(document.Name);
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            var sfd = new SaveFileDialog
            {
                Title = "Batch Export Revit Lookup Table (.csv)",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = baseName + "_Lookup.csv",
                InitialDirectory = Directory.Exists(docs) ? docs : Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                OverwritePrompt = false
            };

            if (sfd.ShowDialog(this) != true)
                return;

            string path = sfd.FileName;
            bool fileExists = File.Exists(path);
            bool updateAppend = false;

            if (fileExists)
            {
                var modeAsk = new RevoDialogWindow(
                    "Existing CSV Detected",
                    "The selected CSV file already exists:\n" + path + "\n\nUpdate/Append matching rows in place, or Overwrite the file from scratch?",
                    RevoDialogType.Question,
                    "Update / Append",
                    "Overwrite New")
                {
                    Owner = this
                };
                bool? choice = modeAsk.ShowDialog();
                if (choice == null) return;
                updateAppend = choice == true;
            }

            string revitUnit = GetDrawingRevitLengthUnit(document);
            bool includeKey = false;
            foreach (SolidVariantItem v in variants)
            {
                if (!string.IsNullOrWhiteSpace(v.LookupKeyValue))
                {
                    includeKey = true;
                    break;
                }
            }

            // Collect ordered parameter list from Master/Results
            var orderedVars = new List<(string Name, bool IsAngular)>();
            var seenVars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ReplicatedDimResultItem r in results)
            {
                if (!string.IsNullOrWhiteSpace(r.VariableName) && seenVars.Add(r.VariableName))
                    orderedVars.Add((r.VariableName, r.IsAngular));
            }

            int updatedRows = 0;
            int appendedRows = 0;
            bool wroteFirstRow = false;

            try
            {
                for (int vi = 0; vi < variants.Count; vi++)
                {
                    SolidVariantItem variant = variants[vi];
                    var valMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ReplicatedDimResultItem r in results)
                    {
                        if (r.VariantOrder == variant.Order && !string.IsNullOrWhiteSpace(r.VariableName) && r.MeasuredValue != "—")
                            valMap[r.VariableName] = r.MeasuredValue;
                    }

                    if (valMap.Count == 0)
                        continue;

                    var cols = new List<RevitLookupColumnItem>();
                    RevitLookupColumnItem keyCol = null;

                    if (includeKey)
                    {
                        keyCol = new RevitLookupColumnItem
                        {
                            Order = 0,
                            IsLookupKey = true,
                            ParameterName = "DN",
                            DataType = "length",
                            Unit = revitUnit,
                            Value = variant.LookupKeyValue?.Trim() ?? string.Empty
                        };
                        cols.Add(keyCol);
                    }

                    int ord = 1;
                    foreach (var vSpec in orderedVars)
                    {
                        cols.Add(new RevitLookupColumnItem
                        {
                            Order = ord++,
                            ParameterName = vSpec.Name,
                            DataType = vSpec.IsAngular ? "angle" : "length",
                            Unit = vSpec.IsAngular ? "degrees" : revitUnit,
                            Value = valMap.TryGetValue(vSpec.Name, out string mVal) ? mVal : string.Empty
                        });
                    }

                    string rowLabel = string.IsNullOrWhiteSpace(variant.VariantName)
                        ? $"Size_{variant.Order}"
                        : variant.VariantName.Trim();

                    if (!wroteFirstRow && (!fileExists || !updateAppend))
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        RevitLookupCsvService.WriteNewCsv(path, rowLabel, cols);
                        wroteFirstRow = true;
                        appendedRows++;
                    }
                    else
                    {
                        RevitLookupCsvService.UpsertRowToExistingCsv(path, rowLabel, cols, keyCol, out int updatedNum);
                        wroteFirstRow = true;
                        if (updatedNum > 0) updatedRows++;
                        else appendedRows++;
                    }
                }

                ShowDialogMessage(
                    "Batch Revit Lookup CSV Exported",
                    $"Saved Revit Lookup Table:\n{path}\n\n• Appended rows: {appendedRows}\n• Updated existing rows: {updatedRows}",
                    RevoDialogType.Success);
            }
            catch (Exception ex)
            {
                ShowDialogMessage("Batch Export CSV", "Unable to write CSV file.\n\n" + ex.Message, RevoDialogType.Error);
            }
        }

        private static string GetDrawingRevitLengthUnit(Document doc)
        {
            if (doc == null) return "inches";
            switch (doc.Database.Insunits)
            {
                case UnitsValue.Millimeters: return "millimeters";
                case UnitsValue.Centimeters: return "centimeters";
                case UnitsValue.Meters: return "meters";
                case UnitsValue.Feet: return "feet";
                case UnitsValue.Inches:
                default:
                    return "inches";
            }
        }

        private void ShowDialogMessage(string title, string message, RevoDialogType type)
        {
            var dlg = new RevoDialogWindow(title, message, type, "OK")
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            var about = new SolidViewsAboutWindow { Owner = this };
            about.ShowDialog();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
