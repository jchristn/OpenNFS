namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;

    /// <summary>
    /// Lists the file descriptors a process holds open beneath a directory: <c>/proc/&lt;pid&gt;/fd</c> on Linux and
    /// <c>lsof -p</c> on macOS. Used to prove that a server closes every file it opened once its clients are gone.
    /// </summary>
    internal static class HardeningOpenDescriptorProbe
    {
        internal static IReadOnlyList<string> ListOpenPaths(int processId, string directory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            string prefix = Canonical(directory);
            List<string> paths = new List<string>();
            if (OperatingSystem.IsLinux())
            {
                string fdDirectory = "/proc/" + processId.ToString(CultureInfo.InvariantCulture) + "/fd";
                foreach (string entry in Directory.EnumerateFileSystemEntries(fdDirectory))
                {
                    try
                    {
                        FileSystemInfo? target = new FileInfo(entry).LinkTarget is null ? null : File.ResolveLinkTarget(entry, returnFinalTarget: false);
                        if (target is not null && Canonical(target.FullName).StartsWith(prefix, StringComparison.Ordinal))
                        {
                            paths.Add(target.FullName);
                        }
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }

                return paths;
            }

            if (!OperatingSystem.IsMacOS())
            {
                return paths;
            }

            using Process lsof = new Process();
            lsof.StartInfo = new ProcessStartInfo
            {
                FileName = "lsof",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            lsof.StartInfo.ArgumentList.Add("-n");
            lsof.StartInfo.ArgumentList.Add("-P");
            lsof.StartInfo.ArgumentList.Add("-F");
            lsof.StartInfo.ArgumentList.Add("n");
            lsof.StartInfo.ArgumentList.Add("-p");
            lsof.StartInfo.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
            lsof.Start();
            string output = lsof.StandardOutput.ReadToEnd();
            _ = lsof.StandardError.ReadToEnd();
            if (!lsof.WaitForExit(30000))
            {
                lsof.Kill(entireProcessTree: true);
                throw new TimeoutException("lsof -p " + processId + " did not finish within 30 seconds.");
            }

            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index < lines.Length; index++)
            {
                if (lines[index].Length > 1 && lines[index][0] == 'n')
                {
                    string path = lines[index].Substring(1);
                    if (Canonical(path).StartsWith(prefix, StringComparison.Ordinal))
                    {
                        paths.Add(path);
                    }
                }
            }

            return paths;
        }

        private static string Canonical(string path)
        {
            string full = Path.GetFullPath(path);
            // macOS reports /private/var/... for the /var/... temporary directory.
            if (full.StartsWith("/private/", StringComparison.Ordinal))
            {
                full = full.Substring("/private".Length);
            }

            return full.TrimEnd('/') + "/";
        }
    }
}
