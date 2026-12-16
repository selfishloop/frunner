using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Frunner.Core.Extract;

/// <summary>Windows Job Object: işçi başına özel bellek tavanı ve "Frunner kapanınca işçi de ölsün".</summary>
#pragma warning disable SYSLIB1054 // blittable imza; LibraryImport için unsafe gerekir, burada gereksiz
[SupportedOSPlatform("windows")]
internal static class JobObject
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint LimitProcessMemory = 0x00000100;
    private const uint LimitKillOnJobClose = 0x00002000;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern nint CreateJobObjectW(nint attributes, nint name);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimit info, int size);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool CloseHandle(nint handle);

    /// <summary>Başarısız olursa 0 döner (denetçi tavansız çalışır).</summary>
    public static nint Create(long memoryLimitBytes)
    {
        var job = CreateJobObjectW(0, 0);
        if (job == 0) return 0;
        var info = new ExtendedLimit();
        info.Basic.LimitFlags = LimitKillOnJobClose;
        if (memoryLimitBytes > 0)
        {
            info.Basic.LimitFlags |= LimitProcessMemory;
            info.ProcessMemoryLimit = (nuint)memoryLimitBytes;
        }
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<ExtendedLimit>()))
        {
            CloseHandle(job);
            return 0;
        }
        return job;
    }

    public static void Assign(nint job, Process p)
    {
        try { AssignProcessToJobObject(job, p.Handle); } catch (Exception) { /* süreç hemen çıkmış olabilir */ }
    }

    public static void Close(nint job) => CloseHandle(job);
}
