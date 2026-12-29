# REVOCAD — PROMPT MAESTRO DE DESARROLLO (V1.0.1)

## 1. CONTEXTO DEL PROYECTO Y FUENTE DE VERDAD

**RevoCAD** es un complemento profesional para **Autodesk AutoCAD (2021–2027)** en **C# / WPF / AutoCAD .NET API (x64)** desarrollado en **Visual Studio 2026**.

**REGLA FUNDAMENTAL: EL REPOSITORIO VIGENTE ES LA ÚNICA FUENTE DE VERDAD DEL PROYECTO.**

1. **Entorno conectado a GitHub (`origin`):** el repositorio Git en vivo (`josejisa/RevoCAD`, `origin/main` y la rama activa), ejecutando siempre `git fetch` al iniciar sesión o cuando el propietario avise de cambios subidos desde su equipo.
2. **No reconstruir** el proyecto utilizando suposiciones externas ni parches antiguos. El código real vigente siempre tiene prioridad.

---

## 2. INSPECCIÓN OBLIGATORIA ANTES DE MODIFICAR

Antes de proponer cambios o escribir código:
1. Verificar el estado real del repositorio (`git fetch`, `git status`, `HEAD`).
2. Inspeccionar la estructura de carpetas, `RevoCAD.csproj`, `RevoCAD.sln`, `RevoCAD.MultiAcad.targets`, `Directory.Build.props`, `PackageContents.xml`, XAML, C# y recursos.
3. Leer `README.md` y `PROMT.md`.
4. Comprobar dependencias y posibles regresiones antes de intervenir.

---

## 3. ARQUITECTURA, MÓDULOS Y REGLA DE AISLAMIENTO

RevoCAD es un proyecto modular registrado mediante `PackageContents.xml` → `App/Startup/App.cs`:
- **About** (`Features/About/`) — comando `REVOABOUT`
- **Annotation** (`Features/Annotation/`) — comandos `REVODIMTEXT` (`Dim Prefix/Suffix`) y `REVODIMTABLE` (`Dim Table` + exportador Revit Lookup CSV)
- **Settings** (`Features/Settings/`) — comando `REVOSETTINGS`
- **Capa compartida UI** (`Shared/UI/Theming/`, `Shared/UI/Dialogs/`)
- **Recursos y estilos** (`Resources/Styles/`, `Resources/Icons/`, `Resources/Branding/`)

### Regla de aislamiento
- No modificar archivos `.cs`, `.xaml` ni recursos que ya funcionen o que no correspondan al cambio solicitado.
- Los cambios deben ser incrementales, localizados, completos, compatibles con la arquitectura vigente y reversibles.

---

## 4. REGLA DE ORO DE LA INTERFAZ (WPF · LIGHT / DARK · INGLÉS)

**REVOCAD DEBE MANTENER UNA IDENTIDAD VISUAL CONSISTENTE CON REVOMANAGER.**

- **Idioma obligatorio de UI y avisos:** toda la interfaz de usuario de RevoCAD (ventanas, botones, etiquetas, tooltips, mensajes de información, advertencia, error, selección y cancelación) debe estar **100% en inglés**.
- **Sistema visual WPF obligatorio:** todas las ventanas y diálogos deben usar `ThemeService.Attach(this)`, `RevoWindowFrame`, `RevoTypography.xaml`, `RevoButtonStyles.xaml` y `RevoDialogWindow`. **Prohibido usar `MessageBox` nativo.**
- **Contrato visual Light, Dark y tipografía:**
  - **Light** (`Resources/Styles/Theme/Light.xaml`) es la referencia visual inmutable.
  - **Dark** (`Resources/Styles/Theme/Dark.xaml`) conserva la paleta slate con contraste legible y overrides nativos para `ComboBox`, `TabItem`, `CheckBox`, `RadioButton` y `DataGrid`.
  - **Tipografía global:** usar `RevoTypography.xaml` y los roles semánticos (`WindowTitle`, `Section`, `Subheading`, `Body`, `Control`, `Grid`, `Support`) con `DynamicResource`.
  - **Marco luminoso obligatorio:** `RevoWindowFrame` enlazado a `RevoTheme_WindowChromeBorder` y `RevoTheme_WindowChromeShadow`.
  - **Apariencia compartida:** `ThemeService` (`AutoCAD` / `COLORTHEME`, `Light`, `Dark`) se guarda exclusivamente en `%APPDATA%\RevoCAD\appearance.txt`; nunca modifica archivos `.dwg` ni cambia el tema de AutoCAD.
- **Iconos de nuevos comandos:** solicitar siempre el icono oficial al propietario antes de generar uno propio, salvo que el propietario indique expresamente crear uno temporal para pruebas.

---

## 5. COMPATIBILIDAD MULTI-AUTOCAD (2021–2027) Y REGLAS DE API

Frameworks y versiones objetivo:
- **AutoCAD 2021–2024 (`R24.0`–`R24.3`):** `net48` (`AutoCAD.NET` `24.0.0`–`24.3.0`).
- **AutoCAD 2025–2026 (`R25.0`–`R25.1`):** `net8.0-windows` (`AutoCAD.NET` `25.0.1`–`25.1.0`).
- **AutoCAD 2027 (`R26.0`):** `net10.0-windows` (`AutoCAD.NET` `26.0.0`, habilitado automáticamente en VS 2026 / MSBuild 18+).

Reglas técnicas obligatorias de AutoCAD API:
- Toda lectura/escritura sobre `Database` debe ejecutarse dentro de un `Transaction` debidamente confirmado (`Commit()`) o revertido (`Abort()` / `Dispose()`).
- En comandos con `CommandFlags.Session` o interacciones desde ventanas no modales, bloquear el documento con `using (doc.LockDocument())`.
- **Nunca usar `Task.Run` para ejecutar operaciones de la API de AutoCAD.**
- Usar `Autodesk.AutoCAD.ApplicationServices.Application.ShowModalWindow(...)` para ventanas modales WPF sobre AutoCAD.
- Despliegue automático en Debug mediante `.bundle`: `%APPDATA%\Autodesk\ApplicationPlugins\RevoCAD.bundle\` (`PackageContents.xml` + `Contents\AcadYYYY\RevoCAD.dll`).

---

## 6. BUILD, PRUEBAS Y HONESTIDAD DE VALIDACIÓN

Nunca declarar `Build 0 Errors`, `Compilación aprobada` ni `Runtime validado` sin evidencia real. Distinguir siempre entre:
- **Verificado estáticamente:** inspección de código, sintaxis, XML/XAML y estructura.
- **Compilado:** compilación real completada en Windows / Visual Studio 2026.
- **Validado en AutoCAD:** ejecución comprobada dentro de Autodesk AutoCAD (indicando versión y casos probados).
- **Validado por el usuario:** confirmación expresa del propietario en su entorno.

---

## 7. FLUJO DE TRABAJO — GITHUB Y VISUAL STUDIO 2026

1. **Rama de trabajo dedicada:** después del commit inicial en `main`, los cambios se entregan en una rama temporal (`work/...`, `feat/...`, `fix/...`) — **nunca directo sobre `main`** sin autorización expresa.
2. **Control del propietario:** el propietario actualiza su repositorio local en **Visual Studio 2026**, compila, valida en AutoCAD y realiza la integración oficial en `main`.
3. **Idioma de comunicación:** español (conservando en inglés nombres técnicos, clases, controles y textos de interfaz).
