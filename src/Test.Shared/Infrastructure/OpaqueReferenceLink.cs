namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// A directory entry of <see cref="OpaqueIdentityReferenceFileSystem"/>.
    /// </summary>
    internal sealed class OpaqueReferenceLink
    {
        internal OpaqueReferenceLink(string name, string childId, ulong cookie)
        {
            Name = name;
            ChildId = childId;
            Cookie = cookie;
        }

        internal string Name { get; }

        internal string ChildId { get; }

        internal ulong Cookie { get; }
    }
}
