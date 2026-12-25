using System.Windows;
using StagePad.Core;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace StagePad.App;
// Executed by Build.ps1 on Windows against the published single-file executable.
// This catches runtime Freezable/resource failures that cross-compilation cannot.
internal static class UiAssetsCheck
{
    private static IEnumerable<DependencyObject> LogicalChildren(DependencyObject parent)
    {
        foreach(object child in LogicalTreeHelper.GetChildren(parent))
            if(child is DependencyObject dependency){yield return dependency;foreach(var descendant in LogicalChildren(dependency))yield return descendant;}
    }
    private static void CheckAudioEditorLayout(MarkerWindow dialog)
    {
        var root=(FrameworkElement)dialog.Content;
        var tabControl=LogicalChildren(dialog).OfType<System.Windows.Controls.TabControl>().Single();
        var tabItems=tabControl.Items.Cast<System.Windows.Controls.TabItem>().ToArray();
        var wave=LogicalChildren(dialog).OfType<WaveformView>().Single();
        var envelope=LogicalChildren(dialog).OfType<EnvelopeView>().Single();
        wave.SetPeaks(Enumerable.Range(0,200).Select(i=>(float)(.15+.6*Math.Abs(Math.Sin(i*.21))*Math.Abs(Math.Cos(i*.071)))).ToArray());
        envelope.SetPoints([]);
        if(!envelope.Read().SequenceEqual(new VolumePoint[]{new(0,1),new(5,1)}))throw new InvalidOperationException("Envelope anchors not present by default.");
        envelope.SetPoints([new(0,1),new(1,.75f),new(2.5,.5f),new(4,.25f),new(5,0)]);
        string? capture=Environment.GetEnvironmentVariable("STAGEPAD_EDITOR_CHECK_CAPTURE");
        string language=L.Current.Code;
        try
        {
            foreach(string code in new[]{"it","en","es","fr"})
            {
                L.Current.Code=code;L.Current.Refresh();
                foreach(var size in new[]{new Size(960,690),new Size(680,520)})
                {
                    for(int i=0;i<tabItems.Length;i++)
                    {
                        tabControl.SelectedIndex=i;root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
                        var tab=tabItems[i];tab.ApplyTemplate();
                        if(tab.Template.FindName("Chrome",tab) is not System.Windows.Controls.Border chrome || chrome.Background is not SolidColorBrush fill || fill.Color!=Color.FromRgb(0x23,0x48,0x3F))
                            throw new InvalidOperationException("Audio editor active tab is not themed.");
                        if(tab.ActualWidth<=0 || tab.ActualHeight<40 || tabControl.ActualHeight<=tab.ActualHeight || tabItems.Any(t=>Math.Abs(t.ActualWidth-tab.ActualWidth)>2))
                            throw new InvalidOperationException("Audio editor tabs are not equally sized or content is clipped.");
                        if((envelope.Visibility==Visibility.Visible)!=(i==2) || wave.IsHitTestVisible!=(i!=2))throw new InvalidOperationException("Audio editor mode wave interaction not isolated.");
                        if(i==2)
                        {
                            foreach(float gain in new[]{0f,.25f,.5f,.75f,1f})
                            {
                                var point=new VolumePoint(2.5,gain);var roundtrip=envelope.Value(envelope.Position(point));
                                if(Math.Abs(roundtrip.Gain-gain)>.00001 || Math.Abs(roundtrip.Seconds-point.Seconds)>.00001)
                                    throw new InvalidOperationException("Envelope grid/point coordinate roundtrip failed.");
                            }
                            if(Math.Abs(wave.ActualWidth-envelope.Plot.Width)>2)throw new InvalidOperationException("Waveform timeline is not aligned with the gain scale.");
                        }
                        if(capture!=null && code=="it")
                        {
                            System.IO.Directory.CreateDirectory(capture);var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
                            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=System.IO.File.Create(System.IO.Path.Combine(capture,$"editor-{(int)size.Width}-{i}.png"));encoder.Save(file);
                        }
                    }
                }
            }
        }
        finally{L.Current.Code=language;L.Current.Refresh();tabControl.SelectedIndex=0;}
        tabControl.SelectedIndex=2;root.Measure(new Size(960,690));root.Arrange(new Rect(0,0,960,690));root.UpdateLayout();
        dialog.SetViewport(new TimelineViewport(.25,.5));
        if(Math.Abs(wave.SourceAt(0)-.25)>1e-8 || Math.Abs(wave.SourceAt(wave.ActualWidth)-.75)>1e-8 || Math.Abs(envelope.Value(envelope.Position(new VolumePoint(2.8,.42f))).Seconds-2.8)>1e-8)
            throw new InvalidOperationException("Zoomed waveform and gain automation coordinates drifted.");
        // Native editor draft operations at a zoomed viewport. Simulate an interrupted drag,
        // a competing right click, another point addition and reset while editing.
        envelope.SetPoints([new(0,1),new(2.5,.4f),new(5,1)]);
        var original= new VolumePoint(2.5,.4f);var target=new VolumePoint(2.8,.65f);
        if(!envelope.BeginPointEdit(envelope.Position(original)) || !envelope.MovePointEdit(envelope.Position(target)) || envelope.RemovePointAt(envelope.Position(target)))
            throw new InvalidOperationException("Envelope drag state or concurrent deletion incorrect.");
        envelope.FinishPointEdit(envelope.Position(target));
        if(!envelope.Read().Any(p=>Math.Abs(p.Seconds-target.Seconds)<.00001 && Math.Abs(p.Gain-target.Gain)<.00001) || !envelope.RemovePointAt(envelope.Position(target)))
            throw new InvalidOperationException("Envelope point move/delete failed.");
        var added=new VolumePoint(2.25,.25f);
        if(!envelope.BeginPointEdit(envelope.Position(added)) || envelope.Read().Length!=3)throw new InvalidOperationException("Could not insert envelope point.");
        envelope.SetPoints([]);
        if(envelope.MovePointEdit(envelope.Position(target)) || envelope.Read().Length!=2)throw new InvalidOperationException("Reset retained a stale drag index.");
        dialog.SetViewport(TimelineViewport.Full);
        var endpoint=new VolumePoint(0,1);var moveEndpoint=new VolumePoint(.9,.6f);
        if(!envelope.BeginPointEdit(envelope.Position(endpoint)) || !envelope.MovePointEdit(envelope.Position(moveEndpoint)))throw new InvalidOperationException("Could not edit initial endpoint.");
        envelope.FinishPointEdit(envelope.Position(moveEndpoint));
        if(Math.Abs(envelope.Read()[0].Gain-.6f)>.00001 || envelope.Read()[0].Seconds!=0)throw new InvalidOperationException("Endpoint time moved during drag.");
        // Rich envelope draw repeatedly under simulated mouse movement, without touching audio.
        envelope.SetPoints(Enumerable.Range(0,64).Select(i=>new VolumePoint(i*5d/63,(i%11)/10f)).ToArray());
        var densePoint=envelope.Read()[32];if(!envelope.BeginPointEdit(envelope.Position(densePoint)))throw new InvalidOperationException("Dense envelope point not selectable.");
        for(int i=0;i<30;i++)
        {
            var next=densePoint with{Gain=(i%10)/10f};envelope.MovePointEdit(envelope.Position(next));
            root.UpdateLayout();var raster=new RenderTargetBitmap(960,690,96,96,PixelFormats.Pbgra32);raster.Render(root);
        }
        envelope.FinishPointEdit(envelope.Position(densePoint));if(envelope.Read().Length!=64)throw new InvalidOperationException("Dense drag lost points.");
        tabControl.SelectedIndex=0;
    }
    public static int Run()
    {
        AppUpdates.ValidateBinary(Environment.ProcessPath!,AppUpdates.Current);
        AppUpdates.ValidateBinary(Environment.ProcessPath!,new Version(AppUpdates.Current.Major,AppUpdates.Current.Minor));
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/StagePad;component/Ui/Theme.xaml",UriKind.Absolute)});
        var tip=new System.Windows.Controls.ToolTip {Style=(Style)app.FindResource(typeof(System.Windows.Controls.ToolTip))};
        if (tip.ContentTemplate?.LoadContent() is not System.Windows.Controls.TextBlock tipText || tipText.TextWrapping!=TextWrapping.Wrap)
            throw new InvalidOperationException("Tooltip text must wrap.");
        tipText.Text="Gli altri pad audio già in riproduzione continuano. Se ne premi un altro, il suo avvio e i comandi MIDI/OSC associati vengono ignorati.";
        tipText.Measure(new Size(180,double.PositiveInfinity));
        if (tipText.DesiredSize.Height<2*tipText.FontSize)throw new InvalidOperationException("Long tooltip did not span multiple lines.");
        var option=new System.Windows.Controls.CheckBox{Content="Dark themed option",IsChecked=true,Width=240};
        option.Measure(new Size(240,50));option.Arrange(new Rect(0,0,240,50));option.UpdateLayout();
        if(option.Template.FindName("Box",option) is not System.Windows.Controls.Border optionBox || optionBox.CornerRadius.TopLeft!=5 || optionBox.Background is not SolidColorBrush optionFill || optionFill.Color!=Color.FromRgb(0x75,0xE2,0xC1))throw new InvalidOperationException("Checkbox does not use the rounded dark-theme template.");
        if(option.Template.FindName("Tick",option) is not System.Windows.Shapes.Path optionTick || optionTick.Visibility!=Visibility.Visible)throw new InvalidOperationException("Checked checkbox glyph is not visible.");
        option.IsChecked=false;option.UpdateLayout();if(optionTick.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Unchecked checkbox glyph remains visible.");
        option.IsThreeState=true;option.IsChecked=null;option.UpdateLayout();
        if(option.Template.FindName("Mixed",option) is not System.Windows.Controls.Border mixed || mixed.Visibility!=Visibility.Visible)throw new InvalidOperationException("Indeterminate checkbox glyph is not visible.");
        var logo=LogoImage.Create();
        if(!logo.IsFrozen || logo.Width<=0 || logo.Height<=0)throw new InvalidOperationException("Invalid vector logo.");
        foreach(int size in new[]{16,32,64,256})
        {
            var visual=new DrawingVisual();
            using(var drawing=visual.RenderOpen())drawing.DrawImage(logo,new Rect(0,0,size,size));
            var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
            byte[] pixels=new byte[size*size*4];bitmap.CopyPixels(pixels,size*4,0);
            int white=0;
            for(int i=0;i<pixels.Length;i+=4)if(pixels[i]>240 && pixels[i+1]>240 && pixels[i+2]>240 && pixels[i+3]>240)white++;
            if(white<size*size/10)throw new InvalidOperationException("Logo rasterization failed.");
        }
        var settings=new SlotSettings {EmergencyPauseAll=true,EmergencyHold=true,Action=SlotAction.All,MidiCommands=[new(){Kind=MidiKind.ControlChange,Controller=7,ControlValue=63},new(){Kind=MidiKind.ProgramChange,Program=12}],OscCommands=[new(){Arguments=[new(OscArgumentType.Float,"0.5"),new(OscArgumentType.True)]}]};
        var editor=new SlotEditor(0,settings,_=>Task.FromResult(new Reply(true)));
        try
        {
            var restored=editor.Read();
            if(!restored.EmergencyPauseAll || !restored.EmergencyHold || restored.Action!=SlotAction.All || restored.MidiCommands?.Length!=2 || restored.MidiCommands[0].ControlValue!=63 || restored.OscCommands.Length!=1 || restored.OscCommands[0].Arguments[0].Value!="0.5")throw new InvalidOperationException("Multi-output editor roundtrip failed.");
            new WindowInteropHelper(editor).EnsureHandle();
        }
        finally{editor.Close();}
        var templateDefaults=new CommandDefaults{MidiChannel=9,OscHost="192.168.10.2",OscPort=9010,OscAddress="/mix"};
        var templateEditor=new SlotEditor(0,new(){Action=SlotAction.Audio, HoldToStart=true, BlockOtherStarts=true, StopOthersOnStart=true},_=>Task.FromResult(new Reply(true)),defaults:templateDefaults);
        try
        {
            IEnumerable<DependencyObject> Nodes(DependencyObject root)
            {yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var node in Nodes(child))yield return node;}
            var ordinary=templateEditor.Read();
            if (!ordinary.RequiresHold || ordinary.EmergencyHold || !ordinary.BlockOtherStarts || !ordinary.StopOthersOnStart)
                throw new InvalidOperationException("Slot launch options failed editor roundtrip.");
            var boxes=Nodes(templateEditor).OfType<System.Windows.Controls.CheckBox>().ToArray();
            var pause=boxes.Single(b=>Equals(b.Content,"Pausa globale"));
            var playbackPanel=(System.Windows.Controls.Panel)boxes.Single(b=>Equals(b.Content,"Ferma gli altri slot audio all’avvio")).Parent;
            pause.IsChecked=true;
            if(playbackPanel.Visibility!=Visibility.Collapsed || !templateEditor.Read().EmergencyPauseAll)throw new InvalidOperationException("Global pause layout failed.");
            pause.IsChecked=false;
            if(playbackPanel.Visibility!=Visibility.Visible)throw new InvalidOperationException("Audio section failed to reopen.");
            boxes.Single(b=>Equals(b.Content,"MIDI")).IsChecked=true;
            if(templateEditor.Read().MidiCommands![0].Channel!=9 || templateEditor.Read().MidiCommands![0].UseShowDestination)throw new InvalidOperationException("New editable MIDI defaults failed.");
            boxes.Single(b=>Equals(b.Content,"OSC")).IsChecked=true;
            if(templateEditor.Read().OscCommands.Single().Port!=9010)throw new InvalidOperationException("New OSC action must preload destination.");
            boxes.Single(b=>Equals(b.Content,"+ Marker")).IsChecked=true;
            var markerOnly=templateEditor.Read();
            if(markerOnly.Action!=SlotAction.Marker || markerOnly.EmergencyPauseAll || markerOnly.EmergencyHold || markerOnly.HoldToStart || markerOnly.BlockOtherStarts || markerOnly.StopOthersOnStart)throw new InvalidOperationException("Marker action exclusivity failed.");
            boxes.Single(b=>Equals(b.Content,"+ Marker")).IsChecked=false;
            if(templateEditor.Read().Action!=SlotAction.None)throw new InvalidOperationException("No selected actions must stay disabled.");
        }
        finally{templateEditor.Close();}
        ScrollSpeed.Install();
        var scrollBody=new System.Windows.Controls.Border{Height=1200,Width=1200};
        var wheelScrollCheck=new System.Windows.Controls.ScrollViewer{Content=scrollBody,Width=240,Height=180,CanContentScroll=false,HorizontalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
        wheelScrollCheck.Measure(new Size(240,180));wheelScrollCheck.Arrange(new Rect(0,0,240,180));wheelScrollCheck.UpdateLayout();wheelScrollCheck.ScrollToVerticalOffset(100);wheelScrollCheck.UpdateLayout();
        double beforeWheel=wheelScrollCheck.VerticalOffset;
        scrollBody.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=UIElement.PreviewMouseWheelEvent});wheelScrollCheck.UpdateLayout();
        if(Math.Abs(wheelScrollCheck.VerticalOffset-beforeWheel-24)>.5)throw new InvalidOperationException("Reduced global wheel speed failed.");
        var controls=new SettingsWindow(_=>Task.FromResult(new Reply(true)),()=>Task.CompletedTask,_=>Task.FromResult(new Reply(true)));
        controls.Update(new("check","Audio pronto",null,null,40,1,0,0,false,[],[],Project:new(){MasterControl=new(2,7,MidiControlMode.RelativeTwosComplement,true,.02f),CurrentTrackControl=new(3,11)}));
        if(controls.ReadBindings()!=(new MidiCcBinding(2,7,MidiControlMode.RelativeTwosComplement,true,.02f),new MidiCcBinding(3,11)))throw new InvalidOperationException("MIDI volume settings roundtrip failed.");
        controls.Close();
        var markerMidiEditor=new MidiCommandEditor(new(){DelayMs=500,Behavior=NoteBehavior.Gate},()=>{},markerTrigger:true);
        if(markerMidiEditor.Read().DelayMs!=0 || markerMidiEditor.Read().Behavior!=NoteBehavior.Pulse)throw new InvalidOperationException("Marker MIDI trigger must be immediate with automatic Note Off.");
        var markerOscEditor=new OscCommandEditor(new(){DelayMs=500,Arguments=[new(OscArgumentType.Int,"7")]},()=>{},markerTrigger:true);
        if(markerOscEditor.Read().DelayMs!=0 || markerOscEditor.Read().Arguments.Single().Value!="7")throw new InvalidOperationException("Marker OSC editor roundtrip failed.");
        var waveformCheck=new WaveformView{Width=420,Height=82};waveformCheck.SetPeaks([0,.5f,1,.5f,0]);waveformCheck.SetMarkers([new(){Seconds=1,Label="Ingresso",Color="#AA88FF"}],5);
        waveformCheck.Measure(new Size(420,82));waveformCheck.Arrange(new Rect(0,0,420,82));var waveformBitmap=new RenderTargetBitmap(420,82,96,96,PixelFormats.Pbgra32);waveformBitmap.Render(waveformCheck);
        var emptyWave=new WaveformView{Width=180,Height=72};
        emptyWave.SetPeaks([.5f,.5f]);emptyWave.Measure(new Size(180,72));emptyWave.Arrange(new Rect(0,0,180,72));
        var populated=new RenderTargetBitmap(180,72,96,96,PixelFormats.Pbgra32);populated.Render(emptyWave);
        emptyWave.SetPeaks([]);emptyWave.UpdateLayout();var emptyBitmap=new RenderTargetBitmap(180,72,96,96,PixelFormats.Pbgra32);emptyBitmap.Render(emptyWave);
        byte[] emptyPixels=new byte[180*72*4];emptyBitmap.CopyPixels(emptyPixels,180*4,0);
        for(int y=25;y<70;y++)
        {
            int offset=y*180*4;
            if(emptyPixels[offset]!=0x28 || emptyPixels[offset+1]!=0x1B || emptyPixels[offset+2]!=0x10)throw new InvalidOperationException("Empty player still draws a cursor or stale waveform.");
        }
        var scrollCheck=new System.Windows.Controls.ScrollViewer{Width=210,Height=130,HorizontalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,Content=new System.Windows.Controls.Border{Width=600,Height=600,Background=Brushes.Transparent}};
        scrollCheck.Measure(new Size(210,130));scrollCheck.Arrange(new Rect(0,0,210,130));scrollCheck.UpdateLayout();
        var scrollBitmap=new RenderTargetBitmap(210,130,96,96,PixelFormats.Pbgra32);scrollBitmap.Render(scrollCheck);byte[] scrollPixels=new byte[210*130*4];scrollBitmap.CopyPixels(scrollPixels,210*4,0);
        int corner=(128*210+208)*4;
        if(scrollPixels[corner]!=0x28 || scrollPixels[corner+1]!=0x1B || scrollPixels[corner+2]!=0x10)throw new InvalidOperationException("ScrollViewer corner does not use the dark application surface.");
        scrollCheck.ScrollToHorizontalOffset(100);scrollCheck.ScrollToVerticalOffset(100);scrollCheck.UpdateLayout();
        if(scrollCheck.HorizontalOffset<=0 || scrollCheck.VerticalOffset<=0)throw new InvalidOperationException("ScrollViewer scrolling stopped working.");
        foreach(var sample in new[]{new float[]{.5f},new float[]{.5f,.5f,.5f}})
        {
            var resizableWave=new WaveformView();resizableWave.SetPeaks(sample);
            foreach(var size in new[]{new Size(250,72),new Size(900,72),new Size(400,120)})
            {
                resizableWave.Width=size.Width;resizableWave.Height=size.Height;resizableWave.Measure(size);resizableWave.Arrange(new Rect(size));resizableWave.UpdateLayout();
                var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);bitmap.Render(resizableWave);
                byte[] pixels=new byte[(int)(size.Width*size.Height)*4];bitmap.CopyPixels(pixels,(int)size.Width*4,0);
                int x=(int)(size.Width*.95),y=(int)(23+(size.Height-23)/2),offset=(y*(int)size.Width+x)*4;
                if(pixels[offset]!=0xB1 || pixels[offset+1]!=0xB9 || pixels[offset+2]!=0x75)throw new InvalidOperationException("Waveform does not fill the resized viewport.");
            }
        }
        var updateDialog=new UpdateWindow(_=>Task.FromResult(new Reply(true)),Environment.ProcessId);new WindowInteropHelper(updateDialog).EnsureHandle();updateDialog.Close();
        foreach(bool saveMode in new[]{false,true})
        {
            var browser=new ProjectBrowser(_=>Task.FromResult(new Reply(true)),()=>{},saveMode,null);
            browser.Update(new("check","Audio pronto",null,null,40,1,0,0,false,[],[],Project:new(),ProjectDirty:true));
            foreach(var size in new[]{new Size(740,500),new Size(420,260)}){browser.Measure(size);browser.Arrange(new Rect(size));browser.UpdateLayout();}
        }
        var markerState=new StateInfo("check","Audio pronto",null,null,40,1,0,0,false,[],[new(0,"Check","Ready",0,5,1,0,null,false)],Project:new(){Slots=[new(){Markers=[new(){Seconds=1,Label="Ingresso"}]}],SlotCount=1});
        var markerDialog=new MarkerWindow(0,markerState,0,null,_=>Task.FromResult(new Reply(true)),_=>Task.CompletedTask);
        var audioTabs=LogicalChildren(markerDialog).OfType<System.Windows.Controls.TabItem>().Select(t=>t.Header?.ToString()).ToArray();
        if(!audioTabs.Contains(L.T("Marker")) || !audioTabs.Contains(L.T("Riproduzione")) || !audioTabs.Contains(L.T("Automazione volume")))throw new InvalidOperationException("Audio editor modes missing.");
        // A quick marker is a direct, source-revision-bound command in every playback state.
        foreach(string playback in new[]{"Ready","Stopped","Paused","Playing","Ended"})
        {
            var snapshot=markerState with{Slots=[markerState.Slots[0] with{State=playback,Revision=7}]};
            var request=MainWindow.QuickMarkerRequest(snapshot,0,2.25);
            if(request is not {Op:"marker-add",Slot:0,SourceRevision:7,Marker:{Seconds:2.25,Label:"Marker 2"}} || request.Origin!=snapshot.Instance)
                throw new InvalidOperationException("Quick marker command failed for "+playback);
            if(MainWindow.QuickMarkerRequest(snapshot with{ShowLocked=true},0,2.25)!=null || MainWindow.QuickMarkerRequest(snapshot with{Slots=[snapshot.Slots[0] with{Loading=true}]},0,2.25)!=null)
                throw new InvalidOperationException("Quick marker ignored locked or loading state.");
        }
        CheckAudioEditorLayout(markerDialog);
        var fixedEditor=new SlotEditor(0,new(){Action=SlotAction.Audio,FixedVolume=.37f},_=>Task.FromResult(new Reply(true)));
        if(fixedEditor.Read().FixedVolume!=.37f)throw new InvalidOperationException("Fixed volume editor roundtrip failed.");fixedEditor.Close();
        var samplePackage=new CommandPackage{Name="Package check",Midi=[new(){Channel=4}],Osc=[new(){Address="/check"}]};
        var packageEditor=new SlotEditor(0,new(){Action=SlotAction.MidiOsc,CommandPackageIds=[samplePackage.Id]},_=>Task.FromResult(new Reply(true)),packages:[samplePackage]);
        if(!packageEditor.Read().CommandPackageIds.SequenceEqual(new[]{samplePackage.Id}) || packageEditor.Read().Action!=SlotAction.MidiOsc)throw new InvalidOperationException("Package assignment editor roundtrip failed.");packageEditor.Close();
        var packageState=markerState with{Project=markerState.Project! with{CommandLibrary=[samplePackage]}};
        var packageWindow=new PackageWindow(packageState,_=>Task.FromResult(new Reply(true)));new WindowInteropHelper(packageWindow).EnsureHandle();packageWindow.Close();
        new WindowInteropHelper(markerDialog).EnsureHandle();markerDialog.Update(markerState with{ShowLocked=true});markerDialog.Close();
        var a=new AudioMarker{Seconds=1,Label="Loop start"};var b=new AudioMarker{Seconds=4,Label="Loop end"};
        var appliedLoop=new MarkerLoop(true,a.Id,b.Id);
        var captureState=markerState with{Project=new(){Slots=[new(){Markers=[a,b],MarkerLoop=appliedLoop}],SlotCount=1},Slots=[markerState.Slots[0] with{Position=2.5}]};
        Task<Reply> CaptureCommand(Request command)
        {
            if(command.Op=="marker-add")
            {
                var setting=captureState.Project!.Slots[0];
                captureState=captureState with{Project=captureState.Project with{Slots=[setting with{Markers=AudioMarkers.Change(setting.Markers,command.Op,command.Marker,null,5)}]}};
            }
            return Task.FromResult(new Reply(true,State:captureState));
        }
        var captureDialog=new MarkerWindow(0,captureState with{Slots=[captureState.Slots[0] with{Position=1}]},1,null,CaptureCommand,_=>Task.CompletedTask);
        captureDialog.Update(captureState);
        if(!LogicalChildren(captureDialog).OfType<System.Windows.Controls.TextBox>().Any(c=>c.Text==AudioMarkers.Format(2.5)))throw new InvalidOperationException("New marker position does not follow the cursor.");
        captureDialog.AddAt(2.5).GetAwaiter().GetResult();
        if(captureState.Project!.Slots[0].MarkerLoop!=appliedLoop || !LogicalChildren(captureDialog).OfType<System.Windows.Controls.ListBox>().Any(c=>c.Items.Count==3))throw new InvalidOperationException("Quick marker insertion after applying loop did not refresh the list.");
        captureState=captureState with{Slots=[captureState.Slots[0] with{Position=2.75}]};captureDialog.Update(captureState);
        if(!LogicalChildren(captureDialog).OfType<System.Windows.Controls.TextBox>().Any(c=>c.Text==AudioMarkers.Format(2.75)))throw new InvalidOperationException("Marker position field did not follow a cursor move while the editor was open.");
        if(LogicalChildren(captureDialog).OfType<System.Windows.Controls.CheckBox>().Any())throw new InvalidOperationException("Obsolete loop checkbox remains in marker editor.");
        var markerSelection=LogicalChildren(captureDialog).OfType<System.Windows.Controls.ListBox>().Single();
        markerSelection.SelectAll();
        if(markerSelection.SelectedItems.Count!=3 || !LogicalChildren(captureDialog).OfType<System.Windows.Controls.Button>().Any(b=>Equals(b.Content,L.T("Applica trigger"))))
            throw new InvalidOperationException("Multiple marker selection is not exposed in the editor.");
        captureDialog.Update(captureState);
        if(markerSelection.SelectedItems.Count!=3)throw new InvalidOperationException("Polling cleared marker multiselection.");
        captureDialog.Close();
        string signalSuffix="-test-"+Guid.NewGuid().ToString("N");
        using(var closeSignal=LifecycleSignals.Create(signalSuffix))
        {
            var main=new MainWindow("ui-check-no-transport",Environment.ProcessId,()=>LifecycleSignals.RequestClose(signalSuffix));
            if(!LogicalChildren(main).OfType<System.Windows.Controls.TextBlock>().Any(c=>c.Text=="Created by @Alessio278"))throw new InvalidOperationException("Creator credit is missing from the header.");
            new WindowInteropHelper(main).EnsureHandle();
            var commandState=new StateInfo("check","Audio pronto",null,null,40,1,0,0,false,[],[new(0,"MIDI cue","Empty",0,0,1,0,null,false,TriggerCount:1,TriggeredAt:Environment.TickCount64)],Project:new(){SlotCount=1,Slots=[new(){Action=SlotAction.Midi,MidiCommands=[new(){Channel=4}]}]});
            // Poll stores the snapshot before rendering; mirror that setup without IPC or timers.
            var snapshotField=typeof(MainWindow).GetField("last",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                ??throw new InvalidOperationException("Main window snapshot field not found.");
            snapshotField.SetValue(main,commandState);
            typeof(MainWindow).GetMethod("Show",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(main,[commandState]);
            if(!LogicalChildren(main).OfType<System.Windows.Controls.TextBlock>().Any(c=>c.Text.Contains("MIDI 1",StringComparison.Ordinal)))throw new InvalidOperationException("Command-only pad does not show its command count.");
            var playingState=commandState with
            {
                Slots=[new(0,"Audio cue","Playing",1,5,1,0,null,false),commandState.Slots[0] with{Index=1}],
                Project=commandState.Project! with{SlotCount=2,Slots=[new(){Action=SlotAction.Audio,File="test.wav",Markers=[new(){Seconds=2,Label="A"}]},commandState.Project!.Slots[0]]},
                CurrentPlaying=0,LastStarted=1,TriggerSerial=1
            };
            snapshotField.SetValue(main,playingState);
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var currentField=typeof(MainWindow).GetField("current",flags)!;
            var activationMethod=typeof(MainWindow).GetMethod("ActivationPlayer",flags)!;
            var showMethod=typeof(MainWindow).GetMethod("Show",flags)!;
            var playerWave=(WaveformView)typeof(MainWindow).GetField("waveform",flags)!.GetValue(main)!;
            currentField.SetValue(main,0);showMethod.Invoke(main,[playingState]);
            playerWave.SetPeaks([.2f,.8f,.3f]);
            for(int i=0;i<3;i++)
            {
                var target=(int)activationMethod.Invoke(main,[playingState,1])!;
                if(target!=0)throw new InvalidOperationException("Command cue stole the playing waveform target.");
                currentField.SetValue(main,target);showMethod.Invoke(main,[playingState]);
                if(playerWave.Visibility!=Visibility.Visible)throw new InvalidOperationException("Playing waveform was hidden by a command cue.");
            }
            var otherAudio=playingState with{Slots=[playingState.Slots[0],new(1,"Other audio","Stopped",0,6,1,0,null,false)],Project=playingState.Project! with{Slots=[playingState.Project!.Slots[0],new(){Action=SlotAction.Audio,File="other.wav",Markers=[new(){Seconds=3,Label="B"}]}]}};
            snapshotField.SetValue(main,otherAudio);
            var markerField=typeof(WaveformView).GetField("markers",flags)!;
            var inkField=typeof(WaveformView).GetField("markerInk",flags)!;
            playerWave.Measure(new Size(500,120));playerWave.Arrange(new Rect(0,0,500,120));
            foreach(int target in new[]{1,0,1,0})
            {
                currentField.SetValue(main,target);showMethod.Invoke(main,[otherAudio]);playerWave.SetPeaks([.1f,.5f,.2f]);
                if(((AudioMarker[])markerField.GetValue(playerWave)!).Single().Label!=(target==0?"A":"B") || ((Array)inkField.GetValue(playerWave)!).Length!=1)throw new InvalidOperationException("Audio slot switching lost or retained stale waveform marker ink.");
            }
            main.Close();
            if(!closeSignal.WaitOne(100))throw new InvalidOperationException("Closing the main window did not signal shutdown.");
        }
        var window=new Window();
        try
        {
            WindowAppearance.Apply(window);
            if(window.Icon is not BitmapSource icon || icon.PixelWidth<512)throw new InvalidOperationException("Window PNG icon is missing.");
            if(new WindowInteropHelper(window).EnsureHandle()==IntPtr.Zero)throw new InvalidOperationException("Window creation failed.");
        }
        finally{window.Close();app.Shutdown();}
        System.IO.Directory.CreateDirectory(Log.Root);
        var rangeWave=new WaveformView();rangeWave.SetPeaks([.8f,.8f]);rangeWave.SetMarkers([a,b],5);
        rangeWave.Measure(new Size(200,80));rangeWave.Arrange(new Rect(0,0,200,80));rangeWave.SetRegions(captureState.Project!.Slots[0],5);rangeWave.UpdateLayout();
        var rangeBitmap=new RenderTargetBitmap(200,80,96,96,PixelFormats.Pbgra32);rangeBitmap.Render(rangeWave);var rangePixels=new byte[200*80*4];rangeBitmap.CopyPixels(rangePixels,200*4,0);
        int outsideRange=(45*200+10)*4,insideRange=(45*200+100)*4;
        if(Math.Abs(rangePixels[insideRange]-0xDE)>2 || Math.Abs(rangePixels[insideRange+1]-0xD8)>2 || Math.Abs(rangePixels[insideRange+2]-0xD4)>2)throw new InvalidOperationException("Loop waveform is not light gray.");
        if(Math.Abs(rangePixels[outsideRange]-0xB1)>2 || Math.Abs(rangePixels[outsideRange+1]-0xB9)>2 || Math.Abs(rangePixels[outsideRange+2]-0x75)>2)throw new InvalidOperationException("Waveform outside the loop changed color.");
        rangeWave.SetRegions(null,5);
        // InvalidateVisual schedules the redraw; flush layout before sampling the retained visual.
        rangeWave.UpdateLayout();rangeBitmap.Clear();rangeBitmap.Render(rangeWave);rangeBitmap.CopyPixels(rangePixels,200*4,0);
        if(Math.Abs(rangePixels[insideRange]-0xB1)>2 || Math.Abs(rangePixels[insideRange+1]-0xB9)>2 || Math.Abs(rangePixels[insideRange+2]-0x75)>2)throw new InvalidOperationException("Removing the loop did not restore waveform color.");
        rangeWave.SetPosition(.75);
        rangeWave.UpdateLayout();rangeBitmap.Clear();rangeBitmap.Render(rangeWave);rangeBitmap.CopyPixels(rangePixels,200*4,0);
        if(rangePixels[insideRange]!=0x20 || rangePixels[insideRange+1]!=0xA5 || rangePixels[insideRange+2]!=0xDA)
            throw new InvalidOperationException("Elapsed waveform is not goldenrod.");
        var trimCheckDialog=new MarkerWindow(0,captureState,0,null,_=>Task.FromResult(new Reply(true)),_=>Task.CompletedTask);
        if(!LogicalChildren(trimCheckDialog).OfType<System.Windows.Controls.Expander>().Any(e=>e.Header?.ToString()==L.T("Inizio e fine traccia")))throw new InvalidOperationException("Track trim controls are missing.");
        trimCheckDialog.Close();
        System.IO.File.WriteAllText(System.IO.Path.Combine(Log.Root,"ui-check-success.json"),System.Text.Json.JsonSerializer.Serialize(new{version=AppUpdates.Current.ToString(2),passed=true,platform=Environment.OSVersion.ToString(),checks=new[]{"themed checkbox checked/unchecked/indeterminate","logo rasterization","slot editor roundtrip","MIDI volume settings","marker trigger editors","empty player without cursor","dark scrollbar corner","two-axis scrolling","waveform resize","project browser layout","marker window","audio editor modes, dark tab layout and resized gain scale in four languages; zoomed point add/move/delete, reset during drag and 64-point rendering","direct quick marker request in all playback states","fixed volume editor","package assignment and library window","quick marker insertion in applied loop","cursor-following marker field","loop controls without checkbox","command-only pad presentation","playing waveform retained after command cues","close signals","window icon"}}));
        return 0;
    }
}
