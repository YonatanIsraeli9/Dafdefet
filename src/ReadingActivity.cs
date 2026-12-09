using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private DispatcherTimer readingTimer;
        private DateTime readingStarted;

        private void ConfigureReadingActivity()
        {
            readingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            readingTimer.Tick += delegate { RecordReadingTime(DateTime.UtcNow); };
            Activated += delegate { StartReadingTime(); };
            Deactivated += delegate { StopReadingTime(); };
            StateChanged += delegate
            {
                if (WindowState == WindowState.Minimized) StopReadingTime();
                else StartReadingTime();
            };
        }

        private void StartReadingTime()
        {
            if (active == null || (readingScroll == null && epubSpread == null) || !IsActive || WindowState == WindowState.Minimized ||
                readingStarted != DateTime.MinValue) return;
            readingStarted = DateTime.UtcNow;
            readingTimer.Start();
        }

        private void StopReadingTime()
        {
            readingTimer.Stop();
            RecordReadingTime(DateTime.UtcNow);
            readingStarted = DateTime.MinValue;
        }

        private void RecordReadingTime(DateTime now)
        {
            if (readingStarted == DateTime.MinValue) return;
            var elapsed = (now - readingStarted).TotalSeconds;
            if (elapsed < 0 || elapsed > 45)
            {
                readingStarted = now;
                return;
            }
            var wholeSeconds = (int)elapsed;
            if (wholeSeconds == 0) return;
            var first = readingStarted.ToLocalTime();
            var through = readingStarted.AddSeconds(wholeSeconds);
            var last = through.ToLocalTime();
            if (first.Date == last.Date) AddReadingSeconds(first.Date, wholeSeconds);
            else
            {
                var midnight = last.Date.ToUniversalTime();
                var before = Math.Max(0, Math.Min(wholeSeconds, (int)(midnight - readingStarted).TotalSeconds));
                AddReadingSeconds(first.Date, before);
                AddReadingSeconds(last.Date, wholeSeconds - before);
            }
            readingStarted = through;
            ScheduleSave(280);
        }

        private void AddReadingSeconds(DateTime day, int seconds)
        {
            if (seconds == 0) return;
            var history = library.Data.ReadingSeconds;
            var key = DayKey(day);
            int total;
            history.TryGetValue(key, out total);
            history[key] = total + seconds;
        }

        private static string DayKey(DateTime day) { return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        private void RefreshReadingStats()
        {
            if (statBookCount == null) return;
            statBookCount.Text = library.Data.Books.Count.ToString(CultureInfo.CurrentCulture);
            var today = DateTime.Today;
            var entry = today.ToString("yyyy-MM-", CultureInfo.InvariantCulture);
            var history = library.Data.ReadingSeconds;
            var minutes = history.Where(item => item.Key.StartsWith(entry, StringComparison.Ordinal)).Sum(item => (long)item.Value) / 60;
            statReadingTime.Text = minutes == 1 ? "דקה אחת" : minutes + " דקות";
            var day = history.ContainsKey(DayKey(today)) ? today : today.AddDays(-1);
            var streak = 0;
            while (history.ContainsKey(DayKey(day)))
            {
                streak++;
                day = day.AddDays(-1);
            }
            statReadingStreak.Text = streak == 1 ? "יום אחד" : streak + " ימים";
        }
    }
}
