namespace OpenNFS.Server.FileHandles
{
    /// <summary>
    /// One component of a host source path as the durable filehandle store keeps it: the separator that came before the
    /// name in the host's path (empty for a first component such as a drive) and the name.
    /// </summary>
    internal sealed class DurableHandlePathSegment
    {
        internal DurableHandlePathSegment(string separator, string name)
        {
            Separator = separator;
            Name = name;
        }

        internal string Separator { get; }

        internal string Name { get; }
    }
}
