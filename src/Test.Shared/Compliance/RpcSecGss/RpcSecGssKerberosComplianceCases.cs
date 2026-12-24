namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.Kerberos;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Test.Shared.Kerberos;
    using Touchstone.Core;

    /// <summary>
    /// RPCSEC_GSS (RFC 2203) with the managed Kerberos V5 mechanism (<see cref="OpenNfsManagedKerberosMechanism"/>): real
    /// AP-REQ tokens (RFC 4120, RFC 4121 Section 4.1) issued for two realms, refused tickets and keys with the GSS-API
    /// major status RFC 2743 Section 2.2.2 names, clock skew and replay (RFC 4120 Section 3.2.3), the sequence window
    /// (RFC 2203 Section 5.3.3.1) and the RFC 4121 MIC and Wrap tokens of krb5, krb5i and krb5p.
    /// </summary>
    internal static class RpcSecGssKerberosComplianceCases
    {
        internal const string RealmA = "ALPHA.OPENNFS.TEST";
        internal const string RealmB = "BETA.OPENNFS.TEST";

        private const uint Program = KerberosRpcTestClient.MountProgram;
        private const uint Version = KerberosRpcTestClient.MountVersion;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcSecGss;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "KerberosContextCompletesWithApRepAndSeqWindowMic",
                    "A Kerberos V5 AP-REQ for each AES encryption type (RFC 3962, RFC 8009) completes RPCSEC_GSS_INIT with GSS_S_COMPLETE, a KRB_AP_REP that echoes ctime and cusec without an acceptor subkey, and an RFC 4121 MIC of seq_window whose SND_SEQ is the AP-REP's sequence number; without mutual authentication no token is returned (RFC 2203 5.2.3.1, RFC 4120 3.2.4, RFC 4121 4.1, 4.2.6.1)",
                    new[] { "KRB5_CONTEXT_ACCEPTANCE", "RPCSEC_GSS_INIT" }, ContextCompletesAsync),
                ComplianceCases.Server(p, "KerberosBadTicketsGetRfc2743MajorStatus",
                    "A token that is not a GSS-API Kerberos AP-REQ gets GSS_S_DEFECTIVE_TOKEN, another mechanism GSS_S_BAD_MECH, a ticket not yet valid or marked INVALID and an authenticator naming another client GSS_S_DEFECTIVE_CREDENTIAL, an expired ticket GSS_S_CREDENTIALS_EXPIRED, a missing 0x8003 checksum GSS_S_DEFECTIVE_TOKEN, each with the KRB_AP_ERR minor status, a NULL handle and token and a NULL verifier (RFC 2203 5.2.3.1, RFC 2743 2.2.2, RFC 4120 3.2.3, RFC 4121 4.1.1)",
                    new[] { "KRB5_CONTEXT_ACCEPTANCE", "RPCSEC_GSS_INIT" }, BadTicketsAsync,
                    errors: new[] { "KRB5_CONTEXT_ACCEPTANCE:GSS_S_DEFECTIVE_TOKEN", "KRB5_CONTEXT_ACCEPTANCE:GSS_S_BAD_MECH", "KRB5_CONTEXT_ACCEPTANCE:GSS_S_DEFECTIVE_CREDENTIAL", "KRB5_CONTEXT_ACCEPTANCE:GSS_S_CREDENTIALS_EXPIRED" }),
                ComplianceCases.Server(p, "KerberosWrongKeysGetNoCredOrBadSig",
                    "A ticket of a realm, key version or encryption type the server holds no key for gets GSS_S_NO_CRED (KRB_AP_ERR_NOKEY, KRB_AP_ERR_BADKEYVER, KDC_ERR_ETYPE_NOSUPP); a ticket or authenticator that does not decrypt with the key it names gets GSS_S_BAD_SIG (KRB_AP_ERR_MODIFIED) (RFC 2743 2.2.2, RFC 4120 3.2.3)",
                    new[] { "KRB5_CONTEXT_ACCEPTANCE", "KRB5_KEY_SELECTION" }, WrongKeysAsync,
                    errors: new[] { "KRB5_CONTEXT_ACCEPTANCE:GSS_S_NO_CRED", "KRB5_CONTEXT_ACCEPTANCE:GSS_S_BAD_SIG" }),
                ComplianceCases.Server(p, "KerberosClockSkewGetsFailure",
                    "An authenticator whose time is more than the allowed skew ahead of or behind the server gets GSS_S_FAILURE with KRB_AP_ERR_SKEW; one inside the skew completes; the skew is configurable (RFC 4120 3.2.3, RFC 2743 2.2.2)",
                    new[] { "KRB5_CONTEXT_ACCEPTANCE" }, ClockSkewAsync,
                    errors: new[] { "KRB5_CONTEXT_ACCEPTANCE:GSS_S_FAILURE" }),
                ComplianceCases.Server(p, "KerberosReplayedAuthenticatorGetsDuplicateToken",
                    "An AP-REQ whose authenticator was already accepted gets GSS_S_FAILURE | GSS_S_DUPLICATE_TOKEN with KRB_AP_ERR_REPEAT on the same and on another connection, while a fresh authenticator for the same ticket completes (RFC 4120 3.2.3, RFC 2743 2.2.2)",
                    new[] { "KRB5_CONTEXT_ACCEPTANCE" }, ReplayAsync,
                    errors: new[] { "KRB5_CONTEXT_ACCEPTANCE:GSS_S_DUPLICATE_TOKEN" }),
                ComplianceCases.Server(p, "KerberosSequenceWindowAndHeaderChecksum",
                    "With a Kerberos context, a replayed or below-window seq_num gets no reply, out-of-order numbers inside the window are served, seq_num above MAXSEQ gets RPCSEC_GSS_CTXPROBLEM, and a header MIC with the acceptor's direction flag, another context's key or a damaged filler gets RPCSEC_GSS_CREDPROBLEM (RFC 2203 5.3.3.1, 5.3.3.3, RFC 4121 4.2.2, 4.2.6.1)",
                    new[] { "SEQUENCE_WINDOW", "KRB5_PER_MESSAGE_TOKENS", "RPCSEC_GSS_DATA" }, SequenceWindowAsync,
                    errors: new[] { "KRB5_PER_MESSAGE_TOKENS:RPCSEC_GSS_CREDPROBLEM", "RPCSEC_GSS_DATA:RPCSEC_GSS_CTXPROBLEM" }),
                ComplianceCases.Server(p, "KerberosProtectedArgumentsAndResults",
                    "krb5, krb5i and krb5p data calls with each AES type carry RFC 4121 MIC tokens (integrity) and sealed Wrap tokens (privacy, any RRC rotation) both ways; an integrity MIC over other bytes, an unsealed or acceptor-direction Wrap token for privacy, and a body seq_num that differs from the credential's get GARBAGE_ARGS (RFC 2203 5.3.2.2, 5.3.2.3, 5.3.3.4.2, 5.3.3.4.3, RFC 4121 4.2.4, 4.2.5, 4.2.6.2)",
                    new[] { "INTEGRITY_SERVICE", "PRIVACY_SERVICE", "KRB5_PER_MESSAGE_TOKENS" }, ProtectedDataAsync,
                    errors: new[] { "KRB5_PER_MESSAGE_TOKENS:GARBAGE_ARGS" }),
                ComplianceCases.Server(p, "KerberosKeysChosenPerRealmConnectionAndExport",
                    "One server accepts principals of two realms with a key set per realm: the host's acceptor is asked for the ticket's realm, service principal, encryption type and key version with the connection and, after MOUNT MNT or NFSv4.0 SECINFO on that connection, the export; NfsCallerContext carries the client principal, realm and service principal; a principal the acceptor refuses gets GSS_S_FAILURE (RFC 4120 3.2.3, RFC 2203 5.2.3.1)",
                    new[] { "KRB5_KEY_SELECTION", "KRB5_CONTEXT_ACCEPTANCE" }, KeySelectionAsync),
                ComplianceCases.Server(p, "KerberosContextEndsWithTicketOrDestroy",
                    "A Kerberos context ends when its ticket expires and when it is destroyed; its calls then get RPCSEC_GSS_CREDPROBLEM so the client creates a new one (RFC 2203 5.3.3.3, 5.4, RFC 4121 4.1)",
                    new[] { "KRB5_PER_MESSAGE_TOKENS", "RPCSEC_GSS_DESTROY" }, ContextLifetimeAsync),
            };
        }

        /// <summary>
        /// Creates the two-realm acceptor every case uses: realm A and realm B, each with its own service keys.
        /// </summary>
        internal static RecordingKerberosAcceptor CreateAcceptor(KerberosTestRealm realmA, KerberosTestRealm realmB)
        {
            return new RecordingKerberosAcceptor(realmA.CreateKeytab().Concat(realmB.CreateKeytab()));
        }

        private static async Task WithServerAsync(Func<KerberosRpcTestServer, KerberosTestRealm, KerberosTestRealm, RecordingKerberosAcceptor, Task> body, CancellationToken cancellationToken, Action<OpenNfsManagedKerberosMechanismOptions>? configure = null)
        {
            KerberosTestRealm realmA = new KerberosTestRealm(RealmA);
            KerberosTestRealm realmB = new KerberosTestRealm(RealmB);
            RecordingKerberosAcceptor acceptor = CreateAcceptor(realmA, realmB);
            OpenNfsManagedKerberosMechanismOptions options = new OpenNfsManagedKerberosMechanismOptions(acceptor);
            configure?.Invoke(options);
            await using KerberosRpcTestServer server = await KerberosRpcTestServer.StartAsync(options, cancellationToken).ConfigureAwait(false);
            await body(server, realmA, realmB, acceptor).ConfigureAwait(false);
        }

        private static async Task RequireRefusedAsync(RpcComplianceWire wire, byte[] token, RpcSecGssMajorStatus major, uint minor, string subject, CancellationToken cancellationToken)
        {
            opaque_auth? verifier = null;
            RpcSecGssInitResult result = await KerberosRpcTestClient.InitAsync(wire, Program, Version, token, cancellationToken, reply => verifier = reply.Header.body?.rbody?.areply?.verf).ConfigureAwait(false);
            Require(
                result.MajorStatus == major && result.MinorStatus == minor && result.ContextHandle.IsEmpty && result.Token.IsEmpty,
                subject + ": expected gss_major 0x" + ((uint)major).ToString("X8") + " gss_minor 0x" + minor.ToString("X8") + " with a NULL handle and token; got gss_major 0x" + ((uint)result.MajorStatus).ToString("X8") + " gss_minor 0x" + result.MinorStatus.ToString("X8") + ", handle " + result.ContextHandle.Length + " bytes, token " + result.Token.Length + " bytes.");
            Require(
                verifier is null || ((verifier.flavor ?? auth_flavor.AUTH_NONE) == auth_flavor.AUTH_NONE && (verifier.body is null || verifier.body.Length == 0)),
                subject + ": a failed creation must carry the NULL verifier (RFC 2203 Section 5.2.3.1).");
        }

        private static uint Minor(KerberosErrorCode code)
        {
            return OpenNfsManagedKerberosMechanism.GetMinorStatus((int)code);
        }

        private static Task ContextCompletesAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                foreach (KerberosEncryptionType type in KerberosTestRealm.AesTypes)
                {
                    KerberosTestContext context = KerberosTestContext.Create(realmA.Issue("alice", type));
                    RpcSecGssInitResult result = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, context, cancellationToken).ConfigureAwait(false);
                    Require(result.SequenceWindow > 0 && result.MinorStatus == 0, type + ": seq_window " + result.SequenceWindow + ", gss_minor " + result.MinorStatus);
                    uint sequence = 1;
                    RpcMessageEnvelope reply = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, result.ContextHandle, sequence, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                    KerberosRpcTestClient.Unprotect(context, reply, RpcSecGssService.None, sequence, type + " NULL with krb5");
                }

                // RFC 4121 Section 4.1: without mutual authentication there is no AP-REP and the context completes at once.
                KerberosTestContext oneWay = KerberosTestContext.Create(realmA.Issue("alice"), mutual: false);
                RpcSecGssInitResult oneWayResult = await KerberosRpcTestClient.InitAsync(wire, Program, Version, oneWay.Token, cancellationToken).ConfigureAwait(false);
                Require(oneWayResult.MajorStatus == RpcSecGssMajorStatus.Complete && !oneWayResult.ContextHandle.IsEmpty && oneWayResult.Token.IsEmpty, "Without mutual authentication INIT must complete with no token; got gss_major " + oneWayResult.MajorStatus + ", token " + oneWayResult.Token.Length + " bytes.");

                // MIT krb5 always sends an initiator subkey; a context without one keys its tokens with the session key.
                KerberosTestContext noSubkey = KerberosTestContext.Create(realmB.Issue("bob"), useSubkey: false);
                RpcSecGssInitResult noSubkeyResult = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, noSubkey, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope protectedReply = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(noSubkey, KerberosRpcTestClient.NextXid(), Program, Version, KerberosRpcTestClient.MountProcedureExport, noSubkeyResult.ContextHandle, 1, RpcSecGssService.Privacy, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                KerberosRpcTestClient.Unprotect(noSubkey, protectedReply, RpcSecGssService.Privacy, 1, "EXPORT with krb5p keyed by the session key");
            }, cancellationToken);
        }

        private static Task BadTicketsAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                DateTimeOffset now = DateTimeOffset.UtcNow;
                await RequireRefusedAsync(wire, Encoding.ASCII.GetBytes("not a GSS-API token"), RpcSecGssMajorStatus.DefectiveToken, 0, "a token that is not GSS-API framed", cancellationToken).ConfigureAwait(false);

                KerberosTestContext good = KerberosTestContext.Create(realmA.Issue("alice"));
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), mechanismOid: "1.3.6.1.5.5.2").Token, RpcSecGssMajorStatus.BadMechanism, 0, "an AP-REQ framed with the SPNEGO OID", cancellationToken).ConfigureAwait(false);
                KerberosGssToken.Unwrap(good.Token, out string _, out ushort _, out ReadOnlyMemory<byte> apRequest);
                await RequireRefusedAsync(wire, KerberosGssToken.Wrap(KerberosGssToken.TokenIdApReply, apRequest.Span), RpcSecGssMajorStatus.DefectiveToken, Minor(KerberosErrorCode.MessageType), "an AP-REQ with the KRB_AP_REP TOK_ID", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosGssToken.Wrap(KerberosGssToken.TokenIdApRequest, apRequest.Span.Slice(0, apRequest.Length / 2)), RpcSecGssMajorStatus.DefectiveToken, Minor(KerberosErrorCode.Generic), "a truncated AP-REQ", cancellationToken).ConfigureAwait(false);

                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", startTime: now.AddHours(1))).Token, RpcSecGssMajorStatus.DefectiveCredential, Minor(KerberosErrorCode.TicketNotYetValid), "a ticket that starts in an hour", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", flags: 0x01000000)).Token, RpcSecGssMajorStatus.DefectiveCredential, Minor(KerberosErrorCode.TicketNotYetValid), "a ticket with the INVALID flag", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", endTime: now.AddHours(-1))).Token, RpcSecGssMajorStatus.CredentialsExpired, Minor(KerberosErrorCode.TicketExpired), "a ticket that expired an hour ago", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), clientNameOverride: "eve").Token, RpcSecGssMajorStatus.DefectiveCredential, Minor(KerberosErrorCode.BadMatch), "an authenticator naming another client", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), includeChecksum: false).Token, RpcSecGssMajorStatus.DefectiveToken, Minor(KerberosErrorCode.InappropriateChecksum), "an authenticator without the 0x8003 checksum", cancellationToken).ConfigureAwait(false);

                // The refusals left the connection usable.
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, good, cancellationToken).ConfigureAwait(false);
                Require(server.Mechanism.ContextCount == 1, "Refused creations must keep no context; the mechanism holds " + server.Mechanism.ContextCount + ".");
            }, cancellationToken);
        }

        private static async Task WrongKeysAsync(CancellationToken cancellationToken)
        {
            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                KerberosKey otherKey = new KerberosKey(KerberosEncryptionType.Aes256CtsHmacSha196, KerberosCryptography.GenerateRandomKey(KerberosEncryptionType.Aes256CtsHmacSha196), KerberosTestRealm.KeyVersion);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", serviceKeyOverride: otherKey)).Token, RpcSecGssMajorStatus.BadSignature, Minor(KerberosErrorCode.Modified), "a ticket encrypted in another key of the same type and version", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", tamper: true)).Token, RpcSecGssMajorStatus.BadSignature, Minor(KerberosErrorCode.Modified), "a ticket with a damaged ciphertext", cancellationToken).ConfigureAwait(false);
                KerberosKey sessionLike = new KerberosKey(KerberosEncryptionType.Aes256CtsHmacSha196, KerberosCryptography.GenerateRandomKey(KerberosEncryptionType.Aes256CtsHmacSha196));
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), authenticatorKeyOverride: sessionLike).Token, RpcSecGssMajorStatus.BadSignature, Minor(KerberosErrorCode.Modified), "an authenticator encrypted in a key other than the session key", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", keyVersionOverride: 7)).Token, RpcSecGssMajorStatus.NoCredentials, Minor(KerberosErrorCode.BadKeyVersion), "a ticket of key version 7 when the server holds version 2", cancellationToken).ConfigureAwait(false);
                KerberosTestRealm gamma = new KerberosTestRealm("GAMMA.OPENNFS.TEST");
                await RequireRefusedAsync(wire, KerberosTestContext.Create(gamma.Issue("alice")).Token, RpcSecGssMajorStatus.NoCredentials, Minor(KerberosErrorCode.NoKey), "a ticket of a realm the server holds no key for", cancellationToken).ConfigureAwait(false);

                // Realm B's keys never decrypt a realm A ticket: a realm A ticket encrypted in realm B's key is refused.
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", serviceKeyOverride: realmB.GetServiceKey(KerberosEncryptionType.Aes256CtsHmacSha196))).Token, RpcSecGssMajorStatus.BadSignature, Minor(KerberosErrorCode.Modified), "a realm A ticket encrypted in realm B's key", cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice", KerberosEncryptionType.Aes128CtsHmacSha256128)).Token, RpcSecGssMajorStatus.NoCredentials, Minor(KerberosErrorCode.EncryptionTypeNotSupported), "an aes128-cts-hmac-sha256-128 ticket when only aes256-cts-hmac-sha1-96 is enabled", cancellationToken).ConfigureAwait(false);
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, KerberosTestContext.Create(realmA.Issue("alice", KerberosEncryptionType.Aes256CtsHmacSha196)), cancellationToken).ConfigureAwait(false);
            }, cancellationToken, options => options.EncryptionTypes = new[] { KerberosEncryptionType.Aes256CtsHmacSha196 }).ConfigureAwait(false);
        }

        private static async Task ClockSkewAsync(CancellationToken cancellationToken)
        {
            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), clockOffset: TimeSpan.FromMinutes(6)).Token, RpcSecGssMajorStatus.Failure, Minor(KerberosErrorCode.Skew), "an authenticator six minutes ahead (skew five minutes)", cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmB.Issue("bob"), clockOffset: TimeSpan.FromMinutes(-6)).Token, RpcSecGssMajorStatus.Failure, Minor(KerberosErrorCode.Skew), "an authenticator six minutes behind (skew five minutes)", cancellationToken).ConfigureAwait(false);
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, KerberosTestContext.Create(realmA.Issue("alice"), clockOffset: TimeSpan.FromMinutes(4)), cancellationToken).ConfigureAwait(false);
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, KerberosTestContext.Create(realmB.Issue("bob"), clockOffset: TimeSpan.FromMinutes(-4)), cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue("alice"), clockOffset: TimeSpan.FromMinutes(2)).Token, RpcSecGssMajorStatus.Failure, Minor(KerberosErrorCode.Skew), "an authenticator two minutes ahead with MaximumClockSkew one minute", cancellationToken).ConfigureAwait(false);
            }, cancellationToken, options => options.MaximumClockSkew = TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        }

        private static Task ReplayAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                await using RpcComplianceWire other = await RpcComplianceWire.ConnectAsync(server.NfsPort, cancellationToken).ConfigureAwait(false);
                KerberosTestTicket ticket = realmA.Issue("alice");
                KerberosTestContext first = KerberosTestContext.Create(ticket);
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, first, cancellationToken).ConfigureAwait(false);
                RpcSecGssMajorStatus duplicate = RpcSecGssMajorStatus.Failure | RpcSecGssMajorStatus.DuplicateToken;
                await RequireRefusedAsync(wire, first.Token, duplicate, Minor(KerberosErrorCode.Replay), "the same AP-REQ again on the same connection", cancellationToken).ConfigureAwait(false);
                opaque_auth? verifier = null;
                RpcSecGssInitResult elsewhere = await KerberosRpcTestClient.InitAsync(other, KerberosRpcTestClient.NfsProgram, KerberosRpcTestClient.NfsVersion, first.Token, cancellationToken, reply => verifier = reply.Header.body?.rbody?.areply?.verf).ConfigureAwait(false);
                Require(elsewhere.MajorStatus == duplicate && elsewhere.MinorStatus == Minor(KerberosErrorCode.Replay) && elsewhere.ContextHandle.IsEmpty, "The same AP-REQ on another connection and listener must be refused as a replay; got gss_major 0x" + ((uint)elsewhere.MajorStatus).ToString("X8") + ".");
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, KerberosTestContext.Create(ticket), cancellationToken).ConfigureAwait(false);
            }, cancellationToken);
        }

        private static Task SequenceWindowAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                KerberosTestContext context = KerberosTestContext.Create(realmA.Issue("alice"));
                RpcSecGssInitResult result = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, context, cancellationToken).ConfigureAwait(false);
                ReadOnlyMemory<byte> handle = result.ContextHandle;
                uint window = result.SequenceWindow;
                uint highest = window + 100U;
                uint inside = highest - (window / 2U);
                uint below = highest - window;

                async Task AcceptedAsync(uint sequence)
                {
                    RpcMessageEnvelope reply = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, sequence, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                    KerberosRpcTestClient.Unprotect(context, reply, RpcSecGssService.None, sequence, "NULL with seq_num " + sequence);
                }

                Task DiscardedAsync(uint sequence, string subject)
                {
                    return KerberosRpcTestClient.RequireDiscardedAsync(wire, KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, sequence, RpcSecGssService.None, Array.Empty<byte>()), Program, Version, subject, cancellationToken);
                }

                await AcceptedAsync(highest).ConfigureAwait(false);
                await AcceptedAsync(inside).ConfigureAwait(false);
                await DiscardedAsync(highest, "a replay of seq_num " + highest).ConfigureAwait(false);
                await DiscardedAsync(inside, "a replay of seq_num " + inside).ConfigureAwait(false);
                await DiscardedAsync(below, "seq_num " + below + ", below the " + window + "-wide window ending at " + highest).ConfigureAwait(false);
                await AcceptedAsync(below + 1U).ConfigureAwait(false);

                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, 0x80000000U, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA with seq_num above MAXSEQ", auth_stat.RPCSEC_GSS_CTXPROBLEM);

                // RFC 4121 Section 4.2.2: a MIC token carrying SentByAcceptor did not come from the initiator.
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, highest + 1U, RpcSecGssService.None, Array.Empty<byte>(), headerMicOverride: input => KerberosPerMessageToken.GetMic(context.ContextKey.EncryptionType, context.ContextKey.KeyValue, sentByAcceptor: true, acceptorSubkey: false, 0, input)), cancellationToken).ConfigureAwait(false),
                    "a header MIC with the SentByAcceptor flag", auth_stat.RPCSEC_GSS_CREDPROBLEM);

                KerberosTestContext stranger = KerberosTestContext.Create(realmB.Issue("bob"));
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, highest + 2U, RpcSecGssService.None, Array.Empty<byte>(), headerMicOverride: input => stranger.GetMic(input)), cancellationToken).ConfigureAwait(false),
                    "a header MIC made with another context's key", auth_stat.RPCSEC_GSS_CREDPROBLEM);

                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, handle, highest + 3U, RpcSecGssService.None, Array.Empty<byte>(), headerMicOverride: input =>
                    {
                        byte[] mic = context.GetMic(input);
                        mic[5] = 0x00;
                        return mic;
                    }), cancellationToken).ConfigureAwait(false),
                    "a header MIC whose filler is not FF", auth_stat.RPCSEC_GSS_CREDPROBLEM);

                // The rejected numbers did not move the window: the next good call is served.
                await AcceptedAsync(highest + 4U).ConfigureAwait(false);
            }, cancellationToken);
        }

        private static Task ProtectedDataAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                foreach (KerberosEncryptionType type in KerberosTestRealm.AesTypes)
                {
                    KerberosTestContext context = KerberosTestContext.Create(realmB.Issue("bob", type));
                    RpcSecGssInitResult result = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, context, cancellationToken).ConfigureAwait(false);
                    uint sequence = 0;
                    foreach (RpcSecGssService service in new[] { RpcSecGssService.None, RpcSecGssService.Integrity, RpcSecGssService.Privacy })
                    {
                        sequence++;
                        RpcMessageEnvelope reply = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, KerberosRpcTestClient.MountProcedureExport, result.ContextHandle, sequence, service, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                        byte[] exports = KerberosRpcTestClient.Unprotect(context, reply, service, sequence, type + " EXPORT with " + service);
                        Require(Encoding.ASCII.GetString(exports).Contains("/data", StringComparison.Ordinal), type + " " + service + ": the EXPORT results do not list /data.");
                    }

                    // RFC 4121 Section 4.2.5: a receiver accepts any RRC; Windows rotates by 28 octets.
                    sequence++;
                    byte[] sequenced = KerberosRpcTestClient.Sequenced(sequence, Array.Empty<byte>());
                    byte[] rotated = Rotate(context.Wrap(sequenced), 28);
                    RpcMessageEnvelope rotatedReply = await wire.CallAsync(CreateRawPrivacyCall(context, result.ContextHandle, sequence, rotated), cancellationToken).ConfigureAwait(false);
                    KerberosRpcTestClient.Unprotect(context, rotatedReply, RpcSecGssService.Privacy, sequence, type + " EXPORT with a Wrap token rotated by RRC 28");
                }

                KerberosTestContext tamper = KerberosTestContext.Create(realmA.Issue("alice"));
                RpcSecGssInitResult tamperResult = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, tamper, cancellationToken).ConfigureAwait(false);
                ReadOnlyMemory<byte> handle = tamperResult.ContextHandle;

                byte[] body = KerberosRpcTestClient.Sequenced(1, Array.Empty<byte>());
                byte[] integrity = RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(body, tamper.GetMic(KerberosRpcTestClient.Sequenced(99, Array.Empty<byte>()))));
                await RequireSealedGarbageAsync(wire, tamper, CreateRawCall(tamper, handle, 1, RpcSecGssService.Integrity, integrity), 1, "an integrity body whose MIC covers other bytes", cancellationToken).ConfigureAwait(false);

                byte[] unsealed = MakeUnsealedWrap(tamper, KerberosRpcTestClient.Sequenced(2, Array.Empty<byte>()));
                await RequireSealedGarbageAsync(wire, tamper, CreateRawPrivacyCall(tamper, handle, 2, unsealed), 2, "a privacy body in an unsealed Wrap token", cancellationToken).ConfigureAwait(false);

                byte[] wrongDirection = KerberosPerMessageToken.Wrap(tamper.ContextKey.EncryptionType, tamper.ContextKey.KeyValue, sentByAcceptor: true, acceptorSubkey: false, 0, KerberosRpcTestClient.Sequenced(3, Array.Empty<byte>()));
                await RequireSealedGarbageAsync(wire, tamper, CreateRawPrivacyCall(tamper, handle, 3, wrongDirection), 3, "a privacy body in a Wrap token with the acceptor's flag and key usage", cancellationToken).ConfigureAwait(false);

                byte[] mismatched = KerberosRpcTestClient.Protect(tamper, RpcSecGssService.Privacy, 40, Array.Empty<byte>());
                await RequireSealedGarbageAsync(wire, tamper, CreateRawCall(tamper, handle, 4, RpcSecGssService.Privacy, mismatched), 4, "a privacy body whose seq_num differs from the credential's", cancellationToken).ConfigureAwait(false);
            }, cancellationToken);
        }

        private static async Task RequireSealedGarbageAsync(RpcComplianceWire wire, KerberosTestContext context, RpcMessageEnvelope call, uint sequence, string subject, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await wire.CallAsync(call, cancellationToken).ConfigureAwait(false);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.GARBAGE_ARGS, subject);
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            Require(verifier?.flavor == auth_flavor.RPCSEC_GSS && verifier.body is not null && context.VerifyAcceptorMic(KerberosRpcTestClient.EncodeUInt32(sequence), verifier.body), subject + ": the GARBAGE_ARGS reply must carry the acceptor's MIC of seq_num (RFC 2203 Section 5.3.3.2).");
        }

        private static RpcMessageEnvelope CreateRawPrivacyCall(KerberosTestContext context, ReadOnlyMemory<byte> handle, uint sequence, byte[] wrapToken)
        {
            return CreateRawCall(context, handle, sequence, RpcSecGssService.Privacy, RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(wrapToken)));
        }

        private static RpcMessageEnvelope CreateRawCall(KerberosTestContext context, ReadOnlyMemory<byte> handle, uint sequence, RpcSecGssService service, byte[] payload)
        {
            uint xid = KerberosRpcTestClient.NextXid();
            opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(RpcSecGssProtocolConstants.Version, RpcSecGssProcedure.Data, sequence, service, handle));
            RpcMessageEnvelope unsigned = RpcMessageFactory.CreateCall(xid, Program, Version, KerberosRpcTestClient.MountProcedureExport, credential, RpcAuthenticationCodec.CreateNone(), payload);
            byte[] checksum = context.GetMic(RpcSecGssVerifierCodec.WriteCallHeaderChecksumInput(unsigned.Header));
            return RpcMessageFactory.CreateCall(xid, Program, Version, KerberosRpcTestClient.MountProcedureExport, credential, RpcSecGssVerifierCodec.WriteCallVerifier(checksum), payload);
        }

        /// <summary>
        /// Rotates the part of a Wrap token after its 16-octet header right by <paramref name="count"/> octets and records
        /// the count in RRC (RFC 4121 Section 4.2.5).
        /// </summary>
        internal static byte[] Rotate(byte[] token, int count)
        {
            byte[] rotated = (byte[])token.Clone();
            int length = token.Length - 16;
            int shift = count % length;
            for (int index = 0; index < length; index++)
            {
                rotated[16 + ((index + shift) % length)] = token[16 + index];
            }

            BinaryPrimitives.WriteUInt16BigEndian(rotated.AsSpan(6, 2), (ushort)count);
            return rotated;
        }

        /// <summary>
        /// An initiator Wrap token without confidentiality (RFC 4121 Section 4.2.4): plaintext and checksum in clear.
        /// </summary>
        internal static byte[] MakeUnsealedWrap(KerberosTestContext context, byte[] plaintext)
        {
            byte[] header = new byte[16];
            header[0] = 0x05;
            header[1] = 0x04;
            header[2] = 0x00;
            header[3] = 0xFF;
            byte[] input = new byte[plaintext.Length + 16];
            plaintext.CopyTo(input, 0);
            header.CopyTo(input, plaintext.Length);
            byte[] checksum = KerberosCryptography.ComputeChecksum(context.ContextKey.EncryptionType, context.ContextKey.KeyValue, KerberosPerMessageToken.KeyUsageInitiatorSeal, input);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4, 2), (ushort)checksum.Length);
            byte[] token = new byte[16 + plaintext.Length + checksum.Length];
            header.CopyTo(token, 0);
            plaintext.CopyTo(token, 16);
            checksum.CopyTo(token, 16 + plaintext.Length);
            return token;
        }

        private static Task KeySelectionAsync(CancellationToken cancellationToken)
        {
            return WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);

                // MOUNT MNT /other with AUTH_SYS first: the context created next on this connection learns the export.
                uint mntXid = KerberosRpcTestClient.NextXid();
                RpcMessageEnvelope mnt = await wire.CallAsync(RpcMessageFactory.CreateCall(mntXid, Program, Version, KerberosRpcTestClient.MountProcedureMnt, HardeningDecodeHarness.CreateAuthSys(), RpcAuthenticationCodec.CreateNone(), KerberosRpcTestClient.EncodeDirPath("/other")), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(mnt, accept_stat.SUCCESS, "MNT /other with AUTH_SYS");

                KerberosTestContext alice = KerberosTestContext.Create(realmA.Issue("alice", KerberosEncryptionType.Aes128CtsHmacSha196));
                await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, alice, cancellationToken).ConfigureAwait(false);
                KerberosTestContext carol = KerberosTestContext.Create(realmB.Issue("carol", KerberosEncryptionType.Aes256CtsHmacSha384192));
                RpcSecGssInitResult carolContext = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, carol, cancellationToken).ConfigureAwait(false);

                OpenNfsKerberosKeyRequest[] requests = acceptor.KeyRequests.ToArray();
                Require(requests.Length == 2, "Expected two key requests, got " + requests.Length + ".");
                OpenNfsKerberosKeyRequest first = requests[0];
                OpenNfsKerberosKeyRequest second = requests[1];
                Require(first.ServiceRealm == RealmA && first.EncryptionType == KerberosEncryptionType.Aes128CtsHmacSha196 && first.KeyVersionNumber == KerberosTestRealm.KeyVersion && first.ServiceName.ToString() == "nfs/" + KerberosTestRealm.ServiceHost, "The first key request names " + first + " " + first.EncryptionType + " kvno " + first.KeyVersionNumber + ".");
                Require(second.ServiceRealm == RealmB && second.EncryptionType == KerberosEncryptionType.Aes256CtsHmacSha384192, "The second key request names " + second + " " + second.EncryptionType + ".");
                Require(first.LocalEndPoint?.Port == server.MountPort && first.RemoteEndPoint is not null, "The key request must carry the connection (local port " + first.LocalEndPoint?.Port + ", expected " + server.MountPort + ").");
                Require(first.ExportHint == "/other" && second.ExportHint == "/other", "After MNT /other on the connection the key requests must name the export; got '" + first.ExportHint + "' and '" + second.ExportHint + "'.");

                OpenNfsKerberosPrincipalContext[] principals = acceptor.Principals.ToArray();
                Require(principals.Length == 2 && principals[0].ClientPrincipal == "alice@" + RealmA && principals[1].ClientPrincipal == "carol@" + RealmB && principals[1].ServicePrincipal == "nfs/" + KerberosTestRealm.ServiceHost + "@" + RealmB, "The acceptor was asked about " + string.Join(", ", principals.Select(principal => principal.ClientPrincipal)) + ".");

                // A krb5p MNT /data with carol's context reaches the file system with her principal and realm.
                while (server.FileSystem.Callers.TryDequeue(out NfsCallerContext? _))
                {
                }

                RpcMessageEnvelope mounted = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(carol, KerberosRpcTestClient.NextXid(), Program, Version, KerberosRpcTestClient.MountProcedureMnt, carolContext.ContextHandle, 1, RpcSecGssService.Privacy, KerberosRpcTestClient.EncodeDirPath("/data")), cancellationToken).ConfigureAwait(false);
                byte[] mountResult = KerberosRpcTestClient.Unprotect(carol, mounted, RpcSecGssService.Privacy, 1, "MNT /data with krb5p");
                Require(mountResult.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(mountResult) == 0, "MNT /data with krb5p did not return MNT3_OK.");
                NfsCallerContext? caller = server.FileSystem.Callers.ToArray().FirstOrDefault(candidate => candidate.AuthFlavor == NfsAuthFlavor.RpcSecGss);
                Require(caller is not null, "The file system saw no RPCSEC_GSS caller for MNT /data.");
                Require(
                    caller!.GssPrincipal == "carol@" + RealmB && caller.GssPrincipalName == "carol" && caller.GssRealm == RealmB && caller.GssServicePrincipal == "nfs/" + KerberosTestRealm.ServiceHost + "@" + RealmB && caller.GssService == NfsGssServiceLevel.Privacy,
                    "NfsCallerContext carried principal '" + caller.GssPrincipal + "', name '" + caller.GssPrincipalName + "', realm '" + caller.GssRealm + "', service '" + caller.GssServicePrincipal + "', level " + caller.GssService + ".");

                // A principal the host refuses.
                await RequireRefusedAsync(wire, KerberosTestContext.Create(realmA.Issue(RecordingKerberosAcceptor.RefusedPrincipal)).Token, RpcSecGssMajorStatus.Failure, 0, "a principal the acceptor refuses", cancellationToken).ConfigureAwait(false);

                // NFSv4.0 SECINFO (RFC 7530 Section 16.31) names the export too: a context created after it on that connection gets the hint.
                await using RpcComplianceWire v40 = await RpcComplianceWire.ConnectAsync(server.Nfs40Port, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope secinfo = await v40.CallAsync(RpcMessageFactory.CreateCall(KerberosRpcTestClient.NextXid(), 100003U, 4U, HardeningGssNfs40Payloads.CompoundProcedure, HardeningDecodeHarness.CreateAuthSys(), RpcAuthenticationCodec.CreateNone(), HardeningGssNfs40Payloads.SecurityInfo("hello.txt")), cancellationToken).ConfigureAwait(false);
                TransportSuiteSupport.RequireAccepted(secinfo, accept_stat.SUCCESS, "NFSv4.0 PUTROOTFH, SECINFO hello.txt with AUTH_SYS");
                HardeningGssNfs40Payloads.ReadSecurityInfo(secinfo.ProcedurePayload.ToArray());
                await KerberosRpcTestClient.EstablishAsync(v40, 100003U, 4U, KerberosTestContext.Create(realmB.Issue("carol")), cancellationToken).ConfigureAwait(false);
                OpenNfsKerberosKeyRequest afterSecinfo = acceptor.KeyRequests.ToArray().Last();
                Require(afterSecinfo.ExportHint == "/data" && afterSecinfo.LocalEndPoint?.Port == server.Nfs40Port, "After NFSv4.0 PUTROOTFH (the /data root), SECINFO hello.txt the key request must name /data on the NFSv4.0 connection; got '" + afterSecinfo.ExportHint + "' on port " + afterSecinfo.LocalEndPoint?.Port + ".");

                // A fresh connection has no export hint.
                await using RpcComplianceWire fresh = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                await KerberosRpcTestClient.EstablishAsync(fresh, Program, Version, KerberosTestContext.Create(realmA.Issue("alice")), cancellationToken).ConfigureAwait(false);
                OpenNfsKerberosKeyRequest last = acceptor.KeyRequests.ToArray().Last();
                Require(last.ExportHint is null, "A connection that named no export must give no export hint; got '" + last.ExportHint + "'.");
            }, cancellationToken);
        }

        private static async Task ContextLifetimeAsync(CancellationToken cancellationToken)
        {
            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                KerberosTestContext context = KerberosTestContext.Create(realmA.Issue("alice"));
                RpcSecGssInitResult result = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, context, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope destroyed = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, result.ContextHandle, 1, RpcSecGssService.None, Array.Empty<byte>(), RpcSecGssProcedure.Destroy), cancellationToken).ConfigureAwait(false);
                KerberosRpcTestClient.Unprotect(context, destroyed, RpcSecGssService.None, 1, "DESTROY");
                Require(server.Mechanism.ContextCount == 0, "DESTROY must delete the Kerberos context; the mechanism holds " + server.Mechanism.ContextCount + ".");
                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, result.ContextHandle, 2, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA after DESTROY", auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }, cancellationToken).ConfigureAwait(false);

            await WithServerAsync(async (server, realmA, realmB, acceptor) =>
            {
                await using RpcComplianceWire wire = await RpcComplianceWire.ConnectAsync(server.MountPort, cancellationToken).ConfigureAwait(false);
                DateTimeOffset end = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3);
                KerberosTestContext context = KerberosTestContext.Create(realmA.Issue("alice", endTime: end));
                RpcSecGssInitResult result = await KerberosRpcTestClient.EstablishAsync(wire, Program, Version, context, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope before = await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, result.ContextHandle, 1, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false);
                KerberosRpcTestClient.Unprotect(context, before, RpcSecGssService.None, 1, "NULL before the ticket expires");
                TimeSpan wait = end + TimeSpan.FromSeconds(2) - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1.5);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                RpcComplianceWire.RequireAuthError(
                    await wire.CallAsync(KerberosRpcTestClient.CreateDataCall(context, KerberosRpcTestClient.NextXid(), Program, Version, 0, result.ContextHandle, 2, RpcSecGssService.None, Array.Empty<byte>()), cancellationToken).ConfigureAwait(false),
                    "DATA after the ticket expired", auth_stat.RPCSEC_GSS_CREDPROBLEM);
            }, cancellationToken, options => options.MaximumClockSkew = TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
