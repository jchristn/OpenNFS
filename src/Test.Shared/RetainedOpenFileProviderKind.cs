namespace Test.Shared
{
    /// <summary>
    /// The persistent filehandle provider a retained-open-file case runs with.
    /// </summary>
    internal enum RetainedOpenFileProviderKind
    {
        /// <summary>
        /// <c>DurableFileHandleProvider</c>.
        /// </summary>
        Durable = 0,

        /// <summary>
        /// <c>PersistentMappingHandleProvider</c>.
        /// </summary>
        PersistentMapping = 1,
    }
}
