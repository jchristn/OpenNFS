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

## Known limits

- NFSv4.1 EXCHANGE_ID with `SP4_MACH_CRED` gets `NFS4ERR_INVAL`; the Linux client then uses `SP4_NONE`.
- The NFSv4.2 listener answers SECINFO and SECINFO_NO_NAME with `NFS4ERR_NOTSUPP`, so NFSv4.2 clients learn the flavors
  from NFSv4.1 or by trying them.
- The NFSv3 duplicate request cache keys on the credential and verifier, and a retransmitted RPCSEC_GSS request carries
  a new sequence number, so a retransmission runs again instead of being answered from the cache.
- The OpenNFS client speaks RPCSEC_GSS with Kerberos V5 at service `none` only (`WithRpcSecGssKerberos`, net10.0): no
  `krb5i` or `krb5p`, one context per call. See [known-limitations.md](known-limitations.md).
