using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

internal static class BfskExperimentMeasurement
{
    internal static FdmChannelExperiment Evaluate(ReadOnlySpan<float> samples, int rate, string expected,
        string channel, FdmTextChannelFrame frame, BfskTextReceiveResult result, bool hamming, bool recover,
        CancellationToken token, BfskToneDetector? detector = null)
        => Evaluate(samples, rate, expected, channel, frame, result.Channel, result.Synchronization.DataStartSeconds,
            hamming, recover, token, detector);

    internal static FdmChannelExperiment Evaluate(ReadOnlySpan<float> samples, int rate, string expected, string channel,
        FdmTextChannelFrame frame, FdmTextChannelResult reception, double? dataStart, bool hamming, bool recover,
        CancellationToken token, BfskToneDetector? detector)
    {
        string raw = "";
        if (reception.HeaderValid && dataStart is double start)
        {
            int limit = FdmExperimentAnalyzer.ObservedBlockLimit(reception, hamming, frame.EncodedBlockBitCount);
            if (reception.Block is { } observed)
                raw = observed.Bits[..Math.Min(observed.Symbols.Count, limit)];
            else
            {
                double origin = start * rate, step = BfskSequenceDecoder.BitDurationSeconds * rate;
                int count = 0;
                while (count < limit && Math.Round(origin + (count + 1) * step) <= samples.Length) count++;
                if (count > 0)
                    raw = new BfskSequenceDecoder(detector).DecodeMessageBlock(samples, rate, start, count, token).Bits;
            }
        }
        return FdmExperimentAnalyzer.Evaluate(channel, expected, frame, raw, reception, hamming, token, recover);
    }
}
