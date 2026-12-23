namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// One procedure, operation, callback or protocol rule of the compliance catalog, with its requirement level,
    /// the errors its specification lists, how the OpenNFS server and client handle it, and the existing
    /// (non-compliance) Touchstone cases that already exercise it at the wire level.
    /// Instances are immutable and safe to share.
    /// </summary>
    internal sealed class ComplianceEntry
    {
        /// <summary>
        /// Initializes a catalog entry.
        /// </summary>
        /// <param name="protocol">Protocol and version.</param>
        /// <param name="kind">What the entry describes.</param>
        /// <param name="name">Specification name without the program prefix, for example <c>READ</c>, <c>OPEN</c>, <c>CB_RECALL</c> or
        /// <c>PROG_MISMATCH</c>. Letters, digits and '_' only; unique within the protocol.</param>
        /// <param name="number">Procedure or operation number; null for a <see cref="ComplianceEntryKind.Behavior"/>.</param>
        /// <param name="requirement">Server-side requirement level.</param>
        /// <param name="specification">Defining section, for example <c>RFC 8881 18.16</c>.</param>
        /// <param name="errors">Errors the specification lists for the entry (status names), in specification order. Null means none.</param>
        /// <param name="server">How the OpenNFS server handles it.</param>
        /// <param name="client">How OpenNFS.Client handles it.</param>
        /// <param name="declinedError">The error returned when a side declines the entry, for example <c>NFS4ERR_NOTSUPP</c>; null otherwise.</param>
        /// <param name="existingCases">Test ids (<c>SuiteId.CaseId</c>) of existing cases outside the compliance suites that exercise the
        /// entry at the wire level. Null means none.</param>
        /// <param name="notes">Free text shown in docs/compliance-matrix.md: why an entry is declined or missing, or what is partial. Null means none.</param>
        /// <exception cref="ArgumentException">The name is blank or holds characters other than letters, digits and '_', or the specification is blank.</exception>
        internal ComplianceEntry(
            ComplianceProtocol protocol,
            ComplianceEntryKind kind,
            string name,
            uint? number,
            ComplianceRequirement requirement,
            string specification,
            IReadOnlyList<string>? errors,
            ComplianceImplementation server,
            ComplianceImplementation client,
            string? declinedError = null,
            IReadOnlyList<string>? existingCases = null,
            string? notes = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentException.ThrowIfNullOrWhiteSpace(specification);
            for (int index = 0; index < name.Length; index++)
            {
                char character = name[index];
                if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                {
                    throw new ArgumentException("Catalog entry names hold letters, digits and '_' only: '" + name + "'.", nameof(name));
                }
            }

            Protocol = protocol;
            Kind = kind;
            Name = name;
            Number = number;
            Requirement = requirement;
            Specification = specification;
            Errors = errors ?? Array.Empty<string>();
            Server = server;
            Client = client;
            DeclinedError = declinedError;
            ExistingCases = existingCases ?? Array.Empty<string>();
            Notes = notes;
            Id = ComplianceProtocols.GetPrefix(protocol) + ":" + name;
        }

        /// <summary>Gets the catalog identifier, <c>prefix:name</c> (for example <c>NFSv4.1:OPEN</c>). Used in case tags.</summary>
        internal string Id { get; }

        /// <summary>Gets the protocol and version.</summary>
        internal ComplianceProtocol Protocol { get; }

        /// <summary>Gets what the entry describes.</summary>
        internal ComplianceEntryKind Kind { get; }

        /// <summary>Gets the specification name.</summary>
        internal string Name { get; }

        /// <summary>Gets the procedure or operation number, or null.</summary>
        internal uint? Number { get; }

        /// <summary>Gets the server-side requirement level.</summary>
        internal ComplianceRequirement Requirement { get; }

        /// <summary>Gets the defining section.</summary>
        internal string Specification { get; }

        /// <summary>Gets the errors the specification lists. Never null.</summary>
        internal IReadOnlyList<string> Errors { get; }

        /// <summary>Gets how the server handles the entry.</summary>
        internal ComplianceImplementation Server { get; }

        /// <summary>Gets how the client handles the entry.</summary>
        internal ComplianceImplementation Client { get; }

        /// <summary>Gets the error a declining side returns, or null.</summary>
        internal string? DeclinedError { get; }

        /// <summary>Gets the existing non-compliance cases that exercise the entry. Never null.</summary>
        internal IReadOnlyList<string> ExistingCases { get; }

        /// <summary>Gets the notes, or null.</summary>
        internal string? Notes { get; }

        /// <summary>Gets a value indicating whether the server side needs a compliance case (implemented, declined or missing).</summary>
        internal bool ServerNeedsCase => Server != ComplianceImplementation.NotApplicable;

        /// <summary>Gets a value indicating whether the client side needs a compliance case (implemented only).</summary>
        internal bool ClientNeedsCase => Client == ComplianceImplementation.Implemented;

        /// <inheritdoc />
        public override string ToString()
        {
            return Id;
        }
    }
}
