using System.Runtime.InteropServices;
namespace StagePad.Core;
public static class WavePeaks
{
    public const int EditorBins=16384;
    // Offline PCM analysis only. Never invoked on a render or UI thread.
    public static float[] Build(string pcm, int bins = 1024)
    {
        if(bins is <1 or >16384)throw new ArgumentOutOfRangeException(nameof(bins));
        using var input = File.OpenRead(pcm);
        if(input.Length%8!=0)throw new InvalidDataException("Cache PCM non valida.");
        long frames = input.Length / 8;
        if (frames == 0) return [];
        bins=(int)Math.Min(bins,frames);
        var peaks = new float[bins]; var samples = new float[32768]; long frame = 0;
        while (input.Position < input.Length)
        {
            int bytes = (int)Math.Min(samples.Length * 4L, input.Length - input.Position);
            input.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan(0, bytes / 4)));
            for (int i = 0; i < bytes / 4; i += 2, frame++)
            {
                int bin = (int)Math.Min(bins - 1L, frame * bins / frames);
                float peak = Math.Max(Math.Abs(samples[i]), Math.Abs(samples[i + 1]));
                if (float.IsFinite(peak)) peaks[bin] = Math.Max(peaks[bin], Math.Min(1, peak));
            }
        }
        return peaks;
    }
}
