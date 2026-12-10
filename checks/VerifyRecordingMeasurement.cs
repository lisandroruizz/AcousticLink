#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using Microsoft.VisualBasic.FileIO;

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
CheckWindowSensitiveCapture();
CheckCsv();
Console.WriteLine("Equivalencia digital: BFSK/FDM, 100/200 ms, tres ventanas, Fijo/Ruido/Completo, Hamming, borrados y respaldos por canal.");

static void CheckWindowSensitiveCapture()
{
    const int symbolSamples = rate / 10;
    var builder = new FdmTextFrameBuilder().Build("Ho", "Mu", true);
    var samples = new FdmBitstreamGenerator().GenerateTextFrames("Ho", "Mu", true);
    foreach (int symbol in Enumerable.Range(FdmBitstreamGenerator.HeaderBits + 14, 14))
    {
        double frequency = builder.ChannelB.FrameBits[symbol] == '0'
            ? FdmToneMixer.ChannelBBit1Frequency : FdmToneMixer.ChannelBBit0Frequency;
        for (int offset = 0; offset < symbolSamples; offset++)
            if (offset < 1440 || offset >= 3360)
                samples[symbol * symbolSamples + offset] += (float)(.25 * Math.Sin(2 * Math.PI * frequency * offset / rate));
    }
    foreach (var window in Enum.GetValues<SymbolWindow>())
    {
        var settings = new RecordedReceptionSettings(false, FdmSynchronizationCriterion.Advanced,
            new(DetectionMode.Fixed, null, CalibrationOrigin.Wav, centralWindow: window), true, true);
        var received = settings.Receive(samples, rate);
        var measured = new FdmExperimentAnalyzer().AnalyzeRecording(samples, rate, "Ho", "Mu", settings, "Misma señal sintética", null);
        if (received.ChannelA.CrcValid != true || received.ChannelB.CrcValid == true != (window == SymbolWindow.Central40) ||
            measured.ChannelB.Reception.CrcValid != received.ChannelB.CrcValid || measured.ChannelB.Reception.State != received.ChannelB.State)
            throw new Exception($"La prueba sensible a la ventana debe recuperar B solo con 40 ms y coincidir en ambas rutas ({window}).");
    }
    Console.WriteLine("Mismas muestras con interferencia sintética en los bordes: B valida con 40 ms y queda sin CRC válido con 60/80 ms.");
}

static void CheckCsv()
{
    var reference = AdaptiveCalibration.MeasureNoise(new float[rate], rate, CalibrationMode.Bfsk, CalibrationOrigin.Wav,
        centralWindow: SymbolWindow.Central40);
    var profile = AdaptiveCalibration.MeasureTones(reference, AcousticCalibration.Generate(CalibrationMode.Bfsk), rate);
    var settings = new RecordedReceptionSettings(false, FdmSynchronizationCriterion.Advanced,
        new(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Wav, centralWindow: SymbolWindow.Central40),
        true, true, RequestedPreset: "Personalizado");
    var samples = new FdmBitstreamGenerator().GenerateTextFrames("Ho", "Mu", true);
    var analyzer = new FdmExperimentAnalyzer();
    var measured = analyzer.AnalyzeRecording(samples, rate, "Ho", "Mu", settings, "WAV sintético", FdmAmplitudeProfile.Original);
    var rows = Csv(measured);
    if (rows.Length != 2 || rows[0]["preset_solicitado"] != "Personalizado" || rows[0]["ventana_central_ms"] != "40" ||
        rows[0]["ventana_central_pct"] != "40" || rows[0]["origen_grabacion"] != "Wav" ||
        rows[0]["central_detector_efectivo"] != "AdaptiveFull" || rows[0]["calibracion_aplicada_id"] != profile.Id.ToString() ||
        rows[0]["detector_observado"] != "AdaptiveFull" || rows[0]["texto_recibido"] != "Ho" ||
        rows[0]["perfil_amplitud_declarado"].Length == 0 || rows[0]["central_umbral_0"].Length == 0 ||
        rows[0]["central_compensacion_0"].Length == 0 || rows[1]["central_detector_efectivo"] != "Fixed" ||
        rows[1]["central_motivo_respaldo"] != "perfil sin portadoras del canal B" ||
        rows[1]["calibracion_candidata_id"] != profile.Id.ToString() || rows[1]["calibracion_aplicada_id"].Length != 0 ||
        rows[1]["crc"] != "valido")
        throw new Exception("El CSV debe registrar parámetros congelados y respaldo independiente por canal.");
    var pending = settings with
    {
        Detection = new(DetectionMode.AdaptiveFull, null, CalibrationOrigin.Wav, centralWindow: SymbolWindow.Central40),
        WavUnconfirmed = true, UnconfirmedCalibrationId = profile.Id
    };
    var pendingA = Csv(analyzer.AnalyzeRecording(samples, rate, "Ho", "Mu", pending, "WAV pendiente", null))[0];
    if (pendingA["central_motivo_respaldo"] != "condiciones del WAV sin confirmar" ||
        pendingA["calibracion_candidata_id"] != profile.Id.ToString() || pendingA["calibracion_aplicada_id"] != "")
        throw new Exception("El CSV distingue el perfil pendiente de confirmación del perfil utilizado.");

    var bfsk = new RecordedReceptionSettings(true, FdmSynchronizationCriterion.Reference,
        new(DetectionMode.Fixed, null, CalibrationOrigin.Microphone), false, false);
    var mono = Csv(analyzer.AnalyzeRecording(new BfskTextModem().Generate("Ho"), rate, "Ho", "", bfsk, "Captura sintética", null));
    if (mono.Length != 1 || mono[0]["modalidad"] != "BFSK" || mono[0]["bfsk_rms_minimo_fijo"].Length == 0 ||
        mono[0]["central_umbral_0"].Length != 0 || mono[0]["criterio_sincronizacion"] != "BFSK")
        throw new Exception("BFSK exporta solo A y declara sus condiciones de energía reales.");
    Console.WriteLine("CSV de medición: columnas por canal, modo observado, respaldo, perfil pendiente y parámetros BFSK verificados.");

    static Dictionary<string, string>[] Csv(FdmExperimentResult result)
    {
        using var parser = new TextFieldParser(new StringReader(FdmExperimentCsv.Serialize(result)));
        parser.SetDelimiters(";");
        var header = parser.ReadFields()!;
        var rows = new List<Dictionary<string, string>>();
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields()!;
            if (fields.Length != header.Length) throw new Exception("Columnas CSV incoherentes.");
            rows.Add(header.Zip(fields).ToDictionary(pair => pair.First, pair => pair.Second));
        }
        return rows.ToArray();
    }
}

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
            hamming && !measurement.Hamming!.Traces.Select(trace => (trace.ReceivedBits, trace.DataBits))
                .SequenceEqual(wrongReference.Hamming!.Traces.Select(trace => (trace.ReceivedBits, trace.DataBits))) ||
            !receivedChannel.Block!.Symbols.SequenceEqual(measurement.Reception.Block!.Symbols) ||
            !receivedChannel.Block.Symbols.SequenceEqual(wrongReference.Reception.Block!.Symbols) ||
            receivedChannel.Block.Symbols.Any(symbol =>
                (symbol.Detection.Adaptive?.AppliedMode ?? DetectionMode.Fixed) != expectedMode ||
                symbol.AnalysisSampleCount != detection.Timing.WindowMilliseconds(detection.CentralWindow) * 48))
            throw new Exception($"Diferencia en {measurement.Channel}, {detection.Timing.Label}, {detection.CentralWindow}, {detection.Mode}.");
    }
}
