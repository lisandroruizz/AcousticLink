#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using System.Text;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
const int rate = FdmBitstreamGenerator.SampleRate;
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
const string reverb = "Reverberación", aula = "Aula simulada";
var original = FdmAmplitudeProfile.Original;
var boosted = FdmAmplitudeProfile.Boosted;
var near1870 = presets[reverb] with { Tones = [new(1870, .035, 30, 200, 3200)] };
var near1897 = presets[reverb] with { Tones = [new(1897, .035, 15, 0, 10400)] };
AcousticSimulationRequest[] positive = [
    Request("Canal ideal", original, 1447),
    Request(reverb, original, 1447),
    Request(reverb, original, 6203) with { Scenario = "Reverberación + 1870 Hz", Channel = near1870 },
    Request(reverb, FdmAmplitudeProfile.ReinforcedBalanced, 1447) with { Scenario = "Reverberación + 1897 Hz", Channel = near1897 },
    Request(aula, boosted, 1447, true),
    Request(aula, boosted, 1447),
    Request(aula, original, 3821),
    Request(aula, original, 3821, true),
    // Semillas reservadas antes de ejecutar la comparación.
    Request(reverb, original, 11903),
    Request(reverb, original, 11904) with { Scenario = "Reverberación + 1870 Hz", Channel = near1870 },
    Request(aula, boosted, 11905, true),
    Request(aula, original, 11906, true)
];
AcousticSimulationRequest[] negative = [
    Control("Silencio", new()),
    Control("Murmullo", new() { NoiseKind = AcousticNoiseKind.Murmur,
        NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .05 }),
    Control("Tonos próximos", new() { Tones = [new(1870, .15, 0, 0, 8000), new(1897, .1, 30, 0, 8000)] }),
    Control("Alternancia", new()) with { AlternatingControl = true }
];

var profiles = Enum.GetValues<TransmissionProfile>();
var results = profiles.ToDictionary(p => p, _ => new List<AcousticSimulationTrial>());
foreach (var profile in profiles)
    _ = AcousticSimulationExperiment.Run(positive[0] with { TransmissionProfile = profile });
Console.WriteLine("Escenario | amplitud | semilla | Hamming | perfil | sincronía A/B | inconclusos A/B | CRC A/B | BER | cobertura | emisión s | útiles recibidos bit/s | receptor ms");
int trialIndex = 0;
foreach (var request in positive.Concat(negative))
{
    var paired = FixEnvironmentalRms(request);
    AcousticSimulationRun? first = null;
    foreach (var profile in profiles.Skip(trialIndex % profiles.Length).Concat(profiles.Take(trialIndex % profiles.Length)))
    {
        var run = AcousticSimulationExperiment.Run(paired with { TransmissionProfile = profile });
        var trial = run.Trial;
        first ??= run;
        var calibration = trial.Calibration!;
        Require(calibration.Profile.Timing.Profile == profile &&
            calibration.NoiseSeed == first.Trial.Calibration!.NoiseSeed &&
            calibration.ToneSeed == first.Trial.Calibration.ToneSeed &&
            calibration.EnvironmentalNoiseRms == first.Trial.Calibration.EnvironmentalNoiseRms &&
            Math.Abs(trial.Channel.NoiseRms - first.Trial.Channel.NoiseRms) < 1e-7 &&
            trial.Channel.ReferenceStartSample == first.Trial.Channel.ReferenceStartSample,
            "La comparación requiere ambiente, calibración e inicio de emisión comparables.");
        Require(trial.Channels.All(c => !c.Valid || c.MatchesReference == true), "CRC con texto inesperado.");
        if (request.NoTransmissionSeconds.HasValue)
            Require(trial.HeaderSearch!.AcceptedChannelHeaders == 0 && trial.Channels.All(c => !c.Valid),
                "Falsa cabecera en " + request.Scenario);
        else
            Require(trial.Channels.All(c => !c.Valid || c.Measurement?.Before?.ObservedBits == c.Reception.Block?.Bits),
                "La métrica debe conservar las decisiones originales de recepción.");
        results[profile].Add(trial);
        var before = AcousticSimulationGroup.From(request.Scenario, request, [trial]).Before;
        string Join(Func<AcousticReception, string> label) => string.Join("/", trial.Channels.Select(label));
        string rateText = request.NoTransmissionSeconds.HasValue ? "—" :
            (ReceivedBits(trial) / trial.Channel.OriginalSeconds).ToString("F2");
        Console.WriteLine($"{request.Scenario} | {request.Profile} | {request.Seed} | {request.Hamming} | {profile} | " +
            $"{Join(c => c.Reception.HeaderValid ? "sí" : "no")} | " +
            $"{Join(c => c.Measurement?.Before?.InconclusiveBits.ToString() ?? "—")} | " +
            $"{Join(c => c.Reception.CrcValid?.ToString() ?? "—")} | {before.Errors}/{before.Compared} | " +
            $"{before.Compared}/{before.ExpectedAll} | {trial.Channel.OriginalSeconds:F2} | {rateText} | {trial.ReceiverElapsed.TotalMilliseconds:F1}");
    }
    trialIndex++;
}

foreach (var (profile, trials) in results)
{
    var accepted = trials.Where(t => t.Request.NoTransmissionSeconds is null).ToArray();
    var group = AcousticSimulationGroup.From("Total", positive[0], accepted);
    var protectedTrials = accepted.Where(t => t.Request.Hamming).ToArray();
    var after = AcousticSimulationGroup.From("Protegidas", protectedTrials[0].Request, protectedTrials).After;
    var holdout = AcousticSimulationGroup.From("Semillas reservadas", positive[0], accepted.Where(t => t.Request.Seed >= 11903).ToArray());
    double duration = accepted.Sum(t => t.Channel.OriginalSeconds);
    var times = accepted.Select(t => t.ReceiverElapsed.TotalMilliseconds).Order().ToArray();
    double median = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2;
    var inconclusive = accepted.SelectMany(t => t.Channels).Sum(c => c.Measurement?.Before?.InconclusiveBits ?? 0);
    Console.WriteLine($"{profile} · sinc A/B {group.SyncedA}/{group.SyncedB} · CRC A/B {group.ValidA}/{group.ValidB} · " +
        $"inconclusos {inconclusive} · BER {group.Before.Errors}/{group.Before.Compared} · cobertura {group.Before.Compared}/{group.Before.ExpectedAll} · " +
        $"BER post {after.Errors}/{after.Compared} · cobertura post {after.Compared}/{after.ExpectedAll} · " +
        $"emisión {duration:F1} s · útiles recibidos {accepted.Sum(ReceivedBits) / duration:F2} bit/s · mediana {median:F1} ms · " +
        $"reservadas CRC A/B {holdout.ValidA}/{holdout.ValidB} · {negative.Length} controles sin falsas cabeceras ni CRC.");
}

AcousticSimulationRequest Request(string label, FdmAmplitudeProfile amplitude, int seed, bool hamming = false) =>
    new(label, ExperimentMode.Fdm, "Hola", "Mundo", hamming, hamming, amplitude, presets[label], seed)
    { AdvancedFdm = true, DetectionMode = DetectionMode.AdaptiveFull };

AcousticSimulationRequest Control(string label, AcousticChannelConfiguration channel) =>
    Request("Canal ideal", original, 1447) with { Scenario = label, Channel = channel, NoTransmissionSeconds = 8 };

static AcousticSimulationRequest FixEnvironmentalRms(AcousticSimulationRequest request)
{
    var channel = request.Channel;
    if (channel.NoiseKind == AcousticNoiseKind.None || channel.NoiseLevel == AcousticNoiseLevel.FixedRms)
        return request;
    var clean = new FdmBitstreamGenerator().GenerateTextFrames(request.MessageA, request.MessageB, request.Hamming, request.Profile);
    var propagated = new AcousticChannelSimulator().Apply(clean, rate, channel with { NoiseKind = AcousticNoiseKind.None }, request.Seed);
    double rms = Math.Sqrt(propagated.Metrics.SignalPower * Math.Pow(10, -channel.TargetSnrDb / 10));
    return request with { Channel = channel with { NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = rms } };
}

static int ReceivedBits(AcousticSimulationTrial trial) =>
    trial.Channels.Where(c => c.Valid).Sum(c => Encoding.UTF8.GetByteCount(c.Reception.Text!) * 8);

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
