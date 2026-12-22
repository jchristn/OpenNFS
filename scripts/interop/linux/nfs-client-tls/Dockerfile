# Linux NFS client with tlshd (ktls-utils) for the OpenNFS transport interop cases: single NFS port mounts with
# vers=3, 4.0, 4.1, 4.2, and RPC-with-TLS mounts with xprtsec=tls and xprtsec=mtls (RFC 9289).
# The kernel TLS cases also need a host kernel with CONFIG_TLS and CONFIG_NET_HANDSHAKE; see docs/RPC-WITH-TLS.md.
FROM debian:trixie-slim

RUN apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates keyutils ktls-utils netbase nfs-common openssl procps \
    && rm -rf /var/lib/apt/lists/*

ENTRYPOINT ["/bin/sh", "-lc"]
CMD ["echo OpenNFS Linux NFS TLS client image ready"]
