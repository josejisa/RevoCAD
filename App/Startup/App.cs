using System;
using Autodesk.AutoCAD.Runtime;
using RevoCAD.App.Ribbon;

#if NET5_0_OR_GREATER
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif

[assembly: ExtensionApplication(typeof(RevoCAD.App.RevoCadApplication))]

namespace RevoCAD.App
{
    /// <summary>
    /// Punto de entrada oficial de RevoCAD al iniciar AutoCAD (2010 - 2027+).
    /// Crea automaticamente la pestana "RevoCAD" en el Ribbon sin requerir comandos manuales.
    /// </summary>
    public class RevoCadApplication : IExtensionApplication
    {
        public void Initialize()
        {
            try
            {
                RevoRibbonBuilder.Initialize();
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Trace.TraceError("RevoCAD Initialize error: " + ex);
            }
        }

        public void Terminate()
        {
            try
            {
                RevoRibbonBuilder.Shutdown();
            }
            catch (System.Exception) { }
        }
    }
}
