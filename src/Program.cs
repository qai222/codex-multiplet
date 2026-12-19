using System.Runtime.InteropServices;

namespace CodexMultiplet;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var desktops = new WindowsDesktop();
            desktops.ReadDesktops();
            Application.Run(new TrackerForm(desktops));
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException
            or BadImageFormatException or COMException or InvalidOperationException)
        {
            MessageBox.Show($"Windows desktop integration could not start. Run the Windows x64 package with VirtualDesktopAccessor.dll beside the executable.\n\n{error.Message}",
                "Codex Multiplet", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
