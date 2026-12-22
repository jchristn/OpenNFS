# Connectathon (cthon04) image used by the OpenNFS compliance conformance runs.
# The suite is cloned at a pinned commit so results are reproducible. The container mounts the server with the
# Linux kernel NFS client, so it must run privileged.
FROM debian:12-slim

ARG CTHON_REPOSITORY=git://git.linux-nfs.org/projects/steved/cthon04.git
ARG CTHON_COMMIT=86a4501a6e1e415844dc632894a85a5253cc1505

RUN apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates git build-essential libtirpc-dev pkg-config netbase nfs-common procps time \
 && rm -rf /var/lib/apt/lists/*

RUN git clone "$CTHON_REPOSITORY" /opt/cthon04 \
 && cd /opt/cthon04 \
 && git checkout --detach "$CTHON_COMMIT" \
 && make all

WORKDIR /opt/cthon04
ENTRYPOINT ["/bin/sh", "-lc"]
CMD ["echo OpenNFS cthon04 image ready"]
