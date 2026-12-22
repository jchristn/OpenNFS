namespace Test.Shared
{
    /// <summary>
    /// What the decode-hardening COMPOUND oracle expects of a fuzzed request.
    /// </summary>
    internal enum HardeningDecodeCompoundFailureKind
    {
        /// <summary>
        /// Every declared operation decodes.
        /// </summary>
        None,

        /// <summary>
        /// The COMPOUND header cannot be decoded or bytes follow the last declared operation: GARBAGE_ARGS.
        /// </summary>
        GarbageArgs,

        /// <summary>
        /// The minor version is not the one the handler serves: NFS4ERR_MINOR_VERS_MISMATCH with no results.
        /// </summary>
        MinorVersionMismatch,

        /// <summary>
        /// An operation cannot be decoded: NFS4ERR_BADXDR.
        /// </summary>
        BadXdr,

        /// <summary>
        /// An operation number is outside the minor version: OP_ILLEGAL with NFS4ERR_OP_ILLEGAL.
        /// </summary>
        OpIllegal,

        /// <summary>
        /// PUTFH of a handle longer than NFS4_FHSIZE: NFS4ERR_BADHANDLE.
        /// </summary>
        BadHandle,

        /// <summary>
        /// More operations than the server decodes in one COMPOUND: NFS4ERR_RESOURCE.
        /// </summary>
        Resource,
    }
}
