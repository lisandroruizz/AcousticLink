using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

internal sealed record DetectorWindowTrace(DetectionMode Mode, string? Fallback, double? Threshold0, double? Threshold1,
    double Factor0, double Factor1, bool Blocked0, bool Blocked1);

internal sealed record ChannelDetectorTrace(DetectorWindowTrace Central, DetectorWindowTrace Full, string? Observed,
    double Frequency0, double Frequency1, double MinimumRatio, double MinimumDurationMs,
    double? FixedBfskMinimumRms, double? BfskMinimumToneFraction);

internal static class MeasurementTrace
{
    private static readonly BfskToneDetector Bfsk = new();
    private static readonly FdmToneDetector Fdm = new();

    public static DetectionMode[] ObservedModes(BfskSequenceResult? header, FdmTextChannelResult channel) =>
        (header?.Symbols ?? []).Concat(channel.Block?.Symbols ?? [])
            .Select(symbol => symbol.Detection.Adaptive?.AppliedMode ?? DetectionMode.Fixed).Distinct().Order().ToArray();

    public static ChannelDetectorTrace Channel(RecordedReceptionSettings options, int rate, bool channelA,
        BfskSequenceResult? header, FdmTextChannelResult? result)
    {
        DetectorWindowTrace Window(bool central)
        {
            var (pair, fallback) = options.Detection.DescribeWindow(rate, channelA, central);
            if (options.WavUnconfirmed) fallback = "condiciones del WAV sin confirmar";
            if (pair is { } adaptive)
                return new(adaptive.Mode, fallback, adaptive.Threshold0, adaptive.Threshold1,
                    1 / adaptive.Gain0, 1 / adaptive.Gain1, adaptive.Block0, adaptive.Block1);
            double? threshold = options.IsBfsk ? null : Fdm.MinimumToneEnergy;
            return new(DetectionMode.Fixed, fallback, threshold, threshold, 1, 1, false, false);
        }

        var observed = result is null ? [] : ObservedModes(header, result);
        var central = Window(true);
        var full = Window(false);
        return new(central, full, observed.Length == 0 ? null : string.Join("|", observed),
            channelA ? FdmToneMixer.ChannelABit0Frequency : FdmToneMixer.ChannelBBit0Frequency,
            channelA ? FdmToneMixer.ChannelABit1Frequency : FdmToneMixer.ChannelBBit1Frequency,
            options.IsBfsk ? Bfsk.MinimumEnergyRatio : Fdm.MinimumEnergyRatio,
            1000 * (options.IsBfsk ? Bfsk.MinimumDurationSeconds : Fdm.MinimumDurationSeconds),
            options.IsBfsk && (central.Mode == DetectionMode.Fixed || full.Mode == DetectionMode.Fixed) ? Bfsk.MinimumRms : null,
            options.IsBfsk ? Bfsk.MinimumToneFraction : null);
    }

    public static readonly string[] Columns = [
        "preset_solicitado", "origen_grabacion", "perfil_temporal", "simbolo_ms", "ventana_central_pct", "ventana_central_ms",
        "criterio_sincronizacion", "detector_solicitado", "detector_observado", "calibracion_candidata_id", "calibracion_aplicada_id",
        "calibracion_origen", "portadora_0_hz", "portadora_1_hz", "predominancia_minima", "duracion_minima_detector_ms",
        "bfsk_rms_minimo_fijo", "bfsk_fraccion_tonal_minima",
        .. WindowColumns("central"), .. WindowColumns("simbolo")
    ];

    private static IEnumerable<string> WindowColumns(string window) =>
        new[] { "detector_efectivo", "motivo_respaldo", "umbral_0", "umbral_1", "compensacion_0", "compensacion_1",
            "bloqueo_0", "bloqueo_1" }.Select(field => $"{window}_{field}");

    public static object?[] Values(RecordedReceptionSettings options, int rate, bool? channelA,
        BfskSequenceResult? header = null, FdmTextChannelResult? result = null)
    {
        var settings = options.Detection;
        var trace = channelA is bool a ? Channel(options, rate, a, header, result) : null;
        var candidate = settings.Mode == DetectionMode.Fixed ? null : settings.Profile;
        var used = trace is not null && (trace.Central.Mode != DetectionMode.Fixed || trace.Full.Mode != DetectionMode.Fixed);
        return [
            options.RequestedPreset, settings.ReceptionOrigin, settings.Timing.Profile,
            1000 * settings.Timing.SymbolSeconds, (int)settings.CentralWindow, settings.Timing.WindowMilliseconds(settings.CentralWindow),
            options.IsBfsk ? "BFSK" : options.Criterion.ToString(), settings.Mode, trace?.Observed,
            candidate?.Id ?? options.UnconfirmedCalibrationId, used ? candidate?.Id : null,
            candidate?.Origin ?? (options.WavUnconfirmed ? CalibrationOrigin.Wav : null),
            trace?.Frequency0, trace?.Frequency1, trace?.MinimumRatio, trace?.MinimumDurationMs,
            trace?.FixedBfskMinimumRms, trace?.BfskMinimumToneFraction,
            .. WindowValues(trace?.Central), .. WindowValues(trace?.Full)
        ];
    }

    private static object?[] WindowValues(DetectorWindowTrace? window) => [
        window?.Mode, window?.Fallback, window?.Threshold0, window?.Threshold1,
        window?.Factor0, window?.Factor1, window?.Blocked0, window?.Blocked1
    ];
}
