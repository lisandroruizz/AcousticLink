namespace AcousticLink.App.Signals;

public enum FdmSynchronizationState { Failed, Partial, Complete }
public enum FdmSynchronizationCriterion { Reference, Soft, Advanced }

public sealed record FdmSynchronizedChannel(bool HeaderValid, BfskSequenceResult Header, BfskSequenceResult Data)
{
    public double? StartSeconds { get; init; }
    public int? ToleratedPreambleErasures => HeaderValid
        ? Header.Symbols.Take(BfskFrameBuilder.Preamble.Length).Count(symbol => symbol.Detection.Bit is null)
        : null;
}

// Cuenta posiciones evaluadas (incluido el refinamiento), no tramas ni mensajes.
public sealed record FdmHeaderSearchDiagnostics(int EvaluatedPositions, int PositionsWithExactMarker,
    int AcceptedPositions, int AcceptedChannelHeaders, int ChannelsOverErasureLimit)
{
    public FdmAcquisitionDiagnostics? Acquisition { get; init; }
}

public sealed record FdmHeaderRanking(double ConventionalScore, double? MeanErasureSupport, int SupportedErasures,
    int ReferenceStartSample, int SelectedStartSample);

public sealed record FdmSynchronizationResult(FdmSynchronizationState State, double? StartSeconds,
    double? DataStartSeconds, FdmSynchronizedChannel? ChannelA, FdmSynchronizedChannel? ChannelB, string Reason)
{
    public bool IsAmbiguous { get; init; }
    public FdmHeaderSearchDiagnostics? SearchDiagnostics { get; init; }
    public FdmHeaderRanking? Ranking { get; init; }
    public FdmSynchronizationCriterion Criterion { get; init; }
    public TransmissionProfile TransmissionProfile { get; init; }
    public bool HasPendingSearch { get; init; }
    internal int? EarlierStartA { get; init; }
    internal int? EarlierStartB { get; init; }
    public double? StartFor(bool channelA) => (channelA ? ChannelA : ChannelB)?.StartSeconds ?? StartSeconds;
    public double? DataStartFor(bool channelA) => StartFor(channelA) +
        FdmBitstreamGenerator.HeaderBits * TransmissionTiming.For(TransmissionProfile).SymbolSeconds;
}

public sealed partial class FdmFrameSynchronizer
{
    // Misma estrategia temporal del sincronizador BFSK: búsqueda a 20 ms y ajuste a 1 ms.
    private const double CoarseStepSeconds = 0.02;
    private const double FineStepSeconds = 0.001;
    private const int MaximumPreambleErasures = 2;
    private const double MaximumConventionalScoreLoss = 0.0001;
    private static readonly string HeaderBits = BfskFrameBuilder.Preamble + BfskFrameBuilder.StartMarker;
    private static readonly int PreambleLength = BfskFrameBuilder.Preamble.Length;
    private readonly FdmToneDetector detector;
    private readonly FdmSequenceDecoder decoder;
    internal FdmSequenceDecoder Decoder => decoder;
    public TransmissionTiming Timing => decoder.Timing;
    private readonly int erasureLimit;
    private readonly bool useSoftEvidence;
    public FdmSynchronizationCriterion Criterion { get; }
    private sealed record Candidate(int Position, bool ValidA, bool ValidB, int Erasures, double Score,
        int ErasedA, int ErasedB, int SupportedA, int SupportedB, double Support)
    {
        public int ValidChannels => (ValidA ? 1 : 0) + (ValidB ? 1 : 0);
        public double ScoreA { get; init; }
        public double ScoreB { get; init; }
    }

    private sealed class SearchTally
    {
        public int Evaluated, ExactMarker, AcceptedPositions, AcceptedHeaders, ExcessErasures;
        public FdmHeaderSearchDiagnostics Snapshot() => new(Evaluated, ExactMarker, AcceptedPositions,
            AcceptedHeaders, ExcessErasures);
        public string FailureReason => ExcessErasures > 0
            ? "Sin cabecera aceptable: hubo marcadores exactos con exceso de borrados en el preámbulo."
            : ExactMarker > 0 ? "Sin cabecera aceptable: preámbulo incompatible con el protocolo."
                : "Sin cabecera aceptable: ningún marcador exacto y concluyente.";
    }

    public FdmFrameSynchronizer(FdmToneDetector? detector = null) : this(true, detector) { }

    // Mismo buscador en modo estricto para comparar sobre las mismas muestras.
    public FdmFrameSynchronizer(bool toleratePreambleErasures, FdmToneDetector? detector = null, bool useSoftEvidence = false)
        : this(useSoftEvidence ? FdmSynchronizationCriterion.Soft : FdmSynchronizationCriterion.Reference,
            detector, toleratePreambleErasures) { }

    public FdmFrameSynchronizer(FdmSynchronizationCriterion criterion, FdmToneDetector? detector = null,
        bool toleratePreambleErasures = true)
    {
        if (!Enum.IsDefined(criterion) || criterion != FdmSynchronizationCriterion.Reference && !toleratePreambleErasures)
            throw new ArgumentException("El criterio requiere un preámbulo tolerante.", nameof(criterion));
        this.detector = detector ?? new FdmToneDetector();
        decoder = new FdmSequenceDecoder(this.detector);
        erasureLimit = toleratePreambleErasures ? MaximumPreambleErasures : 0;
        Criterion = criterion;
        useSoftEvidence = criterion == FdmSynchronizationCriterion.Soft;
    }

    public FdmSynchronizationResult Find(ReadOnlySpan<float> samples, int sampleRate, int dataBitCount,
        CancellationToken cancellationToken = default)
    {
        if (dataBitCount < 1 || dataBitCount > BfskFrameBuilder.MaximumDataBits)
            throw new ArgumentOutOfRangeException(nameof(dataBitCount), "Se requieren entre 1 y 16 bits de datos por canal.");
        return FindCore(samples, sampleRate, dataBitCount, cancellationToken);
    }

    public FdmSynchronizationResult FindHeaders(ReadOnlySpan<float> samples, int sampleRate,
        CancellationToken cancellationToken = default) => FindCore(samples, sampleRate, 0, cancellationToken);

    private FdmSynchronizationResult FindCore(ReadOnlySpan<float> samples, int sampleRate, int dataBitCount,
        CancellationToken cancellationToken)
    {
        if (sampleRate <= 2 * FdmToneMixer.ChannelBBit1Frequency)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        cancellationToken.ThrowIfCancellationRequested();
        foreach (float value in samples)
            if (!float.IsFinite(value)) throw new ArgumentException("Las muestras deben ser finitas.", nameof(samples));

        double step = Timing.SymbolSeconds * sampleRate;
        double requiredSamples = Math.Round((HeaderBits.Length + dataBitCount) * step);
        var tally = new SearchTally();
        if (requiredSamples > samples.Length)
            return Failure("Grabación insuficiente o truncada para las tramas esperadas.", tally) with { Criterion = Criterion };
        int lastStart = samples.Length - (int)requiredSamples;
        if (Criterion == FdmSynchronizationCriterion.Advanced)
            return new CorrelationSearch(this, sampleRate).Advance(samples, lastStart, true, samples.Length,
                dataBitCount, cancellationToken);
        int coarseStep = Math.Max(1, (int)Math.Round(CoarseStepSeconds * Timing.Scale * sampleRate));
        int fineStep = Math.Max(1, (int)Math.Round(FineStepSeconds * Timing.Scale * sampleRate));
        var groups = new List<Candidate>();
        int lastMatch = -1;
        for (int position = 0; ; position = Math.Min(lastStart, position + coarseStep))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = Evaluate(samples, sampleRate, position, tally, cancellationToken);
            if (candidate is not null)
            {
                if (lastMatch < 0 || position - lastMatch > step) groups.Add(candidate);
                else if (Better(candidate, groups[^1])) groups[^1] = candidate;
                lastMatch = position;
            }
            if (position == lastStart) break;
        }
        if (groups.Count == 0) return Failure(tally.FailureReason, tally) with { Criterion = Criterion };
        if (groups.Count > 1) return Failure("Sincronización ambigua: varias tramas o cabeceras separadas.", tally) with { IsAmbiguous = true, Criterion = Criterion };

        Candidate best = groups[0];
        List<Candidate>? neighbors = useSoftEvidence ? [] : null;
        int begin = Math.Max(0, best.Position - coarseStep);
        int end = Math.Min(lastStart, best.Position + coarseStep);
        for (int position = begin; ; position = Math.Min(end, position + fineStep))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = Evaluate(samples, sampleRate, position, tally, cancellationToken);
            if (candidate is not null)
            {
                neighbors?.Add(candidate);
                if (Better(candidate, best)) best = candidate;
            }
            if (position == end) break;
        }

        var selected = SelectRefined(best, neighbors, fineStep);
        return Recover(samples, sampleRate, selected, best.Position, dataBitCount, cancellationToken)
            with { SearchDiagnostics = tally.Snapshot() };
    }

    private FdmSynchronizationResult Recover(ReadOnlySpan<float> samples, int sampleRate, Candidate candidate,
        int referencePosition, int dataBitCount, CancellationToken cancellationToken)
    {
        double start = candidate.Position / (double)sampleRate;
        double dataStart = start + HeaderBits.Length * Timing.SymbolSeconds;
        var recovered = dataBitCount == 0 ? decoder.DecodeHeaders(samples, sampleRate, start, cancellationToken)
            : decoder.DecodeFrameSymbols(samples, sampleRate, start, dataBitCount);
        FdmSynchronizedChannel Split(BfskSequenceResult channel, bool valid)
        {
            var head = new BfskSequenceResult(Array.AsReadOnly(channel.Symbols.Take(HeaderBits.Length).ToArray()));
            var data = new BfskSequenceResult(Array.AsReadOnly(channel.Symbols.Skip(HeaderBits.Length).ToArray()));
            return new(valid, head, data) { StartSeconds = valid ? start : null };
        }
        // Reutiliza la aceptación por canal y conserva las decisiones de las mismas ventanas centrales.
        var a = Split(recovered.ChannelA, candidate.ValidA);
        var b = Split(recovered.ChannelB, candidate.ValidB);
        int supported = 0;
        double support = 0;
        void Summarize(FdmSynchronizedChannel channel)
        {
            if (!channel.HeaderValid) return;
            for (int i = 0; i < PreambleLength; i++)
            {
                var detection = channel.Header.Symbols[i].Detection;
                if (detection.Bit is null && detection.Evidence.SupportFor(HeaderBits[i] - '0') is double value)
                {
                    supported++;
                    support += value;
                }
            }
        }
        Summarize(a);
        Summarize(b);
        bool complete = a.HeaderValid && b.HeaderValid;
        static string Describe(FdmSynchronizedChannel channel) => channel.ToleratedPreambleErasures switch
        {
            null => "cabecera incompatible",
            0 => "cabecera exacta",
            int count => $"cabecera aceptada con {count} borrado(s) en el preámbulo"
        };
        return new(complete ? FdmSynchronizationState.Complete : FdmSynchronizationState.Partial,
            start, dataStart, a, b, $"Sincronización {(complete ? "completa" : "parcial")}. " +
                $"A: {Describe(a)}. B: {Describe(b)}. " +
                (dataBitCount == 0 ? "Longitud y datos todavía sin analizar." : "Datos observados sin verificar su integridad."))
        { Criterion = Criterion, TransmissionProfile = Timing.Profile,
            Ranking = new(candidate.Score, supported > 0 ? support / supported : null, supported, referencePosition, candidate.Position) };
    }

    // Conserva la grilla gruesa, agrupación y refinamiento del método manual.
    // Solo evalúa nuevos inicios completos; el extremo no alineado se incorpora al finalizar.
    public HeaderSearch CreateHeaderSearch(int sampleRate) => new(this, sampleRate);
    public sealed class HeaderSearch
    {
        private readonly FdmFrameSynchronizer owner;
        private readonly CorrelationSearch? correlation;
        private readonly int rate, coarse, fine, headerSamples;
        private readonly List<Candidate> groups = [];
        private readonly SearchTally tally = new();
        private int next, lastMatch = -1, previousCount;
        private Candidate? refinedFrom;
        private Candidate? refiningBest;
        private readonly List<Candidate>? neighbors;
        private int nextFine, endFine;
        private bool finePending;
        private FdmSynchronizationResult? cached;
        public int EvaluatedStarts => correlation?.EvaluatedStarts ?? tally.Evaluated;
        internal int? SafeDiscardStart(bool discardAmbiguousGroup) => correlation?.SafeDiscardStart(discardAmbiguousGroup);
        internal HeaderSearch(FdmFrameSynchronizer owner, int rate)
        {
            if (rate <= 2 * FdmToneMixer.ChannelBBit1Frequency) throw new ArgumentOutOfRangeException(nameof(rate));
            this.owner = owner; this.rate = rate;
            neighbors = owner.useSoftEvidence ? [] : null;
            coarse = Math.Max(1, (int)Math.Round(CoarseStepSeconds * owner.Timing.Scale * rate));
            fine = Math.Max(1, (int)Math.Round(FineStepSeconds * owner.Timing.Scale * rate));
            headerSamples = (int)Math.Round(FdmBitstreamGenerator.HeaderBits * owner.Timing.SymbolSeconds * rate);
            if (owner.Criterion == FdmSynchronizationCriterion.Advanced) correlation = new(owner, rate);
        }
        public FdmSynchronizationResult Advance(ReadOnlySpan<float> samples, bool final = false, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (samples.Length < previousCount) throw new ArgumentException("El prefijo no puede retroceder.");
            int addedSamples = samples.Length - previousCount;
            previousCount = samples.Length;
            int last = samples.Length - headerSamples;
            if (correlation is not null) return correlation.Advance(samples, last, final, addedSamples, 0, token);
            void Add(Candidate? candidate, int position)
            {
                if (candidate is null) return;
                if (lastMatch < 0 || position - lastMatch > owner.Timing.SymbolSeconds * rate) groups.Add(candidate);
                else if (Better(candidate, groups[^1])) groups[^1] = candidate;
                lastMatch = position;
            }
            while (next <= last)
            {
                token.ThrowIfCancellationRequested();
                Add(owner.Evaluate(samples, rate, next, tally, token), next); next += coarse;
            }
            if (final && last >= 0 && last % coarse != 0) Add(owner.Evaluate(samples, rate, last, tally, token), last);
            if (groups.Count == 0)
                return Failure(last < 0 ? "Grabación insuficiente para contener la cabecera." : tally.FailureReason, tally) with { Criterion = owner.Criterion };
            if (groups.Count > 1) return Failure("Sincronización ambigua: varias cabeceras separadas.", tally) with { IsAmbiguous = true, Criterion = owner.Criterion };
            // Esperar a que cierre el grupo evita fijar el borde inicial de una cabecera todavía incompleta.
            if (!final && last < lastMatch + (int)Math.Ceiling(owner.Timing.SymbolSeconds * rate) + coarse)
                return Failure("Candidata completa en evaluación temporal; cabecera todavía no confirmada.", tally) with { Criterion = owner.Criterion };
            var best = groups[0];
            if (!final && best == refinedFrom && cached is not null)
                return cached with { SearchDiagnostics = tally.Snapshot() };
            if (best != refinedFrom || !finePending)
            {
                refinedFrom = best; refiningBest = best; cached = null;
                neighbors?.Clear();
                nextFine = Math.Max(0, best.Position - coarse);
                endFine = Math.Min(last, best.Position + coarse);
                finePending = true;
            }
            // Conservar las mismas posiciones y criterios; repartir la grilla según el audio nuevo.
            int budget = final ? int.MaxValue : Math.Min(12, Math.Max(1, addedSamples / Math.Max(1, rate / 200)));
            while (finePending && budget-- > 0)
            {
                token.ThrowIfCancellationRequested();
                int position = nextFine;
                var candidate = owner.Evaluate(samples, rate, position, tally, token);
                if (candidate is not null)
                {
                    neighbors?.Add(candidate);
                    if (Better(candidate, refiningBest!)) refiningBest = candidate;
                }
                if (position == endFine) finePending = false;
                else nextFine = Math.Min(endFine, position + fine);
            }
            if (finePending) return Failure("Candidata completa en refinamiento temporal; cabecera todavía no confirmada.", tally) with { Criterion = owner.Criterion };
            var reference = refiningBest!;
            var selected = SelectRefined(reference, neighbors, fine);
            neighbors?.Clear();
            return cached = owner.Recover(samples, rate, selected, reference.Position, 0, token)
                with { SearchDiagnostics = tally.Snapshot() };
        }
    }

    private Candidate? Evaluate(ReadOnlySpan<float> samples, int rate, int position, SearchTally tally, CancellationToken token,
        CorrelationSearch? acquisition = null)
    {
        tally.Evaluated++;
        bool validA = true, validB = true;
        double origin = (position / (double)rate) * rate;
        double step = Timing.SymbolSeconds * rate;
        // Un marcador rechazado descarta ese canal sin evaluar el preámbulo.
        for (int i = PreambleLength; i < HeaderBits.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var symbol = acquisition is null ? decoder.DetectSymbol(samples, rate, origin, step, i, out _, out _)
                : acquisition.Observe(samples, origin, step, i);
            int expected = HeaderBits[i] - '0';
            validA &= symbol.ChannelA.Bit == expected;
            validB &= symbol.ChannelB.Bit == expected;
            if (!validA && !validB) return null;
        }
        tally.ExactMarker++;
        int erasuresA = 0, erasuresB = 0, erasedMaskA = 0, erasedMaskB = 0;
        int supportedA = 0, supportedB = 0;
        double supportA = 0, supportB = 0;
        for (int i = 0; i < PreambleLength; i++)
        {
            token.ThrowIfCancellationRequested();
            var symbol = acquisition is null ? decoder.DetectSymbol(samples, rate, origin, step, i, out _, out _)
                : acquisition.Observe(samples, origin, step, i);
            int expected = HeaderBits[i] - '0';
            if (validA) validA = CheckPreamble(symbol.ChannelA.Bit, expected, i, ref erasuresA, ref erasedMaskA, tally);
            if (validB) validB = CheckPreamble(symbol.ChannelB.Bit, expected, i, ref erasuresB, ref erasedMaskB, tally);
            if (!validA && !validB) return null;
            if (useSoftEvidence)
            {
                if (validA) AccumulateSupport(symbol.ChannelA, expected, i, ref supportedA, ref supportA);
                if (validB) AccumulateSupport(symbol.ChannelB, expected, i, ref supportedB, ref supportB);
            }
        }

        // Afinar con intervalos completos penaliza ventanas que mezclan símbolos vecinos.
        // Solo aportan contraste los símbolos concluyentes de los canales aceptados.
        double score = 0, sumA = 0, sumB = 0;
        for (int i = 0; i < HeaderBits.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            bool scoreA = validA && (erasedMaskA & (1 << i)) == 0;
            bool scoreB = validB && (erasedMaskB & (1 << i)) == 0;
            if (!scoreA && !scoreB) continue;
            int begin = (int)Math.Round(origin + i * step);
            int end = (int)Math.Round(origin + (i + 1) * step);
            var result = acquisition is null ? detector.Analyze(samples.Slice(begin, end - begin), rate)
                : acquisition.ObserveWindow(samples, begin, end - begin);
            if (scoreA) { double value = Contrast(result.ChannelA, HeaderBits[i]); score += value; sumA += value; }
            if (scoreB) { double value = Contrast(result.ChannelB, HeaderBits[i]); score += value; sumB += value; }
        }
        int validChannels = (validA ? 1 : 0) + (validB ? 1 : 0);
        int erasures = (validA ? erasuresA : 0) + (validB ? erasuresB : 0);
        tally.AcceptedPositions++;
        tally.AcceptedHeaders += validChannels;
        return new(position, validA, validB, erasures, score / (HeaderBits.Length * validChannels - erasures),
            validA ? erasedMaskA : 0, validB ? erasedMaskB : 0,
            validA ? supportedA : 0, validB ? supportedB : 0, (validA ? supportA : 0) + (validB ? supportB : 0))
        { ScoreA = sumA / (HeaderBits.Length - erasuresA), ScoreB = sumB / (HeaderBits.Length - erasuresB) };
    }

    private static void AccumulateSupport(BfskDetectionResult detection, int expectedBit, int index,
        ref int supportedMask, ref double support)
    {
        if (detection.Bit is not null || detection.Evidence.SupportFor(expectedBit) is not double value) return;
        supportedMask |= 1 << index;
        support += value;
    }

    private static Candidate SelectRefined(Candidate reference, List<Candidate>? neighbors, int fineStep)
    {
        if (neighbors is null || (reference.SupportedA | reference.SupportedB) == 0) return reference;
        var selected = reference;
        foreach (var candidate in neighbors)
        {
            // No desplazar hacia adelante: el buscador de cabecera desconoce el final del bloque.
            if (candidate.Position > reference.Position || reference.Position - candidate.Position > fineStep ||
                candidate.ValidA != reference.ValidA || candidate.ValidB != reference.ValidB ||
                candidate.ErasedA != reference.ErasedA || candidate.ErasedB != reference.ErasedB ||
                candidate.SupportedA != reference.SupportedA || candidate.SupportedB != reference.SupportedB ||
                candidate.Score < reference.Score - MaximumConventionalScoreLoss)
                continue;
            if (candidate.Support > selected.Support ||
                (candidate.Support == selected.Support && Better(candidate, selected)))
                selected = candidate;
        }
        return selected;
    }

    private bool CheckPreamble(int? decision, int expected, int index, ref int erasures, ref int erasedMask, SearchTally tally)
    {
        if (decision.HasValue) return decision == expected;
        if (++erasures > erasureLimit)
        {
            tally.ExcessErasures++;
            return false;
        }
        erasedMask |= 1 << index;
        return true;
    }

    private static double Contrast(BfskDetectionResult result, char bit)
    {
        if (result.Adaptive is { } adaptive)
            return adaptive.Adjusted.SupportFor(bit - '0') ?? 0;
        double total = result.Energy0 + result.Energy1;
        double difference = bit == '0' ? result.Energy0 - result.Energy1 : result.Energy1 - result.Energy0;
        return total > 0 ? difference / total : 0;
    }

    private static bool Better(Candidate candidate, Candidate current)
    {
        if (candidate.ValidChannels != current.ValidChannels) return candidate.ValidChannels > current.ValidChannels;
        // Cerrar un borrado con el borde de un tono no justifica desplazar el reloj de toda la trama.
        if (candidate.Score != current.Score) return candidate.Score > current.Score;
        return candidate.Erasures < current.Erasures;
    }

    private static FdmSynchronizationResult Failure(string reason, SearchTally tally) =>
        new(FdmSynchronizationState.Failed, null, null, null, null, reason) { SearchDiagnostics = tally.Snapshot() };
}
