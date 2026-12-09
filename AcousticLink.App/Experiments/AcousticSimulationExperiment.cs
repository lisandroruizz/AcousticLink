using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public enum AcousticSweep { None, Snr, Attenuation, Profile }

public sealed record AcousticSimulationRequest(string Scenario, ExperimentMode Mode, string MessageA, string MessageB,
    bool Hamming, bool RecoverErasures, FdmAmplitudeProfile Profile, AcousticChannelConfiguration Channel, int Seed)
{
    public bool StrictFdm { get; init; }
    public AcousticNoiseRecording? Background { get; init; }
    public double? NoTransmissionSeconds { get; init; }
}

public sealed record AcousticReception(string Name, double? StartSeconds, int? PreambleErasures,
    FdmChannelExperiment? Measurement, FdmTextChannelResult Reception)
{
    public bool Valid => Reception.State == FdmTextReceiveState.Valid && Reception.CrcValid == true;
    public bool? MatchesReference => Measurement is { } measured && Valid
        ? measured.ExpectedMessage == Reception.Text : null;
}

public sealed record AcousticSimulationTrial(string Id, AcousticSimulationRequest Request, int SampleRate,
    AcousticChannelMetrics Channel, IReadOnlyList<AcousticReception> Channels, bool Ambiguous,
    FdmHeaderSearchDiagnostics? HeaderSearch)
{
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

    private static AcousticSimulationRun RunTrial(AcousticSimulationRequest request, string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Scenario) || !Enum.IsDefined(request.Mode))
            throw new ArgumentException("Indicá un escenario y modalidad válidos.");
        if (request.RecoverErasures && !request.Hamming || request.StrictFdm && request.Mode != ExperimentMode.Fdm)
            throw new ArgumentException("La recuperación requiere Hamming y el criterio estricto solo aplica a FDM.");
        ArgumentNullException.ThrowIfNull(request.Channel);
        // Cada resultado conserva su configuración incluso si el llamador edita sus listas más tarde.
        request.Channel.Validate(FdmBitstreamGenerator.SampleRate);
        request = request with { Channel = request.Channel with {
            Reflections = Array.AsReadOnly(request.Channel.Reflections.ToArray()),
            Tones = Array.AsReadOnly(request.Channel.Tones.ToArray())
        } };
        bool fdm = request.Mode == ExperimentMode.Fdm;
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
        }
        else
        {
            original = fdm
                ? new FdmBitstreamGenerator().GenerateTextFrames(request.MessageA, request.MessageB, request.Hamming, request.Profile)
                : bfskModem.Generate(request.MessageA, request.Hamming);
            int headerBits = fdm ? FdmBitstreamGenerator.HeaderBits : bfskModem.Build(request.MessageA, request.Hamming).HeaderBitCount;
            headerSamples = (int)Math.Round(headerBits * FdmSequenceDecoder.SymbolDurationSeconds * rate);
        }

        var result = new AcousticChannelSimulator().Apply(original, rate, request.Channel, request.Seed,
            headerSamples, request.Background, token);
        var samples = result.Samples;
        AcousticReception[] channels;
        FdmHeaderSearchDiagnostics? diagnostics = null;
        bool ambiguous = false;
        if (fdm)
        {
            var receiver = new FdmTextReceiver();
            var reception = request.StrictFdm
                ? receiver.ReceiveSynchronized(samples, rate, new FdmFrameSynchronizer(false).FindHeaders(samples, rate, token),
                    token, request.Hamming, request.RecoverErasures)
                : receiver.Receive(samples, rate, token, request.Hamming, request.RecoverErasures);
            var sync = reception.Synchronization;
            diagnostics = sync.SearchDiagnostics;
            ambiguous = sync.IsAmbiguous;
            var measured = request.NoTransmissionSeconds is null
                ? FdmExperimentAnalyzer.EvaluateReception(samples, rate, request.MessageA, request.MessageB,
                    request.Hamming, request.RecoverErasures, Source, request.Profile, reception, token)
                : null;
            channels = [
                new("A", reception.ChannelA.HeaderValid ? sync.StartSeconds : null, sync.ChannelA?.ToleratedPreambleErasures, measured?.ChannelA, reception.ChannelA),
                new("B", reception.ChannelB.HeaderValid ? sync.StartSeconds : null, sync.ChannelB?.ToleratedPreambleErasures, measured?.ChannelB, reception.ChannelB)
            ];
        }
        else
        {
            var received = new BfskTextReceiver().Receive(samples, rate, token, request.Hamming, request.RecoverErasures);
            var measured = request.NoTransmissionSeconds is null
                ? BfskExperimentMeasurement.Evaluate(samples, rate, request.MessageA, "A", bfskModem.Build(request.MessageA, request.Hamming),
                    received, request.Hamming, request.RecoverErasures, token)
                : null;
            channels = [new("A", received.Synchronization.StartSeconds, null, measured, received.Channel)];
        }

        return new(new(id, request, rate, result.Metrics, Array.AsReadOnly(channels), ambiguous, diagnostics), original, samples);
    }

    public static AcousticSimulationSeries RunSeries(AcousticSimulationRequest request, int repetitions, AcousticSweep sweep,
        IProgress<(int Completed, int Total)>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Channel);
        if (repetitions is < 1 or > MaximumRepetitions) throw new ArgumentOutOfRangeException(nameof(repetitions));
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
        int total = settings.Length * repetitions;
        var trials = new List<AcousticSimulationTrial>(total);
        var groups = new List<AcousticSimulationGroup>(settings.Length);
        AcousticSimulationRun? first = null;
        progress?.Report((0, total));
        for (int group = 0; group < settings.Length; group++)
        {
            var setting = settings[group];
            var members = new List<AcousticSimulationTrial>(repetitions);
            for (int i = 0; i < repetitions; i++)
            {
                token.ThrowIfCancellationRequested();
                var run = RunTrial(setting.Request with { Seed = unchecked(request.Seed + i) }, $"SIM-{group + 1:00}-{i + 1:00}", token);
                first ??= run;
                members.Add(run.Trial);
                trials.Add(run.Trial);
                progress?.Report((trials.Count, total));
            }
            groups.Add(AcousticSimulationGroup.From(setting.Label, members[0].Request, members));
        }
        token.ThrowIfCancellationRequested();
        return new(trials.AsReadOnly(), groups.AsReadOnly(), first!);
    }
}
