namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Splits host source paths into the components the durable filehandle store keeps as a tree, and joins them back.
    /// Both '/' and '\' separate components; repeated and trailing separators are dropped.
    /// </summary>
    internal static class DurableHandlePath
    {
        internal static List<DurableHandlePathSegment> Parse(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrEmpty(sourcePath);
            List<DurableHandlePathSegment> segments = new List<DurableHandlePathSegment>();
            int index = 0;
            string pendingSeparator = string.Empty;
            while (index < sourcePath.Length)
            {
                if (NfsSourcePath.IsSeparator(sourcePath[index]))
                {
                    if (pendingSeparator.Length == 0)
                    {
                        pendingSeparator = sourcePath[index].ToString();
                    }

                    index++;
                    continue;
                }

                int start = index;
                while (index < sourcePath.Length && !NfsSourcePath.IsSeparator(sourcePath[index]))
                {
                    index++;
                }

                segments.Add(new DurableHandlePathSegment(pendingSeparator, sourcePath.Substring(start, index - start)));
                pendingSeparator = string.Empty;
            }

            if (segments.Count == 0)
            {
                // The path is only separators: the file system root, kept as one empty-named component.
                segments.Add(new DurableHandlePathSegment(pendingSeparator, string.Empty));
            }

            return segments;
        }

        internal static string Join(IReadOnlyList<DurableHandlePathSegment> segments)
        {
            ArgumentNullException.ThrowIfNull(segments);
            StringBuilder builder = new StringBuilder();
            for (int index = 0; index < segments.Count; index++)
            {
                builder.Append(segments[index].Separator).Append(segments[index].Name);
            }

            return builder.ToString();
        }
    }
}
