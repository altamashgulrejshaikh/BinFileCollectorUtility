using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BinFileCollectorPro.Models;

namespace BinFileCollectorPro.Services
{
    public enum CopyErrorDecision
    {
        Retry,
        Cancel,
        Ignore
    }

    public class FileCollectorService
    {
        private readonly LoggerService _logger;
        
        // Progress and event callbacks
        public event Action<string>? OnFolderScanned;
        public event Action<string>? OnFileFound;
        public event Action<string, long>? OnFileCopied;
        public event Action<long>? OnBytesCopied;
        public event Action<string, LogLevel>? OnLogMessage;
        public event Action<ScanStats>? OnStatsUpdated;
        
        // Error prompt delegate - resolves on the UI thread
        public Func<string, Exception, Task<CopyErrorDecision>>? PromptUserOnError { get; set; }

        public FileCollectorService(LoggerService logger)
        {
            _logger = logger;
        }

        public async Task<ScanStats> RunCollectionAsync(
            string sourcePath, 
            string destinationPath, 
            CancellationToken ct)
        {
            var stats = new ScanStats();
            var binFiles = new ConcurrentBag<string>();

            // Initialize logger
            _logger.Initialize(destinationPath, sourcePath);
            OnLogMessage?.Invoke("Initialized CopyLog.txt in destination.", LogLevel.Info);
            OnLogMessage?.Invoke("Starting recursive folder scan...", LogLevel.Info);

            var startTime = DateTime.Now;

            // --- PHASE 1: SCANNING ---
            await Task.Run(() => ScanDirectoryParallel(sourcePath, binFiles, stats, ct), ct);

            if (ct.IsCancellationRequested)
            {
                OnLogMessage?.Invoke("Scan cancelled by user.", LogLevel.Warning);
                throw new OperationCanceledException(ct);
            }

            stats.BinFilesFound = binFiles.Count;
            OnLogMessage?.Invoke($"Scan completed. Found {stats.BinFilesFound} valid firmware file(s) in {stats.FoldersScanned} folder(s).", LogLevel.Success);

            if (stats.BinFilesFound == 0)
            {
                stats.ElapsedTime = DateTime.Now - startTime;
                _logger.FinalizeLog(0);
                return stats;
            }

            // Ensure destination exists
            if (!Directory.Exists(destinationPath))
            {
                Directory.CreateDirectory(destinationPath);
                OnLogMessage?.Invoke($"Created destination folder: {destinationPath}", LogLevel.Info);
            }

            OnLogMessage?.Invoke("Starting copy operation...", LogLevel.Info);

            // --- PHASE 2: COPYING ---
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = 4, // Safe and performant concurrency
                CancellationToken = ct
            };

            // Keep track of active throughput timing
            var timerTask = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(1000);
                    stats.ElapsedTime = DateTime.Now - startTime;
                    
                    // Calculate speed
                    double elapsedSec = stats.ElapsedTime.TotalSeconds;
                    if (elapsedSec > 0)
                    {
                        stats.FilesPerSecond = stats.FilesCopied / elapsedSec;
                        stats.MegabytesPerSecond = (stats.TotalBytesCopied / (1024.0 * 1024.0)) / elapsedSec;
                    }

                    // Estimate remaining time
                    if (stats.FilesCopied > 0 && stats.FilesCopied < stats.BinFilesFound)
                    {
                        double remainingSec = (stats.BinFilesFound - stats.FilesCopied) / stats.FilesPerSecond;
                        stats.RemainingTime = TimeSpan.FromSeconds(remainingSec);
                    }
                    else
                    {
                        stats.RemainingTime = TimeSpan.Zero;
                    }

                    OnStatsUpdated?.Invoke(stats);
                }
            }, ct);

            try
            {
                await Parallel.ForEachAsync(binFiles, parallelOptions, async (srcFile, token) =>
                {
                    await CopyFileWithRetryAsync(srcFile, destinationPath, stats, token);
                });
            }
            catch (OperationCanceledException)
            {
                OnLogMessage?.Invoke("Copy operation was cancelled.", LogLevel.Warning);
                throw;
            }
            catch (Exception ex)
            {
                OnLogMessage?.Invoke($"Critical error during copy: {ex.Message}", LogLevel.Error);
                throw;
            }

            // Finalize Stats
            stats.ElapsedTime = DateTime.Now - startTime;
            stats.RemainingTime = TimeSpan.Zero;
            if (stats.ElapsedTime.TotalSeconds > 0)
            {
                stats.FilesPerSecond = stats.FilesCopied / stats.ElapsedTime.TotalSeconds;
                stats.MegabytesPerSecond = (stats.TotalBytesCopied / (1024.0 * 1024.0)) / stats.ElapsedTime.TotalSeconds;
            }
            OnStatsUpdated?.Invoke(stats);

            // Finalize Log
            _logger.FinalizeLog(stats.FilesCopied);
            OnLogMessage?.Invoke($"Finished copying. Successfully copied {stats.FilesCopied} of {stats.BinFilesFound} files.", LogLevel.Success);

            return stats;
        }

        private void ScanDirectoryParallel(
            string rootDir, 
            ConcurrentBag<string> binFiles, 
            ScanStats stats, 
            CancellationToken ct)
        {
            var queue = new ConcurrentQueue<string>();
            queue.Enqueue(rootDir);

            int busyWorkers = 0;
            int maxConcurrency = Math.Max(2, Environment.ProcessorCount);
            var tasks = new List<Task>();

            for (int i = 0; i < maxConcurrency; i++)
            {
                tasks.Add(Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        if (queue.TryDequeue(out string? currentDir))
                        {
                            Interlocked.Increment(ref busyWorkers);

                            try
                            {
                                OnFolderScanned?.Invoke(currentDir);
                                stats.IncrementFolders();
                                OnLogMessage?.Invoke("Scanning folder...", LogLevel.Info);

                                // Get all .bin files in this folder
                                var allBinFiles = Directory.GetFiles(currentDir, "*.bin");
                                var selectedFiles = new List<string>();

                                if (allBinFiles.Length > 0)
                                {
                                    foreach (var file in allBinFiles)
                                    {
                                        string fileName = Path.GetFileName(file);

                                        if (fileName.Contains("bootloader", StringComparison.OrdinalIgnoreCase))
                                        {
                                            OnLogMessage?.Invoke($"Skipped bootloader binary: {fileName}", LogLevel.Warning);
                                            continue;
                                        }

                                        if (fileName.Contains("partitions", StringComparison.OrdinalIgnoreCase))
                                        {
                                            OnLogMessage?.Invoke($"Skipped partition binary: {fileName}", LogLevel.Warning);
                                            continue;
                                        }

                                        if (fileName.Contains("Extra_1", StringComparison.OrdinalIgnoreCase))
                                        {
                                            OnLogMessage?.Invoke($"Skipped Extra_1 binary: {fileName}", LogLevel.Warning);
                                            continue;
                                        }

                                        selectedFiles.Add(file);
                                    }
                                }

                                // Add selected files
                                foreach (var file in selectedFiles)
                                {
                                    if (ct.IsCancellationRequested) break;
                                    binFiles.Add(file);
                                    OnFileFound?.Invoke(file);
                                    stats.IncrementFiles();
                                }

                                // Queue subdirectories
                                var subDirs = Directory.GetDirectories(currentDir);
                                foreach (var dir in subDirs)
                                {
                                    if (ct.IsCancellationRequested) break;
                                    queue.Enqueue(dir);
                                }
                            }
                            catch (UnauthorizedAccessException)
                            {
                                OnLogMessage?.Invoke($"Permission Denied: '{currentDir}'. Skipping.", LogLevel.Warning);
                            }
                            catch (Exception ex)
                            {
                                OnLogMessage?.Invoke($"Error scanning '{currentDir}': {ex.Message}", LogLevel.Error);
                            }
                            finally
                            {
                                Interlocked.Decrement(ref busyWorkers);
                            }
                        }
                        else
                        {
                            // If no workers are busy and queue is empty, there is nothing left to process
                            if (Volatile.Read(ref busyWorkers) == 0 && queue.IsEmpty)
                            {
                                break;
                            }
                            // Back off slightly
                            await Task.Delay(1, ct);
                        }
                    }
                }, ct));
            }

            Task.WhenAll(tasks).GetAwaiter().GetResult();
        }

        private async Task CopyFileWithRetryAsync(
            string srcFile, 
            string destinationDir, 
            ScanStats stats, 
            CancellationToken token)
        {
            string fileName = Path.GetFileName(srcFile);
            string destFile = Path.Combine(destinationDir, fileName);

            // Resolve duplicate filename collisions by appending suffix
            lock (this)
            {
                int suffix = 1;
                string nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
                string ext = Path.GetExtension(fileName);
                while (File.Exists(destFile))
                {
                    destFile = Path.Combine(destinationDir, $"{nameWithoutExt}_{suffix}{ext}");
                    suffix++;
                }
                
                // Touch the file to reserve the spot in the multi-threaded file check
                try
                {
                    using (File.Create(destFile)) { }
                }
                catch (Exception ex)
                {
                    OnLogMessage?.Invoke($"Failed to reserve destination spot for '{fileName}': {ex.Message}", LogLevel.Error);
                }
            }

            string finalFileName = Path.GetFileName(destFile);
            bool success = false;

            while (!success && !token.IsCancellationRequested)
            {
                try
                {
                    // Copy using async streams and custom buffering
                    using (var sourceStream = new FileStream(srcFile, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true))
                    using (var destStream = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
                    {
                        byte[] buffer = new byte[81920]; // 80 KB buffer for high-speed transfer
                        int bytesRead;
                        while ((bytesRead = await sourceStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                        {
                            await destStream.WriteAsync(buffer, 0, bytesRead, token);
                            
                            // Update total byte stats
                            stats.AddBytesCopied(bytesRead);
                            OnBytesCopied?.Invoke(bytesRead);
                        }
                    }

                    // Success
                    success = true;
                    stats.IncrementCopied();
                    _logger.LogCopiedFile(finalFileName);
                    OnFileCopied?.Invoke(finalFileName, new FileInfo(destFile).Length);
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested)
                    {
                        // Clean up partial file on cancel
                        try { if (File.Exists(destFile)) File.Delete(destFile); } catch { }
                        throw new OperationCanceledException(token);
                    }

                    // Check if it's a Disk Full exception
                    if (ex is IOException ioEx && IsDiskFullException(ioEx))
                    {
                        OnLogMessage?.Invoke($"Disk Full! Stopped copying '{fileName}'.", LogLevel.Error);
                        // Clean up partial file
                        try { if (File.Exists(destFile)) File.Delete(destFile); } catch { }
                        throw new IOException("Disk Full", ioEx);
                    }

                    // Prompt the user for error recovery (Yes = Retry, No = Ignore/Skip, Cancel = Cancel/Abort)
                    if (PromptUserOnError != null)
                    {
                        var decision = await PromptUserOnError(srcFile, ex);
                        if (decision == CopyErrorDecision.Retry)
                        {
                            OnLogMessage?.Invoke($"Retrying copy of '{fileName}'...", LogLevel.Warning);
                            continue; // Loop again
                        }
                        else if (decision == CopyErrorDecision.Ignore)
                        {
                            OnLogMessage?.Invoke($"Skipped file '{fileName}' due to error: {ex.Message}", LogLevel.Warning);
                            // Clean up destination reservation
                            try { if (File.Exists(destFile)) File.Delete(destFile); } catch { }
                            break; // Break the loop, proceed to next file
                        }
                        else // Cancel
                        {
                            // Clean up destination reservation
                            try { if (File.Exists(destFile)) File.Delete(destFile); } catch { }
                            throw new OperationCanceledException("Operation cancelled by user response on copy error.", ex);
                        }
                    }
                    else
                    {
                        // Default behavior: Log and skip if no interactive prompt is registered
                        OnLogMessage?.Invoke($"Failed to copy '{fileName}': {ex.Message}. Skipping.", LogLevel.Error);
                        try { if (File.Exists(destFile)) File.Delete(destFile); } catch { }
                        break;
                    }
                }
            }
        }

        private bool IsDiskFullException(IOException ex)
        {
            int hr = ex.HResult & 0xFFFF;
            return hr == 112 || hr == 39; // 112 = ERROR_DISK_FULL, 39 = ERROR_HANDLE_DISK_FULL
        }
    }
}
