using System;
using System.Collections.Generic;
using System.Linq;
using AutoTrigger.Core.Engine;
using AutoTrigger.Core.Text;

namespace AutoTrigger.Core.Model
{
    // The errors not cleared yet, by source: an application, or AutoTrigger itself for a profile run without an
    // application and for its own errors. The most recent source comes first; only Clear removes one.
    public sealed class ErrorSummary
    {
        public static readonly Guid AutoTrigger = Guid.Empty;

        private const string Separator = " \u00B7 ";

        private readonly List<ErrorSource> _sources = new List<ErrorSource>();

        public IReadOnlyList<ErrorSource> Sources => _sources;

        public bool HasErrors => _sources.Count > 0;

        public bool HasError(Guid source) => _sources.Exists(s => s.Id == source);

        // An error with no owner is AutoTrigger's own. A run without an application, or of an application deleted
        // since, also goes to the AutoTrigger line. The window gives the names of events, profiles and actions.
        public void Add(ErrorOwner owner, IEnumerable<AppEntry> applications, Func<EventKind, string> eventName,
            Func<string, string> profileName, Func<ProfileAction, string> actionName)
        {
            if (owner == null)
            {
                Add(AutoTrigger, Texts.AppName, null);
                return;
            }
            AppEntry app = owner.AppId == Guid.Empty ? null : applications.FirstOrDefault(a => a.Id == owner.AppId);
            string line = LineOf(owner, eventName, profileName, actionName);
            if (app == null)
                Add(AutoTrigger, Texts.AppName, line);
            else
                Add(app.Id, app.DisplayName, line);
        }

        // line: what failed, null for an error without an action. A line already listed is not listed twice.
        public void Add(Guid source, string name, string line)
        {
            ErrorSource found = _sources.Find(s => s.Id == source);
            if (found == null)
                found = new ErrorSource(source);
            else
                _sources.Remove(found);
            _sources.Insert(0, found);
            found.Name = name;
            if (!string.IsNullOrEmpty(line) && !found.Lines.Contains(line))
                found.Lines.Add(line);
        }

        public bool Clear(Guid source) => _sources.RemoveAll(s => s.Id == source) > 0;

        // A renamed application shows its new name; a deleted one keeps its last name.
        public void Rename(IEnumerable<AppEntry> applications)
        {
            foreach (ErrorSource source in _sources)
            {
                if (source.Id == AutoTrigger)
                {
                    source.Name = Texts.AppName;
                    continue;
                }
                AppEntry app = applications.FirstOrDefault(a => a.Id == source.Id);
                if (app != null)
                    source.Name = app.DisplayName;
            }
        }

        // "Event · profile · action": what ran it, the profile that holds the action, and the action or step.
        public static string LineOf(ErrorOwner owner, Func<EventKind, string> eventName, Func<string, string> profileName,
            Func<ProfileAction, string> actionName)
        {
            var parts = new List<string> { OriginOf(owner, eventName) };
            if (owner.ProfileName != null)
                parts.Add(profileName(owner.ProfileName));
            if (owner.Action != null)
                parts.Add(actionName(owner.Action));
            else if (!string.IsNullOrEmpty(owner.Step))
                parts.Add(owner.Step);
            return string.Join(Separator, parts);
        }

        private static string OriginOf(ErrorOwner owner, Func<EventKind, string> eventName)
        {
            switch (owner.Origin)
            {
                case RunOrigin.Launch:
                    return Texts.LaunchButton;
                case RunOrigin.KeyboardShortcut:
                    return owner.Kind == EventKind.Closed ? Texts.KeyboardShortcutClosed : Texts.KeyboardShortcutStarted;
                default:
                    return eventName(owner.Kind);
            }
        }
    }

    public sealed class ErrorSource
    {
        public ErrorSource(Guid id) => Id = id;

        public Guid Id { get; }

        // The name shown; Rename keeps it in step with the settings, and a deleted application keeps its last name.
        public string Name { get; set; }

        public List<string> Lines { get; } = new List<string>();
    }
}
