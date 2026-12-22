namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// What a raw read from the server produced.
    /// </summary>
    internal enum HardeningReadOutcome
    {
        /// <summary>A whole reply record arrived.</summary>
        Reply,

        /// <summary>The server closed the connection.</summary>
        Closed,

        /// <summary>Nothing arrived within the timeout.</summary>
        Silent,
    }
}
