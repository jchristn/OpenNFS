# Known limitations

OpenNFS 0.4.0 is alpha. This page lists what it does not do, and what has not been verified, so nobody has to find out from a hung mount. Where the RFC allows the behavior, the section is cited; where it does not, the item says so. Per-test detail lives in the expected-failure lists under `scripts/interop/` and in the [interop matrix](interop-matrix.md).

## Platforms

- **Windows is tested in CI, not in production.** The full and AOT suites pass on GitHub `windows-latest` since 0.3.1 (the 0.3.0 run 51374275428 found the gaps fixed in 0.3.1 or listed on this page). Docker-backed interop cases do not run on Windows (below), and no Windows-hosted server has been exercised by real NFS clients. Development and verification have been on macOS (Apple silicon) and on Linux in Docker.
- `.github/workflows/tests.yaml` runs the suite on Ubuntu, Windows and macOS. The hosted macOS and Windows runners have no Linux Docker engine, so every Docker-backed case (kernel client, knfsd, nfs-ganesha, pynfs, Connectathon, the Kerberos KDC) reports Skipped there with the probe's reason; only `ubuntu-latest` runs them. On Ubuntu each Docker case runs twice per run, in the net10.0 step and in the AOT job; the net8.0 step sets `OPENNFS_SKIP_DOCKER=1`, so they report Skipped there and are not run on net8.0 in CI. Every other case runs on net8.0, net10.0 and AOT on all three runners.
- RPC-with-TLS needs TLS 1.3, which the .NET TLS stack on macOS lacks, so TLS handshakes need Linux. The Docker Desktop kernel has no kernel TLS, so the Linux kernel client's `xprtsec=tls` and `xprtsec=mtls` mounts have not been run; those cases skip. See [rpc-with-tls.md](rpc-with-tls.md).

## Protocol

- pNFS and RDMA are not implemented. pNFS is a permanent non-goal; layout operations return `NFS4ERR_NOTSUPP` and `EXCHANGE_ID` claims no pNFS role.
- Delegations are off by default; a host turns them on with `UseDelegationSettings(new NfsDelegationSettings { Enabled = true })` (see [delegations.md](delegations.md)). Then:
  - Only file delegations are granted. Directory delegations (`GET_DIR_DELEGATION`) and `CB_NOTIFY` are not offered (RFC 8881 18.39 makes them OPTIONAL).
  - `CLAIM_DELEGATE_PREV`, `CLAIM_DELEG_PREV_FH` and `DELEGPURGE` are `NFS4ERR_NOTSUPP`, which RFC 7530 16.5.4 and RFC 8881 18.5.3 allow: a client that restarts loses its delegations.
  - Callbacks use AUTH_NONE or AUTH_SYS. A client whose callback needs RPCSEC_GSS (an NFSv4.0 `SETCLIENTID` over RPCSEC_GSS, or an NFSv4.1 session whose callback security lists only RPCSEC_GSS) is granted no delegations.
  - A write delegation held through another listener of the same server (NFSv4.0 against NFSv4.1 or the separate NFSv4.2 listener) is recalled, not queried with `CB_GETATTR`, when a client of the other listener asks for its size or change.
  - Remote recall requests from other instances are read every `RemoteRecallPollInterval` (default 1 s), so a conflicting operation on another instance waits at least that long.
  - The Linux kernel NFSv4.0 client in Docker Desktop cannot be reached by the server's callback connection, so the kernel-client delegation case uses NFSv4.1, whose callbacks travel on the client's own connection.
- NFSv4.1 `EXCHANGE_ID` with `SP4_MACH_CRED` state protection gets `NFS4ERR_INVAL`, and only `SP4_NONE` is granted (`SET_SSV` is `NFS4ERR_INVAL`, RFC 8881 18.35.3, 18.47.3). The Linux client falls back to `SP4_NONE`.
- The NFSv4.2 listener answers `SECINFO` and `SECINFO_NO_NAME` with `NFS4ERR_NOTSUPP`, so NFSv4.2 clients learn the security flavors from NFSv4.1 or by trying them. `WRITE_SAME`, `COPY_NOTIFY`, inter-server `COPY`, the offload operations and extended attributes (RFC 8276) are not implemented.
- NFSv3 `READDIR` and `READDIRPLUS` do not return `.` and `..`. RFC 1813 3.2 permits this: clients that need `.` "should implement it for themselves and not depend upon the server". Connectathon `basic/test6`, which expects both, is the one listed NFSv3 failure.
- The NFSv3 duplicate request cache keys on the credential and verifier, and a retransmitted RPCSEC_GSS request carries a new sequence number, so such a retransmission runs again instead of being answered from the cache.
- A host that reports neither `NfsPathInfo.FileId` nor a stable identity (`INfsObjectIdentity`) gets fileids hashed from the source path, so a rename changes them, which RFC 1813 2.5 and RFC 7530 5.8.2.21 do not allow. With either one, the fileid survives renames and is the same over NFSv3, NFSv4.0, NFSv4.1 and NFSv4.2. `LocalNfsFileSystem` reports `FileId` on Linux, macOS and Windows.
- MOUNT v3 `MNT`, `UMNT` and `UMNTALL` with AUTH_NONE get `AUTH_ERROR` `AUTH_TOOWEAK` (RFC 1813 5.1.1 and 5.2), so a client that mounts with AUTH_NONE fails unless the export sets `OpenNfsExportDefinition.AllowAuthNoneMount`. `NULL`, `DUMP` and `EXPORT` answer AUTH_NONE. NFSv3 calls with AUTH_NONE are still served on any filehandle, and the `MNT` reply lists AUTH_NONE among the flavors.
- Kerberos: the system-GSSAPI mechanism (`OpenNfsKerberosMechanism`) has one keytab per process. Several realms or per-tenant keytabs need the managed acceptor (`UseManagedKerberos`), which supports the AES encryption types only, asserts no acceptor subkey, ignores authorization data (no PAC) and accepts raw Kerberos V5 tokens, not SPNEGO. Its replay cache is in memory per process unless the host supplies a shared one. Keys can be chosen per export only when the client names the export (MNT, SECINFO) before it creates its context on that connection, which the Linux kernel client does not do; choose by realm, service principal or local address instead. The two-realm kernel interop case runs aes256-cts-hmac-sha1-96 and aes128-cts-hmac-sha1-96 only, because the Docker Desktop kernel offers no RFC 8009 types; those are tested in process. See [hardening-gss.md](hardening-gss.md).
- NLM and NSM (NFSv3 locks):
  - A client is known by the caller name in its calls. Two clients with one host name, for example of two tenants, share their locks' owner; `SM_NOTIFY` and `FREE_ALL` are only accepted from an address that name locked from.
  - A blocked lock is not announced with `NLM_GRANTED`; the Linux client asks again by itself, after up to 30 seconds. `NLM_SHARE` reservations are held in memory by the instance that granted them.
  - A client that takes a new lock after a server restart, before `SM_NOTIFY` reaches it, does not reclaim its earlier ones. Send the notifications as soon as the grace period began.
  - `SM_NOTIFY` over UDP does not pass a TCP load balancer, so a client's own restart is not noticed through one.
- NFSv4 clients are told apart by their owner string and principal. A TLS client certificate is not part of either; a host that serves several tenants on one listener must check `NfsCallerContext.ClientCertificate` itself.
- Exports are not joined under an NFSv4 pseudo-filesystem. A host that wants one root over several exports provides that directory itself.
- Calls on one TCP connection are processed one at a time, in order. Clients get concurrency from several connections.

## The client

- The client's RPCSEC_GSS support is narrow: Kerberos V5 only, service `none` only (`krb5`, no `krb5i` or `krb5p`), one context per call, and only on the net10.0 build. It is exercised by the Kerberos probe against the test KDC; the compliance case against the in-process server skips unless a Kerberos realm is configured. A retransmission reuses its RPCSEC_GSS sequence number, which RFC 2203 5.3.3.1 asks clients not to do.
- The path-first mounted session (`MountAsync`) is NFSv3. NFSv4.0, NFSv4.1 and NFSv4.2 are reached through the typed operation groups, raw COMPOUNDs and the NFSv4.1 session client, which are lower level.

## `LocalNfsFileSystem`

The built-in file system is a reference host over local directories. It acts with the rights of the server process, not of the caller:

- It enforces no AUTH_SYS permissions beyond what the host operating system enforces for the server process. `ACCESS` reports the server process's rights, files are created owned by the server process, and the caller's uid and gid are not applied.
- It reports no owner of its own: NFSv3 attributes carry uid 0 for every object, and NFSv4 clients without an id mapper show the owner as `nobody`. Because uid 0 is the owner a client sees, an AUTH_SYS caller with uid 0 keeps reading and writing a file after its mode forbids it (the owner override of RFC 1813 4.4).
- It implements neither `INfsAccessControl` nor `INfsSpaceInformation`: an NFSv4 `OPEN` of a file the server cannot read succeeds until the first `READ` (pynfs `OPEN20`), and `FSSTAT` reports no sizes.
- It implements neither `INfsSparse` nor `INfsCopyClone`, so `ALLOCATE`, `DEALLOCATE`, `READ_PLUS`, `SEEK`, `COPY` and `CLONE` are `NFS4ERR_NOTSUPP` on it. ALLOCATE is OPTIONAL (RFC 7862 13, 15.1); pynfs `ALLOC1` to `ALLOC3` are listed for that reason.
- It cannot create block or character devices unless the server process may, so `CREATE` of those types is `NFS4ERR_BADTYPE` and the pynfs device variants are listed.
- On Windows:
  - Fileids are the NTFS file index mixed with the volume serial number, so hard links share one and a rename keeps it. ReFS reports a 64-bit approximation of its 128-bit file ids, which may not be unique.
  - There are no Unix permission bits. Only the owner write bit of a mode is stored, as the read-only attribute; group, other, execute, setuid, setgid and sticky bits in a `SETATTR` are not stored, and the attributes returned after it show what was stored. The cases `Compliance-NFSv3.SetAttrChangesModeAndSizeWithWcc` and `Compliance-NFSv3.ClientAttributeProcedures`, which set mode 0600 and read it back, skip on Windows for that reason (`V3Platform.ModeBitsSkipReason`), as do the cases that need a mode 0000 file to be unreadable (`V3Platform.PermissionSkipReason`).
  - The change attribute follows the last write time, which NTFS takes from the system clock tick. After a CREATE, LINK, REMOVE or RENAME that left a directory's last write time unchanged, the server moves it 100 ns past its old value so `change_info4` differs (RFC 7530 3.3.3). A `SETATTR` that changes only the mode does not change it. Neither do two writes to one file within one clock tick (up to about 16 ms): over NFSv4.0 always, over NFSv4.1 when they leave the size unchanged, because only NFSv4.1 mixes the size into the value. A client that read the file between two such writes can keep the older data in its cache.
  - Files removed while open are not retained: they are retained only on Linux and macOS.

## Verification gaps

- The nfstest expected-failure lists were recorded before the last NFSv4.0 fixes (locks, `EXCLUSIVE4`, `createattrs`) and have not been rechecked, so they may list tests that now pass. See the interop matrix.
- The Linux kernel results come from the Docker Desktop kernel (linuxkit, arm64). Other kernels and other NFS clients (macOS, Windows, FreeBSD) have not been tried.
- `IdMapSuites/LinuxMountedOwnerMappingRoundTrip` fails on Docker Desktop. Its VM ships a request-key rule (`create id_resolver * * /usr/sbin/nfsidmap -t 600 %k %d`), so the kernel resolves NFSv4 owner strings with the VM's own `nfsidmap` instead of the `rpc.idmapd` in the client container, and the VM has no `alice` or `authors`. The mount then shows `nobody:nobody` before the `chown`. The case needs a Docker kernel whose idmapper falls back to the container's `rpc.idmapd`, such as a Linux host without that rule.
