namespace OpenNFS.Server.Internal
{
    using System;
    using System.IO;
    using System.Threading;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Builds <see cref="NfsCallerContext"/> values from inbound RPC call envelopes. Every protocol path calls
    /// <see cref="Create"/> once per call and enters the result with <see cref="NfsCallerContextScope"/>.
    /// </summary>
    internal static class NfsCallerContextFactory
    {
        internal static NfsCallerContext Create(
            RpcMessageEnvelope request,
            RpcSecGssAuthenticatedCall? authenticatedCall,
            int protocolVersion,
            int minorVersion,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            RpcConnectionInfo? connection = request.Connection;
            NfsTransportKind transport = NfsTransportKind.Tcp;
            if (connection is not null)
            {
                if (connection.IsTls)
                {
                    transport = NfsTransportKind.Tls;
                }
                else if (connection.Protocol == RpcTransportProtocol.Udp)
                {
                    transport = NfsTransportKind.Udp;
                }
            }

            opaque_auth? credential = request.Header.body?.cbody?.cred;
            NfsAuthFlavor flavor = credential?.flavor is null
                ? NfsAuthFlavor.None
                : (NfsAuthFlavor)(uint)credential.flavor.Value;

            NfsAuthSysCredential? authSys = null;
            if (flavor == NfsAuthFlavor.Sys && credential is not null)
            {
                authSys = TryReadAuthSys(credential);
            }

            string? gssPrincipal = null;
            NfsGssServiceLevel? gssService = null;

            // The connection-level RPCSEC_GSS filter authenticated the call before dispatch (RFC 2203 Section 5.3.3.1).
            authenticatedCall ??= flavor == NfsAuthFlavor.RpcSecGss ? RpcSecGssCallScope.Current : null;
            if (authenticatedCall is not null)
            {
                gssPrincipal = string.IsNullOrEmpty(authenticatedCall.Context?.InitiatorPrincipal) ? null : authenticatedCall.Context!.InitiatorPrincipal;
                gssService = MapService(authenticatedCall.Credential.Service);
            }

            return new NfsCallerContext(
                transport,
                connection?.RemoteEndPoint,
                connection?.LocalEndPoint,
                flavor,
                protocolVersion,
                minorVersion,
                authSys,
                gssPrincipal,
                gssService,
                connection?.ClientCertificate,
                sessionId: null,
                clientId: null,
                cancellationToken: cancellationToken);
        }

        private static NfsAuthSysCredential? TryReadAuthSys(opaque_auth credential)
        {
            try
            {
                authsys_parms parameters = RpcAuthenticationCodec.ReadSystem(credential);
                return new NfsAuthSysCredential(
                    parameters.stamp,
                    parameters.machinename,
                    parameters.uid,
                    parameters.gid,
                    parameters.gids);
            }
            catch (Exception exception) when (exception is InvalidDataException || exception is XdrDataException || exception is ArgumentException)
            {
                return null;
            }
        }

        private static NfsGssServiceLevel? MapService(RpcSecGssService service)
        {
            switch (service)
            {
                case RpcSecGssService.None:
                    return NfsGssServiceLevel.None;
                case RpcSecGssService.Integrity:
                    return NfsGssServiceLevel.Integrity;
                case RpcSecGssService.Privacy:
                    return NfsGssServiceLevel.Privacy;
                default:
                    return null;
            }
        }
    }
}
