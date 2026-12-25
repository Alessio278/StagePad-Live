using System.Text.Json;

namespace StagePad.Core;

public sealed record CommandPackage
{
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public string Name {get;init;}="Pacchetto";
    public MidiSettings[] Midi {get;init;}=[];
    public OscCommand[] Osc {get;init;}=[];
}

// Package references are stable IDs, not copied commands. Resolve on the control thread.
public static class CommandPackages
{
    public const int Maximum=64, MaximumReferences=8;
    private static void ValidateCommands(MidiSettings[] midi,OscCommand[] osc)
    {
        if(midi==null || osc==null || midi.Length>16 || osc.Length>16 || midi.Length+osc.Length==0)
            throw new InvalidDataException("Da 1 a 16 comandi per protocollo.");
        foreach(var m in midi)Projects.ValidateMidi(m);
        foreach(var o in osc)OscCodec.Validate(o);
        if(midi.Sum(m=>(long)m.DelayMs)>60000 || osc.Sum(o=>(long)o.DelayMs)>60000 || JsonSerializer.SerializeToUtf8Bytes(new{midi,osc}).Length>6000)
            throw new InvalidDataException("Sequenza troppo lunga o grande (60 secondi, 6000 byte).");
    }
    public static void ValidateLibrary(CommandPackage[]? packages)
    {
        if(packages==null || packages.Length>Maximum)throw new InvalidDataException("Libreria pacchetti non valida.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in packages)
        {
            if(p==null || !Guid.TryParseExact(p.Id,"N",out _) || !ids.Add(p.Id) || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length>64 || p.Name.Any(char.IsControl))
                throw new InvalidDataException("ID o nome pacchetto non valido.");
            ValidateCommands(p.Midi,p.Osc);
        }
        if(JsonSerializer.SerializeToUtf8Bytes(packages).Length>128000)throw new InvalidDataException("Libreria pacchetti troppo grande.");
    }
    public static void ValidateReferences(string[]? ids)
    {
        if(ids==null || ids.Length>MaximumReferences || ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length || ids.Any(id=>!Guid.TryParseExact(id,"N",out _)))
            throw new InvalidDataException("Riferimenti pacchetti non validi (massimo 8).");
    }
    public static (MidiSettings[] Midi,OscCommand[] Osc) Resolve(CommandPackage[] packages,string[] ids)
    {
        ValidateReferences(ids);
        if(ids.Length==0)return([],[]);
        var selected=ids.Select(id=>packages.FirstOrDefault(p=>p.Id==id)??throw new InvalidDataException("Pacchetto assegnato non trovato. Rimuovi prima le assegnazioni."));
        var resolved=selected.ToArray();var midi=resolved.SelectMany(p=>p.Midi).ToArray();var osc=resolved.SelectMany(p=>p.Osc).ToArray();
        ValidateCommands(midi,osc);return(midi,osc);
    }
    public static SlotSettings ResolveSlot(CommandPackage[] packages,SlotSettings s)
    {
        if(s.CommandPackageIds.Length==0)return s;
        if(s.Action==SlotAction.Marker)throw new InvalidDataException("+ Marker non può inviare pacchetti.");
        var commands=Resolve(packages,s.CommandPackageIds);
        return s with{Action=SlotActions.From(SlotActions.Audio(s.Action),commands.Midi.Length>0,commands.Osc.Length>0),MidiCommands=commands.Midi,OscCommands=commands.Osc,CommandPackageIds=[]};
    }
    public static SlotSettings Normalize(CommandPackage[] packages,SlotSettings s)=>s.CommandPackageIds.Length==0?s:s with{Action=ResolveSlot(packages,s).Action};
}
