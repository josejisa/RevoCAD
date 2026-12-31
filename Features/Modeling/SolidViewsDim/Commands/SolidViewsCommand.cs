using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace RevoCAD.Commands
{
    public class SolidViewsCommand
    {
        [CommandMethod("REVOSOLIDVIEWS", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void Execute()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                var noDocDialog = new RevoDialogWindow(
                    "Solid Views & Smart Dim",
                    "Please open a drawing before running REVOSOLIDVIEWS.",
                    RevoDialogType.Warning,
                    "OK");
                AcadApp.ShowModalWindow(noDocDialog);
                return;
            }

            try
            {
                List<SolidVariantItem> implied = SolidViewGeneratorService.GetImpliedVariants(doc);
                var window = new SolidViewsWindow(doc, implied);
                AcadApp.ShowModalWindow(window);
            }
            catch (System.Exception ex)
            {
                var errorDialog = new RevoDialogWindow(
                    "Solid Views & Smart Dim",
                    "Unable to open Solid Views & Smart Dim.\n\n" + ex.Message,
                    RevoDialogType.Error,
                    "OK");
                AcadApp.ShowModalWindow(errorDialog);
            }
        }
    }
}
