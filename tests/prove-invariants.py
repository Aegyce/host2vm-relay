"""Executable mathematical contracts, not verification of compiled binaries.
Run with Python 3 and z3-solver. No I/O except reading local source and stdout.
A proof searches for a state violating a postcondition. A witness deliberately
checks a stronger claim that the implementation cannot guarantee.
"""
from pathlib import Path
import re
import z3 as z

ROOT = Path(__file__).resolve().parents[1]
proofs = witnesses = 0


def number(file, pattern):
    hit = re.search(pattern, (ROOT / file).read_text(encoding="utf-8"))
    if not hit:
        raise ValueError(f"Review model after change to {file}: {pattern}")
    return int(hit[1])


def check(label, assumptions, claim, *, witness=False):
    global proofs, witnesses
    solver = z.Solver()
    solver.set(timeout=5000)
    solver.add(*assumptions)
    if solver.check() != z.sat:
        raise AssertionError((label, "unreachable or undecidable preconditions"))
    solver.add(z.Not(claim))
    status = solver.check()
    if status != (z.sat if witness else z.unsat):
        raise AssertionError((label, status, solver.reason_unknown() if status == z.unknown else solver.model()))
    if witness:
        witnesses += 1
        print("COUNTEREXAMPLE", label, str(solver.model()).replace("\n", " "))
    else:
        proofs += 1
        print("PROVED", label)


def between(x, lo, hi):
    return z.And(x >= lo, x <= hi)


server = "src/Networking/RelaySocksServer.cs"
capacity = number(server, r"MaxTransfers = (\d+)")
extra = number(server, r"slots = new\(maxTransfers \+ (\d+)\)")
assert capacity == number("native/relay-core/src/control.rs", r"\(1\.\.=(\d+)\)\.contains\(&config.max_connections")
limit, active, slots = z.Ints("limit active slots")
admitted = [between(limit, 1, capacity), between(active, 0, limit), between(slots, active, limit + extra)]
check("A1 accept", admitted + [slots < limit + extra], slots + 1 <= limit + extra)
check("A2 promote", admitted + [active < limit, active < slots], active + 1 <= z.If(slots < limit, slots, limit))
check("A3 release", admitted + [active > 0], between(active - 1, 0, slots - 1))
check("A4 saturation by transfers alone leaves ingress", admitted + [active == limit, slots == active], slots < limit + extra)
check("A5 unconditional probe admission", admitted + [limit == 512, active == limit], slots < limit + extra, witness=True)

# A successful CompareExchange is the linearization point. Retry is a stutter.
used, delta, cap = z.Ints("used delta cap")
budget = [between(cap, 1, 2**31 - 1), between(used, 0, cap), between(delta, -2**31, 2**31 - 1)]
check("B1 accepted reservation or return is representable and bounded",
      budget + [delta >= -used, delta <= cap - used], between(used + delta, 0, cap))
check("B2 old unchecked release", budget + [used == 0, delta == -1], used + delta >= 0, witness=True)
check("B3 exact inverse", budget + [delta > 0, delta <= cap - used], used + delta - delta == used)

# Message lengths, in bytes. The reader budget includes the line ending.
core = "src/Networking/RelayCoreProcess.cs"
tx = number(core, r"GetByteCount\(json\) > (\d+)")
rx = number("native/relay-core/src/control.rs", r"line.len\(\) > (\d+)")
assert r'StandardInput.NewLine = "\n"' in (ROOT / core).read_text(encoding="utf-8")
n, domain, byte, payload = z.Ints("n domain byte payload")
check("C1 Windows CRLF before correction", [between(n, 0, tx)], n + 2 <= rx, witness=True)
check("C2 UTF-8 without BOM and single LF", [between(n, 0, tx)], n + 1 <= rx)
frame = number("src/Networking/UdpTunnel.cs", r"MaxFrame = (\d+)")
assert frame == number("native/vm-agent/src/packet.rs", r"MAX_FRAME: usize = (\d+)")
end = z.Int("addressEnd")
udp = [between(domain, 1, 255), z.Or(end == 8, end == 20, end == 5 + domain),
       between(payload, 0, 65507), n == end + 2 + payload]
check("U1 datagram plus opcode and ID fits either reader", udp, between(n + 5, 5, frame))
check("U2 address slice contains both port bytes", udp, z.And(end - 1 > 0, 3 + end - 1 <= n))
check("U3 printable domain byte parity", [between(byte, 0, 255)],
      between(byte, 33, 126) == z.And(byte < 128, byte > 32, byte != 127))
check("U4 former length-only domain guard", [byte == 32, domain == 1], between(byte, 33, 126), witness=True)
sessions = number("native/vm-agent/src/relay.rs", r"sessions.len\(\) == (\d+)")
live, stale = z.Ints("live stale")
check("U5 insertion on a miss, after sweep if full",
      [between(n, 0, sessions), between(stale, 0, n), live == z.If(n == sessions, n - stale, n), live < sessions],
      between(live + 1, 1, sessions))

size = number(server, r"byte\[\] buffer = new byte\[(\d+)\]")
old, read, start, index = z.Ints("old read start index")
scan = z.If(old < 3, 0, old - 3)
chunk = [between(old, 0, size - 1), between(read, 1, size - old)]
check("H1 any newly completed delimiter is scanned", chunk + [start >= 0, start + 4 > old, start + 4 <= old + read],
      between(start, scan, old + read - 4))
check("H2 exact compacted suffix indices", chunk + [between(start, 0, old + read - 4),
      between(index, 0, old + read - start - 5)], between(index + start + 4, start + 4, old + read - 1))
check("H3 progress or EOF, request memory bound", chunk, between(old + read, old + 1, size))

# Abstract sequence indices. Every Add increments revision, Clear increments it too.
window = number("src/Diagnostics/LogJournal.cs", r"Limit = (\d+)")
a, b, x, pos = z.Ints("a b x pos")
keep = b - x
drop = a - keep
rolling = [between(a, 0, window), x >= 1, b == z.If(a + x > window, window, a + x), keep > 0]
check("L1 discard prefix and retain exactly the overlap", rolling, z.And(between(drop, 0, a), a - drop + x == b))
check("L2 retained source index", rolling + [between(pos, 0, keep - 1)],
      z.And(between(drop + pos, 0, a - 1), drop + pos == a + x - b + pos))
check("L3 appended source index", rolling + [between(pos, keep, b - 1)], pos - keep == (a + x - b + pos) - a)
check("L4 intervening clear forces full reload", [x >= 1, between(b, 0, window), b < x],
      b - z.If(x > window, window, x) <= 0)

# One canonical key. A line occurs at most once in its set of source indices.
count, owner, editing, line = z.Ints("count owner editing line")
state = [count >= 0, editing >= -1, owner == z.If(count == 0, -1, z.If(count == 1, line, -2)), line >= 0]
check("R1 reject iff another row owns this key", state, z.And(count > 0, owner != editing) ==
      z.Or(count >= 2, z.And(count == 1, line != editing)))
check("R2 append maintains owner encoding", state + [index >= 0],
      z.If(count > 0, -2, index) == z.If(count + 1 >= 2, -2, index))

day = 864000000000
s, e, t = z.Ints("start end time")
valid = [between(s, 0, day - 1), between(e, 0, day - 1), between(t, 0, day - 1), s != e]
active = z.If(e < s, z.Or(t >= s, t < e), z.And(t >= s, t < e))
check("S1 half-open daily interval equals modular duration", valid, active == ((t - s) % day < (e - s) % day))
check("S2 prior day exactly for active after-midnight tail", valid + [active], z.And(e < s, t < e) == (t < s))
check("S3 former minimum date predecessor", valid + [e < s, t < e, n == 0, s == 22 * day // 24, e == 2 * day // 24], n - 1 >= 0, witness=True)
check("S4 start included and end excluded", valid + [z.Or(t == s, t == e)], active == (t == s))

# A fast UDP probe followed by a slow TCP completion can age the UDP
# timestamp before the next round even starts. No general timing guarantee.
timing = "src/Networking/RelayHealthTiming.cs"
period = 1000 * number(timing, r"PollInterval = TimeSpan.FromSeconds\((\d+)\)")
probe = 1000 * number(timing, r"ProbeTimeout = TimeSpan.FromSeconds\((\d+)\)")
control = probe + 1000 * number(timing, r"ControlProbeTimeout = ProbeTimeout \+ TimeSpan.FromSeconds\((\d+)\)")
ttl = control + period + 1000 * number(timing, r"Lease = ControlProbeTimeout \+ PollInterval \+ TimeSpan.FromSeconds\((\d+)\)")
poll, tcp, udp_time, lease = z.Ints("poll_ms previous_tcp_ms next_udp_ms lease_ms")
check("T1 single poll and control probe fit the nominal lease",
      [poll == period, between(tcp, 0, control), lease == ttl], poll + tcp < lease)
check("T2 UDP lease never expires between successful probes",
      [poll == period, between(tcp, 10, control - 1), between(udp_time, 1, probe - 1), lease == ttl],
      tcp - 10 + poll + udp_time < lease, witness=True)

# The scratch buffer is borrowed only for one poll, not across await points.
header, capacity_before, pos = z.Ints("header capacity_before pos")
max_body = number("native/vm-agent/src/relay.rs", r"payload\[\.\.(\d+)\]")
check("E1 IPv4 and IPv6 replies fit scratch and framed output",
      [z.Or(header == 10, header == 22), between(payload, 0, max_body)],
      z.And(header + max_body <= frame, header + payload + 5 <= frame))
larger = z.If(n > capacity_before * 2, n, capacity_before * 2)
capacity_after = z.If(n <= capacity_before, capacity_before, z.If(larger < frame, larger, frame))
check("E2 bounded host scratch growth covers the incoming frame",
      [between(capacity_before, 1, frame), between(n, 5, frame)], between(capacity_after, n, frame))
check("E3 a queued reply only copies bytes overwritten by this read",
      [between(n, 5, frame), between(pos, 0, n - 6)], between(pos + 5, 5, n - 1))

# TUN policy emission. Prefix bits are numbered from the most significant bit.
width, prefix, octet, bit = z.Ints("width prefix octet bit")
cidr = [z.Or(width == 32, width == 128), between(prefix, 0, width),
        octet >= 0, octet * 8 < width, between(bit, 0, 7)]
remaining = octet * 8 + 8 - prefix
shift = z.If(remaining < 0, 0, z.If(remaining > 8, 8, remaining))
check("D1 byte mask retains exactly the network prefix", cidr,
      (7 - bit >= shift) == (octet * 8 + bit < prefix))
domains, ips = z.Ints("domain_count ip_count")
emit = z.Or(domains > 0, ips > 0)
check("D2 no empty route_address reaches the engine",
      [domains >= 0, ips >= 0, emit], z.Or(ips > 0, z.If(domains > 0, 2, 0) > 0))
udp_enabled, udp_ready, tcp_ready, selected = z.Bools("udp_enabled udp_ready tcp_ready selected")
check("D3 an unavailable UDP path cannot become a selected VM outbound",
      [z.Or(z.Not(udp_ready), z.Not(udp_enabled))],
      z.Not(z.And(tcp_ready, selected, udp_enabled, udp_ready)))

print(f"{proofs} model proofs, {witnesses} counterexamples")
