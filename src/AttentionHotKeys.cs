using System.Runtime.InteropServices;

namespace CodexMultiplet;

internal sealed class AttentionHotKeys : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int NextId = 1;
    private const int PreviousId = 2;
    private const uint Modifiers = 0x0001 | 0x0002 | 0x4000; // ALT | CONTROL | NOREPEAT
    private readonly nint handle;
    private bool nextRegistered;
    private bool previousRegistered;

    public string? Warning { get; }

    public AttentionHotKeys(nint handle)
    {
        this.handle = handle;
        nextRegistered = RegisterHotKey(handle, NextId, Modifiers, (uint)Keys.PageDown);
        previousRegistered = RegisterHotKey(handle, PreviousId, Modifiers, (uint)Keys.PageUp);
        Warning = (nextRegistered, previousRegistered) switch
        {
            (false, false) => "Ctrl+Alt+Page Down and Ctrl+Alt+Page Up are unavailable.",
            (false, true) => "Ctrl+Alt+Page Down is unavailable.",
            (true, false) => "Ctrl+Alt+Page Up is unavailable.",
            _ => null
        };
    }

    public bool TryHandle(ref Message message, out bool backwards)
    {
        backwards = false;
        if (message.Msg != WmHotKey || message.HWnd != handle)
            return false;

        if (message.WParam == NextId && nextRegistered)
            return true;

        backwards = message.WParam == PreviousId && previousRegistered;
        return backwards;
    }

    public void Dispose()
    {
        if (nextRegistered)
        {
            UnregisterHotKey(handle, NextId);
            nextRegistered = false;
        }
        if (previousRegistered)
        {
            UnregisterHotKey(handle, PreviousId);
            previousRegistered = false;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
