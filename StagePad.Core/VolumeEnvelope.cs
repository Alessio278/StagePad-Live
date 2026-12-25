namespace StagePad.Core;

public sealed record VolumePoint(double Seconds,float Gain);
public readonly record struct GainPoint(long Frame,float Gain);

/// <summary>Non-destructive linear track automation; points compiled off the render thread.</summary>
public static class VolumeEnvelope
{
    public const int Maximum=64;
    public static void Validate(VolumePoint[]? points,double? duration=null)
    {
        if(points==null || points.Length>Maximum)throw new InvalidDataException("Massimo 64 punti volume.");
        long previous=-1;
        foreach(var p in points)
        {
            if(p==null || !double.IsFinite(p.Seconds) || p.Seconds<0 || p.Seconds>31536000 || duration.HasValue && p.Seconds>duration.Value || !float.IsFinite(p.Gain) || p.Gain is <0 or >1)
                throw new InvalidDataException("Punto volume non valido.");
            long frame=(long)Math.Round(p.Seconds*Mixer.Rate);
            if(frame<=previous)throw new InvalidDataException("I punti volume devono essere ordinati e distanziati.");
            previous=frame;
        }
    }
    // Editor anchors reflect the existing DSP: unity at the implicit start and last gain at the tail.
    public static VolumePoint[] WithEndpoints(VolumePoint[] points,double duration)
    {
        Validate(points,duration);if(duration<=0)return points;
        var result=points.ToList();long finalFrame=(long)Math.Round(duration*Mixer.Rate);
        if(result.Count>0 && Math.Round(result[0].Seconds*Mixer.Rate)==0)result[0]=result[0] with{Seconds=0};
        else result.Insert(0,new(0,1));
        if(finalFrame==0)return result.ToArray();
        if(Math.Round(result[^1].Seconds*Mixer.Rate)==finalFrame)result[^1]=result[^1] with{Seconds=duration};
        else result.Add(new(duration,result[^1].Gain));
        return result.ToArray();
    }
    // Legacy envelopes can contain 64 interior points. Omit only redundant anchors if necessary;
    // never discard meaningful automation or silently change its gain curve.
    public static VolumePoint[] FitEndpoints(VolumePoint[] points,double duration)
    {
        var result=points.ToList();
        if(result.Count>Maximum && result.Count>1 && result[^1].Seconds==duration && result[^1].Gain==result[^2].Gain)result.RemoveAt(result.Count-1);
        if(result.Count>Maximum && result.Count>1 && result[0].Seconds==0 && result[0].Gain==1)result.RemoveAt(0);
        var output=result.ToArray();Validate(output,duration);return output;
    }
    public static GainPoint[] Prepare(VolumePoint[] points)
    {
        Validate(points);if(points.Length==0)return[];
        var result=points.Select(p=>new GainPoint((long)Math.Round(p.Seconds*Mixer.Rate),p.Gain)).ToArray();
        return result[0].Frame==0?result:[new GainPoint(0,1),..result];
    }
    // The cursor moves linearly through each block and is repositioned after seeks/loops.
    public static float At(GainPoint[] points,long frame,ref int segment)
    {
        if(points.Length==0)return 1;
        segment=Math.Clamp(segment,0,points.Length-1);
        while(segment>0 && frame<points[segment].Frame)segment--;
        while(segment+1<points.Length && frame>=points[segment+1].Frame)segment++;
        var a=points[segment];if(segment+1==points.Length || frame<=a.Frame)return a.Gain;
        var b=points[segment+1];return a.Gain+(b.Gain-a.Gain)*(float)((frame-a.Frame)/(double)(b.Frame-a.Frame));
    }
}
