namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Runs RPCSEC_GSS in front of every program a listener serves, so MOUNT, NFSv3, NLM, NSM and every NFSv4 minor version
    /// (including the single NFS port, whose router reads the COMPOUND minor version from the unwrapped arguments) share
    /// one implementation of RFC 2203: control procedures are answered here, replays are dropped, the dispatcher sees the
    /// unwrapped arguments and the authenticated call (<see cref="RpcSecGssCallScope"/>), and its reply is sealed here.
    /// </summary>
    /// <remarks>Thread safe. Calls with any other credential flavor go to the handler untouched.</remarks>
    internal sealed class RpcSecGssServerFilter
    {
        private readonly RpcSecGssAuthenticator _Authenticator;
        private readonly IRpcSecGssMechanism? _Mechanism;

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssServerFilter"/> class.
        /// </summary>
        /// <param name="authenticator">The authenticator; it holds the context store.</param>
        /// <param name="mechanism">The registered mechanism, or <c>null</c> to refuse RPCSEC_GSS with <c>AUTH_TOOWEAK</c>.</param>
        internal RpcSecGssServerFilter(RpcSecGssAuthenticator authenticator, IRpcSecGssMechanism? mechanism)
        {
            ArgumentNullException.ThrowIfNull(authenticator);
            _Authenticator = authenticator;
            _Mechanism = mechanism;
            if (mechanism is not null && authenticator.ContextStore is RpcSecGssInMemoryContextStore store)
            {
                store.EvictionCallback = handle => ReleaseEvicted(mechanism, handle);
            }
        }

        /// <summary>
        /// Gets the authenticator.
        /// </summary>
        internal RpcSecGssAuthenticator Authenticator => _Authenticator;

        /// <summary>
        /// Gets the registered mechanism, or <c>null</c>.
        /// </summary>
        internal IRpcSecGssMechanism? Mechanism => _Mechanism;

        /// <summary>
        /// Processes one call: RPCSEC_GSS calls go through RFC 2203, everything else straight to <paramref name="handler"/>.
        /// </summary>
        /// <param name="request">The call.</param>
        /// <param name="connectionIdentity">The connection identity passed to the handler.</param>
        /// <param name="handler">The listener's request handler.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>The reply, or <see cref="RpcNoReply.Instance"/> when nothing must be sent.</returns>
        internal async Task<RpcMessageEnvelope> DispatchAsync(
            RpcMessageEnvelope request,
            string connectionIdentity,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(handler);

            if (request.Header.body?.mtype != msg_type.CALL || request.Header.body.cbody?.cred?.flavor != auth_flavor.RPCSEC_GSS)
            {
                return await handler(request, connectionIdentity, cancellationToken).ConfigureAwait(false);
            }

            RpcSecGssCallDisposition disposition = await RpcSecGssCallProcessor.ProcessAsync(request, _Authenticator, _Mechanism, cancellationToken).ConfigureAwait(false);
            if (disposition.IsDiscarded)
            {
                return RpcNoReply.Instance;
            }

            if (!disposition.ContinueProcessing)
            {
                return disposition.Reply!;
            }

            RpcSecGssAuthenticatedCall? authenticatedCall = disposition.AuthenticatedCall;
            if (authenticatedCall is null || _Mechanism is null)
            {
                // Not reachable for an RPCSEC_GSS credential: the processor authenticates or answers every one.
                return RpcMessageFactory.CreateRejectedReply(xid: request.Header.xid, status: reject_stat.AUTH_ERROR, authenticationStatus: auth_stat.AUTH_BADCRED);
            }

            RpcMessageEnvelope reply;
            RpcSecGssCallScope.Current = authenticatedCall;
            try
            {
                reply = await handler(disposition.ApplyTo(request), connectionIdentity, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // The connection loop would answer SYSTEM_ERR; answer it here so it carries the RPCSEC_GSS verifier.
                reply = RpcMessageFactory.CreateAcceptedReply(xid: request.Header.xid, status: accept_stat.SYSTEM_ERR);
            }
            finally
            {
                RpcSecGssCallScope.Current = null;
            }

            if (RpcNoReply.IsNoReply(reply))
            {
                return reply;
            }

            RpcMessageEnvelope? sealedReply = await RpcSecGssCallProcessor.SealReplyAsync(authenticatedCall, reply, _Mechanism, cancellationToken).ConfigureAwait(false);
            return sealedReply ?? RpcNoReply.Instance;
        }

        private static void ReleaseEvicted(IRpcSecGssMechanism mechanism, byte[] handle)
        {
            try
            {
                Task release = mechanism.DeleteSecurityContextAsync(handle, CancellationToken.None).AsTask();
                _ = release.ContinueWith(
                    completed => _ = completed.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            catch (Exception)
            {
                // The evicted context is gone from the store; a mechanism that cannot release it ages it out itself.
            }
        }
    }
}
