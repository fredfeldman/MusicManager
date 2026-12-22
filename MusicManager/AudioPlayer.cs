using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace MusicManager
{
    public enum PlaybackState
    {
        Stopped,
        Playing,
        Paused
    }

    /// <summary>
    /// Plays one file at a time through Windows MCI. All members must be called on the UI thread.
    /// </summary>
    public sealed class AudioPlayer : IDisposable
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr hwndCallback);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool mciGetErrorString(int errorCode, StringBuilder errorText, int errorTextLength);

        private readonly DispatcherTimer positionTimer;
        private bool isOpen;
        private int volume = 50;

        public event EventHandler? StateChanged;
        public event EventHandler? PositionChanged;

        /// <summary>Raised when a track plays to its end, but not when it is stopped by the user.</summary>
        public event EventHandler? PlaybackEnded;

        public PlaybackState State { get; private set; } = PlaybackState.Stopped;
        public TimeSpan Duration { get; private set; }
        public TimeSpan Position { get; private set; }

        public AudioPlayer()
        {
            positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            positionTimer.Tick += PositionTimer_Tick;
        }

        /// <summary>Opens a file, paused at the given position. Throws if it cannot be opened.</summary>
        public void Load(string filePath, TimeSpan startPosition = default)
        {
            Stop();

            if (!File.Exists(filePath))
                throw new FileNotFoundException($"The file could not be found:\n{filePath}", filePath);

            Send($"open \"{filePath}\" type mpegvideo alias MediaFile");
            isOpen = true;

            try
            {
                Send("set MediaFile time format milliseconds");
                Duration = QueryMilliseconds("length");
                ApplyVolume();

                if (startPosition > TimeSpan.Zero && startPosition < Duration)
                {
                    Send($"seek MediaFile to {(long)startPosition.TotalMilliseconds}");
                    Position = startPosition;
                }
            }
            catch
            {
                Stop();
                throw;
            }

            SetState(PlaybackState.Paused);
        }

        public void Play()
        {
            if (!isOpen) return;

            // "play" after "pause" makes MCI skip to the end of MP3 and WAV files, so use "resume" there.
            Send(QueryMode() == "paused" ? "resume MediaFile" : "play MediaFile");
            SetState(PlaybackState.Playing);
        }

        public void Pause()
        {
            if (State != PlaybackState.Playing) return;

            Send("pause MediaFile");
            SetState(PlaybackState.Paused);
        }

        public void Stop()
        {
            if (isOpen)
            {
                TrySend("close MediaFile");
                isOpen = false;
            }

            Position = TimeSpan.Zero;
            Duration = TimeSpan.Zero;
            SetState(PlaybackState.Stopped);
        }

        public void Seek(TimeSpan position)
        {
            if (!isOpen) return;

            position = TimeSpan.FromMilliseconds(Math.Clamp(position.TotalMilliseconds, 0, Duration.TotalMilliseconds));
            Send($"seek MediaFile to {(long)position.TotalMilliseconds}");
            if (State == PlaybackState.Playing)
            {
                Send("play MediaFile");
            }

            Position = position;
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Sets the volume (0-100). It is kept and applied to every file opened afterwards.</summary>
        public void SetVolume(int value)
        {
            volume = Math.Clamp(value, 0, 100);
            ApplyVolume();
        }

        public void Dispose()
        {
            Stop();
            positionTimer.Tick -= PositionTimer_Tick;
        }

        private void ApplyVolume()
        {
            if (isOpen)
            {
                TrySend($"setaudio MediaFile volume to {volume * 10}");
            }
        }

        private void PositionTimer_Tick(object? sender, EventArgs e)
        {
            if (State != PlaybackState.Playing) return;

            // MCI reports "stopped" once it reaches the end of the file.
            if (QueryMode() is "stopped" or "")
            {
                Stop();
                PlaybackEnded?.Invoke(this, EventArgs.Empty);
                return;
            }

            Position = QueryMilliseconds("position");
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SetState(PlaybackState state)
        {
            positionTimer.IsEnabled = state == PlaybackState.Playing;
            if (State == state) return;

            State = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static TimeSpan QueryMilliseconds(string item) =>
            long.TryParse(QueryStatus(item), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? TimeSpan.FromMilliseconds(value)
                : TimeSpan.Zero;

        private static string QueryMode() => QueryStatus("mode");

        /// <summary>Returns a status value, or an empty string if it is not available.</summary>
        private static string QueryStatus(string item)
        {
            var buffer = new StringBuilder(128);
            return mciSendString($"status MediaFile {item}", buffer, buffer.Capacity, IntPtr.Zero) == 0
                ? buffer.ToString()
                : string.Empty;
        }

        private static bool TrySend(string command) => mciSendString(command, null, 0, IntPtr.Zero) == 0;

        private static void Send(string command)
        {
            var error = mciSendString(command, null, 0, IntPtr.Zero);
            if (error == 0) return;

            var text = new StringBuilder(256);
            throw new InvalidOperationException(
                mciGetErrorString(error, text, text.Capacity) ? text.ToString() : $"Windows audio error {error}.");
        }
    }
}
