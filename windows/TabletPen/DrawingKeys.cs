using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TabletPen;

internal enum DrawingKey : byte { Undo = 1, Redo, Brush, Eraser, Smaller, Larger, Space, Ctrl, Shift, Alt, Pen, Eyedropper, Selection }
internal enum KeyAction : byte { Tap, Down, Up }
internal readonly record struct DrawingCommand(DrawingKey Key, KeyAction Action)
{
    internal const byte Kind = 7;

    public static DrawingCommand Parse(ReadOnlySpan<byte> frame, bool extended = false)
    {
        if (frame.Length != Sample.Size || frame[0] != Kind || frame[1] < 1 || frame[1] > (extended ? 13 : 10) ||
            frame[2] > 2 || (frame[1] is >= 7 and <= 10) == (frame[2] == 0) || frame[3..].ContainsAnyExcept((byte)0))
            throw new InvalidDataException("Invalid drawing shortcut.");
        return new((DrawingKey)frame[1], (KeyAction)frame[2]);
    }
}

internal sealed class DrawingKeys(Action<int, bool> send, Func<int, bool> alreadyDown, Action<bool> changeSize)
{
    private const int Ctrl = 0x11, Shift = 0x10, Alt = 0x12;
    private readonly List<int> owned = new();

    private void Press(int vk)
    {
        if (owned.Contains(vk) || alreadyDown(vk)) return;
        send(vk, true);
        owned.Add(vk);
    }

    private void Lift(int vk)
    {
        if (!owned.Contains(vk)) return;
        send(vk, false);
        owned.Remove(vk);
    }

    public void Release()
    {
        // Attempt every release even if Windows rejects one after a desktop switch.
        Win32Exception? failure = null;
        for (int i = owned.Count - 1; i >= 0; i--)
        {
            try { Lift(owned[i]); }
            catch (Win32Exception e) { failure = e; }
        }
        if (failure != null) throw failure;
    }

    public void Accept(DrawingCommand command, bool clipStudio = false)
    {
        if (command.Key >= DrawingKey.Pen && !clipStudio) return;
        if (command.Action != KeyAction.Tap)
        {
            int vk = command.Key switch {
                DrawingKey.Space => 0x20, DrawingKey.Ctrl => Ctrl, DrawingKey.Shift => Shift,
                DrawingKey.Alt => Alt, _ => throw new InvalidDataException("Unknown modifier.")
            };
            if (command.Action == KeyAction.Down) Press(vk); else Lift(vk);
            return;
        }
        Release();
        if (command.Key is DrawingKey.Smaller or DrawingKey.Larger)
        {
            changeSize(command.Key == DrawingKey.Larger);
            return;
        }
        int[] chord = command.Key switch {
            DrawingKey.Undo => [Ctrl, 'Z'], DrawingKey.Redo when clipStudio => [Ctrl, 'Y'], DrawingKey.Redo => [Ctrl, Shift, 'Z'],
            DrawingKey.Brush => ['B'], DrawingKey.Eraser => ['E'],
            DrawingKey.Pen => ['P'], DrawingKey.Eyedropper => ['I'], DrawingKey.Selection => ['M'],
            _ => throw new InvalidDataException("Unknown drawing command.")
        };
        try { foreach (int key in chord) Press(key); }
        finally { Release(); }
    }
}

internal static class KritaKeyboard
{
    // The INPUT union starts at byte 8 on x64. KEYBDINPUT.wVk and dwFlags are at 8 and 12.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32", SetLastError = true)]
    private static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32", EntryPoint = "SendInput", SetLastError = true)]
    private static extern uint SendPair(uint count, [In] Input[] inputs, int size);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    internal static bool OverForeground(Point point)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
        GetWindowThreadProcessId(WindowFromPoint(point), out uint target);
        return active != 0 && active == target;
    }

    internal static string ForegroundDrawingApp()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid == 0) return "";
        try {
            using var app = Process.GetProcessById((int)pid);
            string name = app.ProcessName;
            return name.Equals("krita", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CLIPStudioPaint", StringComparison.OrdinalIgnoreCase) ? name : "";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        { return ""; }
    }

    internal static DrawingKeys Create() => new(Send, vk => GetAsyncKeyState(vk) < 0, ChangeSize);

    private static void Send(int vk, bool down)
    {
        var input = new Input { Type = 1, Key = (ushort)vk, Flags = down ? 0u : 2u };
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected a drawing key. Check the app privilege levels.");
    }

    private static void ChangeSize(bool larger)
    {
        // A Unicode key pair delivers the bracket itself even on an AltGr layout.
        char bracket = larger ? ']' : '[';
        var down = new Input { Type = 1, Scan = bracket, Flags = 4 };
        var up = new Input { Type = 1, Scan = bracket, Flags = 6 };
        int size = Marshal.SizeOf<Input>();
        uint count = SendPair(2, [down, up], size);
        if (count == 2) return;
        int error = Marshal.GetLastWin32Error();
        if (count == 1) SendInput(1, ref up, size);
        throw new Win32Exception(error, "Windows rejected a brush size shortcut.");
    }
}
