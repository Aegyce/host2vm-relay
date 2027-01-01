"""Measure framed input -> real loopback UDP delivery, without SSH or DNS."""
from pathlib import Path
import socket
import statistics
import struct
import subprocess
import sys
import time


def measure(exe, count):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sink, subprocess.Popen(
        [exe], stdin=subprocess.PIPE, stdout=subprocess.PIPE
    ) as agent:
        sink.bind(("127.0.0.1", 0))
        sink.settimeout(4)
        greeting = b"H\0\0\0\0Host2VMRelay-UDP/1"
        assert agent.stdout.read(4 + len(greeting)) == struct.pack("!I", len(greeting)) + greeting
        dest = b"\0\0\0\1\x7f\0\0\1" + struct.pack("!H", sink.getsockname()[1])
        frames = [struct.pack("!IcI", 19, b"D", i) + dest + struct.pack("!I", i)
                  for i in range(1, count + 1)]
        # One datagram per session per batch. Fail on loss or duplication.
        width = min(count, 64)
        batches = [b"".join(frames[i:i+width]) for i in range(0, count, width)]
        expected = [set(range(i + 1, i + width + 1)) for i in range(0, count, width)]
        status = Path(f"/proc/{agent.pid}/status")
        def cpu_ns():
            # Linux task runtime includes the agent's workers, not the Python driver.
            return sum(int(p.read_text().split()[0]) for p in status.parent.glob("task/*/schedstat"))

        samples = []
        for iteration in range(12):
            if iteration == 3:
                start_cpu = cpu_ns()
            before = time.perf_counter_ns()
            for i in range(2048 // width):
                j = i % len(batches)
                agent.stdin.write(batches[j])
                agent.stdin.flush()
                got = {struct.unpack("!I", sink.recv(8))[0] for _ in range(width)}
                assert got == expected[j]
            elapsed = time.perf_counter_ns() - before
            if iteration >= 3:
                samples.append(elapsed / 2048 / 1000)
        if status.exists():
            rss = next(row for row in status.read_text().splitlines() if row.startswith("VmRSS:"))
            print(exe, count, "sessions", rss, "CPU ns/datagram",
                  round((cpu_ns() - start_cpu) / (2048 * len(samples))), flush=True)
        if count == 2048:
            # Capacity must reject a new key, then permit it after removing one.
            extra = struct.pack("!IcI", 19, b"D", count + 1) + dest + b"next"
            agent.stdin.write(extra)
            agent.stdin.flush()
            error = b"E" + struct.pack("!I", count + 1) + b"UDP destination limit reached"
            assert agent.stdout.read(4 + len(error)) == struct.pack("!I", len(error)) + error
            agent.stdin.write(struct.pack("!IcI", 5, b"C", 1) + extra)
            agent.stdin.flush()
            assert sink.recv(8) == b"next"
        agent.stdin.close()
        assert agent.wait(timeout=5) == 0
        print(exe, count, "sessions, median us/datagram", round(statistics.median(samples), 3))


for path in sys.argv[1:]:
    for sessions in (64, 512, 2048):
        measure(path, sessions)
