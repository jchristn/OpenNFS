# NetApp nfstest image used by the OpenNFS compliance conformance runs. nfstest is cloned at a pinned commit so
# results are reproducible. The container mounts the server with the Linux kernel NFS client (privileged) and runs
# tcpdump for the tests that check the packet trace.
FROM debian:12-slim

ARG NFSTEST_REPOSITORY=git://git.linux-nfs.org/projects/mora/nfstest.git
ARG NFSTEST_COMMIT=94089545caa18bbe4be1b055125d0721fe8dee80

RUN apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates git python3 nfs-common netbase tcpdump sudo procps iproute2 \
 && rm -rf /var/lib/apt/lists/*

RUN git clone "$NFSTEST_REPOSITORY" /opt/nfstest \
 && cd /opt/nfstest \
 && git checkout --detach "$NFSTEST_COMMIT"

ENV PYTHONPATH=/opt/nfstest
ENV PATH=/opt/nfstest/test:$PATH
WORKDIR /opt/nfstest
ENTRYPOINT ["/bin/sh", "-lc"]
CMD ["echo OpenNFS nfstest image ready"]
