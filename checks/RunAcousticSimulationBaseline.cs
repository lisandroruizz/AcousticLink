#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
FdmAmplitudeProfile[] profiles = [FdmAmplitudeProfile.Original, FdmAmplitudeProfile.ReinforcedBalanced, FdmAmplitudeProfile.Boosted];
string[] scenarios = ["Canal ideal", "Ruido intenso", "Atenuación importante", "Reverberación",
    "Murmullo sintético", "Interferencia sobre portadora", "Aula simulada"];
const int baseSeed = 1447;
const int repeats = 3;
var trials = new List<AcousticSimulationTrial>();
var groups = new List<AcousticSimulationGroup>();
AcousticSimulationRun? first = null;

foreach (var scenario in scenarios)
{
    foreach (var profile in profiles)
        Add(new(scenario, ExperimentMode.Fdm, "Hola", "Mundo", false, false, profile, presets[scenario], baseSeed), repeats);
}
foreach (var scenario in new[] { "Canal ideal", "Ruido intenso", "Aula simulada" })
{
    foreach (var profile in new[] { profiles[0], profiles[2] })
        Add(new(scenario, ExperimentMode.Fdm, "Hola", "Mundo", true, true, profile, presets[scenario], baseSeed), repeats);
}
foreach (var scenario in new[] { "Murmullo sintético", "Aula simulada" })
{
    var strict = new AcousticSimulationRequest(scenario, ExperimentMode.Fdm, "Hola", "Mundo", false,
        false, profiles[2], presets[scenario], baseSeed) { StrictFdm = true };
    Add(strict, repeats);
    for (int i = 0; i < repeats; i++)
    {
        var strictRun = AcousticSimulationExperiment.Run(strict with { Seed = baseSeed + i });
        var tolerant = AcousticSimulationExperiment.Run(strict with { Seed = baseSeed + i, StrictFdm = false });
        Require(strictRun.Degraded.SequenceEqual(tolerant.Degraded), "El criterio FDM cambió las muestras del canal.");
    }
}

var none = new AcousticChannelConfiguration();
var fixedWhite = new AcousticChannelConfiguration { NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms,
    FixedNoiseRms = 0.05 };
var fixedMurmur = fixedWhite with { NoiseKind = AcousticNoiseKind.Murmur };
AcousticTone[] isolated = [new(1200, 0.15, 0, 0, 4800), new(3700, 0.15, 30, 150, 4000)];
foreach (var (name, config) in new (string, AcousticChannelConfiguration)[]
{
    ("Control silencio", none), ("Control blanco", fixedWhite), ("Control murmullo", fixedMurmur),
    ("Control tonos", none with { Tones = isolated }),
    ("Control combinado", fixedMurmur with { Tones = isolated, Impulses = new(8, .4, 35, AcousticImpulsePlacement.Random) })
})
    Add(new(name, ExperimentMode.Fdm, "", "", false, false, profiles[0], config, baseSeed) { NoTransmissionSeconds = 4.8 }, repeats);

foreach (var g in groups.Where(g => g.Request.Scenario == "Canal ideal"))
    Require(g.BothValid == g.Count, "Una referencia ideal perdió la recepción.");

if (args.Length > 0)
    AcousticSimulationExport.SaveCsv(args[0], new(trials.AsReadOnly(), groups.AsReadOnly(), first!));
Console.WriteLine($"Matriz digital: {trials.Count} observaciones, {groups.Count} configuraciones.");
Console.WriteLine("escenario | perfil | Hamming | estricto | n | sinc.A/B | válidos.A/B | ambos/alguno | BER pre | cobertura alineada/global | sin BER | BER post");
foreach (var g in groups)
{
    Console.WriteLine(FormattableString.Invariant(
        $"{g.Request.Scenario} | {g.Request.Profile} | {g.Request.Hamming} | {g.Request.StrictFdm} | {g.Count} | {g.SyncedA}/{g.SyncedB} | {g.ValidA}/{g.ValidB} | {g.BothValid}/{g.AnyValid} | {g.Before.Errors}/{g.Before.Compared} | {g.Before.Compared}/{g.Before.Expected}/{g.Before.ExpectedAll} | {g.Before.MissingBer} | {g.After.Errors}/{g.After.Compared}"));
}
foreach (var g in groups.Where(g => g.Request.NoTransmissionSeconds.HasValue))
{
    var processed = trials.Where(t => t.Request.Scenario == g.Request.Scenario).ToArray();
    Console.WriteLine($"{g.Request.Scenario}: {processed.Sum(t => t.ExactMarkerPositions)} posiciones con marcador, " +
        $"{processed.Sum(t => t.AcceptedPositions)} posiciones aceptadas, {g.SyncedA + g.SyncedB} canales sincronizados, " +
        $"{g.ValidA + g.ValidB} mensajes validados.");
}

void Add(AcousticSimulationRequest request, int n)
{
    var result = AcousticSimulationExperiment.RunSeries(request, n, AcousticSweep.None);
    first ??= result.First;
    string suffix = request.StrictFdm ? " · estricto" : "";
    string label = request.NoTransmissionSeconds.HasValue ? request.Scenario :
        $"{request.Scenario} · {FdmAmplitudeProfiles.Get(request.Profile).Name}{(request.Hamming ? " · Hamming" : "")}{suffix}";
    var observations = result.Trials.Select((trial, i) => trial with { Id = $"BASE-{groups.Count + 1:00}-{i + 1:00}" }).ToArray();
    trials.AddRange(observations);
    groups.Add(result.Groups.Single() with { Label = label });
}

static void Require(bool condition, string text)
{
    if (!condition) throw new InvalidOperationException(text);
}
