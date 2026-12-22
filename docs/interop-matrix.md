# Interop matrix

Results of external conformance suites and real clients against OpenNFS, recorded on 2026-12-21 and 2026-12-22. Each row names the command that produced it,
so it can be rerun.

## NFSv4.1 (RFC 8881)

### pynfs

pynfs `nfs4.1/testserver.py` at commit `cd4701827a8261fedbfb4c6e39029fb9671321a6` (pinned in
`scripts/interop/pynfs/Dockerfile`), run with `--maketree --minorversion=1 --security=sys all`.

| Server | Selected | Passed | Failed | Warned | Skipped | Not selected |
| --- | --- | --- | --- | --- | --- | --- |
| `OpenNfsServerApplication`, NFSv4.1 listener only, `LocalNfsFileSystem` on Linux (Touchstone `NfsV41ServerSuites.PynfsNfs41SuiteAgainstOpenNfs`, lease 90 s) | 184 | 150 (the results JSON counts the `RNM10` warning as a pass) | 34, all expected | - | 0 | 82 |
| `Sample.OpenNfsServer` on macOS, `LocalNfsFileSystem` (lease 20 s) | 184 | 149 | 34, all expected | 1 | 0 | 82 |
| Reference: Linux kernel NFS server (knfsd) in the Docker VM (harness self-check `PynfsNfs41SuiteAgainstKnfsdHarnessSelfCheck`) | 184 | 182 | 2 (`DELEG24`, `DELEG25`, see `nfs41-knfsd-expected-failures.txt`) | - | 0 | 82 |

Every failure is listed, with its reason, in `scripts/interop/pynfs/nfs41-expected-failures.txt`:

| Tests | Count | Reason |
| --- | --- | --- |
| `DELEG1`, `DELEG2`, `DELEG3`, `DELEG5`, `DELEG6`, `DELEG7`, `DELEG8`, `DELEG23`, `DELEG26` | 9 | No delegations are granted (RFC 8881 10.4 lets a server decline every delegation). |
| `DELEG24`, `DELEG25` | 2 | They read `FATTR4_OPEN_ARGUMENTS`, an NFSv4.2 attribute (RFC 8881 does not define it). |
| `RNM1b`/`c`/`f`/`s`, `RNM2b`/`c`/`f`/`s`, `RNM3b`/`c`/`f`/`s`, `LKPP1b`/`c`/`f`/`s`, `PUTFH1b`/`c`/`f`/`s`, `SEQ9b` | 21 | The tests need block and character devices, FIFOs and sockets. `CREATE` of those types is `NFS4ERR_BADTYPE` (18.4.3) because the host interface cannot create them. |
| `PUTFH2` | 1 | The test sends a 3-byte handle and wants `NFS4ERR_BADHANDLE` (15.1.2.1, a handle that fails internal consistency checks). Handles are opaque to the server and decoded by the pluggable `IFileHandleProvider`, which can only report a handle it does not recognize as not found, so the server answers `NFS4ERR_STALE` (15.1.2.7). An empty handle is `NFS4ERR_BADHANDLE`. |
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
| vers=3 | `Compliance-NFSv3.Cthon04AgainstOpenNfs` | 30 | 23 | 7 | `cthon04-nfsv3-expected-failures.txt` |
| vers=4.0 | `Compliance-NFSv4-0.Cthon04AgainstOpenNfs` | 30 | 21 | 9 | `cthon04-nfsv40-expected-failures.txt` |
| vers=4.1 | `Compliance-NFSv4-1.Cthon04AgainstOpenNfs` | 30 | 25 | 5 | `cthon04-nfsv41-expected-failures.txt` |
| vers=4.2 | `Compliance-NFSv4-2.Cthon04AgainstOpenNfs` | 1 (MOUNT) | 0 | 1 | `cthon04-nfsv42-expected-failures.txt` |
| knfsd vers=3 (self-check) | `Compliance-NFSv3.Cthon04AgainstKnfsdHarnessSelfCheck` | 30 | 30 | 0 | `cthon04-knfsd-nfsv3-expected-failures.txt` |
| knfsd vers=4.1 (self-check) | `Compliance-NFSv4-1.Cthon04AgainstKnfsdHarnessSelfCheck` | 30 | 30 | 0 | `cthon04-knfsd-nfsv41-expected-failures.txt` |

| Failures | Versions | Reason |
| --- | --- | --- |
| `basic/test6` | 3 | READDIR returns no `.` and `..` entries (allowed by RFC 1813 3.2). |
| `basic/test7` | 3, 4.0 | Link count stays 1 after LINK (fixed nlink in v3 attributes, fixed numlinks in v4.0; RFC 1813 3.3.15, RFC 7530 5.8.2.21). |
| `special/op_unlk`, `special/op_ren` | 3, 4.0, 4.1 | Path-mapped filehandles go stale when the client silly-renames an open file (RFC 7530 4.2.2, RFC 8881 4.2.2). |
| `special/op_chmod` | 3, 4.0, 4.1 | The unprivileged server process keeps owner access after chmod 0. |
| `general/copy`, `special/copy`, `special/excltest` | 4.0 | EXCLUSIVE4 OPEN is `NFS4ERR_NOTSUPP` (allowed by RFC 7530 16.16.6). |
| `lock/tlocklfs`, `lock/tlock64` | 3 (`nolock`), 4.0, 4.1 | v3: no NLM. v4.0: LOCK is `NFS4ERR_NOTSUPP` without `INfsLocking`, which RFC 7530 13.2 does not allow. v4.1: lock state keyed by path is lost on silly rename (RFC 8881 9). |
| MOUNT | 4.2 | The v4.2 listener answers the RFC 8881 REQUIRED operations the client needs with `NFS4ERR_NOTSUPP`. |

### NetApp nfstest

nfstest at `94089545caa18bbe4be1b055125d0721fe8dee80` (`scripts/interop/nfstest/Dockerfile`), run as uid 1000 by
`run-nfstest.sh`, counted per test (a test fails when any assertion fails).

| Program | Version | Case | Ran | Passed | Failed (all expected) |
| --- | --- | --- | --- | --- | --- |
| nfstest_posix | vers=3 | `Compliance-NFSv3.NfstestPosixAgainstOpenNfs` | 33 | 26 | 7 |
| nfstest_posix | vers=4.0 | `Compliance-NFSv4-0.NfstestPosixAgainstOpenNfs` | 33 | 23 | 10 |
| nfstest_posix | vers=4.1 | `Compliance-NFSv4-1.NfstestPosixAgainstOpenNfs` | 33 | 26 | 7 |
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
| `nfs4.0/testserver.py --minorversion=0 all` | `Compliance-NFSv4-0.PynfsNfs40AllAgainstOpenNfs` | NFS40_RESULT |
| `nfs4.1/testserver.py --minorversion=1 all` | `Compliance-NFSv4-1.PynfsNfs41AllAgainstOpenNfs` | Same run and list as the NFSv4.1 section above (`nfs41-expected-failures.txt`). |
| `nfs4.1/testserver.py --minorversion=2 all sparse copy xattr` | `Compliance-NFSv4-2.PynfsMinorVersion2AgainstOpenNfs` | Skipped: `--maketree` fails, CREATE is `NFS4ERR_NOTSUPP` on the v4.2 listener (`nfs42-expected-failures.txt`). The pinned pynfs has the v4.2 tests `ALLOC1` to `ALLOC3`, `COPY5` and the `XATT` tests. |

The NFSv4.0 listener advertises a fixed 300 second lease, and the lease tests sleep up to twice that, so the nfs4.0 run
takes about an hour (case timeout 120 minutes).

To rerun (any case id from the tables; knfsd self-checks serialize on `OPENNFS_KNFSD_LOCK_DIRECTORY`):

```
dotnet build src/Test.Automated -c Release
dotnet run --project src/Test.Automated -c Release -f net10.0 --no-build -- --test Compliance-NFSv4-1.Cthon04AgainstOpenNfs
dotnet run --project src/Test.Automated -c Release -f net10.0 --no-build -- --suite Compliance-NFSv3,Compliance-NFSv4-0,Compliance-NFSv4-1,Compliance-NFSv4-2 --tag interop
```
