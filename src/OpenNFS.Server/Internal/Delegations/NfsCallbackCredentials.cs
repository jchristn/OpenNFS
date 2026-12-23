namespace OpenNFS.Server.Internal.Delegations
{
    using System;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Credentials and reply checks for server-to-client callback calls (RFC 7530 Section 3.3.3, RFC 8881 Section 2.10.8.3).
    /// </summary>
    internal static class NfsCallbackCredentials
    {
        /// <summary>
        /// Builds the credential of a callback: AUTH_SYS with the uid, gid and groups the client used, or AUTH_NONE.
        /// </summary>
        internal static opaque_auth Create(NfsAuthSysCredential? authSys)
        {
            if (authSys is null)
            {
                return RpcAuthenticationCodec.CreateNone();
            }

            uint[] groups = new uint[authSys.AuxiliaryGids.Count];
            for (int index = 0; index < groups.Length; index++)
            {
                groups[index] = authSys.AuxiliaryGids[index];
            }

            return RpcAuthenticationCodec.CreateSystem(new authsys_parms
            {
                stamp = unchecked((uint)Environment.TickCount),
                machinename = string.IsNullOrEmpty(authSys.MachineName) ? "opennfs" : authSys.MachineName,
                uid = authSys.Uid,
                gid = authSys.Gid,
                gids = groups,
            });
        }

        /// <summary>
        /// Returns true when the reply is MSG_ACCEPTED with SUCCESS, so its payload holds the procedure results.
        /// </summary>
        internal static bool IsSuccess(RpcMessageEnvelope reply)
        {
            ArgumentNullException.ThrowIfNull(reply);
            reply_body? body = reply.Header.body?.rbody;
            return body?.stat == reply_stat.MSG_ACCEPTED
                && body.areply?.reply_data?.stat == accept_stat.SUCCESS;
        }
    }
}
