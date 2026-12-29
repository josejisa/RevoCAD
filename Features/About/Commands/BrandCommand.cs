using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.Models;
using RevoCAD.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace RevoCAD.Commands
{
    public class BrandCommand
    {
        [CommandMethod("REVOABOUT", CommandFlags.Modal)]
        public void Execute()
        {
            try
            {
                string acadVer = Convert.ToString(AcadApp.GetSystemVariable("ACADVER")) ?? string.Empty;
                string displayVersion = FormatAutoCadVersion(acadVer);

                var aboutInfo = new AboutInfo
                {
                    PluginVersion = "V1.0.1",
                    Author = "José Luis J. S.",
                    AutoCadVersion = displayVersion,
                    Compatibility = "Autodesk AutoCAD 2021 - 2027",
                    Description =
                        "RevoCAD provides tools to streamline drawing management, " +
                        "automation, and CAD documentation workflows in Autodesk AutoCAD."
                };

                var window = new AboutWindow(aboutInfo);
                AcadApp.ShowModalWindow(window);
            }
            catch (System.Exception ex)
            {
                var errorDialog = new RevoDialogWindow(
                    "RevoCAD",
                    "Unable to open RevoCAD About.\n\n" + ex.Message,
                    RevoDialogType.Error,
                    "OK");
                AcadApp.ShowModalWindow(errorDialog);
            }
        }

        private static string FormatAutoCadVersion(string rawAcadVer)
        {
            if (string.IsNullOrWhiteSpace(rawAcadVer))
                return "Autodesk AutoCAD";

            string major = rawAcadVer.Split(' ')[0].Trim();
            if (major.StartsWith("24.0")) return "Autodesk AutoCAD 2021";
            if (major.StartsWith("24.1")) return "Autodesk AutoCAD 2022";
            if (major.StartsWith("24.2")) return "Autodesk AutoCAD 2023";
            if (major.StartsWith("24.3")) return "Autodesk AutoCAD 2024";
            if (major.StartsWith("25.0")) return "Autodesk AutoCAD 2025";
            if (major.StartsWith("25.1")) return "Autodesk AutoCAD 2026";
            if (major.StartsWith("26.0")) return "Autodesk AutoCAD 2027";
            return "Autodesk AutoCAD (" + major + ")";
        }
    }
}
