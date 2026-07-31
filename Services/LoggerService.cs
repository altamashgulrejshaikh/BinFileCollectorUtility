using System;
using System.IO;
using System.Text;

namespace BinFileCollectorPro.Services
{
    public class LoggerService
    {
        private string _logFilePath = string.Empty;
        private readonly object _lockObj = new object();

        public void Initialize(string destinationPath, string sourcePath)
        {
            lock (_lockObj)
            {
                _logFilePath = Path.Combine(destinationPath, "CopyLog.txt");
                try
                {
                    // Create or overwrite the log file with header info
                    var header = new StringBuilder();
                    header.AppendLine("Date");
                    header.AppendLine(DateTime.Now.ToString("dd-MMM-yyyy"));
                    header.AppendLine("Source");
                    header.AppendLine(sourcePath);
                    header.AppendLine("Destination");
                    header.AppendLine(destinationPath);
                    header.AppendLine("---------------------------------");
                    
                    File.WriteAllText(_logFilePath, header.ToString());
                }
                catch
                {
                    // Catch I/O errors gracefully
                }
            }
        }

        public void LogCopiedFile(string fileName)
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;

            lock (_lockObj)
            {
                try
                {
                    using (var writer = new StreamWriter(_logFilePath, true, Encoding.UTF8))
                    {
                        writer.WriteLine("Copied");
                        writer.WriteLine(fileName);
                    }
                }
                catch
                {
                    // Catch I/O errors gracefully
                }
            }
        }

        public void FinalizeLog(int totalCopied)
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;

            lock (_lockObj)
            {
                try
                {
                    using (var writer = new StreamWriter(_logFilePath, true, Encoding.UTF8))
                    {
                        writer.WriteLine("---------------------------------");
                        writer.WriteLine("Total");
                        writer.WriteLine(totalCopied.ToString());
                    }
                }
                catch
                {
                    // Catch I/O errors gracefully
                }
            }
        }
    }
}
