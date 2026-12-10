using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App;

public partial class MainWindow
{
    private AcousticCalibrationProfile? calibrationNoiseProfile;
    private AcousticCalibrationProfile? calibrationCandidate;
    private AcousticCalibrationProfile? appliedCalibration;
    private DetectionSettings? historicalDetection;
    private RecordedReceptionSettings? historicalReception;
    private (DetectionMode Mode, AcousticCalibrationProfile? Profile, CalibrationOrigin Origin, string? Device,
        string? CaptureFormat, int Rate, bool Bfsk, bool Active, bool WavPending, SymbolWindow Window,
        TransmissionProfile TransmissionProfile)? lastDetectionContext;

    private DetectionMode SelectedDetectionMode =>
        (DetectionMode)Math.Max(0, ReceiverDetectionMode?.SelectedIndex ?? 0);

    private SymbolWindow SelectedCentralWindow => SymbolWindows.FromSelection(ReceiverCentralWindow?.SelectedIndex ?? 0);

    private static string? CaptureIdentity(string? deviceId, string? format) =>
        string.IsNullOrEmpty(deviceId) ? null : $"{deviceId}\n{format}";

    private static CalibrationOrigin RecordingOrigin(SelectedAudioRecording? recording) =>
        recording?.Audio.GetMetrics().StopReason == CaptureStopReason.Imported
            ? CalibrationOrigin.Wav : CalibrationOrigin.Microphone;

    private static string OriginLabel(CalibrationOrigin origin) => origin switch
    {
        CalibrationOrigin.Microphone => "Micrófono",
        CalibrationOrigin.Wav => "WAV importado",
        _ => "Simulación digital"
    };

    private static string DetectionLabel(DetectionMode mode) => mode switch
    {
        DetectionMode.AdaptiveNoise => "Adaptativo de ruido",
        DetectionMode.AdaptiveFull => "Adaptativo completo",
        _ => "Detector fijo"
    };

    private DetectionSettings SelectedRecordingDetection(SelectedAudioRecording? recording) =>
        new(SelectedDetectionMode, WavConfirmationPending(recording) ? null : appliedCalibration, RecordingOrigin(recording),
            CaptureIdentity(recording?.DeviceId, recording?.FormatDescription), SelectedCentralWindow, SelectedReceiveTiming.Profile);

    private RecordedReceptionSettings SnapshotRecordedReception(SelectedAudioRecording? recording)
    {
        bool bfsk = IsBfskReceive;
        bool hamming = UseHammingReceiveCheckBox.IsChecked == true;
        var preset = ReceivePresetCombo.SelectedItem as string;
        bool wavUnconfirmed = WavConfirmationPending(recording);
        return new(bfsk, bfsk ? FdmSynchronizationCriterion.Reference : SelectedFdmCriterion,
            SelectedRecordingDetection(recording), hamming, hamming && RecoverReceiveErasuresCheckBox.IsChecked == true,
            wavUnconfirmed, bfsk ? null : preset, wavUnconfirmed ? appliedCalibration?.Id : null);
    }

    private bool WavConfirmationPending(SelectedAudioRecording? recording) =>
        SelectedDetectionMode != DetectionMode.Fixed && appliedCalibration?.Origin == CalibrationOrigin.Wav &&
        RecordingOrigin(recording) == CalibrationOrigin.Wav && ReceiverWavCalibrationConfirmed?.IsChecked != true;

    private bool DetectorSelectionAvailable => !closing && !captureBusy && !capture.IsRecording && !analyzing &&
        continuousListening is null;

    private void ReceiverDetectionMode_Changed(object sender, SelectionChangedEventArgs e) =>
        RefreshDetectorControls();
    private void ReceiverWavCalibration_Changed(object sender, RoutedEventArgs e) => RefreshDetectorControls();

    private void RefreshDetectorControls()
    {
        if (closing || ReceiverDetectionMode is null || ReceiverDetectionDetail is null) return;
        ReceiverDetectionMode.IsEnabled = DetectorSelectionAvailable;
        ReceiverCentralWindow.IsEnabled = DetectorSelectionAvailable;
        RefreshReceivePreset();
        RefreshReceiveTimingControls();
        UpdateCalibrationApplyButtons();

        var recording = audioSelection.Current;
        var session = continuousListening;
        var snapshot = historicalDetection ?? (capture.IsRecording ? liveReception?.Settings : null);
        bool wavPending = session is null && WavConfirmationPending(recording);
        ReceiverWavCalibrationConfirmed.Visibility = session is null && RecordingOrigin(recording) == CalibrationOrigin.Wav &&
            appliedCalibration?.Origin == CalibrationOrigin.Wav && SelectedDetectionMode != DetectionMode.Fixed
                ? Visibility.Visible : Visibility.Collapsed;
        ReceiverWavCalibrationConfirmed.IsEnabled = DetectorSelectionAvailable;
        var context = (
            Mode: snapshot?.Mode ?? session?.DetectionMode ?? SelectedDetectionMode,
            Profile: snapshot is not null ? snapshot.Profile : session is null ? appliedCalibration : session.Profile,
            Origin: snapshot?.ReceptionOrigin ?? (session is null ? RecordingOrigin(recording) : CalibrationOrigin.Microphone),
            Device: snapshot is not null ? snapshot.DeviceId : session is null ? recording?.DeviceId : capture.DeviceId,
            CaptureFormat: session is null ? recording?.FormatDescription : capture.FormatDescription,
            Rate: session is null ? recording?.Audio.SampleRate ?? 0 : capture.SampleRate,
            Bfsk: session?.IsBfsk ?? IsBfskReceive,
            Active: session is not null || capture.IsRecording || analyzing,
            WavPending: wavPending,
            Window: snapshot?.CentralWindow ?? session?.CentralWindow ?? SelectedCentralWindow,
            TransmissionProfile: snapshot?.Timing.Profile ?? session?.TransmissionProfile ?? SelectedReceiveTiming.Profile);
        if (lastDetectionContext == context) return;
        lastDetectionContext = context;
        var settings = snapshot ?? new DetectionSettings(context.Mode, context.Profile, context.Origin,
            CaptureIdentity(context.Device, context.CaptureFormat), context.Window, context.TransmissionProfile);
        string prefix = context.Active ? "Sesión" : "Configuración";
        string status = context.WavPending ? "Detector fijo · confirmá las condiciones del WAV seleccionado."
            : context.Mode == DetectionMode.Fixed || context.Rate > 0
            ? settings.Status(context.Rate, context.Bfsk)
            : context.Profile is null ? "Sin perfil aplicado. Se utilizará modo fijo."
                : "La compatibilidad se comprobará al seleccionar audio o iniciar la captura.";
        ReceiverDetectionStatus.Text = context.WavPending ? "Detector fijo · WAV sin confirmar"
            : context.Mode == DetectionMode.Fixed || context.Rate > 0 ? status
            : context.Profile is null ? "Detector fijo · sin perfil" : $"Solicitado · {DetectionLabel(context.Mode)}";
        ReceiverDetectionStatus.ToolTip = $"{prefix} · {settings.Timing.Label} · ventana de {settings.Timing.WindowMilliseconds(context.Window)} ms · {status}\nReceptor → Inspector → Opciones";
        ReceiverDetectionDetail.Text = context.Mode != DetectionMode.Fixed && !context.WavPending &&
            (context.Profile is null || context.Rate > 0 && settings.CalibrationIssue(context.Rate, context.Bfsk) is not null)
            ? $"{status} Podés medir o revisar la referencia en Calibración."
            : status;
    }

    private bool HasUsableNoise => calibrationCandidate?.Carriers.Chunk(2)
        .Any(pair => pair.Length == 2 && (pair.All(c => c.Full.IsUsable) || pair.All(c => c.Central.IsUsable))) == true;

    private bool HasUsableTones => calibrationCandidate?.Carriers.Chunk(2)
        .Any(pair => pair.Length == 2 && pair.All(c => c.PowerGain.HasValue) &&
            (pair.All(c => c.Full.IsUsable) || pair.All(c => c.Central.IsUsable))) == true;

    private void UpdateCalibrationApplyButtons()
    {
        if (CalibrationApplyFullButton is null) return;
        bool enabled = DetectorSelectionAvailable && !calibrationBusy && !calibrationEmitting &&
            (calibrationCandidate?.Origin != CalibrationOrigin.Microphone || calibrationCandidate.DeviceId is not null);
        CalibrationApplyNoiseButton.IsEnabled = enabled && HasUsableNoise;
        CalibrationApplyFullButton.IsEnabled = enabled && HasUsableTones;
        RefreshCalibrationFileButtons();
    }

    private void CalibrationApplyNoise_Click(object sender, RoutedEventArgs e) => ApplyCalibration(DetectionMode.AdaptiveNoise);
    private void CalibrationApplyFull_Click(object sender, RoutedEventArgs e) => ApplyCalibration(DetectionMode.AdaptiveFull);

    private void ApplyCalibration(DetectionMode mode)
    {
        if (calibrationCandidate is not { } candidate || !DetectorSelectionAvailable || calibrationBusy || calibrationEmitting ||
            candidate.Origin == CalibrationOrigin.Microphone && candidate.DeviceId is null ||
            (mode == DetectionMode.AdaptiveFull ? !HasUsableTones : !HasUsableNoise)) return;
        if (!ReferenceEquals(appliedCalibration, candidate)) ReceiverWavCalibrationConfirmed.IsChecked = false;
        appliedCalibration = candidate;
        if (candidate.Mode == CalibrationMode.Fdm) ReceiveTimingCombo.SelectedIndex = (int)candidate.Timing.Profile;
        ReceiverCentralWindow.SelectedIndex = SymbolWindows.SelectionIndex(candidate.CentralWindow);
        ReceiverDetectionMode.SelectedIndex = (int)mode;
        ShowCalibrationCandidate(candidate);
        RefreshDetectorControls();
    }

    private void ShowCalibrationCandidate(AcousticCalibrationProfile? candidate)
    {
        calibrationCandidate = candidate;
        if (CalibrationProfileRows is null) return;
        CalibrationProfileRows.Children.Clear();
        CalibrationProfileDetail.Visibility = candidate is null ? Visibility.Collapsed : Visibility.Visible;
        string applied = appliedCalibration is null ? "" : ReferenceEquals(candidate, appliedCalibration)
            ? " · Perfil seleccionado para los modos adaptativos."
            : " · El receptor conserva el perfil aplicado previamente.";
        CalibrationProfileText.Text = candidate is null ? "Medí el ruido para preparar un perfil." + applied
            : $"{OriginLabel(candidate.Origin)} · {candidate.Timing.Label} · {candidate.SampleRate:N0} Hz · ruido {candidate.NoiseLevel.DurationSeconds:0.##} s · " +
              (!HasUsableNoise ? "sin pares con ruido utilizable" : HasUsableTones ? "respuesta disponible" : "ruido disponible") + applied;
        if (candidate?.Origin == CalibrationOrigin.Wav)
            CalibrationProfileText.Text += "\nConfirmá en Receptor → Opciones las condiciones de cada WAV.";
        if (candidate?.Origin == CalibrationOrigin.Microphone && candidate.DeviceId is null)
            CalibrationProfileText.Text += "\nWindows no informó la identidad del micrófono.";
        if (!string.IsNullOrWhiteSpace(candidate?.DeclaredConditions))
            CalibrationProfileText.Text += $"\nCondiciones declaradas del perfil · {candidate.DeclaredConditions}";
        if (candidate is not null)
        {
            foreach (var carrier in candidate.Carriers)
            {
                bool channelA = carrier.Frequency < FdmToneMixer.ChannelBBit0Frequency;
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                row.Children.Add(new TextBlock
                {
                    Text = $"Canal {(channelA ? "A" : "B")} · {carrier.Frequency:0} Hz",
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource(channelA ? "ChannelABrush" : "ChannelBBrush")
                });
                void Add(string value) => row.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                void AddNoise(int milliseconds, CarrierNoise noise, double? threshold)
                {
                    if (noise.ValidWindows > 0)
                    {
                        Add($"{milliseconds} ms · mediana {noise.Median:G4} · percentil superior {noise.UpperPercentile:G4} · umbral {threshold?.ToString("G4") ?? "—"}");
                        Add($"{noise.ValidWindows}/{noise.WindowCount} ventanas válidas · dispersión MAD {noise.MedianAbsoluteDeviation:G4} · {noise.Status}");
                    }
                    else Add($"{milliseconds} ms · sin ventanas válidas · {noise.Status}");
                }
                AddNoise((int)(candidate.Timing.SymbolSeconds * 1000), carrier.Full, carrier.FullThreshold);
                AddNoise(candidate.Timing.WindowMilliseconds(candidate.CentralWindow), carrier.Central, carrier.CentralThreshold);
                if (carrier.Tone is { } tone)
                {
                    Add($"Tono · energía {tone.ObservedEnergy:G4} · útil estimada {tone.UsefulEnergy:G4} · respuesta {tone.RelativeResponse:G4}");
                    Add(carrier.PowerGain is double gain ? $"Ganancia normalizada {gain:G4} · compensación ×{1 / gain:G4} · {tone.Status}"
                        : tone.IsUsable ? $"{tone.Status} Sin compensación válida en el par." : $"Respuesta inválida · {tone.Status}");
                }
                else Add(candidate.ToneLevel is null ? "Respuesta del tono pendiente." : "Sin respuesta de tono utilizable.");
                CalibrationProfileRows.Children.Add(row);
            }
        }
        UpdateCalibrationApplyButtons();
    }
}
