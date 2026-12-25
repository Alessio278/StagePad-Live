using System.Globalization;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using StagePad.Core;

namespace StagePad.App;

// Interactive layer above the source waveform. Changes remain a draft until Apply.
internal sealed class EnvelopeView : FrameworkElement
{
    private readonly double duration;
    private List<VolumePoint> points=[];
    private int drag=-1,hover=-1,selected=-1;
    private long nextSlowRenderLog;
    private readonly Dictionary<(string Text,double Size,Brush Ink),FormattedText> textCache=new();
    private double textDpi;private CultureInfo? textCulture;
    private static readonly Typeface PointTypeface=new("Segoe UI");
    private TimelineViewport viewport=TimelineViewport.Full;
    private bool IsEndpoint(VolumePoint point)=>point.Seconds==0 || point.Seconds==duration;
    public void SetViewport(TimelineViewport value){if(viewport==value)return;drag=-1;if(IsMouseCaptured)ReleaseMouseCapture();viewport=value;hover=-1;InvalidateVisual();}
    internal const double PlotLeft=52,PlotRight=14;
    private const double Top=34,Bottom=16;
    private static readonly Brush Shade=Ink("#99050C14"),AxisFill=Ink("#101B28"),Scale=Ink("#C0D1E2"),LabelFill=Ink("#E6101B28"),Gold=Ink("#FFD267");
    private static readonly Pen GridPen=Line("#60768A",1),CurvePen=Line("#FFD267",2.3),PointBorder=Line("#101B28",1.5);
    private static Brush Ink(string color){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;}
    private static Pen Line(string color,double width){var pen=new Pen(Ink(color),width);pen.Freeze();return pen;}
    public EnvelopeView(double duration)
    {
        this.duration=duration;points=VolumeEnvelope.WithEndpoints([],duration).ToList();Focusable=true;Cursor=Cursors.Cross;ClipToBounds=true;
        IsEnabledChanged+=(_,_)=>{if(!IsEnabled){drag=-1;if(IsMouseCaptured)ReleaseMouseCapture();}InvalidateVisual();};
    }
    public void SetPoints(VolumePoint[] value){if(IsMouseCaptured)ReleaseMouseCapture();points=VolumeEnvelope.WithEndpoints(value,duration).ToList();drag=hover=selected=-1;InvalidateVisual();}
    private VolumePoint[] Ordered()=>points.OrderBy(p=>p.Seconds).ToArray();
    public VolumePoint[] Read()=>VolumeEnvelope.FitEndpoints(Ordered(),duration);
    internal Rect Plot=>new(PlotLeft,Top,Math.Max(1,ActualWidth-PlotLeft-PlotRight),Math.Max(1,ActualHeight-Top-Bottom));
    internal Point Position(VolumePoint point)=>new(Plot.Left+viewport.ToView(point.Seconds/Math.Max(.000001,duration))*Plot.Width,Plot.Top+(1-point.Gain)*Plot.Height);
    internal VolumePoint Value(Point p)
    {
        var plot=Plot;double seconds=Math.Round(viewport.ToSource((p.X-plot.Left)/plot.Width)*duration*Mixer.Rate)/Mixer.Rate;
        return new(Math.Clamp(seconds,0,duration),(float)Math.Clamp(1-(p.Y-plot.Top)/plot.Height,0,1));
    }
    private int Hit(Point p){int best=-1;double distance=10;for(int i=0;i<points.Count;i++){if(!viewport.Contains(points[i].Seconds/duration))continue;double d=(Position(points[i])-p).Length;if(d<distance){distance=d;best=i;}}return best;}
    // Pointer operations share these small state transitions with the native regression check.
    internal bool BeginPointEdit(Point p)
    {
        if(!IsEnabled || duration<=0 || drag>=0)return false;
        int hit=Hit(p);
        if(hit<0 && Plot.Contains(p) && points.Count<VolumeEnvelope.Maximum)
        {
            var value=Value(p);if(points.Any(x=>Math.Round(x.Seconds*Mixer.Rate)==Math.Round(value.Seconds*Mixer.Rate)))return false;
            points.Add(value);hit=points.Count-1;
        }
        if(hit<0)return false;drag=selected=hit;InvalidateVisual();return true;
    }
    internal bool MovePointEdit(Point p)
    {
        // A reset or lost capture must never leave an index into a replaced list.
        if(!IsEnabled || (uint)drag>=(uint)points.Count){drag=-1;return false;}
        var previous=points[drag];var value=Value(p);if(IsEndpoint(previous))value=value with{Seconds=previous.Seconds};
        if(value==previous)return true;
        long frame=(long)Math.Round(value.Seconds*Mixer.Rate);
        for(int i=0;i<points.Count;i++)if(i!=drag && (long)Math.Round(points[i].Seconds*Mixer.Rate)==frame)return true;
        points[drag]=value;InvalidateVisual();return true;
    }
    internal void FinishPointEdit(Point p){drag=-1;hover=Hit(p);InvalidateVisual();}
    internal bool RemovePointAt(Point p)
    {
        if(!IsEnabled || drag>=0)return false;int hit=Hit(p);
        if(hit<0 || IsEndpoint(points[hit]))return false;
        points.RemoveAt(hit);selected=hover=-1;InvalidateVisual();return true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);if(!BeginPointEdit(e.GetPosition(this)))return;
        Focus();if(drag>=0 && !CaptureMouse())drag=-1;e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);if(!IsEnabled)return;var p=e.GetPosition(this);
        if(drag>=0 && (!IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed))
        {FinishPointEdit(p);if(IsMouseCaptured)ReleaseMouseCapture();}
        if(drag<0){int hit=Hit(p);if(hover!=hit){hover=hit;InvalidateVisual();}return;}
        if(MovePointEdit(p))e.Handled=true;else if(IsMouseCaptured)ReleaseMouseCapture();
    }
    protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);hover=-1;InvalidateVisual();}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {base.OnMouseLeftButtonUp(e);if(drag>=0){FinishPointEdit(e.GetPosition(this));if(IsMouseCaptured)ReleaseMouseCapture();e.Handled=true;}}
    protected override void OnLostMouseCapture(MouseEventArgs e){drag=-1;base.OnLostMouseCapture(e);InvalidateVisual();}
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {base.OnMouseRightButtonUp(e);if(drag>=0){e.Handled=true;return;}if(RemovePointAt(e.GetPosition(this)))e.Handled=true;}
    private FormattedText Text(string text,double size,Brush ink)
    {
        var culture=CultureInfo.CurrentCulture;double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if(textDpi!=dpi || !Equals(textCulture,culture)){textCache.Clear();textDpi=dpi;textCulture=culture;}
        var key=(text,size,ink);if(textCache.TryGetValue(key,out var existing))return existing;
        if(textCache.Count>=128)textCache.Clear();
        return textCache[key]=new(text,culture,FlowDirection.LeftToRight,PointTypeface,size,ink,dpi);
    }
    private static string Percent(float gain)=>(gain*100).ToString("0.#",CultureInfo.CurrentCulture)+"%";
    protected override void OnRender(DrawingContext dc)
    {
        long started=Stopwatch.GetTimestamp();
        try{RenderEnvelope(dc);}
        finally
        {
            var elapsed=Stopwatch.GetElapsedTime(started);long now=Environment.TickCount64;
            if(elapsed.TotalMilliseconds>200 && now>=nextSlowRenderLog)
            {nextSlowRenderLog=now+5000;Log.Warn("envelope-render",$"{elapsed.TotalMilliseconds:0} ms; {points.Count} punti, zoom {viewport.Zoom:0.#}x, trascinamento {drag>=0}.");}
        }
    }
    private void RenderEnvelope(DrawingContext dc)
    {
        dc.DrawRectangle(Shade,null,new Rect(RenderSize));if(ActualWidth<=PlotLeft+PlotRight || ActualHeight<=Top+Bottom)return;
        var plot=Plot;
        dc.DrawRectangle(AxisFill,null,new Rect(0,0,PlotLeft,ActualHeight));
        for(int i=0;i<=4;i++)
        {
            double y=plot.Top+i*plot.Height/4;var tick=Text((100-i*25)+"%",11,Scale);
            dc.DrawText(tick,new Point(plot.Left-tick.Width-8,y-tick.Height/2));
            dc.DrawLine(GridPen,new Point(plot.Left,y),new Point(plot.Right,y));
        }
        var ordered=Ordered();dc.PushClip(new RectangleGeometry(plot));
        for(int i=1;i<ordered.Length;i++)dc.DrawLine(CurvePen,Position(ordered[i-1]),Position(ordered[i]));
        dc.Pop();
        // Draw points after the entire curve, so a later line cannot cover an earlier handle.
        int active=drag>=0?drag:hover>=0?hover:selected;
        var dots=points.Select(Position).ToArray();
        for(int i=0;i<points.Count;i++)if(viewport.Contains(points[i].Seconds/duration))dc.DrawEllipse(i==active?Brushes.White:Gold,PointBorder,dots[i],i==active?6:5,i==active?6:5);
        var occupied=dots.Select(p=>new Rect(p.X-7,p.Y-7,14,14)).ToList();
        foreach(int i in Enumerable.Range(0,points.Count).OrderBy(i=>i==active?0:1).ThenBy(i=>dots[i].X))
        {
            if(!viewport.Contains(points[i].Seconds/duration))continue;
            var label=Text(Percent(points[i].Gain),11,i==active?Brushes.White:Gold);double w=label.Width+10,h=label.Height+4;
            double x=Math.Clamp(dots[i].X-w/2,plot.Left,Math.Max(plot.Left,ActualWidth-w-2));
            foreach(double y in new[]{dots[i].Y-h-8,dots[i].Y+8})
            {
                var box=new Rect(x,y,w,h);if(y<0 || box.Bottom>ActualHeight || occupied.Any(other=>other.IntersectsWith(box)))continue;
                dc.DrawRoundedRectangle(LabelFill,null,box,4,4);dc.DrawText(label,new Point(x+5,y+2));occupied.Add(box);break;
            }
        }
        // Even in a dense curve, the active point always has an exact gain and source time.
        if((uint)active<points.Count)
        {
            var point=points[active];var detail=Text(AudioMarkers.Format(point.Seconds)+"   |   "+Percent(point.Gain),12,Brushes.White);
            var box=new Rect(plot.Left+4,2,detail.Width+12,detail.Height+6);dc.DrawRoundedRectangle(LabelFill,GridPen,box,4,4);dc.DrawText(detail,new Point(box.X+6,box.Y+3));
        }
    }
}
