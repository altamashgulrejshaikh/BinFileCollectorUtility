using System;
using System.Threading;

namespace BinFileCollectorPro.Models
{
    public class ScanStats
    {
        private int _foldersScanned;
        private int _filesScanned;
        private int _binFilesFound;
        private int _filesCopied;
        private long _totalBytesCopied;

        public int FoldersScanned
        {
            get => Volatile.Read(ref _foldersScanned);
            set => Volatile.Write(ref _foldersScanned, value);
        }

        public int FilesScanned
        {
            get => Volatile.Read(ref _filesScanned);
            set => Volatile.Write(ref _filesScanned, value);
        }

        public int BinFilesFound
        {
            get => Volatile.Read(ref _binFilesFound);
            set => Volatile.Write(ref _binFilesFound, value);
        }

        public int FilesCopied
        {
            get => Volatile.Read(ref _filesCopied);
            set => Volatile.Write(ref _filesCopied, value);
        }

        public long TotalBytesCopied
        {
            get => Volatile.Read(ref _totalBytesCopied);
            set => Volatile.Write(ref _totalBytesCopied, value);
        }

        public TimeSpan ElapsedTime { get; set; }
        public TimeSpan RemainingTime { get; set; }
        public double FilesPerSecond { get; set; }
        public double MegabytesPerSecond { get; set; }

        public void IncrementFolders() => Interlocked.Increment(ref _foldersScanned);
        public void IncrementFiles() => Interlocked.Increment(ref _filesScanned);
        public void IncrementBinFiles() => Interlocked.Increment(ref _binFilesFound);
        public void IncrementCopied() => Interlocked.Increment(ref _filesCopied);
        public void AddBytesCopied(long bytes) => Interlocked.Add(ref _totalBytesCopied, bytes);

        public void Reset()
        {
            FoldersScanned = 0;
            FilesScanned = 0;
            BinFilesFound = 0;
            FilesCopied = 0;
            TotalBytesCopied = 0;
            ElapsedTime = TimeSpan.Zero;
            RemainingTime = TimeSpan.Zero;
            FilesPerSecond = 0;
            MegabytesPerSecond = 0;
        }
    }
}
