#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Diagnostics;
using System.Buffers.Binary;
using System.IO;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = FdmBitstreamGenerator.SampleRate;
int Samples(int ms) => rate * ms / 1000;
var advanced = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced);
var receiver = new FdmTextReceiver(advanced);
var presets = AcousticScenarioPresets.All.ToDictionary(x => x.Name, x => x.Channel);
string header = BfskFrameBuilder.Preamble + BfskFrameBuilder.StartMarker;
int preamble = BfskFrameBuilder.Preamble.Length;
var frames = new FdmTextFrameBuilder().Build("Hola", "Mundo");
string bitsA = frames.ChannelA.TransmittedBits, bitsB = frames.ChannelB.TransmittedBits;

var exact = header[..preamble].Select(bit => bit == '1'
    ? new SymbolEvidence(0, double.MaxValue, true) : new SymbolEvidence(double.MaxValue, 0, true)).ToArray();
Require(FdmPreambleCorrelation.Measure(exact) is { Score: 1, Coverage: 1, ConditionalScore: 1, FavorableCount: 16 }, "Correlación exacta");
Require(FdmPreambleCorrelation.Measure(exact.Select(e => new SymbolEvidence(e.Energy1, e.Energy0, true)).ToArray())
    is { Score: -1, Coverage: 1, ContraryCount: 16 }, "Preámbulo invertido");
Require(FdmPreambleCorrelation.Measure(exact.Select((e, i) => e with { EnergyAccepted = i < 2 }).ToArray())
    is { Score: .125, Coverage: .125, ConditionalScore: 1 }, "Dos ventanas favorables aportan 2/16");
Require(FdmPreambleCorrelation.Measure(new SymbolEvidence[preamble])
    is { Score: 0, Coverage: 0, ConditionalScore: null }, "Silencio y falta de observaciones");
Require(FdmPreambleCorrelation.Measure(Enumerable.Repeat(new SymbolEvidence(1, 1, true), preamble).ToArray())
    is { Score: 0, Coverage: 1, FavorableCount: 0 }, "Energía presente sin predominancia");
Require(FdmPreambleCorrelation.Measure(Enumerable.Repeat(new SymbolEvidence(double.NaN, double.PositiveInfinity, true), preamble).ToArray())
    is { Score: 0, Coverage: 0 }, "Energías no finitas excluidas");
var subnormal = exact.Select(e => new SymbolEvidence(e.Energy0 > 0 ? double.Epsilon : 0,
    e.Energy1 > 0 ? double.Epsilon : 0, false)).ToArray();
Require(FdmPreambleCorrelation.Measure(subnormal).Coverage == 0, "Contraste extremo sin presencia no aporta evidencia");

var request = new AcousticSimulationRequest("Reverberación", ExperimentMode.Fdm, "Hola", "Mundo", false, false,
    FdmAmplitudeProfile.Original, presets["Reverberación"], 1447);
var historical = AcousticSimulationExperiment.Run(request);
Require(historical.Trial.Channel.ReferenceStartSample == Samples(37), "Inicio histórico de la emisión");
Require(historical.Trial.Channels.All(c => !c.Valid), "Reproducir el fallo histórico");
var soft = new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Soft)).Receive(historical.Degraded, rate);
Require(!soft.ChannelA.HeaderValid && !soft.ChannelB.HeaderValid, "Blando conserva el fallo histórico");
var clock = Stopwatch.StartNew();
var recovered = receiver.Receive(historical.Degraded, rate);
var stats = recovered.Synchronization.SearchDiagnostics!.Acquisition!;
Console.WriteLine($"Reverberación 1447: A/B {recovered.Synchronization.StartFor(true):F4}/{recovered.Synchronization.StartFor(false):F4} s, " +
    $"{recovered.ChannelA.State} / {recovered.ChannelB.State}, {stats.CoarsePositions}+{stats.IntermediatePositions}+{stats.FinePositions} posiciones, " +
    $"{stats.RefinedRegions} regiones, {stats.DetectorWindows} ventanas, {clock.ElapsedMilliseconds} ms.");
Console.WriteLine($"Picos A/B {stats.PeakA} / {stats.PeakB}; seleccionadas {stats.SelectedA} / {stats.SelectedB}");
Require(recovered.ChannelA.Text == "Hola" && recovered.ChannelB.Text == "Mundo" &&
    recovered.ChannelA.CrcValid == true && recovered.ChannelB.CrcValid == true, "Adquisición autónoma y CRC de ambos canales");

var ideal = new FdmBitstreamGenerator().GenerateTextFrames("Hola", "Mundo");
foreach (int offset in new[] { 0, 25, 47, 383, Samples(7), Samples(20), Samples(73) })
{
    var samples = new float[offset].Concat(ideal).ToArray();
    var result = receiver.Receive(samples, rate);
    Console.WriteLine($"Ideal {offset} muestras, selección {result.Synchronization.StartSeconds * 1000:0.###} ms, {result.ChannelA.State}/{result.ChannelB.State}.");
    Require(Pair(result), $"Inicio {offset} muestras sin margen al final");
    if (offset == 47) Require(result.ChannelB.EarlierBlockAttempt is { Selected: true, CrcValid: true }, "Se registró el único intento adyacente");
}

string missing = new('?', bitsA.Length);
var singleA = receiver.Receive(Signal(bitsA, missing), rate);
var singleB = receiver.Receive(Signal(missing, bitsB), rate);
Require(singleA.ChannelA.Text == "Hola" && !singleA.ChannelB.HeaderValid &&
    singleB.ChannelB.Text == "Mundo" && !singleB.ChannelA.HeaderValid, "Recepción parcial independiente");
var skew = Signal(bitsA, bitsB, delayB: Samples(40));
int firstData = Samples(header.Length * 100);
int firstPayload = firstData + Samples(800);
double wrongTone = bitsA[header.Length + 8] == '1' ? 1200 : 1900;
var onlyB = Signal(missing, bitsB, delayB: Samples(40));
for (int i = firstPayload + Samples(70); i < firstPayload + Samples(100); i++)
    skew[i] = onlyB[i] + (float)(.075 * Math.Sin(2 * Math.PI * wrongTone * i / rate));
var skewed = receiver.Receive(skew, rate);
Require(Pair(skewed) && skewed.Synchronization.StartFor(true) != skewed.Synchronization.StartFor(false), "Selección independiente de relojes cercanos");
var separated = receiver.Receive(Signal(bitsA, bitsB, delayB: Samples(120)), rate);
Require(separated.Synchronization.IsAmbiguous && separated.ChannelA.CrcValid is null && separated.ChannelB.CrcValid is null,
    "Cabeceras de canales separadas no se asocian");
var custom = new FdmTextReceiver(new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced,
    new FdmToneDetector(minimumToneEnergy: .01)));
Require(!custom.Receive(ideal, rate).ChannelA.HeaderValid, "El buscador avanzado usa el detector personalizado");

string tolerantA = Replace(Replace(bitsA, 1, '?'), 8, '?');
string tolerantB = Replace(Replace(bitsB, 3, '?'), 14, '?');
var tolerated = receiver.Receive(Signal(tolerantA, tolerantB), rate);
Require(Pair(tolerated) && tolerated.Synchronization.ChannelA!.ToleratedPreambleErasures == 2 &&
    tolerated.Synchronization.ChannelB!.ToleratedPreambleErasures == 2, "Dos borrados preservados");
var damaged = receiver.Receive(Signal(Flip(tolerantA, header.Length + 8), Flip(tolerantB, header.Length + 8)), rate);
Require(damaged.ChannelA.State == FdmTextReceiveState.CrcIncorrect && damaged.ChannelB.State == FdmTextReceiveState.CrcIncorrect,
    "Cabecera aceptada y bloque alterado con CRC incorrecto");
var residual = Signal(bitsA, bitsB, offset: Samples(137));
Array.Clear(residual, Samples(137 + 400), Samples(90));
var edge = receiver.Receive(residual, rate);
Require(Pair(edge) && edge.Synchronization.ChannelA!.ToleratedPreambleErasures == 1 && edge.Synchronization.ChannelB!.ToleratedPreambleErasures == 1,
    "Residuos de 10 ms no adelantan cabecera ni truncan el bloque");
var invalidLength = receiver.Receive(Signal(header + "00000000" + bitsA[(header.Length + 8)..], bitsB), rate);
Require(invalidLength.ChannelA.State == FdmTextReceiveState.InvalidLength && invalidLength.ChannelB.CrcValid == true, "Longitud inválida");
byte[] utf8 = [1, 255, 0, 0, 0, 0];
BinaryPrimitives.WriteUInt32BigEndian(utf8.AsSpan(2), Crc32.Compute(utf8.AsSpan(0, 2)));
var invalidUtf8 = receiver.Receive(Signal(header + string.Concat(utf8.Select(x => Convert.ToString(x, 2).PadLeft(8, '0'))), bitsB), rate);
Require(invalidUtf8.ChannelA is { State: FdmTextReceiveState.InvalidUtf8, CrcValid: true, Text: null }, "UTF-8 estricto con CRC válido");

var hammingFrames = new FdmTextFrameBuilder().Build("Hola", "Mundo", true);
var protectedSignal = Signal(Replace(hammingFrames.ChannelA.TransmittedBits, header.Length + 19, '?'),
    hammingFrames.ChannelB.TransmittedBits);
var protectedResult = receiver.Receive(protectedSignal, rate, useHamming: true, recoverErasures: true);
Require(Pair(protectedResult) && protectedResult.ChannelA.HammingDiagnostics!.RecoveredErasureCount == 1, "Recuperación Hamming");
Require(receiver.Receive(protectedSignal, rate, useHamming: true).ChannelA.CrcValid is null, "El borrado se conserva sin recuperación");

var alternating = string.Concat(Enumerable.Repeat("10", 30));
string incompatible = header[..preamble] + "10101010";
foreach (var (name, audio) in new[] {
    ("alternancia persistente", Signal(alternating, alternating)),
    ("marcador incompatible", Signal(incompatible, incompatible).Concat(new float[rate * 3]).ToArray()),
    ("preámbulo parcial", Signal(header[..8], header[..8]).Concat(new float[rate * 4]).ToArray()),
    ("marcador aislado", Signal(header[preamble..], header[preamble..]).Concat(new float[rate * 4]).ToArray()),
    ("cabecera incompleta", Signal(header[..^2], header[..^2])),
    ("alternancia con ruido y ecos", new AcousticChannelSimulator().Apply(Signal(alternating, alternating), rate,
        presets["Reverberación"] with { NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .02 }, 1447).Samples),
    ("tres borrados", Signal(Replace(tolerantA, 12, '?'), Replace(tolerantB, 12, '?'))),
    ("bit opuesto", Signal(Flip(bitsA, 5), Flip(bitsB, 5))),
    ("marcador inconcluso", Signal(Replace(bitsA, preamble + 2, '?'), Replace(bitsB, preamble + 2, '?')))
})
{
    var rejected = receiver.Receive(audio, rate);
    var search = rejected.Synchronization.SearchDiagnostics!;
    Console.WriteLine($"Control {name}: {audio.Length / (double)rate:F2} s, {search.EvaluatedPositions} inicios, " +
        $"{search.Acquisition?.RefinedRegions ?? 0} regiones, " +
        $"{(search.Acquisition?.LocalMaximaA ?? 0) + (search.Acquisition?.LocalMaximaB ?? 0)} máximos, " +
        $"{search.PositionsWithExactMarker} con marcador, {search.AcceptedChannelHeaders} cabeceras.");
    Require(search.AcceptedChannelHeaders == 0 && rejected.ChannelA.CrcValid is null && rejected.ChannelB.CrcValid is null, name);
}
var noPayload = receiver.Receive(Signal(header, header), rate);
Require(noPayload.Synchronization.SearchDiagnostics!.AcceptedChannelHeaders == 2 &&
    noPayload.ChannelA is { State: FdmTextReceiveState.Truncated, CrcValid: null } &&
    noPayload.ChannelB is { State: FdmTextReceiveState.Truncated, CrcValid: null },
    "Cabecera exacta sin carga: cabecera aceptada y ningún mensaje validado");

CheckBlocks(ideal, [240], receiver.Receive(ideal, rate), checkWork: true);
CheckBlocks(skew, [357, 50, 4801, 16, 721], skewed);
CheckBlocks(historical.Degraded, [240, 4800, 37, 911], recovered);
var incremental = new IncrementalFdmTextReceiver(rate, synchronizer: advanced);
Require(incremental.Append(ideal.AsSpan(0, Samples(1950))).Result.Synchronization.StartSeconds is null, "Marcador pendiente");
Require(incremental.Append(ideal.AsSpan(Samples(1950), Samples(1100))).Result.ChannelA.IsReceiving, "Cabecera completa y campo de datos pendiente");
Require(incremental.Complete().Result.ChannelA is { HeaderValid: true, State: FdmTextReceiveState.Truncated }, "Completar captura truncada");
var contradictory = ideal.Concat(new float[Samples(250)])
    .Concat(new FdmBitstreamGenerator().GenerateTextFrames("Otra", "Luna")).ToArray();
Require(receiver.Receive(contradictory, rate).Synchronization.IsAmbiguous, "Grupos separados con mensajes contradictorios");
var consecutive = ideal.Concat(new float[Samples(250)]).Concat(skew).ToArray();
CheckContinuous(consecutive, 240, 2);
var repetitivePrefix = Signal(alternating[..30], alternating[..30]).Concat(ideal).ToArray();
CheckContinuous(repetitivePrefix, 240, 1);
CheckContinuous(repetitivePrefix, 2400, 1);
CheckContinuous(Signal(alternating, alternating).Concat(ideal).ToArray(), 240, 1);
const int oddRate = 44101;
var longest = new FdmTextFrameBuilder().Build("12345678", "abcdefgh");
var oddSignal = Signal(longest.ChannelA.TransmittedBits, longest.ChannelB.TransmittedBits, sampleRate: oddRate);
var oddContinuous = new ContinuousFdmReceiver(oddRate, synchronizer: advanced);
oddContinuous.Append(oddSignal);
oddContinuous.Complete();
Require(oddContinuous.History.Single().Result is
    { ChannelA: { Text: "12345678", CrcValid: true }, ChannelB: { Text: "abcdefgh", CrcValid: true } },
    "La trama máxima llega al extremo correcto con tasa no múltiplo de 10");
var bounded = new ContinuousFdmReceiver(rate, synchronizer: advanced);
bounded.Append(new float[rate * 14]);
Require(bounded.BufferedSamples < rate * 6 && bounded.ReceptionCount == 0, "Buffer de búsqueda continua acotado");
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    AssertCancelled(() => receiver.Receive(ideal, rate, cancelled.Token));
    AssertCancelled(() => bounded.Append(ideal, cancelled.Token));
    AssertCancelled(() => new IncrementalFdmTextReceiver(rate, synchronizer: advanced).Append(ideal, cancelled.Token));
}
string wav = Path.Combine(Path.GetTempPath(), $"advanced-{Guid.NewGuid():N}.wav");
string json = Path.ChangeExtension(wav, ".json");
try
{
    AcousticSimulationExport.SaveWav(wav, historical.Degraded, rate);
    var imported = new AudioRecordingSelection();
    imported.ImportWav(wav);
    Require(Pair(receiver.Receive(imported.Current!.Audio.GetSamples(), rate)), "Equivalencia WAV");
    AcousticSimulationExport.SaveConfiguration(json, request with { AdvancedFdm = true });
    Require(AcousticSimulationExport.LoadConfiguration(json).FdmCriterion == FdmSynchronizationCriterion.Advanced,
        "Ida y vuelta de configuración del criterio avanzado");
}
finally { File.Delete(wav); File.Delete(json); }
Console.WriteLine("Correlación, temporización, canales, integridad, WAV, cancelación y recepción por bloques: OK.");

void CheckBlocks(float[] samples, int[] sizes, FdmTextReceiveResult expected, bool checkWork = false)
{
    var reader = new IncrementalFdmTextReceiver(rate, synchronizer: advanced);
    for (int at = 0, i = 0; at < samples.Length; i++)
    {
        int n = Math.Min(samples.Length - at, sizes[i % sizes.Length]);
        reader.Append(samples.AsSpan(at, n)); at += n;
    }
    if (checkWork) Require(reader.DetectedSymbolPairs == frames.ChannelB.EncodedBlockBitCount,
        $"La cabecera estable no repite detección: {reader.DetectedSymbolPairs} pares de símbolos");
    var final = reader.Complete();
    Require(Pair(final.Result) && final.Result.Synchronization.StartFor(true) == expected.Synchronization.StartFor(true) &&
        final.Result.Synchronization.StartFor(false) == expected.Synchronization.StartFor(false) &&
        final.Result.Synchronization.SearchDiagnostics!.EvaluatedPositions == expected.Synchronization.SearchDiagnostics!.EvaluatedPositions,
        "Resultado por bloques coherente con grabación completa");
    Require(ReferenceEquals(final, reader.Complete()), "Completar dos veces es idempotente");
}

void CheckContinuous(float[] samples, int block, int count)
{
    var continuous = new ContinuousFdmReceiver(rate, synchronizer: advanced);
    var received = new List<ContinuousReception>();
    continuous.Received += received.Add;
    for (int at = 0; at < samples.Length; at += block)
        continuous.Append(samples.AsSpan(at, Math.Min(block, samples.Length - at)));
    continuous.Complete();
    continuous.Complete();
    Require(received.Count == count && received.All(r => Pair(r.Result) && r.SessionId == continuous.SessionId) &&
        received.Select(r => r.StartSample).Distinct().Count() == count, $"Continua {block} muestras: {received.Count}/{count} recepciones sin duplicados");
}

float[] Signal(string a, string b, int delayB = 0, int offset = 0, int sampleRate = rate)
{
    int AtSymbol(int index) => (int)Math.Round(index * FdmSequenceDecoder.SymbolDurationSeconds * sampleRate);
    var samples = new float[offset + Math.Max(AtSymbol(a.Length), delayB + AtSymbol(b.Length))];
    Add(a, offset, 1200, 1900);
    Add(b, offset + delayB, 3000, 3700);
    return samples;

    void Add(string bits, int begin, double zero, double one)
    {
        for (int position = 0; position < bits.Length; position++)
        {
            char bit = bits[position];
            if (bit == '?') continue;
            double angular = 2 * Math.PI * (bit == '1' ? one : zero) / sampleRate;
            int start = begin + AtSymbol(position), end = begin + AtSymbol(position + 1);
            for (int i = start; i < end; i++) samples[i] += (float)(.075 * Math.Sin(angular * (i - start)));
        }
    }
}

static string Replace(string bits, int index, char bit) => bits[..index] + bit + bits[(index + 1)..];
static string Flip(string bits, int index) => Replace(bits, index, bits[index] == '1' ? '0' : '1');
static bool Pair(FdmTextReceiveResult result) => result.ChannelA is { Text: "Hola", CrcValid: true } &&
    result.ChannelB is { Text: "Mundo", CrcValid: true };
static void AssertCancelled(Action action)
{
    try { action(); }
    catch (OperationCanceledException) { return; }
    throw new InvalidOperationException("Se perdió la cancelación");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
