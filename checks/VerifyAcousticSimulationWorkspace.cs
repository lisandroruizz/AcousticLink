#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AcousticLink.App;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;

Exception? failure = null;
var thread = new Thread(() =>
{
    App? app = null;
    MainWindow? window = null;
    try
    {
        app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        window = new MainWindow
        {
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Top = -10000, Width = 1366, Height = 768
        };
        ((CheckBox)window.FindName("AutoListenCheckBox")).IsChecked = false;
        window.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        ((TabControl)window.FindName("MainSectionsTabs")).SelectedIndex = 3;
        var tools = (TabControl)window.FindName("AnalysisTools");
        tools.SelectedItem = window.FindName("AcousticSimulationTab");
        Pump();
        var view = (AcousticSimulationView)window.FindName("AcousticSimulationWorkspace");
        T Find<T>(string name) => (T)view.FindName(name);
        void Click(string name) => Dispatcher.CurrentDispatcher.Invoke(
            () => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Normal);
        var status = Find<TextBlock>("Status");
        var run = Find<Button>("RunButton");
        var cancel = Find<Button>("CancelButton");
        var trials = Find<ComboBox>("TrialSelector");
        var original = Find<WaveformView>("OriginalWave");
        var signal = Find<Expander>("SignalSection");

        Require(view.IsVisible && !((FrameworkElement)window.FindName("AnalysisLegacyToolbar")).IsVisible,
            "La pestaña está en Análisis y oculta los controles de medición de capturas.");
        Require(!Find<FrameworkElement>("ResultsControls").IsVisible && !signal.IsVisible,
            "El estado inicial no publica métricas ni gráficos.");
        Snapshot("simulacion-inicial-1366");

        Find<ComboBox>("Mode").SelectedIndex = 0;
        Require(Find<FrameworkElement>("FdmFields").Visibility == Visibility.Collapsed,
            "BFSK oculta opciones exclusivas de FDM.");
        Find<CheckBox>("Hamming").IsChecked = true;
        Require(Find<CheckBox>("Recover").IsEnabled, "Hamming habilita la recuperación.");
        Find<ComboBox>("Mode").SelectedIndex = 1;
        Find<ComboBox>("Preset").SelectedIndex = 7;
        Require(Find<TextBlock>("ScenarioHint").Text.Contains("Hipótesis") &&
            Find<FrameworkElement>("NoiseFields").Visibility == Visibility.Visible,
            "El escenario de aula distingue sus parámetros hipotéticos.");
        Click("ResetButton");
        Require(Find<ComboBox>("Preset").SelectedIndex == 0 && !Find<CheckBox>("Hamming").IsChecked!.Value,
            "Restablecer recupera la configuración inicial.");

        Find<TextBox>("Repetitions").Text = "20";
        Click("SeriesButton");
        Require(!run.IsEnabled && cancel.IsEnabled, "La serie ocupa una sola operación y habilita la cancelación.");
        Click("CancelButton");
        WaitUntil(() => run.IsEnabled);
        Require(status.Text.Contains("cancelada") && !Find<FrameworkElement>("ResultsControls").IsVisible,
            "Cancelar evita resultados parciales y restablece los controles.");

        var progress = Find<ProgressBar>("RunProgress");
        int progressUpdates = 0;
        progress.ValueChanged += (_, e) => { if (e.NewValue > e.OldValue) progressUpdates++; };
        Find<TextBox>("Repetitions").Text = "2";
        Click("SeriesButton");
        int dispatcherPulses = 0;
        WaitUntil(() => run.IsEnabled, () => dispatcherPulses++);
        Require(dispatcherPulses > 0 && progressUpdates > 0, "Dispatcher activo y progreso publicado durante la serie.");
        Require(trials.Items.Count == 2 && Find<StackPanel>("ReceptionRows").Children.Count == 2 &&
            Find<TextBlock>("AggregateText").Text.Contains("Ambos válidos 2/2"),
            "La serie ideal publica las dos recepciones y sus denominadores.");
        Snapshot("simulacion-resultados-1366");

        trials.SelectedIndex = 1;
        Require(!signal.IsVisible, "Al cambiar de ensayo se retira la vista de señales anterior.");
        Click("InspectButton");
        WaitUntil(() => run.IsEnabled);
        Require(signal.IsVisible && signal.IsExpanded && original.PeakAbsolute > 0 &&
            original.VerticalLimit == Find<WaveformView>("DegradedWave").VerticalLimit &&
            Find<Canvas>("SpectrumCanvas").Children.OfType<System.Windows.Shapes.Polyline>().Count() == 2,
            "Inspeccionar reconstruye las dos señales del ensayo seleccionado.");
        Snapshot("simulacion-senales-1366");
        Find<Canvas>("SpectrumCanvas").BringIntoView();
        Pump();
        Snapshot("simulacion-espectro-1366");
        signal.IsExpanded = false;
        Find<ScrollViewer>("ResultsScroll").ScrollToTop();
        window.Width = 1366 / 1.25;
        window.Height = 768 / 1.25;
        Pump();
        Snapshot("simulacion-resultados-1093");
        window.Width = 820;
        window.Height = 600;
        Pump();
        window.UpdateLayout();
        Require(Find<ScrollViewer>("SettingsScroll").ViewportWidth > 190 &&
            Find<ScrollViewer>("ResultsScroll").ViewportWidth > 250 && Find<ScrollViewer>("SettingsScroll").ScrollableHeight > 0,
            "Ancho mínimo: configuración desplazable y resultados con espacio útil.");
        Snapshot("simulacion-resultados-820");

        tools.SelectedItem = tools.Items.Cast<TabItem>().Single(tab => Equals(tab.Header, "Comparación"));
        Pump();
        Require(((FrameworkElement)window.FindName("ComparisonWorkspace")).IsVisible, "Comparación sigue accesible.");
        tools.SelectedIndex = 0;
        Pump();
        Require(((FrameworkElement)window.FindName("AnalysisLegacyToolbar")).IsVisible,
            "Resumen vuelve a mostrar la barra de medición física.");
        tools.SelectedItem = window.FindName("AcousticSimulationTab");
        Pump();
        Require(trials.Items.Count == 2 && trials.SelectedIndex == 1, "Alternar herramientas conserva el ensayo seleccionado.");

        var criterion = Find<ComboBox>("FdmCriterion");
        Require(criterion.SelectedIndex == 0, "Predeterminado de referencia.");
        criterion.SelectedIndex = 2;
        Click("RunButton");
        WaitUntil(() => run.IsEnabled);
        Require(trials.Items.Count == 2 && Find<ComboBox>("GroupSelector").Items.Count == 2,
            "La comparación presenta dos criterios del mismo ensayo.");
        trials.SelectedIndex = 1;
        Find<ComboBox>("GroupSelector").SelectedIndex = 1;
        Require(Find<TextBlock>("TrialInfo").Text.Contains("criterio blando experimental") &&
            Find<TextBlock>("TrialDetails").Text.Contains("soporte medio de borrados"), "Identifica el criterio y el diagnóstico de clasificación.");
        criterion.BringIntoView();
        Pump();
        Snapshot("simulacion-pareada-820");
        window.Width = 1366 / 1.25;
        window.Height = 768 / 1.25;
        criterion.BringIntoView();
        Pump();
        Snapshot("simulacion-pareada-1093");

        Find<ComboBox>("Preset").SelectedIndex = 5;
        Find<TextBox>("Seed").Text = "1447";
        criterion.SelectedIndex = 5;
        Click("RunButton");
        WaitUntil(() => run.IsEnabled);
        Require(trials.Items.Count == 3 && Find<ComboBox>("GroupSelector").Items.Count == 3, "Comparación de tres criterios.");
        trials.SelectedIndex = 2;
        Require(Find<TextBlock>("TrialOutcome").Text.StartsWith("2/2 mensajes validados") &&
            Find<TextBlock>("TrialDetails").Text.Contains("posiciones finas") &&
            Find<StackPanel>("ReceptionRows").Children.OfType<Border>().Select(border => border.Child).OfType<StackPanel>().Any(row =>
                row.Children.OfType<TextBlock>().Any(t => t.Text.Contains("marcador 11010011"))),
            "Avanzado muestra resultado validado, correlación, cobertura y marcador por canal.");
        window.Width = 1366;
        window.Height = 768;
        Find<Expander>("AggregateSection").IsExpanded = false;
        Find<ScrollViewer>("ResultsScroll").ScrollToTop();
        Pump();
        Snapshot("simulacion-avanzada-1366");
        window.Width = 1366 / 1.25;
        window.Height = 768 / 1.25;
        Pump();
        Snapshot("simulacion-avanzada-1093");
        window.Width = 820;
        window.Height = 600;
        Pump();
        Snapshot("simulacion-avanzada-820");
        var detector = Find<ComboBox>("SimulationDetectionMode");
        Require(detector.SelectedIndex == 0, "El detector fijo es el valor predeterminado");
        detector.SelectedIndex = 3;
        Click("RunButton");
        Require(status.Text.Contains("un solo criterio"), "La comparación de detectores conserva un criterio de sincronización");
        criterion.SelectedIndex = 4;
        Find<ComboBox>("Preset").SelectedIndex = 0;
        Click("RunButton");
        WaitUntil(() => run.IsEnabled);
        Require(trials.Items.Count == 3 && Find<ComboBox>("GroupSelector").Items.Count == 3,
            "Comparación pareada de tres detectores en Simulación");
        trials.SelectedIndex = 2;
        Find<ComboBox>("GroupSelector").SelectedIndex = 2;
        Require(Find<TextBlock>("TrialInfo").Text.Contains("Adaptativo completo") &&
            Find<TextBlock>("TrialDetails").Text.Contains("Calibración digital") &&
            Find<TextBlock>("TrialDetails").Text.Contains("A adaptativo completo"),
            "El resultado distingue detector, origen sintético y modo aplicado");
        foreach (var (width, height) in new[] { (1366, 768), (1093, 614), (820, 600) })
        {
            window.Width = width;
            window.Height = height;
            Find<Expander>("SimulationTransmissionOptions").IsExpanded = true;
            detector.BringIntoView();
            Pump();
            Snapshot($"simulacion-adaptativa-{width}");
        }
        detector.SelectedIndex = 0;
        criterion.SelectedIndex = 0;

        Find<ComboBox>("Preset").SelectedIndex = 9;
        Find<TextBox>("Attenuation").Text = "40";
        Find<TextBox>("Tones").Text = "1200 | 1 | 0 | 0 | 30000\n3000 | 1 | 0 | 0 | 30000";
        Click("RunButton");
        WaitUntil(() => run.IsEnabled);
        Require(trials.Items.Count == 1 && Find<TextBlock>("TrialOutcome").Text.StartsWith("0/2 mensajes validados") &&
            Find<TextBlock>("TrialOutcome").Text.Contains("0/2 canales sincronizados"),
            "Interferencia sobre ambas bandas: resultado individual sin sincronización ni validación.");
        window.Width = 1366;
        window.Height = 768;
        Pump();
        Snapshot("simulacion-sin-sincronizacion-1366");

        var sections = (TabControl)window.FindName("MainSectionsTabs");
        sections.SelectedIndex = 2;
        var receiverCriterion = (ComboBox)window.FindName("FdmReceiveCriterion");
        Require(receiverCriterion.SelectedIndex == 0, "Referencia predeterminada en Receptor.");
        receiverCriterion.SelectedIndex = 2;
        var receiverTabs = (TabControl)window.FindName("ReceiverInspectorTabs");
        receiverTabs.SelectedIndex = 0;
        ((Expander)window.FindName("ReceiveLocalOptions")).IsExpanded = true;
        receiverCriterion.BringIntoView();
        Pump();
        Require(receiverCriterion.IsVisible && receiverCriterion.IsEnabled, "El selector avanzado se puede usar en FDM.");
        Snapshot("receptor-criterio-1366");
        var configuration = AcousticScenarioPresets.All.Single(p => p.Name == "Reverberación").Channel;
        var samples = new FdmBitstreamGenerator().GenerateTextFrames("Hola", "Mundo");
        var degraded = new AcousticChannelSimulator().Apply(samples, 48000, configuration, 1447).Samples;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object Field(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(window)!;
        void Call(string name, params object[] parameters) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, parameters);
        var path = Path.Combine(Path.GetTempPath(), $"reverberacion-1447-{Guid.NewGuid():N}.wav");
        try
        {
            AcousticSimulationExport.SaveWav(path, degraded, 48000);
            ((AudioRecordingSelection)Field("audioSelection")).ImportWav(path);
            Call("InvalidateAudioAnalysis");
            Call("RefreshCapture");
            Call("ReceiveFdmText_Click", window, new RoutedEventArgs());
            WaitUntil(() => !(bool)Field("analyzing"));
        }
        finally { File.Delete(path); }
        var reception = (ReceptionView)window.FindName("ReceptionAView");
        ((TabControl)window.FindName("ReceiverTools")).SelectedIndex = 0;
        receiverTabs.SelectedIndex = 1;
        var detailTabs = (TabControl)window.FindName("ReceiverDetailTabs");
        if (detailTabs.SelectedItem is TabItem { Content: ScrollViewer { Content: StackPanel detail } })
            detail.Children.OfType<Expander>().First().IsExpanded = true;
        var animation = Stopwatch.StartNew();
        WaitUntil(() => animation.ElapsedMilliseconds >= 200);
        Require(reception.DiagnosticText.Contains("marcador 11010011") && reception.Result is { CrcValid: true, Text: "Hola" } &&
            ((ReceptionView)window.FindName("ReceptionBView")).Result is { CrcValid: true, Text: "Mundo" },
            "Analizar WAV usa el selector del Receptor y el inspector muestra evidencia de cabecera junto a su CRC.");
        Snapshot("receptor-correlacion-1366");

        void Snapshot(string name)
        {
            if (args.Length == 0) return;
            Directory.CreateDirectory(args[0]);
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(args[0], name + ".png"));
            encoder.Save(output);
        }
    }
    catch (Exception ex) { failure = ex; }
    finally
    {
        window?.Close();
        Pump();
        app?.Shutdown();
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
if (failure is not null) throw new InvalidOperationException("Falló el check de Simulación de canal.", failure);
Console.WriteLine("WPF simulación: navegación, presets, serie, progreso, cancelación, selección, señales, tamaño mínimo y pérdida de sincronización: OK");

static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

static void WaitUntil(Func<bool> completed, Action? tick = null)
{
    var watch = Stopwatch.StartNew();
    while (!completed() && watch.Elapsed < TimeSpan.FromSeconds(40))
    {
        Pump();
        tick?.Invoke();
        Thread.Sleep(5);
    }
    Require(completed(), "Tiempo excedido esperando la finalización de la operación.");
    Pump();
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
