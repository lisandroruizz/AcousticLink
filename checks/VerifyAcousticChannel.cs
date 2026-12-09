#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Signals;

var simulator = new AcousticChannelSimulator();
const int rate = 48000;
float[] source = Tone(1200, rate);
var original = (float[])source.Clone();

AcousticChannelResult Apply(AcousticChannelConfiguration config, int seed = 182, int? header = null) =>
    simulator.Apply(source, rate, config, seed, header);

var ideal = Apply(new());
Require(ideal.Samples.SequenceEqual(source) && !ReferenceEquals(ideal.Samples, source), "El canal ideal copia la señal exacta.");
Near(ideal.Metrics.OriginalRms, Math.Sqrt(0.5), 1e-8, "RMS ideal");
Near(ideal.Metrics.SignalPower, 0.5, 1e-8, "Potencia media ideal");
Near(ideal.Metrics.OriginalPeak, 1, 1e-12, "Pico ideal");
Require(ideal.Metrics.ActualSnrDb is null, "Sin ruido, la SNR no se define.");

var attenuated = Apply(new() { AttenuationDb = 20 });
Near(attenuated.Metrics.ObservedRms / ideal.Metrics.OriginalRms, 0.1, 1e-7, "Ganancia a 20 dB");
Near(attenuated.Metrics.SignalPower / ideal.Metrics.SignalPower, 0.01, 1e-8, "Potencia a 20 dB");

var noisyConfig = new AcousticChannelConfiguration { NoiseKind = AcousticNoiseKind.White,
    TargetSnrDb = -10, AttenuationDb = 20, LeadingMs = 100, OffsetMs = 37, TrailingMs = 200,
    Reflections = [new(35, 0.2)] };
var white = Apply(noisyConfig);
Near(white.Metrics.ActualSnrDb!.Value, -10, 1e-6, "SNR obtenida tras atenuación, eco y desplazamiento");
Require(white.Metrics.ReferenceStartSample == 6576 && white.Metrics.ReferenceSamples == source.Length,
    "La referencia excluye inicio, final y cola.");
Near(white.Metrics.SignalPower, Apply(noisyConfig with { NoiseKind = AcousticNoiseKind.None }).Metrics.SignalPower,
    1e-12, "La potencia útil se mide antes del ruido.");
Require(white.Samples.SequenceEqual(Apply(noisyConfig).Samples), "Repetición idéntica por semilla.");
Require(!white.Samples.SequenceEqual(Apply(noisyConfig, 183).Samples), "Cambiar la semilla cambia la secuencia.");
Require(!Apply(noisyConfig, -1).Samples.SequenceEqual(Apply(noisyConfig, 1).Samples),
    "Las semillas de signos opuestos conservan realizaciones distintas.");
var whiteWithImpulses = Apply(noisyConfig with { Impulses = new(2, 1, 2, AcousticImpulsePlacement.Header) }, header: 2000);
Near(whiteWithImpulses.Metrics.NoisePower, white.Metrics.NoisePower, 0, "Impulsos no cambian el ruido continuo.");
Require(whiteWithImpulses.Metrics.ImpulseStarts.All(i => i >= 6576 && i + 96 <= 8576), "Impulsos contenidos en cabecera.");
var affected = whiteWithImpulses.Metrics.ImpulseStarts.SelectMany(i => Enumerable.Range(i, 96)).ToHashSet();
Require(Enumerable.Range(0, white.Samples.Length).All(i => affected.Contains(i) || white.Samples[i] == whiteWithImpulses.Samples[i]),
    "Ruido continuo idéntico fuera de los impulsos.");
var data = Apply(noisyConfig with { Impulses = new(2, 1, 2, AcousticImpulsePlacement.Data) }, header: 2000);
Require(data.Metrics.ImpulseStarts.All(i => i >= 8576 && i + 96 <= 6576 + source.Length), "Inyección limitada a datos.");

var paired = noisyConfig with { NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = 0.015 };
var low = Apply(paired);
var high = Apply(paired with { AttenuationDb = 0 });
Near(low.Metrics.NoiseRms, 0.015, 1e-8, "RMS fijo");
Near(low.Metrics.NoisePower, high.Metrics.NoisePower, 0, "Ruido absoluto constante");
Near(high.Metrics.ActualSnrDb!.Value - low.Metrics.ActualSnrDb!.Value, 20, 1e-6, "SNR conserva efecto de atenuación");
var quiet = simulator.Apply(new float[rate], rate, paired, 182);
Near(quiet.Metrics.NoiseRms, 0.015, 1e-8, "Ruido fijo sobre silencio");
Require(quiet.Metrics.ActualSnrDb is null, "Silencio con ruido fijo carece de SNR.");
var silent = simulator.Apply(new float[rate], rate, noisyConfig, 182);
Require(silent.Metrics.ActualSnrDb is null && silent.Samples.All(x => x == 0), "SNR objetivo sobre señal sin energía.");
Require(simulator.Apply([], rate, new(), 0).Samples.Length == 0, "Entrada vacía.");

var shortEcho = simulator.Apply([1f, -0.5f], 1000,
    new() { LeadingMs = 1, OffsetMs = 2, TrailingMs = 3, Reflections = [new(3, 0.5), new(6, -0.2)] }, 1);
Require(shortEcho.Samples.SequenceEqual(new float[] { 0, 0, 0, 1, -0.5f, 0, 0.5f, -0.25f, 0, -0.2f, 0.1f, 0, 0, 0 }),
    "Posiciones, polaridad y cola de reflexiones finitas.");
var clipped = simulator.Apply([0.5f, -0.7f, 0f, 0.3f], 1000, new() { ClipLimit = 0.5 }, 1);
Require(clipped.Samples.SequenceEqual(new float[] { 0.5f, -0.5f, 0, 0.3f }) && clipped.Metrics.ClippedSamples == 1,
    "Recorte opcional y conteo estricto.");
Near(clipped.Metrics.ClippedPercent, 25, 0, "Porcentaje de recorte");
Near(clipped.Metrics.PeakBeforeClip, 0.7, 1e-7, "Pico previo");
Near(clipped.Metrics.PeakAfterClip, 0.5, 0, "Pico posterior");

var tonal = simulator.Apply(new float[rate], rate,
    new() { Tones = [new(3700, 0.2, 90, 50, 100)] }, 1).Samples;
Require(tonal.Take(2400).All(s => s == 0) && tonal.Skip(7200).All(s => s == 0), "Duración y ubicación tonal.");
Near(tonal[2400], .2, 1e-7, "Fase del tono");
int crossings = Enumerable.Range(2401, 4799).Count(i => tonal[i - 1] > 0 && tonal[i] <= 0);
Require(crossings == 370, "Frecuencia del tono por cruces de cero.");

foreach (bool bandA in new[] { true, false })
{
    var band = bandA ? new AcousticChannelConfiguration { BandAAttenuationDb = 20 } : new() { BandBAttenuationDb = 20 };
    double center = bandA ? Math.Sqrt(1200 * 1900) : Math.Sqrt(3000 * 3700);
    var filtered = simulator.Apply(Tone(center, rate), rate, band, 1);
    var reference = Tone(center, rate);
    Near(Rms(filtered.Samples.AsSpan(4800)) / Rms(reference.AsSpan(4800)), 0.1, 0.00001, "Ganancia central de biquad");
    int[] carriers = [1200, 1900, 3000, 3700];
    var gains = carriers.Select(hz =>
    {
        var tone = Tone(hz, rate);
        return Rms(simulator.Apply(tone, rate, band, 1).Samples.AsSpan(4800)) / Rms(tone.AsSpan(4800));
    }).ToArray();
    Require(bandA ? gains.Take(2).Max() < gains.Skip(2).Min() : gains.Skip(2).Max() < gains.Take(2).Min(),
        "La banda elegida atenúa más sus dos portadoras.");
}

var murmur = paired with { NoiseKind = AcousticNoiseKind.Murmur };
var background = simulator.Apply(new float[rate], rate, murmur, 400);
Near(background.Metrics.NoiseRms, 0.015, 1e-8, "RMS del murmullo");
Require(background.Samples.SequenceEqual(simulator.Apply(new float[rate], rate, murmur, 400).Samples), "Murmullo reproducible.");
var levels = Enumerable.Range(0, 9).Select(i => Rms(background.Samples.AsSpan(7000 + i * 4800, 4800))).ToArray();
Require(levels.Max() > 1.2 * levels.Min(), "Murmullo variable en el tiempo.");

foreach (var config in new AcousticChannelConfiguration[] {
    new() { AttenuationDb = -1 }, new() { BandAAttenuationDb = double.NaN }, new() { OffsetMs = double.PositiveInfinity },
    new() { NoiseLevel = (AcousticNoiseLevel)888 }, new() { TargetSnrDb = 31 }, new() { ClipLimit = 0 },
    new() { Reflections = [new(501, 0.5)] }, new() { Reflections = Enumerable.Repeat(new AcousticReflection(35, 0.4), 7).ToArray() },
    new() { Tones = [new(24000, 0.2, 0, 0, 100)] }, new() { Impulses = new(1, 1, 2, AcousticImpulsePlacement.Header) },
    new() { NoiseKind = AcousticNoiseKind.Wav }
}) Reject(() => Apply(config));
Reject(() => simulator.Apply(source, 0, new(), 1));
Reject(() => simulator.Apply([float.NaN], rate, new(), 1));
Reject(() => simulator.Apply([float.PositiveInfinity], rate, new(), 1));
Reject(() => simulator.Apply(new float[rate * 30], rate, new() { OffsetMs = 1 }, 1));
using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    simulator.Apply(source, rate, new(), 1, token: cancellation.Token);
    throw new InvalidOperationException("La cancelación se ignoró.");
}
catch (OperationCanceledException) { }
Require(source.SequenceEqual(original), "La entrada permanece intacta tras todos los escenarios.");
Console.WriteLine("Canal ideal, atenuación, SNR/RMS, semillas, ventanas, ecos, filtros, impulsos, tonos, recorte, validación y cancelación: OK");

static float[] Tone(double frequency, int rate) =>
    Enumerable.Range(0, rate).Select(i => (float)Math.Sin(2 * Math.PI * frequency * i / rate)).ToArray();

static double Rms(ReadOnlySpan<float> signal)
{
    double power = 0;
    foreach (float x in signal) power += (double)x * x;
    return Math.Sqrt(power / signal.Length);
}

static void Near(double actual, double expected, double tolerance, string label) =>
    Require(Math.Abs(actual - expected) <= tolerance, $"{label}: {actual} frente a {expected}.");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Se aceptó un parámetro inválido.");
}
