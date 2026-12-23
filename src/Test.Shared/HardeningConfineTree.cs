namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Text;

    /// <summary>
    /// Symbolic links out of a <see cref="HardeningDecodeHarness"/> local export, and canaries outside it: the export
    /// <c>x</c> holds <c>link</c> to <c>/</c>, <c>up</c> to <c>../outside</c>, <c>canarylink</c> to
    /// <c>../outside/canary.txt</c>, and <c>dangling</c> to <c>../outside/created.txt</c> (which does not exist); beside the
    /// export are <c>outside/canary.txt</c> and <c>x2/canary2.txt</c> (a sibling whose name starts with the export's).
    /// <see cref="ExpectCanariesUntouched"/> checks that nothing outside the export was read-modified, written, created,
    /// renamed, or removed.
    /// </summary>
    internal sealed class HardeningConfineTree
    {
        internal const string CanaryContent = "CANARY-DO-NOT-TOUCH";
        internal const string SiblingCanaryContent = "SIBLING-CANARY";
        internal const uint CanaryMode = 0x1A4;

        private readonly DateTime _CanaryModified;

        private HardeningConfineTree(string exportSource)
        {
            ExportSource = exportSource;
            Scratch = Path.GetDirectoryName(exportSource) ?? throw new InvalidOperationException("The export has no parent directory.");
            Outside = Path.Combine(Scratch, "outside");
            Sibling = Path.Combine(Scratch, Path.GetFileName(exportSource) + "2");
            Directory.CreateDirectory(Outside);
            Directory.CreateDirectory(Sibling);
            File.WriteAllText(CanaryPath, CanaryContent);
            File.WriteAllText(SiblingCanaryPath, SiblingCanaryContent);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(CanaryPath, (UnixFileMode)CanaryMode);
            }

            _CanaryModified = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(CanaryPath, _CanaryModified);
            Directory.CreateSymbolicLink(Path.Combine(exportSource, "link"), "/");
            Directory.CreateSymbolicLink(Path.Combine(exportSource, "up"), Path.Combine("..", "outside"));
            File.CreateSymbolicLink(Path.Combine(exportSource, "canarylink"), Path.Combine("..", "outside", "canary.txt"));
            File.CreateSymbolicLink(Path.Combine(exportSource, "dangling"), Path.Combine("..", "outside", "created.txt"));
        }

        internal string ExportSource { get; }

        internal string Scratch { get; }

        internal string Outside { get; }

        internal string Sibling { get; }

        internal string CanaryPath => Path.Combine(Outside, "canary.txt");

        internal string SiblingCanaryPath => Path.Combine(Sibling, "canary2.txt");

        /// <summary>Why symbolic-link cases cannot run here, or null when they can.</summary>
        internal static string? SkipReason
        {
            get
            {
                if (OperatingSystem.IsWindows())
                {
                    return "Creating symbolic links needs Linux or macOS (Windows requires developer mode or an elevated process).";
                }

                return null;
            }
        }

        internal static HardeningConfineTree Create(HardeningDecodeHarness harness)
        {
            ArgumentNullException.ThrowIfNull(harness);
            return new HardeningConfineTree(harness.ExportSource);
        }

        internal void ExpectCanariesUntouched(string context)
        {
            string[] outside = Directory.GetFileSystemEntries(Outside);
            Expect(outside.Length == 1 && string.Equals(Path.GetFileName(outside[0]), "canary.txt", StringComparison.Ordinal), context + ": the directory outside the export must hold only canary.txt, found [" + string.Join(", ", outside) + "].");
            Expect(string.Equals(File.ReadAllText(CanaryPath, Encoding.UTF8), CanaryContent, StringComparison.Ordinal), context + ": the canary outside the export was modified.");
            Expect(File.GetLastWriteTimeUtc(CanaryPath) == _CanaryModified, context + ": the canary's modification time changed to " + File.GetLastWriteTimeUtc(CanaryPath).ToString("O") + ".");
            if (!OperatingSystem.IsWindows())
            {
                Expect(((uint)File.GetUnixFileMode(CanaryPath) & 0xFFFU) == CanaryMode, context + ": the canary's mode changed.");
                Expect(LinkCount(CanaryPath) == 1U, context + ": the canary got another hard link (link count " + LinkCount(CanaryPath) + ").");
            }

            string[] sibling = Directory.GetFileSystemEntries(Sibling);
            Expect(sibling.Length == 1 && string.Equals(File.ReadAllText(SiblingCanaryPath, Encoding.UTF8), SiblingCanaryContent, StringComparison.Ordinal), context + ": the sibling directory beside the export was changed.");
            Expect(!File.Exists(Path.Combine(Scratch, "created.txt")) && !File.Exists(Path.Combine(Outside, "created.txt")), context + ": a file was created outside the export.");
        }

        private static uint LinkCount(string path)
        {
            return OpenNFS.Server.FileSystems.LocalNfsFileSystemHardLinks.TryReadStat(path, out uint linkCount, out _) ? linkCount : 0U;
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
