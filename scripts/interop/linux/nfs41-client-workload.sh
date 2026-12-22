#!/bin/sh
# OpenNFS NFSv4.1 (and NFSv4.2) Linux kernel client workload.
#
# Mounts SERVER:EXPORT with vers=4.1 (or OPENNFS_NFS_VERS, for example 4.2) and exercises ordinary file work;
# with vers=4.2 it also runs fallocate, SEEK_DATA/SEEK_HOLE and copy_file_range (ALLOCATE, SEEK, COPY). Prints one
# "STEP <name> OK" line per step and exits non-zero with "STEP <name> FAILED: <reason>"
# on the first failure. Runs inside the OpenNFS Linux NFS client image in a
# privileged container (needs python3, sha256sum, tar).
#
# Usage: nfs41-client-workload.sh <server-host> <port> [export-path] [file-count]
# Environment overrides: OPENNFS_SERVER_HOST, OPENNFS_SERVER_PORT, OPENNFS_EXPORT_PATH,
# OPENNFS_FILE_COUNT (default 3000), OPENNFS_MOUNT_POINT (default /mnt/opennfs41),
# OPENNFS_MOUNT_OPTIONS (extra options appended to the mount option list), OPENNFS_NFS_VERS (default 4.1).

set -u

SERVER_HOST="${1:-${OPENNFS_SERVER_HOST:-}}"
SERVER_PORT="${2:-${OPENNFS_SERVER_PORT:-2049}}"
EXPORT_PATH="${3:-${OPENNFS_EXPORT_PATH:-/}}"
FILE_COUNT="${4:-${OPENNFS_FILE_COUNT:-3000}}"
MNT="${OPENNFS_MOUNT_POINT:-/mnt/opennfs41}"
EXTRA_OPTIONS="${OPENNFS_MOUNT_OPTIONS:-}"
VERS="${OPENNFS_NFS_VERS:-4.1}"
CURRENT_STEP="setup"
MOUNTED=0

if [ -z "$SERVER_HOST" ]; then
    echo "usage: $0 <server-host> <port> [export-path] [file-count]" >&2
    exit 2
fi

fail() {
    echo "STEP $CURRENT_STEP FAILED: $*"
    exit 1
}

ok() {
    echo "STEP $CURRENT_STEP OK"
}

step() {
    CURRENT_STEP="$1"
}

cleanup() {
    if [ "$MOUNTED" = "1" ]; then
        rm -rf "$WORK" >/dev/null 2>&1 || true
        umount -f "$MNT" >/dev/null 2>&1 || umount -l "$MNT" >/dev/null 2>&1 || true
    fi
}
trap cleanup EXIT

step mount
mkdir -p "$MNT" || fail "cannot create mount point $MNT"
OPTIONS="vers=$VERS,proto=tcp,port=$SERVER_PORT,soft,timeo=50,retrans=2"
if [ -n "$EXTRA_OPTIONS" ]; then
    OPTIONS="$OPTIONS,$EXTRA_OPTIONS"
fi
mount -t nfs4 -o "$OPTIONS" "$SERVER_HOST:$EXPORT_PATH" "$MNT" || fail "mount -t nfs4 -o $OPTIONS $SERVER_HOST:$EXPORT_PATH failed"
MOUNTED=1
grep " $MNT " /proc/mounts | grep -q "vers=$VERS" || fail "mount is not NFS vers=$VERS: $(grep " $MNT " /proc/mounts)"
ok

WORK="$MNT/onfs-v41-work-$$"

step mkdir
mkdir "$WORK" || fail "mkdir $WORK"
[ -d "$WORK" ] || fail "directory not visible after mkdir"
ok

step create-write-read
printf 'hello from the NFSv4.1 workload\n' > "$WORK/a.txt" || fail "write a.txt"
head -c 200000 /dev/urandom > /tmp/big.bin || fail "generate local data"
cp /tmp/big.bin "$WORK/big.bin" || fail "copy big.bin"
sync -f "$WORK" || fail "syncfs on the mount"
[ "$(cat "$WORK/a.txt")" = "hello from the NFSv4.1 workload" ] || fail "a.txt content mismatch"
cmp /tmp/big.bin "$WORK/big.bin" || fail "big.bin content mismatch"
printf 'appended\n' >> "$WORK/a.txt" || fail "append"
[ "$(tail -n 1 "$WORK/a.txt")" = "appended" ] || fail "append content mismatch"
ok

step rename
mv "$WORK/a.txt" "$WORK/renamed.txt" || fail "mv"
[ ! -e "$WORK/a.txt" ] || fail "old name still exists"
[ "$(head -n 1 "$WORK/renamed.txt")" = "hello from the NFSv4.1 workload" ] || fail "renamed content mismatch"
printf 'other\n' > "$WORK/other.txt" || fail "write other.txt"
mv -f "$WORK/other.txt" "$WORK/renamed.txt" || fail "rename over existing"
[ "$(cat "$WORK/renamed.txt")" = "other" ] || fail "rename-over content mismatch"
mkdir "$WORK/subdir" || fail "mkdir subdir"
mv "$WORK/renamed.txt" "$WORK/subdir/moved.txt" || fail "cross-directory rename"
[ -f "$WORK/subdir/moved.txt" ] || fail "cross-directory rename target missing"
ok

step hardlink
printf 'linked\n' > "$WORK/link-src.txt" || fail "write link-src"
ln "$WORK/link-src.txt" "$WORK/link-dst.txt" || fail "ln"
[ "$(stat -c %h "$WORK/link-src.txt")" = "2" ] || fail "link count is $(stat -c %h "$WORK/link-src.txt"), expected 2"
[ "$(stat -c %i "$WORK/link-src.txt")" = "$(stat -c %i "$WORK/link-dst.txt")" ] || fail "inode numbers differ"
printf 'through-link\n' >> "$WORK/link-dst.txt" || fail "write through link"
[ "$(tail -n 1 "$WORK/link-src.txt")" = "through-link" ] || fail "write through link not visible"
rm "$WORK/link-dst.txt" || fail "rm link"
[ "$(stat -c %h "$WORK/link-src.txt")" = "1" ] || fail "link count after unlink is $(stat -c %h "$WORK/link-src.txt")"
ok

step symlink
ln -s link-src.txt "$WORK/sym" || fail "ln -s"
[ "$(readlink "$WORK/sym")" = "link-src.txt" ] || fail "readlink returned '$(readlink "$WORK/sym")'"
[ -L "$WORK/sym" ] || fail "not a symlink"
[ "$(head -n 1 "$WORK/sym")" = "linked" ] || fail "read through symlink"
ok

step chmod
chmod 0640 "$WORK/link-src.txt" || fail "chmod 0640"
[ "$(stat -c %a "$WORK/link-src.txt")" = "640" ] || fail "mode is $(stat -c %a "$WORK/link-src.txt"), expected 640"
chmod 0755 "$WORK/subdir" || fail "chmod dir"
[ "$(stat -c %a "$WORK/subdir")" = "755" ] || fail "dir mode is $(stat -c %a "$WORK/subdir"), expected 755"
ok

step truncate
printf '0123456789' > "$WORK/t.bin" || fail "write t.bin"
truncate -s 4 "$WORK/t.bin" || fail "truncate shrink"
[ "$(stat -c %s "$WORK/t.bin")" = "4" ] || fail "size after shrink is $(stat -c %s "$WORK/t.bin")"
[ "$(cat "$WORK/t.bin")" = "0123" ] || fail "content after shrink"
truncate -s 8192 "$WORK/t.bin" || fail "truncate grow"
[ "$(stat -c %s "$WORK/t.bin")" = "8192" ] || fail "size after grow is $(stat -c %s "$WORK/t.bin")"
python3 - "$WORK/t.bin" <<'PY' || fail "content after grow"
import sys
data = open(sys.argv[1], "rb").read()
if data[:4] != b"0123" or data[4:] != b"\0" * (8192 - 4):
    sys.exit("grown region is not zero-filled")
PY
: > "$WORK/t.bin" || fail "truncate to zero via O_TRUNC"
[ "$(stat -c %s "$WORK/t.bin")" = "0" ] || fail "size after O_TRUNC"
ok

step flock
python3 - "$WORK/flock.bin" <<'PY' || fail "flock semantics"
import fcntl, os, subprocess, sys
path = sys.argv[1]
open(path, "wb").close()

def try_other(mode):
    code = (
        "import fcntl,sys\n"
        "f=open(sys.argv[1],'r+b')\n"
        "try:\n"
        "    fcntl.flock(f, %s | fcntl.LOCK_NB)\n"
        "except OSError:\n"
        "    sys.exit(1)\n"
        "sys.exit(0)\n" % mode)
    return subprocess.call([sys.executable, "-c", code, path])

# Linux emulates flock on NFS with whole-file byte-range locks, so an exclusive flock
# needs a descriptor open for writing.
f = open(path, "r+b")
fcntl.flock(f, fcntl.LOCK_EX)
if try_other("fcntl.LOCK_EX") == 0:
    sys.exit("conflicting exclusive flock from another process succeeded")
if try_other("fcntl.LOCK_SH") == 0:
    sys.exit("shared flock succeeded against an exclusive one")
fcntl.flock(f, fcntl.LOCK_UN)
if try_other("fcntl.LOCK_EX") != 0:
    sys.exit("exclusive flock failed after unlock")
fcntl.flock(f, fcntl.LOCK_SH)
if try_other("fcntl.LOCK_SH") != 0:
    sys.exit("second shared flock failed")
if try_other("fcntl.LOCK_EX") == 0:
    sys.exit("exclusive flock succeeded against a shared one")
fcntl.flock(f, fcntl.LOCK_UN)
f.close()
PY
ok

step fcntl
python3 - "$WORK/fcntl.bin" <<'PY' || fail "fcntl byte-range semantics"
import fcntl, os, subprocess, sys
path = sys.argv[1]
with open(path, "wb") as w:
    w.write(b"x" * 4096)

def try_other(kind, length, start):
    code = (
        "import fcntl,sys,errno\n"
        "f=open(sys.argv[1],'r+b')\n"
        "try:\n"
        "    fcntl.lockf(f, %s | fcntl.LOCK_NB, %d, %d)\n"
        "except OSError as e:\n"
        "    sys.exit(1 if e.errno in (errno.EAGAIN, errno.EACCES) else 2)\n"
        "sys.exit(0)\n" % (kind, length, start))
    return subprocess.call([sys.executable, "-c", code, path])

f = open(path, "r+b")
fcntl.lockf(f, fcntl.LOCK_EX, 100, 0)
rc = try_other("fcntl.LOCK_EX", 10, 50)
if rc != 1:
    sys.exit("overlapping write lock from another process returned %d, expected EAGAIN/EACCES" % rc)
rc = try_other("fcntl.LOCK_SH", 10, 50)
if rc != 1:
    sys.exit("overlapping read lock against write lock returned %d" % rc)
rc = try_other("fcntl.LOCK_EX", 100, 200)
if rc != 0:
    sys.exit("non-overlapping write lock returned %d, expected success" % rc)
fcntl.lockf(f, fcntl.LOCK_UN, 100, 0)
rc = try_other("fcntl.LOCK_EX", 10, 50)
if rc != 0:
    sys.exit("write lock after unlock returned %d" % rc)
fcntl.lockf(f, fcntl.LOCK_SH, 0, 0)
rc = try_other("fcntl.LOCK_SH", 10, 50)
if rc != 0:
    sys.exit("shared lock against shared whole-file lock returned %d" % rc)
rc = try_other("fcntl.LOCK_EX", 1, 4000)
if rc != 1:
    sys.exit("write lock against shared whole-file lock returned %d" % rc)
fcntl.lockf(f, fcntl.LOCK_UN, 0, 0)
f.close()
PY
ok

step o-excl
python3 - "$WORK/excl.bin" <<'PY' || fail "O_EXCL semantics"
import errno, os, sys
path = sys.argv[1]
fd = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
os.write(fd, b"exclusive")
os.close(fd)
try:
    os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
except OSError as e:
    if e.errno != errno.EEXIST:
        sys.exit("second O_EXCL failed with errno %d, expected EEXIST" % e.errno)
else:
    sys.exit("second O_EXCL create succeeded")
if open(path, "rb").read() != b"exclusive":
    sys.exit("O_EXCL file content mismatch")
mode = os.stat(path).st_mode & 0o777
if mode != 0o600:
    sys.exit("O_EXCL file mode is %o, expected 600" % mode)
PY
ok

step tar
SRC=/tmp/onfs-tree
rm -rf "$SRC" && mkdir -p "$SRC" || fail "local tree"
python3 - "$SRC" "$FILE_COUNT" <<'PY' || fail "generate local tree"
import os, sys
root, count = sys.argv[1], int(sys.argv[2])
for i in range(count):
    d = os.path.join(root, "d%02d" % (i % 40), "e%d" % (i % 7))
    os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, "f%05d.txt" % i), "wb") as f:
        f.write(("file %d\n" % i).encode() * (1 + i % 13))
PY
(cd "$SRC" && find . -type f | sort | xargs sha256sum > /tmp/onfs-tree.sha256) || fail "checksum local tree"
(cd "$SRC" && tar -cf /tmp/onfs-tree.tar .) || fail "create tarball"
mkdir "$WORK/tree" || fail "mkdir tree"
tar -xf /tmp/onfs-tree.tar -C "$WORK/tree" || fail "tar extract onto mount"
sync -f "$WORK" || fail "syncfs on the mount"
(cd "$WORK/tree" && sha256sum -c --quiet /tmp/onfs-tree.sha256) || fail "checksums differ after extract"
COUNT=$(find "$WORK/tree" -type f | wc -l | tr -d ' ')
[ "$COUNT" = "$FILE_COUNT" ] || fail "found $COUNT files, expected $FILE_COUNT"
ok

if [ "$VERS" = "4.2" ]; then
step nfs42
python3 - "$WORK" <<'PY' || fail "NFSv4.2 fallocate, SEEK_DATA/SEEK_HOLE and copy_file_range"
import os, sys
work = sys.argv[1]
src = os.path.join(work, "v42-src.bin")
dst = os.path.join(work, "v42-dst.bin")
data = os.urandom(65536)
with open(src, "wb") as f:
    f.write(data)
fd = os.open(src, os.O_RDWR)
try:
    # RFC 7862 15.1: fallocate past the end extends the file (ALLOCATE).
    os.posix_fallocate(fd, 0, 131072)
    if os.fstat(fd).st_size != 131072:
        sys.exit("size after fallocate is %d, expected 131072" % os.fstat(fd).st_size)
    # RFC 7862 15.11: SEEK for data at 0 finds 0; for a hole finds the end (no holes are reported).
    if os.lseek(fd, 0, os.SEEK_DATA) != 0:
        sys.exit("SEEK_DATA from 0 did not return 0")
    hole = os.lseek(fd, 0, os.SEEK_HOLE)
    if hole <= 0 or hole > 131072:
        sys.exit("SEEK_HOLE returned %d" % hole)
finally:
    os.close(fd)
with open(dst, "wb"):
    pass
s = os.open(src, os.O_RDONLY)
d = os.open(dst, os.O_WRONLY)
try:
    # RFC 7862 15.2: copy_file_range between files of one NFSv4.2 server is a server-side COPY.
    copied = 0
    while copied < len(data):
        n = os.copy_file_range(s, d, len(data) - copied, copied, copied)
        if n <= 0:
            sys.exit("copy_file_range returned %d at %d" % (n, copied))
        copied += n
finally:
    os.close(s)
    os.close(d)
with open(dst, "rb") as f:
    if f.read() != data:
        sys.exit("copy_file_range destination differs from the source")
PY
ok
fi

step remove
rm -rf "$WORK" || fail "rm -rf"
[ ! -e "$WORK" ] || fail "work directory still exists"
ok

step umount
MOUNTED=0
umount "$MNT" || fail "umount"
ok

echo "ALL STEPS OK"
