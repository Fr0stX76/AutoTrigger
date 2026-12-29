using System.Threading.Tasks;

namespace AutoTrigger.Core.Engine
{
    public enum ActionResult
    {
        Succeeded,
        Failed,
        Skipped,
        Cancelled,
    }

    public sealed class ActionOutcome
    {
        public ActionResult Result { get; private set; }

        public string Message { get; private set; }

        // A quiet skip had nothing to do (or was already reported when the settings were loaded), so it is
        // logged at Detailed instead of as an error.
        public bool Quiet { get; private set; }

        public Task ProgramExited { get; private set; }

        // Stopped because its profile run was cancelled; the run logs its own reason for it.
        public bool ByRun { get; private set; }

        public static ActionOutcome Success(string message, Task programExited = null) =>
            new ActionOutcome { Result = ActionResult.Succeeded, Message = message, ProgramExited = programExited };

        public static ActionOutcome Failure(string message) => new ActionOutcome { Result = ActionResult.Failed, Message = message };

        public static ActionOutcome Skip(string message) => new ActionOutcome { Result = ActionResult.Skipped, Message = message };

        public static ActionOutcome SkipQuietly(string message) =>
            new ActionOutcome { Result = ActionResult.Skipped, Message = message, Quiet = true };

        public static ActionOutcome Cancel(string message) => new ActionOutcome { Result = ActionResult.Cancelled, Message = message };

        public static ActionOutcome CancelledByRun() =>
            new ActionOutcome { Result = ActionResult.Cancelled, Message = "its profile run was cancelled", ByRun = true };
    }
}
