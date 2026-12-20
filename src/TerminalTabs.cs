using System.Runtime.InteropServices;
using Accessibility;

namespace CodexMultiplet;

// Keep MSAA references on the calling thread and release them after each
// observation or selection. Unlike the UI Automation tree, the MSAA client
// tree exposes Terminal's tabs even while its window is on another desktop.
internal sealed class TerminalTabs : IDisposable
{
    private const int ChildIdSelf = 0;
    private const int PageTab = 0x25;
    private const int PageTabList = 0x3c;
    private const int Selected = 0x2;
    private const int MaxDepth = 32;
    private const int MaxNodes = 4096;

    private readonly List<object> references = [];
    private readonly List<Tab> tabs = [];
    private int visited;

    public IReadOnlyList<Tab> Tabs => tabs;

    internal sealed record Tab(IAccessible Accessible, int ChildId, int Index,
        CodexTitle? Title, bool IsSelected, string? RuntimeId)
    {
        public bool TrySelect(SessionTarget target, Guid desktop, bool needsInput, CancellationToken token)
        {
            // Accessibility calls can block. Recheck focus after reading the
            // title and again if the provider requires the fallback action.
            bool CanSelect() =>
                !token.IsCancellationRequested && Equals(Accessible.get_accRole(ChildId), PageTab) &&
                CodexTitle.Parse(Accessible.get_accName(ChildId) ?? "") is { } current &&
                current.Id == target.SessionId && (!needsInput || current.State == SessionState.NeedsInput) &&
                WindowsDesktop.GetCurrentDesktopId() == desktop && TerminalWindows.IsFocused(target.Window) &&
                !token.IsCancellationRequested;

            try
            {
                if (!CanSelect()) return false;
                try { Accessible.accDoDefaultAction(ChildId); }
                catch (COMException error) when (error.HResult == unchecked((int)0x80004001))
                {
                    if (!CanSelect()) return false;
                    Accessible.accSelect(2, ChildId); // SELFLAG_TAKESELECTION for providers without a default action
                }
                return true;
            }
            catch (Exception error) when (AccessibilityError(error))
            {
                return false;
            }
        }
    }

    internal static bool AccessibilityError(Exception error) =>
        error is COMException or InvalidComObjectException or InvalidOperationException
            or UnauthorizedAccessException or ArgumentException or InvalidCastException;

    private readonly record struct Element(IAccessible Accessible, int ChildId);

    public static TerminalTabs? Open(nint window)
    {
        var tree = new TerminalTabs();
        bool success = false;
        try
        {
            Guid iid = typeof(IAccessible).GUID;
            const uint objectIdClient = unchecked((uint)-4);
            int result = AccessibleObjectFromWindow(window, objectIdClient, ref iid, out IAccessible? root);
            if (root is not null)
                tree.references.Add(root);
            if (result != 0 || root is null)
                return null;

            // The first tab list is the tab strip, above the selected tab's
            // content. Only traverse its descendants to collect tab items.
            if (!tree.Visit(new Element(root, ChildIdSelf), 0, false) || tree.tabs.Count == 0)
                return null;

            success = true;
            return tree;
        }
        catch (Exception error) when (AccessibilityError(error))
        {
            return null;
        }
        finally
        {
            if (!success)
                tree.Dispose();
        }
    }

    private bool Visit(Element element, int depth, bool inStrip)
    {
        if (depth > MaxDepth || ++visited > MaxNodes)
            throw new InvalidOperationException("The Terminal accessibility tree exceeded its traversal limits.");

        var (accessible, id) = element;
        object? role = accessible.get_accRole(id);
        if (inStrip && Equals(role, PageTab))
        {
            if (accessible.get_accName(id) is not string name || accessible.get_accState(id) is not int state)
                throw new InvalidOperationException("The tab's accessibility properties are unavailable.");
            var title = CodexTitle.Parse(name);
            tabs.Add(new Tab(accessible, id, tabs.Count, title, (state & Selected) != 0,
                title == null || id != ChildIdSelf ? null : RuntimeId(accessible)));
            return false;
        }

        bool strip = inStrip || Equals(role, PageTabList);
        foreach (Element child in Children(element))
            if (Visit(child, depth + 1, strip) && !strip)
                return true;
        return strip;
    }

    // Windows Terminal exposes the tab's runtime ID through its MSAA bridge
    // even when the window is hidden on another virtual desktop.
    private string? RuntimeId(IAccessible tab)
    {
        if (tab is not IServiceProvider provider)
            return null;
        Guid iid = typeof(IAccessibleEx).GUID;
        try
        {
            if (provider.QueryService(ref iid, ref iid, out var bridge) != 0 || bridge == null)
                return null;
            references.Add(bridge);
            return bridge.GetRuntimeId(out var parts) == 0 && parts is { Length: > 0 }
                ? string.Join(".", parts) : null;
        }
        catch (Exception error) when (AccessibilityError(error)) { return null; }
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IAccessibleEx? result);
    }

    [ComImport, Guid("F8B80ADA-2C44-48D0-89BE-5FF23C9CD875"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAccessibleEx
    {
        void GetObjectForChild(int child, out nint result);
        void GetIAccessiblePair(out nint result, out int child);
        [PreserveSig] int GetRuntimeId([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] out int[] parts);
    }

    private IReadOnlyList<Element> Children(Element element)
    {
        // AccessibleChildren returns either another IAccessible interface or
        // an integer identifying a simple child of this interface.
        if (element.ChildId != ChildIdSelf)
            return [];

        int count = element.Accessible.accChildCount;
        if (count == 0)
            return [];
        if (count < 0 || count > MaxNodes)
            throw new InvalidOperationException("Invalid accessibility child count.");

        var children = new object[count];
        int result = AccessibleChildren(element.Accessible, 0, count, children, out int actual);
        foreach (object? child in children)
        {
            if (child is not null && Marshal.IsComObject(child))
                references.Add(child);
        }

        // A partial child list cannot establish that a session is unique.
        if (result != 0 || actual != count)
            throw new InvalidOperationException("The accessibility child list is incomplete.");

        var elements = new List<Element>(actual);
        foreach (object child in children)
        {
            if (child is IAccessible accessible)
                elements.Add(new Element(accessible, ChildIdSelf));
            else if (child is int id && id > ChildIdSelf)
                elements.Add(new Element(element.Accessible, id));
            else
                throw new InvalidOperationException("Invalid accessibility child.");
        }
        return elements;
    }

    public void Dispose()
    {
        // Each marshaled interface is an acquisition, including repeated COM identities.
        foreach (object reference in references.AsEnumerable().Reverse())
        {
            try { Marshal.ReleaseComObject(reference); }
            catch (InvalidComObjectException) { }
        }
        references.Clear();
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint window, uint objectId, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible? accessible);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(IAccessible container, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2, ArraySubType = UnmanagedType.Struct)] object[] children,
        out int actual);
}
