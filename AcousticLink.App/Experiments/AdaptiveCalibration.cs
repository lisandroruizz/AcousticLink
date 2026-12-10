using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public enum CalibrationOrigin { Microphone, Wav, Simulation }

public sealed record CarrierNoise(double Median, double Mean, double UpperPercentile, double MedianAbsoluteDeviation,
    int WindowCount, int ValidWindows, double PersistentFraction, bool IsUsable, string Status)
{
    public double ValidFraction => ValidWindows / (double)WindowCount;
}

public sealed record CarrierResponse(double ObservedEnergy, double UsefulEnergy, double RelativeResponse,
    double MedianAbsoluteDeviation, double? ObservedToNoise, bool IsUsable, string Status);

public sealed record CarrierCalibration(double Frequency, CarrierNoise Full, CarrierNoise Central,
    CarrierResponse? Tone = null, double? PowerGain = null)
{
    public double? FullThreshold => AdaptiveCalibration.Threshold(Full);
    public double? CentralThreshold => AdaptiveCalibration.Threshold(Central);
    public bool FullBlocked => AdaptiveCalibration.ExceedsMarginLimit(Full);
    public bool CentralBlocked => AdaptiveCalibration.ExceedsMarginLimit(Central);
}

public sealed class AcousticCalibrationProfile
{
    public CalibrationMode Mode { get; }
    public CalibrationOrigin Origin { get; }
    public string? DeviceId { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public Guid Id { get; }
    public string? DeclaredConditions { get; }
    public CalibrationLevel NoiseLevel { get; }
    public CalibrationLevel? ToneLevel { get; }
    public double? ToneStartSeconds { get; }
    public int SampleRate => NoiseLevel.SampleRate;
    public int FullSamples { get; }
    public int CentralSamples { get; }
    public SymbolWindow CentralWindow { get; }
    public TransmissionTiming Timing { get; }
    public double NominalToneAmplitude => AcousticCalibration.TestAmplitude;
    public IReadOnlyList<CarrierCalibration> Carriers { get; }

    internal AcousticCalibrationProfile(CalibrationMode mode, CalibrationOrigin origin, string? deviceId,
        CalibrationLevel noiseLevel, CarrierCalibration[] carriers, CalibrationLevel? toneLevel = null,
        double? toneStartSeconds = null, SymbolWindow centralWindow = SymbolWindow.Central60,
        TransmissionProfile transmissionProfile = TransmissionProfile.Standard, Guid? id = null,
        DateTimeOffset? createdAtUtc = null, string? declaredConditions = null)
    {
        Mode = mode;
        Origin = origin;
        DeviceId = deviceId;
        CreatedAtUtc = createdAtUtc ?? DateTimeOffset.UtcNow;
        Id = id ?? Guid.NewGuid();
        DeclaredConditions = declaredConditions;
        NoiseLevel = noiseLevel;
        Timing = TransmissionTiming.For(transmissionProfile);
        FullSamples = (int)Math.Round(SampleRate * Timing.SymbolSeconds);
        CentralWindow = centralWindow;
        CentralSamples = SymbolWindows.CalibrationSampleCount(centralWindow, SampleRate, Timing);
        ToneLevel = toneLevel;
        ToneStartSeconds = toneStartSeconds;
        Carriers = Array.AsReadOnly(carriers);
    }
}

public static class AdaptiveCalibration
{
    public const double MinimumThreshold = 0.000003;
    public const double MaximumThreshold = 0.05;
    public const double NoiseMargin = 4;
    public const double MinimumPowerGain = .5;
    public const double MaximumPowerGain = 2;

    internal static double? Threshold(CarrierNoise noise) => noise.IsUsable
        ? Math.Clamp(NoiseMargin * noise.UpperPercentile, MinimumThreshold, MaximumThreshold) : null;
    internal static bool ExceedsMarginLimit(CarrierNoise noise) =>
        noise.IsUsable && NoiseMargin * noise.UpperPercentile > MaximumThreshold;

    public static AcousticCalibrationProfile MeasureNoise(float[] samples, int rate, CalibrationMode mode,
        CalibrationOrigin origin, string? deviceId = null, CancellationToken token = default,
        SymbolWindow centralWindow = SymbolWindow.Central60, TransmissionProfile transmissionProfile = TransmissionProfile.Standard,
        string? declaredConditions = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(origin)) throw new ArgumentException("Origen o modalidad inválidos.");
        if (!Enum.IsDefined(centralWindow)) throw new ArgumentOutOfRangeException(nameof(centralWindow));
        var level = AcousticCalibration.Level(samples, rate);
        if (level.DurationSeconds is < 1 or > 30)
            throw new ArgumentException("Se requieren entre 1 y 30 segundos de referencia ambiental.", nameof(samples));

        var frequencies = AcousticCalibration.Frequencies(mode);
        bool missingInput = origin == CalibrationOrigin.Microphone && !samples.Any(v => v != samples[0]);
        var timing = TransmissionTiming.For(transmissionProfile);
        if (mode == CalibrationMode.Bfsk && transmissionProfile != TransmissionProfile.Standard)
            throw new ArgumentException("BFSK usa el perfil Estándar.", nameof(transmissionProfile));
        int fullLength = (int)Math.Round(rate * timing.SymbolSeconds);
        var full = NoiseStatistics(samples, rate, frequencies, fullLength, missingInput, token);
        var central = NoiseStatistics(samples, rate, frequencies, SymbolWindows.CalibrationSampleCount(centralWindow, rate, timing),
            missingInput, token);
        var carriers = new CarrierCalibration[frequencies.Length];
        for (int i = 0; i < frequencies.Length; i++) carriers[i] = new(frequencies[i], full[i], central[i]);
        return new(mode, origin, deviceId, level, carriers, centralWindow: centralWindow, transmissionProfile: transmissionProfile,
            declaredConditions: declaredConditions);
    }

    private static CarrierNoise[] NoiseStatistics(float[] samples, int rate, double[] frequencies, int length, bool missingInput,
        CancellationToken token)
    {
        int count = samples.Length / length;
        var energies = new double[frequencies.Length][];
        for (int f = 0; f < frequencies.Length; f++) energies[f] = new double[count];
        var concentrated = new int[frequencies.Length];
        int valid = 0;
        Span<double> measured = stackalloc double[frequencies.Length];
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (!MeasureWindow(samples.AsSpan(i * length, length), rate, frequencies, measured, out double power)) continue;
            for (int f = 0; f < frequencies.Length; f++)
            {
                energies[f][valid] = measured[f];
                if (measured[f] >= MinimumThreshold && measured[f] >= .25 * power) concentrated[f]++;
            }
            valid++;
        }

        var result = new CarrierNoise[frequencies.Length];
        for (int f = 0; f < frequencies.Length; f++)
        {
            var values = energies[f].AsSpan(0, valid);
            var stats = Statistics(values);
            double fraction = valid == 0 ? 0 : concentrated[f] / (double)valid;
            bool usable = !missingInput && valid >= .9 * count;
            string status = missingInput ? "Entrada de micrófono sin variación." :
                !usable ? "Demasiadas ventanas con saturación." :
                stats.Upper * NoiseMargin > MaximumThreshold ? "Portadora bloqueada: ruido por encima del margen máximo." :
                stats.Upper == 0 ? "Energía nula en la referencia." :
                fraction >= .6 ? "Posible interferencia tonal persistente." :
                valid < count ? "Ventanas saturadas excluidas." : "Referencia disponible.";
            result[f] = new(stats.Median, stats.Mean, stats.Upper, stats.Mad, count, valid, fraction, usable, status);
        }
        return result;
    }

    public static AcousticCalibrationProfile MeasureTones(AcousticCalibrationProfile profile, float[] samples, int rate,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(samples);
        if (profile.SampleRate != rate)
            throw new ArgumentException("La tasa de los tonos debe coincidir con la referencia ambiental.", nameof(rate));
        var level = AcousticCalibration.Level(samples, rate);
        if (level.DurationSeconds > 30) throw new ArgumentException("Se admiten hasta 30 segundos de tonos.", nameof(samples));
        var frequencies = AcousticCalibration.Frequencies(profile.Mode);
        // Sondea cada 20 ms con la ventana completa del perfil y conserva los márgenes relativos.
        const double hopSeconds = .02;
        int scale = profile.Timing.Scale;
        int stride = (int)Math.Round((AcousticCalibration.ToneSeconds + AcousticCalibration.GapSeconds) / hopSeconds) * scale;
        int tone = (int)Math.Round(AcousticCalibration.ToneSeconds / hopSeconds) * scale;
        int length = profile.FullSamples;
        int rows = Math.Max(0, (int)Math.Floor((samples.Length - length) / (rate * hopSeconds)) + 1);
        var energy = new double[rows, frequencies.Length];
        Span<double> window = stackalloc double[frequencies.Length];
        var valid = new bool[rows];
        for (int row = 0; row < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            int start = (int)Math.Round(row * hopSeconds * rate);
            valid[row] = MeasureWindow(samples.AsSpan(start, length), rate, frequencies, window, out _);
            for (int f = 0; f < frequencies.Length; f++) energy[row, f] = window[f];
        }

        int bestStart = -1, bestCount = 0;
        double bestScore = 0;
        var best = new CarrierResponse?[frequencies.Length];
        var current = new CarrierResponse?[frequencies.Length];
        for (int row = 0; row + (frequencies.Length - 1) * stride + tone + 5 * scale < rows; row++)
        {
            token.ThrowIfCancellationRequested();
            int count = 0;
            double score = 0;
            for (int f = 0; f < frequencies.Length; f++)
            {
                var (response, support) = EvaluateTone(energy, valid, profile.Carriers[f], f, row + f * stride, tone, scale);
                current[f] = response;
                if (!response.IsUsable) continue;
                count++;
                score += Math.Log(support);
            }
            if (count < bestCount || count == bestCount && score <= bestScore) continue;
            bestStart = row;
            bestCount = count;
            bestScore = score;
            Array.Copy(current, best, current.Length);
        }

        var carriers = new CarrierCalibration[frequencies.Length];
        for (int i = 0; i < carriers.Length; i++)
        {
            var own = best[i];
            var other = best[i ^ 1];
            double? gain = own is { IsUsable: true } && other is { IsUsable: true }
                ? Math.Clamp(Math.Sqrt(own.RelativeResponse / other.RelativeResponse), MinimumPowerGain, MaximumPowerGain)
                : null;
            carriers[i] = profile.Carriers[i] with { Tone = own, PowerGain = gain };
        }
        return new(profile.Mode, profile.Origin, profile.DeviceId, profile.NoiseLevel, carriers, level,
            bestStart < 0 ? null : bestStart * hopSeconds, profile.CentralWindow, profile.Timing.Profile,
            declaredConditions: profile.DeclaredConditions);
    }

    private static (CarrierResponse Response, double Support) EvaluateTone(double[,] energy, bool[] valid,
        CarrierCalibration carrier, int frequency, int start, int tone, int scale)
    {
        // Cinco ventanas independientes, lejos de la envolvente. La última ventana
        // del espacio de guarda verifica que la portadora no sea un tono ambiental continuo.
        Span<double> values = stackalloc double[5];
        Span<double> rivals = stackalloc double[5];
        rivals.Clear();
        int gap = start + tone + 5 * scale;
        double ambient = Math.Max(carrier.Full.UpperPercentile, MinimumThreshold / NoiseMargin);
        double guard = Math.Max(ambient, energy[gap, frequency]);
        int count = 0, distinct = 0;
        for (int w = 0; w < values.Length; w++)
        {
            int row = start + (6 + 5 * w) * scale;
            if (!valid[row]) continue;
            values[count] = energy[row, frequency];
            for (int f = 0; f < energy.GetLength(1); f++)
                if (f != frequency) rivals[count] = Math.Max(rivals[count], energy[row, f]);
            if (values[count] >= 4 * Math.Max(guard, rivals[count])) distinct++;
            count++;
        }
        var stats = Statistics(values[..count]);
        double noise = carrier.Full.Median;
        double useful = Math.Max(stats.Median - noise, 0);
        double rival = Statistics(rivals[..count]).Median;
        double baseline = Math.Max(guard, rival);
        double support = stats.Median / baseline;
        bool usable = carrier.Full.IsUsable && distinct >= 4 && valid[gap] && support >= 4 &&
            useful >= MinimumThreshold && stats.Mad <= .5 * stats.Median;
        string status = usable ? "Tono identificado." : count < 4 || !valid[gap]
            ? "Tono o guarda con saturación." : "Tono débil, inestable o indistinguible del entorno.";
        return (new(stats.Median, useful, useful / (AcousticCalibration.TestAmplitude * AcousticCalibration.TestAmplitude),
            stats.Mad, noise > 0 ? stats.Median / noise : null, usable, status), support);
    }

    private static bool MeasureWindow(ReadOnlySpan<float> samples, int rate, double[] frequencies,
        Span<double> energy, out double power)
    {
        double sum = 0, sumSquares = 0;
        int clipped = 0;
        foreach (double value in samples)
        {
            sum += value;
            sumSquares += value * value;
            if (Math.Abs(value) >= .999) clipped++;
        }
        double mean = sum / samples.Length;
        power = Math.Max(0, sumSquares / samples.Length - mean * mean);
        energy.Clear();
        if (clipped >= Math.Max(2, samples.Length / 1000)) return false;
        for (int f = 0; f < frequencies.Length; f++)
            energy[f] = GoertzelEnergy.Estimate(samples, mean, rate, frequencies[f]);
        return true;
    }

    private static (double Median, double Mean, double Upper, double Mad) Statistics(Span<double> values)
    {
        if (values.IsEmpty) return default;
        values.Sort();
        double median = (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
        double upper = values[(int)Math.Ceiling(.9 * values.Length) - 1];
        double sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            sum += values[i];
            values[i] = Math.Abs(values[i] - median);
        }
        values.Sort();
        return (median, sum / values.Length, upper, (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2);
    }
}
