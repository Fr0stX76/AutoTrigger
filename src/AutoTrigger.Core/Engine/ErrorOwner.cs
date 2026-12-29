using System;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    // Where a run comes from, for the line of the error summary that names it.
    public enum RunOrigin
    {
        Event,

        // The Launch button or a desktop shortcut of an application.
        Launch,
        KeyboardShortcut,
        CommandLine,
    }

    // What an error in the log belongs to, with what the error summary shows of it: an action, or another step of an
    // application such as Restart app.
    public sealed class ErrorOwner
    {
        public ErrorOwner(Guid appId, EventKind kind, RunOrigin origin, string profileName, ProfileAction action,
            string step = null)
        {
            AppId = appId;
            Kind = kind;
            Origin = origin;
            ProfileName = profileName;
            Action = action;
            Step = step;
        }

        // A Launch button or desktop shortcut that runs no profile: its error line names the program, if any.
        public static ErrorOwner ForLaunch(Guid appId, string program) =>
            new ErrorOwner(appId, EventKind.Started, RunOrigin.Launch, null, null, program);

        // Empty for a profile run without an application, such as by a keyboard shortcut.
        public Guid AppId { get; }

        public EventKind Kind { get; }

        public RunOrigin Origin { get; }

        // The profile that holds the action, a referenced one included; null when no profile ran.
        public string ProfileName { get; }

        // Null for a step that is not an action.
        public ProfileAction Action { get; }

        // The step that failed when it is not an action, as shown.
        public string Step { get; }
    }
}
