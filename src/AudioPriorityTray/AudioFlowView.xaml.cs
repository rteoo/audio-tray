using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioPriorityTray.ViewModels;

namespace AudioPriorityTray;

/// <summary>Output or input section of the flyout: device dropdown, mute switch and volume slider.</summary>
public partial class AudioFlowView : UserControl
{
    public AudioFlowView() => InitializeComponent();

    private FlowViewModel Flow => (FlowViewModel)DataContext;

    private void OnMuteClick(object sender, RoutedEventArgs e) => Flow.ToggleMute();

    // The box raises no selection change when the item already selected is picked again, yet that
    // pick still means "use this one as the preset", so it is caught on the item itself.
    private void OnDeviceItemMouseUp(object sender, MouseButtonEventArgs e) => ChooseIfSelected(sender);

    private void OnDeviceItemKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) ChooseIfSelected(sender);
    }

    private void ChooseIfSelected(object item)
    {
        if (item is ComboBoxItem { IsSelected: true, DataContext: DeviceOption option }) Flow.Choose(option);
    }

    private void OnVolumeWheel(object sender, MouseWheelEventArgs e)
    {
        Flow.NudgeVolume(e.Delta);
        e.Handled = true;
    }
}
