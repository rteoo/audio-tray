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

    private void OnVolumeWheel(object sender, MouseWheelEventArgs e)
    {
        Flow.NudgeVolume(e.Delta);
        e.Handled = true;
    }
}
