#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = 48000;
const string device = "Entrada de prueba\nformato sintético";
var noise = new float[rate];
var random = new Random(172);
for (int index = 0; index < noise.Length; index++) noise[index] = (float)(.002 * (2 * random.NextDouble() - 1));

foreach (bool bfsk in new[] { true, false })
foreach (var timing in bfsk ? [TransmissionProfile.Standard] : Enum.GetValues<TransmissionProfile>())
foreach (var window in Enum.GetValues<SymbolWindow>())
{
    var mode = bfsk ? CalibrationMode.Bfsk : CalibrationMode.Fdm;
    var profile = AdaptiveCalibration.MeasureTones(
        AdaptiveCalibration.MeasureNoise(noise, rate, mode, CalibrationOrigin.Microphone, device,
            centralWindow: window, transmissionProfile: timing), AcousticCalibration.Generate(mode, timing), rate);
    bool hamming = window != SymbolWindow.Central40;
    float[] samples = bfsk ? new BfskTextModem().Generate("Ho", hamming)
        : new FdmBitstreamGenerator(timing).GenerateTextFrames("Ho", "Mu", hamming);
    foreach (var requested in Enum.GetValues<DetectionMode>())
        Compare(bfsk, new(requested, profile, CalibrationOrigin.Microphone, device, window, timing), samples, hamming,
            window == SymbolWindow.Central80, requested, requested);
    if (window == SymbolWindow.Central60)
    {
        Compare(bfsk, new(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Wav, centralWindow: window,
            transmissionProfile: timing), samples, hamming, true, DetectionMode.Fixed, DetectionMode.Fixed);
        if (!bfsk && timing == TransmissionProfile.Standard)
        {
            var single = AdaptiveCalibration.MeasureTones(AdaptiveCalibration.MeasureNoise(noise, rate,
                CalibrationMode.Bfsk, CalibrationOrigin.Microphone, device), AcousticCalibration.Generate(CalibrationMode.Bfsk), rate);
            Compare(false, new(DetectionMode.AdaptiveFull, single, CalibrationOrigin.Microphone, device), samples, true, true,
                DetectionMode.AdaptiveFull, DetectionMode.Fixed);
            var noiseOnly = AdaptiveCalibration.MeasureNoise(noise, rate, CalibrationMode.Fdm, CalibrationOrigin.Microphone, device);
            Compare(false, new(DetectionMode.AdaptiveFull, noiseOnly, CalibrationOrigin.Microphone, device), samples, true, true,
                DetectionMode.AdaptiveNoise, DetectionMode.AdaptiveNoise);
        }
    }
}
Console.WriteLine("Equivalencia digital: BFSK/FDM, 100/200 ms, tres ventanas, Fijo/Ruido/Completo, Hamming, borrados y respaldos por canal.");

static void Compare(bool bfsk, DetectionSettings detection, float[] samples, bool hamming, bool erasures,
    DetectionMode expectedA, DetectionMode expectedB)
{
    var settings = new RecordedReceptionSettings(bfsk, bfsk ? FdmSynchronizationCriterion.Reference :
        FdmSynchronizationCriterion.Advanced, detection, hamming, erasures);
    var received = settings.Receive(samples, rate);
    var measured = new FdmExperimentAnalyzer().AnalyzeRecording(samples, rate, "Ho", "Mu", settings, "Sintético", null);
    var wrong = new FdmExperimentAnalyzer().AnalyzeRecording(samples, rate, "X", "YY", settings, "Sintético", null);
    if (measured.Settings != settings || received.Synchronization.StartFor(true) != measured.Synchronization.StartFor(true) ||
        received.Synchronization.StartFor(false) != measured.Synchronization.StartFor(false))
        throw new Exception("La medición perdió la configuración o la sincronización de recepción.");
    CheckChannel(received.ChannelA, measured.ChannelA, wrong.ChannelA, expectedA, "Ho");
    if (!bfsk) CheckChannel(received.ChannelB, measured.ChannelB, wrong.ChannelB, expectedB, "Mu");
    else if (measured.ChannelB.Before is not null || measured.ChannelB.Reception.HeaderValid)
        throw new Exception("BFSK no mide el canal B.");

    void CheckChannel(FdmTextChannelResult receivedChannel, FdmChannelExperiment measurement, FdmChannelExperiment wrongReference,
        DetectionMode expectedMode, string text)
    {
        if (measurement.Reception.CrcValid != true || measurement.Reception.Text != text || measurement.Before?.Ber != 0 ||
            measurement.Before.Coverage != 1 || wrongReference.Reception.Text != text || wrongReference.Reception.CrcValid != true ||
            receivedChannel.UsesHamming != hamming || receivedChannel.ErasureRecoveryEnabled != erasures ||
            !receivedChannel.Block!.Symbols.SequenceEqual(measurement.Reception.Block!.Symbols) ||
            !receivedChannel.Block.Symbols.SequenceEqual(wrongReference.Reception.Block!.Symbols) ||
            receivedChannel.Block.Symbols.Any(symbol =>
                (symbol.Detection.Adaptive?.AppliedMode ?? DetectionMode.Fixed) != expectedMode ||
                symbol.AnalysisSampleCount != detection.Timing.WindowMilliseconds(detection.CentralWindow) * 48))
            throw new Exception($"Diferencia en {measurement.Channel}, {detection.Timing.Label}, {detection.CentralWindow}, {detection.Mode}.");
    }
}
