"""One read-only sample for desktop clients using an older Linux collector."""
import json
import os
import pwd
import subprocess
import sys


def main():
    pids = {int(arg) for arg in sys.argv[2:]}
    try:
        sample = subprocess.run(["nvidia-smi", "pmon", "-c", "1", "-s", "um"],
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=4,
                                env=dict(os.environ, LC_ALL="C"), check=True)
        rows = sample.stdout.decode("utf-8", "replace")
    except (OSError, subprocess.SubprocessError):
        rows = ""
    for line in rows.splitlines():
        cells = line.split()
        if len(cells) >= 3 and cells[1].isdigit() and ("C" in cells[2] or cells[2] == "M"):
            pids.add(int(cells[1]))
    hz, page = os.sysconf("SC_CLK_TCK"), os.sysconf("SC_PAGE_SIZE")
    with open("/proc/uptime") as stream:
        uptime = float(stream.read().split()[0])
    processes = []
    for pid in sorted(pids):
        directory = "/proc/" + str(pid)
        try:
            with open(directory + "/stat", encoding="utf-8", errors="replace") as stream:
                stat = stream.read()
            fields = stat[stat.rindex(")") + 2:].split()
            start = int(fields[19])
            uid = os.stat(directory).st_uid
            try:
                owner = pwd.getpwuid(uid).pw_name
            except KeyError:
                owner = str(uid)
            try:
                with open(directory + "/cmdline", "rb") as stream:
                    command = stream.read(2048).rstrip(b"\0").replace(b"\0", b" ").decode("utf-8", "replace")
            except OSError:
                command = ""
            processes.append(dict(pid=pid, user=owner, start=start, seconds=(int(fields[11]) + int(fields[12])) / hz,
                                  rss=max(0, int(fields[21])) * page, up=max(0, uptime - start / hz), cpu_ready=False,
                                  cmd=command or stat[stat.index("(") + 1:stat.rindex(")")]))
        except (OSError, ValueError, IndexError):
            continue
    print(rows.rstrip())
    print("STRATA_PROCS " + json.dumps(dict(at=uptime, processes=processes), separators=(",", ":")))


if __name__ == "__main__":
    main()
