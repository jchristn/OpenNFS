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
            string? gssRealm = null;
            string? gssPrincipalName = null;
            string? gssServicePrincipal = null;
            NfsGssServiceLevel? gssService = null;

            // The connection-level RPCSEC_GSS filter authenticated the call before dispatch (RFC 2203 Section 5.3.3.1).
            authenticatedCall ??= flavor == NfsAuthFlavor.RpcSecGss ? RpcSecGssCallScope.Current : null;
            if (authenticatedCall is not null)
            {
                gssPrincipal = string.IsNullOrEmpty(authenticatedCall.Context?.InitiatorPrincipal) ? null : authenticatedCall.Context!.InitiatorPrincipal;
                gssService = MapService(authenticatedCall.Credential.Service);
                if (gssPrincipal is not null)
                {
                    SplitPrincipal(gssPrincipal, authenticatedCall.Context?.InitiatorRealm, out gssPrincipalName, out gssRealm);
                }

                gssServicePrincipal = string.IsNullOrEmpty(authenticatedCall.Context?.ServicePrincipal) ? null : authenticatedCall.Context!.ServicePrincipal;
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
                cancellationToken: cancellationToken)
            {
                GssRealm = gssRealm,
                GssPrincipalName = gssPrincipalName,
                GssServicePrincipal = gssServicePrincipal,
                Connection = connection,
            };
        }

        /// <summary>
        /// Splits <c>name@REALM</c> at the last unescaped <c>@</c> (RFC 1964 Section 2.1.1 escapes a literal <c>@</c> in a
        /// component as <c>\@</c>). A realm the mechanism reported wins over the parsed one.
        /// </summary>
        internal static void SplitPrincipal(string principal, string? reportedRealm, out string name, out string? realm)
        {
            int separator = -1;
            for (int index = principal.Length - 1; index >= 0; index--)
            {
                if (principal[index] != '@')
                {
                    continue;
                }

                int backslashes = 0;
                for (int back = index - 1; back >= 0 && principal[back] == '\\'; back--)
                {
                    backslashes++;
                }

                if (backslashes % 2 == 0)
                {
                    separator = index;
                    break;
                }
            }

            name = separator >= 0 ? principal.Substring(0, separator) : principal;
            realm = !string.IsNullOrEmpty(reportedRealm)
                ? reportedRealm
                : separator >= 0 && separator < principal.Length - 1 ? principal.Substring(separator + 1) : null;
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
