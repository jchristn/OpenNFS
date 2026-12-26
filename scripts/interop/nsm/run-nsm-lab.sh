#!/bin/sh
# Proves with Linux kernel NFSv3 clients that locks survive the death of a server process: two clients mount a floating
# address, one holds a lock, the server is killed, and another process, in another container, begins a grace period, takes the
# address, and sends SM_NOTIFY. Prints "NSM <case> PASS" or "NSM <case> FAIL <reason>" for each case.
#
# Cases:
#   takeover      the survivor has the address when it notifies; the holder reclaims, the other client is refused
#   early-notify  the survivor notifies from its own address, 10 seconds before the floating address moves to it
#   no-notify     the control: without SM_NOTIFY both clients end up holding the same lock
#   client-reboot sm-notify on the holder makes the server release its locks
#
# Usage: run-nsm-lab.sh [cases]
# Environment: NSM_LAB_PREFIX, the prefix of every container, network, volume and image (default onfs-nsm).
#              NSM_LAB_SUBNET, the first three octets of the /24 network the lab creates (default 198.18.231).
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
PREFIX="${NSM_LAB_PREFIX:-onfs-nsm}"
CASES="${1:-takeover early-notify no-notify client-reboot}"
IMAGE="$PREFIX-image"
NET="$PREFIX-net"
VOLUME="$PREFIX-data"
SUBNET="${NSM_LAB_SUBNET:-198.18.231}"
VIP=$SUBNET.50
GRACE=40
SERVER_DIR=$(mktemp -d)
RESULT=0

cleanup() {
    # The clients first, while a server still answers: a kernel client that waits for its server on a hard mount keeps the
    # container from being removed.
    for c in c1 c2; do
        docker exec "$PREFIX-$c" sh -c 'pkill -9 python3; sleep 1; timeout 20 umount /mnt/nfs' >/dev/null 2>&1
    done
    docker rm -f "$PREFIX-c1" "$PREFIX-c2" >/dev/null 2>&1
    docker rm -f "$PREFIX-node1" "$PREFIX-node2" >/dev/null 2>&1
    docker volume rm "$VOLUME" >/dev/null 2>&1
    docker network rm "$NET" >/dev/null 2>&1
}

finish() {
    cleanup
    rm -rf "$SERVER_DIR"
}
trap finish EXIT INT TERM

pass() { echo "NSM $1 PASS"; }
fail() { echo "NSM $1 FAIL $2"; RESULT=1; docker logs "$PREFIX-node2" 2>&1 | tail -20; docker logs "$PREFIX-node1" 2>&1 | tail -20; }

node() { # node <n>: an idle server container
    docker run -d --name "$PREFIX-node$1" --network "$NET" --ip "$SUBNET.1$1" --cap-add NET_ADMIN \
        -v "$SERVER_DIR:/lab:ro" -v "$VOLUME:/data" "$IMAGE" \
        sh -c 'mkdir -p /data/state /data/export; chmod 777 /data/export; while [ ! -f /tmp/go ]; do sleep 0.2; done; exec sh /tmp/go' >/dev/null
}

serve() { # serve <n> <server arguments>
    n="$1"; shift
    docker exec "$PREFIX-node$n" sh -c "echo 'exec dotnet /lab/nsm-lab-server.dll node$n /data/state /data/export $*' > /tmp/x && mv /tmp/x /tmp/go"
}

take_address() {
    docker exec "$PREFIX-node$1" sh -c "ip addr add $VIP/24 dev eth0 && arping -q -U -c 2 -I eth0 $VIP"
}

client() {
    docker run -d --name "$PREFIX-c$1" --hostname "nsm-client$1" --network "$NET" --ip "$SUBNET.2$1" --privileged "$IMAGE" \
        sh -c 'rpcbind -w; rpc.statd --no-notify; mkdir -p /mnt/nfs; exec sleep infinity' >/dev/null
}

wait_log() { # wait_log <container> <text> <seconds>
    i=0
    while ! docker logs "$PREFIX-$1" 2>&1 | grep -q "$2"; do
        i=$((i + 1)); [ $i -gt "$3" ] && return 1
        sleep 1
    done
}

mount_client() {
    docker exec "$PREFIX-c$1" timeout 60 mount -t nfs -o vers=3,proto=tcp,hard,noac "$VIP:/" /mnt/nfs
}

setup() {
    cleanup
    docker network create --subnet "$SUBNET.0/24" "$NET" >/dev/null
    docker volume create "$VOLUME" >/dev/null
    node 1; node 2; client 1; client 2
    take_address 1
    serve 1
    wait_log node1 "started node1" 30 || return 1
    mount_client 1 && mount_client 2 || return 1
    docker exec -d "$PREFIX-c1" python3 /opt/nsm/locker.py hold /mnt/nfs/file /tmp/held
    i=0
    while ! docker exec "$PREFIX-c1" test -f /tmp/held; do i=$((i + 1)); [ $i -gt 60 ] && return 1; sleep 1; done
    before=$(try 2)
    case "$before" in REFUSED*) ;; *) echo "before the failure: $before"; return 1 ;; esac
}

try() { docker exec "$PREFIX-c$1" timeout 150 python3 /opt/nsm/locker.py try /mnt/nfs/file 2>&1 | tail -1; }

docker build -q -t "$IMAGE" "$HERE" >/dev/null || exit 1
dotnet publish "$HERE/server" -c Release -o "$SERVER_DIR" >/dev/null || exit 1

for name in $CASES; do
    if ! setup; then fail "$name" "setup"; continue; fi
    case "$name" in
    takeover | early-notify | no-notify)
        docker kill "$PREFIX-node1" >/dev/null
        case "$name" in
        takeover) take_address 2; serve 2 --takeover node1 $GRACE ;;
        no-notify) take_address 2; serve 2 --takeover node1 $GRACE --no-notify ;;
        early-notify) serve 2 --takeover node1 $GRACE; wait_log node2 "notified" 60; sleep 10; take_address 2 ;;
        esac
        wait_log node2 "started node2" 30 || { fail "$name" "the survivor did not start"; continue; }

        # The client waits while the server answers with the grace period, and then gets the final answer.
        after=$(try 2)
        docker logs "$PREFIX-node2" 2>&1 | grep LAB | sed 's/^/    /'
        echo "    other client after the takeover: $after"
        case "$name:$after" in
        no-notify:GRANTED*) pass "$name" ;;
        no-notify:*) fail "$name" "the control was expected to lose the lock: $after" ;;
        *:REFUSED*) pass "$name" ;;
        *) fail "$name" "the holder did not get its lock back: $after" ;;
        esac
        ;;
    client-reboot)
        docker exec "$PREFIX-c1" sm-notify -f
        sleep 5
        after=$(try 2)
        docker logs "$PREFIX-node1" 2>&1 | grep LAB | sed 's/^/    /'
        echo "    other client after sm-notify: $after"
        case "$after" in GRANTED*) pass "$name" ;; *) fail "$name" "the locks of the restarted client stayed: $after" ;; esac
        ;;
    esac
done
exit $RESULT
