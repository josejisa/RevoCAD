using System;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace RevoCAD.Commands
{
    public class SettingsCommand
    {
        [CommandMethod("REVOSETTINGS", CommandFlags.Modal)]
        public void Execute()
        {
            try
            {
                var window = new SettingsWindow();
                AcadApp.ShowModalWindow(window);
            }
            catch (System.Exception ex)
            {
                var errorDialog = new RevoDialogWindow(
                    "RevoCAD",
                    "Unable to open RevoCAD Settings.\n\n" + ex.Message,
                    RevoDialogType.Error,
                    "OK");
                AcadApp.ShowModalWindow(errorDialog);
            }
        }
    }
}
