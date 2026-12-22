# Filehandles

A filehandle names one file system object for the client. NFSv3 limits a handle to 64 bytes (`NFS3_FHSIZE`, RFC 1813 section 2.5), NFSv4 to 128 (`NFS4_FHSIZE`, RFC 7530 section 4.2.1). OpenNFS uses the same handle for every protocol version, so every provider keeps handles within 64 bytes.

The server gets its handles from an `IFileHandleProvider` (`OpenNfsServerBuilder.UseFileHandleProvider`). This page covers the providers that ship with the library, what they promise, and how to pick one.

## Persistent and volatile handles

RFC 7530 section 4.2.2 (and RFC 8881 section 4.2.2) defines a persistent filehandle: it names the same object for the object's lifetime, across server restarts and renames. A handle that may stop working before that is volatile (section 4.2.3). An NFSv4 server reports which kind it issues in the `fh_expire_type` attribute: `FH4_PERSISTENT` (0), or a combination of volatile bits such as `FH4_VOLATILE_ANY` (2).

NFSv3 has no volatile handles. A client that gets `NFS3ERR_STALE` assumes the object is gone. It does not look the name up again for a file it holds open, and it cannot for its working directory.

Each provider says which kind it issues through `IFileHandleLifecycle.HandlesArePersistent`. NFSv4.0 and NFSv4.1 report `FH4_PERSISTENT` only when it is true, and `FH4_VOLATILE_ANY` otherwise. A provider that does not implement `IFileHandleLifecycle` is treated as persistent; it then has to keep that promise itself.

## The providers

| Provider | Handles | Survive restart | Follow renames | State |
|---|---|---|---|---|
| `IntrinsicHandleProvider` (the default) | Volatile | Short paths only | No | Memory, bounded |
| `DurableFileHandleProvider(stateDirectory)` | Persistent | Yes | Yes | Log and index in `stateDirectory`, bounded memory |
| `PersistentMappingHandleProvider(storagePath)` | Volatile | Yes | Only with host identities | One JSON file, all of it in memory |

### IntrinsicHandleProvider (default)

A target that encodes in 64 bytes or fewer is the handle itself. A longer target, a deep path, gets a 38-byte digest handle that the provider remembers in memory, up to `IntrinsicHandleProvider.MaximumDigestTargets` (65536) of them. The oldest are forgotten when the map is full.

A digest handle is unknown after a restart, and a path handle names the path, not the object. These handles are therefore volatile, and the server says so: `HandlesArePersistent` is false, and NFSv4.0 and NFSv4.1 report `FH4_VOLATILE_ANY`. `IntrinsicHandleProvider.Default`, which the server uses when you set no provider, is one instance per process. Servers in one process share its digest map.

With this provider:

- NFSv4 clients at deep paths work until the server restarts. After that, a handle the server no longer knows gets `NFS4ERR_STALE`. The Linux client looks the name up again for an ordinary path walk, but an open file it must reclaim, or a working directory, fails with `ESTALE`.
- NFSv3 clients at paths too long for a path handle are not supported. NFSv3 has no volatile handles, so a stale handle there is final.

Use it for tests, short-lived servers, and exports whose paths are short enough that every handle is a path handle.

### DurableFileHandleProvider

```csharp
using OpenNFS.Server;
using OpenNFS.Server.FileHandles;

using DurableFileHandleProvider handles = new DurableFileHandleProvider("/var/lib/my-nfs-server/handles");
OpenNfsServer server = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .UseFileHandleProvider(handles)
    .AddExport("/", "/srv/export")
    .Build();
```

Every handle is 14 bytes: `ONFSH3` and a 64-bit id. The provider keeps a tree of namespace nodes (parent, name) and the handles that name them, in three files in the state directory:

- `handles.log` is append-only. Each record is framed with its length and a CRC-32, and the log is flushed to stable storage (`fsync`) before a new handle is returned to a client. A handle the server has issued is therefore on disk.
- `handles.idx` is an on-disk hash index over the log. Lookups read the index and the log, so memory does not grow with the number of handles; a small bounded cache holds recent entries. The index records whether it was closed cleanly. If it is missing, was not closed cleanly, or belongs to a different log, the provider rebuilds it from the log at start.
- `handles.lock` is held open exclusively while the provider runs. A second provider on the same directory, in this process or another, fails with `InvalidOperationException`.

A torn record at the end of the log, left by a crash in the middle of an append, is cut off at start. When at least half of a large log is dead (removed or renamed-away records), the provider writes the live records to a new log, moves it over the old one, and rebuilds the index. A crash at any point leaves either the old log or the new one. Handle ids are never reused.

The server tells the provider about every rename and removal it makes (`IFileHandleLifecycle.PathRenamedAsync` and `PathRemovedAsync`), on every protocol. These calls are made after the host's rename or remove succeeds:

- A rename moves one node, so the handles of the renamed object and of everything under it keep naming it at its new path. A handle of an object the rename replaced becomes stale.
- A removal drops the node. Its handles, and those of everything under it, become stale for good. A new object created later at the same path gets a new handle.

Handles issued earlier by `IntrinsicHandleProvider` still resolve, so you can switch a server to this provider without unmounting clients. Their deep-path digest handles resolve only until the next restart, as before.

Dispose the provider after the server stops, so the index is marked clean and the next start does not rebuild it.

### PersistentMappingHandleProvider

The earlier provider. It keeps a random handle per target in one JSON file, loads all of it into memory, and rewrites the whole file on every new handle, so it suits small exports. The file is written to a temporary file, flushed to disk, and moved over the old one.

Its handles survive restarts, but without a host-supplied stable identity (`NfsPathInfo.Identity`) a mapping is keyed by the path. After a rename the handle keeps naming the old path, not the object, so the provider reports its handles as volatile. Removals made through the server drop the mapping, so a new object at a removed path gets a new handle.

## Fileids

A client keys its cache on the handle and checks the `fileid` attribute against it. The Linux client treats a handle whose fileid changes as stale. A handle that follows a rename therefore needs a fileid that does not depend on the path.

A host reports the object's own number in `NfsPathInfo.FileId`, and the server then uses it as the fileid on NFSv3, NFSv4.0, and NFSv4.1. `LocalNfsFileSystem` reports the inode number (mixed with the device number) on Linux and macOS, so a file keeps its fileid across renames, and hard links to one file share it, as POSIX expects. A host that reports no `FileId`, including `LocalNfsFileSystem` on Windows, gets a fileid derived from the handle target, which changes when the object is renamed.

## Why the default is volatile

RFC 7530 section 4.2.3 lets a server issue volatile handles, provided it says so in `fh_expire_type`. A server that reports `FH4_PERSISTENT` and then fails to resolve a handle breaks a MUST of section 4.2.2. Before this release the default provider did exactly that for deep paths after a restart. There were two ways to fix the default:

1. Derive a state directory, such as one under the temporary directory or the user profile, and make the default persistent.
2. Keep the default in memory and report its handles as volatile.

OpenNFS takes the second. A derived directory cannot keep the promise a persistent handle makes. Temporary directories are cleaned, containers and CI runners lose them, two servers in one process or on one machine would share one directory or fight over it, and a server running as a service account may not be able to write where the library guesses. A library that writes state to a place the host did not choose is also surprising. Reporting volatile handles is accurate, and the persistent behavior is one line for any host that has somewhere durable to keep state.

For an unknown volatile handle the server answers `NFS4ERR_STALE`, not `NFS4ERR_FHEXPIRED`. RFC 7530 section 4.2.3 says a server "should" use `NFS4ERR_FHEXPIRED` for an expired volatile handle. That is lowercase, so it is not a requirement, and the server cannot tell an expired digest handle from a handle that was never issued. RFC 8881 section 15.2 does not list `NFS4ERR_FHEXPIRED` among the errors `PUTFH` may return in NFSv4.1. The Linux client treats both alike for an ordinary path walk.

## Limitations

- Changes made on the host directly, outside the server, are not seen by any provider. After such a rename, a handle names whatever is now at its recorded path. After such a removal, the handle is stale only once the path no longer exists.
- With a file system that implements `INfsObjectIdentity`, source identifiers are opaque and already name the object, so the server does not tell the provider about renames and removals.
- The provider records a rename or removal after the host has made it. If recording fails, for example because the state directory is not writable, the client gets an I/O error for an operation the host completed.
- On Windows `LocalNfsFileSystem` reports no `FileId`, so the fileid follows the path. A client that keeps using a `DurableFileHandleProvider` handle after its object is renamed sees the fileid change and treats the handle as stale.
- A file that a rename replaces is removed, so its handle is stale at once, also while a client still has it open. A later `CLOSE` through that handle gets `NFS4ERR_STALE` (pynfs RNM21 expects `NFS4_OK`, because knfsd keeps the replaced inode until the last close). `PersistentMappingHandleProvider` keeps such a handle on the path, so `CLOSE` works there.
- A hard link is a second name. Each name gets its own handle, and removing one name makes that name's handle stale even though the object still exists under the other.
- `DurableFileHandleProvider` flushes its log, but does not flush the state directory itself after the rename that ends a compaction or an index growth. On file systems that need a directory `fsync` to make a rename durable, a power failure at that moment can bring back the previous log or index. The previous log still holds every live record, and a previous index is detected and rebuilt.
- One provider owns a state directory at a time. Instances in a cluster cannot share one directory. Their handles must still be resolvable by every instance (see [clustering.md](./clustering.md)), so give a cluster a host-defined provider whose handles any instance can decode.
- RFC 7530 section 4.2.3 says a server that issues volatile handles "should" refuse to rename or remove an open file, and should not let handles expire during a grace period. The default provider does neither; it is meant for short paths and short-lived servers.
