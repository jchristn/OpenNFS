# Interop matrix

Results of external conformance suites and real clients against OpenNFS, recorded on 2026-12-21. Each row names the command that produced it,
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
