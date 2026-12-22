namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Server;

    /// <summary>
    /// One object of <see cref="OpaqueIdentityReferenceFileSystem"/>.
    /// </summary>
    internal sealed class OpaqueReferenceNode
    {
        internal OpaqueReferenceNode(string id, NfsPathKind kind, DateTimeOffset createdUtc)
        {
            Id = id;
            Kind = kind;
            AccessTimeUtc = createdUtc;
            ModificationTimeUtc = createdUtc;
            ChangeTimeUtc = createdUtc;
        }

        internal string Id { get; }

        internal NfsPathKind Kind { get; }

        internal string? ParentId { get; set; }

        internal string? Name { get; set; }

        internal bool IsLinked { get; set; }

        internal int RetainCount { get; set; }

        internal byte[] Data { get; set; } = Array.Empty<byte>();

        internal string SymbolicLinkTarget { get; set; } = string.Empty;

        internal uint Mode { get; set; } = 0x1A4U;

        internal DateTimeOffset AccessTimeUtc { get; set; }

        internal DateTimeOffset ModificationTimeUtc { get; set; }

        internal DateTimeOffset ChangeTimeUtc { get; set; }

        /// <summary>
        /// Children by name; each link carries the directory cookie it was given when linked.
        /// </summary>
        internal Dictionary<string, OpaqueReferenceLink> Children { get; } = new Dictionary<string, OpaqueReferenceLink>(StringComparer.Ordinal);

        /// <summary>
        /// Children in cookie order, for paged reads.
        /// </summary>
        internal SortedDictionary<ulong, OpaqueReferenceLink> ChildrenByCookie { get; } = new SortedDictionary<ulong, OpaqueReferenceLink>();

        internal ulong NextCookie { get; set; } = 3UL;

        internal ulong CookieVerifier { get; set; } = 1UL;
    }
}
