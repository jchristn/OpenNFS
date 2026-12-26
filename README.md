# OpenNFS

OpenNFS is an NFS server and client written entirely in C#. It speaks NFSv3, NFSv4.0, NFSv4.1 and NFSv4.2, together with the protocols around them: ONC RPC, MOUNT, NLM and NSM for NFSv3 locking, rpcbind and the portmapper, RPCSEC_GSS with Kerberos, and RPC-with-TLS. There is no kernel module, no NFS-Ganesha underneath and no P/Invoke into an operating system NFS stack. You reference a package, hand the server an object that knows where your files live, and the Linux kernel client mounts an export backed by whatever that object talks to.

**Status:** alpha. The 0.x API can still change between releases; breaking changes are listed in [CHANGELOG.md](CHANGELOG.md).

## What's new in 0.4.0

**Delegations.** A client can now hold a read or write delegation on a file and work from its own cache until the server needs the file back, over NFSv4.0, NFSv4.1 and NFSv4.2. When another client opens, writes, renames or removes that file, the server recalls the delegation over the callback channel (`CB_RECALL`, then `DELEGRETURN`) and holds the conflicting call with `NFS4ERR_DELAY` until it is returned. That works across listeners and across instances that share an `INfsStateStore`, so a cluster recalls a delegation granted by another node. A host that changes files behind the server's back calls `RecallDelegationsAsync` first. Two Linux kernel clients in Docker prove the loop end to end: the reader serves from its cache, the writer's write recalls it, and the reader then sees the new data. Delegations are off by default; one line, `UseDelegationSettings(new NfsDelegationSettings { Enabled = true })`, turns them on. See [docs/delegations.md](docs/delegations.md).

**A managed Kerberos acceptor, one keytab per realm.** `UseManagedKerberos` registers an RPCSEC_GSS Kerberos V5 acceptor written in C#, with no system GSSAPI underneath. Your code supplies the service keys through a callback that sees the ticket's realm, the service principal, the connection and the export the client is mounting, so one server can accept users of several realms or hand different exports different keys. It runs `krb5`, `krb5i` and `krb5p` on net8.0 as well as net10.0, and Linux kernel clients of two separate MIT KDC realms mount one server with it. The system-GSSAPI mechanism is still the default and is unchanged. See [docs/hardening-gss.md](docs/hardening-gss.md).

**Hooks for hosts with a store of their own.** After a node dies, `NfsStatusNotifier` tells its NFSv3 clients to reclaim their locks, from any process that shares the state store. A host can decide `ACCESS`, NFSv4 `OPEN` and `MOUNT` itself (`INfsAccessControl.CheckAccessAsync`), answer any call with "try again later" (`NfsTryAgainLaterException`), and take opens, locks or a whole client's NFSv4 state away (`RevokeOpenAsync`, `RevokeLocksAsync`, `RevokeClientAsync`). A built-in rpcbind, PROXY protocol versions 1 and 2, and locking arbitrated by the state store alone replace code that hosts had to write. All of it is optional; see [docs/clustering.md](docs/clustering.md).

**Behavior change: `RpcSecGssMajorStatus` values.** `DefectiveToken` is now `0x00090000` and `DefectiveCredential` is `0x000A0000`, the values RFC 2744 gives GSS_S_DEFECTIVE_TOKEN and GSS_S_DEFECTIVE_CREDENTIAL. Both were one step off, so a mechanism that refused a defective token told the client its credential was defective. Code that uses the enum names needs nothing; code that compares the raw numbers, or stored them, sees the new values.

## Who it is for

OpenNFS is for .NET developers who need NFS as a feature of their own product. The typical case is a service that already owns its data, in an object store, a database or a content repository, and wants Linux machines and containers to mount it. You implement `INfsFileSystem`, which resolves names and moves bytes, and the protocol state stays in the server: sessions and slot tables, open and lock state, grace periods and reclaims, write verifiers, duplicate request caches.

When that service runs on several nodes behind a load balancer, implement `INfsStateStore` against something every node can reach, give the nodes one filehandle secret, and they behave like one server. A client that loses its node reclaims its opens and locks on another.

The client is for the opposite job: reading and writing NFS exports from .NET code on any platform without a kernel mount, from Linux knfsd, NFS-Ganesha or OpenNFS itself. And because an in-process server starts in milliseconds on ephemeral ports, it also makes a convenient real NFS endpoint for integration tests.

## Why you can trust it

File protocols punish guesswork. A server that answers a malformed request by dropping the connection works fine until the first client sends one, and then a mount hangs. OpenNFS is written against the text of RFC 1813, 7530, 8881, 7862, 5531, 2203 and 9289, and the code cites the section it implements so a reviewer can check the reading.

- A catalog lists every procedure, operation, callback and protocol rule of each protocol version with its requirement level and the errors its RFC allows. One Touchstone suite per version drives the server over the wire, checks each error a client can provoke, and checks that operations the server declines return the exact error the RFC names. The [compliance matrix](docs/compliance-matrix.md) is generated from it.
- External conformance suites run in Docker against checked-in expected-failure lists, where every entry gives its reason and cites the RFC text when the RFC permits the behavior: pynfs for NFSv4.0, 4.1 and 4.2, Connectathon over Linux kernel mounts at all four versions, and NetApp nfstest. The per-version conformance cases fail on an unlisted failure, and also when a listed test starts passing.
- The Linux kernel client mounts OpenNFS at `vers=3`, `4.0`, `4.1` and `4.2` in privileged containers and runs fsx, fsstress, several clients writing the same files, and a server kill and restart with checks on fsync'd data.
- Seeded fuzzing covers the RPC header, record marking and the arguments of every procedure, and limit suites check that hostile input meets a bound before anything is allocated.
- The libraries are trim and native AOT clean, and the whole test catalog also runs as a native AOT binary.

The latest numbers, with the command that produced each, are in the [interop matrix](docs/interop-matrix.md). Where an RFC leaves the server a choice, the choice is written down and tested, and what is not supported is listed in [Known limitations](docs/known-limitations.md).

## Install

```bash
dotnet add package OpenNFS.Server
dotnet add package OpenNFS.Client
```

Both packages target .NET 8 and .NET 10 and take no dependencies outside the base class library. They bundle the internal RPC and protocol assemblies they need, and can be referenced from the same project.

## Quick start

### A server on your own storage

The server keeps all NFS state itself and asks the file system only for names, attributes and bytes. To show the shape of the seam, this file system wraps the shipped `LocalNfsFileSystem` and logs who writes what; a real one would call your database or object store in the same places.

```csharp
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenNFS.Server;
using OpenNFS.Server.Abstractions;
using OpenNFS.Server.FileHandles;
using OpenNFS.Server.FileSystems;
using OpenNFS.Server.Requests;
using OpenNFS.Server.Responses;

string exportRoot = Path.GetFullPath("export");
Directory.CreateDirectory(exportRoot);

LocalNfsFileSystem disk = new LocalNfsFileSystem();
using DurableFileHandleProvider handles = new DurableFileHandleProvider(Path.GetFullPath("nfs-state"));

await using OpenNfsServerApplication server = new OpenNfsServerBuilder()
    .WithServerName("demo")
    .UseFileSystem(new AuditingFileSystem(disk))
    .UseAttributeMutation(disk)
    .UseFileHandleProvider(handles)
    .AddExport("/data", exportRoot)
    .BuildApplication(new OpenNfsServerApplicationOptions
    {
        UseSingleNfsPort = true,
        SingleNfsPort = 2049,
        MountPort = 20048,
        EnableNfs41 = true,
        EnableNfs42 = true,
    });

using CancellationTokenSource stop = new CancellationTokenSource();
Console.CancelKeyPress += (sender, eventArgs) => { eventArgs.Cancel = true; stop.Cancel(); };

Console.WriteLine("Serving /data: NFSv3, 4.0, 4.1 and 4.2 on 2049, MOUNT on 20048. Ctrl+C stops.");
await server.RunAsync(stop.Token);

sealed class AuditingFileSystem : INfsFileSystem
{
    private readonly INfsFileSystem _Inner;

    public AuditingFileSystem(INfsFileSystem inner) => _Inner = inner;

    public async Task<NfsWriteFileResponse> WriteFileAsync(NfsWriteFileRequest request)
    {
        NfsWriteFileResponse response = await _Inner.WriteFileAsync(request);
        Console.WriteLine($"uid {request.Caller?.Uid} wrote {request.Data.Length} bytes to {request.SourcePath} over NFS {request.Caller?.ProtocolVersion}.{request.Caller?.MinorVersion}");
        return response;
    }

    public Task<NfsGetPathInfoResponse> GetPathInfoAsync(NfsGetPathInfoRequest request) => _Inner.GetPathInfoAsync(request);
    public Task<NfsLookupPathResponse> LookupPathAsync(NfsLookupPathRequest request) => _Inner.LookupPathAsync(request);
    public Task<NfsReadDirectoryResponse> ReadDirectoryAsync(NfsReadDirectoryRequest request) => _Inner.ReadDirectoryAsync(request);
    public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request) => _Inner.ReadFileAsync(request);
    public Task<NfsReadSymbolicLinkResponse> ReadSymbolicLinkAsync(NfsReadSymbolicLinkRequest request) => _Inner.ReadSymbolicLinkAsync(request);
    public Task<NfsCommitFileResponse> CommitFileAsync(NfsCommitFileRequest request) => _Inner.CommitFileAsync(request);
    public Task<NfsCreatePathResponse> CreatePathAsync(NfsCreatePathRequest request) => _Inner.CreatePathAsync(request);
    public Task<NfsCreateSymbolicLinkResponse> CreateSymbolicLinkAsync(NfsCreateSymbolicLinkRequest request) => _Inner.CreateSymbolicLinkAsync(request);
    public Task<NfsCreateHardLinkResponse> CreateHardLinkAsync(NfsCreateHardLinkRequest request) => _Inner.CreateHardLinkAsync(request);
    public Task<NfsDeletePathResponse> DeletePathAsync(NfsDeletePathRequest request) => _Inner.DeletePathAsync(request);
    public Task<NfsRenamePathResponse> RenamePathAsync(NfsRenamePathRequest request) => _Inner.RenamePathAsync(request);
}
```

Every request carries a `Caller` with the transport, the AUTH_SYS or Kerberos identity, the TLS client certificate when there is one, the protocol version and a cancellation token; throw `UnauthorizedAccessException` to refuse a caller. `NfsNotPermittedException` answers "not permitted" instead of "access denied", and `NfsTryAgainLaterException` makes the client wait and repeat the call. Optional capabilities are separate interfaces that the server discovers on the file system or that you register: here `UseAttributeMutation` lets clients truncate files and change modes and times. `DurableFileHandleProvider` gives handles that survive restarts and renames at any path length, which NFSv3 clients need. [docs/hosting-a-custom-filesystem.md](docs/hosting-a-custom-filesystem.md) has the full contract, including opaque object identity and directory paging.

From a Linux machine. NFSv4 needs nothing but port 2049; NFSv3 names both ports because the server does not register with rpcbind (set `EnableRpcBind` in `OpenNfsServerApplicationOptions` to have it answer rpcbind itself, which NFSv3 locks need):

```bash
sudo mount -t nfs -o vers=4.2 server:/data /mnt/data
sudo mount -t nfs -o vers=3,tcp,port=2049,mountport=20048 server:/data /mnt/data
```

### A client

```csharp
using System;
using System.Text;
using System.Threading;
using OpenNFS.Client;

CancellationToken token = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("127.0.0.1", 2049)
    .WithMountPort(20048)
    .WithAuthSysCredentials("demo-client", 1000, 1000, new uint[] { 1000 })
    .Build();
await client.ConnectAsync(token);

await using OpenNfsMountSession session = await client.MountAsync("/data", token);
await session.Directories.CreateDirectoryAsync("/reports/2026", createParents: true, token);
await session.Files.WriteAllBytesAsync("/reports/2026/hello.txt", Encoding.UTF8.GetBytes("hello from OpenNFS"), OpenNfsWriteStability.FileSync, token);

byte[] content = await session.Files.ReadAllBytesAsync("/reports/2026/hello.txt", token);
Console.WriteLine(Encoding.UTF8.GetString(content));

foreach (OpenNfsV3DirectoryPlusEntry entry in await session.Directories.ListWithAttributesAsync("/reports/2026", token))
{
    Console.WriteLine($"{entry.Name}: {entry.Attributes?.SizeBytes} bytes, modified {entry.Attributes?.ModifyTime.ToDateTimeUtc():o}");
}

await session.Files.RenameAsync("/reports/2026/hello.txt", "/reports/2026/greeting.txt", token);
await session.Directories.DeleteFileAsync("/reports/2026/greeting.txt", token);
await client.DisconnectAsync(token);
```

Point it at the server above, or at knfsd or NFS-Ganesha. The mounted session is NFSv3 and path-first: it creates missing files on write, continues short writes, commits unstable data and checks the write verifier, and sizes transfers from `FSINFO`. `WithPortmapperDiscovery()` finds `rpc.mountd` on servers that register it with rpcbind.

## Features

### Protocols

The server implements NFSv3 with MOUNT v3, NLM v4 and NSM, NFSv4.0, NFSv4.1 and NFSv4.2, each on its own port or all of them on one (`UseSingleNfsPort`), routed on the RPC version and the COMPOUND minor version. NFSv4.1 has sessions with slot tables and a reply cache, `EXCHANGE_ID` and `CREATE_SESSION` with their full case tables, open and lock state, leases renewed by `SEQUENCE`, and grace and reclaim. NFSv4.2 runs on the same engine and adds `SEEK`, `READ_PLUS`, `ALLOCATE`, `DEALLOCATE`, `COPY` and `CLONE` when the host implements `INfsSparse` or `INfsCopyClone`. Every RFC-optional operation the server declines returns the error its RFC names, `NFS4ERR_NOTSUPP` for `GET_DIR_DELEGATION`, for example. Read and write file delegations, with their callbacks, are available on NFSv4.0, 4.1 and 4.2 once a host turns them on ([docs/delegations.md](docs/delegations.md)).

pNFS and RDMA are not implemented. pNFS is a permanent non-goal: OpenNFS is a server and client over standard ONC RPC transports, not a metadata server with separate data servers.

### Storage and identity

`INfsFileSystem` is the one mandatory seam, and `LocalNfsFileSystem` (`UseLocalFileSystem()`) implements it over local directories. Everything else is opt-in: `INfsObjectIdentity` for hosts whose identifiers are row or object IDs rather than paths, `INfsDirectoryPaging` for directories too large to list at once, `INfsRemovedFileRetention` for files removed while a client has them open, and `INfsAttributeMutation`, `INfsLocking`, `INfsAcls`, `INfsIdMapper`, `INfsDelegations`, `INfsSparse`, `INfsCopyClone` and `INfsSpecialFiles` for the rest. Exports come from `AddExport` or an `INfsExportProvider`, and `INfsMountAuthorization` decides who may mount what.

Filehandles come from an `IFileHandleProvider`. The default `IntrinsicHandleProvider` needs no state but its handles are volatile; `DurableFileHandleProvider` keeps a crash-safe log and index in a state directory and issues 26-byte handles that survive restarts and follow renames. Every handle is checked against the configured exports before it is used, and intrinsic and durable handles carry an HMAC under a server secret, so a client cannot forge or alter one. [docs/filehandles.md](docs/filehandles.md) explains how to choose.

### Clustering

Point several instances at the same `INfsStateStore` and give them one filehandle secret (`UseFileHandleSecret`) and the same server identity (`WithServerIdentity`). A share reservation or byte-range lock taken through one instance then refuses a conflicting one through another, NLM and NFSv4 share one lock space, and when an instance fails, `NfsClusterGraceCoordinator` puts the cluster in grace so its clients reclaim on a survivor. `InMemoryNfsStateStore` keeps instances in one process consistent; for several machines you implement the store against something they all reach. [docs/clustering.md](docs/clustering.md) covers the store contract and the recovery sequence.

### Security

The server runs RPCSEC_GSS on every listener once a mechanism is registered (`UseRpcSecGssMechanism`). `OpenNfsKerberosMechanism` provides Kerberos V5 through `NegotiateAuthentication`, and the Linux kernel client mounts with `sec=krb5`, `krb5i` and `krb5p` against an MIT KDC in Docker. Integrity and privacy need the net10.0 build, because .NET 8 exposes no GSS MIC functions. To accept several realms with a keytab per realm (or keys chosen per connection), `UseManagedKerberos` registers a managed Kerberos V5 acceptor that takes its keys from a host callback and runs on both frameworks. `UseTls` adds RPC-with-TLS: every listener answers the `AUTH_TLS` probe and upgrades the connection to TLS 1.3, optionally with mutual TLS, and can refuse cleartext. [docs/hardening-gss.md](docs/hardening-gss.md) and [docs/rpc-with-tls.md](docs/rpc-with-tls.md) have the setup.

MOUNT v3 follows RFC 1813 5.1.1 and 5.2: `MNT`, `UMNT` and `UMNTALL` need AUTH_SYS or RPCSEC_GSS, and with AUTH_NONE they get `AUTH_ERROR` `AUTH_TOOWEAK`, whether or not the path is exported. `NULL`, `DUMP` and `EXPORT` (`showmount`) still answer AUTH_NONE. An export meant for anonymous clients opts in with `AllowAuthNoneMount`:

```csharp
builder.AddExport(new OpenNfsExportDefinition("/public", "/srv/public", readOnly: true) { AllowAuthNoneMount = true });
```

Such mounts are recorded under the host name `anonymous`, and `INfsMountAuthorization` still decides whether they are allowed.

Hostile input meets a limit before it meets an allocation. Records, connections, idle and slow peers, NFSv4 clients, owners, opens, locks, sessions and cache sizes all have documented bounds that a host can change ([docs/transport-limits.md](docs/transport-limits.md), [docs/hardening-limits.md](docs/hardening-limits.md)). Behind a layer 4 load balancer, `UseProxyProtocol` reads the client's address from the PROXY protocol header of the balancers you trust.

### The client

`OpenNfsClientBuilder` builds an `OpenNfsClient`. `MountAsync` returns the NFSv3 mounted session shown above, with whole-file, ranged and streaming reads and writes, listings with attributes, `SETATTR`, rename and `mkdir -p`. Each lifecycle call has a `Try...Async` twin that returns `OpenNfsClientResult` instead of throwing, and failures carry the native status and a normalized `OpenNfsErrorCategory`. Below that sit typed NFSv3, NFSv4.0 and NFSv4.2 operation groups (`Files`, `Directories`, `Exports`, `Sessions`, `Locks`, `Identity`, `Administration`), NLM v4 locks, raw COMPOUND execution, and an NFSv4.1 session client with slot handling, reconnect and a callback channel. One client is safe to share across threads: calls are multiplexed over a small pool of connections per endpoint. The client speaks AUTH_SYS, RPC-with-TLS (`WithTls`), and Kerberos RPCSEC_GSS without integrity or privacy (`WithRpcSecGssKerberos`, net10.0).

## AOT support

Supported. `OpenNFS.Server`, `OpenNFS.Client` and the internal assemblies they bundle (`OpenNFS.Rpc` and the four protocol assemblies) set `IsAotCompatible`, so the trim and AOT analyzers run on every build, and `TreatWarningsAsErrors` fails the build on any `IL2xxx` or `IL3xxx` warning. The libraries use no `Reflection.Emit` or runtime code generation, and serialize with source-generated `System.Text.Json` metadata.

`src/Test.Aot` publishes the whole shared catalog, the same cases `Test.Automated` runs, as a native binary. It still needs the .NET SDK and a Release build of the solution, because the sample-server and packaging cases start processes with `dotnet`:

```bash
dotnet build src/OpenNFS.sln -c Release
dotnet publish src/Test.Aot -c Release -o artifacts/aot
./artifacts/aot/Test.Aot --results results-aot.json
```

## Observability

The server and client emit metrics and traces through the base class library's `Meter` and `ActivitySource`, named `OpenNFS.Server` and `OpenNFS.Client` (constants on `OpenNfsTelemetryNames`). There is no exporter dependency and nothing to enable; nothing is recorded until your host subscribes, for example with the OpenTelemetry SDK's `.AddMeter("OpenNFS.Server", "OpenNFS.Client")` and `.AddSource("OpenNFS.Server", "OpenNFS.Client")`.

On the server you get per-procedure RPC latency and status, per-stage timing, a span per NFSv4 COMPOUND operation, every call into the file system and its capabilities, connections and their close reasons, TLS handshakes, and gauges for NFSv4 clients, opens, locks, sessions and leases. The client reports logical calls, retries, transport attempts, the connection pool and mounted-session operations. Metric labels are bounded and never carry paths, host names or credentials. `docker compose -f docker/compose.yaml up -d --build` starts the sample server with an OpenTelemetry Collector, Prometheus, Tempo and Grafana with five provisioned dashboards. [TELEMETRY.md](TELEMETRY.md) is the full catalog, with alerts and the dashboard map.

## The sample server

`src/Sample.OpenNfsServer` is a ready-to-run host with a JSON configuration file and command-line overrides. It is what the Docker interop and conformance runs mount.

```bash
dotnet run --project src/Sample.OpenNfsServer -c Release -- --config src/Sample.OpenNfsServer/appsettings.sample.json
dotnet run --project src/Sample.OpenNfsServer -c Release -- --config src/Sample.OpenNfsServer/appsettings.sample.json --enable-nfs41 --enable-nfs42
dotnet run --project src/Sample.OpenNfsServer -c Release -- --help
```

The sample config serves `/exports/sample` from `sample-data/export` next to the file, with MOUNT on 20048, NFSv3 on 2049 and NFSv4.0 on 3049. Other options set the listener ports, owner and group mapping, Kerberos (`--kerberos-spn`, `--kerberos-keytab`, or `--kerberos-managed-keytab` once per realm) and telemetry (`--otlp-endpoint`, `--prometheus-port`, `--no-telemetry`).

`src/OpenNFS.TestServer` and `src/OpenNFS.TestClient` are menu-driven consoles for poking at a server or client by hand. [docs/manual-testing.md](docs/manual-testing.md) walks through them.

## Building and testing

```bash
dotnet build src/OpenNFS.sln -c Release
dotnet run --project src/Test.Automated -c Release --no-build -f net10.0 -- --results results.json
```

Every suite lives once in `src/Test.Shared` and runs under four hosts: `Test.Automated` (the Touchstone console runner), `Test.Aot`, `Test.Xunit3` and `Test.Nunit`. `Test.Automated` targets net8.0 and net10.0, so `dotnet run` needs `-f`, and it takes the standard Touchstone options (`--suite`, `--test`, `--tag`, `--exclude-tag`, `--parallel`, `--results`). Cases that need Docker (the Linux kernel client and knfsd in privileged containers, NFS-Ganesha, pynfs, Connectathon, nfstest, the Kerberos KDC) skip with a reason when Docker is unavailable. The script-driven cases need PowerShell 7 as `pwsh`. On Docker Desktop, `IdMapSuites/LinuxMountedOwnerMappingRoundTrip` fails because the VM maps NFSv4 owner strings itself; see [Known limitations](docs/known-limitations.md).

`.github/workflows/tests.yaml` builds the solution and runs `Test.Automated` on both frameworks and `Test.Aot` on Ubuntu, Windows and macOS, with the Kerberos KDC started on Ubuntu. The Docker-backed cases run on Ubuntu in the net10.0 step and the AOT job; the net8.0 step sets `OPENNFS_SKIP_DOCKER=1`, which makes every Docker-backed case report Skipped with that reason while all other cases run, because a third pass of the Docker cases took close to three hours. Set the same variable locally to run everything but the Docker cases. The full and AOT suites pass on all three runners; no Windows-hosted server has yet served real NFS clients outside the tests.

| Project | What it is |
| --- | --- |
| `src/OpenNFS.Server` | The embeddable server (package) |
| `src/OpenNFS.Client` | The client (package) |
| `src/OpenNFS.Rpc`, `src/OpenNFS.Protocol.V3`, `.V40`, `.V41`, `.V42` | ONC RPC, XDR, transports and the protocol engines, bundled into both packages |
| `src/OpenNFS.XdrGen` | Generates the XDR codecs from `specs/xdr`; `scripts/Generate-Xdr.ps1 -Check` fails on drift |
| `src/Sample.OpenNfsServer` | Ready-to-run sample host |
| `src/OpenNFS.TestServer`, `src/OpenNFS.TestClient` | Manual tester consoles |
| `src/Test.Shared` and the four runner projects | The test suites and their hosts |

## Documentation

[docs/README.md](docs/README.md) indexes everything. The pages most people need:

- [Hosting a custom file system](docs/hosting-a-custom-filesystem.md): the `INfsFileSystem` contract, caller context, opaque identity and directory paging.
- [Filehandles](docs/filehandles.md): the providers, the server secret, export confinement and files removed while open.
- [Clustering](docs/clustering.md): the shared state store, grace and reclaim across instances.
- [Interop matrix](docs/interop-matrix.md) and the generated [compliance matrix](docs/compliance-matrix.md): what has been checked, against what, with which result.
- [Known limitations](docs/known-limitations.md): what is not supported or not yet verified.
- [TELEMETRY.md](TELEMETRY.md): metrics and spans.

## License

MIT. See [LICENSE.md](LICENSE.md).
