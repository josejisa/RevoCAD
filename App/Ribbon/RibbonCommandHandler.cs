using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.Windows;
using RevoCAD.Commands;

#if ACAD2010
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#endif

namespace RevoCAD.App.Ribbon
{
    /// <summary>
    /// Manejador ICommand para los botones del Ribbon de AutoCAD.
    /// Ejecuta el comando en el documento activo o abre directamente la ventana WPF
    /// si AutoCAD esta en la pantalla de inicio sin dibujos abiertos.
    /// </summary>
    public sealed class RibbonCommandHandler : System.Windows.Input.ICommand
    {
        public event EventHandler CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object parameter)
        {
            return true;
        }

        public void Execute(object parameter)
        {
            RibbonButton button = parameter as RibbonButton;
            string commandName = button != null ? Convert.ToString(button.CommandParameter) : string.Empty;
            if (string.IsNullOrWhiteSpace(commandName))
                return;

            string normalized = commandName.Trim();

            try
            {
                Document doc = AcadApp.DocumentManager != null
                    ? AcadApp.DocumentManager.MdiActiveDocument
                    : null;

                if (doc != null)
                {
                    // El guion bajo (_) fuerza el comando en ingles sin importar si AutoCAD esta en espanol o ingles.
                    doc.SendStringToExecute("_" + normalized + " ", true, false, false);
                    return;
                }
            }
            catch (Exception)
            {
                // Si no hay documento activo (Start Tab), abrir directamente la ventana WPF.
            }

            if (string.Equals(normalized, "REVOCAD_ABOUT", StringComparison.OrdinalIgnoreCase))
            {
                BrandCommand.ShowAboutWindow();
            }
            else if (string.Equals(normalized, "REVOCAD_SETTINGS", StringComparison.OrdinalIgnoreCase))
            {
                SettingsCommand.ShowSettingsWindow();
            }
        }
    }
}
