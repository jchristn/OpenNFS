namespace OpenNFS.Server.Internal
{
    /// <summary>
    /// Implemented by every host request type so the host-facing decorators can attach the ambient caller context.
    /// </summary>
    internal interface INfsCallerBearingRequest
    {
        void AttachCaller(NfsCallerContext caller);
    }
}
