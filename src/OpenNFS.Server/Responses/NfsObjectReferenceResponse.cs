namespace OpenNFS.Server.Responses
{
    /// <summary>
    /// Response context for <c>INfsObjectIdentity.RetainObjectAsync</c> and <c>INfsObjectIdentity.ReleaseObjectAsync</c>.
    /// It carries no data; completing the task acknowledges the notification.
    /// </summary>
    public sealed class NfsObjectReferenceResponse
    {
        /// <summary>
        /// Gets a shared acknowledged instance.
        /// </summary>
        public static NfsObjectReferenceResponse Acknowledged { get; } = new NfsObjectReferenceResponse();

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsObjectReferenceResponse"/> class.
        /// </summary>
        public NfsObjectReferenceResponse()
        {
        }
    }
}
