# Both roles of the NSM lab: a Linux NFSv3 client (kernel client, rpcbind, rpc.statd, sm-notify) and the runtime for the lab
# server, which is mounted at /lab.
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble
RUN apt-get update \
 && apt-get install -y --no-install-recommends nfs-common rpcbind netbase python3 iproute2 iputils-arping procps util-linux \
 && rm -rf /var/lib/apt/lists/*
COPY locker.py /opt/nsm/locker.py
