namespace OpenNFS.XdrGen
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;

    /// <summary>
    /// Represents a single validated XDR input to output-project mapping.
    /// </summary>
    public sealed class XdrProjectMapping
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="XdrProjectMapping"/> class.
        /// </summary>
        /// <param name="id">Stable mapping identifier.</param>
        /// <param name="inputDirectory">Absolute input directory for XDR sources.</param>
        /// <param name="outputProjectPath">Absolute project path that owns the generated output.</param>
        /// <param name="outputNamespace">Generated namespace for the target output.</param>
        /// <param name="generatedDirectoryPath">Absolute generated directory path derived from the target project.</param>
        /// <param name="sourceFiles">Absolute vendored source files discovered for the mapping.</param>
        /// <param name="entryPointFiles">Absolute generation entry-point files for the mapping.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when a required collection argument is null.</exception>
        public XdrProjectMapping(
            string id,
            string inputDirectory,
            string outputProjectPath,
            string outputNamespace,
            string generatedDirectoryPath,
            IReadOnlyList<string> sourceFiles,
            IReadOnlyList<string> entryPointFiles)
            : this(id, inputDirectory, outputProjectPath, outputNamespace, generatedDirectoryPath, sourceFiles, entryPointFiles, strictDecoding: false, openEnumTypes: Array.Empty<string>())
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="XdrProjectMapping"/> class with decoding strictness options.
        /// </summary>
        /// <param name="id">Stable mapping identifier.</param>
        /// <param name="inputDirectory">Absolute input directory for XDR sources.</param>
        /// <param name="outputProjectPath">Absolute project path that owns the generated output.</param>
        /// <param name="outputNamespace">Generated namespace for the target output.</param>
        /// <param name="generatedDirectoryPath">Absolute generated directory path derived from the target project.</param>
        /// <param name="sourceFiles">Absolute vendored source files discovered for the mapping.</param>
        /// <param name="entryPointFiles">Absolute generation entry-point files for the mapping.</param>
        /// <param name="strictDecoding">
        /// When true, generated decoders reject enum values that are not declared members (RFC 4506 Section 4.3) and union
        /// discriminants that select no arm when the union has no default arm (RFC 4506 Section 4.15).
        /// </param>
        /// <param name="openEnumTypes">Enum type names that keep accepting undeclared values even when <paramref name="strictDecoding"/> is true.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when a required collection argument is null.</exception>
        public XdrProjectMapping(
            string id,
            string inputDirectory,
            string outputProjectPath,
            string outputNamespace,
            string generatedDirectoryPath,
            IReadOnlyList<string> sourceFiles,
            IReadOnlyList<string> entryPointFiles,
            bool strictDecoding,
            IReadOnlyList<string> openEnumTypes)
        {
            ArgumentNullException.ThrowIfNull(openEnumTypes);
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("The mapping identifier must contain a non-empty value.", nameof(id));
            }

            if (string.IsNullOrWhiteSpace(inputDirectory))
            {
                throw new ArgumentException("The input directory must contain a non-empty path.", nameof(inputDirectory));
            }

            if (string.IsNullOrWhiteSpace(outputProjectPath))
            {
                throw new ArgumentException("The output project path must contain a non-empty path.", nameof(outputProjectPath));
            }

            if (string.IsNullOrWhiteSpace(outputNamespace))
            {
                throw new ArgumentException("The output namespace must contain a non-empty value.", nameof(outputNamespace));
            }

            if (string.IsNullOrWhiteSpace(generatedDirectoryPath))
            {
                throw new ArgumentException("The generated directory path must contain a non-empty path.", nameof(generatedDirectoryPath));
            }

            ArgumentNullException.ThrowIfNull(sourceFiles);
            ArgumentNullException.ThrowIfNull(entryPointFiles);

            Id = id;
            InputDirectory = inputDirectory;
            OutputProjectPath = outputProjectPath;
            OutputNamespace = outputNamespace;
            GeneratedDirectoryPath = generatedDirectoryPath;
            SourceFiles = new ReadOnlyCollection<string>(new List<string>(sourceFiles));
            EntryPointFiles = new ReadOnlyCollection<string>(new List<string>(entryPointFiles));
            StrictDecoding = strictDecoding;
            OpenEnumTypes = new ReadOnlyCollection<string>(new List<string>(openEnumTypes));
        }

        /// <summary>
        /// Gets the stable mapping identifier.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets the absolute input directory for XDR sources.
        /// </summary>
        public string InputDirectory { get; }

        /// <summary>
        /// Gets the absolute project path that owns the generated output.
        /// </summary>
        public string OutputProjectPath { get; }

        /// <summary>
        /// Gets the generated namespace for the target output.
        /// </summary>
        public string OutputNamespace { get; }

        /// <summary>
        /// Gets the absolute generated directory path derived from the target project.
        /// </summary>
        public string GeneratedDirectoryPath { get; }

        /// <summary>
        /// Gets the absolute vendored source files discovered for the mapping.
        /// </summary>
        public IReadOnlyList<string> SourceFiles { get; }

        /// <summary>
        /// Gets the absolute XDR generation entry-point files for the mapping.
        /// </summary>
        public IReadOnlyList<string> EntryPointFiles { get; }

        /// <summary>
        /// Gets a value indicating whether generated decoders reject undeclared enum values and unmatched union discriminants.
        /// Defaults to false.
        /// </summary>
        public bool StrictDecoding { get; }

        /// <summary>
        /// Gets the enum type names that accept undeclared values even when <see cref="StrictDecoding"/> is true. Never null.
        /// </summary>
        public IReadOnlyList<string> OpenEnumTypes { get; }
    }
}
