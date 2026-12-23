namespace Test.Shared.Compliance
{
    /// <summary>
    /// How one side (server or client) of OpenNFS handles a catalog entry.
    /// </summary>
    internal enum ComplianceImplementation
    {
        /// <summary>The side implements the entry.</summary>
        Implemented,

        /// <summary>
        /// The side does not implement the entry and answers it with the error the specification names for that case
        /// (<see cref="ComplianceEntry.DeclinedError"/>), for example NFS4ERR_NOTSUPP for an OPTIONAL or MNI operation.
        /// </summary>
        Declined,

        /// <summary>
        /// The side does not implement the entry although the specification requires it. Every such entry is a known
        /// violation, listed in docs/compliance-matrix.md with its reason.
        /// </summary>
        Missing,

        /// <summary>The entry does not apply to this side (for example a server procedure for the client of another program).</summary>
        NotApplicable,
    }
}
