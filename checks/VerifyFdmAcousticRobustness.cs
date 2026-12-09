#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.IO;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using AcousticLink.App.Visualization;

const int rate = 48000;
const int symbolSamples = 4800;
const int offset = 6576; // 137 ms, fuera de la grilla gruesa.
string header = BfskFrameBuilder.Preamble + BfskFrameBuilder.StartMarker;
int marker = BfskFrameBuilder.Preamble.Length;
var frames = new FdmTextFrameBuilder().Build("Hola", "Mundo");
string a = frames.ChannelA.TransmittedBits, b = frames.ChannelB.TransmittedBits;
var receiver = new FdmTextReceiver();
var softReceiver = new FdmTextReceiver(new FdmFrameSynchronizer(true, useSoftEvidence: true));
var strict = new FdmFrameSynchronizer(toleratePreambleErasures: false);
var decoder = new FdmSequenceDecoder();

var clean = Create(a, b);
Require(strict.FindHeaders(clean, rate).State == FdmSynchronizationState.Complete, "Referencia estricta limpia");
var cleanResult = receiver.Receive(clean, rate);
Require(ValidPair(cleanResult) && cleanResult.Synchronization.ChannelA?.ToleratedPreambleErasures == 0, "Referencia tolerante limpia");
Require(ValidPair(softReceiver.Receive(clean, rate)), "Cabecera exacta con clasificación blanda");

float[] tolerant = [];
FdmTextReceiveResult? tolerantResult = null;
foreach (int count in new[] { 1, 2 })
{
    string damagedA = Replace(a, '?', new[] { 1, 8 }.Take(count).ToArray());
    string damagedB = Replace(b, '?', new[] { 3, 14 }.Take(count).ToArray());
    var samples = Create(damagedA, damagedB, noise: .035, seed: 1447);
    AssertObserved(samples, damagedA, damagedB);
    var old = strict.FindHeaders(samples, rate);
    var received = receiver.Receive(samples, rate);
    var soft = softReceiver.Receive(samples, rate);
    Require(ValidPair(soft) && soft.Synchronization.ChannelA?.Header.Bits == damagedA[..header.Length] &&
        soft.Synchronization.ChannelB?.Header.Bits == damagedB[..header.Length], "Clasificación blanda conserva los borrados por canal");
    Require(old.State == FdmSynchronizationState.Failed, $"Estricto rechaza {count} borrado(s)");
    Require(ValidPair(received) && received.Synchronization.State == FdmSynchronizationState.Complete, $"Tolerante acepta {count} borrado(s)");
    Require(received.Synchronization.ChannelA is { } syncA && syncA.ToleratedPreambleErasures == count &&
        syncA.Header.Bits == damagedA[..header.Length], "Observación A intacta durante la sincronización");
    Require(received.Synchronization.ChannelB is { } syncB && syncB.ToleratedPreambleErasures == count &&
        syncB.Header.Bits == damagedB[..header.Length], "Observación B intacta durante la sincronización");
    Require(Math.Abs(received.Synchronization.StartSeconds!.Value - offset / (double)rate) <= .002, "Refinamiento temporal");
    Print($"Preámbulo con {count} borrado(s) por canal + ruido digital, semilla 1447", received);
    tolerant = samples;
    tolerantResult = received;
}

var diagnostics = new ReceiverSessionDiagnostics("FDM", "Sintético", false, false, rate, acousticSource: false);
diagnostics.ObserveProgress(tolerantResult);
Require(diagnostics.Snapshot().Events.Count(entry => entry.Detail.Contains("2 borrado(s) tolerado(s)")) == 2,
    "Diagnóstico de sesión conserva los borrados tolerados por canal");

Reject("Tres borrados en preámbulo", Replace(a, '?', 1, 8, 12), Replace(b, '?', 3, 9, 14), expectExcess: true);
Reject("Bit concluyente contrario", Flip(a, 4), Flip(b, 4));
Reject("Borrado en marcador", Replace(a, '?', marker + 2), Replace(b, '?', marker + 2));
Reject("Marcador incorrecto", Flip(a, marker + 2), Flip(b, marker + 2));

string partialA = Replace(a, '?', 2, 5);
string missingB = new('?', b.Length);
var partialSignal = Create(partialA, missingB);
AssertObserved(partialSignal, partialA, missingB);
var partial = receiver.Receive(partialSignal, rate);
var softPartial = softReceiver.Receive(partialSignal, rate);
Require(softPartial.ChannelA.CrcValid == true && !softPartial.ChannelB.HeaderValid && softPartial.ChannelB.CrcValid is null,
    "Clasificación blanda conserva la independencia de A");
Require(partial.Synchronization.State == FdmSynchronizationState.Partial &&
    partial.ChannelA.Text == "Hola" && partial.ChannelA.CrcValid == true &&
    partial.ChannelB.State == FdmTextReceiveState.HeaderNotSynchronized && partial.ChannelB.CrcValid is null &&
    partial.Synchronization.ChannelB?.Header.Bits == new string('?', header.Length), "Recepción independiente de A");
var asymmetric = receiver.Receive(Create(Replace(a, '?', 1, 5, 11), Replace(b, '?', 7)), rate);
Require(asymmetric.Synchronization.State == FdmSynchronizationState.Partial && asymmetric.ChannelA.CrcValid is null &&
    asymmetric.ChannelB.CrcValid == true && asymmetric.ChannelB.Text == "Mundo", "Recepción independiente de B");
Print("Solo A", partial);
Print("Solo B", asymmetric);

// El resto de un símbolo borrado puede hacerse concluyente si se desplaza la ventana.
// Preferir solo la cantidad de borrados desplazaría el inicio y dejaría fuera el final de B.
var tailOnly = Create(a, b);
Array.Clear(tailOnly, offset + 4 * symbolSamples, 4320);
AssertObserved(tailOnly, Replace(a, '?', 4), Replace(b, '?', 4));
var timed = receiver.Receive(tailOnly, rate);
Require(ValidPair(timed) && timed.Synchronization.ChannelA?.ToleratedPreambleErasures == 1 &&
    timed.Synchronization.ChannelB?.ToleratedPreambleErasures == 1,
    "Un fragmento de tono no debe arrastrar la cabecera ni truncar el final de la trama");
var softTimed = softReceiver.Receive(tailOnly, rate);
Require(ValidPair(softTimed) && softTimed.Synchronization.StartSeconds == timed.Synchronization.StartSeconds &&
    softTimed.Synchronization.ChannelA?.ToleratedPreambleErasures == 1 && softTimed.Synchronization.ChannelB?.ToleratedPreambleErasures == 1,
    "El residuo desplazado tampoco gana con clasificación blanda");

var corrupt = receiver.Receive(Create(Flip(partialA, header.Length + 8), Flip(Replace(b, '?', 7), header.Length + 8)), rate);
Require(corrupt.Synchronization.State == FdmSynchronizationState.Complete &&
    new[] { corrupt.ChannelA, corrupt.ChannelB }.All(c => c.State == FdmTextReceiveState.CrcIncorrect && c.CrcValid == false && c.Text is null),
    "Cabeceras toleradas con CRC inválido en ambos canales");
Print("Cabeceras toleradas + CRC incorrecto", corrupt);

var protectedFrames = new FdmTextFrameBuilder().Build("Hola", "Mundo", true);
var protectedAudio = Create(Replace(protectedFrames.ChannelA.TransmittedBits, '?', 3, 9),
    Replace(protectedFrames.ChannelB.TransmittedBits, '?', 1));
var protectedResult = new FdmExperimentAnalyzer().Analyze(protectedAudio, rate, "Hola", "Mundo",
    useHamming: true, recoverErasures: true);
foreach (var channel in new[] { protectedResult.ChannelA, protectedResult.ChannelB })
{
    Require(channel.Reception.CrcValid == true && channel.Hamming is { AppliedBitFlips: 0, RecoveredErasures: 0 } &&
        channel.Before is { Ber: 0, Coverage: 1, InconclusiveBits: 0 } &&
        channel.After is { Ber: 0, Coverage: 1, InconclusiveBits: 0 }, "BER/cobertura del bloque y Hamming excluyen cabecera");
}
string protectedCsv = FdmExperimentCsv.Serialize(protectedResult);
Require(protectedCsv.Contains("\"cabecera_bits\"") &&
    protectedCsv.Contains($"\"{protectedResult.Synchronization.ChannelA!.Header.Bits}\"") &&
    protectedCsv.Contains($"\"{protectedResult.Synchronization.ChannelB!.Header.Bits}\""),
    "CSV conserva las cabeceras observadas con '?'");
var noReference = new ComparisonExperiment().AnalyzeObserved("sintético", tolerant, rate, ExperimentMode.Fdm,
    ExperimentSource.ImportedWav, "Muestras digitales de prueba", "", "", false, false, false, null);
Require(noReference.ValidFrames == 2 && noReference.Channels.All(channel => channel.BerBefore is null), "Comparación sin referencia");

CheckNoMessages("Silencio", new float[4 * rate]);
foreach (int seed in new[] { 42, 123, 8001 })
    CheckNoMessages($"Ruido blanco, semilla {seed}", Create(new string('?', 40), new string('?', 40), .12, seed));
CheckNoMessages("Tono A aislado", Create(new string('1', 40), new string('?', 40)));
CheckNoMessages("Tonos A/B continuos incompatibles", Create(new string('0', 40), new string('1', 40)));

string path = Path.Combine(Path.GetTempPath(), $"fdm-tolerant-{Guid.NewGuid():N}.wav");
try
{
    var captured = new CapturedAudio(rate, 1, 30);
    captured.Append(tolerant, tolerant.Length);
    captured.Complete(CaptureStopReason.Manual);
    var selection = new AudioRecordingSelection();
    selection.SelectMicrophone(captured, "Captura manual sintética");
    CheckSamePair(ReceiveSelected(), "Captura manual sintética");
    captured.SaveWav(path);
    selection.ImportWav(path);
    CheckSamePair(ReceiveSelected(), "Importación WAV");

    FdmTextReceiveResult ReceiveSelected()
    {
        var audio = selection.Current!.Audio;
        return receiver.Receive(audio.GetSamples(), audio.SampleRate);
    }
}
finally { File.Delete(path); }

var incremental = new IncrementalFdmTextReceiver(rate);
for (int begin = 0; begin < tolerant.Length; begin += 240)
    incremental.Append(tolerant.AsSpan(begin, Math.Min(240, tolerant.Length - begin)));
CheckSamePair(incremental.Current!.Result, "Incremental, bloques de 5 ms, durante la captura");
var final = incremental.Complete();
CheckSamePair(final.Result, "Incremental al finalizar");
Require(ReferenceEquals(final, incremental.Complete()), "Complete incremental idempotente");

var truncated = new IncrementalFdmTextReceiver(rate);
truncated.Append(tolerant.AsSpan(0, 2 * rate));
Require(truncated.Complete().Result.Synchronization.Reason.Contains("insuficiente"), "Interrupción previa a cabecera completa");
var payloadCut = new IncrementalFdmTextReceiver(rate);
payloadCut.Append(tolerant.AsSpan(0, 4 * rate));
var incomplete = payloadCut.Complete().Result;
Require(incomplete.ChannelA.State == FdmTextReceiveState.Truncated && incomplete.ChannelA.HeaderValid &&
    incomplete.ChannelA.CrcValid is null, "Interrupción posterior a cabecera tolerante");

var consecutive = tolerant.Concat(new float[rate / 4]).Concat(tolerant).ToArray();
var ambiguous = receiver.Receive(consecutive, rate);
Require(ambiguous.Synchronization.IsAmbiguous && ambiguous.Synchronization.StartSeconds is null &&
    ambiguous.ChannelA.CrcValid is null && ambiguous.ChannelB.CrcValid is null, "Dos grupos separados quedan ambiguos en análisis individual");
Print("Ambigüedad en análisis individual", ambiguous);
var continuous = new ContinuousFdmReceiver(rate);
var entries = new List<ContinuousReception>();
continuous.Received += entries.Add;
for (int begin = 0; begin < consecutive.Length; begin += 240)
    continuous.Append(consecutive.AsSpan(begin, Math.Min(240, consecutive.Length - begin)));
continuous.Complete();
continuous.Complete();
Require(entries.Count == 2 && entries.Select(entry => entry.Id).SequenceEqual(new long[] { 1, 2 }) &&
    entries[0].StartSample < entries[1].StartSample && entries.All(entry => entry.SessionId == continuous.SessionId),
    "Escucha continua rearma sin duplicados");
foreach (var entry in entries) CheckSamePair(entry.Result, "Escucha continua");

using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
Cancelled(() => receiver.Receive(tolerant, rate, cancellation.Token));
var cancelledReader = new IncrementalFdmTextReceiver(rate);
Cancelled(() => cancelledReader.Append(tolerant.AsSpan(0, 240), cancellation.Token));
Require(cancelledReader.Count == 0, "Cancelación incremental conserva estado");
var cancelledContinuous = new ContinuousFdmReceiver(rate);
Cancelled(() => cancelledContinuous.Append(tolerant.AsSpan(0, 240), cancellation.Token));
Require(cancelledContinuous.BufferedSamples == 0, "Cancelación continua conserva estado");
Console.WriteLine("Captura manual sintética, WAV, incremental, escucha consecutiva, interrupciones, Hamming, métricas y cancelación: OK");

void AssertObserved(float[] samples, string expectedA, string expectedB)
{
    var observed = decoder.DecodeHeaders(samples, rate, offset / (double)rate);
    Require(observed.ChannelA.Bits == expectedA[..header.Length] && observed.ChannelB.Bits == expectedB[..header.Length],
        "El detector produjo las decisiones de cabecera esperadas, incluidos los '?'");
}

void Reject(string name, string bitsA, string bitsB, bool expectExcess = false)
{
    var audio = Create(bitsA, bitsB);
    AssertObserved(audio, bitsA, bitsB);
    var result = CheckNoMessages(name, audio);
    if (expectExcess) Require(result.Synchronization.SearchDiagnostics?.ChannelsOverErasureLimit > 0, "Exceso de borrados diagnosticado");
}

FdmTextReceiveResult CheckNoMessages(string name, float[] samples)
{
    var result = receiver.Receive(samples, rate);
    var soft = softReceiver.Receive(samples, rate);
    Require(result.Synchronization.State == FdmSynchronizationState.Failed &&
        result.Synchronization.SearchDiagnostics is { AcceptedPositions: 0 } &&
        result.ChannelA.Text is null && result.ChannelB.Text is null, name);
    Require(soft.Synchronization.State == FdmSynchronizationState.Failed &&
        soft.Synchronization.SearchDiagnostics == result.Synchronization.SearchDiagnostics &&
        soft.ChannelA.CrcValid is null && soft.ChannelB.CrcValid is null, $"{name} · criterio blando");
    Print(name, result);
    return result;
}

void CheckSamePair(FdmTextReceiveResult received, string mode)
{
    Require(ValidPair(received) &&
        received.Synchronization.ChannelA?.Header.Bits == tolerantResult!.Synchronization.ChannelA?.Header.Bits &&
        received.Synchronization.ChannelB?.Header.Bits == tolerantResult.Synchronization.ChannelB?.Header.Bits, mode);
}

static bool ValidPair(FdmTextReceiveResult result) => result.ChannelA is { Text: "Hola", CrcValid: true } &&
    result.ChannelB is { Text: "Mundo", CrcValid: true };

static string Replace(string bits, char replacement, params int[] positions)
{
    var edited = bits.ToCharArray();
    foreach (int position in positions) edited[position] = replacement;
    return new string(edited);
}

static string Flip(string bits, int position) => Replace(bits, bits[position] == '0' ? '1' : '0', position);

static float[] Create(string bitsA, string bitsB, double noise = 0, int seed = 42)
{
    var audio = new float[offset + bitsA.Length * symbolSamples];
    var random = new Random(seed);
    for (int i = 0; i < audio.Length; i++) audio[i] = (float)(noise * (2 * random.NextDouble() - 1));
    for (int symbol = 0; symbol < bitsA.Length; symbol++)
    {
        double a = Frequency(bitsA[symbol], 1200, 1900), b = Frequency(bitsB[symbol], 3000, 3700);
        // Las cuatro portadoras completan ciclos enteros en 100 ms.
        for (int i = 0; i < symbolSamples; i++)
            audio[offset + symbol * symbolSamples + i] +=
                (float)(.075 * (Math.Sin(2 * Math.PI * a * i / rate) + Math.Sin(2 * Math.PI * b * i / rate)));
    }
    return audio;
}

static double Frequency(char bit, double zero, double one) => bit == '0' ? zero : bit == '1' ? one : 0;

static void Print(string description, FdmTextReceiveResult result)
{
    var search = result.Synchronization.SearchDiagnostics!;
    int valid = new[] { result.ChannelA, result.ChannelB }.Count(channel => channel.State == FdmTextReceiveState.Valid);
    Console.WriteLine($"{description}: {search.EvaluatedPositions} posiciones, {search.PositionsWithExactMarker} con marcador, " +
        $"{search.AcceptedPositions} aceptadas, {search.AcceptedChannelHeaders} cabeceras por posición/canal, {valid} mensajes validados");
}

static void Cancelled(Action action)
{
    try { action(); }
    catch (OperationCanceledException) { return; }
    throw new InvalidOperationException("Se perdió la cancelación");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
