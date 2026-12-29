#pragma warning disable CA1416 // Windows only; every caller skips on other systems.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using TSharpVision.Terminal.Windows;
using Xunit;

namespace TSharpVision.Terminal.Tests;

/// <summary>One process as Windows records it. Times are FILETIME values; <paramref name="Ended"/> is null while it runs.</summary>
internal readonly record struct ProcessRecord(int Id, int ParentId, long Started, long? Ended = null);

/// <summary>
/// Finds descendants in a table of processes. A parent id alone proves nothing: Windows keeps the id of a parent that has
/// ended and gives ids out again. A child must also have started during the life of its parent.
/// </summary>
internal static class ProcessTree
{
    internal static bool IsChildOf(ProcessRecord child, ProcessRecord parent)
        => child.ParentId == parent.Id
           && child != parent
           && child.Started >= parent.Started
           && (parent.Ended is not long ended || child.Started <= ended);

    internal static List<ProcessRecord> DescendantsOf(ProcessRecord root, IReadOnlyCollection<ProcessRecord> table)
    {
        var found = new List<ProcessRecord>();
        var frontier = new Queue<ProcessRecord>([root]);
        while (frontier.TryDequeue(out ProcessRecord parent))
        {
            foreach (ProcessRecord candidate in table)
            {
                if (candidate == root || found.Contains(candidate) || !IsChildOf(candidate, parent)) continue;
                found.Add(candidate);
                frontier.Enqueue(candidate);
            }
        }
        return found;
    }
}

/// <summary>
/// A process held by an open handle. While the handle is open Windows does not give the id to another process, and
/// everything read here comes from the handle, so it is always about the same process, even after it has ended.
/// </summary>
internal sealed class WatchedProcess : IDisposable
{
    private readonly SafeProcessHandle _handle;

    private WatchedProcess(int id, SafeProcessHandle handle)
    {
        _handle = handle;
        Id = id;
        var basic = new nint[6]; // PROCESS_BASIC_INFORMATION; the last field is the parent id
        int status = NtQueryInformationProcess(handle, 0, basic, basic.Length * IntPtr.Size, IntPtr.Zero);
        if (status != 0) throw new InvalidOperationException($"No parent id for process {id}: 0x{status:X8}.");
        ParentId = (int)basic[5];
        Started = Times().Started;

        var path = new StringBuilder(1024);
        int length = path.Capacity;
        Image = QueryFullProcessImageName(handle, 0, path, ref length)
            ? Path.GetFileNameWithoutExtension(path.ToString()).ToLowerInvariant()
            : "?"; // it has already ended
    }

    internal int Id { get; }
    internal int ParentId { get; }
    internal long Started { get; }

    /// <summary>The program's file name in lower case, without its extension.</summary>
    internal string Image { get; }

    internal bool HasExited => WaitForSingleObject(_handle, 0) == WAIT_OBJECT_0;

    internal ProcessRecord Record => new(Id, ParentId, Started, HasExited ? Times().Ended : null);

    internal bool WaitForExit(TimeSpan limit)
        => WaitForSingleObject(_handle, (uint)Math.Max(0, limit.TotalMilliseconds)) == WAIT_OBJECT_0;

    internal bool IsIn(SafeJobObjectHandle job)
        => IsProcessInJob(_handle, job, out bool member) ? member : throw new Win32Exception();

    internal void Terminate() => TerminateProcess(_handle, 1);

    public void Dispose() => _handle.Dispose();

    public override string ToString() => $"{Image} {Id} (parent {ParentId}, started {DateTime.FromFileTimeUtc(Started):HH:mm:ss.fff}Z)";

    /// <summary>
    /// The process a session started, also when it has already ended. The session must not be disposed yet: its own
    /// handle is what keeps the id valid until this one is open.
    /// </summary>
    internal static WatchedProcess ShellOf(ConPtyTerminalSession session)
        => TryOpen(session.ProcessId, QUERY_AND_WAIT) ?? throw new Win32Exception();

    /// <summary>Every running process this user may look at.</summary>
    internal static List<WatchedProcess> All()
    {
        var ids = new int[16384];
        if (!EnumProcesses(ids, ids.Length * sizeof(int), out int bytes)) throw new Win32Exception();
        var all = new List<WatchedProcess>();
        foreach (int id in ids.AsSpan(0, bytes / sizeof(int)))
            if (TryOpen(id, QUERY_AND_WAIT) is { } process) all.Add(process);
        return all;
    }

    /// <summary>The processes running in a job. Membership is checked on the open handle, not on the listed id.</summary>
    internal static List<WatchedProcess> MembersOf(SafeJobObjectHandle job)
    {
        int header = 2 * sizeof(int) / IntPtr.Size; // JOBOBJECT_BASIC_PROCESS_ID_LIST: two counts, then the ids
        var list = new nint[header + 256];
        if (!QueryInformationJobObject(job, JobObjectBasicProcessIdList, list, list.Length * IntPtr.Size, IntPtr.Zero))
            throw new Win32Exception();

        var members = new List<WatchedProcess>();
        int count = MemoryMarshal.Cast<nint, int>(list)[1];
        foreach (nint id in list.AsSpan(header, count))
        {
            WatchedProcess? process = TryOpen((int)id, QUERY_AND_WAIT | PROCESS_TERMINATE);
            if (process is null)
            {
                if (Marshal.GetLastPInvokeError() == ERROR_INVALID_PARAMETER) continue; // ended since the list was made
                throw new Win32Exception();
            }
            if (process.IsIn(job)) members.Add(process);
            else process.Dispose();
        }
        return members;
    }

    /// <summary>
    /// Starts a program without any console as a child of another process. It inherits that process's job, and closing
    /// the pseudo console does not end it, so only the job can.
    /// </summary>
    internal static void StartWithoutConsoleUnder(WatchedProcess parent, string commandLine)
    {
        using SafeProcessHandle creator = OpenProcess(PROCESS_CREATE_PROCESS, false, parent.Id);
        if (creator.IsInvalid) throw new Win32Exception();

        IntPtr size = IntPtr.Zero;
        NativeMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        IntPtr attributes = Marshal.AllocHGlobal(size);
        IntPtr value = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(value, creator.DangerousGetHandle());
            if (!NativeMethods.InitializeProcThreadAttributeList(attributes, 1, 0, ref size)) throw new Win32Exception();
            try
            {
                var startup = new NativeMethods.STARTUPINFOEX { lpAttributeList = attributes };
                startup.StartupInfo.cb = Marshal.SizeOf<NativeMethods.STARTUPINFOEX>();
                if (!NativeMethods.UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_PARENT_PROCESS, value,
                        IntPtr.Size, IntPtr.Zero, IntPtr.Zero)
                    || !NativeMethods.CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false,
                        NativeMethods.EXTENDED_STARTUPINFO_PRESENT | DETACHED_PROCESS, IntPtr.Zero, null, ref startup,
                        out NativeMethods.PROCESS_INFORMATION created))
                    throw new Win32Exception();
                NativeMethods.CloseHandle(created.hThread);
                NativeMethods.CloseHandle(created.hProcess);
            }
            finally
            {
                NativeMethods.DeleteProcThreadAttributeList(attributes);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(value);
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static WatchedProcess? TryOpen(int id, uint access)
    {
        SafeProcessHandle handle = OpenProcess(access, false, id);
        if (!handle.IsInvalid) return new WatchedProcess(id, handle);
        handle.Dispose();
        return null;
    }

    private (long Started, long Ended) Times()
        => GetProcessTimes(_handle, out long started, out long ended, out _, out _)
            ? (started, ended)
            : throw new Win32Exception();

    private const uint PROCESS_TERMINATE = 0x0001;
    private const uint PROCESS_CREATE_PROCESS = 0x0080;
    private const uint QUERY_AND_WAIT = 0x1000 | 0x00100000; // PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE
    private const uint DETACHED_PROCESS = 0x00000008;
    private const uint WAIT_OBJECT_0 = 0;
    private const int ERROR_INVALID_PARAMETER = 87;
    private const int JobObjectBasicProcessIdList = 3;
    private const nint PROC_THREAD_ATTRIBUTE_PARENT_PROCESS = 0x00020000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited,
        out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(SafeProcessHandle process, SafeJobObjectHandle job, out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeJobObjectHandle job, int infoClass, [Out] nint[] info,
        int length, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "K32EnumProcesses")]
    private static extern bool EnumProcesses([Out] int[] ids, int size, out int needed);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path,
        ref int length);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int infoClass, [Out] nint[] info,
        int length, IntPtr returnLength);
}

/// <summary>
/// The processes a session owns, taken from its Job Object and held until this is disposed. The job knows them all,
/// also those whose parent has ended.
/// </summary>
internal sealed class OwnedProcesses : IDisposable
{
    private readonly List<WatchedProcess> _members;

    private OwnedProcesses(List<WatchedProcess> members) => _members = members;

    internal IReadOnlyList<WatchedProcess> Members => _members;

    /// <summary>
    /// Waits until the session's job holds exactly these programs (the shell included), and checks that no descendant
    /// of the shell runs outside the job.
    /// </summary>
    internal static async Task<OwnedProcesses> WaitFor(ConPtyTerminalSession session, TimeSpan limit, params string[] images)
    {
        SafeJobObjectHandle job = JobOf(session);
        string expected = Names(images);
        DateTime deadline = DateTime.UtcNow + limit;
        while (true)
        {
            var owned = new OwnedProcesses(WatchedProcess.MembersOf(job));
            if (Names(owned._members.Select(m => m.Image)) == expected)
            {
                try
                {
                    owned.AssertNoDescendantOutside(session, job);
                    return owned;
                }
                catch
                {
                    owned.Dispose();
                    throw;
                }
            }
            string seen = string.Join(", ", owned._members);
            foreach (WatchedProcess member in owned._members) member.Dispose();
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Expected the terminal to own [{expected}], saw [{seen}].");
            await Task.Delay(50);
        }
    }

    internal static SafeJobObjectHandle JobOf(ConPtyTerminalSession session)
    {
        SafeJobObjectHandle? job = JobField(session);
        Assert.True(job is { IsInvalid: false, IsClosed: false }, "The child must be in a kill-on-close Job Object.");
        return job!;
    }

    internal async Task AssertAllExit(TimeSpan limit)
    {
        Assert.NotEmpty(_members);
        DateTime deadline = DateTime.UtcNow + limit;
        foreach (WatchedProcess member in _members)
            Assert.True(await Task.Run(() => member.WaitForExit(deadline - DateTime.UtcNow)),
                $"{member} of the terminal survived.");
    }

    /// <summary>Also ends what a failed test left running.</summary>
    public void Dispose()
    {
        foreach (WatchedProcess member in _members)
        {
            if (!member.HasExited) member.Terminate();
            member.Dispose();
        }
    }

    // An escaped program whose own parent has already ended cannot be told from a foreign one and is not seen here.
    private void AssertNoDescendantOutside(ConPtyTerminalSession session, SafeJobObjectHandle job)
    {
        using WatchedProcess shell = WatchedProcess.ShellOf(session);
        List<WatchedProcess> all = WatchedProcess.All();
        try
        {
            List<ProcessRecord> descendants = ProcessTree.DescendantsOf(shell.Record, all.ConvertAll(p => p.Record));
            Assert.All(all.Where(p => descendants.Contains(p.Record)),
                p => Assert.True(p.IsIn(job), $"{p} was started by the terminal outside its job."));
        }
        finally
        {
            foreach (WatchedProcess process in all) process.Dispose();
        }
    }

    private static string Names(IEnumerable<string> images) => string.Join(", ", images.Order(StringComparer.Ordinal));

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_hJob")]
    private static extern ref SafeJobObjectHandle? JobField(ConPtyTerminalSession session);
}
