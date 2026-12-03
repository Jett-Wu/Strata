using System;
using static LabMon.Locale;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

namespace LabMon
{
    // One sampling loop per visited profile. Only the selected profile updates the view.
    sealed class MonitorSession
    {
        readonly MonitorClient client;
        readonly Action<MonitorSession, bool> updated;
        readonly Stopwatch clock = Stopwatch.StartNew();
        CancellationTokenSource running, detailToken;
        ProcessProbe probe;
        long lastAdvance;
        bool foreground;

        public Server Profile { get; set; }
        public DashboardState View { get; private set; } = new DashboardState();
        public History History { get; private set; } = new History();
        public string State { get; private set; }
        Exception failure;
        public string Error => failure == null ? null : Profile.IsLocal ? T("localFailure", Describe(failure)) :
            failure.Data.Contains("Strata.Message") ? Describe(failure) : T(failure is TaskCanceledException ? "timeout" : "checkConnection");
        public long Latency { get; private set; }
        public bool Paused { get; private set; }
        public bool NeedsLogin { get; private set; }
        public MonitorSession(Server profile, MonitorClient client, Action<MonitorSession, bool> updated)
        {
            Profile = profile;
            this.client = client;
            this.updated = updated;
            State = profile.IsLocal ? "reading" : "connecting";
        }

        void StopDetails()
        {
            var token = detailToken;
            detailToken = null;
            probe = null;
            if (token != null) { token.Cancel(); token.Dispose(); }
        }

        public void SetForeground(bool visible)
        {
            foreground = visible;
            if (!visible) StopDetails();
        }

        public void Start()
        {
            if (running != null || Paused || NeedsLogin) return;
            running = new CancellationTokenSource();
            State = Profile.IsLocal ? "reading" : "connecting";
            failure = null;
            _ = Poll(running);
        }

        public void Stop()
        {
            var source = running;
            running = null;
            if (source != null) { History.Interrupted = true; source.Cancel(); }
            StopDetails();
        }

        public void Retry() { Stop(); Start(); }

        public void TogglePause()
        {
            Paused = !Paused;
            if (Paused)
            { Stop(); State = "paused"; failure = null; }
            else Start();
            updated(this, true);
        }

        async Task Poll(CancellationTokenSource source)
        {
            var ct = source.Token;
            var local = Profile.IsLocal ? new WindowsSampler() : null;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    int delay = 1000;
                    var timer = Stopwatch.StartNew();
                    try
                    {
                        var snap = local != null ? await local.Read(ct) : await client.Read(Profile, ct);
                        if (ct.IsCancellationRequested) return;
                        var previous = History.Latest;
                        bool changed = previous == null || previous.ts != snap.ts || previous.host != snap.host;
                        if (previous != null && previous.host != snap.host)
                        { History = new History(); StopDetails(); }
                        if (changed) lastAdvance = clock.ElapsedMilliseconds;
                        if (foreground && snap.process_metrics == 0 && !string.IsNullOrEmpty(Profile.SshTarget))
                        {
                            if (probe == null)
                            {
                                detailToken = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                probe = new ProcessProbe(Profile.SshTarget);
                            }
                            changed |= probe.Apply(snap, detailToken.Token);
                        }
                        History.Add(snap);
                        Latency = timer.ElapsedMilliseconds;
                        State = clock.ElapsedMilliseconds - lastAdvance > Math.Max(10000, snap.interval * 3000) ? "stale" : "live";
                        failure = null;
                        updated(this, changed);
                        delay = (int)Math.Max(150, 1000 - timer.ElapsedMilliseconds);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                    catch (UnauthorizedAccessException ex) when (!Profile.IsLocal)
                    {
                        if (ct.IsCancellationRequested) return;
                        NeedsLogin = true;
                        State = "authRequired";
                        failure = ex;
                        History = new History();
                        View = new DashboardState();
                        updated(this, true);
                        return;
                    }
                    catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException || ex is InvalidDataException ||
                        ex is FormatException || ex is Win32Exception || ex is NetworkInformationException || ex is UnauthorizedAccessException || ex is SecurityException)
                    {
                        if (ct.IsCancellationRequested) return;
                        History.Interrupted = true;
                        StopDetails();
                        State = Profile.IsLocal ? "readFailed" : "offline";
                        failure = ex;
                        updated(this, true);
                        delay = 5000;
                    }
                    await Task.Delay(delay, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            finally
            {
                if (running == source) { running = null; StopDetails(); }
                source.Cancel(); source.Dispose();
                local?.Dispose();
            }
        }
    }
}
