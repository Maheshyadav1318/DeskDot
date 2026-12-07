using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Audio;

public static class SystemAlertPlayer
{
    private const uint MbIconAsterisk = 0x00000040;

    public static void PlayNotificationChime()
    {
        _ = User32.MessageBeep(MbIconAsterisk);
    }
}
