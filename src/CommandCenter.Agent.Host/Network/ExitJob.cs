using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CommandCenter.Agent.Host.Network;

/// <summary>
/// Eklenen süreçleri uygulama nasıl kapanırsa kapansın (çökme, Görev Yöneticisi) Windows kapatır: işin (job) tek
/// tutamacı bu süreçtedir. Eklenen sürecin başlattıkları işe girmez; adb sunucusunu başka programlar da kullanır.
/// </summary>
internal static partial class ExitJob
{
    private const int ExtendedLimitInformation = 9;
    private const uint SilentBreakawayOk = 0x1000, KillOnJobClose = 0x2000;
    private static readonly nint Job = Create();

    public static void Add(Process p)
    {
        try { AssignProcessToJobObject(Job, p.Handle); }
        catch (InvalidOperationException) { } // zaten kapanmış
    }

    private static nint Create()
    {
        var job = CreateJobObjectW(0, 0);
        var limits = new ExtendedLimits { LimitFlags = SilentBreakawayOk | KillOnJobClose };
        SetInformationJobObject(job, ExtendedLimitInformation, limits, Marshal.SizeOf<ExtendedLimits>());
        return job;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION; yalnızca LimitFlags kullanılır.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll")] private static partial nint CreateJobObjectW(nint attributes, nint name);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int infoClass, in ExtendedLimits info, int size);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);
}
