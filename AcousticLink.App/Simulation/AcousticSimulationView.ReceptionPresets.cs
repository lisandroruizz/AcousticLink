using System.Windows;
using System.Windows.Controls;
using AcousticLink.App.Configuration;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

namespace AcousticLink.App;

public partial class AcousticSimulationView
{
    private bool presetReady, updatingPreset, wasFdm;
    private readonly record struct SignalOptions(bool Hamming, bool Erasures, int Detector, int Window);
    private SignalOptions bfskOptions, fdmOptions;

    private void InitializeTransmissionPresets()
    {
        SimulationPresetCombo.ItemsSource = FdmPresets.Choices;
        SimulationPresetCombo.SelectedIndex = 0;
        SimulationPresetCombo.SelectionChanged += SimulationPreset_Changed;
        foreach (var combo in new[] { Profile, FdmCriterion, SimulationDetectionMode, SimulationCentralWindow, SimulationTimingCombo })
            combo.SelectionChanged += (_, _) => RefreshTransmissionPreset();
        Hamming.Checked += (_, _) => RefreshTransmissionPreset();
        Hamming.Unchecked += (_, _) => RefreshTransmissionPreset();
        Recover.Checked += (_, _) => RefreshTransmissionPreset();
        Recover.Unchecked += (_, _) => RefreshTransmissionPreset();
        wasFdm = IsFdm;
        presetReady = true;
        RefreshTransmissionPreset();
    }

    private void SimulationPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (updatingPreset || !IsFdm) return;
        updatingPreset = true;
        if (operation is not null)
        {
            if (e.RemovedItems.Count > 0) SimulationPresetCombo.SelectedItem = e.RemovedItems[0];
        }
        else if (FdmPresets.At(SimulationPresetCombo.SelectedIndex) is { } preset)
        {
            SimulationTimingCombo.SelectedIndex = (int)preset.Timing;
            Profile.SelectedItem = FdmAmplitudeProfiles.Get(preset.Amplitude);
            FdmCriterion.SelectedIndex = preset.Criterion == FdmSynchronizationCriterion.Advanced ? 4 : 0;
            SimulationDetectionMode.SelectedIndex = (int)preset.Detection;
            SimulationCentralWindow.SelectedIndex = SymbolWindows.SelectionIndex(preset.Window);
            Hamming.IsChecked = preset.Hamming;
            Recover.IsChecked = preset.Hamming && preset.RecoverErasures;
        }
        else SimulationTransmissionOptions.IsExpanded = true;
        updatingPreset = false;
        RefreshTransmissionPreset();
    }

    private void RefreshTransmissionPreset()
    {
        if (!presetReady || updatingPreset) return;
        SimulationPresetPanel.Visibility = SimulationFdmOptions.Visibility = SimulationTimingPanel.Visibility =
            IsFdm ? Visibility.Visible : Visibility.Collapsed;
        if (!IsFdm) return;
        if (Profile.SelectedItem is not FdmAmplitudeSetting amplitude) return;
        bool hamming = Hamming.IsChecked == true;
        bool recover = hamming && Recover.IsChecked == true;
        var window = SymbolWindows.FromSelection(SimulationCentralWindow.SelectedIndex);
        int matched = FdmCriterion.SelectedIndex is 0 or 4 && SimulationDetectionMode.SelectedIndex is >= 0 and < 3
            ? FdmPresets.IndexOf(Timing.Profile, amplitude.Profile,
                FdmCriterion.SelectedIndex == 4 ? FdmSynchronizationCriterion.Advanced : FdmSynchronizationCriterion.Reference,
                (DetectionMode)SimulationDetectionMode.SelectedIndex, window, hamming, recover)
            : FdmPresets.CustomIndex;
        if (SimulationPresetCombo.SelectedIndex != FdmPresets.CustomIndex && SimulationPresetCombo.SelectedIndex != matched)
        {
            updatingPreset = true;
            SimulationPresetCombo.SelectedIndex = FdmPresets.CustomIndex;
            updatingPreset = false;
        }
        string LocalLabel(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
        SimulationPresetSummary.Text = $"{Timing.SymbolSeconds * 1000:0} ms · {amplitude.Name} · Hamming {(hamming ? "sí" : "no")} · " +
            $"borrados {(recover ? "sí" : "no")}\n{LocalLabel(FdmCriterion)} · {LocalLabel(SimulationDetectionMode)} · ventana {(int)window} %";
    }

    private void RestoreModalityOptions()
    {
        if (!presetReady || updatingPreset || wasFdm == IsFdm) return;
        var current = new SignalOptions(Hamming.IsChecked == true, Recover.IsChecked == true,
            SimulationDetectionMode.SelectedIndex, SimulationCentralWindow.SelectedIndex);
        if (wasFdm) fdmOptions = current;
        else bfskOptions = current;
        wasFdm = IsFdm;
        var options = wasFdm ? fdmOptions : bfskOptions;
        updatingPreset = true;
        Hamming.IsChecked = options.Hamming;
        Recover.IsChecked = options.Erasures;
        SimulationDetectionMode.SelectedIndex = options.Detector;
        SimulationCentralWindow.SelectedIndex = options.Window;
        updatingPreset = false;
        RefreshTransmissionPreset();
    }

    private void ApplyImportedTransmission(AcousticSimulationRequest request)
    {
        Mode.SelectedIndex = request.Mode == ExperimentMode.Fdm ? 1 : 0;
        updatingPreset = true;
        Profile.SelectedItem = FdmAmplitudeProfiles.Get(request.Profile);
        MessageA.Text = request.MessageA;
        MessageB.Text = request.MessageB;
        Hamming.IsChecked = request.Hamming;
        Recover.IsChecked = request.RecoverErasures;
        FdmCriterion.SelectedIndex = request.StrictFdm ? 3 : request.AdvancedFdm ? 4 : request.SoftFdm ? 1 : 0;
        SimulationDetectionMode.SelectedIndex = (int)request.DetectionMode;
        SimulationCentralWindow.SelectedIndex = SymbolWindows.SelectionIndex(request.CentralWindow);
        SimulationTimingCombo.SelectedIndex = (int)request.TransmissionProfile;
        SimulationPresetCombo.SelectedIndex = PresetIndex(request);
        updatingPreset = false;
        RefreshTransmissionPreset();
    }

    private static int PresetIndex(AcousticSimulationRequest request) => request.Mode == ExperimentMode.Fdm && !request.StrictFdm
        ? FdmPresets.IndexOf(request.TransmissionProfile, request.Profile, request.FdmCriterion, request.DetectionMode,
            request.CentralWindow, request.Hamming, request.RecoverErasures)
        : FdmPresets.CustomIndex;
}
