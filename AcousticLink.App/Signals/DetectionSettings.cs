using AcousticLink.App.Experiments;

namespace AcousticLink.App.Signals;

public enum DetectionMode { Fixed, AdaptiveNoise, AdaptiveFull }

public sealed record AdaptiveSymbolEvidence(DetectionMode AppliedMode, SymbolEvidence Original,
    SymbolEvidence Adjusted, double Threshold, double Noise0, double Noise1, int? FixedBit, double Threshold0,
    double Threshold1, int? CandidateBit, int? Decision, string Reason, bool Carrier0Blocked, bool Carrier1Blocked);

public sealed class DetectionSettings
{
    private readonly string? incompatibility;
    private readonly AdaptiveCarrierPair? centralA, fullA, centralB, fullB;
    public DetectionMode Mode { get; }
    public AcousticCalibrationProfile? Profile { get; }
    public CalibrationOrigin ReceptionOrigin { get; }
    public string? DeviceId { get; }
    public SymbolWindow CentralWindow { get; }
    public TransmissionTiming Timing { get; }

    public DetectionSettings(DetectionMode mode, AcousticCalibrationProfile? profile, CalibrationOrigin receptionOrigin,
        string? deviceId = null, SymbolWindow centralWindow = SymbolWindow.Central60,
        TransmissionProfile transmissionProfile = TransmissionProfile.Standard)
    {
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(receptionOrigin)) throw new ArgumentException("Modo u origen inválido.");
        Mode = mode;
        Profile = profile;
        ReceptionOrigin = receptionOrigin;
        DeviceId = deviceId;
        if (!Enum.IsDefined(centralWindow)) throw new ArgumentOutOfRangeException(nameof(centralWindow));
        CentralWindow = centralWindow;
        Timing = TransmissionTiming.For(transmissionProfile);
        if (mode == DetectionMode.Fixed) return;
        incompatibility = profile is null ? "sin perfil de calibración" :
            profile.Origin != receptionOrigin ? "origen incompatible" :
            profile.Timing != Timing ? "perfil temporal incompatible" :
            profile.CentralWindow != centralWindow ? "ventana central incompatible" :
            receptionOrigin == CalibrationOrigin.Microphone &&
                (string.IsNullOrWhiteSpace(deviceId) || !string.Equals(deviceId, profile.DeviceId, StringComparison.Ordinal))
                ? "micrófono distinto o sin identificar" : null;
        if (incompatibility is not null || profile is null) return;

        var carriers = profile.Carriers;
        centralA = AdaptiveCarrierPair.Create(mode, carriers[0], carriers[1], central: true);
        fullA = AdaptiveCarrierPair.Create(mode, carriers[0], carriers[1], central: false);
        if (profile.Mode != CalibrationMode.Fdm) return;
        centralB = AdaptiveCarrierPair.Create(mode, carriers[2], carriers[3], central: true);
        fullB = AdaptiveCarrierPair.Create(mode, carriers[2], carriers[3], central: false);
    }

    public string Status(int rate, bool singleChannel)
    {
        if (Mode == DetectionMode.Fixed) return "Detector fijo";
        string origin = Profile?.Origin switch
        {
            CalibrationOrigin.Microphone => "micrófono",
            CalibrationOrigin.Wav => "WAV",
            CalibrationOrigin.Simulation => "simulación",
            _ => "sin perfil"
        };
        string? mismatch = MismatchAt(rate);
        if (mismatch is not null) return Profile is null ? $"Detector fijo · {mismatch}"
            : $"Detector fijo · calibración de {origin} · {mismatch}";
        string Pair(AdaptiveCarrierPair? central, AdaptiveCarrierPair? full)
        {
            string Label(AdaptiveCarrierPair? pair) => pair?.Mode switch
            {
                DetectionMode.AdaptiveFull => "adaptativo completo",
                DetectionMode.AdaptiveNoise => Mode == DetectionMode.AdaptiveFull ? "adaptativo de ruido (tonos insuficientes)" : "adaptativo de ruido",
                _ => "fijo (sin referencia ambiental válida)"
            };
            string label = central?.Mode == full?.Mode ? Label(central) :
                $"{Label(central)} a {Timing.WindowMilliseconds(CentralWindow)} ms, {Label(full)} a {Timing.SymbolSeconds * 1000:0} ms";
            return central is { Block0: true } or { Block1: true } || full is { Block0: true } or { Block1: true }
                ? label + " (portadora bloqueada por ruido)" : label;
        }
        string a = Pair(centralA, fullA);
        string b = singleChannel ? "" : $" · B {Pair(centralB, fullB)}";
        return $"{origin} · A {a}{b}";
    }

    internal string? CalibrationIssue(int rate, bool singleChannel)
    {
        if (Mode == DetectionMode.Fixed) return null;
        if (MismatchAt(rate) is { } mismatch) return mismatch;
        bool Limited(AdaptiveCarrierPair? pair) => pair is null || pair.Value.Mode != Mode ||
            pair.Value.Block0 || pair.Value.Block1;
        return Limited(centralA) || Limited(fullA) || !singleChannel && (Limited(centralB) || Limited(fullB))
            ? "perfil limitado en al menos un canal o una ventana" : null;
    }

    private string? MismatchAt(int rate) =>
        incompatibility ?? (rate != Profile?.SampleRate ? "frecuencia de muestreo distinta" : null);

    internal (AdaptiveCarrierPair? Pair, string? Fallback) DescribeWindow(int rate, bool channelA, bool central)
    {
        if (Mode == DetectionMode.Fixed) return (null, null);
        if (MismatchAt(rate) is { } mismatch) return (null, mismatch);
        var pair = channelA ? (central ? centralA : fullA) : (central ? centralB : fullB);
        if (pair is null)
            return (null, !channelA && Profile?.Mode == CalibrationMode.Bfsk
                ? "perfil sin portadoras del canal B" : "ruido de referencia insuficiente");
        return (pair, pair.Value.Mode != Mode ? "respuesta de tonos insuficiente" : null);
    }

    internal AdaptiveCarrierPair? For(ToneWindow window)
    {
        if (Profile is not { } profile || window.SampleRate != profile.SampleRate) return null;
        bool a = window.Frequency0 == FdmToneMixer.ChannelABit0Frequency;
        // Una diferencia de una muestra solo cubre el redondeo de los dos extremos.
        if (Math.Abs(window.SampleCount - profile.CentralSamples) <= 1) return a ? centralA : centralB;
        if (Math.Abs(window.SampleCount - profile.FullSamples) <= 1) return a ? fullA : fullB;
        return null;
    }
}

internal readonly record struct AdaptiveCarrierPair(DetectionMode Mode, double Noise0, double Noise1, double Threshold0,
    double Threshold1, double Gain0, double Gain1, bool Block0, bool Block1)
{
    public static AdaptiveCarrierPair? Create(DetectionMode mode, CarrierCalibration zero, CarrierCalibration one, bool central)
    {
        var n0 = central ? zero.Central : zero.Full;
        var n1 = central ? one.Central : one.Full;
        if (AdaptiveCalibration.Threshold(n0) is not double t0 || AdaptiveCalibration.Threshold(n1) is not double t1)
            return null;
        bool compensate = mode == DetectionMode.AdaptiveFull && zero.PowerGain.HasValue && one.PowerGain.HasValue;
        return new(compensate ? DetectionMode.AdaptiveFull : DetectionMode.AdaptiveNoise, n0.Median, n1.Median, t0, t1,
            compensate ? zero.PowerGain!.Value : 1, compensate ? one.PowerGain!.Value : 1,
            AdaptiveCalibration.ExceedsMarginLimit(n0), AdaptiveCalibration.ExceedsMarginLimit(n1));
    }

    public AdaptiveSymbolEvidence Evaluate(SymbolEvidence original, int? fixedBit, double ratio, double concentrationFloor = 0)
    {
        bool compensate = Mode == DetectionMode.AdaptiveFull;
        double adjusted0 = compensate ? Math.Max(original.Energy0 - Noise0, 0) / Gain0 : original.Energy0;
        double adjusted1 = compensate ? Math.Max(original.Energy1 - Noise1, 0) / Gain1 : original.Energy1;
        bool present0 = !Block0 && original.Energy0 >= Threshold0;
        bool present1 = !Block1 && original.Energy1 >= Threshold1;
        int? candidate = adjusted0 == adjusted1 ? null : adjusted0 > adjusted1 ? 0 : 1;
        bool toneConcentrated = (candidate == 0 ? original.Energy0 : candidate == 1 ? original.Energy1
            : Math.Max(original.Energy0, original.Energy1)) >= concentrationFloor;
        // La predominancia ajustada no puede convertir una portadora débil en presencia.
        bool present = toneConcentrated && (candidate switch
        {
            0 => present0,
            1 => present1,
            _ => present0 && present1
        });
        bool dominant = candidate.HasValue && Math.Max(adjusted0, adjusted1) >= ratio * Math.Min(adjusted0, adjusted1);
        int? bit = present && dominant ? candidate : null;
        string reason = !toneConcentrated ? "Energía insuficiente concentrada en BFSK." :
            candidate == 0 && Block0 || candidate == 1 && Block1 ? "Portadora bloqueada: ruido por encima del margen máximo." :
            !present ? "Portadora candidata sin separación suficiente del ruido calibrado." :
            !dominant ? "Predominancia insuficiente dentro del canal." : "Tono identificado con calibración.";
        return new(Mode, original, new(adjusted0, adjusted1, present), candidate == 1 ? Threshold1 : Threshold0,
            Noise0, Noise1, fixedBit, Threshold0, Threshold1, candidate, bit, reason, Block0, Block1);
    }
}
