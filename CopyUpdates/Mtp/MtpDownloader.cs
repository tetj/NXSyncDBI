using MediaDevices;
using System.Text;

namespace CopyUpdates
{
    partial class Program
    {
        // Downloads game files from an MTP device to the local destination folder.
        // Each game folder on the device is matched to a local folder by shared file ID.
        // Only files that are missing locally or have a newer version on the device are downloaded.
        private static void DownloadFromMtp(
            string mtpOriginPath,   // path on the MTP device to scan for game folders.
            string destinationPath, // local root path where game files are organized by folder.
            string? deviceName)     // optional substring of the device friendly name; uses the first device if empty.
        {
            var allDevices = MediaDevice.GetDevices().ToList();
            if (allDevices.Count == 0)
            {
                Console.WriteLine("No MTP devices found. Make sure your Switch is connected and DBI MTP mode is active.");
                return;
            }

            MediaDevice? device;
            if (string.IsNullOrEmpty(deviceName))
            {
                device = allDevices.First();
            }
            else
            {
                device = allDevices.FirstOrDefault(d => d.FriendlyName.IndexOf(deviceName, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (device == null)
            {
                Console.WriteLine($"Device '{deviceName}' not found. Connected devices:");
                foreach (var d in allDevices)
                {
                    Console.WriteLine($"  - {d.FriendlyName}");
                }
                return;
            }

            device.Connect();
            Console.WriteLine($"Connected to: {device.FriendlyName}");

            try
            {
                // Build idToDestFolder map from local destination
                var idToDestFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var offeredPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var titleMetadata = new Lazy<List<Game>>(SdCardImport.LoadGames);
                string? sdCardName = null;
                foreach (string destFolder in Directory.GetDirectories(destinationPath))
                {
                    foreach (string f in Directory.GetFiles(destFolder, "*.*", System.IO.SearchOption.AllDirectories))
                    {
                        string? fid = getId(Path.GetFileName(f));
                        if (!string.IsNullOrEmpty(fid) && !idToDestFolder.ContainsKey(fid))
                        {
                            idToDestFolder[fid] = Path.GetDirectoryName(f)!;
                        }
                    }
                }

                // Enumerate game folders on the device
                List<string>? mtpFolders;
                try
                {
                    mtpFolders = TryEnumerateMtpDirectories(device, mtpOriginPath);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error listing '{mtpOriginPath}' on device: {ex.Message}");
                    return;
                }
                if (mtpFolders == null)
                {
                    return;
                }

                int total = mtpFolders.Count;
                if (total == 0)
                {
                    Console.WriteLine($"No subfolders found at {mtpOriginPath}.");
                }

                // For each game folder on the MTP device, find the matching local destination folder
                // by comparing file IDs. First try an exact ID match, then fall back to a prefix match
                // to handle cases where base game, update, and DLC share the same 12-character prefix.
                for (int i = 0; i < total; i++)
                {
                    string mtpFolder = mtpFolders[i];
                    DrawProgressBar(i + 1, total);

                    string? matchedDestFolder = null;
                    string? matchedFid = null;
                    List<string>? mtpFiles;

                    try
                    {
                        mtpFiles = TryEnumerateMtpFiles(device, mtpFolder);
                        if (mtpFiles == null)
                        {
                            Console.WriteLine($"Unable to identify games in {mtpFolder}: listing timed out.");
                            continue;
                        }
                        foreach (string mtpFile in mtpFiles)
                        {
                            string? fid = getId(Path.GetFileName(mtpFile));
                            if (string.IsNullOrEmpty(fid))
                                continue;
                            if (idToDestFolder.TryGetValue(fid, out string? dest))
                            {
                                matchedDestFolder = dest;
                                matchedFid = fid;
                                Console.WriteLine("\nMatch found for " + mtpFolder);
                                break;
                            }

                            string prefix = GetTitlePrefix(fid);
                            var kvp = idToDestFolder.FirstOrDefault(
                                kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                            if (kvp.Key != null)
                            {
                                matchedDestFolder = kvp.Value;
                                matchedFid = fid;
                                Console.WriteLine("\nMatch found (prefix) for " + mtpFolder);
                                break;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // The semaphore timeout period has expired.  (Exception from HRESULT: 0x80070079)
                        Console.WriteLine($"Error scanning {mtpFolder}: {ex.Message}");
                        continue;
                    }

                    if (matchedDestFolder != null)
                    {
                        string expectedPrefix = GetTitlePrefix(matchedFid);
                        DownloadOneGameFromMtp(device, mtpFolder, matchedDestFolder, expectedPrefix);
                    }

                    foreach (var group in GroupUnmatchedFiles(mtpFiles, idToDestFolder))
                    {
                        if (offeredPrefixes.Add(group.Key))
                            OfferUnmatchedGame(device, Path.GetFileName(mtpFolder), group.Key, group, destinationPath, idToDestFolder, titleMetadata, ref sdCardName);
                    }
                }

                // Process loose files at the root of the MTP origin path
                try
                {
                    var rootFiles = TryEnumerateMtpFiles(device, mtpOriginPath);
                    if (rootFiles == null)
                    {
                        Console.WriteLine($"Unable to identify loose games in {mtpOriginPath}: listing timed out.");
                        return;
                    }
                    var unmatchedRootFiles = new List<string>();
                    foreach (string mtpFile in rootFiles)
                    {
                        string fileName = Path.GetFileName(mtpFile);
                        string? fid = getId(fileName);
                        if (string.IsNullOrEmpty(fid))
                        {
                            continue;
                        }

                        if (!idToDestFolder.TryGetValue(fid, out string? destFolder))
                        {
                            string prefix = GetTitlePrefix(fid);
                            var kvp = idToDestFolder.FirstOrDefault(
                                kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                            if (kvp.Key == null)
                            {
                                unmatchedRootFiles.Add(mtpFile);
                                continue;
                            }
                            destFolder = kvp.Value;
                        }

                        try
                        {
                            long fileSize = (long)device.GetFileInfo(mtpFile).Length;
                            if (fileSize == 0)
                            {
                                continue;
                            }
                            string destPath = Path.Combine(destFolder, fileName);
                            if (shouldCopy(fileName, destPath, fileSize, skipSizeComparison: true))
                            {
                                DownloadFromMtp(device, mtpFile, destFolder, fileName);
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error processing {fileName}: {ex.Message}");
                        }
                    }
                    foreach (var group in GroupUnmatchedFiles(unmatchedRootFiles, idToDestFolder))
                    {
                        if (offeredPrefixes.Add(group.Key))
                            OfferUnmatchedGame(device, Path.GetFileName(group.First()), group.Key, group, destinationPath, idToDestFolder, titleMetadata, ref sdCardName);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error listing root MTP files: {ex.Message}");
                }
            }
            finally
            {
                device.Disconnect();
            }
        }

        private static IEnumerable<IGrouping<string, string>> GroupUnmatchedFiles(
            IEnumerable<string> mtpFiles, Dictionary<string, string> idToDestFolder)
        {
            return mtpFiles.Where(path =>
            {
                string extension = Path.GetExtension(path);
                if (!extension.Equals(".nsp", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".nsz", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".xci", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".xcz", StringComparison.OrdinalIgnoreCase))
                    return false;
                string? id = getId(Path.GetFileName(path));
                return id != null && !idToDestFolder.Keys.Any(key =>
                    key.StartsWith(GetTitlePrefix(id), StringComparison.OrdinalIgnoreCase));
            }).GroupBy(path => GetTitlePrefix(getId(Path.GetFileName(path))), StringComparer.OrdinalIgnoreCase);
        }

        private static void OfferUnmatchedGame(MediaDevice device, string name, string prefix, IEnumerable<string> files,
            string destinationPath, Dictionary<string, string> idToDestFolder, Lazy<List<Game>> titleMetadata, ref string? sdCardName)
        {
            Console.WriteLine($"NO MATCH: {name} [{prefix}]");
            string[] gameFiles = files.ToArray();
            string[] baseIds = gameFiles.Select(path => getId(Path.GetFileName(path)))
                .Where(id => IsBaseGame(id)).Select(id => id!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (baseIds.Length != 1)
            {
                Console.WriteLine("REVIEW: Cannot classify this game without exactly one base title ID; skipped.");
                return;
            }

            (string Players, string Rating)? category;
            try
            {
                category = SdCardImport.FindCategory(titleMetadata.Value, baseIds[0]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or HttpRequestException or TaskCanceledException)
            {
                Console.WriteLine($"REVIEW: Cannot load title metadata: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }
            if (category == null)
            {
                Console.WriteLine($"REVIEW: Missing or conflicting player-count/rating metadata for {baseIds[0]}; skipped.");
                return;
            }

            while (sdCardName == null)
            {
                Console.Write("SD-card folder (for example _SDCARD5; Enter skips): ");
                string? input = Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(input))
                {
                    Console.WriteLine("Skipped unmatched game.");
                    return;
                }
                if (SdCardImport.IsValidCardName(input))
                    sdCardName = input;
                else
                    Console.WriteLine("Enter a folder name such as _SDCARD5.");
            }

            string targetDir = Path.Combine(destinationPath, category.Value.Players, category.Value.Rating, sdCardName);
            Console.Write($"Copy its game files to {targetDir}? [y/N]: ");
            string? answer = Console.ReadLine()?.Trim();
            if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("Skipped unmatched game.");
                return;
            }

            try
            {
                SdCardImport.EnsureNoReparsePoints(targetDir);
                Directory.CreateDirectory(targetDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Cannot create {targetDir}: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }

            foreach (string mtpFile in gameFiles)
            {
                try
                {
                    if ((long)device.GetFileInfo(mtpFile).Length == 0)
                    {
                        Console.WriteLine($"SKIP (empty file): {mtpFile}");
                        continue;
                    }
                    string fileName = Path.GetFileName(mtpFile);
                    if (DownloadFromMtp(device, mtpFile, targetDir, fileName, overwriteExisting: false))
                        idToDestFolder[getId(fileName)!] = targetDir;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotConnectedException or System.Runtime.InteropServices.COMException)
                {
                    Console.WriteLine($"Error copying unmatched file {mtpFile}: {ex.Message}");
                    Environment.ExitCode = 1;
                }
            }
        }

        // Downloads all files from an MTP game folder to the local destination folder.
        // Preserves subfolder structure relative to the MTP game folder root.
        // Skips files whose title ID prefix does not match the expected prefix for this game.
        // Returns: the number of files successfully downloaded.
        private static int DownloadOneGameFromMtp(
            MediaDevice device,      // the connected MTP device.
            string mtpFolder,        // path of the game folder on the MTP device.
            string destFolder,       // local destination folder where files will be saved.
            string expectedIdPrefix) // 12-character title ID prefix used to filter out unrelated files.
        {
            int nbCopied = 0;
            try
            {
                foreach (string mtpFile in GetMtpFilesRecursive(device, mtpFolder))
                {
                    string fileName = Path.GetFileName(mtpFile);
                    string? fileId = getId(fileName);

                    if (!string.IsNullOrEmpty(expectedIdPrefix) && !string.IsNullOrEmpty(fileId)
                        && !fileId.StartsWith(expectedIdPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"SKIP (ID prefix mismatch): {fileName}");
                        continue;
                    }

                    // Preserve subfolder structure relative to the MTP game folder
                    string relativePath = mtpFile.Substring(mtpFolder.Length).TrimStart('\\', '/');
                    string destPath = Path.Combine(destFolder, relativePath);
                    string destDir = Path.GetDirectoryName(destPath)!;

                    if (!Directory.Exists(destDir))
                    {
                        Directory.CreateDirectory(destDir);
                    }

                    long fileSize;
                    try
                    {
                        fileSize = (long)device.GetFileInfo(mtpFile).Length;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error getting info for {fileName}: {ex.Message}");
                        continue;
                    }

                    if (fileSize == 0)
                    {
                        continue;
                    }

                    if (shouldCopy(fileName, destPath, fileSize, skipSizeComparison: true))
                    {
                        if (DownloadFromMtp(device, mtpFile, destDir, fileName))
                        {
                            nbCopied++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error syncing MTP folder {mtpFolder}: {ex.Message}");
            }
            return nbCopied;
        }

    }
}
