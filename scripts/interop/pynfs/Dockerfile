# pynfs conformance suite image used by the OpenNFS interop harness.
# The suite is cloned at a pinned commit so results are reproducible.
FROM debian:12-slim

ARG PYNFS_REPOSITORY=https://github.com/kofemann/pynfs.git
ARG PYNFS_COMMIT=cd4701827a8261fedbfb4c6e39029fb9671321a6

RUN apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates git python3 python3-ply python3-setuptools python3-gssapi krb5-config libkrb5-dev gcc python3-dev \
 && rm -rf /var/lib/apt/lists/*

RUN git clone "$PYNFS_REPOSITORY" /opt/pynfs \
 && cd /opt/pynfs \
 && git checkout --detach "$PYNFS_COMMIT" \
 && python3 setup.py build

WORKDIR /opt/pynfs
ENTRYPOINT ["/bin/sh", "-lc"]
CMD ["echo OpenNFS pynfs image ready"]
