# Testing StagePad Live

## Automated checks

Run `Build.ps1` on Windows with .NET SDK 10. It validates repository files, runs core and simulated integration tests, publishes the Windows app, then runs native WPF startup/rendering checks. Packaging stops if a required check fails. Logs are written to `artifacts/validation`.

The test projects can also run separately:

```powershell
dotnet run --project StagePad.Tests -c Release
dotnet run --project StagePad.IntegrationTests -c Release
```

Core tests cover mixing, queues, memory, markers, loops and data validation. Integration tests use simulated audio/MIDI devices and UDP loopback. WPF checks cover window construction, resources, editor roundtrips and rendering. Physical drivers and receiving devices need the manual checks below.

## Windows checklist

Record the app and Windows versions, display scaling, audio driver, MIDI controller and OSC receiver. Use a copy of your show when testing updates.

- [ ] Launch, close and reopen; no background processes or unexpected playback.
- [ ] Setup and Live at 100%, 150% and 200% scaling, normal and full-screen sizes, in all four languages.
- [ ] Slot actions aligned; + Marker on the left; long titles scroll and the compact +MARKER label fits.
- [ ] Wheel, Shift-wheel, trackpad and draggable scrollbars work at a usable speed, including nested lists and horizontal scrolling.
- [ ] Empty pads cannot trigger; loading audio enables Audio. Waveforms fill their width and resize correctly.
- [ ] One-shot, Hold, protected and toggle-pause modes; volume changes from mouse/MIDI survive retrigger, save and reopen.
- [ ] Default volume affects new slots only. Applying to all slots is blocked while tracks are playing or paused.
- [ ] New MIDI/OSC commands preload editable defaults; changing defaults leaves existing commands and imported legacy destinations unchanged.
- [ ] MIDI/OSC-only pad feedback; command order, waits, tests, duplicate/reorder controls and STOP cancellation.
- [ ] Emergency: immediate or three-second hold; early release, lost focus, MIDI disconnect and STOP cancel pending holds.
- [ ] Add, edit and delete markers; double-click seek; seven colored flashes outside loops; reduced-motion setting.
- [ ] + Marker slot is exclusive and captures only on selected playing audio in Setup. External marker LEARN remains separate. Neither captures with SHOW LOCK or in Live.
- [ ] Loop uses two existing markers, starts at the first and shows only slow red feedback. Marker commands still run each pass. Add markers while looping; remove a loop before changing its endpoints.
- [ ] New/Open/Save/Save as, dirty-show confirmation, rename, duplicate, delete and import/export with audio.
- [ ] Auto-save on/off, writes during playback, .bak backup, failed-write retry and closing immediately after an edit.
- [ ] MIDI release/reconnect without stuck notes; independent master/track CC, relative encoders and soft takeover.
- [ ] OSC receiver confirms addresses, types and command timing; the app's send counter alone is insufficient.
- [ ] Optional Note On LED feedback stays off until configured. Test device-specific LED codes and use an output separate from MIDI commands.
- [ ] Open schema-1/2 shows and save schema 3. Keep originals for older app versions.
- [ ] Update and rollback while idle; original shows and audio remain available.
- [ ] Run the intended show duration with the actual equipment; check audio continuity, CPU/RAM and shutdown.

## Version 1.2 - playback boundaries and waveform selection

- Choose start-only, end-only and two-Marker cuts on short and streamed tracks. Confirm no excluded Audio is heard.
- Check Play, MIDI retrigger, pause/resume, Hold release, STOP ALL and emergency pause with a cut.
- Seek before and after the selected interval; confirm the cursor stays inside playback boundaries.
- Apply a Loop inside the cut. Reject a Loop outside it, reversed boundaries and intervals under 50 ms.
- Confirm the light gray Loop waveform is visible at different window sizes. The waveform and Marker labels must remain readable.
- Save, close and reopen the Show. Confirm the cut survives, time displays use the cut duration and the original Audio file is unchanged.
- Restore the full track and confirm normal playback. Used boundary Markers must be protected from moving/deletion until then.
- Run the native WPF checks on Windows before publishing. Keep a 1.1 Show backup: schema 4 is not readable by older versions.

## 1.3 audio acceptance on Windows

1. Run Build.ps1 using the .NET 10 SDK. This runs Core, simulated integration, the actual isolated decoder on a generated 44.1 kHz mono MP3 and an over-range float WAV, plus the native WPF checks. The MP3 fixture is one second of a synthesized 440 Hz sine.
2. Use the same output endpoint, Windows per-app level, spatial/enhancement settings and sample format in StagePad and VLC. Disable VLC ReplayGain and effects. Record each application's WASAPI loopback separately. Compare the same steady section with both controls at 100%, then with either StagePad control at 50% (expected amplitude ratio 0.5, about -6.02 dB after the ramp). Record peak and RMS plus the time of any audible defect. Differences between decoders or clipping before the float conversion can survive import.
3. Load a 23 to 25 minute MP3 into one Slot. Check the audio log for pcm-ready and MemorySource (25 minutes requires about 549 MiB). Play to EOF, vary Master and Slot continuously by mouse and MIDI, then repeat with a 128 MiB Show budget: expect DiskSource. Compare against the same region of the original, including at the reported distortion time. Log output clipping, callback recovery, and the Slot starvation count before any seek or restart.
4. Repeat with active Marker loop, trim, seek, two loud overlapping tracks, and device removal/reconnection. For overlapping tracks keep enough headroom or expect audio-clip reports. Record dropouts separately from over-range samples. The 5-second callback watchdog detects a sustained stall, not individual Windows endpoint underruns.
5. Close and reopen. Confirm the previous owner-tagged PCM files disappear, an unrelated file in the cache survives, the original file hash and Show are intact, and played audio, cursor, loop and Slot rows remain readable at the display scale used on stage. Old GUID-only cache folders cannot identify their owner and are retained.

To exercise the production isolated importer outside WPF, run `dotnet run --project tools/audio-tests -c Release` on a machine with sufficient free space and memory (allow 2 GiB temporary disk and 1.5 GiB free RAM). It generates a 25-minute, over-range, mono float WAV at 44.1 kHz and checks frame count, sample peaks, full residency, the disk fallback and budget release. This fixture uses WAV for portable testing. The Windows build separately decodes the MP3 fixture through Media Foundation.

### Candidate validation record

Linux, .NET SDK 10.0.100, Release configuration. Core: 466 checks passed. Integration: 541 checks passed using simulated hardware. The production importer processed 72,000,000 stereo frames in each of two independent imports from the 25-minute WAV. With an 800 MiB budget the complete track was resident; with 128 MiB it used disk read-ahead. The measured peak in the checked block was 1.0 in both runs. Both reservations returned to zero after disposal. The separate 25-minute mixer simulation exercised continuous rendering and repeated volume changes faster than wall-clock time.

The Windows-targeted app and screenshot tool compiled with zero warnings/errors; demo data checks passed in four languages. Media Foundation MP3 decoding, native WPF rendering, physical MIDI, long wall-clock WASAPI playback and VLC level matching remain Windows acceptance items.


## Windows acceptance for the 1.4 preview

1. Open a copy of a 1.3 Show. Check that existing slots keep their launch behavior. Save and reopen in 1.4.
2. Play a backing track, then launch a pad that blocks other audio starts. Check that the backing continues and pressing another mixed cue sends neither audio nor its MIDI/OSC commands. After the blocking pad ends, check that a fresh press starts the cue.
3. Start a pad that stops other slots. Check immediate entry and the outgoing fade duration of each track. Compare with Global pause, which preserves track positions.
4. Release a protected pad before three seconds, then hold it through the countdown. Repeat with a momentary MIDI controller. Check cancellation and single activation.
5. Hover over the audio-blocking checkbox near the screen edge. Read the last line, move to another control and switch windows. Disable tips in Settings, restart, and verify that the preference persists.
6. Check the version beside the wordmark. With LED output disabled, verify the selector shows its state only once. Apply a dedicated port and check connection or error feedback.


## Version 1.5 - playing waveform after command-only cues

- In Setup and Live, start a track with a visible waveform and markers. Trigger MIDI-only, OSC-only and MIDI+OSC pads with mouse, keyboard and mapped MIDI controller. The playing track remains selected in the Player, with waveform, cursor, times and markers; command-pad feedback and auto-scroll still follow the triggered pad.
- Repeat rapidly, including three-second hold and early release. Check that the selected waveform never switches to command details while audio continues.
- Start two tracks, trigger command pads, and let the displayed track finish. Confirm the remaining playing track becomes the Player target. Seek and marker controls must address the displayed track, not a command pad.
- With no playing audio, activate a command-only pad and verify its details. Verify manual Setup selection, ordinary audio activation, Global pause, STOP ALL, Show reopening and no changes to audio output.

## Version 1.6 (built from stable 1.5)

- Work with a backup copy of a 1.5 Show. Reopen after saving as schema 6. Verify all existing inline commands and marker-linked trims/loops are preserved. Do not overwrite the original when upgrading to 1.6.
- Create a sequence in Command packages containing MIDI CC/note and OSC messages. Assign it to a command pad and a marker; test both against actual devices. Modify the package once and check that both references use the new commands. Check invalid references, deletion protection, ordering within each protocol, PANIC and SHOW LOCK.
- Mark a slot with Fixed volume and choose a preset. Play it, attempt current-track MIDI volume changes, adjust manually, pause/resume, then stop/start: MIDI must not alter that slot; manual changes survive pause/resume; a new start restores the preset. Master controls remain independent. Check persistence after reopening.
- Select another audio slot and return while the original is playing. Its markers and waveform must be restored. Activate a MIDI/OSC-only pad and verify the playing audio remains displayed.
- In the expanded audio editor, add, move and delete markers; assign packages; set start/end independently of markers and test fades and existing loops. Add/move/remove attenuation points, apply, play, verify envelope shape at output, seek, loop and reopen. Check that edits requiring stopped audio cannot alter an active or replaced source.
- Complete normal Build.ps1, native output decoding, actual WASAPI, physical controllers and OSC destinations, long real-time playback, and packaged execution before relying on the release in a live show.

- Editor follow-up: open the slot's **Editor** and the player's **Audio editor**, check the compact default size and resize to its minimum. In all four languages verify the three equal dark mode buttons, scrolling, marker selection and visibility of the waveform. In Volume automation check the 0/25/50/75/100% scale, point labels and exact gain/time when hovering or dragging, including both endpoints. Clicking the scale itself must not create points. Press **+ Marker** in the player with a ready, stopped, paused and playing track: exactly one marker should be added at the current position without opening the editor or changing an already-open editor's mode. Check loading/lock protection and a full marker list.

## Version 1.6 editor / audit regression

- From an empty envelope confirm 0:00 and source-end points at 100%; drag a boundary vertically, add/remove an interior point and apply. Reopen; compare a legacy envelope before/after without editing.
- Zoom from 1× to 32× with buttons and Ctrl+wheel, pan to both ends, return to 1×. Verify markers, trim/loop overlays, playhead and gain coordinates correspond to the same source time, with no change to playback position.
- Ctrl/Shift-select markers in the list; apply MIDI/OSC and package assignments, verify other fields are unchanged; clear triggers; delete a batch. Test rejected deletion including a protected loop/trim endpoint, stale revision, SHOW LOCK and a large batch.
- While holding an ordinary protected cue, move the manual or mapped MIDI current-track fader; the cue must still start at the expected hold interval.
- Repeat on the real performance PC at 100/125/150% DPI, with actual WASAPI, MIDI/OSC recipients and a large show. Test long audio and verify import time and visual precision.

## Version 1.6 crash regression (21 December 2026)

- In a stopped audio slot, open the Volume automation tab and add, move, remove, reset and apply points repeatedly. Test endpoints, dense envelopes of 64 points, zoom/pan, mouse capture loss, right click during a drag, and changing tabs or closing the editor. No source audio must be modified; existing automation remains draft until Apply.
- `StagePad.Tests` exercises stale and missing heartbeat, recovery after a long supervisor observation gap, and paired device/render stall. A genuinely stalled child is still recovered; after one stale observation wait for continuous evidence instead of killing immediately.
- `StagePad.IntegrationTests` injects 12 accept IO failures into a real named-pipe listener, then checks real client replies and cancellation. The native roundtrip requires Windows named-pipe permission. Only in a restricted environment that explicitly denies client access, set `STAGEPAD_TEST_RESTRICTED_IPC=1` to report the roundtrip as SKIP; default test behavior requires it. Do not use this flag for normal CI or native acceptance.
- Native WPF check covers point operations while zoomed, reset during drag, protected endpoint time, repeated rendering of dense 64-point curves, and other editor layouts. Repeat actual pointer operations on the target PC with the user's file.
- Watch for new `ipc-listen`, `ui-poll`, `envelope-render` and `watchdog` diagnostics (heartbeat age and consecutive observation duration). On the performance PC, verify sustained editing and audio output, MIDI/OSC and genuine isolated watchdog recovery.
