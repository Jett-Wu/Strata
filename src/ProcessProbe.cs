using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LabMon
{
    // Older HTTP agents do not expose per-PID GPU activity. An explicitly configured
    // OpenSSH host can supply it independently of the one-second dashboard refresh.
    sealed class ProcessProbe
    {
        internal sealed class Report
        {
            public readonly Dictionary<Tuple<int, int>, ComputeJob> Samples = new Dictionary<Tuple<int, int>, ComputeJob>();
            public readonly HashSet<int> Cards = new HashSet<int>();
            public readonly Dictionary<int, Counter> Processes = new Dictionary<int, Counter>();
            public double At;
            public long Received;
        }

        internal sealed class Counter : Job
        {
            public long start { get; set; }
            public double seconds { get; set; }
        }
        sealed class Metadata
        {
            public double at { get; set; }
            public Counter[] processes { get; set; }
        }

        static readonly Lazy<string> Script = new Lazy<string>(() => {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Strata.SshProbe")))
                return reader.ReadToEnd().Replace("\r\n", "\n");
        });
        readonly string target;
        readonly Stopwatch clock = Stopwatch.StartNew();
        Task<Report> pending;
        Report report;
        long next;
        public ProcessProbe(string target) { this.target = target; }

        public bool Apply(Snapshot data, CancellationToken token)
        {
            if (data.process_metrics > 0 || string.IsNullOrEmpty(target) || data.gpu.Length == 0)
                return false;
            bool changed = false;
            if (pending != null && pending.IsCompleted)
            {
                var fresh = pending.GetAwaiter().GetResult();
                pending = null;
                if (report != null && fresh != null && fresh.At > report.At && fresh.At - report.At <= 35)
                    foreach (var p in fresh.Processes.Values)
                        if (report.Processes.TryGetValue(p.pid, out var old) && p.start == old.start && p.seconds >= old.seconds)
                        {
                            p.cpu = 100 * (p.seconds - old.seconds) / (fresh.At - report.At);
                            p.cpu_ready = true;
                        }
                report = fresh;
                next = clock.ElapsedMilliseconds + (fresh != null && fresh.Samples.Count > 0 ? 4000 : 25000);
                changed = true;
            }
            if (report != null && clock.ElapsedMilliseconds - report.Received > 10000)
            {
                report = null;
                changed = true;
            }
            if (pending == null && clock.ElapsedMilliseconds >= next && !token.IsCancellationRequested)
            {
                var known = new HashSet<int>(data.procs.Where(p => !string.IsNullOrEmpty(p.user)).Select(p => p.pid));
                var missing = data.gpu.SelectMany(g => g.procs ?? Array.Empty<ComputeJob>()).Select(p => p.pid)
                    .Where(pid => pid > 0 && !known.Contains(pid)).Distinct().ToArray();
                pending = Query(missing, token);
            }
            data.ProbeStatus = report?.Cards.Count > 0 ? "driverNoSm" :
                pending != null ? "sshReading" : "sshNoData";
            if (report != null) Merge(data, report);
            return changed;
        }

        internal static void Merge(Snapshot data, Report report)
        {
            var jobs = data.procs.GroupBy(p => p.pid).ToDictionary(g => g.Key, g => g.First());
            foreach (var card in data.gpu)
            {
                var tasks = (card.procs ?? Array.Empty<ComputeJob>()).GroupBy(p => p.pid).ToDictionary(g => g.Key, g => g.First());
                foreach (var pair in report.Samples.Where(p => p.Key.Item1 == card.i))
                {
                    var sample = pair.Value;
                    if (tasks.TryGetValue(sample.pid, out var task))
                    {
                        if (sample.sm.HasValue) task.sm = sample.sm;
                        if (sample.bw.HasValue) task.bw = sample.bw;
                        if (!task.mem.HasValue) task.mem = sample.mem;
                    }
                    else tasks.Add(sample.pid, sample);
                }
                if (report.Cards.Contains(card.i)) card.processes_known = true;
                if (card.procs != null || card.processes_known == true || tasks.Count > 0)
                    card.procs = tasks.Values.ToArray();
                foreach (var pid in tasks.Keys)
                {
                    if (!report.Processes.TryGetValue(pid, out var detail)) continue;
                    if (!jobs.TryGetValue(pid, out var job)) jobs[pid] = detail;
                    else
                    {
                        if (string.IsNullOrEmpty(job.user)) job.user = detail.user;
                        job.rss = job.rss ?? detail.rss;
                        job.up = job.up ?? detail.up;
                        if ((!job.cpu.HasValue || job.cpu_ready == false) && detail.cpu_ready == true)
                        { job.cpu = detail.cpu; job.cpu_ready = true; }
                    }
                }
            }
            data.procs = jobs.Values.ToArray();
        }

        async Task<Report> Query(int[] missing, CancellationToken stop)
        {
            string system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ?
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative") : Environment.GetFolderPath(Environment.SpecialFolder.System);
            string ssh = Path.Combine(system, "OpenSSH", "ssh.exe");
            if (!File.Exists(ssh)) return null;
            var info = new ProcessStartInfo(ssh,
                "-T -o BatchMode=yes -o PreferredAuthentications=publickey -o StrictHostKeyChecking=yes " +
                "-o UpdateHostKeys=no -o ClearAllForwardings=yes -o ForwardAgent=no -o ForwardX11=no -o ControlPath=none " +
                "-o ConnectTimeout=3 -o ConnectionAttempts=1 -o RemoteCommand=none -- " + target + " python3 - --strata-gpu-sample " + string.Join(" ", missing))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            using (var process = new Process { StartInfo = info })
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(7));
                try
                {
                    if (deadline.IsCancellationRequested || !process.Start()) return null;
                    using (deadline.Token.Register(() => {
                        try { if (!process.HasExited) process.Kill(); }
                        catch (InvalidOperationException) { }
                        catch (Win32Exception) { }
                    }))
                    {
                        var stdout = process.StandardOutput.ReadToEndAsync();
                        var stderr = process.StandardError.ReadToEndAsync();
                        await process.StandardInput.WriteAsync(Script.Value).ConfigureAwait(false);
                        process.StandardInput.Close();
                        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
                        if (deadline.IsCancellationRequested) return null;
                        var result = Parse(stdout.Result);
                        result.Received = clock.ElapsedMilliseconds;
                        return result.Cards.Count > 0 || result.Processes.Count > 0 ? result : null;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception || ex is IOException || ex is InvalidOperationException || ex is ArgumentException)
                { return null; }
            }
        }

        internal static Report Parse(string output)
        {
            var result = new Report();
            string[] headers = null;
            foreach (var raw in output.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("STRATA_PROCS ", StringComparison.Ordinal))
                {
                    Metadata meta;
                    try { meta = new JavaScriptSerializer().Deserialize<Metadata>(line.Substring("STRATA_PROCS ".Length)); }
                    catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
                    { continue; }
                    if (meta?.processes == null) continue;
                    result.At = meta.at;
                    foreach (var p in meta.processes)
                        if (p != null && p.pid > 0) result.Processes[p.pid] = p;
                    continue;
                }
                string[] cells = line.TrimStart('#').Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (line[0] == '#')
                {
                    if (cells.Contains("gpu") && cells.Contains("pid") && cells.Contains("type") && cells.Contains("sm") && cells.Contains("mem"))
                        headers = cells;
                    continue;
                }
                if (headers == null) continue;
                string Field(string key)
                {
                    int index = Array.IndexOf(headers, key);
                    return index >= 0 && index < cells.Length ? cells[index] : "";
                }
                if (!int.TryParse(Field("gpu"), out int gpu)) continue;
                result.Cards.Add(gpu);
                if (!int.TryParse(Field("pid"), out int pid) || pid <= 0) continue;
                if (!Field("type").Contains("C") && Field("type") != "M") continue;
                double? Value(string key, double max)
                {
                    if (double.TryParse(Field(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && n >= 0 && n <= max)
                        return n;
                    return null;
                }
                result.Samples[Tuple.Create(gpu, pid)] = new ComputeJob { pid = pid, name = Field("command"),
                    sm = Value("sm", 100), bw = Value("mem", 100), mem = Value("fb", double.MaxValue) };
            }
            return result;
        }
    }
}
