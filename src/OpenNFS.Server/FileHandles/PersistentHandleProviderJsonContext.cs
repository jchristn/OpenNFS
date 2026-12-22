namespace OpenNFS.Server.FileHandles
{
    using System.Text.Json.Serialization;

    /// <summary>
    /// Source-generated JSON metadata for the persisted filehandle mapping file, so the provider
    /// works under trimming and native AOT without reflection-based serialization.
    /// </summary>
    [JsonSerializable(typeof(PersistentHandleProviderState))]
    internal sealed partial class PersistentHandleProviderJsonContext : JsonSerializerContext
    {
    }
}
