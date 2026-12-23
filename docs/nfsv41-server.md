# NFSv4.1 server

OpenNFS serves NFSv4.1 (RFC 8881) over any `INfsFileSystem`. The Linux kernel client mounts it with
`mount -t nfs -o vers=4.1`, and pynfs `nfs4.1/testserver.py --minorversion=1` passes it apart from the tests
listed in `scripts/interop/pynfs/nfs41-expected-failures.txt`. Current counts are in
[interop-matrix.md](./interop-matrix.md).

## Enabling it

```csharp
OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
{
    EnableNfs41 = true,
    Nfs41Port = 4049,
    Nfs41LeaseTimeSeconds = 90,
};
```

With `UseSingleNfsPort` the NFSv4.1 handler serves COMPOUNDs with `minorversion` 1 on the single port
(see [single-nfs-port.md](./single-nfs-port.md)). RPC-with-TLS (`UseTls`) applies to the NFSv4.1 listener as to
the others ([rpc-with-tls.md](./rpc-with-tls.md)).

| Setting | Range | Default | Meaning |
| --- | --- | --- | --- |
| `Nfs41LeaseTimeSeconds` | 10 to 3600 | 90 | Lease time (RFC 8881 8.3), reported in `lease_time`. A client that sends no `SEQUENCE` for this long loses its client ID and state. |
| `Nfs41GracePeriodSeconds` | 0 to 3600 | 0 | Grace period after start (8.4.2). A single instance keeps no state across restarts, so the default is none. A grace period in the shared state store applies as well. |
| `Nfs41MaximumIoSize` | 4096 to 16777216 | 1048576 | `maxread` and `maxwrite`, and the basis of the channel maximums. |
| `Nfs41ImplementationDomain`, `Nfs41ImplementationName` | | `opennfs`, `OpenNFS NFSv4.1 server` | `eir_server_impl_id` in `EXCHANGE_ID`. |

Server owner and scope come from `OpenNfsServerBuilder.WithServerIdentity` ([server-identity.md](./server-identity.md)),
and the `WRITE` and `COMMIT` verifier from the server's write verifier provider.

The sample server reads `enableNfs41`, `nfs41Port`, `nfs41LeaseTimeSeconds` and `nfs41GracePeriodSeconds` from
`appsettings.json`; the test server has the `v41`, `nfs41port`, `nfs41lease` and `nfs41grace` commands.

Connections idle for four lease periods (at least five minutes) are closed.

## Operations

| Area | Operations | Notes |
| --- | --- | --- |
| Client ID and sessions (2.10, 18.33 to 18.37, 18.46, 18.50, 18.51) | `EXCHANGE_ID`, `CREATE_SESSION`, `DESTROY_SESSION`, `BIND_CONN_TO_SESSION`, `SEQUENCE`, `DESTROY_CLIENTID`, `RECLAIM_COMPLETE`, `BACKCHANNEL_CTL` | `EXCHGID4_FLAG_USE_NON_PNFS`; `SP4_NONE` state protection only. Full `EXCHANGE_ID` case table, `csa_sequence` replay, slot replay cache returning the cached reply bytes. No callbacks are sent. |
| Filehandles (18.8, 18.19 to 18.21, 18.27, 18.28) | `PUTFH`, `PUTROOTFH`, `PUTPUBFH`, `GETFH`, `SAVEFH`, `RESTOREFH` | `PUTPUBFH` is the root. |
| Namespace (18.4, 18.9, 18.13, 18.14, 18.23 to 18.26) | `LOOKUP`, `LOOKUPP`, `CREATE`, `REMOVE`, `RENAME`, `LINK`, `READLINK`, `READDIR` | `CREATE` of `NF4FIFO`, `NF4SOCK`, `NF4BLK` and `NF4CHR` goes through `INfsSpecialFiles`; a type the host cannot create is `NFS4ERR_BADTYPE` (18.4.3). `READDIR` cookies 0 to 2 are reserved. |
| Attributes (5, 18.1, 18.7, 18.15, 18.30, 18.31) | `GETATTR`, `SETATTR`, `VERIFY`, `NVERIFY`, `ACCESS` | Unsupported attributes are left out of the reply bitmap. `SETATTR` of an unsupported or read-only attribute is `NFS4ERR_ATTRNOTSUPP` or `NFS4ERR_INVAL`. ACLs when the host implements `INfsAcls`. |
| I/O (18.22, 18.32, 18.3) | `READ`, `WRITE`, `COMMIT` | |
| State (8, 9, 18.2, 18.10 to 18.12, 18.16, 18.18, 18.38, 18.48) | `OPEN`, `OPEN_DOWNGRADE`, `CLOSE`, `LOCK`, `LOCKT`, `LOCKU`, `TEST_STATEID`, `FREE_STATEID` | All claims except delegation claims; `EXCLUSIVE4_1`; current stateid (16.2.3.1.2). Byte-range locks go through `INfsLocking` when the host implements it. |
| Security (2.6.3, 18.29, 18.45) | `SECINFO`, `SECINFO_NO_NAME` | AUTH_SYS, plus the Kerberos V5 triples when a usable RPCSEC_GSS mechanism is registered ([hardening-gss.md](./hardening-gss.md)). The current filehandle is consumed on success. |
| Not supported | `GETDEVICEINFO`, `GETDEVICELIST`, `LAYOUTGET`, `LAYOUTCOMMIT`, `LAYOUTRETURN`, `GET_DIR_DELEGATION`, `WANT_DELEGATION`, `DELEGPURGE`, `OPENATTR` | `NFS4ERR_NOTSUPP`. `SET_SSV` is `NFS4ERR_INVAL` (no `SP4_SSV` client IDs). |
| MNI in minor version 1 | `OPEN_CONFIRM`, `RELEASE_LOCKOWNER`, `RENEW`, `SETCLIENTID`, `SETCLIENTID_CONFIRM` | `NFS4ERR_NOTSUPP`. |

No delegations are granted. `OPEN` returns `OPEN_DELEGATE_NONE`, or `OPEN_DELEGATE_NONE_EXT` with a reason when the
client expressed a delegation want (18.16.3). `DELEGRETURN` is `NFS4ERR_BAD_STATEID`.

## Host calls

Every host call made for an NFSv4.1 COMPOUND carries an `NfsCallerContext` with `ProtocolVersion` 4, `MinorVersion` 1,
the session ID and client ID after `SEQUENCE`, the AUTH_SYS credential, and `NfsTransportKind.Tls` with the client
certificate on RPC-with-TLS connections. Hosts that implement `INfsObjectIdentity` get parents, export membership and
identity-keyed state as on NFSv4.0, and `INfsDirectoryPaging` serves `READDIR`. See
[hosting-a-custom-filesystem.md](./hosting-a-custom-filesystem.md).

## Clustering

Client records, opens, share reservations, lock owners, the grace period and reclaim records go through
`INfsStateStore`. See the NFSv4.1 section of [clustering.md](./clustering.md).

## Testing

- Touchstone `NfsV41ServerSuites` (wire cases, the Linux kernel workload and pynfs in Docker) and the NFSv4.1 cases in
  `ClusterStateSuites`: `dotnet run --project src/Test.Automated -c Release -f net10.0 -- --suite NfsV41ServerSuites`.
- The TLS caller-context case needs TLS 1.3 (Linux; Windows is untested); on macOS run it with
  `scripts/interop/tls/run-tls-suites-in-linux.sh`.
- The Docker harness is described in [nfs41-interop.md](./nfs41-interop.md).
