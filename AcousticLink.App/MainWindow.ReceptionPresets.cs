using System.Windows;
using System.Windows.Controls;
using AcousticLink.App.Configuration;
using AcousticLink.App.Signals;

namespace AcousticLink.App;

public partial class MainWindow
{
    private bool presetsReady, updatingTransmitPreset, updatingReceivePreset;
    private bool transmitterWasBfsk, receiverWasBfsk;
    private bool bfskTransmitHamming, fdmTransmitHamming;
    private readonly record struct ReceiveOptions(bool Hamming, bool Erasures, int Detector, int Window);
    private ReceiveOptions bfskReceiveOptions, fdmReceiveOptions;

    private void InitializeReceptionPresets()
    {
        TransmitPresetCombo.ItemsSource = ReceivePresetCombo.ItemsSource = FdmPresets.Choices;
        TransmitPresetCombo.SelectedIndex = ReceivePresetCombo.SelectedIndex = 0;
        TransmitPresetCombo.SelectionChanged += TransmitPreset_Changed;
        ReceivePresetCombo.SelectionChanged += ReceivePreset_Changed;
        foreach (var combo in new[] { TransmitTimingCombo, FdmProfileComboBox })
            combo.SelectionChanged += (_, _) => RefreshTransmitPreset();
        UseHammingTransmitCheckBox.Checked += (_, _) => RefreshTransmitPreset();
        UseHammingTransmitCheckBox.Unchecked += (_, _) => RefreshTransmitPreset();
        foreach (var combo in new[] { ReceiveTimingCombo, FdmReceiveCriterion, ReceiverDetectionMode, ReceiverCentralWindow })
            combo.SelectionChanged += (_, _) => RefreshReceivePreset();
        UseHammingReceiveCheckBox.Checked += (_, _) => RefreshReceivePreset();
        UseHammingReceiveCheckBox.Unchecked += (_, _) => RefreshReceivePreset();
        RecoverReceiveErasuresCheckBox.Checked += (_, _) => RefreshReceivePreset();
        RecoverReceiveErasuresCheckBox.Unchecked += (_, _) => RefreshReceivePreset();
        transmitterWasBfsk = IsBfskTransmit;
        receiverWasBfsk = IsBfskReceive;
        presetsReady = true;
        RefreshTransmitPreset();
        RefreshReceivePreset();
    }

    private void TransmitPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (updatingTransmitPreset || IsBfskTransmit) return;
        updatingTransmitPreset = true;
        if (playing || calibrationEmitting)
            RestorePresetSelection(TransmitPresetCombo, e);
        else if (FdmPresets.At(TransmitPresetCombo.SelectedIndex) is { } preset)
        {
            TransmitTimingCombo.SelectedIndex = (int)preset.Timing;
            FdmProfileComboBox.SelectedItem = FdmAmplitudeProfiles.Get(preset.Amplitude);
            UseHammingTransmitCheckBox.IsChecked = preset.Hamming;
        }
        else
        {
            TransmitLinkOptions.IsExpanded = true;
            TransmitAmplitudeOptions.IsExpanded = true;
            TransmitLinkOptions.BringIntoView();
        }
        updatingTransmitPreset = false;
        RefreshTransmitPreset();
    }

    private void ReceivePreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (updatingReceivePreset || IsBfskReceive) return;
        updatingReceivePreset = true;
        if (!DetectorSelectionAvailable)
            RestorePresetSelection(ReceivePresetCombo, e);
        else if (FdmPresets.At(ReceivePresetCombo.SelectedIndex) is { } preset)
        {
            ReceiveTimingCombo.SelectedIndex = (int)preset.Timing;
            FdmReceiveCriterion.SelectedIndex = (int)preset.Criterion;
            ReceiverDetectionMode.SelectedIndex = (int)preset.Detection;
            ReceiverCentralWindow.SelectedIndex = SymbolWindows.SelectionIndex(preset.Window);
            UseHammingReceiveCheckBox.IsChecked = preset.Hamming;
            RecoverReceiveErasuresCheckBox.IsChecked = preset.Hamming && preset.RecoverErasures;
        }
        else
        {
            ReceiverInspectorTabs.SelectedIndex = 0;
            ReceiveLinkOptions.IsExpanded = ReceiveLocalOptions.IsExpanded = true;
        }
        updatingReceivePreset = false;
        RefreshDetectorControls();
    }

    private static void RestorePresetSelection(ComboBox combo, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0) combo.SelectedItem = e.RemovedItems[0];
    }

    private static string DeclaredMeasurementPreset(DetectionSettings detection, FdmSynchronizationCriterion criterion,
        FdmAmplitudeProfile? amplitude, bool hamming, bool recoverErasures) => amplitude is { } declared
        ? FdmPresets.Choices[FdmPresets.IndexOf(detection.Timing.Profile, declared, criterion, detection.Mode,
            detection.CentralWindow, hamming, recoverErasures)]
        : "Amplitud de emisión sin declarar";

    private void RefreshTransmitPreset()
    {
        if (!presetsReady || updatingTransmitPreset) return;
        TransmitPresetPanel.Visibility = TransmitTimingPanel.Visibility = IsBfskTransmit ? Visibility.Collapsed : Visibility.Visible;
        TransmitPresetCombo.IsEnabled = !playing && !calibrationEmitting && !IsBfskTransmit;
        if (IsBfskTransmit) return;
        bool hamming = UseHammingTransmitCheckBox.IsChecked == true;
        var timing = SelectedTransmitTiming;
        var amplitude = SelectedFdmProfile;
        if (FdmPresets.At(TransmitPresetCombo.SelectedIndex) is { } preset &&
            (preset.Timing != timing.Profile || preset.Amplitude != amplitude || preset.Hamming != hamming))
        {
            updatingTransmitPreset = true;
            TransmitPresetCombo.SelectedIndex = FdmPresets.CustomIndex;
            updatingTransmitPreset = false;
        }
        TransmitPresetSummary.Text = $"{timing.SymbolSeconds * 1000:0} ms · Hamming {(hamming ? "sí" : "no")} · " +
            FdmAmplitudeProfiles.Get(amplitude).Name;
    }

    private void RefreshReceivePreset()
    {
        if (!presetsReady || updatingReceivePreset) return;
        ReceivePresetPanel.Visibility = ReceiveTimingPanel.Visibility = ReceiveCriterionPanel.Visibility =
            IsBfskReceive ? Visibility.Collapsed : Visibility.Visible;
        ReceivePresetCombo.IsEnabled = DetectorSelectionAvailable && !IsBfskReceive;
        if (IsBfskReceive) return;
        bool hamming = UseHammingReceiveCheckBox.IsChecked == true;
        bool recover = hamming && RecoverReceiveErasuresCheckBox.IsChecked == true;
        var timing = SelectedReceiveTiming;
        var criterion = SelectedFdmCriterion;
        var window = SelectedCentralWindow;
        var detection = SelectedDetectionMode;
        if (FdmPresets.At(ReceivePresetCombo.SelectedIndex) is { } preset &&
            (preset.Timing != timing.Profile || preset.Criterion != criterion || preset.Detection != detection ||
                preset.Window != window || preset.Hamming != hamming || preset.RecoverErasures != recover))
        {
            updatingReceivePreset = true;
            ReceivePresetCombo.SelectedIndex = FdmPresets.CustomIndex;
            updatingReceivePreset = false;
        }
        string detector = detection == DetectionMode.Fixed ? "Fijo" : $"{DetectionLabel(detection)} solicitado";
        ReceivePresetSummary.Text = $"{timing.SymbolSeconds * 1000:0} ms · Hamming {(hamming ? "sí" : "no")} · borrados {(recover ? "sí" : "no")}\n" +
            $"{Visualization.FdmSynchronizationPresentation.CriterionLabel(criterion)} · ventana {(int)window} % · {detector}";
    }

    private void RestoreTransmitModalityOptions()
    {
        if (!presetsReady || transmitterWasBfsk == IsBfskTransmit) return;
        updatingTransmitPreset = true;
        if (transmitterWasBfsk) bfskTransmitHamming = UseHammingTransmitCheckBox.IsChecked == true;
        else fdmTransmitHamming = UseHammingTransmitCheckBox.IsChecked == true;
        transmitterWasBfsk = IsBfskTransmit;
        UseHammingTransmitCheckBox.IsChecked = transmitterWasBfsk ? bfskTransmitHamming : fdmTransmitHamming;
        updatingTransmitPreset = false;
        RefreshTransmitPreset();
    }

    private void RestoreReceiveModalityOptions()
    {
        if (!presetsReady || receiverWasBfsk == IsBfskReceive) return;
        updatingReceivePreset = true;
        var previous = new ReceiveOptions(UseHammingReceiveCheckBox.IsChecked == true,
            RecoverReceiveErasuresCheckBox.IsChecked == true, ReceiverDetectionMode.SelectedIndex, ReceiverCentralWindow.SelectedIndex);
        if (receiverWasBfsk) bfskReceiveOptions = previous;
        else fdmReceiveOptions = previous;
        receiverWasBfsk = IsBfskReceive;
        var options = receiverWasBfsk ? bfskReceiveOptions : fdmReceiveOptions;
        UseHammingReceiveCheckBox.IsChecked = options.Hamming;
        RecoverReceiveErasuresCheckBox.IsChecked = options.Erasures;
        ReceiverDetectionMode.SelectedIndex = options.Detector;
        ReceiverCentralWindow.SelectedIndex = options.Window;
        updatingReceivePreset = false;
        RefreshReceivePreset();
    }
}
