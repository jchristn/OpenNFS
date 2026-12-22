#!/bin/sh
# Runs the Connectathon (cthon04) basic, general, special and lock tests over a Linux kernel NFS mount and prints one
# result line per test:
#   CTHON <subset>/<test> PASS
#   CTHON <subset>/<test> FAIL <exit code>
# followed by "CTHON MOUNT OK" or "CTHON MOUNT FAIL <exit code>" before the tests, and "CTHON DONE" at the end.
# Each test runs on its own (unlike cthon04's runtests, which stops a subset at the first failure), in the order of
# cthon04's runtests scripts, so the result lists every failing test.
#
# Usage: run-cthon04.sh <server> <remote-path> <mount-options> [subsets]
#   subsets: space-separated list of basic, general, special, lock (default: all four).
set -u
exec 2>&1

SERVER="$1"
REMOTE="$2"
OPTIONS="$3"
SUBSETS="${4:-basic general special lock}"
MNT=/mnt/onfs-cthon
ROOT=/opt/cthon04
STEP_TIMEOUT="${CTHON_STEP_TIMEOUT:-600}"

mkdir -p "$MNT"
if mount -t nfs -o "$OPTIONS" "$SERVER:$REMOTE" "$MNT" 2>/tmp/mount.err; then
    echo "CTHON MOUNT OK"
else
    rc=$?
    echo "CTHON MOUNT FAIL $rc"
    cat /tmp/mount.err
    echo "CTHON DONE"
    exit 0
fi

TESTDIR="$MNT/cthon.$$"
export NFSTESTDIR="$TESTDIR"
export MNTOPTIONS="$OPTIONS"
export PATH="/bin:/usr/bin:/sbin:/usr/sbin:."
export CC=gcc
export CFLAGS="-DLINUX -DHAVE_SOCKLEN_T -DGLIBC=22 -DMMAP -DSTDARG $(pkg-config --cflags libtirpc)"
export LIBS="$(pkg-config --libs libtirpc)"

# copy_tree <subset> <source>: copies a cthon04 subset into $TESTDIR with its own "make copy" (a step of its own,
# <subset>/copy). If that fails, the files are copied with cat and chmod instead, so the subset's tests still run.
copy_tree() {
    subset="$1"; source="$2"
    cd "$source"
    step "$subset" copy make -s copy DESTDIR="$TESTDIR"
    if [ $rc -ne 0 ]; then
        for f in *; do
            [ -f "$f" ] || continue
            cat "$f" > "$TESTDIR/$f" && chmod "$(stat -c %a "$f")" "$TESTDIR/$f"
        done
    fi
    cd "$TESTDIR"
}

# step <subset> <name> <command...>: runs one test in the current directory and prints its result line.
step() {
    subset="$1"; name="$2"; shift 2
    echo "---- $subset/$name: $*"
    timeout "$STEP_TIMEOUT" "$@"
    rc=$?
    if [ $rc -eq 0 ]; then
        echo "CTHON $subset/$name PASS"
    else
        echo "CTHON $subset/$name FAIL $rc"
    fi
}

fresh_dir() {
    # Leave the old test directory first, as cthon04's runtests does (it runs from the suite tree).
    cd /
    rm -rf "$TESTDIR"
    mkdir -p "$TESTDIR"
}

for subset in $SUBSETS; do
    case "$subset" in
    basic)
        fresh_dir
        cd "$ROOT/basic"
        for t in test1 test2 test3 test4 test5 test6 test7 test8 test9; do
            step basic "$t" "./$t" -f
        done
        ;;
    general)
        fresh_dir
        copy_tree general "$ROOT/general"
        # The general tests (compile, nroff, tbl, large file shell work) run as one unit, as cthon04 runs them;
        # runtests run from the test directory builds and runs runtests.wrk there.
        step general all sh runtests -f
        ;;
    special)
        fresh_dir
        copy_tree special "$ROOT/special"
        umask 0
        step special op_unlk env TMPDIR= ./op_unlk
        step special op_ren env TMPDIR= ./op_ren
        step special op_chmod env TMPDIR= ./op_chmod
        step special dupreq ./dupreq 100 testfile
        step special excltest ./excltest
        step special negseek ./negseek testfile
        step special rename ./rename 100
        step special truncate ./truncate
        step special holey ./holey
        step special nfsidem ./nfsidem 50 testdir
        step special rewind ./rewind
        step special telldir ./telldir
        step special freesp ./freesp
        step special bigfile ./bigfile -s 30 bigfile.$$
        step special bigfile2 ./bigfile2 bigfile2.$$
        umask 022
        ;;
    lock)
        fresh_dir
        cd "$ROOT/lock"
        umask 0
        step lock tlocklfs ./tlocklfs "$TESTDIR"
        step lock tlock64 ./tlock64 "$TESTDIR"
        umask 022
        ;;
    esac
done

cd /
rm -rf "$TESTDIR"
umount -f "$MNT" 2>/dev/null || umount -l "$MNT" 2>/dev/null
echo "CTHON DONE"
