#:property TargetFramework=net10.0-windows
#:project ../AcousticLink.App/AcousticLink.App.csproj

using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

const int rate = 48000;
const int gap = 192017;
var modem = new BfskTextModem();
int[] variableBlocks = [240, 4800, 37, 911];
int[] fiveMsBlocks = [rate / 200];

foreach (var window in Enum.GetValues<SymbolWindow>())
{
    var profile = AdaptiveCalibration.MeasureTones(
        AdaptiveCalibration.MeasureNoise(new float[rate], rate, CalibrationMode.Bfsk, CalibrationOrigin.Simulation,
            centralWindow: window), AcousticCalibration.Generate(CalibrationMode.Bfsk), rate);
    foreach (var mode in new[] { DetectionMode.Fixed, DetectionMode.AdaptiveFull })
    {
        const bool hamming = true;
        var detector = new BfskToneDetector(settings: new(mode, profile, CalibrationOrigin.Simulation, centralWindow: window));
        float[] first = modem.Generate("A", hamming);
        float[] second = modem.Generate("B", hamming);
        float[] isolated = [..new float[gap], ..second];
        float[] consecutive = [..first, ..isolated];
        foreach (int[] blocks in new[] { variableBlocks, fiveMsBlocks })
        {
            CheckSingle(isolated, second.Length, missing: 0, blocks, detector, window, hamming, mode);
            CheckSingle(isolated, second.Length, missing: 1, blocks, detector, window, hamming, mode);
            CheckPair(consecutive, first.Length + gap, missing: 0, trailing: 0, blocks, detector, window, hamming, mode);
            CheckPair(consecutive, first.Length + gap, missing: 0, trailing: rate / 20, blocks, detector, window, hamming, mode);
            CheckPair(consecutive, first.Length + gap, missing: 1, trailing: 0, blocks, detector, window, hamming, mode);
            CheckPair(consecutive, first.Length + gap, missing: rate / 10, trailing: 0, blocks, detector, window, hamming, mode);
        }
        if (window == SymbolWindow.Central60 && mode == DetectionMode.Fixed)
        {
            CheckPair([..first, ..first], first.Length, missing: 0, trailing: 0, fiveMsBlocks,
                detector, window, hamming, mode, secondText: "A");
            float[] plain = modem.Generate("B");
            CheckSingle([..new float[gap], ..plain], plain.Length, missing: 0, fiveMsBlocks, detector, window, false, mode);
            float[] withErasure = [..isolated];
            int firstPayloadSymbol = BfskFrameBuilder.Preamble.Length + BfskFrameBuilder.StartMarker.Length + 14;
            withErasure.AsSpan(gap + firstPayloadSymbol * (rate / 10), rate / 10).Clear();
            CheckSingle(withErasure, second.Length, missing: 0, fiveMsBlocks, detector, window, hamming, mode,
                expectedErasures: 1);
        }
        Console.WriteLine($"{mode}, {(int)window} ms · final exacto, cola de 50 ms y truncamiento real · bloques variables y de 5 ms: OK");
    }
}

// A 44 101 Hz el límite nominal de la última trama cae entre muestras y redondea hacia abajo.
const int oddRate = 44101;
var original = modem.Generate("B");
var resampled = new float[(int)Math.Round(original.Length * (double)oddRate / rate)];
for (int i = 0; i < resampled.Length; i++)
{
    double position = i * (double)rate / oddRate;
    int sample = (int)position;
    resampled[i] = (float)(original[sample] + (original[sample + 1] - original[sample]) * (position - sample));
}
var oddReceiver = new BfskTextReceiver();
Require(oddReceiver.Receive(resampled, oddRate).Channel is { Text: "B", CrcValid: true },
    "El límite de símbolo redondeado cuenta como una trama completa.");
Require(oddReceiver.Receive(resampled.AsSpan(0, resampled.Length - 1), oddRate).Channel is
    { State: FdmTextReceiveState.Truncated, CrcValid: null },
    "A tasa no múltiplo de 10, una muestra menos también trunca el bloque.");
Console.WriteLine("44 101 Hz · límite redondeado completo y truncado: OK");

static void CheckSingle(float[] samples, int frameLength, int missing, int[] blocks, BfskToneDetector detector,
    SymbolWindow window, bool hamming, DetectionMode mode, int expectedErasures = 0)
{
    var audio = samples.AsSpan(0, samples.Length - missing);
    var receiver = new IncrementalBfskTextReceiver(rate, hamming, recoverErasures: true, detector: detector);
    for (int at = 0, block = 0; at < audio.Length;)
    {
        int size = Math.Min(blocks[block++ % blocks.Length], audio.Length - at);
        receiver.Append(audio.Slice(at, size));
        at += size;
    }
    var completed = receiver.Complete();
    var manual = new BfskTextReceiver(detector).Receive(audio, rate, useHamming: hamming, recoverErasures: true);
    int expectedStart = samples.Length - frameLength;
    Require(ReferenceEquals(completed, receiver.Complete()), "La captura incremental se finaliza una sola vez.");
    Require(completed.SampleCount == audio.Length && completed.Result.Synchronization.StartSeconds == expectedStart / (double)rate,
        $"Inicio de la trama aislada a {expectedStart}, con {missing} muestras faltantes.");
    Require(manual.Synchronization.StartSeconds == completed.Result.Synchronization.StartSeconds &&
        manual.Channel.State == completed.Result.Channel.State &&
        manual.Channel.Block!.Symbols.SequenceEqual(completed.Result.Channel.Block!.Symbols),
        "Bloque incremental idéntico al análisis manual.");
    CheckChannel(completed.Result.Channel, "B", missing, window, hamming, mode);
    if (expectedErasures > 0)
        Require(completed.Result.Channel.HammingDiagnostics?.RecoveredErasureCount == expectedErasures &&
            completed.Result.Channel.Block!.InconclusiveCount == expectedErasures,
            "Hamming recupera el borrado y conserva la decisión original en las métricas.");
}

static void CheckPair(float[] samples, int secondStart, int missing, int trailing, int[] blocks, BfskToneDetector detector,
    SymbolWindow window, bool hamming, DetectionMode mode, string secondText = "B")
{
    float[] audio = [..samples.AsSpan(0, samples.Length - missing), ..new float[trailing]];
    var receiver = new ContinuousBfskReceiver(rate, hamming, recoverErasures: true, detector: detector);
    var entries = new List<ContinuousReception>();
    receiver.Received += entries.Add;
    for (int at = 0, block = 0; at < audio.Length;)
    {
        int size = Math.Min(blocks[block++ % blocks.Length], audio.Length - at);
        receiver.Append(audio.AsSpan(at, size));
        at += size;
    }
    receiver.Complete();
    receiver.Complete();
    string context = $"{mode}, {(int)window} ms, faltan {missing} muestras, cola {trailing}, bloque inicial {blocks[0]}";
    Require(entries.Count == 2 && entries[0].Id != entries[1].Id, "Dos entradas sin duplicados · " + context);
    Require(entries[0].StartSample == 0 && entries[1].StartSample == secondStart,
        $"Inicios esperados 0 y {secondStart}, segundo observado {entries[1].StartSample} · {context}");
    CheckChannel(entries[0].Result.ChannelA, "A", 0, window, hamming, mode);
    CheckChannel(entries[1].Result.ChannelA, secondText, missing, window, hamming, mode);
}

static void CheckChannel(FdmTextChannelResult channel, string message, int missing, SymbolWindow window, bool hamming,
    DetectionMode mode)
{
    Require(channel.HeaderValid && channel.UsesHamming == hamming && channel.ErasureRecoveryEnabled == hamming,
        "Cabecera y configuración de integridad conservadas.");
    if (missing > 0)
    {
        Require(channel is { State: FdmTextReceiveState.Truncated, CrcValid: null, Text: null },
            $"Las {missing} muestras ausentes impiden completar trama y CRC.");
        return;
    }
    Require(channel.State == FdmTextReceiveState.Valid && channel.CrcValid == true && channel.Text == message,
        "Trama completa validada por CRC.");
    Require(channel.Block!.Symbols.All(s => s.AnalysisSampleCount == (int)window * 48 &&
        s.Detection.Adaptive?.AppliedMode == (mode == DetectionMode.Fixed ? null : mode)),
        "Ventana y detector efectivo conservados.");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
