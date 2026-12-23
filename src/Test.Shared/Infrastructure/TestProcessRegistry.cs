namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading.Tasks;

    /// <summary>
    /// Safety net for every child process the test helpers start (sample and packed servers, <c>dotnet</c>, <c>docker</c>,
    /// PowerShell). A helper registers the process right after <see cref="Process.Start()"/> and unregisters it once it
    /// has exited; anything still registered when the runner exits (normally, through <see cref="AppDomain.ProcessExit"/>,
    /// or on Ctrl+C through <see cref="Console.CancelKeyPress"/>) is killed with its whole process tree. Only processes
    /// this runner started are ever killed. Thread safe.
    /// </summary>
    internal static class TestProcessRegistry
    {
        private static readonly object _Gate = new object();
        private static readonly Dictionary<int, Process> _Live = new Dictionary<int, Process>();
        private static readonly Dictionary<int, DateTime> _StartTimes = new Dictionary<int, DateTime>();
        private static readonly List<int> _Started = new List<int>();
        private static bool _HooksInstalled;

        /// <summary>Gets the ids of every process registered so far, in start order (for tests of the helpers).</summary>
        internal static IReadOnlyList<int> StartedProcessIds
        {
            get
            {
                lock (_Gate)
                {
                    return _Started.ToArray();
                }
            }
        }

        /// <summary>
        /// Reports whether a process with this id is registered and has not been unregistered. Cases run in parallel, so a
        /// case checks the processes it started rather than counting every registered process.
        /// </summary>
        internal static bool IsRegistered(int processId)
        {
            lock (_Gate)
            {
                return _Live.ContainsKey(processId);
            }
        }

        internal static void Register(Process process)
        {
            ArgumentNullException.ThrowIfNull(process);
            int processId;
            DateTime startTime;
            try
            {
                processId = process.Id;
                startTime = process.StartTime;
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return;
            }

            lock (_Gate)
            {
                if (!_HooksInstalled)
                {
                    AppDomain.CurrentDomain.ProcessExit += (sender, eventArgs) => KillAll();
                    Console.CancelKeyPress += (sender, eventArgs) => KillAll();
                    _HooksInstalled = true;
                }

                _Live[processId] = process;
                _StartTimes[processId] = startTime;
                _Started.Add(processId);
            }
        }

        internal static void Unregister(Process process)
        {
            ArgumentNullException.ThrowIfNull(process);
            lock (_Gate)
            {
                int? found = null;
                foreach (KeyValuePair<int, Process> pair in _Live)
                {
                    if (ReferenceEquals(pair.Value, process))
                    {
                        found = pair.Key;
                        break;
                    }
                }

                if (found.HasValue)
                {
                    _Live.Remove(found.Value);
                    _StartTimes.Remove(found.Value);
                }
            }
        }

        /// <summary>
        /// Kills <paramref name="process"/> and all its descendants if it is still running, waits up to
        /// <paramref name="timeout"/> for it to exit, and unregisters it. Never throws.
        /// </summary>
        internal static async Task KillTreeAndWaitAsync(Process process, TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(process);
            TryKillTree(process);
            try
            {
                await process.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            Unregister(process);
        }

        /// <summary>Kills a process tree if it is still running. Never throws.</summary>
        internal static void TryKillTree(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
            catch (NotSupportedException)
            {
            }
        }

        /// <summary>Reports whether a process with this id is still running (and is not a zombie being reaped).</summary>
        internal static bool IsRunning(int processId)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static void KillAll()
        {
            List<KeyValuePair<int, DateTime>> live;
            lock (_Gate)
            {
                live = new List<KeyValuePair<int, DateTime>>(_StartTimes);
                _Live.Clear();
                _StartTimes.Clear();
            }

            // The helper's Process object may already be disposed (a "using" block that threw), so look the process up
            // again by id, and kill it only if its start time shows it is the same process and not a reused id.
            for (int index = 0; index < live.Count; index++)
            {
                try
                {
                    using Process process = Process.GetProcessById(live[index].Key);
                    if (process.StartTime == live[index].Value)
                    {
                        TryKillTree(process);
                    }
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }
        }
    }
}
