namespace OpenNFS.Server.Responses
{
    /// <summary>
    /// Response context for <c>INfsObjectIdentity.GetParentAsync</c>.
    /// </summary>
    public sealed class NfsGetParentResponse
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGetParentResponse"/> class.
        /// </summary>
        /// <param name="parent">
        /// Path information of the parent directory (its <see cref="NfsPathInfo.Path"/> is the parent's source identifier),
        /// or <c>null</c> when the object is the export root or has no parent inside the export.
        /// </param>
        public NfsGetParentResponse(NfsPathInfo? parent)
        {
            Parent = parent;
        }

        /// <summary>
        /// Gets the path information of the parent directory, or <c>null</c> when the object has no parent inside the export.
        /// </summary>
        public NfsPathInfo? Parent { get; }
    }
}
