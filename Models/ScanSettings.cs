using System;

namespace BinFileCollectorPro.Models
{
    public class ScanSettings
    {
        public string SourcePath { get; set; } = string.Empty;
        public string DestinationPath { get; set; } = string.Empty;
        public string ExcludePattern { get; set; } = "bootloader";
    }
}
