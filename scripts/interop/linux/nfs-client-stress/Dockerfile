# Linux kernel NFS client image with the xfstests fsx and fsstress exercisers, used by the HardeningStress suites
# (src/Test.Shared/HardeningStress*.cs). The container is run privileged and mounts the OpenNFS server with the
# kernel client (mount.nfs from nfs-common); fsx and fsstress are built from a pinned xfstests release.
FROM debian:bookworm-slim

ARG XFSTESTS_TAG=v2026.12.07

RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        autoconf automake bash build-essential ca-certificates coreutils git libacl1-dev libaio-dev libattr1-dev \
        libgdbm-dev libtool make netbase nfs-common pkg-config procps psmisc python3 uuid-dev xfsprogs xfslibs-dev \
    && git clone --depth 1 --branch "${XFSTESTS_TAG}" https://git.kernel.org/pub/scm/fs/xfs/xfstests-dev.git /src/xfstests \
    && cd /src/xfstests \
    && make configure \
    && ./configure \
    && make -C lib \
    && make -C ltp fsx fsstress \
    && install -m 0755 ltp/fsx /usr/local/bin/fsx \
    && install -m 0755 ltp/fsstress /usr/local/bin/fsstress \
    && cd / \
    && rm -rf /src \
    && apt-get purge -y --auto-remove autoconf automake build-essential git libtool make pkg-config \
    && rm -rf /var/lib/apt/lists/*

ENTRYPOINT ["/bin/bash", "-lc"]
CMD ["fsx 2>&1 | head -1; fsstress 2>&1 | head -1"]
