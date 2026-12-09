using AcousticLink.App.Signals;

namespace AcousticLink.App.Visualization;

internal static class FdmSynchronizationPresentation
{
    public static string CriterionLabel(FdmSynchronizationCriterion criterion) => criterion switch
    {
        FdmSynchronizationCriterion.Advanced => "Avanzado por correlación",
        FdmSynchronizationCriterion.Soft => "Blando · experimental",
        _ => "Referencia"
    };

    public static string SearchLabel(FdmAcquisitionDiagnostics search, int rate)
    {
        string span = search.FirstRegionStartSample is int first && search.LastRegionEndSample is int last
            ? $" · primera/última celda {first * 1000d / rate:0.###}–{last * 1000d / rate:0.###} ms" : "";
        return $"{search.CoarsePositions} sondeos gruesos · {search.IntermediatePositions} intermedios · " +
            $"{search.RefinedRegions} regiones · {search.FinePositions} posiciones finas{span}";
    }

    public static string ChannelLabel(FdmAcquisitionDiagnostics search, bool channelA, int rate)
    {
        var selected = channelA ? search.SelectedA : search.SelectedB;
        var evidence = selected ?? (channelA ? search.PeakA : search.PeakB);
        if (evidence is null) return "Sin preámbulo con evidencia energética.";
        string label = selected is null ? "Mejor sondeo grueso" : "Posición seleccionada";
        return $"{label} {evidence.StartSample * 1000d / rate:0.###} ms · correlación {evidence.Preamble.Score:+0.000;-0.000;0.000} · " +
            $"cobertura energética {evidence.Preamble.ValidCount}/{BfskFrameBuilder.Preamble.Length} · marcador {evidence.MarkerBits} · " +
            $"borrados {evidence.PreambleErasures} · contrarios {evidence.ContraryPreambleBits}";
    }
}
