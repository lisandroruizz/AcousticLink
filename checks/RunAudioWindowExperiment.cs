#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
var original = FdmAmplitudeProfile.Original;
var boosted = FdmAmplitudeProfile.Boosted;
const string aula = "Aula simulada";
const string reverb = "Reverberación";
var reverberation = presets[reverb];
var near1870 = reverberation with { Tones = [new(1870, .035, 30, 200, 3200)] };
var near1897 = reverberation with { Tones = [new(1897, .035, 15, 0, 10400)] };
var windows = args.Length == 0 ? Enum.GetValues<SymbolWindow>() :
    args.Select(arg => Enum.Parse<SymbolWindow>(arg)).Prepend(SymbolWindow.Central60).Distinct().ToArray();
bool final = args.Length > 0;
var requests = new List<AcousticSimulationRequest> {
    Request("Canal ideal", original, 1447),
    Request(reverb, original, 1447),
    Request(reverb, original, 6203) with { Scenario = "Reverberación + 1870 Hz", Channel = near1870 },
    Request(reverb, FdmAmplitudeProfile.ReinforcedBalanced, 1447) with { Scenario = "Reverberación + 1897 Hz", Channel = near1897 },
    Request(aula, boosted, 1447, hamming: true),
    Request(aula, original, 3821)
};
if (final)
{
    requests.Add(Request(aula, boosted, 1447));
    requests.Add(Request(aula, original, 3821, hamming: true));
    // Semillas reservadas antes de comparar las variantes.
    requests.Add(Request(aula, boosted, 10613, hamming: true));
    requests.Add(Request(reverb, original, 10614));
    requests.Add(Request(reverb, original, 10615) with { Scenario = "Reverberación + 1870 Hz", Channel = near1870 });
    requests.Add(Request(aula, original, 10616, hamming: true));
}
requests.AddRange([
    Control("Silencio", new()),
    Control("Murmullo", new() { NoiseKind = AcousticNoiseKind.Murmur,
        NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .05 }),
    Control("Interferencias próximas", new() { Tones = [new(1870, .15, 0, 0, 8000), new(1897, .10, 30, 0, 8000)] }),
    Control("Alternancia", new()) with { AlternatingControl = true }
]);

foreach (var window in windows)
    _ = AcousticSimulationExperiment.Run(requests[0] with { CentralWindow = window });
var results = windows.ToDictionary(window => window, _ => new List<AcousticSimulationTrial>());
Console.WriteLine("Escenario | perfil | semilla | Hamming | ms ventana | sinc A/B | inconclusos trama A/B | CRC A/B | BER pre | cobertura pre | tiempo ms");
for (int index = 0; index < requests.Count; index++)
{
    var request = requests[index];
    AcousticSimulationRun? paired = null;
    foreach (var window in windows.Skip(index % windows.Length).Concat(windows.Take(index % windows.Length)))
    {
        var run = AcousticSimulationExperiment.Run(request with { CentralWindow = window });
        var trial = run.Trial;
        paired ??= run;
        Require(paired.Degraded.AsSpan().SequenceEqual(run.Degraded), "Audio pareado divergente.");
        Require(trial.Calibration?.Profile.CentralWindow == window &&
            trial.Calibration.NoiseSeed != request.Seed && trial.Calibration.ToneSeed != request.Seed,
            "Calibración incompatible o con semillas compartidas.");
        Require(trial.Channels.All(c => !c.Valid || c.MatchesReference == true), "CRC válido con texto incorrecto.");
        Require(trial.Channels.All(c => !c.Valid || c.Measurement?.Before?.ObservedBits == c.Reception.Block?.Bits),
            "La BER debe conservar las decisiones originales que entraron al receptor.");
        if (request.NoTransmissionSeconds.HasValue)
            Require(trial.HeaderSearch?.AcceptedChannelHeaders == 0 && trial.Channels.All(c => !c.Valid),
                "Aceptación falsa en " + request.Scenario);
        results[window].Add(trial);
        var before = trial.Channels.Select(c => c.Measurement?.Before).ToArray();
        var totals = AcousticSimulationGroup.From(request.Scenario, request, [trial]).Before;
        Console.WriteLine($"{request.Scenario} | {request.Profile} | {request.Seed} | {request.Hamming} | {(int)window} | " +
            $"{Join(trial.Channels.Select(c => c.StartSeconds.HasValue ? "sí" : "no"))} | " +
            $"{Join(before.Select(b => b?.InconclusiveBits.ToString() ?? "—"))} | " +
            $"{Join(trial.Channels.Select(c => c.Reception.CrcValid is bool crc ? crc ? "válido" : "inválido" : "—"))} | " +
            $"{totals.Errors}/{totals.Compared} | {totals.Compared}/{totals.ExpectedAll} | {trial.ReceiverElapsed.TotalMilliseconds:F1}");
    }
}

foreach (var (window, trials) in results)
{
    var positive = trials.Where(t => t.Request.NoTransmissionSeconds is null).ToArray();
    var totals = AcousticSimulationGroup.From("Total", positive[0].Request, positive);
    var protectedTrials = positive.Where(t => t.Request.Hamming).ToArray();
    var after = AcousticSimulationGroup.From("Hamming", protectedTrials[0].Request, protectedTrials).After;
    var times = positive.Select(t => t.ReceiverElapsed.TotalMilliseconds).Order().ToArray();
    var erasures = positive.SelectMany(t => t.Channels).Sum(c => c.Measurement?.Before?.InconclusiveBits ?? 0);
    double median = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2;
    Console.WriteLine($"{(int)window} ms · n={positive.Length} · sinc A/B {totals.SyncedA}/{totals.SyncedB} · " +
        $"inconclusos observados {erasures} · válidos A/B {totals.ValidA}/{totals.ValidB} · " +
        $"BER pre {totals.Before.Errors}/{totals.Before.Compared} · cobertura {totals.Before.Compared}/{totals.Before.ExpectedAll} · " +
        $"BER post {after.Errors}/{after.Compared} · cobertura post {after.Compared}/{after.ExpectedAll} · " +
        $"mediana {median:F1} ms · p90 {times[(int)Math.Ceiling(times.Length * .9) - 1]:F1} ms · " +
        $"{trials.Count - positive.Length} controles sin falsas cabeceras ni CRC.");
}

AcousticSimulationRequest Request(string scenario, FdmAmplitudeProfile profile, int seed, bool hamming = false) =>
    new(scenario, ExperimentMode.Fdm, "Hola", "Mundo", hamming, hamming, profile, presets[scenario], seed)
    { AdvancedFdm = true, DetectionMode = DetectionMode.AdaptiveFull };

AcousticSimulationRequest Control(string label, AcousticChannelConfiguration channel) =>
    Request("Canal ideal", original, 1447) with { Scenario = label, Channel = channel, NoTransmissionSeconds = 8 };

static string Join(IEnumerable<string> values) => string.Join("/", values);
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
