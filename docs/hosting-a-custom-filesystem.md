# Hosting a custom file system

OpenNFS serves whatever storage you plug in behind `INfsFileSystem` (namespace `OpenNFS.Server.Abstractions`). The
built-in `LocalNfsFileSystem` maps exports to directories on the local disk. A host backed by a database, an object
store, or a cluster implements the same interface and, when it needs to, four opt-in additions:

| Need | What to implement | Effect |
| --- | --- | --- |
| Decide per caller (uid, client address, TLS identity) | Read `request.Caller` | Every host request carries the identity and transport of the RPC call that caused it. |
| Object IDs instead of paths | `INfsObjectIdentity` | The library stops treating source identifiers as paths. |
| Directories too large to list at once | `INfsDirectoryPaging` | READDIR and READDIRPLUS read one page at a time from the host. |
| Files removed while a client has them open (path-based hosts) | `INfsRemovedFileRetention` | The host keeps such a file reachable until the last CLOSE, so its handle keeps working; see [filehandles.md](./filehandles.md). |

All four are additive. A host that implements none of them behaves exactly as before.

Capabilities are discovered by type: if the object passed to `UseFileSystem(...)` also implements `INfsObjectIdentity`,
`INfsDirectoryPaging`, `INfsLocking`, `INfsAttributeMutation` and so on, the server uses them.

## Caller context

Every request type in `OpenNFS.Server.Requests` (file system calls and the capability interfaces `INfsLocking`,
`INfsAttributeMutation`, `INfsAcls`, `INfsDelegations`, `INfsIdMapper`, `INfsSparse`, `INfsCopyClone`,
`INfsObjectIdentity`, `INfsDirectoryPaging`), plus the export provider, mount authorization, and filehandle provider
requests, has a `Caller` property of type `NfsCallerContext` (namespace `OpenNFS.Server`):

| Member | Meaning |
| --- | --- |
| `Transport` | `NfsTransportKind.Tcp`, `Udp`, or `Tls` (RPC-over-TLS, RFC 9289). |
| `RemoteEndPoint`, `LocalEndPoint` | Client and server socket addresses, when known. |
| `AuthFlavor` | RPC flavor of the call (`None`, `Sys`, `RpcSecGss`, ...; RFC 5531). |
| `AuthSys`, `Uid`, `Gid` | AUTH_SYS machine name, uid, gid, and auxiliary gids (RFC 5531 Appendix A); null for other flavors. |
| `GssPrincipal`, `GssService` | RPCSEC_GSS initiator principal and service level (none, integrity, privacy). |
| `ClientCertificate` | The client's TLS certificate when RPC-over-TLS with mutual authentication is in use, otherwise null. See [rpc-with-tls.md](./rpc-with-tls.md) for enabling TLS. |
| `ProtocolVersion`, `MinorVersion` | NFS (or MOUNT/NLM) version of the call, for example 3.0, 4.0, 4.2. |
| `SessionId`, `ClientId` | NFSv4.1+ session and client ID, after `SEQUENCE`; null on NFSv3 and NFSv4.0. |
| `CancellationToken` | Cancelled when the call is abandoned (for example the connection closes). |

`Caller` is null when a request does not come from a protocol call: requests the host makes itself, export validation at
startup, and lease-expiry cleanup. Treat null as "no client identity" and decide
what that means for your host; do not assume it means root.

The context is captured once per RPC call. AUTH_SYS identities are asserted by the client, not verified; use
RPCSEC_GSS or TLS client certificates when you need authenticated identities.

Signal a refusal by throwing `UnauthorizedAccessException`: it becomes `NFS3ERR_ACCES` / `NFS4ERR_ACCESS` on the wire.

```csharp
public Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
{
    if (request.Caller is not null && !_Policy.MayWrite(request.Caller, request.SourcePath))
    {
        throw new UnauthorizedAccessException("This caller may not write here.");
    }

    // ... write ...
}
```

## Stable object identity (`INfsObjectIdentity`)

By default a source identifier is a path. The library combines a directory's identifier with an entry name, takes
directory names to find parents, normalizes paths to key NFSv4 open and lock state, and compares prefixes to keep
clients inside an export. That is right for `LocalNfsFileSystem` and wrong for a host whose identifiers are row IDs.

Implementing `INfsObjectIdentity` on the file system declares its source identifiers opaque. From then on the library:

- never splits, combines, normalizes, or prefix-compares a source identifier; it compares two identifiers only for
  ordinal equality;
- learns a child's identifier only from the host's `LookupPathAsync`, `CreatePathAsync`, `CreateSymbolicLinkAsync`,
  `ReadDirectoryAsync` (or page) answers;
- asks `GetParentAsync` for `..` (NFSv3 `LOOKUP ".."`, NFSv4 `LOOKUPP`) and for the "is this directory inside the one
  being moved" check in `RENAME`;
- asks `CheckExportMembershipAsync` whether an object is still inside the export before walking above it
  (`NFS4ERR_STALE` if not);
- keys NFSv4 open, lock, and delegation state by the object's stable identity: `NfsPathInfo.Identity` when the host
  supplies it (recommended), otherwise the source identifier itself. Lock requests to `INfsLocking` carry the same
  identity in `NfsFileHandleTarget.StableIdentity`;
- calls `RetainObjectAsync` when an NFSv4 open first refers to an object and `ReleaseObjectAsync` when no open state
  refers to it any more (after `CLOSE` or lease expiry).

What the host must guarantee:

1. A source identifier names one object for its whole life and survives renames of the object and of every directory
   above it. Filehandles encode it, so a renamed file keeps its filehandle and never becomes `NFS4ERR_STALE` /
   `NFS3ERR_STALE` while it exists.
2. An object removed while retained stays readable and writable through its identifier (and `GetPathInfoAsync` reports
   it as existing) until it is released. This is the "unlinked but open" behavior of RFC 7530 section 9 and 16.24.
3. `GetParentAsync` returns null for the export root and for unlinked objects.

The NFSv4 `fsid` is the same for every object of such a host, and the legacy NFSv3 timestamp fallback that touches the
local disk is disabled (implement `INfsAttributeMutation` to support `SETATTR`).

## Directory paging (`INfsDirectoryPaging`)

Without paging the library reads the whole directory with `ReadDirectoryAsync` on every READDIR call. With
`INfsDirectoryPaging` it calls `ReadDirectoryPageAsync` once per READDIR / READDIRPLUS (RFC 1813 3.3.16, 3.3.17) or
NFSv4 READDIR (RFC 7530 16.24):

- `Cookie` and `CookieVerifier` are what the client sent (the verifier as a big-endian 64-bit value, 0 when the cookie is
  0). Return entries after that position.
- Give every entry a cookie of 3 or more (`NfsDirectoryPageEntry.MinimumCookie`); NFSv4 reserves 0, 1, and 2. The
  library sends your cookies to the client unchanged and may stop part-way through your page when the client's byte
  limit is reached, so any cookie you return must be a valid resume point.
- `MaximumEntryCount` is the most entries that could fit in the reply; returning fewer is fine. `ByteCountHint` is the
  client's byte limit.
- Set `EndOfDirectory` when the page ends with the last entry. A page with no entries must be the end.
- Return `NfsReadDirectoryPageResponse.StaleCookieVerifier()` when the verifier no longer matches: NFSv4 clients get
  `NFS4ERR_NOT_SAME`, NFSv3 clients `NFS3ERR_BAD_COOKIE`. Return `InvalidCookie()` for a cookie you never issued
  (`NFS4ERR_BAD_COOKIE` / `NFS3ERR_BAD_COOKIE`). NFSv4 cookies 1 and 2 are rejected before your host is called.
- When not even one entry fits the client's limit the client gets `NFS4ERR_TOOSMALL` / `NFS3ERR_TOOSMALL`.

NFSv3 `RMDIR`, and `RENAME` onto an existing directory (NFSv3 and NFSv4.0), check emptiness with a one-entry page.

## Example

A minimal database-style host: identifiers are object IDs, children come from a table, parents from a column.

```csharp
public sealed class ObjectStoreFileSystem : INfsFileSystem, INfsObjectIdentity, INfsDirectoryPaging
{
    public async Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request)
    {
        ObjectRow? child = await _Store.FindChildAsync(request.DirectorySourcePath, request.EntryName, request.CancellationToken).ConfigureAwait(false);
        return new NfsLookupPathResponse(child is null ? new NfsPathInfo("absent") : ToPathInfo(child));
    }

    public async Task<NfsGetParentResponse> GetParentAsync(NfsGetParentRequest request)
    {
        ObjectRow? row = await _Store.GetAsync(request.SourcePath, request.CancellationToken).ConfigureAwait(false);
        if (row is null || row.ParentId is null || row.Id == request.ExportSourcePath)
        {
            return new NfsGetParentResponse(null);
        }

        ObjectRow parent = await _Store.GetAsync(row.ParentId, request.CancellationToken).ConfigureAwait(false)
            ?? throw new IOException("Dangling parent.");
        return new NfsGetParentResponse(ToPathInfo(parent));
    }

    public async Task<NfsReadDirectoryPageResponse> ReadDirectoryPageAsync(NfsReadDirectoryPageRequest request)
    {
        DirectoryVersion version = await _Store.GetDirectoryVersionAsync(request.DirectorySourcePath, request.CancellationToken).ConfigureAwait(false);
        if (request.Cookie != 0 && request.CookieVerifier != version.Value)
        {
            return NfsReadDirectoryPageResponse.StaleCookieVerifier();
        }

        // Each child row has a monotonically increasing "position" starting at 3.
        IReadOnlyList<ObjectRow> rows = await _Store.ListChildrenAfterAsync(
            request.DirectorySourcePath, request.Cookie, request.MaximumEntryCount + 1, request.CancellationToken).ConfigureAwait(false);
        List<NfsDirectoryPageEntry> entries = new List<NfsDirectoryPageEntry>();
        for (int index = 0; index < rows.Count && index < request.MaximumEntryCount; index++)
        {
            entries.Add(new NfsDirectoryPageEntry(rows[index].Name, ToPathInfo(rows[index]), rows[index].Position));
        }

        return new NfsReadDirectoryPageResponse(entries, endOfDirectory: rows.Count <= request.MaximumEntryCount, version.Value);
    }

    private static NfsPathInfo ToPathInfo(ObjectRow row)
    {
        return new NfsPathInfo(
            row.Id, row.Kind, row.Length, row.AccessedUtc, row.ModifiedUtc, row.ChangedUtc, row.Mode,
            new NfsFileHandleIdentity("object", row.Id));
    }

    // CheckExportMembershipAsync, RetainObjectAsync, ReleaseObjectAsync and the rest of INfsFileSystem omitted.
}
```

```csharp
OpenNfsServer server = new OpenNfsServerBuilder()
    .UseFileSystem(new ObjectStoreFileSystem(store))
    .AddExport("/", rootObjectId)
    .Build();
```

## Reference implementation

`src/Test.Shared/Infrastructure/OpaqueIdentityReferenceFileSystem.cs` is a complete in-memory host using all three
features (object IDs `n:1`, `n:2`, ...; per-entry cookies; retain/release; uid-based write refusal). The
`NfsSeamSuites` cases in `src/Test.Shared/NfsSeam*.cs` run it over the wire with `OpenNFS.Client` and with the Linux
kernel NFSv3 and NFSv4.0 clients in Docker, and fail if the library ever passes it an identifier it did not issue.

```
dotnet run --project src/Test.Automated -f net10.0 -- --suite NfsSeamSuites
```
