#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AcousticLink.App;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;

Exception? failure = null;
var thread = new Thread(() =>
{
    try
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow { ShowInTaskbar = false, Left = -10000, Top = -10000, Width = 1366, Height = 768 };
        ((CheckBox)window.FindName("AutoListenCheckBox")).IsChecked = false;
        window.Show(); Pump();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        T Find<T>(string name) => (T)window.FindName(name);
        Find<TabControl>("MainSectionsTabs").SelectedIndex = 4;
        Pump(); window.UpdateLayout();
        Require(Find<TextBlock>("CalibrationStateText").Text.Contains("referencia"), "Estado inicial");
        Require(!Find<Button>("CalibrationCaptureButton").IsEnabled && !Find<Button>("CalibrationWavButton").IsEnabled,
            "Prueba y WAV esperan referencia");
        Require(Find<TextBlock>("CalibrationToneEmptyText").IsVisible && Find<StackPanel>("CalibrationToneRows").Children.Count == 0,
            "Estado inicial sin barras ni datos inventados");
        Snapshot("inicial-1366x768.png");
        var mode = Find<ComboBox>("CalibrationModeCombo");
        mode.SelectedIndex = 1; Pump();
        Require(Find<TextBlock>("CalibrationFrequenciesText").Text.Contains("3700") &&
            Find<TextBlock>("CalibrationNoiseText").Text == "No disponible", "Cambio FDM invalida referencia");
        mode.SelectedIndex = 0; Pump();
        void SetSyntheticReference(CalibrationMode calibrationMode)
        {
            var reference = new CalibrationNoise(calibrationMode, "Micrófono simulado · condiciones constantes", "Sintético", DateTimeOffset.UtcNow,
                new CalibrationLevel(0.003, -50.5, 0.01, 5, 48000, false),
                calibrationMode == CalibrationMode.Bfsk ? [0.0001, 0.0001] : [0.0001, 0.0001, 0.0001, 0.0001]);
            typeof(MainWindow).GetField("calibrationNoise", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, reference);
            Find<TextBlock>("CalibrationNoiseText").Text = "5.00 s · 48000 Hz · RMS digital 0.003000 · −50.5 dBFS · pico 0.010 · sin clipping detectado\nOrigen: referencia sintética del check";
            Find<TextBlock>("CalibrationNoiseSummary").Text = "Disponible";
            Find<TextBlock>("CalibrationNoiseMetrics").Text = "RMS 0.003000 · −50.5 dBFS\nPico 0.010 · sin clipping detectado";
            Find<TextBlock>("CalibrationNoiseStepText").Text = "Lista · seguí con la prueba en el receptor";
            Find<Button>("CalibrationCaptureButton").IsEnabled = Find<Button>("CalibrationWavButton").IsEnabled = true;
            Find<TextBlock>("CalibrationStateText").Text = "Referencia sintética disponible · sin captura acústica física. Seguí con la prueba.";
            Snapshot(calibrationMode == CalibrationMode.Bfsk ? "referencia-1366x768.png" : "referencia-fdm-1366x768.png");
        }
        SetSyntheticReference(CalibrationMode.Bfsk);
        var result = new CalibrationResult(CalibrationMode.Bfsk, "Micrófono",
            new CalibrationLevel(0.1, -20, 0.2, 4, 48000, false), 1,
            [new CalibrationTone(1200, 0.0001, 0.01, 19.96, "Disponible"),
             new CalibrationTone(1900, 0.0001, 0.005, 16.9, "Disponible")],
            "Prueba sintética localizada", ["Observe los niveles."]);
        typeof(MainWindow).GetMethod("ShowCalibrationResult", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [result]);
        Pump(); window.UpdateLayout();
        Require(Find<StackPanel>("CalibrationToneRows").Children.Count == 2 &&
            Find<TextBlock>("CalibrationSignalHeading").Text.Contains("MICRÓFONO"), "BFSK sin canal B");
        Require(!Find<TextBlock>("CalibrationToneEmptyText").IsVisible, "Las bandas medidas sustituyen el estado vacío");
        Require(Find<StackPanel>("CalibrationToneRows").Children.Cast<StackPanel>().All(row =>
            row.Children.OfType<Grid>().Count() == 2), "Barras de ruido y prueba");
        Find<TextBlock>("CalibrationStateText").Text = "Prueba sintética localizada · sin ensayo acústico físico";
        Snapshot("bfsk-1366x768.png");
        window.Width = 1180; window.Height = 740; Pump(); Snapshot("bfsk-1180x740.png");
        window.Width = 1366 / 1.25; window.Height = 768 / 1.25; Pump(); Snapshot("bfsk-logical125.png");
        window.Width = 820; window.Height = 600; Pump(); Snapshot("bfsk-min-width.png");
        Require(Find<Border>("CalibrationQuickActions").IsVisible, "Acción rápida visible en ancho mínimo");
        Require(Find<ScrollViewer>("CalibrationResultsScroll").ViewportWidth > 500 &&
            Find<ScrollViewer>("CalibrationStepsScroll").ViewportHeight > 130, "Resultados amplios y procedimiento desplazable a 820 px");
        window.Width = 1366; window.Height = 768; Pump();
        typeof(MainWindow).GetMethod("ClearCalibrationTest", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        Require(Find<TextBlock>("CalibrationSignalSummary").Text == "Pendiente" &&
            ReferenceEquals(Find<TextBlock>("CalibrationSignalSummary").Foreground, window.FindResource("WarningBrush")),
            "Nueva prueba elimina el color de éxito anterior");
        var inconclusive = result with { StartSeconds = null, Status = "Medición inconclusa · ensayo sintético", Tones = [], Recommendations = ["Secuencia no localizada: repetí la captura."] };
        typeof(MainWindow).GetMethod("ShowCalibrationResult", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [inconclusive]);
        Require(Find<TextBlock>("CalibrationSignalSummary").Text == "Inconclusa", "Resultado inconcluso inequívoco");
        Snapshot("inconcluso-1366x768.png");
        var imported = result with { Source = "WAV importado", Status = "Secuencia localizada · WAV sintético", Tones = result.Tones.Select(t => t with { SnrDb = null, Status = "SNR no comparable: procedencia WAV" }).ToArray() };
        typeof(MainWindow).GetMethod("ShowCalibrationResult", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [imported]);
        Require(Find<TextBlock>("CalibrationSignalMetrics").Text.Contains("no comparable") &&
            Find<TextBlock>("CalibrationSignalHeading").Text.Contains("WAV"), "Procedencia WAV y SNR no comparable");
        Snapshot("wav-1366x768.png");
        mode.SelectedIndex = 1; Pump();
        Require(Find<StackPanel>("CalibrationToneRows").Children.Count == 0 &&
            Find<TextBlock>("CalibrationSignalText").Text == "No disponible" &&
            Find<TextBlock>("CalibrationToneEmptyText").IsVisible &&
            !Find<Button>("CalibrationCaptureButton").IsEnabled && !Find<Button>("CalibrationWavButton").IsEnabled,
            "Resultados tardíos y acciones invalidados por modalidad");
        SetSyntheticReference(CalibrationMode.Fdm);
        var fdm = result with { Mode = CalibrationMode.Fdm, Status = "Secuencia localizada · ensayo sintético", Tones = [.. result.Tones,
            new CalibrationTone(3000, 0.0001, 0.008, 18.9, "Disponible"), new CalibrationTone(3700, 0.0001, 0.006, 17.7, "Disponible")] };
        typeof(MainWindow).GetMethod("ShowCalibrationResult", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [fdm]);
        Require(Find<StackPanel>("CalibrationToneRows").Children.Count == 4, "Cuatro portadoras FDM");
        Snapshot("fdm-1366x768.png");

        const int rate = 48000;
        var random = new Random(1447);
        float[] noiseSamples = Enumerable.Range(0, 3 * rate).Select(_ => (float)(.002 * (2 * random.NextDouble() - 1))).ToArray();
        var noise = AcousticCalibration.MeasureNoise(noiseSamples, rate, CalibrationMode.Fdm, "Condiciones sintéticas", "WAV sintético");
        var profile = AdaptiveCalibration.MeasureNoise(noiseSamples, rate, CalibrationMode.Fdm, CalibrationOrigin.Wav);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Call(string method, params object[] parameters) =>
            typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, parameters);
        Call("ShowCalibrationNoise", noise, profile);
        Call("RestoreCalibrationInputButtons");
        Require(Find<Button>("CalibrationNoiseWavButton").IsEnabled &&
            Find<Button>("CalibrationWavButton").IsEnabled && !Find<Button>("CalibrationCaptureButton").IsEnabled &&
            Find<Button>("CalibrationApplyNoiseButton").IsEnabled && !Find<Button>("CalibrationApplyFullButton").IsEnabled,
            "El perfil WAV se puede aplicar sin tonos y conserva el origen de la referencia");
        float[] tones = AcousticCalibration.Generate(CalibrationMode.Fdm);
        float[] sequence = new float[tones.Length + rate / 2];
        tones.CopyTo(sequence, rate / 5);
        profile = AdaptiveCalibration.MeasureTones(profile, sequence, rate);
        Call("ShowCalibrationResult", AcousticCalibration.Analyze(sequence, rate, CalibrationMode.Fdm, noise, "WAV sintético",
            comparableReference: false));
        Call("ShowCalibrationCandidate", profile);
        var apply = Find<Button>("CalibrationApplyFullButton");
        Require(apply.IsEnabled && Find<StackPanel>("CalibrationProfileRows").Children.Count == 4,
            "Perfil observado y compensación disponibles para las cuatro portadoras");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Find<ComboBox>("ReceiverDetectionMode").SelectedIndex == (int)DetectionMode.AdaptiveFull,
            "Aplicar perfil selecciona el modo de recepción explícitamente");
        var results = Find<ScrollViewer>("CalibrationResultsScroll");
        Find<Expander>("CalibrationProfileDetail").IsExpanded = true;
        foreach (var (width, height) in new[] { (1366, 768), (1093, 614), (820, 600) })
        {
            window.Width = width; window.Height = height;
            Pump();
            Find<Expander>("CalibrationProfileDetail").BringIntoView();
            Pump();
            Require(results.ViewportWidth > 450 && apply.IsEnabled, "Perfil accesible con desplazamiento");
            Snapshot($"perfil-{width}x{height}.png");
        }

        var path = Path.Combine(Path.GetTempPath(), $"stage5-{Guid.NewGuid():N}.wav");
        try
        {
            var samples = new FdmBitstreamGenerator().GenerateTextFrames("A", "B");
            AcousticSimulationExport.SaveWav(path, samples, rate);
            var selection = (AudioRecordingSelection)typeof(MainWindow).GetField("audioSelection", flags)!.GetValue(window)!;
            selection.ImportWav(path);
            Call("InvalidateAudioAnalysis");
            Call("RefreshCapture");
            Find<TabControl>("MainSectionsTabs").SelectedIndex = 2;
            Find<TabControl>("ReceiverInspectorTabs").SelectedIndex = 0;
            var allowed = Find<CheckBox>("ReceiverWavCalibrationConfirmed");
            Require(allowed.Visibility == Visibility.Visible && allowed.IsChecked == false &&
                Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("Detector fijo"),
                "Cada WAV exige confirmar las condiciones antes de usar el perfil");
            allowed.IsChecked = true;
            Require(Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("A adaptativo completo"),
                "El receptor muestra el modo compatible por canal");
            foreach (var (width, height) in new[] { (1366, 768), (1093, 614), (820, 600) })
            {
                window.Width = width; window.Height = height;
                Pump();
                allowed.BringIntoView();
                Pump();
                Require(Find<TextBlock>("ReceiverDetectionStatus").IsVisible &&
                    Find<TextBlock>("ReceiverDetectionStatus").Text.Contains("A adaptativo completo"),
                    "Estado efectivo visible también con el inspector cerrado");
                Snapshot($"receptor-{width}x{height}.png");
            }
            var inspectorToggle = Find<ToggleButton>("ReceiverInspectorToggle");
            inspectorToggle.IsChecked = true;
            inspectorToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            allowed.BringIntoView();
            Pump();
            var inspectorPanel = Find<Border>("ReceiverInspector");
            var panelRight = inspectorPanel.TranslatePoint(new Point(inspectorPanel.ActualWidth, 0), window).X;
            Require(allowed.IsVisible && panelRight <= window.ActualWidth,
                "Confirmación WAV accesible en el ancho mínimo sin desbordar el inspector");
            Snapshot("receptor-opciones-820x600.png");
            inspectorToggle.IsChecked = false;
            inspectorToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
            Call("ReceiveFdmText_Click", window, new RoutedEventArgs());
            WaitUntil(() => !(bool)typeof(MainWindow).GetField("analyzing", flags)!.GetValue(window)!);
            var monitor = Find<SignalMonitorView>("ReceiverSignalMonitor");
            var lab = (ReceiverInterpretationView)typeof(SignalMonitorView).GetField("interpretation", flags)!.GetValue(monitor)!;
            Find<TabControl>("ReceiverTools").SelectedIndex = 2;
            ((TabControl)typeof(SignalMonitorView).GetField("signalTools", flags)!.GetValue(monitor)!).SelectedIndex = 2;
            WaitUntil(() => monitor.Data is not null && lab.Reception is not null);
            var symbol = lab.Reception!.ChannelA.Block!.Symbols.First();
            monitor.SetCursor((symbol.AnalysisStartSample + symbol.AnalysisSampleCount / 2.0) / rate);
            Pump();
            Require(lab.Reception.ChannelA.CrcValid == true && lab.Reception.ChannelB.CrcValid == true &&
                lab.Selection?.Detection.Adaptive?.AppliedMode == DetectionMode.AdaptiveFull &&
                ((TextBlock)typeof(ReceiverInterpretationView).GetField("criteria", flags)!.GetValue(lab)!).Text.Contains("Piso de ruido estimado"),
                "WAV recibido y símbolo real inspeccionado con evidencia adaptativa");
            Require(((TextBlock)typeof(ReceiverInterpretationView).GetField("decoded", flags)!.GetValue(lab)!).Text.Contains("bloque completo") &&
                ((TextBlock[])typeof(ReceiverInterpretationView).GetField("flowValues", flags)!.GetValue(lab)!)[0].Text.Contains("muestras seleccionadas"),
                "Inspector distingue las muestras del audio y el bloque completo");
            foreach (var (width, height) in new[] { (1366, 768), (1093, 614), (820, 600) })
            {
                window.Width = width; window.Height = height;
                Pump();
                Snapshot($"inspector-{width}x{height}.png");
            }
            var ratio = (TextBlock)typeof(ReceiverInterpretationView).GetField("ratio", flags)!.GetValue(lab)!;
            ((Expander)ratio.Parent).IsExpanded = true;
            Pump();
            ratio.BringIntoView();
            Pump();
            Require(ratio.IsVisible && ratio.Text.Contains("Energías ajustadas") && ratio.Text.Contains("Contraste Goertzel original"),
                "El detalle técnico identifica energías ajustadas y contraste original");
            Snapshot("inspector-detalle-820x600.png");
            Find<ComboBox>("ReceiverDetectionMode").SelectedIndex = 0;
            Require(Find<TextBlock>("ReceiverDetectionDetail").Text == "Detector fijo", "Retorno explícito al modo fijo");
            Find<ComboBox>("ReceiverDetectionMode").SelectedIndex = 2;
            typeof(MainWindow).GetField("calibrationNoise", flags)!.SetValue(window, null);
            Find<TextBox>("CalibrationDeviceText").Text = "Condiciones modificadas";
            Require(Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("sin perfil"),
                "Cambiar condiciones invalida también el perfil aplicado tras un reemplazo incompleto");
            Call("RestoreCalibrationProfile", profile);
            Require(Find<Button>("CalibrationSaveProfile").IsEnabled && apply.IsEnabled &&
                !Find<Button>("CalibrationSaveNoiseWav").IsEnabled && !Find<Button>("CalibrationSaveToneWav").IsEnabled &&
                Find<TextBlock>("CalibrationFileStatus").Text.Contains("estadísticas") &&
                Find<TextBlock>("ReceiverDetectionDetail").Text.Contains("sin perfil"),
                "Restaurar ofrece estadísticas y aplicación explícita, sin muestras ni calibración aplicada.");
            Find<TabControl>("MainSectionsTabs").SelectedIndex = 4;
            var files = Find<Expander>("CalibrationFilesPanel");
            Find<Expander>("CalibrationProfileDetail").IsExpanded = false;
            files.IsExpanded = true;
            foreach (var (width, height) in new[] { (1366, 768), (820, 600) })
            {
                window.Width = width; window.Height = height;
                Pump(); Find<Button>("CalibrationLoadProfile").BringIntoView(); Pump();
                Require(files.IsVisible && Find<Button>("CalibrationLoadProfile").IsVisible,
                    "Archivos de calibración accesibles también en modo compacto.");
                Snapshot($"archivos-calibracion-{width}x{height}.png");
            }
        }
        finally { File.Delete(path); }
        void Snapshot(string name)
        {
            if (args.Length == 0) return;
            Directory.CreateDirectory(args[0]);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            WaitUntil(() => elapsed.ElapsedMilliseconds >= 200);
            window.UpdateLayout();
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(args[0], name)); encoder.Save(output);
        }
        window.Close(); Pump(); app.Shutdown();
    }
    catch (Exception ex) { failure = ex; Application.Current?.Shutdown(); }
});
thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
if (failure is not null) throw new InvalidOperationException("WPF calibración falló", failure);
Console.WriteLine("WPF calibración: navegación, procedencia, barras, perfil, receptor WAV, evidencia e invalidación: OK");
static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
static void WaitUntil(Func<bool> predicate)
{
    DateTime deadline = DateTime.UtcNow.AddSeconds(15);
    while (!predicate() && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(8); }
    Require(predicate(), "La operación WPF finaliza dentro del plazo");
}
static void Require(bool ok, string label) { if (!ok) throw new Exception(label); }
