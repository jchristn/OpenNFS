namespace Test.Shared.Compliance
{
    using OpenNFS.Client.Sessions;

    /// <summary>
    /// A callback handler that overrides nothing, so every callback gets the base class default. Stateless.
    /// </summary>
    internal sealed class NfsV41DefaultCallbackHandler : OpenNfsV41CallbackHandler
    {
    }
}
