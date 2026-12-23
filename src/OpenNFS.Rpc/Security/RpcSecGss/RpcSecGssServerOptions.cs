namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;

    /// <summary>
    /// Server-side RPCSEC_GSS limits: the sequence window each context advertises (RFC 2203 Section 5.2.3.1) and the
    /// number of contexts the server keeps before it evicts the least recently used one (RFC 2203 Section 5.4).
    /// </summary>
    /// <remarks>Instances are mutable until handed to the server builder; they are not thread safe.</remarks>
    public sealed class RpcSecGssServerOptions
    {
        /// <summary>
        /// The default sequence window, 128, the value the Linux kernel NFS server uses.
        /// </summary>
        public const uint DefaultSequenceWindowSize = 128U;

        /// <summary>
        /// The smallest sequence window, 1.
        /// </summary>
        public const uint MinimumSequenceWindowSize = 1U;

        /// <summary>
        /// The largest sequence window, 65536.
        /// </summary>
        public const uint MaximumSequenceWindowSize = 65536U;

        /// <summary>
        /// The default number of contexts kept, 4096.
        /// </summary>
        public const int DefaultMaximumContexts = 4096;

        /// <summary>
        /// The smallest number of contexts kept, 1.
        /// </summary>
        public const int MinimumMaximumContexts = 1;

        /// <summary>
        /// The largest number of contexts kept, 1048576.
        /// </summary>
        public const int MaximumMaximumContexts = 1048576;

        private uint _SequenceWindowSize = DefaultSequenceWindowSize;
        private int _MaximumContexts = DefaultMaximumContexts;

        /// <summary>
        /// Gets or sets the sequence window the server returns in <c>rpc_gss_init_res.seq_window</c> and enforces for each
        /// context (RFC 2203 Section 5.3.3.1). Default: 128. Minimum: 1. Maximum: 65536.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is outside the documented range.</exception>
        public uint SequenceWindowSize
        {
            get
            {
                return _SequenceWindowSize;
            }

            set
            {
                if (value < MinimumSequenceWindowSize || value > MaximumSequenceWindowSize)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The RPCSEC_GSS sequence window must be between " + MinimumSequenceWindowSize + " and " + MaximumSequenceWindowSize + ".");
                }

                _SequenceWindowSize = value;
            }
        }

        /// <summary>
        /// Gets or sets the number of contexts, established or still in creation, the server keeps. Registering one more
        /// evicts the least recently used context; its client then gets RPCSEC_GSS_CREDPROBLEM and creates a new context
        /// (RFC 2203 Section 5.3.3.3). Default: 4096. Minimum: 1. Maximum: 1048576.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is outside the documented range.</exception>
        public int MaximumContexts
        {
            get
            {
                return _MaximumContexts;
            }

            set
            {
                if (value < MinimumMaximumContexts || value > MaximumMaximumContexts)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "The RPCSEC_GSS context limit must be between " + MinimumMaximumContexts + " and " + MaximumMaximumContexts + ".");
                }

                _MaximumContexts = value;
            }
        }
    }
}
