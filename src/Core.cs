using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LabMon
{
    public sealed class Server
    {
        public const string LocalAddress = "local://windows";
        const string LegacyLocalName = "本机";
        public string Name { get; set; }
        public bool? UseDefaultName { get; set; }
        public string Address { get; set; }
        public bool RequireToken { get; set; }
        public bool Remember { get; set; }
        public bool Legacy { get; set; }
        public string SshTarget { get; set; }
        public string Secret { get; set; }
        internal bool RememberAfterLogin;
        [ScriptIgnore] public string Token { get; set; }
        [ScriptIgnore] public bool IsLocal => Address == LocalAddress;
        [ScriptIgnore] public bool HasDefaultName => IsLocal && (UseDefaultName ?? (Name == LegacyLocalName || string.IsNullOrWhiteSpace(Name)));
        [ScriptIgnore] public string DisplayName => HasDefaultName ? T("local") : Name;
        [ScriptIgnore] public string Endpoint => IsLocal ? T("windowsLocal") : new Uri(Address).Authority;
        public Server Copy() => (Server)MemberwiseClone();

        public static string ValidateSsh(string input)
        {
            var value = (input ?? "").Trim();
            if (value.Length == 0) return null;
            if (value.Length > 254 || !Regex.IsMatch(value, @"\A(?:[a-zA-Z0-9_][a-zA-Z0-9_.-]*@)?(?:[a-zA-Z0-9_][a-zA-Z0-9_.:%-]*|\[[a-fA-F0-9:%.]+\]|::[a-fA-F0-9:%]+)\z"))
                throw new FormatException(T("invalidSsh"));
            return value;
        }

        public static Server Create(string name, string address, bool auth)
        {
            name = (name ?? "").Trim();
            if (name.Any(char.IsControl) || name.Length > 96)
                throw new FormatException(T("invalidName"));
            address = (address ?? "").Trim();
            if (string.Equals(address.TrimEnd('/'), LocalAddress, StringComparison.OrdinalIgnoreCase))
                return new Server { Name = name.Length == 0 ? LegacyLocalName : name, UseDefaultName = name.Length == 0, Address = LocalAddress };
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http") || string.IsNullOrEmpty(uri.Host) ||
                uri.Port < 1 || uri.AbsolutePath != "/" || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
                throw new FormatException(T("invalidAddress"));
            return new Server { Name = name.Length == 0 ? uri.Host : name, Address = uri.GetLeftPart(UriPartial.Authority), RequireToken = auth };
        }

        public void SetToken(string token, bool remember)
        {
            token = (token ?? "").Trim();
            if (token.Length > 2048 || token.Any(char.IsControl))
                throw new FormatException(T("invalidToken"));
            Token = RequireToken ? token : "";
            RememberAfterLogin = false;
            Remember = RequireToken && remember && Token.Length > 0;
            Secret = Remember ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Token), null, DataProtectionScope.CurrentUser)) : null;
        }

        internal void SetLogin(string value, bool remember, Server saved = null)
        {
            SetToken(value, false);
            if (!remember || Token.Length == 0) return;
            if (saved?.Remember == true && saved.Address == Address && saved.Legacy == Legacy && saved.Token == Token)
            { Secret = saved.Secret; Remember = true; }
            else RememberAfterLogin = true;
        }

        public void Unlock()
        {
            if (!RequireToken || !Remember || string.IsNullOrEmpty(Secret))
                return;
            try
            { Token = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { Remember = false; Secret = null; }
            catch (FormatException) { Remember = false; Secret = null; }
        }
    }

    public sealed class Settings
    {
        public int Version { get; set; } = 2;
        public string Theme { get; set; } = "system";
        public string Language { get; set; } = "system";
        public List<Server> Servers { get; set; } = new List<Server>();
    }

    public sealed class Store
    {
        public readonly string PathName;
        public Store(string path = null)
        {
            PathName = path ?? Path.Combine(Environment.GetEnvironmentVariable("APPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LabMon", "servers.json");
        }

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        public static string ReadText(string path)
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024)
                throw new FormatException(T("fileLarge"));
            return File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
        }

        public Settings Load()
        {
            if (!File.Exists(PathName))
                return new Settings();
            string text = ReadText(PathName).Trim();
            if (text.StartsWith("["))
            {
                var migrated = new Settings { Servers = ReadLegacy(text, true) };
                Save(migrated);
                return migrated;
            }
            return ReadSettings(text, true);
        }

        static Settings ReadSettings(string text, bool unlock)
        {
            var json = Json();
            var document = json.Deserialize<Dictionary<string, object>>(text);
            if (document == null || !document.Keys.Contains("Servers", StringComparer.OrdinalIgnoreCase))
                throw new FormatException(T("missingServers"));
            var settings = json.ConvertToType<Settings>(document);
            if (settings.Version != 2 || settings.Servers == null)
                throw new FormatException(T("invalidConfig"));
            settings.Language = Preference(settings.Language);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in settings.Servers)
            {
                if (s == null)
                    throw new FormatException(T("emptyEntry"));
                var valid = Server.Create(s.Name, s.Address, s.RequireToken);
                s.Name = valid.Name;
                s.Address = valid.Address;
                s.SshTarget = s.IsLocal ? null : Server.ValidateSsh(s.SshTarget);
                if (s.IsLocal)
                {
                    s.RequireToken = s.Legacy = false;
                    s.SetToken("", false);
                }
                if (unlock && !keys.Add(s.Address))
                    throw new FormatException(T("duplicateConfig"));
                if (unlock) s.Unlock();
                else s.SetToken("", false);
            }
            return settings;
        }

        public void Save(Settings settings) => AtomicWrite(PathName, Json().Serialize(settings));

        public static void AtomicWrite(string path, string contents)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tmp, contents, new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        static List<Server> ReadLegacy(string text, bool migrating)
        {
            var rows = Json().Deserialize<List<Dictionary<string, object>>>(text);
            if (rows == null)
                throw new FormatException(T("legacyReadError"));
            var list = new List<Server>();
            foreach (var row in rows)
            {
                if (row == null || !row.ContainsKey("Host") || !row.ContainsKey("Port"))
                    throw new FormatException(T("missingHostPort"));
                var host = Convert.ToString(row["Host"]);
                if (host.Contains(":") && !host.StartsWith("["))
                    host = "[" + host + "]";
                string token = row.ContainsKey("Token") ? Convert.ToString(row["Token"]) : "";
                var s = Server.Create(row.ContainsKey("Name") ? Convert.ToString(row["Name"]) : "", "http://" + host + ":" + row["Port"], token.Length > 0);
                s.Legacy = s.RequireToken;
                s.SetToken(token, migrating);
                if (!list.Any(x => x.Address == s.Address))
                    list.Add(s);
            }
            return list;
        }

        public static string Export(IEnumerable<Server> servers)
        {
            var text = new StringBuilder("# Strata · " + T("profilesFile") + "\n");
            foreach (var s in servers)
            {
                text.Append("\n[").Append(s.HasDefaultName ? "" : s.Name).Append("]\nAddress = ").Append(s.Address)
                    .Append("\nAuth = ").Append(s.RequireToken ? "token" : "none").Append('\n');
                if (s.Legacy)
                    text.Append("Legacy = true\n");
                if (!string.IsNullOrEmpty(s.SshTarget))
                    text.Append("Ssh = ").Append(s.SshTarget).Append('\n');
            }
            return text.ToString();
        }

        public static List<Server> Import(string text)
        {
            text = text.TrimStart('\uFEFF').Trim();
            if (text.StartsWith("{")) return ReadSettings(text, false).Servers;
            if (text.StartsWith("[") && (text.Substring(1).TrimStart().StartsWith("{") || text == "[]"))
                return ReadLegacy(text, false);
            var result = new List<Server>();
            string name = null, address = null, ssh = null;
            bool auth = true, legacy = false;
            Action finish = () =>
            {
                if (name == null)
                    return;
                var s = Server.Create(name, address, auth);
                s.Legacy = !s.IsLocal && legacy;
                s.SshTarget = s.IsLocal ? null : Server.ValidateSsh(ssh);
                result.Add(s);
            };
            int line = 0;
            using (var reader = new StringReader(text))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    line++;
                    var value = raw.Trim();
                    if (value == "" || value.StartsWith("#"))
                        continue;
                    if (value.StartsWith("[") && value.EndsWith("]"))
                    {
                        finish();
                        name = value.Substring(1, value.Length - 2);
                        address = null;
                        ssh = null;
                        auth = true;
                        legacy = false;
                        continue;
                    }
                    var pair = value.Split(new[] { '=' }, 2);
                    if (name == null || pair.Length != 2)
                        throw new FormatException(T("invalidLine", line));
                    var key = pair[0].Trim().ToLowerInvariant();
                    var val = pair[1].Trim();
                    switch (key)
                    {
                        case "address":
                            address = val;
                            break;
                        case "ssh":
                            ssh = val;
                            break;
                        case "auth":
                            if (val != "token" && val != "none")
                                throw new FormatException(T("invalidAuth"));
                            auth = val == "token";
                            break;
                        case "legacy":
                            if (!bool.TryParse(val, out legacy))
                                throw new FormatException(T("invalidLegacy"));
                            break;
                        default:
                            throw new FormatException(T("unknownSetting", key));
                    }
                }
            }
            finish();
            if (result.Count == 0)
                throw new FormatException(T("noEntries"));
            return result;
        }
    }

    // Field names match the collector's public /api schema, including older agents.
    public class Cpu { public double busy; public double[] cores, load; }
    public class Mem { public long total, used, swap, swapfree; }
    public class Job { public int pid; public string user, cmd, program; public double? cpu, up, gmem; public bool? cpu_ready; public long? rss; public int[] gpu; }
    public class ComputeJob { public int pid; public string name, owner; public double? mem, sm, bw; }
    public class Gpu { public int i; public string name; public double? util, mem, memtot, temp, power, pcap; public bool? processes_known; public ComputeJob[] procs; }
    public class Snapshot
    {
        public double ts, up, cost, interval;
        public int n, process_metrics;
        [ScriptIgnore] public string ProbeStatus;
        public string host, gpu_status;
        public Cpu cpu; public Mem mem;
        public double[] net; public Gpu[] gpu; public Job[] procs;
        public bool Valid => ts > 0 && cpu?.cores != null && mem?.total > 0 && net?.Length == 2 &&
            gpu != null && gpu.All(g => g != null && (g.procs == null || g.procs.All(p => p != null))) && procs != null && procs.All(p => p != null);
    }

    public sealed class MonitorClient : IDisposable
    {
        readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        public async Task<Snapshot> Read(Server s, CancellationToken ct)
        {
            string url = s.Address + "/api";
            if (s.RequireToken && s.Legacy && !string.IsNullOrEmpty(s.Token))
                url += "?t=" + Uri.EscapeDataString(s.Token);
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (s.RequireToken && !s.Legacy)
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
                using (var res = await http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    if (res.StatusCode == HttpStatusCode.Unauthorized || res.StatusCode == HttpStatusCode.Forbidden)
                        throw Fault("tokenRejected", message => new UnauthorizedAccessException(message));
                    if (!res.IsSuccessStatusCode)
                        throw Fault("httpError", message => new HttpRequestException(message), (int)res.StatusCode);
                    var json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Snapshot data;
                    try
                    { data = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Deserialize<Snapshot>(json); }
                    catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
                    { throw Fault("badData", message => new InvalidDataException(message, ex)); }
                    if (data == null || !data.Valid)
                        throw Fault("incomplete", message => new InvalidDataException(message));
                    return data;
                }
            }
        }
        public void Dispose() => http.Dispose();
    }
}
