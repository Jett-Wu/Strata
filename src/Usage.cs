using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LabMon
{
    sealed class Usage
    {
        public string Key, Name, User, Command, Cards;
        public int Pid, Count;
        public int? Device;
        public double? Sm, Vram, Cpu, Ram, Bandwidth, Uptime;
        static readonly Regex Script = new Regex(@"(?:^|\s)(?:""(?<file>[^""]+\.(?:py|jl|r|m|sh))""|'(?<file>[^']+\.(?:py|jl|r|m|sh))'|(?<file>[^\s""']+\.(?:py|jl|r|m|sh)))(?=\s|$)", RegexOptions.IgnoreCase);
        static readonly Regex Module = new Regex(@"(?:^|\s)-m\s+([a-zA-Z_][\w.]*)");
        static string Basename(string path) => path.Substring(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1);

        static string ProgramName(Job job, ComputeJob task)
        {
            if (!string.IsNullOrEmpty(job?.program)) return job.program;
            string command = job?.cmd ?? task?.name ?? "";
            var script = Script.Match(command);
            if (script.Success) return Basename(script.Groups["file"].Value);
            var module = Module.Match(command);
            if (module.Success) return module.Groups[1].Value;
            string first = command.StartsWith("\"") ? command.Split('"')[1] : command.Split(new[] { ' ' }, 2)[0].Trim('\'');
            return first.Length == 0 ? T("unknownProgram") : Basename(first);
        }

        public static List<Usage> Processes(Snapshot snapshot)
        {
            var host = snapshot.procs.Where(p => p.cmd?.StartsWith("python3 - --strata-gpu-sample", StringComparison.Ordinal) != true)
                .GroupBy(p => p.pid).ToDictionary(g => g.Key, g => g.First());
            var result = new List<Usage>();
            var seen = new HashSet<string>();
            var onGpu = new HashSet<int>();
            void AddProcess(int pid, int? device, ComputeJob task, double? memory)
            {
                string key = pid + "/" + device;
                if (!seen.Add(key)) return;
                if (device.HasValue) onGpu.Add(pid);
                host.TryGetValue(pid, out var job);
                var user = !string.IsNullOrEmpty(job?.user) ? job.user : task?.owner;
                if (!memory.HasValue && device.HasValue && job?.gpu?.Length == 1 && job.gpu[0] == device && job.gmem > 0)
                    memory = job.gmem;
                result.Add(new Usage {
                    Key = key, Pid = pid, Count = 1, Device = device, Name = ProgramName(job, task),
                    User = user ?? "", Command = job?.cmd ?? task?.name, Cards = device?.ToString() ?? "—",
                    Sm = task?.sm, Bandwidth = task?.bw, Vram = memory, Cpu = job?.cpu_ready == false ? null : job?.cpu,
                    Ram = job?.rss, Uptime = job?.up
                });
            }
            foreach (var gpu in snapshot.gpu)
                foreach (var task in gpu.procs ?? Array.Empty<ComputeJob>())
                    AddProcess(task.pid, gpu.i, task, task.mem);
            foreach (var job in host.Values)
            {
                var cards = job.gpu ?? Array.Empty<int>();
                foreach (int card in cards)
                    AddProcess(job.pid, card, null, null);
                if (!onGpu.Contains(job.pid)) AddProcess(job.pid, null, null, null);
            }
            return result;
        }

        static double? Total(IList<Usage> list, Func<Usage, double?> metric)
        {
            if (list.Count == 0) return null;
            double sum = 0;
            foreach (var row in list)
            {
                var value = metric(row);
                if (!value.HasValue) return null;
                sum += value.Value;
            }
            return sum;
        }

        public static IEnumerable<Usage> Users(IEnumerable<Usage> processes)
        {
            foreach (var group in processes.GroupBy(p => p.User, StringComparer.Ordinal))
            {
                var pids = group.GroupBy(p => p.Pid).Select(g => g.First()).ToList();
                var cards = group.Where(p => p.Device.HasValue).ToList();
                yield return new Usage {
                    Key = "user/" + group.Key, User = group.Key, Name = group.Key.Length == 0 ? T("unknownUser") : group.Key,
                    Count = pids.Count, Cards = cards.Count == 0 ? "—" : string.Join(", ", cards.Select(p => p.Device.Value).Distinct().OrderBy(i => i)),
                    Sm = Total(cards, p => p.Sm), Vram = Total(cards, p => p.Vram),
                    Cpu = Total(pids, p => p.Cpu), Ram = Total(pids, p => p.Ram)
                };
            }
        }
        public static string Percent(double? value) => value.HasValue ? Fmt.N(value, "0.#") + "%" : "—";
        public static string Size(double? bytes) => bytes.HasValue ? Fmt.Bytes(bytes.Value) : "—";
    }
}
