#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int historicalSeed = 1447;
// Reservadas antes de iniciar las comparaciones de esta etapa.
const int evaluationSeed = 9323;
const string classroom = "Aula simulada";
const string attenuation = "Atenuación importante";
const string reverb = "Reverberación";
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
var original = FdmAmplitudeProfile.Original;
var balanced = FdmAmplitudeProfile.ReinforcedBalanced;
var boosted = FdmAmplitudeProfile.Boosted;
var modes = Enum.GetValues<DetectionMode>();
var trials = new List<AcousticSimulationTrial>();
var groups = new List<AcousticSimulationGroup>();
AcousticSimulationRun? first = null;
var balancedNoise = new AcousticChannelConfiguration { NoiseKind = AcousticNoiseKind.White,
    NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .009 };
var selective = balancedNoise with { CarrierAttenuation = new(3000, 22) };
var unequal = balancedNoise with { BandBAttenuationDb = 22 };
var interference = presets[reverb];
var quick = args.Contains("--quick", StringComparer.Ordinal);

AcousticSimulationExperiment.RunSeries(Request("Canal ideal", original), 1, AcousticSweep.None,
    compareDetectionModes: true);

if (quick)
{
    Compare(Request("Canal ideal", original), 1);
    Compare(Request(classroom, boosted), 1);
    Compare(Request(attenuation, original) with { AdvancedFdm = false }, 1);
    Compare(Control("Control persistentes", new() {
        Tones = [new(1200, .12, 0, 0, 8000), new(3700, .12, 0, 0, 8000)] }), 1);
}
else
{
    foreach (var (scenario, profile, hamming) in new[] {
        ("Canal ideal", original, false), ("Canal ideal", balanced, true),
        ("Ruido intenso", original, true), ("Ruido intenso", balanced, false),
        ("Murmullo sintético", boosted, false), (attenuation, original, false),
        (attenuation, balanced, false), (attenuation, boosted, false),
        (reverb, original, false), ("Interferencia sobre portadora", boosted, false)
    })
        Compare(Request(scenario, profile, hamming), 3);

    // Reproducir las 23 transmisiones de Aula de la etapa anterior con sus perfiles y semillas.
    foreach (var profile in new[] { original, balanced, boosted }) Compare(Request(classroom, profile), 3);
    foreach (var profile in new[] { original, boosted })
    {
        Compare(Request(classroom, profile, hamming: true), 3);
        Compare(Request(classroom, profile) with { Seed = 3821 }, 3);
    }
    Compare(Request(classroom, boosted) with { Seed = 7919 }, 2);

    Compare(Request("Canal ideal", balanced) with { Scenario = "Banda B −22 dB", Channel = unequal }, 3);
    Compare(Request("Canal ideal", balanced) with { Scenario = "Portadora 3000 Hz −22 dB", Channel = selective }, 3);
    Compare(Request(reverb, original) with { Scenario = "Reverberación + 1870 Hz", Seed = 6203,
        Channel = interference with { Tones = [new(1870, .035, 30, 200, 3200)] } }, 3);
    Compare(Request(reverb, balanced) with { Scenario = "Reverberación + 1897 Hz",
        Channel = interference with { Tones = [new(1897, .035, 15, 0, 10400)] } }, 3);

    foreach (var (scenario, profile) in new[] { ("Canal ideal", original), (attenuation, original),
        (reverb, original), (classroom, boosted) })
        Compare(Request(scenario, profile) with { AdvancedFdm = false }, 1);
    foreach (bool hamming in new[] { false, true })
        Compare(Request("Canal ideal", original, hamming) with { Mode = ExperimentMode.Bfsk, AdvancedFdm = false }, 1);

    var noisy = balancedNoise with { FixedNoiseRms = .055, AttenuationDb = 18 };
    Compare(Request("Canal ideal", balanced) with { Scenario = "Más ruido después de calibrar",
        Channel = noisy, CalibrationChannel = balancedNoise }, 3);
    Compare(Request("Canal ideal", original) with { Scenario = "Aparece una interferencia de 1897 Hz",
        Channel = balancedNoise with { Tones = [new(1897, .07, 0, 0, 20000)] }, CalibrationChannel = balancedNoise }, 3);
    Compare(Request("Canal ideal", original) with { Scenario = "Cambia la respuesta de 3000 Hz",
        Channel = selective, CalibrationChannel = balancedNoise }, 3);

    var white = balancedNoise with { FixedNoiseRms = .05 };
    var murmur = white with { NoiseKind = AcousticNoiseKind.Murmur };
    foreach (var (name, channel) in new (string, AcousticChannelConfiguration)[] {
        ("Silencio", new()), ("Blanco", white), ("Murmullo", murmur),
        ("Tonos alejados", new() { Tones = [new(1330, .15, 0, 0, 8000), new(3470, .15, 0, 0, 8000)] }),
        ("Portadoras persistentes", new() {
            Tones = [new(1200, .09, 0, 0, 8000), new(1900, .08, 0, 0, 8000),
                new(3000, .1, 0, 0, 8000), new(3700, .07, 0, 0, 8000)] }),
        ("Interferencias próximas", new() { Tones = [new(1870, .15, 0, 0, 8000), new(1897, .1, 30, 0, 8000)] }),
        ("Impulsos", new() { Impulses = new(8, .4, 35, AcousticImpulsePlacement.Random) }),
        ("Observación recortada", white with { ClipLimit = .015 }),
        ("Tono de calibración muy débil", balancedNoise with { CarrierAttenuation = new(3000, 40), AttenuationDb = 20 })
    })
        Compare(Control("Control " + name, channel), 2);
    Compare(Control("Control alternancia", new()) with { AlternatingControl = true }, 2);

    Compare(Request("Ruido intenso", balanced, hamming: true) with { Seed = evaluationSeed }, 2);
    Compare(Request(classroom, boosted) with { Seed = evaluationSeed }, 2);
    Compare(Request("Canal ideal", balanced) with { Scenario = "Portadora 3000 Hz −22 dB", Seed = evaluationSeed,
        Channel = selective }, 2);
    Compare(Request("Canal ideal", balanced) with { Scenario = "Más ruido después de calibrar", Seed = evaluationSeed,
        Channel = noisy, CalibrationChannel = balancedNoise }, 2);
}

var csv = args.FirstOrDefault(arg => arg != "--quick");
if (csv is not null) AcousticSimulationExport.SaveCsv(csv, new(trials.AsReadOnly(), groups.AsReadOnly(), first!));

Console.WriteLine($"Comparaciones pareadas: {trials.Count / modes.Length} · configuraciones: {groups.Count / modes.Length}.");
var advanced = trials.Where(t => t.Request.AdvancedFdm).ToArray();
var positive = advanced.Where(t => !t.Request.NoTransmissionSeconds.HasValue).ToArray();
var development = positive.Where(t => t.Request.Seed < evaluationSeed).ToArray();
var evaluation = positive.Where(t => t.Request.Seed >= evaluationSeed).ToArray();
var historicalClassroom = development.Where(t => t.Request.Scenario == classroom).ToArray();
var stale = positive.Where(t => t.Request.CalibrationChannel is not null).ToArray();
var controls = advanced.Where(t => t.Request.NoTransmissionSeconds.HasValue).ToArray();
Summarize("Avanzado total", positive);
Summarize("Avanzado desarrollo", development);
Summarize("Avanzado semillas nuevas", evaluation);
Summarize("Aula histórica", historicalClassroom);
Summarize("Calibración anterior a un cambio", stale);
Summarize("Referencia", trials.Where(t => !t.Request.AdvancedFdm && t.Request.Mode == ExperimentMode.Fdm).ToArray());

foreach (var mode in modes)
{
    var negatives = controls.Where(t => t.Request.DetectionMode == mode).ToArray();
    Console.WriteLine($"Control {mode} · n={negatives.Length} · {negatives.Sum(t => t.Channel.ObservedSeconds):0.###} s · " +
        $"{negatives.Sum(t => t.HeaderSearch!.EvaluatedPositions)} posiciones, " +
        $"{negatives.Sum(t => t.HeaderSearch!.Acquisition!.RefinedRegions)} regiones, " +
        $"{negatives.Sum(t => t.ExactMarkerPositions)} marcadores exactos, " +
        $"{negatives.Sum(t => t.HeaderSearch!.AcceptedChannelHeaders)} cabeceras, " +
        $"{negatives.Sum(t => t.Channels.Count(c => c.Reception.Block is not null))} bloques, " +
        $"{negatives.Sum(t => t.Channels.Count(c => c.Valid))} falsas validaciones.");
}
var calibrationTimes = positive.Where(t => t.Request.DetectionMode == DetectionMode.Fixed)
    .Select(t => t.Calibration!.Elapsed.TotalMilliseconds).Order().ToArray();
Console.WriteLine($"Calibración (generación y estimación) n={calibrationTimes.Length} · " +
    $"mediana {Median(calibrationTimes):0.00} ms · p90 {P90(calibrationTimes):0.00} ms.");

AcousticSimulationRequest Request(string label, FdmAmplitudeProfile profile, bool hamming = false) =>
    new(label, ExperimentMode.Fdm, "Hola", "Mundo", hamming, hamming, profile, presets[label], historicalSeed)
    { AdvancedFdm = true };

AcousticSimulationRequest Control(string label, AcousticChannelConfiguration channel) =>
    new(label, ExperimentMode.Fdm, "", "", false, false, original, channel, historicalSeed)
    { AdvancedFdm = true, NoTransmissionSeconds = 8 };

void Compare(AcousticSimulationRequest request, int repetitions)
{
    var series = AcousticSimulationExperiment.RunSeries(request, repetitions, AcousticSweep.None, compareDetectionModes: true);
    first ??= series.First;
    int configuration = groups.Count / modes.Length + 1;
    Require(series.Groups.Count == modes.Length, "Comparación incompleta");
    for (int i = 0; i < repetitions; i++)
    {
        var reference = series.Trials[i];
        var calibration = reference.Calibration!;
        Require(reference.Request.Seed != calibration.NoiseSeed && reference.Request.Seed != calibration.ToneSeed &&
            calibration.NoiseSeed != calibration.ToneSeed, "Semillas separadas");
        if (request.CalibrationChannel is null && reference.Channel.NoisePower > 0)
            Require(Math.Abs(reference.Channel.NoiseRms - calibration.EnvironmentalNoiseRms) < 1e-7,
                "La observación de calibración requiere el mismo RMS objetivo");
        foreach (var mode in modes)
        {
            var candidate = series.Trials[(int)mode * repetitions + i];
            Require(ReferenceEquals(reference.Channel, candidate.Channel) &&
                ReferenceEquals(reference.Calibration, candidate.Calibration) && reference.Request.Seed == candidate.Request.Seed,
                "Las observaciones deben estar pareadas");
            Require(candidate.Channels.All(c => !c.Valid || c.MatchesReference == true), "Validación sin correspondencia");
            Require(candidate.Channels.All(c => !c.Valid || c.Measurement?.Before?.ObservedBits == c.Reception.Block?.Bits),
                "La BER debe usar las decisiones originales del detector que validó la trama.");
            if (request.NoTransmissionSeconds.HasValue)
                Require(candidate.HeaderSearch!.AcceptedChannelHeaders == 0, "Falsa cabecera en control: " + request.Scenario);
        }
    }
    for (int i = 0; i < modes.Length; i++)
    {
        var mode = modes[i];
        var group = series.Groups[i];
        var members = series.Trials.Skip(i * repetitions).Take(repetitions);
        string label = $"{group.Label} · {request.Mode} · {request.Profile} · {request.FdmCriterion} · " +
            $"{request.Seed}–{request.Seed + repetitions - 1}{(request.Hamming ? " · Hamming" : "")}";
        groups.Add(group with { Label = label });
        trials.AddRange(members.Select((trial, j) => trial with { Id = $"ET5-{configuration:00}-{j + 1:00}-{mode}" }));
        Console.WriteLine($"{label} · n={group.Count} | sinc {group.SyncedA}/{group.SyncedB} " +
            $"| válidos {group.ValidA}/{group.ValidB} | ambos/alguno {group.BothValid}/{group.AnyValid} " +
            $"| BER pre {group.Before.Errors}/{group.Before.Compared} | cobertura {group.Before.Compared}/{group.Before.ExpectedAll} " +
            $"| sin BER {group.Before.MissingBer} | BER post {group.After.Errors}/{group.After.Compared} " +
            $"| cobertura post {group.After.Compared}/{group.After.ExpectedAll}");
    }

    bool priorityClassroom = request.Scenario == classroom && request.AdvancedFdm && !request.Hamming &&
        (request.Seed == 1447 && request.Profile == boosted || request.Seed == 3821 && request.Profile == original);
    if (priorityClassroom) ExamineClassroom(series, repetitions);
    if (request.Scenario == attenuation && request.Seed == 1447 && request.Profile == original && !request.AdvancedFdm)
        ExamineAttenuation(series, repetitions);
    if (request.CalibrationChannel is not null)
    {
        var recalibrated = AcousticSimulationExperiment.Run(request with
        { CalibrationChannel = null, DetectionMode = DetectionMode.AdaptiveFull });
        var previous = series.Trials[2 * repetitions];
        Require(series.First.Degraded.SequenceEqual(recalibrated.Degraded), "La recalibración se prueba sobre la misma observación.");
        string States(AcousticSimulationTrial observation) =>
            string.Join(" / ", observation.Channels.Select(channel => channel.Reception.State));
        Console.WriteLine($"Perfil anterior y recién medido · {request.Scenario} · {request.Seed} · " +
            $"{States(previous)} frente a {States(recalibrated.Trial)}.");
        Console.WriteLine($"  anterior {previous.DetectionStatus} · recién medido {recalibrated.Trial.DetectionStatus}");
    }
}

void ExamineClassroom(AcousticSimulationSeries series, int repetitions)
{
    var wave = series.First;
    string preamble = BfskFrameBuilder.Preamble;
    string marker = BfskFrameBuilder.StartMarker;
    int rate = wave.Trial.SampleRate;
    // Barrido explicativo posterior. Solo aquí se consulta la posición cierta de emisión.
    double emitted = wave.Trial.Channel.ReferenceStartSample / (double)rate;
    foreach (var mode in modes)
    {
        var trial = series.Trials[(int)mode * repetitions];
        var decoder = DiagnosticDecoder(trial);
        for (int channel = 0; channel < 2; channel++)
        {
            int exact = 0, accepted = 0;
            for (int delta = -40; delta <= 80; delta++)
            {
                var header = decoder.DecodeHeaders(wave.Degraded, rate, emitted + delta / 1000d);
                var sequence = channel == 0 ? header.ChannelA : header.ChannelB;
                var prefix = sequence.Symbols.Take(preamble.Length).ToArray();
                int erasures = prefix.Count(s => s.Detection.Bit is null);
                int contrary = prefix.Count(s => s.Detection.Bit is int bit && bit != preamble[s.Index] - '0');
                string markerBits = sequence.Bits[preamble.Length..];
                if (markerBits == marker)
                {
                    exact++;
                    if (erasures <= 2 && contrary == 0) accepted++;
                }
                if (delta is 0 or 20)
                {
                    var correlation = FdmPreambleCorrelation.Measure(prefix.Select(s => s.Detection.Evidence).ToArray());
                    Console.WriteLine($"Aula {trial.Request.Profile} {trial.Request.Seed} {trial.Channels[channel].Name} {mode} · " +
                        $"{1000 * emitted + delta:0.###} ms · corr {correlation.Score:0.0000} · presencia {correlation.ValidCount}/16 · " +
                        $"preámbulo {sequence.Bits[..preamble.Length]} · ?={erasures} · contrarios={contrary} · marcador {markerBits}");
                    if (delta == 20)
                    {
                        foreach (var symbol in sequence.Symbols)
                            PrintSymbol(symbol.Index, symbol.Detection);
                        if (mode == DetectionMode.AdaptiveFull)
                            PrintComponents(sequence.Symbols.Select(s => s.Detection).ToArray(),
                                trial.Calibration!.Profile.Carriers, channel, preamble + marker);
                    }
                }
            }
            var received = trial.Channels[channel];
            Console.WriteLine($"Aula {trial.Request.Seed} {received.Name} {mode} · {exact}/121 marcadores exactos · " +
                $"{accepted}/121 cabeceras aceptables · origen elegido {received.StartSeconds * 1000:0.###} ms · " +
                $"{received.Reception.State} · CRC {received.Reception.CrcValid}");
        }
    }
}

void ExamineAttenuation(AcousticSimulationSeries series, int repetitions)
{
    var initial = series.First.Trial.Channels[0];
    var symbol = initial.Reception.Block!.Symbols.Single(s => s.Detection.Bit is null);
    Require(initial.StartSeconds == .039 && Math.Abs(symbol.Detection.Energy0 - 3.1052193e-6) < 1e-12 &&
        Math.Abs(symbol.Detection.Energy1 - 1.1868922e-5) < 1e-12, "Reproducir el símbolo histórico BASE-07-01");
    foreach (var mode in modes)
    {
        var trial = series.Trials[(int)mode * repetitions];
        var settings = new DetectionSettings(mode, trial.Calibration!.Profile, CalibrationOrigin.Simulation);
        var detector = new FdmToneDetector(settings: settings);
        var observation = detector.Analyze(series.First.Degraded.AsSpan(symbol.AnalysisStartSample, symbol.AnalysisSampleCount),
            trial.SampleRate).ChannelA;
        Console.WriteLine($"BASE-07-01 · A · {mode} · [{symbol.AnalysisStartSample}, " +
            $"{symbol.AnalysisStartSample + symbol.AnalysisSampleCount}) · CRC autónomo {trial.Channels[0].Reception.CrcValid}");
        PrintSymbol(symbol.Index, observation);
        if (mode == DetectionMode.AdaptiveFull) PrintComponents([observation], trial.Calibration!.Profile.Carriers, 0, "1");
    }
}

FdmSequenceDecoder DiagnosticDecoder(AcousticSimulationTrial trial) => new(new FdmToneDetector(settings:
    new(trial.Request.DetectionMode, trial.Calibration!.Profile, CalibrationOrigin.Simulation)));

static void PrintSymbol(int index, BfskDetectionResult result)
{
    var adaptive = result.Adaptive;
    Console.WriteLine($"  {index:00} E0/E1 {result.Energy0:G8}/{result.Energy1:G8} · " +
        $"ruido {adaptive?.Noise0:G8}/{adaptive?.Noise1:G8} · ajustadas {adaptive?.Adjusted.Energy0:G8}/{adaptive?.Adjusted.Energy1:G8} · " +
        $"contraste bruto {new SymbolEvidence(result.Energy0, result.Energy1, null).Contrast:0.0000} · activo {result.Evidence.Contrast:0.0000} · " +
        $"umbral {adaptive?.Threshold:G8} · presencia {result.Evidence.EnergyAccepted} · " +
        $"candidato {result.Evidence.CandidateBit} · decisión {result.Bit?.ToString() ?? "?"} · {result.Reason}");
}

static void PrintComponents(BfskDetectionResult[] observations, IReadOnlyList<CarrierCalibration> carriers,
    int channel, string referenceBits)
{
    var zero = carriers[channel * 2];
    var one = carriers[channel * 2 + 1];
    if (zero.PowerGain is not double gain0 || one.PowerGain is not double gain1 ||
        zero.CentralThreshold is not double threshold0 || one.CentralThreshold is not double threshold1)
        return;
    // Experimento diagnóstico sobre ventanas centrales ya observadas, con el mismo criterio
    // de presencia en las cuatro variantes. No cambia el receptor ni impone un reloj para recibir.
    double ratio = new FdmToneDetector().MinimumEnergyRatio;
    foreach (var (label, subtract, compensate) in new[] { ("umbral", false, false), ("resta", true, false),
        ("respuesta", false, true), ("resta y respuesta", true, true) })
    {
        int correct = 0, errors = 0, erasures = 0;
        for (int index = 0; index < observations.Length; index++)
        {
            var observation = observations[index];
            double adjusted0 = Math.Max(0, observation.Energy0 - (subtract ? zero.Central.Median : 0)) / (compensate ? gain0 : 1);
            double adjusted1 = Math.Max(0, observation.Energy1 - (subtract ? one.Central.Median : 0)) / (compensate ? gain1 : 1);
            bool present0 = zero.Central.UpperPercentile * AdaptiveCalibration.NoiseMargin <= AdaptiveCalibration.MaximumThreshold &&
                observation.Energy0 >= threshold0;
            bool present1 = one.Central.UpperPercentile * AdaptiveCalibration.NoiseMargin <= AdaptiveCalibration.MaximumThreshold &&
                observation.Energy1 >= threshold1;
            int? bit = adjusted0 > adjusted1 && present0 && adjusted0 >= ratio * adjusted1 ? 0
                : adjusted1 > adjusted0 && present1 && adjusted1 >= ratio * adjusted0 ? 1 : null;
            if (bit is null) erasures++;
            else if (bit == referenceBits[index] - '0') correct++;
            else errors++;
        }
        Console.WriteLine($"  Componentes {label} · {correct} correctas, {errors} contrarias, {erasures} inconclusas.");
    }
}

void Summarize(string label, AcousticSimulationTrial[] subset)
{
    foreach (var mode in modes)
    {
        var selection = subset.Where(x => x.Request.DetectionMode == mode).ToArray();
        if (selection.Length == 0) continue;
        // Los ensayos con y sin Hamming se suman a partir de sus propias definiciones de BER.
        var aggregate = AcousticSimulationGroup.From(label, selection[0].Request with { Hamming = false }, selection);
        var protectedTrials = selection.Where(t => t.Request.Hamming).ToArray();
        var after = AcousticSimulationGroup.From(label, selection[0].Request with { Hamming = true }, protectedTrials).After;
        var times = selection.Select(t => t.ReceiverElapsed.TotalMilliseconds).Order().ToArray();
        Console.WriteLine($"{label} {mode} · n={aggregate.Count} · sinc {aggregate.SyncedA}/{aggregate.SyncedB} · " +
            $"válidos {aggregate.ValidA}/{aggregate.ValidB} · ambos/alguno {aggregate.BothValid}/{aggregate.AnyValid} · " +
            $"BER pre {aggregate.Before.Errors}/{aggregate.Before.Compared} · cobertura {aggregate.Before.Compared}/{aggregate.Before.ExpectedAll} · " +
            $"sin BER pre {aggregate.Before.MissingBer} · BER post {after.Errors}/{after.Compared} · " +
            $"cobertura post {after.Compared}/{after.ExpectedAll} · sin BER post {after.MissingBer} · " +
            $"mediana {Median(times):0.00} ms · p90 {P90(times):0.00} ms · asignación {selection.Average(t => t.ReceiverAllocatedBytes):0} B.");
    }
}

static double Median(double[] values) => values.Length == 0 ? double.NaN :
    (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
static double P90(double[] values) => values.Length == 0 ? double.NaN : values[(int)Math.Ceiling(.9 * values.Length) - 1];

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
