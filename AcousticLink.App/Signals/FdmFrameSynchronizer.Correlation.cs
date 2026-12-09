using System.Diagnostics;

namespace AcousticLink.App.Signals;

public sealed partial class FdmFrameSynchronizer
{
    // Una sesión conserva el cursor y solamente un grupo aceptado. El segundo grupo
    // convierte el resultado manual en ambiguo, sin usar el CRC para elegir una trama.
    private sealed class CorrelationSearch(FdmFrameSynchronizer owner, int rate)
    {
        private const int CellMilliseconds = 20;
        private const double MinimumScore = .25;
        private const int MinimumObservations = 12;
        private const int MinimumFavorable = 10;
        private const int CacheCapacity = 4096;
        // Menos de un cuarto del aporte de un símbolo sobre toda la cabecera.
        private const double CommonAlignmentMargin = .01;
        private readonly double step = owner.Timing.SymbolSeconds * rate;
        private readonly SearchTally tally = new();
        private readonly Dictionary<(int Start, int Length), FdmDetectionResult> windows = [];
        private readonly Peak a = new(), b = new();
        private int cellMs, cellEnd, fineMs, incompleteEdge = -1, searchedThrough = -1, lastFine = -1;
        private int coarseCount, intermediateCount, fineCount, regionCount, windowCount;
        private int? firstRegion, lastRegion;
        private bool refining, previousCellOpen, ambiguous;
        private int firstAccepted = -1, lastAccepted = -1;
        private Probe? left;
        private Probe right;
        private Candidate? common, bestA, bestB;
        private Candidate? previousA, previousB, earlierA, earlierB, earlierCommonA, earlierCommonB;
        private FdmSynchronizationResult? recovered;
        public int EvaluatedStarts => coarseCount + intermediateCount + fineCount;
        public int SafeDiscardStart(bool discardAmbiguousGroup) =>
            Math.Max(0, firstAccepted < 0 || discardAmbiguousGroup ? searchedThrough : Math.Min(searchedThrough, firstAccepted));

        private readonly record struct Probe(FdmPreambleCorrelation A, FdmPreambleCorrelation B)
        {
            public bool Promising => Opens(A) || Opens(B);
        }

        private sealed class Peak
        {
            private double previous;
            private bool rising;
            public int Maxima { get; private set; }
            public int Count(bool final) => Maxima + (final && rising && previous >= MinimumScore ? 1 : 0);
            public FdmCorrelationPosition? Best { get; private set; }

            public bool Advance(FdmPreambleCorrelation evidence)
            {
                double score = evidence.Score;
                if (score > previous) rising = true;
                else if (score < previous)
                {
                    if (rising && previous >= MinimumScore) Maxima++;
                    rising = false;
                }
                previous = score;
                return evidence.ValidCount > 0 && (Best is null || score > Best.Preamble.Score ||
                    score == Best.Preamble.Score && evidence.ValidCount > Best.Preamble.ValidCount);
            }

            public void SetBest(FdmCorrelationPosition position) => Best = position;
        }

        public FdmSynchronizationResult Advance(ReadOnlySpan<float> samples, int last, bool final, int added,
            int dataBits, CancellationToken token)
        {
            int budget = final ? int.MaxValue : Math.Clamp(added / Math.Max(1, rate / 1000), 1, 50);
            // A igual cantidad de inicios, una cabecera válida cuesta más que un descarte
            // temprano. En callbacks cortos reservar tiempo para el consumo de la cola.
            long deadline = !final && added < rate / 40
                ? Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * Math.Clamp(added / (2d * rate), .002, .008))
                : long.MaxValue;
            bool TimeSliceSpent() => deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline;
            while (last >= 0 && last > searchedThrough && incompleteEdge != last)
            {
                token.ThrowIfCancellationRequested();
                int start = At(cellMs);
                if (!refining)
                {
                    int end = At(cellMs + CellMilliseconds);
                    if (end > last && !final) break;
                    cellEnd = Math.Min(end, last);
                    left ??= Examine(samples, start, false);
                    if (TimeSliceSpent()) break;
                    right = cellEnd == start ? left.Value : Examine(samples, cellEnd, false);
                    bool open = left.Value.Promising || right.Promising;
                    int middle = At(cellMs + CellMilliseconds / 2);
                    // Intercalar un sondeo solo en celdas con evidencia parcial de patrón.
                    if (!open && middle < cellEnd && (Near(left.Value.A) || Near(left.Value.B) ||
                        Near(right.A) || Near(right.B)))
                        open = Examine(samples, middle, true).Promising;
                    if (open)
                    {
                        if (!previousCellOpen) regionCount++;
                        firstRegion ??= start;
                        lastRegion = cellEnd;
                        fineMs = cellMs + (lastFine < start ? 0 : 1);
                        refining = true;
                    }
                    previousCellOpen = open;
                }

                while (refining)
                {
                    if (budget == 0 || TimeSliceSpent()) return Result(samples, false, dataBits, token);
                    int position = Math.Min(At(fineMs), cellEnd);
                    if (owner.Evaluate(samples, rate, position, tally, token, this) is { } candidate)
                        Add(candidate);
                    fineMs++;
                    lastFine = position;
                    fineCount++;
                    budget--;
                    refining = position != cellEnd;
                }

                searchedThrough = cellEnd;
                if (cellEnd == last && final) { incompleteEdge = last; break; }
                cellMs += CellMilliseconds;
                left = right;
                if (TimeSliceSpent()) break;
            }
            return Result(samples, final, dataBits, token);
        }

        private int At(int milliseconds) => (int)Math.Round(milliseconds * owner.Timing.Scale * (rate / 1000d));
        private static bool Opens(FdmPreambleCorrelation evidence) =>
            evidence.ValidCount >= MinimumObservations && evidence.FavorableCount >= MinimumFavorable && evidence.Score >= MinimumScore;
        private static bool Near(FdmPreambleCorrelation evidence) =>
            evidence.ValidCount >= 10 && evidence.FavorableCount >= 8 && evidence.Score >= .1;

        private Probe Examine(ReadOnlySpan<float> samples, int position, bool intermediate)
        {
            if (intermediate) intermediateCount++;
            else coarseCount++;
            Span<SymbolEvidence> evidenceA = stackalloc SymbolEvidence[PreambleLength];
            Span<SymbolEvidence> evidenceB = stackalloc SymbolEvidence[PreambleLength];
            int erasedA = 0, erasedB = 0, contraryA = 0, contraryB = 0;
            for (int i = 0; i < PreambleLength; i++)
            {
                var detection = Observe(samples, position, step, i);
                evidenceA[i] = detection.ChannelA.Evidence;
                evidenceB[i] = detection.ChannelB.Evidence;
                int bit = HeaderBits[i] - '0';
                Count(detection.ChannelA.Bit, bit, ref erasedA, ref contraryA);
                Count(detection.ChannelB.Bit, bit, ref erasedB, ref contraryB);
            }
            var probe = new Probe(FdmPreambleCorrelation.Measure(evidenceA), FdmPreambleCorrelation.Measure(evidenceB));
            if (intermediate) return probe;
            bool keepA = a.Advance(probe.A), keepB = b.Advance(probe.B);
            if (keepA || keepB)
            {
                Span<char> markerA = stackalloc char[HeaderBits.Length - PreambleLength];
                Span<char> markerB = stackalloc char[HeaderBits.Length - PreambleLength];
                for (int i = 0; i < markerA.Length; i++)
                {
                    var detection = Observe(samples, position, step, i + PreambleLength);
                    markerA[i] = Character(detection.ChannelA.Bit);
                    markerB[i] = Character(detection.ChannelB.Bit);
                }
                if (keepA) a.SetBest(new(position, probe.A, erasedA, contraryA, new(markerA)));
                if (keepB) b.SetBest(new(position, probe.B, erasedB, contraryB, new(markerB)));
            }
            return probe;
        }

        private static void Count(int? observed, int expected, ref int erasures, ref int contrary)
        {
            if (observed is null) erasures++;
            else if (observed != expected) contrary++;
        }

        private static char Character(int? bit) => bit is int value ? (char)('0' + value) : '?';

        public FdmDetectionResult Observe(ReadOnlySpan<float> samples, double origin, double symbolStep, int index)
        {
            var (start, length) = owner.decoder.CentralWindow(rate, origin, symbolStep, index);
            return ObserveWindow(samples, start, length);
        }

        public FdmDetectionResult ObserveWindow(ReadOnlySpan<float> samples, int start, int length)
        {
            if (windows.TryGetValue((start, length), out var result)) return result;
            if (windows.Count == CacheCapacity) windows.Clear();
            windowCount++;
            result = owner.detector.Analyze(samples.Slice(start, length), rate);
            windows.Add((start, length), result);
            return result;
        }

        private void Add(Candidate candidate)
        {
            if (firstAccepted < 0) firstAccepted = candidate.Position;
            if (lastAccepted >= 0 && candidate.Position - lastAccepted > step) ambiguous = true;
            lastAccepted = candidate.Position;
            if (ambiguous) return;
            bool changed = false;
            if (candidate.ValidA && BetterChannel(candidate, bestA, true))
            {
                bestA = candidate;
                earlierA = Earlier(candidate, previousA, true);
                changed = true;
            }
            if (candidate.ValidB && BetterChannel(candidate, bestB, false))
            {
                bestB = candidate;
                earlierB = Earlier(candidate, previousB, false);
                changed = true;
            }
            if (candidate.ValidChannels == 2 && (common is null || Better(candidate, common)))
            {
                common = candidate;
                earlierCommonA = Earlier(candidate, previousA, true);
                earlierCommonB = Earlier(candidate, previousB, false);
                changed = true;
            }
            if (candidate.ValidA) previousA = candidate;
            if (candidate.ValidB) previousB = candidate;
            if (changed) recovered = null;
        }

        private Candidate? Earlier(Candidate selected, Candidate? previous, bool channelA)
        {
            // Una única ventana ya aceptada para compensar una captura sin margen.
            // La máscara y el contraste limitan el uso de residuos en los bordes.
            if (previous is null || selected.Position - previous.Position > Math.Ceiling(owner.Timing.Scale * rate / 1000d)) return null;
            return (channelA ? previous.ErasedA == selected.ErasedA && previous.ScoreA >= selected.ScoreA - .001
                : previous.ErasedB == selected.ErasedB && previous.ScoreB >= selected.ScoreB - .001) ? previous : null;
        }

        private static bool BetterChannel(Candidate candidate, Candidate? current, bool channelA)
        {
            if (current is null) return true;
            double score = channelA ? candidate.ScoreA : candidate.ScoreB;
            double currentScore = channelA ? current.ScoreA : current.ScoreB;
            if (score != currentScore) return score > currentScore;
            return System.Numerics.BitOperations.PopCount((uint)(channelA ? candidate.ErasedA : candidate.ErasedB)) <
                System.Numerics.BitOperations.PopCount((uint)(channelA ? current.ErasedA : current.ErasedB));
        }

        private FdmSynchronizationResult Result(ReadOnlySpan<float> samples, bool final, int dataBits, CancellationToken token)
        {
            bool pending = !final && (lastAccepted < 0 ? refining : searchedThrough - lastAccepted <= step);
            bool separated = bestA is not null && bestB is not null &&
                Math.Abs(bestA.Position - bestB.Position) > step;
            FdmSynchronizationResult result;
            if (ambiguous || separated && !pending)
                result = Failure("Sincronización ambigua: varias cabeceras separadas.", tally) with { IsAmbiguous = true };
            else if (pending)
                result = Failure("Región candidata pendiente de refinamiento o de más muestras.", tally);
            else if (lastAccepted < 0)
                result = Failure(searchedThrough < 0 ? "Grabación insuficiente para evaluar la cabecera."
                    : regionCount == 0 ? "Ninguna región con correlación y cobertura suficientes." : tally.FailureReason, tally);
            else
                result = recovered ??= RecoverGroup(samples, dataBits, token);

            var acquisition = new FdmAcquisitionDiagnostics(rate, coarseCount, intermediateCount, regionCount, fineCount,
                a.Count(final), b.Count(final), windowCount, firstRegion, lastRegion, a.Best, b.Best,
                Describe(result.ChannelA), Describe(result.ChannelB));
            return result with { Criterion = FdmSynchronizationCriterion.Advanced, TransmissionProfile = owner.Timing.Profile, HasPendingSearch = pending && !ambiguous,
                SearchDiagnostics = tally.Snapshot() with { EvaluatedPositions = EvaluatedStarts, Acquisition = acquisition } };
        }

        private FdmSynchronizationResult RecoverGroup(ReadOnlySpan<float> samples, int dataBits, CancellationToken token)
        {
            if (common is not null && common.ScoreA >= bestA!.ScoreA - CommonAlignmentMargin &&
                common.ScoreB >= bestB!.ScoreB - CommonAlignmentMargin)
                return owner.Recover(samples, rate, common, common.Position, dataBits, token) with
                { EarlierStartA = earlierCommonA?.Position, EarlierStartB = earlierCommonB?.Position };
            var first = bestA is null || bestB is not null && bestB.Position < bestA.Position ? bestB! : bestA;
            var result = owner.Recover(samples, rate, first, first.Position, dataBits, token);
            if (bestA is null || bestB is null)
                return result with { EarlierStartA = earlierA?.Position, EarlierStartB = earlierB?.Position };
            var other = first == bestA ? bestB : bestA;
            var second = owner.Recover(samples, rate, other, other.Position, dataBits, token);
            return result with { State = FdmSynchronizationState.Complete,
                ChannelA = first == bestA ? result.ChannelA : second.ChannelA,
                ChannelB = first == bestB ? result.ChannelB : second.ChannelB,
                EarlierStartA = earlierA?.Position, EarlierStartB = earlierB?.Position,
                Reason = "Cabeceras A y B aceptadas con posiciones temporales propias. Integridad de datos pendiente." };
        }

        private FdmCorrelationPosition? Describe(FdmSynchronizedChannel? channel) => DescribeCorrelation(channel, rate);
    }

    internal static FdmCorrelationPosition? DescribeCorrelation(FdmSynchronizedChannel? channel, int rate)
    {
        if (channel is not { HeaderValid: true, StartSeconds: double start }) return null;
        Span<SymbolEvidence> evidence = stackalloc SymbolEvidence[PreambleLength];
        for (int i = 0; i < evidence.Length; i++) evidence[i] = channel.Header.Symbols[i].Detection.Evidence;
        return new((int)Math.Round(start * rate), FdmPreambleCorrelation.Measure(evidence),
            channel.ToleratedPreambleErasures!.Value, 0, channel.Header.Bits[PreambleLength..]);
    }
}
