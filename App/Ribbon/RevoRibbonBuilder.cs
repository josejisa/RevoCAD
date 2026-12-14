using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Windows;

#if ACAD2010
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#endif

namespace RevoCAD.App.Ribbon
{
    /// <summary>
    /// Construye y mantiene la pestana "RevoCAD" en el Ribbon de AutoCAD (2010 - 2027+).
    /// Maneja inicializacion diferida (cuando ComponentManager.Ribbon aun es null al arrancar)
    /// y cambios de espacio de trabajo (WSCURRENT).
    /// </summary>
    public static class RevoRibbonBuilder
    {
        public const string TabId = "RevoCAD_RibbonTab";
        public const string TabTitle = "RevoCAD";

        private static bool hooksAttached;
        private static readonly RibbonCommandHandler CommandHandler = new RibbonCommandHandler();

        public static void Initialize()
        {
            AttachLifecycleHooks();
            EnsureRibbonCreated();
        }

        public static void Shutdown()
        {
            if (!hooksAttached) return;
            hooksAttached = false;
            try
            {
                ComponentManager.ItemInitialized -= OnComponentManagerItemInitialized;
                AcadApp.SystemVariableChanged -= OnSystemVariableChanged;
                AcadApp.Idle -= OnApplicationIdle;
            }
            catch (Exception) { }
        }

        private static void AttachLifecycleHooks()
        {
            if (hooksAttached) return;
            hooksAttached = true;

            try
            {
                ComponentManager.ItemInitialized += OnComponentManagerItemInitialized;
            }
            catch (Exception) { }

            try
            {
                AcadApp.SystemVariableChanged += OnSystemVariableChanged;
            }
            catch (Exception) { }

            try
            {
                AcadApp.Idle += OnApplicationIdle;
            }
            catch (Exception) { }
        }

        private static void OnComponentManagerItemInitialized(object sender, RibbonItemEventArgs e)
        {
            if (ComponentManager.Ribbon != null)
            {
                EnsureRibbonCreated();
            }
        }

        private static void OnSystemVariableChanged(object sender, Autodesk.AutoCAD.ApplicationServices.SystemVariableChangedEventArgs e)
        {
            if (e != null && string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase))
            {
                EnsureRibbonCreated();
            }
        }

        private static void OnApplicationIdle(object sender, EventArgs e)
        {
            if (ComponentManager.Ribbon == null) return;
            EnsureRibbonCreated();
            try
            {
                // Una vez creada la pestana en el Ribbon, dejamos de escuchar Idle para cero overhead.
                if (FindRevoTab(ComponentManager.Ribbon) != null)
                {
                    AcadApp.Idle -= OnApplicationIdle;
                }
            }
            catch (Exception) { }
        }

        public static void EnsureRibbonCreated()
        {
            try
            {
                RibbonControl ribbon = ComponentManager.Ribbon;
                if (ribbon == null) return;

                if (FindRevoTab(ribbon) != null) return;

                RibbonTab revoTab = new RibbonTab
                {
                    Title = TabTitle,
                    Id = TabId,
                    IsVisible = true
                };

                // ============================================================
                // 1. REVOCAD BRAND PANEL (sin titulo visible, igual que RevoManager)
                // ============================================================
                RibbonPanelSource brandPanelSource = new RibbonPanelSource
                {
                    Title = string.Empty,
                    Id = "RevoCAD_BrandPanelSource"
                };

                RibbonPanel brandPanel = new RibbonPanel
                {
                    Source = brandPanelSource
                };

                RibbonButton brandButton = CreateLargeRibbonButton(
                    id: "cmdRevoCADBrand",
                    text: "RevoCAD",
                    commandParameter: "REVOCAD_ABOUT",
                    toolTipTitle: "RevoCAD",
                    toolTipContent: "About us — Version, compatibility, and plugin details.",
                    resourceName: "RevoCAD.Resources.icon_RevoCAD.png",
                    fallbackCog: false);

                brandPanelSource.Items.Add(brandButton);
                revoTab.Panels.Add(brandPanel);

                // ============================================================
                // 2. SETTINGS PANEL (Appearance Light/Dark/AutoCAD & Floating Tools)
                // ============================================================
                RibbonPanelSource settingsPanelSource = new RibbonPanelSource
                {
                    Title = "Settings",
                    Id = "RevoCAD_SettingsPanelSource"
                };

                RibbonPanel settingsPanel = new RibbonPanel
                {
                    Source = settingsPanelSource
                };

                RibbonButton settingsButton = CreateLargeRibbonButton(
                    id: "cmdRevoCADSettings",
                    text: "Settings",
                    commandParameter: "REVOCAD_SETTINGS",
                    toolTipTitle: "Settings",
                    toolTipContent: "Choose the appearance of RevoCAD windows (Follow AutoCAD, Light, or Dark).",
                    resourceName: "RevoCAD.Resources.icon_Settings.png",
                    fallbackCog: true);

                settingsPanelSource.Items.Add(settingsButton);
                revoTab.Panels.Add(settingsPanel);

                ribbon.Tabs.Add(revoTab);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("RevoCAD Ribbon creation: " + ex.Message);
            }
        }

        private static RibbonTab FindRevoTab(RibbonControl ribbon)
        {
            if (ribbon == null || ribbon.Tabs == null) return null;
            foreach (RibbonTab tab in ribbon.Tabs)
            {
                if (tab != null && (string.Equals(tab.Id, TabId, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(tab.Title, TabTitle, StringComparison.OrdinalIgnoreCase)))
                {
                    return tab;
                }
            }
            return null;
        }

        private static RibbonButton CreateLargeRibbonButton(
            string id,
            string text,
            string commandParameter,
            string toolTipTitle,
            string toolTipContent,
            string resourceName,
            bool fallbackCog)
        {
            RibbonToolTip toolTip = new RibbonToolTip
            {
                Title = toolTipTitle,
                Content = toolTipContent,
                Command = commandParameter
            };

            RibbonButton button = new RibbonButton
            {
                Id = id,
                Name = text,
                Text = text,
                ShowText = true,
                ShowImage = true,
                Size = RibbonItemSize.Large,
                Orientation = Orientation.Vertical,
                CommandParameter = commandParameter,
                CommandHandler = CommandHandler,
                ToolTip = toolTip,
                Image = LoadEmbeddedImage(resourceName, 16, fallbackCog),
                LargeImage = LoadEmbeddedImage(resourceName, 32, fallbackCog)
            };

            return button;
        }

        private static ImageSource LoadEmbeddedImage(string resourceName, int decodeSize, bool fallbackCog)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream != null)
                    {
                        BitmapImage image = new BitmapImage();
                        image.BeginInit();
                        image.StreamSource = stream;
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        if (decodeSize > 0)
                            image.DecodePixelWidth = decodeSize;
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                }
            }
            catch (Exception) { }

            return CreateVectorFallback(decodeSize > 0 ? decodeSize : 32, fallbackCog);
        }

        private static ImageSource CreateVectorFallback(int size, bool cog)
        {
            double scale = size / 32.0;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(scale, scale));
                Brush blue = new SolidColorBrush(Color.FromRgb(47, 128, 237));
                Pen pen = new Pen(blue, 2.6);
                if (cog)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        double angle = i * Math.PI / 4.0;
                        double dx = Math.Cos(angle), dy = Math.Sin(angle);
                        dc.DrawLine(pen, new Point(16 + dx * 10, 16 + dy * 10),
                            new Point(16 + dx * 13, 16 + dy * 13));
                    }
                    dc.DrawEllipse(null, pen, new Point(16, 16), 9, 9);
                    dc.DrawEllipse(blue, null, new Point(16, 16), 3.5, 3.5);
                }
                else
                {
                    dc.DrawRoundedRectangle(blue, null, new Rect(4, 4, 24, 24), 5, 5);
                }
            }
            RenderTargetBitmap bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
