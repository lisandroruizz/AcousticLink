using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;
using Microsoft.Win32;
using Polyline = System.Windows.Shapes.Polyline;

namespace AcousticLink.App;

public partial class AcousticSimulationView : UserControl
{
    private CancellationToken windowLifetime;
    private CancellationTokenSource? operation;
    private AcousticNoiseRecording? background;
    private string? importedScenario;
    private AcousticSimulationSeries? currentSeries;
    private SignalPreview? preview;

    private sealed record TrialChoice(string Label, AcousticSimulationTrial Trial);

    private sealed record SignalPreview(AcousticSimulationTrial Selection, AcousticSimulationRun Run,
        WaveformBucket[] OriginalWave, WaveformBucket[] DegradedWave,
        IReadOnlyList<SpectrumPoint> OriginalSpectrum, IReadOnlyList<SpectrumPoint> DegradedSpectrum)
    {
        public static SignalPreview Create(AcousticSimulationRun run, CancellationToken token,
            AcousticSimulationTrial? selection = null)
        {
            token.ThrowIfCancellationRequested();
            int rate = run.Trial.SampleRate;
            return new(selection ?? run.Trial, run, WaveformView.Reduce(run.Original), WaveformView.Reduce(run.Degraded),
                ComparisonExperiment.Spectrum(run.Original, rate, token),
                ComparisonExperiment.Spectrum(run.Degraded, rate, token));
        }
    }

    public AcousticSimulationView()
    {
        InitializeComponent();
        Preset.ItemsSource = AcousticScenarioPresets.All;
        Profile.ItemsSource = FdmAmplitudeProfiles.All;
        ResetSettings();
        InitializeTransmissionPresets();
    }

    internal void AttachWindowLifetime(CancellationToken token) => windowLifetime = token;

    private bool IsFdm => Mode.SelectedIndex == 1;
    private TransmissionTiming Timing => TransmissionTiming.For(IsFdm && SimulationTimingCombo?.SelectedIndex == 1
        ? TransmissionProfile.Robust : TransmissionProfile.Standard);
    private AcousticSimulationTrial? SelectedTrial => (TrialSelector.SelectedItem as TrialChoice)?.Trial;

    private void ResetSettings()
    {
        updatingPreset = true;
        Mode.SelectedIndex = 1;
        wasFdm = true;
        bfskOptions = fdmOptions = default;
        Profile.SelectedIndex = 0;
        MessageA.Text = "Hola";
        MessageB.Text = "Mundo";
        Hamming.IsChecked = Recover.IsChecked = false;
        FdmCriterion.SelectedIndex = 0;
        SimulationDetectionMode.SelectedIndex = 0;
        SimulationCentralWindow.SelectedIndex = 0;
        SimulationTimingCombo.SelectedIndex = 0;
        SimulationPresetCombo.SelectedIndex = presetReady ? 0 : -1;
        Seed.Text = "42";
        Repetitions.Text = "3";
        Sweep.SelectedIndex = 0;
        background = null;
        NoiseWavStatus.Text = "Sin WAV seleccionado.";
        Preset.SelectedIndex = 0;
        ApplyPreset();
        updatingPreset = false;
        RefreshTransmissionPreset();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        ResetSettings();
        ClearResults();
        Status.Text = "Parámetros restablecidos.";
    }

    private void Preset_Changed(object sender, SelectionChangedEventArgs e) => ApplyPreset();

    private void ApplyPreset()
    {
        if (Preset.SelectedIndex < 0 || Attenuation is null) return;
        var preset = AcousticScenarioPresets.All[Preset.SelectedIndex];
        importedScenario = null;
        ScenarioHint.Text = preset.Name == "Aula simulada"
            ? "Hipótesis configurable de aula. Los parámetros se eligieron para experimentación digital."
            : "Podés ajustar los valores del escenario antes de ejecutar.";
        ApplyChannel(preset.Channel);
    }

    private void ApplyChannel(AcousticChannelConfiguration channel)
    {
        Attenuation.Text = Number(channel.AttenuationDb);
        NoiseKind.SelectedIndex = (int)channel.NoiseKind;
        NoiseLevel.SelectedIndex = (int)channel.NoiseLevel;
        Snr.Text = Number(channel.TargetSnrDb);
        NoiseRms.Text = Number(channel.FixedNoiseRms);
        BandA.Text = Number(channel.BandAAttenuationDb);
        BandB.Text = Number(channel.BandBAttenuationDb);
        Leading.Text = Number(channel.LeadingMs);
        Offset.Text = Number(channel.OffsetMs);
        Trailing.Text = Number(channel.TrailingMs);
        Reflections.Text = string.Join(Environment.NewLine, channel.Reflections.Select(r => Line(r.DelayMs, r.Gain)));
        Tones.Text = string.Join(Environment.NewLine, channel.Tones.Select(t =>
            Line(t.Hertz, t.Amplitude, t.PhaseDegrees, t.StartMs, t.DurationMs)));
        ImpulseCount.Text = (channel.Impulses?.Count ?? 0).ToString(CultureInfo.CurrentCulture);
        ImpulseAmplitude.Text = Number(channel.Impulses?.Amplitude ?? 0.2);
        ImpulseDuration.Text = Number(channel.Impulses?.DurationMs ?? 5);
        ImpulsePlacement.SelectedIndex = (int)(channel.Impulses?.Placement ?? AcousticImpulsePlacement.Random);
        ClipLimitInput.Text = channel.ClipLimit is double clip ? Number(clip) : "";
        UpdateNoiseFields();
    }

    private void Transmission_Changed(object sender, RoutedEventArgs e)
    {
        if (FdmFields is null || Recover is null) return;
        if (ReferenceEquals(sender, Mode)) RestoreModalityOptions();
        FdmFields.Visibility = IsFdm ? Visibility.Visible : Visibility.Collapsed;
        Recover.IsEnabled = Hamming.IsChecked == true;
        if (SimulationTimingCombo is null) return;
        SimulationTimingCombo.IsEnabled = IsFdm;
        SimulationWindow60.Content = $"60 % · {Timing.WindowMilliseconds(SymbolWindow.Central60)} ms";
        SimulationWindow40.Content = $"40 % · {Timing.WindowMilliseconds(SymbolWindow.Central40)} ms";
        SimulationWindow80.Content = $"80 % · {Timing.WindowMilliseconds(SymbolWindow.Central80)} ms";
    }

    private void Noise_Changed(object sender, SelectionChangedEventArgs e) => UpdateNoiseFields();

    private void UpdateNoiseFields()
    {
        if (RmsField is null || NoiseLevel is null) return;
        NoiseFields.Visibility = NoiseKind.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool wav = NoiseKind.SelectedIndex == (int)AcousticNoiseKind.Wav;
        ChooseWavButton.Visibility = NoiseWavStatus.Visibility = wav ? Visibility.Visible : Visibility.Collapsed;
        bool fixedRms = NoiseLevel.SelectedIndex == (int)AcousticNoiseLevel.FixedRms;
        RmsField.Visibility = fixedRms ? Visibility.Visible : Visibility.Collapsed;
        SnrField.Visibility = fixedRms ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Sweep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SweepHint is null) return;
        SweepHint.Text = (AcousticSweep)Sweep.SelectedIndex switch
        {
            AcousticSweep.Snr => "30, 20, 15, 10, 5, 0, −5 y −10 dB. Si el ruido está desactivado, usa ruido blanco.",
            AcousticSweep.Attenuation => "0, 6, 12, 20, 30 y 40 dB. Usá RMS fijo o desactivá el ruido.",
            AcousticSweep.Profile => "Seleccioná FDM y ruido de RMS fijo para comparar amplitudes con el mismo fondo.",
            _ => "Cada repetición usa una semilla derivada de la semilla base."
        };
    }

    private async void ChooseWav_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Audio WAV (*.wav)|*.wav", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await DuringOperationAsync("Leyendo WAV de ruido…", async token =>
        {
            var recording = await Task.Run(() => AcousticNoiseRecording.LoadWav(dialog.FileName, token), token);
            token.ThrowIfCancellationRequested();
            background = recording;
            NoiseWavStatus.Text = $"WAV de ruido: {Path.GetFileName(dialog.FileName)}";
            Status.Text = "WAV de ruido listo.";
        });
    }

    private const string ConfigurationFilter = "Configuración JSON (*.json)|*.json";

    private async void LoadConfiguration_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = ConfigurationFilter, CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var selectedBackground = background;
        await DuringOperationAsync("Leyendo configuración…", async token =>
        {
            var request = await Task.Run(() => AcousticSimulationExport.LoadConfiguration(dialog.FileName, selectedBackground), token);
            token.ThrowIfCancellationRequested();
            if (request.NoTransmissionSeconds is not null)
                throw new InvalidDataException("El JSON describe un control sin transmisión. Se puede ejecutar mediante la API experimental.");
            if (request.Channel.CarrierAttenuation is not null || request.CalibrationChannel is not null)
                throw new InvalidDataException("El JSON usa atenuación por portadora o condiciones separadas de calibración. Se puede ejecutar mediante la API experimental.");
            Preset.SelectedIndex = AcousticScenarioPresets.All.Count - 1;
            importedScenario = request.Scenario;
            ScenarioHint.Text = $"Configuración importada · {request.Scenario}";
            ApplyImportedTransmission(request);
            Seed.Text = request.Seed.ToString(CultureInfo.CurrentCulture);
            Repetitions.Text = "1";
            Sweep.SelectedIndex = 0;
            ApplyChannel(request.Channel);
            ClearResults();
            Status.Text = "Configuración importada.";
        });
    }

    private AcousticSimulationRequest ReadRequest()
    {
        var noise = (AcousticNoiseKind)NoiseKind.SelectedIndex;
        var level = (AcousticNoiseLevel)NoiseLevel.SelectedIndex;
        if (noise == AcousticNoiseKind.Wav && background is null)
            throw new ArgumentException("Elegí el WAV que se usará como ruido de fondo.");
        int count = Integer(ImpulseCount, "cantidad de impulsos");
        var channel = new AcousticChannelConfiguration
        {
            AttenuationDb = Value(Attenuation, "atenuación"),
            NoiseKind = noise,
            NoiseLevel = level,
            TargetSnrDb = noise != AcousticNoiseKind.None && level == AcousticNoiseLevel.TargetSnr ? Value(Snr, "SNR objetivo") : 20,
            FixedNoiseRms = noise != AcousticNoiseKind.None && level == AcousticNoiseLevel.FixedRms ? Value(NoiseRms, "RMS fijo") : 0.02,
            BandAAttenuationDb = Value(BandA, "atenuación de banda A"),
            BandBAttenuationDb = Value(BandB, "atenuación de banda B"),
            LeadingMs = Value(Leading, "silencio inicial"),
            OffsetMs = Value(Offset, "desplazamiento"),
            TrailingMs = Value(Trailing, "silencio final"),
            Reflections = ReadRows(Reflections, 2, "reflexiones").Select(v => new AcousticReflection(v[0], v[1])).ToArray(),
            Tones = ReadRows(Tones, 5, "tonos").Select(v => new AcousticTone(v[0], v[1], v[2], v[3], v[4])).ToArray(),
            Impulses = count == 0 ? null : new AcousticImpulses(count, Value(ImpulseAmplitude, "amplitud de impulsos"),
                Value(ImpulseDuration, "duración de impulsos"), (AcousticImpulsePlacement)ImpulsePlacement.SelectedIndex),
            ClipLimit = string.IsNullOrWhiteSpace(ClipLimitInput.Text) ? null : Value(ClipLimitInput, "límite de saturación")
        };
        bool hamming = Hamming.IsChecked == true;
        return new(importedScenario ?? AcousticScenarioPresets.All[Preset.SelectedIndex].Name, IsFdm ? ExperimentMode.Fdm : ExperimentMode.Bfsk,
            MessageA.Text, IsFdm ? MessageB.Text : "", hamming, hamming && Recover.IsChecked == true,
            IsFdm ? ((FdmAmplitudeSetting)Profile.SelectedItem).Profile : FdmAmplitudeProfile.Original,
            channel, Integer(Seed, "semilla base"))
        {
            StrictFdm = IsFdm && FdmCriterion.SelectedIndex == 3,
            SoftFdm = IsFdm && FdmCriterion.SelectedIndex == 1,
            AdvancedFdm = IsFdm && FdmCriterion.SelectedIndex == 4,
            DetectionMode = SimulationDetectionMode.SelectedIndex is 1 or 2
                ? (DetectionMode)SimulationDetectionMode.SelectedIndex : DetectionMode.Fixed,
            CentralWindow = SymbolWindows.FromSelection(SimulationCentralWindow.SelectedIndex),
            TransmissionProfile = Timing.Profile,
            RequestedPreset = IsFdm ? SimulationPresetCombo.SelectedItem as string : null,
            Background = noise == AcousticNoiseKind.Wav ? background : null
        };
    }

    private static int Integer(TextBox field, string name) => int.TryParse(field.Text, out int value)
        ? value : throw new ArgumentException($"Ingresá un número entero para {name}.");
    private static double Value(TextBox field, string name) => Value(field.Text, name);
    private static double Value(string text, string name)
    {
        if ((double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) ||
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value))
            return value;
        throw new ArgumentException($"Ingresá un número válido para {name}.");
    }

    private static IEnumerable<double[]> ReadRows(TextBox field, int count, string name)
    {
        string[] lines = field.Text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var values = lines[i].Split('|', StringSplitOptions.TrimEntries);
            if (values.Length != count)
                throw new ArgumentException($"Revisá la línea {i + 1} de {name}. Ingresá {count} valores separados por |.");
            yield return values.Select(v => Value(v, $"{name}, línea {i + 1}")).ToArray();
        }
    }

    private static string Number(double value) => value.ToString("G", CultureInfo.CurrentCulture);
    private static string Line(params double[] values) => string.Join(" | ", values.Select(Number));

    private async void Run_Click(object sender, RoutedEventArgs e) => await RunAsync(single: true);
    private async void Series_Click(object sender, RoutedEventArgs e) => await RunAsync(single: false);
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        operation?.Cancel();
        CancelButton.IsEnabled = false;
        Status.Text = "Cancelando…";
    }

    private async Task RunAsync(bool single)
    {
        if (operation is not null) return;
        AcousticSimulationRequest request;
        int repeats;
        try
        {
            request = ReadRequest();
            repeats = single ? 1 : Integer(Repetitions, "repeticiones por valor");
        }
        catch (ArgumentException ex)
        {
            Status.Text = ex.Message;
            return;
        }
        var sweep = single ? AcousticSweep.None : (AcousticSweep)Sweep.SelectedIndex;
        bool compareAdvanced = IsFdm && FdmCriterion.SelectedIndex == 5;
        bool compare = IsFdm && (compareAdvanced || FdmCriterion.SelectedIndex == 2);
        bool compareDetection = SimulationDetectionMode.SelectedIndex == 3;
        if (compare && compareDetection)
        {
            Status.Text = "Elegí un solo criterio FDM para comparar los detectores.";
            return;
        }
        if (request.Channel.NoiseKind == AcousticNoiseKind.Wav && (compareDetection || request.DetectionMode != DetectionMode.Fixed))
        {
            Status.Text = "Para calibrar en simulación, elegí ruido sintético o desactivá el ruido continuo.";
            return;
        }
        ClearResults();
        await DuringOperationAsync("Preparando simulación…", async token =>
        {
            var progress = new Progress<(int Completed, int Total)>(value =>
            {
                if (token.IsCancellationRequested || operation?.Token != token) return;
                RunProgress.Maximum = value.Total;
                RunProgress.Value = value.Completed;
                Status.Text = $"Ensayos completados: {value.Completed}/{value.Total}.";
            });
            var result = await Task.Run(() =>
            {
                var selection = AcousticSimulationExperiment.RunSeries(request, repeats, sweep, progress, token,
                    compare, compareAdvanced, compareDetectionModes: compareDetection);
                return (Series: selection, Preview: SignalPreview.Create(selection.First, token));
            }, token);
            token.ThrowIfCancellationRequested();
            currentSeries = result.Series;
            preview = result.Preview;
            TrialSelector.ItemsSource = result.Series.Trials.Select(t => new TrialChoice(TrialLabel(t), t)).ToArray();
            TrialSelector.SelectedIndex = 0;
            GroupSelector.ItemsSource = result.Series.Groups;
            GroupSelector.SelectedIndex = 0;
            ResultsIntro.Visibility = Visibility.Collapsed;
            ResultsControls.Visibility = Visibility.Visible;
            AggregateSection.Visibility = Visibility.Visible;
            AggregateSection.IsExpanded = !single || compare || compareDetection;
            Status.Text = $"Ensayos completados: {result.Series.Trials.Count}.";
            ResultsScroll.ScrollToTop();
        }, measuredProgress: true);
    }

    private async Task DuringOperationAsync(string message, Func<CancellationToken, Task> work, bool cancellable = true,
        bool measuredProgress = false)
    {
        if (operation is not null || windowLifetime.IsCancellationRequested) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(windowLifetime);
        operation = cancellation;
        SetBusy(true, cancellable);
        RunProgress.IsIndeterminate = !measuredProgress;
        Status.Text = message;
        try
        {
            await work(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            if (!windowLifetime.IsCancellationRequested) Status.Text = "Operación cancelada.";
        }
        catch (Exception ex)
        {
            if (!windowLifetime.IsCancellationRequested) Status.Text = $"No se pudo completar la operación. {ex.Message}";
        }
        finally
        {
            operation = null;
            if (!windowLifetime.IsCancellationRequested) SetBusy(false);
        }
    }

    private void SetBusy(bool busy, bool cancellable = true)
    {
        Settings.IsEnabled = RunButton.IsEnabled = SeriesButton.IsEnabled = ResetButton.IsEnabled =
            TrialSelector.IsEnabled = CsvButton.IsEnabled = SaveConfigurationButton.IsEnabled = InspectButton.IsEnabled =
            SaveOriginalButton.IsEnabled = SaveDegradedButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy && cancellable;
        RunProgress.Visibility = busy && cancellable ? Visibility.Visible : Visibility.Collapsed;
        RunProgress.Value = 0;
    }

    private void ClearResults()
    {
        currentSeries = null;
        preview = null;
        TrialSelector.ItemsSource = null;
        GroupSelector.ItemsSource = null;
        ResultsIntro.Visibility = Visibility.Visible;
        ResultsControls.Visibility = AggregateSection.Visibility = SignalSection.Visibility = Visibility.Collapsed;
        ReceptionRows.Children.Clear();
        ClearSignals();
    }

    private static string TrialLabel(AcousticSimulationTrial trial)
    {
        var request = trial.Request;
        var c = request.Channel;
        string noise = c.NoiseKind == AcousticNoiseKind.None ? "sin ruido continuo" :
            c.NoiseLevel == AcousticNoiseLevel.TargetSnr ? $"SNR {c.TargetSnrDb:0.##} dB" : $"RMS {c.FixedNoiseRms:0.####}";
        string profile = request.Mode == ExperimentMode.Fdm ? $" · {FdmAmplitudeProfiles.Get(request.Profile).Name}" : "";
        string criterion = request.Mode != ExperimentMode.Fdm ? "" : request.StrictFdm ? " · estricto"
            : $" · {FdmSynchronizationPresentation.CriterionLabel(request.FdmCriterion)}";
        return $"{trial.Id}{criterion} · {DetectorLabel(request.DetectionMode)} · semilla {request.Seed} · atenuación {c.AttenuationDb:0.##} dB · {noise}{profile}";
    }

    private static string DetectorLabel(DetectionMode mode) => mode switch
    {
        DetectionMode.AdaptiveNoise => "Adaptativo de ruido",
        DetectionMode.AdaptiveFull => "Adaptativo completo",
        _ => "Detector fijo"
    };

    private void Trial_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ReceptionRows is null) return;
        ReceptionRows.Children.Clear();
        if (SelectedTrial is not { } trial) return;
        var m = trial.Channel;
        var r = trial.Request;
        string snr = m.ActualSnrDb is double db ? $"{db:0.##} dB" : "no definida";
        string protection = r.Hamming ? r.RecoverErasures ? "Hamming con recuperación de borrados" : "Hamming" : "sin Hamming";
        int valid = trial.Channels.Count(c => c.Valid);
        int channels = trial.Channels.Count;
        TrialOutcome.Text = $"{valid}/{channels} mensajes validados · " +
            (trial.Ambiguous ? "búsqueda ambigua" : $"{trial.Channels.Count(c => c.Reception.HeaderValid)}/{channels} canales sincronizados");
        TrialOutcome.Foreground = (Brush)FindResource(valid == channels ? "SuccessBrush" : "WarningBrush");
        string syncMode = r.Mode != ExperimentMode.Fdm ? "" : r.StrictFdm ? " · preámbulo estricto" :
            r.SoftFdm ? " · criterio blando experimental" : r.AdvancedFdm ? " · Avanzado por correlación" : " · criterio de referencia";
        string noise = r.Channel.NoiseKind switch
        {
            AcousticNoiseKind.White => "Ruido blanco",
            AcousticNoiseKind.Murmur => "Murmullo sintético",
            AcousticNoiseKind.Wav => "Ruido WAV",
            _ => "Sin ruido continuo"
        };
        string target = r.Channel.NoiseKind == AcousticNoiseKind.None ? "" :
            r.Channel.NoiseLevel == AcousticNoiseLevel.TargetSnr ? $" · SNR objetivo {r.Channel.TargetSnrDb:0.##} dB" :
            $" · RMS de ruido objetivo {r.Channel.FixedNoiseRms:G4}";
        var timing = TransmissionTiming.For(r.TransmissionProfile);
        int centralMs = timing.WindowMilliseconds(r.CentralWindow);
        int symbolMs = (int)(timing.SymbolSeconds * 1000);
        var matchedPreset = AcousticLink.App.Configuration.FdmPresets.At(PresetIndex(r));
        string combination = r.Mode != ExperimentMode.Fdm ? "" : matchedPreset is null
            ? " · combinación personalizada" : $" · combinación equivalente a {matchedPreset.Name}";
        TrialInfo.Text = $"Escenario base: {r.Scenario} · {r.Mode.ToString().ToUpperInvariant()}{combination} · {timing.Label} · {protection}{syncMode} · {DetectorLabel(r.DetectionMode)} · ventana {centralMs} ms\n" +
            $"{noise}{target} · SNR digital obtenida {snr}";
        TrialDetails.Text =
            $"{trial.SampleRate:N0} Hz · símbolo {symbolMs} ms · emisión {m.OriginalSeconds:0.###} s · observación {m.ObservedSeconds:0.###} s\n" +
            $"RMS original {m.OriginalRms:G4} · degradado {m.ObservedRms:G4}\n" +
            $"RMS de señal lineal {m.SignalRms:G4} · ruido continuo {m.NoiseRms:G4}\n" +
            $"Potencia de señal {m.SignalPower:G4} · ruido continuo {m.NoisePower:G4}\n" +
            $"Pico original {m.OriginalPeak:G4} · antes del recorte {m.PeakBeforeClip:G4} · después {m.PeakAfterClip:G4}\n" +
            $"Recorte: {m.ClippedSamples:N0} muestras ({m.ClippedPercent:0.###} %)";
        if (r.Mode == ExperimentMode.Fdm)
            TrialDetails.Text += $"\nPosiciones con marcador exacto: {trial.ExactMarkerPositions?.ToString() ?? "no disponibles"}" +
                $" · posiciones aceptadas: {trial.AcceptedPositions?.ToString() ?? "no disponibles"}";
        if (trial.HeaderSearch?.Acquisition is { } search)
            TrialDetails.Text += "\n" + FdmSynchronizationPresentation.SearchLabel(search, trial.SampleRate);
        if (!r.AdvancedFdm && trial.Ranking is { } ranking)
            TrialDetails.Text += $"\nContraste de alineación {ranking.ConventionalScore:0.0000} · soporte medio de borrados {ranking.MeanErasureSupport?.ToString("0.000") ?? "no disponible"} ({ranking.SupportedErasures})" +
                $" · ajuste blando {(ranking.SelectedStartSample - ranking.ReferenceStartSample) * 1000.0 / trial.SampleRate:0.###} ms";
        if (trial.Calibration is { } calibration)
        {
            TrialDetails.Text += $"\nCalibración digital · semillas ruido {calibration.NoiseSeed}, tonos {calibration.ToneSeed}" +
                $" · RMS ambiental configurado {calibration.EnvironmentalNoiseRms:G4} · {calibration.Elapsed.TotalMilliseconds:0.0} ms\n" +
                trial.DetectionStatus;
            foreach (var carrier in calibration.Profile.Carriers)
                TrialDetails.Text += $"\n{carrier.Frequency:0} Hz · ruido {symbolMs}/{centralMs} ms {carrier.Full.Median:G4}/{carrier.Central.Median:G4}" +
                    $" · umbral {symbolMs}/{centralMs} ms {carrier.FullThreshold?.ToString("G4") ?? "—"}/{carrier.CentralThreshold?.ToString("G4") ?? "—"}" +
                    $" · respuesta {carrier.Tone?.RelativeResponse.ToString("G4") ?? "—"} · {carrier.Central.Status}";
        }
        foreach (var channel in trial.Channels)
        {
            var panel = new StackPanel();
            var title = new TextBlock
            {
                Text = $"CANAL {channel.Name}",
                Style = (Style)FindResource("SignalStudioHeading"),
                Foreground = (Brush)FindResource(channel.Name == "A" ? "ChannelABrush" : "ChannelBBrush")
            };
            panel.Children.Add(title);
            var reception = channel.Reception;
            var stats = channel.Measurement;
            string crc = reception.CrcValid is true ? "válido" : reception.CrcValid is false ? "inválido" : "sin comprobar";
            string match = channel.MatchesReference switch
            {
                true => "coincide con la referencia",
                false => "difiere de la referencia",
                _ => "sin comparación"
            };
            AddDetail(panel, ReceptionView.MessageStatus(reception), ReceptionView.MessageColor(reception), 15);
            if (trial.HeaderSearch?.Acquisition is { } acquisition)
                AddDetail(panel, FdmSynchronizationPresentation.ChannelLabel(acquisition, channel.Name == "A", trial.SampleRate));
            else
                AddDetail(panel, $"Inicio estimado: {(channel.StartSeconds is double start ? $"{start:0.###} s" : "no disponible")}" +
                    $" · borrados de preámbulo: {channel.PreambleErasures?.ToString() ?? "no disponible"}");
            AddDetail(panel, $"CRC {crc} · texto «{reception.Text ?? "sin texto"}» · {match}");
            AddDetail(panel, DescribeBits(r.Hamming ? "Antes de Hamming" : "Bloque recibido", stats?.Before));
            if (r.Hamming)
            {
                AddDetail(panel, DescribeBits("Después de Hamming", stats?.After));
                if (stats?.Hamming is { } hamming)
                    AddDetail(panel, $"Inversiones intentadas {hamming.AppliedBitFlips} · borrados recuperados {hamming.RecoveredErasures}");
            }
            AddDetail(panel, reception.Reason);
            ReceptionRows.Children.Add(new Border { Style = (Style)FindResource("SimulationSection"), Child = panel });
        }
        ClearSignals();
        if (preview is { } data && ReferenceEquals(data.Selection, trial))
            PublishSignals(data, expand: false);
    }

    private static void AddDetail(Panel parent, string text, Brush? foreground = null, double size = 13)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Margin = new Thickness(0, 3, 0, 0) };
        if (foreground is not null) block.Foreground = foreground;
        parent.Children.Add(block);
    }

    private static string DescribeBits(string phase, BitComparison? metrics) => metrics is null
        ? $"{phase} · BER y cobertura no disponibles"
        : $"{phase} · BER {Ratio(metrics.IncorrectBits, metrics.ComparedBits)} · cobertura {Ratio(metrics.ComparedBits, metrics.ExpectedCount)}" +
          $" · inconclusos {metrics.InconclusiveBits} · faltantes {metrics.MissingBits}";

    private static string Ratio(int numerator, int denominator) => denominator > 0
        ? $"{numerator}/{denominator} ({numerator / (double)denominator:P1})"
        : "no disponible";

    private void Group_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (AggregateText is null || GroupSelector.SelectedItem is not AcousticSimulationGroup group) return;
        int n = group.Count;
        var summary = new List<string>
        {
            $"A · sincronización {Ratio(group.SyncedA, n)} · CRC y UTF-8 válidos {Ratio(group.ValidA, n)}"
        };
        if (group.SyncedB is int syncedB && group.ValidB is int validB && group.BothValid is int both)
        {
            summary.Add($"B · sincronización {Ratio(syncedB, n)} · CRC y UTF-8 válidos {Ratio(validB, n)}");
            summary.Add($"Ambos válidos {Ratio(both, n)}");
        }
        summary.Add($"Al menos un canal válido {Ratio(group.AnyValid, n)}");
        summary.Add(AggregateBits("Bloque transmitido", group.Before));
        if (group.Request.Hamming) summary.Add(AggregateBits("Después de Hamming", group.After));
        AggregateText.Text = string.Join(Environment.NewLine, summary);
    }

    private static string AggregateBits(string stage, AcousticBitTotals totals) =>
        $"{stage} · BER {Ratio(totals.Errors, totals.Compared)} · cobertura alineada {Ratio(totals.Compared, totals.Expected)}" +
        $" · global {Ratio(totals.Compared, totals.ExpectedAll)} · canales sin BER: {totals.MissingBer}.";

    private void ClearSignals()
    {
        SignalSection.IsExpanded = false;
        SignalSection.Visibility = Visibility.Collapsed;
        InspectButton.Visibility = Visibility.Visible;
        OriginalWave.SetData([], 0);
        DegradedWave.SetData([], 0);
        SpectrumCanvas.Children.Clear();
    }

    private async void Inspect_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrial is not { } trial) return;
        if (preview is { } existing && ReferenceEquals(existing.Selection, trial))
        {
            PublishSignals(existing, expand: true);
            return;
        }
        await DuringOperationAsync("Reconstruyendo las señales del ensayo seleccionado…", async token =>
        {
            var result = await Task.Run(() =>
                SignalPreview.Create(AcousticSimulationExperiment.Run(trial.Request, token), token, trial), token);
            token.ThrowIfCancellationRequested();
            preview = result;
            PublishSignals(result, expand: true);
            Status.Text = "Señales digitales listas para inspección o exportación.";
        });
    }

    private void PublishSignals(SignalPreview data, bool expand)
    {
        var run = data.Run;
        double peak = Math.Max(run.Trial.Channel.OriginalPeak, run.Trial.Channel.PeakAfterClip);
        double verticalLimit = peak > 0 ? 1.1 * peak : 1;
        OriginalWave.SetData(data.OriginalWave, run.Trial.Channel.OriginalSeconds, verticalLimit: verticalLimit);
        DegradedWave.SetData(data.DegradedWave, run.Trial.Channel.ObservedSeconds, verticalLimit: verticalLimit);
        DrawSpectrum(data.OriginalSpectrum, data.DegradedSpectrum);
        SignalSection.Visibility = Visibility.Visible;
        SignalSection.IsExpanded = expand;
        if (expand) SignalSection.BringIntoView();
    }

    private void DrawSpectrum(IReadOnlyList<SpectrumPoint> original, IReadOnlyList<SpectrumPoint> degraded)
    {
        SpectrumCanvas.Children.Clear();
        if (original.Count == 0 && degraded.Count == 0)
        {
            SpectrumLabel("Espectro sin datos suficientes", 16, 16);
            return;
        }
        const double left = 33, top = 10, width = 470, height = 112;
        const double maximumHz = 4200;
        var gridBrush = (Brush)FindResource("LineBrush");
        foreach (int hz in new[] { 0, 1200, 1900, 3000, 3700, 4200 })
        {
            double x = left + width * hz / maximumHz;
            SpectrumLine(x, top, x, top + height, gridBrush);
            SpectrumLabel(hz.ToString(CultureInfo.InvariantCulture), x - 8, top + height + 3);
        }
        foreach (int db in new[] { 0, -40, -80 })
        {
            double y = top + height * -db / 80;
            SpectrumLine(left, y, left + width, y, gridBrush);
            SpectrumLabel(db.ToString(CultureInfo.InvariantCulture), 3, y - 7);
        }
        Plot(original, Brushes.DeepSkyBlue);
        Plot(degraded, Brushes.MediumPurple);

        void Plot(IReadOnlyList<SpectrumPoint> points, Brush stroke)
        {
            var line = new Polyline { Stroke = stroke, StrokeThickness = 1.5 };
            foreach (var point in points)
                line.Points.Add(new Point(left + width * point.Hertz / maximumHz,
                    top + height * Math.Clamp(-point.RelativeDb / 80, 0, 1)));
            SpectrumCanvas.Children.Add(line);
        }
    }

    private void SpectrumLine(double x1, double y1, double x2, double y2, Brush stroke) =>
        SpectrumCanvas.Children.Add(new System.Windows.Shapes.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke });

    private void SpectrumLabel(string text, double x, double y)
    {
        var label = new TextBlock { Text = text, FontSize = 11, Foreground = (Brush)FindResource("MutedBrush") };
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        SpectrumCanvas.Children.Add(label);
    }

    private async void SaveCsv_Click(object sender, RoutedEventArgs e)
    {
        if (currentSeries is not { } series) return;
        await ExportAsync("Resultados CSV (*.csv)|*.csv", "acousticlink-simulacion.csv",
            path => AcousticSimulationExport.SaveCsv(path, series));
    }

    private async void SaveConfiguration_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrial is not { } trial) return;
        await ExportAsync(ConfigurationFilter, "acousticlink-canal.json",
            path => AcousticSimulationExport.SaveConfiguration(path, trial.Request));
    }

    private async void SaveOriginal_Click(object sender, RoutedEventArgs e) => await SaveSignalAsync(original: true);
    private async void SaveDegraded_Click(object sender, RoutedEventArgs e) => await SaveSignalAsync(original: false);

    private async Task SaveSignalAsync(bool original)
    {
        if (preview is not { Run: var run } || !ReferenceEquals(preview.Selection, SelectedTrial)) return;
        await ExportAsync("Audio WAV (*.wav)|*.wav",
            original ? "acousticlink-original.wav" : "acousticlink-degradada.wav",
            path => AcousticSimulationExport.SaveWav(path, original ? run.Original : run.Degraded, run.Trial.SampleRate,
                run.Trial.Request.TransmissionProfile));
    }

    private async Task ExportAsync(string filter, string name, Action<string> export)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = name, AddExtension = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await DuringOperationAsync("Guardando archivo…", async token =>
        {
            await Task.Run(() => export(dialog.FileName), token);
            token.ThrowIfCancellationRequested();
            Status.Text = $"Se guardó {Path.GetFileName(dialog.FileName)}.";
        }, cancellable: false);
    }
}
