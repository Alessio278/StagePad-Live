using StagePad.Core;

namespace StagePad.App;

// Keep the player target independent of command-pad activation and grid scrolling.
internal static class PlayerSelection
{
    public static bool CommandOnly(SlotSettings? settings) => settings != null && !settings.EmergencyPauseAll &&
        (!SlotActions.Audio(settings.Action) || settings.File == null) &&
        (SlotActions.Midi(settings.Action) || SlotActions.Osc(settings.Action));

    public static int FollowAudio(int selected, int currentPlaying, int count, Func<int, bool> isPlaying)
    {
        bool Playing(int slot) => (uint)slot < (uint)count && isPlaying(slot);
        if (Playing(selected)) return selected;
        if (Playing(currentPlaying)) return currentPlaying;
        for (int i = 0; i < count; i++) if (Playing(i)) return i;
        return -1;
    }
}
