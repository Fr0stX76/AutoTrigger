using System;
using System.Collections.Generic;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    // The last run of Started actions of an open application that had actions: its own profile's, or the profile of
    // the Launch button or desktop shortcut that started it.
    public sealed class PassStatus
    {
        public PassStatus(int total, int done, int succeeded, int failed, bool finished, ProfileAction current)
        {
            Total = total;
            Done = done;
            Succeeded = succeeded;
            Failed = failed;
            Finished = finished;
            Current = current;
        }

        // Actions once referenced profiles are inserted.
        public int Total { get; }

        // Actions started that the run no longer waits for.
        public int Done { get; }

        // An action logged as an error is a failure; one skipped with nothing to do succeeded; a cancelled one counts
        // as neither.
        public int Succeeded { get; }

        public int Failed { get; }

        public bool Finished { get; }

        // The action running, or the next one while its delay runs; null once the run is over.
        public ProfileAction Current { get; }
    }

    public sealed class AppStatus
    {
        public AppStatus(Guid id, string name, bool running, bool ignored, bool hasFocus,
            DateTime openedAt = default, bool inFront = false, PassStatus pass = null)
        {
            Id = id;
            Name = name;
            Running = running;
            Ignored = ignored;
            HasFocus = hasFocus;
            OpenedAt = openedAt;
            InFront = inFront;
            Pass = pass;
        }

        public Guid Id { get; }

        public string Name { get; }

        public bool Running { get; }

        public bool Ignored { get; }

        public bool HasFocus { get; }

        // UTC; for an application found already running, the start of its process.
        public DateTime OpenedAt { get; }

        // The last application with the focus, whatever AutoTrigger's own window did since.
        public bool InFront { get; }

        public PassStatus Pass { get; }
    }

    public sealed class EngineSnapshot
    {
        public static readonly EngineSnapshot Empty = new EngineSnapshot(false, false, Array.Empty<AppStatus>());

        public EngineSnapshot(bool monitoring, bool paused, IReadOnlyList<AppStatus> apps)
        {
            Monitoring = monitoring;
            Paused = paused;
            Apps = apps;
        }

        public bool Monitoring { get; }

        public bool Paused { get; }

        public IReadOnlyList<AppStatus> Apps { get; }
    }
}
