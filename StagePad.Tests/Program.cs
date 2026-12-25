using StagePad.Core;
using System.Runtime.InteropServices;

int passed = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); passed++; Console.WriteLine("PASS: " + name); }
var watchdog=new WatchdogHealth();
Check(!watchdog.Observe(1000,1000) && !watchdog.Observe(250000,1000),"watchdog does not kill a child on its first stale probe after a long supervisor pause");
Check(!watchdog.Observe(251000,1000) && !watchdog.Observe(252000,251999) && watchdog.UnhealthyDurationMs==0,"heartbeat resumes after transient system pause");
watchdog.Reset();bool killed=false;
for(long now=1000;now<31000;now+=1000)killed|=watchdog.Observe(now,0);
Check(!killed && watchdog.Observe(31000,0),"continuous missing IPC heartbeat still recovers after 30 seconds");
watchdog.Reset();Check(!watchdog.Observe(40000,1000) && !watchdog.Observe(41000,1000) && !watchdog.Observe(44000,1000) && watchdog.Observe(45000,1000),"genuinely stale child still recovers after five seconds of confirmed stale observations");
watchdog.Reset();Check(!watchdog.Observe(40000,40000,true) && !watchdog.Observe(44000,44000,true) && watchdog.Observe(45000,45000,true),"dual device/render stall is still detected with fresh coordinator beat");
watchdog.Reset();Check(!watchdog.Observe(1000,0) && !watchdog.Observe(600000,0) && watchdog.UnhealthyDurationMs==0,"missing IPC evidence is cleared after a long global scheduling gap");
var mixer = new Mixer();
float[] output = new float[2048];
float[] audio = Enumerable.Range(0, 48000 * 2).Select(i => (float)Math.Sin(i / 30.0) * .1f).ToArray();
Check(mixer.Post(new(AudioOp.Install, 0, Source: new MemorySource(audio), Ticket: 1)), "install accepted");
mixer.Render(output); Check(mixer.AppliedTicket == 1 && mixer.View(0).State == VoiceState.Ready, "installation acknowledged");
mixer.Post(new(AudioOp.Play)); mixer.Render(output);
Check(mixer.View(0).Frame == 1024 && output.Any(x => x != 0), "play advances in frames");
mixer.Post(new(AudioOp.Pause)); mixer.Render(output);
Check(mixer.View(0).Frame == 1024 && output.All(x => x == 0), "pause preserves exact cursor");
mixer.Post(new(AudioOp.Play)); mixer.Render(output);
Check(mixer.View(0).Frame == 2048, "resume continues exact cursor");
mixer.Post(new(AudioOp.Stop)); mixer.Render(output); mixer.Render(output);
Check(mixer.View(0).Frame == 0 && output.All(x => x == 0), "stop resets cursor");
for (int i = 0; i < 16; i++) { mixer.Post(new(AudioOp.Install, i, Source: new MemorySource(audio))); mixer.Post(new(AudioOp.Play, i)); }
mixer.Render(output);
Check(Enumerable.Range(0,16).All(i => mixer.View(i).State == VoiceState.Playing), "16 simultaneous voices");
Check(output.All(x => float.IsFinite(x) && Math.Abs(x) <= 1), "finite output and clipping guard");
int filled = 0; while (mixer.Post(new(AudioOp.Play))) filled++;
Check(filled > 0 && filled <= 512, "bounded control queue");
mixer.Panic(); for (int i = 0; i < 12; i++) mixer.Render(output);
Check(Enumerable.Range(0,16).All(i => mixer.View(i).State != VoiceState.Playing) && output.All(x => x == 0), "panic survives saturated queue and cancels delayed starts");
mixer.Freeze(true); mixer.Post(new(AudioOp.Play)); mixer.Render(output);
Check(mixer.View(0).Frame == 0 && output.All(x => x == 0), "device loss freezes cursor");
mixer.Freeze(false); mixer.Render(output); Check(mixer.View(0).Frame == 1024, "device recovery resumes cursor");
var bad = new Mixer(); bad.Post(new(AudioOp.Install, Source: new ThrowingSource())); bad.Post(new(AudioOp.Play));
bad.Post(new(AudioOp.Install, 1, Source: new MemorySource(audio))); bad.Post(new(AudioOp.Play, 1)); bad.Render(output);
Check(bad.View(0).State == VoiceState.Error && bad.View(1).Frame == 1024 && output.Any(x => x != 0), "one source exception preserves other voices");
var starving = new Mixer(); starving.Post(new(AudioOp.Install, Source: new EmptySource())); starving.Post(new(AudioOp.Play)); starving.Render(output);
Check(starving.View(0).Starvations == 1 && starving.View(0).Frame == 0, "starvation is visible without false cursor advance");
starving.Post(new(AudioOp.Stop)); starving.Render(output);
Check(starving.View(0).State == VoiceState.Stopped, "stop remains effective when the source has no buffered frames");
// Allocation test excludes first-call JIT and setup. Render must not allocate.
var steady = new Mixer(); steady.Post(new(AudioOp.Install, Source: new MemorySource(new float[48000 * 2 * 30]))); steady.Post(new(AudioOp.Play));
for (int i = 0; i < 10; i++) steady.Render(output);
long before = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 1000; i++) steady.Render(output);
Check(GC.GetAllocatedBytesForCurrentThread() == before, "zero managed allocations in 1000 steady render blocks");
string file = Path.Combine(Path.GetTempPath(), "stagepad-test-" + Guid.NewGuid() + ".pcm");
try
{
    float[] original = Enumerable.Range(0, 48000 * 2 * 26).Select(i => (float)(i % 997) / 997).ToArray();
    using (var stream = File.Create(file)) stream.Write(MemoryMarshal.AsBytes(original.AsSpan()));
    using var disk = new DiskSource(file, original.Length / 2);
    int count = disk.ReadAt(0, output);
    Check(count == 1024 && output.AsSpan().SequenceEqual(original.AsSpan(0, output.Length)), "disk source preloaded head");
    count = disk.ReadAt(48000 * 5L - 500, output);
    Check(count == 1024 && output.AsSpan().SequenceEqual(original.AsSpan((48000 * 5 - 500) * 2, output.Length)), "head to read-ahead boundary");
    count = disk.ReadAt(48000 * 20L, output);
    var limit = DateTime.UtcNow.AddSeconds(3);
    while (count != 1024 && DateTime.UtcNow < limit) { Thread.Sleep(5); count = disk.ReadAt(48000 * 20L, output); }
    Check(count == 1024 && output.AsSpan().SequenceEqual(original.AsSpan(48000 * 20 * 2, output.Length)), "read-ahead refill after discontinuity");
    count = disk.ReadAt(0, output); Check(count == 1024 && output.AsSpan().SequenceEqual(original.AsSpan(0, output.Length)), "immediate restart from resident head");
    Check(disk.ResidentBytes == DiskSource.EstimateBytes(disk.Frames, 48000), "streaming memory estimate matches reservation");
}
finally { File.Delete(file); }
// Real concurrent producer/consumer stress for queue publication ordering.
var queue = new SpscQueue<AudioCommand>(64); int received = 0; Exception? problem = null;
var producer = new Thread(() => { for (int i = 0; i < 200000; i++) { while (!queue.TryWrite(new(AudioOp.Volume, Slot: i))) Thread.Yield(); } });
var consumer = new Thread(() => { try { for (int i = 0; i < 200000; i++) { AudioCommand c; while (!queue.TryRead(out c)) Thread.Yield(); if (c.Slot != i) throw new Exception("Queue ordering"); received++; } } catch (Exception ex) { problem = ex; } });
producer.Start(); consumer.Start(); Check(producer.Join(10000) && consumer.Join(10000) && problem == null && received == 200000, "SPSC concurrent ordering over 200000 commands");
Check(new Mixer().Master == 1, "master defaults to 100 percent");
var modes = new Mixer(); modes.Post(new(AudioOp.Install, Source: new MemorySource(audio)));
modes.Post(new(AudioOp.Configure, Mode: PlayMode.Protected)); modes.Post(new(AudioOp.Trigger)); modes.Render(output);
modes.Post(new(AudioOp.Trigger)); modes.Post(new(AudioOp.Release)); modes.Render(output);
Check(modes.View(0).Frame == 2048 && modes.View(0).State == VoiceState.Playing, "protected ignores repeated pad and release");
modes.Post(new(AudioOp.Stop)); modes.Render(output); modes.Render(output);
Check(modes.View(0).State == VoiceState.Stopped, "mouse stop still stops protected mode");
modes.Post(new(AudioOp.Configure, Mode: PlayMode.Hold)); modes.Post(new(AudioOp.Trigger)); modes.Render(output);
modes.Post(new(AudioOp.Release)); modes.Render(output); modes.Render(output);
Check(modes.View(0).State == VoiceState.Stopped && modes.View(0).Frame == 0, "hold releases through fade and resets cursor");
modes.Post(new(AudioOp.Configure, Mode: PlayMode.TogglePause)); modes.Post(new(AudioOp.Trigger)); modes.Render(output);
long pausedAt = modes.View(0).Frame; modes.Post(new(AudioOp.Trigger)); modes.Render(output);
Check(modes.View(0).State == VoiceState.Paused && modes.View(0).Frame == pausedAt, "pad toggle pauses at exact sample");
modes.Post(new(AudioOp.Trigger)); modes.Render(output);
Check(modes.View(0).Frame == pausedAt + 1024, "pad toggle resumes exact sample");
Check(MidiCodec.TryNote(0x003C90, out int channel, out int note, out bool down) && channel == 1 && note == 60 && !down, "MIDI note on velocity zero means release");
Check(MidiCodec.Note(16,127,127,true) == 0x7F7F9F, "MIDI channel and data encoding");
var msc = new MidiSettings { Kind = MidiKind.MSC, DeviceId = 127, CommandFormat = 127, Cue = "37.2", Address = MscAddress.ExecDotPage, Executor = 5 };
Check(Convert.ToHexString(MidiCodec.Msc(msc)) == "F07F7F027F0133372E32303000352E31F7", "dot2 manual GO vector cue 37.2 executor 5 page 1");
Check(Convert.ToHexString(MidiCodec.Msc(msc with { Command = MscCommand.Resume, Address = MscAddress.Default })) == "F07F7F027F03F7", "dot2 manual default RESUME vector");
Check(Projects.NormalizeCue("21.5") == "21.500", "MSC invariant cue decimals");
var project = new ProjectDocument(); Projects.Validate(project);
string json = System.Text.Json.JsonSerializer.Serialize(project, Projects.Json);
Projects.Validate(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(json, Projects.Json)!);
Check(project.Master == 1 && project.Slots.Length == 16, "project JSON roundtrip and defaults");
project.Slots[0] = project.Slots[0] with { PadNote = 36 }; project.Slots[1] = project.Slots[1] with { PadNote = 36 };
bool rejected = false; try { Projects.Validate(project); } catch (InvalidDataException) { rejected = true; }
Check(rejected, "duplicate pad assignments rejected");
string waveformFile = Path.Combine(Path.GetTempPath(), "stagepad-wave-" + Guid.NewGuid() + ".pcm");
try
{
    float[] wave = [.1f,-.2f, .3f,-.8f, 2f,-.1f, 0f,0f];
    using (var stream = File.Create(waveformFile)) stream.Write(MemoryMarshal.AsBytes(wave.AsSpan()));
    Check(WavePeaks.Build(waveformFile,4).SequenceEqual(new float[] {.2f,.8f,1f,0f}), "offline waveform aggregates stereo peaks and clamps display");
}
finally { File.Delete(waveformFile); }
var fades = new Mixer(); var shortBlock = new float[960];
fades.Post(new(AudioOp.Install,Source:new MemorySource(Enumerable.Repeat(1f,48000*2*3).ToArray())));
fades.Post(new(AudioOp.Volume,Value:.25f)); fades.Post(new(AudioOp.Configure,FadeInMs:1000,FadeOutMs:1000)); fades.Post(new(AudioOp.Trigger));
for(int i=0;i<25;i++) fades.Render(shortBlock);
Check(Math.Abs(shortBlock[^1]-.0625f)<.001f, "fade-in duration is independent of slot volume");
fades.Post(new(AudioOp.Stop)); for(int i=0;i<25;i++) fades.Render(shortBlock);
Check(Math.Abs(shortBlock[^1]-.046875f)<.001f, "early stop fades from current envelope over configured duration");
for(int i=0;i<76;i++) fades.Render(shortBlock);
Check(fades.View(0).State == VoiceState.Stopped, "fade-out completes and stops");
var delayed=StagePad.App.UiPlaybackClock.Read(9.75,30,true,false,1000,1300);
Check(Math.Abs(delayed.Position-10.05)<.000001 && delayed.Elapsed==10 && delayed.Remaining==20, "display compensates age of engine timestamp, not GUI receipt time");
var edgeBefore=StagePad.App.UiPlaybackClock.Read(.99,30,false,false,1000,1000);
var edgeAfter=StagePad.App.UiPlaybackClock.Read(1.01,30,false,false,1000,1000);
Check(edgeBefore.Elapsed==0 && edgeBefore.Remaining==30 && edgeAfter.Elapsed==1 && edgeAfter.Remaining==29, "elapsed and remaining change together at one second boundary");
bool complementary=true;
for(int i=0;i<=1000;i++)
{
 var r=StagePad.App.UiPlaybackClock.Read(i*30.4/1000,30.4,false,i==1000,1000,1000);
 complementary &= r.Elapsed+r.Remaining==r.Duration;
}
Check(complementary,"fractional track duration never desynchronizes elapsed and remaining");
var pausedDisplay=StagePad.App.UiPlaybackClock.Read(5.5,30,false,false,1000,10000);
Check(pausedDisplay.Position==5.5,"paused display never extrapolates");
var staleDisplay=StagePad.App.UiPlaybackClock.Read(5,30,true,false,1000,9000);
Check(staleDisplay.Position==5.5,"stale display prediction is bounded to 500 milliseconds");
var endedDisplay=StagePad.App.UiPlaybackClock.Read(30.4,30.4,false,true,1000,1000);
Check(endedDisplay.Elapsed==31 && endedDisplay.Remaining==0 && endedDisplay.Duration==31,"track end sets remaining to zero including fractional final second");
var restartedDisplay=StagePad.App.UiPlaybackClock.Read(.02,30,true,false,2000,2020);
Check(Math.Abs(restartedDisplay.Position-.04)<.000001,"retrigger uses new engine position without previous monotonic clamp");
var predictedEnd=StagePad.App.UiPlaybackClock.Read(30.3,30.4,true,false,1000,1200);
Check(predictedEnd.Remaining==0 && predictedEnd.Elapsed==predictedEnd.Duration,"last countdown reaches zero without waiting for a later Ended snapshot");
Check(StagePad.App.UiPlaybackClock.Format(3723)=="1:02:03","display clock formats hours consistently");
var seekMixer=new Mixer();
seekMixer.Post(new(AudioOp.Install,Source:new ConstantSource()));seekMixer.Post(new(AudioOp.Play));seekMixer.Render(output);
seekMixer.Post(new(AudioOp.Seek,Frame:96000));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==97024 && seekMixer.View(0).State==VoiceState.Playing,"forward seek preserves playback");
seekMixer.Post(new(AudioOp.Seek,Frame:24000));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==25024,"backward seek changes cursor at callback boundary");
seekMixer.Post(new(AudioOp.Pause));seekMixer.Post(new(AudioOp.Seek,Frame:48000));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==48000 && seekMixer.View(0).State==VoiceState.Paused && output.All(x=>x==0),"paused seek stays paused at exact destination");
seekMixer.Post(new(AudioOp.Play));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==49024,"resume after paused seek starts at destination");
seekMixer.Post(new(AudioOp.Stop));seekMixer.Render(output);seekMixer.Render(output);
seekMixer.Post(new(AudioOp.Seek,Frame:144000));seekMixer.Render(output);
Check(seekMixer.View(0).State==VoiceState.Stopped && seekMixer.View(0).Frame==144000,"stopped seek cues silently");
seekMixer.Post(new(AudioOp.Trigger));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==145024,"pad starts from manually cued position");
seekMixer.Post(new(AudioOp.Configure,Mode:PlayMode.Protected));seekMixer.Post(new(AudioOp.Seek,Frame:192000));seekMixer.Render(output);
Check(seekMixer.View(0).Frame==193024 && seekMixer.View(0).State==VoiceState.Playing,"protected mode permits deliberate mouse seek");
var bridge=new SeekBuffer(2000,Enumerable.Repeat(.3f,600).ToArray());
seekMixer.Post(new(AudioOp.Seek,Frame:2000,Seek:bridge,Ticket:50));seekMixer.Render(output);
Check(Math.Abs(output[598]-.3f)<.0001 && Math.Abs(output[600]-.02f)<.0001 && seekMixer.View(0).Frame==3024,"seek preview joins normal source in one callback");
seekMixer.Post(new(AudioOp.Seek,Frame:7000,Ticket:51));seekMixer.Panic();seekMixer.Render(output);
Check(seekMixer.AppliedTicket==51 && seekMixer.View(0).Frame==0 && seekMixer.View(0).State==VoiceState.Stopped,"PANIC cancels stale seek while acknowledging buffer retirement");
seekMixer.Post(new(AudioOp.Play));seekMixer.Render(output);
before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)seekMixer.Render(output);
Check(GC.GetAllocatedBytesForCurrentThread()==before,"seek-capable render remains allocation-free");
var gridProject=new ProjectDocument { Grid=new(2,8),SetupGrid=new(8,2) };Projects.Validate(gridProject);
var gridCopy=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(gridProject,Projects.Json),Projects.Json)!;
Check(gridCopy.SetupGrid==new GridLayout(8,2),"setup layout persists independently of live layout");
Check(gridCopy.Grid==new GridLayout(2,8) && gridCopy.Slots.Length==16,"custom grid persists with all 16 slots");
bool invalidGrid=false;try{Projects.Validate(gridProject with { Grid=new(3,5) });}catch(InvalidDataException){invalidGrid=true;}
Check(invalidGrid,"grid cannot hide slots by providing fewer than 16 cells");
invalidGrid=false;try{Projects.Validate(gridProject with { SetupGrid=new(3,5) });}catch(InvalidDataException){invalidGrid=true;}
Check(invalidGrid,"setup grid cannot hide slots");
Check(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>("{}",Projects.Json)!.SetupGrid==new GridLayout(),"legacy setup defaults to 4x4");
Check(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>("{}",Projects.Json)!.Grid==new GridLayout(),"legacy project without grid defaults to 4x4");
Check(StagePad.App.SlotPalette.Colors.Count==20 && StagePad.App.SlotPalette.Colors.Select(c=>c.Hex).Distinct().Count()==20,"palette has exactly 20 distinct colors");
foreach(var color in StagePad.App.SlotPalette.Colors)Projects.ValidateSlot(new SlotSettings { Color=color.Hex });
Check(true,"all palette colors pass project validation");
bool colorRoundtrip=true;
for(int r=0;r<=255;r+=17)for(int g=0;g<=255;g+=17)for(int b=0;b<=255;b+=17)
{
 var hsv=StagePad.App.ColorMath.FromRgb((byte)r,(byte)g,(byte)b);var rgb=StagePad.App.ColorMath.ToRgb(hsv.Hue,hsv.Saturation,hsv.Value);
 colorRoundtrip &= rgb==((byte)r,(byte)g,(byte)b);
}
Check(colorRoundtrip,"color wheel HSV roundtrip preserves 4096 RGB samples including grays and black");
Check(StagePad.App.ColorMath.ToRgb(360,1,1)==((byte)255,(byte)0,(byte)0) && StagePad.App.ColorMath.ToRgb(180,0,1)==((byte)255,(byte)255,(byte)255),"color wheel hue wraps and center is neutral");
Check(StagePad.App.TitleScrollMotion.Offset(5,100,200)==0,"short title remains stationary");
Check(StagePad.App.TitleScrollMotion.Offset(1,300,160)==0,"long title pauses at start");
Check(Math.Abs(StagePad.App.TitleScrollMotion.Offset(3.2,300,160)+56)<.001,"long title scrolls at 28 units per second");
Check(StagePad.App.TitleScrollMotion.Offset(6.5,300,160)==-140,"long title shows final characters during end pause");
Check(Math.Abs(StagePad.App.TitleScrollMotion.Offset(9.4,300,160)+84)<.001,"long title returns toward start");
Check(Math.Abs(StagePad.App.TitleScrollMotion.Offset(12.4,300,160))<.001,"long title repeats from start");


Check(StagePad.App.HorizontalWheelMotion.Pixels(120)==24,"horizontal wheel scrolls right");
Check(StagePad.App.HorizontalWheelMotion.Pixels(-120)==-24,"horizontal wheel scrolls left");
Check(Math.Abs(StagePad.App.HorizontalWheelMotion.Pixels(1)-.2)<.00001,"trackpad fractional delta is preserved");


var many=Projects.Resize(new ProjectDocument(),100);
Check(many.SlotCount==100 && many.Slots.Length==100 && many.Grid==new GridLayout(10,10) && many.SetupGrid==new GridLayout(10,10),"100 slots fit both 10x10 grids");
Check(many.Slots.Select(s=>s.Midi.Note).Distinct().Count()==100 && many.Slots.All(s=>s.Midi.Note is >=0 and <=127),"100 default MIDI notes remain valid and distinct");
var manyCopy=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(many,Projects.Json),Projects.Json)!;
Check(manyCopy.SlotCount==100 && manyCopy.Slots[99].Name=="Slot 100","100-slot JSON roundtrip");
var tagged=many with { Slots=many.Slots.Select((s,i)=>i==99?s with { Name="Finale",File="finale.wav",PadNote=99 }:s).ToArray() };
var smaller=Projects.Resize(tagged,1);var restored=Projects.Resize(smaller,100);
Check(smaller.SlotCount==1 && smaller.Slots.Length==100 && restored.Slots[99]==tagged.Slots[99],"shrinking slots preserves hidden settings and file paths for reactivation");
foreach(int count in new[]{0,101})
{
    bool denied=false;try{Projects.Resize(many,count);}catch(InvalidDataException){denied=true;}
    Check(denied,$"slot count {count} is rejected");
}
foreach(var layout in new[]{new GridLayout(11,10),new GridLayout(10,11)})
{
    bool denied=false;try{Projects.Validate(many with { Grid=layout });}catch(InvalidDataException){denied=true;}
    Check(denied,"grid dimensions cannot exceed 10");
}
Check(Projects.FitGrid(new(16,1),16)==new GridLayout(10,2),"legacy 16x1 layout migrates within 10x10");
var hundredMixer=new Mixer();
for(int index=0;index<Projects.MaxSlots;index++){hundredMixer.Post(new(AudioOp.Install,index,Source:new ConstantSource()));hundredMixer.Post(new(AudioOp.Play,index));}
for(int block=0;block<8;block++)hundredMixer.Render(output);
Check(Enumerable.Range(0,100).All(i=>hundredMixer.View(i).State==VoiceState.Playing) && hundredMixer.CallbackFaults==0,"all 100 voices operate including slot 100");
long hundredBefore=GC.GetAllocatedBytesForCurrentThread();for(int block=0;block<100;block++)hundredMixer.Render(output);
Check(GC.GetAllocatedBytesForCurrentThread()==hundredBefore,"100-voice render has zero managed allocations after warmup");
hundredMixer.Panic();hundredMixer.Render(output);
Check(Enumerable.Range(0,100).All(i=>hundredMixer.View(i).State==VoiceState.Stopped),"PANIC stops all 100 voices");

Check(StagePad.App.LocalizationCatalog.Languages.SequenceEqual(new[]{"it","en","es","fr"}),"four interface languages are available");
foreach(string language in new[]{"en","es","fr"})
{
    Check(StagePad.App.LocalizationCatalog.Entries.All(x=>x.Value.TryGetValue(language,out var value) && !string.IsNullOrWhiteSpace(value)),"localization catalog complete for "+language);
    foreach(var entry in StagePad.App.LocalizationCatalog.Entries)
    {
        var sourceArgs=System.Text.RegularExpressions.Regex.Matches(entry.Key,@"\{(\d+)(?:[^}]*)\}").Select(m=>m.Groups[1].Value).Order().ToArray();
        var translatedArgs=System.Text.RegularExpressions.Regex.Matches(entry.Value[language],@"\{(\d+)(?:[^}]*)\}").Select(m=>m.Groups[1].Value).Order().ToArray();
        if(!sourceArgs.SequenceEqual(translatedArgs))throw new Exception("Localization placeholder mismatch: "+entry.Key);
    }
    Check(true,"format placeholders preserved for "+language);
}
Check(StagePad.App.LocalizationCatalog.Translate("en","Impostazioni")=="Settings" && StagePad.App.LocalizationCatalog.Translate("es","Impostazioni")=="Ajustes" && StagePad.App.LocalizationCatalog.Translate("fr","Impostazioni")=="Paramètres","settings label translates in all target languages");
Check(StagePad.App.LocalizationCatalog.Translate("fr","My custom audio.wav")=="My custom audio.wav","unknown user text is preserved");
Check(StagePad.App.LocalizationCatalog.Message("en","Salvataggio non riuscito: C:\\Audio\\My Track.wav")=="Save failed: C:\\Audio\\My Track.wav","translated error preserves user path");


Check(StagePad.App.FollowScroll.Offset(100,300,1200,140,100)==100,"visible triggered pad leaves viewport unchanged");
Check(StagePad.App.FollowScroll.Offset(100,300,1200,500,100)==300,"offscreen pad to right scrolls only enough to reveal it");
Check(StagePad.App.FollowScroll.Offset(500,300,1200,100,100)==100,"offscreen pad to left scrolls back into view");
Check(StagePad.App.FollowScroll.Offset(0,200,1600,1400,160)==1360,"last row is revealed vertically without overshooting");
Check(StagePad.App.FollowScroll.Offset(0,300,1200,250,100)==50,"partially clipped pad becomes fully visible");
Check(StagePad.App.FollowScroll.Offset(100,300,1200,50,500)==100,"oversized pad already spanning viewport does not cause jumps");
Check(StagePad.App.FollowScroll.Offset(0,300,1200,500,500)==500,"offscreen oversized pad aligns its leading edge");
Check(StagePad.App.FollowScroll.Offset(0,300,500,450,100)==200,"follow scrolling clamps to content extent");
Check(StagePad.App.FollowScroll.Offset(80,0,1200,500,100)==80,"unarranged viewport does not scroll");
var legacyPreferences=StagePad.App.UiPreferences.Parse("{\"language\":\"fr\"}");
Check(legacyPreferences.Language=="fr" && legacyPreferences.FollowTriggeredSlot,"existing language-only settings keep language and enable follow by default");
var disabledPreferences=legacyPreferences with { FollowTriggeredSlot=false };
var changedLanguage=disabledPreferences with { Language="es" };
var preferenceCopy=StagePad.App.UiPreferences.Parse(changedLanguage.ToJson());
Check(preferenceCopy.Language=="es" && !preferenceCopy.FollowTriggeredSlot,"changing language preserves OFF and preferences roundtrip");
var changedFollow=preferenceCopy with { FollowTriggeredSlot=true };
Check(StagePad.App.UiPreferences.Parse(changedFollow.ToJson()).Language=="es","changing follow preference preserves language");
Check(StagePad.App.UiPreferences.Parse("{\"language\":\"de\",\"followTriggeredSlot\":false}")==new StagePad.App.UiPreferences("it",false),"unknown saved language falls back without resetting follow preference");


Check(StagePad.App.ProjectDirectoryPolicy.FileName("My Show")=="My Show.json","integrated save appends JSON extension");
Check(StagePad.App.ProjectDirectoryPolicy.FileName("My Show.JSON")=="My Show.json","integrated save accepts existing JSON extension");
foreach(string invalidName in new[]{"..","../escape","folder/file","folder\\file","CON","CON.txt","Show.","last-project","","a:b"})
{
    bool projectNameRejected=false;try{StagePad.App.ProjectDirectoryPolicy.FileName(invalidName);}catch(InvalidDataException){projectNameRejected=true;}
    Check(projectNameRejected,"integrated project name rejected: "+invalidName);
}
string customProjectDirectory=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"StagePadCustomProjects");
var customPreferences=new StagePad.App.UiPreferences("fr",false,customProjectDirectory);
Check(StagePad.App.UiPreferences.Parse(customPreferences.ToJson())==customPreferences,"project directory preference roundtrips with language and follow setting");
var changedPreferences=customPreferences with { Language="es",FollowTriggeredSlot=true };
Check(StagePad.App.UiPreferences.Parse(changedPreferences.ToJson()).ProjectDirectory==customProjectDirectory,"changing other preferences preserves custom project directory");
Check(StagePad.App.UiPreferences.Parse((customPreferences with { ProjectDirectory=null }).ToJson()).ProjectDirectory==null,"reset directory restores dynamic default instead of hardcoded username");
Check(StagePad.App.ProjectDirectoryPolicy.DirectoryPath(customProjectDirectory)==System.IO.Path.GetFullPath(customProjectDirectory),"absolute custom project directory accepted");
bool relativeRejected=false;try{StagePad.App.ProjectDirectoryPolicy.DirectoryPath("relative-folder");}catch(InvalidDataException){relativeRejected=true;}
Check(relativeRejected,"relative project directory is rejected");


var placementWork=new StagePad.App.ScreenBox(0,0,1920,1040);
var rightEditor=StagePad.App.SlotWindowPlacement.Beside(placementWork,new(100,50,200,160));
Check(rightEditor==new StagePad.App.ScreenBox(312,50,650,950),"slot editor opens 650x950 to the right when space permits");
var leftEditor=StagePad.App.SlotWindowPlacement.Beside(placementWork,new(1350,50,200,160));
Check(leftEditor.Left==688 && leftEditor.Right==1338,"slot editor opens to the left when right side is too narrow");
var lowEditor=StagePad.App.SlotWindowPlacement.Beside(placementWork,new(100,900,200,140));
Check(lowEditor.Top==90 && lowEditor.Bottom==1040,"slot editor stays above the taskbar work-area boundary");
var negativeEditor=StagePad.App.SlotWindowPlacement.Beside(new(-1920,0,1920,1040),new(-1800,100,200,160));
Check(negativeEditor.Left==-1588 && negativeEditor.Right<=0,"slot editor supports monitors with negative screen coordinates");
var smallEditor=StagePad.App.SlotWindowPlacement.Beside(new(0,0,500,700),new(100,100,200,160));
Check(smallEditor==new StagePad.App.ScreenBox(0,0,500,700),"slot editor shrinks only when screen work area cannot contain requested size");
var middleEditor=StagePad.App.SlotWindowPlacement.Beside(new(0,0,1280,1020),new(500,100,250,160));
Check(middleEditor.Left>=0 && middleEditor.Right<=1280 && middleEditor.Top>=0 && middleEditor.Bottom<=1020,"slot editor clamps inside screen when neither side fully fits");
var offsetWorkEditor=StagePad.App.SlotWindowPlacement.Beside(new(0,40,1920,1000),new(100,0,200,100));
Check(offsetWorkEditor.Top==40,"slot editor respects a work area with a top toolbar");


Check(StagePad.App.StartupWindowPlacement.Center(new(0,0,1920,1040))==new StagePad.App.ScreenBox(335,40,1250,960),"main window opens centered at 1250x960 pixels");
Check(StagePad.App.StartupWindowPlacement.Center(new(-1920,0,1920,1040))==new StagePad.App.ScreenBox(-1585,40,1250,960),"main window centers on a monitor left of the primary screen");
Check(StagePad.App.StartupWindowPlacement.Center(new(0,40,1920,1040))==new StagePad.App.ScreenBox(335,80,1250,960),"main window centering respects taskbar work area offset");
Check(StagePad.App.StartupWindowPlacement.Center(new(0,0,1280,720))==new StagePad.App.ScreenBox(15,0,1250,720),"main window height fits a shorter screen");
Check(StagePad.App.StartupWindowPlacement.Center(new(100,100,1000,700))==new StagePad.App.ScreenBox(100,100,1000,700),"main window fits smaller work areas without going offscreen");

if (args.Contains("--stress"))
{
    var stress = new Mixer();
    for (int i=0; i<16; i++) { stress.Post(new(AudioOp.Install,i,Source:new ConstantSource())); stress.Post(new(AudioOp.Play,i)); }
    stress.Render(output);
    long allocated = GC.GetAllocatedBytesForCurrentThread(), blocks=0;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    // Exclude Stopwatch setup from allocation measurement.
    allocated = GC.GetAllocatedBytesForCurrentThread();
    while (clock.Elapsed.TotalSeconds < 15) { stress.Render(output); blocks++; }
    long bytes = GC.GetAllocatedBytesForCurrentThread()-allocated;

Console.WriteLine($"Stress diagnostic: managed bytes={bytes}, faults={stress.CallbackFaults}, playing={Enumerable.Range(0,16).Count(i=>stress.View(i).State == VoiceState.Playing)}");
    // The dedicated 1000-block test above strictly checks Render allocations.
    // This full-loop sample also includes harness/runtime work; keep it diagnostic.
    Check(stress.CallbackFaults == 0 && output.All(float.IsFinite) && Enumerable.Range(0,16).All(i=>stress.View(i).State == VoiceState.Playing), "15-second CPU stress with 16 voices, finite output and no source faults");
    Console.WriteLine($"Stress: {blocks} blocks, {blocks*output.Length/2L} stereo frames in {clock.Elapsed.TotalSeconds:0.0}s. Not a real-device endurance test.");
}

foreach(var action in Enum.GetValues<SlotAction>().Where(a=>a!=SlotAction.Marker))
{
    Check(SlotActions.From(SlotActions.Audio(action),SlotActions.Midi(action),SlotActions.Osc(action))==action,"independent action combination "+action);
}
var oldSlot=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>("{\"Action\":\"Both\",\"Midi\":{\"Note\":72}}",Projects.Json)!;
Check(SlotActions.MidiList(oldSlot).Length==1 && SlotActions.MidiList(oldSlot)[0].Note==72 && oldSlot.OscCommands.Length==0,"legacy single MIDI slot retains behavior without OSC");
var noArguments=new OscCommand {Address="/go"};
Check(Convert.ToHexString(OscCodec.Encode(noArguments))=="2F676F002C000000","OSC empty message exact wire vector");
Check(System.Text.Encoding.ASCII.GetString(OscCodec.Encode(new(){Address="/cue/*/go"})).StartsWith("/cue/*/go"),"OSC address patterns are transmitted unchanged");
var mixedOsc=new OscCommand {Address="/test",Arguments=[new(OscArgumentType.Int,"42"),new(OscArgumentType.Float,"1.5"),new(OscArgumentType.String,"go"),new(OscArgumentType.True),new(OscArgumentType.False)]};
Check(Convert.ToHexString(OscCodec.Encode(mixedOsc))=="2F746573740000002C696673544600000000002A3FC00000676F0000","OSC integer float string and boolean exact big-endian wire vector");
Check(Convert.ToHexString(OscCodec.Encode(new(){Address="/x",Arguments=[new(OscArgumentType.Int,"-2147483648")]})).EndsWith("80000000"),"OSC preserves signed 32-bit minimum");
Check(MidiCodec.ControlChange(16,127,0)==0x007FBF && MidiCodec.ProgramChange(3,127)==0x7FC2,"MIDI CC and Program Change exact status and payload");
foreach(var invalid in new OscCommand[]{new(){Host="http://localhost"},new(){Port=0},new(){Port=65536},new(){Address="show/go"},new(){Address="/has space"},new(){Address="/bad\0"},new(){Arguments=[new(OscArgumentType.Float,"NaN")]},new(){Arguments=[new(OscArgumentType.Float,"Infinity")]},new(){Arguments=[new(OscArgumentType.Int,"2147483648")]},new(){Arguments=[new(OscArgumentType.String,"bad\0value")]},new(){Arguments=Enumerable.Repeat(new OscArgument(),17).ToArray()}})
{
    bool oscRejected=false;try{OscCodec.Encode(invalid);}catch(InvalidDataException){oscRejected=true;}Check(oscRejected,"invalid OSC input rejected before network dispatch");
}
var combinedSlot=new SlotSettings {Action=SlotAction.All,MidiCommands=[new(){Kind=MidiKind.ControlChange,Controller=12,ControlValue=42},new(){Note=75}],OscCommands=[mixedOsc]};
Projects.ValidateSlot(combinedSlot);
var combinedCopy=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(combinedSlot,Projects.Json),Projects.Json)!;
Check(combinedCopy.Action==SlotAction.All && combinedCopy.MidiCommands!.Length==2 && combinedCopy.OscCommands[0].Arguments[2].Value=="go","multi-output slot survives JSON roundtrip");
foreach(var invalid in new SlotSettings[]{new(){Action=SlotAction.Osc},new(){Action=SlotAction.Midi,MidiCommands=[]},new(){MidiCommands=Enumerable.Repeat(new MidiSettings(),17).ToArray()},new(){OscCommands=Enumerable.Repeat(new OscCommand(),17).ToArray()},new(){OscCommands=[new(){Arguments=[new(OscArgumentType.String,new string('<',1024)),new(OscArgumentType.String,new string('<',1024))]}]}})
{
    bool batchRejected=false;try{Projects.ValidateSlot(invalid);}catch(InvalidDataException){batchRejected=true;}Check(batchRejected,"empty enabled output or oversized command list rejected");
}
var maximumMidi=new SlotSettings {Action=SlotAction.Midi,MidiCommands=Enumerable.Range(0,16).Select(n=>new MidiSettings{Note=n}).ToArray()};
Projects.ValidateSlot(maximumMidi);Check(true,"16 MIDI commands fit per-slot snapshot budget");
Projects.ValidateSlot(maximumMidi with{Action=SlotAction.All,OscCommands=Enumerable.Repeat(new OscCommand(),16).ToArray()});Check(true,"16 MIDI and 16 OSC commands can be combined in one slot");
Check(SlotActions.From(false,false,false)==SlotAction.None,"slot with no selected actions is disabled");

var automaticTitle=new SlotSettings{Name="Slot 1",AutoName=true,File="C:\\Music\\Prima.wav"};
Check(SlotTitles.Display(automaticTitle,0)=="Prima" && SlotTitles.Display(automaticTitle with{File="C:\\Music\\Seconda.wav"},0)=="Seconda","automatic title follows Windows audio filename dynamically");
Check(SlotTitles.Display(automaticTitle with{AutoName=false,Name="Slot Drums"},0)=="Slot Drums","custom Slot prefix is not treated as an automatic name");
Check(SlotTitles.Display(new(){Name="Prima",File="/audio/Prima.wav"},0)=="Prima" && SlotTitles.Normalize(new(){Name="Prima",File="/audio/Prima.wav"},0).AutoName==true,"legacy track-derived names migrate to automatic mode");
Check(SlotTitles.Normalize(new(){Name=""},3).AutoName==true && SlotTitles.Display(new(){Name="",AutoName=true},3)=="Slot 4","empty title resets to automatic mode and empty-slot fallback");
Check(MidiCodec.TryControlChange(MidiCodec.ControlChange(16,127,0),out var ccCh,out var ccNumber,out var ccValue) && ccCh==16 && ccNumber==127 && ccValue==0,"CC input decodes channel controller and zero value");
foreach(var invalidPair in new[]{(new MidiCcBinding(0,7),new MidiCcBinding()),(new MidiCcBinding(1,128),new MidiCcBinding()),(new MidiCcBinding(1,7),new MidiCcBinding(1,7))})
{
    bool invalidBinding=false;try{MidiCcBinding.Validate(invalidPair.Item1,invalidPair.Item2);}catch(InvalidDataException){invalidBinding=true;}Check(invalidBinding,"invalid or conflicting fader binding rejected");
}
MidiCcBinding.Validate(new(2,7),new(3,7));Check(true,"same CC number on distinct channels can control separate volumes");

var emergencyMixer=new Mixer();
emergencyMixer.Post(new(AudioOp.Install,0,Source:new ConstantSource()));
emergencyMixer.Post(new(AudioOp.Configure,0,Mode:PlayMode.Hold));
emergencyMixer.Post(new(AudioOp.Play,0));emergencyMixer.Render(output);
long emergencyFrame=emergencyMixer.View(0).Frame;
emergencyMixer.Post(new(AudioOp.Trigger,0));emergencyMixer.EmergencyPause();emergencyMixer.Render(output);
Check(emergencyMixer.View(0).State==VoiceState.Paused && emergencyMixer.View(0).Frame==emergencyFrame && output.All(v=>v==0),"EMERGENCY cancels queued trigger and pauses immediately without losing cursor");
emergencyMixer.Post(new(AudioOp.Release,0));emergencyMixer.Render(output);
Check(emergencyMixer.View(0).State==VoiceState.Paused && emergencyMixer.View(0).Frame==emergencyFrame,"Hold release after EMERGENCY preserves paused cursor");
emergencyMixer.Post(new(AudioOp.Play,0));emergencyMixer.Render(output);
Check(emergencyMixer.View(0).State==VoiceState.Playing && emergencyMixer.View(0).Frame>emergencyFrame,"manual Play resumes after EMERGENCY");
while(emergencyMixer.Post(new(AudioOp.Volume,0,.7f))){}
emergencyFrame=emergencyMixer.View(0).Frame;emergencyMixer.EmergencyPause();emergencyMixer.Render(output);
Check(emergencyMixer.View(0).State==VoiceState.Paused && emergencyMixer.View(0).Frame==emergencyFrame,"EMERGENCY bypasses saturated audio command queue");
for(int n=0;n<10;n++)emergencyMixer.Render(output);
emergencyMixer.Panic();emergencyMixer.Post(new(AudioOp.Trigger,0));emergencyMixer.Render(output);
Check(emergencyMixer.View(0).State==VoiceState.Playing,"fresh trigger immediately following PANIC survives same callback");
var emergencySetting=new SlotSettings{EmergencyPauseAll=true};
Check(System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(emergencySetting,Projects.Json),Projects.Json)!.EmergencyPauseAll,"EMERGENCY flag survives project serialization");
var pickupControl=new VolumeControl();var pickupMap=new MidiCcBinding(1,7,Pickup:true);
Check(pickupControl.Apply(pickupMap,0,.8f,0)==null && pickupControl.Apply(pickupMap,50,.8f,0)==null,"soft takeover suppresses mismatched fader jumps");
Check(pickupControl.Apply(pickupMap,110,.8f,0)==110/127f,"soft takeover activates when fader crosses current volume");
Check(pickupControl.Apply(pickupMap,0,.8f,1)==null,"soft takeover resets on track change");
pickupControl.Reset();pickupControl.Apply(pickupMap,64,64/127f,0);
Check(pickupControl.Apply(pickupMap,65,.9f,0)==null,"GUI volume adjustment rearms soft takeover");
foreach(var modeValue in new[]{(MidiControlMode.RelativeTwosComplement,1,127),(MidiControlMode.RelativeBinaryOffset,65,63),(MidiControlMode.RelativeSignMagnitude,1,65)})
{
    var mapValue=new MidiCcBinding(1,7,modeValue.Item1,Step:.01f);
    Check(Math.Abs(pickupControl.Apply(mapValue,modeValue.Item2,.5f,0)!.Value-.51f)<.0001 && Math.Abs(pickupControl.Apply(mapValue,modeValue.Item3,.5f,0)!.Value-.49f)<.0001,"relative encoder increments and decrements "+modeValue.Item1);
    Check(pickupControl.Apply(mapValue,modeValue.Item2,1,0)==1 && pickupControl.Apply(mapValue,modeValue.Item3,0,0)==0,"relative encoder clamps volume "+modeValue.Item1);
}
foreach(int badDelay in new[]{-1,30001})
{
    bool delayRejected=false;try{Projects.ValidateMidi(new(){DelayMs=badDelay});}catch(InvalidDataException){delayRejected=true;}Check(delayRejected,"invalid MIDI delay rejected");
    delayRejected=false;try{OscCodec.Validate(new(){DelayMs=badDelay});}catch(InvalidDataException){delayRejected=true;}Check(delayRejected,"invalid OSC delay rejected");
}

var markerA=new AudioMarker{Seconds=1,Label="Ingresso",Color="#42CBA5"};
var markerB=new AudioMarker{Seconds=2,Label="Cambio",Color="#EAB760"};
var markerZero=new AudioMarker{Seconds=0,Label="Via",Color="#AC8DFF"};
var markerList=AudioMarkers.Change([],"marker-add",markerB,null,10);
markerList=AudioMarkers.Change(markerList,"marker-add",markerA,null,10);
Check(markerList[0].Id==markerA.Id && markerList[1].Id==markerB.Id,"markers are added and sorted by exact time");
var movedMarker=markerA with{Seconds=3,Label="Nuovo ingresso",Color="#FF6688"};
markerList=AudioMarkers.Change(markerList,"marker-edit",movedMarker,markerA.Id,10);
Check(markerList[1]==movedMarker && markerList[0]==markerB,"marker edit preserves identity and reorders changed time");
markerList=AudioMarkers.Change(markerList,"marker-delete",null,markerA.Id,10);
Check(markerList.Length==1 && markerList[0]==markerB,"marker delete removes only its selected identity");
var markerCopy=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(new SlotSettings{Markers=[markerA,markerB]},Projects.Json),Projects.Json)!;
Check(markerCopy.Markers.SequenceEqual(new[]{markerA,markerB}),"marker color label time and ID survive show JSON roundtrip");
Check(System.Text.Json.JsonSerializer.Deserialize<SlotSettings>("{}",Projects.Json)!.Markers.Length==0,"legacy slots without markers remain compatible");
foreach(var badMarkers in new AudioMarker[]?[]{null,Enumerable.Range(0,33).Select(i=>new AudioMarker{Seconds=i}).ToArray(),[markerA,markerA],[markerA with{Seconds=double.NaN}],[markerA with{Seconds=double.PositiveInfinity}],[markerA with{Seconds=-1}],[markerA with{Label="  "}],[markerA with{Label="bad\nlabel"}],[markerA with{Label=new string('x',65)}],[markerA with{Color="red"}],[markerA with{Id="invalid"}]})
{
    bool rejectedMarkers=false;try{AudioMarkers.Validate(badMarkers);}catch(InvalidDataException){rejectedMarkers=true;}Check(rejectedMarkers,"invalid or oversized marker data rejected");
}
bool outsideMarker=false;try{AudioMarkers.Validate([markerA],.5);}catch(InvalidDataException){outsideMarker=true;}Check(outsideMarker,"marker beyond clip duration rejected");
foreach(var markerTime in new[]{0.0,.001,61.234,3661.789,31536000.0})Check(AudioMarkers.TryParse(AudioMarkers.Format(markerTime),out var parsedMarkerTime) && Math.Abs(markerTime-parsedMarkerTime)<.00001,"marker millisecond formatting and parsing roundtrip");
foreach(var invalidTime in new[]{"NaN","Infinity","-1","1:60","01:02:60.1","1e2","1:2:3:4"})Check(!AudioMarkers.TryParse(invalidTime,out _),"invalid marker time rejected");
var cueTracker=new StagePad.App.MarkerFeedback();
cueTracker.Observe("track",[markerA,markerB],.9,true,false,1000,1000);
cueTracker.Observe("track",[markerA,markerB],1.02,true,false,1120,1120);
Check(cueTracker.Active?.Id==markerA.Id && cueTracker.Illuminated(1120,true),"marker crossing starts matching frame/time feedback");
int pulseStarts=0;bool previouslyLit=false;
for(int ms=0;ms<=StagePad.App.MarkerFeedback.DurationMs;ms++)
{
    bool lit=cueTracker.Illuminated(1120+ms,true);
    if(lit && !previouslyLit)pulseStarts++;
    previouslyLit=lit;
}
Check(pulseStarts==7 && !previouslyLit,"marker feedback produces exactly seven fast pulses then switches off");
Check(cueTracker.Illuminated(1269,true) && !cueTracker.Illuminated(1270,true) && !cueTracker.Illuminated(1379,true) && cueTracker.Illuminated(1380,true),"marker pulse uses 150 ms on and 110 ms off");
Check(cueTracker.Illuminated(1400,false),"reduced-motion feedback stays steady instead of flashing");
Check(cueTracker.Illuminated(2450,false),"marker feedback remains visible beyond one second");
Check(cueTracker.InProgress(1270) && !cueTracker.Illuminated(1270,true),"marker owns the player chrome even during dark gaps so red playback cannot leak through");
cueTracker.Observe("track",[markerA,markerB],1.9,true,false,2940,2940);
Check(cueTracker.Active==null,"marker feedback expires after seven pulses in 1.82 seconds");
cueTracker.Observe("track",[markerA,markerB],3,true,false,2200,2200);
Check(cueTracker.Active==null,"forward seek does not flash skipped markers");
cueTracker.Observe("track",[markerA,markerB],.8,true,false,2300,2300);
cueTracker.Observe("track",[markerA,markerB],1.01,true,false,2510,2510);
Check(cueTracker.Active?.Id==markerA.Id,"marker crossing rearms after a backward seek");
cueTracker.Observe("track",[markerA,markerB],1.01,false,false,2610,2610);
Check(cueTracker.Active==null,"pause clears marker flashing");
cueTracker.Observe("other",[markerA,markerB],1.5,true,false,2700,2700);
Check(cueTracker.Active==null,"selecting already-playing audio never replays earlier cues");
cueTracker.Observe("start",[markerZero],.01,true,false,2800,2800);
Check(cueTracker.Active?.Id==markerZero.Id,"marker at zero fires on initial playback");
cueTracker.Reset();cueTracker.Observe("start",[markerZero],.01,true,false,2900,2900);
Check(cueTracker.Active==null,"explicit seek reset suppresses a stale initial cue");
var endTracker=new StagePad.App.MarkerFeedback();endTracker.Observe("end",[markerB],1.9,true,false,3000,3000);endTracker.Observe("end",[markerB],2,false,false,3100,3100,true);
Check(endTracker.Active?.Id==markerB.Id,"marker at track end retains its one-second cue");
endTracker.Observe("end",[markerB],2,false,false,3200,4200,true);Check(endTracker.Active==null,"stale engine state cannot keep a marker active");
// Loop validation, exact PCM cursor wrap and realtime guarantees.
var validLoop=new MarkerLoop(true,markerA.Id,markerB.Id);
Check(MarkerLoops.Frames(validLoop,[markerA,markerB],3)==(48000L,96000L),"loop endpoints resolve existing marker identities to exact frames");
foreach(var invalidLoop in new[]{new MarkerLoop(true),new MarkerLoop(true,markerA.Id,markerA.Id),new MarkerLoop(true,markerB.Id,markerA.Id),new MarkerLoop(true,"missing",markerB.Id)})
{
    bool badLoopRejected=false;try{MarkerLoops.Validate(invalidLoop,[markerA,markerB]);}catch(InvalidDataException){badLoopRejected=true;}Check(badLoopRejected,"missing same or reversed marker loop rejected");
}
bool tinyLoop=false;try{MarkerLoops.Validate(new(true,markerA.Id,markerB.Id),[markerA,markerB with{Seconds=1.01}]);}catch(InvalidDataException){tinyLoop=true;}Check(tinyLoop,"loops shorter than 50 ms rejected");
var loopJson=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(new SlotSettings{Markers=[markerA,markerB],MarkerLoop=validLoop},Projects.Json),Projects.Json)!;
Check(loopJson.MarkerLoop==validLoop,"loop enabled state and marker references persist in show JSON");
Check(System.Text.Json.JsonSerializer.Deserialize<SlotSettings>("{}",Projects.Json)!.MarkerLoop==null,"older shows default to no loop");
var region=new LoopRegion(new SeekBuffer(2400,Enumerable.Repeat(.1f,9600).ToArray()));
var loopMixer=new Mixer();loopMixer.Post(new(AudioOp.Install,Source:new ThrowingSource(),Loop:region));loopMixer.Post(new(AudioOp.Seek,Frame:2400));loopMixer.Post(new(AudioOp.Play));
for(int n=1;n<=100;n++)
{
    loopMixer.Render(output);var view=loopMixer.View(0);
    Check(view.Frame==2400+(n*1024)%4800 && view.LoopPass==n*1024/4800 && view.State==VoiceState.Playing && view.Starvations==0,"loop wraps within a block using only prepared PCM");
}
Check(loopMixer.CallbackFaults==0 && output.Any(v=>v>0),"resident loop never calls throwing source ReadAt");
long loopAllocated=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++)loopMixer.Render(output);
Check(GC.GetAllocatedBytesForCurrentThread()==loopAllocated,"zero managed allocations across 1000 looping audio blocks");
long pausedLoopFrame=loopMixer.View(0).Frame;loopMixer.Post(new(AudioOp.Pause));loopMixer.Render(output);
Check(loopMixer.View(0).Frame==pausedLoopFrame && output.All(v=>v==0),"pause preserves loop position and emits silence");
loopMixer.Post(new(AudioOp.Play));loopMixer.Render(output);Check(loopMixer.View(0).State==VoiceState.Playing,"loop resumes after pause");
loopMixer.Post(new(AudioOp.Stop));for(int n=0;n<3;n++)loopMixer.Render(output);Check(loopMixer.View(0).State==VoiceState.Stopped && loopMixer.View(0).Frame==0,"STOP exits active loop without a stuck background voice");
loopMixer.Post(new(AudioOp.Play));loopMixer.Panic();loopMixer.Render(output);Check(loopMixer.View(0).State==VoiceState.Stopped,"PANIC cancels loop and queued play");
foreach(var op in new[]{AudioOp.Play,AudioOp.Trigger})
{
    var directLoop=new Mixer();directLoop.Post(new(AudioOp.Install,Source:new ThrowingSource(),Loop:region));directLoop.Post(new(op));directLoop.Render(output);
    Check(directLoop.View(0).Frame==3424 && directLoop.CallbackFaults==0 && directLoop.View(0).Starvations==0,"Play and MIDI trigger start directly in prepared loop without reading intro");
    directLoop.Post(new(AudioOp.Pause));directLoop.Post(new(AudioOp.Stop));directLoop.Render(output);directLoop.Post(new(AudioOp.Seek,Frame:100));directLoop.Post(new(op));directLoop.Render(output);
    Check(directLoop.View(0).Frame==3424 && directLoop.CallbackFaults==0,"cued position outside loop cannot make a fresh start play the intro");
}
var introMixer=new Mixer();introMixer.Post(new(AudioOp.Install,Source:new MemorySource(Enumerable.Repeat(.1f,9600).ToArray()),Loop:new LoopRegion(new SeekBuffer(2400,Enumerable.Repeat(.1f,4800).ToArray()))));introMixer.Post(new(AudioOp.Play));
introMixer.Render(new float[12000]);Check(introMixer.View(0).Frame==3600 && introMixer.View(0).LoopPass==2 && introMixer.View(0).State==VoiceState.Playing,"play starts directly at loop start and a loop ending at EOF wraps within oversized blocks");
introMixer.Post(new(AudioOp.Loop,Ticket:91));introMixer.Render(new float[4000]);Check(introMixer.AppliedTicket==91 && introMixer.View(0).State==VoiceState.Ended,"disabling loop retires buffer and allows normal track end");
var loopClock=StagePad.App.UiPlaybackClock.Read(1.95,3,true,false,1000,1200,1,2);
Check(Math.Abs(loopClock.Position-1.15)<.00001,"presentation clock wraps inside marker loop");
Check(Math.Abs(StagePad.App.UiPlaybackClock.Read(1.95,2,true,false,1000,1200,1,2).Position-1.15)<.00001,"presentation interpolation preserves overshoot for loop ending at EOF");
var startLoopFeedback=new StagePad.App.MarkerFeedback();startLoopFeedback.Observe("loop-start",[markerA,markerB],0,false,false,1000,1000,loopStart:markerA);startLoopFeedback.Observe("loop-start",[markerA,markerB],1.02,true,false,1120,1120,loopStart:markerA);
Check(startLoopFeedback.Active==null,"initial Play in an active loop never flashes the first marker");
var wrapTracker=new StagePad.App.MarkerFeedback();wrapTracker.Observe("loop",[markerA,markerB],1.9,true,false,1000,1000,loopPass:0,loopEnd:markerB);wrapTracker.Observe("loop",[markerA,markerB],1.02,true,false,1120,1120,loopPass:1,loopEnd:markerB);
Check(wrapTracker.Active==null,"loop wrap does not flash either boundary marker and leaves slow red feedback");
var innerCue=markerA with{Id=Guid.NewGuid().ToString("N"),Seconds=1.1};
var innerTracker=new StagePad.App.MarkerFeedback();innerTracker.Observe("inner-loop",[markerA,innerCue,markerB],1.9,true,false,1000,1000,loopEnd:markerB,loopStart:markerA);innerTracker.Observe("inner-loop",[markerA,innerCue,markerB],1.15,true,false,1250,1250,loopPass:1,loopEnd:markerB,loopStart:markerA);
Check(innerTracker.Active==null,"interior markers in an active loop never produce colored feedback");
innerTracker.Observe("inner-loop",[markerA,innerCue,markerB],1.3,true,false,1400,1400,loopPass:1,loopEnd:markerB,loopStart:markerA);
Check(!innerTracker.InProgress(1400) && !innerTracker.Illuminated(1400,true),"active loop suppresses all colored flashes throughout playback");
innerTracker.Observe("inner-loop",[markerA,innerCue,markerB],1.4,true,false,1500,1500);
Check(innerTracker.Active==null,"removing loop does not flash markers that were previously crossed");
innerTracker.Observe("inner-loop",[markerA,innerCue,markerB],2.01,true,false,2120,2120);
Check(innerTracker.Active?.Id==markerB.Id,"normal colored feedback resumes for future crossings after loop removal");
var triggerCue=markerA with{Seconds=.01,MidiTrigger=new(){Kind=MidiKind.ControlChange,Controller=7,ControlValue=88},OscTrigger=new(){Address="/cue",Arguments=[new(OscArgumentType.Int,"7")]}};
var triggerRoundtrip=System.Text.Json.JsonSerializer.Deserialize<AudioMarker[]>(System.Text.Json.JsonSerializer.Serialize(new[]{triggerCue},Projects.Json),Projects.Json)!;
Check(AudioMarkers.Same([triggerCue],triggerRoundtrip),"trigger metadata roundtrip is structurally equal across IPC snapshots");
AudioMarkers.Validate(triggerRoundtrip,1);
foreach(var invalidTrigger in new[]{triggerCue with{MidiTrigger=new(){Behavior=NoteBehavior.Gate}},triggerCue with{MidiTrigger=new(){DelayMs=20}},triggerCue with{OscTrigger=new(){DelayMs=20}},triggerCue with{OscTrigger=new(){Port=0}}})
{
    bool invalidCue=false;try{AudioMarkers.Validate([invalidTrigger]);}catch(InvalidDataException){invalidCue=true;}Check(invalidCue,"marker trigger rejects gates delays and invalid destinations");
}
var triggerMixer=new Mixer();triggerMixer.Post(new(AudioOp.Install,Source:new MemorySource(new float[48000*2]),Markers:[triggerCue],MarkerVersion:17,SignalEpoch:23));triggerMixer.Post(new(AudioOp.Play,SignalEpoch:23));triggerMixer.Render(output);
Check(triggerMixer.TryReadMarker(out var firstSignal) && firstSignal.Marker.Id==triggerCue.Id && firstSignal.Version==17 && firstSignal.SignalEpoch==23 && !triggerMixer.TryReadMarker(out _),"audio callback emits one bounded marker signal with version and cancellation stamps");
triggerMixer.Post(new(AudioOp.Seek,Frame:40000,SignalEpoch:24));triggerMixer.Render(output);Check(!triggerMixer.TryReadMarker(out _),"manual seek never emits skipped trigger signals");
triggerMixer.Post(new(AudioOp.Seek,Frame:0,SignalEpoch:25));triggerMixer.Render(output);Check(triggerMixer.TryReadMarker(out var repeatSignal) && repeatSignal.SignalEpoch==25,"backward seek rearms future trigger crossing");
var zeroCue=triggerCue with{Seconds=0};var boundaryCue=triggerCue with{Id=Guid.NewGuid().ToString("N"),Seconds=.05};
var triggerLoop=new Mixer();triggerLoop.Post(new(AudioOp.Install,Source:new MemorySource(new float[4800]),Loop:new LoopRegion(new SeekBuffer(0,new float[4800])),Markers:[zeroCue,boundaryCue]));triggerLoop.Post(new(AudioOp.Play));triggerLoop.Render(new float[9600]);
var orderedSignals=new List<string>();while(triggerLoop.TryReadMarker(out var e))orderedSignals.Add(e.Marker.Id);
Check(orderedSignals.SequenceEqual(new[]{zeroCue.Id,boundaryCue.Id,zeroCue.Id,boundaryCue.Id,zeroCue.Id}),"loop marker trigger order includes each end and next start exactly once");
long triggerAlloc=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++)triggerLoop.Render(output);Check(GC.GetAllocatedBytesForCurrentThread()==triggerAlloc && triggerLoop.MarkerDrops>0 && triggerLoop.CallbackFaults==0,"trigger queue saturation stays bounded and never allocates or blocks audio");
triggerLoop.Panic();Check(firstSignal.Epoch!=triggerLoop.EventEpoch,"PANIC invalidates earlier marker signal epochs");
var captureProject=new ProjectDocument{MarkerCapture=new(16,126)};Projects.Validate(captureProject);
Check(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(captureProject,Projects.Json),Projects.Json)!.MarkerCapture==captureProject.MarkerCapture,"marker capture MIDI key persists in project JSON");
Check(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>("{}",Projects.Json)!.MarkerCapture==null,"older shows default to disabled marker MIDI key");
foreach(var badCapture in new[]{new MarkerCaptureBinding(0,1),new(17,1),new(1,-1),new(1,128)})
{
    bool rejectedCapture=false;try{Projects.Validate(new(){MarkerCapture=badCapture});}catch(InvalidDataException){rejectedCapture=true;}Check(rejectedCapture,"invalid marker capture channel or note rejected");
}
var captureSlots=(SlotSettings[])captureProject.Slots.Clone();captureSlots[0]=captureSlots[0] with{PadChannel=16,PadNote=126};bool conflictedCapture=false;
try{Projects.Validate(captureProject with{Slots=captureSlots});}catch(InvalidDataException){conflictedCapture=true;}Check(conflictedCapture,"marker capture key cannot collide with a slot including emergency slots");
foreach(var action in new[]{SlotAction.Midi,SlotAction.Osc,SlotAction.MidiOsc})
    Check(StagePad.App.PlayerSelection.CommandOnly(new SlotSettings{Action=action}),"command activation retains playing audio: "+action);
foreach(var action in new[]{SlotAction.Audio,SlotAction.Both,SlotAction.AudioOsc,SlotAction.All})
    Check(!StagePad.App.PlayerSelection.CommandOnly(new SlotSettings{Action=action,File="track.wav"}),"audio activation keeps normal selection: "+action);
Check(StagePad.App.PlayerSelection.CommandOnly(new SlotSettings{Action=SlotAction.Both}),"combined cue without audio follows command policy");
Check(!StagePad.App.PlayerSelection.CommandOnly(new SlotSettings{Action=SlotAction.Midi,EmergencyPauseAll=true}),"global pause retains normal selection");
Check(!StagePad.App.PlayerSelection.CommandOnly(new SlotSettings{Action=SlotAction.Marker}),"marker remains independent");
Check(!StagePad.App.PlayerSelection.CommandOnly(null),"missing settings preserve normal selection");
Check(StagePad.App.PlayerSelection.FollowAudio(1,2,4,i=>i==1 || i==2)==1,"command keeps the currently displayed playing track");
Check(StagePad.App.PlayerSelection.FollowAudio(3,2,4,i=>i==1 || i==2)==2,"command returns to most recently started playing track");
Check(StagePad.App.PlayerSelection.FollowAudio(2,2,4,i=>i==1)==1,"ended track falls back to remaining playing track");
Check(StagePad.App.PlayerSelection.FollowAudio(3,-1,4,i=>i==1)==1,"fallback tolerates absent engine playing hint");
Check(StagePad.App.PlayerSelection.FollowAudio(99,99,4,i=>false)==-1,"no playing track preserves command details and rejects invalid indices");
var expectedWave=new StagePad.App.WaveformIdentity("engine-a",2,10);
Check(StagePad.App.WaveformIdentity.Accepts(expectedWave,true,"engine-a",2,10,true,[.2f,.8f]),"waveform accepts complete data for exact source identity");
foreach(var invalidWave in new (bool Ok,string Instance,int Slot,int Revision,bool Ready)[]{(Ok:true,Instance:"engine-b",Slot:2,Revision:10,Ready:true),(true,"engine-a",3,10,true),(true,"engine-a",2,9,true),(true,"engine-a",2,10,false),(false,"engine-a",2,10,true)})
    Check(!StagePad.App.WaveformIdentity.Accepts(expectedWave,invalidWave.Ok,invalidWave.Instance,invalidWave.Slot,invalidWave.Revision,invalidWave.Ready,[.5f]),"waveform rejects changed source slot generation engine or incomplete response");
foreach(var invalidPeaks in new float[]?[]{null,[],[float.NaN],[float.PositiveInfinity],[-.1f],[1.1f]})Check(!StagePad.App.WaveformIdentity.Accepts(expectedWave,true,"engine-a",2,10,true,invalidPeaks),"empty or invalid waveform never becomes a permanently loaded cache entry");
string tinyWave=Path.Combine(Path.GetTempPath(),"stagepad-tiny-wave-"+Guid.NewGuid()+".pcm");
try
{
    using(var stream=File.Create(tinyWave))stream.Write(MemoryMarshal.AsBytes(new float[]{.5f,.5f}.AsSpan()));
    Check(WavePeaks.Build(tinyWave).SequenceEqual(new[]{.5f}),"single-frame audio has a full waveform bin instead of 1023 empty bins");
    using(var stream=File.Create(tinyWave))stream.Write(MemoryMarshal.AsBytes(new float[]{.5f,.5f,.7f,.7f}.AsSpan()));
    Check(WavePeaks.Build(tinyWave).SequenceEqual(new[]{.5f,.7f}),"very short clips retain both timeline edges without empty padding");
}
finally{File.Delete(tinyWave);}
Check(StagePad.App.UiPreferences.Parse("{}").AutoSaveProjects,"auto-save defaults to enabled for existing settings");
Check(StagePad.App.UiPreferences.Parse("{}").ShowTooltips,"tooltips enabled for existing settings");
Check(!StagePad.App.UiPreferences.Parse((customPreferences with {ShowTooltips=false}).ToJson()).ShowTooltips,"disabled tooltips persist across restart");
var autoPrefs=new StagePad.App.UiPreferences(AutoSaveProjects:false);Check(!StagePad.App.UiPreferences.Parse(autoPrefs.ToJson()).AutoSaveProjects,"auto-save preference roundtrips independently of show data");
// 1.1: emergency guard, defaults, content and device-specific feedback values.
var guard=new HoldActivation();guard.Press("mouse",1000);guard.Press("mouse",2500);
Check(!guard.Consume(3999) && guard.Progress(2500)==.5,"hold cannot activate early or be accelerated by repeat presses");
Check(guard.Consume(4000) && !guard.Consume(9000),"hold activates once at three seconds and never repeats while held");
guard.Release("mouse");guard.Press("midi",10000);guard.Release("midi");Check(!guard.Consume(14000),"early release cancels emergency without delayed activation");
guard.Press("midi",15000);guard.Clear();Check(!guard.Consume(19000),"disconnect or panic clears emergency arming");
guard.Press("mouse",20000);guard.Press("midi",21000);guard.Release("mouse");Check(!guard.Consume(23999) && guard.Consume(24000),"independent inputs each require their own continuous three-second hold");
var destinations=new CommandDefaults{MidiChannel=7,OscHost="192.168.1.50",OscPort=9000,OscAddress="/mix/main"};destinations.Validate();
Check(destinations.Midi().Channel==7 && destinations.Osc().Host=="192.168.1.50" && destinations.Osc().Port==9000,"new command templates inherit saved channel and OSC destination");
var defaultsJson=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(new ProjectDocument{CommandDefaults=destinations},Projects.Json),Projects.Json)!;
Check(defaultsJson.CommandDefaults==destinations,"show command destinations roundtrip independently of slot commands");
Check(System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>("{}",Projects.Json)!.CommandDefaults.MidiChannel==1,"old shows receive safe default destinations");
var protectedEmergencySetting=new SlotSettings{EmergencyPauseAll=true,EmergencyHold=true};Check(System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(protectedEmergencySetting,Projects.Json),Projects.Json)!.EmergencyHold,"emergency hold option survives save and reload");
Check(!new SlotSettings().EmergencyHold,"old emergency slots remain immediate unless protection is selected");
var commandSlot=new SlotSettings{Action=SlotAction.Midi,MidiCommands=[new(){Channel=7}],PadChannel=3,PadNote=64};
Check(SlotContent.Configured(commandSlot) && !SlotContent.Configured(new()),"MIDI-only pads are configured and empty audio pads remain unlit");
Check(SlotContent.Configured(new(){Action=SlotAction.Osc,OscCommands=[new()]}),"OSC-only content is recognized without audio");
Check(PadLedFrame.Message(commandSlot,false)==MidiCodec.Note(3,64,20,true) && PadLedFrame.Message(commandSlot,true)==MidiCodec.Note(3,64,127,true),"generic LED idle and active codes target mapped note and input channel");
new PadLedFrame("controller",[PadLedFrame.Message(commandSlot,true)]).Validate();
bool invalidLed=false;try{new PadLedFrame("controller",[0xB0]).Validate();}catch(InvalidDataException){invalidLed=true;}Check(invalidLed,"feedback profile rejects arbitrary MIDI commands");
bool sharedLed=false;try{Projects.Validate(new(){Routing=new(){MidiOutput="lights",PadFeedbackOutput="lights"}});}catch(InvalidDataException){sharedLed=true;}Check(sharedLed,"feedback output cannot be routed to the command destination");

Check(destinations.Resolve(destinations.Midi() with{Channel=1}).Channel==1,"preloaded MIDI channel can be customized independently");
Check(destinations.Resolve(new MidiSettings{Channel=3}).Channel==3,"custom MIDI commands retain their own channel");
var linkedOsc=destinations.Resolve(new OscCommand{UseShowDestination=true,Host="127.0.0.1",Port=8000,Address="/channel/1/mute"});
Check(linkedOsc.Host==destinations.OscHost && linkedOsc.Port==9000 && linkedOsc.Address=="/channel/1/mute","shared OSC target changes host/port without changing per-command address");
Check(destinations.Resolve(new OscCommand{Port=8123}).Port==8123,"custom OSC target does not follow global defaults");
Projects.Validate(new(){Schema=1});Check(new ProjectDocument().Schema==6,"1.6 accepts legacy shows and writes schema 6");
Check(new ProjectDocument().Slots.All(s=>s.Action==SlotAction.None && !s.EmergencyPauseAll),"new show starts with no actions selected");
var volumeDefaults=Projects.Resize(new(){DefaultSlotVolume=.42f},20);
Check(volumeDefaults.Slots[16].Volume==.42f && volumeDefaults.Slots[0].Volume==1,"new slots inherit volume without overwriting existing slots");
var frozen=Projects.MaterializeDestinations(new(){CommandDefaults=destinations,Slots=[new(){MidiCommands=[new(){UseShowDestination=true}],OscCommands=[new(){UseShowDestination=true,Address="/custom"}],Markers=[new(){MidiTrigger=new(){UseShowDestination=true},OscTrigger=new(){UseShowDestination=true,Address="/cue"}}]}]});
Check(frozen.Slots[0].MidiCommands![0].Channel==7 && !frozen.Slots[0].MidiCommands![0].UseShowDestination && frozen.Slots[0].OscCommands[0].Port==9000 && frozen.Slots[0].OscCommands[0].Address=="/custom","legacy linked commands freeze effective destination and preserve custom fields");
var frozenAgain=Projects.MaterializeDestinations(frozen with{CommandDefaults=new(){MidiChannel=2,OscPort=7777}});
Check(frozenAgain.Slots[0].MidiCommands![0].Channel==7 && frozenAgain.Slots[0].Markers[0].OscTrigger!.Port==9000,"new defaults never reroute existing slot or marker commands");
Check(destinations.Midi().Channel==7 && !destinations.Midi().UseShowDestination && destinations.Osc().Port==9000 && !destinations.Osc().UseShowDestination,"new commands preload editable destinations without a link");
Projects.ValidateSlot(new(){Action=SlotAction.Marker});
bool exclusiveMarker=false;try{Projects.ValidateSlot(new(){Action=SlotAction.Marker,EmergencyPauseAll=true});}catch(InvalidDataException){exclusiveMarker=true;}
Check(exclusiveMarker,"marker action cannot be combined with emergency");
// Playback cuts keep absolute source coordinates while enforcing the audible interval.
var trimA=new AudioMarker{Seconds=.1,Label="Trim start"};var trimB=new AudioMarker{Seconds=.3,Label="Trim end"};
var trimValue=new MarkerTrim(trimA.Id,trimB.Id);var trimMarkers=new[]{trimA,trimB};
Check(MarkerTrims.Frames(trimValue,trimMarkers,1)==(4800L,14400L),"marker trim resolves sample-accurate start and end");
Check(MarkerTrims.Frames(new(trimA.Id),trimMarkers,1)==(4800L,48000L),"start-only trim retains original end");
Check(MarkerTrims.Frames(new(EndId:trimB.Id),trimMarkers,1)==(0L,14400L),"end-only trim retains original start");
foreach(var invalid in new[]{new MarkerTrim(trimB.Id,trimA.Id),new MarkerTrim("missing",trimB.Id),new MarkerTrim(trimA.Id,trimA.Id)})
{bool invalidTrimRejected=false;try{MarkerTrims.Frames(invalid,trimMarkers,1);}catch(InvalidDataException){invalidTrimRejected=true;}Check(invalidTrimRejected,"invalid trim rejected before changing playback");}
bool badTrimDuration=false;try{MarkerTrims.Frames(trimValue,trimMarkers,.2);}catch(InvalidDataException){badTrimDuration=true;}Check(badTrimDuration,"trim outside source duration rejected");
MarkerTrims.ValidateLoop(trimValue,new(true,trimA.Id,trimB.Id),trimMarkers);
var outsideLoopMarker=trimB with{Id=Guid.NewGuid().ToString("N"),Seconds=.8};bool outsideTrimLoop=false;
try{MarkerTrims.ValidateLoop(trimValue,new(true,trimA.Id,outsideLoopMarker.Id),[..trimMarkers,outsideLoopMarker]);}catch(InvalidDataException){outsideTrimLoop=true;}
Check(outsideTrimLoop,"loop outside trimmed interval rejected");
var trimmedMixer=new Mixer();var trimmedSamples=Enumerable.Repeat(.1f,96000).ToArray();
trimmedMixer.Post(new(AudioOp.Install,Source:new MemorySource(trimmedSamples),Trim:new(4800,14400)));
trimmedMixer.Post(new(AudioOp.Play));trimmedMixer.Render(output);
Check(trimmedMixer.View(0).Frame==5824 && output.Any(x=>x>0),"Play starts from trim marker without playing excluded intro");
trimmedMixer.Post(new(AudioOp.Pause));trimmedMixer.Render(output);long trimmedPause=trimmedMixer.View(0).Frame;
trimmedMixer.Post(new(AudioOp.Play));trimmedMixer.Render(output);Check(trimmedMixer.View(0).Frame==trimmedPause+1024,"trim preserves pause and resume position");
trimmedMixer.Render(new float[48000]);Check(trimmedMixer.View(0).Frame==14400 && trimmedMixer.View(0).State==VoiceState.Ended,"oversized render ends exactly at trim marker");
trimmedMixer.Post(new(AudioOp.Seek,Frame:0));trimmedMixer.Render(output);Check(trimmedMixer.View(0).Frame==4800,"seek cannot enter trimmed intro");
trimmedMixer.Post(new(AudioOp.Seek,Frame:47000));trimmedMixer.Render(output);Check(trimmedMixer.View(0).Frame==14400,"seek cannot enter trimmed outro");
trimmedMixer.Post(new(AudioOp.Trigger));trimmedMixer.Render(output);Check(trimmedMixer.View(0).Frame==5824,"MIDI-style trigger at trim end restarts at trim start");
trimmedMixer.Panic();trimmedMixer.Render(output);Check(trimmedMixer.View(0).Frame==4800 && trimmedMixer.View(0).State==VoiceState.Stopped,"PANIC resets trimmed track to its start");
trimmedMixer.Post(new(AudioOp.Trim,Ticket:900));trimmedMixer.Render(output);trimmedMixer.Post(new(AudioOp.Play));trimmedMixer.Render(output);
Check(trimmedMixer.View(0).Frame==1024 && trimmedMixer.AppliedTicket==900,"removing trim restores full track and acknowledges retired preview");
var trimPreviewMixer=new Mixer();trimPreviewMixer.Post(new(AudioOp.Install,Source:new ThrowingSource(),Trim:new(4800,14400,new SeekBuffer(4800,Enumerable.Repeat(.1f,19200).ToArray()))));trimPreviewMixer.Post(new(AudioOp.Play));trimPreviewMixer.Render(output);
Check(trimPreviewMixer.CallbackFaults==0 && trimPreviewMixer.View(0).Starvations==0,"preloaded trim start avoids unbuffered streaming reads");
var trimLoopMixer=new Mixer();trimLoopMixer.Post(new(AudioOp.Install,Source:new MemorySource(trimmedSamples),Trim:new(4800,14400),Loop:new LoopRegion(new SeekBuffer(4800,Enumerable.Repeat(.1f,19200).ToArray()))));trimLoopMixer.Post(new(AudioOp.Play));
for(int n=0;n<10;n++)trimLoopMixer.Render(output);
long trimAlloc=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++)trimLoopMixer.Render(output);
long trimAllocatedBytes=GC.GetAllocatedBytesForCurrentThread()-trimAlloc;
Check(trimLoopMixer.View(0).State==VoiceState.Playing && trimLoopMixer.View(0).Frame is >=4800 and <14400 && trimLoopMixer.CallbackFaults==0,"loop remains inside trimmed bounds");
Check(trimAllocatedBytes==0,"trimmed loop audio callback allocates no managed memory");
var trimReading=StagePad.App.UiPlaybackClock.Read(.15,1,false,false,1000,1000,trimStart:.1,trimEnd:.3);
Check(Math.Abs(trimReading.Position-.15)<.000001 && trimReading.Duration==1 && trimReading.Elapsed==0 && trimReading.Remaining==1,"trimmed UI clock reports effective duration without losing source coordinates");
Check(StagePad.App.UiPlaybackClock.Read(.3,1,false,true,1000,1000,trimStart:.1,trimEnd:.3).Remaining==0,"trim end shows zero remaining");
var legacyLaunchSlot=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>("{}",Projects.Json)!;
Check(!legacyLaunchSlot.BlockOtherStarts && !legacyLaunchSlot.StopOthersOnStart && !legacyLaunchSlot.RequiresHold,"old slots keep launch behavior");
var launchShow=new ProjectDocument{SlotCount=1,Slots=[legacyLaunchSlot with{HoldToStart=true,BlockOtherStarts=true,StopOthersOnStart=true}]};
var launchCopy=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(launchShow,Projects.Json),Projects.Json)!;
Projects.Validate(launchCopy);Projects.Validate(launchCopy with{Schema=4,Slots=[legacyLaunchSlot]});
Check(launchCopy.Slots[0] is {RequiresHold:true,BlockOtherStarts:true,StopOthersOnStart:true},"launch protections survive show roundtrip");
var trimShow=new ProjectDocument{Slots=[new(){Markers=trimMarkers,MarkerTrim=trimValue}],SlotCount=1};Projects.Validate(trimShow);
var trimCopy=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(trimShow,Projects.Json),Projects.Json)!;
Check(trimCopy.Schema==6 && trimCopy.Slots[0].MarkerTrim==trimValue,"schema 6 roundtrip preserves non-destructive playback bounds");
var cancelledStartMixer=new Mixer();cancelledStartMixer.Post(new(AudioOp.Install,Source:new MemorySource(audio)));cancelledStartMixer.Render(output);
cancelledStartMixer.Post(new(AudioOp.Play,Ticket:1234));cancelledStartMixer.Panic();cancelledStartMixer.Render(output);
Check(cancelledStartMixer.AppliedTicket==1234 && cancelledStartMixer.View(0).State==VoiceState.Stopped,"PANIC acknowledges cancelled start fences without restarting audio");
var pcmRegion = new MemorySource(audio).Slice(111, 2511);
Check(pcmRegion.ResidentBytes == 0 && pcmRegion.Frames == 2400 &&
    pcmRegion.ReadAt(111, output) == 1024 && output.AsSpan().SequenceEqual(audio.AsSpan(222,2048)),
    "resident loop shares original PCM at exact frame offset");
var fixedMixer=new Mixer();fixedMixer.Post(new(AudioOp.Install,Source:new ConstantSource()));fixedMixer.Post(new(AudioOp.Configure,FixedVolume:.4f));fixedMixer.Post(new(AudioOp.Trigger));fixedMixer.Render(output);
Check(fixedMixer.View(0).Volume==.4f,"fixed preset initialized at start");
fixedMixer.Post(new(AudioOp.Volume,Value:.7f));fixedMixer.Render(output);Check(fixedMixer.View(0).Volume==.7f,"manual gain is allowed with fixed preset");
fixedMixer.Post(new(AudioOp.Trigger));fixedMixer.Render(output);Check(fixedMixer.View(0).Volume==.4f,"fixed gain resets on new start");
var fixedCopy=System.Text.Json.JsonSerializer.Deserialize<SlotSettings>(System.Text.Json.JsonSerializer.Serialize(new SlotSettings{FixedVolume=.4f},Projects.Json),Projects.Json)!;Check(fixedCopy.FixedVolume==.4f,"fixed preset roundtrip");
var package=new CommandPackage{Name="Cue",Midi=[new(){Channel=4}],Osc=[new(){Address="/cue"}]};var packageSlot=new SlotSettings{Action=SlotAction.MidiOsc,CommandPackageIds=[package.Id],Markers=[new(){Seconds=1,CommandPackageIds=[package.Id]}]};var packageProject=new ProjectDocument{SlotCount=1,Slots=[packageSlot],CommandLibrary=[package]};Projects.Validate(packageProject);
var packageCopy=System.Text.Json.JsonSerializer.Deserialize<ProjectDocument>(System.Text.Json.JsonSerializer.Serialize(packageProject,Projects.Json),Projects.Json)!;Projects.Validate(packageCopy);Check(AudioMarkers.Same(packageCopy.Slots[0].Markers,packageSlot.Markers) && CommandPackages.ResolveSlot(packageCopy.CommandLibrary,packageCopy.Slots[0]).MidiCommands![0].Channel==4,"package assignments roundtrip and resolve shared commands");
var changedPackage=package with{Midi=[new(){Channel=8}]};Check(CommandPackages.ResolveSlot([changedPackage],packageSlot).MidiCommands![0].Channel==8,"editing package updates all references without copying commands");
bool missingPackage=false;try{Projects.Validate(packageProject with{CommandLibrary=[]});}catch(InvalidDataException){missingPackage=true;}Check(missingPackage,"deleting a referenced package is rejected");
var directTrim=new MarkerTrim(StartSeconds:.1,EndSeconds:.3);Check(MarkerTrims.Frames(directTrim,[],1)==(4800L,14400L),"independent source-time trim is sample accurate");
var envelopePoints=VolumeEnvelope.Prepare([new(.1,.5f),new(.2,0)]);int gainSegment=0;Check(Math.Abs(VolumeEnvelope.At(envelopePoints,2400,ref gainSegment)-.75f)<.00001f && VolumeEnvelope.At(envelopePoints,9600,ref gainSegment)==0 && VolumeEnvelope.At(envelopePoints,0,ref gainSegment)==1,"volume automation interpolates and follows backward seek");
var automationMixer=new Mixer();automationMixer.Post(new(AudioOp.Install,Source:new ConstantSource()));automationMixer.Post(new(AudioOp.Configure,GainPoints:VolumeEnvelope.Prepare([new(0,.5f)])));automationMixer.Post(new(AudioOp.Play));automationMixer.Render(output);Check(Math.Abs(output[^1]-.01f)<.000001f,"automation gain multiplies PCM without altering source");
long envelopeAllocated=GC.GetAllocatedBytesForCurrentThread();for(int testBlock=0;testBlock<1000;testBlock++)automationMixer.Render(output);Check(GC.GetAllocatedBytesForCurrentThread()==envelopeAllocated,"automation path remains allocation free");
var vp=TimelineViewport.Full.WithZoom(4,.4);
Check(Math.Abs(vp.ToSource(.4)-.4)<1e-10 && Math.Abs(vp.ToView(.4)-.4)<1e-10,"zoom keeps its source anchor and maps both directions");
Check(TimelineViewport.Full.WithZoom(100,0).Zoom==32 && new TimelineViewport(1,.25).End==1 && !vp.Contains(0),"viewport bounds and zoom clamps");
var defaultAnchors=VolumeEnvelope.WithEndpoints([],5);
Check(defaultAnchors.SequenceEqual(new VolumePoint[]{new(0,1),new(5,1)}),"new envelope has unity start and end anchors");
var legacyCurve=new VolumePoint[]{new(1,.6f),new(3,.2f)};
var anchoredCurve=VolumeEnvelope.WithEndpoints(legacyCurve,5);
Check(anchoredCurve[0]==new VolumePoint(0,1) && anchoredCurve[^1]==new VolumePoint(5,.2f),"legacy automation anchors preserve implicit gains");
var beforeAnchors=VolumeEnvelope.Prepare(legacyCurve);var afterAnchors=VolumeEnvelope.Prepare(anchoredCurve);int oldSeg=0,newSeg=0;
for(long frame=0;frame<=5*Mixer.Rate;frame+=1499)Check(Math.Abs(VolumeEnvelope.At(beforeAnchors,frame,ref oldSeg)-VolumeEnvelope.At(afterAnchors,frame,ref newSeg))<.000001f,"explicit anchors preserve gain at source frames");
var maxLegacy=Enumerable.Range(1,64).Select(i=>new VolumePoint(i/100d,.5f)).ToArray();
Check(VolumeEnvelope.FitEndpoints(VolumeEnvelope.WithEndpoints(maxLegacy,1),1).SequenceEqual(maxLegacy),"legacy 64 point envelope retains every meaningful point");
var bulkTemplate=new AudioMarker{OscTrigger=new(){Address="/batch"}};
var bulkSource=new[]{markerZero,markerA,markerB};var bulkSelected=new[]{markerA.Id,markerB.Id};
var bulkEdited=AudioMarkers.BulkChange(bulkSource,bulkSelected,bulkTemplate,false,10);
Check(bulkEdited[0]==markerZero && bulkEdited[1]==markerA with{OscTrigger=bulkTemplate.OscTrigger} && bulkEdited[2]==markerB with{OscTrigger=bulkTemplate.OscTrigger},"bulk trigger replacement preserves unselected marker, identity, time, label and color");
Check(AudioMarkers.BulkChange(bulkEdited,bulkSelected,null,true,10).SequenceEqual(new[]{markerZero}),"bulk deletion preserves unselected marker");
bool duplicateRejected=false;try{AudioMarkers.BulkChange(bulkSource,[markerA.Id,markerA.Id],null,true,10);}catch(InvalidDataException){duplicateRejected=true;}Check(duplicateRejected,"bulk rejects duplicated selection IDs");
var sustained = new Mixer();
sustained.Post(new(AudioOp.Install, Source: new ConstantSource()));
sustained.Post(new(AudioOp.Play));
sustained.Render(output);
long sustainedFrames = 25L * 60 * Mixer.Rate;
for (long frame = 0; frame < sustainedFrames; frame += output.Length / 2)
{
    if (frame % 65536 == 0)
    {
        sustained.Post(new(AudioOp.Master, Value: frame % 131072 == 0 ? .5f : 1));
        sustained.Post(new(AudioOp.Volume, Value: frame % 262144 == 0 ? .25f : 1));
    }
    sustained.Render(output);
}
foreach (var (slotGain, masterGain) in new[] { (1f,1f), (.5f,1f), (1f,.5f), (.5f,.25f) })
{
    sustained.Post(new(AudioOp.Master, Value: masterGain));
    sustained.Post(new(AudioOp.Volume, Value: slotGain));
    sustained.Render(output);
    Check(output[^1] == .02f * slotGain * masterGain, "steady PCM output equals source times slot times master");
}
sustained.Post(new(AudioOp.Master, Value: float.NaN));
sustained.Post(new(AudioOp.Volume, Value: float.PositiveInfinity));
sustained.Render(output);
Check(output[^1] == .02f * .5f * .25f && sustained.View(0).Frame >= sustainedFrames &&
    sustained.View(0).Starvations == 0 && sustained.ClippedSamples == 0 && sustained.CallbackFaults == 0,
    "25 simulated minutes of PCM and invalid gain commands preserve finite output");
var overload = new Mixer();
overload.Post(new(AudioOp.Install, Source: new MemorySource(Enumerable.Repeat(2f,4096).ToArray())));
overload.Post(new(AudioOp.Play));
overload.Render(output);
Check(overload.ClippedSamples > 0 && output.Max() == 1, "counts samples exceeding output range");
Console.WriteLine($"{passed} checks passed. Windows/WASAPI/hardware tests are NOT covered by this suite.");

sealed class ThrowingSource : IAudioSource { public long Frames => 48000; public long ResidentBytes => 0; public string? Error => null; public int ReadAt(long p, Span<float> s) => throw new IOException("Simulated"); public void Dispose() { } }
sealed class EmptySource : IAudioSource { public long Frames => 48000; public long ResidentBytes => 0; public string? Error => null; public int ReadAt(long p, Span<float> s) => 0; public void Dispose() { } }

sealed class ConstantSource : IAudioSource { public long Frames => long.MaxValue/4; public long ResidentBytes=>0; public string? Error=>null; public int ReadAt(long p,Span<float> s) { s.Fill(.02f); return s.Length/2; } public void Dispose() { } }

