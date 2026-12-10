#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using Microsoft.VisualBasic.FileIO;
using NAudio.Wave;

const int seed = 182;
var ideal = AcousticScenarioPresets.All[0];
var request = new AcousticSimulationRequest(ideal.Name, ExperimentMode.Fdm, "Hola", "Mundo", false, false,
    FdmAmplitudeProfile.Original, ideal.Channel, seed);

foreach (var profile in FdmAmplitudeProfiles.All)
{
    var run = AcousticSimulationExperiment.Run(request with { Profile = profile.Profile });
    Require(run.Original.SequenceEqual(run.Degraded), "Canal ideal conserva el envío.");
    ValidateReception(run, 2, false);
    Require(run.Original.SequenceEqual(new FdmBitstreamGenerator().GenerateTextFrames("Hola", "Mundo", false, profile.Profile)),
        "La simulación no normaliza ningún perfil.");
}
foreach (var mode in Enum.GetValues<ExperimentMode>())
{
    foreach (bool hamming in new[] { false, true })
    {
        var run = AcousticSimulationExperiment.Run(request with { Mode = mode, Hamming = hamming, RecoverErasures = hamming });
        ValidateReception(run, mode == ExperimentMode.Fdm ? 2 : 1, hamming);
    }
}

var padded = request with { Channel = new() { NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms,
    FixedNoiseRms = 0.025, LeadingMs = 100, OffsetMs = 37, TrailingMs = 200 } };
var low = AcousticSimulationExperiment.Run(padded);
var high = AcousticSimulationExperiment.Run(padded with { Profile = FdmAmplitudeProfile.Boosted });
var repeat = AcousticSimulationExperiment.Run(padded);
Require(low.Degraded.SequenceEqual(repeat.Degraded) && low.Trial.Channel.ActualSnrDb == repeat.Trial.Channel.ActualSnrDb,
    "Señales y resultados reproducibles.");
Require(low.Trial.Channels.Select(c => c.Reception.State).SequenceEqual(repeat.Trial.Channels.Select(c => c.Reception.State)),
    "Estados reproducibles.");
Require(low.Trial.Channel.NoisePower == high.Trial.Channel.NoisePower && high.Trial.Channel.ActualSnrDb > low.Trial.Channel.ActualSnrDb,
    "Comparación de perfiles comparte ruido absoluto; perfil potenciado conserva efecto.");
int origin = low.Trial.Channel.ReferenceStartSample;
for (int i = 0; i < low.Degraded.Length; i += 331)
{
    int sourceIndex = i - origin;
    float a = (uint)sourceIndex < low.Original.Length ? low.Original[sourceIndex] : 0;
    float b = (uint)sourceIndex < high.Original.Length ? high.Original[sourceIndex] : 0;
    Require(Math.Abs((low.Degraded[i] - a) - (high.Degraded[i] - b)) < 4e-8, "Misma realización de ruido en ambos perfiles.");
}
var strict = AcousticSimulationExperiment.Run(padded with { StrictFdm = true });
Require(strict.Degraded.SequenceEqual(low.Degraded), "Comparación estricta/tolerante usa muestras idénticas.");

var marginal = request with { Hamming = true, RecoverErasures = true, Seed = 9, Channel = new()
{
    AttenuationDb = 6, NoiseKind = AcousticNoiseKind.White, NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = .12,
    Tones = [new(1200, .05, 0, 0, 4300)]
} };
var completed = new List<(int Completed, int Total)>();
var series = AcousticSimulationExperiment.RunSeries(marginal, 2, AcousticSweep.None,
    new DirectProgress<(int Completed, int Total)>(completed.Add));
Require(completed.SequenceEqual(new[] { (0, 2), (1, 2), (2, 2) }), "Progreso completo y monotónico.");
Require(series.Trials.Select(t => t.Request.Seed).SequenceEqual(new[] { 9, 10 }), "Semillas explícitas derivadas.");
var group = series.Groups.Single();
var all = series.Trials.SelectMany(t => t.Channels).ToArray();
var aligned = all.Select(c => c.Measurement!.Before).OfType<BitComparison>().ToArray();
Require(group.Count == 2 && group.ValidA == series.Trials.Count(t => t.Channels[0].Valid)
    && group.AnyValid == series.Trials.Count(t => t.Channels.Any(c => c.Valid))
    && group.Before.Compared == aligned.Sum(v => v.ComparedBits) && group.Before.Errors == aligned.Sum(v => v.IncorrectBits)
    && group.Before.ExpectedAll == all.Sum(c => c.Measurement!.TransmittedReferenceBits.Length)
    && group.Before.MissingBer == all.Count(c => c.Measurement!.Before?.Ber is null),
    "Agregados suman denominadores y distinguen pérdidas.");

var impossible = AcousticSimulationExperiment.RunSeries(request with { Channel = new() { AttenuationDb = 40 } }, 1, AcousticSweep.None);
var loss = impossible.Groups.Single();
Require(loss.SyncedA + loss.SyncedB == 0 && loss.Before.Ber is null && loss.Before.Coverage is null &&
    loss.Before.GlobalCoverage == 0 && loss.Before.MissingBer == 2, "Pérdida total sin BER y sin cobertura alineada.");
Reject<ArgumentOutOfRangeException>(() => AcousticSimulationExperiment.RunSeries(request, 0, AcousticSweep.None));
Reject<ArgumentOutOfRangeException>(() => AcousticSimulationExperiment.RunSeries(request, 21, AcousticSweep.None));
Reject<ArgumentException>(() => AcousticSimulationExperiment.RunSeries(request with { Mode = ExperimentMode.Bfsk }, 1, AcousticSweep.Profile));
Reject<ArgumentException>(() => AcousticSimulationExperiment.RunSeries(request with { Channel = new() { NoiseKind = AcousticNoiseKind.White } }, 1, AcousticSweep.Attenuation));
using (var stop = new CancellationTokenSource())
{
    Reject<OperationCanceledException>(() => AcousticSimulationExperiment.RunSeries(request, 3, AcousticSweep.None,
        new DirectProgress<(int Completed, int Total)>(p => { if (p.Completed == 1) stop.Cancel(); }), stop.Token));
}

var singleBfsk = request with { Mode = ExperimentMode.Bfsk, MessageA = "A", Seed = int.MaxValue };
var snrSweep = AcousticSimulationExperiment.RunSeries(singleBfsk, 1, AcousticSweep.Snr);
Require(snrSweep.Groups.Select(g => g.Request.Channel.TargetSnrDb).SequenceEqual(new double[] { 30, 20, 15, 10, 5, 0, -5, -10 })
    && snrSweep.Trials.All(t => Math.Abs(t.Channel.ActualSnrDb!.Value - t.Request.Channel.TargetSnrDb) < 1e-6),
    "Barrido SNR activa blanco y cumple todos sus objetivos.");
var attenuationSweep = AcousticSimulationExperiment.RunSeries(singleBfsk, 1, AcousticSweep.Attenuation);
Require(attenuationSweep.Groups.Select(g => g.Request.Channel.AttenuationDb).SequenceEqual(new double[] { 0, 6, 12, 20, 30, 40 })
    && attenuationSweep.Groups.All(g => g.SyncedB is null && g.BothValid is null), "Barrido de atenuación y denominadores BFSK.");
var profileSweep = AcousticSimulationExperiment.RunSeries(padded with { Seed = -1 }, 1, AcousticSweep.Profile);
Require(profileSweep.Groups.Select(g => g.Request.Profile).SequenceEqual(FdmAmplitudeProfiles.All.Select(p => p.Profile))
    && profileSweep.Trials.All(t => t.Channel.NoisePower == profileSweep.First.Trial.Channel.NoisePower),
    "Barrido de perfiles usa las seis opciones sobre el mismo ruido.");

var adaptiveRequest = padded with { Channel = padded.Channel with { NoiseLevel = AcousticNoiseLevel.TargetSnr } };
completed.Clear();
var adaptive = AcousticSimulationExperiment.RunSeries(adaptiveRequest, 1, AcousticSweep.None,
    new DirectProgress<(int Completed, int Total)>(completed.Add), compareDetectionModes: true);
Require(completed.SequenceEqual(new[] { (0, 3), (1, 3), (2, 3), (3, 3) }), "Progreso de la comparación de detectores.");
Require(adaptive.Trials.Select(t => t.Request.DetectionMode).SequenceEqual(Enum.GetValues<DetectionMode>()) &&
    adaptive.Trials.All(trial => ReferenceEquals(trial.Channel, adaptive.First.Trial.Channel) &&
        ReferenceEquals(trial.Calibration, adaptive.First.Trial.Calibration)), "Los tres detectores comparten canal observado y calibración.");
var profileEstimate = adaptive.First.Trial.Calibration!;
Require(profileEstimate.Profile.Origin == CalibrationOrigin.Simulation &&
    profileEstimate.NoiseSeed != profileEstimate.ToneSeed &&
    profileEstimate.NoiseSeed != adaptiveRequest.Seed && profileEstimate.ToneSeed != adaptiveRequest.Seed &&
    Math.Abs(adaptive.First.Trial.Channel.NoiseRms - profileEstimate.EnvironmentalNoiseRms) < 1e-8,
    "El RMS de generación se conserva mediante realizaciones independientes.");
var adaptiveSingle = AcousticSimulationExperiment.Run(adaptiveRequest with { DetectionMode = DetectionMode.AdaptiveFull });
Require(adaptive.First.Degraded.SequenceEqual(adaptiveSingle.Degraded) &&
    adaptiveSingle.Trial.Calibration!.Profile.Carriers.SequenceEqual(profileEstimate.Profile.Carriers),
    "Semilla y entorno reproducen observaciones, medidas y calibración.");
ValidateReception(adaptiveSingle, 2, false);
Require(adaptiveSingle.Trial.Channels.All(c => c.Reception.Block!.Symbols.All(
    symbol => symbol.Detection.Adaptive?.AppliedMode == DetectionMode.AdaptiveFull)),
    "La recepción simulada usa la calibración completa de ambas bandas.");
Reject<ArgumentException>(() => AcousticSimulationExperiment.RunSeries(adaptiveRequest, 1, AcousticSweep.None,
    compareFdmCriteria: true, compareDetectionModes: true));

var directory = Directory.CreateTempSubdirectory("sim-check-");
try
{
    string wav = Path.Combine(directory.FullName, "compatible.wav");
    float[] export = [0.5f, -1.75f, 1.5f, .03f];
    AcousticSimulationExport.SaveWav(wav, export, low.Trial.SampleRate);
    var reader = new AudioRecordingSelection();
    reader.ImportWav(wav);
    Require(reader.Current!.Audio.SampleRate == low.Trial.SampleRate && reader.Current.Audio.GetSamples().SequenceEqual(export),
        "Importación WAV de la app conserva float32 y amplitudes >1.");

    string stereo = Path.Combine(directory.FullName, "sintetico.wav");
    {
        using var writer = new WaveFileWriter(stereo, new WaveFormat(24000, 16, 2));
        var interleaved = new short[4800];
        for (int i = 0; i < interleaved.Length; i += 2)
        {
            short v = (short)(10000 * Math.Sin(2 * Math.PI * 500 * i / 48000));
            interleaved[i] = v;
            interleaved[i + 1] = (short)(v / 2);
        }
        byte[] pcm = new byte[interleaved.Length * 2];
        Buffer.BlockCopy(interleaved, 0, pcm, 0, pcm.Length);
        writer.Write(pcm, 0, pcm.Length);
    }
    var background = AcousticNoiseRecording.LoadWav(stereo);
    Require(background.SampleRate == 24000 && background.InputChannels == 2 && background.SampleCount == 2400,
        "Ruido WAV PCM estéreo se convierte a mono local.");
    var fromWav = padded with { Channel = padded.Channel with { NoiseKind = AcousticNoiseKind.Wav }, Background = background };
    var looped = AcousticSimulationExperiment.Run(fromWav);
    Require(looped.Trial.Channel.BackgroundStartSample is >= 0 and < 2400 &&
        Math.Abs(looped.Trial.Channel.NoiseRms - .025) < 1e-8 && looped.Degraded.SequenceEqual(AcousticSimulationExperiment.Run(fromWav).Degraded),
        "Remuestreo, repetición y offset WAV reproducibles.");
    Reject<ArgumentException>(() => AcousticSimulationExperiment.Run(fromWav with { DetectionMode = DetectionMode.AdaptiveNoise }));
    Reject<ArgumentException>(() => AcousticSimulationExperiment.RunSeries(fromWav, 1, AcousticSweep.None, compareDetectionModes: true));
    string invalid = Path.Combine(directory.FullName, "invalido.wav");
    File.WriteAllText(invalid, "no es WAV");
    Reject<InvalidDataException>(() => AcousticNoiseRecording.LoadWav(invalid));

    string json = Path.Combine(directory.FullName, "configuracion.json");
    AcousticSimulationExport.SaveConfiguration(json, fromWav);
    Require(!File.ReadAllText(json).Contains(directory.FullName) && !File.ReadAllText(json).Contains("sintetico.wav"),
        "Configuración registra huella sin rutas ni nombres privados.");
    Reject<InvalidDataException>(() => AcousticSimulationExport.LoadConfiguration(json));
    var restored = AcousticSimulationExport.LoadConfiguration(json, background);
    Require(AcousticSimulationExperiment.Run(restored).Degraded.SequenceEqual(looped.Degraded), "JSON restaura todos los parámetros efectivos.");
    Require(!restored.SoftFdm && !File.ReadAllText(json).Contains("SoftFdm"), "JSON anterior conserva el criterio de referencia.");
    AcousticSimulationExport.SaveConfiguration(json, fromWav with { SoftFdm = true });
    Require(AcousticSimulationExport.LoadConfiguration(json, background).SoftFdm &&
        AcousticSimulationExperiment.Run(restored with { SoftFdm = true }).Degraded.SequenceEqual(looped.Degraded),
        "El criterio blando viaja en JSON sin alterar muestras.");
    File.WriteAllText(json, File.ReadAllText(json).Replace("\"Schema\":1", "\"Schema\":300"));
    Reject<InvalidDataException>(() => AcousticSimulationExport.LoadConfiguration(json, background));
    var priorEnvironment = adaptiveRequest with { DetectionMode = DetectionMode.AdaptiveFull,
        CalibrationChannel = padded.Channel with { CarrierAttenuation = new(3000, 15) } };
    AcousticSimulationExport.SaveConfiguration(json, priorEnvironment);
    var restoredAdaptive = AcousticSimulationExport.LoadConfiguration(json);
    Require(restoredAdaptive.DetectionMode == DetectionMode.AdaptiveFull &&
        restoredAdaptive.CalibrationChannel?.CarrierAttenuation == new AcousticCarrierAttenuation(3000, 15),
        "JSON restaura el modo y el entorno previo para experimentos con cambios posteriores.");

    string csv = Path.Combine(directory.FullName, "datos.csv");
    AcousticSimulationExport.SaveCsv(csv, impossible);
    using var parser = new TextFieldParser(csv);
    parser.SetDelimiters(",");
    var header = parser.ReadFields()!;
    int Col(string key) => Array.IndexOf(header, key);
    var records = new List<string[]>();
    while (!parser.EndOfData) records.Add(parser.ReadFields()!);
    Require(records.Count == 3 && records.All(row => row.Length == header.Length), "CSV separa dos canales y agregado.");
    Require(records.All(row => row[Col("fuente")] == AcousticSimulationExperiment.Source && row[Col("pre_ber")] == ""),
        "Origen digital y BER ausente explícitos.");
    Require(records[2][Col("tipo_fila")] == "agregado" && records[2][Col("pre_sin_ber")] == "2" &&
        records[2][Col("pre_cobertura_global")] == "0", "CSV registra denominadores agregados.");
    Require(records[0][Col("origen_grabacion")] == "Simulation" && records[0][Col("ventana_central_pct")] == "60" &&
        records[0][Col("central_detector_efectivo")] == "Fixed" && records[0][Col("detector_observado")] == "" &&
        records[2][Col("central_detector_efectivo")] == "", "CSV distingue la configuración de la evidencia por canal y del agregado.");
    string adaptiveCsv = Path.Combine(directory.FullName, "calibracion.csv");
    AcousticSimulationExport.SaveCsv(adaptiveCsv, adaptive);
    var adaptiveText = File.ReadAllText(adaptiveCsv);
    Require(adaptiveText.Contains("calibracion_portadoras_json") && adaptiveText.Contains("AdaptiveFull") &&
        adaptiveText.Contains("MedianAbsoluteDeviation") && adaptiveText.Contains("calibracion_aplicada_id") &&
        !File.ReadAllText(csv).Contains("calibracion_portadoras_json"),
        "CSV incluye la calibración solo para experimentos adaptativos.");
}
finally
{
    directory.Delete(true);
}

Console.WriteLine("BFSK/FDM, Hamming y seis perfiles, muestras pareadas, pérdidas sin BER, agregación, progreso, cancelación, WAV/CSV/JSON y calibración reproducible: OK");

static void ValidateReception(AcousticSimulationRun run, int channels, bool hamming)
{
    Require(run.Trial.Channels.Count == channels, "Cantidad de canales.");
    foreach (var c in run.Trial.Channels)
    {
        Require(c.Valid && c.MatchesReference == true && c.Reception.CrcValid == true, "Recepción ideal con CRC y texto correctos.");
        Require(c.Measurement?.Before is { Coverage: 1, Ber: 0 }, "BER y cobertura ideal.");
        Require(hamming ? c.Measurement?.After is { Coverage: 1, Ber: 0 } : c.Measurement?.After is null,
            "BER posterior solo si Hamming está activo.");
    }
}

static void Require(bool condition, string text)
{
    if (!condition) throw new InvalidOperationException(text);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Se esperaba {typeof(T).Name}.");
}

sealed class DirectProgress<T>(Action<T> action) : IProgress<T>
{
    public void Report(T value) => action(value);
}
