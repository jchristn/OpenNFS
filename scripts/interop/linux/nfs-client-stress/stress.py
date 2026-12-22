#!/usr/bin/env python3
# Workloads for the HardeningStress suites (src/Test.Shared/HardeningStress*.cs). Runs inside the
# onfs-hard-stress-client image against a directory on a Linux kernel NFS mount.
#
#   stress.py fsx       --dir D --seconds S --seed N
#   stress.py fsstress  --dir D --seconds S --seed N --procs P
#   stress.py shared    --dir D --client I --clients C --files F --rounds R --phase write|verify
#   stress.py integrity --dir D --seconds S --seed N --journal J --phase write|verify
#
# Every mode prints "RESULT OK ..." on success and "RESULT FAIL ..." (exit code 1) on a failure.
import argparse
import hashlib
import os
import struct
import subprocess
import sys
import time

SECTOR = 512
STRIPE_SECTORS = 24  # 12 KiB per client stripe: not page aligned on purpose
MAGIC = 0x4F4E4653  # "ONFS"


def fail(message):
    print("RESULT FAIL " + message, flush=True)
    sys.exit(1)


def run_logged(command, timeout):
    started = time.time()
    try:
        completed = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
    except subprocess.TimeoutExpired as expired:
        output = (expired.stdout or b"").decode("utf-8", "replace")
        return None, output, time.time() - started
    return completed.returncode, completed.stdout.decode("utf-8", "replace"), time.time() - started


def mode_fsx(args):
    os.makedirs(args.dir, exist_ok=True)
    deadline = time.time() + args.seconds
    runs = 0
    ops = 0
    while True:
        seed = args.seed + runs
        path = os.path.join(args.dir, "fsx-%d" % seed)
        # -N operations, -S seed, -q quiet. fsx disables operations the mount does not support (fallocate, punch hole,
        # zero range, collapse/insert range, copy_file_range, clone, dedupe) after probing for them, so the same command
        # covers NFSv3 through NFSv4.2. fsx exits non-zero after the first read that does not match its model.
        count = 4000
        code, output, elapsed = run_logged(["fsx", "-N", str(count), "-S", str(seed), "-q", "-l", "1048576", "-o", "131072", path], timeout=max(120, args.seconds * 4))
        runs += 1
        if code is None:
            fail("fsx seed=%d hung for %.0f s; output tail: %s" % (seed, elapsed, output[-4000:]))
        if code != 0 or "A-OK" not in output:
            fail("fsx seed=%d exit=%s; output tail: %s" % (seed, code, output[-6000:]))
        ops += count
        try:
            os.remove(path)
            for suffix in (".fsxlog", ".fsxgood", ".fsxops"):
                if os.path.exists(path + suffix):
                    os.remove(path + suffix)
        except OSError as error:
            fail("removing fsx file %s failed: %s" % (path, error))
        if time.time() >= deadline:
            break
    print("RESULT OK fsx runs=%d ops=%d" % (runs, ops), flush=True)


def mode_fsstress(args):
    os.makedirs(args.dir, exist_ok=True)
    deadline = time.time() + args.seconds
    runs = 0
    ops = 0
    while True:
        seed = args.seed + runs
        work = os.path.join(args.dir, "fsstress-%d" % seed)
        os.makedirs(work, exist_ok=True)
        count = 1500
        code, output, elapsed = run_logged(["fsstress", "-d", work, "-n", str(count), "-p", str(args.procs), "-s", str(seed)], timeout=max(180, args.seconds * 4))
        runs += 1
        if code is None:
            fail("fsstress seed=%d hung for %.0f s; output tail: %s" % (seed, elapsed, output[-4000:]))
        if code != 0:
            fail("fsstress seed=%d exit=%s; output tail: %s" % (seed, code, output[-6000:]))
        ops += count * args.procs
        code, output, elapsed = run_logged(["rm", "-rf", work], timeout=300)
        if code != 0:
            fail("rm -rf %s after fsstress seed=%d exit=%s: %s" % (work, seed, code, output[-4000:]))
        if time.time() >= deadline:
            break
    print("RESULT OK fsstress runs=%d ops=%d" % (runs, ops), flush=True)


def sector_bytes(file_index, client, round_number, sector):
    header = struct.pack("<IIIII", MAGIC, file_index, client, round_number, sector)
    body = hashlib.sha256(header).digest()
    return (header + body * ((SECTOR - len(header)) // len(body) + 1))[:SECTOR]


def stripe_bytes(file_index, client, round_number):
    return b"".join(sector_bytes(file_index, client, round_number, sector) for sector in range(STRIPE_SECTORS))


def check_sector(data, file_index, owner, max_round, where):
    if data == b"\0" * SECTOR:
        return -1
    magic, f, c, r, s = struct.unpack("<IIIII", data[:20])
    if magic != MAGIC or f != file_index or c != owner or r > max_round:
        fail("%s: sector header magic=%x file=%d client=%d round=%d sector=%d does not belong to file %d client %d"
             % (where, magic, f, c, r, s, file_index, owner))
    if data != sector_bytes(f, c, r, s):
        fail("%s: torn or corrupt sector (header file=%d client=%d round=%d sector=%d)" % (where, f, c, r, s))
    return r


def mode_shared(args):
    os.makedirs(args.dir, exist_ok=True)
    stripe = STRIPE_SECTORS * SECTOR
    if args.phase == "write":
        checks = 0
        for round_number in range(args.rounds):
            for file_index in range(args.files):
                path = os.path.join(args.dir, "shared-%03d.dat" % file_index)
                fd = os.open(path, os.O_RDWR | os.O_CREAT, 0o666)
                try:
                    os.pwrite(fd, stripe_bytes(file_index, args.client, round_number), args.client * stripe)
                    os.fsync(fd)
                finally:
                    os.close(fd)
                # Read back a peer's stripe while the peers write: every sector must be a whole sector from that peer.
                peer = (args.client + 1 + round_number) % args.clients
                fd = os.open(path, os.O_RDONLY)
                try:
                    data = os.pread(fd, stripe, peer * stripe)
                finally:
                    os.close(fd)
                for sector in range(len(data) // SECTOR):
                    check_sector(data[sector * SECTOR:(sector + 1) * SECTOR], file_index, peer, args.rounds - 1,
                                 "client %d reading %s peer %d sector %d" % (args.client, path, peer, sector))
                    checks += 1
                # Our own stripe must read back exactly as written (close-to-open: we just closed and reopened).
                fd = os.open(path, os.O_RDONLY)
                try:
                    mine = os.pread(fd, stripe, args.client * stripe)
                finally:
                    os.close(fd)
                if mine != stripe_bytes(file_index, args.client, round_number):
                    fail("client %d: own stripe of %s round %d did not read back as written" % (args.client, path, round_number))
        print("RESULT OK shared-write client=%d rounds=%d files=%d sectorChecks=%d" % (args.client, args.rounds, args.files, checks), flush=True)
        return

    digests = []
    for file_index in range(args.files):
        path = os.path.join(args.dir, "shared-%03d.dat" % file_index)
        with open(path, "rb") as handle:
            data = handle.read()
        expected = b"".join(stripe_bytes(file_index, client, args.rounds - 1) for client in range(args.clients))
        if data != expected:
            first = next((i for i in range(min(len(data), len(expected))) if data[i] != expected[i]), min(len(data), len(expected)))
            fail("client %d: %s has %d bytes, expected %d; first difference at byte %d (client stripe %d)"
                 % (args.client, path, len(data), len(expected), first, first // stripe))
        digests.append(hashlib.sha256(data).hexdigest())
    print("RESULT OK shared-verify client=%d files=%d sha256=%s" % (args.client, args.files, hashlib.sha256("".join(digests).encode()).hexdigest()), flush=True)


def integrity_content(seed, file_index, generation, length):
    out = bytearray()
    counter = 0
    while len(out) < length:
        out += hashlib.sha256(struct.pack("<QQQQ", seed, file_index, generation, counter)).digest()
        counter += 1
    return bytes(out[:length])


def integrity_length(seed, file_index, generation):
    digest = hashlib.sha256(struct.pack("<QQQ", seed, file_index, generation)).digest()
    return 4096 + struct.unpack("<I", digest[:4])[0] % (768 * 1024)


def mode_integrity(args):
    os.makedirs(args.dir, exist_ok=True)
    if args.phase == "write":
        deadline = time.time() + args.seconds
        generations = {}
        committed = 0
        operations = 0
        stop_path = args.journal + ".stop"
        journal = open(args.journal, "a", buffering=1)
        file_count = 48
        index = 0
        while time.time() < deadline and not os.path.exists(stop_path):
            file_index = index % file_count
            generation = generations.get(file_index, -1) + 1
            length = integrity_length(args.seed, file_index, generation)
            data = integrity_content(args.seed, file_index, generation, length)
            path = os.path.join(args.dir, "integrity-%03d.dat" % file_index)
            fd = os.open(path, os.O_RDWR | os.O_CREAT | os.O_TRUNC, 0o666)
            try:
                offset = 0
                chunk = 65536
                while offset < length:
                    written = os.pwrite(fd, data[offset:offset + chunk], offset)
                    offset += written
                # Uncommitted (UNSTABLE) writes are in flight until here; fsync sends COMMIT.
                os.fsync(fd)
            finally:
                os.close(fd)
            generations[file_index] = generation
            # Only after fsync returned is the generation recorded as committed.
            journal.write("%d %d %d %s\n" % (file_index, generation, length, hashlib.sha256(data).hexdigest()))
            os.fsync(journal.fileno())
            committed += 1
            operations += 1
            index += 1
        journal.close()
        print("RESULT OK integrity-write committed=%d files=%d" % (committed, len(generations)), flush=True)
        return

    latest = {}
    with open(args.journal, "r") as journal:
        for line in journal:
            parts = line.split()
            if len(parts) == 4:
                latest[int(parts[0])] = (int(parts[1]), int(parts[2]), parts[3])
    for file_index, (generation, length, digest) in sorted(latest.items()):
        path = os.path.join(args.dir, "integrity-%03d.dat" % file_index)
        with open(path, "rb") as handle:
            data = handle.read()
        if len(data) != length or hashlib.sha256(data).hexdigest() != digest:
            fail("%s generation %d: read %d bytes sha256=%s, committed %d bytes sha256=%s"
                 % (path, generation, len(data), hashlib.sha256(data).hexdigest(), length, digest))
    print("RESULT OK integrity-verify files=%d" % len(latest), flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["fsx", "fsstress", "shared", "integrity"])
    parser.add_argument("--dir", required=True)
    parser.add_argument("--seconds", type=int, default=20)
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--procs", type=int, default=4)
    parser.add_argument("--client", type=int, default=0)
    parser.add_argument("--clients", type=int, default=1)
    parser.add_argument("--files", type=int, default=8)
    parser.add_argument("--rounds", type=int, default=10)
    parser.add_argument("--phase", choices=["write", "verify"], default="write")
    parser.add_argument("--journal", default="/tmp/onfs-integrity.journal")
    args = parser.parse_args()
    {"fsx": mode_fsx, "fsstress": mode_fsstress, "shared": mode_shared, "integrity": mode_integrity}[args.mode](args)


if __name__ == "__main__":
    main()
