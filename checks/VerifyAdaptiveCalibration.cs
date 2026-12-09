#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Buffers.Binary;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = FdmToneMixer.SampleRate;
const int central = rate * 6 / 100, full = rate / 10;
const CalibrationOrigin digital = CalibrationOrigin.Simulation;
float[] quiet = new float[rate * 4 + 17];
var floor = Measure(quiet);
Require(floor.Carriers.All(c => c.Central is { Median: 0, UpperPercentile: 0, IsUsable: true } &&
    c.Full is { WindowCount: 40, ValidWindows: 40 } && c.Central.WindowCount == 66), "Silencio y ventanas incompletas");
var voltages = White(.02, 62);
var white = Measure(voltages);
var whiteAgain = Measure(White(.02, 62));
var louder = Measure(White(.04, 62));
for (int i = 0; i < 4; i++)
{
    var a = white.Carriers[i];
    var b = louder.Carriers[i];
    // Varianza del uniforme y dos grados de libertad del estimador de potencia nominal.
    double expected = 2 * (.02 * .02 / 3) / central;
    Require(a.Central.Mean > .65 * expected && a.Central.Mean < 1.4 * expected, "Potencia blanca en Goertzel");
    Require(a.Central == whiteAgain.Carriers[i].Central && a.Full == whiteAgain.Carriers[i].Full, "Estadísticas reproducibles");
    Require(Math.Abs(b.Central.UpperPercentile / a.Central.UpperPercentile - 4) < 1e-6, "Escala cuadrática de ruido");
}
var impulsive = (float[])voltages.Clone();
for (int i = 0; i < full; i++) impulsive[full + i] += (float)(.5 * Math.Sin(2 * Math.PI * 1200 * i / rate));
var robust = Measure(impulsive).Carriers[0].Full;
Require(robust.Mean > 50 * white.Carriers[0].Full.Mean &&
    robust.UpperPercentile < 2 * white.Carriers[0].Full.UpperPercentile, "Perturbación breve y percentil robusto");

var station = Measure(Tones(4 * rate, rate, (1200, .015)));
Require(station.Carriers[0].Central.PersistentFraction == 1 &&
    station.Carriers[0].CentralThreshold > 100 * station.Carriers[1].CentralThreshold,
    "Interferencia coincidente localizada por frecuencia");
Require(!FdmDetector(station).Analyze(Tones(central, rate, (1200, .015)), rate).ChannelA.Bit.HasValue,
    "Interferencia estable rechazada por su umbral");
Require(!FdmDetector(Measure(Tones(4 * rate, rate, (1200, .2))))
    .Analyze(Tones(central, rate, (1200, .21)), rate).ChannelA.Bit.HasValue, "El límite superior no autoriza saturar el margen");

var clipped = Measure(Enumerable.Repeat(1f, rate * 3).ToArray());
Require(clipped.NoiseLevel.PossibleClipping &&
    clipped.Carriers.All(c => !c.Central.IsUsable && c.Central.ValidWindows == 0), "Clipping ambiental");
Require(!AdaptiveCalibration.MeasureNoise(quiet, rate, CalibrationMode.Fdm, CalibrationOrigin.Microphone, "entrada")
    .Carriers[0].Central.IsUsable, "Silencio digital exacto en entrada física");
Require(!AdaptiveCalibration.MeasureNoise(Enumerable.Repeat(.1f, rate * 2).ToArray(), rate, CalibrationMode.Fdm,
    CalibrationOrigin.Microphone, "entrada").Carriers[0].Central.IsUsable, "Entrada física constante con componente continua");
try
{
    Measure([float.NaN, .. quiet]);
    throw new InvalidOperationException("Muestras no finitas fueron aceptadas.");
}
catch (ArgumentException) { }
try
{
    Measure(new float[rate - 1]);
    throw new InvalidOperationException("Segmento breve aceptado.");
}
catch (ArgumentException) { }

var idealTones = AcousticCalibration.Generate(CalibrationMode.Fdm);
var idealProfile = AdaptiveCalibration.MeasureTones(floor, idealTones, rate);
Require(idealProfile.ToneStartSeconds == 0 && idealProfile.Carriers.All(c => c.Tone is { IsUsable: true } &&
    Math.Abs(c.Tone.ObservedEnergy - .15 * .15 / 2) < 1e-8 && Math.Abs(c.PowerGain!.Value - 1) < 1e-6),
    "Respuesta equilibrada en la secuencia histórica");

var unequal = AnalyzeResponse(.25, 1, .5, 1);
Require(Math.Abs(unequal.Carriers[0].Tone!.RelativeResponse - .03125) < 1e-6 &&
    unequal.Carriers[0].PowerGain == .5 && unequal.Carriers[1].PowerGain == 2 &&
    Math.Abs(unequal.Carriers[2].PowerGain!.Value - .5) < 1e-6 &&
    unequal.Carriers.All(c => c.Tone!.IsUsable), "Respuesta relativa en potencia y límites por par");
var swapped = AnalyzeResponse(1, .25, .5, 1);
Require(swapped.Carriers[0].PowerGain == unequal.Carriers[1].PowerGain &&
    swapped.Carriers[1].PowerGain == unequal.Carriers[0].PowerGain &&
    swapped.Carriers[2].PowerGain == unequal.Carriers[2].PowerGain, "Simetría e independencia");
var partial = AnalyzeResponse(1, 1, .00001, 1);
Require(partial.Carriers[2].Tone is { IsUsable: false } && partial.Carriers[3].PowerGain is null &&
    partial.Carriers[0].PowerGain.HasValue, "Respuesta no medible y calibración parcial");
var damagedTones = (float[])idealTones.Clone();
Array.Fill(damagedTones, 1f, full, 6 * full);
var damagedProfile = AdaptiveCalibration.MeasureTones(floor, damagedTones, rate);
Require(damagedProfile.ToneLevel!.PossibleClipping && damagedProfile.Carriers[0].PowerGain is null &&
    damagedProfile.Carriers[2].PowerGain.HasValue, "Clipping invalida la compensación afectada");
var briefBursts = (float[])idealTones.Clone();
for (int i = 0; i < 4; i++)
{
    Array.Clear(briefBursts, i * rate, full);
    Array.Clear(briefBursts, i * rate + 4 * full, 4 * full);
}
Require(AdaptiveCalibration.MeasureTones(floor, briefBursts, rate).Carriers.All(c => c.PowerGain is null),
    "Tres ventanas energéticas por tono no constituyen una calibración completa");
var shiftedNoisy = new float[rate / 7].Concat(idealTones).Concat(new float[rate / 4]).ToArray();
float[] toneNoise = White(.01, 93);
for (int i = 0; i < shiftedNoisy.Length; i++) shiftedNoisy[i] += toneNoise[i % toneNoise.Length];
var shifted = AdaptiveCalibration.MeasureTones(Measure(toneNoise), shiftedNoisy, rate);
Require(shifted.Carriers.All(c => c.Tone is { IsUsable: true }) &&
    Math.Abs(shifted.ToneStartSeconds!.Value - 1d / 7) <= .1, "Localización con ruido y desplazamiento desconocido");

var signal = Tones(central, rate, (1200, .006), (1900, .004));
var conventional = new FdmToneDetector().Analyze(signal, rate).ChannelA;
var compensated = FdmDetector(unequal, DetectionMode.AdaptiveFull).Analyze(signal, rate).ChannelA;
Require(conventional.Bit is null && compensated.Bit == 0 && compensated.Adaptive is { FixedBit: null } evidence &&
    compensated.Energy0 == conventional.Energy0 && compensated.Energy1 == conventional.Energy1 &&
    evidence.Original.Contrast == conventional.Evidence.Contrast &&
    evidence.Adjusted.Contrast < evidence.Original.Contrast, "Auditoría de energías y compensación favorable");
Require(FdmDetector(unequal, DetectionMode.AdaptiveFull).Analyze(Tones(central, rate, (1200, .002)), rate)
    .ChannelA is { Bit: null, Adaptive.Adjusted.EnergyAccepted: false }, "Ganancia limitada y presencia sobre energía cruda");
var weak = Tones(central, rate, (3000, .003));
Require(new FdmToneDetector().Analyze(weak, rate).ChannelB.Bit is null &&
    FdmDetector(floor).Analyze(weak, rate).ChannelB.Bit == 0, "Umbral reducido bajo condiciones favorables");
Require(FdmDetector(floor).Analyze(weak.AsSpan(0, 5 * rate / 100), rate).ChannelB.Adaptive is null,
    "Longitud sin estadísticas conserva detector fijo");
Require(FdmDetector(floor).Analyze(new float[full], rate).ChannelA is { Bit: null, Adaptive.Adjusted.EnergyAccepted: false },
    "Sin decisión ni cobertura en silencio");
var partialSymbols = FdmDetector(partial, DetectionMode.AdaptiveFull)
    .Analyze(Tones(central, rate, (1200, .03), (3000, .03)), rate);
Require(partialSymbols.ChannelA.Adaptive?.AppliedMode == DetectionMode.AdaptiveFull &&
    partialSymbols.ChannelB.Adaptive?.AppliedMode == DetectionMode.AdaptiveNoise, "Retorno parcial a ruido");

const int alternateRate = 44101;
var remeasured = AdaptiveCalibration.MeasureNoise(Tones(alternateRate * 2, alternateRate, (3700, .02)),
    alternateRate, CalibrationMode.Fdm, digital);
Require(remeasured.Carriers[3].Central.Median is > .00019 and < .00021 &&
    remeasured.Carriers[3].Central.WindowCount == 33, "Tasa efectiva y ventana no entera");
Require(FdmDetector(floor).Analyze(Tones(alternateRate * 6 / 100, alternateRate, (1200, .15)), alternateRate).ChannelA.Adaptive
    is null, "Perfil incompatible por tasa");
var physical = AdaptiveCalibration.MeasureNoise(voltages, rate, CalibrationMode.Fdm, CalibrationOrigin.Microphone, "mic-1");
foreach (var settings in new[]
{
    new DetectionSettings(DetectionMode.AdaptiveNoise, floor, CalibrationOrigin.Microphone, "mic-1"),
    new DetectionSettings(DetectionMode.AdaptiveNoise, physical, CalibrationOrigin.Microphone, "mic-2"),
    new DetectionSettings(DetectionMode.AdaptiveNoise, physical, CalibrationOrigin.Microphone),
    new DetectionSettings(DetectionMode.AdaptiveNoise, null, digital),
    new DetectionSettings(DetectionMode.AdaptiveFull, clipped, digital)
})
{
    Require(new FdmToneDetector(settings: settings).Analyze(signal, rate).ChannelA == conventional,
        "Retorno completo al detector fijo");
    Require(settings.Status(rate, false).Contains("fijo", StringComparison.Ordinal), "Motivo de retorno en estado visible");
}
Require(new FdmToneDetector(settings: new(DetectionMode.AdaptiveNoise, physical, CalibrationOrigin.Microphone, "mic-1"))
    .Analyze(signal, rate).ChannelA.Adaptive is not null, "Coincidencia efectiva de identidad");
Require(new FdmToneDetector(settings: new(DetectionMode.Fixed, idealProfile, digital)).Analyze(signal, rate).ChannelA == conventional,
    "Selección fija explícita y ausencia de estado global");

var detector = FdmDetector(idealProfile, DetectionMode.AdaptiveFull);
var synchronizer = new FdmFrameSynchronizer(FdmSynchronizationCriterion.Advanced, detector);
var receiver = new FdmTextReceiver(synchronizer);
var plain = new FdmTextFrameBuilder().Build("A", "B");
var audio = Frame(plain.ChannelA.TransmittedBits, plain.ChannelB.TransmittedBits);
Require(Pair(receiver.Receive(audio, rate)), "FDM adaptativo y CRC");
var oneBadCrc = receiver.Receive(Frame(Edit(plain.ChannelA.TransmittedBits, 33, '1' == plain.ChannelA.TransmittedBits[33] ? '0' : '1'),
    plain.ChannelB.TransmittedBits), rate);
Require(oneBadCrc.ChannelA is { State: FdmTextReceiveState.CrcIncorrect, Text: null } &&
    oneBadCrc.ChannelB.Text == "B", "CRC incorrecto y publicación parcial");
var malformed = receiver.Receive(Frame(plain.ChannelA.TransmittedBits[..24] + "00000000" + plain.ChannelA.TransmittedBits[32..],
    plain.ChannelB.TransmittedBits), rate);
Require(malformed.ChannelA is { State: FdmTextReceiveState.InvalidLength, Text: null } &&
    malformed.ChannelB.Text == "B", "Longitud incompatible");
byte[] invalidUtf8 = [1, 255, 0, 0, 0, 0];
BinaryPrimitives.WriteUInt32BigEndian(invalidUtf8.AsSpan(2), Crc32.Compute(invalidUtf8.AsSpan(0, 2)));
string badUtf8 = BfskFrameBuilder.Preamble + BfskFrameBuilder.StartMarker +
    string.Concat(invalidUtf8.Select(value => Convert.ToString(value, 2).PadLeft(8, '0')));
Require(receiver.Receive(Frame(badUtf8, plain.ChannelB.TransmittedBits), rate)
    .ChannelA is { State: FdmTextReceiveState.InvalidUtf8, CrcValid: true, Text: null }, "UTF-8 estricto con CRC correcto");
var protectedFrames = new FdmTextFrameBuilder().Build("A", "B", true);
string erased = Edit(Edit(Edit(protectedFrames.ChannelA.TransmittedBits, 1, '?'), 8, '?'), 43, '?');
var protectedAudio = Frame(erased, protectedFrames.ChannelB.TransmittedBits);
var repaired = receiver.Receive(protectedAudio, rate, useHamming: true, recoverErasures: true);
Require(Pair(repaired) && repaired.ChannelA.HammingDiagnostics!.RecoveredErasureCount == 1 &&
    repaired.Synchronization.ChannelA!.ToleratedPreambleErasures == 2, "Hamming, borrado recuperado y preámbulo tolerado");
Require(receiver.Receive(protectedAudio, rate, useHamming: true).ChannelA.CrcValid is null, "Hamming sin recuperación explícita");
string ruined = Edit(plain.ChannelA.TransmittedBits, 19, '?');
var badMarker = receiver.Receive(Frame(ruined, plain.ChannelB.TransmittedBits), rate);
Require(!badMarker.ChannelA.HeaderValid && badMarker.ChannelB.Text == "B", "Marcador inconcluso rechazado");
Require(!receiver.Receive(audio.AsSpan(0, 22 * full), rate).ChannelA.HeaderValid, "Cabecera incompleta");

var chunks = new[] { 240, 317, 17, 901, 4799 };
var inc = new IncrementalFdmTextReceiver(rate, synchronizer: synchronizer);
Feed(audio, part => inc.Append(part));
var final = inc.Complete().Result;
Require(Pair(final) && final.ChannelA.Block!.Symbols.All(s => s.Detection.Adaptive is not null),
    "FDM incremental con perfil conservado");
var continuous = new ContinuousFdmReceiver(rate, synchronizer: synchronizer);
int fdmReceipts = 0;
continuous.Received += reception =>
{
    Require(Pair(reception.Result), "Mensaje continuo FDM");
    fdmReceipts++;
};
float[] successive = [..audio, ..quiet, ..audio];
Feed(successive, part => continuous.Append(part));
continuous.Complete();
Require(fdmReceipts == 2 && continuous.BufferedSamples <= continuous.Capacity, "FDM sucesivo, memoria acotada y sin duplicados");
var bfsk = new BfskToneDetector(settings: new(DetectionMode.AdaptiveFull, idealProfile, digital));
float[] mono = new BfskTextModem().Generate("A", true);
Require(new BfskTextReceiver(bfsk).Receive(mono, rate, useHamming: true).Channel.Text == "A", "BFSK en bloque");
var incMono = new IncrementalBfskTextReceiver(rate, useHamming: true, detector: bfsk);
Feed(mono, part => incMono.Append(part));
var monoResult = incMono.Complete().Result;
Require(monoResult.Channel.Text == "A" && monoResult.Channel.Block!.Symbols.All(s => s.Detection.Adaptive is not null),
    "BFSK incremental");
var continuousMono = new ContinuousBfskReceiver(rate, useHamming: true, detector: bfsk);
int monoReceipts = 0;
continuousMono.Received += reception =>
{
    var channel = reception.Result.ChannelA;
    Require(channel.Text == "A" && channel.Block!.Symbols.All(s => s.Detection.Adaptive is not null),
        $"Mensaje continuo BFSK {reception.Id}: {channel.State}, inicio {reception.StartSample}, {channel.Reason}");
    monoReceipts++;
};
Feed([..mono, ..quiet, ..mono, ..new float[rate / 20]], part => continuousMono.Append(part));
continuousMono.Complete();
Require(monoReceipts == 2, "BFSK continuo conserva configuración en el rearme");
using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
try
{
    new IncrementalFdmTextReceiver(rate, synchronizer: synchronizer).Append(audio, cancelled.Token);
    throw new InvalidOperationException("Cancelación ignorada.");
}
catch (OperationCanceledException) { }

Console.WriteLine("Calibración adaptativa: estadística, calidad, límites, compatibilidad, integridad e incremental BFSK/FDM aprobados.");

AcousticCalibrationProfile Measure(float[] input) => AdaptiveCalibration.MeasureNoise(input, rate, CalibrationMode.Fdm, digital);
AcousticCalibrationProfile AnalyzeResponse(params double[] factors)
{
    var response = (float[])idealTones.Clone();
    for (int i = 0; i < response.Length; i++) response[i] *= (float)factors[i / rate];
    return AdaptiveCalibration.MeasureTones(floor, response, rate);
}
FdmToneDetector FdmDetector(AcousticCalibrationProfile profile, DetectionMode mode = DetectionMode.AdaptiveNoise) =>
    new(settings: new(mode, profile, digital));
float[] White(double amplitude, int seed)
{
    var random = new Random(seed);
    return Enumerable.Range(0, quiet.Length).Select(_ => (float)((2 * random.NextDouble() - 1) * amplitude)).ToArray();
}
float[] Frame(string a, string b)
{
    var output = new float[Math.Max(a.Length, b.Length) * full];
    for (int i = 0; i < output.Length / full; i++)
    {
        Add(a, i, 1200, 1900);
        Add(b, i, 3000, 3700);
    }
    return output;

    void Add(string bits, int index, double zero, double one)
    {
        if (index >= bits.Length || bits[index] == '?') return;
        double frequency = bits[index] == '0' ? zero : one;
        for (int j = 0; j < full; j++)
            output[index * full + j] += (float)(.075 * Math.Sin(2 * Math.PI * frequency * j / rate));
    }
}
void Feed(float[] input, Action<ReadOnlySpan<float>> append)
{
    int offset = 0;
    for (int block = 0; offset < input.Length; block++)
    {
        int size = Math.Min(input.Length - offset, chunks[block % chunks.Length]);
        append(input.AsSpan(offset, size));
        offset += size;
    }
}
static float[] Tones(int length, int sampleRate, params (double Frequency, double Amplitude)[] components) =>
    Enumerable.Range(0, length).Select(i => (float)components.Sum(c => c.Amplitude * Math.Sin(2 * Math.PI * c.Frequency * i / sampleRate))).ToArray();
static string Edit(string bits, int at, char value) => bits[..at] + value + bits[(at + 1)..];
static bool Pair(FdmTextReceiveResult result) => result.ChannelA.Text == "A" && result.ChannelB.Text == "B" &&
    result.ChannelA.CrcValid == true && result.ChannelB.CrcValid == true;
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
