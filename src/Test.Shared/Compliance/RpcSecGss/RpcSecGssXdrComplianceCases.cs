namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using Touchstone.Core;

    /// <summary>
    /// XDR cases for the RPCSEC_GSS types (RFC 2203 Section 5): rpc_gss_cred_t, rpc_gss_init_arg, rpc_gss_init_res,
    /// rpc_gss_integ_data and rpc_gss_priv_data.
    /// </summary>
    internal static class RpcSecGssXdrComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.RpcSecGss;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Xdr(p, "CredentialRoundTripsForEveryProcedure",
                    "rpc_gss_cred_t (version, gss_proc, seq_num, service, handle<>) encodes as four words and a padded opaque for DATA, INIT, CONTINUE_INIT and DESTROY; an unknown gss_proc or service and a truncated body do not decode (RFC 2203 5)",
                    new[] { "RPCSEC_GSS_DATA", "RPCSEC_GSS_INIT", "RPCSEC_GSS_CONTINUE_INIT", "RPCSEC_GSS_DESTROY" }, CredentialAsync),
                ComplianceCases.Xdr(p, "InitArgumentsAndResultRoundTrip",
                    "rpc_gss_init_arg is gss_token<>; rpc_gss_init_res is handle<>, gss_major, gss_minor, seq_window, gss_token<> (RFC 2203 5.2.2, 5.2.3.1)",
                    new[] { "RPCSEC_GSS_INIT", "RPCSEC_GSS_CONTINUE_INIT" }, InitAsync),
                ComplianceCases.Xdr(p, "IntegrityAndPrivacyDataRoundTrip",
                    "rpc_gss_integ_data is databody_integ<> and checksum<>, databody_integ starting with seq_num; rpc_gss_priv_data is databody_priv<> (RFC 2203 5.3.2.2, 5.3.2.3)",
                    new[] { "RPCSEC_GSS_DATA" }, ProtectedDataAsync),
                ComplianceCases.Xdr(p, "DestroyArgumentsAndResultsAreVoid",
                    "RPCSEC_GSS_DESTROY is a NULLPROC call with no arguments and a reply with no results (RFC 2203 5.4)",
                    new[] { "RPCSEC_GSS_DESTROY" }, DestroyAsync),
            };
        }

        private static Task CredentialAsync(CancellationToken cancellationToken)
        {
            foreach (RpcSecGssProcedure procedure in new[] { RpcSecGssProcedure.Data, RpcSecGssProcedure.Init, RpcSecGssProcedure.ContinueInit, RpcSecGssProcedure.Destroy })
            {
                byte[] handle = procedure == RpcSecGssProcedure.Init ? Array.Empty<byte>() : new byte[] { 0xAA, 0xBB, 0xCC };
                opaque_auth credential = RpcSecGssCredentialCodec.Write(new RpcSecGssCredentialBody(1, procedure, 7, RpcSecGssService.Integrity, handle));
                byte[] expected = handle.Length == 0
                    ? RpcBindComplianceXdr.Words(1, (uint)procedure, 7, 2, 0)
                    : RpcBindComplianceXdr.Words(1, (uint)procedure, 7, 2, 3, 0xAABBCC00);
                Require(credential.flavor == auth_flavor.RPCSEC_GSS && credential.body!.SequenceEqual(expected), procedure + " credential encoded as " + Convert.ToHexString(credential.body ?? Array.Empty<byte>()));
                RpcSecGssCredentialBody decoded = RpcSecGssCredentialCodec.Read(credential);
                Require(decoded.Version == 1 && decoded.Procedure == procedure && decoded.SequenceNumber == 7 && decoded.Service == RpcSecGssService.Integrity && decoded.ContextHandle.Span.SequenceEqual(handle), procedure + " credential did not decode back");
            }

            RequireRejected(RpcBindComplianceXdr.Words(1, 4, 0, 1, 0), "gss_proc 4");
            RequireRejected(RpcBindComplianceXdr.Words(1, 0, 0, 4, 0), "service 4");
            RequireRejected(RpcBindComplianceXdr.Words(1, 0, 0), "a truncated credential");
            return Task.CompletedTask;
        }

        private static Task InitAsync(CancellationToken cancellationToken)
        {
            byte[] arguments = RpcSecGssInitArgumentsCodec.Write(new RpcSecGssInitArguments(new byte[] { 1, 2, 3, 4, 5 }));
            Require(arguments.SequenceEqual(RpcBindComplianceXdr.Words(5, 0x01020304, 0x05000000)), "rpc_gss_init_arg encoded as " + Convert.ToHexString(arguments));
            Require(RpcSecGssInitArgumentsCodec.Read(arguments).Token.Length == 5, "rpc_gss_init_arg did not decode back");
            RpcSecGssInitResult result = new RpcSecGssInitResult(new byte[] { 9, 9 }, RpcSecGssMajorStatus.ContinueNeeded, 3, 32, new byte[] { 7 });
            byte[] encoded = RpcSecGssInitResultCodec.Write(result);
            Require(encoded.SequenceEqual(RpcBindComplianceXdr.Words(2, 0x09090000, 1, 3, 32, 1, 0x07000000)), "rpc_gss_init_res encoded as " + Convert.ToHexString(encoded));
            RpcSecGssInitResult decoded = RpcSecGssInitResultCodec.Read(encoded);
            Require(decoded.MajorStatus == RpcSecGssMajorStatus.ContinueNeeded && decoded.MinorStatus == 3 && decoded.SequenceWindow == 32 && decoded.Token.Length == 1 && decoded.ContextHandle.Length == 2, "rpc_gss_init_res did not decode back");
            return Task.CompletedTask;
        }

        private static Task ProtectedDataAsync(CancellationToken cancellationToken)
        {
            byte[] sequenced = RpcSecGssComplianceClient.Sequenced(5, new byte[] { 0xDE, 0xAD });
            byte[] integrity = RpcSecGssIntegrityDataCodec.Write(new RpcSecGssIntegrityData(sequenced, new byte[] { 1, 2, 3, 4 }));
            Require(integrity.SequenceEqual(RpcBindComplianceXdr.Words(6, 5, 0xDEAD0000, 4, 0x01020304)), "rpc_gss_integ_data encoded as " + Convert.ToHexString(integrity));
            RpcSecGssIntegrityData integrityBack = RpcSecGssIntegrityDataCodec.Read(integrity);
            Require(integrityBack.SequencedPayload.Span.SequenceEqual(sequenced) && integrityBack.Checksum.Length == 4, "rpc_gss_integ_data did not decode back");
            byte[] privacy = RpcSecGssPrivacyDataCodec.Write(new RpcSecGssPrivacyData(new byte[] { 0x11, 0x22, 0x33 }));
            Require(privacy.SequenceEqual(RpcBindComplianceXdr.Words(3, 0x11223300)), "rpc_gss_priv_data encoded as " + Convert.ToHexString(privacy));
            Require(RpcSecGssPrivacyDataCodec.Read(privacy).WrappedPayload.Length == 3, "rpc_gss_priv_data did not decode back");
            return Task.CompletedTask;
        }

        private static Task DestroyAsync(CancellationToken cancellationToken)
        {
            byte[] handle = new byte[] { 1 };
            OpenNFS.Rpc.RpcMessages.RpcMessageEnvelope call = RpcSecGssComplianceClient.CreateDataCall(1, 100003, 3, 0, handle, 9, RpcSecGssService.None, Array.Empty<byte>(), gssProcedure: RpcSecGssProcedure.Destroy);
            OpenNFS.Rpc.RpcMessages.RpcMessageEnvelope decoded = OpenNFS.Rpc.RpcMessages.RpcMessageCodec.Decode(OpenNFS.Rpc.RpcMessages.RpcMessageCodec.Encode(call));
            Require(decoded.Header.body?.cbody?.proc == 0 && decoded.ProcedurePayload.Length == 0, "DESTROY is not a NULLPROC call without arguments");
            Require(RpcSecGssCredentialCodec.Read(decoded.Header.body!.cbody!.cred!).Procedure == RpcSecGssProcedure.Destroy, "DESTROY credential did not survive the wire");
            return Task.CompletedTask;
        }

        private static void RequireRejected(byte[] body, string subject)
        {
            try
            {
                RpcSecGssCredentialCodec.Read(new opaque_auth { flavor = auth_flavor.RPCSEC_GSS, body = body });
            }
            catch (RpcSecGssCodecException)
            {
                return;
            }

            throw new InvalidOperationException("A credential with " + subject + " decoded.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message + ".");
            }
        }
    }
}
