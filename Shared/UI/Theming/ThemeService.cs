using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RevoCAD.Shared.UI
{
    /// <summary>
    /// Gestor de temas Light / Dark / Follow AutoCAD desacoplado de la base de datos DWG.
    /// Aplica el diccionario de paleta por ventana (seguro dentro de acad.exe sin pisar
    /// recursos globales de otros complementos). Compatible con AutoCAD 2010 - 2027+.
    /// </summary>
    public static class ThemeService
    {
        public const string PluginAssemblyName = "RevoCAD";
        public const string AppDataFolderName = "RevoCAD";

        public enum AppearanceMode { AutoCAD, Light, Dark }

        private sealed class WindowTheme
        {
            public Window Window;
            public ResourceDictionary Palette;
            public bool IsDark;
            public readonly HashSet<Control> DarkTemplates = new HashSet<Control>();
            public readonly HashSet<ComboBox> DarkItemStyles = new HashSet<ComboBox>();
        }

        private static readonly List<WindowTheme> Windows = new List<WindowTheme>();
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDataFolderName, "appearance.txt");
        private static readonly DispatcherTimer Timer = new DispatcherTimer(DispatcherPriority.Background);
        private static bool initialized;
        private static AppearanceMode preference = AppearanceMode.AutoCAD;
        private static bool lastHostDark;

        public static event EventHandler AppearanceChanged;

        public static AppearanceMode Preference
        {
            get { EnsureInitialized(); return preference; }
        }

        public static bool EffectiveDark
        {
            get
            {
                EnsureInitialized();
                return preference == AppearanceMode.Dark ||
                    (preference == AppearanceMode.AutoCAD && ReadAutoCadDark());
            }
        }

        public static string ActiveThemeDescription
        {
            get { return EffectiveDark ? "Dark" : "Light"; }
        }

        public static void Attach(Window window)
        {
            if (window == null) return;
            EnsureInitialized();
            foreach (WindowTheme item in Windows)
                if (ReferenceEquals(item.Window, window)) return;

            var registration = new WindowTheme { Window = window };
            Windows.Add(registration);
            ApplyTo(registration, EffectiveDark);
            ApplySharedWindowChrome(window);
            window.Activated += WindowActivated;
            window.Loaded += WindowLoaded;
            window.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(WindowSelectionChanged), true);
            window.Closed += WindowClosed;
            if (!Timer.IsEnabled) Timer.Start();
        }

        public static bool SetPreference(AppearanceMode mode)
        {
            EnsureInitialized();
            if (!Enum.IsDefined(typeof(AppearanceMode), mode)) return false;
            preference = mode;
            RefreshAll();
            bool saved = Save(mode);
            AppearanceChanged?.Invoke(null, EventArgs.Empty);
            return saved;
        }

        private static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    AppearanceMode value;
                    if (Enum.TryParse(File.ReadAllText(SettingsPath).Trim(), true, out value)
                        && Enum.IsDefined(typeof(AppearanceMode), value)) preference = value;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            lastHostDark = ReadAutoCadDark();
            Timer.Interval = TimeSpan.FromSeconds(1);
            Timer.Tick += OnTimerTick;
        }

        private static bool Save(AppearanceMode mode)
        {
            try
            {
                string directory = Path.GetDirectoryName(SettingsPath);
                Directory.CreateDirectory(directory);
                File.WriteAllText(SettingsPath, mode.ToString());
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// Lee COLORTHEME de AutoCAD por reflexion (0 = Dark, 1 = Light) para funcionar
        /// en AutoCAD 2010 - 2027+ sin acoplar el assembly UI a una version fija de accoremgd/acmgd.
        /// </summary>
        private static bool ReadAutoCadDark()
        {
            try
            {
                Type appType = Type.GetType("Autodesk.AutoCAD.ApplicationServices.Core.Application, accoremgd", false)
                    ?? Type.GetType("Autodesk.AutoCAD.ApplicationServices.Application, acmgd", false);
                MethodInfo getSysVar = appType?.GetMethod("GetSystemVariable", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                object raw = getSysVar?.Invoke(null, new object[] { "COLORTHEME" });
                if (raw != null)
                {
                    int theme = Convert.ToInt32(raw);
                    return theme == 0; // En AutoCAD: 0 = Dark, 1 = Light
                }
            }
            catch (Exception) { }
            return false;
        }

        private static void ApplyTo(WindowTheme registration, bool dark)
        {
            if (registration.Palette != null && registration.IsDark == dark) return;

            if (!dark) RestoreNativeTemplates(registration);

            var replacement = new ResourceDictionary
            {
                Source = new Uri("/" + PluginAssemblyName + ";component/Resources/Styles/Theme/" +
                    (dark ? "Dark" : "Light") + ".xaml", UriKind.Relative)
            };
            if (registration.Palette != null)
                registration.Window.Resources.MergedDictionaries.Remove(registration.Palette);
            registration.Window.Resources.MergedDictionaries.Add(replacement);
            registration.Palette = replacement;
            registration.IsDark = dark;
            ApplySharedWindowChrome(registration.Window);

            if (dark && registration.Window.IsLoaded)
                ApplyNativeDarkTemplates(registration);
        }

        private static void ApplySharedWindowChrome(Window window)
        {
            if (window == null) return;
            Border frame = window.FindName("RevoWindowFrame") as Border;
            if (frame == null)
            {
                var root = window.Content as Grid;
                if (root == null) return;
                foreach (UIElement child in root.Children)
                {
                    var candidate = child as Border;
                    if (candidate == null || candidate.CornerRadius.TopLeft <= 0) continue;
                    frame = candidate;
                    break;
                }
            }
            if (frame == null) return;

            frame.SetResourceReference(Border.BorderBrushProperty, "RevoTheme_WindowChromeBorder");
            frame.SetResourceReference(UIElement.EffectProperty, "RevoTheme_WindowChromeShadow");
            if (frame.BorderThickness.Left < 1.5 || frame.BorderThickness.Top < 1.5 ||
                frame.BorderThickness.Right < 1.5 || frame.BorderThickness.Bottom < 1.5)
                frame.BorderThickness = new Thickness(1.5);
        }

        private static void WindowLoaded(object sender, RoutedEventArgs e)
        {
            var window = sender as Window;
            if (window == null || !ReferenceEquals(e.OriginalSource, window)) return;
            ApplySharedWindowChrome(window);
            WindowTheme registration = Find(window);
            if (registration != null && registration.IsDark)
                ApplyNativeDarkTemplates(registration);
        }

        private static void WindowSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(e.OriginalSource is TabControl)) return;
            var window = sender as Window;
            if (window == null) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                WindowTheme registration = Find(window);
                if (registration != null && registration.IsDark)
                    ApplyNativeDarkTemplates(registration);
            }), DispatcherPriority.ContextIdle);
        }

        private static WindowTheme Find(Window window)
        {
            foreach (WindowTheme item in Windows)
                if (ReferenceEquals(item.Window, window)) return item;
            return null;
        }

        private static bool StyleDefinesTemplate(Style style)
        {
            for (Style current = style; current != null; current = current.BasedOn)
                foreach (SetterBase setter in current.Setters)
                {
                    var propertySetter = setter as Setter;
                    if (propertySetter != null && propertySetter.Property == Control.TemplateProperty)
                        return true;
                }
            return false;
        }

        private static void ApplyNativeDarkTemplates(WindowTheme registration)
        {
            var window = registration.Window;
            var comboTemplate = window.TryFindResource("RevoDark_ComboBoxTemplate") as ControlTemplate;
            var tabTemplate = window.TryFindResource("RevoDark_TabItemTemplate") as ControlTemplate;
            var checkTemplate = window.TryFindResource("RevoDark_CheckBoxTemplate") as ControlTemplate;
            var radioTemplate = window.TryFindResource("RevoDark_RadioButtonTemplate") as ControlTemplate;
            var itemStyle = window.TryFindResource("RevoDark_ComboBoxItemStyle") as Style;
            if (comboTemplate == null || tabTemplate == null || itemStyle == null ||
                checkTemplate == null || radioTemplate == null) return;

            var pending = new Stack<DependencyObject>();
            var visited = new HashSet<DependencyObject>();
            pending.Push(window);
            while (pending.Count > 0)
            {
                DependencyObject current = pending.Pop();
                if (current == null || !visited.Add(current)) continue;
                var combo = current as ComboBox;
                if (combo != null)
                {
                    if (!combo.IsEditable && CanOverrideNativeTemplate(combo))
                    {
                        combo.SetValue(Control.TemplateProperty, comboTemplate);
                        registration.DarkTemplates.Add(combo);
                        if (combo.ItemContainerStyle == null &&
                            combo.ReadLocalValue(ItemsControl.ItemContainerStyleProperty) == DependencyProperty.UnsetValue)
                        {
                            combo.SetValue(ItemsControl.ItemContainerStyleProperty, itemStyle);
                            registration.DarkItemStyles.Add(combo);
                        }
                    }
                }
                else
                {
                    Control control = current as TabItem;
                    ControlTemplate template = tabTemplate;
                    if (control == null) { control = current as CheckBox; template = checkTemplate; }
                    if (control == null) { control = current as RadioButton; template = radioTemplate; }
                    if (control != null && CanOverrideNativeTemplate(control))
                    {
                        control.SetValue(Control.TemplateProperty, template);
                        registration.DarkTemplates.Add(control);
                    }
                }

                if (current is Visual)
                {
                    int count = VisualTreeHelper.GetChildrenCount(current);
                    for (int i = 0; i < count; i++)
                        pending.Push(VisualTreeHelper.GetChild(current, i));
                }
                foreach (object child in LogicalTreeHelper.GetChildren(current))
                {
                    var dependencyChild = child as DependencyObject;
                    if (dependencyChild != null) pending.Push(dependencyChild);
                }
            }
        }

        private static bool CanOverrideNativeTemplate(Control control)
        {
            if (control.ReadLocalValue(Control.TemplateProperty) != DependencyProperty.UnsetValue)
                return false;
            return !StyleDefinesTemplate(control.Style);
        }

        private static void RestoreNativeTemplates(WindowTheme registration)
        {
            foreach (Control control in registration.DarkTemplates)
                control.ClearValue(Control.TemplateProperty);
            registration.DarkTemplates.Clear();
            foreach (ComboBox combo in registration.DarkItemStyles)
                combo.ClearValue(ItemsControl.ItemContainerStyleProperty);
            registration.DarkItemStyles.Clear();
        }

        private static void RefreshAll()
        {
            bool dark = EffectiveDark;
            foreach (WindowTheme registration in Windows.ToArray())
                if (registration.Window != null)
                    ApplyTo(registration, dark);
        }

        private static void WindowActivated(object sender, EventArgs e)
        {
            if (preference == AppearanceMode.AutoCAD) RefreshAll();
        }

        private static void OnTimerTick(object sender, EventArgs e)
        {
            if (Windows.Count == 0) { Timer.Stop(); return; }
            if (preference != AppearanceMode.AutoCAD) return;
            bool dark = ReadAutoCadDark();
            if (dark == lastHostDark) return;
            lastHostDark = dark;
            RefreshAll();
            AppearanceChanged?.Invoke(null, EventArgs.Empty);
        }

        private static void WindowClosed(object sender, EventArgs e)
        {
            var window = sender as Window;
            if (window == null) return;
            window.Activated -= WindowActivated;
            window.Loaded -= WindowLoaded;
            window.RemoveHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(WindowSelectionChanged));
            WindowTheme registration = Find(window);
            if (registration != null)
            {
                registration.DarkTemplates.Clear();
                registration.DarkItemStyles.Clear();
            }
            window.Closed -= WindowClosed;
            Windows.RemoveAll(w => ReferenceEquals(w.Window, window));
            if (Windows.Count == 0) Timer.Stop();
        }
    }
}
