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
    public class DimPrefixSuffixCommand
    {
        [CommandMethod("REVODIMTEXT", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void Execute()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                var noDocDialog = new RevoDialogWindow(
                    "Dim Prefix / Suffix",
                    "Please open a drawing before running REVODIMTEXT.",
                    RevoDialogType.Warning,
                    "OK");
                AcadApp.ShowModalWindow(noDocDialog);
                return;
            }

            try
            {
                List<DimSelectionItem> initialItems = DimSelectionService.GetImpliedDimensions(doc, out int ignoredCount);
                var window = new DimPrefixSuffixWindow(doc, initialItems, ignoredCount);
                AcadApp.ShowModalWindow(window);
            }
            catch (System.Exception ex)
            {
                var errorDialog = new RevoDialogWindow(
                    "Dim Prefix / Suffix",
                    "Unable to open Dim Prefix / Suffix.\n\n" + ex.Message,
                    RevoDialogType.Error,
                    "OK");
                AcadApp.ShowModalWindow(errorDialog);
            }
        }
    }
}
