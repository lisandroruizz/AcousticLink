using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AcousticLink.App.Audio;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public static class AcousticSimulationExport
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static void SaveWav(string path, float[] samples, int sampleRate,
        TransmissionProfile transmissionProfile = TransmissionProfile.Standard)
    {
        ArgumentNullException.ThrowIfNull(samples);
        int limit = TransmissionTiming.For(transmissionProfile).BufferSeconds;
        if (sampleRate is < 8000 or > 192000 || samples.Length == 0 ||
            samples.Length > sampleRate * limit || samples.Any(s => !float.IsFinite(s)))
            throw new ArgumentException($"El WAV requiere muestras finitas y hasta {limit} s a 8–192 kHz.");
        // El escritor existente usa float32 mono. Preserva incluso valores fuera de ±1.
        new CapturedAudio(samples, sampleRate, limit).SaveWav(path);
    }

    public static void SaveConfiguration(string path, AcousticSimulationRequest request) =>
        File.WriteAllText(path, ConfigurationJson(request), new UTF8Encoding(false));

    public static AcousticSimulationRequest LoadConfiguration(string path, AcousticNoiseRecording? background = null)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 65536) throw new InvalidDataException("El JSON de configuración supera 64 KiB.");
        var config = JsonSerializer.Deserialize<Configuration>(file, JsonOptions)
            ?? throw new InvalidDataException("Falta la configuración.");
        if (config.Schema != SchemaVersion || config.Algorithm != AcousticChannelSimulator.Version ||
            config.SampleRate != FdmBitstreamGenerator.SampleRate ||
            config.SymbolSeconds is not (TransmissionTiming.StandardSymbolSeconds or 2 * TransmissionTiming.StandardSymbolSeconds))
            throw new InvalidDataException("Versión, frecuencia de muestreo o duración de símbolo incompatible.");
        var transmissionProfile = config.SymbolSeconds == TransmissionTiming.StandardSymbolSeconds
            ? TransmissionProfile.Standard : TransmissionProfile.Robust;
        if (config.Channel is null || string.IsNullOrWhiteSpace(config.Scenario) || !Enum.IsDefined(config.Mode) ||
            config.RecoverErasures && !config.Hamming ||
            config.Mode == ExperimentMode.Bfsk && transmissionProfile != TransmissionProfile.Standard ||
            !AcousticSimulationExperiment.ValidCriteria(config.Mode, config.StrictFdm, config.SoftFdm, config.AdvancedFdm) ||
            !AcousticSimulationExperiment.ValidCalibrationOptions(config.DetectionMode, config.Channel, config.CalibrationChannel) ||
            config.CentralWindow is { } centralWindow && !Enum.IsDefined(centralWindow) ||
            config.AlternatingControl && (config.Mode != ExperimentMode.Fdm || !config.NoTransmissionSeconds.HasValue) ||
            config.NoTransmissionSeconds is double seconds && (!double.IsFinite(seconds) || seconds is < 0.1 or > 30))
            throw new InvalidDataException("Parámetros de transmisión incompatibles.");
        config.Channel.Validate(config.SampleRate);
        config.CalibrationChannel?.Validate(config.SampleRate);
        if (config.Channel.NoiseKind != AcousticNoiseKind.Wav) background = null;
        if (DescribeBackground(background) != config.Background || (config.Channel.NoiseKind == AcousticNoiseKind.Wav) != (background is not null))
            throw new InvalidDataException("El WAV seleccionado debe coincidir con el SHA-256 y el formato de la configuración.");
        if (config.NoTransmissionSeconds is null)
        {
            if (config.Mode == ExperimentMode.Fdm)
                _ = new FdmTextFrameBuilder().Build(config.MessageA, config.MessageB, config.Hamming);
            else
                _ = new BfskTextModem().Build(config.MessageA, config.Hamming);
        }
        if (config.Mode == ExperimentMode.Fdm) _ = FdmAmplitudeProfiles.Get(config.Profile);
        return new(config.Scenario, config.Mode, config.MessageA, config.MessageB, config.Hamming,
            config.RecoverErasures, config.Profile, config.Channel, config.Seed)
        { StrictFdm = config.StrictFdm, SoftFdm = config.SoftFdm, AdvancedFdm = config.AdvancedFdm,
            Background = background, NoTransmissionSeconds = config.NoTransmissionSeconds,
            AlternatingControl = config.AlternatingControl, DetectionMode = config.DetectionMode,
            CalibrationChannel = config.CalibrationChannel, CentralWindow = config.CentralWindow ?? SymbolWindow.Central60,
            TransmissionProfile = transmissionProfile };
    }

    public static void SaveCsv(string path, AcousticSimulationSeries series)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        var header = new[] {
            "fuente", "esquema", "algoritmo", "tipo_fila", "id", "grupo", "escenario", "modalidad", "semilla",
            "perfil_fdm", "hamming", "recupera_borrados", "estricto_fdm", "tasa_hz", "simbolo_s", "configuracion_json",
            "canal", "texto_ref", "texto_rx", "estado", "diagnostico", "sincronizado", "inicio_s",
            "borrados_preambulo", "crc", "valido", "coincide", "ambiguo", "posiciones_evaluadas", "marcadores_exactos",
            "posiciones_aceptadas", "cabeceras_aceptadas", "canales_exceso_borrados",
            "segundos_original", "segundos_observado", "rms_original", "rms_observado", "pico_original",
            "potencia_senal", "potencia_ruido", "rms_senal", "rms_ruido", "snr_objetivo_db", "snr_digital_db", "ventana_inicio", "ventana_muestras",
            "inicio_wav_ruido", "inicio_impulsos_muestras", "muestras_recortadas", "porcentaje_recortado", "pico_pre", "pico_post",
            "sindromes", "inversiones", "borrados_recuperados",
            "n", "sincronizados_a", "sincronizados_b", "validos_a", "validos_b", "ambos_validos", "al_menos_un_valido",
            "proporcion_sinc_a", "proporcion_sinc_b", "proporcion_validos_a", "proporcion_validos_b",
            "proporcion_ambos", "proporcion_al_menos_uno"
        }.Concat(BitColumns("pre")).Concat(BitColumns("post")).ToArray();
        bool adaptive = series.Trials.Any(t => t.Calibration is not null);
        bool extended = adaptive || series.Trials.Any(t => t.Request.AdvancedFdm);
        if (extended)
            header = [.. header, "criterio_fdm", "receptor_ms", "receptor_bytes", "posiciones_gruesas", "posiciones_intermedias",
                "regiones_refinadas", "posiciones_finas", "ventanas_detector", "maximos_locales", "region_primera_muestra",
                "region_ultima_muestra", "pico_muestra", "pico_correlacion", "pico_cobertura", "pico_marcador", "pico_borrados",
                "pico_contrarios", "correlacion_seleccionada", "cobertura_energetica_seleccionada", "marcador_seleccionado",
                "alternativa_anterior_muestra", "alternativa_anterior_estado", "alternativa_anterior_crc", "alternativa_anterior_seleccionada"];
        if (adaptive)
            header = [.. header, "detector", "detector_estado", "calibracion_ms", "calibracion_rms_generado",
                "calibracion_semilla_ruido", "calibracion_semilla_tonos", "calibracion_portadoras_json"];
        header = [.. header, .. MeasurementTrace.Columns];
        writer.WriteLine(string.Join(",", header));

        int index = 0;
        foreach (var group in series.Groups)
        {
            var members = series.Trials.Skip(index).Take(group.Count).ToArray();
            index += group.Count;
            foreach (var trial in members)
            {
                var options = TraceOptions(trial.Request, trial.Calibration?.Profile);
                foreach (var channel in trial.Channels)
                {
                    var row = Common("canal", trial.Id, group.Label, trial.Request, trial.SampleRate);
                    var m = trial.Channel;
                    var rx = channel.Reception;
                    var measurement = channel.Measurement;
                    row["canal"] = channel.Name;
                    row["texto_ref"] = CsvText.Safe(measurement?.ExpectedMessage);
                    row["texto_rx"] = CsvText.Safe(rx.Text);
                    row["estado"] = rx.State;
                    row["diagnostico"] = CsvText.Safe(measurement?.Diagnostic ?? rx.Reason);
                    row["sincronizado"] = rx.HeaderValid;
                    row["inicio_s"] = channel.StartSeconds;
                    row["borrados_preambulo"] = channel.PreambleErasures;
                    row["crc"] = rx.CrcValid;
                    row["valido"] = channel.Valid;
                    row["coincide"] = channel.MatchesReference;
                    row["ambiguo"] = trial.Request.Mode == ExperimentMode.Fdm ? trial.Ambiguous : null;
                    row["posiciones_evaluadas"] = trial.HeaderSearch?.EvaluatedPositions;
                    row["marcadores_exactos"] = trial.ExactMarkerPositions;
                    row["posiciones_aceptadas"] = trial.AcceptedPositions;
                    row["cabeceras_aceptadas"] = trial.HeaderSearch?.AcceptedChannelHeaders;
                    row["canales_exceso_borrados"] = trial.HeaderSearch?.ChannelsOverErasureLimit;
                    if (adaptive)
                    {
                        row["detector"] = trial.Request.DetectionMode;
                        row["detector_estado"] = trial.DetectionStatus;
                        if (trial.Calibration is { } calibration)
                        {
                            row["calibracion_ms"] = calibration.Elapsed.TotalMilliseconds;
                            row["calibracion_rms_generado"] = calibration.EnvironmentalNoiseRms;
                            row["calibracion_semilla_ruido"] = calibration.NoiseSeed;
                            row["calibracion_semilla_tonos"] = calibration.ToneSeed;
                            row["calibracion_portadoras_json"] = JsonSerializer.Serialize(calibration.Profile.Carriers, JsonOptions);
                        }
                    }
                    if (extended)
                    {
                        row["criterio_fdm"] = trial.Request.Mode == ExperimentMode.Fdm ? trial.Request.FdmCriterion : null;
                        row["receptor_ms"] = trial.ReceiverElapsed.TotalMilliseconds;
                        row["receptor_bytes"] = trial.ReceiverAllocatedBytes;
                        row["alternativa_anterior_muestra"] = rx.EarlierBlockAttempt?.StartSample;
                        row["alternativa_anterior_estado"] = rx.EarlierBlockAttempt?.State;
                        row["alternativa_anterior_crc"] = rx.EarlierBlockAttempt?.CrcValid;
                        row["alternativa_anterior_seleccionada"] = rx.EarlierBlockAttempt?.Selected;
                        if (trial.HeaderSearch?.Acquisition is { } acquisition)
                        {
                            bool a = channel.Name == "A";
                            var peak = a ? acquisition.PeakA : acquisition.PeakB;
                            var selected = a ? acquisition.SelectedA : acquisition.SelectedB;
                            row["posiciones_gruesas"] = acquisition.CoarsePositions;
                            row["posiciones_intermedias"] = acquisition.IntermediatePositions;
                            row["regiones_refinadas"] = acquisition.RefinedRegions;
                            row["posiciones_finas"] = acquisition.FinePositions;
                            row["ventanas_detector"] = acquisition.DetectorWindows;
                            row["maximos_locales"] = a ? acquisition.LocalMaximaA : acquisition.LocalMaximaB;
                            row["region_primera_muestra"] = acquisition.FirstRegionStartSample;
                            row["region_ultima_muestra"] = acquisition.LastRegionEndSample;
                            row["pico_muestra"] = peak?.StartSample;
                            row["pico_correlacion"] = peak?.Preamble.Score;
                            row["pico_cobertura"] = peak?.Preamble.Coverage;
                            row["pico_marcador"] = peak?.MarkerBits;
                            row["pico_borrados"] = peak?.PreambleErasures;
                            row["pico_contrarios"] = peak?.ContraryPreambleBits;
                            row["correlacion_seleccionada"] = selected?.Preamble.Score;
                            row["cobertura_energetica_seleccionada"] = selected?.Preamble.Coverage;
                            row["marcador_seleccionado"] = selected?.MarkerBits;
                        }
                    }
                    row["segundos_original"] = m.OriginalSeconds;
                    row["segundos_observado"] = m.ObservedSeconds;
                    row["rms_original"] = m.OriginalRms;
                    row["rms_observado"] = m.ObservedRms;
                    row["pico_original"] = m.OriginalPeak;
                    row["potencia_senal"] = m.SignalPower;
                    row["potencia_ruido"] = m.NoisePower;
                    row["rms_senal"] = m.SignalRms;
                    row["rms_ruido"] = m.NoiseRms;
                    row["snr_digital_db"] = m.ActualSnrDb;
                    row["ventana_inicio"] = m.ReferenceStartSample;
                    row["ventana_muestras"] = m.ReferenceSamples;
                    row["inicio_wav_ruido"] = m.BackgroundStartSample;
                    row["inicio_impulsos_muestras"] = string.Join("|", m.ImpulseStarts);
                    row["muestras_recortadas"] = m.ClippedSamples;
                    row["porcentaje_recortado"] = m.ClippedPercent;
                    row["pico_pre"] = m.PeakBeforeClip;
                    row["pico_post"] = m.PeakAfterClip;
                    row["sindromes"] = measurement?.Hamming?.NonzeroSyndromes;
                    row["inversiones"] = measurement?.Hamming?.AppliedBitFlips;
                    row["borrados_recuperados"] = measurement?.Hamming?.RecoveredErasures;
                    AddBits(row, "pre", measurement?.Before, measurement?.TransmittedReferenceBits.Length);
                    if (trial.Request.Hamming) AddBits(row, "post", measurement?.After, measurement?.OriginalReferenceBits.Length);
                    AddTrace(row, options, trial.SampleRate, channel.Name == "A", channel.Header, rx);
                    Write(row);
                }
            }

            var aggregate = Common("agregado", members[0].Id, group.Label, group.Request, members[0].SampleRate);
            if (extended && group.Request.Mode == ExperimentMode.Fdm) aggregate["criterio_fdm"] = group.Request.FdmCriterion;
            if (adaptive) aggregate["detector"] = group.Request.DetectionMode;
            aggregate["n"] = group.Count;
            aggregate["sincronizados_a"] = group.SyncedA;
            aggregate["sincronizados_b"] = group.SyncedB;
            aggregate["validos_a"] = group.ValidA;
            aggregate["validos_b"] = group.ValidB;
            aggregate["ambos_validos"] = group.BothValid;
            aggregate["al_menos_un_valido"] = group.AnyValid;
            aggregate["proporcion_sinc_a"] = group.SyncedA / (double)group.Count;
            aggregate["proporcion_sinc_b"] = group.SyncedB / (double)group.Count;
            aggregate["proporcion_validos_a"] = group.ValidA / (double)group.Count;
            aggregate["proporcion_validos_b"] = group.ValidB / (double)group.Count;
            aggregate["proporcion_ambos"] = group.BothValid / (double)group.Count;
            aggregate["proporcion_al_menos_uno"] = group.AnyValid / (double)group.Count;
            AddTotals(aggregate, "pre", group.Before);
            if (group.Request.Hamming) AddTotals(aggregate, "post", group.After);
            AddTrace(aggregate, TraceOptions(group.Request, null), members[0].SampleRate, null, null, null);
            Write(aggregate);
        }

        void Write(Dictionary<string, object?> row) =>
            writer.WriteLine(string.Join(",", header.Select(key => Cell(row.GetValueOrDefault(key)))));
    }

    private static RecordedReceptionSettings TraceOptions(AcousticSimulationRequest request, AcousticCalibrationProfile? profile) =>
        new(request.Mode == ExperimentMode.Bfsk, request.FdmCriterion, new DetectionSettings(request.DetectionMode, profile,
            CalibrationOrigin.Simulation, centralWindow: request.CentralWindow, transmissionProfile: request.TransmissionProfile),
            request.Hamming, request.RecoverErasures, RequestedPreset: request.RequestedPreset);

    private static void AddTrace(Dictionary<string, object?> row, RecordedReceptionSettings options, int rate, bool? channelA,
        BfskSequenceResult? header, FdmTextChannelResult? result)
    {
        foreach (var (key, value) in MeasurementTrace.Columns.Zip(MeasurementTrace.Values(options, rate, channelA, header, result)))
            row[key] = value is string description ? CsvText.Safe(description) : value;
    }

    private static string[] BitColumns(string prefix) =>
        new[] { "comparados", "errores", "esperados_alineados", "esperados_totales", "sin_ber",
            "inconclusos", "faltantes", "ber", "cobertura_alineada", "cobertura_global" }
        .Select(column => prefix + "_" + column).ToArray();

    private static Dictionary<string, object?> Common(string kind, string id, string group, AcousticSimulationRequest r, int rate) =>
        new() {
            ["fuente"] = AcousticSimulationExperiment.Source, ["esquema"] = SchemaVersion,
            ["algoritmo"] = AcousticChannelSimulator.Version, ["tipo_fila"] = kind, ["id"] = id,
            ["grupo"] = CsvText.Safe(group), ["escenario"] = CsvText.Safe(r.Scenario), ["modalidad"] = r.Mode,
            ["semilla"] = r.Seed, ["perfil_fdm"] = r.Mode == ExperimentMode.Fdm ? r.Profile : null,
            ["hamming"] = r.Hamming, ["recupera_borrados"] = r.RecoverErasures,
            ["estricto_fdm"] = r.Mode == ExperimentMode.Fdm ? r.StrictFdm : null,
            ["tasa_hz"] = rate, ["simbolo_s"] = TransmissionTiming.For(r.TransmissionProfile).SymbolSeconds,
            ["snr_objetivo_db"] = r.Channel.NoiseKind != AcousticNoiseKind.None && r.Channel.NoiseLevel == AcousticNoiseLevel.TargetSnr
                ? r.Channel.TargetSnrDb : null, ["configuracion_json"] = ConfigurationJson(r)
        };

    private static void AddBits(Dictionary<string, object?> row, string prefix, BitComparison? bits, int? expected)
    {
        if (expected is not int count) return;
        AddTotals(row, prefix, new(bits?.ComparedBits ?? 0, bits?.IncorrectBits ?? 0, bits?.ExpectedCount ?? 0,
            bits?.Ber is null ? 1 : 0, count));
        row[prefix + "_inconclusos"] = bits?.InconclusiveBits;
        row[prefix + "_faltantes"] = bits?.MissingBits;
        if (bits is not null) return;
        row[prefix + "_comparados"] = row[prefix + "_errores"] = row[prefix + "_esperados_alineados"] = null;
    }

    private static void AddTotals(Dictionary<string, object?> row, string prefix, AcousticBitTotals b)
    {
        row[prefix + "_comparados"] = b.Compared;
        row[prefix + "_errores"] = b.Errors;
        row[prefix + "_esperados_alineados"] = b.Expected;
        row[prefix + "_esperados_totales"] = b.ExpectedAll;
        row[prefix + "_sin_ber"] = b.MissingBer;
        row[prefix + "_ber"] = b.Ber;
        row[prefix + "_cobertura_alineada"] = b.Coverage;
        row[prefix + "_cobertura_global"] = b.GlobalCoverage;
    }

    private static string Cell(object? value) => value switch
    {
        null => "",
        bool flag => flag ? "true" : "false",
        string text => "\"" + text.Replace("\"", "\"\"") + "\"",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()!
    };

    private static string ConfigurationJson(AcousticSimulationRequest r) =>
        JsonSerializer.Serialize(new Configuration(SchemaVersion, AcousticChannelSimulator.Version, r.Scenario,
            r.Mode, r.MessageA, r.MessageB, r.Hamming, r.RecoverErasures, r.Profile, r.StrictFdm,
            FdmBitstreamGenerator.SampleRate, TransmissionTiming.For(r.TransmissionProfile).SymbolSeconds, r.Channel, r.Seed,
            r.NoTransmissionSeconds, DescribeBackground(r.Background), r.SoftFdm, r.AdvancedFdm,
            r.AlternatingControl, r.DetectionMode, r.CalibrationChannel,
            r.CentralWindow == SymbolWindow.Central60 ? null : r.CentralWindow), JsonOptions);

    private static BackgroundFormat? DescribeBackground(AcousticNoiseRecording? recording) => recording is null ? null
        : new(recording.Sha256, recording.SampleRate, recording.InputChannels, recording.SampleCount);

    private sealed record BackgroundFormat(string Sha256, int SampleRate, int Channels, int Samples);
    private sealed record Configuration(int Schema, int Algorithm, string Scenario, ExperimentMode Mode,
        string MessageA, string MessageB, bool Hamming, bool RecoverErasures, FdmAmplitudeProfile Profile,
        bool StrictFdm, int SampleRate, double SymbolSeconds, AcousticChannelConfiguration Channel,
        int Seed, double? NoTransmissionSeconds, BackgroundFormat? Background,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SoftFdm = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AdvancedFdm = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AlternatingControl = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DetectionMode DetectionMode = DetectionMode.Fixed,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AcousticChannelConfiguration? CalibrationChannel = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SymbolWindow? CentralWindow = null);
}
