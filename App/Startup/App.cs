using System;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using RevoCAD.Commands;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(RevoCAD.App.App))]
[assembly: CommandClass(typeof(BrandCommand))]
[assembly: CommandClass(typeof(SettingsCommand))]
[assembly: CommandClass(typeof(DimPrefixSuffixCommand))]
[assembly: CommandClass(typeof(DimTableCommand))]
[assembly: CommandClass(typeof(SolidViewsCommand))]

namespace RevoCAD.App
{
    public class App : IExtensionApplication
    {
        private const string RibbonTabId = "REVOCAD_TAB";
        private const string RibbonTabTitle = "RevoCAD";

        public void Initialize()
        {
            if (ComponentManager.Ribbon != null)
            {
                BuildRibbon();
            }
            else
            {
                ComponentManager.ItemInitialized += ComponentManager_ItemInitialized;
            }
        }

        public void Terminate()
        {
            ComponentManager.ItemInitialized -= ComponentManager_ItemInitialized;
        }

        private void ComponentManager_ItemInitialized(object sender, RibbonItemEventArgs e)
        {
            if (ComponentManager.Ribbon == null) return;
            ComponentManager.ItemInitialized -= ComponentManager_ItemInitialized;
            BuildRibbon();
        }

        private static void BuildRibbon()
        {
            RibbonControl ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return;

            foreach (RibbonTab existing in ribbon.Tabs)
            {
                if (string.Equals(existing.Id, RibbonTabId, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            var tab = new RibbonTab
            {
                Title = RibbonTabTitle,
                Id = RibbonTabId
            };
            ribbon.Tabs.Add(tab);

            // ============================================================
            // REVOCAD BRAND PANEL
            // ============================================================
            var brandSource = new RibbonPanelSource { Title = "RevoCAD" };
            var brandPanel = new RibbonPanel { Source = brandSource };
            brandSource.Items.Add(CreatePushButton(
                id: "cmdRevoCadBrand",
                text: "RevoCAD",
                commandName: "REVOABOUT",
                tooltip: "About RevoCAD",
                resourceName: "RevoCAD.Resources.icon_RevoCAD.png"));
            tab.Panels.Add(brandPanel);

            // ============================================================
            // SETTINGS PANEL
            // ============================================================
            var settingsSource = new RibbonPanelSource { Title = "Settings" };
            var settingsPanel = new RibbonPanel { Source = settingsSource };
            settingsSource.Items.Add(CreatePushButton(
                id: "cmdRevoCadSettings",
                text: "Settings",
                commandName: "REVOSETTINGS",
                tooltip: "Choose the appearance of RevoCAD windows (Follow AutoCAD, Light, or Dark).",
                resourceName: "RevoCAD.Resources.icon_Settings.png"));
            tab.Panels.Add(settingsPanel);

            // ============================================================
            // ANNOTATION PANEL
            // ============================================================
            var annotationSource = new RibbonPanelSource { Title = "Annotation" };
            var annotationPanel = new RibbonPanel { Source = annotationSource };
            annotationSource.Items.Add(CreatePushButton(
                id: "cmdRevoCadDimPrefixSuffix",
                text: "Dim\nPrefix/Suffix",
                commandName: "REVODIMTEXT",
                tooltip: "Add sequential or fixed prefixes and suffixes to dimensions without changing measured values.",
                resourceName: "RevoCAD.Resources.icon_DimPrefixSuffix.png"));
            annotationSource.Items.Add(CreatePushButton(
                id: "cmdRevoCadDimTable",
                text: "Dim\nTable",
                commandName: "REVODIMTABLE",
                tooltip: "Generate an AutoCAD dimension data table with bold headers from selected dimensions.",
                resourceName: "RevoCAD.Resources.icon_DimTable.png"));
            tab.Panels.Add(annotationPanel);

            // ============================================================
            // 3D TOOLS PANEL
            // ============================================================
            var tools3dSource = new RibbonPanelSource { Title = "3D Tools" };
            var tools3dPanel = new RibbonPanel { Source = tools3dSource };
            tools3dSource.Items.Add(CreatePushButton(
                id: "cmdRevoCadSolidViews",
                text: "Solid\nViews & Dim",
                commandName: "REVOSOLIDVIEWS",
                tooltip: "Generate 2D Section and Plan views from 3D solids, replicate Master dimensions across size variants, and batch-export to Revit Lookup CSV.",
                resourceName: "RevoCAD.Resources.icon_SolidViewsDim.png"));
            tab.Panels.Add(tools3dPanel);
        }

        private static RibbonButton CreatePushButton(
            string id,
            string text,
            string commandName,
            string tooltip,
            string resourceName)
        {
            return new RibbonButton
            {
                Id = id,
                Text = text,
                ShowText = true,
                ShowImage = true,
                Size = RibbonItemSize.Large,
                Orientation = Orientation.Vertical,
                ToolTip = tooltip,
                Image = GetEmbeddedImage(resourceName, 16),
                LargeImage = GetEmbeddedImage(resourceName, 32),
                CommandParameter = commandName,
                CommandHandler = new AcadRibbonCommandHandler(commandName)
            };
        }

        private static ImageSource GetEmbeddedImage(string resourceName, int targetSize)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;

                    var decoder = new PngBitmapDecoder(
                        stream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);

                    BitmapSource frame = decoder.Frames[0];
                    double scaleX = targetSize / frame.Width;
                    double scaleY = targetSize / frame.Height;

                    var resized = new TransformedBitmap(frame, new ScaleTransform(scaleX, scaleY));
                    resized.Freeze();
                    return resized;
                }
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        private sealed class AcadRibbonCommandHandler : ICommand
        {
            private readonly string commandName;

            public AcadRibbonCommandHandler(string commandName)
            {
                this.commandName = commandName;
            }

            public event EventHandler CanExecuteChanged
            {
                add { }
                remove { }
            }

            public bool CanExecute(object parameter) => true;

            public void Execute(object parameter)
            {
                Document doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.SendStringToExecute("_" + commandName + " ", true, false, false);
                }
            }
        }
    }
}
