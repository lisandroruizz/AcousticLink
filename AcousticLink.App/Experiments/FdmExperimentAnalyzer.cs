using System.Text;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public sealed record BitComparison(string ExpectedBits, string ObservedBits, int ComparedBits, int IncorrectBits,
    int InconclusiveBits, int MissingBits)
{
    public int ExpectedCount => ExpectedBits.Length;
    public double? Ber => ComparedBits > 0 ? IncorrectBits / (double)ComparedBits : null;
    public double Coverage => ComparedBits / (double)ExpectedCount;
}

public sealed record ExperimentHammingStats(IReadOnlyList<Hamming74WordResult> Words, int InconclusiveWords, int IncompleteWords)
{
    public IReadOnlyList<Hamming74WordTrace> Traces { get; init; } = Array.Empty<Hamming74WordTrace>();
    public int AnalyzedWords => Words.Count(w => w.IsDecodable);
    public int NonzeroSyndromes => Words.Count(w => w.HasSyndrome && w.Syndrome != 0);
    public int AppliedBitFlips => Words.Count(w => w.FlippedPosition.HasValue);
    public int RecoveredErasures => Words.Sum(w => w.RecoveredErasureCount);
    public int ErasureRecoveredWords => Words.Count(w => w.RecoveredErasureCount > 0);
    // Palabras completas con borrados que no se pudieron recuperar; las truncadas se cuentan aparte.
    public int UnrecoverableWords => InconclusiveWords - ErasureRecoveredWords;
}

public sealed record FdmChannelExperiment(string Channel, string ExpectedMessage, string OriginalReferenceBits,
    string TransmittedReferenceBits, BitComparison? Before, BitComparison? After,
    ExperimentHammingStats? Hamming, FdmTextChannelResult Reception, string Diagnostic);

public sealed record FdmExperimentResult(DateTimeOffset AnalyzedAt, string AudioSource, int SampleRate,
    double AudioDurationSeconds, bool UsesHamming, FdmSynchronizationResult Synchronization,
    FdmChannelExperiment ChannelA, FdmChannelExperiment ChannelB)
{
    // Declaración manual del emisor; jamás se infiere del WAV ni se utiliza para decidir bits.
    public FdmAmplitudeProfile? DeclaredAmplitudeProfile { get; init; }
    public bool ErasureRecoveryEnabled { get; init; }
    public RecordedReceptionSettings? Settings { get; init; }
}

public sealed class FdmExperimentAnalyzer
{
    public FdmExperimentResult Analyze(ReadOnlySpan<float> samples, int sampleRate, string expectedA, string expectedB,
        bool useHamming = false, string audioSource = "Sin origen especificado", CancellationToken token = default,
        FdmAmplitudeProfile? declaredAmplitudeProfile = null, bool recoverErasures = false,
        FdmSynchronizationCriterion criterion = FdmSynchronizationCriterion.Reference, DetectionSettings? detection = null)
        => AnalyzeRecording(samples, sampleRate, expectedA, expectedB, new RecordedReceptionSettings(false, criterion,
            detection ?? new(DetectionMode.Fixed, null, CalibrationOrigin.Simulation), useHamming, useHamming && recoverErasures),
            audioSource, declaredAmplitudeProfile, token);

    public FdmExperimentResult AnalyzeRecording(ReadOnlySpan<float> samples, int rate, string expectedA, string expectedB,
        RecordedReceptionSettings settings, string source, FdmAmplitudeProfile? declaredAmplitude, CancellationToken token = default)
    {
        // La referencia solo delimita las comparaciones posteriores a la recepción.
        var reception = settings.Receive(samples, rate, token);
        if (settings.IsBfsk)
        {
            var reference = new BfskTextModem().Build(expectedA, settings.Hamming);
            var channel = BfskExperimentMeasurement.Evaluate(samples, rate, expectedA, "A", reference,
                reception.ChannelA, reception.Synchronization.DataStartSeconds, settings.Hamming, settings.RecoverErasures,
                token, settings.CreateBfskDetector());
            var absent = new FdmChannelExperiment("B", "", "", "", null, null, null, reception.ChannelB, reception.ChannelB.Reason);
            return new(DateTimeOffset.UtcNow, source, rate, samples.Length / (double)rate, settings.Hamming, reception.Synchronization,
                channel, absent) { Settings = settings, ErasureRecoveryEnabled = settings.RecoverErasures };
        }
        if (declaredAmplitude.HasValue) _ = FdmAmplitudeProfiles.Get(declaredAmplitude.Value);
        return EvaluateReception(samples, rate, expectedA, expectedB, settings.Hamming, settings.RecoverErasures, source,
            declaredAmplitude, reception, token, receiverDecoder: settings.CreateFdmSynchronizer().Decoder) with { Settings = settings };
    }

    internal static FdmExperimentResult EvaluateReception(ReadOnlySpan<float> samples, int sampleRate,
        string expectedA, string expectedB, bool useHamming, bool recoverErasures, string audioSource,
        FdmAmplitudeProfile? declaredAmplitudeProfile, FdmTextReceiveResult reception, CancellationToken token,
        FdmTextFrames? references = null, FdmSequenceDecoder? receiverDecoder = null)
    {
        references ??= new FdmTextFrameBuilder().Build(expectedA, expectedB, useHamming);
        var sync = reception.Synchronization;
        var rawA = new StringBuilder();
        var rawB = new StringBuilder();
        if (sync.DataStartSeconds.HasValue)
        {
            var decoder = receiverDecoder ?? new FdmSequenceDecoder(new FdmToneDetector(settings:
                new(DetectionMode.Fixed, null, CalibrationOrigin.Simulation, transmissionProfile: sync.TransmissionProfile)));
            double startA = sync.DataStartFor(true)!.Value, startB = sync.DataStartFor(false)!.Value;
            double step = decoder.Timing.SymbolSeconds * sampleRate;
            int limitA = ObservedBlockLimit(reception.ChannelA, useHamming, references.ChannelA.EncodedBlockBitCount);
            int limitB = ObservedBlockLimit(reception.ChannelB, useHamming, references.ChannelB.EncodedBlockBitCount);
            int maximum = Math.Max(limitA, limitB);
            for (int i = 0; i < maximum; i++)
            {
                token.ThrowIfCancellationRequested();
                bool readA = reception.ChannelA.HeaderValid && i < limitA &&
                    Math.Round(startA * sampleRate + (i + 1) * step) <= samples.Length;
                bool readB = reception.ChannelB.HeaderValid && i < limitB &&
                    Math.Round(startB * sampleRate + (i + 1) * step) <= samples.Length;
                if (!readA && !readB) break;
                var symbol = decoder.DecodeMessageSymbol(samples, sampleRate, readA ? startA : startB, i, token);
                if (readA) rawA.Append(symbol.ChannelA.Bits);
                if (readB) rawB.Append((readA && startA != startB
                    ? decoder.DecodeMessageSymbol(samples, sampleRate, startB, i, token) : symbol).ChannelB.Bits);
            }
        }
        var a = Evaluate("A", expectedA, references.ChannelA, rawA.ToString(), reception.ChannelA, useHamming, token, recoverErasures);
        var b = Evaluate("B", expectedB, references.ChannelB, rawB.ToString(), reception.ChannelB, useHamming, token, recoverErasures);
        return new(DateTimeOffset.UtcNow, audioSource, sampleRate, samples.Length / (double)sampleRate, useHamming, sync, a, b)
        { DeclaredAmplitudeProfile = declaredAmplitudeProfile, ErasureRecoveryEnabled = recoverErasures };
    }

    internal static int ObservedBlockLimit(FdmTextChannelResult channel, bool hamming, int unknownLengthLimit)
    {
        if (channel.ByteLength is not (>= 1 and <= FdmTextFrameBuilder.MaximumUtf8Bytes)) return unknownLengthLimit;
        int bits = 8 + channel.ByteLength.Value * 8 + MessageCodec.CrcBytes * 8;
        return hamming ? bits / 4 * 7 : bits;
    }

    internal static FdmChannelExperiment Evaluate(string name, string message, FdmTextChannelFrame reference,
        string raw, FdmTextChannelResult reception, bool useHamming, CancellationToken token, bool recoverErasures)
    {
        if (!reception.HeaderValid)
            return new(name, message, reference.OriginalBlockBits, reference.EncodedBlockBits, null, null, null, reception,
                "Sin alineación validada para este canal: BER y cobertura no calculables. " + reception.Reason);
        var before = Compare(reference.EncodedBlockBits, raw[..Math.Min(raw.Length, reference.EncodedBlockBitCount)]);
        if (!useHamming)
            return new(name, message, reference.OriginalBlockBits, reference.EncodedBlockBits, before, null, null, reception,
                "Comparación del bloque original; cabecera y relleno excluidos. " + reception.Reason);

        var decoded = new StringBuilder();
        var words = new List<Hamming74WordResult>();
        var traces = new List<Hamming74WordTrace>();
        // La traza no incluye relleno aunque el texto de referencia tenga otra longitud.
        // Si no se pudo leer una longitud válida, solo las dos palabras de longitud son delimitables.
        int traceLimit = ObservedBlockLimit(reception, hamming: true, unknownLengthLimit: 14);
        var codec = new Hamming74Codec();
        int unknownWords = 0;
        int availableWords = raw.Length / 7;
        for (int i = 0; i < availableWords; i++)
        {
            token.ThrowIfCancellationRequested();
            string word = raw.Substring(i * 7, 7);
            if (word.Contains('?'))
            {
                unknownWords++;
                if (!recoverErasures)
                {
                    decoded.Append("????");
                    if (i * 7 < traceLimit)
                        traces.Add(new(i, word, null, null, null, null, Array.Empty<int>(), Hamming74TraceState.Unrecoverable,
                            "Recuperación desactivada: palabra omitida, sin síndrome ni inversiones.") { Channel = name });
                    continue;
                }
            }
            var result = codec.Decode(word, recoverErasures);
            decoded.Append(result.DataBits);
            words.Add(result.Words[0] with { WordIndex = i });
            if (i * 7 < traceLimit) traces.Add(result.Traces[0] with { WordIndex = i, Channel = name });
        }
        if (raw.Length % 7 != 0 && availableWords * 7 < traceLimit)
            traces.Add(new(availableWords, raw[(availableWords * 7)..], null, null, null, null, Array.Empty<int>(),
                Hamming74TraceState.Incomplete, "Fragmento truncado: no se decodificó ni se inventaron símbolos faltantes.") { Channel = name });
        int incompleteWords = Math.Max(0, reference.EncodedBlockBitCount / 7 - availableWords);
        var after = Compare(reference.OriginalBlockBits, decoded.ToString(0, Math.Min(decoded.Length, reference.OriginalBlockBitCount)));
        return new(name, message, reference.OriginalBlockBits, reference.EncodedBlockBits, before, after,
            new(words.AsReadOnly(), unknownWords, incompleteWords) { Traces = traces.AsReadOnly() }, reception,
            "BER previa sobre bits codificados; posterior sobre bits originales. Las inversiones son intentos, no correcciones demostradas. " +
            "Solo las palabras reconstruidas aportan cobertura posterior; los borrados originales permanecen en la cobertura previa. " +
            "Las palabras incompletas figuran como faltantes. " + reception.Reason);
    }

    public static BitComparison Compare(string expected, string observed)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(observed);
        if (expected.Length == 0 || expected.Any(c => c != '0' && c != '1') || observed.Length > expected.Length ||
            observed.Any(c => c != '0' && c != '1' && c != '?')) throw new ArgumentException("Secuencias de comparación inválidas.");
        int compared = 0, incorrect = 0, unknown = 0;
        for (int i = 0; i < observed.Length; i++)
        {
            if (observed[i] == '?') { unknown++; continue; }
            compared++;
            if (observed[i] != expected[i]) incorrect++;
        }
        return new(expected, observed, compared, incorrect, unknown, expected.Length - observed.Length);
    }
}
