# Known limitations

OpenNFS 0.3.0 is alpha. This page lists what it does not do, and what has not been verified, so nobody has to find out from a hung mount. Where the RFC allows the behavior, the section is cited; where it does not, the item says so. Per-test detail lives in the expected-failure lists under `scripts/interop/` and in the [interop matrix](interop-matrix.md).

## Platforms

- **Windows has not been tested.** The code builds for Windows and `LocalNfsFileSystem` has Windows paths (hard links through `CreateHardLinkW`, names Windows cannot store rejected with `NFS3ERR_INVAL`), but no suite has run on Windows. Development and verification have been on macOS (Apple silicon) and on Linux in Docker.
- `.github/workflows/tests.yaml` describes runs on Ubuntu, Windows and macOS, but the workflow has not yet run on GitHub, so no hosted run backs any result.
- RPC-with-TLS needs TLS 1.3, which the .NET TLS stack on macOS lacks, so TLS handshakes need Linux. The Docker Desktop kernel has no kernel TLS, so the Linux kernel client's `xprtsec=tls` and `xprtsec=mtls` mounts have not been run; those cases skip. See [rpc-with-tls.md](rpc-with-tls.md).

## Protocol

- pNFS and RDMA are not implemented. pNFS is a permanent non-goal; layout operations return `NFS4ERR_NOTSUPP` and `EXCHANGE_ID` claims no pNFS role.
- No delegations are granted on NFSv4.1 and NFSv4.2: `OPEN` returns `OPEN_DELEGATE_NONE` (or `OPEN_DELEGATE_NONE_EXT` with the reason), which RFC 8881 10.4 allows. NFSv4.0 grants delegations only when the host implements `INfsDelegations`.
- NFSv4.1 `EXCHANGE_ID` with `SP4_MACH_CRED` state protection gets `NFS4ERR_INVAL`, and only `SP4_NONE` is granted (`SET_SSV` is `NFS4ERR_INVAL`, RFC 8881 18.35.3, 18.47.3). The Linux client falls back to `SP4_NONE`.
- The NFSv4.2 listener answers `SECINFO` and `SECINFO_NO_NAME` with `NFS4ERR_NOTSUPP`, so NFSv4.2 clients learn the security flavors from NFSv4.1 or by trying them. `WRITE_SAME`, `COPY_NOTIFY`, inter-server `COPY`, the offload operations and extended attributes (RFC 8276) are not implemented.
- NFSv3 `READDIR` and `READDIRPLUS` do not return `.` and `..`. RFC 1813 3.2 permits this: clients that need `.` "should implement it for themselves and not depend upon the server". Connectathon `basic/test6`, which expects both, is the one listed NFSv3 failure.
- The NFSv3 duplicate request cache keys on the credential and verifier, and a retransmitted RPCSEC_GSS request carries a new sequence number, so such a retransmission runs again instead of being answered from the cache.
- Calls on one TCP connection are processed one at a time, in order. Clients get concurrency from several connections.

## The client

- The client's RPCSEC_GSS support is narrow: Kerberos V5 only, service `none` only (`krb5`, no `krb5i` or `krb5p`), one context per call, and only on the net10.0 build. It is exercised by the Kerberos probe against the test KDC; the compliance case against the in-process server skips unless a Kerberos realm is configured. A retransmission reuses its RPCSEC_GSS sequence number, which RFC 2203 5.3.3.1 asks clients not to do.
- The path-first mounted session (`MountAsync`) is NFSv3. NFSv4.0, NFSv4.1 and NFSv4.2 are reached through the typed operation groups, raw COMPOUNDs and the NFSv4.1 session client, which are lower level.

## `LocalNfsFileSystem`

The built-in file system is a reference host over local directories. It acts with the rights of the server process, not of the caller:

- It enforces no AUTH_SYS permissions beyond what the host operating system enforces for the server process. `ACCESS` reports the server process's rights, files are created owned by the server process, and the caller's uid and gid are not applied.
- It reports no owner of its own: NFSv3 attributes carry uid 0 for every object, and NFSv4 clients without an id mapper show the owner as `nobody`. Because uid 0 is the owner a client sees, an AUTH_SYS caller with uid 0 keeps reading and writing a file after its mode forbids it (the owner override of RFC 1813 4.4).
- It implements neither `INfsSparse` nor `INfsCopyClone`, so `ALLOCATE`, `DEALLOCATE`, `READ_PLUS`, `SEEK`, `COPY` and `CLONE` are `NFS4ERR_NOTSUPP` on it. ALLOCATE is OPTIONAL (RFC 7862 13, 15.1); pynfs `ALLOC1` to `ALLOC3` are listed for that reason.
- It cannot create block or character devices unless the server process may, so `CREATE` of those types is `NFS4ERR_BADTYPE` and the pynfs device variants are listed.
- On Windows, fileids are derived from the path, so a renamed file gets a new fileid; files removed while open are retained only on Linux and macOS.

## Verification gaps

- The nfstest expected-failure lists were recorded before the last NFSv4.0 fixes (locks, `EXCLUSIVE4`, `createattrs`) and have not been rechecked, so they may list tests that now pass. See the interop matrix.
- The Linux kernel results come from the Docker Desktop kernel (linuxkit, arm64). Other kernels and other NFS clients (macOS, Windows, FreeBSD) have not been tried.
- `IdMapSuites/LinuxMountedOwnerMappingRoundTrip` fails on Docker Desktop. Its VM ships a request-key rule (`create id_resolver * * /usr/sbin/nfsidmap -t 600 %k %d`), so the kernel resolves NFSv4 owner strings with the VM's own `nfsidmap` instead of the `rpc.idmapd` in the client container, and the VM has no `alice` or `authors`. The mount then shows `nobody:nobody` before the `chown`. The case needs a Docker kernel whose idmapper falls back to the container's `rpc.idmapd`, such as a Linux host without that rule.
