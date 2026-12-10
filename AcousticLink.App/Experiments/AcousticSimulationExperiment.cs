using System.Diagnostics;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public enum AcousticSweep { None, Snr, Attenuation, Profile }

public sealed record AcousticSimulationRequest(string Scenario, ExperimentMode Mode, string MessageA, string MessageB,
    bool Hamming, bool RecoverErasures, FdmAmplitudeProfile Profile, AcousticChannelConfiguration Channel, int Seed)
{
    public bool StrictFdm { get; init; }
    public bool SoftFdm { get; init; }
    public bool AdvancedFdm { get; init; }
    public FdmSynchronizationCriterion FdmCriterion => AdvancedFdm ? FdmSynchronizationCriterion.Advanced :
        SoftFdm ? FdmSynchronizationCriterion.Soft : FdmSynchronizationCriterion.Reference;
    public AcousticNoiseRecording? Background { get; init; }
    public double? NoTransmissionSeconds { get; init; }
    public bool AlternatingControl { get; init; }
    public DetectionMode DetectionMode { get; init; }
    public SymbolWindow CentralWindow { get; init; } = SymbolWindow.Central60;
    public TransmissionProfile TransmissionProfile { get; init; }
    public AcousticChannelConfiguration? CalibrationChannel { get; init; }
    public string? RequestedPreset { get; init; }
}

public sealed record AcousticReception(string Name, double? StartSeconds, int? PreambleErasures,
    FdmChannelExperiment? Measurement, FdmTextChannelResult Reception)
{
    public BfskSequenceResult? Header { get; init; }
    public bool Valid => Reception.State == FdmTextReceiveState.Valid && Reception.CrcValid == true;
    public bool? MatchesReference => Measurement is { } measured && Valid
        ? measured.ExpectedMessage == Reception.Text : null;
}

public sealed record AcousticSimulationTrial(string Id, AcousticSimulationRequest Request, int SampleRate,
    AcousticChannelMetrics Channel, IReadOnlyList<AcousticReception> Channels, bool Ambiguous,
    FdmHeaderSearchDiagnostics? HeaderSearch)
{
    public FdmHeaderRanking? Ranking { get; init; }
    public TimeSpan ReceiverElapsed { get; init; }
    public long ReceiverAllocatedBytes { get; init; }
    public AcousticSimulationCalibration? Calibration { get; init; }
    public string DetectionStatus { get; init; } = "Detector fijo";
    public int? ExactMarkerPositions => HeaderSearch?.PositionsWithExactMarker;
    public int? AcceptedPositions => HeaderSearch?.AcceptedPositions;
}

public sealed record AcousticSimulationRun(AcousticSimulationTrial Trial, float[] Original, float[] Degraded);

public sealed record AcousticBitTotals(int Compared, int Errors, int Expected, int MissingBer, int ExpectedAll)
{
    public double? Ber => Compared > 0 ? Errors / (double)Compared : null;
    public double? Coverage => Expected > 0 ? Compared / (double)Expected : null;
    public double? GlobalCoverage => ExpectedAll > 0 ? Compared / (double)ExpectedAll : null;
}

public sealed record AcousticSimulationGroup(string Label, AcousticSimulationRequest Request, int Count,
    int SyncedA, int? SyncedB, int ValidA, int? ValidB, int? BothValid, int AnyValid,
    AcousticBitTotals Before, AcousticBitTotals After)
{
    public static AcousticSimulationGroup From(string label, AcousticSimulationRequest request,
        IReadOnlyList<AcousticSimulationTrial> trials)
    {
        int syncedA = trials.Count(t => t.Channels[0].Reception.HeaderValid);
        int validA = trials.Count(t => t.Channels[0].Valid);
        bool fdm = request.Mode == ExperimentMode.Fdm;
        return new(label, request, trials.Count, syncedA,
            fdm ? trials.Count(t => t.Channels[1].Reception.HeaderValid) : null,
            validA, fdm ? trials.Count(t => t.Channels[1].Valid) : null,
            fdm ? trials.Count(t => t.Channels.All(c => c.Valid)) : null,
            trials.Count(t => t.Channels.Any(c => c.Valid)),
            Aggregate(false), Aggregate(true));

        AcousticBitTotals Aggregate(bool after)
        {
            var measurements = trials.SelectMany(t => t.Channels).Select(c => c.Measurement)
                .OfType<FdmChannelExperiment>().ToArray();
            if (after && !request.Hamming) return new(0, 0, 0, 0, 0);
            var bits = measurements.Select(m => after ? m.After : m.Before).ToArray();
            var aligned = bits.OfType<BitComparison>().ToArray();
            return new(aligned.Sum(b => b.ComparedBits), aligned.Sum(b => b.IncorrectBits),
                aligned.Sum(b => b.ExpectedCount), bits.Count(b => b?.Ber is null),
                measurements.Sum(m => after ? m.OriginalReferenceBits.Length : m.TransmittedReferenceBits.Length));
        }
    }
}

public sealed record AcousticSimulationSeries(IReadOnlyList<AcousticSimulationTrial> Trials,
    IReadOnlyList<AcousticSimulationGroup> Groups, AcousticSimulationRun First);

public static class AcousticSimulationExperiment
{
    public const string Source = "Simulación digital";
    public const int MaximumRepetitions = 20;

    public static AcousticSimulationRun Run(AcousticSimulationRequest request, CancellationToken token = default) =>
        RunTrial(request, "SIM-01-01", token);

    private static AcousticSimulationRun RunTrial(AcousticSimulationRequest request, string id, CancellationToken token,
        bool prepareCalibration = false)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Channel);
        prepareCalibration |= request.DetectionMode != DetectionMode.Fixed;
        if (prepareCalibration && request.Channel.NoiseKind == AcousticNoiseKind.Wav)
            throw new ArgumentException("La calibración sintética requiere ruido blanco, murmullo o silencio. Un WAV circular puede repetir muestras entre calibración y recepción.");
        if (string.IsNullOrWhiteSpace(request.Scenario) || !Enum.IsDefined(request.Mode))
            throw new ArgumentException("Indicá un escenario y modalidad válidos.");
        if (request.RecoverErasures && !request.Hamming ||
            !ValidCriteria(request.Mode, request.StrictFdm, request.SoftFdm, request.AdvancedFdm))
            throw new ArgumentException("La recuperación requiere Hamming. Los criterios de sincronización FDM se eligen por separado.");
        if (!ValidCalibrationOptions(request.DetectionMode, request.Channel, request.CalibrationChannel) ||
            request.AlternatingControl && (request.Mode != ExperimentMode.Fdm || !request.NoTransmissionSeconds.HasValue))
            throw new ArgumentException("Configuración de calibración o control incompatible.");
        // Cada resultado conserva su configuración incluso si el llamador edita sus listas más tarde.
        request.Channel.Validate(FdmBitstreamGenerator.SampleRate);
        request.CalibrationChannel?.Validate(FdmBitstreamGenerator.SampleRate);
        request = request with { Channel = request.Channel with {
            Reflections = Array.AsReadOnly(request.Channel.Reflections.ToArray()),
            Tones = Array.AsReadOnly(request.Channel.Tones.ToArray())
        } };
        if (request.CalibrationChannel is { } calibrationChannel)
            request = request with { CalibrationChannel = calibrationChannel with {
                Reflections = Array.AsReadOnly(calibrationChannel.Reflections.ToArray()),
                Tones = Array.AsReadOnly(calibrationChannel.Tones.ToArray())
            } };
        bool fdm = request.Mode == ExperimentMode.Fdm;
        var timing = TransmissionTiming.For(request.TransmissionProfile);
        if (!fdm && request.TransmissionProfile != TransmissionProfile.Standard)
            throw new ArgumentException("El perfil Robusto está disponible en FDM.", nameof(request));
        int rate = fdm ? FdmBitstreamGenerator.SampleRate : BfskToneGenerator.SampleRate;
        var bfskModem = new BfskTextModem();
        if (fdm) _ = FdmAmplitudeProfiles.Get(request.Profile);
        float[] original;
        int? headerSamples = null;
        if (request.NoTransmissionSeconds is double duration)
        {
            if (!double.IsFinite(duration) || duration is < 0.1 or > AcousticChannelSimulator.MaximumSeconds)
                throw new ArgumentOutOfRangeException(nameof(request), "Control sin transmisión entre 0,1 y 30 segundos.");
            original = new float[(int)Math.Round(duration * rate)];
            if (request.AlternatingControl)
            {
                int symbols = (int)Math.Floor(duration / timing.SymbolSeconds + 1e-9);
                string a = new(Enumerable.Range(0, symbols).Select(i => i % 2 == 0 ? '0' : '1').ToArray());
                string b = new(Enumerable.Range(0, symbols).Select(i => i % 2 == 0 ? '1' : '0').ToArray());
                if (symbols > 0)
                    new FdmToneMixer().GenerateStreams(a, b, timing.SymbolSeconds, symbols,
                        request.Profile).CopyTo(original, 0);
            }
        }
        else
        {
            original = fdm
                ? new FdmBitstreamGenerator(request.TransmissionProfile)
                    .GenerateTextFrames(request.MessageA, request.MessageB, request.Hamming, request.Profile)
                : bfskModem.Generate(request.MessageA, request.Hamming);
            int headerBits = fdm ? FdmBitstreamGenerator.HeaderBits : bfskModem.Build(request.MessageA, request.Hamming).HeaderBitCount;
            headerSamples = (int)Math.Round(headerBits * timing.SymbolSeconds * rate);
        }

        var channel = request.Channel;
        if (prepareCalibration && request.NoTransmissionSeconds.HasValue && !request.AlternatingControl &&
            channel.NoiseLevel == AcousticNoiseLevel.TargetSnr && channel.NoiseKind != AcousticNoiseKind.None)
        {
            // No hay SNR relativa al silencio. La referencia nominal solo fija el entorno sintético.
            double referenceRms = AcousticCalibration.TestAmplitude / Math.Sqrt(2);
            channel = channel with { NoiseLevel = AcousticNoiseLevel.FixedRms,
                FixedNoiseRms = referenceRms * Math.Pow(10, -channel.TargetSnrDb / 20) };
            request = request with { Channel = channel };
        }
        var result = new AcousticChannelSimulator().Apply(original, rate, channel, request.Seed,
            headerSamples, request.Background, token, environmentalNoiseRms: null, maximumSeconds: timing.BufferSeconds);
        var calibration = prepareCalibration
            ? AcousticSimulationCalibration.Create(request, rate, channel, result.Metrics, token)
            : null;
        return new(Observe(request, id, result.Samples, rate, result.Metrics, token, calibration),
            original, result.Samples);
    }

    private static AcousticSimulationTrial Observe(AcousticSimulationRequest request, string id,
        float[] samples, int rate, AcousticChannelMetrics metrics, CancellationToken token,
        AcousticSimulationCalibration? calibration = null)
    {
        AcousticReception[] channels;
        FdmHeaderSearchDiagnostics? diagnostics = null;
        FdmHeaderRanking? ranking = null;
        bool ambiguous = false;
        var detection = new DetectionSettings(request.DetectionMode, calibration?.Profile, CalibrationOrigin.Simulation,
            centralWindow: request.CentralWindow, transmissionProfile: request.TransmissionProfile);
        bool useDefaultDetector = request.DetectionMode == DetectionMode.Fixed && request.CentralWindow == SymbolWindow.Central60 &&
            request.TransmissionProfile == TransmissionProfile.Standard;
        long start = Stopwatch.GetTimestamp();
        long allocationStart = GC.GetAllocatedBytesForCurrentThread();
        TimeSpan elapsed;
        long allocated;
        if (request.Mode == ExperimentMode.Fdm)
        {
            var synchronizer = new FdmFrameSynchronizer(request.FdmCriterion,
                detector: useDefaultDetector ? null : new FdmToneDetector(settings: detection),
                toleratePreambleErasures: !request.StrictFdm);
            var receiver = new FdmTextReceiver(synchronizer);
            var reception = receiver.Receive(samples, rate, token, request.Hamming, request.RecoverErasures);
            elapsed = Stopwatch.GetElapsedTime(start);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            var sync = reception.Synchronization;
            diagnostics = sync.SearchDiagnostics;
            ranking = sync.Ranking;
            ambiguous = sync.IsAmbiguous;
            var measured = request.NoTransmissionSeconds is null
                ? FdmExperimentAnalyzer.EvaluateReception(samples, rate, request.MessageA, request.MessageB,
                    request.Hamming, request.RecoverErasures, Source, request.Profile, reception, token,
                    receiverDecoder: synchronizer.Decoder)
                : null;
            channels = [
                new("A", reception.ChannelA.HeaderValid ? sync.StartFor(true) : null, sync.ChannelA?.ToleratedPreambleErasures, measured?.ChannelA, reception.ChannelA)
                { Header = sync.ChannelA?.Header },
                new("B", reception.ChannelB.HeaderValid ? sync.StartFor(false) : null, sync.ChannelB?.ToleratedPreambleErasures, measured?.ChannelB, reception.ChannelB)
                { Header = sync.ChannelB?.Header }
            ];
        }
        else
        {
            var detector = useDefaultDetector ? null : new BfskToneDetector(settings: detection);
            var received = new BfskTextReceiver(detector: detector).Receive(samples, rate, token, request.Hamming, request.RecoverErasures);
            elapsed = Stopwatch.GetElapsedTime(start);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            var measured = request.NoTransmissionSeconds is null
                ? BfskExperimentMeasurement.Evaluate(samples, rate, request.MessageA, "A", new BfskTextModem().Build(request.MessageA, request.Hamming),
                    received, request.Hamming, request.RecoverErasures, token, detector)
                : null;
            channels = [new("A", received.Synchronization.StartSeconds, null, measured, received.Channel)
                { Header = received.Synchronization.Header }];
        }

        return new(id, request, rate, metrics, Array.AsReadOnly(channels), ambiguous, diagnostics)
        {
            Ranking = ranking, ReceiverElapsed = elapsed, ReceiverAllocatedBytes = allocated, Calibration = calibration,
            DetectionStatus = detection.Status(rate, singleChannel: request.Mode == ExperimentMode.Bfsk)
        };
    }

    public static AcousticSimulationSeries RunSeries(AcousticSimulationRequest request, int repetitions, AcousticSweep sweep,
        IProgress<(int Completed, int Total)>? progress = null, CancellationToken token = default,
        bool compareFdmCriteria = false, bool includeAdvanced = false, bool compareDetectionModes = false)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Channel);
        if (repetitions is < 1 or > MaximumRepetitions) throw new ArgumentOutOfRangeException(nameof(repetitions));
        if (includeAdvanced && !compareFdmCriteria || compareFdmCriteria &&
            (request.Mode != ExperimentMode.Fdm || request.StrictFdm || request.SoftFdm || request.AdvancedFdm))
            throw new ArgumentException("La comparación pareada parte del criterio FDM de referencia.");
        if (compareDetectionModes && (compareFdmCriteria || request.DetectionMode != DetectionMode.Fixed))
            throw new ArgumentException("La comparación de detectores parte del modo fijo con un único criterio de sincronización.");
        if (sweep == AcousticSweep.Profile && request.Mode != ExperimentMode.Fdm)
            throw new ArgumentException("El barrido de amplitud usa perfiles FDM.");
        if (sweep is AcousticSweep.Attenuation or AcousticSweep.Profile &&
            request.Channel.NoiseKind != AcousticNoiseKind.None && request.Channel.NoiseLevel != AcousticNoiseLevel.FixedRms)
            throw new ArgumentException("Para comparar amplitudes o atenuación, elegí ruido de RMS fijo o desactivá el ruido.");
        (string Label, AcousticSimulationRequest Request)[] settings = sweep switch
        {
            AcousticSweep.None => [(request.Scenario, request)],
            AcousticSweep.Snr => new[] { 30, 20, 15, 10, 5, 0, -5, -10 }.Select(db =>
                ($"SNR {db} dB", request with { Channel = request.Channel with {
                    NoiseKind = request.Channel.NoiseKind == AcousticNoiseKind.None ? AcousticNoiseKind.White : request.Channel.NoiseKind,
                    NoiseLevel = AcousticNoiseLevel.TargetSnr, TargetSnrDb = db } })).ToArray(),
            AcousticSweep.Attenuation => new[] { 0, 6, 12, 20, 30, 40 }.Select(db =>
                ($"Atenuación {db} dB", request with { Channel = request.Channel with { AttenuationDb = db } })).ToArray(),
            AcousticSweep.Profile => FdmAmplitudeProfiles.All.Select(p =>
                (p.Name, request with { Profile = p.Profile })).ToArray(),
            _ => throw new ArgumentOutOfRangeException(nameof(sweep))
        };
        int total = settings.Length * repetitions * (includeAdvanced || compareDetectionModes ? 3 : compareFdmCriteria ? 2 : 1);
        var trials = new List<AcousticSimulationTrial>(total);
        var groups = new List<AcousticSimulationGroup>(settings.Length);
        AcousticSimulationRun? first = null;
        int completed = 0;
        progress?.Report((0, total));
        for (int group = 0; group < settings.Length; group++)
        {
            var setting = settings[group];
            var members = new List<AcousticSimulationTrial>(repetitions);
            List<AcousticSimulationTrial>? second = compareFdmCriteria || compareDetectionModes ? new(repetitions) : null;
            List<AcousticSimulationTrial>? third = includeAdvanced || compareDetectionModes ? new(repetitions) : null;
            for (int i = 0; i < repetitions; i++)
            {
                token.ThrowIfCancellationRequested();
                string id = $"SIM-{group + 1:00}-{i + 1:00}";
                var run = RunTrial(setting.Request with { Seed = unchecked(request.Seed + i) }, id, token, compareDetectionModes);
                first ??= run;
                members.Add(run.Trial);
                progress?.Report((++completed, total));
                if (second is not null)
                {
                    var variant = compareDetectionModes ? run.Trial.Request with { DetectionMode = DetectionMode.AdaptiveNoise }
                        : run.Trial.Request with { SoftFdm = true };
                    second.Add(Observe(variant, id + (compareDetectionModes ? "-RUIDO" : "-BLANDO"), run.Degraded,
                        run.Trial.SampleRate, run.Trial.Channel, token, run.Trial.Calibration));
                    progress?.Report((++completed, total));
                }
                if (third is not null)
                {
                    var variant = compareDetectionModes ? run.Trial.Request with { DetectionMode = DetectionMode.AdaptiveFull }
                        : run.Trial.Request with { AdvancedFdm = true };
                    third.Add(Observe(variant, id + (compareDetectionModes ? "-COMPLETO" : "-AVANZADO"), run.Degraded,
                        run.Trial.SampleRate, run.Trial.Channel, token, run.Trial.Calibration));
                    progress?.Report((++completed, total));
                }
            }
            trials.AddRange(members);
            groups.Add(AcousticSimulationGroup.From(setting.Label + (compareDetectionModes ? " · fijo" :
                second is null ? "" : " · referencia"), members[0].Request, members));
            if (second is not null)
            {
                trials.AddRange(second);
                groups.Add(AcousticSimulationGroup.From(setting.Label + (compareDetectionModes ? " · ruido" : " · blando"),
                    second[0].Request, second));
            }
            if (third is not null)
            {
                trials.AddRange(third);
                groups.Add(AcousticSimulationGroup.From(setting.Label + (compareDetectionModes ? " · completo" : " · avanzado"),
                    third[0].Request, third));
            }
        }
        token.ThrowIfCancellationRequested();
        return new(trials.AsReadOnly(), groups.AsReadOnly(), first!);
    }

    internal static bool ValidCriteria(ExperimentMode mode, bool strict, bool soft, bool advanced)
    {
        int selected = (strict ? 1 : 0) + (soft ? 1 : 0) + (advanced ? 1 : 0);
        return selected == 0 || selected == 1 && mode == ExperimentMode.Fdm;
    }

    internal static bool ValidCalibrationOptions(DetectionMode mode, AcousticChannelConfiguration evaluation,
        AcousticChannelConfiguration? calibration) => Enum.IsDefined(mode) &&
        (mode == DetectionMode.Fixed || evaluation.NoiseKind != AcousticNoiseKind.Wav) && (calibration is null ||
            calibration.NoiseKind != AcousticNoiseKind.Wav && evaluation.NoiseKind != AcousticNoiseKind.Wav &&
            (calibration.NoiseKind == AcousticNoiseKind.None || calibration.NoiseLevel == AcousticNoiseLevel.FixedRms));
}
