namespace OpenNFS.Server
{
    using System;

    /// <summary>
    /// Names the TCP listeners an <see cref="OpenNfsServerApplication"/> can open, for settings that apply per listener such
    /// as <see cref="OpenNfsServerSettings.TlsRequiredListeners"/>.
    /// </summary>
    [Flags]
    public enum OpenNfsListeners
    {
        /// <summary>
        /// No listener.
        /// </summary>
        None = 0,

        /// <summary>
        /// The NFSv3 listener (<see cref="OpenNfsServerApplicationOptions.NfsPort"/>) in per-version port mode.
        /// </summary>
        NfsV3 = 1,

        /// <summary>
        /// The MOUNT v3 listener.
        /// </summary>
        Mount = 2,

        /// <summary>
        /// The NLM v4 listener.
        /// </summary>
        Nlm = 4,

        /// <summary>
        /// The NSM listener.
        /// </summary>
        Nsm = 8,

        /// <summary>
        /// The NFSv4.0 listener in per-version port mode.
        /// </summary>
        Nfs40 = 16,

        /// <summary>
        /// The NFSv4.1 listener in per-version port mode.
        /// </summary>
        Nfs41 = 32,

        /// <summary>
        /// The NFSv4.2 listener in per-version port mode.
        /// </summary>
        Nfs42 = 64,

        /// <summary>
        /// The single NFS listener that serves NFSv3 and NFSv4.x on one port
        /// (<see cref="OpenNfsServerApplicationOptions.UseSingleNfsPort"/>).
        /// </summary>
        SingleNfsPort = 128,

        /// <summary>
        /// Every listener that carries NFS program 100003: <see cref="NfsV3"/>, <see cref="Nfs40"/>, <see cref="Nfs41"/>,
        /// <see cref="Nfs42"/>, and <see cref="SingleNfsPort"/>.
        /// </summary>
        AllNfs = NfsV3 | Nfs40 | Nfs41 | Nfs42 | SingleNfsPort,

        /// <summary>
        /// Every listener.
        /// </summary>
        All = AllNfs | Mount | Nlm | Nsm,
    }
}
