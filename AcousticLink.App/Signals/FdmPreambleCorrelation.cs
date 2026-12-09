namespace AcousticLink.App.Signals;

public readonly record struct FdmPreambleCorrelation(double Score, int ValidCount, int FavorableCount, int ContraryCount)
{
    public double Coverage => ValidCount / (double)BfskFrameBuilder.Preamble.Length;
    public double? ConditionalScore => ValidCount == 0 ? null : Score / Coverage;

    public static FdmPreambleCorrelation Measure(ReadOnlySpan<SymbolEvidence> evidence)
    {
        string preamble = BfskFrameBuilder.Preamble;
        if (evidence.Length != preamble.Length)
            throw new ArgumentException("Se requiere una observación por símbolo del preámbulo.", nameof(evidence));

        double sum = 0;
        int valid = 0, favorable = 0, contrary = 0;
        for (int i = 0; i < evidence.Length; i++)
        {
            if (evidence[i].EnergyAccepted != true || evidence[i].Contrast is not double contrast ||
                Math.Max(evidence[i].Energy0, evidence[i].Energy1) <= 0) continue;
            double support = preamble[i] == '1' ? contrast : -contrast;
            valid++;
            if (support > 0) favorable++;
            if (support < 0) contrary++;
            sum += support;
        }
        return new(sum / preamble.Length, valid, favorable, contrary);
    }
}

public sealed record FdmCorrelationPosition(int StartSample, FdmPreambleCorrelation Preamble,
    int PreambleErasures, int ContraryPreambleBits, string MarkerBits);

public sealed record FdmAcquisitionDiagnostics(int SampleRate, int CoarsePositions, int IntermediatePositions,
    int RefinedRegions, int FinePositions, int LocalMaximaA, int LocalMaximaB, int DetectorWindows,
    int? FirstRegionStartSample, int? LastRegionEndSample, FdmCorrelationPosition? PeakA, FdmCorrelationPosition? PeakB,
    FdmCorrelationPosition? SelectedA, FdmCorrelationPosition? SelectedB);
