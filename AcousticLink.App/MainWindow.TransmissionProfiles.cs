using System.Windows;
using System.Windows.Controls;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

namespace AcousticLink.App;

public partial class MainWindow
{
    private TransmissionProfile ConfiguredFdmReceiveProfile => ReceiveTimingCombo?.SelectedIndex == 1
        ? TransmissionProfile.Robust : TransmissionProfile.Standard;
    private TransmissionTiming SelectedReceiveTiming => TransmissionTiming.For(IsBfskReceive
        ? TransmissionProfile.Standard : ConfiguredFdmReceiveProfile);
    private TransmissionTiming SelectedTransmitTiming => TransmissionTiming.For(TransmitTimingCombo?.SelectedIndex == 1
        ? TransmissionProfile.Robust : TransmissionProfile.Standard);
    private TransmissionTiming SelectedCalibrationTiming => TransmissionTiming.For(SelectedCalibrationMode == CalibrationMode.Fdm
        ? ConfiguredFdmReceiveProfile : TransmissionProfile.Standard);

    private void TransmitTiming_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (TransmitModeSummaryText is null) return;
        UpdateTransmitTimingSummary();
        UpdateFdmSequencesInfo();
        UpdateFdmFramesInfo();
        UpdateFdmTextInfo();
        InvalidateWalkthrough("Cambió el perfil de transmisión. Prepará un recorrido nuevo.");
        MarkGeneratedSignalOutdated();
    }

    private void UpdateTransmitTimingSummary()
    {
        var timing = IsBfskTransmit ? TransmissionTiming.For(TransmissionProfile.Standard) : SelectedTransmitTiming;
        TransmitModeSummaryText.Text = IsBfskTransmit ? "CRC-32 permanente · BFSK de un canal · 48 kHz · 0,10 s/símbolo"
            : $"CRC-32 permanente · FDM · {timing.Label}/símbolo · {2 / timing.SymbolSeconds:0} bit/s brutos";
    }

    private void ReceiveTiming_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ReceiverDetectionDetail is null) return;
        RefreshReceiveTimingControls(selectRobustDuration: true);
        RefreshDetectorControls();
    }

    private void RefreshReceiveTimingControls(bool selectRobustDuration = false)
    {
        if (ReceiveTimingCombo is null || ReceiverWindow80 is null || RobustCaptureDuration is null) return;
        ReceiveTimingCombo.IsEnabled = !IsBfskReceive && DetectorSelectionAvailable;
        if (AnalysisTimingCombo is not null) AnalysisTimingCombo.IsEnabled = DetectorSelectionAvailable;
        var timing = SelectedReceiveTiming;
        ReceiverWindow60.Content = $"60 % · {timing.WindowMilliseconds(SymbolWindow.Central60)} ms";
        ReceiverWindow40.Content = $"40 % · {timing.WindowMilliseconds(SymbolWindow.Central40)} ms";
        ReceiverWindow80.Content = $"80 % · {timing.WindowMilliseconds(SymbolWindow.Central80)} ms";
        bool robust = timing.Profile == TransmissionProfile.Robust;
        RobustCaptureDuration.Visibility = robust ? Visibility.Visible : Visibility.Collapsed;
        if (robust && selectRobustDuration) CaptureDurationComboBox.SelectedItem = RobustCaptureDuration;
        if (!robust && CaptureDurationComboBox.SelectedItem == RobustCaptureDuration)
            CaptureDurationComboBox.SelectedIndex = 0;
        RefreshCalibrationTiming();
    }

    private void RefreshCalibrationTiming()
    {
        if (CalibrationTimingText is null || CalibrationCaptureButton is null) return;
        CalibrationTimingText.Text = $"Referencia nueva · {SelectedCalibrationTiming.Label}";
        var testTiming = calibrationNoiseProfile?.Timing ?? SelectedCalibrationTiming;
        CalibrationCaptureButton.Content = $"Capturar prueba · {10 * testTiming.Scale} s";
    }
}
