# Manual Testing

OpenNFS is alpha; commands and defaults in this guide can change between releases.

This repository is ready for manual testing on its best-covered path today:

- `Sample.OpenNfsServer` as the runnable server.
- `OpenNFS.TestClient` as the interactive or scripted client.
- NFSv3 plus MOUNT v3 for browse/read/write flows.

The quickest confidence check is:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\manual\Invoke-SampleSmoke.ps1
```

That smoke script:

- builds `Sample.OpenNfsServer` and `OpenNFS.TestClient` for the selected framework unless `-SkipBuild` is supplied
- starts `Sample.OpenNfsServer` on loopback with ephemeral ports
- runs a scripted `OpenNFS.TestClient` session against the seeded sample export
- verifies `hello.txt` and `docs/nested.txt`

## Manual Session

Start the sample server in one terminal:

```powershell
dotnet run --project src/Sample.OpenNfsServer/Sample.OpenNfsServer.csproj -c Release --framework net8.0 -- `
  --source-path artifacts/manual-session/export `
  --mapping-path artifacts/manual-session/filehandles.json `
  --listener-address 127.0.0.1 `
  --mount-port 20048 `
  --nfs-port 2049 `
  --nfs40-port 3049
```

Wait for the `READY` line, then start the menu client in a second terminal:

```powershell
dotnet run --project src/OpenNFS.TestClient/OpenNFS.TestClient.csproj -c Release --framework net8.0
```

Suggested first commands:

```text
server 127.0.0.1 2049
mountendpoint 127.0.0.1 20048
auth authsys
authsys opennfs 501 20 10,11
connect
exports
mount /exports/sample
ls /
cat /hello.txt
cat /docs/nested.txt
write /notes.txt updated-from-manual-test
cat /notes.txt
rm /notes.txt
umount
disconnect
```

## Scripted Client Runs

`OpenNFS.TestClient` now also supports command files:

```powershell
dotnet run --project src/OpenNFS.TestClient/OpenNFS.TestClient.csproj -c Release --framework net8.0 -- --script .\my-client-commands.txt
```

Script rules:

- blank lines are ignored
- lines starting with `#` are ignored
- the process exits non-zero on the first failed command
- `write <remote-path> <text>` accepts inline text in scripted mode

## Current Limits

- The menu client drives the NFSv3 mounted session; NFSv4 is reached from code, not from the menu.
- The sample and test servers serve NFSv4.1 and NFSv4.2 when enabled (`--enable-nfs41`, `--enable-nfs42` on the sample; `v41 on`, `v42 on` in the test server).
- The menu client cannot set a Kerberos principal, so `auth rpcsecgss` is not usable from it; the client's RPCSEC_GSS support is reached through `WithRpcSecGssKerberos` in code (see [known-limitations.md](known-limitations.md)).
- With `auth none` the mount fails with `AUTH_TOOWEAK`: MOUNT `MNT` needs AUTH_SYS or better (RFC 1813 5.2.1) unless the export sets `OpenNfsExportDefinition.AllowAuthNoneMount`, which the sample and test servers do not. Use `auth authsys`.
- Automated conformance results live in [interop-matrix.md](interop-matrix.md); a manual session is a smoke check, not a substitute.
