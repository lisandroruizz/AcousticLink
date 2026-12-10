#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AcousticLink.App;
using AcousticLink.App.Audio;
using AcousticLink.App.Configuration;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;

const int rate = 48000;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
if (!args.Contains("--solo-matriz", StringComparer.Ordinal)) CheckWorkspace();
if (!args.Contains("--solo-recorridos", StringComparer.Ordinal)) ComparePresets();

static void CheckWorkspace()
{
    Exception? failure = null;
    var thread = new Thread(() =>
    {
        try
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            var window = new MainWindow();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            T Find<T>(string name) => (T)window.FindName(name);
            object? Call(string method, params object?[] values) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, values);
            T? Field<T>(string name) where T : class => (T?)typeof(MainWindow).GetField(name, flags)!.GetValue(window);
            ToggleButton Toggle(string name) => Find<ToggleButton>(name);
            ComboBox Combo(string name) => Find<ComboBox>(name);
            var audio = Field<AudioRecordingSelection>("audioSelection")!;
            var name = Guid.NewGuid().ToString("N");
            string path = Path.Combine(Path.GetTempPath(), $"AcousticLink-RC-sintetico-{name}.wav");
            try
            {
                Combo("TransmitModeComboBox").SelectedIndex = Combo("ReceiverModeComboBox").SelectedIndex = 0;
                Find<TextBox>("FdmTextATextBox").Text = "Hola";
                var mono = Prepare();
                Require(mono.BfskFrameBits is not null && mono.Transmission is null, "Vista previa BFSK de un canal.");
                ImportPreview(mono, TransmissionProfile.Standard);
                var received = Receive();
                Require(received.ChannelA is { CrcValid: true, Text: "Hola" } && !received.ChannelB.HeaderValid,
                    "La recepción BFSK valida el mensaje, sin canal B.");
                Call("AnalyzeExperiment_Click", window, new RoutedEventArgs());
                Wait(() => Field<FdmExperimentResult>("lastExperiment") is not null);
                var monoMeasurement = Field<FdmExperimentResult>("lastExperiment")!;
                Require(monoMeasurement.Settings?.IsBfsk == true && monoMeasurement.ChannelA.Reception.Text == "Hola" &&
                    monoMeasurement.ChannelA.Before?.Coverage == 1 && monoMeasurement.ChannelB.Before is null &&
                    Find<Border>("AnalysisChannelBCard").Visibility == Visibility.Collapsed,
                    "Análisis WPF usa BFSK y mide solo A sobre la misma selección.");
                var compared = new ComparisonExperiment().AnalyzeObserved("RC-BFSK", audio.Current!.Audio.GetSamples(), rate,
                    ExperimentMode.Bfsk, ExperimentSource.ImportedWav, audio.Current.Source, "Hola", "", true, false, false, null);
                Require(compared.ValidFrames == 1 && compared.Channels[0].BerBefore == 0, "Análisis BFSK desde WAV.");
                var continuous = new ContinuousBfskReceiver(rate);
                var monoEntries = new List<ContinuousReception>();
                continuous.Received += monoEntries.Add;
                var pair = mono.Samples.ToArray().Concat(new float[192017]).Concat(mono.Samples.ToArray()).ToArray();
                for (int offset = 0; offset < pair.Length; offset += 240)
                    continuous.Append(pair.AsSpan(offset, Math.Min(240, pair.Length - offset)));
                continuous.Complete();
                continuous.Complete();
                Require(monoEntries.Count == 2 && monoEntries[0].Id != monoEntries[1].Id &&
                    monoEntries.All(item => item.Result.ChannelA is { Text: "Hola", CrcValid: true }),
                    "BFSK consecutivo con final exacto en bloques de 5 ms.");
                Console.WriteLine("BFSK · vista previa, WAV, CRC, comparación y dos tramas exactas: OK");

                Combo("TransmitModeComboBox").SelectedIndex = Combo("ReceiverModeComboBox").SelectedIndex = 1;
                Find<TextBox>("FdmTextBTextBox").Text = "Mundo";
                var cases = FdmPresets.All.Append(new("Personalizado", TransmissionProfile.Standard,
                    FdmAmplitudeProfile.PrioritizeChannelA, FdmSynchronizationCriterion.Soft, DetectionMode.AdaptiveNoise,
                    SymbolWindow.Central80, false, false)).ToArray();
                for (int i = 0; i < cases.Length; i++)
                {
                    var preset = cases[i];
                    Combo("TransmitPresetCombo").SelectedIndex = Combo("ReceivePresetCombo").SelectedIndex = i;
                    if (i == FdmPresets.CustomIndex)
                    {
                        Combo("TransmitTimingCombo").SelectedIndex = Combo("ReceiveTimingCombo").SelectedIndex = (int)preset.Timing;
                        Combo("FdmProfileComboBox").SelectedItem = FdmAmplitudeProfiles.Get(preset.Amplitude);
                        Combo("FdmReceiveCriterion").SelectedIndex = (int)preset.Criterion;
                        Combo("ReceiverDetectionMode").SelectedIndex = (int)preset.Detection;
                        Combo("ReceiverCentralWindow").SelectedIndex = 2;
                        Toggle("UseHammingTransmitCheckBox").IsChecked = Toggle("UseHammingReceiveCheckBox").IsChecked = false;
                        Toggle("RecoverReceiveErasuresCheckBox").IsChecked = false;
                    }
                    var prepared = Prepare();
                    var timing = TransmissionTiming.For(preset.Timing);
                    var reference = new FdmBitstreamGenerator(preset.Timing).GenerateTextFrames("Hola", "Mundo", preset.Hamming, preset.Amplitude);
                    Require(prepared.Transmission?.SymbolSeconds == timing.SymbolSeconds &&
                        prepared.Samples.Span.SequenceEqual(reference), $"Vista previa activa de {preset.Name}.");
                    ImportPreview(prepared, preset.Timing);
                    var result = Receive();
                    Require(result.Synchronization.Criterion == preset.Criterion &&
                        result.ChannelA is { CrcValid: true, Text: "Hola" } && result.ChannelB is { CrcValid: true, Text: "Mundo" } &&
                        result.ChannelA.UsesHamming == preset.Hamming && result.ChannelA.ErasureRecoveryEnabled == preset.RecoverErasures &&
                        result.ChannelA.Block!.Symbols.All(s => s.AnalysisSampleCount == timing.WindowMilliseconds(preset.Window) * 48 &&
                            s.Detection.Adaptive is null), $"Recepción WAV de {preset.Name}, con Física/WAV sin calibración y ventanas reales.");
                    Require(Find<TextBlock>("ReceptionEvidenceText").Text.Contains($"ventana central {timing.WindowMilliseconds(preset.Window)} ms") &&
                        Find<TextBlock>("ReceptionEvidenceText").Text.Contains("decisiones disponibles: fijo"), "Diagnóstico describe ventanas y aplicación.");
                    Combo("ExperimentProfileComboBox").SelectedItem = FdmAmplitudeProfiles.Get(preset.Amplitude);
                    Call("AnalyzeExperiment_Click", window, new RoutedEventArgs());
                    Wait(() => Field<FdmExperimentResult>("lastExperiment") is not null);
                    var measured = Field<FdmExperimentResult>("lastExperiment")!;
                    Require(measured.ChannelA.Before?.Ber == 0 && measured.ChannelB.Before?.Ber == 0 &&
                        measured.ChannelA.Before.Coverage == 1 && measured.ChannelB.Before.Coverage == 1 &&
                        Find<TextBlock>("AnalysisDiagnosisText").Text.Contains($"{timing.SymbolSeconds * 1000:0} ms"),
                        $"Medición de {preset.Name} usa la duración correcta y cobertura completa.");
                    Console.WriteLine($"FDM {preset.Name} · muestra a muestra, WAV, sincronización, CRC, diagnóstico y BER/cobertura: OK");
                }
            }
            finally { File.Delete(path); }
            CheckMismatches();
            CheckRobustBoundary();
            window.Close();
            app.Shutdown();

            MonitorSignal Prepare()
            {
                typeof(MainWindow).GetField("generatedSignal", flags)!.SetValue(window, null);
                Call("PrepareSignalPreview_Click", window, new RoutedEventArgs());
                Wait(() => Field<MonitorSignal>("generatedSignal") is not null);
                return Field<MonitorSignal>("generatedSignal")!;
            }

            void ImportPreview(MonitorSignal signal, TransmissionProfile profile)
            {
                AcousticSimulationExport.SaveWav(path, signal.Samples.ToArray(), signal.SampleRate, profile);
                audio.ImportWav(path, maximumSeconds: TransmissionTiming.For(profile).BufferSeconds);
                Require(audio.Current!.Audio.GetSamples().AsSpan().SequenceEqual(signal.Samples.Span), "WAV float32 reproduce lo generado.");
                Call("InvalidateAudioAnalysis");
            }

            FdmTextReceiveResult Receive()
            {
                Call("ReceiveFdmText_Click", window, new RoutedEventArgs());
                Wait(() => Field<FdmTextReceiveResult>("presentedReception") is not null);
                Require(Find<TextBlock>("ReceptionOutcomeText").Text.StartsWith("Recepción validada"), "El diagnóstico coincide con CRC.");
                return Field<FdmTextReceiveResult>("presentedReception")!;
            }
        }
        catch (Exception ex) { failure = ex; }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
}

static void CheckMismatches()
{
    var bfsk = new BfskTextModem().Generate("Hola");
    var fdm = new FdmBitstreamGenerator().GenerateTextFrames("Hola", "Mundo");
    var protectedFdm = new FdmBitstreamGenerator().GenerateTextFrames("Hola", "Mundo", true);
    var robustFdm = new FdmBitstreamGenerator(TransmissionProfile.Robust).GenerateTextFrames("Hola", "Mundo");
    FdmTextReceiveResult Read(float[] samples, TransmissionProfile transmission, bool hamming = false)
    {
        var settings = new DetectionSettings(DetectionMode.Fixed, null, CalibrationOrigin.Simulation,
            transmissionProfile: transmission);
        return new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, new FdmToneDetector(settings: settings)))
            .Receive(samples, rate, useHamming: hamming, recoverErasures: hamming);
    }
    var partial = Read(bfsk, TransmissionProfile.Standard);
    Require(partial.ChannelA.CrcValid == true && partial.ChannelA.Text == "Hola" && partial.ChannelB.CrcValid != true,
        "Canal A es interoperable: una emisión BFSK sólo puede aportar A a un receptor FDM.");
    var mono = new BfskTextReceiver().Receive(fdm, rate);
    Require(mono.Channel.CrcValid != true || mono.Channel.Text == "Hola", "Un receptor BFSK sólo puede recuperar A.");
    foreach (var result in new[]
    {
        Read(fdm, TransmissionProfile.Robust), Read(robustFdm, TransmissionProfile.Standard),
        Read(fdm, TransmissionProfile.Standard, true), Read(protectedFdm, TransmissionProfile.Standard)
    })
        Require(result.ChannelA.CrcValid != true && result.ChannelB.CrcValid != true, "Duración o Hamming discordante se queda sin CRC válido.");
    Console.WriteLine("Discordancias · modalidad (A interoperable), duración y Hamming: 0 textos incorrectos validados.");
}

static void ComparePresets()
{
    var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
    (string Name, int Seed, AcousticChannelConfiguration Conditions, bool Control)[] cases = [
        ("Ideal", 1447, presets["Canal ideal"], false),
        ("Atenuación + ruido fijo", 1448, presets["Atenuación importante"], false),
        ("Reverberación", 1447, presets["Reverberación"], false),
        ("Reverberación + 1897 Hz persistente", 1447,
            presets["Reverberación"] with { Tones = [new(1897, .035, 15, 0, 30000)] }, false),
        ("Aula simulada", 3821, presets["Aula simulada"], false),
        ("Control silencio", 1447, new(), true),
        ("Control alternancia", 1447, new(), true)
    ];
    Console.WriteLine("Escenario | Configuración | semilla | sinc A/B | válidos A/B | CRC A/B | BER errores/comp. | cobertura | emisión s | rendimiento bit/s | receptor ms");
    foreach (var scenario in cases)
    {
        foreach (var preset in FdmPresets.All)
        {
            var request = new AcousticSimulationRequest(scenario.Name, ExperimentMode.Fdm, "Sol", "Mar", preset.Hamming,
                preset.RecoverErasures, preset.Amplitude, scenario.Conditions, scenario.Seed)
            {
                TransmissionProfile = preset.Timing, CentralWindow = preset.Window, DetectionMode = preset.Detection,
                AdvancedFdm = preset.Criterion == FdmSynchronizationCriterion.Advanced,
                NoTransmissionSeconds = scenario.Control ? 8 : null, AlternatingControl = scenario.Name == "Control alternancia"
            };
            var trial = AcousticSimulationExperiment.Run(request).Trial;
            if (scenario.Control)
                Require(trial.HeaderSearch?.AcceptedChannelHeaders == 0 && trial.Channels.All(c => !c.Valid), "Control negativo sin cabecera falsa.");
            else
            {
                double startMs = 1000d * trial.Channel.ReferenceStartSample / trial.SampleRate;
                Require(scenario.Conditions.Tones.All(t => t.StartMs <= startMs &&
                    t.StartMs + t.DurationMs >= startMs + 1000 * trial.Channel.OriginalSeconds), "Tono cubre toda la emisión.");
                Require(trial.Channels.All(c => !c.Valid || c.MatchesReference == true), "CRC válido coincide con texto esperado.");
                if (scenario.Name == "Ideal") Require(trial.Channels.All(c => c.Valid), "CRC de ambos canales en ideal.");
            }
            if (preset.Detection != DetectionMode.Fixed)
                Require(trial.Calibration is { } family && family.Profile.Timing.Profile == preset.Timing &&
                    family.NoiseSeed != request.Seed && family.ToneSeed != request.Seed && family.NoiseSeed != family.ToneSeed,
                    "Calibración independiente y compatible.");
            var totals = AcousticSimulationGroup.From(scenario.Name, request, [trial]);
            string duration = scenario.Control ? "—" : trial.Channel.OriginalSeconds.ToString("F2");
            string throughput = scenario.Control ? "—" : ((totals.ValidA + (totals.ValidB ?? 0)) * 24 / trial.Channel.OriginalSeconds).ToString("F2");
            string crc = string.Join("/", trial.Channels.Select(c => c.Reception.CrcValid?.ToString() ?? "—"));
            string ber = totals.Before.Compared > 0 ? $"{totals.Before.Errors}/{totals.Before.Compared}" : "—";
            Console.WriteLine($"{scenario.Name} | {preset.Name} | {scenario.Seed} | {totals.SyncedA}/{totals.SyncedB} | " +
                $"{totals.ValidA}/{totals.ValidB} | {crc} | {ber} | {totals.Before.Compared}/{totals.Before.ExpectedAll} | " +
                $"{duration} | {throughput} | {trial.ReceiverElapsed.TotalMilliseconds:F1}");
        }
    }
}

static void CheckRobustBoundary()
{
    var settings = new DetectionSettings(DetectionMode.Fixed, null, CalibrationOrigin.Simulation,
        transmissionProfile: TransmissionProfile.Robust);
    var synchronizer = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, new FdmToneDetector(settings: settings));
    var receiver = new FdmTextReceiver(synchronizer);
    const int symbol = rate / 5;
    const int delayB = rate * 8 / 100;
    var frames = new FdmTextFrameBuilder().Build("12345678", "abcdefgh", true);
    var samples = new float[frames.ChannelA.FrameBits.Length * symbol + delayB];
    AddChannel(frames.ChannelA.FrameBits, 0, FdmToneMixer.ChannelABit0Frequency, FdmToneMixer.ChannelABit1Frequency);
    AddChannel(frames.ChannelB.FrameBits, delayB, FdmToneMixer.ChannelBBit0Frequency, FdmToneMixer.ChannelBBit1Frequency);

    var continuous = new ContinuousFdmReceiver(rate, true, true, synchronizer: synchronizer);
    var entries = new List<ContinuousReception>();
    continuous.Received += entries.Add;
    for (int offset = 0; offset < samples.Length; offset += 240)
        continuous.Append(samples.AsSpan(offset, Math.Min(240, samples.Length - offset)));
    continuous.Complete();
    continuous.Complete();
    Require(continuous.BufferedSamples == 0 && continuous.Capacity == 60 * rate && entries.Count == 1 &&
        entries[0].Result.ChannelA is { Text: "12345678", CrcValid: true } &&
        entries[0].Result.ChannelB is { Text: "abcdefgh", CrcValid: true } &&
        Math.Abs(entries[0].Result.Synchronization.StartFor(false)!.Value - delayB / (double)rate) < .002,
        "Robusto con B retrasado 80 ms y fin exacto: búfer acotado, dos CRC y ningún duplicado.");
    var partial = receiver.Receive(samples.AsSpan(0, samples.Length - delayB), rate, useHamming: true);
    Require(partial.ChannelA is { Text: "12345678", CrcValid: true } &&
        partial.ChannelB is { State: FdmTextReceiveState.Truncated, CrcValid: null }, "Solo B queda truncado al detenerse antes de su fin.");
    Console.WriteLine("FDM Robusto máximo · B retrasado 80 ms, final exacto continuo, truncamiento independiente y búfer de 60 s: OK");

    void AddChannel(string bits, int offset, double zero, double one)
    {
        for (int index = 0; index < bits.Length; index++)
        {
            double phaseStep = 2 * Math.PI * (bits[index] == '1' ? one : zero) / rate;
            for (int sample = 0; sample < symbol; sample++)
                samples[offset + index * symbol + sample] += (float)(.075 * Math.Sin(sample * phaseStep));
        }
    }
}

static void Wait(Func<bool> predicate)
{
    var timer = System.Diagnostics.Stopwatch.StartNew();
    while (!predicate() && timer.ElapsedMilliseconds < 8000)
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Thread.Sleep(10);
    }
    Require(predicate(), "La operación WPF termina y publica su resultado.");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
