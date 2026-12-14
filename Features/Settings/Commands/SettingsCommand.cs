using System;
using System.Reflection;
using System.Windows.Interop;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.UI;

#if ACAD2010
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#endif

[assembly: CommandClass(typeof(RevoCAD.Commands.SettingsCommand))]

namespace RevoCAD.Commands
{
    public class SettingsCommand
    {
        [CommandMethod("REVOCAD_SETTINGS", CommandFlags.Modal)]
        public void Execute()
        {
            ShowSettingsWindow();
        }

        public static void ShowSettingsWindow()
        {
            try
            {
                SettingsWindow window = new SettingsWindow();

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
                    "Unable to open RevoCAD Settings.\n\n" + ex.Message,
                    "RevoCAD",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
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
