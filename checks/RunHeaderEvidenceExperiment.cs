#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using System.Text;
using AcousticLink.App.Experiments;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
AcousticSimulationRequest[] cases = [
    new("Reverberación + 1897 Hz continuo", ExperimentMode.Fdm, "Hola", "Mundo", false, false,
        FdmAmplitudeProfile.ReinforcedBalanced,
        presets["Reverberación"] with { Tones = [new(1897, .035, 15, 0, 30000)] }, 1447),
    new("Aula Potenciado", ExperimentMode.Fdm, "Hola", "Mundo", false, false,
        FdmAmplitudeProfile.Boosted, presets["Aula simulada"], 1447),
    new("Aula Original", ExperimentMode.Fdm, "Hola", "Mundo", false, false,
        FdmAmplitudeProfile.Original, presets["Aula simulada"], 3821)
];

foreach (var scenario in cases)
{
    AcousticSimulationTrial? paired = null;
    foreach (var profile in Enum.GetValues<TransmissionProfile>())
    {
        var run = AcousticSimulationExperiment.Run(scenario with
        {
            AdvancedFdm = true, DetectionMode = DetectionMode.AdaptiveFull, TransmissionProfile = profile
        });
        var trial = run.Trial;
        var calibration = trial.Calibration!;
        if (paired is not null && (Math.Abs(paired.Channel.NoiseRms - trial.Channel.NoiseRms) > 1e-7 ||
            paired.Channel.ReferenceStartSample != trial.Channel.ReferenceStartSample ||
            paired.Calibration!.NoiseSeed != calibration.NoiseSeed || paired.Calibration.ToneSeed != calibration.ToneSeed))
            throw new InvalidOperationException("Las realizaciones no son comparables.");
        paired = trial;
        foreach (var tone in scenario.Channel.Tones)
        {
            double start = trial.Channel.ReferenceStartSample * 1000d / trial.SampleRate;
            if (tone.StartMs > start || tone.StartMs + tone.DurationMs < start + trial.Channel.OriginalSeconds * 1000)
                throw new InvalidOperationException("La interferencia debe cubrir la emisión completa.");
        }

        var acquisition = trial.HeaderSearch!.Acquisition!;
        var counters = AcousticSimulationGroup.From(scenario.Scenario, scenario, [trial]).Before;
        Console.WriteLine($"{scenario.Scenario} | {profile} | emisión {trial.Channel.OriginalSeconds:F2} s | " +
            $"ruido RMS {trial.Channel.NoiseRms:G5} | regiones {acquisition.RefinedRegions} | " +
            $"BER {counters.Errors}/{counters.Compared} | cobertura {counters.Compared}/{counters.ExpectedAll} | " +
            $"{trial.DetectionStatus}");

        // Esta lectura posterior conoce el inicio digital. El receptor autónomo no lo recibe.
        var detector = new FdmToneDetector(settings: new(DetectionMode.AdaptiveFull, calibration.Profile,
            CalibrationOrigin.Simulation, transmissionProfile: profile));
        var atOrigin = new FdmSequenceDecoder(detector).DecodeHeaders(run.Degraded, trial.SampleRate,
            trial.Channel.ReferenceStartSample / (double)trial.SampleRate);
        Print(trial.Channels[0], acquisition.PeakA, atOrigin.ChannelA);
        Print(trial.Channels[1], acquisition.PeakB, atOrigin.ChannelB);
    }
}

static void Print(AcousticReception channel, FdmCorrelationPosition? peak, BfskSequenceResult known)
{
    var preamble = BfskFrameBuilder.Preamble;
    var observed = known.Symbols.Take(preamble.Length).ToArray();
    int absent = observed.Count(s => s.Detection.Evidence.EnergyAccepted != true);
    int ambiguous = observed.Count(s => s.Detection.Evidence.EnergyAccepted == true && s.Detection.Bit is null);
    int contrary = observed.Count(s => s.Detection.Bit is int bit && bit != preamble[s.Index] - '0');
    string crc = channel.Reception.CrcValid?.ToString() ?? "—";
    string start = channel.StartSeconds is double at ? $"{at * 1000:F1} ms" : "—";
    string best = peak is null ? "sin sondeo con presencia" :
        $"{peak.StartSample / 48d:F1} ms · correlación {peak.Preamble.Score:F3} · presencia {peak.Preamble.ValidCount}/16 · " +
        $"borrados/contrarios {peak.PreambleErasures}/{peak.ContraryPreambleBits} · marcador {peak.MarkerBits}";
    Console.WriteLine($"  {channel.Name} | {channel.Reception.State} | inicio {start} | CRC {crc} | " +
        $"inconclusos en datos {channel.Measurement?.Before?.InconclusiveBits.ToString() ?? "—"} | pico: {best}");
    Console.WriteLine($"    origen conocido: sin presencia {absent}/16 · sin predominancia {ambiguous}/16 · " +
        $"contrarios {contrary}/16 · marcador {known.Bits[preamble.Length..]}");
    if (channel.Valid && channel.MatchesReference != true)
        throw new InvalidOperationException("El mensaje validado no coincide con la referencia experimental.");
}
