using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace AutoTrigger.Core.Logging
{
    public enum LogLevel
    {
        Error = 0,
        Warning = 1,
        Info = 2,
        Detailed = 3,
    }

    public static class Log
    {
        public const string FileName = "AutoTrigger.log";
        private const long MaxFileBytes = 1024 * 1024;
        private const int KeptFiles = 3;
        private const int MaxQueuedLines = 10000;
        private const string UserProfileToken = "%USERPROFILE%";

        private static readonly string UserProfile =
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/');

        private static readonly BlockingCollection<string> Queue = new BlockingCollection<string>(new ConcurrentQueue<string>());
        private static readonly object StartLock = new object();
        private static Thread _writer;
        private static string _directory;
        private static volatile int _level = (int)LogLevel.Error;

        public static string FilePath => _directory == null ? null : Path.Combine(_directory, FileName);

        // What the errors logged now belong to, on this thread and in the tasks it starts; see BeginOwner.
        private static readonly AsyncLocal<object> CurrentOwner = new AsyncLocal<object>();

        // Raised on the thread that logged the error, once it is queued for the file, with what the error belongs to
        // (the engine gives an ErrorOwner), or null for an error of AutoTrigger itself.
        public static event Action<object> ErrorWritten;

        public static LogLevel Level
        {
            get => (LogLevel)_level;
            set => _level = (int)value;
        }

        public static void Start(string directory, LogLevel level)
        {
            lock (StartLock)
            {
                Level = level;
                if (_writer != null)
                    return;
                _directory = directory;
                System.IO.Directory.CreateDirectory(directory);
                _writer = new Thread(WriterLoop) { IsBackground = true, Name = "AutoTrigger log writer" };
                _writer.Start();
            }
        }

        public static void Stop(TimeSpan timeout)
        {
            Thread writer;
            lock (StartLock)
                writer = _writer;
            if (writer == null)
                return;
            Queue.CompleteAdding();
            writer.Join(timeout);
        }

        public static bool IsEnabled(LogLevel level) => (int)level <= _level;

        // Windows writes its messages in its own language; the error code keeps them readable in an English log.
        public static string MessageOf(Exception exception) =>
            exception is Win32Exception win32 ? $"error {win32.NativeErrorCode}: {win32.Message}" : exception.Message;

        public static void Error(string message, Exception exception = null) => Write(LogLevel.Error, message, exception);

        public static void ErrorOf(object owner, string message) => Write(LogLevel.Error, message, null, owner);

        // Until EndOwner, errors logged on this thread and in the tasks it starts belong to owner, such as the errors
        // an action logs while it runs. Returns the owner to give back to EndOwner.
        public static object BeginOwner(object owner)
        {
            object previous = CurrentOwner.Value;
            CurrentOwner.Value = owner;
            return previous;
        }

        public static void EndOwner(object previous) => CurrentOwner.Value = previous;

        public static void Warning(string message, Exception exception = null) => Write(LogLevel.Warning, message, exception);

        public static void Info(string message) => Write(LogLevel.Info, message, null);

        public static void Detailed(string message) => Write(LogLevel.Detailed, message, null);

        public static void Write(LogLevel level, string message, Exception exception) => Write(level, message, exception, null);

        private static void Write(LogLevel level, string message, Exception exception, object owner)
        {
            if (!IsEnabled(level) || Queue.IsAddingCompleted)
                return;
            if (Queue.Count >= MaxQueuedLines)
                return;

            var sb = new StringBuilder(128);
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            sb.Append(' ').Append(LevelTag(level)).Append(' ').Append(message);
            if (exception != null)
            {
                if (level >= LogLevel.Detailed || Level >= LogLevel.Detailed)
                {
                    if (exception is Win32Exception win32)
                        sb.Append(" (error ").Append(win32.NativeErrorCode).Append(')');
                    sb.Append(Environment.NewLine).Append(exception);
                }
                else
                {
                    sb.Append(" (").Append(exception.GetType().Name).Append(": ").Append(MessageOf(exception)).Append(')');
                }
            }
            bool queued;
            try
            {
                queued = Queue.TryAdd(HideUserProfile(sb.ToString(), UserProfile));
            }
            catch (InvalidOperationException)
            {
                queued = false;
            }
            if (queued && level == LogLevel.Error)
                ErrorWritten?.Invoke(owner ?? CurrentOwner.Value);
        }

        // Logs are attached to bug reports: the user folder, and so the user name, becomes %USERPROFILE%.
        public static string HideUserProfile(string text, string profile)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(profile))
                return text;
            StringBuilder hidden = null;
            int start = 0;
            int search = 0;
            int found;
            while ((found = text.IndexOf(profile, search, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                int end = found + profile.Length;
                search = end;
                if (end < text.Length && char.IsLetterOrDigit(text[end]))
                    continue;
                hidden = hidden ?? new StringBuilder(text.Length);
                hidden.Append(text, start, found - start).Append(UserProfileToken);
                start = end;
            }
            return hidden == null ? text : hidden.Append(text, start, text.Length - start).ToString();
        }

        private static string LevelTag(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Error: return "[ERROR]  ";
                case LogLevel.Warning: return "[WARNING]";
                case LogLevel.Info: return "[INFO]   ";
                default: return "[DETAIL] ";
            }
        }

        private static void WriterLoop()
        {
            var batch = new StringBuilder();
            foreach (string first in Queue.GetConsumingEnumerable())
            {
                batch.Clear();
                batch.Append(first).Append(Environment.NewLine);
                while (batch.Length < 64 * 1024 && Queue.TryTake(out string next))
                    batch.Append(next).Append(Environment.NewLine);
                try
                {
                    WriteBatch(batch.ToString());
                }
                catch (Exception)
                {
                    // Logging must never take the app down; a batch that cannot be written is dropped.
                }
            }
        }

        private static void WriteBatch(string text)
        {
            string path = FilePath;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    RotateIfNeeded(path);
                    using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
                        writer.Write(text);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
                catch (UnauthorizedAccessException)
                {
                    return;
                }
            }
        }

        private static void RotateIfNeeded(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < MaxFileBytes)
                return;
            string dir = info.DirectoryName;
            string stem = Path.GetFileNameWithoutExtension(path);
            string Rotated(int n) => Path.Combine(dir, $"{stem}.{n}.log");

            string oldest = Rotated(KeptFiles - 1);
            if (File.Exists(oldest))
                File.Delete(oldest);
            for (int n = KeptFiles - 2; n >= 1; n--)
            {
                if (File.Exists(Rotated(n)))
                    File.Move(Rotated(n), Rotated(n + 1));
            }
            File.Move(path, Rotated(1));
        }

        public static bool TryParseLevel(string text, out LogLevel level)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "errors":
                case "error":
                    level = LogLevel.Error;
                    return true;
                case "warnings":
                case "warning":
                    level = LogLevel.Warning;
                    return true;
                case "info":
                    level = LogLevel.Info;
                    return true;
                case "detailed":
                    level = LogLevel.Detailed;
                    return true;
                default:
                    level = LogLevel.Error;
                    return false;
            }
        }

        public static string LevelToText(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Warning: return "warnings";
                case LogLevel.Info: return "info";
                case LogLevel.Detailed: return "detailed";
                default: return "errors";
            }
        }
    }
}
