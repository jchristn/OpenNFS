# Interop matrix

Results of external conformance suites and real clients against OpenNFS, recorded on 2026-12-21 and 2026-12-22. Each row names the command that produced it,
so it can be rerun.

## NFSv4.1 (RFC 8881)

### pynfs

pynfs `nfs4.1/testserver.py` at commit `cd4701827a8261fedbfb4c6e39029fb9671321a6` (pinned in
`scripts/interop/pynfs/Dockerfile`), run with `--maketree --minorversion=1 --security=sys all`.

| Server | Selected | Passed | Failed | Warned | Skipped | Not selected |
| --- | --- | --- | --- | --- | --- | --- |
| `OpenNfsServerApplication`, NFSv4.1 listener only, `LocalNfsFileSystem` on macOS (Touchstone `Compliance-NFSv4-1.PynfsNfs41AllAgainstOpenNfs`) | 184 | 162 (the results JSON counts the `RNM10` warning as a pass) | 22, all expected | - | 0 | 82 |
| Reference: Linux kernel NFS server (knfsd) in the Docker VM (harness self-check `PynfsNfs41SuiteAgainstKnfsdHarnessSelfCheck`) | 184 | 182 | 2 (`DELEG24`, `DELEG25`, see `nfs41-knfsd-expected-failures.txt`) | - | 0 | 82 |

Every failure is listed, with its reason, in `scripts/interop/pynfs/nfs41-expected-failures.txt`:

| Tests | Count | Reason |
| --- | --- | --- |
| `DELEG1`, `DELEG2`, `DELEG3`, `DELEG5`, `DELEG6`, `DELEG7`, `DELEG8`, `DELEG23`, `DELEG26` | 9 | No delegations are granted (RFC 8881 10.4 lets a server decline every delegation). |
| `DELEG24`, `DELEG25` | 2 | They read `FATTR4_OPEN_ARGUMENTS`, an NFSv4.2 attribute (RFC 8881 does not define it). |
| `RNM1b`/`c`, `RNM2b`/`c`, `RNM3b`/`c`, `LKPP1b`/`c`, `PUTFH1b`/`c` | 10 | The tests need block and character devices, which an unprivileged host cannot create, so `CREATE` of those types is `NFS4ERR_BADTYPE` (18.4.3). Named pipes and sockets are created through `INfsSpecialFiles`. |
| `CSESS29` | 1 | After an `NFS4ERR_TOOSMALL` `CREATE_SESSION` the test reuses the same `csa_sequence`. RFC 8881 18.36.4 checks the sequence (phase 2) before the channel attributes (phase 4), so the failed request consumed it. |

`RNM10` warns: `RENAME` from a nonexistent `.` gets `NFS4ERR_NOENT` where pynfs prefers `NFS4ERR_BADNAME`. pynfs accepts both, and RFC 8881 assigns no special meaning to `.` and `..`, so there is no such entry.

The 82 tests that `all` does not select carry flags outside it: pNFS and flex-file or block layouts (`pnfs`, `flex`,
`layoutreturn`, `layoutstats`, `block`), server reboot (`reboot`, which needs the server restarted mid-test),
`ganesha`-specific, `destroy_session`, `courteous`, `callback` and `copy` (NFSv4.2) cases, and their dependants.

To rerun:

```
dotnet run --project src/Test.Automated -c Release -f net10.0 -- --test NfsV41ServerSuites.PynfsNfs41SuiteAgainstOpenNfs
pwsh scripts/interop/pynfs/Invoke-Pynfs.ps1 -MinorVersion 1 -UsePynfsImage -ServerHost host.docker.internal -ServerPort 4049 -ExportPath / -ResultsDirectory artifacts/pynfs41
```

### Linux kernel client

| Client | Mount | Result |
| --- | --- | --- |
| Linux kernel in Docker Desktop (arm64), `nfs-common` | `mount -t nfs -o vers=4.1` on the NFSv4.1 port | Pass: create, write, read, rename, hard link, symlink, chmod, truncate, `flock`, `fcntl` byte-range locks, `O_EXCL` create, tar extract and verify of 3000 files (`scripts/interop/linux/nfs41-client-workload.sh`, Touchstone `NfsV41ServerSuites.LinuxKernelClientVers41WorkloadAgainstOpenNfs`). |
| Same | `vers=4.1` and `vers=4` on the single NFS port | Pass: the mount completes with `EXCHANGE_ID`, `CREATE_SESSION` and `RECLAIM_COMPLETE` at minor version 1 (`TransportInteropSuites.LinuxKernelClientV41ReachesV41HandlerOnSinglePort`, `LinuxKernelClientNegotiatesDownToV41`). |

## External conformance suites in Docker (all versions)

Touchstone cases in each version's compliance suite (`Compliance-NFSv3`, `Compliance-NFSv4-0`, `Compliance-NFSv4-1`,
`Compliance-NFSv4-2`), from `src/Test.Shared/Compliance/Conformance/`. Each starts OpenNFS (`LocalNfsFileSystem` over a
temporary directory, only that version's listener, host ports 21370 to 21399) and runs the suite in a privileged
container over a Linux kernel mount. A case passes only when the failures exactly match its checked-in list
(`code # reason`): an unlisted failure fails, and so does a listed test that passes. Cases skip with the Docker probe's
reason when Docker or privileged containers are unavailable. Full logs go to `$TMPDIR/onfs-comp-conf-logs/`.

### Connectathon (cthon04)

cthon04 at `86a4501a6e1e415844dc632894a85a5253cc1505` (`scripts/interop/connectathon/Dockerfile`), driven by
`run-cthon04.sh`: basic test1 to test9, general, special, lock (tlocklfs, tlock64). Mounts are `proto=tcp,soft`; vers=3 adds `nolock`.

| Version | Case | Ran | Passed | Failed (all expected) | List |
| --- | --- | --- | --- | --- | --- |
| vers=3 | `Compliance-NFSv3.Cthon04AgainstOpenNfs` | 30 | 29 | 1 | `cthon04-nfsv3-expected-failures.txt` |
| vers=4.0 | `Compliance-NFSv4-0.Cthon04AgainstOpenNfs` | 30 | 30 | 0 | `cthon04-nfsv40-expected-failures.txt` |
| vers=4.1 | `Compliance-NFSv4-1.Cthon04AgainstOpenNfs` | 30 | 30 | 0 | `cthon04-nfsv41-expected-failures.txt` |
| vers=4.2 | `Compliance-NFSv4-2.Cthon04AgainstOpenNfs` | 30 | 30 | 0 | `cthon04-nfsv42-expected-failures.txt` |
| knfsd vers=3 (self-check) | `Compliance-NFSv3.Cthon04AgainstKnfsdHarnessSelfCheck` | 30 | 30 | 0 | `cthon04-knfsd-nfsv3-expected-failures.txt` |
| knfsd vers=4.1 (self-check) | `Compliance-NFSv4-1.Cthon04AgainstKnfsdHarnessSelfCheck` | 30 | 30 | 0 | `cthon04-knfsd-nfsv41-expected-failures.txt` |

| Failures | Versions | Reason |
| --- | --- | --- |
| `basic/test6` | 3 | test6 requires `readdir` to return `.` and `..`; the Linux NFSv3 client passes READDIR entries through without adding them, and OpenNFS does not return them. RFC 1813 3.2 items 2 and 3: clients that need `.` "should implement it for themselves and not depend upon the server", and the server handles `..` "even if those directories do not contain UNIX-style `.` or `..` entries". |

### NetApp nfstest

The numbers below are from the first conformance run. The last rerun could not complete: every nfstest container, the knfsd self-check included, hung in the Docker VM (wedged NFS mounts left by an earlier kernel-client stress run), so the nfstest lists have not been rechecked against the NFSv4.0 lock, EXCLUSIVE4 and `createattrs` fixes and may now list tests that pass.

nfstest at `94089545caa18bbe4be1b055125d0721fe8dee80` (`scripts/interop/nfstest/Dockerfile`), run as uid 1000 by
`run-nfstest.sh`, counted per test (a test fails when any assertion fails).

| Program | Version | Case | Ran | Passed | Failed (all expected) |
| --- | --- | --- | --- | --- | --- |
| nfstest_posix | vers=3 | `Compliance-NFSv3.NfstestPosixAgainstOpenNfs` | 33 | 26 | 7 |
| nfstest_posix | vers=4.0 | `Compliance-NFSv4-0.NfstestPosixAgainstOpenNfs` | 33 | 29 | 4 |
| nfstest_posix | vers=4.1 | `Compliance-NFSv4-1.NfstestPosixAgainstOpenNfs` | 33 | 29 | 4 |
| nfstest_lock | vers=4.1 | `Compliance-NFSv4-1.NfstestLockAgainstOpenNfs` | 14 | 14 | 0 |
| nfstest_delegation (`basic` group) | vers=4.1 | `Compliance-NFSv4-1.NfstestDelegationAgainstOpenNfs` | 12 | 0 | 12 |
| nfstest_posix, knfsd (self-check) | vers=4.1 | `Compliance-NFSv4-1.NfstestPosixAgainstKnfsdHarnessSelfCheck` | 33 | 30 | 3 |

Reasons (lists `scripts/interop/nfstest/<program>-<version>-expected-failures.txt`): `access` (ACCESS reports the
server process's rights, not the caller's), `fstat`/`lstat`/`stat` (owner reported as nobody on v4, as uid 0 on v3),
`link` and `chmod` (ctime does not move; link count fixed on v3 and v4.0), `unlink` (stale path handle after silly
rename), v4.0 `fcntl` (LOCK `NFS4ERR_NOTSUPP`), v4.0 `mkdir` (CREATE ignores `createattrs`), v4.0 `open` (EXCLUSIVE4
`NFS4ERR_NOTSUPP`), delegation `basic01` to `basic12` (no delegations granted, RFC 8881 10.4). knfsd: parent directory
ctime after link, rmdir, unlink (client attribute caching). The delegation `recall` group is not run (each test waits
out a recall; over an hour). nfstest_lock and nfstest_delegation do not run for v3 and v4.0.

### pynfs NFSv4.0 and NFSv4.2

| Suite | Case | Result |
| --- | --- | --- |
| `nfs4.0/testserver.py --minorversion=0 all` | `Compliance-NFSv4-0.PynfsNfs40AllAgainstOpenNfs` | 689 tests: 496 passed, 8 failed (all listed with their RFC 7530 citation), 185 not run. Not run: 86 tests whose flags leave them out of `all` (delegation 32, fslocations 13, reboot 9, lock 6, read 4, spoof 3, write 3, setattr 3, secinfo 2, rename 2, lookupp 2, one each in compound, setclientidconfirm, open, remove, lookup, link, putfh); 72 block and character device variants (`CR3`, `CR4` and the `b`/`c` variants of tests whose file, directory, link, FIFO and socket variants run) that depend on `LOOKBLK` or `LOOKCHAR`, which fail because an unprivileged host cannot mknod devices; 14 more `b`/`c` device variants skipped at run time; `GSS1` to `GSS8` (no Kerberos); `ACL5` and `ACL10` (the host has no ACLs); `LOCK13a` and `LKU6c` (ganesha-only); `COMP6` (excluded). |
| `nfs4.1/testserver.py --minorversion=1 all` | `Compliance-NFSv4-1.PynfsNfs41AllAgainstOpenNfs` | Same run and list as the NFSv4.1 section above (`nfs41-expected-failures.txt`). |
| `nfs4.1/testserver.py --minorversion=2 all` | `Compliance-NFSv4-2.PynfsMinorVersion2AgainstOpenNfs` and `HardeningV42Suites.PynfsMinorVersion2` | 266 tests: 162 passed, 36 failed (all listed in `nfs42-expected-failures.txt` with their RFC citation: no delegations, block and character devices, `CSESS29`, the RFC 8276 `XATT` tests, and `ALLOC1` to `ALLOC3` because ALLOCATE is OPTIONAL and the host has no sparse-file capability), 68 not run. Minor version 2 runs on the NFSv4.1 engine. |

The NFSv4.0 listener advertises a 300 second lease by default (`Nfs40LeaseTimeSeconds`), and the lease tests sleep up to twice that, so the nfs4.0 run
takes about an hour (case timeout 120 minutes).

### pynfs with delegations enabled

Run on 2026-12-23 against servers built with `NfsDelegationSettings { Enabled = true }`. Each list must match exactly.

| Suite | Case | Result |
| --- | --- | --- |
| `nfs4.0/testserver.py --minorversion=0 delegations writedelegations` | `Compliance-NFSv4-0.PynfsNfs40DelegationsAgainstOpenNfs` | 32 tests run, 32 passed, 0 failed (`nfs40-deleg-expected-failures.txt` is empty). `DELEG5` can pass with a pynfs warning ("Could not get any read delegations") when its 100 new clients' callback probes do not answer within the 1 second the server waits at `SETCLIENTID_CONFIRM`; the server may decline any delegation (RFC 7530 10.2). |
| `nfs4.1/testserver.py --minorversion=1 deleg callback` | `Compliance-NFSv4-1.PynfsNfs41DelegationsAgainstOpenNfs` | 14 tests run, 11 passed, 3 failed, all listed in `nfs41-deleg-expected-failures.txt`: `DELEG24` and `DELEG25` need `FATTR4_OPEN_ARGUMENTS` (RFC 9754), and `CALLBACK1` closes a file with a lock held (`NFS4ERR_LOCKS_HELD`, RFC 8881 9.8) and expects `CB_NOTIFY_LOCK`, which is OPTIONAL. |
| `nfs4.1/testserver.py --minorversion=2 deleg callback` | `Compliance-NFSv4-2.PynfsMinorVersion2DelegationsAgainstOpenNfs` | Same 14 tests and result as minor version 1 (`nfs42-deleg-expected-failures.txt`). |

The NFSv4.0 run uses a 45 second lease (pynfs waits one lease for each revocation test) and publishes a block of 16
host loopback ports for the pynfs callback servers, because Docker Desktop does not route the server's callback
connections to the container's own address. The block is the first free one of the two in the range reserved for it,
21400 to 21431. pynfs `DELEG16` to `DELEG20` change a file on the server outside NFS through `--serverhelper`; the
helper calls `OpenNfsServer.RecallDelegationsAsync` until the file is clear and then changes it. The helper endpoint and
the OpenNFS listener take their ports from the conformance range (21370 to 21399), and the pynfs containers are named
`onfs-comp-conf-pynfs-deleg-*`, like the other conformance containers (`onfs-comp-conf-<tool>-*`).

### Linux kernel client with delegations

`DelegationSuites.LinuxKernelClientsReadDelegationRecalledByWrite` (Docker, privileged): two Linux kernel clients mount
the NFSv4.1 listener with `vers=4.1`. The first reads a file and holds a read delegation; the second writes it, which
recalls the delegation (`CB_RECALL`, then `DELEGRETURN`); the server's file holds the new data and the first client then
reads the new data. The clients run in containers named `onfs-v41-deleg-*`, and the listener takes its port from the
NFSv4.1 interop range (21100 to 21149), as the other NFSv4.1 Docker interop cases do. Passed on 2026-12-23.

To rerun (any case id from the tables; knfsd self-checks serialize on `OPENNFS_KNFSD_LOCK_DIRECTORY`):

```
dotnet build src/Test.Automated -c Release
dotnet run --project src/Test.Automated -c Release -f net10.0 --no-build -- --test Compliance-NFSv4-1.Cthon04AgainstOpenNfs
dotnet run --project src/Test.Automated -c Release -f net10.0 --no-build -- --suite Compliance-NFSv3,Compliance-NFSv4-0,Compliance-NFSv4-1,Compliance-NFSv4-2 --tag interop
```

## Host hooks and load balancers with Linux clients

Run on 2026-12-26 with the Alpine client image on the Docker Desktop kernel (linuxkit, arm64).

| Case | Versions | Result |
|---|---|---|
| `HostHooksSuites.LinuxKernelClientV3`, `V40`, `V41`: try again later, `EPERM` and `EACCES`, access checks, owner | 3, 4.0, 4.1 | Pass. The NFSv3 client repeats after 5 seconds, the NFSv4 clients within a second |
| `HostHooksSuites.LinuxLockHeldElsewhereV40`, `V41`: a lock held through another instance by an NLM client with a 64 byte owner | 4.0, 4.1 | Pass. With the whole owner in `LOCK4denied` the NFSv4.1 client reported an I/O error |
| `StateRevocationSuites.LinuxKernelClientV40`, `V41`, `V42`: locks, an open, and all state revoked, with `ReportRevokedState` false | 4.0, 4.1, 4.2 | Pass. A write under the revoked lock is `EIO`, a lock on another file stays, the client frees the stateids and keeps the lock it takes next. With the `SEQUENCE` flag on, the 4.1 and 4.2 client loses all its locks and never frees the revoked one |
| `ProxyProtocolSuites.LinuxClientsThroughHaproxy`: haproxy 3.2 with `send-proxy-v2` to NFS and `send-proxy` to MOUNT | 3, 4.0, 4.1 | Pass. The host sees the client's addresses |

## NFSv3 lock recovery with Linux clients (NSM)

`scripts/interop/nsm/run-nsm-lab.sh` mounts a floating address on two Linux kernel NFSv3 clients (Ubuntu 24.04 nfs-utils, each with its own rpcbind and `rpc.statd`), lets one hold a lock, kills the server container, and starts a server process in another container on the same state journal. Run on 2026-12-25 on Docker Desktop:

| Case | Result |
| --- | --- |
| `takeover`: the survivor takes the address, begins grace, and sends `SM_NOTIFY` | Pass: the holder reclaimed within a second; the other client waited out the 40 s grace period and was refused |
| `early-notify`: `SM_NOTIFY` from the survivor's own address, 10 s before the floating address moves | Pass: the holder reclaimed when the address had moved |
| `no-notify`: the control, without `SM_NOTIFY` | As expected, the other client was granted the lock the first still believed it held |
| `client-reboot`: `sm-notify -f` on the holder, over UDP | Pass: the server released its locks at once |

## Docker names and host ports

Every Docker object a test creates starts with `onfs-`, followed by the area that owns it, so a leftover container
says where it came from and the cleanup code can remove its own objects by name without touching anyone else's. Host
listeners use ports reserved for their area, and where the area has a range the code probes for a free port in it, so
a busy port or a second run on the same host moves to the next one instead of failing. The ranges in use:

| Area | Container prefix | Host ports |
| --- | --- | --- |
| Seam interop (`NfsSeamSupport`) | `onfs-seam-` | 21000 to 21099 |
| NFSv4.1 interop, including the delegation case | `onfs-v41-*`, `onfs-v41-deleg-` | 21100 to 21149 |
| RPC-with-TLS transport | `onfs-tls-` | 21200 to 21299 |
| State, cluster and local file system interop | `onfs-state-` | 21301, 21302, 21311, 21312, 21320 to 21339 |
| knfsd peers and durable handles | `onfs-comp-v41-knfsd-`, `onfs-comp-v3-knfsd-` | 21345 to 21369 |
| External conformance suites | `onfs-comp-conf-<tool>-`, `onfs-comp-conf-pynfs-deleg-` | 21370 to 21399 |
| pynfs nfs4.0 callback servers (published) | `onfs-comp-conf-pynfs-deleg-` | 21400 to 21431, blocks of 16 |
| NFSv4.2 hardening | `onfs-hard-v42-` | 46560 to 46579, 46610 |
| Stress hardening | `onfs-hard-stress-` | 46800 to 46999 |
| Kerberos labs | `onfs-hard-gss-`, `onfs-krb-realms-` | none; private Docker networks only |
