#!/bin/sh
# Runs one NetApp nfstest program against an NFS server and prints one result line per nfstest test:
#   NFSTEST <program>/<test> PASS
#   NFSTEST <program>/<test> FAIL <first failed assertion>
# then "NFSTEST DONE". nfstest runs as an unprivileged user with password-less sudo, as its documentation requires
# (it mounts with sudo and expects ordinary permission checks for its own accesses). Mounts are soft with a 60 second
# timeout so a server that goes away fails the run instead of leaving the container in uninterruptible sleep.
#
# Usage: run-nfstest.sh <program> <server> <export> <nfsversion> <port> [extra nfstest options...]
set -u
exec 2>&1

PROGRAM="$1"; SERVER="$2"; EXPORT="$3"; VERSION="$4"; PORT="$5"
shift 5

if ! id nfstest >/dev/null 2>&1; then
    useradd -m -u 1000 nfstest
    echo 'nfstest ALL=(ALL) NOPASSWD: ALL' > /etc/sudoers.d/nfstest
fi
mkdir -p /mnt/t /tmp/nfstest-logs
chown nfstest /tmp/nfstest-logs

OUT=/tmp/nfstest-logs/output.txt
su nfstest -c "cd /tmp/nfstest-logs && PYTHONPATH=/opt/nfstest python3 /opt/nfstest/test/$PROGRAM --server '$SERVER' --export '$EXPORT' --nfsversion '$VERSION' --port '$PORT' --mtpoint /mnt/t --mtopts soft,timeo=600,retrans=2,rsize=65536,wsize=65536 --notty --tmpdir /tmp/nfstest-logs $*" > "$OUT" 2>&1
echo "nfstest exit code $?"
cat "$OUT"

# One line per test: a test passes when none of its assertions failed.
awk -v prog="$PROGRAM" '
    /TEST: Running test / {
        if (name != "") { print "NFSTEST " prog "/" name (failed ? " FAIL " first : " PASS") }
        name = $0; sub(/.*Running test .\047?/, "", name); sub(/\047.*/, "", name)
        failed = 0; first = ""
        next
    }
    /^ *FAIL: / && name != "" {
        if (!failed) { first = $0; sub(/^ *FAIL: */, "", first) }
        failed = 1
    }
    END { if (name != "") { print "NFSTEST " prog "/" name (failed ? " FAIL " first : " PASS") } }
' "$OUT"
echo "NFSTEST DONE"
