#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Globalization;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var presets = AcousticScenarioPresets.All.ToDictionary(p => p.Name, p => p.Channel);
var original = FdmAmplitudeProfile.Original;
var balanced = FdmAmplitudeProfile.ReinforcedBalanced;
var boosted = FdmAmplitudeProfile.Boosted;
const int developmentSeed = 1447;
var trials = new List<AcousticSimulationTrial>();
var groups = new List<AcousticSimulationGroup>();
AcousticSimulationRun? first = null;

// Calentar ambas rutas antes de registrar tiempos.
AcousticSimulationExperiment.RunSeries(Request("Canal ideal", original), 1, AcousticSweep.None, compareFdmCriteria: true);
Console.WriteLine("Escenario | perfil | semillas | H | sinc.A/B | válidos.A/B | ambos/alguno | BER pre | cobertura alineada/global | sin BER | inconclusos | BER post | cobertura post alineada/global | sin BER post | ajustes | error máx (ms)");
foreach (var (scenario, profile) in new[] {
    ("Canal ideal", original), ("Ruido intenso", balanced), ("Murmullo sintético", boosted),
    ("Atenuación importante", original), ("Atenuación importante", balanced), ("Atenuación importante", boosted),
    ("Interferencia sobre portadora", original), ("Interferencia sobre portadora", boosted),
    ("Reverberación", original), ("Aula simulada", boosted)
})
    Run(Request(scenario, profile), 3);
Run(Request("Ruido intenso", original, hamming: true), 3);
Run(Request("Canal ideal", balanced) with { Scenario = "Desplazamiento 73 ms",
    Channel = presets["Canal ideal"] with { OffsetMs = 73, TrailingMs = 120 } }, 3);

var none = presets["Canal ideal"];
var fixedWhite = new AcousticChannelConfiguration { NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms,
    FixedNoiseRms = .05 };
var fixedMurmur = fixedWhite with { NoiseKind = AcousticNoiseKind.Murmur };
AcousticTone[] isolated = [new(1200, .15, 0, 0, 4800), new(3700, .15, 30, 150, 4000)];
foreach (var (name, channel) in new (string, AcousticChannelConfiguration)[] {
    ("Control silencio", none), ("Control blanco", fixedWhite), ("Control murmullo", fixedMurmur),
    ("Control tonos", none with { Tones = isolated }),
    ("Control combinado", fixedMurmur with { Tones = isolated, Impulses = new(8, .4, 35, AcousticImpulsePlacement.Random) })
})
    Run(new(name, ExperimentMode.Fdm, "", "", false, false, original, channel, developmentSeed) { NoTransmissionSeconds = 4.8 }, 3);

// Reservadas en la Etapa 2. Los parámetros del ranking se fijan antes de evaluarlas.
foreach (var profile in new[] { original, boosted })
{
    Run(Request("Aula simulada", profile) with { Scenario = "Aula simulada · reservadas", Seed = 3821 }, 3);
    Run(Request("Reverberación", profile) with { Scenario = "Reverberación + tono 1870 Hz · reservadas", Seed = 6203,
        Channel = presets["Reverberación"] with { Tones = [new(1870, .035, 30, 200, 3200)] } }, 3);
}

if (args.Length > 0)
    AcousticSimulationExport.SaveCsv(args[0], new(trials.AsReadOnly(), groups.AsReadOnly(), first!));

Console.WriteLine($"Pares: {trials.Count / 2} · configuraciones: {groups.Count / 2}.");
foreach (bool soft in new[] { false, true })
{
    var members = trials.Where(t => t.Request.SoftFdm == soft).ToArray();
    var timings = members.Select(t => t.ReceiverElapsed.TotalMilliseconds).Order().ToArray();
    var controls = members.Where(t => t.Request.NoTransmissionSeconds.HasValue).ToArray();
    var errors = members.SelectMany(t => t.Channels).Count(c => c.Valid && c.MatchesReference != true);
    Console.WriteLine($"Criterio {(soft ? "blando" : "referencia")}: receptor mediana={timings[timings.Length / 2]:0.00} ms, " +
        $"p90={timings[(int)Math.Ceiling(.9 * timings.Length) - 1]:0.00} ms, memoria media={members.Average(t => t.ReceiverAllocatedBytes):0} B, " +
        $"mensajes validados falsos={errors}. Controles: {controls.Sum(t => t.HeaderSearch!.EvaluatedPositions)} posiciones, " +
        $"{controls.Sum(t => t.ExactMarkerPositions)} con marcador, {controls.Sum(t => t.AcceptedPositions)} aceptadas.");
}

AcousticSimulationRequest Request(string scenario, FdmAmplitudeProfile profile, bool hamming = false) =>
    new(scenario, ExperimentMode.Fdm, "Hola", "Mundo", hamming, hamming, profile, presets[scenario], developmentSeed);

void Run(AcousticSimulationRequest request, int repetitions)
{
    var series = AcousticSimulationExperiment.RunSeries(request, repetitions, AcousticSweep.None, compareFdmCriteria: true);
    first ??= series.First;
    int configuration = groups.Count / 2 + 1;
    for (int i = 0; i < repetitions; i++)
    {
        var reference = series.Trials[i];
        var soft = series.Trials[i + repetitions];
        Require(reference.Request.Seed == soft.Request.Seed && ReferenceEquals(reference.Channel, soft.Channel) &&
            reference.HeaderSearch == soft.HeaderSearch && reference.Ambiguous == soft.Ambiguous, "La comparación debe conservar muestras y aceptación");
        foreach (var (a, b) in reference.Channels.Zip(soft.Channels))
        {
            Require(a.Reception.HeaderValid == b.Reception.HeaderValid && a.PreambleErasures == b.PreambleErasures &&
                (!a.Reception.HeaderValid || a.Header?.Bits == b.Header?.Bits), "El ranking no altera la cabecera aceptada");
        }
    }
    for (int mode = 0; mode < 2; mode++)
    {
        var members = series.Trials.Skip(mode * repetitions).Take(repetitions).ToArray();
        var summary = series.Groups[mode];
        trials.AddRange(members.Select((t, i) => t with { Id = $"ET3-{configuration:00}-{i + 1:00}-{(mode == 0 ? "REF" : "BLANDO")}" }));
        groups.Add(summary);
        int inconclusive = members.SelectMany(t => t.Channels).Sum(c => c.Measurement?.Before?.InconclusiveBits ?? 0);
        int shifted = members.Count(t => t.Ranking is { } r && r.ReferenceStartSample != r.SelectedStartSample);
        var before = summary.Before;
        var after = summary.After;
        var errorsMs = members.Where(t => t.Ranking is not null)
            .Select(t => 1000d * Math.Abs(t.Ranking!.SelectedStartSample - t.Channel.ReferenceStartSample) / t.SampleRate).ToArray();
        Console.WriteLine($"{summary.Label} | {request.Profile} | {request.Seed}–{request.Seed + repetitions - 1} | {(request.Hamming ? "sí" : "no")} | " +
            $"{summary.SyncedA}/{summary.SyncedB} | {summary.ValidA}/{summary.ValidB} | {summary.BothValid}/{summary.AnyValid} | " +
            $"{before.Errors}/{before.Compared} | {before.Compared}/{before.Expected}/{before.ExpectedAll} | {before.MissingBer} | " +
            $"{inconclusive} | {after.Errors}/{after.Compared} | {after.Compared}/{after.Expected}/{after.ExpectedAll} | {after.MissingBer} | {shifted} | " +
            $"{(errorsMs.Length > 0 ? errorsMs.Max().ToString("0.###") : "—")}");
    }
    if (request.Scenario is "Atenuación importante" && request.Profile == original)
        ExamineAtenuation(series.First.Trial);
    if (request.Scenario.Contains("Aula") || request.Scenario.Contains("Reverberación"))
        ExamineHeader(series.First);
    if (request.Scenario == "Reverberación" && request.Profile == original)
        ExamineAcquisition(series.First);
}

static void ExamineAtenuation(AcousticSimulationTrial trial)
{
    var channel = trial.Channels[0];
    var measure = channel.Measurement!;
    Require(channel.StartSeconds == .039 && channel.Reception.CrcValid is null &&
        measure.Before is { ComparedBits: 71, IncorrectBits: 0, InconclusiveBits: 1 }, "Reproducir BASE-07-01");
    var symbol = channel.Reception.Block!.Symbols.Single(s => s.Detection.Bit is null);
    var d = symbol.Detection;
    int expected = measure.TransmittedReferenceBits[symbol.Index] - '0';
    Console.WriteLine($"BASE-07-01 · A · índice {symbol.Index}, ventana [{symbol.AnalysisStartSample}, " +
        $"{symbol.AnalysisStartSample + symbol.AnalysisSampleCount}) · E0={d.Energy0:G8}, E1={d.Energy1:G8}, " +
        $"contraste={d.Evidence.Contrast:0.0000}, razón={d.Evidence.Dominance:0.000}, candidato={d.Evidence.CandidateBit}, " +
        $"recibido=?, energía={d.Evidence.EnergyAccepted}, referencia={expected}, soporte={d.Evidence.SupportFor(expected):0.0000} · {d.Reason}");
}

static void ExamineHeader(AcousticSimulationRun run)
{
    var trial = run.Trial;
    var decoder = new FdmSequenceDecoder();
    string preamble = BfskFrameBuilder.Preamble;
    string marker = BfskFrameBuilder.StartMarker;
    int trueStart = trial.Channel.ReferenceStartSample;
    Console.WriteLine($"Diagnóstico posterior {trial.Request.Scenario}, {trial.Request.Profile}, semilla {trial.Request.Seed}, " +
        $"referencia {trueStart * 1000d / trial.SampleRate:0.###} ms · posición autónoma A/B " +
        $"{trial.Channels[0].StartSeconds * 1000:0.###}/{trial.Channels[1].StartSeconds * 1000:0.###} ms.");
    foreach (int deltaMs in new[] { -20, 0, 20 })
    {
        var observed = decoder.DecodeHeaders(run.Degraded, trial.SampleRate, trueStart / (double)trial.SampleRate + deltaMs / 1000d);
        Print("A", observed.ChannelA);
        Print("B", observed.ChannelB);
        void Print(string name, BfskSequenceResult sequence)
        {
            var prefix = sequence.Symbols.Take(preamble.Length).ToArray();
            var evidence = prefix.Select((s, i) => s.Detection.Evidence.SupportFor(preamble[i] - '0')).OfType<double>().ToArray();
            var energy = prefix.Select(s => s.Detection.Evidence.TotalEnergy!.Value).ToArray();
            int wrong = prefix.Count(s => s.Detection.Bit is int bit && bit != preamble[s.Index] - '0');
            int absent = prefix.Count(s => s.Detection.Evidence.EnergyAccepted != true);
            Console.WriteLine($"  {deltaMs:+0;-0;0} ms {name} · {sequence.Bits[..preamble.Length]} | {sequence.Bits[preamble.Length..]} " +
                $"(marcador exacto {sequence.Bits[preamble.Length..] == marker}) · preámbulo ?={prefix.Count(s => s.Detection.Bit is null)}, " +
                $"contrarios={wrong}, sin energía suficiente={absent}, soporte medio={(evidence.Length > 0 ? evidence.Average() : (double?)null):0.000}, " +
                $"E0+E1 mín–máx {energy.Min():G4}–{energy.Max():G4}");
        }
    }
}

static void ExamineAcquisition(AcousticSimulationRun run)
{
    var decoder = new FdmSequenceDecoder();
    string preamble = BfskFrameBuilder.Preamble;
    string marker = BfskFrameBuilder.StartMarker;
    int rate = run.Trial.SampleRate;
    var acceptable = new List<int>();
    for (int ms = 0; ms <= 100; ms++)
    {
        var h = decoder.DecodeHeaders(run.Degraded, rate, ms / 1000d);
        if (Matches(h.ChannelA.Bits) && Matches(h.ChannelB.Bits)) acceptable.Add(ms);
    }
    Console.WriteLine($"Reverberación · barrido diagnóstico posterior 0–100 ms: cabecera A/B aceptable en [{string.Join(", ", acceptable)}] ms.");
    foreach (int ms in acceptable)
    {
        double data = ms / 1000d + FdmBitstreamGenerator.HeaderBits * FdmSequenceDecoder.SymbolDurationSeconds;
        var frames = new FdmTextFrameBuilder().Build("Hola", "Mundo");
        var decoded = decoder.DecodeMessageBlock(run.Degraded, rate, data, frames.ChannelB.EncodedBlockBitCount);
        var codec = new MessageCodec();
        try
        {
            string a = codec.Decode(decoded.ChannelA.Bits[..frames.ChannelA.EncodedBlockBitCount]);
            string b = codec.Decode(decoded.ChannelB.Bits);
            Console.WriteLine($"  Inicio impuesto {ms} ms · CRC válido A/B · «{a}» / «{b}».");
        }
        catch (FormatException e) { Console.WriteLine($"  Inicio impuesto {ms} ms · {e.Message}"); }
    }

    bool Matches(string bits) => bits[preamble.Length..] == marker &&
        bits[..preamble.Length].Count(b => b == '?') <= 2 &&
        bits[..preamble.Length].Zip(preamble).All(pair => pair.First == '?' || pair.First == pair.Second);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
