#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json.Nodes;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;
using NAudio.Wave;

const int rate = 48000;
const string identity = "dispositivo de prueba\nformato declarado";
string folder = Directory.CreateTempSubdirectory("AcousticLink-Calibracion-").FullName;
try
{
    var paths = new[] { Path.Combine(folder, "ruido.wav"), Path.Combine(folder, "tonos.wav") };
    var noise = new float[rate];
    var random = new Random(281);
    for (int index = 0; index < noise.Length; index++) noise[index] = (float)(.003 * (2 * random.NextDouble() - 1));
    var tones = AcousticCalibration.Generate(CalibrationMode.Fdm, TransmissionProfile.Robust);
    var original = new[] { noise, tones };
    for (int i = 0; i < paths.Length; i++)
    {
        var audio = new CapturedAudio(rate, 1, 10);
        audio.Append(original[i], original[i].Length);
        audio.Complete(CaptureStopReason.Manual);
        audio.SaveOriginalWav(paths[i]);
        var selected = new AudioRecordingSelection();
        selected.ImportWav(paths[i]);
        Require(selected.Current!.Audio.SampleRate == rate && selected.Current.Audio.GetSamples().SequenceEqual(original[i]),
            "WAV mono original conserva tasa, signo y amplitud muestra por muestra.");
    }

    // La ruta de entrada nativa conserva los bytes PCM aparte de la observación mono.
    var format = new WaveFormat(44100, 16, 2);
    const BindingFlags internalMember = BindingFlags.Instance | BindingFlags.NonPublic;
    var constructor = typeof(CapturedAudio).GetConstructor(internalMember, null,
        [typeof(int), typeof(int), typeof(int), typeof(int), typeof(WaveFormat)], null)!;
    var raw = (CapturedAudio)constructor.Invoke([44100, 2, 3, 30, format]);
    var append = typeof(CapturedAudio).GetMethod("Append", internalMember)!.CreateDelegate<AppendRaw>();
    byte[] pcm = new byte[16];
    short[] values = [16384, -8192, 4096, -2048, 128, 0, -512, 512];
    for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), values[i]);
    append(raw, values.Select(v => v / 32768f).ToArray(), values.Length, pcm);
    raw.Complete(CaptureStopReason.Manual);
    string nativePath = Path.Combine(folder, "entrada.wav");
    raw.SaveOriginalWav(nativePath);
    using (var reader = new WaveFileReader(nativePath))
    {
        var replay = new byte[pcm.Length];
        Require(raw.HasSeparateInputFormat && reader.WaveFormat.Equals(format) && reader.Length == pcm.Length &&
            reader.Read(replay, 0, replay.Length) == pcm.Length && replay.SequenceEqual(pcm), "PCM estéreo nativo a 44,1 kHz se guarda intacto.");
    }
    raw.SaveWav(nativePath);
    var mono = new AudioRecordingSelection();
    mono.ImportWav(nativePath);
    Require(mono.Current!.Audio.GetSamples().SequenceEqual(raw.GetSamples()), "El WAV alternativo conserva la entrada exacta de los estimadores.");

    string file = Path.Combine(folder, "perfil.json");
    foreach (var origin in Enum.GetValues<CalibrationOrigin>())
    {
        var profile = AdaptiveCalibration.MeasureNoise(origin == CalibrationOrigin.Wav ? new float[rate] : noise,
            rate, CalibrationMode.Fdm, origin, origin == CalibrationOrigin.Microphone ? identity : null,
            centralWindow: SymbolWindow.Central80, transmissionProfile: TransmissionProfile.Robust, declaredConditions: "Distancia declarada");
        foreach (var current in new[] { profile, AdaptiveCalibration.MeasureTones(profile, tones, rate) })
        {
            CalibrationProfileFile.Save(file, current);
            var restored = CalibrationProfileFile.Load(file);
            Require(restored.Id == current.Id && restored.CreatedAtUtc == current.CreatedAtUtc && restored.DeviceId == current.DeviceId &&
                restored.DeclaredConditions == current.DeclaredConditions && restored.Origin == origin && restored.NoiseLevel == current.NoiseLevel &&
                restored.ToneLevel == current.ToneLevel && restored.ToneStartSeconds == current.ToneStartSeconds &&
                restored.Carriers.SequenceEqual(current.Carriers) && restored.CentralWindow == current.CentralWindow && restored.Timing == current.Timing,
                "El perfil restaurado conserva identidad, procedencia, ventanas, niveles y todas las estadísticas.");
            DetectionSettings Settings(AcousticCalibrationProfile c, CalibrationOrigin source, string? device = identity,
                SymbolWindow window = SymbolWindow.Central80, TransmissionProfile timing = TransmissionProfile.Robust) =>
                new(DetectionMode.AdaptiveFull, c, source, device, window, timing);
            var samples = new FdmBitstreamGenerator(TransmissionProfile.Robust).GenerateTextFrames("Ho", "Mu", true);
            var settings = new RecordedReceptionSettings(false, FdmSynchronizationCriterion.Advanced, Settings(current, origin), true, true);
            var before = settings.Receive(samples, rate);
            var after = (settings with { Detection = Settings(restored, origin) }).Receive(samples, rate);
            Require(before.ChannelA.CrcValid == true && after.ChannelA.CrcValid == true && after.ChannelB.CrcValid == true &&
                before.ChannelA.Block!.Symbols.SequenceEqual(after.ChannelA.Block!.Symbols) &&
                before.ChannelB.Block!.Symbols.SequenceEqual(after.ChannelB.Block!.Symbols), "Misma recepción antes y después de restaurar.");
            if (origin == CalibrationOrigin.Microphone)
                Require(Settings(restored, CalibrationOrigin.Wav).Status(rate, false).Contains("origen incompatible") &&
                    Settings(restored, origin, "otro dispositivo o formato").Status(rate, false).Contains("micrófono distinto") &&
                    Settings(restored, origin).Status(44100, false).Contains("frecuencia de muestreo distinta") &&
                    Settings(restored, origin, window: SymbolWindow.Central60).Status(rate, false).Contains("ventana central incompatible") &&
                    Settings(restored, origin, timing: TransmissionProfile.Standard).Status(rate, false).Contains("perfil temporal incompatible"),
                    "Restaurar conserva controles de contexto de micrófono, WAV, formato, ventana y tiempo.");
        }
    }
    string json = File.ReadAllText(file);
    Reject(root => root["Version"] = 2);
    Reject(root => root.Remove("Origin"));
    Reject(root => root["Carriers"]![0]!["FullThreshold"] = .045);
    Reject(root => root["Carriers"]![0]!["Calibration"]!["Full"]!["Median"] = "NaN");
    Reject(root => root["Timing"] = "Standard");
    Console.WriteLine("Calibración · WAV nativo y mono, perfiles de tres orígenes, misma recepción, compatibilidad y rechazo de archivos inválidos: OK");

    void Reject(Action<JsonObject> change)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        change(root);
        File.WriteAllText(file, root.ToJsonString());
        try { CalibrationProfileFile.Load(file); }
        catch (InvalidDataException) { return; }
        throw new Exception("El perfil corrupto fue aceptado.");
    }
}
finally { Directory.Delete(folder, true); }

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

delegate void AppendRaw(CapturedAudio audio, float[] samples, int count, ReadOnlySpan<byte> bytes);
