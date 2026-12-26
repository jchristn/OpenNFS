namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.IO;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Shared argument validation and host-error mapping for NFSv4.1 operations.
    /// </summary>
    internal static class Nfs41OperationSupport
    {
        internal const int MaximumNameLength = 255;

        private static readonly UTF8Encoding _StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        /// <summary>
        /// Validates a component4 (RFC 8881 14.5 and 18.13.3): empty or invalid UTF-8 is NFS4ERR_INVAL, more than
        /// 255 bytes is NFS4ERR_NAMETOOLONG, and names this server cannot represent ("/", NUL, ".", "..") are NFS4ERR_BADNAME.
        /// </summary>
        internal static nfsstat4 TryReadComponent(component4? component, out string name)
        {
            name = string.Empty;
            byte[]? bytes = component?.Value?.Value?.Value;
            if (bytes is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            if (bytes.Length == 0)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            string decoded;
            try
            {
                decoded = _StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            if (bytes.Length > MaximumNameLength)
            {
                return nfsstat4.NFS4ERR_NAMETOOLONG;
            }

            if (decoded.IndexOf('/') >= 0 || decoded.IndexOf('\0') >= 0 || decoded == "." || decoded == "..")
            {
                return nfsstat4.NFS4ERR_BADNAME;
            }

            name = decoded;
            return nfsstat4.NFS4_OK;
        }

        internal static nfsstat4 TryReadUtf8(utf8str_cs? value, out string text)
        {
            text = string.Empty;
            byte[]? bytes = value?.Value?.Value;
            if (bytes is null)
            {
                return nfsstat4.NFS4ERR_BADXDR;
            }

            try
            {
                text = _StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return nfsstat4.NFS4ERR_INVAL;
            }

            return nfsstat4.NFS4_OK;
        }

        internal static utf8str_cs CreateUtf8(string value)
        {
            return new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(value) } };
        }

        internal static component4 CreateComponent(string value)
        {
            return new component4 { Value = CreateUtf8(value) };
        }

        /// <summary>
        /// The error for an operation that needs a regular file (RFC 8881 18.10.3, 18.22.3, 18.32.3).
        /// </summary>
        internal static nfsstat4 RequireRegularFile(NfsPathKind kind)
        {
            return kind switch
            {
                NfsPathKind.File => nfsstat4.NFS4_OK,
                NfsPathKind.Directory => nfsstat4.NFS4ERR_ISDIR,
                NfsPathKind.SymbolicLink => nfsstat4.NFS4ERR_SYMLINK,
                _ => nfsstat4.NFS4ERR_WRONG_TYPE,
            };
        }

        /// <summary>
        /// The error for an operation that needs a directory: a symbolic link is NFS4ERR_SYMLINK, anything else NFS4ERR_NOTDIR.
        /// </summary>
        internal static nfsstat4 RequireDirectory(NfsPathKind kind)
        {
            return kind switch
            {
                NfsPathKind.Directory => nfsstat4.NFS4_OK,
                NfsPathKind.SymbolicLink => nfsstat4.NFS4ERR_SYMLINK,
                _ => nfsstat4.NFS4ERR_NOTDIR,
            };
        }

        internal static nfsstat4 MapHostException(Exception exception, nfsstat4 missingStatus)
        {
            ArgumentNullException.ThrowIfNull(exception);
            return exception switch
            {
                NfsTryAgainLaterException => nfsstat4.NFS4ERR_DELAY,
                NfsNotPermittedException => nfsstat4.NFS4ERR_PERM,
                UnauthorizedAccessException => nfsstat4.NFS4ERR_ACCESS,
                PathTooLongException => nfsstat4.NFS4ERR_NAMETOOLONG,
                DirectoryNotFoundException => missingStatus,
                FileNotFoundException => missingStatus,
                NotSupportedException => nfsstat4.NFS4ERR_NOTSUPP,
                OverflowException => nfsstat4.NFS4ERR_FBIG,
                IOException => nfsstat4.NFS4ERR_IO,
                ArgumentException => nfsstat4.NFS4ERR_INVAL,
                OpenNfsServerStateException => nfsstat4.NFS4ERR_SERVERFAULT,
                InvalidOperationException => nfsstat4.NFS4ERR_SERVERFAULT,
                _ => nfsstat4.NFS4ERR_SERVERFAULT,
            };
        }

        internal static bool IsHostException(Exception exception)
        {
            return exception is IOException
                || exception is UnauthorizedAccessException
                || exception is NotSupportedException
                || exception is ArgumentException
                || exception is OverflowException
                || exception is InvalidOperationException;
        }

        internal static change_info4 CreateChangeInfo(NfsPathInfo before, NfsPathInfo after)
        {
            return new change_info4
            {
                atomic = false,
                before = new changeid4 { Value = Nfs41AttributeEncoder.CreateChangeId(before) },
                after = new changeid4 { Value = Nfs41AttributeEncoder.CreateChangeId(after) },
            };
        }

        internal static bitmap4 EmptyBitmap()
        {
            return new bitmap4 { Value = Array.Empty<uint>() };
        }
    }
}
