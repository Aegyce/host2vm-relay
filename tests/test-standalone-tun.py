"""Run only inside a fresh 'unshare -mn' namespace. No host networking or SSH."""
import hashlib
import json
import os
from pathlib import Path
import socket
import struct
import subprocess
import sys
import threading
import time


def run(*args):
    return subprocess.check_output(args, text=True)


if any(os.path.samefile(f"/proc/self/ns/{ns}", f"/proc/1/ns/{ns}") for ns in ("mnt", "net")) or (
        socket.if_nameindex() != [(1, "lo")]):
    raise RuntimeError("Use a new private network and mount namespace")
exe, path = sys.argv[1:]
if hashlib.sha256(Path(exe).read_bytes()).hexdigest() != "c6b9612fd7c51d0933604ed0d02c063bba9fa98e6cac665a82f64d5424b26751":
    raise RuntimeError("Expected upstream sing-box 1.14.13 linux-amd64")
config = json.loads(Path(path).read_text(encoding="utf-8-sig"))
run("mount", "--make-rprivate", "/")
run("mount", "-t", "tmpfs", "tmpfs", "/run")
Path("/run/resolv.conf").write_text("nameserver 172.31.255.250\n")
run("mount", "--bind", "/run/resolv.conf", "/etc/resolv.conf")
run("ip", "link", "set", "lo", "up")
run("ip", "link", "add", "dummy0", "type", "dummy")
run("ip", "address", "add", "192.0.2.10/24", "dev", "dummy0")
run("ip", "link", "set", "dummy0", "up")
run("ip", "route", "add", "default", "via", "192.0.2.1")
observed = []


def upstream(listener):
    while True:
        sock, _ = listener.accept()
        with sock, sock.makefile("rb") as wire:
            wire.read(wire.read(2)[1])
            sock.sendall(b"\x05\x00")
            _, op, _, kind = wire.read(4)
            if kind == 3:
                host = wire.read(wire.read(1)[0]).decode()
            else:
                host = socket.inet_ntop(socket.AF_INET if kind == 1 else socket.AF_INET6, wire.read(4 if kind == 1 else 16))
            port, = struct.unpack("!H", wire.read(2))
            if op == 1:
                observed.append((host, port))
                sock.sendall(bytes.fromhex("050000017f0000011234"))
                sock.sendall(wire.read(4))
            elif op == 3:
                with socket.socket(type=socket.SOCK_DGRAM) as udp:
                    udp.bind(("127.0.0.1", 0))
                    sock.sendall(bytes.fromhex("050000017f000001") + struct.pack("!H", udp.getsockname()[1]))
                    payload, source = udp.recvfrom(1024)
                    assert payload[:10] == bytes.fromhex("000000010a0102031f90")
                    udp.sendto(payload, source)


def route(address):
    return run("ip", "route", "get", address).split(" dev ")[1].split()[0]


with socket.create_server(("127.0.0.1", 1080)) as listener, subprocess.Popen(
        [exe, "run", "--disable-color", "-c", "stdin"], stdin=subprocess.PIPE) as engine:
    threading.Thread(target=upstream, args=(listener,), daemon=True).start()
    try:
        engine.stdin.write(json.dumps(config).encode())
        engine.stdin.close()
        for _ in range(100):
            if engine.poll() is not None:
                raise RuntimeError("TUN startup failed")
            if route("10.1.2.3") == "Host2VMRelay":
                break
            time.sleep(0.05)
        assert route("10.1.2.3") == "Host2VMRelay"
        assert route("10.0.0.7") == route("203.0.113.1") == "dummy0"
        for target in ["10.1.2.3", "app.example", "foo.test.example"]:
            with socket.create_connection((target, 8080), timeout=5) as client:
                client.sendall(b"ping")
                assert client.recv(4, socket.MSG_WAITALL) == b"ping"
                assert observed[-1] == (target, 8080), observed
        with socket.socket(type=socket.SOCK_DGRAM) as client:
            client.settimeout(5)
            client.sendto(b"test", ("10.1.2.3", 8080))
            assert client.recvfrom(1024) == (b"test", ("10.1.2.3", 8080))
    finally:
        engine.kill()
        engine.wait(timeout=4)
    assert route("10.1.2.3") == "dummy0"
    print("PASS TUN: proxy-free TCP/UDP, DNS, SSH exclusion, unmatched route and crash cleanup")
