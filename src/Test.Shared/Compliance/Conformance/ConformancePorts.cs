namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;

    /// <summary>
    /// Hands out host TCP ports for the OpenNFS listeners of the conformance runs, from the range reserved for them
    /// (21370 to 21399). A port is handed out once per process, so two listeners of one run never collide.
    /// Thread safe.
    /// </summary>
    internal static class ConformancePorts
    {
        /// <summary>First port of the range.</summary>
        internal const int FirstPort = 21370;

        /// <summary>Last port of the range.</summary>
        internal const int LastPort = 21399;

        private static readonly object _Gate = new object();
        private static readonly HashSet<int> _Issued = new HashSet<int>();

        /// <summary>
        /// Gets a free port that this process has not handed out before; wraps around once the range is used up.
        /// </summary>
        /// <returns>The port.</returns>
        /// <exception cref="InvalidOperationException">No port in the range is free.</exception>
        internal static int Allocate()
        {
            lock (_Gate)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int port = FirstPort; port <= LastPort; port++)
                    {
                        if (_Issued.Contains(port) || !IsFree(port))
                        {
                            continue;
                        }

                        _Issued.Add(port);
                        return port;
                    }

                    _Issued.Clear();
                }

                throw new InvalidOperationException("No free TCP port in the conformance range " + FirstPort + "-" + LastPort + ".");
            }
        }

        private static bool IsFree(int port)
        {
            // The listeners bind the loopback address, and on some systems a wildcard bind succeeds while a loopback
            // listener holds the port, so probe both.
            return IsFree(IPAddress.Loopback, port) && IsFree(IPAddress.Any, port);
        }

        private static bool IsFree(IPAddress address, int port)
        {
            TcpListener? probe = null;
            try
            {
                probe = new TcpListener(address, port);
                probe.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                probe?.Stop();
            }
        }
    }
}
