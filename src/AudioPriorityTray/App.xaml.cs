using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using AudioPriorityTray.Core;
using AudioPriorityTray.ViewModels;
using static AudioPriorityTray.Native.NativeMethods;

namespace AudioPriorityTray;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private AudioManager? _manager;
    private MainViewModel? _viewModel;
    private FlyoutWindow? _flyout;
    private TrayIcon? _tray;
    private (string Glyph, bool LightTaskbar, int Size) _renderedIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.FilePath = Path.Combine(SettingsStore.DefaultDirectory, "app.log");
        DispatcherUnhandledException += OnUnhandledException;

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\AudioPriorityTray", out var isFirstInstance);
        if (!isFirstInstance)
        {
            Shutdown();
            return;
        }

        var service = new WindowsAudioDeviceService(new DispatcherSynchronizationContext(Dispatcher));
        _manager = new AudioManager(service, new SettingsStore(Path.Combine(SettingsStore.DefaultDirectory, "settings.json")));
        _viewModel = new MainViewModel(_manager);
        _flyout = new FlyoutWindow(_viewModel, Quit, () => _tray?.GetBounds());

        _tray = new TrayIcon();
        _tray.Invoked += (_, _) => _flyout.Toggle(TrayAnchor());
        _tray.ContextMenuRequested += (_, _) => ShowTrayMenu();
        _tray.AppearanceChanged += (_, _) =>
        {
            _renderedIcon = default;
            UpdateTrayIcon();
            _flyout.ApplySystemBackdrop();
        };
        _manager.Changed += (_, _) => UpdateTrayIcon();
        UpdateTrayIcon();
        Log.Info("Started");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _manager?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void Quit() => Shutdown();

    private void UpdateTrayIcon()
    {
        if (_manager is null || _tray is null) return;

        var output = _manager.OutputLevel;
        var glyph = output is { IsMuted: true } ? Glyphs.Mute
            : _manager.ActiveProfile == Profile.Headphones ? Glyphs.Headphone
            : Glyphs.VolumeLevel(output?.Volume ?? 0);
        (string Glyph, bool LightTaskbar, int Size) rendered = (glyph, SystemTheme.SystemUsesLightTheme, _tray.IconSize);

        // TrayIcon cuts tooltips at the 127 characters Windows allows; only an output name past
        // about 80 characters reaches that, and then loses its tail.
        var outputLine = _manager.CurrentDevice(DeviceFlow.Output) is { } device ? $"{device.Name}: {Describe(output)}" : "No output device";
        var micLine = _manager.InputLevel is { } input ? $"Microphone: {Describe(input)}" : "No microphone";
        var tooltip = $"{outputLine}\n{micLine}\nProfile: {_manager.ActiveProfile}";

        // Only rebuild the HICON when the picture changes, not on every volume tick.
        var icon = rendered == _renderedIcon ? IntPtr.Zero : TrayIcon.RenderGlyph(glyph, rendered.Size, rendered.LightTaskbar);
        _renderedIcon = rendered;
        _tray.Update(tooltip, icon);
    }

    private static string Describe(EndpointLevel? level) =>
        level is { IsMuted: true } ? "muted" : $"{Math.Round((level?.Volume ?? 0) * 100)}%";

    private POINT TrayAnchor()
    {
        if (_tray?.GetBounds() is { } bounds)
            return new POINT(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        GetCursorPos(out var cursor);
        return cursor;
    }

    private void ShowTrayMenu()
    {
        if (_viewModel is null || _flyout is null) return;
        var menu = Menus.Open(_viewModel.BuildAppMenu(Quit, () => _flyout.ShowFlyout(TrayAnchor())), null, PlacementMode.MousePoint);

        // A menu from a background process only dismisses on outside clicks once it owns the foreground.
        if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error($"Unhandled: {e.Exception}");
        MessageBox.Show($"AudioTray hit an unexpected error and will close.\n\n{e.Exception.Message}\n\nDetails: {Log.FilePath}",
            "AudioTray", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(1);
    }
}
