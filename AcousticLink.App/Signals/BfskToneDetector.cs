namespace AcousticLink.App.Signals;

public sealed record BfskDetectionResult(double Energy0, double Energy1, int? Bit, string Reason)
{
    public FdmDecisionDiagnostics? FdmDiagnostics { get; init; }
    public ToneWindow? Window { get; init; }
    internal bool? BfskEnergyAccepted { get; init; }
    public AdaptiveSymbolEvidence? Adaptive { get; init; }
    public SymbolEvidence OriginalEvidence => new(Energy0, Energy1, FdmDiagnostics?.EnergyAccepted ?? BfskEnergyAccepted);
    public SymbolEvidence Evidence => Adaptive?.Adjusted ?? OriginalEvidence;
}

public sealed class BfskToneDetector
{
    // Umbrales de partida para muestras normalizadas; requieren calibración física.
    public double MinimumRms { get; }
    public double MinimumEnergyRatio { get; }
    public double MinimumToneFraction { get; }
    public double MinimumDurationSeconds { get; }
    private readonly DetectionSettings? settings;
    internal SymbolWindow CentralWindow { get; }

    public BfskToneDetector(double minimumRms = 0.003, double minimumEnergyRatio = 4,
        double minimumToneFraction = 0.5, double minimumDurationSeconds = 0.04, DetectionSettings? settings = null)
    {
        if (!double.IsFinite(minimumRms) || minimumRms <= 0 ||
            !double.IsFinite(minimumEnergyRatio) || minimumEnergyRatio <= 1 ||
            !double.IsFinite(minimumToneFraction) || minimumToneFraction <= 0 || minimumToneFraction > 1 ||
            !double.IsFinite(minimumDurationSeconds) || minimumDurationSeconds < 0.01)
            throw new ArgumentException("Umbrales del detector inválidos.");
        MinimumRms = minimumRms;
        MinimumEnergyRatio = minimumEnergyRatio;
        MinimumToneFraction = minimumToneFraction;
        MinimumDurationSeconds = minimumDurationSeconds;
        CentralWindow = settings?.CentralWindow ?? SymbolWindow.Central60;
        this.settings = settings is { Mode: not DetectionMode.Fixed } ? settings : null;
    }

    public BfskDetectionResult Analyze(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (sampleRate <= 2 * BfskToneGenerator.Bit1Frequency)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "La tasa debe superar el doble de 1900 Hz.");
        var window = new ToneWindow(sampleRate, samples.Length, BfskToneGenerator.Bit0Frequency, BfskToneGenerator.Bit1Frequency);
        double mean = 0;
        foreach (float value in samples)
        {
            if (!float.IsFinite(value)) throw new ArgumentException("Las muestras deben ser finitas.", nameof(samples));
            mean += value;
        }
        if (samples.Length / (double)sampleRate < MinimumDurationSeconds)
            return new(0, 0, null, "Fragmento insuficiente.") { Window = window };
        mean /= samples.Length;
        double power = 0;
        foreach (float value in samples) power += (value - mean) * (value - mean);
        power /= samples.Length;

        double energy0 = GoertzelEnergy.Estimate(samples, mean, sampleRate, BfskToneGenerator.Bit0Frequency);
        double energy1 = GoertzelEnergy.Estimate(samples, mean, sampleRate, BfskToneGenerator.Bit1Frequency);
        double strongest = Math.Max(energy0, energy1);
        double weakest = Math.Min(energy0, energy1);
        bool rmsAccepted = Math.Sqrt(power) >= MinimumRms;
        bool toneAccepted = strongest >= MinimumToneFraction * power;
        BfskDetectionResult Result(int? bit, string reason) => new(energy0, energy1, bit, reason)
        { Window = window, BfskEnergyAccepted = rmsAccepted && toneAccepted };
        if (settings?.For(window) is { } pair)
        {
            bool fixedPresence = rmsAccepted && toneAccepted;
            int? fixedBit = fixedPresence && strongest >= MinimumEnergyRatio * weakest ? energy0 > energy1 ? 0 : 1 : null;
            var adaptive = pair.Evaluate(new(energy0, energy1, fixedPresence), fixedBit, MinimumEnergyRatio,
                MinimumToneFraction * power);
            return new(energy0, energy1, adaptive.Decision, adaptive.Reason)
            { Window = window, BfskEnergyAccepted = fixedPresence, Adaptive = adaptive };
        }
        if (!rmsAccepted)
            return Result(null, "Señal demasiado débil o silencio.");
        if (strongest < MinimumEnergyRatio * weakest)
            return Result(null, "Ambigua: energías similares en ambos tonos.");
        if (!toneAccepted)
            return Result(null, "No hay suficiente energía concentrada en un tono BFSK.");
        return Result(energy0 > energy1 ? 0 : 1, "Tono BFSK identificado.");
    }

}
