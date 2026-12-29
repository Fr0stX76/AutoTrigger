using System;
using AutoTrigger.Core.Json;

namespace AutoTrigger.Core.Model
{
    public abstract class ProfileAction
    {
        public const int MaxDelayMs = 600000;
        public const int DelayStepMs = 100;

        private int _delayMs;

        public abstract string Type { get; }

        public int DelayMs
        {
            get => _delayMs;
            set
            {
                int rounded = (int)Math.Round(value / (double)DelayStepMs, MidpointRounding.AwayFromZero) * DelayStepMs;
                _delayMs = Math.Max(0, Math.Min(MaxDelayMs, rounded));
            }
        }

        public virtual bool IsHardwareChange => false;

        // Only Run program, Close program, Bring to front and Hotkey take a name: the other actions already say what they do.
        public virtual bool CanBeNamed => false;

        // Shown on the action card instead of its own summary; empty by default.
        public string Name { get; set; } = string.Empty;

        public string Describe()
        {
            string text = DescribeAction();
            return CanBeNamed && !string.IsNullOrWhiteSpace(Name) ? text + " '" + Name.Trim() + "'" : text;
        }

        protected abstract string DescribeAction();
    }

    public sealed class RunProgramAction : ProfileAction
    {
        public const string TypeName = "runProgram";
        public const int DefaultHoldCapSec = 30;
        public const int MinHoldCapSec = 1;
        public const int MaxHoldCapSec = 3600;

        private int _holdCapSec = DefaultHoldCapSec;

        public override string Type => TypeName;

        public string Path { get; set; } = string.Empty;

        public string Arguments { get; set; } = string.Empty;

        public bool HoldNext { get; set; }

        public bool HideConsole { get; set; }

        public bool SkipIfRunning { get; set; }

        public int HoldCapSec
        {
            get => _holdCapSec;
            set => _holdCapSec = Math.Max(MinHoldCapSec, Math.Min(MaxHoldCapSec, value));
        }

        public override bool CanBeNamed => true;

        protected override string DescribeAction() => "Run program " + FileName(Path);

        // A path pasted from Explorer keeps its quotes, and .NET Framework refuses quotes or a typo such as '|' in a
        // file name; the log line must never throw, or the run it belongs to would stop.
        private static string FileName(string path)
        {
            string cleaned = (path ?? string.Empty).Trim().Trim('"');
            try
            {
                return System.IO.Path.GetFileName(cleaned);
            }
            catch (ArgumentException)
            {
                return cleaned;
            }
        }
    }

    public sealed class CloseProgramAction : ProfileAction
    {
        public const string TypeName = "closeProgram";
        public const int DefaultForceAfterSec = 5;
        public const int MinForceAfterSec = 0;
        public const int MaxForceAfterSec = 600;

        private int _forceAfterSec = DefaultForceAfterSec;

        public override string Type => TypeName;

        public string Target { get; set; } = string.Empty;

        public bool Force { get; set; }

        public int ForceAfterSec
        {
            get => _forceAfterSec;
            set => _forceAfterSec = Math.Max(MinForceAfterSec, Math.Min(MaxForceAfterSec, value));
        }

        public override bool CanBeNamed => true;

        protected override string DescribeAction() => "Close program " + Target;
    }

    public sealed class BringToFrontAction : ProfileAction
    {
        public const string TypeName = "bringToFront";
        public const int DefaultWaitSec = 60;
        public const int MinWaitSec = 1;
        public const int MaxWaitSec = 120;
        public const int DefaultAfterStartSec = 15;
        public const int MinAfterStartSec = 1;
        public const int MaxAfterStartSec = 60;

        private int _waitSec = DefaultWaitSec;
        private int _afterStartSec = DefaultAfterStartSec;

        public override string Type => TypeName;

        public string Target { get; set; } = string.Empty;

        // How long the program must have been running first, as a game can lose the front while it loads.
        public int AfterStartSec
        {
            get => _afterStartSec;
            set => _afterStartSec = Math.Max(MinAfterStartSec, Math.Min(MaxAfterStartSec, value));
        }

        // How long to wait, from the start of the action, for the program, its time after start and its window.
        public int WaitSec
        {
            get => _waitSec;
            set => _waitSec = Math.Max(MinWaitSec, Math.Min(MaxWaitSec, value));
        }

        public override bool CanBeNamed => true;

        protected override string DescribeAction() => "Bring to front " + Target;
    }

    public sealed class IncludeProfileAction : ProfileAction
    {
        public const string TypeName = "includeProfile";

        public override string Type => TypeName;

        public Guid ProfileId { get; set; }

        protected override string DescribeAction() => "Reference profile " + ProfileId.ToString("D");
    }

    public enum HdrChange
    {
        Unchanged,
        On,
        Off,
    }

    public sealed class DisplayAction : ProfileAction
    {
        public const string TypeName = "display";

        public override string Type => TypeName;

        public override bool IsHardwareChange => true;

        public Guid DisplayId { get; set; }

        public HdrChange Hdr { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public uint RefreshNumerator { get; set; }

        public uint RefreshDenominator { get; set; } = 1;

        public bool RefreshMax { get; set; }

        public int ColorDepthBpc { get; set; }

        public string ColorFormat { get; set; } = string.Empty;

        public string DynamicRange { get; set; } = string.Empty;

        protected override string DescribeAction() => "Display";
    }

    public sealed class WindowsSettingsAction : ProfileAction
    {
        public const string TypeName = "windowsSettings";
        public const string AudioTypeName = "audio";
        public const string PowerPlanTypeName = "powerPlan";
        public const string ScreenSaverTypeName = "screenSaver";

        public override string Type => TypeName;

        public override bool IsHardwareChange => true;

        public string PlaybackDevice { get; set; } = string.Empty;

        public string RecordDevice { get; set; } = string.Empty;

        public string PlaybackName { get; set; } = string.Empty;

        public string RecordName { get; set; } = string.Empty;

        public Guid PlanId { get; set; }

        public string PlanName { get; set; } = string.Empty;

        public bool? ScreenSaverOn { get; set; }

        public bool ChangesAudio => !string.IsNullOrWhiteSpace(PlaybackDevice) || !string.IsNullOrWhiteSpace(RecordDevice);

        public bool ChangesPowerPlan => PlanId != Guid.Empty;

        public bool HasChanges => ChangesAudio || ChangesPowerPlan || ScreenSaverOn.HasValue;

        protected override string DescribeAction() => "Windows settings";
    }

    public sealed class PressHotkeyAction : ProfileAction
    {
        public const string TypeName = "sendKeys";

        public override string Type => TypeName;

        public KeyCombination Keys { get; set; } = new KeyCombination();

        public override bool CanBeNamed => true;

        protected override string DescribeAction() => "Hotkey " + KeyNames.Readable(Keys);
    }

    public sealed class UnknownAction : ProfileAction
    {
        public UnknownAction(string typeName, JsonValue raw)
        {
            TypeName = typeName ?? string.Empty;
            Raw = raw;
        }

        public string TypeName { get; }

        public JsonValue Raw { get; }

        public override string Type => TypeName;

        protected override string DescribeAction() => "Unknown action '" + TypeName + "'";
    }
}
