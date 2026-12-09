using AcousticLink.App.Protocol;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

internal static class BfskExperimentMeasurement
{
    internal static FdmChannelExperiment Evaluate(ReadOnlySpan<float> samples, int rate, string expected,
        string channel, FdmTextChannelFrame frame, BfskTextReceiveResult result, bool hamming, bool recover,
        CancellationToken token, BfskToneDetector? detector = null)
    {
        string raw = "";
        if (result.Channel.HeaderValid && result.Synchronization.DataStartSeconds is double start)
        {
            int available = (int)Math.Floor((samples.Length - start * rate + 0.000001) /
                (BfskSequenceDecoder.BitDurationSeconds * rate));
            int count = Math.Clamp(available, 0, frame.EncodedBlockBitCount);
            if (count > 0)
                raw = new BfskSequenceDecoder(detector).DecodeMessageBlock(samples, rate, start, count, token).Bits;
        }
        return FdmExperimentAnalyzer.Evaluate(channel, expected, frame, raw, result.Channel, hamming, token, recover);
    }
}
