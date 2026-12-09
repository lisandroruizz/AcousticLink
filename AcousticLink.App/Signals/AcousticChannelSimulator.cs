namespace AcousticLink.App.Signals;

public sealed record AcousticChannelMetrics(double OriginalSeconds, double ObservedSeconds, double OriginalRms,
    double ObservedRms, double OriginalPeak, double SignalPower, double NoisePower, double? ActualSnrDb,
    int ClippedSamples, double ClippedPercent, double PeakBeforeClip, double PeakAfterClip,
    int ReferenceStartSample, int ReferenceSamples, int? BackgroundStartSample, IReadOnlyList<int> ImpulseStarts)
{
    public double SignalRms => Math.Sqrt(SignalPower);
    public double NoiseRms => Math.Sqrt(NoisePower);
}

public sealed record AcousticChannelResult(float[] Samples, AcousticChannelMetrics Metrics);

public sealed class AcousticChannelSimulator
{
    public const int MaximumSeconds = 30;
    public const int Version = 1;

    public AcousticChannelResult Apply(ReadOnlySpan<float> original, int sampleRate, AcousticChannelConfiguration config,
        int seed, int? headerSamples = null, AcousticNoiseRecording? background = null, CancellationToken token = default) =>
        Apply(original, sampleRate, config, seed, headerSamples, background, token, environmentalNoiseRms: null);

    internal AcousticChannelResult Apply(ReadOnlySpan<float> original, int sampleRate, AcousticChannelConfiguration config,
        int seed, int? headerSamples, AcousticNoiseRecording? background, CancellationToken token, double? environmentalNoiseRms,
        int maximumSeconds = MaximumSeconds)
    {
        token.ThrowIfCancellationRequested();
        if (sampleRate is < 1000 or > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        ArgumentNullException.ThrowIfNull(config);
        config.Validate(sampleRate);
        if ((config.NoiseKind == AcousticNoiseKind.Wav) != (background is not null))
            throw new ArgumentException("Seleccioná una grabación para la fuente WAV y usala solo en ese modo.");
        int Samples(double milliseconds) => (int)Math.Round(milliseconds * sampleRate / 1000);
        int lead = Samples(config.LeadingMs) + Samples(config.OffsetMs);
        int tail = Samples(config.TrailingMs);
        int echoTail = original.Length == 0 ? 0 : config.Reflections.Where(r => r.Gain != 0)
            .Select(r => Samples(r.DelayMs)).DefaultIfEmpty().Max();
        long count = (long)lead + original.Length + echoTail + tail;
        if (count > maximumSeconds * sampleRate)
            throw new ArgumentException($"La observación supera {maximumSeconds} segundos.");
        if (config.Impulses is { Count: > 0, Placement: not AcousticImpulsePlacement.Random } &&
            (headerSamples is not > 0 || headerSamples >= original.Length))
            throw new ArgumentException("La inyección en cabecera o datos requiere una trama con ambos intervalos.");

        var observed = new float[(int)count];
        var direct = observed.AsSpan(lead, original.Length);
        double originalPeak = Peak(original, token);
        original.CopyTo(direct);
        if (config.BandAAttenuationDb > 0)
            ApplyBand(direct, sampleRate, Math.Sqrt(FdmToneMixer.ChannelABit0Frequency * FdmToneMixer.ChannelABit1Frequency), config.BandAAttenuationDb, token);
        if (config.BandBAttenuationDb > 0)
            ApplyBand(direct, sampleRate, Math.Sqrt(FdmToneMixer.ChannelBBit0Frequency * FdmToneMixer.ChannelBBit1Frequency), config.BandBAttenuationDb, token);
        if (config.CarrierAttenuation is { Db: > 0 } carrier)
            ApplyBand(direct, sampleRate, carrier.Hertz, carrier.Db, token, quality: 12);
        double gain = Math.Pow(10, -config.AttenuationDb / 20);
        if (config.AttenuationDb != 0)
        {
            for (int i = 0; i < direct.Length; i++)
            {
                CheckCancellation(i, token);
                direct[i] = (float)(direct[i] * gain);
            }
        }

        if (echoTail > 0)
        {
            // Todas las reflexiones salen de la ruta directa; ninguna vuelve a alimentar el canal.
            var source = direct.ToArray();
            foreach (var reflection in config.Reflections.Where(r => r.Gain != 0))
            {
                int delay = lead + Samples(reflection.DelayMs);
                for (int i = 0; i < source.Length; i++)
                {
                    CheckCancellation(i, token);
                    observed[delay + i] += (float)(source[i] * reflection.Gain);
                }
            }
        }

        // La ventana primaria empieza con la trama y tiene su longitud original.
        int referenceStart = original.Length == 0 ? 0 : lead;
        int referenceCount = original.Length == 0 ? observed.Length : original.Length;
        double signalPower = Power(observed.AsSpan(referenceStart, referenceCount), token);
        (double noisePower, int? backgroundStart) = AddContinuousNoise(observed, sampleRate, config, seed,
            signalPower, referenceStart, referenceCount, background, token, environmentalNoiseRms);
        double? snr = signalPower > 0 && noisePower > 0 ? 10 * Math.Log10(signalPower / noisePower) : null;

        foreach (var tone in config.Tones)
        {
            int start = Math.Min(observed.Length, Samples(tone.StartMs));
            int end = Math.Min(observed.Length, start + Samples(tone.DurationMs));
            double phase = tone.PhaseDegrees * Math.PI / 180;
            double step = 2 * Math.PI * tone.Hertz / sampleRate;
            for (int i = start; i < end; i++)
            {
                CheckCancellation(i, token);
                observed[i] += (float)(tone.Amplitude * Math.Sin(phase + (i - start) * step));
            }
        }

        int[] impulses = [];
        if (config.Impulses is { Count: > 0 } impulse)
        {
            int first = impulse.Placement switch
            {
                AcousticImpulsePlacement.Header => lead,
                AcousticImpulsePlacement.Data => lead + headerSamples!.Value,
                _ => 0
            };
            int end = impulse.Placement switch
            {
                AcousticImpulsePlacement.Header => lead + headerSamples!.Value,
                AcousticImpulsePlacement.Data => lead + original.Length,
                _ => observed.Length
            };
            if (end > first)
            {
                var random = new AcousticRandom(seed, 0xA91B4E75);
                int duration = Math.Min(Samples(impulse.DurationMs), end - first);
                impulses = new int[impulse.Count];
                for (int j = 0; j < impulses.Length; j++)
                {
                    token.ThrowIfCancellationRequested();
                    int start = random.Next(first, end - duration + 1);
                    impulses[j] = start;
                    for (int i = 0; i < duration; i++)
                    {
                        CheckCancellation(i, token);
                        observed[start + i] += (float)(impulse.Amplitude * (2 * random.NextDouble() - 1));
                    }
                }
            }
        }

        int clipped = 0;
        double beforePeak = Peak(observed, token);
        double afterPeak = beforePeak;
        if (config.ClipLimit is double limit)
        {
            float threshold = (float)limit;
            for (int i = 0; i < observed.Length; i++)
            {
                CheckCancellation(i, token);
                if (Math.Abs(observed[i]) <= threshold) continue;
                observed[i] = Math.Clamp(observed[i], -threshold, threshold);
                clipped++;
            }
            afterPeak = Math.Min(beforePeak, threshold);
        }

        return new(observed, new(original.Length / (double)sampleRate, observed.Length / (double)sampleRate,
            Math.Sqrt(Power(original, token)), Math.Sqrt(Power(observed, token)), originalPeak, signalPower, noisePower,
            snr, clipped, observed.Length > 0 ? 100.0 * clipped / observed.Length : 0, beforePeak, afterPeak,
            referenceStart, referenceCount, backgroundStart, Array.AsReadOnly(impulses)));
    }

    private static (double Power, int? BackgroundStart) AddContinuousNoise(float[] observed, int rate,
        AcousticChannelConfiguration config, int seed, double signalPower, int start, int count,
        AcousticNoiseRecording? recording, CancellationToken token, double? environmentalNoiseRms)
    {
        if (config.NoiseKind == AcousticNoiseKind.None || count == 0) return (0, null);
        double targetPower = environmentalNoiseRms is double rms ? rms * rms : config.NoiseLevel == AcousticNoiseLevel.FixedRms
            ? config.FixedNoiseRms * config.FixedNoiseRms
            : signalPower * Math.Pow(10, -config.TargetSnrDb / 10);
        if (targetPower == 0) return (0, null);
        var random = new GaussianNoise(new AcousticRandom(seed).NextDouble);
        int? backgroundStart = recording is null ? null : new AcousticRandom(seed, 0xDE4F17C3).Next(0, recording.SampleCount);
        var noise = new double[observed.Length];
        // Tres fuentes con bandas solapadas y envolventes lentas. El estado y la fase son separables por fuente.
        var murmur1 = new MurmurSource(rate, 320, 0.9, 2.7, 0.3);
        var murmur2 = new MurmurSource(rate, 740, 1.6, 3.9, 2.2);
        var murmur3 = new MurmurSource(rate, 1550, 1.1, 5.1, 4.1);
        double rawPower = 0;
        for (int i = 0; i < noise.Length; i++)
        {
            CheckCancellation(i, token);
            double time = i / (double)rate;
            double sample = config.NoiseKind switch
            {
                AcousticNoiseKind.White => random.Next(),
                AcousticNoiseKind.Murmur => murmur1.Next(random.Next(), time)
                    + murmur2.Next(random.Next(), time) + murmur3.Next(random.Next(), time),
                AcousticNoiseKind.Wav => recording!.Sample(i, rate, backgroundStart!.Value),
                _ => throw new InvalidOperationException()
            };
            noise[i] = sample;
            if (i >= start && i < start + count) rawPower += sample * sample;
        }
        rawPower /= count;
        if (rawPower == 0) throw new ArgumentException("La fuente de ruido no tiene energía en el intervalo de referencia.");

        double scale = Math.Sqrt(targetPower / rawPower);
        double actualPower = 0;
        for (int i = 0; i < observed.Length; i++)
        {
            CheckCancellation(i, token);
            float scaled = (float)(noise[i] * scale);
            observed[i] += scaled;
            if (i >= start && i < start + count) actualPower += (double)scaled * scaled;
        }
        return (actualPower / count, backgroundStart);
    }

    private static void ApplyBand(Span<float> samples, int rate, double centerHz, double attenuationDb,
        CancellationToken token, double quality = 1)
    {
        // Ecualizador paramétrico biquad (RBJ). Q=1 cubre las dos portadoras alrededor de la media geométrica.
        double a = Math.Pow(10, -attenuationDb / 40);
        double omega = 2 * Math.PI * centerHz / rate;
        double alpha = Math.Sin(omega) / (2 * quality);
        double middle = -2 * Math.Cos(omega);
        var filter = new Biquad(1 + alpha * a, middle, 1 - alpha * a, 1 + alpha / a, middle, 1 - alpha / a);
        for (int i = 0; i < samples.Length; i++)
        {
            CheckCancellation(i, token);
            samples[i] = (float)filter.Next(samples[i]);
        }
    }

    private sealed class Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        private double z1, z2;

        public double Next(double sample)
        {
            double output = b0 / a0 * sample + z1;
            z1 = b1 / a0 * sample - a1 / a0 * output + z2;
            z2 = b2 / a0 * sample - a2 / a0 * output;
            return output;
        }
    }

    private sealed class MurmurSource(int rate, double center, double slowHz, double fastHz, double phase)
    {
        private readonly Biquad filter = BandPass(rate, Math.Min(center, 0.4 * rate));

        public double Next(double noise, double time)
        {
            double slow = 0.55 + 0.4 * Math.Sin(2 * Math.PI * slowHz * time + phase);
            double fast = 0.75 + 0.25 * Math.Sin(2 * Math.PI * fastHz * time - phase);
            return slow * fast * filter.Next(noise);
        }

        private static Biquad BandPass(int rate, double center)
        {
            double omega = 2 * Math.PI * center / rate;
            double alpha = Math.Sin(omega) / 2;
            double middle = -2 * Math.Cos(omega);
            return new(alpha, 0, -alpha, 1 + alpha, middle, 1 - alpha);
        }
    }

    private static void CheckCancellation(int index, CancellationToken token)
    {
        if ((index & 4095) == 0) token.ThrowIfCancellationRequested();
    }

    private static double Peak(ReadOnlySpan<float> values, CancellationToken token)
    {
        double peak = 0;
        for (int i = 0; i < values.Length; i++)
        {
            CheckCancellation(i, token);
            if (!float.IsFinite(values[i]))
                throw new ArgumentException("El canal requiere muestras finitas y representables como float32.");
            peak = Math.Max(peak, Math.Abs(values[i]));
        }
        return peak;
    }

    private static double Power(ReadOnlySpan<float> values, CancellationToken token)
    {
        if (values.IsEmpty) return 0;
        double sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            CheckCancellation(i, token);
            sum += (double)values[i] * values[i];
        }
        return sum / values.Length;
    }
}
