#!/usr/bin/env python3
"""Read-only, request-driven Linux telemetry for Strata."""
import argparse
import csv
import getpass
import hmac
import ipaddress
import json
import math
import os
import re
import shutil
import signal
import socket
import subprocess
import threading
import time
from collections import defaultdict, namedtuple
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

PROC = Path("/proc")
RUNTIME = re.compile(r"^(?:i?python[\d.]*|pypy[\d.]*|pt_(?:main|data).*|torchrun|accelerate|julia|R|Rscript|matlab|octave(?:-cli)?|mpirun|mpiexec)$", re.I)
ProcessStat = namedtuple("ProcessStat", "comm ppid ticks start rss threads")


def read_cpu():
    counters = {}
    with (PROC / "stat").open() as stream:
        for line in stream:
            if not line.startswith("cpu"):
                break
            name, *fields = line.split()
            values = [int(x) for x in fields[:8]]
            counters[name] = (sum(values), values[3] + values[4])
    return counters


def read_net():
    rx = tx = 0
    for line in (PROC / "net/dev").read_text().splitlines()[2:]:
        interface, values = line.split(":")
        if interface.strip() != "lo":
            fields = values.split()
            rx += int(fields[0])
            tx += int(fields[8])
    return rx, tx


def number(value):
    try:
        result = float(value)
        return result if math.isfinite(result) and result >= 0 else None
    except (TypeError, ValueError):
        return None


def pmon_rows(output):
    """Join by physical GPU index and PID. Column layouts vary by driver."""
    columns, samples, seen = [], {}, set()
    for raw in output.splitlines():
        line = raw.strip()
        if line.startswith("#"):
            names = line[1:].split()
            if {"gpu", "pid", "type", "sm", "mem"}.issubset(names):
                columns = names
            continue
        row = dict(zip(columns, line.split()))
        if not row.get("gpu", "").isdigit():
            continue
        index = int(row["gpu"])
        seen.add(index)
        if not row.get("pid", "").isdigit() or not ("C" in row.get("type", "") or row.get("type") == "M"):
            continue
        pid = int(row["pid"])
        sm, bw = number(row.get("sm")), number(row.get("mem"))
        samples[index, pid] = dict(pid=pid, name=row.get("command", ""), mem=number(row.get("fb")),
                                   sm=sm if sm is not None and sm <= 100 else None,
                                   bw=bw if bw is not None and bw <= 100 else None)
    return samples, seen


def program_name(argv, comm):
    if not argv:
        return comm
    for arg in argv[1:]:
        if not arg.startswith("-") and arg.lower().endswith((".py", ".jl", ".r", ".m", ".sh")):
            return os.path.basename(arg)
    if "-m" in argv and argv.index("-m") + 1 < len(argv):
        return argv[argv.index("-m") + 1]
    return os.path.basename(argv[0]) or comm


class Gpus:
    def __init__(self, interval, enabled):
        self.smi = shutil.which("nvidia-smi") if enabled else None
        self.interval = interval
        self.last = 0
        self.active = False
        self.closed, self.worker = False, None
        self.lock = threading.Lock()
        self.result = ([], "pending" if self.smi else "absent" if enabled else "disabled")

    def query(self, kind, fields):
        result = subprocess.run([self.smi, "--query-" + kind + "=" + fields, "--format=csv,noheader,nounits"],
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, check=True,
                                universal_newlines=True, timeout=4)
        return list(csv.reader(result.stdout.splitlines(), skipinitialspace=True))

    def activity(self):
        if not self.smi:
            return {}, set()
        try:
            data = subprocess.run([self.smi, "pmon", "-c", "1", "-s", "um"], stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, check=True, universal_newlines=True, timeout=4)
            return pmon_rows(data.stdout)
        except (OSError, subprocess.SubprocessError):
            return {}, set()

    def collect(self):
        try:
            chips = self.query("gpu", "index,uuid,name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,power.limit")
            try:
                tasks = self.query("compute-apps", "gpu_uuid,pid,process_name,used_gpu_memory")
            except (OSError, subprocess.SubprocessError):
                tasks = None
            by_uuid = {}
            for task in tasks or ():
                if len(task) != 4:
                    continue
                uuid, pid, exe, memory = (part.strip() for part in task)
                if pid.isdigit():
                    by_uuid.setdefault(uuid, []).append(dict(pid=int(pid), name=os.path.basename(exe), mem=number(memory)))
            activity, reported = self.activity() if chips else ({}, set())
            devices = []
            for row in chips:
                if len(row) != 9 or not row[0].strip().isdigit():
                    continue
                index, uuid, name, *values = (x.strip() for x in row)
                util, used, total, temp, watts, limit = map(number, values)
                index = int(index)
                processes = {task["pid"]: task for task in by_uuid.get(uuid, ())}
                for (card, pid), measured in activity.items():
                    if card != index:
                        continue
                    task = processes.setdefault(pid, measured.copy())
                    task.update(sm=measured["sm"], bw=measured["bw"])
                    if task["mem"] is None:
                        task["mem"] = measured["mem"]
                devices.append(dict(i=int(index), name=name, util=util, mem=used, memtot=total, temp=temp,
                                    power=watts, pcap=limit, procs=list(processes.values()),
                                    processes_known=tasks is not None or index in reported))
            result = (devices, "ok" if devices else "absent")
        except (OSError, subprocess.SubprocessError, ValueError):
            result = ([], "unavailable")
        with self.lock:
            self.result = result
            self.active = False

    def snapshot(self):
        with self.lock:
            now = time.monotonic()
            if self.smi and not self.closed and not self.active and now - self.last >= self.interval:
                self.active, self.last = True, now
                self.worker = threading.Thread(target=self.collect, daemon=True)
                self.worker.start()
            return self.result

    def close(self):
        with self.lock:
            self.closed = True
            worker = self.worker
        if worker:
            worker.join()


class Sampler:
    def __init__(self, gpu_interval=3, gpu=True, watch=()):
        import pwd
        self.pwd = pwd
        self.hz, self.page = os.sysconf("SC_CLK_TCK"), os.sysconf("SC_PAGE_SIZE")
        self.host, self.pid = socket.gethostname(), os.getpid()
        self.gpus = Gpus(gpu_interval, gpu)
        self.watch = {name[:15] for name in watch}
        self.users = {}

    def prime(self):
        self.cpu, self.net = read_cpu(), read_net()
        self.prev, self.when = {}, time.monotonic()

    def processes(self, gpus, uptime, elapsed):
        by_pid = {}
        for g in gpus:
            for p in g["procs"] or ():
                cards, memory = by_pid.setdefault(p["pid"], ([], []))
                cards.append(g["i"])
                memory.append(p["mem"] or 0)
        stats, children, selected = {}, defaultdict(list), set()
        with os.scandir(PROC) as entries:
            for entry in entries:
                if not entry.name.isdigit() or int(entry.name) == self.pid:
                    continue
                pid = int(entry.name)
                try:
                    with open(entry.path + "/stat", encoding="utf-8", errors="replace") as stream:
                        stat = stream.read()
                    end = stat.rfind(")")
                    comm = stat[stat.index("(") + 1:end]
                    fields = stat[end + 2:].split()
                    if int(fields[6]) & 0x200000:  # PF_KTHREAD
                        continue
                    info = ProcessStat(comm, int(fields[1]), int(fields[11]) + int(fields[12]), int(fields[19]),
                                       max(0, int(fields[21])) * self.page, int(fields[17]))
                except (OSError, IndexError, ValueError):
                    continue
                stats[pid] = info
                children[info.ppid].append(pid)
                if pid in by_pid or RUNTIME.fullmatch(comm) or comm in self.watch:
                    selected.add(pid)
        pending = list(selected)
        while pending:
            for child in children.get(pending.pop(), ()):
                if child not in selected:
                    selected.add(child)
                    pending.append(child)
        result, current = [], {}
        for pid in selected:
            info = stats[pid]
            path = PROC / str(pid)
            try:
                uid = path.stat().st_uid
            except OSError:
                continue
            if uid not in self.users:
                try:
                    self.users[uid] = self.pwd.getpwuid(uid).pw_name
                except KeyError:
                    self.users[uid] = str(uid)
            try:
                with (path / "cmdline").open("rb") as stream:
                    argv = stream.read(2048).decode("utf-8", "replace").rstrip("\0").split("\0")
            except OSError:
                argv = []
            identity = (pid, info.start)
            cpu = 100 * max(0, info.ticks - self.prev.get(identity, info.ticks)) / self.hz / elapsed
            current[identity] = info.ticks
            cards, memory = by_pid.get(pid, ([], []))
            result.append(dict(pid=pid, user=self.users[uid], cpu=round(cpu, 1), cpu_ready=identity in self.prev,
                               rss=info.rss, th=info.threads, up=int(max(0, uptime - info.start / self.hz)),
                               program=program_name(argv, info.comm), cmd=" ".join(argv) or info.comm, gpu=cards, gmem=sum(memory)))
        self.prev = current
        result.sort(key=lambda p: (not p["gpu"], -p["cpu"], -p["rss"]))
        return result

    def sample(self):
        before = time.monotonic()
        elapsed = max(.001, before - self.when)
        cpu, net = read_cpu(), read_net()

        def percent(key):
            total, idle = cpu[key]
            old_total, old_idle = self.cpu.get(key, (total, idle))
            if total <= old_total:
                return 0
            return round(max(0, min(100, 100 * (1 - (idle - old_idle) / (total - old_total)))), 1)

        cores = [percent(k) for k in sorted((k for k in cpu if k != "cpu"), key=lambda k: int(k[3:]))]
        busy = percent("cpu")
        mem = {key.strip(":"): int(value) * 1024 for key, value, *unit in
               (line.split() for line in (PROC / "meminfo").read_text().splitlines())}
        up = float((PROC / "uptime").read_text().split()[0])
        gpus, status = self.gpus.snapshot()
        jobs = self.processes(gpus, up, elapsed)
        rates = [round(max(0, value - old) / elapsed) for value, old in zip(net, self.net)]
        self.cpu, self.net, self.when = cpu, net, before
        return dict(ts=round(time.time(), 3), host=self.host, up=int(up), n=len(cores),
                    cost=round((time.monotonic() - before) * 1000, 2),
                    cpu=dict(busy=busy, cores=cores, load=list(os.getloadavg())),
                    mem=dict(total=mem["MemTotal"], used=mem["MemTotal"] - mem["MemAvailable"],
                             swap=mem["SwapTotal"], swapfree=mem["SwapFree"]),
                    net=rates, gpu=gpus, gpu_status=status, process_metrics=1, procs=jobs)


class Feed:
    """Concurrent readers share one sample per interval. No timer runs without readers."""
    def __init__(self, sampler, interval):
        self.sampler, self.interval = sampler, interval
        self.lock = threading.Lock()
        self.last, self.payload = 0, None

    def read(self):
        with self.lock:
            now = time.monotonic()
            if self.payload is not None and now - self.last < self.interval:
                return self.payload
            if self.payload is None or now - self.last > max(6, 3 * self.interval):
                self.sampler.prime()
                time.sleep(.1)  # Two counter readings establish rates after an idle period.
            sample = self.sampler.sample()
            sample["interval"] = self.interval
            self.payload = json.dumps(sample, separators=(",", ":")).encode()
            self.last = now
            return self.payload


class Handler(BaseHTTPRequestHandler):
    server_version = "Strata"
    sys_version = ""

    def log_message(self, *_):
        pass

    def send(self, body, ctype, status=200):
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("X-Frame-Options", "DENY")
        self.send_header("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'; base-uri 'none'")
        if status == 401:
            self.send_header("WWW-Authenticate", 'Bearer realm="Strata"')
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        try:
            url = urlsplit(self.path)
            host = urlsplit("//" + self.headers.get("Host", "")).hostname
        except ValueError:
            return self.send(b"invalid address", "text/plain", 400)
        if not self.server.token and host and host not in ("localhost", self.server.local_host):
            try:
                local = ipaddress.ip_address(host).is_loopback
            except ValueError:
                local = False
            if not local:
                return self.send(b"local address required", "text/plain", 403)
        try:
            if url.path != "/api":
                return self.send(b"not found", "text/plain", 404)
            auth = self.headers.get("Authorization", "")
            query = parse_qs(url.query).get("t", [])
            token = auth[7:] if auth.startswith("Bearer ") else query[0] if len(query) == 1 else ""
            if self.server.token and not hmac.compare_digest(token.encode(), self.server.token):
                return self.send(b"authentication required", "text/plain", 401)
            self.send(self.server.feed.read(), "application/json")
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError, TimeoutError):
            pass


def main():
    parser = argparse.ArgumentParser(description="Strata · Linux 只读监控采集端")
    parser.add_argument("--port", type=int, default=8787)
    parser.add_argument("--bind", default="127.0.0.1")
    parser.add_argument("--token", default=os.environ.get("LABMON_TOKEN", ""))
    parser.add_argument("--ask-token", action="store_true", help="从终端隐藏输入访问令牌")
    parser.add_argument("--interval", type=float, default=1)
    parser.add_argument("--gpu", type=float, default=3)
    parser.add_argument("--no-gpu", action="store_true")
    parser.add_argument("--watch", action="append", default=[], metavar="NAME", help="额外跟踪的 CPU 实验程序名，可重复指定")
    args = parser.parse_args()
    if args.ask_token:
        args.token = getpass.getpass("访问令牌：")
    if not 1 <= args.port <= 65535 or not .25 <= args.interval <= 120 or not 1 <= args.gpu <= 300:
        parser.error("无效的端口或采样间隔（CPU 0.25–120 秒，GPU 1–300 秒）")
    try:
        bind_ip = ipaddress.ip_address(args.bind)
    except ValueError:
        parser.error("--bind 须为 IPv4 或 IPv6 地址")
    if not bind_ip.is_loopback and not args.token:
        parser.error("非回环地址须设置令牌，可用 --ask-token 或 LABMON_TOKEN")
    if not (PROC / "stat").is_file():
        parser.error("真实采样需要 Linux /proc")
    os.nice(15)
    class Server(ThreadingHTTPServer):
        address_family = socket.AF_INET6 if bind_ip.version == 6 else socket.AF_INET
        daemon_threads = True

        def get_request(self):
            connection, address = super().get_request()
            connection.settimeout(10)
            return connection, address

    try:
        server = Server((args.bind, args.port), Handler)
    except OSError as ex:
        parser.exit(1, "无法监听指定地址或端口：" + str(ex) + "\n")
    with server:
        server.token = args.token.encode()
        server.local_host = socket.gethostname().lower()
        server.feed = Feed(Sampler(args.gpu, not args.no_gpu, args.watch), args.interval)
        stopping = threading.Event()
        def stop(*_):
            stopping.set()
        signal.signal(signal.SIGINT, stop)
        signal.signal(signal.SIGTERM, stop)
        server.timeout = .5
        print("Strata 采集端已就绪，按 Ctrl+C 退出。", flush=True)
        while not stopping.is_set():
            server.handle_request()
        server.feed.sampler.gpus.close()


if __name__ == "__main__":
    main()
