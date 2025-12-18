using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

using HelixToolkit.SharpDX.Core;
using HelixToolkit.SharpDX.Core.Assimp;
using HelixToolkit.SharpDX.Core.Model.Scene;
using HelixToolkit.Wpf.SharpDX;

using Microsoft.Win32;

namespace HelixViewportDriftRepro;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const string EmbeddedObjResourceName = "HelixViewportDriftRepro.temporary_mesh.obj";

    private string currentFile = string.Empty;
    private string debugText = string.Empty;

    private readonly DispatcherTimer debugTimer;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IEffectsManager EffectsManager { get; } = new DefaultEffectsManager();
    public SceneNodeGroupModel3D GroupModel { get; } = new();
    public HelixToolkit.Wpf.SharpDX.OrthographicCamera Camera { get; } = new()
    {
        LookDirection = new Vector3D(0, 0, -5),
        Position = new Point3D(0, 0, 5),
        UpDirection = new Vector3D(0, 1, 0),
        NearPlaneDistance = 0.001,
        FarPlaneDistance = 2000,
    };

    public string CurrentFile
    {
        get => currentFile;
        private set
        {
            if (currentFile != value)
            {
                currentFile = value;
                OnPropertyChanged();
            }
        }
    }

    public string DebugText
    {
        get => debugText;
        private set
        {
            if (debugText != value)
            {
                debugText = value;
                OnPropertyChanged();
            }
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        PreviewKeyDown += MainWindow_PreviewKeyDown;

        Loaded += async (_, _) =>
        {
            ApplyRenderMode();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            ApplyDpi();
            UpdateDebug();

            // Auto-load the embedded OBJ
            await LoadEmbeddedObjAsync();
        };

        debugTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        debugTimer.Tick += (_, _) => UpdateDebug();
        debugTimer.Start();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key != Key.C) return;

        try
        {
            UpdateDebug();
            Clipboard.SetText(DebugText ?? string.Empty);
        }
        catch
        {
            // ignore
        }

        e.Handled = true;
    }

    private async void LoadDefault_Click(object sender, RoutedEventArgs e)
    {
        await LoadEmbeddedObjAsync();
    }

    private async Task LoadEmbeddedObjAsync()
    {
        try
        {
            CurrentFile = "(embedded) temporary_mesh.obj";

            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(EmbeddedObjResourceName);
            if (stream == null)
            {
                MessageBox.Show(
                    $"Embedded resource not found: {EmbeddedObjResourceName}",
                    "Missing Resource",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var reader = new Importer();
            var errorCode = reader.Load(stream, "temporary_mesh.obj", formatHint: ".obj", out var scene);
            if (scene == null || errorCode.HasFlag(ErrorCode.Failed))
            {
                MessageBox.Show($"Assimp load failed. ErrorCode={errorCode}", "Load failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            foreach (var n in scene.Root.Traverse())
            {
                if (n is GeometryNode g)
                {
                    g.IsScissorEnabled = false;
                }
            }

            GroupModel.Clear();
            GroupModel.AddNode(scene.Root);

            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            ApplyDpi();
            ZoomExtents_Click(this, new RoutedEventArgs());
            UpdateDebug();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Load failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void LoadFile_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Select OBJ file",
            Filter = "Wavefront OBJ (*.obj)|*.obj|All files (*.*)|*.*",
            CheckFileExists = true,
        };

        if (ofd.ShowDialog(this) != true) return;
        await LoadObjAsync(ofd.FileName);
    }

    private void ZoomExtents_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var bounds = Viewport.FindBounds3D();
            if (!bounds.IsEmpty)
            {
                Viewport.Camera?.ZoomExtents(Viewport, bounds, 0);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void RenderModeChanged(object sender, RoutedEventArgs e)
    {
        ApplyRenderMode();
        Dispatcher.InvokeAsync(() => ApplyDpi(), DispatcherPriority.Render);
        UpdateDebug();
    }

    private void ApplyRenderMode()
    {
        // SwapChain vs D3DImage
        Viewport.EnableSwapChainRendering = SwapChainCheckBox.IsChecked == true;

        // D2D overlays (does not draw on top of swapchain due to airspace, but keep the toggle for testing)
        Viewport.EnableD2DRendering = D2DCheckBox.IsChecked == true;
        Viewport.ShowFrameRate = false;
        Viewport.ShowFrameDetails = false;
    }

    private void ApplyDpi()
    {
        var dpi = VisualTreeHelper.GetDpi(Viewport);
        Viewport.EnableDpiScale = true;
        Viewport.DpiScale = dpi.DpiScaleX;

        if (Viewport.RenderHost != null)
        {
            Viewport.RenderHost.DpiScale = (float)dpi.DpiScaleX;
        }
    }

    private async Task LoadObjAsync(string filePath)
    {
        try
        {
            CurrentFile = filePath;

            // Load via the same importer stack used in the main app.
            var reader = new Importer();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
            var errorCode = reader.Load(fs, filePath, formatHint: ".obj", out var scene);
            if (scene == null || errorCode.HasFlag(ErrorCode.Failed))
            {
                MessageBox.Show($"Assimp load failed. ErrorCode={errorCode}", "Load failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Match the app’s workaround.
            foreach (var n in scene.Root.Traverse())
            {
                if (n is GeometryNode g)
                {
                    g.IsScissorEnabled = false;
                }
            }

            GroupModel.Clear();
            GroupModel.AddNode(scene.Root);

            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            ApplyDpi();
            ZoomExtents_Click(this, new RoutedEventArgs());
            UpdateDebug();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Load failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateDebug()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            var sb = new StringBuilder(1024);

            sb.AppendLine("=== HelixViewportDriftRepro Debug ===");
            sb.AppendLine($"WPF dpiScaleX/Y: {dpi.DpiScaleX:0.###} / {dpi.DpiScaleY:0.###}");
            sb.AppendLine($"WPF Actual (w,h): {Viewport.ActualWidth:0.##} x {Viewport.ActualHeight:0.##}");
            sb.AppendLine($"SwapChain: {Viewport.EnableSwapChainRendering}");
            sb.AppendLine($"D2D: {Viewport.EnableD2DRendering}");
            sb.AppendLine($"EnableDpiScale: {Viewport.EnableDpiScale}  Viewport.DpiScale: {Viewport.DpiScale:0.###}");
            sb.AppendLine($"CameraMode: {Viewport.CameraMode}  ZoomSensitivity: {Viewport.ZoomSensitivity:0.###}");

            var host = Viewport.RenderHost;
            if (host != null)
            {
                sb.AppendLine($"RenderHost.Type: {host.GetType().FullName}");
                sb.AppendLine($"RenderHost (w,h): {host.ActualWidth} x {host.ActualHeight}  RenderHost.DpiScale: {host.DpiScale:0.###}");

                var rb = TryGetPropertyValue(host, "RenderBuffer");
                if (rb != null)
                {
                    sb.AppendLine($"RenderBuffer.Type: {rb.GetType().FullName}");
                    if (TryGetSize(rb, out var rbW, out var rbH))
                    {
                        sb.AppendLine($"RenderBuffer.Size: {rbW:0.##} x {rbH:0.##}");
                    }
                }
            }

            var rc = Viewport.RenderContext;
            if (rc != null)
            {
                sb.AppendLine($"RenderContext (w,h): {rc.ActualWidth} x {rc.ActualHeight}  RC.DpiScale: {rc.DpiScale:0.###}");
                sb.AppendLine($"RenderContext.Viewport: {rc.Viewport}");
            }

            if (Viewport.Camera is HelixToolkit.Wpf.SharpDX.OrthographicCamera oc)
            {
                var target = oc.Position + oc.LookDirection;
                var screenCenter = new Point(Viewport.ActualWidth / 2.0, Viewport.ActualHeight / 2.0);
                try
                {
                    var projectedTarget = Viewport.Project(target);
                    sb.AppendLine($"Project(Target): {projectedTarget.X:0.##}, {projectedTarget.Y:0.##}  ScreenCenter: {screenCenter.X:0.##}, {screenCenter.Y:0.##}  Δ: {(projectedTarget.X - screenCenter.X):0.##}, {(projectedTarget.Y - screenCenter.Y):0.##}");
                }
                catch
                {
                    // ignore
                }

                sb.AppendLine($"Ortho.Width: {oc.Width:0.###}");
            }

            DebugText = sb.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            DebugText = "Debug error: " + ex.Message;
        }
    }

    private static object? TryGetPropertyValue(object instance, string propertyName)
    {
        try
        {
            var prop = instance.GetType().GetProperty(propertyName);
            return prop?.GetValue(instance);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetSize(object instance, out double width, out double height)
    {
        width = 0;
        height = 0;
        return
            (TryGetNumber(instance, "TargetWidth", out width) && TryGetNumber(instance, "TargetHeight", out height)) ||
            (TryGetNumber(instance, "Width", out width) && TryGetNumber(instance, "Height", out height)) ||
            (TryGetNumber(instance, "PixelWidth", out width) && TryGetNumber(instance, "PixelHeight", out height)) ||
            (TryGetNumber(instance, "ActualWidth", out width) && TryGetNumber(instance, "ActualHeight", out height));
    }

    private static bool TryGetNumber(object instance, string propertyName, out double value)
    {
        value = 0;
        try
        {
            var prop = instance.GetType().GetProperty(propertyName);
            var raw = prop?.GetValue(instance);
            return raw switch
            {
                byte b => (value = b) == b,
                short s => (value = s) == s,
                int i => (value = i) == i,
                long l => (value = l) == l,
                float f => (value = f) == f,
                double d => (value = d) == d,
                decimal m => (value = (double)m) == (double)m,
                _ => false,
            };
        }
        catch
        {
            return false;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}


