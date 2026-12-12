namespace TabletPen;

// Require repeated observations of the same USB transport before retiring a working session.
internal sealed class UsbHandoff
{
    private string? candidate;
    private long since;
    public void Reset() => candidate = null;
    public bool Confirm(string observation, long now) {
        if (candidate != observation) { candidate=observation; since=now; return false; }
        return now - since >= 2000;
    }
}
