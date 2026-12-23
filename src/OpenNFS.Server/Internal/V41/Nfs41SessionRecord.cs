namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Protocol.V41.Sessions;

    /// <summary>
    /// A session (RFC 8881 Section 2.10): channel attributes, the fore-channel slot table, and the
    /// connections bound to its fore channel and backchannel.
    /// </summary>
    internal sealed class Nfs41SessionRecord
    {
        internal Nfs41SessionRecord(
            byte[] sessionId,
            Nfs41ClientRecord client,
            Nfs41ChannelAttributes foreChannel,
            Nfs41ChannelAttributes backChannel,
            uint flags,
            uint callbackProgram,
            callback_sec_parms4[] callbackSecurity)
        {
            ArgumentNullException.ThrowIfNull(sessionId);
            ArgumentNullException.ThrowIfNull(client);
            ArgumentNullException.ThrowIfNull(foreChannel);
            ArgumentNullException.ThrowIfNull(backChannel);
            SessionId = sessionId;
            Key = Convert.ToHexString(sessionId);
            Client = client;
            ForeChannel = foreChannel;
            BackChannel = backChannel;
            Flags = flags;
            CallbackProgram = callbackProgram;
            CallbackSecurity = callbackSecurity ?? Array.Empty<callback_sec_parms4>();
            Slots = new Nfs41ServerSlot[foreChannel.MaximumRequests];
            for (int index = 0; index < Slots.Length; index++)
            {
                Slots[index] = new Nfs41ServerSlot();
            }
        }

        internal byte[] SessionId { get; }

        internal string Key { get; }

        internal Nfs41ClientRecord Client { get; }

        internal Nfs41ChannelAttributes ForeChannel { get; }

        internal Nfs41ChannelAttributes BackChannel { get; }

        internal uint Flags { get; }

        internal uint CallbackProgram { get; set; }

        internal callback_sec_parms4[] CallbackSecurity { get; set; }

        internal Nfs41ServerSlot[] Slots { get; }

        internal HashSet<string> ForeConnections { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal HashSet<string> BackConnections { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>True once the client asked for a backchannel (CREATE_SESSION or BIND_CONN_TO_SESSION).</summary>
        internal bool WantsBackchannel { get; set; }

        internal int ActiveRequests { get; set; }

        /// <summary>Reply-cache bytes this session reserved from NfsStateLimits.MaximumSessionReplyCacheBytes.</summary>
        internal long ReplyCacheReservation { get; set; }
    }
}
