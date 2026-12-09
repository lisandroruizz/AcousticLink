#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = 48000;
const int symbolSamples = 4800;
const int offset = 6576;
const int erasedIndex = 4;

var zero = new SymbolEvidence(700, 200, true);
var one = new SymbolEvidence(200, 700, true);
Require(zero.CandidateBit == 0 && one.CandidateBit == 1 && zero.Dominance == 3.5 &&
    Math.Abs(zero.Contrast!.Value + 5d / 9) < 1e-14 && zero.Contrast == -one.Contrast &&
    zero.SupportFor(0) == one.SupportFor(1) && zero.SupportFor(1) < 0, "Predominancia simétrica y soporte esperado");
Require(new SymbolEvidence(1, 1, true) is { CandidateBit: null, Contrast: 0, Dominance: 1 }, "Empate");
Require(new SymbolEvidence(0, 0, false) is { CandidateBit: null, Contrast: 0, Dominance: null }, "Silencio");
var tiny = new SymbolEvidence(2 * double.Epsilon, double.Epsilon, false);
Require(tiny.Contrast is < 0 && tiny.SupportFor(0) is null, "Contraste subnormal sin soporte por debajo del umbral");
Require(new SymbolEvidence(1, 0, true) is { Dominance: null, Contrast: -1 }, "Denominador nulo");
Require(new SymbolEvidence(double.MaxValue, double.Epsilon, true) is { Dominance: null, Contrast: -1 } &&
    new SymbolEvidence(double.MaxValue, double.MaxValue, true) is { TotalEnergy: null, Contrast: 0 }, "Sin desbordamientos publicados");
foreach (double invalid in new[] { -1, double.NaN, double.PositiveInfinity })
{
    var evidence = new SymbolEvidence(1, invalid, true);
    Require(evidence is { CandidateBit: null, TotalEnergy: null, Contrast: null, Dominance: null } &&
        evidence.SupportFor(0) is null, "Energía inválida excluida");
}

var bfsk = new BfskToneDetector();
var fdm = new FdmToneDetector();
foreach (int sampleRate in new[] { 44100, rate })
{
    foreach (int samples in new[] { sampleRate / 20, sampleRate / 10 })
    {
        var pure = Tone(samples, sampleRate, .1, 1200);
        var detection = bfsk.Analyze(pure, sampleRate);
        Require(detection is { Bit: 0, Evidence.CandidateBit: 0, Evidence.EnergyAccepted: true } &&
            detection.Window == new ToneWindow(sampleRate, samples, 1200, 1900) &&
            Math.Abs(detection.Energy0 - .005) < 1e-9, "Potencia normalizada por N² y tasa de ventana");
    }
}
var dual = Tone(2880, rate, .06, 1200, .043, 1900);
var softBfsk = bfsk.Analyze(dual, rate);
var softFdm = fdm.Analyze(dual, rate);
Require(softBfsk is { Bit: null, Evidence.CandidateBit: 0, Evidence.EnergyAccepted: true } &&
    softFdm.ChannelA is { Bit: null, Evidence.CandidateBit: 0, Evidence.EnergyAccepted: true } &&
    softFdm.ChannelB.Evidence.SupportFor(0) is null, "Candidato separado de la decisión y del otro canal");
Require(fdm.Analyze(Tone(2880, rate, .0005, 1900), rate).ChannelA is
    { Bit: null, Evidence.CandidateBit: 1, Evidence.EnergyAccepted: false }, "Sin soporte FDM aunque predomine un tono débil");
Require(bfsk.Analyze(Tone(2880, rate, .0005, 1900), rate).Evidence.SupportFor(1) is null, "Sin soporte BFSK con RMS bajo");
Require(fdm.Analyze(new float[480], rate).ChannelB is { Bit: null, Evidence.EnergyAccepted: null,
    Window.Frequency1: 3700 }, "Ventana corta sin potencia evaluada, con frecuencias de B");
try
{
    bfsk.Analyze([float.NaN], rate);
    throw new InvalidOperationException("Se aceptó una muestra no finita");
}
catch (ArgumentException) { }

var synchronizer = new FdmFrameSynchronizer(true, useSoftEvidence: true);
var receiver = new FdmTextReceiver(synchronizer);
var frames = new FdmTextFrameBuilder().Build("Hola", "Mundo");
var earlier = Create(+.025);
var reference = new FdmTextReceiver().Receive(earlier, rate);
var experimental = receiver.Receive(earlier, rate);
Require(ValidPair(reference) && ValidPair(experimental) &&
    reference.Synchronization.Ranking is { SelectedStartSample: offset, SupportedErasures: 1 } before &&
    experimental.Synchronization.Ranking is { ReferenceStartSample: offset, SelectedStartSample: offset - 48, SupportedErasures: 1 } after &&
    after.MeanErasureSupport > before.MeanErasureSupport, "El refinamiento usa soporte a igual máscara y mueve solo un paso");
Require(experimental.Synchronization.ChannelA!.Header.Symbols[erasedIndex].Detection is
    { Bit: null, Evidence.CandidateBit: 1 } &&
    experimental.Synchronization.ChannelB!.ToleratedPreambleErasures == 0, "Evidencia favorable conserva el borrado de A");
var later = receiver.Receive(Create(-.025), rate);
Require(ValidPair(later) && later.Synchronization.Ranking?.SelectedStartSample == offset,
    "El soporte de un candidato posterior no debe truncar el CRC al final del audio");

var incremental = new IncrementalFdmTextReceiver(rate, synchronizer: synchronizer);
var continuous = new ContinuousFdmReceiver(rate, synchronizer: synchronizer);
var entries = new List<ContinuousReception>();
continuous.Received += entries.Add;
using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    incremental.Append(earlier.AsSpan(0, 240), cancellation.Token);
    throw new InvalidOperationException("Se perdió la cancelación");
}
catch (OperationCanceledException) { }
Require(incremental.Count == 0, "La cancelación no consume muestras");
var consecutive = earlier.Concat(new float[rate / 4]).Concat(earlier).ToArray();
int[] blockSizes = [240, 113, 379];
for (int begin = 0, block = 0; begin < consecutive.Length; block++)
{
    int count = Math.Min(blockSizes[block % blockSizes.Length], consecutive.Length - begin);
    var samples = consecutive.AsSpan(begin, count);
    continuous.Append(samples);
    Require(continuous.BufferedSamples <= continuous.Capacity, "Búfer continuo acotado");
    if (begin < earlier.Length)
        incremental.Append(samples[..Math.Min(count, earlier.Length - begin)]);
    begin += count;
}
var finished = incremental.Complete();
Require(ValidPair(finished.Result) && finished.Result.Synchronization.Ranking == experimental.Synchronization.Ranking &&
    ReferenceEquals(finished, incremental.Complete()), "Mismo refinamiento con bloques variables y cierre idempotente");
continuous.Complete();
continuous.Complete();
Require(entries.Count == 2 && entries.All(e => ValidPair(e.Result) && e.SessionId == continuous.SessionId),
    "Escucha consecutiva con evidencia, sin duplicados");
Require(receiver.Receive(consecutive, rate).Synchronization.IsAmbiguous, "Análisis individual sigue rechazando grupos separados");

var lowerData = Create(0);
int dataSample = offset + (FdmBitstreamGenerator.HeaderBits + 8) * symbolSamples;
for (int i = dataSample; i < dataSample + symbolSamples; i++) lowerData[i] *= .2f;
Require(ValidPair(new FdmTextReceiver().Receive(lowerData, rate)), "El tono débil conserva energía para el umbral original");
var custom = new FdmFrameSynchronizer(true, new FdmToneDetector(minimumToneEnergy: .001), useSoftEvidence: true);
var customResult = new FdmTextReceiver(custom).Receive(lowerData, rate);
var customIncremental = new IncrementalFdmTextReceiver(rate, synchronizer: custom);
customIncremental.Append(lowerData);
var customFinal = customIncremental.Complete().Result;
Require(new[] { customResult.ChannelA, customResult.ChannelB, customFinal.ChannelA, customFinal.ChannelB }.All(c =>
    c is { HeaderValid: true, State: FdmTextReceiveState.InconclusiveBits, CrcValid: null } &&
    c.Block!.Symbols[8].Detection.Evidence.EnergyAccepted == false),
    "Cabecera y datos comparten el umbral del detector configurado en manual e incremental");
Console.WriteLine("Evidencia BFSK/FDM, ajuste blando en ambos sentidos del contraste, CRC y recepción por bloques: OK");

float[] Create(double slope)
{
    var audio = new float[offset + symbolSamples * frames.TotalSymbols];
    var bitsA = frames.ChannelA.TransmittedBits;
    var bitsB = frames.ChannelB.TransmittedBits;
    for (int symbol = 0; symbol < frames.TotalSymbols; symbol++)
    {
        double a = bitsA[symbol] == '0' ? 1200 : 1900;
        double b = bitsB[symbol] == '0' ? 3000 : 3700;
        for (int i = 0; i < symbolSamples; i++)
        {
            double t = 2 * Math.PI * i / rate;
            double interference = symbol == erasedIndex ? (.055 + slope * (i / (double)symbolSamples - .5)) * Math.Sin(t * (3100 - a)) : 0;
            double edge = i < 48 || i >= symbolSamples - 48 ? .25 : 1;
            audio[offset + symbol * symbolSamples + i] = (float)(edge * (.075 * (Math.Sin(t * a) + Math.Sin(t * b)) + interference));
        }
    }
    return audio;
}

static float[] Tone(int count, int rate, double a, double f, double b = 0, double g = 0) =>
    Enumerable.Range(0, count).Select(i => (float)(a * Math.Sin(2 * Math.PI * f * i / rate) + b * Math.Sin(2 * Math.PI * g * i / rate))).ToArray();

static bool ValidPair(FdmTextReceiveResult result) => result.ChannelA is { CrcValid: true, Text: "Hola" } &&
    result.ChannelB is { CrcValid: true, Text: "Mundo" };

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
