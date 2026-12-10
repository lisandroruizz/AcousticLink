using AcousticLink.App.Experiments;
using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Visualization;

public sealed record ReceptionDiagnosis(string Summary, string Evidence, string Configuration, string Recommendation)
{
    public static ReceptionDiagnosis Describe(FdmTextReceiveResult result, bool singleChannel, int sampleRate,
        int sampleCount, float? peak, DetectionSettings? settings, bool final = true, bool wavUnconfirmed = false,
        RecordedReceptionSettings? options = null)
    {
        var sync = result.Synchronization;
        var acquisition = sync.SearchDiagnostics?.Acquisition;
        bool silence = sampleCount > 0 && peak == 0;
        var a = result.ChannelA;
        var channels = singleChannel ? new[] { a } : [a, result.ChannelB];
        int valid = channels.Count(Validated);
        int headers = channels.Count(c => c.HeaderValid);
        var labels = channels.Select(c => ChannelStatus(c, final)).ToArray();
        bool partial = !singleChannel && (valid == 1 || headers == 1);
        string outcome = valid == channels.Length ? "Recepción validada"
            : partial ? "Recepción FDM parcial"
            : sync.IsAmbiguous ? "Ambigüedad temporal"
            : !final ? "Recepción en curso"
            : sampleCount == 0 ? "Sin muestras para analizar"
            : silence ? "No se observó señal útil"
            : headers == 0 ? "Sin cabecera validada" : "Recepción sin validar";
        string summary = $"{outcome} · A: {labels[0]}" + (singleChannel ? "" : $" · B: {labels[1]}");

        var evidence = new List<string>();
        if (silence) evidence.Add("Todas las muestras de la observación tienen amplitud cero.");
        if (sync.IsAmbiguous) evidence.Add("La búsqueda encontró varios orígenes temporales candidatos.");
        if (sync.SearchDiagnostics is { } search)
            evidence.Add($"Búsqueda · {search.EvaluatedPositions} posiciones evaluadas · {search.PositionsWithExactMarker} con marcador exacto · {search.AcceptedChannelHeaders} cabeceras aceptadas.");
        AddChannelEvidence("A", a, sync.ChannelA?.Header, acquisition?.PeakA, sampleRate, evidence);
        if (!singleChannel)
            AddChannelEvidence("B", result.ChannelB, sync.ChannelB?.Header, acquisition?.PeakB, sampleRate, evidence);
        if (final && sampleCount > 0 && !silence && headers == 0 && !sync.IsAmbiguous)
            evidence.Add("La evidencia es insuficiente para determinar una causa única del fallo de sincronización.");

        var advice = new List<string>();
        var timing = settings?.Timing ?? TransmissionTiming.For(sync.TransmissionProfile);
        string mode = singleChannel ? "BFSK" : $"FDM · {FdmSynchronizationPresentation.CriterionLabel(sync.Criterion)}";
        bool hamming = options?.Hamming ?? a.UsesHamming;
        bool erasures = options?.RecoverErasures ?? a.ErasureRecoveryEnabled;
        string configuration = $"{mode} · {timing.Label} · {sampleRate:N0} Hz · Hamming {(hamming ? "activo" : "inactivo")}";
        if (hamming) configuration += $" · recuperación de borrados {(erasures ? "activa" : "inactiva")}";
        if (settings is not null)
        {
            configuration += $"\nSolicitud · {DetectorModeLabel(settings.Mode)} · ventana central {timing.WindowMilliseconds(settings.CentralWindow)} ms ({(int)settings.CentralWindow} %)" +
                $"\nAplicación por compatibilidad · {(wavUnconfirmed ? "Fijo · WAV sin confirmar" : settings.Status(sampleRate, singleChannel))}";
            if (options?.RequestedPreset is { } preset) configuration += $"\nPreset del Receptor · {preset}";
            configuration += $"\nOrigen del audio · {settings.ReceptionOrigin}";
            if (settings.Mode != DetectionMode.Fixed && (settings.Profile?.Id ?? options?.UnconfirmedCalibrationId) is Guid profileId)
                configuration += $" · perfil de calibración candidato {profileId}";
            if (wavUnconfirmed)
                advice.Add("Confirmá que el WAV comparte las condiciones del perfil o medí una referencia compatible.");
            else if (settings.CalibrationIssue(sampleRate, singleChannel) is { } issue)
                advice.Add($"Podés revisar o volver a medir la calibración ({issue}).");
        }
        else
            configuration += "\nLa configuración solicitada del detector no está registrada para este resultado.";

        if (final)
        {
            if (sampleCount == 0) advice.Add("Seleccioná una grabación con muestras para analizarla.");
            else if (silence) advice.Add("Comprobá la entrada, la salida y el volumen antes de repetir.");
            else if (sampleCount > 0 && headers == 0 && !sync.IsAmbiguous)
            {
                if (!singleChannel && sync.Criterion != FdmSynchronizationCriterion.Advanced)
                    advice.Add("Podés probar la sincronización Avanzada. Confirmá modalidad, duración de símbolo y Hamming en ambos equipos.");
                else
                    advice.Add("Confirmá modalidad, duración de símbolo y Hamming en ambos equipos. Conservá el audio para revisar la cabecera.");
            }
            if (sync.IsAmbiguous)
                advice.Add("Probá analizar un tramo con una sola emisión.");
            if (sampleCount > 0 && channels.Any(c => c.State == FdmTextReceiveState.Truncated))
                advice.Add("Probá una captura más larga que incluya la trama completa.");
            if (channels.Any(c => c.State is FdmTextReceiveState.InconclusiveBits or FdmTextReceiveState.InconclusiveLength))
            {
                string recommendation = a.UsesHamming ? "Podés probar otra ventana central."
                    : "Podés probar otra ventana central o activar Hamming en ambos equipos.";
                if (!singleChannel && timing.Profile == TransmissionProfile.Standard)
                    recommendation += " Si probás Robusto, seleccionalo en ambos equipos.";
                advice.Add(recommendation);
            }
            if (channels.Any(c => c.CrcValid == false))
                advice.Add("Confirmá modalidad, duración de símbolo y Hamming en ambos equipos. Podés repetir la transmisión y conservar la captura para revisar el bloque.");
            if (partial) advice.Add("Inspeccioná el canal que no validó por separado.");
            if (!silence && (HasEnergyShortfall(a, acquisition?.PeakA) ||
                !singleChannel && HasEnergyShortfall(result.ChannelB, acquisition?.PeakB)))
                advice.Add(singleChannel ? "Podés comprobar volumen, dispositivos o distancia."
                    : "Podés comprobar volumen, dispositivos o distancia, o probar un perfil de amplitud reforzado en el emisor.");
        }
        return new(summary, string.Join("\n", evidence), configuration, string.Join("\n", advice));
    }

    private static bool Validated(FdmTextChannelResult channel) =>
        channel.State == FdmTextReceiveState.Valid && channel.CrcValid == true;

    private static string ChannelStatus(FdmTextChannelResult channel, bool final) => channel.State switch
    {
        FdmTextReceiveState.Valid when Validated(channel) => "validado por CRC",
        FdmTextReceiveState.CrcIncorrect => "CRC inválido",
        FdmTextReceiveState.InvalidUtf8 => "texto UTF-8 inválido",
        FdmTextReceiveState.AmbiguousSynchronization => "inicio ambiguo",
        FdmTextReceiveState.InvalidLength => "longitud inválida",
        FdmTextReceiveState.InconclusiveLength => "símbolos inconclusos en la longitud",
        FdmTextReceiveState.InconclusiveBits => "bloque con símbolos inconclusos",
        FdmTextReceiveState.Truncated when !final => channel.HeaderValid ? "esperando más símbolos" : "buscando cabecera",
        FdmTextReceiveState.Truncated => channel.HeaderValid ? "trama incompleta" : "captura insuficiente para la cabecera",
        _ => final ? "cabecera sin validar" : "buscando cabecera"
    };

    private static string DetectorModeLabel(DetectionMode mode) => mode switch
    {
        DetectionMode.AdaptiveFull => "adaptativo completo",
        DetectionMode.AdaptiveNoise => "adaptativo de ruido",
        _ => "fijo"
    };

    private static bool HasEnergyShortfall(FdmTextChannelResult channel, FdmCorrelationPosition? peak) =>
        channel.Block?.Symbols.Any(s => s.Detection.Bit is null && s.Detection.Evidence.EnergyAccepted == false) == true ||
        !channel.HeaderValid && peak is { } observed && observed.Preamble.ValidCount < BfskFrameBuilder.Preamble.Length;

    private static void AddChannelEvidence(string name, FdmTextChannelResult channel, BfskSequenceResult? header,
        FdmCorrelationPosition? peak, int sampleRate, List<string> evidence)
    {
        if (!channel.HeaderValid && peak is not null)
        {
            bool wrongMarkerBit = peak.MarkerBits.Zip(BfskFrameBuilder.StartMarker)
                .Any(bits => bits.First != '?' && bits.First != bits.Second);
            string marker = wrongMarkerBit ? "marcador incorrecto" : peak.MarkerBits.Contains('?')
                ? "marcador inconcluso" : "marcador exacto";
            string preamble = peak.ContraryPreambleBits == 0 ? $"{peak.PreambleErasures} símbolos inconclusos"
                : $"preámbulo incompatible, {peak.ContraryPreambleBits} símbolos contrarios";
            evidence.Add($"Canal {name} · mejor sondeo grueso a {1000d * peak.StartSample / sampleRate:0.###} ms · " +
                $"presencia energética {peak.Preamble.ValidCount}/{BfskFrameBuilder.Preamble.Length} · {preamble} · {marker} ({peak.MarkerBits}).");
        }
        if (channel.Block is { InconclusiveCount: > 0 } payload)
        {
            int weak = payload.Symbols.Count(s => s.Detection.Bit is null && s.Detection.Evidence.EnergyAccepted == false);
            int ambiguous = payload.Symbols.Count(s => s.Detection.Bit is null && s.Detection.Evidence.EnergyAccepted == true);
            evidence.Add($"Canal {name} · {payload.InconclusiveCount}/{payload.Symbols.Count} símbolos inconclusos en el bloque observado · " +
                $"{weak} sin presencia energética suficiente · {ambiguous} sin predominancia suficiente.");
        }
        var observed = MeasurementTrace.ObservedModes(header, channel);
        if (observed.Length > 0)
            evidence.Add($"Canal {name} · detector observado en las decisiones disponibles: {string.Join(", ", observed.Select(DetectorModeLabel))}.");
    }
}
