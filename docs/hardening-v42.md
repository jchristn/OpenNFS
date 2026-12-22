# The NFSv4.2 listener

NFSv4.2 (RFC 7862) is NFSv4.1 plus OPTIONAL operations and attributes. OpenNFS serves minor version 2 with the same
COMPOUND executor, session table and state manager as minor version 1, so every operation REQUIRED in NFSv4.1 works in a
minor version 2 COMPOUND, on the dedicated NFSv4.2 port (`Nfs42Port`), on the single NFS port, and through
`OpenNfsTcpNfs42ServerHost`.

## What a minor version 2 COMPOUND gets

| Area | Behaviour | Reference |
| --- | --- | --- |
| Operations 3 to 58 | The NFSv4.1 implementation, unchanged (SEQUENCE, OPEN, READ, WRITE, LOCK, READDIR, SECINFO_NO_NAME, RECLAIM_COMPLETE and the rest) | RFC 7862 Section 1.2 |
| ALLOCATE, DEALLOCATE, READ_PLUS, SEEK | The host's `INfsSparse`; `NFS4ERR_NOTSUPP` when the host has none | RFC 7862 Sections 15.1, 15.4, 15.10, 15.11 |
| COPY, CLONE | The host's `INfsCopyClone`, intra-server only; `NFS4ERR_NOTSUPP` without one or for a COPY with `ca_source_server` | RFC 7862 Sections 15.2, 15.13 |
| IO_ADVISE | Accepted after the stateid check, no hints applied | RFC 7862 Section 15.5 |
| WRITE_SAME, COPY_NOTIFY, OFFLOAD_CANCEL, OFFLOAD_STATUS, LAYOUTERROR, LAYOUTSTATS | `NFS4ERR_NOTSUPP` | RFC 7862 Section 13 |
| Operation numbers above 71 | `OP_ILLEGAL` with `NFS4ERR_OP_ILLEGAL`, decoding stops | RFC 8881 Section 15.1.3.4 |
| Stateids of the NFSv4.2 data operations | Resolved like READ and WRITE: the current-stateid marker, special stateids, open mode (`NFS4ERR_OPENMODE`), grace (`NFS4ERR_GRACE`), lock conflicts, and `NFS4ERR_BAD_STATEID` for a stateid the server never issued | RFC 8881 Sections 8.2.3, 16.2.3.1.2 |
| Session limits | `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_REP_TOO_BIG` and `NFS4ERR_REP_TOO_BIG_TO_CACHE` from the session's channel attributes | RFC 8881 Section 2.10.6.4 |
| Client IDs | One client table for minor versions 1 and 2: the same owner and verifier get the same client ID, and the open, lock and session state of one minor version is usable from the other | RFC 8881 Section 2.4 |
| Authentication | The NFSv4.1 rules, including the reply for RPCSEC_GSS without a configured GSS processor | RFC 8881 Section 2.2.1.1 |

COPY is always synchronous and consecutive: the reply carries `cr_synchronous` and `cr_consecutive` true and the
server's write verifier, so clients never wait for a CB_OFFLOAD that would not come.

## Attributes

`supported_attrs` depends on the minor version of the COMPOUND:

| Attribute | Minor version 1 | Minor version 2 | Value |
| --- | --- | --- | --- |
| `clone_blksize` (77) | not supported | supported when the host implements `INfsCopyClone` | 1 (any byte range clones) |
| `space_freed` (78) | not supported | supported | the file's `space_used` |
| `change_attr_type` (79) | not supported | supported | `NFS4_CHANGE_TYPE_IS_UNDEFINED` (4) |
| `sec_label` (80) | not supported | not supported | |

GETATTR and READDIR omit attributes the minor version does not support, VERIFY and NVERIFY compare the supported ones,
and SETATTR of one of the three (they are read-only) is `NFS4ERR_INVAL` in minor version 2 and `NFS4ERR_ATTRNOTSUPP`
in minor version 1.

## Listeners

- Separate ports: the NFSv4.1 port answers minor version 2 with `NFS4ERR_MINOR_VERS_MISMATCH`, and the NFSv4.2 port
  answers minor versions 1 and 3 the same way. Both share one state manager; only one runs the lease loop.
- Single NFS port: one handler serves minor versions 1 and 2 (whichever are enabled).
- `OpenNfsTcpNfs42ServerHost.Start` and `CreateRequestHandler` keep their signatures. Each host or handler they create
  has its own state and serves minor version 2 only.

## Tests

`HardeningV42Suites` (src/Test.Shared/HardeningV42Suites.cs) runs each wire case on the dedicated NFSv4.2 port and on the
single NFS port:

- the NFSv4.1 REQUIRED operations a Linux mount and ordinary file work use, in minor version 2;
- the NFSv4.2 operations against real bytes, with forged stateids, no filehandle, a directory and a read-only open;
- one client ID and shared open state across minor versions 1 and 2;
- the session request and reply limits;
- `NFS4ERR_MINOR_VERS_MISMATCH` per listener, `supported_attrs` per minor version, and operations outside minor version 2;
- Docker: the Linux kernel client with `vers=4.2` (the NFSv4.1 workload of
  `scripts/interop/linux/nfs41-client-workload.sh` plus fallocate, SEEK_DATA/SEEK_HOLE and copy_file_range), and
  pynfs `nfs4.1/testserver.py --minorversion=2` compared with `scripts/interop/pynfs/nfs42-expected-failures.txt`.

The Docker cases skip when Docker or privileged containers are unavailable or `OPENNFS_SKIP_PRIVILEGED_INTEROP=1`.
Run them alone with:

```
dotnet run --project src/Test.Automated -c Release --framework net10.0 -- --suite HardeningV42Suites
```
