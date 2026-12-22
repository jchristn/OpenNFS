# Server identity and write verifier

## NFSv4.1 server owner and scope

NFSv4.1 clients identify a server by what `EXCHANGE_ID` returns (RFC 8881 Sections 2.10.4 and 2.10.5):

- `so_major_id` and `eir_server_scope`: two servers with the same major ID and scope share state, so a client can trunk sessions across them (clientid trunking) and a lock or open made through one is valid through the other.
- `so_minor_id`: servers with the same major ID and the same minor ID are the same server; a client may add connections to an existing session there (session trunking).
- A change in `so_major_id` or scope after a reboot tells clients that their state is gone and must be reclaimed or recreated.

By default OpenNFS reports the UTF-8 bytes of `OpenNfsServerSettings.ServerName` as both major ID and scope, and minor ID 1. Set them explicitly with `WithServerIdentity`:

```csharp
OpenNfsServer server = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/data", "/srv/data")
    .WithServerIdentity(new OpenNfsServerIdentity(
        ownerMajorId: "nfs-cluster-a.example.test",
        ownerMinorId: 1,
        scope: "nfs-cluster-a.example.test"))
    .Build();
```

`OpenNfsServerIdentity` also takes raw byte arrays. Major ID and scope must be 1 to 1024 bytes (`NFS4_OPAQUE_LIMIT`); the getters return copies.

### Several nodes

| Deployment | Major ID | Minor ID | Scope |
| --- | --- | --- | --- |
| Independent servers | Different per node (the default when server names differ) | any | Different per node |
| Nodes behind one name that share open, lock, and session state (a shared state store) | Same on every node | Same if a session may span nodes, different if each node owns its sessions | Same on every node |
| Nodes that export the same data but keep their own NFSv4 state | Different per node | any | Same, so clients know the file handles and data are the same, but must not assume shared state |

Do not give nodes the same major ID unless they really share NFSv4 state: a client would send state from one node to the other and get `NFS4ERR_BAD_STATEID` or worse. Keep the identity stable across restarts of the same logical server.

## Write verifier

The write verifier is the 8-byte value returned by NFSv3 `WRITE` and `COMMIT` (RFC 1813 Section 3.3.7), NFSv4.0 `WRITE` and `COMMIT` (RFC 7530 Section 16.36.4), and NFSv4.1 `WRITE` (RFC 8881 Section 18.32.3). It must change whenever data a client wrote with `UNSTABLE` stability may have been lost (typically a server restart), so the client resends uncommitted writes. OpenNFS uses one value for all versions.

| Provider | Behavior |
| --- | --- |
| `RandomNfsWriteVerifierProvider` (default) | Random value chosen when the server settings are built, so it changes at every process start. `Rotate()` picks a new value, for example after the backend lost cached data. |
| `FixedNfsWriteVerifierProvider` | A host-chosen value (8 bytes, or a `ulong` encoded big-endian). |
| Your own `INfsWriteVerifierProvider` | `GetWriteVerifier()` is called for every WRITE and COMMIT reply and must return exactly 8 bytes; it must be thread-safe and fast. |

```csharp
// All nodes of a cluster that share durable storage report the same verifier, derived from the storage epoch.
builder.UseWriteVerifierProvider(new FixedNfsWriteVerifierProvider(storageEpoch));
// or
builder.WithWriteVerifier(new byte[] { 0, 0, 0, 0, 0, 0, 0, 42 });
```

In a multi-node deployment where a client can reach several nodes under one name, the verifier must change only when uncommitted data could really be lost; if each node used its own random value, a client failing over would see a verifier change and resend all uncommitted writes (safe, but wasteful), while nodes that share a verifier but not their write-back cache would hide data loss. Derive the value from whatever epoch your storage layer advances when it loses unstable data.

## Tests

`ServerIdentitySuites`: default and explicit owner and scope seen through `EXCHANGE_ID`, two nodes with a shared identity, length validation, the `EXCHGID4_FLAG_USE_NON_PNFS` role flag, a fixed verifier returned by NFSv3 WRITE and COMMIT, NFSv4.0 COMMIT, and NFSv4.1 WRITE, the default verifier equal across versions and different between instances, `Rotate()`, and provider validation.
