using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using StagePad.Core;
namespace StagePad.App;
internal sealed class WaveformView : FrameworkElement
{
    private float[] peaks=[];
    private TimelineViewport viewport=TimelineViewport.Full;
    internal double SourceAt(double x)=>viewport.ToSource(x/Math.Max(1,ActualWidth));
    private double ViewX(double normalized)=>viewport.ToView(normalized)*ActualWidth;
    private double ClippedX(double normalized)=>Math.Clamp(ViewX(normalized),0,ActualWidth);
    public void SetViewport(TimelineViewport value){if(viewport==value)return;viewport=value;HideHint();geometry=null;BuildMarkerInk();BuildLoopClip();InvalidateVisual();}
    private AudioMarker[] markers=[];
    private sealed record MarkerInk(AudioMarker Marker,double X,SolidColorBrush Brush,Pen Pen,FormattedText? Text,double LabelX);
    private MarkerInk[] markerInk=[];
    private double duration,position,loopStart,loopEnd,trimStart,trimEnd=1;
    private static readonly SolidColorBrush LoopWaveInk=Frozen("#D4D8DE"),TrimInk=Frozen("#A5000000");
    private RectangleGeometry? loopClip;
    private StreamGeometry? geometry;
    private static readonly SolidColorBrush Ink=Frozen("#75B9B1"),BackgroundInk=Frozen("#101B28");
    private static readonly Pen CursorPen=new(Brushes.White,3);
    private static SolidColorBrush Frozen(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
    static WaveformView()=>CursorPen.Freeze();
    public event Action<double>? SeekRequested,AddMarkerRequested;
    public event Action<string>? EditMarkerRequested;
    public event Action<string,double>? MarkerMoved;
    public bool MarkerDragEnabled {get;set;}
    private AudioMarker? dragged;private double dragX,dragOrigin;
    private readonly DispatcherTimer hoverTimer=new(){Interval=TimeSpan.FromMilliseconds(650)};
    private readonly Popup seekHint=new(){AllowsTransparency=true,StaysOpen=true,IsHitTestVisible=false,PopupAnimation=PopupAnimation.Fade,Placement=PlacementMode.Relative};
    private readonly TextBlock hintText=new(){Foreground=Brushes.White,FontFamily=new FontFamily("Segoe UI"),FontSize=12,MaxWidth=360,TextWrapping=TextWrapping.Wrap};
    private Point hoverPoint;
    private const double MarkerBand=23;
    public WaveformView()
    {
        Cursor=System.Windows.Input.Cursors.Hand;ClipToBounds=true;seekHint.PlacementTarget=this;L.Preserve(hintText);
        seekHint.Child=new Border{Background=Frozen("#1B2B3D"),BorderBrush=Frozen("#3C566F"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(12,8,12,8),Child=hintText};
        hoverTimer.Tick+=(_,_)=>
        {
            hoverTimer.Stop();if(!L.ShowTooltips || !IsMouseOver || peaks.Length==0)return;
            var marker=HitMarker(hoverPoint.X);
            hintText.Text=marker==null?L.T("Fai doppio clic per saltare a questa posizione"):marker.Label+" · "+AudioMarkers.Format(marker.Seconds)+"\n"+L.T("Doppio clic: vai al marker · clic destro: modifica");
            seekHint.HorizontalOffset=Math.Min(hoverPoint.X,Math.Max(0,ActualWidth-180));seekHint.VerticalOffset=ActualHeight+8;seekHint.IsOpen=true;
        };
        MouseMove+=(_,e)=>{var next=e.GetPosition(this);if(next==hoverPoint)return;hoverPoint=next;HideHint();if(peaks.Length>0)hoverTimer.Start();};
        MouseEnter+=(_,e)=>{hoverPoint=e.GetPosition(this);if(peaks.Length>0)hoverTimer.Start();};
        MouseLeave+=(_,_)=>HideHint();Unloaded+=(_,_)=>HideHint();IsVisibleChanged+=(_,_)=>{if(!IsVisible)HideHint();};
        MouseRightButtonUp+=(_,e)=>
        {
            HideHint();if(duration<=0 || peaks.Length==0)return;double x=e.GetPosition(this).X;var marker=HitMarker(x);
            double fraction=SourceAt(x);var menu=new ContextMenu();var item=new MenuItem{Header=L.T(marker==null?"Aggiungi marker qui":"Modifica marker")};
            item.Click+=(_,_)=>{if(marker==null)AddMarkerRequested?.Invoke(fraction);else EditMarkerRequested?.Invoke(marker.Id);};menu.Items.Add(item);menu.IsOpen=true;e.Handled=true;
        };
    }
    private AudioMarker? HitMarker(double x)=>markerInk.Where(m=>Math.Abs(m.X-x)<=9).OrderBy(m=>Math.Abs(m.X-x)).Select(m=>m.Marker).FirstOrDefault();
    private void HideHint(){hoverTimer.Stop();seekHint.IsOpen=false;}
    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        HideHint();base.OnMouseLeftButtonDown(e);
        if(MarkerDragEnabled && e.ClickCount==1 && HitMarker(e.GetPosition(this).X) is {} selected)
        {dragged=selected;dragOrigin=dragX=e.GetPosition(this).X;CaptureMouse();e.Handled=true;InvalidateVisual();return;}
        if(e.ClickCount==2 && ActualWidth>0 && peaks.Length>0)
        {
            var marker=HitMarker(e.GetPosition(this).X);
            e.Handled=true;SeekRequested?.Invoke(marker!=null && duration>0?marker.Seconds/duration:SourceAt(e.GetPosition(this).X));
        }
    }
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {base.OnMouseMove(e);if(dragged!=null && IsMouseCaptured){dragX=Math.Clamp(e.GetPosition(this).X,0,ActualWidth);InvalidateVisual();}}
    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {base.OnMouseLeftButtonUp(e);if(dragged is not {} marker)return;dragged=null;ReleaseMouseCapture();InvalidateVisual();e.Handled=true;
     if(Math.Abs(dragX-dragOrigin)>=3 && ActualWidth>0)MarkerMoved?.Invoke(marker.Id,SourceAt(dragX));else EditMarkerRequested?.Invoke(marker.Id);}
    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e){dragged=null;InvalidateVisual();base.OnLostMouseCapture(e);}
    public void SetPeaks(float[] value){HideHint();peaks=value;geometry=null;BuildMarkerInk();BuildLoopClip();InvalidateVisual();}
    public void SetMarkers(AudioMarker[] value,double trackDuration)
    {
        if(duration==trackDuration && AudioMarkers.Same(markers,value,true))return;
        duration=trackDuration;markers=value;BuildMarkerInk();InvalidateVisual();
    }
    public void SetRegions(SlotSettings? settings,double trackDuration)
    {
        double a=0,b=0,c=0,d=1;
        if(settings!=null && trackDuration>0)
        {
            c=PlaybackLimits.Start(settings,trackDuration)/trackDuration;d=PlaybackLimits.End(settings,trackDuration)/trackDuration;
            if(settings.MarkerLoop is {Enabled:true} loop)
            {
                a=(settings.Markers.FirstOrDefault(m=>m.Id==loop.StartId)?.Seconds??0)/trackDuration;
                b=(settings.Markers.FirstOrDefault(m=>m.Id==loop.EndId)?.Seconds??0)/trackDuration;
            }
        }
        if((a,b,c,d)==(loopStart,loopEnd,trimStart,trimEnd))return;
        (loopStart,loopEnd,trimStart,trimEnd)=(a,b,c,d);BuildLoopClip();InvalidateVisual();
    }
    private void BuildLoopClip()
    {
        loopClip=null;
        if(loopEnd<=loopStart || ActualWidth<=0 || ActualHeight<=MarkerBand)return;
        double start=ClippedX(loopStart),end=ClippedX(loopEnd);
        if(end<=start)return;
        loopClip=new RectangleGeometry(new Rect(start,MarkerBand,end-start,ActualHeight-MarkerBand));loopClip.Freeze();
    }
    private void BuildMarkerInk()
    {
        var drawings=new List<MarkerInk>();double nextLabel=0;
        foreach(var marker in markers)
        {
            if(duration<=0 || marker.Seconds>duration || !viewport.Contains(marker.Seconds/duration))continue;
            double x=ClippedX(marker.Seconds/duration);
            var brush=Frozen(marker.Color);var pen=new Pen(brush,1);pen.Freeze();
            var text=new FormattedText(marker.Label,System.Globalization.CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),11,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double labelX=Math.Clamp(x+5,0,Math.Max(0,ActualWidth-Math.Min(text.Width,120)));FormattedText? caption=null;
            if(labelX>=nextLabel && ActualWidth-labelX>12)
            {text.MaxTextWidth=Math.Max(1,Math.Min(120,ActualWidth-labelX));text.Trimming=TextTrimming.CharacterEllipsis;caption=text;nextLabel=labelX+Math.Min(text.Width,120)+10;}
            drawings.Add(new(marker,x,brush,pen,caption,labelX));
        }
        markerInk=drawings.ToArray();
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);BuildMarkerInk();InvalidateVisual();}
    public void SetPosition(double value){value=Math.Clamp(value,0,1);if(Math.Abs(position-value)<.000001)return;position=value;InvalidateVisual();}
    protected override void OnRenderSizeChanged(SizeChangedInfo info){base.OnRenderSizeChanged(info);geometry=null;BuildMarkerInk();BuildLoopClip();InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(BackgroundInk,null,new Rect(RenderSize));
        if(ActualWidth<=0 || ActualHeight<=MarkerBand || peaks.Length==0)return;
        double top=MarkerBand,center=top+Math.Max(0,ActualHeight-top)/2,amplitude=Math.Max(0,ActualHeight-top)/2;
        if(peaks.Length>0 && geometry==null)
        {
            // Aggregate visible bins by pixel column, preserving peaks while bounding WPF geometry.
            int columns=Math.Clamp((int)Math.Ceiling(ActualWidth),2,2000);var visible=new float[columns];
            for(int i=0;i<columns;i++)
            {
                int first=Math.Clamp((int)Math.Floor(viewport.ToSource(i/(double)columns)*peaks.Length),0,peaks.Length-1);
                int last=Math.Clamp((int)Math.Ceiling(viewport.ToSource((i+1d)/columns)*peaks.Length)-1,first,peaks.Length-1);
                float max=0;for(int bin=first;bin<=last;bin++)max=Math.Max(max,peaks[bin]);visible[i]=max;
            }
            var g=new StreamGeometry();using(var c=g.Open())
            {
                c.BeginFigure(new Point(0,center),true,true);
                for(int i=0;i<columns;i++)c.LineTo(new Point(i*ActualWidth/(columns-1),center-visible[i]*amplitude),true,false);
                for(int i=columns-1;i>=0;i--)c.LineTo(new Point(i*ActualWidth/(columns-1),center+visible[i]*amplitude),true,false);
            }
            g.Freeze();geometry=g;
        }
        if(geometry!=null)
        {
            dc.DrawGeometry(Ink,null,geometry);
            if(position>viewport.Start)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0,MarkerBand,ClippedX(position),ActualHeight-MarkerBand)));
                dc.DrawGeometry(Brushes.Goldenrod,null,geometry);
                dc.Pop();
            }
            if(loopClip!=null)
            {
                dc.PushClip(loopClip);dc.DrawGeometry(LoopWaveInk,null,geometry);dc.Pop();
            }
        }
        if(trimStart>viewport.Start)dc.DrawRectangle(TrimInk,null,new Rect(0,MarkerBand,ClippedX(trimStart),ActualHeight-MarkerBand));
        if(trimEnd<viewport.End)dc.DrawRectangle(TrimInk,null,new Rect(ClippedX(trimEnd),MarkerBand,ActualWidth-ClippedX(trimEnd),ActualHeight-MarkerBand));
        foreach(var item in markerInk)
        {
            dc.DrawLine(item.Pen,new Point(item.X,MarkerBand),new Point(item.X,ActualHeight));
            dc.DrawRoundedRectangle(item.Brush,null,new Rect(Math.Clamp(item.X-4,0,Math.Max(0,ActualWidth-8)),15,8,7),2,2);
            if(item.Text!=null)dc.DrawText(item.Text,new Point(item.LabelX,0));
        }
        if(dragged!=null)dc.DrawLine(new Pen(Brushes.Goldenrod,2),new Point(dragX,MarkerBand),new Point(dragX,ActualHeight));
        if(viewport.Contains(position)){double cursor=ClippedX(position);dc.DrawLine(CursorPen,new Point(cursor,MarkerBand),new Point(cursor,ActualHeight));}
    }
}
