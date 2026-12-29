using System.Runtime.InteropServices;

namespace TsToMp4Gui;

// Windows controls the appearance of the progress indicator below the taskbar icon.
internal sealed class TaskbarProgress : IDisposable
{
    internal static readonly int ButtonCreatedMessage = (int)RegisterWindowMessage("TaskbarButtonCreated");
    private ITaskbarList3? _taskbar;
    private bool _ready;

    internal void ButtonCreated() { Dispose(); _ready = true; }

    internal void Update(IntPtr window, bool busy, double percent)
    {
        if (!_ready) return;
        try {
            if (_taskbar is null) {
                _taskbar = (ITaskbarList3)new TaskbarList();
                _taskbar.HrInit();
            }
            if (busy) {
                _taskbar.SetProgressState(window, 2); // TBPF_NORMAL
                _taskbar.SetProgressValue(window, (ulong)Math.Clamp(percent * 100, 0, 10000), 10000);
            } else _taskbar.SetProgressState(window, 0); // TBPF_NOPROGRESS
        } catch (COMException) {
            // Explorer may restart. Conversion must continue independently of the shell.
            Dispose();
        }
    }

    public void Dispose()
    {
        _ready = false;
        if (_taskbar is not null) { Marshal.ReleaseComObject(_taskbar); _taskbar = null; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList { }

    // ITaskbarList / ITaskbarList2 methods must precede ITaskbarList3 methods in the vtable.
    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr window);
        void DeleteTab(IntPtr window);
        void ActivateTab(IntPtr window);
        void SetActiveAlt(IntPtr window);
        void MarkFullscreenWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr window, ulong completed, ulong total);
        void SetProgressState(IntPtr window, uint state);
    }
}
