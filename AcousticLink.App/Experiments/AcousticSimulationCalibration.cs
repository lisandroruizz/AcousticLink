using System.Diagnostics;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public sealed record AcousticSimulationCalibration(AcousticCalibrationProfile Profile,
    int NoiseSeed, int ToneSeed, double EnvironmentalNoiseRms, TimeSpan Elapsed)
{
    private const double NoiseObservationSeconds = 4;
    private const int NoiseSeedMask = unchecked((int)0xA511E9B3);
    private const int ToneSeedMask = 0x63D83595;

    internal static AcousticSimulationCalibration Create(AcousticSimulationRequest request, int rate,
        AcousticChannelConfiguration evaluationChannel, AcousticChannelMetrics evaluation, CancellationToken token)
    {
        long started = Stopwatch.GetTimestamp();
        var environment = request.CalibrationChannel ?? evaluationChannel;
        // Solo el generador conoce la potencia ideal que fija el SNR. Al estimador y al receptor
        // llegan muestras observadas y el perfil inferido de esas muestras, respectivamente.
        double rms = environment.NoiseKind == AcousticNoiseKind.None ? 0 :
            environment.NoiseLevel == AcousticNoiseLevel.FixedRms ? environment.FixedNoiseRms :
            Math.Sqrt(evaluation.SignalPower * Math.Pow(10, -environment.TargetSnrDb / 10));
        var calibrationChannel = environment with
        { Impulses = environment.Impulses is { Placement: AcousticImpulsePlacement.Random } random ? random : null };
        int noiseSeed = request.Seed ^ NoiseSeedMask;
        int toneSeed = request.Seed ^ ToneSeedMask;
        var simulator = new AcousticChannelSimulator();
        var ambient = simulator.Apply(new float[(int)(rate * NoiseObservationSeconds)], rate,
            calibrationChannel with { LeadingMs = 0, OffsetMs = 0, TrailingMs = 0, Reflections = [] },
            noiseSeed, headerSamples: null, background: null, token: token, environmentalNoiseRms: rms);
        var mode = request.Mode == ExperimentMode.Fdm ? CalibrationMode.Fdm : CalibrationMode.Bfsk;
        var profile = AdaptiveCalibration.MeasureNoise(ambient.Samples, rate, mode, CalibrationOrigin.Simulation,
            token: token, centralWindow: request.CentralWindow, transmissionProfile: request.TransmissionProfile);
        var tones = simulator.Apply(AcousticCalibration.Generate(mode, request.TransmissionProfile), rate, calibrationChannel with {
            LeadingMs = Math.Max(environment.LeadingMs, 200),
            TrailingMs = Math.Max(environment.TrailingMs, 200)
        }, toneSeed, headerSamples: null, background: null, token: token, environmentalNoiseRms: rms);
        profile = AdaptiveCalibration.MeasureTones(profile, tones.Samples, rate, token);
        return new(profile, noiseSeed, toneSeed, rms, Stopwatch.GetElapsedTime(started));
    }
}
