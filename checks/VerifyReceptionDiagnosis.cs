#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AcousticLink.App;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;

const int rate = 48000, symbol = 4800;
var settings = new DetectionSettings(DetectionMode.Fixed, null, CalibrationOrigin.Wav);
var sync = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced);
var receiver = new FdmTextReceiver(sync);
var sender = new FdmBitstreamGenerator();
var samples = sender.GenerateTextFrames("A", "B");
var frame = new FdmTextFrameBuilder().Build("A", "B");
string bitsA = frame.ChannelA.FrameBits, bitsB = frame.ChannelB.FrameBits;
int preamble = BfskFrameBuilder.Preamble.Length, payload = FdmBitstreamGenerator.HeaderBits + 8;
var mixer = new FdmToneMixer();
var generator = new BfskToneGenerator();

var clean = receiver.Receive(samples, rate);
var cleanDiagnosis = Diagnose(samples, clean);
Require(cleanDiagnosis.Summary == "Recepción validada · A: validado por CRC · B: validado por CRC" &&
    cleanDiagnosis.Recommendation.Length == 0, "Recepción válida sin advertencias ajenas al resultado.");
var mono = new BfskTextModem().Generate("A");
var monoResult = BfskPresentation.AsSingleChannel(new BfskTextReceiver().Receive(mono, rate));
Require(ReceptionDiagnosis.Describe(monoResult, true, rate, mono.Length, null, settings).Summary ==
    "Recepción validada · A: validado por CRC", "BFSK muestra sólo el canal que se recibe.");

var silence = new float[rate * 3];
var silenceDiagnosis = Diagnose(silence, receiver.Receive(silence, rate));
Require(silenceDiagnosis.Summary.Contains("No se observó señal útil") &&
    silenceDiagnosis.Evidence.Contains("amplitud cero"), "Ausencia observada a partir de las muestras.");
var tone = mixer.Generate(false, false, 4);
var noHeader = Diagnose(tone, new FdmTextReceiver().Receive(tone, rate));
Require(noHeader.Summary.Contains("Sin cabecera") && noHeader.Evidence.Contains("evidencia es insuficiente") &&
    noHeader.Recommendation.Contains("Avanzada"), "Adquisición fallida con señal y causa indeterminada.");

var wrongMarker = (float[])samples.Clone();
FlipBoth(wrongMarker, preamble);
var rejected = receiver.Receive(wrongMarker, rate);
Require(!rejected.ChannelA.HeaderValid && !rejected.ChannelB.HeaderValid &&
    Diagnose(wrongMarker, rejected).Evidence.Contains("marcador incorrecto"), "Marcador contrario observado.");

var erasedMarker = (float[])samples.Clone();
erasedMarker.AsSpan(preamble * symbol, BfskFrameBuilder.StartMarker.Length * symbol).Clear();
var unknownMarker = receiver.Receive(erasedMarker, rate);
Require(!unknownMarker.ChannelA.HeaderValid && !unknownMarker.ChannelB.HeaderValid &&
    Diagnose(erasedMarker, unknownMarker).Evidence.Contains("marcador inconcluso"), "Marcador inconcluso.");

var wrongPreamble = (float[])samples.Clone();
FlipBoth(wrongPreamble, 4);
var badPrefix = receiver.Receive(wrongPreamble, rate);
Require(!badPrefix.ChannelA.HeaderValid && Diagnose(wrongPreamble, badPrefix).Evidence.Contains("preámbulo incompatible"),
    "En el sondeo se observan decisiones contrarias del preámbulo.");

var truncated = samples[..^symbol];
var cut = Diagnose(truncated, receiver.Receive(truncated, rate));
Require(cut.Summary.Contains("trama incompleta") && cut.Recommendation.Contains("captura más larga"),
    "Truncamiento confirmado al finalizar.");
var incremental = new IncrementalFdmTextReceiver(rate, synchronizer: sync);
for (int offset = 0; offset < truncated.Length; offset += 960)
    incremental.Append(truncated.AsSpan(offset, Math.Min(960, truncated.Length - offset)));
Require(incremental.Current is { } active && !Diagnose(truncated, active.ObservedResult, final: false).Summary.Contains("trama incompleta"),
    "La recepción incremental pendiente todavía no es una trama truncada.");
Require(Diagnose(truncated, incremental.Complete().ObservedResult).Summary == cut.Summary,
    "El estado final incremental coincide con el manual.");

var damaged = (float[])samples.Clone();
mixer.Generate(bitsA[payload] != '1', bitsB[payload] == '1', .1).CopyTo(damaged, payload * symbol);
var crc = Diagnose(damaged, receiver.Receive(damaged, rate));
Require(crc.Summary.Contains("Recepción FDM parcial") && crc.Summary.Contains("A: CRC inválido · B: validado por CRC") &&
    crc.Recommendation.Contains("conservar la captura"), "CRC inválido en A con B independiente.");
var missingChannel = (float[])samples.Clone();
generator.GenerateSequence(bitsA[..FdmBitstreamGenerator.HeaderBits], .1, .075).CopyTo(missingChannel, 0);
var partial = Diagnose(missingChannel, receiver.Receive(missingChannel, rate));
Require(partial.Summary.Contains("A: validado por CRC · B: cabecera sin validar") &&
    partial.Recommendation.Contains("por separado"), "Recepción parcial por ausencia de cabecera en B.");

var weak = (float[])samples.Clone();
weak.AsSpan(payload * symbol, symbol).Clear();
var weakDiagnosis = Diagnose(weak, receiver.Receive(weak, rate));
Require(weakDiagnosis.Summary.Contains("bloque con símbolos inconclusos") &&
    weakDiagnosis.Evidence.Contains("1 sin presencia energética suficiente") &&
    weakDiagnosis.Recommendation.Contains("Hamming en ambos equipos") &&
    weakDiagnosis.Recommendation.Contains("Robusto, seleccionalo en ambos equipos"),
    "Energía y recomendación coherentes con el resultado.");
var closeTones = (float[])samples.Clone();
float[] mixed = mixer.Generate(bitsA[payload] == '1', bitsB[payload] == '1', .1);
float[] second = generator.Generate(bitsA[payload] != '1', .1, .075);
for (int i = 0; i < symbol; i++) closeTones[payload * symbol + i] = mixed[i] + second[i];
var dominance = Diagnose(closeTones, receiver.Receive(closeTones, rate));
Require(dominance.Summary.Contains("A: bloque con símbolos inconclusos") &&
    dominance.Evidence.Contains("1 sin predominancia suficiente"), "Predominancia baja con presencia válida.");
float[] two = [..samples, ..new float[rate / 2], ..samples];
var ambiguous = Diagnose(two, receiver.Receive(two, rate));
Require(ambiguous.Summary.Contains("Ambigüedad temporal") && ambiguous.Recommendation.Contains("una sola emisión"),
    "Se detectaron varios orígenes separados.");

var profile = AdaptiveCalibration.MeasureNoise(new float[rate], rate, CalibrationMode.Fdm, CalibrationOrigin.Wav);
var incompatible = new DetectionSettings(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Microphone, "distinto");
var fallbackReceiver = new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced,
    new FdmToneDetector(settings: incompatible)));
var fallback = Diagnose(samples, fallbackReceiver.Receive(samples, rate), choice: incompatible);
Require(fallback.Configuration.Contains("Solicitud · adaptativo completo") &&
    fallback.Configuration.Contains("Detector fijo") && fallback.Configuration.Contains("origen incompatible") &&
    fallback.Evidence.Contains("decisiones disponibles: fijo") && fallback.Recommendation.Contains("volver a medir"),
    "La selección adaptativa y la aplicación fija quedan diferenciadas.");
var limited = new DetectionSettings(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Wav);
var limitedReceiver = new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced,
    new FdmToneDetector(settings: limited)));
var limitedResult = Diagnose(samples, limitedReceiver.Receive(samples, rate), choice: limited);
Require(limitedResult.Configuration.Contains("tonos insuficientes") && limitedResult.Recommendation.Contains("perfil limitado") &&
    limitedResult.Evidence.Contains("decisiones disponibles: adaptativo de ruido"), "Calibración de ruido sin compensación de tonos.");
var unconfirmed = new DetectionSettings(DetectionMode.AdaptiveFull, null, CalibrationOrigin.Wav);
Require(Diagnose(samples, clean, choice: unconfirmed).Recommendation.Contains("sin perfil") &&
    ReceptionDiagnosis.Describe(clean, false, rate, samples.Length, null, unconfirmed, wavUnconfirmed: true)
        .Configuration.Contains("Fijo · WAV sin confirmar"),
    "Se distingue una calibración ausente de un WAV pendiente de confirmar.");

Exception? failure = null;
var ui = new Thread(() =>
{
    try
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var captured = new CapturedAudio(rate, 1, 10);
        captured.Append(samples, samples.Length);
        captured.Complete(CaptureStopReason.Manual);
        var selection = (AudioRecordingSelection)typeof(MainWindow).GetField("audioSelection", flags)!.GetValue(window)!;
        selection.SelectMicrophone(captured, "Muestras sintéticas");
        typeof(MainWindow).GetMethod("ShowFdmReception", flags)!.Invoke(window, [clean, captured, null]);
        Require(((TextBlock)window.FindName("ReceptionOutcomeText")).Text == cleanDiagnosis.Summary &&
            ((Expander)window.FindName("ReceptionEvidenceExpander")).Visibility == Visibility.Visible,
            "El resultado real alimenta el resumen del inspector.");
        ((TextBox)window.FindName("ExperimentExpectedATextBox")).Text = "A";
        ((TextBox)window.FindName("ExperimentExpectedBTextBox")).Text = "B";
        typeof(MainWindow).GetMethod("AnalyzeExperiment_Click", flags)!.Invoke(window, [window, new RoutedEventArgs()]);
        var headline = (TextBlock)window.FindName("AnalysisSummaryHeadline");
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!headline.Text.StartsWith(cleanDiagnosis.Summary, StringComparison.Ordinal) && timeout.ElapsedMilliseconds < 5000)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
        Require(headline.Text.StartsWith(cleanDiagnosis.Summary, StringComparison.Ordinal) &&
            ((TextBlock)window.FindName("AnalysisDiagnosisText")).Text.Contains("Solicitud · fijo"),
            "El resumen de Análisis conserva la configuración efectiva de su medición.");
        typeof(MainWindow).GetMethod("InvalidateAudioAnalysis", flags)!.Invoke(window, null);
        Require(((Expander)window.FindName("ReceptionEvidenceExpander")).Visibility == Visibility.Collapsed &&
            ((TextBlock)window.FindName("AnalysisDiagnosisText")).Text.Length == 0, "Cambio de fuente limpia el diagnóstico.");
        window.Close();
        app.Shutdown();
    }
    catch (Exception ex) { failure = ex; }
});
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
Console.WriteLine("Diagnóstico · evidencia, calibración, admisión, integridad, incremental e integración WPF: OK.");

ReceptionDiagnosis Diagnose(float[] audio, FdmTextReceiveResult result, bool final = true, DetectionSettings? choice = null)
    => ReceptionDiagnosis.Describe(result, false, rate, audio.Length, audio.Select(Math.Abs).Max(), choice ?? settings, final);

void FlipBoth(float[] audio, int index) =>
    mixer.Generate(bitsA[index] != '1', bitsB[index] != '1', .1).CopyTo(audio, index * symbol);

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
