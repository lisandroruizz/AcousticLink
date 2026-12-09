namespace AcousticLink.App.Signals;

public enum FdmSynchronizationState { Failed, Partial, Complete }

public sealed record FdmSynchronizedChannel(bool HeaderValid, BfskSequenceResult Header, BfskSequenceResult Data)
{
    public int? ToleratedPreambleErasures => HeaderValid
        ? Header.Symbols.Take(BfskFrameBuilder.Preamble.Length).Count(symbol => symbol.Detection.Bit is null)
        : null;
}

// Cuenta posiciones evaluadas (incluido el refinamiento), no tramas ni mensajes.
public sealed record FdmHeaderSearchDiagnostics(int EvaluatedPositions, int PositionsWithExactMarker,
    int AcceptedPositions, int AcceptedChannelHeaders, int ChannelsOverErasureLimit);

public sealed record FdmSynchronizationResult(FdmSynchronizationState State, double? StartSeconds,
    double? DataStartSeconds, FdmSynchronizedChannel? ChannelA, FdmSynchronizedChannel? ChannelB, string Reason)
{
    public bool IsAmbiguous { get; init; }
    public FdmHeaderSearchDiagnostics? SearchDiagnostics { get; init; }
}

public sealed class FdmFrameSynchronizer
{
    // Misma estrategia temporal del sincronizador BFSK: búsqueda a 20 ms y ajuste a 1 ms.
    private const double CoarseStepSeconds = 0.02;
    private const double FineStepSeconds = 0.001;
    private const int MaximumPreambleErasures = 2;
    private static readonly string HeaderBits = BfskFrameBuilder.Preamble + BfskFrameBuilder.StartMarker;
    private static readonly int PreambleLength = BfskFrameBuilder.Preamble.Length;
    private readonly FdmToneDetector detector;
    private readonly FdmSequenceDecoder decoder;
    private readonly int erasureLimit;
    private sealed record Candidate(int Position, bool ValidA, bool ValidB, int Erasures, double Score)
    {
        public int ValidChannels => (ValidA ? 1 : 0) + (ValidB ? 1 : 0);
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
    public FdmFrameSynchronizer(bool toleratePreambleErasures, FdmToneDetector? detector = null)
    {
        this.detector = detector ?? new FdmToneDetector();
        decoder = new FdmSequenceDecoder(this.detector);
        erasureLimit = toleratePreambleErasures ? MaximumPreambleErasures : 0;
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

        double step = FdmSequenceDecoder.SymbolDurationSeconds * sampleRate;
        double requiredSamples = Math.Round((HeaderBits.Length + dataBitCount) * step);
        var tally = new SearchTally();
        if (requiredSamples > samples.Length)
            return Failure("Grabación insuficiente o truncada para las tramas esperadas.", tally);
        int lastStart = samples.Length - (int)requiredSamples;
        int coarseStep = Math.Max(1, (int)Math.Round(CoarseStepSeconds * sampleRate));
        int fineStep = Math.Max(1, (int)Math.Round(FineStepSeconds * sampleRate));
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
        if (groups.Count == 0) return Failure(tally.FailureReason, tally);
        if (groups.Count > 1) return Failure("Sincronización ambigua: varias tramas o cabeceras separadas.", tally) with { IsAmbiguous = true };

        Candidate best = groups[0];
        int begin = Math.Max(0, best.Position - coarseStep);
        int end = Math.Min(lastStart, best.Position + coarseStep);
        for (int position = begin; ; position = Math.Min(end, position + fineStep))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = Evaluate(samples, sampleRate, position, tally, cancellationToken);
            if (candidate is not null && Better(candidate, best)) best = candidate;
            if (position == end) break;
        }

        return Recover(samples, sampleRate, best, dataBitCount, cancellationToken)
            with { SearchDiagnostics = tally.Snapshot() };
    }

    private FdmSynchronizationResult Recover(ReadOnlySpan<float> samples, int sampleRate, Candidate candidate,
        int dataBitCount, CancellationToken cancellationToken)
    {
        double start = candidate.Position / (double)sampleRate;
        double dataStart = start + HeaderBits.Length * FdmSequenceDecoder.SymbolDurationSeconds;
        var recovered = dataBitCount == 0 ? decoder.DecodeHeaders(samples, sampleRate, start, cancellationToken)
            : decoder.DecodeFrameSymbols(samples, sampleRate, start, dataBitCount);
        FdmSynchronizedChannel Split(BfskSequenceResult channel, bool valid)
        {
            var head = new BfskSequenceResult(Array.AsReadOnly(channel.Symbols.Take(HeaderBits.Length).ToArray()));
            var data = new BfskSequenceResult(Array.AsReadOnly(channel.Symbols.Skip(HeaderBits.Length).ToArray()));
            return new(valid, head, data);
        }
        // Reutiliza la aceptación por canal y conserva las decisiones de las mismas ventanas centrales.
        var a = Split(recovered.ChannelA, candidate.ValidA);
        var b = Split(recovered.ChannelB, candidate.ValidB);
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
                (dataBitCount == 0 ? "Longitud y datos todavía sin analizar." : "Datos observados sin verificar su integridad."));
    }

    // Conserva la grilla gruesa, agrupación y refinamiento del método manual.
    // Solo evalúa nuevos inicios completos; el extremo no alineado se incorpora al finalizar.
    public HeaderSearch CreateHeaderSearch(int sampleRate) => new(this, sampleRate);
    public sealed class HeaderSearch
    {
        private readonly FdmFrameSynchronizer owner;
        private readonly int rate, coarse, fine, headerSamples;
        private readonly List<Candidate> groups = [];
        private readonly SearchTally tally = new();
        private int next, lastMatch = -1, previousCount;
        private Candidate? refinedFrom;
        private Candidate? refiningBest;
        private int nextFine, endFine;
        private bool finePending;
        private FdmSynchronizationResult? cached;
        public int EvaluatedStarts => tally.Evaluated;
        internal HeaderSearch(FdmFrameSynchronizer owner, int rate)
        {
            if (rate <= 2 * FdmToneMixer.ChannelBBit1Frequency) throw new ArgumentOutOfRangeException(nameof(rate));
            this.owner = owner; this.rate = rate;
            coarse = Math.Max(1, (int)Math.Round(CoarseStepSeconds * rate));
            fine = Math.Max(1, (int)Math.Round(FineStepSeconds * rate));
            headerSamples = (int)Math.Round(FdmBitstreamGenerator.HeaderBits * FdmSequenceDecoder.SymbolDurationSeconds * rate);
        }
        public FdmSynchronizationResult Advance(ReadOnlySpan<float> samples, bool final = false, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (samples.Length < previousCount) throw new ArgumentException("El prefijo no puede retroceder.");
            int addedSamples = samples.Length - previousCount;
            previousCount = samples.Length;
            int last = samples.Length - headerSamples;
            void Add(Candidate? candidate, int position)
            {
                if (candidate is null) return;
                if (lastMatch < 0 || position - lastMatch > FdmSequenceDecoder.SymbolDurationSeconds * rate) groups.Add(candidate);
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
                return Failure(last < 0 ? "Grabación insuficiente para contener la cabecera." : tally.FailureReason, tally);
            if (groups.Count > 1) return Failure("Sincronización ambigua: varias cabeceras separadas.", tally) with { IsAmbiguous = true };
            // Esperar a que cierre el grupo evita fijar el borde inicial de una cabecera todavía incompleta.
            if (!final && last < lastMatch + (int)Math.Ceiling(.1 * rate) + coarse)
                return Failure("Candidata completa en evaluación temporal; cabecera todavía no confirmada.", tally);
            var best = groups[0];
            if (!final && best == refinedFrom && cached is not null)
                return cached with { SearchDiagnostics = tally.Snapshot() };
            if (best != refinedFrom || !finePending)
            {
                refinedFrom = best; refiningBest = best; cached = null;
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
                if (candidate is not null && Better(candidate, refiningBest!)) refiningBest = candidate;
                if (position == endFine) finePending = false;
                else nextFine = Math.Min(endFine, position + fine);
            }
            if (finePending) return Failure("Candidata completa en refinamiento temporal; cabecera todavía no confirmada.", tally);
            return cached = owner.Recover(samples, rate, refiningBest!, 0, token)
                with { SearchDiagnostics = tally.Snapshot() };
        }
    }

    private Candidate? Evaluate(ReadOnlySpan<float> samples, int rate, int position, SearchTally tally, CancellationToken token)
    {
        tally.Evaluated++;
        bool validA = true, validB = true;
        double origin = (position / (double)rate) * rate;
        double step = FdmSequenceDecoder.SymbolDurationSeconds * rate;
        // Un marcador rechazado descarta ese canal sin evaluar el preámbulo.
        for (int i = PreambleLength; i < HeaderBits.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var symbol = decoder.DetectSymbol(samples, rate, origin, step, i, out _, out _);
            int expected = HeaderBits[i] - '0';
            validA &= symbol.ChannelA.Bit == expected;
            validB &= symbol.ChannelB.Bit == expected;
            if (!validA && !validB) return null;
        }
        tally.ExactMarker++;
        int erasuresA = 0, erasuresB = 0, erasedMaskA = 0, erasedMaskB = 0;
        for (int i = 0; i < PreambleLength; i++)
        {
            token.ThrowIfCancellationRequested();
            var symbol = decoder.DetectSymbol(samples, rate, origin, step, i, out _, out _);
            int expected = HeaderBits[i] - '0';
            if (validA) validA = CheckPreamble(symbol.ChannelA.Bit, expected, i, ref erasuresA, ref erasedMaskA, tally);
            if (validB) validB = CheckPreamble(symbol.ChannelB.Bit, expected, i, ref erasuresB, ref erasedMaskB, tally);
            if (!validA && !validB) return null;
        }

        // Afinar con intervalos completos penaliza ventanas que mezclan símbolos vecinos.
        // Solo aportan contraste los símbolos concluyentes de los canales aceptados.
        double score = 0;
        for (int i = 0; i < HeaderBits.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            bool scoreA = validA && (erasedMaskA & (1 << i)) == 0;
            bool scoreB = validB && (erasedMaskB & (1 << i)) == 0;
            if (!scoreA && !scoreB) continue;
            int begin = (int)Math.Round(origin + i * step);
            int end = (int)Math.Round(origin + (i + 1) * step);
            var result = detector.Analyze(samples.Slice(begin, end - begin), rate);
            if (scoreA) score += Contrast(result.ChannelA, HeaderBits[i]);
            if (scoreB) score += Contrast(result.ChannelB, HeaderBits[i]);
        }
        int validChannels = (validA ? 1 : 0) + (validB ? 1 : 0);
        int erasures = (validA ? erasuresA : 0) + (validB ? erasuresB : 0);
        tally.AcceptedPositions++;
        tally.AcceptedHeaders += validChannels;
        return new(position, validA, validB, erasures, score / (HeaderBits.Length * validChannels - erasures));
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
