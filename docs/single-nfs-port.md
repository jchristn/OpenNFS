# Single NFS port

By default `OpenNfsServerApplication` opens one TCP listener per NFS version (`NfsPort`, `Nfs40Port`, `Nfs41Port`, `Nfs42Port`). Real NFS servers serve every version of program 100003 on port 2049, and clients expect that: `mount -o vers=4.2 server:/` and `mount -o vers=3 server:/` both connect to 2049. Single NFS port mode does the same. It is opt-in and changes nothing unless enabled.

```csharp
OpenNfsServerApplication application = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/data", "/srv/data")
    .BuildApplication(new OpenNfsServerApplicationOptions
    {
        UseSingleNfsPort = true,
        SingleNfsPort = 2049,   // default 2049; 0 picks an ephemeral port; 0..65535
        EnableNfsV3 = true,
        EnableNfs40 = true,
        EnableNfs41 = true,
        EnableNfs42 = true,
        MountPort = 20048,      // MOUNT, NLM, and NSM keep their own ports
    });

await application.StartAsync(cancellationToken);
int port = application.SingleNfsPort;   // the bound port; NfsPort, Nfs40Port, Nfs41Port, Nfs42Port report it for enabled versions
```

In this mode `NfsPort`, `Nfs40Port`, `Nfs41Port`, and `Nfs42Port` in the options are ignored. `OpenNfsServerApplication.NfsPort` and the per-version port properties return the single port for each enabled version and 0 for disabled ones. MOUNT, NLM, and NSM are separate RPC programs and keep their own listeners.

## How calls are routed

The `Enable*` settings decide what the port serves.

| Call | Reply | Reference |
| --- | --- | --- |
| `rpcvers` other than 2 | `MSG_DENIED` / `RPC_MISMATCH` (low 2, high 2) | RFC 5531 Section 9 |
| Program other than 100003 (NFS) | `PROG_UNAVAIL` | RFC 5531 Section 9 |
| Program version 3, NFSv3 enabled | Dispatched to the NFSv3 handler | |
| Program version not served (2, 5, or 3 with NFSv3 disabled, 4 with no v4 minor version enabled) | `PROG_MISMATCH` with the lowest and highest served versions (for example low 3, high 4) | RFC 5531 Section 9 |
| Version 4, procedure 0 (NULL) | Answered by the lowest enabled minor version's handler | |
| Version 4, procedure other than NULL or COMPOUND | `PROC_UNAVAIL` | RFC 5531 Section 9 |
| Version 4 COMPOUND whose header cannot be decoded | `GARBAGE_ARGS` | RFC 5531 Section 9 |
| Version 4 COMPOUND for an enabled minor version | Dispatched to that minor version's handler (4.0, 4.1, or 4.2) | |
| Version 4 COMPOUND for a minor version that is not enabled | `NFS4ERR_MINOR_VERS_MISMATCH` with the request's tag and a zero-length result array; no operation is evaluated, so this takes precedence over every other error | RFC 7530 Section 16.2.3, RFC 8881 Sections 2.7 and 16.2.3 |

Only the COMPOUND tag and `minorversion` are decoded before routing; the chosen handler decodes the rest. Clients use the minor version mismatch to negotiate down: the Linux kernel's `mount -o vers=4` tries 4.2, then 4.1, then 4.0.

RPC-with-TLS works on the single port like on any other listener; `OpenNfsListeners.SingleNfsPort` names it in `UseTls(..., requireTlsOn: ...)`. Telemetry reports the listener as `nfs`.

## Tests

- `SinglePortSuites`: one port for all versions, NFSv3 READDIR, NFSv4.0 PUTROOTFH, and an NFSv4.1 session on it, `PROG_MISMATCH` ranges, `PROG_UNAVAIL`, `NFS4ERR_MINOR_VERS_MISMATCH` with tag echo and empty results, precedence over illegal operations, NULL for both versions, `GARBAGE_ARGS`, option validation.
- `TransportInteropSuites`: the Linux kernel client mounts `vers=3` and `vers=4.0` through one port of one server and reads a file; `mount -o vers=4` against a server with 4.1 and 4.2 disabled negotiates down to 4.0. For `vers=4.1` and `vers=4.2` the cases verify that the kernel's COMPOUNDs reach the 4.1 or 4.2 handler (EXCHANGE_ID and CREATE_SESSION succeed there). The kernel's mount then stops because the NFSv4.1 server answers `RECLAIM_COMPLETE` and `SECINFO_NO_NAME` with `NFS4ERR_NOTSUPP`; the same happens on a dedicated NFSv4.1 port, so it is a limit of the NFSv4.1 implementation, not of port routing. The cases also pass with a full mount and read once those operations exist.
