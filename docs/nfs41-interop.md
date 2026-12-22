# NFSv4.1 interop harness

Two real peers exercise the OpenNFS NFSv4.1 server (RFC 8881) in Docker:

- the Linux kernel client, mounting with `vers=4.1` and running
  `scripts/interop/linux/nfs41-client-workload.sh` (create, write, read, rename, hard link, symlink,
  chmod, truncate, `flock`, `fcntl` byte-range locks, `O_EXCL` create, and a tar extract and verify of
  3000 files), and
- pynfs `nfs4.1/testserver.py ... --minorversion=1 all` (pynfs defaults to minor version 2, so the flag is required), from the image built by `scripts/interop/pynfs/Dockerfile`
  (pynfs cloned at a pinned commit).

## Touchstone cases

`Test.Shared.NfsV41DockerInteropCases.CreateCases()` returns:

- `LinuxKernelClientVers41WorkloadAgainstOpenNfs`: starts an in-process `OpenNfsServerApplication` with
  only the NFSv4.1 listener enabled (a port from 21100-21149, bound to 127.0.0.1) over a
  `LocalNfsFileSystem` temporary directory, then runs the workload in a privileged container named
  `onfs-v41-linux-<guid>`. Every `STEP <name> OK` marker must appear.
- `PynfsNfs41SuiteAgainstOpenNfs`: same server, pynfs in `onfs-v41-pynfs-<guid>`. The results JSON is
  compared with `scripts/interop/pynfs/nfs41-expected-failures.txt`; any failure not listed there fails the
  case, and listed tests that pass are reported so the list can be trimmed.

`CreateKnfsdSelfCheckCases()` runs the same two peers against the Linux kernel NFS server
(`scripts/interop/linux/nfs-server-knfsd`) on a private Docker network, to check the harness itself.
The knfsd pynfs run is compared with `scripts/interop/pynfs/nfs41-knfsd-expected-failures.txt`
(`DELEG24` and `DELEG25`, which ask for the NFSv4.2 `FATTR4_OPEN_ARGUMENTS` attribute).

All cases skip with a reason when Docker is missing, runs Windows containers, runs rootless, or when
`OPENNFS_SKIP_PRIVILEGED_INTEROP=1` is set. Images are tagged `onfs-v41-*:local` and containers and
networks are named `onfs-v41-*` and removed after each case.

## Scripts

```
# Run pynfs from the pinned image against a running server and compare with the expected failures.
pwsh scripts/interop/pynfs/Invoke-Pynfs.ps1 -MinorVersion 1 -UsePynfsImage `
    -ServerHost host.docker.internal -ServerPort 4049 -ExportPath / -ResultsDirectory artifacts/pynfs41

# Compare an existing results file.
pwsh scripts/interop/pynfs/Compare-PynfsResults.ps1 -ResultsJsonPath artifacts/pynfs41/pynfs-results.json
```

## Notes

- knfsd containers share the Docker VM kernel. Stop the kernel server (`rpc.nfsd 0`) before removing a
  knfsd container: removing it while knfsd is still registered leaves the kernel waiting on a dead
  rpcbind while it holds the nfsd mutex, which stalls every knfsd container on the VM for minutes.
  `NfsV41KnfsdPeer` does this.
- The workload uses `sync -f` (syncfs on the NFS mount) rather than a global `sync`, so a hung NFS mount
  elsewhere on the shared VM cannot block it.
