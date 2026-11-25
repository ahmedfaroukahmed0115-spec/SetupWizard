using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SetupWizard.Services
{
    public class DriveOption
    {
        public string RootName { get; set; }
        public string Label { get; set; }
        public DriveType DriveType { get; set; }
        public long FreeBytes { get; set; }
        public long TotalBytes { get; set; }

        public double FreeGb => FreeBytes / (1024d * 1024d * 1024d);
        public double TotalGb => TotalBytes / (1024d * 1024d * 1024d);

        public override string ToString()
        {
            string vol = string.IsNullOrWhiteSpace(Label) ? "Local Disk" : Label;
            return $"{RootName} ({vol}) [{DriveType}] — {FreeGb:F1} GB free of {TotalGb:F1} GB";
        }
    }

    public static class DriveDiscoveryService
    {
        /// <summary>
        /// Enumerates all ready, writable drives (Fixed, Removable, Network, Ram — excluding CD-ROM)
        /// with per-drive exception handling so an inaccessible/locked volume never causes an empty list.
        /// Fixed drives are sorted first.
        /// </summary>
        public static List<DriveOption> GetAvailableDrives(Action<string> log = null)
        {
            var results = new List<DriveOption>();

            DriveInfo[] allDrives;
            try
            {
                allDrives = DriveInfo.GetDrives();
            }
            catch (Exception ex)
            {
                log?.Invoke($"[WARN] DriveInfo.GetDrives() failed: {ex.Message}");
                allDrives = Array.Empty<DriveInfo>();
            }

            foreach (var d in allDrives)
            {
                try
                {
                    if (d.DriveType == DriveType.CDRom || d.DriveType == DriveType.NoRootDirectory)
                    {
                        log?.Invoke($"Skipping drive {d.Name} (DriveType={d.DriveType}).");
                        continue;
                    }

                    if (!d.IsReady)
                    {
                        log?.Invoke($"Skipping drive {d.Name} (DriveType={d.DriveType}, IsReady=False).");
                        continue;
                    }

                    string label = string.Empty;
                    try
                    {
                        label = d.VolumeLabel;
                    }
                    catch
                    {
                        label = string.Empty;
                    }

                    long freeBytes = 0;
                    long totalBytes = 0;
                    try
                    {
                        freeBytes = d.AvailableFreeSpace;
                        totalBytes = d.TotalSize;
                    }
                    catch (Exception spaceEx)
                    {
                        log?.Invoke($"[WARN] Could not read free/total space for {d.Name}: {spaceEx.Message}");
                    }

                    var option = new DriveOption
                    {
                        RootName = d.Name,
                        Label = label,
                        DriveType = d.DriveType,
                        FreeBytes = freeBytes,
                        TotalBytes = totalBytes
                    };
                    results.Add(option);
                    log?.Invoke($"Discovered drive: {option}");
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[WARN] Skipping drive due to error: {ex.Message}");
                }
            }

            // Fallback: if no drives were returned, include the system drive root so the user is never blocked
            if (results.Count == 0)
            {
                try
                {
                    string sysRoot = Path.GetPathRoot(Environment.SystemDirectory);
                    if (!string.IsNullOrWhiteSpace(sysRoot) && Directory.Exists(sysRoot))
                    {
                        var fallback = new DriveOption
                        {
                            RootName = sysRoot,
                            Label = "System Drive",
                            DriveType = DriveType.Fixed,
                            FreeBytes = 0,
                            TotalBytes = 0
                        };
                        results.Add(fallback);
                        log?.Invoke($"[WARN] No drives returned by DriveInfo; added fallback system drive {sysRoot}.");
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[WARN] System drive fallback failed: {ex.Message}");
                }
            }

            return results
                .OrderBy(d => d.DriveType == DriveType.Fixed ? 0 : 1)
                .ThenBy(d => d.RootName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
