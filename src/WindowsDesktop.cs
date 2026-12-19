using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace CodexMultiplet;

internal sealed record Desktop(Guid Id, int Index, string Name);

internal sealed class WindowsDesktop
{
    private const string Helper = "VirtualDesktopAccessor.dll";
    private static readonly string ModulePath = Path.Combine(AppContext.BaseDirectory, Helper);
    private readonly IVirtualDesktopManager membership;

    static WindowsDesktop()
    {
        NativeLibrary.SetDllImportResolver(typeof(WindowsDesktop).Assembly, ResolveLibrary);
    }

    public WindowsDesktop()
    {
        var id = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
        Type type = Type.GetTypeFromCLSID(id, throwOnError: true)!;
        membership = (IVirtualDesktopManager)Activator.CreateInstance(type)!;
    }

    public IReadOnlyList<Desktop> ReadDesktops()
    {
        int count = GetDesktopCount();
        if (count < 1)
            throw new InvalidOperationException("Windows desktop names are unavailable on this build.");

        var desktops = new List<Desktop>(count);
        for (int index = 0; index < count; index++)
        {
            Guid id = GetDesktopIdByNumber(index);
            if (id == Guid.Empty)
                continue;
            byte[] bytes = new byte[1024];
            int result = GetDesktopName(index, bytes, bytes.Length);
            int length = Array.IndexOf(bytes, (byte)0);
            string name = result >= 0 && length > 0 ? Encoding.UTF8.GetString(bytes, 0, length) : $"Desktop {index + 1}";
            desktops.Add(new Desktop(id, index, name));
        }
        return desktops;
    }

    public Guid DesktopOf(nint window) => membership.GetWindowDesktopId(window, out Guid id) == 0 ? id : Guid.Empty;

    public bool Pin(nint window) => PinWindow(window) >= 0 && IsPinnedWindow(window) == 1;

    public async Task<bool> SwitchAsync(Guid id)
    {
        Desktop? desktop = ReadDesktops().FirstOrDefault(desktop => desktop.Id == id);
        if (desktop is null)
            return false;

        if (GetCurrentDesktopId() == id)
            return true;
        if (GetDesktopIdByNumber(desktop.Index) != id || GoToDesktopNumber(desktop.Index) < 0)
            return false;

        for (int attempt = 0; attempt < 24; attempt++)
        {
            if (GetCurrentDesktopId() == id)
                return true;
            await Task.Delay(50);
        }
        return false;
    }

    internal static Guid GetCurrentDesktopId()
    {
        int current = GetCurrentDesktopNumber();
        return current < 0 ? Guid.Empty : GetDesktopIdByNumber(current);
    }

    private static nint ResolveLibrary(string name, Assembly assembly, DllImportSearchPath? searchPath)
        => name == Helper ? NativeLibrary.Load(ModulePath) : nint.Zero;

    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int GetDesktopCount();
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern Guid GetDesktopIdByNumber(int index);
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int GetDesktopName(int index, [Out] byte[] bytes, int length);
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int GetCurrentDesktopNumber();
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int GoToDesktopNumber(int index);
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int PinWindow(nint window);
    [DllImport(Helper, CallingConvention = CallingConvention.Cdecl)] private static extern int IsPinnedWindow(nint window);

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint window, [MarshalAs(UnmanagedType.Bool)] out bool current);
        [PreserveSig] int GetWindowDesktopId(nint window, out Guid id);
    }
}
