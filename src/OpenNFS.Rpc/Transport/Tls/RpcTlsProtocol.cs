namespace OpenNFS.Rpc.Transport.Tls
{
    using System;
    using System.Collections.Generic;
    using System.Net.Security;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Wire constants and message rules of RPC-with-TLS (RFC 9289 Section 4.1 and Section 5).
    /// </summary>
    internal static class RpcTlsProtocol
    {
        internal const uint NullProcedure = 0;

        internal static readonly byte[] StartTlsVerifierBody = Encoding.ASCII.GetBytes("STARTTLS");

        internal static readonly SslApplicationProtocol SunRpcApplicationProtocol = new SslApplicationProtocol(RpcTlsServerOptions.ApplicationProtocolName);

        /// <summary>
        /// The only TLS version RFC 9289 Section 5 allows: TLS 1.3 (no later version exists in the platform enumeration).
        /// </summary>
        internal const SslProtocols AllowedProtocols = SslProtocols.Tls13;

        internal static bool UsesAuthTls(RpcMessageEnvelope request)
        {
            return request.Header.body?.cbody?.cred?.flavor == auth_flavor.AUTH_TLS;
        }

        /// <summary>
        /// Returns true when the call is a well-formed AUTH_TLS probe: the NULL procedure, a zero-length AUTH_TLS credential,
        /// and a zero-length AUTH_NONE verifier (RFC 9289 Section 4.1).
        /// </summary>
        internal static bool IsWellFormedProbe(RpcMessageEnvelope request)
        {
            call_body? call = request.Header.body?.cbody;
            if (call is null || call.cred?.flavor != auth_flavor.AUTH_TLS || call.proc != NullProcedure)
            {
                return false;
            }

            if ((call.cred.body?.Length ?? 0) != 0)
            {
                return false;
            }

            return (call.verf?.flavor ?? auth_flavor.AUTH_NONE) == auth_flavor.AUTH_NONE && (call.verf?.body?.Length ?? 0) == 0;
        }

        internal static RpcMessageEnvelope CreateStartTlsReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.SUCCESS,
                verifier: new opaque_auth
                {
                    flavor = auth_flavor.AUTH_NONE,
                    body = (byte[])StartTlsVerifierBody.Clone(),
                });
        }

        internal static RpcMessageEnvelope CreateNotOfferedReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.SUCCESS);
        }

        internal static RpcMessageEnvelope CreateBadCredentialReply(uint xid)
        {
            return RpcMessageFactory.CreateRejectedReply(
                xid: xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: auth_stat.AUTH_BADCRED);
        }

        internal static RpcMessageEnvelope CreateTooWeakReply(uint xid)
        {
            return RpcMessageFactory.CreateRejectedReply(
                xid: xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: auth_stat.AUTH_TOOWEAK);
        }

        internal static RpcMessageEnvelope CreateProbe(uint xid, uint program, uint version)
        {
            return RpcMessageFactory.CreateCall(
                xid: xid,
                program: program,
                version: version,
                procedure: NullProcedure,
                credential: new opaque_auth
                {
                    flavor = auth_flavor.AUTH_TLS,
                    body = Array.Empty<byte>(),
                },
                verifier: RpcAuthenticationCodec.CreateNone());
        }

        /// <summary>
        /// Returns true when a probe reply grants the upgrade: MSG_ACCEPTED with an AUTH_NONE verifier whose body is the
        /// STARTTLS token. The accept_stat does not matter (RFC 9289 Section 4.1).
        /// </summary>
        internal static bool IsStartTlsGranted(RpcMessageEnvelope reply, uint expectedXid)
        {
            if (reply.Header.xid != expectedXid)
            {
                return false;
            }

            reply_body? body = reply.Header.body?.rbody;
            if (reply.Header.body?.mtype != msg_type.REPLY || body?.stat != reply_stat.MSG_ACCEPTED)
            {
                return false;
            }

            opaque_auth? verifier = body.areply?.verf;
            if (verifier?.flavor != auth_flavor.AUTH_NONE || verifier.body is null)
            {
                return false;
            }

            return verifier.body.AsSpan().SequenceEqual(StartTlsVerifierBody);
        }

        internal static SslServerAuthenticationOptions CreateServerAuthenticationOptions(
            RpcTlsServerOptions options,
            string? remoteEndpoint)
        {
            SslServerAuthenticationOptions authentication = new SslServerAuthenticationOptions
            {
                EnabledSslProtocols = AllowedProtocols,
                ApplicationProtocols = new List<SslApplicationProtocol> { SunRpcApplicationProtocol },
                ClientCertificateRequired = true,
                AllowRenegotiation = false,
                EncryptionPolicy = EncryptionPolicy.RequireEncryption,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (sender, certificate, chain, errors) =>
                    ValidateClientCertificate(options, certificate, chain, errors, remoteEndpoint),
            };

            if (options.ServerCertificateChain is { Count: > 0 })
            {
                authentication.ServerCertificateContext = SslStreamCertificateContext.Create(
                    options.ServerCertificate,
                    options.ServerCertificateChain,
                    offline: true);
            }
            else
            {
                authentication.ServerCertificate = options.ServerCertificate;
            }

            if (options.ClientCertificateChainPolicy is not null)
            {
                authentication.CertificateChainPolicy = options.ClientCertificateChainPolicy;
            }

            return authentication;
        }

        internal static SslClientAuthenticationOptions CreateClientAuthenticationOptions(RpcTlsClientOptions options)
        {
            SslClientAuthenticationOptions authentication = new SslClientAuthenticationOptions
            {
                TargetHost = options.TargetHost,
                EnabledSslProtocols = AllowedProtocols,
                ApplicationProtocols = new List<SslApplicationProtocol> { SunRpcApplicationProtocol },
                AllowRenegotiation = false,
                EncryptionPolicy = EncryptionPolicy.RequireEncryption,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            };

            if (options.ClientCertificate is not null)
            {
                authentication.ClientCertificates = new X509CertificateCollection { options.ClientCertificate };
                authentication.LocalCertificateSelectionCallback = (sender, host, local, remote, issuers) => options.ClientCertificate;
            }

            if (options.ServerCertificateChainPolicy is not null)
            {
                authentication.CertificateChainPolicy = options.ServerCertificateChainPolicy;
            }

            if (options.ServerCertificateValidator is not null)
            {
                authentication.RemoteCertificateValidationCallback = options.ServerCertificateValidator;
            }

            return authentication;
        }

        private static bool ValidateClientCertificate(
            RpcTlsServerOptions options,
            X509Certificate? certificate,
            X509Chain? chain,
            SslPolicyErrors errors,
            string? remoteEndpoint)
        {
            if (certificate is null)
            {
                return options.ClientCertificateMode == RpcTlsClientCertificateMode.Optional;
            }

            X509Certificate2 certificate2 = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
            if (options.ClientCertificateValidator is null)
            {
                return errors == SslPolicyErrors.None;
            }

            try
            {
                return options.ClientCertificateValidator(
                    new RpcTlsClientCertificateValidationContext(certificate2, chain, errors, remoteEndpoint));
            }
            catch (Exception)
            {
                // RFC 9289 Section 4.2: if authorization of the peer cannot be decided, the association is rejected.
                return false;
            }
        }
    }
}
