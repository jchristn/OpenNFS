namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// Assertions over RFC 1813 result fields for the NFSv3-family compliance cases. Each throws
    /// <see cref="InvalidOperationException"/> with the procedure and the spec rule when the check fails.
    /// </summary>
    internal static class V3Expect
    {
        /// <summary>Fails unless a condition holds.</summary>
        /// <param name="condition">Condition.</param>
        /// <param name="message">Failure message.</param>
        /// <exception cref="InvalidOperationException">The condition is false.</exception>
        internal static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>Checks an nfsstat3.</summary>
        /// <param name="actual">Actual status.</param>
        /// <param name="expected">Expected status.</param>
        /// <param name="context">Procedure and situation.</param>
        /// <exception cref="InvalidOperationException">The status differs.</exception>
        internal static void Status(nfsstat3? actual, nfsstat3 expected, string context)
        {
            if (actual != expected)
            {
                throw new InvalidOperationException(context + ": expected " + expected + ", got " + (actual?.ToString() ?? "no status") + ".");
            }
        }

        /// <summary>Checks that every field of fattr3 (RFC 1813 2.5) is present and has the expected type.</summary>
        /// <param name="attributes">Attributes.</param>
        /// <param name="type">Expected type, or null for any.</param>
        /// <param name="context">Procedure.</param>
        /// <exception cref="InvalidOperationException">A field is missing or the type differs.</exception>
        internal static void Attributes(fattr3? attributes, ftype3? type, string context)
        {
            True(attributes is not null, context + ": fattr3 is missing.");
            True(
                attributes!.type is not null && attributes.mode?.Value is not null && attributes.nlink is not null && attributes.uid?.Value is not null
                && attributes.gid?.Value is not null && attributes.size?.Value is not null && attributes.used?.Value is not null
                && attributes.rdev?.specdata1 is not null && attributes.rdev.specdata2 is not null && attributes.fsid is not null
                && attributes.fileid?.Value is not null && attributes.atime?.seconds is not null && attributes.mtime?.seconds is not null
                && attributes.ctime?.seconds is not null,
                context + ": every fattr3 field (RFC 1813 2.5) must be present.");
            True(attributes.mode!.Value!.Value <= 0xFFF, context + ": mode3 holds only the permission, setuid, setgid and sticky bits (RFC 1813 2.5), got 0x" + attributes.mode.Value.Value.ToString("X", System.Globalization.CultureInfo.InvariantCulture) + ".");
            True(attributes.atime!.nseconds!.Value < 1000000000U && attributes.mtime!.nseconds!.Value < 1000000000U && attributes.ctime!.nseconds!.Value < 1000000000U, context + ": nfstime3 nseconds must be below one billion (RFC 1813 2.5).");
            if (type.HasValue)
            {
                True(attributes.type == type.Value, context + ": expected type " + type.Value + ", got " + attributes.type + ".");
            }
        }

        /// <summary>Checks that post-operation attributes follow and are complete.</summary>
        /// <param name="attributes">post_op_attr.</param>
        /// <param name="type">Expected type, or null for any.</param>
        /// <param name="context">Procedure.</param>
        /// <exception cref="InvalidOperationException">They do not follow or are incomplete.</exception>
        internal static void PostOp(post_op_attr? attributes, ftype3? type, string context)
        {
            True(attributes is not null && attributes.attributes_follow, context + ": post_op_attr should follow (RFC 1813 2.6: servers should return attributes whenever possible).");
            Attributes(attributes!.attributes, type, context);
        }

        /// <summary>Checks that weak cache consistency data has complete before and after attributes.</summary>
        /// <param name="wcc">wcc_data.</param>
        /// <param name="type">Expected type of the object, or null.</param>
        /// <param name="context">Procedure.</param>
        /// <exception cref="InvalidOperationException">A half is missing.</exception>
        internal static void Wcc(wcc_data? wcc, ftype3? type, string context)
        {
            True(wcc?.before is not null && wcc.before.attributes_follow, context + ": wcc_data.before should follow (RFC 1813 2.6).");
            wcc_attr? before = wcc!.before!.attributes;
            True(before?.size?.Value is not null && before.mtime?.seconds is not null && before.ctime?.seconds is not null, context + ": wcc_attr needs size, mtime and ctime.");
            PostOp(wcc.after, type, context + " wcc_data.after");
        }

        /// <summary>Checks that a post-operation filehandle follows.</summary>
        /// <param name="handle">post_op_fh3.</param>
        /// <param name="context">Procedure.</param>
        /// <returns>The handle bytes.</returns>
        /// <exception cref="InvalidOperationException">It does not follow, is empty or exceeds NFS3_FHSIZE.</exception>
        internal static byte[] PostOpHandle(post_op_fh3? handle, string context)
        {
            True(handle is not null && handle.handle_follows && handle.handle?.data is not null, context + ": the new object's filehandle should follow.");
            Handle(handle!.handle!.data!, context);
            return handle.handle.data!;
        }

        /// <summary>Checks the size of a filehandle (RFC 1813 2.5: at most NFS3_FHSIZE, 64 bytes).</summary>
        /// <param name="handle">Handle.</param>
        /// <param name="context">Procedure.</param>
        /// <exception cref="InvalidOperationException">The handle is empty or longer than 64 bytes.</exception>
        internal static void Handle(byte[] handle, string context)
        {
            True(handle.Length > 0 && handle.Length <= 64, context + ": a filehandle is 1 to NFS3_FHSIZE (64) bytes (RFC 1813 2.5), got " + handle.Length + ".");
        }
    }
}
