#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = FdmBitstreamGenerator.SampleRate;
var standard = TransmissionTiming.For(TransmissionProfile.Standard);
var robust = TransmissionTiming.For(TransmissionProfile.Robust);
var legacy = new FdmBitstreamGenerator().Generate("01", "10");
Require(legacy.Length == 9600 && legacy.AsSpan().SequenceEqual(
    new FdmBitstreamGenerator(TransmissionProfile.Standard).Generate("01", "10")), "Estándar explícito conserva las muestras.");
var modes = Enum.GetValues<TransmissionProfile>();
foreach (var profile in modes)
{
    var timing = TransmissionTiming.For(profile);
    var sender = new FdmBitstreamGenerator(profile);
    int symbolSamples = (int)Math.Round(timing.SymbolSeconds * rate);
    var noise = new float[rate * 2];
    var calibration = AdaptiveCalibration.MeasureNoise(noise, rate, CalibrationMode.Fdm, CalibrationOrigin.Wav,
        transmissionProfile: profile);
    float[] calibrationSignal = AcousticCalibration.Generate(CalibrationMode.Fdm, profile);
    calibration = AdaptiveCalibration.MeasureTones(calibration, calibrationSignal, rate);
    Require(calibrationSignal.Length == rate * 4 * timing.Scale && calibration.FullSamples == symbolSamples
        && calibration.Carriers.All(c => c.Tone?.IsUsable == true && c.PowerGain.HasValue), "Tonos y ruido compatibles.");
    var settings = new DetectionSettings(DetectionMode.AdaptiveFull, calibration, CalibrationOrigin.Wav,
        transmissionProfile: profile);
    var detector = new FdmToneDetector(settings: settings);
    var synchronizer = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, detector);
    var receiver = new FdmTextReceiver(synchronizer);
    var signal = sender.Generate("01", "10");
    Require(signal.Length == 2 * symbolSamples, "Generación con la duración activa.");
    foreach (var window in Enum.GetValues<SymbolWindow>())
    {
        var windowCalibration = AdaptiveCalibration.MeasureNoise(noise, rate, CalibrationMode.Fdm, CalibrationOrigin.Wav,
            centralWindow: window, transmissionProfile: profile);
        var windowDetector = new FdmToneDetector(settings: new(DetectionMode.AdaptiveNoise, windowCalibration,
            CalibrationOrigin.Wav, centralWindow: window, transmissionProfile: profile));
        var sequence = new FdmSequenceDecoder(windowDetector).Decode(signal, rate, 0, 2);
        Require(sequence.ChannelA.Bits == "01" && sequence.ChannelB.Bits == "10", "Portadoras nominales de A y B.");
        Require(sequence.ChannelA.Symbols.Concat(sequence.ChannelB.Symbols).All(s =>
            s.AnalysisSampleCount == timing.WindowMilliseconds(window) * 48 &&
            s.Detection.Adaptive?.AppliedMode == DetectionMode.AdaptiveNoise), "Ventana proporcional y estadísticas compatibles.");
    }
    var incompatible = new FdmToneDetector(settings: new(DetectionMode.AdaptiveFull, calibration, CalibrationOrigin.Wav,
        transmissionProfile: profile == TransmissionProfile.Standard ? TransmissionProfile.Robust : TransmissionProfile.Standard));
    Require(incompatible.Analyze(signal.AsSpan(0, calibration.CentralSamples), rate).ChannelA.Adaptive is null,
        "Calibración incompatible rechazada.");

    var plain = sender.GenerateTextFrames("A", "B");
    Require(Valid(receiver.Receive(plain, rate), "A", "B"), "Trama FDM exacta sin Hamming.");
    var wrongTiming = new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, incompatible));
    var mismatched = wrongTiming.Receive(plain, rate);
    Require(mismatched.ChannelA.CrcValid != true && mismatched.ChannelB.CrcValid != true,
        "El perfil de recepción debe coincidir con el de emisión.");
    var frame = new FdmTextFrameBuilder().Build("A", "B");
    var damaged = (float[])plain.Clone();
    int firstPayload = FdmBitstreamGenerator.HeaderBits + 8;
    string bitsA = frame.ChannelA.TransmittedBits;
    string bitsB = frame.ChannelB.TransmittedBits;
    new FdmToneMixer().Generate(bitsA[firstPayload] != '1', bitsB[firstPayload] == '1', timing.SymbolSeconds)
        .CopyTo(damaged, firstPayload * symbolSamples);
    var crc = receiver.Receive(damaged, rate);
    Require(crc.ChannelA is { CrcValid: false, Text: null } && crc.ChannelB is { CrcValid: true, Text: "B" },
        "CRC incorrecto y recepción independiente.");
    var missingB = (float[])plain.Clone();
    new BfskToneGenerator().GenerateSequence(bitsA[..FdmBitstreamGenerator.HeaderBits], timing.SymbolSeconds, .075)
        .CopyTo(missingB, 0);
    var partial = receiver.Receive(missingB, rate);
    Require(partial.ChannelA is { CrcValid: true, Text: "A" } && !partial.ChannelB.HeaderValid, "FDM parcial.");
    var shortCapture = receiver.Receive(plain.AsSpan(0, plain.Length - symbolSamples), rate);
    Require(shortCapture.ChannelA is { State: FdmTextReceiveState.Truncated, CrcValid: null } &&
        shortCapture.ChannelB is { State: FdmTextReceiveState.Truncated, CrcValid: null }, "Truncamiento real.");

    // El bloque protegido máximo dura 41,2 s con el perfil Robusto.
    var protectedSignal = sender.GenerateTextFrames("12345678", "abcdefgh", true);
    var feed = new IncrementalFdmTextReceiver(rate, true, true, synchronizer: synchronizer);
    for (int i = 0; i < protectedSignal.Length; i += 240)
        feed.Append(protectedSignal.AsSpan(i, Math.Min(240, protectedSignal.Length - i)));
    var final = feed.Complete();
    Require(ReferenceEquals(final, feed.Complete()) && Valid(final.Result, "12345678", "abcdefgh") &&
        final.Result.ChannelA.UsesHamming && final.Result.ChannelA.Block!.Symbols.All(s =>
            s.Detection.Adaptive?.AppliedMode == DetectionMode.AdaptiveFull), "Incremental de 5 ms, Hamming, Completo y fin exacto.");
    var continuous = new ContinuousFdmReceiver(rate, true, true, synchronizer: synchronizer);
    var entries = new List<ContinuousReception>();
    continuous.Received += entries.Add;
    var subsequent = sender.GenerateTextFrames("X", "Y", true);
    // El silencio intermedio queda fuera de ambas tramas. La segunda termina con el búfer.
    float[] pair = [..protectedSignal, ..new float[rate / 2], ..subsequent];
    for (int i = 0; i < pair.Length; i += 911)
        continuous.Append(pair.AsSpan(i, Math.Min(911, pair.Length - i)));
    continuous.Complete();
    continuous.Complete();
    Require(entries.Count == 2 && entries[0].Id != entries[1].Id &&
        Valid(entries[0].Result, "12345678", "abcdefgh") && Valid(entries[1].Result, "X", "Y"),
        "Dos tramas protegidas consecutivas sin duplicar resultados.");
    Require(entries.All(e => e.Result.Synchronization.TransmissionProfile == profile), "Perfil retenido al rearmar.");

    string wav = Path.Combine(Path.GetTempPath(), $"AcousticLink-Transmission-{Guid.NewGuid():N}.wav");
    string config = Path.ChangeExtension(wav, ".json");
    try
    {
        AcousticSimulationExport.SaveWav(wav, protectedSignal, rate, profile);
        var selection = new AudioRecordingSelection();
        selection.ImportWav(wav, maximumSeconds: timing.BufferSeconds);
        var samples = selection.Current!.Audio.GetSamples();
        var imported = receiver.Receive(samples, rate, useHamming: true, recoverErasures: true);
        Require(samples.AsSpan().SequenceEqual(protectedSignal) && Valid(imported, "12345678", "abcdefgh") &&
            imported.ChannelA.Block!.Symbols.SequenceEqual(final.Result.ChannelA.Block!.Symbols), "WAV y recepción incremental equivalentes.");
        var comparison = new ComparisonExperiment().RunPair("Perfil", "A", "B", false, null, 17,
            FdmAmplitudeProfile.Original, transmissionProfile: profile);
        Require(comparison.Fdm.ValidFrames == 2 && comparison.Fdm.NominalAggregateBitsPerSecond == 2 / timing.SymbolSeconds
            && comparison.Fdm.TransmissionSeconds == plain.Length / (double)rate &&
            comparison.Bfsk.TransmissionProfile == TransmissionProfile.Standard, "Comparación informa duración y velocidad correctas.");
        var request = new AcousticSimulationRequest("Ideal", ExperimentMode.Fdm, "12345678", "abcdefgh", true, true,
            FdmAmplitudeProfile.Original, new(), 17) { AdvancedFdm = true, TransmissionProfile = profile };
        AcousticSimulationExport.SaveConfiguration(config, request);
        var restored = AcousticSimulationExport.LoadConfiguration(config);
        Require(restored.TransmissionProfile == profile &&
            AcousticSimulationExperiment.Run(restored).Trial.Channels.All(c => c.Valid), "Simulación larga e importación de configuración.");
    }
    finally
    {
        File.Delete(wav);
        File.Delete(config);
    }
    Console.WriteLine($"{timing.Label} · portadoras, ventanas, calibración, CRC, Hamming, WAV, parcial, incremental y rearmado: OK");
}

static bool Valid(FdmTextReceiveResult result, string a, string b) =>
    result.ChannelA.CrcValid == true && result.ChannelA.Text == a &&
    result.ChannelB.CrcValid == true && result.ChannelB.Text == b;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
