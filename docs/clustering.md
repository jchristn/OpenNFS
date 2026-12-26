# Running OpenNFS instances as a cluster

This guide is for host authors who run several OpenNFS server instances behind a load balancer and want clients to see one server: a lock or share reservation taken through one instance must hold on every other instance, and when an instance restarts or dies its clients must be able to reclaim their state on a surviving instance.

OpenNFS does this with two pieces in `OpenNFS.Server.State`:

- `INfsStateStore`, the pluggable store of the lock and open state that other instances must see. Every instance of a cluster is given the same store.
- `NfsClusterGraceCoordinator`, a protocol-neutral object the host calls when it learns that an instance restarted or failed. It puts the whole cluster into a grace period.

A single server needs neither. By default each server gets a private `InMemoryNfsStateStore` and behaves exactly as before.

## Configuring an instance

```csharp
INfsStateStore store = ...; // the same store object or backing database on every instance

OpenNfsServer server = new OpenNfsServerBuilder()
    .UseFileSystem(fileSystem)
    .AddExport("/", exportRoot)
    .UseStateSettings(new NfsStateSettings
    {
        Store = store,
        InstanceId = "nfs-a",                  // stable across restarts of this instance
        GracePeriod = TimeSpan.FromMinutes(5), // the default
    })
    .Build();
```

`NfsStateSettings` (also settable through `OpenNfsServerSettings.State`):

| Property | Default | Meaning |
| --- | --- | --- |
| `Store` | null: a private `InMemoryNfsStateStore` per settings object (`ResolvedStore`) | The shared state store. |
| `InstanceId` | a new GUID | Identifies this instance in the store. At most `MaximumInstanceIdLength` (256) characters. Give each instance a stable id so that, after a restart, the coordinator can find the state the previous process held. |
| `GracePeriod` | `DefaultGracePeriod`, 5 minutes | Grace duration for recovery started by this instance. Greater than zero and at most `MaximumGracePeriod` (1 day). RFC 7530 section 9.6.2 requires at least the lease time (90 seconds by default). |
| `LockConflictScope` | `OtherInstances` | Which byte-range locks the store arbitrates. `OtherInstances`: the host's `INfsLocking` keeps deciding conflicts between clients of the same instance and the store decides conflicts with other instances. `AllInstances`: the store decides every conflict; use it when the host lock manager grants everything. |

Requirements on the cluster:

- Every instance serves the same objects. For hosts that implement `INfsObjectIdentity`, the store keys file state by the object's stable identity (`NfsFileHandleIdentity`, see below), so the instances only need to return the same identity for the same object. For path-based hosts, every instance must expose the same export paths over the same source paths.
- Every instance resolves every other instance's filehandles. The default `IntrinsicHandleProvider` puts a short target in the handle itself, authenticated with the server's filehandle secret, so any instance configured with the same secret (`UseFileHandleSecret` or `UseFileHandleSecretFile`) can decode it; with the default random secret per instance no other instance can. A longer target gets a digest handle, which only the process that issued it can resolve, so a client that fails over would get `NFS4ERR_STALE` for it. `DurableFileHandleProvider` keeps its handles in a state directory that one instance owns, so other instances cannot resolve them either. Give every instance the same `IFileHandleProvider`, one whose handles all instances can resolve (for example, a host-defined short stable id). See [filehandles.md](./filehandles.md).
- Clocks are synchronized (NTP). Lease expiry and grace periods in the store are absolute UTC times.
- The load balancer should keep a client on one instance while that instance is alive (source-IP affinity). A client that moves to another live instance is treated as a new client there (see Limitations).

## What is shared and what stays per instance

Shared through the store:

- Client records (`NfsStateClient`): client key, client identity (for NFSv4.0, `nfs4.0:` plus the hex of the `nfs_client_id4` id string), the owning instance, the protocol, and the lease expiry (`ExpiresUtc`).
- Opens with their share access and deny bits (`NfsStateOpen`).
- Byte-range locks (`NfsStateLock`) from NLM, NFSv4.0, and NFSv4.1 (the latter through the host lock path, see below), and NFSv4.0 and NFSv4.1 lock owners (`UpsertLockOwnerAsync`), used for reclaim checks.
- Delegations (`NfsStateDelegation`) and recall requests.
- Reclaim records: what each client held when its instance entered grace.
- The grace period (`NfsGracePeriod`).
- NFSv3 clients that hold locks (`NfsStateMonitoredClient`) and the notifications still to be sent to them (`NfsStateClientNotification`), when the store implements those methods. See [NFSv3 locks](#nfsv3-locks).

Per instance, in memory:

- NFSv4.0 stateids, open-owner and lock-owner sequence ids, replay state, `SETCLIENTID` confirmation verifiers, and callback channels.
- Delegation recall over the callback channel. Delegations stay per instance, but they are recorded in the store (`TryAddDelegationAsync`): the store refuses a delegation while a client of another instance holds a conflicting open, lock or delegation, and answers a conflicting open on another instance with a recall request (the opener gets `NFS4ERR_DELAY` and retries). A `WRITE`, `READ` or `SETATTR` with a special stateid, a `REMOVE`, `RENAME` or `LINK`, and `OpenNfsServer.RecallDelegationsAsync` record recall requests for other instances' conflicting delegations through `RequestDelegationRecallAsync`. Each instance reads the requests meant for it (`GetRecallRequestsAsync`) every `NfsDelegationSettings.RemoteRecallPollInterval`, or at once when the host calls `OpenNfsServer.ProcessDelegationRecallRequestsAsync`, and sends `CB_RECALL`. See [delegations.md](delegations.md).
- The NLM blocked-lock queue, NLM share reservations, and `SM_MON` registrations.
- The host's own lock manager state.

## File keys

`NfsStateFileKeys` builds the keys the store compares:

- For hosts that implement `INfsObjectIdentity`: `NfsStateFileKeys.Create(NfsFileHandleIdentity)`, which is `id|`, the scheme length, the scheme, and the value. The key never contains a local path, so a store can persist it and compare it across instances. Identity keys compare ordinally.
- For path-based hosts: `NfsStateFileKeys.Create(exportPath, sourcePath)`, the export path, `|`, and the full source path. Path keys compare case-insensitively.

Compare keys with `NfsStateFileKeys.AreSame` or `NfsStateFileKeys.Comparer`. For hosts with opaque identity, OpenNFS retains an object (`INfsObjectIdentity.RetainObjectAsync`) on its first OPEN and releases it (`ReleaseObjectAsync`) on the final CLOSE or when the client's lease ends, including when the store's lease for one of the instance's clients ends.

### Path keys after a rename or a removal while open

A path key names a path, so OpenNFS moves it when the object moves. After every rename it makes, and before it removes or replaces a file that clients still hold open (see "Files removed while open" in [filehandles.md](./filehandles.md)), an instance calls `MoveSourcePathStateAsync`, which moves the opens, locks, lock owners, and delegations recorded under the old path (and under every path below it) to the new one, and records the move. Before and after every request it handles, each instance reads the moves other instances recorded (`GetSourcePathMovesAsync`) and moves the state it keeps in memory for its own clients. Before a removal or a replacing rename, an instance asks `HasStateForSourcePathAsync` whether any instance's client still has the file open or locked. A store that does not implement these default methods leaves state on the old path and lets an instance see only its own clients' opens. Identity keys never move.

## Conflict detection

The store's conflict checks must be atomic: `TryAddOpenAsync` and `TryAcquireLockAsync` check and record in one step, so two instances cannot both win (RFC 7530 sections 9.9 and 16.10; NLM per the Open Group XNFS specification and RFC 1813). A conflict detected only by the store is reported to the client exactly like a local one: `NFS4ERR_SHARE_DENIED`, `NFS4ERR_DENIED` with the holder in `LOCK4denied`, NLM `LCK_DENIED`, or `LCK_BLOCKED` for a blocking NLM request (the Linux client then polls).

The order for a byte-range lock is: the host's `INfsLocking` first, then the store. If the store refuses, OpenNFS undoes the host lock. A release goes to both.

`InMemoryNfsStateStore` is a complete, thread-safe implementation that applies POSIX range semantics (a lock owner's ranges are merged, split, upgraded, and downgraded). It is the reference for a shared implementation and is enough for several instances in one process. A cross-process store (a database, a coordination service) implements the same contract; the XML documentation of `INfsStateStore` states it method by method.

## Leases

Each instance keeps its clients' lease in memory and writes `ExpiresUtc` to the store as the last renewal plus the lease plus a quarter lease, refreshing it at most every eighth of a lease. A client whose store lease has ended is ignored by every conflict check, so its locks and share reservations stop blocking other instances even if its instance died without cleaning up. Instances remove expired client records at most once per lease window (`RemoveExpiredClientsAsync`; the coordinator exposes the same call for hosts that want to run it on a timer).

## Grace periods

```csharp
NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);

// Health check says nfs-a is gone:
await coordinator.ReportInstanceFailedAsync("nfs-a", cancellationToken: ct);

// nfs-a came back as a new process with the same InstanceId (call before it accepts traffic):
await coordinator.ReportInstanceRestartedAsync("nfs-a", cancellationToken: ct);
```

`BeginGraceAsync` (which both reports call) does the following in the store:

1. Records the state each unexpired client of the named instances held (its opens, lock owners, and byte-range locks with their ranges) as reclaim records, keyed by client identity. NLM locks of those instances are recorded too, under the identity `nlm:` plus the NLM caller name (`NfsStateClientIdentities.CreateNlm`).
2. Removes that state, so it no longer blocks anyone.
3. Starts a grace period, or extends the active one. If the previous grace period had already ended, its unused reclaim records are discarded first: a client that did not reclaim in one grace period cannot reclaim in the next (RFC 7530 section 9.6.3.4.2).

During the grace period every instance (RFC 7530 sections 9.6.2 and 9.6.3):

- refuses non-reclaim OPEN, LOCK, and LOCKT with `NFS4ERR_GRACE`, and non-reclaim NLM LOCK and TEST with `LCK_DENIED_GRACE_PERIOD`;
- accepts NFSv4.0 reclaims (OPEN with `CLAIM_PREVIOUS`, LOCK with `reclaim`) only for state the store's reclaim records say the client held. Anything else gets `NFS4ERR_RECLAIM_BAD`, and a reclaim that conflicts with state already granted gets `NFS4ERR_RECLAIM_CONFLICT`;
- accepts NLM LOCK with `reclaim` set, arbitrated against the store like any other lock (NLM carries no record of prior state to check against). `NfsStateSettings.NlmReclaimPolicy` can be stricter, see [NFSv3 locks](#nfsv3-locks);
- refuses NFSv4.0 and NFSv4.1 READ, WRITE, and SETATTR that changes the size with `NFS4ERR_GRACE`, and NFSv3 READ, WRITE, and SETATTR of size with `NFS3ERR_JUKEBOX` (NFSv3 has no grace error; JUKEBOX tells the client to retry, RFC 1813 section 2.6), when a reclaim record of another client could conflict with them: a share reservation that denies the access, or a byte-range lock that overlaps the bytes and is exclusive (or any lock, for a write). A SETATTR of size covers every byte from the smaller of the old and new size to the end of the file. NFSv4.2 (RFC 7862) keeps the NFSv4.1 rule: `READ_PLUS` is checked as a read, `ALLOCATE` and `DEALLOCATE` as writes of their range, and `COPY` and `CLONE` as a read of the source range and a write of the destination range (a count of 0 covers every byte to the end of the file); each gets `NFS4ERR_GRACE` on a conflict. The NFSv4.2 listener has no `OPEN` or locks of its own, so its clients never own reclaim records and every conflicting record counts. NFSv4.2 `READ`, `WRITE`, `SETATTR`, and `WRITE_SAME` are not served by that listener (`NFS4ERR_NOTSUPP`), and an operation the host does not support stays `NFS4ERR_NOTSUPP` during grace. All other I/O is served. RFC 7530 section 9.6.2 (and RFC 8881 section 8.4.2) allow this when the server can show that no state reclaimed later would have prevented the I/O. OpenNFS does not enforce byte-range locks on I/O itself, but the host file system may, so locks are counted.

The requesting client's own reclaim records never refuse its I/O. For NFSv4.0 the client is identified by its stateid; for NFSv4.1 by the client ID of its session (`nfs4.1:` plus the hex of `co_ownerid`); for NFSv3 by its AUTH_SYS machine name, which the Linux client sets to the same node name it sends as the NLM caller name. Records stay until the grace period ends or `CompleteReclaimAsync` drops the client's records, so another client's conflicting I/O stays refused for the rest of the grace period even after the owner has reclaimed.

A store answers this through `INfsStateStore.HasReclaimableConflictAsync`. `InMemoryNfsStateStore` implements it from its reclaim records. The interface's default implementation, used by a store that does not override it, refuses all I/O while a grace period is active. That is correct but slow; a store that keeps lock ranges should override it.

Outside a grace period a reclaim gets `NFS4ERR_NO_GRACE`.

A client whose instance died reconnects through the load balancer to a surviving instance, sends `SETCLIENTID` with the same client id string, and reclaims there. The grace period ends at `EndsUtc`, or earlier when the host calls `EndGraceAsync`, or `CompleteClientReclaimAsync(identity, endGraceWhenAllComplete: true)` once every client with reclaim records is done (for NFSv4.0, the client's `RECLAIM_COMPLETE` equivalent is the host's decision; NFSv4.0 has no such operation).

Give every instance the same leases (`Nfs40LeaseTimeSeconds`, `Nfs41LeaseTimeSeconds`), and a grace period at least as long as the longest.

## NFSv3 locks

An NFSv4 client learns from the errors it gets that the server lost its state. An NFSv3 client does not: it goes on believing it holds its locks until the server's status monitor sends it `SM_NOTIFY` (NSM, X/Open XNFS Chapter 11). Without that call, a second client gets the same lock after the grace period, and both believe they hold it.

NLM is served only when the server has a locking capability. A host without a lock manager calls `UseStateStoreLocking()`: the store then arbitrates the locks of every instance and of both protocols.

OpenNFS splits the work so that any process can send the call, also when the one that granted the locks is dead:

1. Before a server grants an NLM `LOCK`, it records the client in the store (`UpsertMonitoredClientAsync`): the NLM caller name, the address the client called from, the address of the server the client used, and the client's NSM state number. When the store throws, the lock is refused with `NLM4_DENIED_NOLOCKS`. The record is written again about once a minute while the client goes on locking.
2. `NfsClusterGraceCoordinator.ReportInstanceFailedAsync` and `ReportInstanceRestartedAsync` turn the records of the named instances into pending notifications (`CaptureMonitoredClientsAsync`) once the grace period has begun.
3. `NfsStatusNotifier` sends them:

```csharp
await coordinator.ReportInstanceFailedAsync("node-1", gracePeriod);
NfsStatusNotifier notifier = new NfsStatusNotifier(store, new NfsStatusNotifierSettings
{
    ServerNames = new[] { "nfs.example.com" },
});
IReadOnlyList<NfsStatusNotificationResult> results = await notifier.SendPendingAsync(cancellationToken);
```

`SendPendingAsync` asks the client's rpcbind for its status monitor, sends the call over UDP (TCP when UDP gets no answer), and repeats it for up to `RetryDuration` (15 minutes) after the capture. A notification stays in the store until it is delivered or given up, so another process can finish the work of one that stopped. Run it in the background: it returns when the last client has answered.

What a Linux client needs, checked against nfs-utils 2.6.2 and the kernel client:

- **The name.** The client looks for the server in the call's `mon_name`, which must be the address it mounted, or in the source address of the call. The recorded server address is sent first. Behind a NAT, or a load balancer without the PROXY protocol ([transport-limits.md](transport-limits.md)), the server does not see the address the client used; list it, and any host name clients mount by, in `ServerNames`. `SourceAddress` binds the sender to a floating address.
- **The state number.** A client ignores a number it has already seen from this server. The store hands out a new odd number for each capture.
- **Order.** Send only after the grace period began. The client reclaims at once, and a reclaim that is refused is dropped for good (`lockd: failed to reclaim lock` in its log), not repeated. It does not matter if the server's address still leads nowhere: the client keeps trying to reach it. But the address must lead to a surviving instance before the grace period ends.
- **rpcbind.** The client asks the server's rpcbind for the NLM port again before it reclaims. Set `OpenNfsServerApplicationOptions.EnableRpcBind` when the machine runs none.
- **Reachability.** The client's rpcbind (port 111) and status monitor (a random port unless configured) must accept calls from the notifier.

The other direction: a client that restarted sends `SM_NOTIFY` itself, and the server releases the locks the client held, on every instance. The call counts only when it comes from the address the client locked from and carries another state number than the locks did. Linux clients send it over UDP, so set `EnableNsmUdp`, with a fixed `NsmPort` if a firewall is in between.

`NfsStateSettings.NlmReclaimPolicy` decides which reclaims are granted. `Accept`, the default, takes any that conflicts with no lock. `RequireGracePeriod` refuses reclaims outside a grace period, as a Linux server does. `RequireNoOtherHolder` also refuses a reclaim of a range that another client held and has not reclaimed yet; the store must implement `HasReclaimableConflictAsync`.

A store that wraps or replaces `InMemoryNfsStateStore` must implement all six monitored-client methods together; their defaults record nothing, and then no client is notified.

## NFSv4.1

NFSv4.1 (RFC 8881) shares the same state through the store:

- Client records: written when `CREATE_SESSION` confirms the client ID, with the identity `nfs4.1:` plus the hex of `co_ownerid` and the protocol `nfs4.1`; renewed like NFSv4.0 leases (SEQUENCE renews the local lease) and removed on `DESTROY_CLIENTID`, on replacement by a new incarnation, and on lease expiry. The store client key is the instance id, `|`, and the host lock owner's caller name (`nfs41:` plus the client ID in hex), so byte-range locks that the host lock path records belong to the same client.
- Opens and share reservations: an `OPEN` is checked and recorded with `TryAddOpenAsync` (an upgrade by the same open owner re-records the same open key with the combined bits); a conflict with another instance is `NFS4ERR_SHARE_DENIED`, `NFS4ERR_DELAY` for a delegation conflict, or `NFS4ERR_RECLAIM_CONFLICT` for a reclaim, and the local open is undone. `OPEN_DOWNGRADE` updates the record and `CLOSE` removes it. Files are keyed with `NfsStateFileKeys.Create`, by the opaque identity for hosts that implement `INfsObjectIdentity`.
- Lock owners: recorded when a `LOCK` is granted, for reclaim checks.
- Grace: the grace period is read from the store (`GetGracePeriodAsync`) before every `OPEN`, `LOCK`, `LOCKT`, and `RECLAIM_COMPLETE`. During grace non-reclaim `OPEN`, `LOCK`, and `LOCKT` get `NFS4ERR_GRACE` (RFC 8881 section 8.4.2).
- Grace I/O: `READ`, `WRITE`, and `SETATTR` of size follow the rule above, through `HasReclaimableConflictAsync`. During an instance's own grace period after a restart (`Nfs41GracePeriodSeconds`), the only record of what clients held is the files each client had open, so I/O on a file that another client held and has not yet finished reclaiming (no `RECLAIM_COMPLETE`) gets `NFS4ERR_GRACE`; I/O on other files is served.
- Reclaims (`OPEN` with `CLAIM_PREVIOUS`, `LOCK` with `reclaim`): accepted during grace, before the client's `RECLAIM_COMPLETE`, only for state the store's reclaim records say the client held (`NFS4ERR_RECLAIM_BAD` otherwise); outside grace or after `RECLAIM_COMPLETE` they get `NFS4ERR_NO_GRACE` (RFC 8881 sections 8.4.3 and 18.51.3).
- `RECLAIM_COMPLETE` (RFC 8881 section 18.51): completes the client's reclaim in the store (`CompleteReclaimAsync`), and when no client has reclaim records left it ends the cluster grace period, as `NfsClusterGraceCoordinator.CompleteClientReclaimAsync(identity, endGraceWhenAllComplete: true)` does.

NFSv4.1 client IDs, stateids, and session IDs begin with a random 32-bit epoch, so they are unique across the instances of a cluster. Sessions, slots and their reply caches, and stateid sequence numbers stay per instance: a client that moves to another instance creates a new session there.

The NFSv4.1 lease and the optional local grace period at start (`OpenNfsServerApplicationOptions.Nfs41LeaseTimeSeconds` and `Nfs41GracePeriodSeconds`) are per instance; a cluster grace period begun through the coordinator applies to NFSv4.1 on every instance.

## Taking state away from an NFSv4 client

An administrator can end an open, a lock, or all of a client's state (RFC 7530 Section 9.8, RFC 8881 Section 8.5). `OpenNfsServer` does it by the keys the host sees in its state store:

```csharp
// One open, and the locks taken through it.
await server.RevokeOpenAsync(open.OpenKey, cancellationToken);

// The locks of one owner on one file. They share a stateid, so every range goes.
await server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken);

// Every open, lock and delegation of a client. Its client ID and sessions stay.
NfsStateRevocationResult result = await server.RevokeClientAsync(client.ClientKey, cancellationToken);
```

- Call it on the instance that serves the client: `InstanceId` of the `NfsStateOpen`, `NfsStateLock` or `NfsStateClient`. On another instance the result is empty and nothing changes. If the instance is gone, its state is not revoked but recovered; see [Grace periods](#grace-periods).
- The records leave the state store and the locks leave the host's lock manager before the call returns. The host has nothing to clean up. An `InvalidOperationException` means the store could not be written; the client has lost the state all the same.
- The client gets `NFS4ERR_ADMIN_REVOKED` for the stateid. It may open the file and lock again at once, since revocation does not lock anybody out.
- Over NFSv4.1 and 4.2 `SEQUENCE` also carries `SEQ4_STATUS_ADMIN_STATE_REVOKED` until the client has freed every revoked stateid with `FREE_STATEID`. Freeing an open frees its locks.
- NFSv3 locks are not found here. Release them in the store and in the host's lock manager; NLM has no way to tell the client.

**Linux clients: set `NfsStateSettings.ReportRevokedState` to false.** A Linux NFSv4.1 or 4.2 client that gets the `SEQUENCE` flag gives up every lock it holds on the server, including locks on other files that were not revoked. It does not free the revoked lock, so the flag stays and the client loses the locks it takes later, too (kernel 7.0, `nfs4_state_start_reclaim_nograce` and `nfs4_clear_open_state`). With the setting off it finds out from `NFS4ERR_ADMIN_REVOKED` when it uses the state, frees the stateid and keeps the rest. The default is true because RFC 8881 Section 18.46.3 defines the flag that way. A program that wrote under a revoked lock gets `EIO` until it closes the file, in both cases.

## Limitations

- A process that restarts with the default in-memory store has no reclaim records and starts no grace period of its own. Only a grace period begun through the store (`NfsClusterGraceCoordinator`) refuses I/O.
- A client that moves to another instance while its first instance is still alive starts over there as a new client: its old state is held until its old lease ends.
- Remote delegation recall is polled: an instance reads the store's recall requests every `NfsDelegationSettings.RemoteRecallPollInterval` (default 1 s) and on each request it handles, so the conflicting operation on the other instance gets `NFS4ERR_DELAY` for at least that long. A host whose store can notify can call `OpenNfsServer.ProcessDelegationRecallRequestsAsync` when a request arrives.
- A store that does not implement `RequestDelegationRecallAsync` (a default interface method that records nothing) leaves other instances' delegations in force when a client writes with a special stateid or changes the namespace.
- NLM locks are reclaimed after a grace started by the host's report; OpenNFS does not detect a failed peer on its own. The host's health checks drive `ReportInstanceFailedAsync`, and the host runs `NfsStatusNotifier`.
- A client whose NSM state changed without an `SM_NOTIFY` reaching the server keeps its old locks until it unlocks them, sends `NLM4_FREE_ALL`, or the host removes them from the store.
