using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace LabMon
{
    sealed class WindowsSampler : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct CpuTimes { public long Idle, Kernel, User, Dpc, Interrupt; public uint Interrupts; }
        [StructLayout(LayoutKind.Sequential)] struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Physical, Available, PageFile, AvailablePageFile, Virtual, AvailableVirtual, Extended;
        }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int kind, [Out] CpuTimes[] times, int bytes, out int returned);
        [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle process, out long start, out long exit, out long kernel, out long user);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(SafeProcessHandle process, int kind, IntPtr buffer, int bytes, out int needed);
        [StructLayout(LayoutKind.Sequential)] struct UnicodeString { public ushort Length, Maximum; public IntPtr Buffer; }
        // Documented SYSTEM_PROCESS_INFORMATION prefix, through UniqueProcessId.
        [StructLayout(LayoutKind.Sequential, Size = 48)] struct ReservedProcessFields { }
        [StructLayout(LayoutKind.Sequential)] struct ProcessEntry
        {
            public int Next, Threads;
            public ReservedProcessFields Reserved;
            public UnicodeString ImageName;
            public int Priority;
            public IntPtr Pid;
        }
        [StructLayout(LayoutKind.Sequential)] struct ProcessMemory
        {
            public uint Size, PageFaults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool, Pagefile, PeakPagefile;
        }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int kind, IntPtr buffer, int bytes, out int returned);
        [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process, out ProcessMemory memory, int size);
        static readonly int MemorySize = Marshal.SizeOf(typeof(ProcessMemory));

        static readonly Regex Runtime = new Regex(@"^(?:pythonw?[\d.]*|pypy[\d.]*|julia|r|rscript|rterm|matlab|octave(?:-cli)?|torchrun|mpiexec)(?:\.exe)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        sealed class Counters
        {
            public CpuTimes[] Cpu;
            public Dictionary<string, long[]> Network;
            public long Time;
        }
        sealed class ProcessInfo
        {
            public long Start, Ticks;
            public double At;
            public string User, Command;
        }

        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly WindowsGpu video = new WindowsGpu();
        Dictionary<int, ProcessInfo> previousJobs = new Dictionary<int, ProcessInfo>();
        IntPtr processBuffer;
        int processCapacity;
        Counters previous;
        public Task<Snapshot> Read(CancellationToken token) => Task.Run(async () => {
            if (previous == null)
            {
                previous = Capture();
                await Task.Delay(160, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            var timer = Stopwatch.StartNew();
            var now = Capture();
            var cpu = CpuUsage(previous.Cpu, now.Cpu);
            double elapsed = (now.Time - previous.Time) / (double)Stopwatch.Frequency;
            var rates = new double[2];
            foreach (var entry in now.Network)
                if (previous.Network.TryGetValue(entry.Key, out var old) && elapsed > 0)
                    for (int i = 0; i < 2; i++)
                        rates[i] += Math.Max(0, entry.Value[i] - old[i]) / elapsed;
            previous = now;
            var mem = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (!GlobalMemoryStatusEx(ref mem)) throw Fault("windowsMemory", message => new IOException(message));
            var gpus = video.Read();
            token.ThrowIfCancellationRequested();
            var jobs = Jobs(gpus, token);
            return new Snapshot {
                ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d, host = Environment.MachineName,
                interval = 1, up = GetTickCount64() / 1000d, n = now.Cpu.Length, cpu = cpu, net = rates,
                mem = new Mem { total = (long)mem.Physical, used = (long)(mem.Physical - mem.Available) },
                gpu = gpus, gpu_status = video.Status, procs = jobs, process_metrics = 1, cost = timer.Elapsed.TotalMilliseconds
            };
        }, token);

        static Counters Capture()
        {
            int size = Marshal.SizeOf(typeof(CpuTimes));
            var cpu = new CpuTimes[Math.Max(1, GetActiveProcessorCount(0xffff))];
            if (NtQuerySystemInformation(8, cpu, cpu.Length * size, out int bytes) < 0 || bytes < size)
                throw Fault("windowsCpu", message => new IOException(message));
            if (bytes / size < cpu.Length) Array.Resize(ref cpu, bytes / size);
            var network = new Dictionary<string, long[]>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                try {
                    var counts = nic.GetIPStatistics();
                    network[nic.Id] = new[] { counts.BytesReceived, counts.BytesSent };
                } catch (NetworkInformationException) { } // Interface disconnected during this reading.
            }
            return new Counters { Cpu = cpu, Network = network, Time = Stopwatch.GetTimestamp() };
        }

        static Cpu CpuUsage(CpuTimes[] before, CpuTimes[] after)
        {
            var cores = new double[after.Length];
            long total = 0, busy = 0;
            for (int i = 0; i < Math.Min(before.Length, after.Length); i++)
            {
                long ticks = after[i].Kernel - before[i].Kernel + after[i].User - before[i].User;
                if (ticks <= 0) continue;
                long used = Math.Max(0, Math.Min(ticks, ticks - (after[i].Idle - before[i].Idle)));
                cores[i] = 100d * used / ticks;
                total += ticks; busy += used;
            }
            return new Cpu { busy = total > 0 ? 100d * busy / total : 0, cores = cores };
        }

        static string Owner(SafeProcessHandle process)
        {
            if (!OpenProcessToken(process, 8, out var token)) return null;
            using (token)
            using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
                try { return identity.Name; } catch (IdentityNotMappedException) { return identity.User?.Value; }
        }

        static string Command(SafeProcessHandle process)
        {
            // ProcessCommandLineInformation returns a counted string within our own buffer.
            const int kind = 60;
            NtQueryInformationProcess(process, kind, IntPtr.Zero, 0, out int bytes);
            if (bytes < Marshal.SizeOf(typeof(UnicodeString)) || bytes > 131072) return null;
            var buffer = Marshal.AllocHGlobal(bytes);
            try
            {
                if (NtQueryInformationProcess(process, kind, buffer, bytes, out _) < 0) return null;
                var value = Marshal.PtrToStructure<UnicodeString>(buffer);
                long offset = value.Buffer.ToInt64() - buffer.ToInt64();
                return offset >= 0 && offset <= bytes - value.Length ? Marshal.PtrToStringUni(value.Buffer, value.Length / 2) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        Job[] Jobs(Gpu[] cards, CancellationToken token)
        {
            var tasks = cards.SelectMany(c => c.procs ?? Array.Empty<ComputeJob>()).ToLookup(p => p.pid);
            var next = new Dictionary<int, ProcessInfo>();
            var jobs = new List<Job>();
            int size = ReadProcessList();
            for (int offset = 0; offset < size;)
            {
                token.ThrowIfCancellationRequested();
                var entry = Marshal.PtrToStructure<ProcessEntry>(IntPtr.Add(processBuffer, offset));
                offset = entry.Next == 0 ? size : offset + entry.Next;
                if (entry.ImageName.Buffer == IntPtr.Zero) continue;
                int pid = entry.Pid.ToInt32();
                string exe = Marshal.PtrToStringUni(entry.ImageName.Buffer, entry.ImageName.Length / 2);
                if (!tasks.Contains(pid) && !Runtime.IsMatch(exe)) continue;
                string name = Path.GetFileNameWithoutExtension(exe);
                try
                {
                    foreach (var task in tasks[pid]) task.name = name;
                    using (var handle = OpenProcess(0x1000, false, pid)) // PROCESS_QUERY_LIMITED_INFORMATION
                    {
                        if (handle.IsInvalid || !GetProcessTimes(handle, out long start, out _, out long kernel, out long user)) continue;
                        previousJobs.TryGetValue(pid, out var info);
                        bool known = info != null && info.Start == start;
                        if (!known) info = new ProcessInfo { Start = start, User = Owner(handle), Command = Command(handle) };
                        long ticks = user + kernel;
                        double at = clock.Elapsed.TotalSeconds;
                        double? cpu = known && at > info.At && ticks >= info.Ticks ? (double?)((ticks - info.Ticks) / 100000d / (at - info.At)) : null;
                        long? rss = K32GetProcessMemoryInfo(handle, out var memory, MemorySize) ? (long?)memory.WorkingSet.ToUInt64() : null;
                        jobs.Add(new Job { pid = pid, user = info.User, cmd = info.Command ?? name, cpu = cpu, cpu_ready = cpu.HasValue,
                            rss = rss, up = Math.Max(0, (DateTime.UtcNow - DateTime.FromFileTimeUtc(start)).TotalSeconds) });
                        info.Ticks = ticks; info.At = at; next[pid] = info;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is UnauthorizedAccessException || ex is SecurityException) { }
            }
            previousJobs = next;
            return jobs.ToArray();
        }

        int ReadProcessList()
        {
            const int systemProcessInformation = 5, lengthMismatch = unchecked((int)0xC0000004);
            while (true)
            {
                int status = NtQuerySystemInformation(systemProcessInformation, processBuffer, processCapacity, out int needed);
                if (status == 0) return needed;
                if (status != lengthMismatch) throw Fault("windowsProcesses", message => new IOException(message));
                int capacity = checked(Math.Max(needed, processCapacity) + Math.Max(65536, needed / 8));
                var larger = Marshal.AllocHGlobal(capacity);
                Marshal.FreeHGlobal(processBuffer);
                processBuffer = larger; processCapacity = capacity;
            }
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(processBuffer);
            processBuffer = IntPtr.Zero; processCapacity = 0;
            video.Dispose();
        }
    }
}
