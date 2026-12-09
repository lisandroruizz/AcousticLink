#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int historicalSeed = 1447;
// Plan fijado antes de ejecutar: dos semillas consecutivas nuevas,
// sin ajustar los parámetros tras observarlas.
const int evaluationSeed = 7919;
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
var profiles = new[] { FdmAmplitudeProfile.Original, FdmAmplitudeProfile.ReinforcedBalanced, FdmAmplitudeProfile.Boosted };
var trials = new List<AcousticSimulationTrial>();
var groups = new List<AcousticSimulationGroup>();
AcousticSimulationRun? first = null;

const string reverb = "Reverberación";
const string classroom = "Aula simulada";
var reverberant = presets[reverb];
AcousticSimulationExperiment.RunSeries(Request("Canal ideal", profiles[0]), 1, AcousticSweep.None,
    compareFdmCriteria: true, includeAdvanced: true); // calentamiento excluido

foreach (string scenario in new[] { "Canal ideal", "Ruido intenso", "Murmullo sintético", "Atenuación importante",
    "Interferencia sobre portadora", reverb, classroom })
    foreach (var profile in profiles)
        Compare(Request(scenario, profile), 3);
foreach (string scenario in new[] { "Canal ideal", "Ruido intenso", classroom })
    foreach (var profile in new[] { profiles[0], profiles[2] })
        Compare(Request(scenario, profile, hamming: true), 3);

var reservedTone = reverberant with { Tones = [new(1870, .035, 30, 200, 3200)] };
foreach (var profile in new[] { profiles[0], profiles[2] })
{
    Compare(Request(classroom, profile) with { Scenario = classroom + " · históricas 3821", Seed = 3821 }, 3);
    Compare(Request(reverb, profile) with { Scenario = reverb + " + 1870 Hz · históricas 6203", Seed = 6203, Channel = reservedTone }, 3);
}
Compare(Request(reverb, profiles[1]) with { Scenario = reverb + " + 1897 Hz",
    Channel = reverberant with { Tones = [new(1897, .035, 15, 0, 10400)] } }, 3);
Compare(Request(reverb, profiles[2]) with { Scenario = reverb + " + 1200 Hz",
    Channel = reverberant with { Tones = [new(1200, .11, 0, 0, 30000)] } }, 3);
Compare(Request("Canal ideal", profiles[1]) with { Scenario = "Ideal desplazado 73 ms",
    Channel = new() { OffsetMs = 73, TrailingMs = 120 } }, 3);

var variedReverb = reverberant with { OffsetMs = 73, LeadingMs = 25, TrailingMs = 240,
    Reflections = [new(29, .39), new(87, .29), new(155, .12)],
    NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .012 };
foreach (var profile in profiles)
    Compare(Request(reverb, profile) with { Scenario = reverb + " variada · evaluación", Seed = evaluationSeed, Channel = variedReverb }, 2);
Compare(Request(classroom, profiles[2]) with { Scenario = classroom + " · evaluación", Seed = evaluationSeed }, 2);
Compare(Request(reverb, profiles[0]) with { Scenario = reverb + " + 1870 Hz · evaluación", Seed = evaluationSeed, Channel = reservedTone }, 2);

var white = new AcousticChannelConfiguration { NoiseKind = AcousticNoiseKind.White,
    NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .05 };
var murmur = white with { NoiseKind = AcousticNoiseKind.Murmur };
var impulses = new AcousticImpulses(8, .4, 35, AcousticImpulsePlacement.Random);
foreach (var (name, channel) in new (string, AcousticChannelConfiguration)[] {
    ("Silencio", new()),
    ("Blanco", white),
    ("Murmullo", murmur),
    ("Tonos aislados", new() { Tones = [new(1200, .15, 0, 1600, 350), new(3700, .15, 30, 4200, 500)] }),
    ("Portadoras persistentes", new() { Tones = [new(1200, .09, 0, 0, 8000), new(1900, .08, 0, 0, 8000),
        new(3000, .1, 0, 0, 8000), new(3700, .07, 0, 0, 8000)] }),
    ("Interferencias próximas", new() { Tones = [new(1870, .15, 0, 0, 8000), new(1897, .1, 30, 0, 8000)] }),
    ("Impulsos", new() { Impulses = impulses }),
    ("Murmullo, impulsos y tono", murmur with { Impulses = impulses, Tones = [new(1870, .15, 0, 0, 8000)] })
})
    Compare(new("Control " + name, ExperimentMode.Fdm, "", "", false, false, profiles[0], channel, historicalSeed)
        { NoTransmissionSeconds = 8 }, 2);

if (args.Length > 0) AcousticSimulationExport.SaveCsv(args[0], new(trials.AsReadOnly(), groups.AsReadOnly(), first!));
Console.WriteLine($"Tripletas: {trials.Count / 3} en {groups.Count / 3} configuraciones.");
foreach (var criterion in Enum.GetValues<FdmSynchronizationCriterion>())
{
    var observations = trials.Where(t => t.Request.FdmCriterion == criterion).ToArray();
    var positives = observations.Where(t => t.Request.NoTransmissionSeconds is null).ToArray();
    var controls = observations.Except(positives).ToArray();
    var times = positives.Select(t => t.ReceiverElapsed.TotalMilliseconds).Order().ToArray();
    var search = positives.Select(t => t.HeaderSearch!.Acquisition).OfType<FdmAcquisitionDiagnostics>().ToArray();
    Console.WriteLine($"{criterion} · {positives.Length} positivos · mediana {Median(times):0.00} ms · p90 {times[(int)Math.Ceiling(.9 * times.Length) - 1]:0.00} ms · " +
        $"asignación media {positives.Average(t => t.ReceiverAllocatedBytes):0} B · {positives.Sum(t => t.HeaderSearch!.EvaluatedPositions)} posiciones");
    if (search.Length > 0)
        Console.WriteLine($"{search.Sum(s => s.CoarsePositions)} gruesas + {search.Sum(s => s.IntermediatePositions)} intermedias + " +
            $"{search.Sum(s => s.FinePositions)} finas · {search.Sum(s => s.RefinedRegions)} regiones · {search.Sum(s => s.DetectorWindows)} ventanas");
    var controlSearch = controls.Select(t => t.HeaderSearch!.Acquisition).OfType<FdmAcquisitionDiagnostics>().ToArray();
    string regions = controlSearch.Length > 0 ? $"{controlSearch.Sum(s => s.RefinedRegions)} regiones · " +
        $"{controlSearch.Sum(s => s.LocalMaximaA + s.LocalMaximaB)} máximos A+B · " : "";
    Console.WriteLine($"{criterion} · controles {controls.Sum(t => t.Channel.ObservedSeconds):0.###} s · {controls.Sum(t => t.HeaderSearch!.EvaluatedPositions)} posiciones · " +
        regions +
        $"{controls.Sum(t => t.ExactMarkerPositions)} con marcador · {controls.Sum(t => t.HeaderSearch!.AcceptedChannelHeaders)} cabeceras · " +
        $"{controls.Sum(t => t.Channels.Count(c => c.Reception.Block is not null))} bloques observados · " +
        $"{controls.Sum(t => t.Channels.Count(c => c.Valid))} falsas validaciones");
}

AcousticSimulationRequest Request(string scenario, FdmAmplitudeProfile profile, bool hamming = false) =>
    new(scenario, ExperimentMode.Fdm, "Hola", "Mundo", hamming, hamming, profile, presets[scenario], historicalSeed);

void Compare(AcousticSimulationRequest request, int reps)
{
    var series = AcousticSimulationExperiment.RunSeries(request, reps, AcousticSweep.None,
        compareFdmCriteria: true, includeAdvanced: true);
    first ??= series.First;
    for (int i = 0; i < reps; i++)
    {
        var reference = series.Trials[i];
        var soft = series.Trials[i + reps];
        var advanced = series.Trials[i + 2 * reps];
        Require(ReferenceEquals(reference.Channel, soft.Channel) && ReferenceEquals(reference.Channel, advanced.Channel) &&
            reference.Request.Seed == soft.Request.Seed && reference.Request.Seed == advanced.Request.Seed, "Muestras pareadas");
        Require(reference.Channels.Zip(soft.Channels).All(pair => pair.First.Valid == pair.Second.Valid &&
            pair.First.Reception.HeaderValid == pair.Second.Reception.HeaderValid), "Regresión histórica Referencia/Blando");
        Require(reference.Channels.Zip(advanced.Channels).All(pair => !pair.First.Valid || pair.Second.Valid),
            "Avanzado conserva las recuperaciones de Referencia en la matriz");
        Require(advanced.Channels.All(c => !c.Valid || c.MatchesReference == true), "Validación sin correspondencia");
        if (request.NoTransmissionSeconds.HasValue)
            Require(advanced.HeaderSearch!.AcceptedChannelHeaders == 0, "Falsa cabecera en control");
    }
    foreach (var group in series.Groups)
    {
        int ordinal = groups.Count;
        string label = $"{group.Label} · {request.Profile}{(request.Hamming ? " · Hamming" : "")}";
        groups.Add(group with { Label = label });
        var members = series.Trials.Skip(ordinal % 3 * reps).Take(reps);
        trials.AddRange(members.Select((trial, i) => trial with { Id = $"ET4-{ordinal / 3 + 1:00}-{i + 1:00}-{trial.Request.FdmCriterion}" }));
        Console.WriteLine($"{label} | n={reps} | sinc {group.SyncedA}/{group.SyncedB} | " +
            $"válidos {group.ValidA}/{group.ValidB} | ambos/alguno {group.BothValid}/{group.AnyValid} | " +
            $"BER pre {group.Before.Errors}/{group.Before.Compared} | cobertura global {group.Before.Compared}/{group.Before.ExpectedAll} | " +
            $"sin BER {group.Before.MissingBer} | BER post {group.After.Errors}/{group.After.Compared}");
    }
    if (!request.Hamming && (request.Scenario == classroom && request.Profile == profiles[2] ||
        request.Scenario == classroom + " · históricas 3821" && request.Profile == profiles[0]))
        ExamineClassroom(series.First);
}

static void ExamineClassroom(AcousticSimulationRun run)
{
    var decoder = new FdmSequenceDecoder();
    string preamble = BfskFrameBuilder.Preamble;
    string marker = BfskFrameBuilder.StartMarker;
    int exactMarker = 0, accepted = 0;
    // Diagnóstico posterior a la recepción. El receptor jamás recibe este origen.
    double start = run.Trial.Channel.ReferenceStartSample / (double)run.Trial.SampleRate;
    for (int delta = -40; delta <= 80; delta++)
    {
        var channel = decoder.DecodeHeaders(run.Degraded, run.Trial.SampleRate, start + delta / 1000d).ChannelB;
        var prefix = channel.Symbols.Take(preamble.Length).ToArray();
        int erasures = prefix.Count(s => s.Detection.Bit is null);
        int absent = prefix.Count(s => s.Detection.Evidence.EnergyAccepted != true);
        int contrary = prefix.Count(s => s.Detection.Bit is int bit && bit != preamble[s.Index] - '0');
        string markerBits = channel.Bits[preamble.Length..];
        if (markerBits == marker)
        {
            exactMarker++;
            if (erasures <= 2 && contrary == 0) accepted++;
        }
        if (delta is 0 or 20)
        {
            var correlation = FdmPreambleCorrelation.Measure(prefix.Select(s => s.Detection.Evidence).ToArray());
            Console.WriteLine($"Aula B · {run.Trial.Request.Profile} · {run.Trial.Request.Seed} · " +
                $"{(start * 1000 + delta):0.###} ms · correlación {correlation.Score:0.0000} · cobertura {correlation.ValidCount}/16 · " +
                $"sin energía {absent}, borrados {erasures}, contrarios {contrary} · marcador {markerBits}");
        }
    }
    Console.WriteLine($"Aula B · {run.Trial.Request.Seed} · 121 posiciones diagnósticas: {exactMarker} marcadores exactos, {accepted} cabeceras aceptables.");
}

static double Median(double[] values) => (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
