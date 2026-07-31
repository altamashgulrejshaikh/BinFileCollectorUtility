using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using BinFileCollectorPro.Models;
using BinFileCollectorPro.Services;

namespace BinFileCollectorPro.ViewModels
{
    public class MainViewModel : ViewModelBase
    {
        private readonly SettingsService _settingsService;
        private readonly LoggerService _loggerService;
        private readonly FileCollectorService _collectorService;

        private string _sourcePath = string.Empty;
        private string _destinationPath = string.Empty;
        private bool _isBusy;
        private string _statusMessage = "Ready";
        private double _progressPercentage;
        private int _foldersScanned;
        private int _filesScanned;
        private int _binFilesFound;
        private int _filesCopied;
        private string _elapsedTimeText = "00:00:00";
        private string _remainingTimeText = "00:00:00";
        private string _speedText = "0.0 files/s (0.00 MB/s)";
        private string _currentFileName = "-";
        private string _currentFolderName = "-";

        private CancellationTokenSource? _cts;
        private readonly object _logLock = new object();

        // Collections
        public ObservableCollection<LogEntry> LogEntries { get; } = new ObservableCollection<LogEntry>();

        // Commands
        public ICommand BrowseSourceCommand { get; }
        public ICommand BrowseDestinationCommand { get; }
        public ICommand StartCopyCommand { get; }
        public ICommand CancelCopyCommand { get; }
        public ICommand OpenDestinationCommand { get; }
        public ICommand ExportLogCommand { get; }
        public ICommand ExitCommand { get; }

        public MainViewModel()
        {
            _settingsService = new SettingsService();
            _loggerService = new LoggerService();
            _collectorService = new FileCollectorService(_loggerService);

            // Enable cross-thread collection updates in WPF
            BindingOperations.EnableCollectionSynchronization(LogEntries, _logLock);

            // Initialize commands
            BrowseSourceCommand = new RelayCommand(BrowseSource);
            BrowseDestinationCommand = new RelayCommand(BrowseDestination);
            StartCopyCommand = new RelayCommand(async () => await StartCopyAsync(), () => !IsBusy);
            CancelCopyCommand = new RelayCommand(CancelCopy, () => IsBusy);
            OpenDestinationCommand = new RelayCommand(OpenDestination, () => !string.IsNullOrEmpty(DestinationPath) && Directory.Exists(DestinationPath));
            ExportLogCommand = new RelayCommand(ExportLog);
            ExitCommand = new RelayCommand(Exit);

            // Set error prompter
            _collectorService.PromptUserOnError = PromptUserOnError;

            // Bind service events
            _collectorService.OnFolderScanned += folder => CurrentFolderName = folder;
            _collectorService.OnFileFound += file => { /* UI updates stats via OnStatsUpdated */ };
            _collectorService.OnFileCopied += (file, size) =>
            {
                CurrentFileName = file;
                Log($"Copied firmware: {file}", LogLevel.Success);
            };
            _collectorService.OnLogMessage += Log;
            _collectorService.OnStatsUpdated += UpdateStats;

            // Load saved settings
            LoadSettings();
        }

        #region Properties

        public string SourcePath
        {
            get => _sourcePath;
            set
            {
                if (SetProperty(ref _sourcePath, value))
                {
                    SaveSettings();
                }
            }
        }

        public string DestinationPath
        {
            get => _destinationPath;
            set
            {
                if (SetProperty(ref _destinationPath, value))
                {
                    SaveSettings();
                    ((RelayCommand)OpenDestinationCommand).RaiseCanExecuteChanged();
                }
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsIdle));
                    ((RelayCommand)StartCopyCommand).RaiseCanExecuteChanged();
                    ((RelayCommand)CancelCopyCommand).RaiseCanExecuteChanged();
                }
            }
        }

        public bool IsIdle => !IsBusy;

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public double ProgressPercentage
        {
            get => _progressPercentage;
            set => SetProperty(ref _progressPercentage, value);
        }

        public int FoldersScanned
        {
            get => _foldersScanned;
            set => SetProperty(ref _foldersScanned, value);
        }

        public int FilesScanned
        {
            get => _filesScanned;
            set => SetProperty(ref _filesScanned, value);
        }

        public int BinFilesFound
        {
            get => _binFilesFound;
            set => SetProperty(ref _binFilesFound, value);
        }

        public int FilesCopied
        {
            get => _filesCopied;
            set => SetProperty(ref _filesCopied, value);
        }

        public string ElapsedTimeText
        {
            get => _elapsedTimeText;
            set => SetProperty(ref _elapsedTimeText, value);
        }

        public string RemainingTimeText
        {
            get => _remainingTimeText;
            set => SetProperty(ref _remainingTimeText, value);
        }

        public string SpeedText
        {
            get => _speedText;
            set => SetProperty(ref _speedText, value);
        }

        public string CurrentFileName
        {
            get => _currentFileName;
            set => SetProperty(ref _currentFileName, value);
        }

        public string CurrentFolderName
        {
            get => _currentFolderName;
            set => SetProperty(ref _currentFolderName, value);
        }

        #endregion

        #region Helper Methods

        private void Log(string message, LogLevel level)
        {
            lock (_logLock)
            {
                // UI updates on separate threads are marshaled automatically because of EnableCollectionSynchronization
                LogEntries.Add(new LogEntry
                {
                    Timestamp = DateTime.Now,
                    Level = level,
                    Message = message
                });
            }
        }

        private void UpdateStats(ScanStats stats)
        {
            FoldersScanned = stats.FoldersScanned;
            FilesScanned = stats.FilesScanned;
            BinFilesFound = stats.BinFilesFound;
            FilesCopied = stats.FilesCopied;
            ElapsedTimeText = stats.ElapsedTime.ToString(@"hh\:mm\:ss");
            RemainingTimeText = stats.RemainingTime.ToString(@"hh\:mm\:ss");
            SpeedText = $"{stats.FilesPerSecond:F1} files/s ({stats.MegabytesPerSecond:F2} MB/s)";
            
            if (stats.BinFilesFound > 0)
            {
                ProgressPercentage = ((double)stats.FilesCopied / stats.BinFilesFound) * 100;
            }
            else
            {
                ProgressPercentage = 0;
            }
        }

        private string FormatSize(long bytes)
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            double val = bytes;
            int i = 0;
            while (val >= 1024 && i < suffixes.Length - 1)
            {
                val /= 1024;
                i++;
            }
            return $"{val:F1} {suffixes[i]}";
        }

        private async Task<CopyErrorDecision> PromptUserOnError(string srcFile, Exception ex)
        {
            CopyErrorDecision decision = CopyErrorDecision.Ignore;
            
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var result = MessageBox.Show(
                    $"An error occurred while copying:\n{Path.GetFileName(srcFile)}\n\n" +
                    $"Error: {ex.Message}\n\n" +
                    $"Click 'Yes' to Retry,\n" +
                    $"'No' to Skip/Ignore this file and continue,\n" +
                    $"or 'Cancel' to abort all remaining copies.",
                    "Copy Error",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Error);

                if (result == MessageBoxResult.Yes)
                {
                    decision = CopyErrorDecision.Retry;
                }
                else if (result == MessageBoxResult.Cancel)
                {
                    decision = CopyErrorDecision.Cancel;
                }
                else // No
                {
                    decision = CopyErrorDecision.Ignore;
                }
            });

            return decision;
        }

        #endregion

        #region Command Implementations

        private void BrowseSource()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Select Source Folder to Scan",
                InitialDirectory = Directory.Exists(SourcePath) ? SourcePath : string.Empty
            };

            if (dialog.ShowDialog() == true)
            {
                SourcePath = dialog.FolderName;
            }
        }

        private void BrowseDestination()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Select Output Folder for BIN Files",
                InitialDirectory = Directory.Exists(DestinationPath) ? DestinationPath : string.Empty
            };

            if (dialog.ShowDialog() == true)
            {
                DestinationPath = dialog.FolderName;
            }
        }

        private async Task StartCopyAsync()
        {
            if (string.IsNullOrWhiteSpace(SourcePath) || !Directory.Exists(SourcePath))
            {
                MessageBox.Show("Please select a valid, existing Source Folder.", "Invalid Source Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(DestinationPath))
            {
                MessageBox.Show("Please select a valid Destination Folder.", "Invalid Destination Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IsBusy = true;
            ProgressPercentage = 0;
            StatusMessage = "Scanning folders...";
            LogEntries.Clear();
            CurrentFileName = "-";
            CurrentFolderName = "-";

            _cts = new CancellationTokenSource();

            try
            {
                var stats = await _collectorService.RunCollectionAsync(SourcePath, DestinationPath, _cts.Token);
                StatusMessage = "Operation completed successfully.";
                
                // Show completion summary
                MessageBox.Show(
                    $"Firmware collection completed!\n\n" +
                    $"Folders Scanned: {stats.FoldersScanned}\n" +
                    $"Files Scanned: {stats.FilesScanned}\n" +
                    $"BIN Files Found: {stats.BinFilesFound}\n" +
                    $"BIN Files Copied: {stats.FilesCopied}\n" +
                    $"Elapsed Time: {stats.ElapsedTime:hh\\:mm\\:ss}\n" +
                    $"Average Speed: {stats.FilesPerSecond:F1} files/s\n\n" +
                    $"Destination: {DestinationPath}",
                    "Collection Summary",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Operation cancelled by user.";
                MessageBox.Show("The collection operation was cancelled.", "Cancelled", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (IOException ex) when (ex.Message == "Disk Full")
            {
                StatusMessage = "Error: Disk Full.";
                MessageBox.Show("The operation stopped because the destination drive is full.", "Disk Full Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
                MessageBox.Show($"An unexpected error occurred:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                _cts.Dispose();
                _cts = null;
                ((RelayCommand)OpenDestinationCommand).RaiseCanExecuteChanged();
            }
        }

        private void CancelCopy()
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                StatusMessage = "Cancelling...";
                Log("Cancellation requested. Finishing current file write...", LogLevel.Warning);
                _cts.Cancel();
            }
        }

        private void OpenDestination()
        {
            if (!string.IsNullOrEmpty(DestinationPath) && Directory.Exists(DestinationPath))
            {
                try
                {
                    Process.Start("explorer.exe", DestinationPath);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Could not open destination folder: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ExportLog()
        {
            if (string.IsNullOrEmpty(DestinationPath) || !Directory.Exists(DestinationPath))
            {
                MessageBox.Show("No active destination folder. Run an operation first.", "Log Export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string logPath = Path.Combine(DestinationPath, "CopyLog.txt");
            if (!File.Exists(logPath))
            {
                MessageBox.Show("CopyLog.txt was not found in the destination folder.", "Log Export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                Process.Start("notepad.exe", logPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open log file in Notepad: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Exit()
        {
            if (IsBusy)
            {
                var result = MessageBox.Show("An operation is currently running. Do you want to cancel and exit?", "Exit Application", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    return;
                }
                CancelCopy();
            }
            Application.Current.Shutdown();
        }

        private void LoadSettings()
        {
            var settings = _settingsService.LoadSettings();
            _sourcePath = settings.SourcePath;
            _destinationPath = settings.DestinationPath;
        }

        private void SaveSettings()
        {
            _settingsService.SaveSettings(new ScanSettings
            {
                SourcePath = SourcePath,
                DestinationPath = DestinationPath
            });
        }

        #endregion
    }
}
