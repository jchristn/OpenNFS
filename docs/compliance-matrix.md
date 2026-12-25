# Compliance matrix

Every procedure, operation, callback and protocol rule of each protocol version OpenNFS serves, with its server-side
requirement level, the errors its specification lists, how the OpenNFS server and `OpenNFS.Client` handle it, and the
Touchstone cases that test it. This file is generated from the catalog in `src/Test.Shared/Compliance` (one
`*ComplianceCatalog.cs` per protocol version) and the tags of the `Compliance-*` suites; do not edit it by hand.
`Compliance-Inventory.MatrixDocumentIsCurrent` fails when it is out of date. To regenerate it:

```
OPENNFS_WRITE_COMPLIANCE_MATRIX=1 dotnet run --project src/Test.Automated -c Release -f net10.0 -- --test Compliance-Inventory.MatrixDocumentIsCurrent
```

Levels: `REQ`, `REC`, `OPT` and `MNI` are RFC 8881 Section 17 and RFC 7862 Section 13 for NFSv4.1 and NFSv4.2. NFSv3,
MOUNT, NLM, NSM, rpcbind and NFSv4.0 procedures are `REQ` unless their specification lets a server decline them.
Server and client: `yes` implemented; `declined (ERR)` not implemented and answered with the error the specification
names; `MISSING` required but not implemented (a known violation, listed at the end); `-` does not apply.
Cases: `S` server wire cases, `C` client cases, `X` XDR round-trip cases. Errors: spec-listed errors a server case
drives the server to return, out of those listed. `(skipped)` marks a case skipped on every host because it records a
known violation or gap; a case the host cannot run (no Docker, no TLS 1.3, no Unix permission bits, no Kerberos KDC)
reports Skipped with its reason in the test run and is not marked here, so this file is the same on every host.

## Summary

| Protocol | Suite | Entries | Server implemented | Declined | Missing | Server entries with a case | Client implemented | Client entries with a case | Entries with XDR cases | Conformance runs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| ONC RPC version 2 (RFC 5531) | `Compliance-RPC` | 12 | 12 | 0 | 0 | 12 | 10 | 10 | 0 | 0 |
| RPCSEC_GSS version 1 (RFC 2203) | `Compliance-RPCSEC-GSS` | 11 | 10 | 0 | 1 | 11 | 4 | 4 | 4 | 0 |
| Port mapper version 2 (RFC 1833 Section 3) | `Compliance-PMAPv2` | 6 | 5 | 1 | 0 | 6 | 1 | 1 | 6 | 0 |
| rpcbind version 3 (RFC 1833 Section 2) | `Compliance-RPCBINDv3` | 8 | 7 | 1 | 0 | 8 | 0 | 0 | 8 | 0 |
| rpcbind version 4 (RFC 1833 Section 2) | `Compliance-RPCBINDv4` | 12 | 10 | 2 | 0 | 12 | 0 | 0 | 12 | 0 |
| RPC-with-TLS (RFC 9289) | `Compliance-RPC-TLS` | 18 | 13 | 0 | 1 | 14 | 10 | 10 | 0 | 0 |
| MOUNT version 3 (RFC 1813 Appendix I) | `Compliance-MOUNTv3` | 6 | 6 | 0 | 0 | 6 | 6 | 6 | 6 | 0 |
| NFS version 3 (RFC 1813) | `Compliance-NFSv3` | 22 | 22 | 0 | 0 | 22 | 21 | 21 | 22 | 3 |
| NLM version 4 (RFC 1813 Appendix II) | `Compliance-NLMv4` | 20 | 14 | 0 | 6 | 20 | 5 | 5 | 20 | 0 |
| NSM version 1 (X/Open XNFS) | `Compliance-NSMv1` | 7 | 7 | 0 | 0 | 7 | 0 | 0 | 7 | 0 |
| NFS version 4.0 (RFC 7530, RFC 7531) | `Compliance-NFSv4-0` | 45 | 42 | 2 | 0 | 44 | 32 | 32 | 45 | 4 |
| NFS version 4.1 (RFC 8881, RFC 5662) | `Compliance-NFSv4-1` | 74 | 52 | 13 | 0 | 65 | 24 | 24 | 74 | 8 |
| NFS version 4.2 (RFC 7862, RFC 7863) | `Compliance-NFSv4-2` | 88 | 59 | 19 | 0 | 78 | 16 | 16 | 88 | 3 |

## ONC RPC version 2 (RFC 5531)

Suite `Compliance-RPC`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `CALL_REPLY` | - | rule | REQ | RFC 5531 9 | yes | yes | 2/3/0 | 0/0 | `RpcTransportSuites.AcceptedReplyRoundTrip`, `RpcTransportSuites.ClientTransportPipelineHandlesTimeoutAndReplyValidation` |
| `NULL_PROCEDURE` | - | rule | REQ | RFC 5531 12.1 | yes | yes | 1/1/0 | 0/0 | `SinglePortSuites.NullProcedureAnswersForBothVersions` |
| `RPC_MISMATCH` | - | rule | REQ | RFC 5531 9 | yes | yes | 1/1/0 | 1/1 | - |
| `PROG_UNAVAIL` | - | rule | REQ | RFC 5531 9 | yes | yes | 1/1/0 | 1/1 | `SinglePortSuites.OtherProgramGetsProgUnavail` |
| `PROG_MISMATCH` | - | rule | REQ | RFC 5531 9 | yes | yes | 1/1/0 | 1/1 | `SinglePortSuites.UnsupportedProgramVersionGetsProgMismatchWithRange`, `SinglePortSuites.V3DisabledGetsProgMismatchFourToFour` |
| `PROC_UNAVAIL` | - | rule | REQ | RFC 5531 9 | yes | yes | 1/1/0 | 1/1 | - |
| `GARBAGE_ARGS` | - | rule | REQ | RFC 5531 9 | yes | - | 1/0/0 | 1/1 | `SinglePortSuites.MalformedCompoundGetsGarbageArgs` |
| `SYSTEM_ERR` | - | rule | REQ | RFC 5531 9 | yes | - | 1/0/0 | 1/1 | - |
| `AUTH_NONE` | - | rule | REQ | RFC 5531 10.1 | yes | yes | 2/1/0 | 0/0 | - |
| `AUTH_SYS` | - | rule | OPT | RFC 5531 Appendix A | yes | yes | 2/1/0 | 1/1 | - |
| `AUTH_ERROR` | - | rule | REQ | RFC 5531 9 | yes | yes | 2/1/0 | 2/5 | - |
| `RECORD_MARKING` | - | rule | REQ | RFC 5531 11 | yes | yes | 1/1/0 | 0/0 | `RpcTransportSuites.RecordMarkingFragmentation`, `RpcTransportSuites.TcpTransportBackpressure` |

<details><summary>Cases and errors per entry</summary>

- `RPC:CALL_REPLY`
  - server cases: `Compliance-RPC.NullProcedureIsAnsweredOnEveryListener`, `Compliance-RPC.RpcVersionThreeGetsRpcMismatch`
  - client cases: `Compliance-RPC.ClientPingsNfsMountAndNlmWithNullProcedure`, `Compliance-RPC.ClientSendsWellFormedCallHeaders`, `Compliance-RPC.ClientRejectsReplyWithAnotherXid`
  - notes: Every call is answered with a REPLY carrying the call's xid; the client matches replies to calls by xid.
- `RPC:NULL_PROCEDURE`
  - server cases: `Compliance-RPC.NullProcedureIsAnsweredOnEveryListener`
  - client cases: `Compliance-RPC.ClientPingsNfsMountAndNlmWithNullProcedure`
  - notes: Procedure 0 of every program takes no arguments and returns no results.
- `RPC:RPC_MISMATCH`
  - server cases: `Compliance-RPC.RpcVersionThreeGetsRpcMismatch`
  - client cases: `Compliance-RPC.ClientSurfacesRpcMismatch`
  - errors: `RPC_MISMATCH` (tested)
  - notes: A call whose rpcvers is not 2 is rejected with MSG_DENIED RPC_MISMATCH and low = high = 2.
- `RPC:PROG_UNAVAIL`
  - server cases: `Compliance-RPC.UnservedProgramGetsProgUnavail`
  - client cases: `Compliance-RPC.ClientSurfacesProgUnavail`
  - errors: `PROG_UNAVAIL` (tested)
  - notes: A call for a program the listener does not serve is accepted with PROG_UNAVAIL and void reply data.
- `RPC:PROG_MISMATCH`
  - server cases: `Compliance-RPC.UnservedVersionGetsProgMismatchWithServedRange`
  - client cases: `Compliance-RPC.ClientSurfacesProgMismatchRange`
  - errors: `PROG_MISMATCH` (tested)
  - notes: A call for an unserved version gets PROG_MISMATCH with the lowest and highest served versions.
- `RPC:PROC_UNAVAIL`
  - server cases: `Compliance-RPC.UndefinedProcedureGetsProcUnavail`
  - client cases: `Compliance-RPC.ClientSurfacesProcUnavail`
  - errors: `PROC_UNAVAIL` (tested)
  - notes: A call for an undefined procedure gets PROC_UNAVAIL.
- `RPC:GARBAGE_ARGS`
  - server cases: `Compliance-RPC.TruncatedArgumentsGetGarbageArgs`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: Arguments that cannot be decoded get GARBAGE_ARGS.
- `RPC:SYSTEM_ERR`
  - server cases: `Compliance-RPC.FailingExportProviderGetsSystemErr`
  - errors: `SYSTEM_ERR` (tested)
  - notes: A server-side failure that is not a protocol error (for example a host export provider that throws) gets SYSTEM_ERR.
- `RPC:AUTH_NONE`
  - server cases: `Compliance-RPC.NullProcedureIsAnsweredOnEveryListener`, `Compliance-RPC.AuthSysCallIsAcceptedWithNullVerifier`
  - client cases: `Compliance-RPC.ClientSendsWellFormedCallHeaders`
  - notes: AUTH_NONE calls are accepted and every reply to an AUTH_NONE or AUTH_SYS call carries an AUTH_NONE verifier.
- `RPC:AUTH_SYS`
  - server cases: `Compliance-RPC.AuthSysCallIsAcceptedWithNullVerifier`, `Compliance-RPC.MalformedAuthSysGetsBadCred`
  - client cases: `Compliance-RPC.ClientSendsWellFormedCallHeaders`
  - errors: `AUTH_BADCRED` (tested)
  - notes: authsys_parms (stamp, machinename<255>, uid, gid, gids<16>) is decoded; a body that does not decode as authsys_parms is AUTH_BADCRED. The server never issues AUTH_SHORT verifiers, which Appendix A leaves to the server.
- `RPC:AUTH_ERROR`
  - server cases: `Compliance-RPC.MalformedAuthSysGetsBadCred`, `Compliance-RPC.UnknownFlavorIsRejected`
  - client cases: `Compliance-RPC.ClientSurfacesAuthError`
  - errors: `AUTH_BADCRED` (tested), `AUTH_REJECTEDCRED` (tested), `AUTH_BADVERF`, `AUTH_REJECTEDVERF`, `AUTH_TOOWEAK`
  - notes: A credential the server refuses is rejected with MSG_DENIED AUTH_ERROR and an auth_stat. AUTH_REJECTEDVERF and AUTH_BADVERF are never produced: AUTH_NONE and AUTH_SYS verifiers carry no checkable data and RPCSEC_GSS header checksums fail with RPCSEC_GSS_CREDPROBLEM (RFC 2203 5.3.3.4.2).
- `RPC:RECORD_MARKING`
  - server cases: `Compliance-RPC.FragmentedCallIsReassembled`
  - client cases: `Compliance-RPC.ClientReassemblesFragmentedReplies`
  - notes: Calls split across several fragments (including empty ones) are reassembled; replies end with a last-fragment header.

</details>

## RPCSEC_GSS version 1 (RFC 2203)

Suite `Compliance-RPCSEC-GSS`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `RPCSEC_GSS_DATA` | 0 | procedure | REQ | RFC 2203 5.3 | yes | yes | 7/1/2 | 4/4 | - |
| `RPCSEC_GSS_INIT` | 1 | procedure | REQ | RFC 2203 5.2.2, 5.2.3 | yes | yes | 6/1/2 | 2/2 | `SecuritySuites.RpcSecGssContextEstablishment`, `SecuritySuites.InitArgumentsAndResultRoundTrip` |
| `RPCSEC_GSS_CONTINUE_INIT` | 2 | procedure | REQ | RFC 2203 5.2.2, 5.2.3.1.1 | yes | yes | 2/1/2 | 1/1 | - |
| `RPCSEC_GSS_DESTROY` | 3 | procedure | REQ | RFC 2203 5.4 | yes | yes | 2/1/2 | 1/1 | - |
| `SEQUENCE_WINDOW` | - | rule | REQ | RFC 2203 5.3.3.1 | yes | - | 2/0/0 | 0/0 | `SecuritySuites.RpcSecGssSequenceWindow`, `SecuritySuites.SequenceWindowAcceptsAndRejectsExpectedValues` |
| `INTEGRITY_SERVICE` | - | rule | REQ | RFC 2203 5.3.2.2 | yes | MISSING | 3/0/0 | 0/0 | - |
| `PRIVACY_SERVICE` | - | rule | REQ | RFC 2203 5.3.2.3 | yes | MISSING | 3/0/0 | 0/0 | - |
| `KRB5_CONTEXT_ACCEPTANCE` | - | rule | REQ | RFC 4121 4.1, RFC 4120 3.2.3, RFC 2743 2.2.2 | yes | - | 6/0/0 | 8/8 | - |
| `KRB5_PER_MESSAGE_TOKENS` | - | rule | REQ | RFC 4121 4.2 | yes | - | 3/0/0 | 2/2 | - |
| `KRB5_KEY_SELECTION` | - | rule | REQ | RFC 4120 3.2.3 | yes | - | 2/0/0 | 0/0 | - |
| `CONTEXT_CLEANUP` | - | rule | REC | RFC 2203 5.4 | MISSING | - | 1/0/0 | 0/0 | - |

<details><summary>Cases and errors per entry</summary>

- `RPCSEC_GSS:RPCSEC_GSS_DATA`
  - server cases: `Compliance-RPCSEC-GSS.DataWithServiceNoneIsAnsweredWithSequenceMic`, `Compliance-RPCSEC-GSS.DataWithIntegrityProtectsArgumentsAndResults`, `Compliance-RPCSEC-GSS.DataWithPrivacyProtectsArgumentsAndResults`, `Compliance-RPCSEC-GSS.TamperedOrMissequencedArgumentsGetGarbageArgs`, `Compliance-RPCSEC-GSS.DataCredentialProblemsAreRejected`, `Compliance-RPCSEC-GSS.ReplayedAndBelowWindowRequestsAreSilentlyDiscarded`, `Compliance-RPCSEC-GSS.KerberosSequenceWindowAndHeaderChecksum`
  - client cases: `Compliance-RPCSEC-GSS.ClientRunsKerberosContextAgainstOpenNfsServer`
  - XDR cases: `Compliance-RPCSEC-GSS.CredentialRoundTripsForEveryProcedure`, `Compliance-RPCSEC-GSS.IntegrityAndPrivacyDataRoundTrip`
  - errors: `RPCSEC_GSS_CREDPROBLEM` (tested), `RPCSEC_GSS_CTXPROBLEM` (tested), `AUTH_BADCRED` (tested), `GARBAGE_ARGS` (tested)
  - notes: The server checks version, service, handle, the header MIC and the sequence window, unprotects integrity and privacy arguments, and answers with the MIC of seq_num and protected results. The server runs RPCSEC_GSS on every listener (one shared authenticator) when a mechanism is registered (OpenNfsServerBuilder.UseRpcSecGssMechanism); without one, RPCSEC_GSS calls get AUTH_ERROR AUTH_TOOWEAK. These cases run on the MOUNTv3 and NFSv3 listeners; HardeningGssSuites run creation, sequencing and protection on NLM, NSM and NFSv4.0, 4.1 and 4.2 as well. OpenNfsClient (WithRpcSecGssKerberos) is Kerberos-only through NegotiateAuthentication and needs the net10.0 build, because .NET 8 exposes no GSS_GetMIC or GSS_VerifyMIC; it creates one context per call. The client sends service none only, signs the header and checks the reply verifier; a retransmission by the transport pipeline reuses the sequence number although Section 5.3.3.1 asks for a new one.
- `RPCSEC_GSS:RPCSEC_GSS_INIT`
  - server cases: `Compliance-RPCSEC-GSS.InitCompletesWithSeqWindowMicVerifier`, `Compliance-RPCSEC-GSS.ContinueInitCompletesMultiRoundContext`, `Compliance-RPCSEC-GSS.FailedCreationReturnsNullHandleAndToken`, `Compliance-RPCSEC-GSS.MalformedCreationRequestsAreRejected`, `Compliance-RPCSEC-GSS.KerberosContextCompletesWithApRepAndSeqWindowMic`, `Compliance-RPCSEC-GSS.KerberosBadTicketsGetRfc2743MajorStatus`
  - client cases: `Compliance-RPCSEC-GSS.ClientRunsKerberosContextAgainstOpenNfsServer`
  - XDR cases: `Compliance-RPCSEC-GSS.CredentialRoundTripsForEveryProcedure`, `Compliance-RPCSEC-GSS.InitArgumentsAndResultRoundTrip`
  - errors: `AUTH_REJECTEDCRED` (tested), `AUTH_BADCRED` (tested)
  - notes: rpc_gss_init_res carries the handle, gss_major, gss_minor, the server-chosen seq_window (default 128, configurable through RpcSecGssServerOptions.SequenceWindowSize) and the token; a GSS_S_COMPLETE reply is verified with the MIC of seq_window, others carry a NULL verifier, and a failed creation has NULL handle and token. The server runs RPCSEC_GSS on every listener (one shared authenticator) when a mechanism is registered (OpenNfsServerBuilder.UseRpcSecGssMechanism); without one, RPCSEC_GSS calls get AUTH_ERROR AUTH_TOOWEAK. These cases run on the MOUNTv3 and NFSv3 listeners; HardeningGssSuites run creation, sequencing and protection on NLM, NSM and NFSv4.0, 4.1 and 4.2 as well. OpenNfsClient (WithRpcSecGssKerberos) is Kerberos-only through NegotiateAuthentication and needs the net10.0 build, because .NET 8 exposes no GSS_GetMIC or GSS_VerifyMIC; it creates one context per call. The client sends creation requests on NULLPROC with a NULL verifier and checks the seq_window MIC.
- `RPCSEC_GSS:RPCSEC_GSS_CONTINUE_INIT`
  - server cases: `Compliance-RPCSEC-GSS.ContinueInitCompletesMultiRoundContext`, `Compliance-RPCSEC-GSS.MalformedCreationRequestsAreRejected`
  - client cases: `Compliance-RPCSEC-GSS.ClientRunsKerberosContextAgainstOpenNfsServer`
  - XDR cases: `Compliance-RPCSEC-GSS.CredentialRoundTripsForEveryProcedure`, `Compliance-RPCSEC-GSS.InitArgumentsAndResultRoundTrip`
  - errors: `AUTH_BADCRED` (tested)
  - notes: Continues a context the mechanism answered with GSS_S_CONTINUE_NEEDED; the handle does not change. OpenNfsClient (WithRpcSecGssKerberos) is Kerberos-only through NegotiateAuthentication and needs the net10.0 build, because .NET 8 exposes no GSS_GetMIC or GSS_VerifyMIC; it creates one context per call.
- `RPCSEC_GSS:RPCSEC_GSS_DESTROY`
  - server cases: `Compliance-RPCSEC-GSS.DestroyAnswersAndDeletesTheContext`, `Compliance-RPCSEC-GSS.KerberosContextEndsWithTicketOrDestroy`
  - client cases: `Compliance-RPCSEC-GSS.ClientRunsKerberosContextAgainstOpenNfsServer`
  - XDR cases: `Compliance-RPCSEC-GSS.CredentialRoundTripsForEveryProcedure`, `Compliance-RPCSEC-GSS.DestroyArgumentsAndResultsAreVoid`
  - errors: `RPCSEC_GSS_CREDPROBLEM` (tested)
  - notes: DESTROY is checked like a data request (header MIC, sequence window), answered with the MIC of seq_num, and then deletes the context from the store and the mechanism. OpenNfsClient (WithRpcSecGssKerberos) is Kerberos-only through NegotiateAuthentication and needs the net10.0 build, because .NET 8 exposes no GSS_GetMIC or GSS_VerifyMIC; it creates one context per call. The client destroys its context after each call.
- `RPCSEC_GSS:SEQUENCE_WINDOW`
  - server cases: `Compliance-RPCSEC-GSS.ReplayedAndBelowWindowRequestsAreSilentlyDiscarded`, `Compliance-RPCSEC-GSS.KerberosSequenceWindowAndHeaderChecksum`
  - notes: A window of seq_window sequence numbers per context (the value advertised in rpc_gss_init_res, default 128) moves forward only after the header MIC verifies; replays and numbers below the window are discarded without a reply.
- `RPCSEC_GSS:INTEGRITY_SERVICE`
  - server cases: `Compliance-RPCSEC-GSS.DataWithIntegrityProtectsArgumentsAndResults`, `Compliance-RPCSEC-GSS.TamperedOrMissequencedArgumentsGetGarbageArgs`, `Compliance-RPCSEC-GSS.KerberosProtectedArgumentsAndResults`
  - notes: The server verifies rpc_gss_integ_data arguments and returns integrity-protected results. The client sends service none only (OpenNfsRpcGssService.Integrity is refused as unsupported).
- `RPCSEC_GSS:PRIVACY_SERVICE`
  - server cases: `Compliance-RPCSEC-GSS.DataWithPrivacyProtectsArgumentsAndResults`, `Compliance-RPCSEC-GSS.TamperedOrMissequencedArgumentsGetGarbageArgs`, `Compliance-RPCSEC-GSS.KerberosProtectedArgumentsAndResults`
  - notes: The server unwraps rpc_gss_priv_data arguments and wraps the results. The client sends service none only (OpenNfsRpcGssService.Privacy is refused as unsupported).
- `RPCSEC_GSS:KRB5_CONTEXT_ACCEPTANCE`
  - server cases: `Compliance-RPCSEC-GSS.KerberosContextCompletesWithApRepAndSeqWindowMic`, `Compliance-RPCSEC-GSS.KerberosBadTicketsGetRfc2743MajorStatus`, `Compliance-RPCSEC-GSS.KerberosWrongKeysGetNoCredOrBadSig`, `Compliance-RPCSEC-GSS.KerberosClockSkewGetsFailure`, `Compliance-RPCSEC-GSS.KerberosReplayedAuthenticatorGetsDuplicateToken`, `Compliance-RPCSEC-GSS.KerberosKeysChosenPerRealmConnectionAndExport`
  - errors: `GSS_S_DEFECTIVE_TOKEN` (tested), `GSS_S_BAD_MECH` (tested), `GSS_S_NO_CRED` (tested), `GSS_S_BAD_SIG` (tested), `GSS_S_DEFECTIVE_CREDENTIAL` (tested), `GSS_S_CREDENTIALS_EXPIRED` (tested), `GSS_S_FAILURE` (tested), `GSS_S_DUPLICATE_TOKEN` (tested)
  - notes: OpenNfsManagedKerberosMechanism (OpenNfsServerBuilder.UseManagedKerberos) accepts the KRB_AP_REQ in managed code: it decrypts the ticket with a key from the host's IOpenNfsKerberosAcceptor, checks the authenticator (client name, the 0x8003 checksum, clock skew within MaximumClockSkew, default five minutes, and replay through IOpenNfsKerberosReplayCache) and answers a mutual request with a KRB_AP_REP. A refusal reports the RFC 2743 Section 2.2.2 major status with the MIT krb5 error code (ERROR_TABLE_BASE_krb5 plus the RFC 4120 Section 7.5.9 number) as gss_minor; clock skew and a principal the host refuses are GSS_S_FAILURE, a replay GSS_S_FAILURE | GSS_S_DUPLICATE_TOKEN. The system-GSSAPI OpenNfsKerberosMechanism stays the default for hosts that register it.
- `RPCSEC_GSS:KRB5_PER_MESSAGE_TOKENS`
  - server cases: `Compliance-RPCSEC-GSS.KerberosSequenceWindowAndHeaderChecksum`, `Compliance-RPCSEC-GSS.KerberosProtectedArgumentsAndResults`, `Compliance-RPCSEC-GSS.KerberosContextEndsWithTicketOrDestroy`
  - errors: `RPCSEC_GSS_CREDPROBLEM` (tested), `GARBAGE_ARGS` (tested)
  - notes: The managed mechanism's GSS_GetMIC, GSS_VerifyMIC, GSS_Wrap and GSS_Unwrap are the RFC 4121 MIC (04 04) and Wrap (05 04) tokens with the RFC 3962 and RFC 8009 AES types, keyed by the initiator subkey (no acceptor subkey is sent) and the Section 2 key usages; acceptor tokens carry SentByAcceptor and SND_SEQ starting at the AP-REP's sequence number, EC 0 and RRC 0, and received Wrap tokens may use any RRC. Privacy needs a sealed token. A header MIC that does not verify is RPCSEC_GSS_CREDPROBLEM and a body that does not verify or unwrap GARBAGE_ARGS (RFC 2203 Section 5.3.3.3, 5.3.3.4).
- `RPCSEC_GSS:KRB5_KEY_SELECTION`
  - server cases: `Compliance-RPCSEC-GSS.KerberosWrongKeysGetNoCredOrBadSig`, `Compliance-RPCSEC-GSS.KerberosKeysChosenPerRealmConnectionAndExport`
  - notes: The service key is the host's choice: IOpenNfsKerberosAcceptor.GetServiceKeysAsync gets the ticket's realm, service principal, encryption type and key version, the connection (endpoints, TLS, client certificate) and, when the client sent MOUNT MNT, SECINFO or SECINFO_NO_NAME on that connection first, the export. OpenNfsKerberosKeytabAcceptor matches keytab entries of several realms by realm and principal. NfsCallerContext carries GssPrincipal, GssPrincipalName, GssRealm and GssServicePrincipal.
- `RPCSEC_GSS:CONTEXT_CLEANUP`
  - server cases: `Compliance-RPCSEC-GSS.ContextTheMechanismForgotGetsCredProblem`
  - notes: RpcSecGssInMemoryContextStore keeps a context until DESTROY; it has no LRU or aging. A mechanism that forgets a context (OpenNfsKerberosMechanism ages idle ones by IdleContextLifetime) makes its calls fail with RPCSEC_GSS_CREDPROBLEM, but the store entry stays.

</details>

## Port mapper version 2 (RFC 1833 Section 3)

Suite `Compliance-PMAPv2`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `PMAPPROC_NULL` | 0 | procedure | REQ | RFC 1833 3.2 | yes | - | 1/0/1 | 0/0 | - |
| `PMAPPROC_SET` | 1 | procedure | REQ | RFC 1833 3.2 | yes | - | 3/0/1 | 0/0 | - |
| `PMAPPROC_UNSET` | 2 | procedure | REQ | RFC 1833 3.2 | yes | - | 3/0/1 | 0/0 | - |
| `PMAPPROC_GETPORT` | 3 | procedure | REQ | RFC 1833 3.2 | yes | yes | 2/1/1 | 0/0 | `RpcBindSuites.RegisterLookupUnregister`, `MountSessionSuites.PortmapperDiscoveryFindsMountAndNfsPorts`, `MountSessionSuites.PortmapperDiscoveryZeroPortFallsBack`, `InteropMountSessionSuites.PortmapperDiscoveryFindsLinuxKnfsdMountd` |
| `PMAPPROC_DUMP` | 4 | procedure | REQ | RFC 1833 3.2 | yes | - | 2/0/1 | 0/0 | - |
| `PMAPPROC_CALLIT` | 5 | procedure | REQ | RFC 1833 3.2 | declined (PROC_UNAVAIL) | - | 1/0/1 | 0/0 | - |

<details><summary>Cases and errors per entry</summary>

- `PMAPv2:PMAPPROC_NULL`
  - server cases: `Compliance-PMAPv2.NullTakesNoArgumentsAndReturnsNothing`
  - XDR cases: `Compliance-PMAPv2.NullArgumentsAndResultsAreVoid`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. The OpenNFS client never pings the port mapper.
- `PMAPv2:PMAPPROC_SET`
  - server cases: `Compliance-PMAPv2.SetGetportUnsetDumpLifecycle`, `Compliance-PMAPv2.SetAndUnsetRefuseUnknownProtocolsAndRemoteCallers`, `Compliance-PMAPv2.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-PMAPv2.MappingBoolAndUintRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. SET returns FALSE when a mapping exists for (prog, vers, prot), when prot is neither IPPROTO_TCP nor IPPROTO_UDP, and when the caller is not on the same machine. A client registers nothing.
- `PMAPv2:PMAPPROC_UNSET`
  - server cases: `Compliance-PMAPv2.SetGetportUnsetDumpLifecycle`, `Compliance-PMAPv2.SetAndUnsetRefuseUnknownProtocolsAndRemoteCallers`, `Compliance-PMAPv2.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-PMAPv2.MappingBoolAndUintRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. The prot and port fields are ignored: every mapping of (prog, vers) is removed. A client registers nothing.
- `PMAPv2:PMAPPROC_GETPORT`
  - server cases: `Compliance-PMAPv2.SetGetportUnsetDumpLifecycle`, `Compliance-PMAPv2.TruncatedArgumentsGetGarbageArgs`
  - client cases: `Compliance-PMAPv2.ClientDiscoversPortsWithGetport`
  - XDR cases: `Compliance-PMAPv2.MappingBoolAndUintRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Port 0 means not registered; the port field of the argument is ignored. OpenNfsClient asks GETPORT for MOUNT and NFS when portmapper discovery is on.
- `PMAPv2:PMAPPROC_DUMP`
  - server cases: `Compliance-PMAPv2.SetGetportUnsetDumpLifecycle`, `Compliance-PMAPv2.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-PMAPv2.PmaplistRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Lists every mapping as (prog, vers, prot, port).
- `PMAPv2:PMAPPROC_CALLIT`
  - server cases: `Compliance-PMAPv2.CallitIsDeclinedWithProcUnavail`
  - XDR cases: `Compliance-PMAPv2.CallArgsAndCallResultRoundTrip`
  - notes: Indirect calls need a transport from the binder to the local service, which RpcBindService does not have, so the procedure is answered with PROC_UNAVAIL (RFC 5531 Section 9) and no call is forwarded.

</details>

## rpcbind version 3 (RFC 1833 Section 2)

Suite `Compliance-RPCBINDv3`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `RPCBPROC_SET` | 1 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 3/0/1 | 0/0 | - |
| `RPCBPROC_UNSET` | 2 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 3/0/1 | 0/0 | - |
| `RPCBPROC_GETADDR` | 3 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_DUMP` | 4 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_CALLIT` | 5 | procedure | REQ | RFC 1833 2.2.1 | declined (PROC_UNAVAIL) | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_GETTIME` | 6 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_UADDR2TADDR` | 7 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_TADDR2UADDR` | 8 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |

<details><summary>Cases and errors per entry</summary>

- `RPCBINDv3:RPCBPROC_SET`
  - server cases: `Compliance-RPCBINDv3.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv3.SetRefusesIncompleteForeignAndRemoteRegistrations`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. SET returns FALSE when a mapping exists for (prog, vers, netid), when r_netid or r_addr is empty or not tcp/udp and an inet universal address, and when the caller is not on the same machine (Section 2.2.2). A client registers nothing.
- `RPCBINDv3:RPCBPROC_UNSET`
  - server cases: `Compliance-RPCBINDv3.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv3.SetRefusesIncompleteForeignAndRemoteRegistrations`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. An empty r_netid removes the mappings of (prog, vers) on every transport; r_addr is ignored. Only same-machine callers may unset; r_owner is not compared with the caller, because the dispatcher has no caller identity beyond its address. A client registers nothing.
- `RPCBINDv3:RPCBPROC_GETADDR`
  - server cases: `Compliance-RPCBINDv3.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. r_netid is inferred from the transport the request came in on (from the arguments only when the dispatcher is given no connection); when the requested version is not registered, the address of another registered version of the program is returned (contrast GETVERSADDR, Section 2.2.2); an empty string means not registered. The OpenNFS client uses port mapper version 2 only.
- `RPCBINDv3:RPCBPROC_DUMP`
  - server cases: `Compliance-RPCBINDv3.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.RpcblistRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Lists every mapping as (prog, vers, netid, addr, owner).
- `RPCBINDv3:RPCBPROC_CALLIT`
  - server cases: `Compliance-RPCBINDv3.CallitIsDeclinedWithProcUnavail`
  - XDR cases: `Compliance-RPCBINDv3.RmtcallArgsAndResultRoundTrip`
  - notes: Indirect calls need a transport from the binder to the local service, which RpcBindService does not have, so the procedure is answered with PROC_UNAVAIL (RFC 5531 Section 9) and no call is forwarded.
- `RPCBINDv3:RPCBPROC_GETTIME`
  - server cases: `Compliance-RPCBINDv3.GettimeReturnsSecondsSinceEpoch`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.GettimeResultRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Seconds since 1970-01-01T00:00:00Z.
- `RPCBINDv3:RPCBPROC_UADDR2TADDR`
  - server cases: `Compliance-RPCBINDv3.UniversalAndTransportAddressesConvert`
  - XDR cases: `Compliance-RPCBINDv3.NetbufRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. An inet universal address becomes a netbuf holding a 16-byte struct sockaddr_in (family 2, port and address in network order); anything else is GARBAGE_ARGS.
- `RPCBINDv3:RPCBPROC_TADDR2UADDR`
  - server cases: `Compliance-RPCBINDv3.UniversalAndTransportAddressesConvert`, `Compliance-RPCBINDv3.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv3.NetbufRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. The inverse of UADDR2TADDR.

</details>

## rpcbind version 4 (RFC 1833 Section 2)

Suite `Compliance-RPCBINDv4`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `RPCBPROC_SET` | 1 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 3/0/1 | 0/0 | - |
| `RPCBPROC_UNSET` | 2 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 3/0/1 | 0/0 | - |
| `RPCBPROC_GETADDR` | 3 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 3/0/1 | 0/0 | - |
| `RPCBPROC_DUMP` | 4 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_BCAST` | 5 | procedure | REQ | RFC 1833 2.2.2 | declined (PROC_UNAVAIL) | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_GETTIME` | 6 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_UADDR2TADDR` | 7 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_TADDR2UADDR` | 8 | procedure | REQ | RFC 1833 2.2.1 | yes | - | 2/0/1 | 0/0 | - |
| `RPCBPROC_GETVERSADDR` | 9 | procedure | REQ | RFC 1833 2.2.2 | yes | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_INDIRECT` | 10 | procedure | REQ | RFC 1833 2.2.2 | declined (PROC_UNAVAIL) | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_GETADDRLIST` | 11 | procedure | REQ | RFC 1833 2.2.2 | yes | - | 1/0/1 | 0/0 | - |
| `RPCBPROC_GETSTAT` | 12 | procedure | REQ | RFC 1833 2.2.2 | yes | - | 1/0/1 | 0/0 | - |

<details><summary>Cases and errors per entry</summary>

- `RPCBINDv4:RPCBPROC_SET`
  - server cases: `Compliance-RPCBINDv4.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv4.SetRefusesIncompleteForeignAndRemoteRegistrations`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv4.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. SET returns FALSE when a mapping exists for (prog, vers, netid), when r_netid or r_addr is empty or not tcp/udp and an inet universal address, and when the caller is not on the same machine (Section 2.2.2). A client registers nothing.
- `RPCBINDv4:RPCBPROC_UNSET`
  - server cases: `Compliance-RPCBINDv4.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv4.SetRefusesIncompleteForeignAndRemoteRegistrations`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv4.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. An empty r_netid removes the mappings of (prog, vers) on every transport; r_addr is ignored. Only same-machine callers may unset; r_owner is not compared with the caller, because the dispatcher has no caller identity beyond its address. A client registers nothing.
- `RPCBINDv4:RPCBPROC_GETADDR`
  - server cases: `Compliance-RPCBINDv4.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`, `Compliance-RPCBINDv4.GetversaddrRequiresTheExactVersion`
  - XDR cases: `Compliance-RPCBINDv4.RpcbBoolAndStringRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. r_netid is inferred from the transport the request came in on (from the arguments only when the dispatcher is given no connection); when the requested version is not registered, the address of another registered version of the program is returned (contrast GETVERSADDR, Section 2.2.2); an empty string means not registered. The OpenNFS client uses port mapper version 2 only.
- `RPCBINDv4:RPCBPROC_DUMP`
  - server cases: `Compliance-RPCBINDv4.SetGetaddrUnsetDumpLifecycle`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv4.RpcblistRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Lists every mapping as (prog, vers, netid, addr, owner).
- `RPCBINDv4:RPCBPROC_BCAST`
  - server cases: `Compliance-RPCBINDv4.CallitIsDeclinedWithProcUnavail`
  - XDR cases: `Compliance-RPCBINDv4.RmtcallArgsAndResultRoundTrip`
  - notes: Indirect calls need a transport from the binder to the local service, which RpcBindService does not have, so the procedure is answered with PROC_UNAVAIL (RFC 5531 Section 9) and no call is forwarded.
- `RPCBINDv4:RPCBPROC_GETTIME`
  - server cases: `Compliance-RPCBINDv4.GettimeReturnsSecondsSinceEpoch`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv4.GettimeResultRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Seconds since 1970-01-01T00:00:00Z.
- `RPCBINDv4:RPCBPROC_UADDR2TADDR`
  - server cases: `Compliance-RPCBINDv4.UniversalAndTransportAddressesConvert`
  - XDR cases: `Compliance-RPCBINDv4.NetbufRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. An inet universal address becomes a netbuf holding a 16-byte struct sockaddr_in (family 2, port and address in network order); anything else is GARBAGE_ARGS.
- `RPCBINDv4:RPCBPROC_TADDR2UADDR`
  - server cases: `Compliance-RPCBINDv4.UniversalAndTransportAddressesConvert`, `Compliance-RPCBINDv4.TruncatedArgumentsGetGarbageArgs`
  - XDR cases: `Compliance-RPCBINDv4.NetbufRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. The inverse of UADDR2TADDR.
- `RPCBINDv4:RPCBPROC_GETVERSADDR`
  - server cases: `Compliance-RPCBINDv4.GetversaddrRequiresTheExactVersion`
  - XDR cases: `Compliance-RPCBINDv4.GetversaddrAndGetaddrlistArgumentsRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Like GETADDR, but no address is returned when the requested version is not registered.
- `RPCBINDv4:RPCBPROC_INDIRECT`
  - server cases: `Compliance-RPCBINDv4.IndirectIsDeclinedWithProcUnavail`
  - XDR cases: `Compliance-RPCBINDv4.IndirectArgumentsAndResultRoundTrip`
  - notes: Indirect calls need a transport from the binder to the local service, which RpcBindService does not have, so the procedure is answered with PROC_UNAVAIL (RFC 5531 Section 9) and no call is forwarded.
- `RPCBINDv4:RPCBPROC_GETADDRLIST`
  - server cases: `Compliance-RPCBINDv4.GetaddrlistListsEveryTransport`
  - XDR cases: `Compliance-RPCBINDv4.RpcbEntryListRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. Every registered address of (prog, vers) as rpcb_entry with netid, semantics (NC_TPI_COTS_ORD for tcp, NC_TPI_CLTS for udp), protofmly inet and proto.
- `RPCBINDv4:RPCBPROC_GETSTAT`
  - server cases: `Compliance-RPCBINDv4.GetstatCountsRequestsByVersion`
  - XDR cases: `Compliance-RPCBINDv4.RpcbStatByversRoundTrip`
  - notes: Served by OpenNFS.Rpc.RpcBind.RpcBindService, the in-memory port mapper and rpcbind dispatcher a host puts behind its own port 111 listener; OpenNfsServerApplication does not open port 111 itself. rpcb_stat_byvers for versions 2, 3 and 4: per-procedure call counts, successful SET and UNSET counts, and per (prog, vers, netid) address lookup successes and failures; rmtinfo is empty because no call is forwarded.

</details>

## RPC-with-TLS (RFC 9289)

Suite `Compliance-RPC-TLS`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `SAME_PORTS` | - | rule | REQ | RFC 9289 4.1 | yes | yes | 2/1/0 | 0/0 | `RpcTlsSuites.SinglePortListenerUpgradesToTls` |
| `AUTH_TLS_PROBE` | - | rule | REQ | RFC 9289 4.1 | yes | yes | 2/2/0 | 0/0 | `RpcTlsSuites.ProbeIsAnsweredWithStartTls`, `RpcTlsSuites.OpenNfsClientMountsAndReadsOverTls` |
| `PROBE_NOT_OFFERED` | - | rule | REQ | RFC 9289 4.1 | yes | yes | 1/1/0 | 0/0 | `RpcTlsSuites.ProbeWithoutTlsConfiguredIsNotOffered`, `RpcTlsSuites.ClientThatRequiresTlsFailsWhenNotOffered` |
| `AUTH_TLS_NON_NULL` | - | rule | REQ | RFC 9289 4.1 | yes | - | 1/0/0 | 1/1 | `RpcTlsSuites.AuthTlsOnNonNullProcedureGetsBadCred` |
| `PROBE_INSIDE_TLS` | - | rule | REQ | RFC 9289 4.1 | yes | - | 1/0/0 | 1/1 | `RpcTlsSuites.ProbeInsideTlsGetsBadCred` |
| `PROBE_CREDENTIAL_LENGTH` | - | rule | REQ | RFC 9289 4.1 | yes | yes | 1/1/0 | 1/1 | `RpcTlsSuites.MalformedProbeGetsBadCred` |
| `PEER_IDENTITY_REQUEST` | - | rule | REQ | RFC 9289 4.2 | yes | yes | 1/1/0 | 0/0 | `RpcTlsSuites.MutualTlsClientCertificateReachesCallerContext` |
| `MUTUAL_AUTHENTICATION` | - | rule | REQ | RFC 9289 4.2, 5.2.1 | yes | yes | 1/1/0 | 0/0 | `RpcTlsSuites.MutualTlsRequiredRejectsClientWithoutCertificate`, `RpcTlsSuites.MutualTlsRequiredAcceptsTrustedClientCertificate`, `RpcTlsSuites.UntrustedClientCertificateIsRejected`, `RpcTlsSuites.HostValidatorDecidesClientCertificate` |
| `GSS_CHANNEL_BINDING` | - | rule | REQ | RFC 9289 4.2.1 | MISSING | MISSING | 1/0/0 | 0/0 | - |
| `TLS13_ONLY` | - | rule | REQ | RFC 9289 5 | yes | yes | 2/2/0 | 0/0 | `RpcTlsSuites.UpgradeNegotiatesTls13WithSunRpcAlpn`, `RpcTlsSuites.Tls12OnlyClientIsRejected` |
| `ALPN_SUNRPC` | - | rule | REQ | RFC 9289 5 | yes | yes | 2/2/0 | 0/0 | `RpcTlsSuites.ClientWithoutAlpnIsRejected` |
| `SPURIOUS_DATA` | - | rule | REQ | RFC 9289 5.1.1 | yes | - | 1/0/0 | 0/0 | `RpcTlsSuites.SpuriousDataAfterProbeDropsConnection` |
| `DTLS_UDP` | - | rule | REQ | RFC 9289 5.1.2 | - | - | 0/0/0 | 0/0 | - |
| `SERVER_CERTIFICATE_VALIDATION` | - | rule | REQ | RFC 9289 5.2.1 | - | yes | 0/1/0 | 0/0 | `RpcTlsSuites.OpenNfsClientMountsAndReadsOverTls` |
| `PRE_SHARED_KEYS` | - | rule | OPT | RFC 9289 5.2.2 | - | - | 0/0/0 | 0/0 | - |
| `NO_ZERO_RTT` | - | rule | MNI | RFC 9289 6 | - | - | 0/0/0 | 0/0 | - |
| `AUDIT_LOG` | - | rule | REQ | RFC 9289 6.1 | yes | MISSING | 3/0/0 | 0/0 | `RpcTlsSuites.CleartextCallsSeeCleartextSecurity`, `RpcTlsSuites.TlsRequiredListenerRefusesCleartext` |
| `TLS_REQUIRED_POLICY` | - | rule | REC | RFC 9289 6.1.1, 6.4 | yes | yes | 1/1/0 | 0/0 | `RpcTlsSuites.TlsRequiredListenerRefusesCleartext`, `RpcTlsSuites.TlsRequiredListenerServesUpgradedClient`, `RpcTlsSuites.ClientThatRequiresTlsFailsWhenNotOffered` |

<details><summary>Cases and errors per entry</summary>

- `RPC-TLS:SAME_PORTS`
  - server cases: `Compliance-RPC-TLS.ProbeOnEveryListenerGetsStartTls`, `Compliance-RPC-TLS.UpgradeOnEveryListenerNegotiatesTls13AndSunrpc`
  - client cases: `Compliance-RPC-TLS.ClientUpgradesTheProbedConnectionToTls13Sunrpc`
  - notes: Every listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, 4.1, 4.2 and the single port) offers RPC-with-TLS on the port it serves cleartext on; the client probes the port it would use anyway.
- `RPC-TLS:AUTH_TLS_PROBE`
  - server cases: `Compliance-RPC-TLS.ProbeOnEveryListenerGetsStartTls`, `Compliance-RPC-TLS.UpgradeOnEveryListenerNegotiatesTls13AndSunrpc`
  - client cases: `Compliance-RPC-TLS.ClientProbeIsWellFormedAndHonorsNotOffered`, `Compliance-RPC-TLS.ClientUpgradesTheProbedConnectionToTls13Sunrpc`
  - notes: The server answers a NULL call with AUTH_TLS, a zero-length credential and an AUTH_NONE verifier with MSG_ACCEPTED SUCCESS and an AUTH_NONE verifier holding the 8 bytes STARTTLS; the client sends exactly that probe and its ClientHello on the same connection.
- `RPC-TLS:PROBE_NOT_OFFERED`
  - server cases: `Compliance-RPC-TLS.ProbeWithoutTlsIsNotOfferedOnEveryListener`
  - client cases: `Compliance-RPC-TLS.ClientProbeIsWellFormedAndHonorsNotOffered`
  - notes: A server without TLS answers the probe without STARTTLS and keeps the connection in cleartext; a client that gets no STARTTLS sends no ClientHello and, by policy, fails (RequireTls) or continues in cleartext.
- `RPC-TLS:AUTH_TLS_NON_NULL`
  - server cases: `Compliance-RPC-TLS.AuthTlsOnNonNullProcedureGetsBadCredOnEveryListener`
  - errors: `AUTH_BADCRED` (tested)
  - notes: AUTH_TLS on any procedure other than NULL is rejected with MSG_DENIED AUTH_ERROR AUTH_BADCRED.
- `RPC-TLS:PROBE_INSIDE_TLS`
  - server cases: `Compliance-RPC-TLS.ProbeInsideTlsGetsBadCred`
  - errors: `AUTH_BADCRED` (tested)
  - notes: An AUTH_TLS probe inside an established TLS session is rejected with AUTH_BADCRED and the session keeps working.
- `RPC-TLS:PROBE_CREDENTIAL_LENGTH`
  - server cases: `Compliance-RPC-TLS.NonEmptyProbeCredentialGetsBadCred`
  - client cases: `Compliance-RPC-TLS.ClientProbeIsWellFormedAndHonorsNotOffered`
  - errors: `AUTH_BADCRED` (tested)
  - notes: The probe credential MUST be zero length: the server rejects a non-empty AUTH_TLS body with AUTH_BADCRED (the RFC leaves the server reaction open; BADCRED is the reply Section 4.1 gives for other misuse of AUTH_TLS).
- `RPC-TLS:PEER_IDENTITY_REQUEST`
  - server cases: `Compliance-RPC-TLS.ServerRequestsClientCertificate`
  - client cases: `Compliance-RPC-TLS.ClientPresentsItsCertificateForMutualAuthentication`
  - notes: The server requests a client certificate in every handshake (ClientCertificateMode None is not offered); the client presents one when configured with RpcTlsClientOptions.ClientCertificate.
- `RPC-TLS:MUTUAL_AUTHENTICATION`
  - server cases: `Compliance-RPC-TLS.ClientCertificatesAreValidated`
  - client cases: `Compliance-RPC-TLS.ClientPresentsItsCertificateForMutualAuthentication`
  - notes: A presented client certificate is validated against the configured chain policy (RFC 5280 Section 6) and the host validator; a failed validation rejects the association. The (serial number, issuer) identity reaches NfsCallerContext.
- `RPC-TLS:GSS_CHANNEL_BINDING`
  - server cases: `Compliance-RPC-TLS.RpcSecGssInsideTlsRunsWithoutChannelBinding`
  - notes: RPCSEC_GSS contexts established inside TLS are not bound to the session with the tls-exporter channel binding: IRpcSecGssMechanism and the client's NegotiateAuthentication use carry no channel bindings. The server and client run RPCSEC_GSS over TLS without them.
- `RPC-TLS:TLS13_ONLY`
  - server cases: `Compliance-RPC-TLS.UpgradeOnEveryListenerNegotiatesTls13AndSunrpc`, `Compliance-RPC-TLS.Tls12AndMissingAlpnAreRefused`
  - client cases: `Compliance-RPC-TLS.ClientUpgradesTheProbedConnectionToTls13Sunrpc`, `Compliance-RPC-TLS.ClientRefusesTls12AndMissingAlpn`
  - notes: Both sides enable TLS 1.3 only; a TLS 1.2 peer cannot establish a session.
- `RPC-TLS:ALPN_SUNRPC`
  - server cases: `Compliance-RPC-TLS.UpgradeOnEveryListenerNegotiatesTls13AndSunrpc`, `Compliance-RPC-TLS.Tls12AndMissingAlpnAreRefused`
  - client cases: `Compliance-RPC-TLS.ClientUpgradesTheProbedConnectionToTls13Sunrpc`, `Compliance-RPC-TLS.ClientRefusesTls12AndMissingAlpn`
  - notes: The client offers ALPN sunrpc and refuses a session where the server did not select it; the server selects only sunrpc and refuses a client that does not offer it.
- `RPC-TLS:SPURIOUS_DATA`
  - server cases: `Compliance-RPC-TLS.SpuriousDataAfterStartTlsDropsConnection`
  - notes: Data other than a ClientHello after STARTTLS is discarded without response and the connection is dropped.
- `RPC-TLS:DTLS_UDP`
  - notes: OpenNFS serves and calls RPC over TCP only, so DTLS on UDP does not apply.
- `RPC-TLS:SERVER_CERTIFICATE_VALIDATION`
  - client cases: `Compliance-RPC-TLS.ClientValidatesTheServerCertificate`
  - notes: The client validates the server certificate path (RFC 5280 Section 6) against the configured chain policy or the system store and checks the DNS-ID or iPAddress subjectAltName against RpcTlsClientOptions.TargetHost (RFC 6125 Section 6).
- `RPC-TLS:PRE_SHARED_KEYS`
  - notes: Only X.509 PKIX peer authentication is offered; TLS pre-shared keys are not, which the RFC allows.
- `RPC-TLS:NO_ZERO_RTT`
  - notes: 0-RTT data is never sent or accepted: SslStream does not support TLS 1.3 early data.
- `RPC-TLS:AUDIT_LOG`
  - server cases: `Compliance-RPC-TLS.TlsRequiredListenerRefusesCleartextButAnswersProbe`, `Compliance-RPC-TLS.CleartextSelectionIsAudited`, `Compliance-RPC-TLS.UpgradeOnEveryListenerNegotiatesTls13AndSunrpc`
  - notes: The server writes an RpcTlsAuditRecord (Established, HandshakeFailed, NotOffered, CleartextRefused, Cleartext) with the listener, peer and negotiated security for every security mode selection. The client exposes the selected security (RpcTlsClientConnection.Security) but writes no audit log.
- `RPC-TLS:TLS_REQUIRED_POLICY`
  - server cases: `Compliance-RPC-TLS.TlsRequiredListenerRefusesCleartextButAnswersProbe`
  - client cases: `Compliance-RPC-TLS.ClientProbeIsWellFormedAndHonorsNotOffered`
  - notes: A listener can require TLS (cleartext calls other than the probe get AUTH_ERROR AUTH_TOOWEAK, RFC 5531 Section 9) and a client can require it (RequireTls, the default), so a STRIPTLS attacker cannot force a silent fallback to cleartext.

</details>

## MOUNT version 3 (RFC 1813 Appendix I)

Suite `Compliance-MOUNTv3`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 1813 5.2.0 | yes | yes | 2/2/1 | 0/0 | `MountV3Suites.MountExportUnmountRoundTrip` |
| `MNT` | 1 | procedure | REQ | RFC 1813 5.2.1 | yes | yes | 6/2/1 | 4/7 | `MountV3Suites.MountExportUnmountRoundTrip`, `MountV3Suites.ExportListsConfiguredRootsAndMissingMountReturnsNoEnt`, `MountV3Suites.MountAuthorizationFiltersVisibleExportsAndDeniesMounts`, `InteropSuites.LinuxKernelClientMountsOpenNfsServer` |
| `DUMP` | 2 | procedure | REQ | RFC 1813 5.2.2 | yes | yes | 2/2/1 | 0/0 | `MountV3Suites.MountExportUnmountRoundTrip` |
| `UMNT` | 3 | procedure | REQ | RFC 1813 5.2.3 | yes | yes | 3/2/1 | 2/2 | `MountV3Suites.MountExportUnmountRoundTrip` |
| `UMNTALL` | 4 | procedure | REQ | RFC 1813 5.2.4 | yes | yes | 3/2/1 | 1/1 | `MountV3Suites.MountExportUnmountRoundTrip` |
| `EXPORT` | 5 | procedure | REQ | RFC 1813 5.2.5 | yes | yes | 2/2/1 | 0/0 | `MountV3Suites.ExportListsConfiguredRootsAndMissingMountReturnsNoEnt`, `MountV3Suites.MountAuthorizationFiltersVisibleExportsAndDeniesMounts` |

<details><summary>Cases and errors per entry</summary>

- `MOUNTv3:NULL`
  - server cases: `Compliance-MOUNTv3.NullReturnsEmptySuccess`, `Compliance-MOUNTv3.NullDumpAndExportAcceptAuthNone`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.NullRoundTrip`
- `MOUNTv3:MNT`
  - server cases: `Compliance-MOUNTv3.MntReturnsHandleAndFlavors`, `Compliance-MOUNTv3.MntMissingExportIsNoEnt`, `Compliance-MOUNTv3.MntDeniedExportIsAcces`, `Compliance-MOUNTv3.MntGarbageIsGarbageArgs`, `Compliance-MOUNTv3.MntWithAuthNoneIsTooWeak`, `Compliance-MOUNTv3.AuthNoneMountOnOptInExport`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.MntRoundTrip`
  - errors: `MNT3ERR_NOENT` (tested), `MNT3ERR_IO`, `MNT3ERR_ACCES` (tested), `MNT3ERR_NOTDIR`, `MNT3ERR_NAMETOOLONG`, `GARBAGE_ARGS` (tested), `AUTH_TOOWEAK` (tested)
- `MOUNTv3:DUMP`
  - server cases: `Compliance-MOUNTv3.NullDumpAndExportAcceptAuthNone`, `Compliance-MOUNTv3.DumpListsMountedDirectories`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.DumpRoundTrip`
- `MOUNTv3:UMNT`
  - server cases: `Compliance-MOUNTv3.UmntAndUmntAllWithAuthNoneAreTooWeak`, `Compliance-MOUNTv3.AuthNoneMountOnOptInExport`, `Compliance-MOUNTv3.UmntRemovesMountEntry`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.UmntRoundTrip`
  - errors: `GARBAGE_ARGS` (tested), `AUTH_TOOWEAK` (tested)
- `MOUNTv3:UMNTALL`
  - server cases: `Compliance-MOUNTv3.UmntAndUmntAllWithAuthNoneAreTooWeak`, `Compliance-MOUNTv3.AuthNoneMountOnOptInExport`, `Compliance-MOUNTv3.UmntAllRemovesEveryEntry`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.UmntAllRoundTrip`
  - errors: `AUTH_TOOWEAK` (tested)
- `MOUNTv3:EXPORT`
  - server cases: `Compliance-MOUNTv3.NullDumpAndExportAcceptAuthNone`, `Compliance-MOUNTv3.ExportListsExportsWithGroups`
  - client cases: `Compliance-MOUNTv3.ClientMountProcedures`, `Compliance-MOUNTv3.ClientMountAgainstLinuxKnfsd`
  - XDR cases: `Compliance-MOUNTv3.ExportRoundTrip`

</details>

## NFS version 3 (RFC 1813)

Suite `Compliance-NFSv3`.
Conformance runs: `Compliance-NFSv3.Cthon04AgainstOpenNfs`, `Compliance-NFSv3.Cthon04AgainstKnfsdHarnessSelfCheck`, `Compliance-NFSv3.NfstestPosixAgainstOpenNfs`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 1813 3.3.0 | yes | yes | 2/2/1 | 0/0 | `NfsV3FoundationSuites.DispatcherProvidesStandardsCompliantNullAndRejectionPaths` |
| `GETATTR` | 1 | procedure | REQ | RFC 1813 3.3.1 | yes | yes | 5/2/1 | 3/5 | `NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface`, `NfsV3FoundationSuites.MetadataHandlersMapStaleHandlesUnsupportedKindsAndGarbageArgs` |
| `SETATTR` | 2 | procedure | REQ | RFC 1813 3.3.2 | yes | yes | 8/2/1 | 6/12 | `NfsV3FoundationSuites.SetAttrUsesStandardsCompliantNotSuppPath` |
| `LOOKUP` | 3 | procedure | REQ | RFC 1813 3.3.3 | yes | yes | 8/2/1 | 6/9 | `NfsV3FoundationSuites.DispatcherServesLookupAndReadProceduresFromServerSurface`, `NfsV3FoundationSuites.LookupAndReadHandlersMapNotDirNoEntAndIsDirStatuses` |
| `ACCESS` | 4 | procedure | REQ | RFC 1813 3.3.4 | yes | yes | 5/2/1 | 3/5 | `NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface` |
| `READLINK` | 5 | procedure | REQ | RFC 1813 3.3.5 | yes | yes | 6/2/1 | 4/8 | `NfsV3FoundationSuites.DispatcherServesReadLinkAndSymLinkProceduresFromServerSurface`, `NfsV3FoundationSuites.ReadLinkAndSymLinkHandlersMapInvalExistAndNotDirStatuses` |
| `READ` | 6 | procedure | REQ | RFC 1813 3.3.6 | yes | yes | 8/2/1 | 5/8 | `NfsV3FoundationSuites.DispatcherServesLookupAndReadProceduresFromServerSurface`, `NfsV3FoundationSuites.LookupAndReadHandlersMapNotDirNoEntAndIsDirStatuses`, `InteropSuites.LinuxKernelClientMountsOpenNfsServer` |
| `WRITE` | 7 | procedure | REQ | RFC 1813 3.3.7 | yes | yes | 10/2/1 | 5/11 | `NfsV3FoundationSuites.DispatcherServesWriteAndCommitProceduresFromServerSurface`, `NfsV3FoundationSuites.WriteAndCommitHandlersMapInvalidDirectoryAndStaleStatuses`, `ReplaySuites.V3DuplicateWriteIsIdempotentPositive` |
| `CREATE` | 8 | procedure | REQ | RFC 1813 3.3.8 | yes | yes | 11/2/1 | 8/13 | `NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface`, `NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses` |
| `MKDIR` | 9 | procedure | REQ | RFC 1813 3.3.9 | yes | yes | 9/2/1 | 7/13 | `NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface` |
| `SYMLINK` | 10 | procedure | REQ | RFC 1813 3.3.10 | yes | yes | 9/2/1 | 6/13 | `NfsV3FoundationSuites.DispatcherServesReadLinkAndSymLinkProceduresFromServerSurface`, `NfsV3FoundationSuites.ReadLinkAndSymLinkHandlersMapInvalExistAndNotDirStatuses` |
| `MKNOD` | 11 | procedure | REQ | RFC 1813 3.3.11 | yes | - | 8/0/1 | 7/14 | `NfsV3FoundationSuites.LinkAndMknodHandlersMapExistIsDirNotDirXdevBadTypeAndNotSuppStatuses` |
| `REMOVE` | 12 | procedure | REQ | RFC 1813 3.3.12 | yes | yes | 9/2/1 | 7/10 | `NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface`, `NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses` |
| `RMDIR` | 13 | procedure | REQ | RFC 1813 3.3.13 | yes | yes | 10/2/1 | 9/14 | `NfsV3FoundationSuites.DispatcherServesCreateMkdirRemoveAndRmDirProceduresFromServerSurface`, `NfsV3FoundationSuites.CreateRemoveAndRmDirHandlersMapExistNotDirIsDirAndNotEmptyStatuses` |
| `RENAME` | 14 | procedure | REQ | RFC 1813 3.3.14 | yes | yes | 15/2/1 | 12/19 | `NfsV3FoundationSuites.DispatcherServesRenameProcedureFromServerSurface`, `NfsV3FoundationSuites.RenameHandlerMapsXdevNoEntIsDirNotDirAndNotEmptyStatuses` |
| `LINK` | 15 | procedure | REQ | RFC 1813 3.3.15 | yes | yes | 11/2/1 | 8/16 | `NfsV3FoundationSuites.DispatcherServesLinkProcedureFromServerSurface`, `NfsV3FoundationSuites.LinkAndMknodHandlersMapExistIsDirNotDirXdevBadTypeAndNotSuppStatuses` |
| `READDIR` | 16 | procedure | REQ | RFC 1813 3.3.16 | yes | yes | 8/2/1 | 6/9 | `NfsV3FoundationSuites.DispatcherServesReadDirAndReadDirPlusProceduresFromServerSurface`, `NfsV3FoundationSuites.ReadDirHandlersMapBadCookieTooSmallAndNotDirStatuses`, `NfsSeamSuites.PagedReadDirectoryV3LargeDirectory` |
| `READDIRPLUS` | 17 | procedure | REQ | RFC 1813 3.3.17 | yes | yes | 8/2/1 | 6/10 | `NfsV3FoundationSuites.DispatcherServesReadDirAndReadDirPlusProceduresFromServerSurface`, `NfsV3FoundationSuites.ReadDirHandlersMapBadCookieTooSmallAndNotDirStatuses` |
| `FSSTAT` | 18 | procedure | REQ | RFC 1813 3.3.18 | yes | yes | 5/2/1 | 3/5 | `NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface` |
| `FSINFO` | 19 | procedure | REQ | RFC 1813 3.3.19 | yes | yes | 5/2/1 | 3/4 | `NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface` |
| `PATHCONF` | 20 | procedure | REQ | RFC 1813 3.3.20 | yes | yes | 5/2/1 | 3/4 | `NfsV3FoundationSuites.DispatcherServesMetadataProceduresFromServerSurface` |
| `COMMIT` | 21 | procedure | REQ | RFC 1813 3.3.21 | yes | yes | 6/2/1 | 3/5 | `NfsV3FoundationSuites.DispatcherServesWriteAndCommitProceduresFromServerSurface` |

<details><summary>Cases and errors per entry</summary>

- `NFSv3:NULL`
  - server cases: `Compliance-NFSv3.NullReturnsEmptySuccess`, `Compliance-NFSv3.UnknownProcedureAndVersionAreRejected`
  - client cases: `Compliance-NFSv3.ClientNullPings`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.NullArgumentsAndResultsRoundTrip`
- `NFSv3:GETATTR`
  - server cases: `Compliance-NFSv3.GetAttrReturnsCompleteAttributes`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientAttributeProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.GetattrArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:SETATTR`
  - server cases: `Compliance-NFSv3.SetAttrChangesModeAndSizeWithWcc`, `Compliance-NFSv3.SetAttrGuardMismatchIsNotSync`, `Compliance-NFSv3.SetAttrOnReadOnlyExportIsRofs`, `Compliance-NFSv3.SetAttrSizeOfDirectoryIsInval`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientAttributeProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.SetattrArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_PERM`, `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_INVAL` (tested), `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_DQUOT`, `NFS3ERR_NOT_SYNC` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:LOOKUP`
  - server cases: `Compliance-NFSv3.LookupReturnsHandleAndBothAttributes`, `Compliance-NFSv3.LookupMissingNameIsNoEnt`, `Compliance-NFSv3.LookupInFileIsNotDir`, `Compliance-NFSv3.LookupLongNameIsNameTooLong`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientLookupReadLinkRead`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.LookupArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_NOENT` (tested), `NFS3ERR_ACCES`, `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:ACCESS`
  - server cases: `Compliance-NFSv3.AccessGrantsSubsetOfRequestedBits`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientAttributeProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.AccessArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:READLINK`
  - server cases: `Compliance-NFSv3.ReadLinkReturnsTarget`, `Compliance-NFSv3.ReadLinkOfFileIsInval`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientLookupReadLinkRead`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.ReadlinkArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_INVAL` (tested), `NFS3ERR_ACCES`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:READ`
  - server cases: `Compliance-NFSv3.ReadReturnsDataCountAndEof`, `Compliance-NFSv3.ReadOfDirectoryIsInvalOrIsDir`, `Compliance-NFSv3.ReadOfUnreadableFileIsAcces`, `Compliance-NFSv3.OwnerReadsAndWritesAfterChmodZero`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientLookupReadLinkRead`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.ReadArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_NXIO`, `NFS3ERR_ACCES` (tested), `NFS3ERR_INVAL` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:WRITE`
  - server cases: `Compliance-NFSv3.OwnerReadsAndWritesAfterChmodZero`, `Compliance-NFSv3.WriteReturnsCountCommittedAndVerifier`, `Compliance-NFSv3.WriteOnReadOnlyExportIsRofs`, `Compliance-NFSv3.WriteToDirectoryIsInvalOrIsDir`, `Compliance-NFSv3.WriteCountBeyondDataIsGarbageArgs`, `Compliance-NFSv3.CommitReturnsWriteVerifier`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientWriteCommit`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.WriteArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_FBIG`, `NFS3ERR_DQUOT`, `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_INVAL` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:CREATE`
  - server cases: `Compliance-NFSv3.CreateReturnsHandleAttributesAndDirWcc`, `Compliance-NFSv3.CreateGuardedExistingIsExist`, `Compliance-NFSv3.CreateExclusiveIsIdempotentPerVerifier`, `Compliance-NFSv3.CreateInFileIsNotDir`, `Compliance-NFSv3.CreateLongNameIsNameTooLong`, `Compliance-NFSv3.CreateOnReadOnlyExportIsRofs`, `Compliance-NFSv3.CreateInUnwritableDirectoryIsAcces`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientCreateMkdirSymlink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.CreateArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES` (tested), `NFS3ERR_EXIST` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:MKDIR`
  - server cases: `Compliance-NFSv3.MkDirReturnsHandleAttributesAndDirWcc`, `Compliance-NFSv3.MkDirExistingIsExist`, `Compliance-NFSv3.MkDirInFileIsNotDir`, `Compliance-NFSv3.MkDirLongNameIsNameTooLong`, `Compliance-NFSv3.MkDirOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientCreateMkdirSymlink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.MkdirArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_EXIST` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:SYMLINK`
  - server cases: `Compliance-NFSv3.ReadLinkReturnsTarget`, `Compliance-NFSv3.SymLinkReturnsHandleAttributesAndDirWcc`, `Compliance-NFSv3.SymLinkExistingIsExist`, `Compliance-NFSv3.SymLinkInFileIsNotDir`, `Compliance-NFSv3.SymLinkOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientCreateMkdirSymlink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.SymlinkArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_EXIST` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_NAMETOOLONG`, `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:MKNOD`
  - server cases: `Compliance-NFSv3.MkNodRegularDirectoryOrLinkIsBadType`, `Compliance-NFSv3.MkNodSpecialFileIsNotSupp`, `Compliance-NFSv3.MkNodExistingIsExist`, `Compliance-NFSv3.MkNodOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - XDR cases: `Compliance-NFSv3.MknodArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_EXIST` (tested), `NFS3ERR_NOTDIR`, `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_NAMETOOLONG`, `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP` (tested), `NFS3ERR_SERVERFAULT`, `NFS3ERR_BADTYPE` (tested), `GARBAGE_ARGS` (tested)
  - notes: MKNOD of NF3REG, NF3DIR and NF3LNK is NFS3ERR_BADTYPE; character and block devices, sockets and FIFOs are NFS3ERR_NOTSUPP because the host file system interface cannot create special files (RFC 1813 3.3.11 lists both errors). No typed client API; reachable through OpenNfsClient.ExecuteV3ProcedureAsync.
- `NFSv3:REMOVE`
  - server cases: `Compliance-NFSv3.RemoveDeletesFileAndReturnsDirWcc`, `Compliance-NFSv3.RemoveMissingIsNoEnt`, `Compliance-NFSv3.RemoveInFileIsNotDir`, `Compliance-NFSv3.RemoveLongNameIsNameTooLong`, `Compliance-NFSv3.RemoveOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientRemoveRmdirRenameLink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.RemoveArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_NOENT` (tested), `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_ROFS` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:RMDIR`
  - server cases: `Compliance-NFSv3.RmDirDeletesEmptyDirectory`, `Compliance-NFSv3.RmDirNonEmptyIsNotEmpty`, `Compliance-NFSv3.RmDirMissingIsNoEnt`, `Compliance-NFSv3.RmDirOfFileIsNotDir`, `Compliance-NFSv3.RmDirDotIsInvalAndDotDotIsExist`, `Compliance-NFSv3.RmDirOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientRemoveRmdirRenameLink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.RmdirArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_NOENT` (tested), `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_INVAL` (tested), `NFS3ERR_EXIST` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_NAMETOOLONG`, `NFS3ERR_ROFS` (tested), `NFS3ERR_NOTEMPTY` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:RENAME`
  - server cases: `Compliance-NFSv3.RenameMovesEntryWithBothWcc`, `Compliance-NFSv3.RenameKeepsFileId`, `Compliance-NFSv3.RenameAcrossDirectoriesKeepsFileId`, `Compliance-NFSv3.RenameMissingSourceIsNoEnt`, `Compliance-NFSv3.RenameAcrossExportsIsXdev`, `Compliance-NFSv3.RenameIntoOwnSubdirectoryIsInval`, `Compliance-NFSv3.RenameOverNonEmptyDirectoryIsNotEmpty`, `Compliance-NFSv3.RenameFileOntoDirectoryIsIsDir`, `Compliance-NFSv3.RenameDirectoryOntoFileIsNotDir`, `Compliance-NFSv3.RenameLongNameIsNameTooLong`, `Compliance-NFSv3.RenameOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientRemoveRmdirRenameLink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.RenameArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_NOENT` (tested), `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_EXIST` (tested), `NFS3ERR_XDEV` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_ISDIR` (tested), `NFS3ERR_INVAL` (tested), `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_MLINK`, `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_NOTEMPTY` (tested), `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:LINK`
  - server cases: `Compliance-NFSv3.LinkCreatesHardLinkWithAttributesAndWcc`, `Compliance-NFSv3.LinkRaisesLinkCount`, `Compliance-NFSv3.LinkExistingNameIsExist`, `Compliance-NFSv3.LinkAcrossExportsIsXdev`, `Compliance-NFSv3.LinkIntoFileIsNotDir`, `Compliance-NFSv3.LinkLongNameIsNameTooLong`, `Compliance-NFSv3.LinkOnReadOnlyExportIsRofs`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientRemoveRmdirRenameLink`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.LinkArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_EXIST` (tested), `NFS3ERR_XDEV` (tested), `NFS3ERR_NOTDIR` (tested), `NFS3ERR_INVAL`, `NFS3ERR_NOSPC`, `NFS3ERR_ROFS` (tested), `NFS3ERR_MLINK`, `NFS3ERR_NAMETOOLONG` (tested), `NFS3ERR_DQUOT`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:READDIR`
  - server cases: `Compliance-NFSv3.ReadDirListsEveryEntryAcrossPages`, `Compliance-NFSv3.ReadDirWrongVerifierIsBadCookie`, `Compliance-NFSv3.ReadDirTinyCountIsTooSmall`, `Compliance-NFSv3.ReadDirOfFileIsNotDir`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientReadDirAndReadDirPlus`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.ReaddirArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_NOTDIR` (tested), `NFS3ERR_BAD_COOKIE` (tested), `NFS3ERR_TOOSMALL` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:READDIRPLUS`
  - server cases: `Compliance-NFSv3.ReadDirPlusReturnsHandlesAndAttributes`, `Compliance-NFSv3.ReadDirPlusWrongVerifierIsBadCookie`, `Compliance-NFSv3.ReadDirPlusTinyCountIsTooSmall`, `Compliance-NFSv3.ReadDirPlusOfFileIsNotDir`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientReadDirAndReadDirPlus`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.ReaddirplusArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_ACCES`, `NFS3ERR_NOTDIR` (tested), `NFS3ERR_BAD_COOKIE` (tested), `NFS3ERR_TOOSMALL` (tested), `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_NOTSUPP`, `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:FSSTAT`
  - server cases: `Compliance-NFSv3.FsStatReportsConsistentCounts`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientFileSystemProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.FsstatArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:FSINFO`
  - server cases: `Compliance-NFSv3.FsInfoReportsTransferSizes`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientFileSystemProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.FsinfoArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:PATHCONF`
  - server cases: `Compliance-NFSv3.PathConfReportsPosixLimits`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientFileSystemProcedures`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.PathconfArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)
- `NFSv3:COMMIT`
  - server cases: `Compliance-NFSv3.OwnerReadsAndWritesAfterChmodZero`, `Compliance-NFSv3.CommitReturnsWriteVerifier`, `Compliance-NFSv3.StaleHandleIsStaleForEveryProcedure`, `Compliance-NFSv3.MalformedHandleIsBadHandleForEveryProcedure`, `Compliance-NFSv3.TruncatedArgumentsAreGarbageArgsForEveryProcedure`, `Compliance-NFSv3.OversizeHandleIsGarbageArgsForEveryProcedure`
  - client cases: `Compliance-NFSv3.ClientWriteCommit`, `Compliance-NFSv3.ClientAgainstLinuxKnfsd`
  - XDR cases: `Compliance-NFSv3.CommitArgumentsAndResultsRoundTrip`
  - errors: `NFS3ERR_IO`, `NFS3ERR_STALE` (tested), `NFS3ERR_BADHANDLE` (tested), `NFS3ERR_SERVERFAULT`, `GARBAGE_ARGS` (tested)

</details>

## NLM version 4 (RFC 1813 Appendix II)

Suite `Compliance-NLMv4`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 1813 6.2.0 | yes | yes | 1/1/1 | 0/0 | `NlmSuites.LockUnlockRoundTripPositive` |
| `TEST` | 1 | procedure | REQ | RFC 1813 6.2 | yes | yes | 4/1/1 | 4/7 | `NlmSuites.LockConflictAndCancelNegative`, `NlmSuites.GroupedClientLockApisOverTcpPositive` |
| `LOCK` | 2 | procedure | REQ | RFC 1813 6.2 | yes | yes | 4/1/1 | 5/10 | `NlmSuites.LockUnlockRoundTripPositive`, `NlmSuites.BlockingLockWakeupPositive`, `NlmSuites.ReclaimAfterServerRestartPositive` |
| `CANCEL` | 3 | procedure | REQ | RFC 1813 6.2 | yes | yes | 2/1/1 | 1/4 | `NlmSuites.LockConflictAndCancelNegative` |
| `UNLOCK` | 4 | procedure | REQ | RFC 1813 6.2 | yes | yes | 3/1/1 | 2/5 | `NlmSuites.LockUnlockRoundTripPositive` |
| `GRANTED` | 5 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 2/0/1 | 1/4 | `NlmSuites.GrantedCallbackFlowPositive`, `NlmSuites.GrantedCallbackFlowNegative` |
| `TEST_MSG` | 6 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |
| `LOCK_MSG` | 7 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |
| `CANCEL_MSG` | 8 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |
| `UNLOCK_MSG` | 9 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |
| `GRANTED_MSG` | 10 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 2/0/1 | 0/1 | - |
| `TEST_RES` | 11 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 1/0/1 | 0/1 | - |
| `LOCK_RES` | 12 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 1/0/1 | 0/1 | - |
| `CANCEL_RES` | 13 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 1/0/1 | 0/1 | - |
| `UNLOCK_RES` | 14 | callback procedure | REQ | RFC 1813 6.2 | MISSING | - | 1/0/1 | 0/1 | - |
| `GRANTED_RES` | 15 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |
| `SHARE` | 20 | procedure | REQ | RFC 1813 6.2 | yes | - | 3/0/1 | 4/7 | - |
| `UNSHARE` | 21 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/7 | - |
| `NM_LOCK` | 22 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 2/10 | - |
| `FREE_ALL` | 23 | procedure | REQ | RFC 1813 6.2 | yes | - | 2/0/1 | 1/1 | - |

<details><summary>Cases and errors per entry</summary>

- `NLMv4:NULL`
  - server cases: `Compliance-NLMv4.NullReturnsEmptySuccess`
  - client cases: `Compliance-NLMv4.ClientLockProcedures`
  - XDR cases: `Compliance-NLMv4.NullRoundTrip`
- `NLMv4:TEST`
  - server cases: `Compliance-NLMv4.TestReportsGrantedAndConflictingHolder`, `Compliance-NLMv4.StaleHandleIsStaleFh`, `Compliance-NLMv4.GracePeriodDeniesNewLocks`, `Compliance-NLMv4.GarbageArgumentsAreRejected`
  - client cases: `Compliance-NLMv4.ClientLockProcedures`
  - XDR cases: `Compliance-NLMv4.TestArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED` (tested), `NLM4_DENIED_NOLOCKS`, `NLM4_DENIED_GRACE_PERIOD` (tested), `NLM4_STALE_FH` (tested), `NLM4_FBIG`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
- `NLMv4:LOCK`
  - server cases: `Compliance-NLMv4.LockGrantsDeniesAndBlocks`, `Compliance-NLMv4.StaleHandleIsStaleFh`, `Compliance-NLMv4.GracePeriodDeniesNewLocks`, `Compliance-NLMv4.GarbageArgumentsAreRejected`
  - client cases: `Compliance-NLMv4.ClientLockProcedures`
  - XDR cases: `Compliance-NLMv4.LockArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED` (tested), `NLM4_DENIED_NOLOCKS`, `NLM4_BLOCKED` (tested), `NLM4_DENIED_GRACE_PERIOD` (tested), `NLM4_DEADLCK`, `NLM4_ROFS`, `NLM4_STALE_FH` (tested), `NLM4_FBIG`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
- `NLMv4:CANCEL`
  - server cases: `Compliance-NLMv4.CancelWithdrawsBlockedLock`, `Compliance-NLMv4.GarbageArgumentsAreRejected`
  - client cases: `Compliance-NLMv4.ClientLockProcedures`
  - XDR cases: `Compliance-NLMv4.CancelArgumentsRoundTrip`
  - errors: `NLM4_DENIED`, `NLM4_DENIED_GRACE_PERIOD`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
- `NLMv4:UNLOCK`
  - server cases: `Compliance-NLMv4.UnlockReleasesRange`, `Compliance-NLMv4.StaleHandleIsStaleFh`, `Compliance-NLMv4.GarbageArgumentsAreRejected`
  - client cases: `Compliance-NLMv4.ClientLockProcedures`
  - XDR cases: `Compliance-NLMv4.UnlockArgumentsRoundTrip`
  - errors: `NLM4_DENIED_GRACE_PERIOD`, `NLM4_STALE_FH` (tested), `NLM4_FBIG`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
- `NLMv4:GRANTED`
  - server cases: `Compliance-NLMv4.IncomingGrantedMatchesNoBlockedRequest`, `Compliance-NLMv4.GrantedCallbackIsSent` (skipped)
  - XDR cases: `Compliance-NLMv4.TestArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED` (tested), `NLM4_DENIED_GRACE_PERIOD`, `NLM4_FAILED`, `GARBAGE_ARGS`
  - notes: The server answers a blocking LOCK it cannot grant with NLM4_BLOCKED, but OpenNfsServerApplication wires the no-op granted-callback dispatcher, so NLMPROC4_GRANTED never reaches the client's lock manager when the lock is later granted; the client must poll. A GRANTED sent to this server matches no blocked request and is answered NLM4_DENIED.
- `NLMv4:TEST_MSG`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.MessageProceduresReturnVoidAndAct`
  - XDR cases: `Compliance-NLMv4.TestArgumentsAndResultsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: The server runs the request; its result is returned in the matching _RES callback (see the callback entries).
- `NLMv4:LOCK_MSG`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.MessageProceduresReturnVoidAndAct`
  - XDR cases: `Compliance-NLMv4.LockArgumentsAndResultsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: The server runs the request; its result is returned in the matching _RES callback (see the callback entries).
- `NLMv4:CANCEL_MSG`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.MessageProceduresReturnVoidAndAct`
  - XDR cases: `Compliance-NLMv4.CancelArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: The server runs the request; its result is returned in the matching _RES callback (see the callback entries).
- `NLMv4:UNLOCK_MSG`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.MessageProceduresReturnVoidAndAct`
  - XDR cases: `Compliance-NLMv4.UnlockArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: The server runs the request; its result is returned in the matching _RES callback (see the callback entries).
- `NLMv4:GRANTED_MSG`
  - server cases: `Compliance-NLMv4.IncomingGrantedMatchesNoBlockedRequest`, `Compliance-NLMv4.GrantedCallbackIsSent` (skipped)
  - XDR cases: `Compliance-NLMv4.TestArgumentsAndResultsRoundTrip`
  - errors: `GARBAGE_ARGS`
  - notes: The asynchronous form of the GRANTED callback; never sent (see GRANTED).
- `NLMv4:TEST_RES`
  - server cases: `Compliance-NLMv4.MessageResultsAreSent` (skipped)
  - XDR cases: `Compliance-NLMv4.TestArgumentsAndResultsRoundTrip`
  - errors: `GARBAGE_ARGS`
  - notes: Results the server sends to the client's lock manager after a _MSG request. Never sent: the server runs a TEST_MSG and drops the result, so an asynchronous client never learns it.
- `NLMv4:LOCK_RES`
  - server cases: `Compliance-NLMv4.MessageResultsAreSent` (skipped)
  - XDR cases: `Compliance-NLMv4.LockArgumentsAndResultsRoundTrip`
  - errors: `GARBAGE_ARGS`
  - notes: Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
- `NLMv4:CANCEL_RES`
  - server cases: `Compliance-NLMv4.MessageResultsAreSent` (skipped)
  - XDR cases: `Compliance-NLMv4.CancelArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS`
  - notes: Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
- `NLMv4:UNLOCK_RES`
  - server cases: `Compliance-NLMv4.MessageResultsAreSent` (skipped)
  - XDR cases: `Compliance-NLMv4.UnlockArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS`
  - notes: Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
- `NLMv4:GRANTED_RES`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.GrantedResIsAcknowledged`
  - XDR cases: `Compliance-NLMv4.UnlockArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: The client's answer to a GRANTED_MSG; the server acknowledges it.
- `NLMv4:SHARE`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.ShareReservationsConflictByModeAndAccess`, `Compliance-NLMv4.ShareForWriteOnReadOnlyExportIsRofs`
  - XDR cases: `Compliance-NLMv4.ShareArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED` (tested), `NLM4_DENIED_NOLOCKS`, `NLM4_DENIED_GRACE_PERIOD`, `NLM4_ROFS` (tested), `NLM4_STALE_FH` (tested), `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
  - notes: DOS share reservations held in memory for the life of the server; the client has no typed SHARE call.
- `NLMv4:UNSHARE`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.ShareReservationsConflictByModeAndAccess`
  - XDR cases: `Compliance-NLMv4.ShareArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED`, `NLM4_DENIED_NOLOCKS`, `NLM4_DENIED_GRACE_PERIOD`, `NLM4_ROFS`, `NLM4_STALE_FH`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
  - notes: See SHARE.
- `NLMv4:NM_LOCK`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.NmLockBehavesLikeLock`
  - XDR cases: `Compliance-NLMv4.LockArgumentsAndResultsRoundTrip`
  - errors: `NLM4_DENIED` (tested), `NLM4_DENIED_NOLOCKS`, `NLM4_BLOCKED`, `NLM4_DENIED_GRACE_PERIOD`, `NLM4_DEADLCK`, `NLM4_ROFS`, `NLM4_STALE_FH`, `NLM4_FBIG`, `NLM4_FAILED`, `GARBAGE_ARGS` (tested)
  - notes: Non-monitored LOCK: the server does not register the client with the status monitor.
- `NLMv4:FREE_ALL`
  - server cases: `Compliance-NLMv4.GarbageArgumentsAreRejected`, `Compliance-NLMv4.FreeAllReleasesCallerLocks`
  - XDR cases: `Compliance-NLMv4.FreeAllArgumentsRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
  - notes: Releases the byte-range locks the NLM service granted to the caller name, its share reservations and its blocked requests.

</details>

## NSM version 1 (X/Open XNFS)

Suite `Compliance-NSMv1`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `SM_NULL` | 0 | procedure | REQ | X/Open XNFS 11 | yes | - | 1/0/1 | 0/0 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_STAT` | 1 | procedure | REQ | X/Open XNFS 11 | yes | - | 3/0/1 | 1/2 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_MON` | 2 | procedure | REQ | X/Open XNFS 11 | yes | - | 1/0/1 | 1/2 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_UNMON` | 3 | procedure | REQ | X/Open XNFS 11 | yes | - | 1/0/1 | 1/1 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_UNMON_ALL` | 4 | procedure | REQ | X/Open XNFS 11 | yes | - | 1/0/1 | 1/1 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_SIMU_CRASH` | 5 | procedure | REQ | X/Open XNFS 11 | yes | - | 2/0/1 | 0/0 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |
| `SM_NOTIFY` | 6 | procedure | REQ | X/Open XNFS 11 | yes | - | 2/0/1 | 1/1 | `NsmSuites.MonitorNotifyRecoveryPositive`, `NsmSuites.MonitorNotifyRecoveryNegative` |

<details><summary>Cases and errors per entry</summary>

- `NSMv1:SM_NULL`
  - server cases: `Compliance-NSMv1.NullReturnsEmptySuccess`
  - XDR cases: `Compliance-NSMv1.VoidProceduresRoundTrip`
- `NSMv1:SM_STAT`
  - server cases: `Compliance-NSMv1.StatSucceedsWithPositiveState`, `Compliance-NSMv1.StatReportsLocalStateAfterNotify`, `Compliance-NSMv1.StateIsOddAfterRecovery`
  - XDR cases: `Compliance-NSMv1.StatRoundTrip`
  - errors: `STAT_FAIL`, `GARBAGE_ARGS` (tested)
- `NSMv1:SM_MON`
  - server cases: `Compliance-NSMv1.MonitorRegistersAndReturnsLocalState`
  - XDR cases: `Compliance-NSMv1.MonitorRoundTrip`
  - errors: `STAT_FAIL`, `GARBAGE_ARGS` (tested)
- `NSMv1:SM_UNMON`
  - server cases: `Compliance-NSMv1.UnmonitorReturnsLocalState`
  - XDR cases: `Compliance-NSMv1.UnmonitorRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
- `NSMv1:SM_UNMON_ALL`
  - server cases: `Compliance-NSMv1.UnmonitorAllReturnsLocalState`
  - XDR cases: `Compliance-NSMv1.UnmonitorRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)
- `NSMv1:SM_SIMU_CRASH`
  - server cases: `Compliance-NSMv1.SimulatedCrashChangesState`, `Compliance-NSMv1.StateIsOddAfterRecovery`
  - XDR cases: `Compliance-NSMv1.VoidProceduresRoundTrip`
- `NSMv1:SM_NOTIFY`
  - server cases: `Compliance-NSMv1.NotifyIsAcceptedWithVoid`, `Compliance-NSMv1.StatReportsLocalStateAfterNotify`
  - XDR cases: `Compliance-NSMv1.NotifyRoundTrip`
  - errors: `GARBAGE_ARGS` (tested)

</details>

## NFS version 4.0 (RFC 7530, RFC 7531)

Suite `Compliance-NFSv4-0`.
Conformance runs: `Compliance-NFSv4-0.PynfsNfs40AllAgainstOpenNfs`, `Compliance-NFSv4-0.Cthon04AgainstOpenNfs`, `Compliance-NFSv4-0.NfstestPosixAgainstOpenNfs`, `Compliance-NFSv4-0.PynfsNfs40DelegationsAgainstOpenNfs`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 7530 15.1 | yes | - | 1/0/1 | 0/0 | - |
| `COMPOUND` | 1 | procedure | REQ | RFC 7530 15.2 | yes | yes | 5/1/1 | 1/2 | `NfsV40Suites.CompoundErrorShortCircuit` |
| `ACCESS` | 3 | operation | REQ | RFC 7530 16.1 | yes | yes | 2/1/1 | 1/12 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `NfsV40Suites.CompoundReadOnlyOperationsNegative`, `ClientV40Suites.GroupedApisPositive` |
| `CLOSE` | 4 | operation | REQ | RFC 7530 16.2 | yes | yes | 6/1/1 | 5/19 | `NfsV40Suites.OpenCloseReopen`, `NfsV40Suites.OpenCloseReopenNegative`, `NfsV40SeqidSuites.CloseLocksHeldAdvancesOpenOwnerSeqid`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `COMMIT` | 5 | operation | REQ | RFC 7530 16.3 | yes | yes | 2/1/1 | 2/15 | `NfsV40Suites.CompoundWriteAndCommitPositive`, `NfsV40Suites.CompoundWriteAndCommitNegative`, `ClientV40Suites.GroupedWriteApisPositive` |
| `CREATE` | 6 | operation | REQ | RFC 7530 16.4 | yes | yes | 6/1/1 | 8/24 | `NfsV40Suites.CompoundNamespaceAndMutationOperationsPositive`, `NfsV40Suites.CompoundNamespaceAndMutationOperationsNegative`, `ClientV40Suites.GroupedMutationApisPositive` |
| `DELEGPURGE` | 7 | operation | OPT | RFC 7530 16.5 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/7 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `DELEGRETURN` | 8 | operation | REQ | RFC 7530 16.6 | yes | yes | 4/1/1 | 2/15 | `NfsV40Suites.DelegationRecallRoundTripPositive`, `NfsV40Suites.DelegationRecallRoundTripNegative`, `ClientV40Suites.GroupedDelegationApisPositive`, `Compliance-NFSv4-0.Callback.RecallOnOpen` |
| `GETATTR` | 9 | operation | REQ | RFC 7530 16.7 | yes | yes | 5/1/1 | 2/13 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `NfsV40Suites.CompoundReadOnlyOperationsNegative`, `ClientV40Suites.GroupedApisPositive` |
| `GETFH` | 10 | operation | REQ | RFC 7530 16.8 | yes | yes | 3/1/1 | 1/7 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `LINK` | 11 | operation | REQ | RFC 7530 16.9 | yes | yes | 4/1/1 | 5/27 | `NfsV40Suites.CompoundNamespaceAndMutationOperationsPositive`, `ClientV40Suites.GroupedMutationApisPositive` |
| `LOCK` | 12 | operation | REQ | RFC 7530 16.10 | yes | yes | 11/1/1 | 8/30 | `NfsV40Suites.CompoundLockOperationsPositive`, `NfsV40Suites.CompoundLockOperationsNegative`, `NfsV40Suites.LockConflictAndUnlock`, `NfsV40SeqidSuites.LockDeniedAdvancesSeqids`, `ClientV40Suites.GroupedLockApisPositive` |
| `LOCKT` | 13 | operation | REQ | RFC 7530 16.11 | yes | yes | 3/1/1 | 6/19 | `NfsV40Suites.CompoundLockOperationsPositive`, `NfsV40Suites.LockConflictAndUnlock`, `ClientV40Suites.GroupedLockApisPositive` |
| `LOCKU` | 14 | operation | REQ | RFC 7530 16.12 | yes | yes | 5/1/1 | 5/22 | `NfsV40Suites.CompoundLockOperationsPositive`, `NfsV40Suites.LockConflictAndUnlock`, `NfsV40SeqidSuites.UnlockErrorAdvancesLockOwnerSeqid`, `ClientV40Suites.GroupedLockApisPositive` |
| `LOOKUP` | 15 | operation | REQ | RFC 7530 16.13 | yes | yes | 4/1/1 | 9/19 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `NfsV40Suites.CompoundReadOnlyOperationsNegative`, `ClientV40Suites.GroupedApisPositive` |
| `LOOKUPP` | 16 | operation | REQ | RFC 7530 16.14 | yes | yes | 2/1/1 | 3/14 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `NVERIFY` | 17 | operation | REQ | RFC 7530 16.15 | yes | - | 1/0/1 | 3/15 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `OPEN` | 18 | operation | REQ | RFC 7530 16.16 | yes | yes | 21/1/1 | 18/40 | `NfsV40Suites.OpenCloseReopen`, `NfsV40Suites.OpenCloseReopenNegative`, `NfsV40SeqidSuites.OpenErrorAdvancesOpenOwnerSeqid`, `NfsV40SeqidSuites.OpenReportsPosixLockType`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `OPENATTR` | 19 | operation | OPT | RFC 7530 16.17 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 2/16 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `OPEN_CONFIRM` | 20 | operation | REQ | RFC 7530 16.18 | yes | yes | 5/1/1 | 4/17 | `NfsV40Suites.CompoundStatefulOperationsPositive`, `NfsV40Suites.CompoundStatefulOperationsNegative`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `OPEN_DOWNGRADE` | 21 | operation | REQ | RFC 7530 16.19 | yes | yes | 5/1/1 | 5/19 | `NfsV40Suites.CompoundStatefulOperationsPositive`, `NfsV40SeqidSuites.DowngradeInvalAdvancesOpenOwnerSeqid`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `PUTFH` | 22 | operation | REQ | RFC 7530 16.20 | yes | yes | 5/1/1 | 3/8 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `PUTPUBFH` | 23 | operation | REQ | RFC 7530 16.21 | yes | - | 1/0/1 | 0/3 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `PUTROOTFH` | 24 | operation | REQ | RFC 7530 16.22 | yes | yes | 2/1/1 | 0/3 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `READ` | 25 | operation | REQ | RFC 7530 16.23 | yes | yes | 8/1/1 | 8/23 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `NfsV40Suites.CompoundReadOnlyOperationsNegative`, `ClientV40Suites.GroupedApisPositive` |
| `READDIR` | 26 | operation | REQ | RFC 7530 16.24 | yes | yes | 3/1/1 | 6/16 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `NfsSeamSuites.ReadDirectoryV40ReservedCookies`, `NfsSeamSuites.ReadDirectoryV40TooSmall`, `ClientV40Suites.GroupedApisPositive` |
| `READLINK` | 27 | operation | REQ | RFC 7530 16.25 | yes | yes | 1/1/1 | 2/13 | `NfsV40Suites.CompoundReadOnlyOperationsPositive`, `ClientV40Suites.GroupedApisPositive` |
| `REMOVE` | 28 | operation | REQ | RFC 7530 16.26 | yes | yes | 7/1/1 | 7/21 | `NfsV40Suites.CompoundNamespaceAndMutationOperationsPositive`, `NfsV40Suites.CompoundNamespaceAndMutationOperationsNegative`, `ClientV40Suites.GroupedMutationApisPositive` |
| `RENAME` | 29 | operation | REQ | RFC 7530 16.27 | yes | yes | 4/1/1 | 7/26 | `NfsV40Suites.CompoundNamespaceAndMutationOperationsPositive`, `NfsV40Suites.CompoundNamespaceAndMutationOperationsNegative`, `ClientV40Suites.GroupedMutationApisPositive` |
| `RENEW` | 30 | operation | REQ | RFC 7530 16.28 | yes | yes | 5/1/1 | 3/8 | `NfsV40Suites.LeaseExpiryRecovery`, `NfsV40Suites.LeaseExpiryRecoveryNegative`, `ClientV40Suites.GroupedLeaseExpiryRecoveryPositive` |
| `RESTOREFH` | 31 | operation | REQ | RFC 7530 16.29 | yes | yes | 1/1/1 | 1/8 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `SAVEFH` | 32 | operation | REQ | RFC 7530 16.30 | yes | yes | 1/1/1 | 1/7 | `NfsV40Suites.CompoundCurrentAndSavedFileHandleFlow` |
| `SECINFO` | 33 | operation | REQ | RFC 7530 16.31 | yes | yes | 1/1/1 | 4/16 | `NfsV40Suites.CompoundSecurityInfoAndIdentityAttributesPositive`, `NfsV40Suites.CompoundSecurityInfoAndIdentityAttributesNegative`, `ClientV40Suites.GroupedSecurityAndIdentityApisPositive` |
| `SETATTR` | 34 | operation | REQ | RFC 7530 16.32 | yes | yes | 8/1/1 | 9/30 | `NfsV40Suites.CompoundSecurityInfoAndIdentityAttributesPositive`, `NfsV40Suites.AclGetSetRoundTripPositive`, `ClientV40Suites.GroupedAclApisPositive` |
| `SETCLIENTID` | 35 | operation | REQ | RFC 7530 16.33 | yes | yes | 4/1/1 | 1/6 | `NfsV40Suites.CompoundStatefulOperationsPositive`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `SETCLIENTID_CONFIRM` | 36 | operation | REQ | RFC 7530 16.34 | yes | yes | 3/1/1 | 1/6 | `NfsV40Suites.CompoundStatefulOperationsPositive`, `ClientV40Suites.GroupedStatefulApisPositive` |
| `VERIFY` | 37 | operation | REQ | RFC 7530 16.35 | yes | - | 1/0/1 | 3/16 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `WRITE` | 38 | operation | REQ | RFC 7530 16.36 | yes | yes | 6/1/1 | 7/28 | `NfsV40Suites.CompoundWriteAndCommitPositive`, `NfsV40Suites.CompoundWriteAndCommitNegative`, `ClientV40Suites.GroupedWriteApisPositive` |
| `RELEASE_LOCKOWNER` | 39 | operation | REQ | RFC 7530 16.37 | yes | - | 3/0/1 | 2/7 | `NfsV40Suites.CompoundAdditionalCoreOperationsPositiveAndNegative` |
| `ILLEGAL` | 10044 | operation | REQ | RFC 7530 16.38 | yes | - | 2/0/1 | 1/2 | `NfsV40Suites.CompoundErrorShortCircuit` |
| `CB_NULL` | 0 | callback procedure | OPT | RFC 7530 17.1 | yes | - | 2/0/1 | 0/0 | `Compliance-NFSv4-0.Callback.ProbeBeforeGrant` |
| `CB_COMPOUND` | 1 | callback procedure | OPT | RFC 7530 17.2 | yes | - | 2/0/1 | 0/2 | `Compliance-NFSv4-0.Callback.RecallOnOpen`, `Compliance-NFSv4-0.Callback.CbGetattr` |
| `CB_GETATTR` | 3 | callback operation | OPT | RFC 7530 18.1 | yes | - | 2/0/1 | 0/5 | `Compliance-NFSv4-0.Callback.CbGetattr` |
| `CB_RECALL` | 4 | callback operation | OPT | RFC 7530 18.2 | yes | - | 5/0/1 | 0/5 | `Compliance-NFSv4-0.Callback.RecallOnOpen`, `Compliance-NFSv4-0.Callback.RecallOnOperations`, `Compliance-NFSv4-0.Callback.Revocation`, `Compliance-NFSv4-0.Callback.RenewCbPathDown`, `Compliance-NFSv4-0.Callback.ExternalRecall` |
| `CB_ILLEGAL` | 10044 | callback operation | OPT | RFC 7530 18.3 | - | - | 1/0/1 | 0/2 | - |

<details><summary>Cases and errors per entry</summary>

- `NFSv4.0:NULL`
  - server cases: `Compliance-NFSv4-0.NullProcedure`
  - XDR cases: `Compliance-NFSv4-0.Xdr.NULL`
- `NFSv4.0:COMPOUND`
  - server cases: `Compliance-NFSv4-0.CompoundEchoesTagAndStopsAtFirstError`, `Compliance-NFSv4-0.CompoundEmptyIsOk`, `Compliance-NFSv4-0.CompoundMinorVersionMismatch`, `Compliance-NFSv4-0.UndefinedOperationIsOpIllegal`, `Compliance-NFSv4-0.UndecodableArgumentsAreBadXdr`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.COMPOUND`
  - errors: `NFS4ERR_MINOR_VERS_MISMATCH` (tested), `NFS4ERR_RESOURCE`
- `NFSv4.0:ACCESS`
  - server cases: `Compliance-NFSv4-0.AccessPositiveAndErrors`, `Compliance-NFSv4-0.AccessBitsPerType`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.ACCESS`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:CLOSE`
  - server cases: `Compliance-NFSv4-0.SetClientIdNewVerifier`, `Compliance-NFSv4-0.SeqidErrorsAndReplays`, `Compliance-NFSv4-0.StateOperationsNeedFileHandle`, `Compliance-NFSv4-0.ClosePositiveAndErrors`, `Compliance-NFSv4-0.OldStateIdAdvancesSeqid`, `Compliance-NFSv4-0.OpenUpgradeThenDowngradeAndClose`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CLOSE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKS_HELD` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
- `NFSv4.0:COMMIT`
  - server cases: `Compliance-NFSv4-0.WritePositive`, `Compliance-NFSv4-0.CommitErrors`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.COMMIT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`
- `NFSv4.0:CREATE`
  - server cases: `Compliance-NFSv4-0.CreatePositive`, `Compliance-NFSv4-0.CreateErrors`, `Compliance-NFSv4-0.CreateAttributes`, `Compliance-NFSv4-0.CreateSpecialFiles`, `Compliance-NFSv4-0.CreateDeviceWithoutPrivilege`, `Compliance-NFSv4-0.DuplicateRequestCache`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CREATE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP` (tested), `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADTYPE` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_PERM`, `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:DELEGPURGE`
  - server cases: `Compliance-NFSv4-0.DelegPurgeDeclined`
  - XDR cases: `Compliance-NFSv4-0.Xdr.DELEGPURGE`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID`
  - notes: Declined: RFC 7530 16.5.4 lets a server support neither DELEGPURGE nor CLAIM_DELEGATE_PREV; OpenNFS supports neither and answers NFS4ERR_NOTSUPP.
- `NFSv4.0:DELEGRETURN`
  - server cases: `Compliance-NFSv4-0.DelegReturnPositive`, `Compliance-NFSv4-0.DelegReturnErrors`, `Compliance-NFSv4-0.Callback.RecallOnOpen`, `Compliance-NFSv4-0.Callback.Revocation`
  - client cases: `Compliance-NFSv4-0.ClientDelegationAndSetAttr`
  - XDR cases: `Compliance-NFSv4-0.Xdr.DELEGRETURN`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
- `NFSv4.0:GETATTR`
  - server cases: `Compliance-NFSv4-0.GetAttrRequiredAttributes`, `Compliance-NFSv4-0.GetAttrOmitsUnsupported`, `Compliance-NFSv4-0.GetAttrErrors`, `Compliance-NFSv4-0.GetAttrWriteOnlyIsInval`, `Compliance-NFSv4-0.Callback.CbGetattr`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.GETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:GETFH`
  - server cases: `Compliance-NFSv4-0.CompoundEchoesTagAndStopsAtFirstError`, `Compliance-NFSv4-0.PutRootFhAndGetFh`, `Compliance-NFSv4-0.GetFhWithoutFileHandle`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.GETFH`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:LINK`
  - server cases: `Compliance-NFSv4-0.LinkPositive`, `Compliance-NFSv4-0.LinkSharesFileIdAndNumLinks`, `Compliance-NFSv4-0.LinkErrors`, `Compliance-NFSv4-0.LinkSymbolicLink`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_WRONGSEC`, `NFS4ERR_XDEV`
- `NFSv4.0:LOCK`
  - server cases: `Compliance-NFSv4-0.LockPositive`, `Compliance-NFSv4-0.LockDenied`, `Compliance-NFSv4-0.LockOpenModeAndOldStateId`, `Compliance-NFSv4-0.LockErrors`, `Compliance-NFSv4-0.ReadLockNeedsReadOpen`, `Compliance-NFSv4-0.OwnerLocksMerge`, `Compliance-NFSv4-0.LockStateIdSurvivesFullUnlock`, `Compliance-NFSv4-0.UnlockedRangeIsFreeForOthers`, `Compliance-NFSv4-0.LocksFollowRenamedFile`, `Compliance-NFSv4-0.ReleasedLockOwnerStartsAgain`, `Compliance-NFSv4-0.GracePeriod`
  - client cases: `Compliance-NFSv4-0.ClientLocks`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LOCK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DEADLOCK`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE` (tested), `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCK_NOTSUPP`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE` (tested), `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_CLIENTID`, `NFS4ERR_STALE_STATEID`
  - notes: Byte-range locks are arbitrated by the state store; a host that implements INfsLocking is called as well.
- `NFSv4.0:LOCKT`
  - server cases: `Compliance-NFSv4-0.LockTestPositiveAndErrors`, `Compliance-NFSv4-0.OwnerLocksMerge`, `Compliance-NFSv4-0.GracePeriod`
  - client cases: `Compliance-NFSv4-0.ClientLocks`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LOCKT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE` (tested), `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_CLIENTID` (tested)
- `NFSv4.0:LOCKU`
  - server cases: `Compliance-NFSv4-0.LockOpenModeAndOldStateId`, `Compliance-NFSv4-0.UnlockPositiveAndErrors`, `Compliance-NFSv4-0.LockStateIdSurvivesFullUnlock`, `Compliance-NFSv4-0.UnlockedRangeIsFreeForOthers`, `Compliance-NFSv4-0.LocksFollowRenamedFile`
  - client cases: `Compliance-NFSv4-0.ClientLocks`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LOCKU`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
- `NFSv4.0:LOOKUP`
  - server cases: `Compliance-NFSv4-0.UndecodableArgumentsAreBadXdr`, `Compliance-NFSv4-0.LookupPositive`, `Compliance-NFSv4-0.LookupErrors`, `Compliance-NFSv4-0.LookupUnsearchableDirectory`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LOOKUP`
  - errors: `NFS4ERR_ACCESS` (tested), `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK` (tested), `NFS4ERR_WRONGSEC`
- `NFSv4.0:LOOKUPP`
  - server cases: `Compliance-NFSv4-0.LookupParent`, `Compliance-NFSv4-0.LookupParentFromRemovedOpenFileIsNotDir`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.LOOKUPP`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_WRONGSEC`
- `NFSv4.0:NVERIFY`
  - server cases: `Compliance-NFSv4-0.NVerifyPositiveAndErrors`
  - XDR cases: `Compliance-NFSv4-0.Xdr.NVERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_SAME` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:OPEN`
  - server cases: `Compliance-NFSv4-0.OpenUncheckedRecreateIgnoresAttributes`, `Compliance-NFSv4-0.CreateSpecialFiles`, `Compliance-NFSv4-0.SeqidErrorsAndReplays`, `Compliance-NFSv4-0.OpenCreatePositive`, `Compliance-NFSv4-0.OpenExistingAndGuarded`, `Compliance-NFSv4-0.OpenErrors`, `Compliance-NFSv4-0.OpenShareDenied`, `Compliance-NFSv4-0.OpenSeqidRules`, `Compliance-NFSv4-0.SameOwnerShareConflict`, `Compliance-NFSv4-0.GuardedRecreateIsExist`, `Compliance-NFSv4-0.OpenUpgradeKeepsStateId`, `Compliance-NFSv4-0.OpenUpgradeOldStateId`, `Compliance-NFSv4-0.DelegReturnPositive`, `Compliance-NFSv4-0.GracePeriod`, `Compliance-NFSv4-0.Callback.ProbeBeforeGrant`, `Compliance-NFSv4-0.Callback.RecallOnOpen`, `Compliance-NFSv4-0.Callback.Revocation`, `Compliance-NFSv4-0.Callback.ClaimDelegateCur`, `Compliance-NFSv4-0.Callback.ReclaimDelegation`, `Compliance-NFSv4-0.OpenOrderedBeforeConcurrentRemoveKeepsFile`, `Compliance-NFSv4-0.RemoveOrderedBeforeConcurrentOpenGivesNoent`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.OPEN`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE` (tested), `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NO_GRACE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_PERM`, `NFS4ERR_RECLAIM_BAD` (tested), `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_SHARE_DENIED` (tested), `NFS4ERR_STALE`, `NFS4ERR_STALE_CLIENTID` (tested), `NFS4ERR_SYMLINK` (tested), `NFS4ERR_WRONGSEC`
- `NFSv4.0:OPENATTR`
  - server cases: `Compliance-NFSv4-0.OpenAttrDeclined`
  - XDR cases: `Compliance-NFSv4-0.Xdr.OPENATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
  - notes: Declined: named attributes are not supported; RFC 7530 16.17.5 requires NFS4ERR_NOTSUPP.
- `NFSv4.0:OPEN_CONFIRM`
  - server cases: `Compliance-NFSv4-0.SeqidErrorsAndReplays`, `Compliance-NFSv4-0.OpenCreatePositive`, `Compliance-NFSv4-0.OpenConfirmErrors`, `Compliance-NFSv4-0.OpenConfirmIsDir`, `Compliance-NFSv4-0.StateOperationsNeedFileHandle`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.OPEN_CONFIRM`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
- `NFSv4.0:OPEN_DOWNGRADE`
  - server cases: `Compliance-NFSv4-0.OpenDowngradePositiveAndErrors`, `Compliance-NFSv4-0.OpenDowngradeOldStateId`, `Compliance-NFSv4-0.StateOperationsNeedFileHandle`, `Compliance-NFSv4-0.DowngradeToOpensInEffect`, `Compliance-NFSv4-0.OpenUpgradeThenDowngradeAndClose`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.OPEN_DOWNGRADE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_SEQID` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKS_HELD`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
- `NFSv4.0:PUTFH`
  - server cases: `Compliance-NFSv4-0.UndecodableArgumentsAreBadXdr`, `Compliance-NFSv4-0.PutRootFhAndGetFh`, `Compliance-NFSv4-0.PutFhBadAndStaleHandles`, `Compliance-NFSv4-0.PutFhMalformedHandle`, `Compliance-NFSv4-0.LookupParentFromRemovedOpenFileIsNotDir`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.PUTFH`
  - errors: `NFS4ERR_BADHANDLE` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE` (tested), `NFS4ERR_WRONGSEC`
- `NFSv4.0:PUTPUBFH`
  - server cases: `Compliance-NFSv4-0.PutPubFh`
  - XDR cases: `Compliance-NFSv4-0.Xdr.PUTPUBFH`
  - errors: `NFS4ERR_DELAY`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_WRONGSEC`
  - notes: The public filehandle is the pseudo-root (RFC 7530 16.21.4 allows the root as the public filehandle).
- `NFSv4.0:PUTROOTFH`
  - server cases: `Compliance-NFSv4-0.CompoundEchoesTagAndStopsAtFirstError`, `Compliance-NFSv4-0.PutRootFhAndGetFh`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.PUTROOTFH`
  - errors: `NFS4ERR_DELAY`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_WRONGSEC`
- `NFSv4.0:READ`
  - server cases: `Compliance-NFSv4-0.CreateSpecialFiles`, `Compliance-NFSv4-0.ReadPositive`, `Compliance-NFSv4-0.ReadErrors`, `Compliance-NFSv4-0.ReadUnknownStateId`, `Compliance-NFSv4-0.LeaseExpiry`, `Compliance-NFSv4-0.SpecialStateIdsAgainstDeny`, `Compliance-NFSv4-0.OpenUpgradeOldStateId`, `Compliance-NFSv4-0.Callback.RecallOnOperations`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.READ`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKED` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_OPENMODE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`, `NFS4ERR_SYMLINK`
- `NFSv4.0:READDIR`
  - server cases: `Compliance-NFSv4-0.ReadDirPositive`, `Compliance-NFSv4-0.ReadDirErrors`, `Compliance-NFSv4-0.ReadDirWriteOnlyAndEmptyMaxcount`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.READDIR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BAD_COOKIE` (tested), `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOT_SAME` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOOSMALL` (tested)
- `NFSv4.0:READLINK`
  - server cases: `Compliance-NFSv4-0.ReadLinkPositiveAndErrors`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.READLINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADHANDLE`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:REMOVE`
  - server cases: `Compliance-NFSv4-0.RemovePositive`, `Compliance-NFSv4-0.RemoveErrors`, `Compliance-NFSv4-0.CreateSpecialFiles`, `Compliance-NFSv4-0.Callback.RecallOnOperations`, `Compliance-NFSv4-0.LookupParentFromRemovedOpenFileIsNotDir`, `Compliance-NFSv4-0.OpenOrderedBeforeConcurrentRemoveKeepsFile`, `Compliance-NFSv4-0.RemoveOrderedBeforeConcurrentOpenGivesNoent`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.REMOVE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTEMPTY` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:RENAME`
  - server cases: `Compliance-NFSv4-0.RenamePositive`, `Compliance-NFSv4-0.RenameErrors`, `Compliance-NFSv4-0.LocksFollowRenamedFile`, `Compliance-NFSv4-0.Callback.RecallOnOperations`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.RENAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTEMPTY`, `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_WRONGSEC`, `NFS4ERR_XDEV`
- `NFSv4.0:RENEW`
  - server cases: `Compliance-NFSv4-0.RenewPositiveAndErrors`, `Compliance-NFSv4-0.LeaseExpiry`, `Compliance-NFSv4-0.RenewKeepsLease`, `Compliance-NFSv4-0.SetClientIdNewVerifier`, `Compliance-NFSv4-0.Callback.RenewCbPathDown`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.RENEW`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_CB_PATH_DOWN` (tested), `NFS4ERR_EXPIRED` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested)
- `NFSv4.0:RESTOREFH`
  - server cases: `Compliance-NFSv4-0.SaveFhRestoreFh`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.RESTOREFH`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_RESOURCE`, `NFS4ERR_RESTOREFH` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_WRONGSEC`
- `NFSv4.0:SAVEFH`
  - server cases: `Compliance-NFSv4-0.SaveFhRestoreFh`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.SAVEFH`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:SECINFO`
  - server cases: `Compliance-NFSv4-0.SecInfoPositiveAndErrors`
  - client cases: `Compliance-NFSv4-0.ClientNamespace`
  - XDR cases: `Compliance-NFSv4-0.Xdr.SECINFO`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:SETATTR`
  - server cases: `Compliance-NFSv4-0.SetAttrPositive`, `Compliance-NFSv4-0.SetAttrErrors`, `Compliance-NFSv4-0.SetAttrReadOnlyIsInval`, `Compliance-NFSv4-0.SetAttrModeChangesChange`, `Compliance-NFSv4-0.ReadUnknownStateId`, `Compliance-NFSv4-0.SpecialStateIdsAgainstDeny`, `Compliance-NFSv4-0.OpenStateIdModes`, `Compliance-NFSv4-0.Callback.RecallOnOperations`
  - client cases: `Compliance-NFSv4-0.ClientDelegationAndSetAttr`
  - XDR cases: `Compliance-NFSv4-0.Xdr.SETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP` (tested), `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADOWNER`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKED` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE` (tested), `NFS4ERR_PERM`, `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`
  - notes: The client sets ACLs, owner and group through typed APIs; other attributes only through raw COMPOUNDs.
- `NFSv4.0:SETCLIENTID`
  - server cases: `Compliance-NFSv4-0.SetClientIdAndConfirm`, `Compliance-NFSv4-0.SetClientIdInUse`, `Compliance-NFSv4-0.SetClientIdNewVerifier`, `Compliance-NFSv4-0.SetClientIdOtherPrincipalWithoutState`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.SETCLIENTID`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_CLID_INUSE` (tested), `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`
- `NFSv4.0:SETCLIENTID_CONFIRM`
  - server cases: `Compliance-NFSv4-0.SetClientIdAndConfirm`, `Compliance-NFSv4-0.SetClientIdConfirmErrors`, `Compliance-NFSv4-0.SetClientIdNewVerifier`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.SETCLIENTID_CONFIRM`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_CLID_INUSE`, `NFS4ERR_DELAY`, `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested)
- `NFSv4.0:VERIFY`
  - server cases: `Compliance-NFSv4-0.VerifyPositiveAndErrors`
  - XDR cases: `Compliance-NFSv4-0.Xdr.VERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOT_SAME` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`
- `NFSv4.0:WRITE`
  - server cases: `Compliance-NFSv4-0.WritePositive`, `Compliance-NFSv4-0.WriteAnonymousStateId`, `Compliance-NFSv4-0.WriteErrors`, `Compliance-NFSv4-0.SpecialStateIdsAgainstDeny`, `Compliance-NFSv4-0.OpenStateIdModes`, `Compliance-NFSv4-0.Callback.RecallOnOperations`
  - client cases: `Compliance-NFSv4-0.ClientSessionAndFileIo`
  - XDR cases: `Compliance-NFSv4-0.Xdr.WRITE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKED` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NXIO`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_STALE_STATEID`, `NFS4ERR_SYMLINK`
- `NFSv4.0:RELEASE_LOCKOWNER`
  - server cases: `Compliance-NFSv4-0.ReleaseLockOwner`, `Compliance-NFSv4-0.UnlockedRangeIsFreeForOthers`, `Compliance-NFSv4-0.ReleasedLockOwnerStartsAgain`
  - XDR cases: `Compliance-NFSv4-0.Xdr.RELEASE_LOCKOWNER`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_EXPIRED`, `NFS4ERR_LEASE_MOVED`, `NFS4ERR_LOCKS_HELD` (tested), `NFS4ERR_RESOURCE`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested)
- `NFSv4.0:ILLEGAL`
  - server cases: `Compliance-NFSv4-0.UndefinedOperationIsOpIllegal`, `Compliance-NFSv4-0.IllegalOperationIsOpIllegal`
  - XDR cases: `Compliance-NFSv4-0.Xdr.ILLEGAL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL` (tested)
- `NFSv4.0:CB_NULL`
  - server cases: `Compliance-NFSv4-0.NoCallbackPathNeeded`, `Compliance-NFSv4-0.Callback.ProbeBeforeGrant`
  - XDR cases: `Compliance-NFSv4-0.Xdr.NULL`
  - notes: With delegations enabled (NfsDelegationSettings.Enabled), the server probes the SETCLIENTID callback path with CB_NULL and grants delegations only once it answered (RFC 7530 10.2). OpenNFS.Client registers no callback program.
- `NFSv4.0:CB_COMPOUND`
  - server cases: `Compliance-NFSv4-0.NoCallbackPathNeeded`, `Compliance-NFSv4-0.Callback.RecallOnOpen`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CB_COMPOUND`
  - errors: `NFS4ERR_MINOR_VERS_MISMATCH`, `NFS4ERR_RESOURCE`
  - notes: Sent with minor version 0 and the SETCLIENTID callback_ident (RFC 7530 17.2, 16.33.4) over a connection to the client's callback address. OpenNFS.Client registers no callback program.
- `NFSv4.0:CB_GETATTR`
  - server cases: `Compliance-NFSv4-0.NoCallbackPathNeeded`, `Compliance-NFSv4-0.Callback.CbGetattr`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CB_COMPOUND`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_SERVERFAULT`
  - notes: Sent for GETATTR of size or change by another client while a write delegation is held; the reply is applied as RFC 7530 10.4.3 describes. OpenNFS.Client registers no callback program.
- `NFSv4.0:CB_RECALL`
  - server cases: `Compliance-NFSv4-0.NoCallbackPathNeeded`, `Compliance-NFSv4-0.Callback.RecallOnOpen`, `Compliance-NFSv4-0.Callback.RecallOnOperations`, `Compliance-NFSv4-0.Callback.RenewCbPathDown`, `Compliance-NFSv4-0.Callback.ExternalRecall`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CB_COMPOUND`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_SERVERFAULT`
  - notes: Sent on a conflicting OPEN, WRITE, SETATTR, REMOVE, RENAME or LINK from another client, on OpenNfsServer.RecallDelegationsAsync, and on recall requests from other instances through the state store (RFC 7530 10.4.4). OpenNFS.Client registers no callback program.
- `NFSv4.0:CB_ILLEGAL`
  - server cases: `Compliance-NFSv4-0.NoCallbackPathNeeded`
  - XDR cases: `Compliance-NFSv4-0.Xdr.CB_COMPOUND`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL`
  - notes: CB_ILLEGAL is the client's answer to an unknown callback operation; the server never sends it, and OpenNFS.Client registers no callback program.

</details>

## NFS version 4.1 (RFC 8881, RFC 5662)

Suite `Compliance-NFSv4-1`.
Conformance runs: `Compliance-NFSv4-1.PynfsNfs41AllAgainstOpenNfs`, `Compliance-NFSv4-1.Cthon04AgainstOpenNfs`, `Compliance-NFSv4-1.Cthon04AgainstKnfsdHarnessSelfCheck`, `Compliance-NFSv4-1.NfstestPosixAgainstOpenNfs`, `Compliance-NFSv4-1.NfstestLockAgainstOpenNfs`, `Compliance-NFSv4-1.NfstestDelegationAgainstOpenNfs`, `Compliance-NFSv4-1.NfstestPosixAgainstKnfsdHarnessSelfCheck`, `Compliance-NFSv4-1.PynfsNfs41DelegationsAgainstOpenNfs`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 8881 16.1 | yes | - | 1/0/1 | 0/0 | - |
| `COMPOUND` | 1 | procedure | REQ | RFC 8881 16.2 | yes | yes | 1/1/1 | 5/5 | `NfsV41ServerSuites.Nfs41ServerMinorVersionMismatch`, `NfsV41ServerSuites.Nfs41ServerEmptyCompoundIsOk`, `NfsV41ServerSuites.Nfs41ServerOperationOutsideSessionIsOpNotInSession`, `NfsV41ServerSuites.Nfs41ServerSessionlessOperationMustBeOnlyOp` |
| `ACCESS` | 3 | operation | REQ | RFC 8881 18.1 | yes | - | 5/0/1 | 4/17 | `NfsV41ServerSuites.Nfs41FileAccess` |
| `CLOSE` | 4 | operation | REQ | RFC 8881 18.2 | yes | yes | 5/2/1 | 7/20 | `NfsV41ServerSuites.Nfs41StateOpenWriteReadClose`, `NfsV41ServerSuites.Nfs41StateCloseWithLocksHeld`, `NfsV41ServerSuites.Nfs41StateCurrentStateId` |
| `COMMIT` | 5 | operation | REQ | RFC 8881 18.3 | yes | - | 5/0/1 | 5/19 | - |
| `CREATE` | 6 | operation | REQ | RFC 8881 18.4 | yes | - | 7/0/1 | 10/31 | `NfsV41ServerSuites.Nfs41FileCreate` |
| `DELEGPURGE` | 7 | operation | OPT | RFC 8881 18.5 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/12 | `NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported` |
| `DELEGRETURN` | 8 | operation | OPT | RFC 8881 18.6 | yes | - | 9/0/1 | 6/22 | `NfsV41ServerSuites.Nfs41StateDelegReturnIsBadStateId` |
| `GETATTR` | 9 | operation | REQ | RFC 8881 18.7 | yes | yes | 6/2/1 | 4/19 | `NfsV41ServerSuites.Nfs41FileGetAttrBitmap` |
| `GETFH` | 10 | operation | REQ | RFC 8881 18.8 | yes | - | 3/0/1 | 2/5 | `NfsV41ServerSuites.Nfs41FileNoFileHandle` |
| `LINK` | 11 | operation | OPT | RFC 8881 18.9 | yes | - | 6/0/1 | 9/34 | `NfsV41ServerSuites.Nfs41FileLink` |
| `LOCK` | 12 | operation | REQ | RFC 8881 18.10 | yes | - | 5/0/1 | 7/35 | `NfsV41ServerSuites.Nfs41StateLocks` |
| `LOCKT` | 13 | operation | REQ | RFC 8881 18.11 | yes | - | 5/0/1 | 6/24 | `NfsV41ServerSuites.Nfs41StateLocks` |
| `LOCKU` | 14 | operation | REQ | RFC 8881 18.12 | yes | - | 5/0/1 | 6/23 | `NfsV41ServerSuites.Nfs41StateLocks` |
| `LOOKUP` | 15 | operation | REQ | RFC 8881 18.13 | yes | yes | 5/2/1 | 9/24 | `NfsV41ServerSuites.Nfs41FileLookupErrors` |
| `LOOKUPP` | 16 | operation | REQ | RFC 8881 18.14 | yes | - | 5/0/1 | 5/19 | `NfsV41ServerSuites.Nfs41FileLookupParent` |
| `NVERIFY` | 17 | operation | REQ | RFC 8881 18.15 | yes | - | 5/0/1 | 6/23 | - |
| `OPEN` | 18 | operation | REQ | RFC 8881 18.16 | yes | yes | 22/2/1 | 18/47 | `NfsV41ServerSuites.Nfs41StateOpenWriteReadClose`, `NfsV41ServerSuites.Nfs41StateOpenGuardedExisting`, `NfsV41ServerSuites.Nfs41StateOpenExclusive41Verifier`, `NfsV41ServerSuites.Nfs41StateOpenNoCreateMissing`, `NfsV41ServerSuites.Nfs41StateOpenWrongType`, `NfsV41ServerSuites.Nfs41StateOpenShareConflict`, `NfsV41ServerSuites.Nfs41StateOpenNoDelegation`, `NfsV41ServerSuites.Nfs41FileReadOnlyExport` |
| `OPENATTR` | 19 | operation | OPT | RFC 8881 18.17 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/23 | `NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported` |
| `OPEN_CONFIRM` | 20 | operation | MNI | RFC 8881 17 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | `NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported` |
| `OPEN_DOWNGRADE` | 21 | operation | REQ | RFC 8881 18.18 | yes | - | 5/0/1 | 7/21 | `NfsV41ServerSuites.Nfs41StateOpenDowngrade` |
| `PUTFH` | 22 | operation | REQ | RFC 8881 18.19 | yes | - | 6/0/1 | 5/14 | `NfsV41ServerSuites.Nfs41FilePutFhBadHandle` |
| `PUTPUBFH` | 23 | operation | REQ | RFC 8881 18.20 | yes | - | 3/0/1 | 2/10 | - |
| `PUTROOTFH` | 24 | operation | REQ | RFC 8881 18.21 | yes | yes | 3/2/1 | 2/10 | - |
| `READ` | 25 | operation | REQ | RFC 8881 18.22 | yes | yes | 8/2/1 | 12/30 | `NfsV41ServerSuites.Nfs41StateOpenWriteReadClose`, `NfsV41ServerSuites.Nfs41StateAnonymousAndBypassStateIds`, `NfsV41ServerSuites.Nfs41FileIoWrongType` |
| `READDIR` | 26 | operation | REQ | RFC 8881 18.23 | yes | yes | 5/2/1 | 7/21 | `NfsV41ServerSuites.Nfs41FileReadDirectory`, `NfsV41ServerSuites.Nfs41SeamPagedReadDirectoryLargeDirectory`, `NfsV41ServerSuites.Nfs41SeamReadDirectoryCookieRules` |
| `READLINK` | 27 | operation | OPT | RFC 8881 18.24 | yes | - | 4/0/1 | 5/17 | - |
| `REMOVE` | 28 | operation | REQ | RFC 8881 18.25 | yes | yes | 10/2/1 | 10/26 | `NfsV41ServerSuites.Nfs41FileRemove`, `NfsV41ServerSuites.Nfs41SeamUnlinkedOpenFileReadableUntilClose` |
| `RENAME` | 29 | operation | REQ | RFC 8881 18.26 | yes | - | 7/0/1 | 10/32 | `NfsV41ServerSuites.Nfs41FileRename`, `NfsV41ServerSuites.Nfs41SeamOpenStateSurvivesRenameOfFileAndParent` |
| `RENEW` | 30 | operation | MNI | RFC 8881 17 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | `NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported` |
| `RESTOREFH` | 31 | operation | REQ | RFC 8881 18.27 | yes | - | 4/0/1 | 3/13 | `NfsV41ServerSuites.Nfs41FileSaveRestore`, `NfsV41ServerSuites.Nfs41FileNoFileHandle` |
| `SAVEFH` | 32 | operation | REQ | RFC 8881 18.28 | yes | - | 4/0/1 | 3/12 | `NfsV41ServerSuites.Nfs41FileSaveRestore` |
| `SECINFO` | 33 | operation | REQ | RFC 8881 18.29 | yes | - | 5/0/1 | 7/21 | - |
| `SETATTR` | 34 | operation | REQ | RFC 8881 18.30 | yes | - | 6/0/1 | 9/35 | `NfsV41ServerSuites.Nfs41FileSetAttr` |
| `SETCLIENTID` | 35 | operation | MNI | RFC 8881 17 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | `NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported` |
| `SETCLIENTID_CONFIRM` | 36 | operation | MNI | RFC 8881 17 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | `NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported` |
| `VERIFY` | 37 | operation | REQ | RFC 8881 18.31 | yes | - | 5/0/1 | 6/23 | - |
| `WRITE` | 38 | operation | REQ | RFC 8881 18.32 | yes | yes | 8/2/1 | 10/34 | `NfsV41ServerSuites.Nfs41StateOpenWriteReadClose`, `NfsV41ServerSuites.Nfs41StateWriteWithReadOnlyOpen`, `NfsV41ServerSuites.Nfs41StateAnonymousAndBypassStateIds`, `NfsV41ServerSuites.Nfs41FileIoWrongType`, `NfsV41ServerSuites.Nfs41StateStateIdSequenceRules` |
| `RELEASE_LOCKOWNER` | 39 | operation | MNI | RFC 8881 17 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | `NfsV41ServerSuites.Nfs41ServerMinorVersionZeroOperationsNotSupported` |
| `BACKCHANNEL_CTL` | 40 | operation | REQ | RFC 8881 18.33 | yes | - | 4/0/1 | 4/11 | - |
| `BIND_CONN_TO_SESSION` | 41 | operation | REQ | RFC 8881 18.34 | yes | yes | 3/1/1 | 4/13 | `NfsV41ServerSuites.Nfs41ServerBindConnectionToSession` |
| `EXCHANGE_ID` | 42 | operation | REQ | RFC 8881 18.35 | yes | yes | 4/2/1 | 7/17 | `NfsV41ServerSuites.Nfs41ServerExchangeIdFlags`, `NfsV41ServerSuites.Nfs41ServerExchangeIdUndefinedFlagIsInval`, `NfsV41ServerSuites.Nfs41ServerExchangeIdUpdateUnknownOwnerIsNoent`, `NfsV41ServerSuites.Nfs41ServerExchangeIdNewVerifierReplacesClient`, `NfsV41ServerSuites.Nfs41ServerUnconfirmedClientExpires` |
| `CREATE_SESSION` | 43 | operation | REQ | RFC 8881 18.36 | yes | yes | 4/2/1 | 7/18 | `NfsV41ServerSuites.Nfs41ServerCreateSessionStaleClientId`, `NfsV41ServerSuites.Nfs41ServerCreateSessionReplayReturnsSameSession`, `NfsV41ServerSuites.Nfs41ServerCreateSessionMisorderedSequence` |
| `DESTROY_SESSION` | 44 | operation | REQ | RFC 8881 18.37 | yes | yes | 3/2/1 | 4/16 | `NfsV41ServerSuites.Nfs41ServerDestroySessionMustBeLast`, `NfsV41ServerSuites.Nfs41ServerDestroySessionThenBadSession` |
| `FREE_STATEID` | 45 | operation | REQ | RFC 8881 18.38 | yes | - | 5/0/1 | 5/14 | `NfsV41ServerSuites.Nfs41StateFreeStateId` |
| `GET_DIR_DELEGATION` | 46 | operation | OPT | RFC 8881 18.39 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/21 | - |
| `GETDEVICEINFO` | 47 | operation | OPT | RFC 8881 18.40 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/15 | - |
| `GETDEVICELIST` | 48 | operation | OPT | RFC 8881 18.41 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/18 | - |
| `LAYOUTCOMMIT` | 49 | operation | OPT | RFC 8881 18.42 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/33 | - |
| `LAYOUTGET` | 50 | operation | OPT | RFC 8881 18.43 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/35 | - |
| `LAYOUTRETURN` | 51 | operation | OPT | RFC 8881 18.44 | declined (NFS4ERR_NOTSUPP) | - | 4/0/1 | 4/27 | - |
| `SECINFO_NO_NAME` | 52 | operation | REC | RFC 8881 18.45, 13.12 | yes | - | 5/0/1 | 6/19 | `NfsV41ServerSuites.Nfs41ServerSecinfoNoName` |
| `SEQUENCE` | 53 | operation | REQ | RFC 8881 18.46 | yes | yes | 6/2/1 | 7/15 | `NfsV41ServerSuites.Nfs41ServerSequenceBadSession`, `NfsV41ServerSuites.Nfs41ServerSequenceBadSlot`, `NfsV41ServerSuites.Nfs41ServerSequenceMisordered`, `NfsV41ServerSuites.Nfs41ServerSequenceReplayReturnsCachedBytes`, `NfsV41ServerSuites.Nfs41ServerSequenceReplayUncached`, `NfsV41ServerSuites.Nfs41ServerSequenceNotFirstIsSequencePos`, `NfsV41ServerSuites.Nfs41ServerTooManyOperations`, `NfsV41ServerSuites.Nfs41ServerSequenceStatusFlagsClear`, `NfsV41ServerSuites.Nfs41ServerSequenceRenewsLease`, `NfsV41ServerSuites.Nfs41ServerLeaseExpiryRemovesClient` |
| `SET_SSV` | 54 | operation | REQ | RFC 8881 18.47 | yes | - | 4/0/1 | 4/11 | - |
| `TEST_STATEID` | 55 | operation | REQ | RFC 8881 18.48 | yes | - | 5/0/1 | 3/10 | `NfsV41ServerSuites.Nfs41StateTestStateId` |
| `WANT_DELEGATION` | 56 | operation | OPT | RFC 8881 18.49 | yes | - | 8/0/1 | 6/24 | `NfsV41ServerSuites.Nfs41ServerOptionalOperationsNotSupported` |
| `DESTROY_CLIENTID` | 57 | operation | REQ | RFC 8881 18.50 | yes | yes | 3/2/1 | 5/13 | `NfsV41ServerSuites.Nfs41ServerDestroyClientIdBusyThenStale` |
| `RECLAIM_COMPLETE` | 58 | operation | REQ | RFC 8881 18.51 | yes | yes | 6/2/1 | 5/18 | `NfsV41ServerSuites.Nfs41ServerOpenBeforeReclaimCompleteIsGrace`, `NfsV41ServerSuites.Nfs41ServerReclaimCompleteTwiceIsCompleteAlready`, `NfsV41ServerSuites.Nfs41ServerReclaimAfterRestart` |
| `ILLEGAL` | 10044 | operation | REQ | RFC 8881 18.52 | yes | - | 1/0/1 | 1/2 | `NfsV41ServerSuites.Nfs41ServerIllegalOpcodeIsOpIllegal` |
| `CB_NULL` | 0 | callback procedure | REQ | RFC 8881 20 | yes | yes | 1/1/1 | 0/0 | - |
| `CB_COMPOUND` | 1 | callback procedure | REQ | RFC 8881 20 | yes | yes | 1/1/1 | 2/2 | - |
| `CB_GETATTR` | 3 | callback operation | OPT | RFC 8881 20.1 | yes | yes | 1/1/1 | 0/11 | - |
| `CB_RECALL` | 4 | callback operation | OPT | RFC 8881 20.2 | yes | yes | 6/1/1 | 0/11 | - |
| `CB_LAYOUTRECALL` | 5 | callback operation | OPT | RFC 8881 20.3 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/16 | - |
| `CB_NOTIFY` | 6 | callback operation | OPT | RFC 8881 20.4 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/13 | - |
| `CB_PUSH_DELEG` | 7 | callback operation | OPT | RFC 8881 20.5 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/14 | - |
| `CB_RECALL_ANY` | 8 | callback operation | OPT | RFC 8881 20.6 | yes | yes | 1/1/1 | 0/9 | - |
| `CB_RECALLABLE_OBJ_AVAIL` | 9 | callback operation | OPT | RFC 8881 20.7 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/11 | - |
| `CB_RECALL_SLOT` | 10 | callback operation | REQ | RFC 8881 20.8 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 0/9 | - |
| `CB_SEQUENCE` | 11 | callback operation | OPT | RFC 8881 20.9 | yes | yes | 1/1/1 | 5/14 | - |
| `CB_WANTS_CANCELLED` | 12 | callback operation | OPT | RFC 8881 20.10 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/10 | - |
| `CB_NOTIFY_LOCK` | 13 | callback operation | OPT | RFC 8881 20.11 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/12 | - |
| `CB_NOTIFY_DEVICEID` | 14 | callback operation | OPT | RFC 8881 20.12 | - | declined (NFS4ERR_NOTSUPP) | 0/1/1 | 1/11 | - |
| `CB_ILLEGAL` | 10044 | callback operation | REQ | RFC 8881 20.13 | - | yes | 0/1/1 | 1/2 | - |

<details><summary>Cases and errors per entry</summary>

- `NFSv4.1:NULL`
  - server cases: `Compliance-NFSv4-1.Proc.NullReturnsVoid`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Proc.NULL`
  - notes: NFSPROC4_NULL. The client never sends NULL; RFC 8881 does not require a client to.
- `NFSv4.1:COMPOUND`
  - server cases: `Compliance-NFSv4-1.Proc.CompoundRules`
  - client cases: `Compliance-NFSv4-1.Client.Establish`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Proc.COMPOUND`
  - errors: `NFS4ERR_MINOR_VERS_MISMATCH` (tested), `NFS4ERR_OP_ILLEGAL` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_NOT_ONLY_OP` (tested)
  - notes: COMPOUND rules: minor version, empty COMPOUND, tag echo, first error ends the COMPOUND (RFC 8881 16.2.3).
- `NFSv4.1:ACCESS`
  - server cases: `Compliance-NFSv4-1.Op.ACCESS`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.ACCESS`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:CLOSE`
  - server cases: `Compliance-NFSv4-1.Op.CLOSE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.CLOSE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_LOCKS_HELD` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:COMMIT`
  - server cases: `Compliance-NFSv4-1.Op.COMMIT`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.COMMIT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:CREATE`
  - server cases: `Compliance-NFSv4-1.Op.CREATE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Op.CREATE.DeviceWithoutPrivilege`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.CREATE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADTYPE` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PERM`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`
- `NFSv4.1:DELEGPURGE`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.DELEGPURGE`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
  - notes: Declined: the server keeps no delegation state across restarts for CLAIM_DELEGATE_PREV, so DELEGPURGE is NFS4ERR_NOTSUPP (RFC 8881 18.5.3).
- `NFSv4.1:DELEGRETURN`
  - server cases: `Compliance-NFSv4-1.Op.DELEGRETURN`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.ReadGrantAndReturn`, `Compliance-NFSv4-1.Deleg.RecallOnOpen`, `Compliance-NFSv4-1.Deleg.Revocation`, `Compliance-NFSv4-1.Deleg.CrossListenerRecallV41`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.DELEGRETURN`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
  - notes: Returns a delegation granted when delegations are enabled (NfsDelegationSettings.Enabled); a revoked one is NFS4ERR_DELEG_REVOKED and an unknown stateid NFS4ERR_BAD_STATEID (RFC 8881 18.6.3).
- `NFSv4.1:GETATTR`
  - server cases: `Compliance-NFSv4-1.Op.GETATTR`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.CbGetattr`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.GETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:GETFH`
  - server cases: `Compliance-NFSv4-1.Op.GETFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.GETFH`
  - errors: `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_STALE`
- `NFSv4.1:LINK`
  - server cases: `Compliance-NFSv4-1.Op.LINK`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR` (tested), `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`, `NFS4ERR_WRONG_TYPE`, `NFS4ERR_XDEV`
- `NFSv4.1:LOCK`
  - server cases: `Compliance-NFSv4-1.Op.LOCK`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LOCK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADLOCK`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR`, `NFS4ERR_LOCK_NOTSUPP`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:LOCKT`
  - server cases: `Compliance-NFSv4-1.Op.LOCKT`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LOCKT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_RANGE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:LOCKU`
  - server cases: `Compliance-NFSv4-1.Op.LOCKU`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LOCKU`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:LOOKUP`
  - server cases: `Compliance-NFSv4-1.Op.LOOKUP`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LOOKUP`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.1:LOOKUPP`
  - server cases: `Compliance-NFSv4-1.Op.LOOKUPP`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.LookupParentFromRemovedOpenFileIsNotDir`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LOOKUPP`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.1:NVERIFY`
  - server cases: `Compliance-NFSv4-1.Op.NVERIFY`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.NVERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SAME` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:OPEN`
  - server cases: `Compliance-NFSv4-1.Op.OPEN.Create`, `Compliance-NFSv4-1.Op.OPEN.Errors`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.OpenOrderedBeforeConcurrentRemoveKeepsFile`, `Compliance-NFSv4-1.RemoveOrderedBeforeConcurrentOpenGivesNoent`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Deleg.ReadGrantAndReturn`, `Compliance-NFSv4-1.Deleg.NoBackchannel`, `Compliance-NFSv4-1.Deleg.Wants`, `Compliance-NFSv4-1.Deleg.RecallOnOpen`, `Compliance-NFSv4-1.Deleg.ClaimDelegateCur`, `Compliance-NFSv4-1.Deleg.RecallAny`, `Compliance-NFSv4-1.Deleg.MinorVersion2`, `Compliance-NFSv4-1.Deleg.OffByDefault`, `Compliance-NFSv4-1.Deleg.ReclaimPrevious`, `Compliance-NFSv4-1.Deleg.ClusterRefusal`, `Compliance-NFSv4-1.Deleg.ClusterReadSharing`, `Compliance-NFSv4-1.Deleg.CrossListenerRecallV40`, `Compliance-NFSv4-1.Deleg.CrossListenerRefusal`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.OPEN`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DELEG_ALREADY_WANTED`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_ISDIR` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG` (tested), `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PERM`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_SHARE_DENIED` (tested), `NFS4ERR_STALE`, `NFS4ERR_SYMLINK` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`, `NFS4ERR_WRONGSEC`, `NFS4ERR_WRONG_TYPE` (tested)
  - notes: NFS4ERR_NOTSUPP is not in the RFC 8881 15.2 table but 18.16.3 names it for an unsupported exclusive create; the server also returns it for CLAIM_DELEGATE_PREV and CLAIM_DELEG_PREV_FH, which it does not support (18.16.3 Table 19, 18.5.3).
- `NFSv4.1:OPENATTR`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.OPENATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`, `NFS4ERR_WRONG_TYPE`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:OPEN_CONFIRM`
  - server cases: `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.OPEN_CONFIRM`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in minor version 1 (RFC 8881 Section 17): NFS4ERR_NOTSUPP.
- `NFSv4.1:OPEN_DOWNGRADE`
  - server cases: `Compliance-NFSv4-1.Op.OPEN_DOWNGRADE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.OPEN_DOWNGRADE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:PUTFH`
  - server cases: `Compliance-NFSv4-1.Op.PUTFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.LookupParentFromRemovedOpenFileIsNotDir`, `Compliance-NFSv4-1.Op.PUTFH.MalformedHandle`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.PUTFH`
  - errors: `NFS4ERR_BADHANDLE` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_MOVED`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.1:PUTPUBFH`
  - server cases: `Compliance-NFSv4-1.Op.PUTPUBFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.PUTPUBFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
  - notes: The public filehandle is the root filehandle (RFC 8881 18.20.3).
- `NFSv4.1:PUTROOTFH`
  - server cases: `Compliance-NFSv4-1.Op.PUTROOTFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.PUTROOTFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.1:READ`
  - server cases: `Compliance-NFSv4-1.Op.SEQUENCE.SizeLimits`, `Compliance-NFSv4-1.Op.READ`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.READ`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_IO`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID` (tested), `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG` (tested), `NFS4ERR_REP_TOO_BIG_TO_CACHE` (tested), `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE` (tested)
- `NFSv4.1:READDIR`
  - server cases: `Compliance-NFSv4-1.Op.READDIR`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.READDIR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_COOKIE` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOT_SAME`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOOSMALL` (tested), `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:READLINK`
  - server cases: `Compliance-NFSv4-1.Op.READLINK`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.READLINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE` (tested)
- `NFSv4.1:REMOVE`
  - server cases: `Compliance-NFSv4-1.Op.REMOVE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.LookupParentFromRemovedOpenFileIsNotDir`, `Compliance-NFSv4-1.OpenOrderedBeforeConcurrentRemoveKeepsFile`, `Compliance-NFSv4-1.RemoveOrderedBeforeConcurrentOpenGivesNoent`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.REMOVE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTEMPTY` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:RENAME`
  - server cases: `Compliance-NFSv4-1.Op.RENAME`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.RENAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTEMPTY` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`, `NFS4ERR_XDEV`
- `NFSv4.1:RENEW`
  - server cases: `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.RENEW`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in minor version 1 (RFC 8881 Section 17): NFS4ERR_NOTSUPP.
- `NFSv4.1:RESTOREFH`
  - server cases: `Compliance-NFSv4-1.Op.RESTOREFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.RESTOREFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.1:SAVEFH`
  - server cases: `Compliance-NFSv4-1.Op.SAVEFH`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SAVEFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:SECINFO`
  - server cases: `Compliance-NFSv4-1.Op.SECINFO`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SECINFO`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:SETATTR`
  - server cases: `Compliance-NFSv4-1.Op.SETATTR`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PERM`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:SETCLIENTID`
  - server cases: `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SETCLIENTID`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in minor version 1 (RFC 8881 Section 17): NFS4ERR_NOTSUPP.
- `NFSv4.1:SETCLIENTID_CONFIRM`
  - server cases: `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SETCLIENTID_CONFIRM`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in minor version 1 (RFC 8881 Section 17): NFS4ERR_NOTSUPP.
- `NFSv4.1:VERIFY`
  - server cases: `Compliance-NFSv4-1.Op.VERIFY`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.VERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOT_SAME` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:WRITE`
  - server cases: `Compliance-NFSv4-1.Op.WRITE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Op.CREATE.SpecialFiles`, `Compliance-NFSv4-1.Deleg.RecallOnOperations`, `Compliance-NFSv4-1.Deleg.ClusterReadSharing`
  - client cases: `Compliance-NFSv4-1.Client.MountOperations`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.WRITE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_ROFS` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE` (tested)
- `NFSv4.1:RELEASE_LOCKOWNER`
  - server cases: `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.RELEASE_LOCKOWNER`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in minor version 1 (RFC 8881 Section 17): NFS4ERR_NOTSUPP.
- `NFSv4.1:BACKCHANNEL_CTL`
  - server cases: `Compliance-NFSv4-1.Op.BACKCHANNEL_CTL`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.BACKCHANNEL_CTL`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_TOO_MANY_OPS`
  - notes: Records the callback program and security; the server probes the backchannel again with CB_NULL before it relies on it (RFC 8881 18.33.3).
- `NFSv4.1:BIND_CONN_TO_SESSION`
  - server cases: `Compliance-NFSv4-1.Op.BIND_CONN_TO_SESSION`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.Reconnect`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.BIND_CONN_TO_SESSION`
  - errors: `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_SESSION_DIGEST`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:EXCHANGE_ID`
  - server cases: `Compliance-NFSv4-1.Op.EXCHANGE_ID.Success`, `Compliance-NFSv4-1.Op.EXCHANGE_ID.Errors`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.Establish`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.EXCHANGE_ID`
  - errors: `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLID_INUSE` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_ENCR_ALG_UNSUPP`, `NFS4ERR_HASH_ALG_UNSUPP`, `NFS4ERR_INVAL` (tested), `NFS4ERR_NOENT` (tested), `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_NOT_SAME` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:CREATE_SESSION`
  - server cases: `Compliance-NFSv4-1.Op.CREATE_SESSION.Success`, `Compliance-NFSv4-1.Op.CREATE_SESSION.Errors`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.Establish`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.CREATE_SESSION`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLID_INUSE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SEQ_MISORDERED` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested), `NFS4ERR_TOOSMALL` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:DESTROY_SESSION`
  - server cases: `Compliance-NFSv4-1.Op.DESTROY_SESSION`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.Teardown`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.DESTROY_SESSION`
  - errors: `NFS4ERR_BACK_CHAN_BUSY`, `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_CB_PATH_DOWN`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:FREE_STATEID`
  - server cases: `Compliance-NFSv4-1.Op.FREE_STATEID`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.Revocation`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.FREE_STATEID`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_LOCKS_HELD` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:GET_DIR_DELEGATION`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.GET_DIR_DELEGATION`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DIRDELEG_UNAVAIL`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTDIR`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:GETDEVICEINFO`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.GETDEVICEINFO`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:GETDEVICELIST`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.GETDEVICELIST`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_COOKIE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NOT_SAME`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:LAYOUTCOMMIT`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LAYOUTCOMMIT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADLAYOUT`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:LAYOUTGET`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LAYOUTGET`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADLAYOUT`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_LAYOUTTRYLATER`, `NFS4ERR_LAYOUTUNAVAILABLE`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_RECALLCONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:LAYOUTRETURN`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Generic.DeclinedOperationsNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.LAYOUTRETURN`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
  - notes: OPTIONAL feature not implemented (pNFS, delegations or named attributes): NFS4ERR_NOTSUPP (RFC 8881 Section 17).
- `NFSv4.1:SECINFO_NO_NAME`
  - server cases: `Compliance-NFSv4-1.Op.SECINFO_NO_NAME`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SECINFO_NO_NAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
  - notes: AUTH_SYS only; the current filehandle is consumed (RFC 8881 2.6.3.1.1.8).
- `NFSv4.1:SEQUENCE`
  - server cases: `Compliance-NFSv4-1.Op.SEQUENCE.Success`, `Compliance-NFSv4-1.Op.SEQUENCE.Errors`, `Compliance-NFSv4-1.Op.SEQUENCE.SizeLimits`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Deleg.Revocation`, `Compliance-NFSv4-1.Deleg.CbPathDown`
  - client cases: `Compliance-NFSv4-1.Client.Establish`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SEQUENCE`
  - errors: `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADSLOT` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG` (tested), `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SEQUENCE_POS` (tested), `NFS4ERR_SEQ_FALSE_RETRY`, `NFS4ERR_SEQ_MISORDERED` (tested), `NFS4ERR_TOO_MANY_OPS` (tested)
- `NFSv4.1:SET_SSV`
  - server cases: `Compliance-NFSv4-1.Op.SET_SSV`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.SET_SSV`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_SESSION_DIGEST`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_TOO_MANY_OPS`
  - notes: Only SP4_NONE state protection is granted, so SET_SSV is NFS4ERR_INVAL (RFC 8881 18.47.3).
- `NFSv4.1:TEST_STATEID`
  - server cases: `Compliance-NFSv4-1.Op.TEST_STATEID`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.Revocation`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.TEST_STATEID`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.1:WANT_DELEGATION`
  - server cases: `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.WantDelegation`, `Compliance-NFSv4-1.Deleg.OffByDefault`, `Compliance-NFSv4-1.Deleg.ReclaimPrevious`, `Compliance-NFSv4-1.Deleg.ClusterRefusal`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.WANT_DELEGATION`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_ALREADY_WANTED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_RECALLCONFLICT`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: With delegations enabled: CLAIM_FH and CLAIM_PREVIOUS; CLAIM_DELEG_PREV_FH is NFS4ERR_NOTSUPP; a refusal is OPEN_DELEGATE_NONE_EXT with a reason, never OPEN_DELEGATE_NONE (RFC 8881 18.49.3). With delegations off: NFS4ERR_NOTSUPP.
- `NFSv4.1:DESTROY_CLIENTID`
  - server cases: `Compliance-NFSv4-1.Op.DESTROY_CLIENTID`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`
  - client cases: `Compliance-NFSv4-1.Client.Teardown`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.DESTROY_CLIENTID`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLIENTID_BUSY` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.1:RECLAIM_COMPLETE`
  - server cases: `Compliance-NFSv4-1.Op.RECLAIM_COMPLETE`, `Compliance-NFSv4-1.Generic.OpNotInSession`, `Compliance-NFSv4-1.Generic.BadXdr`, `Compliance-NFSv4-1.Generic.NoFileHandle`, `Compliance-NFSv4-1.Generic.RetryUncachedRep`, `Compliance-NFSv4-1.Deleg.ReclaimPrevious`
  - client cases: `Compliance-NFSv4-1.Client.ReclaimComplete`, `Compliance-NFSv4-1.Client.AgainstKnfsd`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.RECLAIM_COMPLETE`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_COMPLETE_ALREADY` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.1:ILLEGAL`
  - server cases: `Compliance-NFSv4-1.Op.ILLEGAL`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Op.ILLEGAL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL` (tested)
  - notes: Undefined operation numbers and OP_ILLEGAL itself (RFC 8881 18.52, 15.2).
- `NFSv4.1:CB_NULL`
  - server cases: `Compliance-NFSv4-1.Deleg.ReadGrantAndReturn`
  - client cases: `Compliance-NFSv4-1.Callback.CB_NULL`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Proc.NULL`
  - notes: With delegations enabled, the server probes each backchannel with CB_NULL and grants delegations only once it answered (RFC 8881 18.36.3, 10.2).
- `NFSv4.1:CB_COMPOUND`
  - server cases: `Compliance-NFSv4-1.Deleg.RecallOnOpen`
  - client cases: `Compliance-NFSv4-1.Callback.CB_COMPOUND`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Proc.CB_COMPOUND`
  - errors: `NFS4ERR_MINOR_VERS_MISMATCH` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested)
  - notes: The server sends CB_COMPOUND with CB_SEQUENCE first and the session's minor version on the backchannel (RFC 8881 20.9, 2.10.6.3). The client answers CB_COMPOUND through Nfs41CallbackChannelHost and OpenNfsV41CallbackDispatcher.
- `NFSv4.1:CB_GETATTR`
  - server cases: `Compliance-NFSv4-1.Deleg.CbGetattr`
  - client cases: `Compliance-NFSv4-1.Callback.Implemented`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_GETATTR`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent for GETATTR of size or change by another client while a write delegation is held (RFC 8881 10.4.3).
- `NFSv4.1:CB_RECALL`
  - server cases: `Compliance-NFSv4-1.Deleg.RecallOnOpen`, `Compliance-NFSv4-1.Deleg.ExternalRecall`, `Compliance-NFSv4-1.Deleg.MinorVersion2`, `Compliance-NFSv4-1.Deleg.ClusterRefusal`, `Compliance-NFSv4-1.Deleg.ClusterReadSharing`, `Compliance-NFSv4-1.Deleg.CrossListenerRecallV41`
  - client cases: `Compliance-NFSv4-1.Callback.Implemented`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_RECALL`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent on a conflicting OPEN, WRITE, SETATTR, REMOVE, RENAME, LINK or READ from another client, on OpenNfsServer.RecallDelegationsAsync, and on recall requests from other instances through the state store (RFC 8881 10.4.4).
- `NFSv4.1:CB_LAYOUTRECALL`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_LAYOUTRECALL`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOMATCHING_LAYOUT`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_NOTIFY`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_NOTIFY`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_PUSH_DELEG`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_PUSH_DELEG`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REJECT_DELEG`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_RECALL_ANY`
  - server cases: `Compliance-NFSv4-1.Deleg.RecallAny`
  - client cases: `Compliance-NFSv4-1.Callback.Implemented`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_RECALL_ANY`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent with RCA4_TYPE_MASK_RDATA_DLG and RCA4_TYPE_MASK_WDATA_DLG when a client reaches NfsDelegationSettings.MaximumDelegationsPerClient or the server reaches MaximumDelegations (RFC 8881 20.6).
- `NFSv4.1:CB_RECALLABLE_OBJ_AVAIL`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_RECALLABLE_OBJ_AVAIL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_RECALL_SLOT`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_RECALL_SLOT`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_SEQUENCE`
  - server cases: `Compliance-NFSv4-1.Deleg.RecallOnOpen`
  - client cases: `Compliance-NFSv4-1.Callback.CB_SEQUENCE`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_SEQUENCE`
  - errors: `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADSLOT` (tested), `NFS4ERR_BADXDR`, `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DELAY`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SEQUENCE_POS` (tested), `NFS4ERR_SEQ_FALSE_RETRY`, `NFS4ERR_SEQ_MISORDERED` (tested), `NFS4ERR_TOO_MANY_OPS`
  - notes: The first operation of every CB_COMPOUND the server sends, on slot 0 of the backchannel (RFC 8881 20.9).
- `NFSv4.1:CB_WANTS_CANCELLED`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_WANTS_CANCELLED`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_NOTIFY_LOCK`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_NOTIFY_LOCK`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_NOTIFY_DEVICEID`
  - client cases: `Compliance-NFSv4-1.Callback.DeclinedNotSupp`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_NOTIFY_DEVICEID`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback. The client answers it with NFS4ERR_NOTSUPP.
- `NFSv4.1:CB_ILLEGAL`
  - client cases: `Compliance-NFSv4-1.Callback.CB_ILLEGAL`
  - XDR cases: `Compliance-NFSv4-1.Xdr.Cb.CB_ILLEGAL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL` (tested)
  - notes: The server offers no layouts, directory delegations, lock notifications or slot recalls, so it never sends this callback.

</details>

## NFS version 4.2 (RFC 7862, RFC 7863)

Suite `Compliance-NFSv4-2`.
Conformance runs: `Compliance-NFSv4-2.PynfsMinorVersion2AgainstOpenNfs`, `Compliance-NFSv4-2.Cthon04AgainstOpenNfs`, `Compliance-NFSv4-2.PynfsMinorVersion2DelegationsAgainstOpenNfs`.

| Entry | No. | Kind | Level | Spec | Server | Client | Cases (S/C/X) | Errors tested | Existing wire cases |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `NULL` | 0 | procedure | REQ | RFC 8881 16.1 | yes | - | 1/0/1 | 0/0 | - |
| `COMPOUND` | 1 | procedure | REQ | RFC 8881 16.2, RFC 7862 2 | yes | yes | 3/1/1 | 1/1 | `TransportInteropSuites.LinuxKernelClientV42ReachesV42HandlerOnSinglePort` |
| `ACCESS` | 3 | operation | REQ | RFC 8881 18.1 | yes | - | 2/0/1 | 1/17 | - |
| `CLOSE` | 4 | operation | REQ | RFC 8881 18.2 | yes | - | 2/0/1 | 2/20 | - |
| `COMMIT` | 5 | operation | REQ | RFC 8881 18.3 | yes | - | 2/0/1 | 1/19 | - |
| `CREATE` | 6 | operation | REQ | RFC 8881 18.4 | yes | - | 2/0/1 | 1/31 | - |
| `DELEGPURGE` | 7 | operation | OPT | RFC 8881 18.5 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/12 | - |
| `DELEGRETURN` | 8 | operation | OPT | RFC 8881 18.6 | yes | - | 3/0/1 | 2/22 | - |
| `GETATTR` | 9 | operation | REQ | RFC 8881 18.7 | yes | - | 2/0/1 | 1/19 | - |
| `GETFH` | 10 | operation | REQ | RFC 8881 18.8 | yes | - | 2/0/1 | 1/5 | - |
| `LINK` | 11 | operation | OPT | RFC 8881 18.9 | yes | - | 5/0/1 | 4/34 | - |
| `LOCK` | 12 | operation | REQ | RFC 8881 18.10 | yes | - | 2/0/1 | 2/35 | - |
| `LOCKT` | 13 | operation | REQ | RFC 8881 18.11 | yes | - | 2/0/1 | 1/24 | - |
| `LOCKU` | 14 | operation | REQ | RFC 8881 18.12 | yes | - | 2/0/1 | 2/23 | - |
| `LOOKUP` | 15 | operation | REQ | RFC 8881 18.13 | yes | - | 4/0/1 | 6/24 | - |
| `LOOKUPP` | 16 | operation | REQ | RFC 8881 18.14 | yes | - | 2/0/1 | 1/19 | - |
| `NVERIFY` | 17 | operation | REQ | RFC 8881 18.15 | yes | - | 2/0/1 | 2/23 | - |
| `OPEN` | 18 | operation | REQ | RFC 8881 18.16 | yes | - | 4/0/1 | 2/47 | - |
| `OPENATTR` | 19 | operation | OPT | RFC 8881 18.17 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/23 | - |
| `OPEN_CONFIRM` | 20 | operation | MNI | RFC 7862 13, RFC 7530 16.18 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | - |
| `OPEN_DOWNGRADE` | 21 | operation | REQ | RFC 8881 18.18 | yes | - | 2/0/1 | 2/21 | - |
| `PUTFH` | 22 | operation | REQ | RFC 8881 18.19 | yes | yes | 3/2/1 | 4/14 | - |
| `PUTPUBFH` | 23 | operation | REQ | RFC 8881 18.20 | yes | - | 1/0/1 | 0/10 | - |
| `PUTROOTFH` | 24 | operation | REQ | RFC 8881 18.21 | yes | - | 3/0/1 | 2/10 | - |
| `READ` | 25 | operation | REQ | RFC 8881 18.22 | yes | - | 2/0/1 | 1/30 | - |
| `READDIR` | 26 | operation | REQ | RFC 8881 18.23 | yes | - | 2/0/1 | 1/21 | - |
| `READLINK` | 27 | operation | OPT | RFC 8881 18.24 | yes | - | 3/0/1 | 3/17 | - |
| `REMOVE` | 28 | operation | REQ | RFC 8881 18.25 | yes | - | 2/0/1 | 1/26 | - |
| `RENAME` | 29 | operation | REQ | RFC 8881 18.26 | yes | - | 2/0/1 | 1/32 | - |
| `RENEW` | 30 | operation | MNI | RFC 7862 13, RFC 7530 16.29 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | - |
| `RESTOREFH` | 31 | operation | REQ | RFC 8881 18.27 | yes | - | 2/0/1 | 1/13 | - |
| `SAVEFH` | 32 | operation | REQ | RFC 8881 18.28 | yes | yes | 4/1/1 | 2/12 | - |
| `SECINFO` | 33 | operation | REQ | RFC 8881 18.29 | yes | - | 2/0/1 | 1/21 | - |
| `SETATTR` | 34 | operation | REQ | RFC 8881 18.30 | yes | - | 2/0/1 | 1/35 | - |
| `SETCLIENTID` | 35 | operation | MNI | RFC 7862 13, RFC 7530 16.33 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | - |
| `SETCLIENTID_CONFIRM` | 36 | operation | MNI | RFC 7862 13, RFC 7530 16.34 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | - |
| `VERIFY` | 37 | operation | REQ | RFC 8881 18.31 | yes | - | 2/0/1 | 1/23 | - |
| `WRITE` | 38 | operation | REQ | RFC 8881 18.32 | yes | - | 2/0/1 | 1/34 | - |
| `RELEASE_LOCKOWNER` | 39 | operation | MNI | RFC 7862 13, RFC 7530 16.37 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 1/1 | - |
| `BACKCHANNEL_CTL` | 40 | operation | REQ | RFC 8881 18.33 | yes | - | 1/0/1 | 0/11 | - |
| `BIND_CONN_TO_SESSION` | 41 | operation | REQ | RFC 8881 18.34 | yes | yes | 3/1/1 | 3/13 | - |
| `EXCHANGE_ID` | 42 | operation | REQ | RFC 8881 18.35 | yes | yes | 5/1/1 | 3/17 | `TransportInteropSuites.LinuxKernelClientV42ReachesV42HandlerOnSinglePort` |
| `CREATE_SESSION` | 43 | operation | REQ | RFC 8881 18.36 | yes | yes | 5/1/1 | 4/18 | `TransportInteropSuites.LinuxKernelClientV42ReachesV42HandlerOnSinglePort` |
| `DESTROY_SESSION` | 44 | operation | REQ | RFC 8881 18.37 | yes | yes | 3/1/1 | 3/16 | - |
| `FREE_STATEID` | 45 | operation | REQ | RFC 8881 18.38 | yes | - | 1/0/1 | 1/14 | - |
| `GET_DIR_DELEGATION` | 46 | operation | OPT | RFC 8881 18.39 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/21 | - |
| `GETDEVICEINFO` | 47 | operation | OPT | RFC 8881 18.40 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/15 | - |
| `GETDEVICELIST` | 48 | operation | MNI | RFC 8881 18.41, 15.2, RFC 7862 11.2, 14.2 | declined (NFS4ERR_NOTSUPP) | - | 2/0/1 | 2/18 | - |
| `LAYOUTCOMMIT` | 49 | operation | OPT | RFC 8881 18.42 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/33 | - |
| `LAYOUTGET` | 50 | operation | OPT | RFC 8881 18.43 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/35 | - |
| `LAYOUTRETURN` | 51 | operation | OPT | RFC 8881 18.44 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/27 | - |
| `SECINFO_NO_NAME` | 52 | operation | REC | RFC 8881 18.45 | yes | - | 5/0/1 | 3/19 | - |
| `SEQUENCE` | 53 | operation | REQ | RFC 8881 18.46 | yes | yes | 7/1/1 | 5/15 | - |
| `SET_SSV` | 54 | operation | REQ | RFC 8881 18.47 | yes | - | 1/0/1 | 1/11 | - |
| `TEST_STATEID` | 55 | operation | REQ | RFC 8881 18.48 | yes | - | 1/0/1 | 0/10 | - |
| `WANT_DELEGATION` | 56 | operation | OPT | RFC 8881 18.49 | yes | - | 1/0/1 | 1/24 | - |
| `DESTROY_CLIENTID` | 57 | operation | REQ | RFC 8881 18.50 | yes | yes | 4/1/1 | 4/13 | - |
| `RECLAIM_COMPLETE` | 58 | operation | REQ | RFC 8881 18.51 | yes | - | 1/0/1 | 0/18 | - |
| `ALLOCATE` | 59 | operation | OPT | RFC 7862 15.1 | yes | yes | 7/2/1 | 6/32 | - |
| `COPY` | 60 | operation | OPT | RFC 7862 15.2 | yes | yes | 9/2/1 | 6/37 | - |
| `COPY_NOTIFY` | 61 | operation | OPT | RFC 7862 15.3 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 0/30 | - |
| `DEALLOCATE` | 62 | operation | OPT | RFC 7862 15.4 | yes | yes | 7/2/1 | 6/30 | - |
| `IO_ADVISE` | 63 | operation | OPT | RFC 7862 15.5 | yes | yes | 4/1/1 | 3/25 | - |
| `LAYOUTERROR` | 64 | operation | OPT | RFC 7862 15.6 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/27 | - |
| `LAYOUTSTATS` | 65 | operation | OPT | RFC 7862 15.7 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/27 | - |
| `OFFLOAD_CANCEL` | 66 | operation | OPT | RFC 7862 15.8 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/13 | - |
| `OFFLOAD_STATUS` | 67 | operation | OPT | RFC 7862 15.9 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/13 | - |
| `READ_PLUS` | 68 | operation | OPT | RFC 7862 15.10 | yes | yes | 7/2/1 | 6/32 | - |
| `SEEK` | 69 | operation | OPT | RFC 7862 15.11 | yes | yes | 8/2/1 | 6/32 | - |
| `WRITE_SAME` | 70 | operation | OPT | RFC 7862 15.12 | declined (NFS4ERR_NOTSUPP) | - | 1/0/1 | 1/35 | - |
| `CLONE` | 71 | operation | OPT | RFC 7862 15.13 | yes | yes | 7/2/1 | 6/33 | - |
| `ILLEGAL` | 10044 | operation | REQ | RFC 8881 18.52 | yes | - | 1/0/1 | 1/2 | - |
| `CB_GETATTR` | 3 | callback operation | OPT | RFC 8881 20.1 | yes | - | 1/0/1 | 0/11 | - |
| `CB_RECALL` | 4 | callback operation | OPT | RFC 8881 20.2 | yes | - | 1/0/1 | 0/11 | - |
| `CB_LAYOUTRECALL` | 5 | callback operation | OPT | RFC 8881 20.3 | - | - | 0/0/1 | 0/16 | - |
| `CB_NOTIFY` | 6 | callback operation | OPT | RFC 8881 20.4 | - | - | 0/0/1 | 0/13 | - |
| `CB_PUSH_DELEG` | 7 | callback operation | OPT | RFC 8881 20.5 | - | - | 0/0/1 | 0/14 | - |
| `CB_RECALL_ANY` | 8 | callback operation | OPT | RFC 8881 20.6 | yes | - | 1/0/1 | 0/9 | - |
| `CB_RECALLABLE_OBJ_AVAIL` | 9 | callback operation | OPT | RFC 8881 20.7 | - | - | 0/0/1 | 0/11 | - |
| `CB_RECALL_SLOT` | 10 | callback operation | REQ | RFC 8881 20.8 | - | - | 0/0/1 | 0/9 | - |
| `CB_SEQUENCE` | 11 | callback operation | OPT | RFC 8881 20.9 | yes | - | 1/0/1 | 0/14 | - |
| `CB_WANTS_CANCELLED` | 12 | callback operation | OPT | RFC 8881 20.10 | - | - | 0/0/1 | 0/10 | - |
| `CB_NOTIFY_LOCK` | 13 | callback operation | OPT | RFC 8881 20.11 | - | - | 0/0/1 | 0/12 | - |
| `CB_NOTIFY_DEVICEID` | 14 | callback operation | OPT | RFC 8881 20.12 | - | - | 0/0/1 | 0/11 | - |
| `CB_OFFLOAD` | 15 | callback operation | OPT | RFC 7862 16.1 | - | - | 0/0/1 | 0/11 | - |
| `CB_ILLEGAL` | 10044 | callback operation | REQ | RFC 8881 20.13 | - | - | 0/0/1 | 0/2 | - |
| `CB_NULL` | 0 | callback procedure | REQ | RFC 8881 19.1 | yes | - | 1/0/1 | 0/0 | - |
| `CB_COMPOUND` | 1 | callback procedure | REQ | RFC 8881 19.2 | yes | - | 1/0/1 | 0/0 | - |

<details><summary>Cases and errors per entry</summary>

- `NFSv4.2:NULL`
  - server cases: `Compliance-NFSv4-2.Server.NULL.ReturnsVoid`
  - XDR cases: `Compliance-NFSv4-2.Xdr.COMPOUND`
  - notes: NULL takes no arguments; arguments are GARBAGE_ARGS (RFC 5531 9).
- `NFSv4.2:COMPOUND`
  - server cases: `Compliance-NFSv4-2.Server.COMPOUND.GarbageArgs`, `Compliance-NFSv4-2.Server.COMPOUND.MinorVersionMismatch`, `Compliance-NFSv4-2.Server.COMPOUND.EmptyAndTag`
  - client cases: `Compliance-NFSv4-2.Client.COMPOUND.Raw`
  - XDR cases: `Compliance-NFSv4-2.Xdr.COMPOUND`
  - errors: `NFS4ERR_MINOR_VERS_MISMATCH` (tested)
  - notes: Minor version 2 only; other minor versions get NFS4ERR_MINOR_VERS_MISMATCH with an empty result array (RFC 8881 16.2.3).
- `NFSv4.2:ACCESS`
  - server cases: `Compliance-NFSv4-2.Server.Required.ACCESS`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.ACCESS`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:CLOSE`
  - server cases: `Compliance-NFSv4-2.Server.Required.CLOSE`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CLOSE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_LOCKS_HELD`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:COMMIT`
  - server cases: `Compliance-NFSv4-2.Server.Required.COMMIT`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.COMMIT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:CREATE`
  - server cases: `Compliance-NFSv4-2.Server.Required.CREATE`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CREATE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADTYPE`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PERM`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`
- `NFSv4.2:DELEGPURGE`
  - server cases: `Compliance-NFSv4-2.Server.Declined.DELEGPURGE`
  - XDR cases: `Compliance-NFSv4-2.Xdr.DELEGPURGE`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
  - notes: Declined: the server keeps no delegation state across restarts for CLAIM_DELEGATE_PREV, so DELEGPURGE is NFS4ERR_NOTSUPP (RFC 8881 18.5.3).
- `NFSv4.2:DELEGRETURN`
  - server cases: `Compliance-NFSv4-2.Server.Implemented.DELEGRETURN.BadStateId`, `Compliance-NFSv4-2.Server.NoFileHandle`, `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.DELEGRETURN`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
  - notes: Returns a delegation granted when delegations are enabled (NfsDelegationSettings.Enabled); a revoked one is NFS4ERR_DELEG_REVOKED and an unknown stateid NFS4ERR_BAD_STATEID (RFC 8881 18.6.3).
- `NFSv4.2:GETATTR`
  - server cases: `Compliance-NFSv4-2.Server.Required.GETATTR`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.GETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:GETFH`
  - server cases: `Compliance-NFSv4-2.Server.Required.GETFH`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.GETFH`
  - errors: `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_STALE`
- `NFSv4.2:LINK`
  - server cases: `Compliance-NFSv4-2.Server.Implemented.LINK.Created`, `Compliance-NFSv4-2.Server.Implemented.LINK.Exists`, `Compliance-NFSv4-2.Server.Implemented.LINK.SourceIsDirectory`, `Compliance-NFSv4-2.Server.Implemented.LINK.TargetNotDirectory`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST` (tested), `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`, `NFS4ERR_WRONG_TYPE`, `NFS4ERR_XDEV`
- `NFSv4.2:LOCK`
  - server cases: `Compliance-NFSv4-2.Server.Required.LOCK`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LOCK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADLOCK`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_LOCK_NOTSUPP`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:LOCKT`
  - server cases: `Compliance-NFSv4-2.Server.Required.LOCKT`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LOCKT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DENIED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:LOCKU`
  - server cases: `Compliance-NFSv4-2.Server.Required.LOCKU`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LOCKU`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_RANGE`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_LOCK_RANGE`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:LOOKUP`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.PUTROOTFH.SetsRoot`, `Compliance-NFSv4-2.Server.LOOKUP.Errors`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LOOKUP`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.2:LOOKUPP`
  - server cases: `Compliance-NFSv4-2.Server.Required.LOOKUPP`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LOOKUPP`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.2:NVERIFY`
  - server cases: `Compliance-NFSv4-2.Server.Required.NVERIFY`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.NVERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SAME` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:OPEN`
  - server cases: `Compliance-NFSv4-2.Server.Required.OPEN`, `Compliance-NFSv4-2.Server.NoFileHandle`, `Compliance-NFSv4-2.Deleg.RecallAndGetattr`, `Compliance-NFSv4-2.Deleg.RecallAny`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OPEN`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY` (tested), `NFS4ERR_DELEG_ALREADY_WANTED`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR`, `NFS4ERR_NOTSUPP`, `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PERM`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_SHARE_DENIED`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`, `NFS4ERR_WRONGSEC`, `NFS4ERR_WRONG_TYPE`
  - notes: File delegations are granted only when the host enables them (RFC 7862 13, FDELG feature). CLAIM_DELEGATE_PREV and CLAIM_DELEG_PREV_FH are NFS4ERR_NOTSUPP (RFC 8881 18.16.3 Table 19, 18.5.3). During the grace period a non-reclaim OPEN before RECLAIM_COMPLETE gets NFS4ERR_GRACE (RFC 8881 8.4.2.1, 18.51.3).
- `NFSv4.2:OPENATTR`
  - server cases: `Compliance-NFSv4-2.Server.Declined.OPENATTR`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OPENATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNSAFE_COMPOUND`, `NFS4ERR_WRONG_TYPE`
  - notes: Named attributes are not offered (OPTIONAL, RFC 8881 5.3).
- `NFSv4.2:OPEN_CONFIRM`
  - server cases: `Compliance-NFSv4-2.Server.Declined.OPEN_CONFIRM`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OPEN_CONFIRM`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13).
- `NFSv4.2:OPEN_DOWNGRADE`
  - server cases: `Compliance-NFSv4-2.Server.Required.OPEN_DOWNGRADE`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OPEN_DOWNGRADE`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:PUTFH`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.PUTFH.Handles`
  - client cases: `Compliance-NFSv4-2.Client.Session.Establish`, `Compliance-NFSv4-2.Client.DataOps.Results`
  - XDR cases: `Compliance-NFSv4-2.Xdr.PUTFH`
  - errors: `NFS4ERR_BADHANDLE` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_MOVED`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.2:PUTPUBFH`
  - server cases: `Compliance-NFSv4-2.Server.Required.PUTPUBFH`
  - XDR cases: `Compliance-NFSv4-2.Xdr.PUTPUBFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
  - notes: The public filehandle is the root filehandle (RFC 8881 18.20.3).
- `NFSv4.2:PUTROOTFH`
  - server cases: `Compliance-NFSv4-2.Server.SEQUENCE.UncachedRetry`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.PUTROOTFH.SetsRoot`
  - XDR cases: `Compliance-NFSv4-2.Xdr.PUTROOTFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.2:READ`
  - server cases: `Compliance-NFSv4-2.Server.Required.READ`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.READ`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_IO`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:READDIR`
  - server cases: `Compliance-NFSv4-2.Server.Required.READDIR`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.READDIR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_COOKIE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR`, `NFS4ERR_NOT_SAME`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:READLINK`
  - server cases: `Compliance-NFSv4-2.Server.Implemented.READLINK.Symlink`, `Compliance-NFSv4-2.Server.Implemented.READLINK.RegularFile`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.READLINK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE` (tested)
- `NFSv4.2:REMOVE`
  - server cases: `Compliance-NFSv4-2.Server.Required.REMOVE`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.REMOVE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR`, `NFS4ERR_NOTEMPTY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:RENAME`
  - server cases: `Compliance-NFSv4-2.Server.Required.RENAME`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.RENAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DQUOT`, `NFS4ERR_EXIST`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_FILE_OPEN`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MLINK`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTDIR`, `NFS4ERR_NOTEMPTY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`, `NFS4ERR_XDEV`
- `NFSv4.2:RENEW`
  - server cases: `Compliance-NFSv4-2.Server.Declined.RENEW`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.RENEW`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13).
- `NFSv4.2:RESTOREFH`
  - server cases: `Compliance-NFSv4-2.Server.Required.RESTOREFH`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.RESTOREFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONGSEC`
- `NFSv4.2:SAVEFH`
  - server cases: `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.SAVEFH.Handles`, `Compliance-NFSv4-2.Server.COPY.Success`, `Compliance-NFSv4-2.Server.CLONE.Success`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SAVEFH`
  - errors: `NFS4ERR_DEADSESSION`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:SECINFO`
  - server cases: `Compliance-NFSv4-2.Server.Required.SECINFO`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SECINFO`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADNAME`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NAMETOOLONG`, `NFS4ERR_NOENT`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:SETATTR`
  - server cases: `Compliance-NFSv4-2.Server.Required.SETATTR`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SETATTR`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADOWNER`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PERM`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:SETCLIENTID`
  - server cases: `Compliance-NFSv4-2.Server.Declined.SETCLIENTID`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SETCLIENTID`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13).
- `NFSv4.2:SETCLIENTID_CONFIRM`
  - server cases: `Compliance-NFSv4-2.Server.Declined.SETCLIENTID_CONFIRM`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SETCLIENTID_CONFIRM`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13).
- `NFSv4.2:VERIFY`
  - server cases: `Compliance-NFSv4-2.Server.Required.VERIFY`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.VERIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOT_SAME`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:WRITE`
  - server cases: `Compliance-NFSv4-2.Server.Required.WRITE`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.WRITE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:RELEASE_LOCKOWNER`
  - server cases: `Compliance-NFSv4-2.Server.Declined.RELEASE_LOCKOWNER`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.RELEASE_LOCKOWNER`
  - errors: `NFS4ERR_NOTSUPP` (tested)
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13).
- `NFSv4.2:BACKCHANNEL_CTL`
  - server cases: `Compliance-NFSv4-2.Server.Required.BACKCHANNEL_CTL`
  - XDR cases: `Compliance-NFSv4-2.Xdr.BACKCHANNEL_CTL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Records the callback program and security; the server probes the backchannel again with CB_NULL before it relies on it (RFC 8881 18.33.3).
- `NFSv4.2:BIND_CONN_TO_SESSION`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.SessionOps.NotOnlyOp`, `Compliance-NFSv4-2.Server.BIND_CONN_TO_SESSION.Bind`
  - client cases: `Compliance-NFSv4-2.Client.Reconnect.BindsConnection`
  - XDR cases: `Compliance-NFSv4-2.Xdr.BIND_CONN_TO_SESSION`
  - errors: `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_SESSION_DIGEST`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:EXCHANGE_ID`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.EXCHANGE_ID.Fields`, `Compliance-NFSv4-2.Server.EXCHANGE_ID.UndefinedFlag`, `Compliance-NFSv4-2.Server.EXCHANGE_ID.ConfirmedFlag`, `Compliance-NFSv4-2.Server.SessionOps.NotOnlyOp`
  - client cases: `Compliance-NFSv4-2.Client.Session.Establish`
  - XDR cases: `Compliance-NFSv4-2.Xdr.EXCHANGE_ID`
  - errors: `NFS4ERR_BADCHAR`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLID_INUSE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_ENCR_ALG_UNSUPP`, `NFS4ERR_HASH_ALG_UNSUPP`, `NFS4ERR_INVAL` (tested), `NFS4ERR_NOENT`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_NOT_SAME`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:CREATE_SESSION`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.SessionOps.NotOnlyOp`, `Compliance-NFSv4-2.Server.CREATE_SESSION.Fields`, `Compliance-NFSv4-2.Server.CREATE_SESSION.StaleClientId`, `Compliance-NFSv4-2.Server.CREATE_SESSION.SequenceMisordered`
  - client cases: `Compliance-NFSv4-2.Client.Session.Establish`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CREATE_SESSION`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLID_INUSE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SEQ_MISORDERED` (tested), `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested), `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:DESTROY_SESSION`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.SessionOps.NotOnlyOp`, `Compliance-NFSv4-2.Server.DESTROY_SESSION.Lifecycle`
  - client cases: `Compliance-NFSv4-2.Client.Dispose.DestroysState`
  - XDR cases: `Compliance-NFSv4-2.Xdr.DESTROY_SESSION`
  - errors: `NFS4ERR_BACK_CHAN_BUSY`, `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_CB_PATH_DOWN`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:FREE_STATEID`
  - server cases: `Compliance-NFSv4-2.Server.Required.FREE_STATEID`
  - XDR cases: `Compliance-NFSv4-2.Xdr.FREE_STATEID`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_LOCKS_HELD`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:GET_DIR_DELEGATION`
  - server cases: `Compliance-NFSv4-2.Server.Declined.GET_DIR_DELEGATION`
  - XDR cases: `Compliance-NFSv4-2.Xdr.GET_DIR_DELEGATION`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DIRDELEG_UNAVAIL`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTDIR`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Directory delegations are not offered (RFC 7862 13, DDELG feature).
- `NFSv4.2:GETDEVICEINFO`
  - server cases: `Compliance-NFSv4-2.Server.Declined.GETDEVICEINFO`
  - XDR cases: `Compliance-NFSv4-2.Xdr.GETDEVICEINFO`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOENT`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:GETDEVICELIST`
  - server cases: `Compliance-NFSv4-2.Server.Declined.GETDEVICELIST`, `Compliance-NFSv4-2.Server.MustNotImplement.OutsideSession`
  - XDR cases: `Compliance-NFSv4-2.Xdr.GETDEVICELIST`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_BAD_COOKIE`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NOT_SAME`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`
  - notes: MUST NOT be implemented in NFSv4.2 (RFC 7862 13, 14.2.4): NFS4ERR_NOTSUPP inside a session. As the first operation of a COMPOUND it gets NFS4ERR_OP_NOT_IN_SESSION (RFC 8881 18.46.3), an error RFC 8881 15.2 lists for it.
- `NFSv4.2:LAYOUTCOMMIT`
  - server cases: `Compliance-NFSv4-2.Server.Declined.LAYOUTCOMMIT`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LAYOUTCOMMIT`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_ATTRNOTSUPP`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADLAYOUT`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:LAYOUTGET`
  - server cases: `Compliance-NFSv4-2.Server.Declined.LAYOUTGET`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LAYOUTGET`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADLAYOUT`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_LAYOUTTRYLATER`, `NFS4ERR_LAYOUTUNAVAILABLE`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_RECALLCONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOOSMALL`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:LAYOUTRETURN`
  - server cases: `Compliance-NFSv4-2.Server.Declined.LAYOUTRETURN`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LAYOUTRETURN`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:SECINFO_NO_NAME`
  - server cases: `Compliance-NFSv4-2.Server.Implemented.SECINFO_NO_NAME.CurrentFh`, `Compliance-NFSv4-2.Server.Implemented.SECINFO_NO_NAME.Parent`, `Compliance-NFSv4-2.Server.Implemented.SECINFO_NO_NAME.ParentOfRoot`, `Compliance-NFSv4-2.Server.Implemented.SECINFO_NO_NAME.ParentOfFile`, `Compliance-NFSv4-2.Server.NoFileHandle`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SECINFO_NO_NAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOENT` (tested), `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTDIR` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`
  - notes: AUTH_SYS only; the current filehandle is consumed (RFC 8881 2.6.3.1.1.8, 18.45.3).
- `NFSv4.2:SEQUENCE`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.SEQUENCE.Fields`, `Compliance-NFSv4-2.Server.SEQUENCE.Errors`, `Compliance-NFSv4-2.Server.SEQUENCE.Position`, `Compliance-NFSv4-2.Server.SEQUENCE.CachedReplay`, `Compliance-NFSv4-2.Server.SEQUENCE.UncachedRetry`, `Compliance-NFSv4-2.Server.DESTROY_SESSION.Lifecycle`
  - client cases: `Compliance-NFSv4-2.Client.Session.Establish`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SEQUENCE`
  - errors: `NFS4ERR_BADSESSION` (tested), `NFS4ERR_BADSLOT` (tested), `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SEQUENCE_POS` (tested), `NFS4ERR_SEQ_FALSE_RETRY`, `NFS4ERR_SEQ_MISORDERED` (tested), `NFS4ERR_TOO_MANY_OPS`
  - notes: Slot table and reply cache from the shared NFSv4.1 session processor.
- `NFSv4.2:SET_SSV`
  - server cases: `Compliance-NFSv4-2.Server.Required.SET_SSV`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SET_SSV`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_BAD_SESSION_DIGEST`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL` (tested), `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Only SP4_NONE state protection is granted, so SET_SSV is NFS4ERR_INVAL (RFC 8881 18.47.3).
- `NFSv4.2:TEST_STATEID`
  - server cases: `Compliance-NFSv4-2.Server.Required.TEST_STATEID`
  - XDR cases: `Compliance-NFSv4-2.Xdr.TEST_STATEID`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
- `NFSv4.2:WANT_DELEGATION`
  - server cases: `Compliance-NFSv4-2.Server.Declined.WANT_DELEGATION`
  - XDR cases: `Compliance-NFSv4-2.Xdr.WANT_DELEGATION`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_ALREADY_WANTED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_RECALLCONFLICT`, `NFS4ERR_RECLAIM_BAD`, `NFS4ERR_RECLAIM_CONFLICT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: With delegations enabled: CLAIM_FH and CLAIM_PREVIOUS; CLAIM_DELEG_PREV_FH is NFS4ERR_NOTSUPP; a refusal is OPEN_DELEGATE_NONE_EXT with a reason (RFC 8881 18.49.3). With delegations off: NFS4ERR_NOTSUPP.
- `NFSv4.2:DESTROY_CLIENTID`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.SessionOps.NotOnlyOp`, `Compliance-NFSv4-2.Server.DESTROY_CLIENTID.Lifecycle`, `Compliance-NFSv4-2.Server.DESTROY_CLIENTID.Busy`
  - client cases: `Compliance-NFSv4-2.Client.Dispose.DestroysState`
  - XDR cases: `Compliance-NFSv4-2.Xdr.DESTROY_CLIENTID`
  - errors: `NFS4ERR_BADXDR` (tested), `NFS4ERR_CLIENTID_BUSY` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_NOT_ONLY_OP` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE_CLIENTID` (tested), `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`
- `NFSv4.2:RECLAIM_COMPLETE`
  - server cases: `Compliance-NFSv4-2.Server.Required.RECLAIM_COMPLETE`
  - XDR cases: `Compliance-NFSv4-2.Xdr.RECLAIM_COMPLETE`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_COMPLETE_ALREADY`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_INVAL`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
- `NFSv4.2:ALLOCATE`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.ALLOCATE.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.ALLOCATE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Through INfsSparse; NFS4ERR_NOTSUPP when the host does not implement it (RFC 7862 13).
- `NFSv4.2:COPY`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.COPY.Success`, `Compliance-NFSv4-2.Server.COPY.InterServerNotSupported`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`, `Compliance-NFSv4-2.Server.COPY.SourceBeyondEof`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.COPY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL` (tested), `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_OFFLOAD_DENIED`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PARTNER_NO_AUTH`, `NFS4ERR_PARTNER_NOTSUPP`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Intra-server synchronous copy through INfsCopyClone; inter-server copy (ca_source_server) and a host without INfsCopyClone are NFS4ERR_NOTSUPP, an error RFC 7862 Table 2 does not list for COPY (the operation is OPTIONAL, RFC 7862 13). The stateids are checked as READ and WRITE check them; SAVED_FH and CURRENT_FH naming the same file, or a source range past the source EOF, is NFS4ERR_INVAL (RFC 7862 15.2.3).
- `NFSv4.2:COPY_NOTIFY`
  - server cases: `Compliance-NFSv4-2.Server.Declined.COPY_NOTIFY`
  - XDR cases: `Compliance-NFSv4-2.Xdr.COPY_NOTIFY`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Inter-server copy is not offered (RFC 7862 15.3; COPYer feature).
- `NFSv4.2:DEALLOCATE`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.DEALLOCATE.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.DEALLOCATE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Through INfsSparse; NFS4ERR_NOTSUPP when the host does not implement it (RFC 7862 13).
- `NFSv4.2:IO_ADVISE`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.IO_ADVISE.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`
  - XDR cases: `Compliance-NFSv4-2.Xdr.IO_ADVISE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Accepted with an empty ior_hints bitmap (no hints followed, RFC 7862 15.5.3).
- `NFSv4.2:LAYOUTERROR`
  - server cases: `Compliance-NFSv4-2.Server.Declined.LAYOUTERROR`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LAYOUTERROR`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:LAYOUTSTATS`
  - server cases: `Compliance-NFSv4-2.Server.Declined.LAYOUTSTATS`
  - XDR cases: `Compliance-NFSv4-2.Xdr.LAYOUTSTATS`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_ISDIR`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_NO_GRACE`, `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_CRED`, `NFS4ERR_WRONG_TYPE`
  - notes: pNFS is not offered (RFC 7862 13, pNFS feature).
- `NFSv4.2:OFFLOAD_CANCEL`
  - server cases: `Compliance-NFSv4-2.Server.Declined.OFFLOAD_CANCEL`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OFFLOAD_CANCEL`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_COMPLETE_ALREADY`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Asynchronous copy is not offered; every COPY is synchronous (RFC 7862 15.8).
- `NFSv4.2:OFFLOAD_STATUS`
  - server cases: `Compliance-NFSv4-2.Server.Declined.OFFLOAD_STATUS`
  - XDR cases: `Compliance-NFSv4-2.Xdr.OFFLOAD_STATUS`
  - errors: `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_COMPLETE_ALREADY`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_EXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Asynchronous copy is not offered; every COPY is synchronous (RFC 7862 15.9).
- `NFSv4.2:READ_PLUS`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.READ_PLUS.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.READ_PLUS`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PARTNER_NO_AUTH`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Through INfsSparse; NFS4ERR_NOTSUPP when the host does not implement it (RFC 7862 13).
- `NFSv4.2:SEEK`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.SEEK.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`, `Compliance-NFSv4-2.Server.SEEK.BeyondEof`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.SEEK`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_EXPIRED`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNION_NOTSUPP`, `NFS4ERR_WRONG_TYPE`
  - notes: Through INfsSparse; NFS4ERR_NOTSUPP when the host does not implement it (RFC 7862 13). An offset past EOF is NFS4ERR_NXIO as RFC 7862 15.11.3 requires, although Table 2 does not list that error for SEEK.
- `NFSv4.2:WRITE_SAME`
  - server cases: `Compliance-NFSv4-2.Server.Declined.WRITE_SAME`
  - XDR cases: `Compliance-NFSv4-2.Xdr.WRITE_SAME`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR`, `NFS4ERR_LOCKED`, `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE`, `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_PNFS_IO_HOLE`, `NFS4ERR_PNFS_NO_LAYOUT`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: Application data blocks are not offered (RFC 7862 15.12; ADB feature).
- `NFSv4.2:CLONE`
  - server cases: `Compliance-NFSv4-2.Server.BADXDR.TruncatedArguments`, `Compliance-NFSv4-2.Server.OP_NOT_IN_SESSION`, `Compliance-NFSv4-2.Server.CLONE.Success`, `Compliance-NFSv4-2.Server.DataOps.NoFileHandle`, `Compliance-NFSv4-2.Server.DataOps.NotSupportedWithoutHost`, `Compliance-NFSv4-2.Server.DataOps.IsDirectory`, `Compliance-NFSv4-2.Server.DataOps.BadStateId`
  - client cases: `Compliance-NFSv4-2.Client.DataOps.Results`, `Compliance-NFSv4-2.Client.DataOps.NotSupported`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CLONE`
  - errors: `NFS4ERR_ACCESS`, `NFS4ERR_ADMIN_REVOKED`, `NFS4ERR_BADXDR` (tested), `NFS4ERR_BAD_STATEID` (tested), `NFS4ERR_DEADSESSION`, `NFS4ERR_DELAY`, `NFS4ERR_DELEG_REVOKED`, `NFS4ERR_DQUOT`, `NFS4ERR_EXPIRED`, `NFS4ERR_FBIG`, `NFS4ERR_FHEXPIRED`, `NFS4ERR_GRACE`, `NFS4ERR_INVAL`, `NFS4ERR_IO`, `NFS4ERR_ISDIR` (tested), `NFS4ERR_MOVED`, `NFS4ERR_NOFILEHANDLE` (tested), `NFS4ERR_NOSPC`, `NFS4ERR_NOTSUPP` (tested), `NFS4ERR_OLD_STATEID`, `NFS4ERR_OPENMODE`, `NFS4ERR_OP_NOT_IN_SESSION` (tested), `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_ROFS`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_STALE`, `NFS4ERR_SYMLINK`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`, `NFS4ERR_XDEV`
  - notes: Through INfsCopyClone; NFS4ERR_NOTSUPP when the host does not implement it. A source range past the source EOF, or overlapping ranges in one file, is NFS4ERR_INVAL (RFC 7862 15.13.3).
- `NFSv4.2:ILLEGAL`
  - server cases: `Compliance-NFSv4-2.Server.ILLEGAL.UndefinedOperation`
  - XDR cases: `Compliance-NFSv4-2.Xdr.ILLEGAL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL` (tested)
  - notes: Undefined operation numbers get an OP_ILLEGAL result with NFS4ERR_OP_ILLEGAL (RFC 8881 15.2, 18.52).
- `NFSv4.2:CB_GETATTR`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_GETATTR`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent for GETATTR of size or change by another client while a write delegation is held (RFC 8881 10.4.3); OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_RECALL`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_RECALL`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent with minor version 2 on conflicting access from another client and on OpenNfsServer.RecallDelegationsAsync (RFC 8881 10.4.4); OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_LAYOUTRECALL`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_LAYOUTRECALL`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADIOMODE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOMATCHING_LAYOUT`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_UNKNOWN_LAYOUTTYPE`, `NFS4ERR_WRONG_TYPE`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_NOTIFY`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_NOTIFY`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_PUSH_DELEG`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_PUSH_DELEG`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REJECT_DELEG`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`, `NFS4ERR_WRONG_TYPE`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_RECALL_ANY`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAny`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_RECALL_ANY`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: Sent when a client or the server reaches its delegation limit (RFC 8881 20.6); OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_RECALLABLE_OBJ_AVAIL`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_RECALLABLE_OBJ_AVAIL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_RECALL_SLOT`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_RECALL_SLOT`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel. The server never shrinks the slot table, so it never needs CB_RECALL_SLOT.
- `NFSv4.2:CB_SEQUENCE`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_SEQUENCE`
  - errors: `NFS4ERR_BADSESSION`, `NFS4ERR_BADSLOT`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_HIGH_SLOT`, `NFS4ERR_CONN_NOT_BOUND_TO_SESSION`, `NFS4ERR_DELAY`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SEQUENCE_POS`, `NFS4ERR_SEQ_FALSE_RETRY`, `NFS4ERR_SEQ_MISORDERED`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The first operation of every CB_COMPOUND the server sends (RFC 8881 20.9); OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_WANTS_CANCELLED`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_WANTS_CANCELLED`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_NOTIFY_LOCK`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_NOTIFY_LOCK`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_NOTIFY_DEVICEID`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_NOTIFY_DEVICEID`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_DELAY`, `NFS4ERR_INVAL`, `NFS4ERR_NOTSUPP`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_OFFLOAD`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_OFFLOAD`
  - errors: `NFS4ERR_BADHANDLE`, `NFS4ERR_BADXDR`, `NFS4ERR_BAD_STATEID`, `NFS4ERR_DELAY`, `NFS4ERR_OP_NOT_IN_SESSION`, `NFS4ERR_REP_TOO_BIG`, `NFS4ERR_REP_TOO_BIG_TO_CACHE`, `NFS4ERR_REQ_TOO_BIG`, `NFS4ERR_RETRY_UNCACHED_REP`, `NFS4ERR_SERVERFAULT`, `NFS4ERR_TOO_MANY_OPS`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_ILLEGAL`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_ILLEGAL`
  - errors: `NFS4ERR_BADXDR`, `NFS4ERR_OP_ILLEGAL`
  - notes: The server offers no layouts, directory delegations, lock notifications, server-side copy callbacks or slot recalls, so it never sends this callback; OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_NULL`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_COMPOUND`
  - notes: The server probes each backchannel with CB_NULL before it grants delegations (RFC 8881 18.36.3); OpenNFS.Client creates no NFSv4.2 backchannel.
- `NFSv4.2:CB_COMPOUND`
  - server cases: `Compliance-NFSv4-2.Deleg.RecallAndGetattr`
  - XDR cases: `Compliance-NFSv4-2.Xdr.CB_COMPOUND`
  - notes: Sent with minor version 2 (RFC 7862 and RFC 8881 20.9); OpenNFS.Client creates no NFSv4.2 backchannel.

</details>

## Known violations

- `RPCSEC_GSS:INTEGRITY_SERVICE` (RFC 2203 5.3.2.2, REQ): The server verifies rpc_gss_integ_data arguments and returns integrity-protected results. The client sends service none only (OpenNfsRpcGssService.Integrity is refused as unsupported).
- `RPCSEC_GSS:PRIVACY_SERVICE` (RFC 2203 5.3.2.3, REQ): The server unwraps rpc_gss_priv_data arguments and wraps the results. The client sends service none only (OpenNfsRpcGssService.Privacy is refused as unsupported).
- `RPCSEC_GSS:CONTEXT_CLEANUP` (RFC 2203 5.4, REC): RpcSecGssInMemoryContextStore keeps a context until DESTROY; it has no LRU or aging. A mechanism that forgets a context (OpenNfsKerberosMechanism ages idle ones by IdleContextLifetime) makes its calls fail with RPCSEC_GSS_CREDPROBLEM, but the store entry stays.
- `RPC-TLS:GSS_CHANNEL_BINDING` (RFC 9289 4.2.1, REQ): RPCSEC_GSS contexts established inside TLS are not bound to the session with the tls-exporter channel binding: IRpcSecGssMechanism and the client's NegotiateAuthentication use carry no channel bindings. The server and client run RPCSEC_GSS over TLS without them.
- `RPC-TLS:AUDIT_LOG` (RFC 9289 6.1, REQ): The server writes an RpcTlsAuditRecord (Established, HandshakeFailed, NotOffered, CleartextRefused, Cleartext) with the listener, peer and negotiated security for every security mode selection. The client exposes the selected security (RpcTlsClientConnection.Security) but writes no audit log.
- `NLMv4:GRANTED` (RFC 1813 6.2, REQ): The server answers a blocking LOCK it cannot grant with NLM4_BLOCKED, but OpenNfsServerApplication wires the no-op granted-callback dispatcher, so NLMPROC4_GRANTED never reaches the client's lock manager when the lock is later granted; the client must poll. A GRANTED sent to this server matches no blocked request and is answered NLM4_DENIED.
- `NLMv4:GRANTED_MSG` (RFC 1813 6.2, REQ): The asynchronous form of the GRANTED callback; never sent (see GRANTED).
- `NLMv4:TEST_RES` (RFC 1813 6.2, REQ): Results the server sends to the client's lock manager after a _MSG request. Never sent: the server runs a TEST_MSG and drops the result, so an asynchronous client never learns it.
- `NLMv4:LOCK_RES` (RFC 1813 6.2, REQ): Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
- `NLMv4:CANCEL_RES` (RFC 1813 6.2, REQ): Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
- `NLMv4:UNLOCK_RES` (RFC 1813 6.2, REQ): Results the server sends to the client's lock manager after a _MSG request. Never sent (see TEST_RES).
