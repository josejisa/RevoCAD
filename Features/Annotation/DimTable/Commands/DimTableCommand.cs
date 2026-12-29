using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.Models;
using RevoCAD.Services;
using RevoCAD.UI;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace RevoCAD.Commands
{
    public class DimTableCommand
    {
        [CommandMethod("REVODIMTABLE", CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void Execute()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                var noDocDialog = new RevoDialogWindow(
                    "Dim Table",
                    "Please open a drawing before running REVODIMTABLE.",
                    RevoDialogType.Warning,
                    "OK");
                AcadApp.ShowModalWindow(noDocDialog);
                return;
            }

            try
            {
                List<DimSelectionItem> implied = DimSelectionService.GetImpliedDimensions(doc, out int ignoredCount);
                var ids = new List<ObjectId>(implied.Count);
                foreach (DimSelectionItem item in implied)
                    ids.Add(item.DimensionId);

                List<DimTableRowItem> rows;
                DimTableOptions detectedOptions = null;

                if (ids.Count == 0)
                {
                    ObjectId impliedTable = DimTableService.GetFirstImpliedTable(doc);
                    if (!impliedTable.IsNull)
                    {
                        rows = DimTableService.ReadExistingTableRows(doc, impliedTable, out detectedOptions);
                        foreach (DimTableRowItem row in rows)
                            row.SyncStatus = "Loaded from Table";
                        if (ignoredCount > 0)
                            ignoredCount--;
                    }
                    else
                    {
                        rows = new List<DimTableRowItem>();
                    }
                }
                else
                {
                    rows = DimTableService.LoadTableRows(doc, ids, "Auto");
                }

                var window = new DimTableWindow(doc, rows, ignoredCount, detectedOptions);
                AcadApp.ShowModalWindow(window);
            }
            catch (System.Exception ex)
            {
                var errorDialog = new RevoDialogWindow(
                    "Dim Table",
                    "Unable to open Dim Table.\n\n" + ex.Message,
                    RevoDialogType.Error,
                    "OK");
                AcadApp.ShowModalWindow(errorDialog);
            }
        }
    }
}
