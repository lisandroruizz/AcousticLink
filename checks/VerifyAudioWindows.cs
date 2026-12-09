#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = 48000;
const int oddRate = 44101;
const string textA = "A", textB = "B";
var bfsk = new BfskTextModem().Generate(textA, true);
var fdm = new FdmBitstreamGenerator().GenerateTextFrames(textA, textB, true);
var fdmAudio = fdm.Concat(new float[2400]).ToArray();
var legacy = new AcousticSimulationRequest("Canal ideal", ExperimentMode.Fdm, textA, textB,
    true, true, FdmAmplitudeProfile.Original, new(), 1447) { AdvancedFdm = true };
string wav = Path.Combine(Path.GetTempPath(), $"acousticlink-windows-{Guid.NewGuid():N}.wav");
string json = Path.ChangeExtension(wav, ".json");
try
{
    AcousticSimulationExport.SaveWav(wav, fdmAudio, rate);
    var recording = new AudioRecordingSelection();
    recording.ImportWav(wav);
    var imported = recording.Current!.Audio.GetSamples();
    Require(imported.AsSpan().SequenceEqual(fdmAudio), "WAV conserva muestras.");
    foreach (var window in Enum.GetValues<SymbolWindow>())
    {
        var profile = AdaptiveCalibration.MeasureTones(
            AdaptiveCalibration.MeasureNoise(new float[rate], rate, CalibrationMode.Fdm, CalibrationOrigin.Wav,
                centralWindow: window), AcousticCalibration.Generate(CalibrationMode.Fdm), rate);
        Require(profile.CentralWindow == window && profile.CentralSamples == (int)window * 48,
            "Calibración y tonos conservan longitud.");
        var settings = new DetectionSettings(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Wav, centralWindow: window);
        var detector = new FdmToneDetector(settings: settings);
        var synchronizer = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, detector);
        var manual = new FdmTextReceiver(synchronizer).Receive(fdmAudio, rate, useHamming: true, recoverErasures: true);
        var fromWav = new FdmTextReceiver(synchronizer).Receive(imported, rate, useHamming: true, recoverErasures: true);
        var incremental = new IncrementalFdmTextReceiver(rate, true, true, synchronizer: synchronizer);
        for (int offset = 0; offset < fdmAudio.Length; offset += 997)
            incremental.Append(fdmAudio.AsSpan(offset, Math.Min(997, fdmAudio.Length - offset)));
        var continuous = new ContinuousFdmReceiver(rate, true, true, synchronizer: synchronizer);
        for (int offset = 0; offset < fdmAudio.Length; offset += 240)
            continuous.Append(fdmAudio.AsSpan(offset, Math.Min(240, fdmAudio.Length - offset)));
        continuous.Complete();
        foreach (var result in new[] { manual, fromWav, incremental.Complete().Result, continuous.History.Single().Result })
        {
            Require(result.ChannelA is { CrcValid: true, Text: textA } && result.ChannelB is { CrcValid: true, Text: textB },
                "Dos canales validados con Hamming y CRC.");
            Require(result.Synchronization.StartSeconds == manual.Synchronization.StartSeconds &&
                result.ChannelA.Block!.Symbols.SequenceEqual(manual.ChannelA.Block!.Symbols) &&
                result.ChannelB.Block!.Symbols.SequenceEqual(manual.ChannelB.Block!.Symbols),
                "Recepción manual, WAV, incremental y continua conservan las mismas decisiones y ventanas.");
            Require(new[] { result.ChannelA, result.ChannelB }.All(c => c.Block!.Symbols.All(s =>
                s.AnalysisSampleCount == profile.CentralSamples && s.Detection.Adaptive?.AppliedMode == DetectionMode.AdaptiveFull)),
                "El receptor usa ruido compatible con la ventana seleccionada.");
        }

        var wrong = window == SymbolWindow.Central60 ? SymbolWindow.Central80 : SymbolWindow.Central60;
        var mismatched = new FdmToneDetector(settings: new(DetectionMode.AdaptiveFull, profile, CalibrationOrigin.Wav, centralWindow: wrong));
        Require(mismatched.Analyze(fdm.AsSpan(1200, (int)wrong * 48), rate).ChannelA.Adaptive is null,
            "Una calibración de otra longitud recurre al detector fijo.");

        var monoDetector = new BfskToneDetector(settings: new(DetectionMode.Fixed, null, CalibrationOrigin.Wav, centralWindow: window));
        const double oddStart = .00271;
        int count = (int)Math.Round(oddRate * (oddStart + .1));
        var oddTone = Enumerable.Range(0, count).Select(i => (float)(.1 * Math.Sin(2 * Math.PI * 1200 * i / oddRate))).ToArray();
        var odd = new BfskSequenceDecoder(monoDetector).Decode(oddTone, oddRate, oddStart, 1).Symbols.Single();
        Require(odd.Detection.Bit == 0 && Math.Abs(odd.AnalysisSampleCount - oddRate * (int)window / 1000d) <= 1,
            "BFSK Fijo conserva el tono y el tamaño a 44 101 Hz.");
        Require(odd.AnalysisStartSample >= odd.StartSample && odd.AnalysisStartSample + odd.AnalysisSampleCount <= odd.EndSample,
            "Los límites quedan dentro de un símbolo completo.");

        AcousticSimulationExport.SaveConfiguration(json, legacy with { CentralWindow = window });
        Require(AcousticSimulationExport.LoadConfiguration(json).CentralWindow == window &&
            File.ReadAllText(json).Contains("\"CentralWindow\"") == (window != SymbolWindow.Central60),
            "Ida y vuelta de configuración y compatibilidad con JSON anterior.");
        Console.WriteLine($"{(int)window} ms · calibración, BFSK Fijo, FDM Completo con CRC/Hamming, WAV, bloques y JSON: OK.");

        // Reproduce el límite preexistente sin incorporar un margen a la grabación.
        float[] consecutive = [..bfsk, ..new float[192017], ..bfsk];
        var edge = ReceiveBfsk(consecutive, monoDetector);
        Require(edge.Count is >= 1 and <= 2 && edge[0].Result.ChannelA is { CrcValid: true, Text: textA } &&
            edge.All(e => e.Result.ChannelA.CrcValid != true || e.Result.ChannelA.Text == textA),
            "BFSK al límite conserva la primera trama sin validar textos incorrectos.");
        var padded = ReceiveBfsk([..consecutive, ..new float[2400]], monoDetector);
        Require(padded.Count == 2 && padded.All(e => e.Result.ChannelA.CrcValid == true),
            "BFSK continuo con 50 ms de cola debe conservar ambas tramas.");
        Console.WriteLine($"BFSK fin exacto · {(int)window} ms · " +
            string.Join(", ", edge.Select(e => $"{e.StartSample}: {e.Result.ChannelA.State}")));
    }
}
finally
{
    File.Delete(wav);
    File.Delete(json);
}

static IReadOnlyList<ContinuousReception> ReceiveBfsk(float[] samples, BfskToneDetector detector)
{
    var receiver = new ContinuousBfskReceiver(rate, useHamming: true, detector: detector);
    var receptions = new List<ContinuousReception>();
    receiver.Received += receptions.Add;
    int[] sizes = [240, 4800, 37, 911];
    for (int offset = 0, block = 0; offset < samples.Length; block++)
    {
        int count = Math.Min(sizes[block % sizes.Length], samples.Length - offset);
        receiver.Append(samples.AsSpan(offset, count));
        offset += count;
    }
    receiver.Complete();
    return receptions;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
