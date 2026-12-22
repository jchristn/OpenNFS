# OpenNFS

OpenNFS is a native C# implementation effort for ONC RPC and NFS. Current scope, support-bar notes, and release gates are tracked in this README and in [docs/release-checklist.md](./docs/release-checklist.md).

## Alpha Status

OpenNFS is an ALPHA repository.

- The current package/version line is `v0.2.1`, but that is not a stability or support claim.
- Public APIs, runtime behavior, interoperability coverage, CI workflows, and documentation are all subject to change without notice.
- Only very limited compatibility testing has been done relative to the eventual support bar. Passing local suites, direct-peer tests, Linux peer checks, or archived subset conformance runs does not imply broad protocol, platform, kernel, or client/server compatibility.

## Current status

This repository is in active implementation and remains alpha.

- `OpenNFS.Server` and `OpenNFS.Client` are the intended public packages.
- No protocol version is yet claimed as supported on a release branch.
- NFSv3 plus MOUNT v3 is now the first working and testable end-to-end protocol surface in this repository.
- That NFSv3-era surface currently passes direct `OpenNFS.Client -> OpenNFS.Server`, `OpenNFS.Client -> Sample.OpenNfsServer`, `OpenNFS.Client -> Linux userspace NFS server`, `OpenNFS.Client -> Linux kernel NFS server`, `Linux kernel client -> OpenNFS.Server`, and `Linux kernel client -> Sample.OpenNfsServer` validation. The current `knfsd` client case combines successful browse and transfer coverage with a missing-entry negative lookup assertion on the same live peer, and the shared recovery suites now also cover dropped-reply reconnect replay plus forced-disconnect variants on the current public client/server path.
- NFSv4.0 is now the second working and testable direct-peer protocol surface in this repository.
- That NFSv4.0 surface currently passes direct `OpenNFS.Client -> OpenNFS.Server`, `OpenNFS.Client -> Sample.OpenNfsServer`, `OpenNFS.Client -> nfs-ganesha`, and `OpenNFS.Client -> knfsd` validation for root discovery, browse/read flows, stateful `WRITE`/`COMMIT` transfer, namespace mutation, stateful open/confirm/close, and positive and negative state-handling variants on the current interop harness, including explicit lease-expiry re-registration recovery and stale-state cleanup coverage on the shared raw and grouped suites.
- The current NFSv4.0 surface also has working and testable positive and negative lock coverage where the configured host surface exposes locking, delegation grant plus `DELEGRETURN` on hosts that expose `INfsDelegations`, plus `SECINFO` discovery, owner and owner-group attribute mapping, ACL `GETATTR`/`SETATTR`, `PUTPUBFH`, `VERIFY`, `NVERIFY`, and explicit capability-gated `OPENATTR`, `DELEGPURGE`, and `RELEASE_LOCKOWNER` results. Those paths are covered with positive and negative raw and grouped validation, with direct `OpenNFS.Client -> OpenNFS.Server` validation on the currently host-backed paths.
- NFSv4.1 session-management is now in place. `EXCHANGE_ID`, `CREATE_SESSION`, `DESTROY_SESSION`, `BIND_CONN_TO_SESSION`, and `SEQUENCE` have typed handlers, a wire-level COMPOUND-over-RPC dispatcher (`Nfs41CompoundService`), an RFC 8881 §18.46.3 slot table with replay caching plus exactly-once handling, and a TCP host (`OpenNfsTcpNfs41ServerHost`). The public client surface ships `OpenNfsV41ClientSession.EstablishAsync`/`SendCompoundAsync`/`TrySendCompoundAsync`/`ReconnectAsync`/`DisposeAsync` with auto-reconnect-and-retry on transport failure, server-owner trunking comparison, partial-success result envelopes (`OpenNfsV41CompoundResult.IsFullSuccess`/`HasPartialResults`/`ReachedServer`), and a typed `OpenNfsV41StatusException` carrying native `nfsstat4` plus normalized `OpenNfsErrorCategory`. The typed `OpenNfsV41CallbackHandler` + `OpenNfsV41CallbackDispatcher` plus `Nfs41CallbackInvoker` exercise full bidirectional CB_COMPOUND wire flow (server `CB_RECALL` → client handler → reply round-trip).
- NFSv4.2 capability-gated operation surface is now wired at the typed processor level. `INfsSparse` and `INfsCopyClone` are real host capability contracts with `SeekAsync`/`AllocateAsync`/`DeallocateAsync`/`ReadSparseAsync` and `CopyAsync`/`CloneAsync`. The typed `Nfs42SparseFileProcessor`, `Nfs42CopyCloneProcessor`, and `Nfs42AdvisoryOperationsProcessor` route every advertised v4.2 op in scope (`SEEK`, `ALLOCATE`, `DEALLOCATE`, `READ_PLUS`, `COPY`, `CLONE`, `IO_ADVISE`, `OFFLOAD_CANCEL`, `OFFLOAD_STATUS`, `WRITE_SAME`, `COPY_NOTIFY`) to the host capability or surface a standards-compliant `NFS4ERR_NOTSUPP` when the host has not opted in. This is not an NFSv4.2 release-support claim until live peer interop and applicable `pynfs` coverage pass.
- RPCSEC_GSS credential / context / sequence / wrap-unwrap / verifier handling is wired end-to-end through a real Kerberos provider. `OpenNfsKerberosMechanism` (in `OpenNFS.Rpc/Security/Kerberos/`) implements `IRpcSecGssMechanism` over `System.Net.Security.NegotiateAuthentication` with `Package = "Kerberos"`. The repository ships a self-contained Dockerized MIT KDC with three principals and exported keytabs, plus a `Run-Probe.ps1` runner that exercises the provider end-to-end against the live KDC. The named acceptance Touchstone gates `Krb5ReadWrite`, `Krb5iDetectsTamper`, `Krb5pEncryptsPayload`, `RpcSecGssContextEstablishment`, `RpcSecGssSequenceWindow`, and `RpcSecGssIntegrityFailureRejected` all pass. See the [RPCSEC_GSS / Kerberos setup](#rpcsec_gss--kerberos-setup) section for the full bootstrap.
- The repository is multi-targeted `net8.0;net10.0`. `krb5p` (privacy via `Wrap`/`Unwrap`) works on both target frameworks. `krb5` and `krb5i` (which need `GSS_GetMIC`/`GSS_VerifyMIC`) require the `net10.0` build because those APIs land in net10 only.
- No protocol version is yet claimed as supported on a release branch.
- Archived real conformance evidence now exists for `pjdfstest` NFSv3 `core`, Connectathon `general`, `pynfs` NFSv4.0, and an initial `pynfs` NFSv4.1 session-management subset. This is still not a release-support claim: broader optional surfaces such as v3 locking and v4.1 callback scenarios are not yet part of the passing release bar, and the privileged CI / release-branch enforcement path is still administrative rather than code-complete.
- Release-readiness automation now includes a formal [release checklist](./docs/release-checklist.md), source-level skipped-test enforcement, a repository-honesty validator, vendored conformance harnesses for `pjdfstest`, Connectathon, and `pynfs`, and workflow scaffolding for hosted and privileged interop. The release gate validates fresh non-synthetic conformance manifests, but no protocol version is described as supported until every applicable checklist item is enforced on the release branch with evidence.
- The current additive compatibility pass introduces `WithServer(...)`, `ConnectAsync(...)` / `DisconnectAsync(...)`, `MountAsync(...)`, explicit MOUNT endpoint configuration for NFSv3, grouped `Exports` helpers that honor that bootstrap endpoint for export enumeration and mount flows, `OpenNfsMountSession` for path-first mounted-export work, and the server-side `OpenNfsServerBuilder.BuildApplication()` / `OpenNfsServerApplication` wrapper for the default runnable server journey. `ConnectAsync(...)` is now explicitly a lifetime-open step rather than an eager reachability probe, and the raw planning/execution entry points remain available as explicitly advanced members in the public API surface.
- The primary client path now also has a bounded OpenCIFS-aligned typed error and non-throwing result layer: `TryConnectAsync(...)`, `TryDisconnectAsync(...)`, `TryMountAsync(...)`, and the new `Exports.Try...Async(...)` bootstrap helpers return `OpenNfsClientResult` / `OpenNfsClientResult<T>`, while the throwing path now surfaces typed `OpenNfsClientStateException`, `OpenNfsClientProtocolException`, `OpenNfsClientIoException`, `OpenNfsMountV3StatusException`, and `OpenNfsV3StatusException` failures with normalized `OpenNfsErrorCategory` values. Broader grouped/server parity and NFSv4 partial-success envelopes remain open.
- The managed server lifecycle now also has a bounded OpenCIFS-aligned non-throwing layer: `OpenNfsServerApplication.TryRunAsync(...)`, `TryStartAsync(...)`, and `TryStopAsync(...)` return `OpenNfsServerResult` and preserve typed `OpenNfsServerStateException` failures for duplicate starts, bind conflicts, and disposed-application misuse.
- The current server surface now also exposes local export introspection consistently across `OpenNfsServerBuilder`, `OpenNfsServer`, and `OpenNfsServerApplication` through `GetExportsAsync(...)`, which keeps the managed server path closer to the equivalent OpenCIFS local-share snapshot flow without exposing protocol host types.
- The current NFSv4.0 path now also has a bounded identity service: `OpenNfsClient.Identity` exposes owner/group read and update helpers, and `IOpenNfsClientIdentityPolicy` plus `OpenNfsLinuxStyleIdentityPolicy` let consumers normalize server-returned owner strings into local display names without rewriting the underlying wire values. Direct peer and sample-artifact coverage now passes owner/group round-trips and restart persistence on the managed path, and the shared `IdMapSuites` now also proves real Linux-kernel-mounted `stat` / `chown` behavior against `Sample.OpenNfsServer`.
- `OpenNFS.Server` now includes a built-in disk-backed `UseLocalFileSystem()` path, so a consumer can stand up a real export without first implementing `INfsFileSystem`.
- `v0.1.1` hardens and widens the mounted-session client path: `WriteAllBytesAsync` now creates missing files, truncates longer files, continues NFSv3 short writes, and commits unstable data with write-verifier checks; transfers are sized from `FSINFO`; and the session gains ranged and streaming reads (`ReadAsync`, `OpenReadAsync`), streaming writes (`WriteAsync`), `RenameAsync`, `ListWithAttributesAsync` (`READDIRPLUS` with a `READDIR` fallback), `CreateDirectoryAsync(path, createParents, ...)`, `ExistsAsync`, `SetLengthAsync`, and `SetTimesAsync`. NFSv3 `SETATTR` is now available end to end: `FileApis.SetAttributesV3Async(...)` on the client, and the optional `INfsAttributeMutation` host capability (implemented by `UseLocalFileSystem()` and the sample) on the server, so Linux clients can truncate (`O_TRUNC`, `truncate`), `touch -d`, and `chmod` over NFSv3 and NFSv4.0. Opt-in portmapper discovery (`WithPortmapperDiscovery()`) finds `rpc.mountd` on servers such as Linux knfsd. The new `MountSessionSuites` and `InteropMountSessionSuites` cover these paths against OpenNFS, Linux knfsd, NFS-Ganesha, and the Linux kernel client; see [CHANGELOG.md](./CHANGELOG.md).
- `OpenNFS.Server` now also exposes `OpenNfsServerApplication` as the primary runnable host surface, and the shared suites now validate both direct and clean-package-consumer server startup over real NFSv3 and NFSv4.0 traffic.
- `Sample.OpenNfsServer` now also consumes the shipped `appsettings.sample.json` through `--config`, so the documented sample bootstrap path is a real runtime path rather than a stale illustrative file.
- `Sample.OpenNfsServer` now has first-class sample acceptance coverage for config-file startup, Linux kernel mount/read/write, denied mounts, persistent filehandle behavior across restart, and direct NFSv4.0 capability validation for ACLs, owner/group mapping, delegations, conflicting locks, and ACL persistence across restart. The Kerberos provider works end-to-end against the test KDC at the GSS level; the remaining `SampleServerSuites/KerberosMount` gate (Linux kernel `mount -o sec=krb5` against the sample artifact) needs the sample's MOUNT v3 + NFSv3 dispatchers to validate per-call verifier MICs through the registered mechanism on every RPC, which is the next sample-server integration slice.
- The public package story is now validated from clean temp consumer apps, not just from project references inside this repository. Shared client and server surface suites pack both public packages to a local feed, restore them into clean console apps, and execute positive and negative variants outside this solution. That clean-consumer matrix now includes `OpenNFS.Server -> Linux kernel client` and `OpenNFS.Client -> Sample.OpenNfsServer`, `OpenNFS.Client -> knfsd`, and `OpenNFS.Client -> nfs-ganesha`. Both public packages now produce `.nupkg` and `.snupkg` artifacts, and both carry the internal runtime implementation assemblies they need instead of depending on non-public NuGet packages.
- The repository now also includes `OpenNFS.TestClient` and `OpenNFS.TestServer`: menu-driven console tools for manually exercising the current public client and server surfaces. The client can configure explicit `AUTH_SYS` machine, uid, gid, and supplementary group values, list exports, mount an export, browse and mutate files, inspect metadata, and upload or download content. The server can stand up a temporary disk-backed export with configurable ports, export path, read-only mode, and mount-denial behavior so other NFS clients can connect to it directly.
- The repository currently provides:
  - a buildable multi-project solution under `src/`
  - package and build governance files under `src/`
  - a public client configuration, lifetime, low-level raw request-planning and raw v3 request-execution surface, raw NFSv4 COMPOUND planning and execution surface, grouped convenience API surface, typed NFSv3 and NFSv4.0 file, directory, state/session, lock, ACL, delegation, and security-discovery reply models, typed MOUNT v3 reply decoding helpers, typed NFSv4.0 root-discovery helpers, and grouped NFSv3 plus MOUNT v3 execution paths over TCP with v3-era UDP fallback, with transport policy, primary and alternate endpoints, endpoint selection mode, retry policy, authentication flavor, timeout configuration, cancellation-aware open/close/dispose behavior, explicit ONC RPC program/version binding for v3-era raw calls, validated NFSv3 procedure request/plan/reply models, validated NFSv4 COMPOUND request/plan/reply models, grouped `Directories`, `Files`, `Exports`, `Locks`, `Sessions`, and `Administration` helpers, typed `GETATTR`/`ACCESS`/`LOOKUP`/`READ`/`READLINK`/`READDIR`/`READDIRPLUS`/`FSSTAT`/`FSINFO`/`PATHCONF`/`WRITE`/`COMMIT`/`CREATE`/`MKDIR`/`REMOVE`/`RMDIR`/`RENAME`/`SYMLINK`/`LINK` grouped NFSv3 helpers, typed NFSv4.0 `PUTROOTFH`/`GETATTR`/`ACCESS`/`LOOKUP`/`LOOKUPP`/`SECINFO`/`READ`/`WRITE`/`COMMIT`/`READLINK`/`READDIR`/`CREATE`/`REMOVE`/`RENAME`/`LINK`/ACL grouped helpers, caller-selected NFSv4.0 grouped `GETATTR` requests for owner, owner-group, ACL, and ACL-support attribute mapping, typed NFSv4.0 `SETCLIENTID`/`SETCLIENTID_CONFIRM`/`OPEN`/`OPEN_CONFIRM`/`OPEN_DOWNGRADE`/`RENEW`/`CLOSE`/`LOCKT`/`LOCK`/`LOCKU`/`DELEGRETURN` grouped helpers and reply models, typed NLM v4 `TEST`/`LOCK`/`CANCEL`/`UNLOCK` grouped lock helpers and reply models, grouped NLM v4 execution over the real TCP NLM listener, executable NFSv3/MOUNT v3/NLM v4 `NULL` probes on the grouped administrative surface, typed `MNT`/`EXPORT`/`DUMP` MOUNT v3 decode models plus `UMNT`/`UMNTALL` reply validation, and idempotency-aware retry, timeout, and reply-validation infrastructure for current grouped and raw v3 plus raw v4 client execution, alongside a public server construction surface with `OpenNfsServer`, `OpenNfsServerBuilder`, direct export configuration, a mandatory `INfsFileSystem` host contract, and capability-composed optional host seams
  - an additive compatibility-oriented client layer with `WithServer(...)` builder aliases, optional `WithMountEndpoint(...)` / `WithMountPort(...)` NFSv3 bootstrap configuration, `ConnectAsync(...)` / `DisconnectAsync(...)` lifecycle aliases, `MountAsync(...)`, `TryConnectAsync(...)`, `TryDisconnectAsync(...)`, `TryMountAsync(...)`, export bootstrap `Try...Async` helpers returning `OpenNfsClientResult` / `OpenNfsClientResult<T>`, typed `OpenNfsClientException` subclasses for state, protocol, transport, MOUNT v3, and NFSv3 path failures, a grouped `Identity` helper with pluggable `IOpenNfsClientIdentityPolicy` mapping for the current NFSv4.0 owner and owner-group surface, and export-scoped `OpenNfsMountSession` path-first `Files`, `Directories`, and `Metadata` helpers over the current NFSv3 mounted-export flow while the exact raw and handle-based APIs remain available as explicitly advanced members
  - public server-side filehandle contracts with intrinsic and persistent mapping providers, including host-supplied stable identities for rename-safe mappings, a public `OpenNfsServerApplication` wrapper surfaced through `OpenNfsServerBuilder.BuildApplication()` for the default runnable host journey, a public mount-authorization seam for host-driven export filtering and mount allow/deny decisions, a built-in `LocalNfsFileSystem` backend surfaced through `OpenNfsServerBuilder.UseLocalFileSystem()`, and a runnable sample provider that now exercises the currently advertised optional host seams for ACLs, id mapping, delegations, and locking over a real disk-backed export
  - typed request and response context models for every current host-facing server operation, covering export discovery, path-info resolution, child lookup, directory enumeration, file reads, symbolic-link reads, file writes, file commit, path create/delete/rename, symbolic-link create, hard-link create, filehandle create/resolve, and protocol-neutral lock flows
  - vendored RFC/XDR source material under `specs/xdr/`, including extracted RPC and NFSv4 `.x` inputs plus normalized `nfs3.x`, `mount3.x`, `nlm3.x`, `nlm4.x`, and `nsm.x`
  - an `OpenNFS.XdrGen` tool that validates the XDR generation manifest, parses vendored `.x` entry points into AST documents with contextual errors, regenerates checked-in `Generated/*.g.cs` model and codec files for the internal RPC and protocol projects, and verifies output drift in `--check` mode
  - low-level `OpenNFS.Rpc.Xdr` reader and writer primitives for scalar values, opaque and string payloads, arrays, discriminated unions, bounded decode failures, and generated-code integration support
  - `OpenNFS.Rpc.RpcMessages` and `OpenNFS.Rpc.RecordMarking` helpers for ONC RPC call/reply envelopes, `AUTH_NONE` and `AUTH_SYS` containers, accepted and rejected reply shaping, and RFC 5531 record-marking encode/decode
  - `OpenNFS.Rpc.Transport` abstractions for stream-backed TCP framing, datagram-backed UDP flows, transport timeouts, and explicit v3-era UDP policy gating
  - `OpenNFS.Rpc.RpcBind` primitives for in-memory portmap v2 and rpcbind v3/v4 registration, lookup, unregister, and RPC envelope dispatch flows over the generated corpus
  - `OpenNFS.Rpc.Replay` primitives for expiring reply caches and deterministic request-correlation keys
  - `OpenNFS.Protocol.V3` core procedure metadata, the first NFSv3 server dispatcher foundation, a dispatcher-level duplicate-request cache for retry-safe v3 replay, filesystem-backed handlers for `GETATTR`, `LOOKUP`, `ACCESS`, `READ`, `READLINK`, `WRITE`, `CREATE`, `MKDIR`, `SYMLINK`, `REMOVE`, `RMDIR`, `RENAME`, `LINK`, `COMMIT`, `READDIR`, `READDIRPLUS`, `FSSTAT`, `FSINFO`, and `PATHCONF`, plus `SETATTR` size, mode, and timestamp changes routed through the optional `INfsAttributeMutation` host capability (with the previous standards-compliant rejection when a host does not implement it) and an explicit standards-compliant rejection path for `MKNOD`, the first MOUNT v3 server-side dispatcher for `MNT`, `DUMP`, `UMNT`, `UMNTALL`, and `EXPORT`, the first NLM v4 server-side dispatcher for synchronous `TEST`/`LOCK`/`CANCEL`/`UNLOCK` plus fire-and-forget message/result procedure handling over the public locking seam, and the first NSM server-side dispatcher for `SM_STAT`, `SM_MON`, `SM_UNMON`, `SM_UNMON_ALL`, `SM_SIMU_CRASH`, and `SM_NOTIFY`, including blocked-waiter tracking, unlock-triggered wakeup, in-process granted-callback dispatch, NSM monitor and callback registration state, simulated restart state transitions, grace-period gating for NLM reclaim flows, transport-aware requester identity for replay correlation, and reusable TCP host listeners for MOUNT v3, NFSv3, NLM v4, and NSM, alongside validated export lookup, root filehandle issuance, in-memory mount tracking, host-driven export filtering and mount authorization, deterministic synthetic metadata, real child-path, directory-enumeration, byte-range read, symbolic-link target read, byte-range write, symbolic-link creation, hard-link creation over the current host seam, cross-directory rename and replacement flows, reboot-sensitive per-server write verifiers, requested `UNSTABLE`/`DATA_SYNC`/`FILE_SYNC` write handling, weak cache consistency timestamp and size reporting, cookie-verifier and resumable-directory-read handling, stale-handle, blocked-lock, denied-lock, grace-period, duplicate-replay, and unknown-entry mapping, RPC `GARBAGE_ARGS` handling, malformed `AUTH_SYS` rejection, and explicit `PROC_UNAVAIL` paths for `MKNOD`, `SHARE`, `UNSHARE`, `FREE_ALL`, and other non-core work that remains outside the current implementation surface
  - `OpenNFS.Protocol.V40` the first NFSv4.0 COMPOUND server foundation, including minor-version mismatch handling, current and saved filehandle state, `OP_ILLEGAL` shaping, partial attribute encoding for `SUPPORTED_ATTRS`/`TYPE`/`CHANGE`/`SIZE`/`FILEHANDLE` plus owner and owner-group identity strings when the host exposes id mapping and ACL plus ACL-support attribute handling when the host exposes `INfsAcls`, the current namespace plus mutation slice over the public host contracts (`PUTROOTFH`, `PUTPUBFH`, `PUTFH`, `SAVEFH`, `RESTOREFH`, `GETFH`, `GETATTR`, `SETATTR` for ACL replacement, `ACCESS`, `VERIFY`, `NVERIFY`, `LOOKUP`, `LOOKUPP`, `SECINFO`, `READ`, `READDIR`, `READLINK`, `CREATE` for directory and symbolic-link objects, `LINK`, `RENAME`, and generic `REMOVE`), explicit capability-gated `OPENATTR`, `DELEGPURGE`, and `RELEASE_LOCKOWNER` responses for the current advertised feature set, the first in-memory stateful-open slice with `SETCLIENTID`, `SETCLIENTID_CONFIRM`, `OPEN`, `OPEN_CONFIRM`, `OPEN_DOWNGRADE`, `RENEW`, and `CLOSE`, the first stateful transfer slice with `WRITE` and `COMMIT` validated against open and lock stateids with reboot-sensitive write verifiers, the first byte-range locking plus simulated grace-period reclaim slice with `LOCKT`, `LOCK`, `LOCKU`, `CLAIM_PREVIOUS` reclaim open, reclaim-aware `LOCK`, clientid confirmation, lease refresh, share reservations, open-owner and lock-owner seqids, lock-owner tables, `GRACE` / `NO_GRACE` / `RECLAIM_BAD` handling, and stateid tracking, plus the first delegation slice with host-backed grant, conflict-driven recall notification, `NFS4ERR_DELAY` conflict shaping, and `DELEGRETURN`, alongside a reusable TCP `OpenNfsTcpNfs40ServerHost` for the current NFSv4.0 wire surface
  - `OpenNFS.Server` export-resolution validation over the public host contracts, including static and provider-backed export composition, host-driven mount authorization and export visibility decisions, stable capability discovery for locking, ACLs, delegations, copy/clone, sparse files, and identity mapping, a protocol-neutral `INfsLocking` request/response seam for advisory byte-range locks, typed host operation contexts, plus default and persistent filehandle policy surfaces
  - a runnable `Sample.OpenNfsServer` artifact that seeds a minimal export tree by default, serves the current TCP MOUNT v3, NFSv3, and NFSv4.0 surfaces through the public `OpenNfsServerApplication` wrapper over the internal protocol hosts, supports persistent filehandle mappings, persistent ACL state, configurable owner and owner-group identity mapping, the current delegation and locking baseline, consumes the shipped config file through `--config` with config-relative source and state paths, and can be exercised by both `OpenNFS.Client` and real Linux clients in the shared interop suite
  - Touchstone runners and shared suite descriptors for baseline repository, XDR runtime, RPC envelope and record-marking behavior, transport framing and timeout behavior, rpcbind and portmap registration flows, replay-cache behavior, NFSv3 duplicate-request replay behavior, generated model round-trips, parser, generated-output validation, filehandle persistence behavior, server operation-context cancellation behavior, the first NFSv3 procedure-catalog, dispatcher, metadata-handler, directory-enumeration, MOUNT v3 server foundation, the full currently advertised NFSv4.0 COMPOUND core-operation binding surface, the first NFSv4.0 stateful-open foundation, the first NFSv4.0 grouped write and stateful transfer foundation, the first NFSv4.0 locking and grace-period reclaim foundation, the first NFSv4.0 security-discovery, identity-attribute, ACL, and delegation foundation, NLM v4 locking foundation, and NSM monitor/restart-recovery coverage, including explicit positive and negative duplicate-write replay, blocking-wakeup, granted-callback, NSM monitor/notify, restart-reclaim, NFSv4.0 raw COMPOUND execution, raw NFSv4.0 advanced core-op fidelity, raw NFSv4.0 lock and reclaim cases, raw `SECINFO`, owner/owner_group, ACL attribute, and delegation recall cases, NFSv4.0 grouped read-only client cases, NFSv4.0 grouped mutation client cases, NFSv4.0 grouped stateful-open client cases, NFSv4.0 grouped write client cases, NFSv4.0 grouped lock client cases, NFSv4.0 grouped recovery client cases, NFSv4.0 grouped security-discovery, identity-mapping, ACL, and delegation client cases, and real TCP NLM-listener execution coverage, host-driven mount authorization/filtering, plus client configuration, lifetime, raw request-planning, raw v3 execution, raw v4 execution, grouped convenience API, typed NFSv3 and NFSv4.0 file, directory, stateful, lock, reclaim, ACL, delegation, and security-discovery decode and execution, typed MOUNT v3 reply decoding, typed grouped NLM v4 lock execution and decode, grouped MOUNT v3 execution with v3-era UDP fallback, internal transport-pipeline behavior, and Docker-backed `InteropSuites` coverage that auto-runs when the local Docker daemon is reachable and exercises `OpenNFS.Client -> OpenNFS.Server`, `OpenNFS.Client -> Sample.OpenNfsServer`, `OpenNFS.Client -> Linux userspace NFS server`, `OpenNFS.Client -> Linux kernel NFS server`, `Linux kernel client -> OpenNFS.Server`, and `Linux kernel client -> Sample.OpenNfsServer` over NFSv3-era flows, plus direct `OpenNFS.Client -> OpenNFS.Server`, `OpenNFS.Client -> Sample.OpenNfsServer`, `OpenNFS.Client -> nfs-ganesha`, and `OpenNFS.Client -> knfsd` validation for the current NFSv4.0 browse, mutation, stateful-open, confirm, close, transfer, state-error, public-root, verify, and capability-gated paths, with current host-backed security-discovery coverage and current host-backed delegation grant plus return coverage, and explicit positive and negative variants

Out of scope:

- pNFS layout protocols, layout advertisement, and data-server flows. OpenNFS does not implement pNFS. There is no plan to add it; this is an explicit non-goal, not a deferral.
- RDMA transport

RDMA remains out of scope for the current release line and may be evaluated as a separate feature line in a later phase. pNFS stays a permanent non-goal: OpenNFS targets server-and-client over standard ONC RPC transports, not the layout-and-data-server split that pNFS introduces.

## Repository layout

```text
.
|-- .github/
|   `-- workflows/
|-- assets/
|   `-- grafana/          (OpenNFS Grafana dashboards)
|-- docker/               (sample server + OpenTelemetry Collector, Prometheus, Tempo, Grafana)
|-- docs/
|-- scripts/
|-- specs/
|   `-- xdr/
|-- src/
|   |-- Directory.Build.props
|   |-- Directory.Build.targets
|   |-- Directory.Packages.props
|   |-- OpenNFS.sln
|   |-- OpenNFS.Client/
|   |-- OpenNFS.Protocol.V3/
|   |-- OpenNFS.Protocol.V40/
|   |-- OpenNFS.Protocol.V41/
|   |-- OpenNFS.Protocol.V42/
|   |-- OpenNFS.Rpc/
|   |-- OpenNFS.Server/
|   |-- OpenNFS.TestClient/
|   |-- OpenNFS.TestServer/
|   |-- OpenNFS.XdrGen/
|   |-- Sample.OpenNfsServer/
|   |-- Test.Aot/
|   |-- Test.Automated/
|   |-- Test.Nunit/
|   |-- Test.Shared/
|   `-- Test.Xunit3/
|-- CHANGELOG.md
|-- LICENSE.md
|-- README.md
`-- TELEMETRY.md
```

## Build and validation

```powershell
dotnet build src/OpenNFS.sln -c Release
powershell -ExecutionPolicy Bypass -File .\scripts\Generate-Xdr.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\Generate-Xdr.ps1 -Check
powershell -ExecutionPolicy Bypass -File .\scripts\release\Assert-NoSkippedTests.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\release\Assert-ReleaseChecklist.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\release\Assert-RepositoryHonesty.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\release\Invoke-ReleaseValidation.ps1 -PlanOnly -IncludePack
dotnet run --project src\Test.Automated\Test.Automated.csproj -c Release --no-build --framework net10.0 -- --results artifacts\touchstone-results.json
dotnet run --project src\Test.Automated\Test.Automated.csproj -c Release --no-build --framework net10.0 -- --suite MountSessionSuites --suite InteropMountSessionSuites --results artifacts\touchstone-targeted.json
dotnet test src\Test.Xunit3\Test.Xunit3.csproj -c Release --no-build
dotnet test src\Test.Nunit\Test.Nunit.csproj -c Release --no-build
dotnet publish src\Test.Aot -c Release -r osx-arm64 -o out\aot
```

When the local Docker daemon is reachable, the shared runners also execute the Docker-backed `InteropSuites`. When Docker is unavailable, those cases are skipped with an explicit reason instead of failing unrelated validation.

On Linux and macOS, the script-driven cases (release validators, conformance harnesses, the Kerberos probe) need PowerShell 7 as `pwsh` on `PATH`, for example via `dotnet tool install --global PowerShell`. On Apple Silicon, the unfs3 peer image runs under amd64 emulation. Docker Desktop VMs that ship their own `nfsidmap` request-key handler resolve NFSv4 owner strings in the VM rather than in the client container, so `IdMapSuites/LinuxMountedOwnerMappingRoundTrip` sees `nobody:nobody` there; the case needs a Docker kernel whose idmapper falls back to the container's `rpc.idmapd`.

`Test.Automated` is the exhaustive runner. It executes the full shared Touchstone catalog, including Docker-backed interop, packaged-consumer validation, and other heavyweight matrix cases. `Test.Xunit3` and `Test.Nunit` expose the same full catalog to IDE test explorers (one run-all test, plus one row per case with tags as categories and skips as native skips); CI builds them but runs the suite once, through `Test.Automated`. `Test.Aot` runs the full catalog as a native AOT binary (see [AOT support](#aot-support)). The `Tests` GitHub Actions workflow (`.github/workflows/tests.yaml`) runs `Test.Automated` on `net8.0` and `net10.0` and `Test.Aot` on `ubuntu-latest`, `windows-latest`, and `macos-latest` on every push and pull request; Docker-backed cases run on `ubuntu-latest` and report Skipped elsewhere.

`Test.Automated` uses the Touchstone console runner, so it accepts `--suite <SuiteId>`, `--test <SuiteId.CaseId>`, `--tag`, `--exclude-tag`, `--results`, `--html`, and `--help` for targeted validation when you only need the suites touched by a slice instead of the full matrix. `Test.Automated` multi-targets `net8.0` and `net10.0`, so `dotnet run` needs `--framework`; the packaging and sample-artifact cases expect a prior `dotnet build src/OpenNFS.sln -c Release`.

`MountSessionSuites` covers the mounted-session client surface, NFSv3 and NFSv4.0 `SETATTR`, the attribute-mutation capability, fault-injected short writes, write-verifier changes, restrictive `FSINFO` limits, `READDIRPLUS` fallback, and portmapper discovery against in-process servers. `InteropMountSessionSuites` runs the same mounted-session scenario matrix (including 1,500-entry listings and 32-way concurrency) against Docker Linux knfsd and NFS-Ganesha peers, portmapper discovery against knfsd's rpcbind, and Linux kernel client truncation over NFSv3 and NFSv4.0 against `Sample.OpenNfsServer`.

The formal support-claim gate is tracked in [docs/release-checklist.md](./docs/release-checklist.md). The release scripts now validate that checklist, ban explicit skipped-test markers in source, validate that the repo still carries the required no-overclaim disclaimers and no placeholder markers in implementation code, and require fresh non-synthetic conformance manifests for `pjdfstest`, Connectathon, and `pynfs` before a support claim can advance.

The shared compatibility coverage also compiles the canonical README client and server snippets against clean packaged consumer apps, while the packaged-consumer and sample/interop suites execute the equivalent runtime flows against real peers.

## AOT support

Supported. `OpenNFS.Server`, `OpenNFS.Client`, and the internal runtime assemblies they bundle (`OpenNFS.Rpc`, `OpenNFS.Protocol.V3`, `OpenNFS.Protocol.V40`, `OpenNFS.Protocol.V41`, `OpenNFS.Protocol.V42`) set `IsAotCompatible`, so the trim and AOT analyzers run on every build, and they publish under native AOT with no `IL2xxx` or `IL3xxx` warnings on `net10.0`. The libraries have no third-party dependencies, use no `Reflection.Emit` or runtime code generation, and serialize the persistent filehandle map with source-generated `System.Text.Json` metadata. `OpenNfsServerApplication` loads its protocol hosts by name from the bundled assemblies (they reference `OpenNFS.Server`, so the reference cannot go the other way); `DynamicDependency` attributes keep those host types through trimming.

`src/Test.Aot` runs every suite in `OpenNfsSuites.All`, the same catalog `Test.Automated` runs, as a native binary built with `TreatWarningsAsErrors`. No descriptor is left out. The binary still needs the .NET SDK and a Release build of the solution on the machine, because the sample-server, packaging, and packaged-consumer cases start `Sample.OpenNfsServer` and clean consumer apps with `dotnet`.

```bash
dotnet build src/OpenNFS.sln -c Release
dotnet publish src/Test.Aot -c Release -r linux-x64 -o out/aot   # osx-arm64, win-x64
./out/aot/Test.Aot --results results-aot.json
```

## Interactive test tools

The repo now ships two menu-driven console tools for manual exercise of the current public API surface.

Start the temporary test server:

```powershell
dotnet run --project src/OpenNFS.TestServer/OpenNFS.TestServer.csproj -c Release
```

Typical server flow:

- `start` to bind the MOUNT v3, NFSv3, and NFSv4.0 listeners
- `show` to review the bound ports and backing-store path
- `tree`, `mkdir`, `write`, and `delete` to manipulate the temporary backing directory
- `readonly on|off`, `denymounts on|off`, `v3 on|off`, and `v40 on|off` to change the exposed behavior before `start`

Start the menu client:

```powershell
dotnet run --project src/OpenNFS.TestClient/OpenNFS.TestClient.csproj -c Release
```

Typical client flow:

- `server localhost 2049` and optionally `mountendpoint localhost 20048`
- `authsys myhost 501 20 10,11` to set the current `AUTH_SYS` machine, uid, gid, and supplementary gids
- `connect`
- `exports` to enumerate available exports
- `mount /exports/test`
- `ls`, `cd`, `stat`, `cat`, `write`, `mkdir`, `rm`, `rmdir`, `put`, and `get` to exercise the mounted-session surface

These tools are for manual integration work and debugging. They are anchored to the best-covered public paths in the repo today: mounted-session NFSv3 for the test client, and the public `OpenNfsServerApplication` host path for the test server.

## Usage examples

These examples are intentionally anchored to the best-covered paths in the repo today: NFSv3 plus MOUNT v3 for full browse/read/write flows, and direct-peer NFSv4.0 for root discovery, namespace, stateful-open, and `WRITE`/`COMMIT` transfer flows.

### Client example

For NFSv3, many servers expose separate MOUNT and NFS endpoints. The additive happy path now supports that directly on one client: configure the NFS endpoint, optionally configure a dedicated MOUNT endpoint, connect once, and call `MountAsync(...)` to get an export-scoped `OpenNfsMountSession`.

`ConnectAsync(...)` intentionally opens only the client lifetime. It does not perform eager server reachability checks, version negotiation, or mount bootstrap RPCs; those happen when you issue the first real protocol operation.

```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using System.Text;
using OpenNFS.Client;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("nfs.example.net", 2049)
    .WithMountEndpoint("nfs.example.net", 20048)
    .WithAuthSysCredentials("nfs-client", 1001, 1001, new uint[] { 1001, 1002 })
    .WithUdpForNfsV3(true)
    .Build();

await client.ConnectAsync(cancellationToken);

IReadOnlyList<OpenNfsExportV3Entry> availableExports = await client.Exports.ListExportsV3Async(cancellationToken);

await using OpenNfsMountSession session = await client.MountAsync("/data", cancellationToken);

IReadOnlyList<OpenNfsV3DirectoryEntry> rootEntries = await session.Directories.ListAsync("/", cancellationToken);
byte[] bytes = await session.Files.ReadAllBytesAsync("/docs/readme.txt", cancellationToken);
OpenNfsV3Attributes attributes = await session.Metadata.GetAttributesAsync("/docs/readme.txt", cancellationToken);

await session.Directories.CreateFileAsync("/docs/notes.txt", failIfExists: true, cancellationToken);
await session.Files.WriteAllBytesAsync(
    "/docs/notes.txt",
    Encoding.UTF8.GetBytes("updated from OpenNFS.Client\n"),
    OpenNfsWriteStability.FileSync,
    cancellationToken);

await session.Directories.DeleteFileAsync("/docs/notes.txt", cancellationToken);

await client.DisconnectAsync(cancellationToken);
```

If the server uses the same endpoint for both MOUNT and NFS, omit `WithMountEndpoint(...)` and `MountAsync(...)` will reuse the primary endpoint.

If you prefer the aligned non-throwing path for expected bootstrap negatives, the current primary client surface now also exposes bounded `Try...Async` companions:

```csharp
using System.Collections.Generic;
using System.Threading;
using OpenNFS.Client;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("nfs.example.net", 2049)
    .WithMountEndpoint("nfs.example.net", 20048)
    .Build();

OpenNfsClientResult connectResult = await client.TryConnectAsync(cancellationToken);
connectResult.EnsureSuccess();

OpenNfsClientResult<IReadOnlyList<OpenNfsExportV3Entry>> exportsResult =
    await client.Exports.TryListExportsV3Async(cancellationToken);
exportsResult.EnsureSuccess();

OpenNfsClientResult<OpenNfsMountSession> mountResult =
    await client.TryMountAsync("/data", cancellationToken);

if (!mountResult.IsSuccess)
{
    Console.WriteLine(mountResult.ErrorCategory + ": " + mountResult.Exception?.Message);
    return;
}

await using OpenNfsMountSession session = mountResult.GetValueOrThrow();

OpenNfsClientResult disconnectResult = await client.TryDisconnectAsync(cancellationToken);
disconnectResult.EnsureSuccess();
```

The current mounted-session contract is intentionally narrow and explicit:

- Resolution is scoped to the mounted export root.
- Paths are re-resolved on each operation; there is no local handle cache. Server transfer sizes (`FSINFO`) are fetched once per session and cached.
- Same-session create, write, rename, and delete operations are immediately visible through that same session.
- One session (and one client) is safe for concurrent operations: RPCs are multiplexed by a unique, randomly seeded xid over a small pool of persistent TCP connections per endpoint (default 4, `WithMaxConnectionsPerEndpoint(...)`; idle connections close after `WithIdleConnectionTimeout(...)`, default 30 seconds), and 32-way concurrent read/write/lookup/list stress passes against OpenNFS, knfsd, and NFS-Ganesha. A broken connection fails its in-flight calls with `OpenNfsClientIoException`; the next call reconnects. Idempotent calls follow the retry policy; non-idempotent calls are not retransmitted after a disconnect.
- Path components are used verbatim (leading, trailing, and repeated spaces and Unicode are preserved); only `/` (and `\`) separate components, and `.`/`..` are rejected. A Windows-hosted `UseLocalFileSystem()` server rejects names Windows cannot store verbatim (trailing space or dot, `<>:"|?*`, device names such as `CON`) with `NFS3ERR_INVAL` instead of aliasing them.
- Disposing a session created by `MountAsync(...)` sends a best-effort MOUNT `UMNT`; it never throws.
- No cross-session coherence guarantee is implied.
- Relative navigation segments such as `.` and `..` are rejected.

### Mounted-session file, directory, and metadata APIs

`OpenNfsMountSession` covers whole-file, ranged, and streaming I/O plus the usual namespace and metadata operations. Every call takes a required `CancellationToken`; failures surface as `OpenNfsV3StatusException` (with the native `Status`), `OpenNfsClientProtocolException`, or `OpenNfsClientIoException`.

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using OpenNFS.Client;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithPrimaryEndpoint("nfs.example.net", 2049)
    .WithMountEndpoint("nfs.example.net", 20048)
    .Build();
await client.ConnectAsync(cancellationToken);
await using OpenNfsMountSession session = await client.MountAsync("/data", cancellationToken);

// Directories: mkdir -p semantics, existence checks, and listings with attributes (READDIRPLUS).
await session.Directories.CreateDirectoryAsync("/blobs/2026/09", createParents: true, cancellationToken);
bool exists = await session.Metadata.ExistsAsync("/blobs/2026/09", cancellationToken);
IReadOnlyList<OpenNfsV3DirectoryPlusEntry> entries =
    await session.Directories.ListWithAttributesAsync("/blobs/2026/09", cancellationToken);
foreach (OpenNfsV3DirectoryPlusEntry entry in entries)
{
    Console.WriteLine(entry.Name + " " + entry.Attributes!.SizeBytes + " " + entry.Attributes.ModifyTime.ToDateTimeUtc().ToString("O"));
}

// Whole-file writes create the file when missing and leave it exactly equal to the payload.
await session.Files.WriteAllBytesAsync("/blobs/2026/09/a.bin", Encoding.UTF8.GetBytes("hello"), OpenNfsWriteStability.Unstable, cancellationToken);

// Streaming writes: null length copies to end of stream; an explicit length must be fully available.
using (FileStream source = File.OpenRead(@"C:\temp\large.bin"))
{
    await session.Files.WriteAsync("/blobs/2026/09/large.bin", source, length: null, OpenNfsWriteStability.Unstable, cancellationToken);
}

// Ranged reads and a lazily-fetched, seekable read stream.
byte[] firstBytes = await session.Files.ReadAsync("/blobs/2026/09/large.bin", offset: 0, count: 4096, cancellationToken);
await using (Stream stream = await session.Files.OpenReadAsync("/blobs/2026/09/large.bin", cancellationToken))
{
    stream.Seek(-16, SeekOrigin.End);
    byte[] tail = new byte[16];
    int read = await stream.ReadAsync(tail, cancellationToken);
}

// Rename (files or directories), truncate or extend, and set timestamps.
await session.Files.RenameAsync("/blobs/2026/09/a.bin", "/blobs/2026/09/b.bin", cancellationToken);
await session.Metadata.SetLengthAsync("/blobs/2026/09/b.bin", 2, cancellationToken);
await session.Metadata.SetTimesAsync("/blobs/2026/09/b.bin", accessTimeUtc: null, modifyTimeUtc: DateTime.UtcNow.AddDays(-1), cancellationToken);
```

Write semantics shared by `WriteAllBytesAsync` and `WriteAsync`:

- A missing file is created with `CREATE` (UNCHECKED); the parent directory must already exist (`NoEntry` otherwise), and a directory target fails with `IsDirectory`.
- Every `CREATE` and `MKDIR` carries an explicit mode: `0644` for files and `0755` for directories by default, configurable with `WithDefaultCreateModes(fileMode, directoryMode)` (pass modes with your umask applied). Without it some servers (Linux knfsd) create mode-`000` entries that a non-root AUTH_SYS user cannot use.
- After the data is written, a longer existing file is truncated with `SETATTR`, so the result is exactly the payload; an empty payload produces an empty file.
- NFSv3 short writes are continued from `offset + count`; a zero-byte acknowledgement is a protocol error.
- When any `WRITE` reply is weaker than `FILE_SYNC`, the client sends `COMMIT` and checks the write verifier. If the verifier changed (for example after a server restart), the data is rewritten once with `FILE_SYNC` (RFC 1813 section 3.3.21). Non-seekable `WriteAsync` sources cannot be replayed, so that case throws `OpenNfsClientIoException`, as does a verifier that keeps changing.
- Transfers are chunked by the server's `FSINFO` preferred sizes (bounded by the advertised maximums), fetched once per mounted session, with a 64 KiB fallback. Reads that start at an unaligned offset are shortened to end on a 4 KiB page boundary, the same request shape as the Linux client (Linux knfsd drops the connection for some unaligned full-size READs).

For lower-level control, `client.Files.SetAttributesV3Async(...)` issues NFSv3 `SETATTR` directly with an `OpenNfsV3SetAttributes` change set (mode, uid, gid, size, and access/modify time as don't-change, server time, or client time) and an optional ctime guard that yields `OpenNfsV3Status.NotSynchronized` on mismatch. `TrySetAttributesV3Async(...)` and `PrepareSetAttributesV3Async(...)` follow the usual non-throwing and planning conventions. `OpenNfsV3Time.ToDateTimeUtc()` and `OpenNfsV3Time.FromDateTimeUtc(...)` convert NFSv3 timestamps.

### Portmapper discovery

Many NFSv3 servers (Linux knfsd in particular) run `rpc.mountd` on a port registered with rpcbind rather than on a fixed port. Discovery is opt-in:

```csharp
using System;
using System.Threading;
using OpenNFS.Client;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("nfs.example.net")          // no explicit NFS port: NFSv3 is discovered too
    .WithPortmapperDiscovery()               // PMAPPROC_GETPORT over TCP, program 100000 version 2
    .WithPortmapperPort(111)                 // default
    .Build();

await client.ConnectAsync(cancellationToken);   // queries the portmapper when discovery is enabled
Console.WriteLine(client.DiscoveredMountEndpoint + " / " + client.DiscoveredNfsEndpoint);
await using OpenNfsMountSession session = await client.MountAsync("/data", cancellationToken);
```

Explicitly configured endpoints always win: `WithMountEndpoint(...)`/`WithMountPort(...)` skip MOUNT discovery, and an explicit NFS port (`WithServer(host, port)`, `WithServerPort(...)`, `WithPrimaryEndpoint(...)`) skips NFSv3 discovery. If the portmapper is unreachable or answers port `0`, the client falls back to its configured endpoints, and a mount that then fails carries a message naming the portmapper result and suggesting `WithMountEndpoint`.

### Ephemeral in-process server for tests

A test harness can host MOUNT v3 plus NFSv3 on loopback ephemeral ports, serving a temporary directory, entirely through the public `OpenNFS.Server` surface. Pass `0` for a port to let the OS choose, then read the bound ports after `StartAsync(...)`:

```csharp
using System;
using System.IO;
using System.Threading;
using OpenNFS.Client;
using OpenNFS.Server;
using OpenNFS.Server.FileHandles;

CancellationToken cancellationToken = CancellationToken.None;
string stateDirectory = Path.Combine(Path.GetTempPath(), "nfs-test-" + Guid.NewGuid().ToString("N"));
string exportDirectory = Path.Combine(stateDirectory, "export");
Directory.CreateDirectory(exportDirectory);

await using OpenNfsServerApplication app = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(stateDirectory, "handles.json")))
    .AddExport("/export", exportDirectory)
    .BuildApplication(new OpenNfsServerApplicationOptions
    {
        ListenerAddress = "127.0.0.1",
        MountPort = 0,       // 0 = ephemeral; use a fixed port if you need a known one
        NfsPort = 0,
        EnableNfs40 = false,
    });

await app.StartAsync(cancellationToken);
int mountPort = app.MountPort;   // bound ports are available after StartAsync
int nfsPort = app.NfsPort;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithPrimaryEndpoint("127.0.0.1", nfsPort)
    .WithMountEndpoint("127.0.0.1", mountPort)
    .Build();
await client.ConnectAsync(cancellationToken);
await using (OpenNfsMountSession session = await client.MountAsync("/export", cancellationToken))
{
    await session.Files.WriteAllBytesAsync("/hello.txt", new byte[] { 1, 2, 3 }, OpenNfsWriteStability.FileSync, cancellationToken);
}

await app.StopAsync(cancellationToken);   // or just dispose; ports reset to 0 after stopping
Directory.Delete(stateDirectory, recursive: true);
```

`UseLocalFileSystem()` implements the attribute-mutation capability, so truncation, `SetLengthAsync`, `SetTimesAsync`, and `SETATTR` work against this server. Pair it with `PersistentMappingHandleProvider` as shown: the default intrinsic filehandle provider embeds the source path in the handle, which exceeds the 64-byte NFSv3 filehandle limit for typical temporary-directory paths and makes `MOUNT` fail with `MNT3ERR_SERVERFAULT`. `OpenNFS.Client` and `OpenNFS.Server` can be referenced from the same project; they ship identical copies of their shared internal runtime assemblies.

### NFSv4.0 client example

The current grouped NFSv4.0 surface starts with root discovery rather than a mounted-session wrapper. The example below connects to a dedicated NFSv4.0 listener, resolves an export path from the pseudo-root, checks `SECINFO`, reads owner and owner-group strings when the server exposes id mapping, reads ACLs when the server exposes ACL capability, reads a file, and performs a minimal stateful open / confirm / `WRITE` / `COMMIT` / close cycle. Some peers require the current filehandle to be set explicitly for `OPEN_CONFIRM` and `CLOSE`; the handle-aware overloads below are the most interoperable form:

```csharp
using System;
using System.Text;
using System.Threading;
using OpenNFS.Client;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("nfs40.example.net", 3049)
    .Build();

await client.ConnectAsync(cancellationToken);

OpenNfsV40LookupResult pseudoRoot = await client.Directories.GetRootV40Async(cancellationToken);
OpenNfsV40LookupResult dataDirectory = await client.Directories.LookupV40Async(
    pseudoRoot.ObjectFileHandle.ToArray(),
    "data",
    cancellationToken);
OpenNfsV40SecurityInfoResult securityInfo = await client.Directories.GetSecurityInfoV40Async(
    dataDirectory.ObjectFileHandle.ToArray(),
    "readme.txt",
    cancellationToken);
OpenNfsV40LookupResult readmeFile = await client.Directories.LookupV40Async(
    dataDirectory.ObjectFileHandle.ToArray(),
    "readme.txt",
    cancellationToken);
OpenNfsV40GetAttributesResult identityAttributes = await client.Files.GetAttributesV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    new[]
    {
        OpenNfsV40AttributeKind.Type,
        OpenNfsV40AttributeKind.Owner,
        OpenNfsV40AttributeKind.OwnerGroup,
    },
    cancellationToken);
OpenNfsV40GetIdentityResult mappedIdentity = await client.Identity.GetOwnerAndGroupV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    cancellationToken);
OpenNfsV40GetAclResult aclResult = await client.Files.GetAclV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    cancellationToken);

OpenNfsV40ReadResult readResult = await client.Files.ReadV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    0,
    4096,
    cancellationToken);

byte[] clientVerifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
OpenNfsV40SetClientIdResult setClientId = await client.Sessions.SetClientIdV40Async(
    "example-client",
    clientVerifier,
    cancellationToken);
OpenNfsV40SessionResult confirmClientId = await client.Sessions.ConfirmClientIdV40Async(
    setClientId.ClientId,
    setClientId.ConfirmationVerifier.ToArray(),
    cancellationToken);
OpenNfsV40OpenResult openResult = await client.Files.OpenExistingV40Async(
    dataDirectory.ObjectFileHandle.ToArray(),
    setClientId.ClientId,
    "owner-a",
    "readme.txt",
    OpenNfsV40ShareAccess.Both,
    OpenNfsV40ShareDeny.None,
    1,
    cancellationToken);
OpenNfsV40StateIdResult openConfirm = await client.Files.ConfirmOpenV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    openResult.StateId!,
    2,
    cancellationToken);
OpenNfsV40WriteResult writeResult = await client.Files.WriteV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    openConfirm.StateId!,
    0,
    OpenNfsWriteStability.FileSync,
    Encoding.UTF8.GetBytes("updated via NFSv4.0\n"),
    cancellationToken);
OpenNfsV40CommitResult commitResult = await client.Files.CommitV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    0,
    writeResult.Count,
    cancellationToken);
OpenNfsV40SetIdentityResult setIdentityResult = await client.Identity.SetOwnerAndGroupV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    "docs-owner@example.test",
    "docs-group@example.test",
    cancellationToken);
OpenNfsV40ReadResult verifyRead = await client.Files.ReadV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    0,
    4096,
    cancellationToken);
OpenNfsV40StateIdResult closeResult = await client.Files.CloseV40Async(
    readmeFile.ObjectFileHandle.ToArray(),
    openConfirm.StateId!,
    3,
    cancellationToken);

await client.DisconnectAsync(cancellationToken);
```

When the host exposes `INfsDelegations`, `OpenExistingV40Async(...)` may also populate `openResult.Delegation`; the current grouped client can release that state with `ReturnDelegationV40Async(...)`, and the shared suites cover the conflicting-open recall path.

When the host exposes `INfsIdMapper`, `client.Identity.GetOwnerAndGroupV40Async(...)` and `SetOwnerAndGroupV40Async(...)` provide a higher-level owner/group surface over the raw attribute bits. By default those helpers preserve the server-returned strings verbatim. If you want Linux-style display names such as `alice` from server strings such as `alice@example.test`, configure `OpenNfsLinuxStyleIdentityPolicy` on the builder.

### Server example

The aligned public server journey now lives in `OpenNFS.Server` itself through `BuildApplication()` and `OpenNfsServerApplication`:

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using OpenNFS.Server;
using OpenNFS.Server.FileHandles;

CancellationToken cancellationToken = CancellationToken.None;

await using OpenNfsServerApplication app = new OpenNfsServerBuilder()
    .WithServerName("Example OpenNFS Server")
    .WithListenerAddress("0.0.0.0")
    .UseLocalFileSystem()
    .UseFileHandleProvider(new PersistentMappingHandleProvider(@"C:\OpenNfsState\filehandles.json"))
    .AddExport("/data", @"D:\Exports\Data")
    .BuildApplication(new OpenNfsServerApplicationOptions
    {
        MountPort = 20048,
        NfsPort = 2049,
        Nfs40Port = 3049,
    });

await app.RunAsync(cancellationToken);
```

If you need the bound ports before entering the long-running wait, call `StartAsync(...)` directly and read `MountPort`, `NfsPort`, and `Nfs40Port` from the started `OpenNfsServerApplication`.

If you prefer the aligned non-throwing managed lifecycle path, `OpenNfsServerApplication` now also exposes `TryRunAsync(...)`, `TryStartAsync(...)`, and `TryStopAsync(...)`, each returning `OpenNfsServerResult`.

If you also register `UseDelegations(...)`, the current NFSv4.0 surface can grant delegations, surface recall notifications to the host, and accept `DELEGRETURN` from clients on the tested path.

`OpenNFS.Server` now includes [LocalNfsFileSystem.cs](</C:/Code/OpenNFS/src/OpenNFS.Server/FileSystems/LocalNfsFileSystem.cs>) as a built-in disk-backed backend, and `UseLocalFileSystem()` is the preferred first setup path for real host-local exports. It already covers browse, read, write, commit, create, delete, rename, and symbolic-link operations against real disk paths on the tested path. For current NFSv3-era mount compatibility, pair it with [PersistentMappingHandleProvider.cs](</C:/Code/OpenNFS/src/OpenNFS.Server/FileHandles/PersistentMappingHandleProvider.cs>) so root filehandles stay within the MOUNT v3 wire-size limit and survive restart predictably.

If you need to serve something other than the local filesystem, implement [INfsFileSystem.cs](</C:/Code/OpenNFS/src/OpenNFS.Server/Abstractions/INfsFileSystem.cs>) directly. The built-in backend is intentionally just the first-class default, not the only hosting model.

### Server capability baseline

The current backend contract splits into mandatory and optional pieces:

- Mandatory: `INfsFileSystem` or the built-in `UseLocalFileSystem()` path, plus at least one configured export.
- Strongly recommended on the current NFSv3-mounted path: `PersistentMappingHandleProvider` for restart-safe, MOUNT-compatible filehandles.
- Optional capability seams: `INfsMountAuthorization`, `INfsLocking`, `INfsAcls`, `INfsDelegations`, `INfsIdMapper`, `INfsSparse`, `INfsCopyClone`, and `INfsAttributeMutation` (NFSv3 `SETATTR` and NFSv4.0 `SETATTR`/`OPEN` create attributes for size, timestamps, and mode; implemented by `UseLocalFileSystem()`, discovered automatically on the file system or registered with `UseAttributeMutation(...)`). Without `INfsAttributeMutation`, size and mode changes are rejected with `NFS3ERR_NOTSUPP` / `NFS4ERR_ATTRNOTSUPP`, so clients cannot truncate files.

If an optional capability is absent, the current server surface leaves it unadvertised or returns standards-compliant capability-gated failures on the covered protocol paths. Backend authors do not need every optional capability just to serve browse, read, write, and directory-management traffic.

## OpenCIFS Parity

The intended high-level consumer flow is deliberately converging with OpenCIFS:

1. Build immutable settings with `OpenNfsClientBuilder`.
2. Create `OpenNfsClient`.
3. Call `ConnectAsync(...)`.
4. Open a protocol-named namespace session with `MountAsync(...)`.
5. Use grouped path-first APIs on the session: `Files`, `Directories`, `Metadata`, `Locks`.
6. Call `DisconnectAsync(...)` when the client lifetime is done.

The protocol-specific nouns stay honest to NFS, but the public journey is meant to mirror OpenCIFS structurally wherever that does not hide NFS behavior.

The current primary client path also now mirrors OpenCIFS on bounded error-handling shape: the happy path remains throwing `MethodAsync(...)`, while the aligned lifecycle and bootstrap helpers also expose `TryMethodAsync(...)` companions that return `OpenNfsClientResult` / `OpenNfsClientResult<T>` with typed client exceptions and normalized `OpenNfsErrorCategory` values.

## Advanced Surface

The normal happy path is the mounted-session surface shown above. The following members are intentionally still available for exact protocol control, but they are secondary:

- `OpenNfsClient.OpenAsync(...)` and `CloseAsync(...)`
- `OpenNfsClient.CreateMountSession(...)`
- `OpenNfsClient.PrepareV3ProcedureAsync(...)` and `ExecuteV3ProcedureAsync(...)`
- `OpenNfsClient.PrepareCompoundAsync(...)` and `ExecuteCompoundAsync(...)`

Those members are marked as advanced or non-primary in the public API surface so IntelliSense favors the path-first flow first while preserving full protocol fidelity when you need it.

The shared client and server suites now also exercise raw NFSv4.0 `PUTPUBFH`, `VERIFY`, `NVERIFY`, and the current explicit capability-gated `OPENATTR`, `DELEGPURGE`, and `RELEASE_LOCKOWNER` paths directly, so the advanced COMPOUND surface is not limited to the grouped convenience APIs.

### Sample quick start

The fastest documented way to stand up a testable server today is the sample artifact with its shipped config file:

```powershell
dotnet run --project src/Sample.OpenNfsServer/Sample.OpenNfsServer.csproj -c Release -- --config src/Sample.OpenNfsServer/appsettings.sample.json
```

The shipped [appsettings.sample.json](</C:/Code/OpenNFS/src/Sample.OpenNfsServer/appsettings.sample.json>) is now live: relative `sourcePath` and `mappingPath` values resolve from the config file directory, so the sample seeds `src/Sample.OpenNfsServer/sample-data/export` and stores persistent handles under `src/Sample.OpenNfsServer/sample-state/`.

The sample config also now accepts `owner` and `ownerGroup` values for the current NFSv4.0 owner and owner-group attribute path, and the sample persists ACL updates in a sidecar state file next to the filehandle mapping file.

The current shared suites now verify this sample path directly in four ways:
- config-file startup plus public `OpenNfsClient.MountAsync(...)`
- Linux kernel NFSv3 mount/read/write
- denied-mount behavior
- persistent filehandle reuse across restart when the mapping file is preserved

From a Linux client, the current shortest tested mount path is NFSv3 plus MOUNT v3:

```bash
sudo mkdir -p /mnt/opennfs-sample
sudo mount -t nfs -o vers=3,tcp,port=2049,mountport=20048 localhost:/exports/sample /mnt/opennfs-sample
ls /mnt/opennfs-sample
cat /mnt/opennfs-sample/hello.txt
sudo umount /mnt/opennfs-sample
```

If you need ephemeral local ports for side-by-side development runs, keep the same config file and override only the listeners on the command line:

```powershell
dotnet run --project src/Sample.OpenNfsServer/Sample.OpenNfsServer.csproj -c Release -- --config src/Sample.OpenNfsServer/appsettings.sample.json --mount-port 0 --nfs-port 0 --nfs40-port 0
```

## RPCSEC_GSS / Kerberos setup

The OpenNFS Kerberos provider (`OpenNfsKerberosMechanism`) plugs into `IRpcSecGssMechanism` and uses `System.Net.Security.NegotiateAuthentication` with `Package = "Kerberos"`. On Windows .NET this delegates to SSPI; on Linux .NET it delegates to GSSAPI. The repository ships a self-contained Kerberos test fixture so contributors can exercise `krb5`, `krb5i`, and `krb5p` without any external KDC.

### Stand up the test KDC

```bash
cd scripts/interop/kerberos
docker compose up -d --build
powershell -ExecutionPolicy Bypass -File Verify-Kdc.ps1
```

The `Verify-Kdc.ps1` script drives a real `kinit` + `kvno` round-trip and verifies both a TGT and a service ticket land. Once the KDC is healthy:

- The realm is `EXAMPLE.TEST`.
- The KDC is reachable at `kdc.example.test:88` from the `kerberos_default` Docker network and at `127.0.0.1:8888` from the host.
- Three principals are provisioned at first boot:
  - `nfs/sample.example.test@EXAMPLE.TEST` — the sample server's service principal
  - `alice@EXAMPLE.TEST` — a regular user (password `alice-password`)
  - `bob@EXAMPLE.TEST` — a second regular user (password `bob-password`)
- Keytabs land at `scripts/interop/kerberos/keytabs/sample.keytab`, `alice.keytab`, `bob.keytab`.
- The `krb5.conf` clients should use lives at `scripts/interop/kerberos/krb5.conf`.

### Run the Kerberos probe end-to-end

The probe app `OpenNFS.KerberosProbe` builds and runs in a Linux Docker container, authenticates as `alice` via the keytab, drives the full token exchange through `OpenNfsKerberosMechanism`, and exercises a bidirectional Wrap/Unwrap (krb5p) plus MIC-tamper-detection (krb5i) round-trip:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/interop/kerberos/probe/Run-Probe.ps1
```

The Touchstone cases `SecuritySuites/Krb5ReadWrite`, `SecuritySuites/Krb5iDetectsTamper`, `SecuritySuites/Krb5pEncryptsPayload`, `SecuritySuites/RpcSecGssContextEstablishment`, and `SecuritySuites/RpcSecGssIntegrityFailureRejected` invoke the same runner from the automated test pipeline and gate on the KDC container being healthy through `KerberosProbeEnvironment`. With the KDC up, these cases run in the standard `dotnet run --project src/Test.Automated/Test.Automated.csproj --framework net8.0 -- --suite SecuritySuites` flow with no further setup.

### Wiring a host to use the provider

Any consumer that wants to register the Kerberos mechanism with their RPCSEC_GSS server-side authenticator does so by passing an `OpenNfsKerberosMechanism` instance built from `OpenNfsKerberosMechanismOptions`:

```csharp
var options = new OpenNfsKerberosMechanismOptions(targetSpn: "nfs/sample.example.test@EXAMPLE.TEST");
using var mechanism = new OpenNfsKerberosMechanism(options);
```

`krb5p` (privacy) is supported on both `net8.0` and `net10.0`. `krb5` and `krb5i` (which need MIC compute/verify) require the `net10.0` build because `System.Net.Security.NegotiateAuthentication.ComputeIntegrityCheck`/`VerifyIntegrityCheck` are net10-only APIs. The provider surfaces a clear `CryptographicException` when MIC operations are invoked on the net8 build.

### Stop / reset the KDC

```bash
cd scripts/interop/kerberos
docker compose down            # stop, keep DB + keytabs
docker compose down -v         # stop + drop the DB (next start re-creates principals)
rm -f keytabs/*.keytab         # drop keytabs only
```

## Observability

OpenNFS emits metrics and traces so an operator can see where time went and what failed: per-procedure RPC latency and status, per-stage timing (RPCSEC_GSS, duplicate-request cache, handler, reply write), every NFSv4.x COMPOUND operation, every call into the host file system and capabilities, connections, NFSv4 state (clients, opens, locks, delegations, leases, sessions), and on the client side logical RPC calls, retries, transport attempts, the connection pool, and mounted-session operations.

The packages emit only through the .NET base class library (`Meter` and `ActivitySource` named `OpenNFS.Server` and `OpenNFS.Client`) and take no new dependency. Nothing is exported until your host subscribes, and an unobserved instrument costs a few nanoseconds. Subscribe with any OpenTelemetry-compatible host, for example Radiant:

```csharp
using OpenNFS.Telemetry;
using Radiant;

RadiantSettings settings = new RadiantSettings("my-nfs-service");
settings.Otlp.Endpoint = "http://127.0.0.1:4317";
settings.Sources.AddMeter(OpenNfsTelemetryNames.ServerMeterName);
settings.Sources.AddActivitySource(OpenNfsTelemetryNames.ServerActivitySourceName);
settings.Sources.AddMeter(OpenNfsTelemetryNames.ClientMeterName);
settings.Sources.AddActivitySource(OpenNfsTelemetryNames.ClientActivitySourceName);
using RadiantHost host = RadiantHost.Start(settings);
```

`Sample.OpenNfsServer` already hosts Radiant (configure it with the `telemetry` section of its JSON config or `--otlp-endpoint`, `--prometheus-port`, `--no-telemetry`). To see everything in Grafana:

```
docker compose -f docker/compose.yaml up -d --build
```

This builds the sample server and starts an OpenTelemetry Collector, Prometheus, Tempo, and Grafana (`http://localhost:3000`, `admin` / `admin` by default; change it outside local development) with five provisioned dashboards in the `OpenNFS` folder: Overview, Server RPC, NFSv4 and State, Backends and Integrations, and Client. [TELEMETRY.md](./TELEMETRY.md) documents every metric, span, label value, configuration key, recommended alert, and the dashboard map.

## Packaging

Only the following projects are configured as packable public packages:

- `OpenNFS.Server`
- `OpenNFS.Client`

The internal protocol, RPC, test, and tooling projects are intentionally non-packable.

`OpenNFS.Client` currently bundles the internal runtime assemblies it needs for real execution, including `OpenNFS.Rpc`, `OpenNFS.Protocol.V3`, `OpenNFS.Protocol.V40`, and `OpenNFS.Server`, because those are implementation details rather than separate public NuGet packages.

`OpenNFS.Client` and `OpenNFS.Server` can be referenced from the same project (for example a test project that hosts an in-process server): both packages carry identical builds of the shared internal assemblies from the same version.

Both packages declare `PackageLicenseExpression` `MIT`, carry this README, Source Link repository metadata (`https://github.com/jchristn/OpenNFS`), XML documentation for the public and bundled assemblies, and a `.snupkg` symbol package that includes the PDBs of the bundled internal assemblies.

`OpenNFS.Server` now does the same for its runnable application surface. The public package includes `OpenNFS.Rpc`, `OpenNFS.Protocol.V3`, and `OpenNFS.Protocol.V40`, which is what allows `BuildApplication()` to start the current internal wire hosts without asking consumers to reference non-public packages directly.

The shared package-consumer acceptance coverage now validates both public packages from a clean local-feed restore path:
- `ServerSurfaceSuites` packs `OpenNFS.Server`, restores it into a temp console app, starts a real server through `BuildApplication()`, and exercises positive and negative protocol flows from outside this solution.
- `ClientSurfaceSuites` packs `OpenNFS.Client`, restores it into a temp console app, and exercises positive and negative client execution and lifetime flows.
- `ReleaseReadinessSuites` now extends that clean-consumer proof to real peers: a packaged `OpenNFS.Server` is mounted and used by a Linux kernel client, and a packaged `OpenNFS.Client` executes positive and negative flows against the sample server, `knfsd`, and `nfs-ganesha`.
