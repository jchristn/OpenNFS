# Linux kernel NFS client with rpc.gssd for the OpenNFS RPCSEC_GSS kernel interop case
# (src/Test.Shared/HardeningGssKernelCases.cs). Run it privileged: it mounts rpc_pipefs and NFS.
FROM alpine:3.20

RUN apk add --no-cache \
    bash \
    coreutils \
    krb5 \
    nfs-utils

ENTRYPOINT ["/bin/sh", "-c"]
CMD ["sleep infinity"]
