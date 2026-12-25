namespace StagePad.Core;

public sealed record MarkerTrim(string? StartId=null,string? EndId=null,double? StartSeconds=null,double? EndSeconds=null);

public static class MarkerTrims
{
    public static void Validate(MarkerTrim? trim,AudioMarker[] markers)
    {
        if(trim==null)return;
        if(trim.StartId!=null && trim.StartSeconds!=null || trim.EndId!=null && trim.EndSeconds!=null || trim.StartSeconds is double a && (!double.IsFinite(a) || a<0 || a>31536000) || trim.EndSeconds is double b && (!double.IsFinite(b) || b<0 || b>31536000))throw new InvalidDataException("Limiti traccia non validi.");
        var start=trim.StartId==null?null:markers.FirstOrDefault(m=>m.Id==trim.StartId);
        var end=trim.EndId==null?null:markers.FirstOrDefault(m=>m.Id==trim.EndId);
        if(trim.StartId!=null && start==null || trim.EndId!=null && end==null)
            throw new InvalidDataException("Marker di taglio non trovato.");
        double begin=trim.StartSeconds??start?.Seconds??0;double? finish=trim.EndSeconds??end?.Seconds;
        if(finish.HasValue && finish.Value-begin<MarkerLoops.MinimumSeconds)
            throw new InvalidDataException("Fine traccia dopo inizio: distanza minima 50 ms.");
    }
    public static (long Start,long End) Frames(MarkerTrim? trim,AudioMarker[] markers,double duration)
    {
        Validate(trim,markers);
        if(!double.IsFinite(duration) || duration<0)throw new InvalidDataException("Durata traccia non valida.");
        long total=(long)Math.Round(duration*Mixer.Rate);
        long start=(long)Math.Round((trim?.StartSeconds??(trim?.StartId is {} a?markers.First(m=>m.Id==a).Seconds:0))*Mixer.Rate);
        long end=trim?.EndSeconds is double endSeconds?(long)Math.Round(endSeconds*Mixer.Rate):trim?.EndId is {} b?(long)Math.Round(markers.First(m=>m.Id==b).Seconds*Mixer.Rate):total;
        if(start<0 || end>total || end<start || trim!=null && end-start<(long)(MarkerLoops.MinimumSeconds*Mixer.Rate))
            throw new InvalidDataException("Il taglio deve restare dentro la traccia, con almeno 50 ms di audio.");
        return(start,end);
    }
    public static void ValidateLoop(MarkerTrim? trim,MarkerLoop? loop,AudioMarker[] markers)
    {
        Validate(trim,markers);
        if(trim==null || loop is not {Enabled:true})return;
        var range=MarkerLoops.Frames(loop,markers);
        long start=(long)Math.Round((trim.StartSeconds??(trim.StartId is {} a?markers.First(m=>m.Id==a).Seconds:0))*Mixer.Rate);
        long end=trim.EndSeconds is double finish?(long)Math.Round(finish*Mixer.Rate):trim.EndId is {} b?(long)Math.Round(markers.First(m=>m.Id==b).Seconds*Mixer.Rate):long.MaxValue;
        if(range.Start<start || range.End>end)throw new InvalidDataException("Il loop deve essere compreso tra inizio e fine traccia.");
    }
}

/// <summary>Playback boundaries with an optional preloaded start, owned by the control thread.</summary>
public sealed record TrimRegion(long Start,long End,SeekBuffer? Preview=null);
