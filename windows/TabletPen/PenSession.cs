namespace TabletPen;

internal sealed class PenSession(Mapping mapping, Action<PenInfo> inject)
{
    private enum State { Outside, Hover, Contact }
    private State state;
    private Sample last;
    public PenInfo LastInput { get; private set; }
    public long InjectionCount { get; private set; }
    internal bool InContact => state == State.Contact;

    public void Accept(Sample s)
    {
        // Windows latches inversion on entry to range. Some Android pens switch tools in place.
        if (state != State.Outside && s.Kind is Kind.Hover or Kind.Down or Kind.Move &&
            ((s.Fields ^ last.Fields) & Fields.Eraser) != 0) Release();
        switch (s.Kind)
        {
            case Kind.Heartbeat: return;
            case Kind.Hover:
                if (state == State.Contact) Lift(last);
                Emit(s, PointerFlags.Update | PointerFlags.InRange, State.Hover);
                break;
            case Kind.Down:
                if (state == State.Contact) Lift(last);
                if (state == State.Outside) Emit(s, PointerFlags.Update | PointerFlags.InRange, State.Hover);
                Contact(s, PointerFlags.Down);
                break;
            case Kind.Move:
                // After reconnecting, only a fresh physical down can start a stroke.
                if (state == State.Contact) Contact(s, PointerFlags.Update);
                break;
            case Kind.Up:
                if (state == State.Contact)
                {
                    // Give Windows the final contact location before lifting at the same pixel.
                    if (mapping.Injection(s) != mapping.Injection(last))
                        Contact(s with { Pressure = last.Pressure }, PointerFlags.Update);
                    Lift(s);
                }
                break;
            case Kind.Leave:
            case Kind.Cancel:
                Release();
                break;
        }
    }

    public void Release()
    {
        if (state == State.Contact) Lift(last);
        if (state == State.Hover) Emit(last, PointerFlags.Update, State.Outside);
    }

    private void Contact(Sample s, PointerFlags transition)
    {
        bool barrel = (s.Fields & (Fields.Barrel | Fields.Barrel2)) != 0;
        var button = barrel ? PointerFlags.SecondButton : PointerFlags.FirstButton;
        Emit(s, transition | button | PointerFlags.InRange | PointerFlags.InContact, State.Contact);
    }

    private void Lift(Sample s) => Emit(s, PointerFlags.Up | PointerFlags.InRange, State.Hover);

    private void Emit(Sample s, PointerFlags flags, State next)
    {
        bool pressure = s.Fields.HasFlag(Fields.Pressure);
        bool tilt = s.Fields.HasFlag(Fields.Tilt);
        // Android reports the direction the tip points. Windows describes where
        // the barrel leans. Project that opposite direction onto the X/Z and Y/Z planes.
        double horizontal = Math.Sin(s.Tilt), vertical = Math.Max(0, Math.Cos(s.Tilt));
        double x = -Math.Sin(s.Orientation) * horizontal, y = Math.Cos(s.Orientation) * horizontal;
        static int Degrees(double component, double z) => Math.Abs(component) < 0.000001
            ? 0 : (int)Math.Round(Math.Atan2(component, z) * 180 / Math.PI);
        uint toolFlags = 0;
        if (s.Fields.HasFlag(Fields.Eraser) && next != State.Outside)
            toolFlags = next == State.Contact ? 6u : 2u; // inverted while hovering, actively erasing on contact
        var pen = new PenInfo
        {
            Pointer = new PointerInfo { Flags = flags, Pixel = mapping.Injection(s) },
            Flags = toolFlags |
                ((s.Fields & (Fields.Barrel | Fields.Barrel2)) != 0 ? 1u : 0u),
            Mask = (pressure ? 1u : 0u) | (tilt ? 12u : 0u),
            Pressure = pressure && next == State.Contact ? (uint)Math.Round(s.Pressure * 1024) : 0,
            TiltX = tilt ? Degrees(x, vertical) : 0,
            TiltY = tilt ? Degrees(y, vertical) : 0
        };
        inject(pen);
        InjectionCount++;
        LastInput = pen;
        last = s;
        state = next;
    }
}
