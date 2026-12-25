using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StagePad.Core;
namespace StagePad.App;
internal sealed class MarkerWindow : Window
{
    public int Slot {get;}
    private readonly string instance;
    private readonly int revision;
    private readonly double duration;
    private readonly Func<Request,Task<Reply>> send;
    private readonly Func<AudioMarker,Task> seek;
    private readonly ListBox list=new(){SelectionMode=SelectionMode.Extended,MinHeight=80,Background=new SolidColorBrush(Color.FromRgb(11,17,26)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
    private readonly StackPanel form=new(),playbackForm=new(),envelopeForm=new();
    private readonly WaveformView editorWave=new(){MarkerDragEnabled=true};
    private readonly EnvelopeView envelope;
    private readonly TextBox startTime=new(),endTime=new(),fadeIn=new(),fadeOut=new();
    private VolumePoint[]? shownEnvelope;private (int,int)? shownFades;private bool waveReady,waveLoading;private long nextWaveRetry;private double? chosenPosition;
    private readonly TextBox time=new(),label=new(){MaxLength=64};
    private readonly TextBlock notice=new(){Foreground=Brushes.Orange,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly TextBlock count=new(){Foreground=Brushes.LightSlateGray};
    private string? saveCaption,removeCaption;
    private readonly Button save=new(){Content="Salva marker"},remove=new(){Content="Elimina marker"};
    private readonly StackPanel colorHost=new();
    private readonly TextBlock batchHint=new(){Foreground=Brushes.MediumAquamarine,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6),Visibility=Visibility.Collapsed};
    private TimelineViewport viewport=TimelineViewport.Full;
    internal void SetViewport(TimelineViewport value){viewport=value;editorWave.SetViewport(value);envelope.SetViewport(value);}
    private AudioMarker[] Selection()=>list.SelectedItems.OfType<ListBoxItem>().Select(item=>(AudioMarker)item.Tag).ToArray();
    private readonly ComboBox loopStart=new(){ToolTip="Scegli il marker da cui riparte il loop."},loopEnd=new(){ToolTip="Scegli il marker che chiude il loop."},trimStart=new(){ToolTip="Scegli il marker da cui parte la traccia."},trimEnd=new(){ToolTip="Scegli il marker in cui termina la traccia."};
    private MarkerTrim? shownTrim;
    private bool trimInitialized;
    private readonly TextBlock trimStatus=new(){Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock loopStatus=new(){Foreground=Brushes.MediumAquamarine,TextWrapping=TextWrapping.Wrap};
    private MarkerLoop? shownLoop;
    private readonly StackPanel triggerHost=new();
    private readonly PackagePicker packagePicker=new();
    private MidiCommandEditor? midiTrigger;
    private OscCommandEditor? oscTrigger;
    private bool loopInitialized;
    private AudioMarker[] shown=[];
    private string? editId,deleteId;
    private string color="#75E2C1";
    private bool busy,stale,showLocked,followCursor;
    private StateInfo? latestState;
    private double currentPosition;
    public MarkerWindow(int slot,StateInfo state,double position,string? selected,Func<Request,Task<Reply>> send,Func<AudioMarker,Task> seek)
    {
        Slot=slot;this.send=send;this.seek=seek;instance=state.Instance;revision=state.Slots[slot].Revision;duration=state.Slots[slot].Duration;envelope=new EnvelopeView(duration){Visibility=Visibility.Collapsed};
        WindowAppearance.Apply(this);Title="Editor audio";Width=960;Height=730;MinWidth=680;MinHeight=560;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=Math.Max(MinWidth,Math.Min(Width,SystemParameters.WorkArea.Width-32));Height=Math.Max(MinHeight,Math.Min(Height,SystemParameters.WorkArea.Height-32));
        Background=new SolidColorBrush(Color.FromRgb(11,17,26));Foreground=Brushes.White;
        Resources.Add(typeof(Expander),FindResource("AudioEditorExpander"));
        var root=new DockPanel{Margin=new Thickness(16),ClipToBounds=true};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text=$"{slot+1:00} · {state.Slots[slot].Name}",FontSize=20,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brushes.White});
        var metadata=new WrapPanel{Margin=new Thickness(0,4,0,0)};count.Margin=loopStatus.Margin=new Thickness(0,0,16,0);metadata.Children.Add(count);metadata.Children.Add(loopStatus);L.Preserve(loopStatus);metadata.Children.Add(trimStatus);L.Preserve(trimStatus);header.Children.Add(metadata);
        var bottom=new Grid{Margin=new Thickness(0,8,0,0)};bottom.ColumnDefinitions.Add(new());bottom.ColumnDefinitions.Add(new(){Width=GridLength.Auto});DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        notice.Margin=new Thickness(0,0,12,0);notice.VerticalAlignment=VerticalAlignment.Center;bottom.Children.Add(notice);L.Preserve(notice);
        var done=CommandForm.Button("Fatto",Close);done.MinWidth=116;done.Margin=new Thickness(0);Grid.SetColumn(done,1);bottom.Children.Add(done);
        var zoomRow=new DockPanel{Margin=new Thickness(0,0,0,6),LastChildFill=true};DockPanel.SetDock(zoomRow,Dock.Top);root.Children.Add(zoomRow);
        Button zoomOut=CommandForm.Button("−",()=>{}),zoomIn=CommandForm.Button("+",()=>{}),zoomReset=CommandForm.Button("1×",()=>{});
        zoomOut.ToolTip="Riduci zoom";zoomIn.ToolTip="Ingrandisci forma d’onda";zoomReset.ToolTip="Mostra traccia intera";
        foreach(var button in new[]{zoomOut,zoomIn,zoomReset}){button.Margin=new Thickness(0,0,4,0);button.MinWidth=34;DockPanel.SetDock(button,Dock.Left);zoomRow.Children.Add(button);}
        var zoomLabel=new TextBlock{Foreground=Brushes.LightSlateGray,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};L.Preserve(zoomLabel);DockPanel.SetDock(zoomLabel,Dock.Right);zoomRow.Children.Add(zoomLabel);
        var pan=new Slider{Minimum=0,Maximum=1,Value=0,Margin=new Thickness(4,0,4,0),VerticalAlignment=VerticalAlignment.Center,ToolTip="Scorri la forma d’onda"};zoomRow.Children.Add(pan);
        bool changingZoom=false;
        void View(TimelineViewport value){changingZoom=true;SetViewport(value);pan.Maximum=value.Zoom>1?1-value.Span:1;pan.Value=value.Start;pan.IsEnabled=value.Zoom>1;pan.Opacity=pan.IsEnabled?1:.35;zoomOut.IsEnabled=value.Zoom>1;zoomIn.IsEnabled=value.Zoom<TimelineViewport.MaximumZoom;zoomReset.IsEnabled=value.Zoom>1;zoomLabel.Text=$"{value.Zoom:0.#}×   {AudioMarkers.Format(value.Start*duration)} - {AudioMarkers.Format(value.End*duration)}";changingZoom=false;}
        zoomOut.Click+=(_,_)=>View(viewport.WithZoom(viewport.Zoom/2,.5));zoomIn.Click+=(_,_)=>View(viewport.WithZoom(viewport.Zoom*2,.5));zoomReset.Click+=(_,_)=>View(TimelineViewport.Full);
        pan.ValueChanged+=(_,_)=>{if(!changingZoom)View(new(pan.Value,viewport.Span));};View(TimelineViewport.Full);
        var waveGrid=new Grid{Height=180,Margin=new Thickness(0,0,0,10),ClipToBounds=true};waveGrid.Children.Add(editorWave);waveGrid.Children.Add(envelope);DockPanel.SetDock(waveGrid,Dock.Top);root.Children.Add(waveGrid);
        root.SizeChanged+=(_,e)=>waveGrid.Height=Math.Clamp(e.NewSize.Height-475,112,200);
        waveGrid.PreviewMouseWheel+=(_,e)=>{if((System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)==0 || editorWave.IsMouseCaptured || envelope.IsMouseCaptured)return;double anchor=Math.Clamp(e.GetPosition(editorWave).X/Math.Max(1,editorWave.ActualWidth),0,1);View(viewport.WithZoom(viewport.Zoom*(e.Delta>0?2:.5),anchor));e.Handled=true;};
        var tabs=new TabControl{Style=(Style)FindResource("AudioEditorTabs"),ItemContainerStyle=(Style)FindResource("AudioEditorTab")};root.Children.Add(tabs);
        list.ItemContainerStyle=(Style)FindResource("AudioEditorMarkerItem");
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        var body=new Grid();body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});body.ColumnDefinitions.Add(new(){Width=new GridLength(1.6,GridUnitType.Star)});
        var markerList=new DockPanel();var multiHelp=new TextBlock{Text="Ctrl / Shift: selezione multipla",Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,0,0,5),TextWrapping=TextWrapping.Wrap};DockPanel.SetDock(multiHelp,Dock.Top);markerList.Children.Add(multiHelp);markerList.Children.Add(list);body.Children.Add(markerList);
        var markerTab=new TabItem{Header="Marker",Content=body};var playbackTab=new TabItem{Header="Riproduzione",Content=new ScrollViewer{Content=playbackForm,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};var envelopeTab=new TabItem{Header="Automazione volume",Content=new ScrollViewer{Content=envelopeForm,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};tabs.Items.Add(markerTab);tabs.Items.Add(playbackTab);tabs.Items.Add(envelopeTab);
        tabs.SelectionChanged+=(_,e)=>{if(!ReferenceEquals(e.Source,tabs))return;bool volumeMode=tabs.SelectedItem==envelopeTab;editorWave.MarkerDragEnabled=tabs.SelectedItem==markerTab;editorWave.Margin=volumeMode?new Thickness(EnvelopeView.PlotLeft,0,EnvelopeView.PlotRight,0):new Thickness(0);editorWave.IsHitTestVisible=!volumeMode;envelope.Visibility=volumeMode?Visibility.Visible:Visibility.Collapsed;};
        tabs.SelectedIndex=0;
        editorWave.AddMarkerRequested+=async fraction=>{tabs.SelectedItem=markerTab;await AddAt(fraction*duration);};editorWave.EditMarkerRequested+=id=>{tabs.SelectedItem=markerTab;Choose(id);};editorWave.MarkerMoved+=async(id,fraction)=>await MoveMarker(id,fraction*duration);editorWave.SeekRequested+=fraction=>{chosenPosition=fraction*duration;editorWave.SetPosition(fraction);notice.Text="Posizione selezionata: "+AudioMarkers.Format(chosenPosition.Value);if(tabs.SelectedItem==markerTab && editId==null)time.Text=AudioMarkers.Format(chosenPosition.Value);};
        var markerDetails=new DockPanel{Margin=new Thickness(14,0,0,0)};Grid.SetColumn(markerDetails,1);body.Children.Add(markerDetails);
        var formScroll=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var next=CommandForm.Button("+ Marker",async()=>await AddAt(chosenPosition??CursorPosition()));form.Children.Add(next);form.Children.Add(batchHint);L.Preserve(batchHint);
        form.Children.Add(CommandForm.Row("Posizione · hh:mm:ss.fff",time));form.Children.Add(CommandForm.Row("Etichetta marker",label));form.Children.Add(CommandForm.Row("Colore marker",colorHost));
        var triggerForm=new StackPanel();var triggerButtons=new WrapPanel();
        triggerButtons.Children.Add(CommandForm.Button("Aggiungi trigger MIDI",()=>{if(midiTrigger==null){SetMidi(latestState?.Project?.CommandDefaults.Midi()??new());L.Apply(triggerHost);}}));
        triggerButtons.Children.Add(CommandForm.Button("Aggiungi trigger OSC",()=>{if(oscTrigger==null){SetOsc(latestState?.Project?.CommandDefaults.Osc()??new());L.Apply(triggerHost);}}));
        triggerForm.Children.Add(new TextBlock{Text="Pacchetti assegnati (sostituiscono i trigger legacy)"});triggerForm.Children.Add(packagePicker);
        triggerForm.Children.Add(triggerButtons);triggerForm.Children.Add(triggerHost);
        triggerForm.Children.Add(new TextBlock{Text="Invio al passaggio del marker, anche a ogni giro del loop. Il salto manuale non invia i trigger saltati. Le note MIDI hanno Note Off automatico. Le destinazioni MIDI sono quelle dello show.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,FontSize=12});
        var triggerExpander=new Expander{Header="Trigger MIDI / OSC",Content=triggerForm,Foreground=Brushes.White,Margin=new Thickness(0,8,0,0)};form.Children.Add(triggerExpander);
        var actions=new Grid{Margin=new Thickness(0,8,0,0)};actions.ColumnDefinitions.Add(new());actions.ColumnDefinitions.Add(new());save.Margin=new Thickness(0,0,4,0);remove.Margin=new Thickness(4,0,0,0);actions.Children.Add(save);Grid.SetColumn(remove,1);actions.Children.Add(remove);DockPanel.SetDock(actions,Dock.Bottom);markerDetails.Children.Add(actions);markerDetails.Children.Add(formScroll);
        form.Children.Add(new TextBlock{Text="Doppio clic su un marker per saltare al punto. Le modifiche sono salvate nello show.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,FontSize=12,Margin=new Thickness(0,10,0,0)});
        var trimForm=new StackPanel{Margin=new Thickness(0,10,0,0)};
        trimForm.Children.Add(CommandForm.Row("Inizio traccia (hh:mm:ss.fff)",startTime));trimForm.Children.Add(CommandForm.Row("Fine traccia (hh:mm:ss.fff)",endTime));
        var cursorButtons=new WrapPanel();cursorButtons.Children.Add(CommandForm.Button("Inizio alla posizione selezionata",()=>startTime.Text=AudioMarkers.Format(chosenPosition??CursorPosition())));cursorButtons.Children.Add(CommandForm.Button("Fine alla posizione selezionata",()=>endTime.Text=AudioMarkers.Format(chosenPosition??CursorPosition())));trimForm.Children.Add(cursorButtons);
        trimForm.Children.Add(CommandForm.Button("Applica taglio",async()=>await SaveTrim(false)));
        trimForm.Children.Add(CommandForm.Button("Ripristina traccia intera",async()=>await SaveTrim(true)));
        trimForm.Children.Add(new TextBlock{Text="Il taglio limita la riproduzione senza modificare il file originale. Ferma lo slot prima di applicarlo. Il loop deve restare dentro il tratto scelto.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,FontSize=12,Margin=new Thickness(0,8,0,0)});
        playbackForm.Children.Add(new Expander{Header="Inizio e fine traccia",Content=trimForm,IsExpanded=true,Foreground=Brushes.White,Margin=new Thickness(0,8,0,0)});
        var legacyTrim=new StackPanel();legacyTrim.Children.Add(CommandForm.Row("Inizio da marker",trimStart));legacyTrim.Children.Add(CommandForm.Row("Fine da marker",trimEnd));legacyTrim.Children.Add(CommandForm.Button("Applica taglio da marker",async()=>await SaveTrim(false,false)));playbackForm.Children.Add(new Expander{Header="Taglio da marker (opzionale)",Content=legacyTrim,Foreground=Brushes.White});
        playbackForm.Children.Add(CommandForm.Row("Fade in (ms)",fadeIn));playbackForm.Children.Add(CommandForm.Row("Fade out (ms)",fadeOut));playbackForm.Children.Add(CommandForm.Button("Applica fade",async()=>await SaveAudio(false)));
        var loopForm=new StackPanel{Margin=new Thickness(0,10,0,0)};
        loopForm.Children.Add(CommandForm.Row("Inizio loop",loopStart));loopForm.Children.Add(CommandForm.Row("Fine loop",loopEnd));
        loopForm.Children.Add(CommandForm.Button("Applica loop",async()=>await SaveLoop(false)));
        loopForm.Children.Add(CommandForm.Button("Rimuovi loop",async()=>await SaveLoop(true)));
        loopForm.Children.Add(new TextBlock{Text="Play avvia la traccia dal marker iniziale del loop. La pausa conserva la posizione. Ferma lo slot per applicare o rimuovere il loop. Rimuovilo prima di spostare o eliminare i due marker. Il tratto viene preparato in RAM entro il budget impostato.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,FontSize=12,Margin=new Thickness(0,8,0,0)});
        playbackForm.Children.Add(new Expander{Header="Loop tra marker",Content=loopForm,Foreground=Brushes.White,Margin=new Thickness(0,14,0,0)});
        envelopeForm.Children.Add(new TextBlock{Text="Gli estremi sono già presenti: trascinali in verticale. Clic per aggiungere punti, clic destro per rimuovere i punti interni. Ctrl + rotella per lo zoom. Il 100% conserva il volume dello slot.",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
        var envelopeActions=new WrapPanel();envelopeActions.Children.Add(CommandForm.Button("Applica automazione",async()=>await SaveAudio(true)));envelopeActions.Children.Add(CommandForm.Button("Azzera inviluppo",()=>envelope.SetPoints([])));envelopeForm.Children.Add(envelopeActions);
        list.SelectionChanged+=(_,_)=>{if(busy)return;deleteId=null;var selection=Selection();if(selection.Length==1)Edit(selection[0]);else if(selection.Length>1){if(editId==null || !selection.Any(m=>m.Id==editId))Edit(selection[0]);triggerExpander.IsExpanded=true;Buttons();}else New(currentPosition);};
        list.MouseDoubleClick+=async(_,_)=>{if(list.SelectedItems.Count==1 && list.SelectedItem is ListBoxItem item && item.Tag is AudioMarker marker)try{await seek(marker);}catch(Exception ex){notice.Text=L.Message(ex.Message);}};
        save.Click+=async(_,_)=>await Save();remove.Click+=async(_,_)=>await Delete();
        Update(state);New(position);if(selected!=null)Choose(selected);L.Apply(this);L.Preserve(count);
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Close();};
    }
    private async Task RefreshEditorWave()
    {waveLoading=true;try{var reply=await send(new("wave",Slot,Origin:instance,SourceRevision:revision));if(!stale && WaveformIdentity.Accepts(new(instance,Slot,revision),reply.Ok,reply.WaveInstance,reply.WaveSlot,reply.WaveRevision,reply.WaveReady,reply.Peaks)){editorWave.SetPeaks(reply.Peaks!);waveReady=true;}}catch(Exception ex){notice.Text=L.Message(ex.Message);}finally{waveLoading=false;nextWaveRetry=Environment.TickCount64+1000;}}
    private async Task MoveMarker(string id,double seconds)
    {if(busy || stale || showLocked || shown.FirstOrDefault(m=>m.Id==id) is not {} marker)return;busy=true;Buttons();try{var reply=await send(new("marker-edit",Slot,Origin:instance,SourceRevision:revision,MarkerId:id,Marker:marker with{Seconds=Math.Clamp(seconds,0,duration)}));if(reply.Ok && (await send(new("state"))).State is {} snapshot){Update(snapshot);Choose(id);}notice.Text=reply.Ok?L.T("Marker spostato."):L.Message(reply.Error??"Comando non riuscito.");}catch(Exception ex){notice.Text=L.Message(ex.Message);}finally{busy=false;Buttons();}}
    private async Task SaveAudio(bool automation)
    {if(busy || stale || showLocked)return;try{Request request;if(automation){var points=envelope.Read();VolumeEnvelope.Validate(points,duration);request=new("audio-envelope",Slot,Origin:instance,SourceRevision:revision,VolumeEnvelope:points);}else{if(!int.TryParse(fadeIn.Text,out int a) || !int.TryParse(fadeOut.Text,out int b))throw new InvalidDataException("Fade in/out non validi.");request=new("audio-fades",Slot,Origin:instance,SourceRevision:revision,FadeInMs:a,FadeOutMs:b);}busy=true;Buttons();var reply=await send(request);notice.Text=reply.Ok?L.T("Modifiche audio salvate."):L.Message(reply.Error??"Comando non riuscito.");if(reply.Ok && (await send(new("state"))).State is {} snapshot)Update(snapshot);}catch(Exception ex){notice.Text=L.Message(ex.Message);}finally{busy=false;Buttons();}}
    private double CursorPosition()
    {
        if(latestState==null)return currentPosition;
        var slot=latestState.Slots[Slot];var settings=latestState.Project?.Slots[Slot];
        var loop=settings?.MarkerLoop;var markers=settings?.Markers??[];
        double start=loop is {Enabled:true}?markers.FirstOrDefault(m=>m.Id==loop.StartId)?.Seconds??0:0;
        double end=loop is {Enabled:true}?markers.FirstOrDefault(m=>m.Id==loop.EndId)?.Seconds??0:0;
        return UiPlaybackClock.Read(slot.Position,slot.Duration,slot.State=="Playing" && latestState.AudioError==null,slot.State=="Ended",latestState.RenderHeartbeat>0?latestState.RenderHeartbeat:latestState.Heartbeat,Environment.TickCount64,start,end,PlaybackLimits.Start(settings,duration),PlaybackLimits.End(settings,duration)).Position;
    }
    internal async Task AddAt(double position)
    {
        if(busy || stale || showLocked)return;
        New(position);await Save();followCursor=true;chosenPosition=null;
    }
    private void Choose(string id){foreach(ListBoxItem item in list.Items)if(item.Tag is AudioMarker m && m.Id==id){bool before=busy;busy=true;list.UnselectAll();item.IsSelected=true;busy=before;Edit(m);break;}}
    private void New(double position){bool before=busy;busy=true;list.UnselectAll();busy=before;editId=deleteId=null;time.Text=AudioMarkers.Format(Math.Clamp(position,0,duration));label.Text="Marker "+(shown.Length+1);SetColor("#75E2C1");SetTriggers(null,null);packagePicker.Set(latestState?.Project?.CommandLibrary??[],[]);notice.Text="";Buttons();}
    private void Edit(AudioMarker marker){followCursor=false;editId=marker.Id;deleteId=null;time.Text=AudioMarkers.Format(marker.Seconds);label.Text=marker.Label;SetColor(marker.Color);SetTriggers(marker.MidiTrigger,marker.OscTrigger);packagePicker.Set(latestState?.Project?.CommandLibrary??[],marker.CommandPackageIds);notice.Text="";Buttons();}
    private void SetTriggers(MidiSettings? midi,OscCommand? osc)
    {
        triggerHost.Children.Clear();midiTrigger=null;oscTrigger=null;
        if(midi!=null)SetMidi(midi);if(osc!=null)SetOsc(osc);
    }
    private void SetMidi(MidiSettings value)
    {
        midiTrigger=new MidiCommandEditor(latestState?.Project?.CommandDefaults.Resolve(value)??value,()=>{if(midiTrigger!=null)triggerHost.Children.Remove(midiTrigger);midiTrigger=null;},markerTrigger:true);triggerHost.Children.Add(midiTrigger);
    }
    private void SetOsc(OscCommand value)
    {
        oscTrigger=new OscCommandEditor(latestState?.Project?.CommandDefaults.Resolve(value)??value,()=>{if(oscTrigger!=null)triggerHost.Children.Remove(oscTrigger);oscTrigger=null;},markerTrigger:true);triggerHost.Children.Add(oscTrigger);
    }
    private void SetColor(string value){color=value;colorHost.Children.Clear();var picker=new ColorPicker(value);picker.Changed+=v=>color=v;colorHost.Children.Add(picker);}
    private void Buttons(){form.IsEnabled=!busy && !stale && !showLocked;
        bool audioEditable=!busy && !stale && !showLocked && latestState!=null && latestState.Slots[Slot].State is not ("Playing" or "Paused" or "Stopping") && !latestState.Slots[Slot].Loading;
        playbackForm.IsEnabled=envelopeForm.IsEnabled=envelope.IsEnabled=audioEditable;editorWave.IsEnabled=!busy && !stale && !showLocked;
        int selectedCount=list.SelectedItems.Count;bool multi=selectedCount>1;time.IsEnabled=label.IsEnabled=colorHost.IsEnabled=!multi;
        batchHint.Visibility=multi?Visibility.Visible:Visibility.Collapsed;if(multi)batchHint.Text=L.F("{0} marker selezionati: verranno sostituiti solo trigger MIDI/OSC e pacchetti.",selectedCount);
        save.IsEnabled=!busy && !stale && !showLocked && (multi || editId!=null || shown.Length<AudioMarkers.Maximum);remove.IsEnabled=!busy && !stale && !showLocked && (multi || editId!=null);
        string nextSave=multi?"Applica trigger":"Salva marker",nextRemove=deleteId!=null?"Conferma eliminazione":multi?"Elimina selezionati":"Elimina marker";
        if(saveCaption!=nextSave){saveCaption=nextSave;L.Bind(save,ContentControl.ContentProperty,nextSave);}
        if(removeCaption!=nextRemove){removeCaption=nextRemove;L.Bind(remove,ContentControl.ContentProperty,nextRemove);}}
    private async Task SaveBulk(AudioMarker[] selection)
    {
        try
        {
            var template=new AudioMarker{MidiTrigger=midiTrigger?.Read(),OscTrigger=oscTrigger?.Read(),CommandPackageIds=packagePicker.Read()};
            // Explicitly confirm replacement (including deliberately clearing triggers).
            if(MessageBox.Show(this,L.T("Sostituire tutti i trigger MIDI/OSC e i pacchetti dei marker selezionati?"),L.T("Applica trigger ai selezionati"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            if(busy || stale || showLocked)return;
            busy=true;Buttons();var reply=await send(new("marker-bulk-triggers",Slot,Origin:instance,SourceRevision:revision,Marker:template,MarkerIds:selection.Select(m=>m.Id).ToArray()));
            if(reply.Ok && (await send(new("state"))).State is {} updated)Update(updated);
            notice.Text=reply.Ok?L.T("Trigger aggiornati sui marker selezionati."):L.Message(reply.Error??"Comando non riuscito.");
        }
        catch(Exception ex){notice.Text=L.Message(ex.Message);}finally{busy=false;Buttons();}
    }
    private async Task Save()
    {
        if(busy || stale || showLocked)return;
        var selection=Selection();if(selection.Length>1){await SaveBulk(selection);return;}
        try
        {
            if(!AudioMarkers.TryParse(time.Text,out double seconds))throw new InvalidDataException("Posizione marker non valida. Usa hh:mm:ss.fff.");
            if(seconds<=duration+.0005)seconds=Math.Min(seconds,duration);
            var marker=new AudioMarker{Id=editId??Guid.NewGuid().ToString("N"),Seconds=seconds,Label=label.Text.Trim(),Color=color,MidiTrigger=midiTrigger?.Read(),OscTrigger=oscTrigger?.Read(),CommandPackageIds=packagePicker.Read()};AudioMarkers.Validate([marker],duration);
            busy=true;Buttons();var reply=await send(new(editId==null?"marker-add":"marker-edit",Slot,Origin:instance,Marker:marker,MarkerId:editId,SourceRevision:revision));
            if(reply.Ok)
            {
                editId=marker.Id;
                var snapshot=await send(new("state"));
                if(snapshot.State is {} state){Update(state);Choose(marker.Id);}
            }
            notice.Text=reply.Ok?L.T("Marker salvato."):L.Message(reply.Error??"Comando non riuscito.");
        }
        catch(Exception ex){notice.Text=L.Message(ex.Message);}
        finally{busy=false;Buttons();}
    }
    private async Task Delete()
    {
        if(busy || stale || showLocked)return;
        var ids=Selection().Select(m=>m.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();if(ids.Length==0 && editId!=null)ids=[editId];if(ids.Length==0)return;
        string key=string.Join("|",ids);if(deleteId!=key){deleteId=key;notice.Text=L.T(ids.Length>1?"Premi di nuovo per eliminare tutti i marker selezionati.":"Premi di nuovo per eliminare il marker selezionato.");Buttons();return;}
        busy=true;Buttons();
        try{var reply=await send(ids.Length>1?new("marker-bulk-delete",Slot,Origin:instance,MarkerIds:ids,SourceRevision:revision):new("marker-delete",Slot,Origin:instance,MarkerId:ids[0],SourceRevision:revision));if(reply.Ok){New(currentPosition);notice.Text=L.T(ids.Length>1?"Marker selezionati eliminati.":"Marker eliminato.");}else {deleteId=null;notice.Text=L.Message(reply.Error??"Comando non riuscito.");}}
        catch(Exception ex){notice.Text=L.Message(ex.Message);}
        finally{busy=false;Buttons();}
    }
    private static string? SelectedId(ComboBox choice)=>(choice.SelectedItem as ComboBoxItem)?.Tag as string;
    private void FillLoopChoices(string? start,string? end)
    {
        foreach(var choice in new[]{loopStart,loopEnd})
        {
            string? selected=ReferenceEquals(choice,loopStart)?start:end;choice.Items.Clear();
            foreach(var marker in shown)
            {
                var item=new ComboBoxItem{Tag=marker.Id,Content=AudioMarkers.Format(marker.Seconds)+"   "+marker.Label};L.Preserve(item);choice.Items.Add(item);if(marker.Id==selected)choice.SelectedItem=item;
            }
        }
    }
    private void FillTrimChoices(string? start,string? end)
    {
        foreach(var choice in new[]{trimStart,trimEnd})
        {
            string? selected=ReferenceEquals(choice,trimStart)?start:end;choice.Items.Clear();
            var original=new ComboBoxItem{Content=L.T(ReferenceEquals(choice,trimStart)?"Inizio file":"Fine file")};L.Preserve(original);choice.Items.Add(original);choice.SelectedItem=original;
            foreach(var marker in shown)
            {
                var item=new ComboBoxItem{Tag=marker.Id,Content=AudioMarkers.Format(marker.Seconds)+"   "+marker.Label};L.Preserve(item);choice.Items.Add(item);if(marker.Id==selected)choice.SelectedItem=item;
            }
        }
    }
    private async Task SaveTrim(bool restore,bool direct=true)
    {
        if(busy || stale || showLocked)return;
        try
        {
            MarkerTrim? trim=null;
            if(!restore && direct){if(!AudioMarkers.TryParse(startTime.Text,out var a) || !AudioMarkers.TryParse(endTime.Text,out var b))throw new InvalidDataException("Limiti temporali non validi.");if(b>duration+.0005)throw new InvalidDataException("Fine oltre la durata della traccia.");trim=new(StartSeconds:a,EndSeconds:Math.Min(b,duration));}
            else if(!restore)trim=new(SelectedId(trimStart),SelectedId(trimEnd));
            MarkerTrims.ValidateLoop(trim,latestState?.Project?.Slots[Slot].MarkerLoop,shown);if(trim is {StartId:null,EndId:null,StartSeconds:null,EndSeconds:null})trim=null;MarkerTrims.Frames(trim,shown,duration);
            busy=true;Buttons();notice.Text=L.T("Preparazione taglio in corso...");
            var reply=await send(new("marker-trim",Slot,Origin:instance,SourceRevision:revision,MarkerTrim:trim));
            notice.Text=reply.Ok?L.T("Limiti traccia aggiornati."):L.Message(reply.Error??"Comando non riuscito.");
            if(reply.Ok && (await send(new("state"))).State is {} snapshot)Update(snapshot);
        }
        catch(Exception ex){notice.Text=L.Message(ex.Message);}
        finally{busy=false;Buttons();}
    }
    private async Task SaveLoop(bool removeLoop)
    {
        if(busy || stale || showLocked)return;
        try
        {
            MarkerLoop? value=removeLoop?null:new(true,SelectedId(loopStart),SelectedId(loopEnd));
            MarkerLoops.Validate(value,shown);
            busy=true;Buttons();notice.Text=L.T("Preparazione loop in corso...");
            var reply=await send(new("marker-loop",Slot,Origin:instance,SourceRevision:revision,MarkerLoop:value));
            notice.Text=reply.Ok?L.T("Loop aggiornato."):L.Message(reply.Error??"Comando non riuscito.");
        }
        catch(Exception ex){notice.Text=L.Message(ex.Message);}
        finally{busy=false;Buttons();}
    }
    public void Update(StateInfo state)
    {
        stale=state.Instance!=instance || (uint)Slot>=state.Slots.Length || state.Slots[Slot].Revision!=revision;
        showLocked=state.ShowLocked;
        if(stale){notice.Text=L.T("La traccia è cambiata. Riapri la gestione marker.");Buttons();return;}
        double previousPosition=currentPosition;
        latestState=state;currentPosition=CursorPosition();
        if(Math.Abs(currentPosition-previousPosition)>.000001 && (editId==null || followCursor) && chosenPosition==null && !busy && !time.IsKeyboardFocusWithin)time.Text=AudioMarkers.Format(currentPosition);
        var slotSettings=state.Project?.Slots[Slot];var markers=slotSettings?.Markers??[];
        editorWave.SetMarkers(markers,duration);editorWave.SetRegions(slotSettings,duration);editorWave.SetPosition((chosenPosition??currentPosition)/duration);
        if(slotSettings!=null){if(shownEnvelope==null || !shownEnvelope.SequenceEqual(slotSettings.VolumeEnvelope)){shownEnvelope=slotSettings.VolumeEnvelope;envelope.SetPoints(shownEnvelope);}
         var fades=(slotSettings.FadeInMs,slotSettings.FadeOutMs);if(shownFades!=fades){shownFades=fades;fadeIn.Text=fades.Item1.ToString();fadeOut.Text=fades.Item2.ToString();}}
        if(!waveReady && !waveLoading && Environment.TickCount64>=nextWaveRetry)_=RefreshEditorWave();
        if(!AudioMarkers.Same(shown,markers))
        {
            string? start=SelectedId(loopStart),end=SelectedId(loopEnd);
            var a=SelectedId(trimStart);var b=SelectedId(trimEnd);shown=markers;FillLoopChoices(start,end);FillTrimChoices(a,b);var selected=Selection().Select(m=>m.Id).ToHashSet(StringComparer.Ordinal);
            bool oldBusy=busy;busy=true;list.Items.Clear();
            foreach(var marker in markers)
            {
                var row=new DockPanel{Margin=new Thickness(4,5,4,5)};
                var swatch=new Border{Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString(marker.Color)),Width=10,Height=18,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,10,0)};DockPanel.SetDock(swatch,Dock.Left);row.Children.Add(swatch);
                var text=new TextBlock{Text=AudioMarkers.Format(marker.Seconds)+"   "+marker.Label+(marker.MidiTrigger!=null?" · MIDI":"")+(marker.OscTrigger!=null?" · OSC":""),Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis};row.Children.Add(text);
                var item=new ListBoxItem{Content=row,Tag=marker,ToolTip=marker.Label+" · "+AudioMarkers.Format(marker.Seconds),HorizontalContentAlignment=HorizontalAlignment.Stretch};System.Windows.Automation.AutomationProperties.SetName(item,text.Text);list.Items.Add(item);if(selected.Contains(marker.Id))item.IsSelected=true;
            }
            busy=oldBusy;
            if(!busy && editId!=null && !shown.Any(m=>m.Id==editId)){var remaining=Selection();if(remaining.Length>0)Edit(remaining[0]);else New(currentPosition);}
        }
        var activeTrim=state.Project?.Slots[Slot].MarkerTrim;
        if(!trimInitialized || shownTrim!=activeTrim){trimInitialized=true;shownTrim=activeTrim;FillTrimChoices(activeTrim?.StartId,activeTrim?.EndId);startTime.Text=AudioMarkers.Format(PlaybackLimits.Start(slotSettings,duration));endTime.Text=AudioMarkers.Format(PlaybackLimits.End(slotSettings,duration));}
        trimStatus.Text=L.T(activeTrim==null?"Traccia intera":"Taglio attivo");
        var activeLoop=state.Project?.Slots[Slot].MarkerLoop;
        if(!loopInitialized || shownLoop!=activeLoop)
        {
            loopInitialized=true;shownLoop=activeLoop;
            FillLoopChoices(activeLoop?.StartId,activeLoop?.EndId);
        }
        loopStatus.Text=state.Slots[Slot].LoopPreparing?L.T("Preparazione loop in corso..."):activeLoop is {Enabled:true}?L.T("Loop attivo"):L.T("Loop disattivato");
        count.Text=L.F("{0} / 32 marker · durata {1}",shown.Length,AudioMarkers.Format(duration));Buttons();
        if(showLocked)notice.Text=L.T("SHOW LOCK: modifiche ai marker bloccate.");
    }
}
