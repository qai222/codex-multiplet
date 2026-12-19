using System.Runtime.InteropServices;
using Accessibility;

namespace CodexMultiplet;

// Keep MSAA references on the calling STA thread and release them after each
// observation or selection. Unlike the UI Automation tree, the MSAA client
// tree exposes Terminal's tabs even while its window is on another desktop.
internal sealed class TerminalTabs : IDisposable
{
    private const int ChildIdSelf = 0;
    private const int PageTab = 0x25;
    private const int PageTabList = 0x3c;
    private const int Selected = 0x2;
    private const int TakeSelection = 0x2;
    private const int MaxDepth = 32;
    private const int MaxNodes = 4096;

    private readonly List<object> references = [];
    private readonly List<Tab> tabs = [];
    private int visited;

    public IReadOnlyList<Tab> Tabs => tabs;

    internal sealed record Tab(IAccessible Accessible, int ChildId, int Index,
        CodexTitle? Title, bool IsSelected)
    {
        public bool TrySelect(SessionTarget target, bool needsInput, bool defaultAction, CancellationToken token)
        {
            try
            {
                // An accessible child can disappear or change while the tree
                // is being read. Confirm its identity immediately before action.
                if (token.IsCancellationRequested || !Equals(Accessible.get_accRole(ChildId), PageTab) ||
                    CodexTitle.Parse(Accessible.get_accName(ChildId) ?? "") is not { } current ||
                    current.Id != target.SessionId || (needsInput && current.State != SessionState.NeedsInput) ||
                    token.IsCancellationRequested)
                    return false;

                if (defaultAction)
                    Accessible.accDoDefaultAction(ChildId);
                else
                    Accessible.accSelect(TakeSelection, ChildId);
                return true;
            }
            catch (Exception error) when (error is COMException or InvalidComObjectException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
            {
                return false;
            }
        }
    }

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
            if (!tree.FindTabList(new Element(root, ChildIdSelf), 0) || tree.tabs.Count == 0)
                return null;

            success = true;
            return tree;
        }
        catch (Exception error) when (error is COMException or InvalidComObjectException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (!success)
                tree.Dispose();
        }
    }

    private bool FindTabList(Element element, int depth)
    {
        CheckTraversal(depth);
        if (Equals(element.Accessible.get_accRole(element.ChildId), PageTabList))
        {
            foreach (Element child in Children(element))
                CollectTabs(child, depth + 1);
            return true;
        }

        foreach (Element child in Children(element))
        {
            if (FindTabList(child, depth + 1))
                return true;
        }
        return false;
    }

    private void CollectTabs(Element element, int depth)
    {
        CheckTraversal(depth);
        if (Equals(element.Accessible.get_accRole(element.ChildId), PageTab))
        {
            string? name = element.Accessible.get_accName(element.ChildId);
            if (name is null || element.Accessible.get_accState(element.ChildId) is not int state)
                throw new InvalidOperationException("The tab's accessibility properties are unavailable.");

            tabs.Add(new Tab(element.Accessible, element.ChildId, tabs.Count,
                CodexTitle.Parse(name), (state & Selected) != 0));
            return;
        }

        foreach (Element child in Children(element))
            CollectTabs(child, depth + 1);
    }

    private void CheckTraversal(int depth)
    {
        if (depth > MaxDepth || ++visited > MaxNodes)
            throw new InvalidOperationException("The Terminal accessibility tree exceeded its traversal limits.");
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
        // Each marshaled interface is an acquisition, including multiple
        // appearances of the same COM identity.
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
