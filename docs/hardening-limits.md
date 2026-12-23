# State and cache limits

Every piece of per-client state the server keeps has a bound. The bounds live on
`NfsStateSettings.Limits` (`NfsStateLimits`); each is set with an object initializer and
validated when set (`ArgumentOutOfRangeException` outside the range).

```csharp
OpenNfsServer server = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/export", "/srv/export")
    .UseStateSettings(new NfsStateSettings
    {
        Limits = new NfsStateLimits
        {
            MaximumClients = 1024,
            MaximumSessionReplyCacheBytes = 64L * 1024L * 1024L,
        },
    })
    .Build();
```

Each bound is checked before anything is allocated, so a refused request leaves no
partial state behind.

## Settings

| Setting | Default | Range | Bounds |
|---|---|---|---|
| `MaximumClients` | 4096 | 1 to 1048576 | NFSv4.0 and NFSv4.1 client records, confirmed and unconfirmed, per protocol |
| `MaximumOpenOwnersPerClient` | 4096 | 1 to 1048576 | open-owners of one client |
| `MaximumOpensPerClient` | 16384 | 1 to 1048576 | open stateids of one client |
| `MaximumLockOwnersPerClient` | 4096 | 1 to 1048576 | lock-owners of one client (NFSv4.1: also its lock stateids) |
| `MaximumLockRangesPerOwner` | 4096 | 1 to 1048576 | byte ranges one lock-owner holds on one file, after adjacent ranges of the same type merge |
| `MaximumSessionsPerClient` | 16 | 1 to 1024 | NFSv4.1 sessions of one client |
| `MaximumSlotsPerSession` | 64 | 1 to 1024 | fore-channel slots (`ca_maxrequests`) of one session |
| `MaximumConnectionsPerSession` | 64 | 1 to 4096 | connections bound to one session |
| `MaximumSessionReplyCacheBytes` | 256 MiB | 64 KiB to 64 GiB | reply cache reserved by all sessions together |
| `MaximumDuplicateRequestEntries` | 4096 | 1 to 1048576 | NFSv3 duplicate request cache entries |
| `MaximumDuplicateRequestBytes` | 32 MiB | 64 KiB to 64 GiB | NFSv3 duplicate request cache bytes |

The lock-range bound is enforced by the state store, so the default
`InMemoryNfsStateStore` takes it from the settings. A store you construct yourself takes
it through `new InMemoryNfsStateStore(maximumLockRangesPerOwner)`.

## What a client sees at a bound

NFSv4.0 has one error for this, `NFS4ERR_RESOURCE`, and RFC 7530 lists it for
SETCLIENTID, OPEN and LOCK. NFSv4.1 does not define `NFS4ERR_RESOURCE` at all, so each
operation gets an error that RFC 8881 lists for it.

| Bound | NFSv4.0 | NFSv4.1 |
|---|---|---|
| Clients | SETCLIENTID: `NFS4ERR_RESOURCE` (RFC 7530 16.33) | EXCHANGE_ID: `NFS4ERR_DELAY` (RFC 8881 18.35, 15.1.1.3) |
| Sessions per client | | CREATE_SESSION: `NFS4ERR_NOSPC` (RFC 8881 18.36.4) |
| Slots per session | | `ca_maxrequests` is lowered (RFC 8881 18.36.3); a higher slot gets `NFS4ERR_BADSLOT` |
| Reply cache bytes | | slots are lowered to what the budget affords; with no room for one slot, CREATE_SESSION gets `NFS4ERR_NOSPC` (RFC 8881 18.36.4) |
| Connections per session | | BIND_CONN_TO_SESSION: `NFS4ERR_DELAY` (RFC 8881 18.34); SEQUENCE on another connection is still served, unbound |
| Opens, open-owners | OPEN: `NFS4ERR_RESOURCE` (RFC 7530 16.16) | OPEN: `NFS4ERR_NOSPC` (RFC 8881 18.16), before the file is created |
| Lock-owners, lock ranges | LOCK: `NFS4ERR_RESOURCE` (RFC 7530 16.10) | LOCK: `NFS4ERR_DELAY` (RFC 8881 18.10; `NFS4ERR_DENIED` would report a conflict that does not exist) |
| Lock ranges (NLM) | | `NLM4_DENIED_NOLOCKS` |

Before refusing, the server makes room where it can without taking anything a client
relies on:

- Client records: expired leases are reaped first, then the oldest unconfirmed record
  that holds no state is replaced. Its owner sees `NFS4ERR_STALE_CLIENTID` on
  SETCLIENTID_CONFIRM or CREATE_SESSION and starts again.
- Open-owners: owners with no open state left are released (NFSv4.0 after a lease of
  idleness, so seqid replay still works; NFSv4.1 at once, since sessions replace seqids).
- NFSv4.1 lock-owners with no lock stateid left are released.

## Duplicate request caches

The NFSv3 duplicate request cache keeps replies to the non-idempotent procedures only
(SETATTR, WRITE, CREATE, MKDIR, SYMLINK, MKNOD, REMOVE, RMDIR, RENAME, LINK; RFC 1813
Section 4.11), within the entry and byte bounds above, evicting the oldest first. A reply
larger than the byte bound is not cached. `RpcReplayCache<TKey, TValue>` takes the same
bounds for other programs.

The NFSv4.1 slot reply cache is bounded per session by `ca_maxresponsesize_cached`
times the slots granted, and across sessions by `MaximumSessionReplyCacheBytes`. Each
slot reserves at least 512 bytes.

## Lease expiry

When a lease runs out, all of the client's state goes: the client record, its sessions
and their slot caches and reply-cache reservations, open-owners, opens, lock-owners,
every range each lock stateid still holds (host and store locks), delegations, and files
kept alive only by its opens (RFC 7530 Section 9.6.3, RFC 8881 Section 8.4.3).

NFSv4.0 sweeps expired state every quarter lease (at least once a second) whether or
not requests arrive. NFSv4.1 sweeps from its host and on EXCHANGE_ID and CREATE_SESSION.
