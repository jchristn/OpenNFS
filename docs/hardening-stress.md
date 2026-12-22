# Hardening: kernel-client stress and crash tests

The `HardeningStressSuites` suite runs the Linux kernel NFS client, in privileged Docker containers, against OpenNFS.
Each case skips with a reason when Docker (or privileged containers) is not available.

## Running

```
dotnet build src/OpenNFS.sln -c Release
dotnet run --project src/Test.Automated -c Release --no-build --framework net10.0 -- --suite HardeningStressSuites
dotnet run --project src/Test.Automated -c Release --no-build --framework net10.0 -- --test HardeningStressSuites.FsstressVers41
```

The first run builds the client image `onfs-hard-stress-client:local` from `scripts/interop/linux/nfs-client-stress`
(Debian bookworm, nfs-common, and fsx and fsstress from xfstests tag v2026.12.07).

Containers are named `onfs-hard-stress-*` and labelled `org.opennfs.test=hardening-stress`; servers listen on ports 46800 to 46999.

## Environment variables

| Variable | Meaning |
|---|---|
| `OPENNFS_STRESS_SECONDS` | How long each workload runs (default 15, maximum 86400). Use 300 or more for a long run. |
| `OPENNFS_STRESS_SEED` | Fixes the fsx, fsstress and integrity seeds so a failure can be replayed. Every case prints the seed it used. |
| `OPENNFS_STRESS_TRACE` | A file path. The in-process server appends one line per NFSv4 operation (time, xid, minor version, operation, status). |
| `OPENNFS_STRESS_MOUNT_OPTIONS` | Extra kernel mount options appended to every mount of the in-process server (letters, digits and `, = _ : .` only), for example `noresvport`. |
| `OPENNFS_STRESS_V42` | Set to `1` to run the vers=4.2 kernel cases, which otherwise skip (the NFSv4.2 server does not yet serve the RFC 8881 operations a Linux client needs to mount). |

## Cases

- `FsxVersNN` and `FsstressVersNN` (3, 4.0, 4.1, 4.2): one client runs fsx (or fsstress) until the duration ends, then removes its
  files and unmounts. The server must then hold no NFSv4 opens, locks, delegations or sessions, no retained files, no
  state for any path and no open descriptors under the export.
- `KillRestartVersNN`: one client writes generations of 48 files, fsyncing each and journalling its checksum, while
  `Sample.OpenNfsServer` is killed (SIGKILL of the whole process tree) and restarted over the same directory and handle
  mapping file. Afterwards a fresh mount and the server's disk must both match the last journalled generation of every file.
- `InProcessRestartVers40` and `InProcessRestartVers41`: the same workload, restarting the in-process application, and then the
  release checks above.
- `SharedFilesFourClientsMixedVersions`: four containers (vers=3, 4.0, 4.1, 4.1) write their own 512-byte sectors of the same
  files concurrently, check each other's sectors, then remount and compare SHA-256 digests.
- `WriteVerifierChangesAcrossCrash` (no Docker): an UNSTABLE WRITE and COMMIT in one boot return the same verifier; a COMMIT
  after the server is killed and restarted returns a different one (RFC 1813 3.3.7 and 3.3.21).

## Known behaviour

After a restart, a vers=3 or vers=4.0 kernel client behind Docker Desktop sends nothing for about 66 s; the operation trace
shows the server idle for that whole gap, and `noresvport` or `fatal_neterrors=none` does not change it. Connecting to a stopped
server there fails with ENETUNREACH rather than ECONNREFUSED. A vers=4.1 client resumes within 1.3 s (in-process restart) or
7.8 s (Sample.OpenNfsServer with a 5 s grace period). The short default run therefore crashes once; runs of 60 s or more crash
until the duration is used up.

A kernel NFS mount that cannot make progress stays in the Docker VM after its container is gone, and any `sync` in the VM then
waits on its writeback. Restart Docker Desktop to clear such a mount.
