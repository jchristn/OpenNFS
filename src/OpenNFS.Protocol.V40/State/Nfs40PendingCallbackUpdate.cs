namespace OpenNFS.Protocol.V40.State
{
    using System;
    using OpenNFS.Server;

    /// <summary>
    /// The unconfirmed { v, x, c, k, t } record of RFC 7530 16.33.5 that SETCLIENTID leaves beside a confirmed record
    /// with the same verifier and client ID: a callback update that SETCLIENTID_CONFIRM applies (RFC 7530 16.34.5).
    /// </summary>
    internal sealed class Nfs40PendingCallbackUpdate
    {
        internal Nfs40PendingCallbackUpdate(
            byte[] confirmVerifier,
            string principal,
            uint callbackProgram,
            uint callbackIdent,
            string callbackNetId,
            string callbackAddress)
        {
            ConfirmVerifier = confirmVerifier.AsSpan().ToArray();
            Principal = principal;
            CallbackProgram = callbackProgram;
            CallbackIdent = callbackIdent;
            CallbackNetId = callbackNetId;
            CallbackAddress = callbackAddress;
        }

        internal string CallbackAddress { get; }

        internal uint CallbackIdent { get; }

        internal string CallbackNetId { get; }

        internal uint CallbackProgram { get; }

        internal byte[] ConfirmVerifier { get; }

        internal string Principal { get; }

        /// <summary>Gets or sets the AUTH_SYS credential of the SETCLIENTID, used on the callback path; null for AUTH_NONE.</summary>
        internal NfsAuthSysCredential? CallbackCredential { get; set; }

        /// <summary>Gets or sets a value indicating whether the SETCLIENTID used RPCSEC_GSS.</summary>
        internal bool CallbackRequiresGss { get; set; }
    }
}
