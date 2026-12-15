using SkyEditor.Utilities.AsyncFor;
using System;
using System.Threading;

namespace SkyEditor.CtrToolkit
{
    public class ProcessingProgressedToken : ProgressReportToken
    {
        /// <summary>
        /// Raised when either <see cref="TotalFileCount"/> or <see cref="ProcessedFileCount"/> changed
        /// </summary>
        public event EventHandler? FileCountChanged;

        /// <summary>
        /// Number of files that have been processed
        /// </summary>
        public int ProcessedFileCount
        {
            get
            {
                return _processedFileCount;
            }
            set
            {
                _processedFileCount = value;
                UpdateProgress();
                FileCountChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        private int _processedFileCount;

        /// <summary>
        /// Total number of files
        /// </summary>
        public int TotalFileCount
        {
            get
            {
                return _totalFileCount;
            }
            set
            {
                _totalFileCount = value;
                UpdateProgress();
                FileCountChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        private int _totalFileCount;

        /// <summary>
        /// Atomically increments <see cref="ProcessedFileCount"/> and notifies listeners.
        /// </summary>
        public void IncrementProcessedFileCount()
        {
            Interlocked.Increment(ref _processedFileCount);
            UpdateProgress();
            FileCountChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Updates both <see cref="ProcessedFileCount"/> and <see cref="TotalFileCount"/> before raising progress events.
        /// </summary>
        public void SetFileCounts(int processedFileCount, int totalFileCount)
        {
            Volatile.Write(ref _processedFileCount, processedFileCount);
            Volatile.Write(ref _totalFileCount, totalFileCount);
            UpdateProgress();
            FileCountChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateProgress()
        {
            var total = Volatile.Read(ref _totalFileCount);
            var processed = Volatile.Read(ref _processedFileCount);
            if (total > 0)
            {
                IsIndeterminate = false;
                Progress = Math.Min(1f, (float)processed / total);
            }
            else
            {
                IsIndeterminate = true;
                Progress = 0;
            }
        }
    }
}
