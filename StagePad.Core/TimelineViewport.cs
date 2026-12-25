namespace StagePad.Core;

// Normalized source coordinates shared by waveform, markers, envelope and cursor.
public readonly record struct TimelineViewport
{
    public const int MaximumZoom=32;
    public double Start {get;}
    public double Span {get;}
    public double End=>Start+Span;
    public double Zoom=>1/Span;
    public static TimelineViewport Full=>new(0,1);
    public TimelineViewport(double start,double span)
    {
        Span=double.IsFinite(span)?Math.Clamp(span,1d/MaximumZoom,1):1;
        Start=double.IsFinite(start)?Math.Clamp(start,0,1-Span):0;
    }
    public double ToView(double source)=>(source-Start)/Span;
    public double ToSource(double view)=>Math.Clamp(Start+Math.Clamp(view,0,1)*Span,0,1);
    public bool Contains(double source)=>source>=Start-1e-10 && source<=End+1e-10;
    public TimelineViewport WithZoom(double zoom,double anchor)
    {
        anchor=Math.Clamp(anchor,0,1);double source=ToSource(anchor);double span=1/Math.Clamp(zoom,1,MaximumZoom);
        return new(source-anchor*span,span);
    }
}
