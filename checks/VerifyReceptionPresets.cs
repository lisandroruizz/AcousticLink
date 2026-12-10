#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AcousticLink.App;
using AcousticLink.App.Audio;
using AcousticLink.App.Configuration;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

const int rate = 48000;
Exception? failure = null;
var requests = new List<AcousticSimulationRequest>();
var thread = new Thread(() =>
{
    try
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow { Left = -10000, Top = -10000, ShowInTaskbar = false };
        var simulation = (AcousticSimulationView)window.FindName("AcousticSimulationWorkspace");
        T Find<T>(string name) => (T)window.FindName(name);
        T Sim<T>(string name) => (T)simulation.FindName(name);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object? Call(string method, params object?[] values) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, values);
        object? SimCall(string method, params object?[] values) => typeof(AcousticSimulationView).GetMethod(method, flags)!.Invoke(simulation, values);
        void Set(string field, object? value) => typeof(MainWindow).GetField(field, flags)!.SetValue(window, value);
        var transmit = Find<ComboBox>("TransmitPresetCombo");
        var receive = Find<ComboBox>("ReceivePresetCombo");
        var simPreset = Sim<ComboBox>("SimulationPresetCombo");
        var txMode = Find<ComboBox>("TransmitModeComboBox");
        var rxMode = Find<ComboBox>("ReceiverModeComboBox");
        var txHamming = Find<ToggleButton>("UseHammingTransmitCheckBox");
        var rxHamming = Find<ToggleButton>("UseHammingReceiveCheckBox");
        var rxErasures = Find<ToggleButton>("RecoverReceiveErasuresCheckBox");
        var rxWindow = Find<ComboBox>("ReceiverCentralWindow");
        var audio = (AudioRecordingSelection)typeof(MainWindow).GetField("audioSelection", flags)!.GetValue(window)!;
        var tabs = Find<TabControl>("MainSectionsTabs");
        var analysis = Find<TabControl>("AnalysisTools");
        var inspector = Find<TabControl>("ReceiverInspectorTabs");
        Find<CheckBox>("AutoListenCheckBox").IsChecked = false;
        window.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Pump();

        Require(transmit.SelectedIndex == 0 && receive.SelectedIndex == 0 && simPreset.SelectedIndex == 0 &&
            txMode.SelectedIndex == 1 && rxMode.SelectedIndex == 1 && Find<ComboBox>("CaptureDurationComboBox").SelectedIndex == 0 &&
            txHamming.IsChecked == false && rxHamming.IsChecked == false && rxErasures.IsChecked == false,
            "Se conserva el arranque histórico.");
        Require(FdmPresets.All.Select(p => (p.Timing, p.Amplitude, p.Criterion, p.Detection, p.Window, p.Hamming, p.RecoverErasures))
            .SequenceEqual(new[]
            {
                (TransmissionProfile.Standard, FdmAmplitudeProfile.Original, FdmSynchronizationCriterion.Reference, DetectionMode.Fixed, SymbolWindow.Central60, false, false),
                (TransmissionProfile.Standard, FdmAmplitudeProfile.ReinforcedBalanced, FdmSynchronizationCriterion.Advanced, DetectionMode.AdaptiveFull, SymbolWindow.Central60, true, true),
                (TransmissionProfile.Robust, FdmAmplitudeProfile.Boosted, FdmSynchronizationCriterion.Advanced, DetectionMode.AdaptiveFull, SymbolWindow.Central60, true, true)
            }), "Las tres combinaciones corresponden a la especificación.");

        for (int i = 0; i < FdmPresets.All.Count; i++)
        {
            var preset = FdmPresets.All[i];
            transmit.SelectedIndex = i;
            receive.SelectedIndex = i;
            simPreset.SelectedIndex = i;
            var settings = (DetectionSettings)Call("SelectedRecordingDetection", new object?[] { null })!;
            Require(Find<ComboBox>("TransmitTimingCombo").SelectedIndex == (int)preset.Timing && txHamming.IsChecked == preset.Hamming &&
                ((FdmAmplitudeSetting)Find<ComboBox>("FdmProfileComboBox").SelectedItem).Profile == preset.Amplitude,
                $"Opciones del Emisor para {preset.Name}.");
            Require(settings.Timing.Profile == preset.Timing && settings.Mode == preset.Detection && settings.CentralWindow == preset.Window &&
                Find<ComboBox>("FdmReceiveCriterion").SelectedIndex == (int)preset.Criterion &&
                rxHamming.IsChecked == preset.Hamming && rxErasures.IsChecked == preset.RecoverErasures,
                $"Opciones del Receptor para {preset.Name}.");
            var request = (AcousticSimulationRequest)SimCall("ReadRequest")!;
            Require(request.TransmissionProfile == preset.Timing && request.Profile == preset.Amplitude &&
                request.FdmCriterion == preset.Criterion && request.DetectionMode == preset.Detection &&
                request.CentralWindow == preset.Window && request.Hamming == preset.Hamming && request.RecoverErasures == preset.RecoverErasures,
                $"Parámetros de simulación para {preset.Name}.");
            requests.Add(request);
        }

        rxWindow.SelectedIndex = 1;
        Require(receive.SelectedIndex == FdmPresets.CustomIndex && transmit.SelectedIndex == 2 &&
            Find<TextBlock>("ReceivePresetSummary").Text.Contains("40 %"), "Editar una opción local no cambia Emisor.");
        rxWindow.SelectedIndex = 0;
        Require(receive.SelectedIndex == FdmPresets.CustomIndex, "Personalizado se conserva hasta elegir una combinación.");
        Find<ComboBox>("FdmProfileComboBox").SelectedIndex = 0;
        Require(transmit.SelectedIndex == FdmPresets.CustomIndex, "La amplitud manual activa Personalizado.");
        Sim<ComboBox>("FdmCriterion").SelectedIndex = 5;
        Require(simPreset.SelectedIndex == FdmPresets.CustomIndex, "Los modos de comparación son personalizados.");
        transmit.SelectedIndex = receive.SelectedIndex = simPreset.SelectedIndex = 2;

        txMode.SelectedIndex = rxMode.SelectedIndex = Sim<ComboBox>("Mode").SelectedIndex = 0;
        Require(Find<FrameworkElement>("TransmitPresetPanel").Visibility == Visibility.Collapsed &&
            Find<FrameworkElement>("ReceivePresetPanel").Visibility == Visibility.Collapsed &&
            Sim<FrameworkElement>("SimulationPresetPanel").Visibility == Visibility.Collapsed &&
            txHamming.IsChecked == false && rxHamming.IsChecked == false, "BFSK mantiene sus propios valores y oculta los presets FDM.");
        var mono = (AcousticSimulationRequest)SimCall("ReadRequest")!;
        Require(mono is { Mode: ExperimentMode.Bfsk, TransmissionProfile: TransmissionProfile.Standard,
            DetectionMode: DetectionMode.Fixed, Hamming: false }, "BFSK usa 100 ms y su configuración de detector.");
        txMode.SelectedIndex = rxMode.SelectedIndex = Sim<ComboBox>("Mode").SelectedIndex = 1;
        Require(txHamming.IsChecked == true && rxHamming.IsChecked == true &&
            ((AcousticSimulationRequest)SimCall("ReadRequest")!).TransmissionProfile == TransmissionProfile.Robust,
            "Volver a FDM recupera las opciones previas.");

        Call("SetPlaybackControls", false);
        transmit.SelectedIndex = 0;
        Require(!transmit.IsEnabled && transmit.SelectedIndex == 2 && txHamming.IsChecked == true, "Emisión congela el preset.");
        Call("SetPlaybackControls", true);
        Set("captureBusy", true);
        Call("RefreshCapture");
        receive.SelectedIndex = 0;
        Require(!receive.IsEnabled && receive.SelectedIndex == 2 && rxHamming.IsChecked == true, "Captura congela el preset.");
        Set("captureBusy", false);
        Call("RefreshCapture");
        Require(Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("Sin perfil aplicado"), "Completo sin perfil mantiene el retorno Fijo.");

        var wave = new FdmBitstreamGenerator(TransmissionProfile.Robust)
            .GenerateTextFrames("Hola", "Mundo", true, FdmAmplitudeProfile.Boosted);
        var captured = new CapturedAudio(rate, 1, 60, 60);
        captured.Append(wave, wave.Length);
        captured.Complete(CaptureStopReason.Manual);
        audio.SelectMicrophone(captured, "Entrada sintética", "Dispositivo de prueba");
        var fakeNoise = Enumerable.Range(0, rate).Select(i => (i % 2 == 0 ? 1f : -1f) * .001f).ToArray();
        var digital = AdaptiveCalibration.MeasureNoise(fakeNoise, rate, CalibrationMode.Fdm, CalibrationOrigin.Simulation,
            transmissionProfile: TransmissionProfile.Robust);
        Set("appliedCalibration", digital);
        Call("RefreshDetectorControls");
        Require(Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("calibración de simulación · origen incompatible") &&
            Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("Calibración"), "Un perfil sintético se rechaza para captura física.");
        var physical = AdaptiveCalibration.MeasureNoise(fakeNoise, rate, CalibrationMode.Fdm, CalibrationOrigin.Microphone,
            "Dispositivo de prueba\nEntrada sintética", transmissionProfile: TransmissionProfile.Robust);
        physical = AdaptiveCalibration.MeasureTones(physical,
            AcousticCalibration.Generate(CalibrationMode.Fdm, TransmissionProfile.Robust), rate);
        Set("appliedCalibration", physical);
        Call("RefreshDetectorControls");
        var snapshot = (DetectionSettings)Call("SelectedRecordingDetection", audio.Current)!;
        Require(Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("A adaptativo completo") &&
            new FdmToneDetector(settings: snapshot).Analyze(wave.AsSpan(1920, 5760), rate).ChannelA.Adaptive?.AppliedMode ==
            DetectionMode.AdaptiveFull, "Se usa el perfil compatible, sin fabricarlo.");
        receive.SelectedIndex = 1;
        Require(snapshot.Timing.Profile == TransmissionProfile.Robust && snapshot.Profile == physical &&
            Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("perfil temporal incompatible"),
            "Las opciones previas de la operación se conservan y el perfil incompatible recurre a Fijo.");
        receive.SelectedIndex = 2;

        Call("ReceiveFdmText_Click", window, new RoutedEventArgs());
        Wait(() => Find<TextBlock>("ReceptionOutcomeText").Text.StartsWith("Recepción validada"));
        Call("AnalyzeExperiment_Click", window, new RoutedEventArgs());
        Wait(() => Find<TextBlock>("AnalysisSummaryHeadline").Text.StartsWith("Recepción validada"));
        Require(Find<TextBlock>("AnalysisDiagnosisText").Text.Contains("decisiones disponibles: adaptativo completo"),
            "Medición WPF sobre la misma captura simulada conserva el detector Completo.");

        string wav = Path.Combine(Path.GetTempPath(), $"AcousticLink-WAV-sintetico-presets-{Guid.NewGuid():N}.wav");
        try
        {
            captured.SaveWav(wav);
            audio.ImportWav(wav, maximumSeconds: 60);
            Call("InvalidateAudioAnalysis");
        }
        finally { File.Delete(wav); }
        Find<ComboBox>("ExperimentProfileComboBox").SelectedItem = FdmAmplitudeProfiles.Get(FdmAmplitudeProfile.Boosted);
        Call("AnalyzeExperiment_Click", window, new RoutedEventArgs());
        Wait(() => Find<TextBlock>("AnalysisSummaryHeadline").Text.StartsWith("Recepción validada"));
        Require(Find<TextBlock>("ExperimentSummaryText").Text.Contains("Hamming sí · borrados sí") &&
            Find<TextBlock>("AnalysisDiagnosisText").Text.Contains("origen incompatible") &&
            Find<TextBlock>("AnalysisDiagnosisText").Text.Contains("200 ms"), "Análisis congela los ajustes del Receptor y explica el respaldo WAV.");
        var field = typeof(MainWindow).GetField("lastExperiment", flags)!;
        var measured = (FdmExperimentResult)field.GetValue(window)!;
        string exported = FdmExperimentCsv.Serialize(measured);
        rxWindow.SelectedItem = Find<ComboBoxItem>("ReceiverWindow40");
        Require(FdmExperimentCsv.Serialize((FdmExperimentResult)field.GetValue(window)!) == exported,
            "Un cambio en el Receptor no reescribe la medición exportable anterior.");
        Call("AnalyzeExperiment_Click", window, new RoutedEventArgs());
        Wait(() => field.GetValue(window) is FdmExperimentResult next && next.Settings?.Detection.CentralWindow == SymbolWindow.Central40);
        Require(!ReferenceEquals(measured, field.GetValue(window)) &&
            Find<TextBlock>("AnalysisDiagnosisText").Text.Contains("ventana central 80 ms (40 %)"),
            "La nueva medición usa su propia ventana efectiva y lo indica en el diagnóstico.");
        receive.SelectedIndex = 2;
        SimCall("ApplyImportedTransmission", requests[2]);
        Require(simPreset.SelectedIndex == 2, "La configuración serializada se identifica por los parámetros existentes.");
        Console.WriteLine("Configuraciones · predeterminados, variantes, Personalizado, BFSK, congelación, calibración y Análisis: OK");

        if (args.Length > 0) Render();
        window.Close();
        app.Shutdown();

        void Render()
        {
            Directory.CreateDirectory(args[0]);
            foreach ((int width, int height) in new[] { (1366, 768), (1093, 614), (820, 600) })
            {
                window.Width = width;
                window.Height = height;
                tabs.SelectedIndex = 1;
                Find<Expander>("TransmitLinkOptions").IsExpanded = true;
                Find<Expander>("TransmitAmplitudeOptions").IsExpanded = true;
                CheckBounds(transmit);
                Save(window, args[0], $"emisor-{width}");
                CheckBounds(Find<ComboBox>("TransmitTimingCombo"));
                if (width == 820) Save(window, args[0], $"emisor-temporal-{width}");

                tabs.SelectedIndex = 2;
                Pump();
                var inspectorToggle = Find<ToggleButton>("ReceiverInspectorToggle");
                if (inspectorToggle.IsChecked != true)
                {
                    inspectorToggle.IsChecked = true;
                    Call("WorkspacePanel_Click", inspectorToggle, new RoutedEventArgs());
                }
                inspector.SelectedIndex = 0;
                Find<Expander>("ReceiveLinkOptions").IsExpanded = true;
                CheckBounds(receive);
                CheckBounds(Find<ComboBox>("ReceiveTimingCombo"));
                Save(window, args[0], $"receptor-{width}");

                tabs.SelectedIndex = 3;
                analysis.SelectedIndex = 0;
                var settingsToggle = Find<ToggleButton>("AnalysisSettingsToggle");
                settingsToggle.IsChecked = true;
                Call("WorkspacePanel_Click", settingsToggle, new RoutedEventArgs());
                CheckBounds(Find<ComboBox>("AnalysisTimingCombo"));
                Save(window, args[0], $"analisis-{width}");
                analysis.SelectedItem = Find<TabItem>("AcousticSimulationTab");
                Pump();
                Sim<ScrollViewer>("SettingsScroll").ScrollToTop();
                CheckBounds(simPreset);
                Save(window, args[0], $"simulacion-{width}");
                Sim<Expander>("SimulationTransmissionOptions").IsExpanded = true;
                CheckBounds(Sim<ComboBox>("SimulationTimingCombo"));
                if (width == 820) Save(window, args[0], $"simulacion-temporal-{width}");
                Sim<Expander>("SimulationTransmissionOptions").IsExpanded = false;
            }
            Console.WriteLine("Revisión WPF programática · 1366×768, equivalente lógico 125 % y mínimo 820×600: OK");
        }

        void CheckBounds(FrameworkElement control)
        {
            Pump();
            Require(control.IsVisible, $"Control visible a {window.Width}×{window.Height}: {control.Name}");
            control.BringIntoView();
            Pump();
            var bounds = control.TransformToAncestor(window).TransformBounds(new Rect(control.RenderSize));
            Require(control.IsVisible && bounds.Width >= 140 && bounds.Height >= 24 && bounds.Top >= 0 &&
                bounds.Bottom <= window.ActualHeight && bounds.Left >= 0 && bounds.Right <= window.ActualWidth,
                $"Control accesible a {window.Width}×{window.Height}: {control.Name} · {bounds}");
        }
    }
    catch (Exception ex) { failure = ex; }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
if (args.Contains("--solo-interfaz", StringComparer.Ordinal)) return;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var scenarios = AcousticScenarioPresets.All.ToDictionary(s => s.Name, s => s.Channel);
foreach (var (label, seed, channel) in new[]
{
    ("Ideal", 1447, scenarios["Canal ideal"]),
    ("Reverberación + 1870 Hz", 6203, scenarios["Reverberación"] with { Tones = [new(1870, .035, 30, 200, 3200)] }),
    ("Aula simulada", 1447, scenarios["Aula simulada"])
})
{
    for (int i = 0; i < requests.Count; i++)
    {
        var request = requests[i] with { Scenario = label, Seed = seed, Channel = channel };
        var run = AcousticSimulationExperiment.Run(request);
        var channels = run.Trial.Channels;
        int symbols = new AcousticLink.App.Protocol.FdmTextFrameBuilder().Build(request.MessageA, request.MessageB, request.Hamming).TotalSymbols;
        Require(Math.Abs(symbols * TransmissionTiming.For(request.TransmissionProfile).SymbolSeconds - run.Trial.Channel.OriginalSeconds) < 1e-7 &&
            channels.All(c => !c.Valid || c.MatchesReference == true), "Duración y CRC del preset real.");
        if (label == "Ideal") Require(channels.All(c => c.Valid), $"Ambos CRC ideales con {FdmPresets.All[i].Name}.");
        Console.WriteLine($"{label} | {FdmPresets.All[i].Name} | {run.Trial.Channel.OriginalSeconds:F1} s | " +
            $"A {channels[0].Reception.State}/{channels[0].Reception.CrcValid?.ToString() ?? "—"} | " +
            $"B {channels[1].Reception.State}/{channels[1].Reception.CrcValid?.ToString() ?? "—"} | {run.Trial.DetectionStatus}");
    }
}

static void Save(Window window, string folder, string name)
{
    var transition = System.Diagnostics.Stopwatch.StartNew();
    while (transition.ElapsedMilliseconds < 180) { Pump(); Thread.Sleep(8); }
    window.UpdateLayout();
    var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(window);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bitmap));
    using var output = File.Create(Path.Combine(folder, name + ".png"));
    encoder.Save(output);
}

static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

static void Wait(Func<bool> condition)
{
    var timeout = System.Diagnostics.Stopwatch.StartNew();
    while (!condition() && timeout.ElapsedMilliseconds < 8000) { Pump(); Thread.Sleep(10); }
    Require(condition(), "La medición sintética finaliza y valida.");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
