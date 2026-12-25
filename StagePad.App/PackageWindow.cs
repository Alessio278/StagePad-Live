using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StagePad.Core;

namespace StagePad.App;

internal sealed class PackagePicker : StackPanel
{
    private readonly List<CheckBox> boxes=[];
    public event Action? Changed;
    public void Set(CommandPackage[] packages,string[] selected)
    {
        boxes.Clear();Children.Clear();
        if(packages.Length==0){Children.Add(new TextBlock{Text="Nessun pacchetto. Creali nella LIBRERIA COMANDI.",TextWrapping=TextWrapping.Wrap});return;}
        // Preserve the selected order from the project, then append newly selected packages in library order.
        var sorted=packages.OrderBy(p=>Array.IndexOf(selected,p.Id) is int index && index>=0?index:int.MaxValue);
        foreach(var package in sorted)
        {
            var box=new CheckBox{Content=$"{package.Name}  |  MIDI {package.Midi.Length}  OSC {package.Osc.Length}",Tag=package.Id,IsChecked=selected.Contains(package.Id),Margin=new Thickness(0,4,0,4),Foreground=Brushes.White};
            box.Checked+=(_,_)=>Changed?.Invoke();box.Unchecked+=(_,_)=>Changed?.Invoke();boxes.Add(box);Children.Add(box);
        }
    }
    public string[] Read()=>boxes.Where(b=>b.IsChecked==true).Select(b=>(string)b.Tag).ToArray();
}

internal sealed class PackageWindow : Window
{
    private readonly Func<Request,Task<Reply>> send;
    private StateInfo state;
    private readonly ListBox list=new(){MinWidth=215,Background=Brushes.Transparent,Foreground=Brushes.White};
    private readonly TextBox name=new(){MaxLength=64};
    private readonly StackPanel midiHost=new(),oscHost=new(),form=new();
    private readonly TextBlock notice=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Orange,Margin=new Thickness(0,8,0,8)};
    private readonly List<MidiCommandEditor> midi=[];
    private readonly List<OscCommandEditor> osc=[];
    private string? id;private bool busy,refreshing;
    private CommandPackage[] Library=>state.Project!.CommandLibrary;
    public PackageWindow(StateInfo initial,Func<Request,Task<Reply>> send)
    {
        state=initial;this.send=send;WindowAppearance.Apply(this);
        Title="Libreria comandi MIDI / OSC";Width=1020;Height=740;MinWidth=700;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(11,17,26));Foreground=Brushes.White;
        var root=new DockPanel{Margin=new Thickness(20)};Content=root;
        var header=new TextBlock{Text="LIBRERIA COMANDI",FontSize=24,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);bottom.Children.Add(notice);
        var buttons=new WrapPanel();bottom.Children.Add(buttons);buttons.Children.Add(CommandForm.Button("Salva pacchetto",async()=>await Save()));buttons.Children.Add(CommandForm.Button("Elimina pacchetto",async()=>await Delete()));buttons.Children.Add(CommandForm.Button("Fatto",Close));
        var left=new DockPanel{Width=235,Margin=new Thickness(0,0,14,0)};DockPanel.SetDock(left,Dock.Left);root.Children.Add(left);
        var actions=new StackPanel();DockPanel.SetDock(actions,Dock.Top);left.Children.Add(actions);actions.Children.Add(CommandForm.Button("Nuovo pacchetto",()=>Edit(new())));actions.Children.Add(CommandForm.Button("Duplica selezionato",()=>{if(list.SelectedItem is CommandPackage p)Edit(p with{Id=Guid.NewGuid().ToString("N"),Name=(p.Name.Length>54?p.Name[..54]:p.Name)+" copia"});}));left.Children.Add(list);
        root.Children.Add(new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        form.Children.Add(CommandForm.Row("Nome pacchetto",name));form.Children.Add(new TextBlock{Text="MIDI",FontSize=17,Margin=new Thickness(0,16,0,6),Foreground=CommandForm.Accent});form.Children.Add(midiHost);form.Children.Add(CommandForm.Button("Aggiungi comando MIDI",()=>{if(midi.Count<16)AddMidi(state.Project!.CommandDefaults.Midi());}));
        form.Children.Add(new TextBlock{Text="OSC",FontSize=17,Margin=new Thickness(0,16,0,6),Foreground=CommandForm.Accent});form.Children.Add(oscHost);form.Children.Add(CommandForm.Button("Aggiungi comando OSC",()=>{if(osc.Count<16)AddOsc(state.Project!.CommandDefaults.Osc());}));
        form.Children.Add(new TextBlock{Text="Le due sequenze partono insieme; i ritardi sono cumulativi per protocollo. Le modifiche aggiorneranno tutte le assegnazioni.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,10,0,0)});
        list.DisplayMemberPath=nameof(CommandPackage.Name);list.SelectionChanged+=(_,_)=>{if(!refreshing && !busy && list.SelectedItem is CommandPackage p)Edit(p);};Refresh(null);Edit(new());
        L.Apply(this);
    }
    private void Refresh(string? selected)
    {
        refreshing=true;list.ItemsSource=Library;list.SelectedItem=Library.FirstOrDefault(p=>p.Id==selected);refreshing=false;
    }
    private void Edit(CommandPackage p)
    {
        if(busy)return;id=p.Id;name.Text=p.Name;midi.Clear();osc.Clear();midiHost.Children.Clear();oscHost.Children.Clear();
        foreach(var m in p.Midi)AddMidi(m);foreach(var o in p.Osc)AddOsc(o);notice.Text="";
    }
    private static void Move<T>(List<T> editors,Panel panel,T editor,int direction) where T:UIElement
    {int old=editors.IndexOf(editor),next=old+direction;if(old<0 || next<0 || next>=editors.Count)return;editors.RemoveAt(old);editors.Insert(next,editor);panel.Children.Remove(editor);panel.Children.Insert(next,editor);}
    private void AddMidi(MidiSettings m){MidiCommandEditor? editor=null;editor=new MidiCommandEditor(m,()=>{midi.Remove(editor!);midiHost.Children.Remove(editor);},d=>Move(midi,midiHost,editor!,d));midi.Add(editor);midiHost.Children.Add(editor);}
    private void AddOsc(OscCommand o){OscCommandEditor? editor=null;editor=new OscCommandEditor(o,()=>{osc.Remove(editor!);oscHost.Children.Remove(editor);},d=>Move(osc,oscHost,editor!,d));osc.Add(editor);oscHost.Children.Add(editor);}
    private async Task Save()
    {
        if(busy || id==null)return;
        try{var p=new CommandPackage{Id=id,Name=name.Text.Trim(),Midi=midi.Select(m=>m.Read()).ToArray(),Osc=osc.Select(o=>o.Read()).ToArray()};var next=Library.Any(x=>x.Id==id)?Library.Select(x=>x.Id==id?p:x).ToArray():[..Library,p];await Apply(next,id);}
        catch(Exception ex){notice.Text=L.Message(ex.Message);}
    }
    private async Task Delete()
    {
        if(busy || id==null || !Library.Any(p=>p.Id==id))return;
        if(MessageBox.Show(this,"Eliminare il pacchetto? I pacchetti assegnati devono prima essere scollegati.",Title,MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        try{await Apply(Library.Where(p=>p.Id!=id).ToArray(),null);}catch(Exception ex){notice.Text=L.Message(ex.Message);}
    }
    private async Task Apply(CommandPackage[] next,string? selected)
    {
        CommandPackages.ValidateLibrary(next);busy=true;form.IsEnabled=list.IsEnabled=false;
        try
        {
            var reply=await send(new("command-library",Origin:state.Instance,Epoch:state.ProjectRevision,CommandLibrary:next));
            if(!reply.Ok){notice.Text=L.Message(reply.Error??"Comando non riuscito.");return;}
            StateInfo? updated=null;for(int retry=0;retry<20;retry++){var snapshot=await send(new("state"));if(snapshot.State is {} current && current.Instance==state.Instance && current.ProjectRevision>state.ProjectRevision){updated=current;break;}await Task.Delay(100);}
            if(updated==null){notice.Text="Salvataggio accettato. Riapri la libreria per aggiornare lo stato.";return;}state=updated;Refresh(selected);notice.Text=L.T("Pacchetto salvato.");
            if(selected==null){busy=false;Edit(new());notice.Text=L.T("Pacchetto eliminato.");}
        }
        finally{busy=false;form.IsEnabled=list.IsEnabled=true;}
    }
}
