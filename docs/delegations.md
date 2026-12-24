# Delegations

A delegation lets one client cache a file and act on it locally until the server asks for it back. OpenNFS grants read and write file delegations over NFSv4.0 (RFC 7530 10.2 to 10.4), NFSv4.1 (RFC 8881 10.2 to 10.4) and NFSv4.2 (RFC 7862 13, the FDELG feature). Directory delegations (`GET_DIR_DELEGATION`) are not offered.

Delegations are **off by default**. A server without delegation settings grants none: `OPEN` returns `OPEN_DELEGATE_NONE` (NFSv4.1 and NFSv4.2 `OPEN_DELEGATE_NONE_EXT` with `WND4_NOT_SUPP_FTYPE` when the client asked for one), `WANT_DELEGATION` is `NFS4ERR_NOTSUPP`, and the server sends no callbacks.

## Turning them on

```csharp
OpenNfsServer server = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/export", "/srv/export")
    .UseDelegationSettings(new NfsDelegationSettings { Enabled = true })
    .Build();
```

`NfsDelegationSettings` is immutable once built. Every property is validated when it is set and throws `ArgumentOutOfRangeException` outside its range.

| Setting | Default | Range | Meaning |
| --- | --- | --- | --- |
| `Enabled` | `false` | | Grant delegations and send callbacks. |
| `AllowReadDelegations` | `true` | | Grant read delegations. |
| `AllowWriteDelegations` | `true` | | Grant write delegations (to an `OPEN` with write access and no conflicting open). |
| `UseCallbackGetAttributes` | `true` | | Answer another client's `GETATTR` of size or change on a write-delegated file with `CB_GETATTR` to the holder (RFC 7530 10.4.3, RFC 8881 10.4.3). When false, or when the holder does not answer, the delegation is recalled and the `GETATTR` gets `NFS4ERR_DELAY`. |
| `CallbackTimeout` | 5 s | 100 ms to 5 min | How long a callback (`CB_NULL`, `CB_RECALL`, `CB_GETATTR`, `CB_RECALL_ANY`) waits for its reply. A callback that gets no reply marks the callback path down. |
| `RecallRetryInterval` | 2 s | 100 ms to 5 min | How often a recall that got no reply is sent again, and how often the background pass runs. |
| `RecallTimeout` | null (the lease) | more than 0, at most 1 day | How long a recalled delegation may stay unreturned before it is revoked. The effective value is never less than the lease time (`GetEffectiveRecallTimeout`): RFC 7530 10.4.6 and RFC 8881 10.4.6 forbid revoking sooner. |
| `RemoteRecallPollInterval` | 1 s | 50 ms to 5 min | How often an instance reads recall requests that other instances recorded in the shared state store. |
| `MaximumDelegations` | 10000 | 1 to 10000000 | Delegations across all clients. |
| `MaximumDelegationsPerClient` | 1000 | 1 to 10000000 | Delegations per client. |

## When a delegation is granted

A delegation is granted at `OPEN` (and on NFSv4.1 and NFSv4.2 also by `WANT_DELEGATION`) only when all of these hold:

- delegations are enabled and the kind (read or write) is allowed;
- the client's callback path is proven: NFSv4.0 needs the `SETCLIENTID` callback address to have answered `CB_NULL` (RFC 7530 10.2.1); NFSv4.1 and NFSv4.2 need a backchannel bound to the session that answered `CB_NULL` with a callback security flavor the server can use (AUTH_NONE or AUTH_SYS, RFC 8881 18.36.3);
- no other client has the file open in a conflicting way, and no other client holds a conflicting delegation (a write delegation needs the file to be open by nobody else);
- the limits above are not reached (NFSv4.1 and NFSv4.2: `WND4_RESOURCE` and a `CB_RECALL_ANY` to the client, RFC 8881 20.6);
- the host's `INfsDelegations.AcquireDelegationAsync`, when the host implements it, does not answer `NfsDelegationKind.None`;
- the state store records it (`TryAddDelegationAsync`); a store shared by several instances refuses it while another instance has a conflicting open or delegation (see [clustering.md](clustering.md)).

The `permissions` ACE in every delegation grants nothing (access mask 0, empty principal), so clients keep checking access with `ACCESS` and the server keeps enforcing the export's access control (RFC 7530 10.4, RFC 8881 10.4).

NFSv4.1 and NFSv4.2 `OPEN` want flags are honoured (RFC 8881 18.16.3): `WANT_NO_DELEG` is `WND4_NOT_WANTED`, `WANT_CANCEL` is `WND4_CANCELLED`, a refused want gets `OPEN_DELEGATE_NONE_EXT` with the reason (`WND4_CONTENTION`, `WND4_RESOURCE`, `WND4_NOT_SUPP_UPGRADE`, `WND4_NOT_SUPP_DOWNGRADE`, `WND4_IS_DIR`, `WND4_NOT_SUPP_FTYPE`), never plain `OPEN_DELEGATE_NONE`.

A delegation belongs to the client, not to the open: it survives `CLOSE` and ends with `DELEGRETURN`, revocation, or the client's lease.

## Recall

A delegation is recalled with `CB_RECALL` when another client:

- opens the file in a conflicting way (`OPEN` with write access against a read delegation; any `OPEN` against a write delegation);
- writes it (`WRITE`), changes its attributes (`SETATTR`), removes it (`REMOVE`), renames it or renames another file over it (`RENAME`), or links to it (`LINK`);
- reads it with a special stateid, or through another open, while a write delegation is held (`READ`).

While the recall is outstanding the conflicting operation gets `NFS4ERR_DELAY` and the client retries (RFC 7530 10.4.4, RFC 8881 10.4.4). A recall that gets no reply is sent again every `RecallRetryInterval`. A delegation that is not returned within the effective recall timeout is revoked:

- NFSv4.0: the stateid is no longer accepted (`NFS4ERR_BAD_STATEID`, one of the errors RFC 7530 10.5 allows). While the client keeps renewing its lease after `RENEW` answered `NFS4ERR_CB_PATH_DOWN`, the revocation waits for a further recall timeout from that `RENEW` (RFC 7530 10.4.6).
- NFSv4.1 and NFSv4.2: the stateid is `NFS4ERR_DELEG_REVOKED`, and `SEQUENCE` reports `SEQ4_STATUS_RECALLABLE_STATE_REVOKED` until the client sends `FREE_STATEID` for it (RFC 8881 8.6.2, 18.46.3).

### Callback path

- NFSv4.0: the server opens a TCP connection to the `SETCLIENTID` callback address (`r_netid` `tcp` or `tcp6`), probes it with `CB_NULL` before it confirms the client, and sends `CB_COMPOUND` with minor version 0 and the client's `callback_ident`. When a callback gets no reply, `RENEW` of a client that holds delegations is `NFS4ERR_CB_PATH_DOWN` (RFC 7530 16.28.4).
- NFSv4.1 and NFSv4.2: the server uses the connections bound to the session's backchannel (`CREATE_SESSION4_FLAG_CONN_BACK_CHAN`, `BIND_CONN_TO_SESSION`), probes with `CB_NULL` after `CREATE_SESSION`, `BIND_CONN_TO_SESSION` and `BACKCHANNEL_CTL`, and sends `CB_COMPOUND` with `CB_SEQUENCE` first and the session's minor version. When a callback gets no reply, `SEQUENCE` reports `SEQ4_STATUS_CB_PATH_DOWN_SESSION` and `SEQ4_STATUS_CB_PATH_DOWN` until the client binds a working backchannel (RFC 8881 18.46.3).

A client whose callback path is down is granted no new delegations.

### Recall from outside NFS

A host that changes files through another protocol (SMB, S3, local access) or on another node must recall NFS delegations first (RFC 8881 10.2):

```csharp
NfsDelegationRecallResult result = await server.RecallDelegationsAsync(
    new NfsFileHandleTarget("/export", sourcePath),
    NfsDelegationRecallReason.External,
    cancellationToken);
```

The call does not wait. Call it again until `result.IsClear` is true, or proceed once the recall timeout has passed. `NfsDelegationRecallReason.Read` recalls write delegations only; every other reason recalls read and write delegations. `LocalOutstanding` counts this server's delegations still out, `RemoteOutstanding` those of other instances sharing the state store.

`ProcessDelegationRecallRequestsAsync` reads recall requests recorded by other instances at once; without it they are read every `RemoteRecallPollInterval`.

`INfsDelegations`, when the host implements it, is told about each grant decision (`AcquireDelegationAsync`), each recall (`RecallDelegationAsync`, with the reason) and each return (`ReturnDelegationAsync`).

## Reclaim after a restart

- `OPEN` with `CLAIM_PREVIOUS` and `delegate_type` `OPEN_DELEGATE_READ` or `OPEN_DELEGATE_WRITE` reclaims the open with that delegation during the grace period (RFC 7530 9.6.2, RFC 8881 10.2.1). When the callback path is not yet proven, the delegation is granted with `recall` set.
- NFSv4.1 and NFSv4.2 `WANT_DELEGATION` with `CLAIM_PREVIOUS` reclaims a delegation without an open.
- `CLAIM_DELEGATE_CUR` (and `CLAIM_DELEG_CUR_FH` on NFSv4.1 and NFSv4.2) opens a file under a delegation the client holds; it never grants a new delegation.
- `CLAIM_DELEGATE_PREV`, `CLAIM_DELEG_PREV_FH` and `DELEGPURGE` are `NFS4ERR_NOTSUPP`. The server keeps no delegation state across a client restart, which RFC 7530 16.5.4, RFC 8881 18.5.3 and RFC 8881 18.16.3 Table 19 allow; a new client incarnation loses its delegations.

## Several instances

Delegations are recorded in the state store. A store shared by several instances refuses a grant on one instance while another instance's client has a conflicting open or delegation, and a conflicting operation on one instance records a recall request that the granting instance reads and turns into `CB_RECALL`. See [clustering.md](clustering.md).

## Several listeners of one server

The NFSv4.0 listener, the NFSv4.1 listener and, when it runs on its own port, the NFSv4.2 listener each keep their own client IDs, opens and delegations, so a client of one is another client to the others. Before a listener grants a delegation it asks the other listeners of the same `OpenNfsServer` whether one of their clients has the file open, locked or delegated in a conflicting way, and refuses the grant if so (NFSv4.1 and NFSv4.2: `OPEN_DELEGATE_NONE_EXT` with `WND4_CONTENTION`). A conflicting `OPEN`, `WRITE`, `READ` or `SETATTR` with a special stateid, `REMOVE`, `RENAME` or `LINK` on one listener recalls the other listeners' delegations and gets `NFS4ERR_DELAY` until they are returned or revoked. A `GETATTR` of size or change on one listener recalls a write delegation held through another listener instead of sending `CB_GETATTR`. On the single NFS port NFSv4.1 and NFSv4.2 share one listener.
