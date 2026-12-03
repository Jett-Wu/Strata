using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace LabMon
{
    // The NVIDIA driver ships NVML. All calls run on the local sampler's worker.
    sealed class WindowsGpu : IDisposable
    {
        const string Library = "nvml.dll";
        const int MoreData = 7;
        const double MiB = 1048576d;
        [StructLayout(LayoutKind.Sequential)] struct Utilization { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)] struct MemoryInfo { public ulong Total, Free, Used; }
        [StructLayout(LayoutKind.Sequential)] struct ComputeProcess { public uint Pid; public ulong Memory; public uint GpuInstance, ComputeInstance; }
        [StructLayout(LayoutKind.Sequential)] struct Activity { public uint Pid; public ulong Time; public uint Sm, Memory, Encode, Decode; }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlInit_v2();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlShutdown();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization utilization);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out MemoryInfo memory);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temperature);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetComputeRunningProcesses_v3(IntPtr device, ref uint count, [Out] ComputeProcess[] entries);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int nvmlDeviceGetProcessUtilization(IntPtr device, [Out] Activity[] samples, ref uint count, ulong after);

        bool attempted, initialized;
        public string Status { get; private set; } = "absent";

        public Gpu[] Read()
        {
            var cards = new List<Gpu>();
            try
            {
                if (!attempted) { attempted = true; initialized = nvmlInit_v2() == 0; }
                if (!initialized) return cards.ToArray();
                if (nvmlDeviceGetCount_v2(out uint count) != 0) { Status = "unavailable"; return cards.ToArray(); }
                for (uint i = 0; i < count; i++)
                {
                    if (nvmlDeviceGetHandleByIndex_v2(i, out var device) != 0) continue;
                    var name = new StringBuilder(96);
                    nvmlDeviceGetName(device, name, (uint)name.Capacity);
                    var card = new Gpu { i = (int)i, name = name.Length > 0 ? name.ToString() : "NVIDIA GPU" };
                    if (nvmlDeviceGetUtilizationRates(device, out var util) == 0) card.util = util.Gpu;
                    if (nvmlDeviceGetMemoryInfo(device, out var memory) == 0)
                    { card.mem = memory.Used / MiB; card.memtot = memory.Total / MiB; }
                    if (nvmlDeviceGetTemperature(device, 0, out uint temperature) == 0) card.temp = temperature;
                    if (nvmlDeviceGetPowerUsage(device, out uint power) == 0) card.power = power / 1000d;
                    card.procs = Jobs(device);
                    card.processes_known = card.procs != null;
                    cards.Add(card);
                }
                Status = cards.Count > 0 ? "ok" : count == 0 ? "absent" : "unavailable";
            }
            catch (DllNotFoundException) { Status = "absent"; }
            catch (EntryPointNotFoundException) { Status = "unavailable"; }
            catch (BadImageFormatException) { Status = "unavailable"; }
            return cards.ToArray();
        }

        static ComputeJob[] Jobs(IntPtr device)
        {
            try
            {
                uint count = 0;
                int rc = nvmlDeviceGetComputeRunningProcesses_v3(device, ref count, null);
                if (rc == 0 && count == 0) return Array.Empty<ComputeJob>();
                if (rc != MoreData) return null;
                count += 8;
                var entries = new ComputeProcess[count];
                if (nvmlDeviceGetComputeRunningProcesses_v3(device, ref count, entries) != 0) return null;
                var jobs = new Dictionary<int, ComputeJob>();
                for (int i = 0; i < count; i++)
                {
                    var e = entries[i];
                    int pid = (int)e.Pid;
                    jobs[pid] = new ComputeJob { pid = pid, mem = e.Memory == ulong.MaxValue ? (double?)null : e.Memory / MiB };
                }
                try { ReadActivity(device, jobs); }
                catch (EntryPointNotFoundException) { } // Some drivers expose only the PID list.
                return jobs.Values.ToArray();
            }
            catch (EntryPointNotFoundException) { return null; }
        }

        static void ReadActivity(IntPtr device, Dictionary<int, ComputeJob> jobs)
        {
            ulong since = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 2500) * 1000;
            uint count = 0;
            if (nvmlDeviceGetProcessUtilization(device, null, ref count, since) != MoreData || count == 0) return;
            count += 8;
            var samples = new Activity[count];
            if (nvmlDeviceGetProcessUtilization(device, samples, ref count, since) != 0) return;
            foreach (var sample in samples.Take((int)count).OrderBy(x => x.Time))
                if (jobs.TryGetValue((int)sample.Pid, out var job))
                { job.sm = sample.Sm <= 100 ? (double?)sample.Sm : null; job.bw = sample.Memory <= 100 ? (double?)sample.Memory : null; }
        }

        public void Dispose() { if (initialized) { nvmlShutdown(); initialized = false; } }
    }
}
