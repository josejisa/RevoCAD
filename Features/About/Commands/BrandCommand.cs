using System;
using System.Reflection;
using System.Windows.Interop;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.Models;
using RevoCAD.UI;

#if ACAD2010
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#endif

[assembly: CommandClass(typeof(RevoCAD.Commands.BrandCommand))]

namespace RevoCAD.Commands
{
    public class BrandCommand
    {
        [CommandMethod("REVOCAD_ABOUT", CommandFlags.Modal)]
        public void Execute()
        {
            ShowAboutWindow();
        }

        public static void ShowAboutWindow()
        {
            try
            {
                string hostVersion = DetectAutoCadVersion();

                AboutInfo aboutInfo = new AboutInfo
                {
                    PluginVersion = "V1.0.0",
                    Author = "José Luis J. S.",
                    AutoCadVersion = hostVersion,
                    Compatibility = "Autodesk AutoCAD 2010 - 2027",
                    Description =
                        "RevoCAD provides unified tools, consistent Light/Dark theming, " +
                        "and streamlined CAD automation workflows across Autodesk AutoCAD 2010 through 2027."
                };

                AboutWindow window = new AboutWindow(aboutInfo);

                IntPtr mainHandle = GetAutoCadMainWindowHandle();
                if (mainHandle != IntPtr.Zero)
                {
                    new WindowInteropHelper(window) { Owner = mainHandle };
                }

                window.ShowDialog();
            }
            catch (System.Exception ex)
            {
                System.Windows.MessageBox.Show(
                    "Unable to open RevoCAD About.\n\n" + ex.Message,
                    "RevoCAD",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
        }

        private static string DetectAutoCadVersion()
        {
            try
            {
                object acadVerObj = AcadApp.GetSystemVariable("ACADVER");
                string rawVer = acadVerObj != null ? acadVerObj.ToString() : string.Empty;
                if (!string.IsNullOrWhiteSpace(rawVer))
                {
                    return "Autodesk AutoCAD (" + rawVer.Split(' ')[0] + ")";
                }
            }
            catch (System.Exception) { }
            return "Autodesk AutoCAD";
        }

        private static IntPtr GetAutoCadMainWindowHandle()
        {
            try
            {
                PropertyInfo prop = typeof(AcadApp).GetProperty("MainWindow", BindingFlags.Public | BindingFlags.Static);
                object mainWin = prop != null ? prop.GetValue(null, null) : null;
                if (mainWin != null)
                {
                    PropertyInfo handleProp = mainWin.GetType().GetProperty("Handle", BindingFlags.Public | BindingFlags.Instance);
                    if (handleProp != null)
                    {
                        object val = handleProp.GetValue(mainWin, null);
                        if (val is IntPtr ptr) return ptr;
                    }
                }
            }
            catch (System.Exception) { }

            try
            {
                return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            }
            catch (System.Exception)
            {
                return IntPtr.Zero;
            }
        }
    }
}
