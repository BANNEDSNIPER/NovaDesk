using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;

public sealed class ClipboardEntry
{
    public string Text { get; set; }
    public string Preview { get; set; }
}

internal sealed class AppEntry
{
    public string Name { get; set; }
    public string Path { get; set; }
}

internal sealed class AppSettings
{
    public string Theme = "Aurora";
    public string Accent = "#9CB9DC";
    public bool Topmost = true;
    public bool WidgetEnabled;
    public bool WidgetShowClock = true;
    public bool WidgetShowDate = true;
    public bool WidgetShowLinks = true;
    public string MainHotkey = "Ctrl+Alt+Space";
    public string LaunchHotkey = "Ctrl+Alt+L";
    public string ClipboardHotkey = "Ctrl+Alt+C";
    public string JarvisPath = "";
    public readonly Dictionary<string, Point> LayoutOffsets = new Dictionary<string, Point>();
}

internal static class NovaDeskApp
{
    private const string AppVersion = "1.0.0";
    private static readonly string UpdateRepository = "BANNEDSNIPER/NovaDesk";
    private const string SingleInstanceMutexName = @"Local\NovaDesk.SingleInstance.v1";
    private const int WmHotkey = 0x0312;
    private const int MainHotkeyId = 1;
    private const int LaunchHotkeyId = 2;
    private const int ClipboardHotkeyId = 3;
    private const uint ModNoRepeat = 0x4000;
    private const uint FileOperationDelete = 3;
    private const uint FileOperationAllowUndo = 0x0040;
    private const uint FileOperationNoConfirmation = 0x0010;
    private const uint FileOperationSilent = 0x0004;
    private const uint FileOperationNoErrorUi = 0x0400;
    private const int FileOperationBatchSize = 48;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileOperation
    {
        public IntPtr Window;
        public uint Operation;
        public IntPtr From;
        public IntPtr To;
        public uint Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public IntPtr ProgressTitle;
    }

    private sealed class TempCleanupResult
    {
        public int Found;
        public int Moved;
        public int Skipped;
        public bool HadIssues;
        public string Message;
    }

    private sealed class ReleaseInfo
    {
        public Version Version;
        public string Tag;
        public string InstallerUrl;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHFileOperation(ref ShellFileOperation operation);

    private static Window mainWindow;
    private static Window widget;
    private static HwndSourceHook windowHook;
    private static IntPtr mainHandle = IntPtr.Zero;
    private static Canvas starCanvas;
    private static Canvas clockStars;
    private static TextBlock clockText;
    private static TextBlock dateText;
    private static TextBlock widgetClock;
    private static TextBlock widgetDate;
    private static string currentPage = "Home";
    private static string appDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDesk");
    private static string settingsPath = Path.Combine(appDataFolder, "settings.ini");
    private static string jarvisPathSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovaDesk", "jarvis-path.txt");
    private static AppSettings settings = new AppSettings();
    private static readonly List<ClipboardEntry> clipboardItems = new List<ClipboardEntry>();
    private static readonly List<AppEntry> startApps = new List<AppEntry>();
    private static readonly Dictionary<string, FrameworkElement> layoutTargets = new Dictionary<string, FrameworkElement>();
    private static readonly Dictionary<FrameworkElement, string> layoutTargetKeys = new Dictionary<FrameworkElement, string>();
    private static readonly Dictionary<FrameworkElement, TranslateTransform> layoutTransforms = new Dictionary<FrameworkElement, TranslateTransform>();
    private static readonly Dictionary<FrameworkElement, object> layoutCursors = new Dictionary<FrameworkElement, object>();
    private static readonly HashSet<Window> layoutEventWindows = new HashSet<Window>();
    private static readonly Random random = new Random();
    private static DispatcherTimer clockTimer;
    private static DispatcherTimer clipboardTimer;
    private static DispatcherTimer cometTimer;
    private static bool cleanerActive;
    private static bool updatingAutoStartToggle;
    private static bool layoutEditEnabled;
    private static FrameworkElement layoutDragTarget;
    private static Window layoutDragWindow;
    private static Point layoutDragStart;
    private static double layoutDragOffsetX;
    private static double layoutDragOffsetY;
    private static bool layoutDragStarted;
    private static Mutex singleInstanceMutex;

    [STAThread]
    private static void Main()
    {
        bool ownsSingleInstance = false;
        try
        {
            singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out ownsSingleInstance);
            if (!ownsSingleInstance)
            {
                ActivateExistingInstance();
                return;
            }

            LoadSettings();
            LoadJarvisPath();
            mainWindow = LoadWindow("NovaDesk.xaml");
            RegisterLayoutElements(mainWindow, "App", "root");
            starCanvas = Find<Canvas>("StarCanvas");
            clockStars = Find<Canvas>("ClockStars");
            clockText = Find<TextBlock>("ClockText");
            dateText = Find<TextBlock>("DateText");

            BindMainWindow();
            BuildLauncherCatalog();
            ConfigureTimers();

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.MainWindow = mainWindow;
            app.Run(mainWindow);
        }
        catch (Exception error)
        {
            MessageBox.Show("Nova Desk could not start." + Environment.NewLine + Environment.NewLine + error.Message,
                "Nova Desk", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (singleInstanceMutex != null)
            {
                if (ownsSingleInstance)
                {
                    try { singleInstanceMutex.ReleaseMutex(); }
                    catch { }
                }
                singleInstanceMutex.Dispose();
                singleInstanceMutex = null;
            }
        }
    }

    private static void ActivateExistingInstance()
    {
        IntPtr existingWindow = IntPtr.Zero;
        for (int attempt = 0; attempt < 30 && existingWindow == IntPtr.Zero; attempt++)
        {
            existingWindow = FindWindow(null, "Nova Desk");
            if (existingWindow == IntPtr.Zero) Thread.Sleep(100);
        }

        if (existingWindow != IntPtr.Zero)
        {
            ShowWindow(existingWindow, 9);
            BringWindowToTop(existingWindow);
            SetForegroundWindow(existingWindow);
        }
    }

    private static Window LoadWindow(string resourceName)
    {
        using (Stream stream = typeof(NovaDeskApp).Assembly.GetManifestResourceStream(resourceName))
        {
            if (stream == null) throw new FileNotFoundException("An app interface resource is missing: " + resourceName);
            using (StreamReader reader = new StreamReader(stream, true))
                return (Window)System.Windows.Markup.XamlReader.Parse(reader.ReadToEnd());
        }
    }

    private static T Find<T>(string name) where T : class
    {
        T control = mainWindow.FindName(name) as T;
        if (control == null) throw new InvalidOperationException("The app interface is missing " + name + ".");
        return control;
    }

    private static T FindWidget<T>(string name) where T : class
    {
        T control = widget.FindName(name) as T;
        if (control == null) throw new InvalidOperationException("The desktop widget is missing " + name + ".");
        return control;
    }

    private static void LoadSettings()
    {
        if (!File.Exists(settingsPath)) return;
        try
        {
            foreach (string line in File.ReadAllLines(settingsPath))
            {
                int split = line.IndexOf('=');
                if (split <= 0) continue;
                string key = line.Substring(0, split).Trim();
                string value = line.Substring(split + 1).Trim();
                bool parsed;
                if (key.StartsWith("Layout.", StringComparison.Ordinal))
                {
                    string[] coordinates = value.Split(',');
                    double x;
                    double y;
                    if (coordinates.Length == 2 &&
                        double.TryParse(coordinates[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                        double.TryParse(coordinates[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                        settings.LayoutOffsets[key.Substring(7)] = new Point(x, y);
                    continue;
                }
                switch (key)
                {
                    case "Theme": settings.Theme = value; break;
                    case "Accent": settings.Accent = value; break;
                    case "Topmost": if (bool.TryParse(value, out parsed)) settings.Topmost = parsed; break;
                    case "WidgetEnabled": if (bool.TryParse(value, out parsed)) settings.WidgetEnabled = parsed; break;
                    case "WidgetShowClock": if (bool.TryParse(value, out parsed)) settings.WidgetShowClock = parsed; break;
                    case "WidgetShowDate": if (bool.TryParse(value, out parsed)) settings.WidgetShowDate = parsed; break;
                    case "WidgetShowLinks": if (bool.TryParse(value, out parsed)) settings.WidgetShowLinks = parsed; break;
                    case "MainHotkey": settings.MainHotkey = value; break;
                    case "LaunchHotkey": settings.LaunchHotkey = value; break;
                    case "ClipboardHotkey": settings.ClipboardHotkey = value; break;
                }
            }
        }
        catch { settings = new AppSettings(); }
    }

    private static void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(appDataFolder);
            List<string> lines = new List<string> {
                "Theme=" + settings.Theme,
                "Accent=" + settings.Accent,
                "Topmost=" + settings.Topmost,
                "WidgetEnabled=" + settings.WidgetEnabled,
                "WidgetShowClock=" + settings.WidgetShowClock,
                "WidgetShowDate=" + settings.WidgetShowDate,
                "WidgetShowLinks=" + settings.WidgetShowLinks,
                "MainHotkey=" + settings.MainHotkey,
                "LaunchHotkey=" + settings.LaunchHotkey,
                "ClipboardHotkey=" + settings.ClipboardHotkey
            };
            foreach (KeyValuePair<string, Point> offset in settings.LayoutOffsets)
                lines.Add("Layout." + offset.Key + "=" + offset.Value.X.ToString("R", CultureInfo.InvariantCulture) + "," +
                    offset.Value.Y.ToString("R", CultureInfo.InvariantCulture));
            File.WriteAllLines(settingsPath, lines.ToArray(), Encoding.UTF8);
        }
        catch { }
    }

    private static void LoadJarvisPath()
    {
        try
        {
            if (File.Exists(jarvisPathSettingsPath))
                settings.JarvisPath = File.ReadAllText(jarvisPathSettingsPath, Encoding.UTF8).Trim();
        }
        catch { settings.JarvisPath = ""; }
    }

    private static void SaveJarvisPath()
    {
        try
        {
            string directory = Path.GetDirectoryName(jarvisPathSettingsPath);
            Directory.CreateDirectory(directory);
            File.WriteAllText(jarvisPathSettingsPath, settings.JarvisPath ?? "", Encoding.UTF8);
        }
        catch { }
    }

    private static void BindMainWindow()
    {
        Find<Button>("HomeNav").Click += delegate { SetPage("Home"); };
        Find<Button>("LaunchNav").Click += delegate { SetPage("Launch"); };
        Find<Button>("ClipboardNav").Click += delegate { SetPage("Clipboard"); };
        Find<Button>("ConvertNav").Click += delegate { SetPage("Convert"); };
        Find<Button>("SettingsNav").Click += delegate { SetPage("Settings"); };
        Find<Button>("CommandsNav").Click += delegate { SetPage("Commands"); };
        Find<Button>("CloseButton").Click += delegate { mainWindow.Close(); };
        Find<Button>("MinimizeButton").Click += delegate { mainWindow.WindowState = WindowState.Minimized; };
        Find<Grid>("DragRegion").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            if (!layoutEditEnabled && !IsInsideButton(args.OriginalSource as DependencyObject)) mainWindow.DragMove();
        };

        Find<Button>("NotepadButton").Click += delegate { StartQuickApp("Notepad"); };
        Find<Button>("CalculatorButton").Click += delegate { StartQuickApp("Calculator"); };
        Find<Button>("ExplorerButton").Click += delegate { StartQuickApp("File Explorer"); };
        Find<Button>("WidgetButton").Click += delegate { ToggleWidget(); };
        Find<Button>("DiscordButton").Click += delegate { OpenDiscord(); };
        Find<Button>("JarvisButton").Click += delegate { RunJarvisShortcut(); };
        Find<Button>("JarvisPathButton").Click += delegate { ChooseJarvisPath(false); };
        Find<Button>("SpicetifyButton").Click += delegate { RunSpicetifyInstaller(); };
        Find<Button>("CleanFilesButton").Click += delegate { RunJunkFilesCleaner(); };
        Find<TextBlock>("UpdateVersionText").Text = "Nova Desk " + AppVersion;
        Find<Button>("UpdateButton").Click += delegate { CheckForUpdates(); };
        Find<Button>("TopmostButton").Click += delegate
        {
            settings.Topmost = !settings.Topmost;
            ApplyTheme();
            if (widget != null) widget.Topmost = settings.Topmost;
            SaveSettings();
        };

        BindLayoutCustomization();

        BindWidgetToggle("WidgetClockToggle", "WidgetShowClock");
        BindWidgetToggle("WidgetDateToggle", "WidgetShowDate");
        BindWidgetToggle("WidgetLinksToggle", "WidgetShowLinks");
        BindAutoStartToggle();
        UpdateJarvisPathStatus();
        BindHotkeyCapture("MainHotkeyBox", "MainHotkey");
        BindHotkeyCapture("LaunchHotkeyBox", "LaunchHotkey");
        BindHotkeyCapture("ClipboardHotkeyBox", "ClipboardHotkey");

        Find<Button>("AuroraTheme").Click += delegate { SelectTheme("Aurora", "#9CB9DC"); };
        Find<Button>("MoonTheme").Click += delegate { SelectTheme("Moonlight", "#C1C8D2"); };
        Find<Button>("EmberTheme").Click += delegate { SelectTheme("Ember", "#E0AD7A"); };
        Find<Button>("CustomTheme").Click += delegate { ChooseCustomAccent(); };

        Find<TextBox>("LauncherSearch").TextChanged += delegate { RefreshLauncher(); };
        Find<Button>("CopyClipButton").Click += delegate { CopySelectedClipboard(); };
        Find<ListBox>("ClipboardList").MouseDoubleClick += delegate { CopySelectedClipboard(); };
        Find<Button>("ClearClipButton").Click += delegate
        {
            clipboardItems.Clear();
            RefreshClipboard();
            Find<TextBlock>("ClipboardStatus").Text = "Clipboard history cleared";
        };

        Find<Button>("BrowseButton").Click += delegate { BrowseImage(); };
        Find<Button>("ConvertButton").Click += delegate { ConvertImage(); };

        mainWindow.SourceInitialized += delegate
        {
            HwndSource source = HwndSource.FromVisual(mainWindow) as HwndSource;
            if (source == null) return;
            mainHandle = source.Handle;
            windowHook = new HwndSourceHook(WindowMessageHook);
            source.AddHook(windowHook);
            RegisterHotkeys();
        };
        mainWindow.Loaded += delegate
        {
            AddStars(starCanvas, 44, starCanvas.ActualWidth, starCanvas.ActualHeight);
            AddStars(clockStars, 10, clockStars.ActualWidth, clockStars.ActualHeight);
            ApplyTheme();
            UpdateClock();
            SetPage("Home");
            Find<TextBox>("MainHotkeyBox").Text = settings.MainHotkey;
            Find<TextBox>("LaunchHotkeyBox").Text = settings.LaunchHotkey;
            Find<TextBox>("ClipboardHotkeyBox").Text = settings.ClipboardHotkey;
            cometTimer.Start();
            if (settings.WidgetEnabled) ToggleWidget();
        };
        mainWindow.Closing += delegate
        {
            clockTimer.Stop(); clipboardTimer.Stop(); cometTimer.Stop();
            if (widget != null) widget.Close();
            if (mainHandle != IntPtr.Zero)
            {
                UnregisterHotKey(mainHandle, MainHotkeyId);
                UnregisterHotKey(mainHandle, LaunchHotkeyId);
                UnregisterHotKey(mainHandle, ClipboardHotkeyId);
            }
        };
    }

    private static void BindLayoutCustomization()
    {
        CheckBox editToggle = Find<CheckBox>("LayoutEditToggle");
        editToggle.IsChecked = false;
        editToggle.Checked += delegate { SetLayoutEditMode(true); };
        editToggle.Unchecked += delegate { SetLayoutEditMode(false); };
        Find<Button>("ResetLayoutButton").Click += delegate { ResetLayoutPositions(); };
        AttachLayoutEvents(mainWindow);
        UpdateLayoutStatus();
    }

    private static void RegisterLayoutElements(DependencyObject root, string prefix, string path)
    {
        CollectLayoutElements(root, prefix, path);
    }

    private static void CollectLayoutElements(DependencyObject parent, string prefix, string path)
    {
        System.Collections.IEnumerable children;
        try { children = LogicalTreeHelper.GetChildren(parent); }
        catch { return; }

        int index = 0;
        foreach (object child in children)
        {
            string childPath = path + "/" + index.ToString(CultureInfo.InvariantCulture);
            DependencyObject dependency = child as DependencyObject;
            FrameworkElement element = dependency as FrameworkElement;
            if (element != null)
            {
                string key = prefix + ":" + (String.IsNullOrEmpty(element.Name)
                    ? "path:" + childPath
                    : "name:" + element.Name);
                if (!layoutTargets.ContainsKey(key))
                {
                    layoutTargets[key] = element;
                    layoutTargetKeys[element] = key;
                    layoutTransforms[element] = CreateLayoutTransform(element);
                    Point offset;
                    if (settings.LayoutOffsets.TryGetValue(key, out offset))
                    {
                        layoutTransforms[element].X = offset.X;
                        layoutTransforms[element].Y = offset.Y;
                    }
                    if (layoutEditEnabled) SetLayoutCursor(element, true);
                }
            }
            if (dependency != null) CollectLayoutElements(dependency, prefix, childPath);
            index++;
        }
    }

    private static TranslateTransform CreateLayoutTransform(FrameworkElement element)
    {
        TransformGroup group = new TransformGroup();
        Transform existing = element.RenderTransform;
        if (existing != null && !existing.Value.IsIdentity) group.Children.Add(existing.Clone());
        TranslateTransform offset = new TranslateTransform();
        group.Children.Add(offset);
        element.RenderTransform = group;
        return offset;
    }

    private static void AttachLayoutEvents(Window window)
    {
        if (window == null || layoutEventWindows.Contains(window)) return;
        window.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(LayoutMouseDown), true);
        window.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler(LayoutMouseMove), true);
        window.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(LayoutMouseUp), true);
        window.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(LayoutPreviewKeyDown), true);
        layoutEventWindows.Add(window);
    }

    private static void LayoutMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (!layoutEditEnabled || args.ChangedButton != MouseButton.Left) return;
        Window window = sender as Window;
        FrameworkElement target = FindLayoutTarget(args.OriginalSource as DependencyObject);
        if (window == null || target == null) return;

        layoutDragTarget = target;
        layoutDragWindow = window;
        layoutDragStart = args.GetPosition(window);
        TranslateTransform transform = layoutTransforms[target];
        layoutDragOffsetX = transform.X;
        layoutDragOffsetY = transform.Y;
        layoutDragStarted = false;
    }

    private static FrameworkElement FindLayoutTarget(DependencyObject source)
    {
        DependencyObject current = source;
        while (current != null)
        {
            FrameworkElement element = current as FrameworkElement;
            if (element != null && layoutTargetKeys.ContainsKey(element) && !IsLayoutToolElement(element))
                return element;

            DependencyObject parent = null;
            try { parent = VisualTreeHelper.GetParent(current); }
            catch { }
            if (parent == null)
            {
                try { parent = LogicalTreeHelper.GetParent(current); }
                catch { }
            }
            current = parent;
        }
        return null;
    }

    private static bool IsLayoutToolElement(FrameworkElement element)
    {
        return element.Name == "LayoutEditToggle" || element.Name == "ResetLayoutButton";
    }

    private static void LayoutMouseMove(object sender, MouseEventArgs args)
    {
        if (!layoutEditEnabled || layoutDragTarget == null || args.LeftButton != MouseButtonState.Pressed) return;
        Point point = args.GetPosition(layoutDragWindow);
        double dx = point.X - layoutDragStart.X;
        double dy = point.Y - layoutDragStart.Y;
        if (!layoutDragStarted)
        {
            if (Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
            layoutDragStarted = true;
            if (!Mouse.Capture(layoutDragTarget, CaptureMode.SubTree))
                Mouse.Capture(layoutDragWindow, CaptureMode.SubTree);
        }

        TranslateTransform transform = layoutTransforms[layoutDragTarget];
        transform.X = layoutDragOffsetX + dx;
        transform.Y = layoutDragOffsetY + dy;
        args.Handled = true;
    }

    private static void LayoutMouseUp(object sender, MouseButtonEventArgs args)
    {
        if (layoutDragTarget == null || args.ChangedButton != MouseButton.Left) return;
        if (layoutDragStarted)
        {
            args.Handled = true;
            string key = layoutTargetKeys[layoutDragTarget];
            TranslateTransform transform = layoutTransforms[layoutDragTarget];
            settings.LayoutOffsets[key] = new Point(transform.X, transform.Y);
            SaveSettings();
            Mouse.Capture(null);
        }
        layoutDragTarget = null;
        layoutDragWindow = null;
        layoutDragStarted = false;
    }

    private static void LayoutPreviewKeyDown(object sender, KeyEventArgs args)
    {
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (layoutEditEnabled && key == Key.D0 &&
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            ResetLayoutPositions();
            args.Handled = true;
        }
    }

    private static void SetLayoutEditMode(bool enabled)
    {
        if (layoutEditEnabled == enabled)
        {
            UpdateLayoutStatus();
            return;
        }
        layoutEditEnabled = enabled;
        foreach (FrameworkElement element in layoutTargetKeys.Keys)
            SetLayoutCursor(element, enabled && !IsLayoutToolElement(element));
        UpdateLayoutStatus();
    }

    private static void SetLayoutCursor(FrameworkElement element, bool enabled)
    {
        if (enabled)
        {
            if (!layoutCursors.ContainsKey(element))
                layoutCursors[element] = element.ReadLocalValue(FrameworkElement.CursorProperty);
            element.Cursor = Cursors.SizeAll;
            return;
        }

        object original;
        if (!layoutCursors.TryGetValue(element, out original)) return;
        if (Object.ReferenceEquals(original, DependencyProperty.UnsetValue))
            element.ClearValue(FrameworkElement.CursorProperty);
        else
            element.SetValue(FrameworkElement.CursorProperty, original);
        layoutCursors.Remove(element);
    }

    private static void UpdateLayoutStatus()
    {
        TextBlock status = Find<TextBlock>("LayoutStatus");
        status.Text = layoutEditEnabled
            ? "Drag any item to move it. Press Ctrl+Alt+0 or Restore original layout to reset."
            : "Nova Desk keeps its original layout until you move something.";
    }

    private static void ResetLayoutPositions()
    {
        settings.LayoutOffsets.Clear();
        foreach (TranslateTransform transform in layoutTransforms.Values)
        {
            transform.X = 0;
            transform.Y = 0;
        }
        SaveSettings();
        UpdateLayoutStatus();
    }

    private static void SetPage(string page)
    {
        currentPage = page;
        Find<StackPanel>("HomePage").Visibility = page == "Home" ? Visibility.Visible : Visibility.Collapsed;
        Find<StackPanel>("LaunchPage").Visibility = page == "Launch" ? Visibility.Visible : Visibility.Collapsed;
        Find<StackPanel>("ClipboardPage").Visibility = page == "Clipboard" ? Visibility.Visible : Visibility.Collapsed;
        Find<StackPanel>("ConvertPage").Visibility = page == "Convert" ? Visibility.Visible : Visibility.Collapsed;
        Find<StackPanel>("SettingsPage").Visibility = page == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        Find<StackPanel>("CommandsPage").Visibility = page == "Commands" ? Visibility.Visible : Visibility.Collapsed;

        string[] names = new string[] { "HomeNav", "LaunchNav", "ClipboardNav", "ConvertNav", "SettingsNav", "CommandsNav" };
        string[] pages = new string[] { "Home", "Launch", "Clipboard", "Convert", "Settings", "Commands" };
        for (int i = 0; i < names.Length; i++)
        {
            Button button = Find<Button>(names[i]);
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            button.Foreground = GetBrush("SecondaryTextBrush");
            if (pages[i] == page)
            {
                button.Background = GetBrush("RaisedBrush");
                button.BorderBrush = GetBrush("HairlineBrush");
                button.Foreground = GetBrush("PrimaryTextBrush");
            }
        }
    }

    private static SolidColorBrush GetBrush(string resourceName)
    {
        return mainWindow.Resources[resourceName] as SolidColorBrush;
    }

    private static SolidColorBrush MakeBrush(string hex)
    {
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private static void ApplyTheme()
    {
        string accent = settings.Accent;
        if (settings.Theme == "Aurora") accent = "#FF9CB9DC";
        else if (settings.Theme == "Moonlight") accent = "#FFC1C8D2";
        else if (settings.Theme == "Ember") accent = "#FFE0AD7A";

        Dictionary<string, string> colors = new Dictionary<string, string>();
        colors["ShellBrush"] = "#C8111316";
        colors["SidebarBrush"] = "#B8111316";
        colors["PanelBrush"] = "#D6191B1F";
        colors["RaisedBrush"] = "#E522252A";
        colors["AccentBrush"] = accent;
        colors["PrimaryTextBrush"] = "#FFE8E9EC";
        colors["SecondaryTextBrush"] = "#FFB9BDC4";
        colors["MutedBrush"] = "#FF8C929B";
        colors["HairlineBrush"] = "#17FFFFFF";

        foreach (KeyValuePair<string, string> entry in colors)
        {
            SolidColorBrush brush = MakeBrush(entry.Value);
            mainWindow.Resources[entry.Key] = brush;
            if (widget != null) widget.Resources[entry.Key] = brush;
        }

        SolidColorBrush accentBrush = GetBrush("AccentBrush");
        string[] primaryButtons = { "DiscordButton", "CopyClipButton", "ConvertButton", "SpicetifyButton", "CleanFilesButton" };
        foreach (string name in primaryButtons)
        {
            Button button = Find<Button>(name);
            button.Background = accentBrush;
            button.BorderBrush = accentBrush;
        }
        Find<Rectangle>("AccentSwatch").Fill = accentBrush;
        SetThemeChoice("AuroraTheme", settings.Theme == "Aurora");
        SetThemeChoice("MoonTheme", settings.Theme == "Moonlight");
        SetThemeChoice("EmberTheme", settings.Theme == "Ember");
        SetThemeChoice("CustomTheme", settings.Theme == "Custom");

        Border shell = Find<Border>("Shell");
        shell.Background = GetBrush("ShellBrush");
        shell.BorderBrush = GetBrush("HairlineBrush");
        mainWindow.Topmost = settings.Topmost;
        Find<Button>("TopmostButton").Content = "Always on top: " + (settings.Topmost ? "On" : "Off");
    }

    private static void SetThemeChoice(string name, bool selected)
    {
        Button button = Find<Button>(name);
        button.BorderBrush = selected ? GetBrush("AccentBrush") : GetBrush("HairlineBrush");
        button.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
    }

    private static void SelectTheme(string theme, string accent)
    {
        settings.Theme = theme;
        settings.Accent = accent;
        ApplyTheme();
        SaveSettings();
    }

    private static void ChooseCustomAccent()
    {
        using (Forms.ColorDialog dialog = new Forms.ColorDialog())
        {
            dialog.FullOpen = true;
            try
            {
                Color current = (Color)ColorConverter.ConvertFromString(settings.Accent);
                dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
            }
            catch { }
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                settings.Theme = "Custom";
                settings.Accent = String.Format(CultureInfo.InvariantCulture, "#FF{0:X2}{1:X2}{2:X2}",
                    dialog.Color.R, dialog.Color.G, dialog.Color.B);
                ApplyTheme();
                SaveSettings();
            }
        }
    }

    private static void CheckForUpdates()
    {
        Button button = Find<Button>("UpdateButton");
        TextBlock status = Find<TextBlock>("UpdateStatus");
        button.IsEnabled = false;
        status.Text = "Checking GitHub releases…";

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                ReleaseInfo release = GetLatestRelease();
                mainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    button.IsEnabled = true;
                    Version current = new Version(AppVersion);
                    if (release.Version.CompareTo(current) <= 0)
                    {
                        status.Text = "You already have the latest version.";
                        return;
                    }

                    MessageBoxResult choice = MessageBox.Show(mainWindow,
                        "Nova Desk " + release.Tag + " is available. Install it now? Nova Desk will close and reopen after updating.",
                        "Nova Desk update", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (choice == MessageBoxResult.Yes)
                    {
                        status.Text = "Downloading Nova Desk " + release.Tag + "…";
                        StartUpdateDownload(release);
                    }
                    else status.Text = "Nova Desk " + release.Tag + " is available when you’re ready.";
                }));
            }
            catch (Exception error)
            {
                mainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    button.IsEnabled = true;
                    status.Text = "Update check failed: " + error.Message;
                }));
            }
        });
    }

    private static ReleaseInfo GetLatestRelease()
    {
        if (String.IsNullOrWhiteSpace(UpdateRepository))
            throw new InvalidOperationException("The GitHub repository has not been connected yet.");

        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(
            "https://api.github.com/repos/" + UpdateRepository + "/releases/latest");
        request.UserAgent = "NovaDesk/" + AppVersion;
        request.Accept = "application/vnd.github+json";
        request.Timeout = 20000;
        string json;
        try
        {
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                json = reader.ReadToEnd();
        }
        catch (WebException error)
        {
            HttpWebResponse response = error.Response as HttpWebResponse;
            if (response != null && response.StatusCode == HttpStatusCode.NotFound)
            {
                response.Dispose();
                throw new InvalidOperationException("No GitHub release is published yet. Add a release with NovaDesk-Setup.exe to enable updates.");
            }
            throw;
        }

        Dictionary<string, object> release = new JavaScriptSerializer()
            .Deserialize<Dictionary<string, object>>(json);
        object tagValue;
        object assetsValue;
        if (!release.TryGetValue("tag_name", out tagValue) ||
            !release.TryGetValue("assets", out assetsValue))
            throw new InvalidDataException("GitHub returned an incomplete release entry.");

        string tag = Convert.ToString(tagValue, CultureInfo.InvariantCulture);
        Version version;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out version))
            throw new InvalidDataException("The release tag must contain a version such as v1.0.1.");

        string installerUrl = null;
        object[] assets = assetsValue as object[];
        if (assets != null)
        {
            foreach (object assetValue in assets)
            {
                Dictionary<string, object> asset = assetValue as Dictionary<string, object>;
                object nameValue;
                object urlValue;
                if (asset != null && asset.TryGetValue("name", out nameValue) &&
                    asset.TryGetValue("browser_download_url", out urlValue) &&
                    String.Equals(Convert.ToString(nameValue, CultureInfo.InvariantCulture),
                        "NovaDesk-Setup.exe", StringComparison.OrdinalIgnoreCase))
                {
                    installerUrl = Convert.ToString(urlValue, CultureInfo.InvariantCulture);
                    break;
                }
            }
        }
        if (String.IsNullOrWhiteSpace(installerUrl))
            throw new InvalidDataException("The latest GitHub release does not include NovaDesk-Setup.exe.");

        return new ReleaseInfo { Version = version, Tag = tag, InstallerUrl = installerUrl };
    }

    private static void StartUpdateDownload(ReleaseInfo release)
    {
        Find<Button>("UpdateButton").IsEnabled = false;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string downloadPath = Path.Combine(appDataFolder, "Updates", "NovaDesk-Setup.exe");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(downloadPath));
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (WebClient client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "NovaDesk/" + AppVersion;
                    client.DownloadFile(release.InstallerUrl, downloadPath);
                }
                if (!File.Exists(downloadPath) || new FileInfo(downloadPath).Length < 32768)
                    throw new InvalidDataException("The downloaded installer looks incomplete.");

                int processId = Process.GetCurrentProcess().Id;
                mainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = downloadPath,
                            Arguments = "/update " + processId.ToString(CultureInfo.InvariantCulture),
                            UseShellExecute = true
                        });
                        mainWindow.Close();
                    }
                    catch (Exception error)
                    {
                        Find<Button>("UpdateButton").IsEnabled = true;
                        Find<TextBlock>("UpdateStatus").Text = "Could not start the update: " + error.Message;
                    }
                }));
            }
            catch (Exception error)
            {
                mainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    Find<Button>("UpdateButton").IsEnabled = true;
                    Find<TextBlock>("UpdateStatus").Text = "Download failed: " + error.Message;
                }));
            }
        });
    }

    private static void BindWidgetToggle(string controlName, string settingName)
    {
        CheckBox checkBox = Find<CheckBox>(controlName);
        checkBox.Tag = settingName;
        checkBox.IsChecked = GetWidgetSetting(settingName);
        checkBox.Checked += delegate { SetWidgetSetting(settingName, true); };
        checkBox.Unchecked += delegate { SetWidgetSetting(settingName, false); };
    }

    private static bool GetWidgetSetting(string name)
    {
        if (name == "WidgetShowClock") return settings.WidgetShowClock;
        if (name == "WidgetShowDate") return settings.WidgetShowDate;
        return settings.WidgetShowLinks;
    }

    private static void BindAutoStartToggle()
    {
        CheckBox toggle = Find<CheckBox>("AutoStartToggle");
        toggle.IsChecked = IsAutoStartEnabled();
        Find<TextBlock>("AutoStartStatus").Text = toggle.IsChecked == true
            ? "Nova Desk will open when you sign in to Windows"
            : "Opens automatically after you sign in to Windows";
        toggle.Checked += delegate { SetAutoStartEnabled(true); };
        toggle.Unchecked += delegate { SetAutoStartEnabled(false); };
    }

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                return key != null && key.GetValue("Nova Desk") != null;
        }
        catch { return false; }
    }

    private static void SetAutoStartEnabled(bool enabled)
    {
        if (updatingAutoStartToggle) return;
        CheckBox toggle = Find<CheckBox>("AutoStartToggle");
        TextBlock status = Find<TextBlock>("AutoStartStatus");
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (key == null) throw new InvalidOperationException("Windows could not open the startup settings.");
                if (enabled)
                {
                    string appPath = typeof(NovaDeskApp).Assembly.Location;
                    key.SetValue("Nova Desk", "\"" + appPath + "\"", RegistryValueKind.String);
                }
                else key.DeleteValue("Nova Desk", false);
            }
            status.Text = enabled
                ? "Nova Desk will open when you sign in to Windows"
                : "Opens automatically after you sign in to Windows";
        }
        catch
        {
            updatingAutoStartToggle = true;
            toggle.IsChecked = !enabled;
            updatingAutoStartToggle = false;
            status.Text = "Windows could not save this startup setting";
        }
    }

    private static void SetWidgetSetting(string name, bool value)
    {
        if (name == "WidgetShowClock") settings.WidgetShowClock = value;
        else if (name == "WidgetShowDate") settings.WidgetShowDate = value;
        else settings.WidgetShowLinks = value;
        ApplyWidgetOptions();
        SaveSettings();
    }

    private static void BindHotkeyCapture(string controlName, string settingName)
    {
        TextBox box = Find<TextBox>(controlName);
        box.Tag = settingName;
        box.PreviewKeyDown += HotkeyPreviewKeyDown;
    }

    private static void HotkeyPreviewKeyDown(object sender, KeyEventArgs args)
    {
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 16 || virtualKey == 17 || virtualKey == 18 || virtualKey == 91 || virtualKey == 92)
        {
            args.Handled = true;
            return;
        }
        ModifierKeys modifiers = Keyboard.Modifiers;
        List<string> parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        if (parts.Count == 0)
        {
            Find<TextBlock>("HotkeyStatus").Text = "Include Ctrl, Alt, Shift or Windows in a hotkey";
            args.Handled = true;
            return;
        }
        parts.Add(KeyInterop.KeyFromVirtualKey((int)virtualKey).ToString());
        string gesture = String.Join("+", parts.ToArray());
        TextBox box = (TextBox)sender;
        box.Text = gesture;
        string settingName = (string)box.Tag;
        if (settingName == "MainHotkey") settings.MainHotkey = gesture;
        else if (settingName == "LaunchHotkey") settings.LaunchHotkey = gesture;
        else settings.ClipboardHotkey = gesture;
        SaveSettings();
        RegisterHotkeys();
        Find<TextBlock>("HotkeyStatus").Text = "Hotkey saved. If it is already in use, choose another combination";
        args.Handled = true;
    }

    private static bool TryParseHotkey(string gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = ModNoRepeat;
        virtualKey = 0;
        if (String.IsNullOrWhiteSpace(gesture)) return false;
        string keyName = null;
        foreach (string part in gesture.Split('+'))
        {
            string value = part.Trim();
            if (value.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || value.Equals("Control", StringComparison.OrdinalIgnoreCase)) modifiers |= 0x0002;
            else if (value.Equals("Alt", StringComparison.OrdinalIgnoreCase)) modifiers |= 0x0001;
            else if (value.Equals("Shift", StringComparison.OrdinalIgnoreCase)) modifiers |= 0x0004;
            else if (value.Equals("Win", StringComparison.OrdinalIgnoreCase)) modifiers |= 0x0008;
            else keyName = value;
        }
        if (keyName == null || (modifiers & 0x000F) == 0) return false;
        try
        {
            Key key = (Key)Enum.Parse(typeof(Key), keyName, true);
            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            return virtualKey != 0;
        }
        catch { return false; }
    }

    private static void RegisterHotkeys()
    {
        if (mainHandle == IntPtr.Zero) return;
        UnregisterHotKey(mainHandle, MainHotkeyId);
        UnregisterHotKey(mainHandle, LaunchHotkeyId);
        UnregisterHotKey(mainHandle, ClipboardHotkeyId);
        bool mainOk = RegisterOneHotkey(MainHotkeyId, settings.MainHotkey);
        bool launchOk = RegisterOneHotkey(LaunchHotkeyId, settings.LaunchHotkey);
        bool clipboardOk = RegisterOneHotkey(ClipboardHotkeyId, settings.ClipboardHotkey);
        if (!mainOk || !launchOk || !clipboardOk)
            Find<TextBlock>("HotkeyStatus").Text = "A hotkey is already in use. Choose a different combination";
    }

    private static bool RegisterOneHotkey(int id, string gesture)
    {
        uint modifiers, virtualKey;
        return TryParseHotkey(gesture, out modifiers, out virtualKey) && RegisterHotKey(mainHandle, id, modifiers, virtualKey);
    }

    private static IntPtr WindowMessageHook(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey)
        {
            int id = wParam.ToInt32();
            if (id == MainHotkeyId)
            {
                if (mainWindow.IsVisible && mainWindow.WindowState != WindowState.Minimized) mainWindow.Hide();
                else ShowMain("Home");
            }
            else if (id == LaunchHotkeyId) ShowMain("Launch");
            else if (id == ClipboardHotkeyId) ShowMain("Clipboard");
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void ShowMain(string page)
    {
        if (!mainWindow.IsVisible) mainWindow.Show();
        if (mainWindow.WindowState == WindowState.Minimized) mainWindow.WindowState = WindowState.Normal;
        SetPage(page);
        mainWindow.Activate();
    }

    private static bool IsInsideButton(DependencyObject node)
    {
        while (node != null)
        {
            if (node is Button) return true;
            try { node = VisualTreeHelper.GetParent(node); }
            catch { return false; }
        }
        return false;
    }

    private static void BuildLauncherCatalog()
    {
        Dictionary<string, AppEntry> unique = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        AddApp(unique, "Notepad", "notepad.exe");
        AddApp(unique, "Calculator", "calc.exe");
        AddApp(unique, "File Explorer", "explorer.exe");
        AddShortcutFolder(unique, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
        AddShortcutFolder(unique, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
        startApps.Clear();
        startApps.AddRange(unique.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
        RefreshLauncher();
    }

    private static void AddShortcutFolder(Dictionary<string, AppEntry> unique, string startMenu)
    {
        if (String.IsNullOrEmpty(startMenu)) return;
        string programs = Path.Combine(startMenu, "Programs");
        if (!Directory.Exists(programs)) return;
        try
        {
            foreach (string shortcut in Directory.GetFiles(programs, "*.lnk", SearchOption.AllDirectories))
                AddApp(unique, Path.GetFileNameWithoutExtension(shortcut), shortcut);
        }
        catch { }
    }

    private static void AddApp(Dictionary<string, AppEntry> unique, string name, string path)
    {
        if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(path)) return;
        if (!unique.ContainsKey(name)) unique[name] = new AppEntry { Name = name, Path = path };
    }

    private static void RefreshLauncher()
    {
        WrapPanel results = Find<WrapPanel>("LauncherResults");
        foreach (FrameworkElement oldItem in results.Children.OfType<FrameworkElement>().ToList())
            UnregisterLayoutElement(oldItem);
        results.Children.Clear();
        string query = Find<TextBox>("LauncherSearch").Text.Trim();
        List<AppEntry> matches = startApps.Where(a => a.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0).Take(45).ToList();
        if (matches.Count == 0)
        {
            results.Children.Add(new TextBlock { Text = "No matching apps found", Foreground = GetBrush("SecondaryTextBrush"), Margin = new Thickness(4, 12, 0, 0) });
            return;
        }
        foreach (AppEntry app in matches)
        {
            Button button = new Button
            {
                Content = app.Name,
                Tag = app,
                Width = 236,
                Height = 44,
                Margin = new Thickness(0, 0, 8, 8),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            button.Click += delegate
            {
                try
                {
                    Process.Start(new ProcessStartInfo(app.Path) { UseShellExecute = true });
                    Find<TextBlock>("StatusText").Text = app.Name + " opened";
                }
                catch
                {
                    Find<TextBlock>("StatusText").Text = "Windows could not open that app";
                    ShowMain("Launch");
                }
            };
            results.Children.Add(button);
            string stableId = Convert.ToBase64String(Encoding.UTF8.GetBytes(app.Name))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            RegisterLayoutElements(button, "App", "launcher:" + stableId);
        }
    }

    private static void UnregisterLayoutElement(FrameworkElement element)
    {
        string key;
        if (!layoutTargetKeys.TryGetValue(element, out key)) return;
        SetLayoutCursor(element, false);
        layoutTargetKeys.Remove(element);
        layoutTargets.Remove(key);
        layoutTransforms.Remove(element);
    }

    private static void StartQuickApp(string name)
    {
        try
        {
            string path = name == "Notepad" ? "notepad.exe" : name == "Calculator" ? "calc.exe" : "explorer.exe";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Find<TextBlock>("StatusText").Text = name + " opened";
        }
        catch { Find<TextBlock>("StatusText").Text = "Couldn't open " + name; }
    }

    private static void RefreshClipboard()
    {
        ListBox list = Find<ListBox>("ClipboardList");
        list.Items.Clear();
        foreach (ClipboardEntry item in clipboardItems) list.Items.Add(item);
    }

    private static void CopySelectedClipboard()
    {
        ClipboardEntry selected = Find<ListBox>("ClipboardList").SelectedItem as ClipboardEntry;
        if (selected == null) return;
        try
        {
            Clipboard.SetText(selected.Text);
            Find<TextBlock>("ClipboardStatus").Text = "Copied to clipboard";
        }
        catch { Find<TextBlock>("ClipboardStatus").Text = "Clipboard is unavailable"; }
    }

    private static void ConfigureTimers()
    {
        clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clockTimer.Tick += delegate { UpdateClock(); };
        clockTimer.Start();

        clipboardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        clipboardTimer.Tick += delegate
        {
            try
            {
                if (!Clipboard.ContainsText()) return;
                string value = Clipboard.GetText();
                if (String.IsNullOrWhiteSpace(value)) return;
                if (clipboardItems.Count > 0 && clipboardItems[0].Text == value) return;
                string preview = String.Join(" ", value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                if (preview.Length > 140) preview = preview.Substring(0, 137) + "…";
                clipboardItems.Insert(0, new ClipboardEntry { Text = value, Preview = preview });
                while (clipboardItems.Count > 40) clipboardItems.RemoveAt(clipboardItems.Count - 1);
                RefreshClipboard();
            }
            catch { }
        };
        clipboardTimer.Start();

        cometTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        cometTimer.Tick += delegate
        {
            StartComet();
            cometTimer.Interval = TimeSpan.FromSeconds(random.Next(16, 25));
        };
    }

    private static void UpdateClock()
    {
        DateTime now = DateTime.Now;
        clockText.Text = now.ToString("h:mm:ss", CultureInfo.CurrentCulture);
        dateText.Text = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        if (widgetClock != null) widgetClock.Text = now.ToString("h:mm:ss", CultureInfo.CurrentCulture);
        if (widgetDate != null) widgetDate.Text = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
    }

    private static void AddStars(Canvas canvas, int count, double width, double height)
    {
        if (canvas == null || width <= 0 || height <= 0) return;
        for (int i = 0; i < count; i++)
        {
            double size = random.NextDouble() * 0.8 + 0.8;
            double dim = 0.07 + random.NextDouble() * 0.05;
            double bright = 0.19 + random.NextDouble() * 0.12;
            Ellipse star = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = MakeBrush("#FFE8E9EC"),
                Opacity = dim,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(star, random.NextDouble() * width);
            Canvas.SetTop(star, random.NextDouble() * height);
            canvas.Children.Add(star);

            DoubleAnimation twinkle = new DoubleAnimation(dim, bright,
                TimeSpan.FromSeconds(1.7 + random.NextDouble() * 2.8))
            {
                AutoReverse = true,
                BeginTime = TimeSpan.FromMilliseconds(random.Next(0, 1800)),
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            star.BeginAnimation(UIElement.OpacityProperty, twinkle);
        }
    }

    private static void StartComet()
    {
        if (!mainWindow.IsVisible || currentPage != "Home" || starCanvas.ActualWidth < 240) return;
        Canvas comet = new Canvas { Width = 42, Height = 14, Opacity = 0.22, IsHitTestVisible = false };
        Line trail = new Line
        {
            X1 = 0, Y1 = 12, X2 = 35, Y2 = 2,
            Stroke = GetBrush("AccentBrush"), StrokeThickness = 0.8
        };
        Ellipse head = new Ellipse { Width = 2, Height = 2, Fill = GetBrush("PrimaryTextBrush"), Opacity = 0.65 };
        Canvas.SetLeft(head, 35);
        Canvas.SetTop(head, 1);
        comet.Children.Add(trail);
        comet.Children.Add(head);
        TranslateTransform transform = new TranslateTransform();
        comet.RenderTransform = transform;
        int maxTop = Math.Max(28, (int)starCanvas.ActualHeight - 36);
        Canvas.SetTop(comet, random.Next(24, maxTop));
        Canvas.SetLeft(comet, -52);
        starCanvas.Children.Add(comet);

        DoubleAnimation animation = new DoubleAnimation(0, starCanvas.ActualWidth + 110, TimeSpan.FromSeconds(2.4));
        animation.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        transform.BeginAnimation(TranslateTransform.XProperty, animation);
        DoubleAnimation pulse = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(420))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(2.0),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        head.BeginAnimation(UIElement.OpacityProperty, pulse);
        DoubleAnimation fade = new DoubleAnimation(0.12, 0.34, TimeSpan.FromSeconds(1.1))
        {
            AutoReverse = true,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        comet.BeginAnimation(UIElement.OpacityProperty, fade);
        DispatcherTimer removeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        removeTimer.Tick += delegate
        {
            removeTimer.Stop();
            starCanvas.Children.Remove(comet);
        };
        removeTimer.Start();
    }

    private static void OpenDiscord()
    {
        try
        {
            AppEntry discord = startApps.FirstOrDefault(a => a.Name.IndexOf("Discord", StringComparison.CurrentCultureIgnoreCase) >= 0);
            if (discord != null)
                Process.Start(new ProcessStartInfo { FileName = discord.Path, UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo { FileName = "discord://", UseShellExecute = true });
            Find<TextBlock>("StatusText").Text = "Opening Discord";
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "discord://", UseShellExecute = true });
                Find<TextBlock>("StatusText").Text = "Opening Discord";
            }
            catch { Find<TextBlock>("StatusText").Text = "Discord could not be opened"; }
        }
    }

    private static void RunJarvisShortcut()
    {
        string path = ResolveJarvisPath();
        if (path == null)
        {
            Find<TextBlock>("StatusText").Text = "Locate Jarvis on this PC to continue";
            ChooseJarvisPath(true);
            return;
        }

        StartJarvisFile(path);
    }

    private static string ResolveJarvisPath()
    {
        if (!String.IsNullOrWhiteSpace(settings.JarvisPath) && File.Exists(settings.JarvisPath))
            return settings.JarvisPath;

        List<string> candidates = new List<string>();
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        string businessOneDrive = Environment.GetEnvironmentVariable("OneDriveCommercial");

        AddJarvisCandidate(candidates, Path.Combine(documents, "Jarvis", "Start-Jarvis.vbs"));
        AddJarvisCandidate(candidates, Path.Combine(profile, "Documents", "Jarvis", "Start-Jarvis.vbs"));
        AddJarvisCandidate(candidates, Path.Combine(desktop, "Start-Jarvis.vbs"));
        AddJarvisCandidate(candidates, Path.Combine(desktop, "Start-Jarvis.vbs - Shortcut.lnk"));
        AddOneDriveJarvisCandidate(candidates, oneDrive);
        AddOneDriveJarvisCandidate(candidates, businessOneDrive);
        AddJarvisCandidate(candidates, Path.Combine(profile, "OneDrive", "Documents", "Jarvis", "Start-Jarvis.vbs"));
        AddJarvisCandidate(candidates, Path.Combine(profile, "OneDrive", "Desktop", "Start-Jarvis.vbs - Shortcut.lnk"));

        for (int i = 0; i < candidates.Count; i++)
        {
            if (File.Exists(candidates[i])) return candidates[i];
        }
        return null;
    }

    private static void AddOneDriveJarvisCandidate(List<string> candidates, string oneDriveFolder)
    {
        if (String.IsNullOrWhiteSpace(oneDriveFolder)) return;
        AddJarvisCandidate(candidates, Path.Combine(oneDriveFolder, "Documents", "Jarvis", "Start-Jarvis.vbs"));
        AddJarvisCandidate(candidates, Path.Combine(oneDriveFolder, "Desktop", "Start-Jarvis.vbs - Shortcut.lnk"));
        AddJarvisCandidate(candidates, Path.Combine(oneDriveFolder, "Desktop", "Start-Jarvis.vbs"));
    }

    private static void AddJarvisCandidate(List<string> candidates, string path)
    {
        if (String.IsNullOrWhiteSpace(path)) return;
        if (!Path.IsPathRooted(path)) return;
        if (!candidates.Contains(path, StringComparer.OrdinalIgnoreCase)) candidates.Add(path);
    }

    private static void ChooseJarvisPath(bool runAfterSelection)
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        OpenFileDialog dialog = new OpenFileDialog();
        {
            dialog.Title = "Choose the Jarvis launcher for this PC";
            dialog.Filter = "Jarvis launch files|Start-Jarvis.vbs;*.lnk|VBScript files (*.vbs)|*.vbs|Shortcuts (*.lnk)|*.lnk|All files (*.*)|*.*";
            dialog.FileName = "Start-Jarvis.vbs";
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;
            if (Directory.Exists(documents)) dialog.InitialDirectory = documents;

            bool? selected = dialog.ShowDialog(mainWindow);
            if (selected != true)
            {
                if (runAfterSelection) Find<TextBlock>("StatusText").Text = "Jarvis file was not selected";
                return;
            }

            settings.JarvisPath = Path.GetFullPath(dialog.FileName);
            SaveJarvisPath();
            UpdateJarvisPathStatus();
            if (runAfterSelection) StartJarvisFile(settings.JarvisPath);
        }
    }

    private static void UpdateJarvisPathStatus()
    {
        TextBlock status = Find<TextBlock>("JarvisPathStatus");
        string path = ResolveJarvisPath();
        status.Text = path == null
            ? "Nova Desk checks Documents, Desktop and OneDrive automatically. Choose the file if it is somewhere else."
            : "Using " + path;
    }

    private static void StartJarvisFile(string path)
    {
        Button button = Find<Button>("JarvisButton");
        try
        {
            if (String.Equals(Path.GetExtension(path), ".vbs", StringComparison.OrdinalIgnoreCase))
            {
                string windowsSystem = Environment.GetFolderPath(Environment.SpecialFolder.System);
                string wscript = Path.Combine(windowsSystem, "wscript.exe");
                if (!File.Exists(wscript)) throw new FileNotFoundException("Windows Script Host could not be found.");
                Process.Start(new ProcessStartInfo
                {
                    FileName = wscript,
                    Arguments = "\"" + path + "\"",
                    WorkingDirectory = Path.GetDirectoryName(path),
                    UseShellExecute = false
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            Find<TextBlock>("StatusText").Text = "Starting Jarvis from " + Path.GetDirectoryName(path);
            ShowJarvisButtonStatus(button, "Starting Jarvis");
        }
        catch (Exception error)
        {
            Find<TextBlock>("StatusText").Text = "Jarvis could not start: " + error.Message;
            ShowJarvisButtonStatus(button, "Could not start Jarvis");
        }
    }

    private static void ShowJarvisButtonStatus(Button button, string message)
    {
        button.Content = message;
        button.IsEnabled = false;
        DispatcherTimer reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        reset.Tick += delegate
        {
            reset.Stop();
            button.Content = "Start Jarvis";
            button.IsEnabled = true;
        };
        reset.Start();
    }

    private static void RunSpicetifyInstaller()
    {
        MessageBoxResult answer = MessageBox.Show(mainWindow,
            "This will download and run Spicetify's installer from GitHub. It will automatically choose Yes for Marketplace. Any separate installer prompts will still need your input. Continue?",
            "Install Spicetify", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        string installerCommand = @"$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';$installerUrl='https://raw.githubusercontent.com/spicetify/cli/main/install.ps1';Write-Host 'Downloading the Spicetify installer from GitHub...';$installer=(iwr -useb $installerUrl).Content;$installerLines=$installer -split '\r?\n';$marketplaceStart=-1;$marketplaceEnd=-1;for($i=0;$i -lt $installerLines.Length;$i++){if($installerLines[$i] -match '^\s*#region Marketplace\s*$'){$marketplaceStart=$i};if($marketplaceStart -ge 0 -and $installerLines[$i] -match '^\s*#endregion Marketplace\s*$'){$marketplaceEnd=$i;break}};if($marketplaceStart -lt 0 -or $marketplaceEnd -lt 0){throw 'The Marketplace section was not recognized, so the installer was not run.'};$mainPrompt=-1;$marketplaceInvoke=-1;for($i=$marketplaceStart;$i -le $marketplaceEnd;$i++){if($installerLines[$i] -like '*Do you also want to install Spicetify Marketplace?*'){$mainPrompt=$i};if($installerLines[$i] -match 'Invoke-WebRequest @Parameters \| Invoke-Expression'){$marketplaceInvoke=$i}};if($mainPrompt -lt 0 -or $marketplaceInvoke -lt 0){throw 'The Marketplace prompts were not recognized, so the installer was not run.'};$installerLines[$mainPrompt]='  $choice = 0';$installerLines[$marketplaceInvoke]=@('$marketplaceScript = (Invoke-WebRequest @Parameters).Content';'$themePromptPattern = ''(?ms)^\s*\$Host\.UI\.RawUI\.Flushinputbuffer\(\)\s*\$choice\s*=\s*\$Host\.UI\.PromptForChoice\(.*?^\s*\)\s*if\s*\(\$choice\s*=\s*1\)\s*\{\s*\$setTheme\s*=\s*\$false\s*\}''';'if(-not [regex]::IsMatch($marketplaceScript, $themePromptPattern)){throw ''Marketplace theme prompt was not recognized.''}';'$marketplaceScript = [regex]::Replace($marketplaceScript, $themePromptPattern, ''$choice = 0'', 1)';'Invoke-Expression $marketplaceScript') -join '; ';$installer=$installerLines -join [char]10;Write-Host 'Running the installer. Marketplace Yes prompts will be selected automatically.';Invoke-Expression $installer";
        try
        {
            string powershellPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = powershellPath,
                Arguments = "-NoLogo -NoExit -Command \"" + installerCommand + "\"",
                UseShellExecute = true
            });
            Find<TextBlock>("CommandStatus").Text = "PowerShell started. Marketplace will be selected automatically.";
        }
        catch (Exception error)
        {
            Find<TextBlock>("CommandStatus").Text = "PowerShell could not be opened: " + error.Message;
        }
    }

    private static void RunJunkFilesCleaner()
    {
        if (cleanerActive) return;

        Button button = Find<Button>("CleanFilesButton");
        TextBlock status = Find<TextBlock>("CleanFilesStatus");
        cleanerActive = true;
        button.IsEnabled = false;
        button.Content = "Cleaning temp folders…";
        status.Text = "Moving the contents of %TEMP% and Windows Temp to the Recycle Bin…";

        try
        {
            Task.Factory.StartNew(delegate
            {
                TempCleanupResult result = MoveTempFolderContentsToRecycleBin();
                mainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    status.Text = result.Message;
                    button.Content = "Clean junk files";
                    button.IsEnabled = true;
                    cleanerActive = false;
                }));
            });
        }
        catch (Exception error)
        {
            status.Text = "Could not clean the temp folders: " + error.Message;
            button.Content = "Clean junk files";
            button.IsEnabled = true;
            cleanerActive = false;
        }
    }

    private static TempCleanupResult MoveTempFolderContentsToRecycleBin()
    {
        TempCleanupResult result = new TempCleanupResult();
        List<string> roots = new List<string>();
        try
        {
            string userTemp = NormalizeTempPath(Path.GetTempPath());
            string windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (String.IsNullOrWhiteSpace(windowsFolder))
                throw new InvalidOperationException("The Windows Temp folder could not be located.");
            string windowsTemp = NormalizeTempPath(Path.Combine(windowsFolder, "Temp"));
            roots.Add(userTemp);
            if (!String.Equals(userTemp.TrimEnd(Path.DirectorySeparatorChar),
                windowsTemp.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                roots.Add(windowsTemp);
        }
        catch (Exception error)
        {
            result.Message = "Could not find the temp folders: " + error.Message;
            return result;
        }

        for (int rootIndex = 0; rootIndex < roots.Count; rootIndex++)
        {
            string root = roots[rootIndex];
            if (!Directory.Exists(root))
            {
                result.HadIssues = true;
                continue;
            }

            string[] entries;
            try { entries = Directory.GetFileSystemEntries(root); }
            catch
            {
                result.HadIssues = true;
                continue;
            }

            List<string> movable = new List<string>();
            for (int i = 0; i < entries.Length; i++)
            {
                try
                {
                    FileAttributes attributes = File.GetAttributes(entries[i]);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        result.HadIssues = true;
                        continue;
                    }
                    movable.Add(entries[i]);
                }
                catch { result.HadIssues = true; }
            }

            for (int offset = 0; offset < movable.Count; offset += FileOperationBatchSize)
            {
                int count = Math.Min(FileOperationBatchSize, movable.Count - offset);
                List<string> batch = movable.GetRange(offset, count);
                result.Found += count;
                if (MoveItemsToRecycleBin(batch))
                {
                    result.Moved += count;
                }
                else
                {
                    result.HadIssues = true;
                    bool batchHadIssues = false;
                    for (int itemIndex = 0; itemIndex < batch.Count; itemIndex++)
                    {
                        string item = batch[itemIndex];
                        if (!File.Exists(item) && !Directory.Exists(item))
                        {
                            result.Moved++;
                            continue;
                        }
                        if (MoveItemsToRecycleBin(new List<string> { item })) result.Moved++;
                        else { result.Skipped++; batchHadIssues = true; }
                    }
                    if (batchHadIssues) result.HadIssues = true;
                }
            }
        }

        if (result.Found == 0)
        {
            result.Message = result.HadIssues
                ? "No items were moved. Some temp folder contents could not be accessed."
                : "Both temp folders are already empty.";
        }
        else if (!result.HadIssues && result.Moved == result.Found)
        {
            result.Message = "Moved all " + result.Moved.ToString("N0", CultureInfo.CurrentCulture) +
                " items inside the temp folders to the Recycle Bin. The Temp folders remain in place.";
        }
        else
        {
            result.Message = "Moved " + result.Moved.ToString("N0", CultureInfo.CurrentCulture) +
                " items to the Recycle Bin. Some other contents may be in use or need more access.";
        }
        return result;
    }

    private static string NormalizeTempPath(string path)
    {
        string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string volumeRoot = Path.GetPathRoot(fullPath);
        if (String.IsNullOrWhiteSpace(fullPath) ||
            String.Equals(fullPath, volumeRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A temp path resolved to a drive root, so it was not cleaned.");
        return fullPath;
    }

    private static bool MoveItemsToRecycleBin(List<string> paths)
    {
        string multiPath = String.Join("\0", paths.ToArray()) + "\0\0";
        IntPtr from = Marshal.StringToHGlobalUni(multiPath);
        try
        {
            ShellFileOperation operation = new ShellFileOperation
            {
                Window = mainHandle,
                Operation = FileOperationDelete,
                From = from,
                To = IntPtr.Zero,
                Flags = FileOperationAllowUndo | FileOperationNoConfirmation | FileOperationSilent | FileOperationNoErrorUi,
                AnyOperationsAborted = false,
                NameMappings = IntPtr.Zero,
                ProgressTitle = IntPtr.Zero
            };
            int errorCode = SHFileOperation(ref operation);
            return errorCode == 0 && !operation.AnyOperationsAborted;
        }
        finally { Marshal.FreeHGlobal(from); }
    }

    private static void ToggleWidget()
    {
        if (widget == null) CreateWidget();
        if (widget.IsVisible)
        {
            widget.Hide();
            settings.WidgetEnabled = false;
            Find<Button>("WidgetButton").Content = "Show desktop widget";
        }
        else
        {
            widget.Topmost = settings.Topmost;
            widget.Show();
            settings.WidgetEnabled = true;
            Find<Button>("WidgetButton").Content = "Hide desktop widget";
        }
        SaveSettings();
    }

    private static void CreateWidget()
    {
        widget = LoadWindow("NovaWidget.xaml");
        RegisterLayoutElements(widget, "Widget", "root");
        AttachLayoutEvents(widget);
        widgetClock = FindWidget<TextBlock>("WidgetClock");
        widgetDate = FindWidget<TextBlock>("WidgetDate");
        widget.Left = Math.Max(10, SystemParameters.WorkArea.Right - 362);
        widget.Top = Math.Max(10, SystemParameters.WorkArea.Top + 32);
        ApplyTheme();
        ApplyWidgetOptions();
        AddStars(FindWidget<Canvas>("WidgetStars"), 12, 320, 200);

        FindWidget<Grid>("WidgetDragRegion").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            if (!layoutEditEnabled && !IsInsideButton(args.OriginalSource as DependencyObject)) widget.DragMove();
        };
        FindWidget<Button>("WidgetClose").Click += delegate
        {
            widget.Hide();
            settings.WidgetEnabled = false;
            Find<Button>("WidgetButton").Content = "Show desktop widget";
            SaveSettings();
        };
        FindWidget<Button>("WidgetNotes").Click += delegate { StartQuickApp("Notepad"); };
        FindWidget<Button>("WidgetCalc").Click += delegate { StartQuickApp("Calculator"); };
        FindWidget<Button>("WidgetOpen").Click += delegate { ShowMain("Home"); };
        UpdateClock();
    }

    private static void ApplyWidgetOptions()
    {
        if (widget == null) return;
        widgetClock.Visibility = settings.WidgetShowClock ? Visibility.Visible : Visibility.Collapsed;
        widgetDate.Visibility = settings.WidgetShowDate ? Visibility.Visible : Visibility.Collapsed;
        FindWidget<UniformGrid>("WidgetLinks").Visibility = settings.WidgetShowLinks ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void BrowseImage()
    {
        OpenFileDialog dialog = new OpenFileDialog();
        dialog.Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*";
        if (dialog.ShowDialog() == true)
        {
            Find<TextBox>("SourcePath").Text = dialog.FileName;
            Find<TextBlock>("ConvertStatus").Text = "";
        }
    }

    private static void ConvertImage()
    {
        string source = Find<TextBox>("SourcePath").Text;
        if (!File.Exists(source))
        {
            Find<TextBlock>("ConvertStatus").Text = "Choose an image first";
            return;
        }
        ComboBoxItem selected = Find<ComboBox>("FormatCombo").SelectedItem as ComboBoxItem;
        if (selected == null) return;
        string format = Convert.ToString(selected.Content, CultureInfo.InvariantCulture).ToUpperInvariant();
        string extension = format == "JPG" ? ".jpg" : "." + format.ToLowerInvariant();
        SaveFileDialog dialog = new SaveFileDialog
        {
            Filter = format + " image|*" + extension,
            DefaultExt = extension,
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(source) + extension
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            BitmapImage bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(source, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            BitmapEncoder encoder;
            switch (format)
            {
                case "JPG": encoder = new JpegBitmapEncoder { QualityLevel = 92 }; break;
                case "BMP": encoder = new BmpBitmapEncoder(); break;
                case "GIF": encoder = new GifBitmapEncoder(); break;
                default: encoder = new PngBitmapEncoder(); break;
            }
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = File.Create(dialog.FileName)) encoder.Save(stream);
            Find<TextBlock>("ConvertStatus").Text = "Saved to " + dialog.FileName;
        }
        catch { Find<TextBlock>("ConvertStatus").Text = "Could not convert this image. Try a different file"; }
    }
}
