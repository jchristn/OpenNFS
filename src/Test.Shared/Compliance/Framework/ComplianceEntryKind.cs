namespace Test.Shared.Compliance
{
    /// <summary>
    /// What a compliance catalog entry describes.
    /// </summary>
    internal enum ComplianceEntryKind
    {
        /// <summary>An RPC procedure of an ONC RPC program (NFSv3, MOUNT, NLM, NSM, rpcbind, RPCSEC_GSS control).</summary>
        Procedure,

        /// <summary>A COMPOUND operation of NFSv4.x (RFC 7530 Section 16, RFC 8881 Section 18, RFC 7862 Section 15).</summary>
        Operation,

        /// <summary>A CB_COMPOUND callback operation of NFSv4.x (RFC 7530 Section 16.2, RFC 8881 Section 20, RFC 7862 Section 16).</summary>
        CallbackOperation,

        /// <summary>A callback procedure of an ONC RPC program (for example CB_NULL, CB_COMPOUND, NLM_GRANTED, SM_NOTIFY).</summary>
        CallbackProcedure,

        /// <summary>A protocol rule that is not a single procedure (for example RPC PROG_MISMATCH, record marking, STARTTLS).</summary>
        Behavior,
    }
}
