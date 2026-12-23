using Windows.Win32.System.Com;

namespace CommandCenter.PhoneMirror.Video;

internal static unsafe class ComPtr
{
    /// <summary>COM işaretçisini bırakır ve boşaltır; boşsa hiçbir şey yapmaz.</summary>
    public static void Release<T>(ref T* p) where T : unmanaged
    {
        if (p is null) return;
        ((IUnknown*)p)->Release();
        p = null;
    }

    public static bool TryQuery<TFrom>(TFrom* from, in Guid iid, void** to) where TFrom : unmanaged
    {
        fixed (Guid* id = &iid) return ((IUnknown*)from)->QueryInterface(id, to).Succeeded;
    }

    public static void Query<TFrom>(TFrom* from, in Guid iid, void** to) where TFrom : unmanaged
    {
        fixed (Guid* id = &iid) ((IUnknown*)from)->QueryInterface(id, to).ThrowOnFailure();
    }
}
