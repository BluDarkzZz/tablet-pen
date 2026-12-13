namespace TabletPen;

internal enum ConnectionMode { Auto, Usb, Wifi }

// Require repeated observations of the same USB transport before retiring a working session.
internal sealed class UsbHandoff
{
    // ADB discovery can transiently report "offline" while forwarded sockets are
    // still carrying input and decoder telemetry. Never switch on that alone.
    internal static bool IsStreaming(bool penOnline, bool videoReady, long lastState, long now) =>
        penOnline && videoReady && lastState > 0 && now - lastState is >= 0 and < 5000;

    private string? candidate;
    private long since;
    public void Reset() => candidate = null;
    public bool Confirm(string observation, long now) {
        if (candidate != observation) { candidate=observation; since=now; return false; }
        return now - since >= 2000;
    }
}
