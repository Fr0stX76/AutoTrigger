using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using AutoTrigger.Core.Logging;
using AutoTrigger.Core.Model;

namespace AutoTrigger.Core.Engine
{
    internal sealed class EventRun
    {
        private readonly IEngineScheduler _scheduler;
        private readonly Func<ProfileAction, CancellationToken, Task<ActionOutcome>> _execute;
        private readonly Action<EventRun> _onFinished;
        private readonly List<PlannedAction> _plan;
        private readonly string _prefix;

        private long _t0;
        private int _next;
        private long _previousEnd;
        private PlannedAction _running;
        private IDisposable _timer;
        private IDisposable _holdCapTimer;
        private bool _started;
        private bool _holding;
        private bool _fast;
        private int _launched;
        // The cancel signal of the running action, dropped once the run no longer waits for that action.
        private CancellationTokenSource _cancel;
        private string _cancelReason;

        public EventRun(IEngineScheduler scheduler, Func<ProfileAction, CancellationToken, Task<ActionOutcome>> execute, string source,
            string trigger, EventKind kind, Profile profile, List<PlannedAction> plan, Action<EventRun> onFinished)
        {
            _scheduler = scheduler;
            _execute = execute;
            _onFinished = onFinished;
            _plan = plan;
            Kind = kind;
            Profile = profile;
            Trigger = trigger;
            _prefix = $"[{source}]";
        }

        public EventKind Kind { get; }

        public Profile Profile { get; }

        public string Trigger { get; }

        // The application whose block and error line the run belongs to; empty for a profile run on its own.
        public Guid AppId { get; set; }

        public RunOrigin Origin { get; set; }

        private ErrorOwner OwnerOf(PlannedAction planned) =>
            new ErrorOwner(AppId, Kind, Origin, planned.ProfileName ?? string.Empty, planned.Action);

        public bool HasActions => _plan.Count > 0;

        public bool IsCancelled { get; private set; }

        public bool IsFinished { get; private set; }

        public int Total => _plan.Count;

        public int Done => _launched - (_running != null ? 1 : 0);

        public int Succeeded { get; private set; }

        public int Failed { get; private set; }

        public ProfileAction Current =>
            IsFinished ? null : _running?.Action ?? (_next < _plan.Count ? _plan[_next].Action : null);

        // Raised on the engine thread when an action starts or ends, and when the run ends.
        public Action<EventRun> Changed { get; set; }

        public void Start()
        {
            if (_started)
                return;
            _started = true;
            _t0 = _scheduler.NowMs;
            _previousEnd = _t0;
            Advance();
        }

        public void FastTrack(string reason)
        {
            if (IsCancelled || IsFinished || _fast)
                return;
            _fast = true;
            Log.Info($"{_prefix} fast-tracked: {reason}");
            if (!_started)
                return;
            if (_holding)
            {
                ReleaseHold(_running, 0, true);
                return;
            }
            if (_running?.Action is BringToFrontAction)
            {
                LetGo(_running);
                return;
            }
            if (_timer != null)
            {
                _timer.Dispose();
                _timer = null;
                Advance();
            }
        }

        public void Cancel(string reason)
        {
            if (IsCancelled || IsFinished)
                return;
            IsCancelled = true;
            _cancelReason = reason;
            _cancel?.Cancel();
            _cancel = null;
            _timer?.Dispose();
            _timer = null;
            _holdCapTimer?.Dispose();
            _holdCapTimer = null;
            _running = null;
            _holding = false;
            for (int i = _next; i < _plan.Count; i++)
                Log.Info($"{_prefix} {Describe(_plan[i])}: cancelled ({reason})");
            _next = _plan.Count;
            IsFinished = true;
            Changed?.Invoke(this);
        }

        private void Advance()
        {
            if (IsCancelled || IsFinished || !_started || _running != null)
                return;
            if (_next >= _plan.Count)
            {
                Finish();
                return;
            }

            PlannedAction planned = _plan[_next];
            long now = _scheduler.NowMs;
            // A delay counts from the end of the previous action, so a slow display change still gets its full settling time.
            long due = _fast ? now : _previousEnd + planned.DelayMs;
            if (due > now)
            {
                _timer?.Dispose();
                _timer = _scheduler.Schedule((int)Math.Min(int.MaxValue, due - now), () =>
                {
                    _timer = null;
                    Advance();
                });
                return;
            }

            _next++;
            _launched++;
            Launch(planned, now);
            Changed?.Invoke(this);
        }

        private void Launch(PlannedAction planned, long now)
        {
            long offset = now - _t0;
            _running = planned;

            if (planned.Action is RunProgramAction run && run.HoldNext && !_fast)
                _holdCapTimer = _scheduler.Schedule(run.HoldCapSec * 1000, () => ReleaseHold(planned, run.HoldCapSec, false));

            var stopwatch = Stopwatch.StartNew();
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            Task<ActionOutcome> task;
            // The errors the action logs while it runs go to its line of the error summary.
            object owner = Log.BeginOwner(OwnerOf(planned));
            try
            {
                task = _execute(planned.Action, cancel.Token);
            }
            catch (Exception ex)
            {
                // An executor that throws instead of returning a task still gives an outcome, so the run cannot stall.
                task = Task.FromResult(ActionOutcome.Failure(ex.Message));
            }
            finally
            {
                Log.EndOwner(owner);
            }
            task.ContinueWith(t =>
            {
                ActionOutcome outcome = t.Status == TaskStatus.RanToCompletion && t.Result != null
                    ? t.Result
                    : ActionOutcome.Failure(t.Exception?.GetBaseException().Message ?? "the action did not complete");
                long elapsed = stopwatch.ElapsedMilliseconds;
                _scheduler.Post(() =>
                {
                    // Cancelled and disposed on the engine thread only, and disposed once the action is over.
                    if (_cancel == cancel)
                        _cancel = null;
                    cancel.Dispose();
                    OnOutcome(planned, outcome, offset, elapsed);
                });
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            if (_fast && planned.Action is BringToFrontAction)
                LetGo(planned);
        }

        // Bring to front can wait a minute for its program; a fast-tracked run does not wait for it, so the run that
        // took over is not held. The action goes on by itself, and its outcome is still logged.
        private void LetGo(PlannedAction planned)
        {
            if (_running != planned)
                return;
            Log.Info($"{_prefix} {Describe(planned)}: no longer waited for (fast-tracked)");
            // An action let go is on its own: cancelling this run later must not stop it.
            _cancel = null;
            _running = null;
            _previousEnd = _scheduler.NowMs;
            Advance();
        }

        private void OnOutcome(PlannedAction planned, ActionOutcome outcome, long offset, long elapsedMs)
        {
            string head = $"{_prefix} +{offset} ms {Describe(planned)}: ";
            string tail = $" ({elapsedMs} ms)";
            switch (outcome.Result)
            {
                case ActionResult.Failed:
                    Log.ErrorOf(OwnerOf(planned), head + "failed, " + outcome.Message + tail);
                    Failed++;
                    break;
                case ActionResult.Skipped:
                    // A skip leaves something asked for undone, unless there was nothing to do.
                    if (outcome.Quiet)
                    {
                        Log.Detailed(head + "skipped, " + outcome.Message + tail);
                        Succeeded++;
                    }
                    else
                    {
                        Log.ErrorOf(OwnerOf(planned), head + "skipped, " + outcome.Message + tail);
                        Failed++;
                    }
                    break;
                case ActionResult.Cancelled:
                    // Stopped by this run's cancel, it gets the run's reason, as the actions that had not started.
                    Log.Info(head + (outcome.ByRun && _cancelReason != null ? $"cancelled ({_cancelReason})" : "cancelled, " + outcome.Message) + tail);
                    break;
                default:
                    Log.Info(head + outcome.Message + tail);
                    Succeeded++;
                    break;
            }
            Changed?.Invoke(this);

            // A cancelled or fast-tracked run can still receive the outcome of an action it no longer waits for.
            if (_running != planned)
                return;

            if (planned.Action is RunProgramAction run && run.HoldNext && !_fast)
            {
                Task exited = outcome.Result == ActionResult.Succeeded ? outcome.ProgramExited : null;
                if (exited == null)
                {
                    if (outcome.Result == ActionResult.Succeeded)
                    {
                        Log.ErrorOf(OwnerOf(planned), $"{_prefix} {Describe(planned)}: no process to wait for; the next actions are not held");
                        Succeeded--;
                        Failed++;
                    }
                    ReleaseHold(planned, 0, false);
                }
                else if (exited.IsCompleted)
                    ReleaseHold(planned, 0, false);
                else
                {
                    _holding = true;
                    exited.ContinueWith(_ => _scheduler.Post(() => ReleaseHold(planned, 0, false)),
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
                return;
            }

            _holdCapTimer?.Dispose();
            _holdCapTimer = null;

            _running = null;
            _previousEnd = _scheduler.NowMs;
            Advance();
        }

        private void ReleaseHold(PlannedAction planned, int capSec, bool fastTracked)
        {
            if (planned == null || _running != planned)
                return;
            _running = null;
            _holding = false;
            _previousEnd = _scheduler.NowMs;
            _holdCapTimer?.Dispose();
            _holdCapTimer = null;
            if (fastTracked)
                Log.Info($"{_prefix} {Describe(planned)}: hold released (fast-tracked)");
            else if (capSec > 0)
                Log.Warning($"{_prefix} {Describe(planned)}: still running after {capSec} s; the next actions start now");
            else
                Log.Detailed($"{_prefix} {Describe(planned)}: finished at +{_scheduler.NowMs - _t0} ms; next actions released");
            Advance();
        }

        private void Finish()
        {
            if (IsFinished)
                return;
            IsFinished = true;
            _onFinished?.Invoke(this);
            Changed?.Invoke(this);
        }

        private static string Describe(PlannedAction planned)
        {
            string text = planned.Action.Describe();
            return string.IsNullOrEmpty(planned.Source) ? text : $"{text} (profile {planned.Source})";
        }
    }
}
