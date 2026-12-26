# RPCSEC_GSS in OpenNFS

OpenNFS serves RPCSEC_GSS version 1 (RFC 2203) on every TCP listener: MOUNT, NFSv3, NLM, NSM, NFSv4.0, NFSv4.1,
NFSv4.2, and the single NFS port. With the Kerberos V5 mechanism this gives the `krb5`, `krb5i` and `krb5p` security
flavors (RFC 2623) that NFSv4 servers must support (RFC 7530 Section 3.2.1, RFC 8881 Section 2.2.1.1.1).
RPCSEC_GSS version 2 (RFC 5403) is not implemented: a version 2 creation request gets `AUTH_REJECTEDCRED`
(RFC 2203 Section 5.2.3.2).

## Turning it on

```csharp
OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
    .UseRpcSecGssMechanism(
        new OpenNfsKerberosMechanism(new OpenNfsKerberosMechanismOptions("nfs/server.example.test@EXAMPLE.TEST")),
        new RpcSecGssServerOptions { SequenceWindowSize = 128, MaximumContexts = 4096 });
```

- The Kerberos mechanism uses `NegotiateAuthentication`, which is GSSAPI on Linux and SSPI on Windows. On Linux
  the acceptor key comes from the keytab named by `KRB5_KTNAME` in the process environment, or `/etc/krb5.keytab`.
  Set `KRB5_KTNAME` before the process starts: .NET does not pass `Environment.SetEnvironmentVariable` on to native
  libraries on Unix.
- RPCSEC_GSS needs GSS_GetMIC and GSS_VerifyMIC for every request. `NegotiateAuthentication` has them from .NET 9,
  so Kerberos works on the net10.0 build only. On net8.0 `OpenNfsKerberosMechanism.IsPlatformSupported` is false,
  context creation fails with GSS_S_FAILURE, and a server given that mechanism neither advertises nor accepts
  RPCSEC_GSS.
- Any other `IRpcSecGssMechanism` works on both runtimes.

| Setting | Default | Range | Meaning |
|---|---|---|---|
| `RpcSecGssServerOptions.SequenceWindowSize` | 128 | 1 to 65536 | The `seq_window` the server reports; RFC 2203 Section 5.2.3.1 |
| `RpcSecGssServerOptions.MaximumContexts` | 4096 | 1 to 1048576 | Established and pending contexts kept; past it the least recently used is evicted and deleted in the mechanism |

## Several realms: the managed Kerberos acceptor

`OpenNfsKerberosMechanism` asks the system GSSAPI for the acceptor key, so one process has one keytab. When one server
must accept principals of several realms, each with its own service keytab (one per tenant, say), register the managed
acceptor instead. It is C# from end to end (adapted from OpenCIFS, MIT License), needs no system Kerberos library, and
works on net8.0 as well as net10.0. The system-GSSAPI mechanism stays the default: nothing changes unless a host calls
`UseManagedKerberos`.

```csharp
OpenNfsKerberosKeytabAcceptor acceptor = OpenNfsKerberosKeytabAcceptor.FromFiles(
    new[] { "/etc/opennfs/alpha.keytab", "/etc/opennfs/beta.keytab" },
    principal => principal.ClientRealm != "BETA.TEST" || principal.ClientName.ToString() != "guest");

OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
    .UseManagedKerberos(new OpenNfsManagedKerberosMechanismOptions(acceptor));
```

The keys come from the host. `IOpenNfsKerberosAcceptor.GetServiceKeysAsync` is called for every context creation
with an `OpenNfsKerberosKeyRequest`: the ticket's realm and service principal, its encryption type and key version,
the connection (`RemoteEndPoint`, `LocalEndPoint`), and the export the connection last named, if any. It returns the
candidate keys (several are tried, which covers a key rotation in progress); an empty list refuses the ticket. Keys can
come from anywhere: `KerberosKeytab.Read` parses MIT keytab bytes, and `KerberosKey` takes raw key material.
`OpenNfsKerberosKeytabAcceptor` is the ready-made implementation over keytab entries, matching realm and principal
without regard to case. `AuthorizePrincipalAsync` then sees the authenticated client (`OpenNfsKerberosPrincipalContext`:
client and service principal and realm, ticket times and flags, connection, export hint) and can refuse it.

How keys are chosen per export. MOUNT `MNT`, NFSv4.0 `SECINFO`, and NFSv4.1 `SECINFO` and `SECINFO_NO_NAME` record
the export they name on the connection, and the next context created on that connection carries it as `ExportHint`.
The Linux client, however, creates its RPCSEC_GSS context when it connects, before it names an export, so for kernel
clients choose the keys by what the client asked for: the ticket's realm and service principal (one host name or one
realm per tenant), or the local address the client connected to.

The authenticated identity reaches the file system in `NfsCallerContext`: `GssPrincipal` (`alice@ALPHA.TEST`),
`GssPrincipalName` (`alice`), `GssRealm` (`ALPHA.TEST`) and `GssServicePrincipal` (`nfs/nfs.example.test@ALPHA.TEST`),
with `GssService` for the protection level. The system-GSSAPI mechanism fills `GssPrincipalName` and `GssRealm` from
the principal it reports.

| Setting (`OpenNfsManagedKerberosMechanismOptions`) | Default | Range | Meaning |
|---|---|---|---|
| `Acceptor` | (required) | | Supplies keys and authorizes principals |
| `ReplayCache` | `OpenNfsKerberosInMemoryReplayCache` | | Authenticators seen within the skew; share one across cluster nodes |
| `MaximumClockSkew` | 5 minutes | 0 to 1 hour | Allowed difference between authenticator time and server clock (RFC 4120 Section 1.6) |
| `IdleContextLifetime` | 1 hour | 1 second to 7 days | An unused context is dropped; it also ends at the ticket's end time |
| `MaximumContexts` | 16384 | 1 to 1048576 | Contexts kept by the mechanism; past it the oldest is dropped |
| `EncryptionTypes` | the four AES types | AES types only | aes128/aes256-cts-hmac-sha1-96 (RFC 3962), aes128-cts-hmac-sha256-128 and aes256-cts-hmac-sha384-192 (RFC 8009) |
| `DiagnosticLogger` | null | | Receives one line per refused context, with the reason |

What it implements:

- Context creation (RFC 4121 Section 4.1, RFC 4120 Section 3.2.3): the GSS-API Kerberos AP-REQ is checked for the
  mechanism OID, ticket decryption with the host's key (key usage 2), ticket times and flags, authenticator
  decryption (key usage 11), the client name match, clock skew, replay, and the 0x8003 checksum. The completing reply
  carries an AP-REP when mutual authentication is requested; the context key is the initiator's subkey, or else the
  session key. No acceptor subkey is asserted.
- Per-message tokens (RFC 4121 Section 4.2): MIC tokens (TOK_ID 04 04) for header checksums, reply verifiers and
  `krb5i` bodies, and Wrap tokens (TOK_ID 05 04) sealed for `krb5p`. Inbound tokens must carry the initiator's
  direction and may use any RRC and EC; outbound tokens use RRC 0 and EC 0 with acceptor key usages 22 and 23 and a
  sequence number that starts at the AP-REP's.
- A refused creation returns `rpc_gss_init_res` with the RFC 2743 major status and, as minor status, the MIT krb5 code
  for the RFC 4120 Section 7.5.9 error (`OpenNfsManagedKerberosMechanism.GetMinorStatus`):

| Token or ticket | gss_major | gss_minor (RFC 4120 error) |
|---|---|---|
| Not a GSS-API token; wrong TOK_ID; undecodable AP-REQ | GSS_S_DEFECTIVE_TOKEN | 0; KRB_AP_ERR_MSG_TYPE (40); KRB_ERR_GENERIC (60) |
| AP-REQ asking for user-to-user (use-session-key) | GSS_S_FAILURE | KRB_AP_ERR_METHOD (48) |
| Another mechanism's OID | GSS_S_BAD_MECH | 0 |
| No key for the realm, principal, key version or encryption type | GSS_S_NO_CRED | KRB_AP_ERR_NOKEY (45), KRB_AP_ERR_BADKEYVER (44), KDC_ERR_ETYPE_NOSUPP (14) |
| Ticket or authenticator does not decrypt (wrong key) | GSS_S_BAD_SIG | KRB_AP_ERR_MODIFIED (41) |
| Ticket not yet valid, INVALID flag set, client name mismatch | GSS_S_DEFECTIVE_CREDENTIAL | KRB_AP_ERR_TKT_NYV (33), KRB_AP_ERR_TKT_NYV, KRB_AP_ERR_BADMATCH (36) |
| Ticket expired | GSS_S_CREDENTIALS_EXPIRED | KRB_AP_ERR_TKT_EXPIRED (32) |
| Missing or malformed 0x8003 checksum | GSS_S_DEFECTIVE_TOKEN | KRB_AP_ERR_INAPP_CKSUM (50) |
| Authenticator outside the clock skew | GSS_S_FAILURE | KRB_AP_ERR_SKEW (37) |
| Authenticator replayed | GSS_S_FAILURE with GSS_S_DUPLICATE_TOKEN | KRB_AP_ERR_REPEAT (34) |
| Principal refused by the host | GSS_S_FAILURE | 0 |
| CONTINUE_INIT (Kerberos needs one round) | GSS_S_NO_CONTEXT | 0 |

DATA calls follow the table above unchanged: a header MIC that does not verify gets `RPCSEC_GSS_CREDPROBLEM`, a body
that does not verify or unwrap `GARBAGE_ARGS`, and a context whose ticket has expired is forgotten, so its next call
gets `RPCSEC_GSS_CREDPROBLEM` and the client creates a new one.

The sample server takes `--kerberos-managed-keytab <path>` once per realm and logs each accepted principal.

## What is advertised

With a usable mechanism, MNT returns `390005, 390004, 390003` (krb5p, krb5i, krb5) before AUTH_NONE and AUTH_SYS
(RFC 2623 Section 2.2), and SECINFO and SECINFO_NO_NAME return the three `RPCSEC_GSS` triples with the Kerberos V5
OID `1.2.840.113554.1.2.2` and QOP 0 before AUTH_NONE and AUTH_SYS. Without one, only AUTH_NONE and AUTH_SYS are listed,
and every RPCSEC_GSS call on every listener gets `AUTH_TOOWEAK`.

## How a call is handled

One filter, `RpcSecGssServerFilter`, sits in the connection loop of every TCP listener, ahead of the program
dispatchers and the single-port router (so the router reads the NFSv4 minor version from the unwrapped arguments).

| Request | Reply | RFC 2203 |
|---|---|---|
| INIT or CONTINUE_INIT that the mechanism accepts | `rpc_gss_init_res`; GSS_S_CONTINUE_NEEDED with the NULL verifier, GSS_S_COMPLETE with the verifier `GetMIC(seq_window)` | 5.2.2, 5.2.3.1 |
| INIT or CONTINUE_INIT that the mechanism rejects | `rpc_gss_init_res` with the major status, NULL handle and token, NULL verifier; nothing is kept | 5.2.3.1 |
| Creation request not on NULLPROC, with a non-NULL verifier, INIT with a handle, CONTINUE_INIT on an established context | `AUTH_BADCRED` | 5.2.2 |
| CONTINUE_INIT with an unknown handle, creation with version other than 1 | `AUTH_REJECTEDCRED` | 5.2.3.2 |
| Undecodable `rpc_gss_init_arg` | `GARBAGE_ARGS` | 5.2.2 |
| DATA or DESTROY on an unknown or still-pending context | `RPCSEC_GSS_CREDPROBLEM` | 5.3.3.3 |
| Header checksum missing or not verifying | `RPCSEC_GSS_CREDPROBLEM`; the sequence number is not used up | 5.3.1, 5.3.3.1, 5.3.3.3 |
| Sequence number above MAXSEQ | `RPCSEC_GSS_CTXPROBLEM` | 5.3.3.3 |
| Sequence number already seen or below the window | no reply; the connection stays open | 5.3.3.1, 7.2.2 |
| Integrity or privacy body that does not verify, unwrap, or carries another sequence number | `GARBAGE_ARGS` with the verifier `GetMIC(seq_num)` | 5.3.3.1 |
| Accepted DATA | verifier `GetMIC(seq_num)`; SUCCESS results wrapped as `rpc_gss_integ_data` or `rpc_gss_priv_data` for the service | 5.3.3.2 |
| GSS_GetMIC fails for the reply verifier | `RPCSEC_GSS_CTXPROBLEM` | 5.3.3.4.1 |
| GSS_GetMIC fails for integrity results, or GSS_Wrap fails | no reply | 5.3.3.4.1, 5.3.3.4.4 |
| DESTROY on NULLPROC with a valid checksum | accepted, verifier `GetMIC(seq_num)`, empty results; the context is removed and deleted in the mechanism | 5.4 |
| DESTROY on another procedure | `AUTH_BADCRED` | 5.4 |

The sequence window moves only after the header checksum verifies, so a forged request cannot burn a sequence
number. The authenticated principal and service reach the file system as `NfsCallerContext.GssPrincipal` and `GssService`
(tested for NFSv3, NFSv4.0 and NFSv4.1).

The major status in a rejected `rpc_gss_init_res` is the `RpcSecGssMajorStatus` the mechanism returns, and its values
are the RFC 2744 3.9.1 routine-error codes shifted into bits 16 to 23: GSS_S_DEFECTIVE_TOKEN is `0x00090000` and
GSS_S_DEFECTIVE_CREDENTIAL `0x000A0000`. Before 0.4.0 those two were one code high, so a defective token was reported
to the client as a defective credential and a defective credential as an expired one.

## Tests

`HardeningGssSuites` (src/Test.Shared/HardeningGssSuites.cs) runs every case against an in-process server with a
deterministic test mechanism (`HardeningGssTestMechanism`), and checks each reply with a client written from RFC 2203
(`HardeningGssTestClient`) that verifies every reply verifier and integrity or privacy body itself:

```bash
dotnet build src/OpenNFS.sln -c Release
dotnet run --project src/Test.Automated -c Release --no-build --framework net10.0 -- --suite HardeningGssSuites
```

`LinuxKernelMountsWithEachKerberosFlavor` starts an MIT KDC (scripts/interop/kerberos), the sample server in a
`mcr.microsoft.com/dotnet/sdk:10.0` container with the Kerberos mechanism, and a privileged Linux client
(scripts/interop/kerberos/kernel-client) with rpc.gssd on a private Docker network, all named `onfs-hard-gss-*`, then
mounts NFSv3, NFSv4.0 and NFSv4.1 with `sec=krb5`, `krb5i` and `krb5p` and checks the data on both sides. It skips when
Docker cannot run privileged Linux containers.

`Compliance-RPCSEC-GSS` has nine `Kerberos*` cases that drive the managed acceptor with an in-test KDC and initiator
(src/Test.Shared/Kerberos) and check every error in the table above: bad tickets, wrong keys, clock skew, replay,
sequence-window and header-checksum violations, `krb5i` and `krb5p` bodies for every AES type, key selection per realm,
connection and export, and context expiry. `KerberosAcceptorSuites` holds the RFC 3961, 3962 and 8009 vectors, the
RFC 4121 token rules and the keytab acceptor, and `LinuxKernelClientsOfTwoRealmsMountOneServer`: two MIT KDCs
(ALPHA.TEST with aes256-cts-hmac-sha1-96 and BETA.TEST with aes128-cts-hmac-sha1-96, one image started with
`KRB5_REALM`, `KRB5_KDC_HOST` and `KRB5_SUPPORTED_ENCTYPES`), one sample server with `--kerberos-managed-keytab` for
each realm's keytab and no system Kerberos configuration, and one privileged kernel client per realm whose
`krb5.conf` maps the server's host name to its own realm. Each client mounts NFSv3, NFSv4.0 and NFSv4.1 with
`sec=krb5`, `krb5i` and `krb5p`, writes 1 MiB, remounts and compares checksums on both sides, and the server log must
show each realm's client accepted for that realm's service principal. Names start with `onfs-krb-realms-`, or the
value of `OPENNFS_KERBEROS_REALMS_PREFIX`.

```bash
dotnet run --project src/Test.Automated -c Release --no-build --framework net10.0 -- --suite KerberosAcceptorSuites,Compliance-RPCSEC-GSS
```

## Known limits

- NFSv4.1 EXCHANGE_ID with `SP4_MACH_CRED` gets `NFS4ERR_INVAL`; the Linux client then uses `SP4_NONE`.
- The NFSv4.2 listener answers SECINFO and SECINFO_NO_NAME with `NFS4ERR_NOTSUPP`, so NFSv4.2 clients learn the flavors
  from NFSv4.1 or by trying them.
- The NFSv3 duplicate request cache keys on the credential and verifier, and a retransmitted RPCSEC_GSS request carries
  a new sequence number, so a retransmission runs again instead of being answered from the cache.
- The OpenNFS client speaks RPCSEC_GSS with Kerberos V5 at service `none` only (`WithRpcSecGssKerberos`, net10.0): no
  `krb5i` or `krb5p`, one context per call. See [known-limitations.md](known-limitations.md).
- The managed acceptor implements the AES encryption types only (no DES, triple DES or RC4-HMAC), asserts no acceptor
  subkey, ignores authorization data (no PAC) and forwarded credentials, and accepts raw Kerberos V5 tokens, not
  SPNEGO. Its replay cache and contexts are in memory, per process; servers behind one address need a shared
  `IOpenNfsKerberosReplayCache`.
- The export hint is only as good as the client's order: the Linux kernel client creates its context before it sends
  MNT or SECINFO on that connection, so its contexts usually carry no hint.
- The two-realm kernel case uses the RFC 3962 types only: the kernel in the Docker Desktop VM offers rpc.gssd
  encryption types 18 and 17 only. The RFC 8009 types are covered by the in-process compliance cases.
