namespace CopyUpdates
{
    // mtpmount-x64.exe mount Switch "4: Installed games" Y:

    partial class Program
    {
        // When true, prints a reason for every skipped file during upload.
        // Enabled by passing -verbose on the command line.
        private static bool Verbose = false;

        // Entry point of the application.
        // Parses command-line arguments or prompts the user interactively, then runs the appropriate sync mode.
        // In MTP mode, the direction (push vs pull) is inferred from whether the origin path starts with a backslash.
        static void Main(
            string[] args) // command-line arguments passed to the application.
        {
            if (args.Any(arg => arg.Equals("-sdcard", StringComparison.OrdinalIgnoreCase) || arg.Equals("--sdcard", StringComparison.OrdinalIgnoreCase)))
            {
                SdCardImport.Run(args);
                return;
            }

            string? originPath;
            string? destinationPath;
            bool compareMode = false;
            bool uploadAll = false;
            bool sortMode = false;
            bool flattenMode = false;
            bool tagMode = false;
            string? matchFolderName = null;
            bool ulaunchMode = false;
            string? ulaunchSdCardFolder = null;
            bool ageratingMode = false;
            bool recursive = false;
            bool sphairaMode = false;
            string? sphairaSdCardFolder = null;

            if (args.Length > 0)
            {
                // Parse command line arguments
                (originPath, destinationPath, compareMode, uploadAll, sortMode, flattenMode, tagMode, matchFolderName, ulaunchMode, ulaunchSdCardFolder, ageratingMode, recursive, sphairaMode, sphairaSdCardFolder) = ParseCommandLineArguments(args);
                if (string.IsNullOrEmpty(destinationPath) || (!sortMode && !flattenMode && !tagMode && !ulaunchMode && !ageratingMode && !sphairaMode && string.IsNullOrEmpty(matchFolderName) && string.IsNullOrEmpty(originPath)))
                {
                    ShowHelp();
                    return;
                }
            }
            else
            {
                // Interactive mode
                Console.WriteLine("Running in interactive mode...\n");
                originPath = GetValidFolderPath("Enter the origin folder path: ", true);
                if (string.IsNullOrEmpty(originPath))
                {
                    return;
                }

                destinationPath = GetValidFolderPath("Enter the destination folder path: ", true);
                if (string.IsNullOrEmpty(destinationPath))
                {
                    return;
                }
            }

            // Sort mode: reorganize local games into _Installed / _NotInstalled based on what is on the Switch.
            if (sortMode)
            {
                try
                {
                    destinationPath = Path.GetFullPath(destinationPath);
                }
                catch
                {
                }
                if (!Directory.Exists(destinationPath))
                {
                    Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                    return;
                }
                new SortGames().Run(originPath!, destinationPath);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Flatten mode: move base and update files out of game subfolders into the closest underscore-prefixed parent.
            if (flattenMode)
            {
                try
                {
                    destinationPath = Path.GetFullPath(destinationPath);
                }
                catch
                {
                }
                if (!Directory.Exists(destinationPath))
                {
                    Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                    return;
                }
                new SortGames().FlattenFolders(destinationPath);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Tag mode: append [UPD] or [DLC] to filenames that are missing the type tag.
            if (tagMode)
            {
                try
                {
                    destinationPath = Path.GetFullPath(destinationPath);
                }
                catch
                {
                }
                if (!Directory.Exists(destinationPath))
                {
                    Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                    return;
                }
                new SortGames().TagFiles(destinationPath);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Match mode: find all folders named matchFolderName under destination and move non-installed games to _NotInstalled.
            if (!string.IsNullOrEmpty(matchFolderName))
            {
                try
                {
                    destinationPath = Path.GetFullPath(destinationPath);
                }
                catch
                {
                }
                if (!Directory.Exists(destinationPath))
                {
                    Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                    return;
                }
                new SortGames().RunMatchFolder(originPath!, destinationPath, matchFolderName!);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // uLaunch mode: generate uLaunch menu JSON files from a local directory structure.
            if (ulaunchMode)
            {
                if (string.IsNullOrEmpty(originPath) || !Directory.Exists(originPath))
                {
                    Console.WriteLine($"Error: Input directory does not exist: {originPath}");
                    return;
                }
                var generator = new ULaunchMenuGenerator();
                List<ULaunchFolder> ulaunchFolders;
                if (!string.IsNullOrEmpty(ulaunchSdCardFolder))
                {
                    ulaunchFolders = generator.ScanBySdCardFolder(originPath, ulaunchSdCardFolder);
                }
                else
                {
                    ulaunchFolders = generator.ScanDirectory(originPath);
                }
                generator.Generate(destinationPath, ulaunchFolders);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Sphaira mode: generate sphaira settings.json from a local directory structure.
            if (sphairaMode)
            {
                if (string.IsNullOrEmpty(originPath) || !Directory.Exists(originPath))
                {
                    Console.WriteLine($"Error: Input directory does not exist: {originPath}");
                    return;
                }
                var sphairaGenerator = new SphairaSettingsGenerator();
                Dictionary<string, string> titleTags;
                if (!string.IsNullOrEmpty(sphairaSdCardFolder))
                {
                    titleTags = sphairaGenerator.ScanBySdCardFolder(originPath, sphairaSdCardFolder);
                }
                else
                {
                    titleTags = sphairaGenerator.ScanDirectory(originPath);
                }
                sphairaGenerator.Generate(destinationPath, titleTags);
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Age rating mode: sort game folders into a directory tree by player count and ESRB rating.
            if (ageratingMode)
            {
                try
                {
                    originPath = Path.GetFullPath(originPath!);
                }
                catch
                {
                }
                try
                {
                    destinationPath = Path.GetFullPath(destinationPath!);
                }
                catch
                {
                }
                if (!Directory.Exists(originPath))
                {
                    Console.WriteLine($"Error: Source directory does not exist: {originPath}");
                    return;
                }
                if (!Directory.Exists(destinationPath))
                {
                    Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                    return;
                }
                var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                var gameFolders = Directory.GetDirectories(originPath, "*", searchOption);
                var json = new MoveWithJson(destinationPath, Verbose);
                foreach (var folder in gameFolders)
                {
                    string gameName = Path.GetFileName(folder);
                    json.MoveOneGame(folder, gameName);
                }
                var gameFiles = Directory.GetFiles(originPath, "*", searchOption);
                foreach (var file in gameFiles)
                {
                    NSP.MoveToMatchingTitleFolder(file);
                    json.MoveFileWithNoMatch(file);
                }
                WaitForKeyPressIfInteractive(args);
                return;
            }

            // Auto-detect MTP mode: DBI paths start with a backslash; sphaira paths start with "This PC\".
            bool mtpMode = originPath!.StartsWith(@"\")
                || originPath!.StartsWith(@"This PC\", StringComparison.OrdinalIgnoreCase)
                || destinationPath!.StartsWith(@"This PC\", StringComparison.OrdinalIgnoreCase);

            // An MTP origin means pull mode (MTP → local); a local origin means push mode (local → MTP).
            bool isMtpOrigin = originPath!.StartsWith(@"\") || originPath!.StartsWith(@"This PC\", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (mtpMode)
                {
                    if (!isMtpOrigin)
                    {
                        // Push mode: local backup → MTP device
                        try
                        {
                            originPath = Path.GetFullPath(originPath!);
                        }
                        catch
                        {
                        }
                        if (!Directory.Exists(originPath))
                        {
                            Console.WriteLine($"Error: Origin directory does not exist: {originPath}");
                            return;
                        }
                        UploadToMtp(originPath, destinationPath, null, null, uploadAll);
                    }
                    else
                    {
                        // Pull mode: MTP device → local backup
                        try
                        {
                            destinationPath = Path.GetFullPath(destinationPath!);
                        }
                        catch
                        {
                        }
                        if (!Directory.Exists(destinationPath))
                        {
                            Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                            return;
                        }
                        DownloadFromMtp(originPath, destinationPath, null);
                    }
                    return;
                }

                // Local mode: normalize both paths
                originPath = Path.GetFullPath(originPath!);
                destinationPath = Path.GetFullPath(destinationPath!);

                // Validate paths
                if (!ValidatePaths(originPath, destinationPath))
                {
                    return;
                }

                // Get list of folders in origin
                List<string> originFolders = [.. Directory.GetDirectories(originPath)];

                if (compareMode)
                {
                    int totalMismatches = 0;
                    for (int i = 0; i < originFolders.Count; i++)
                    {
                        totalMismatches += Compare(destinationPath, originFolders, originFolders.Count, i, mtpMode);
                    }
                    if (totalMismatches == 0)
                    {
                        Console.WriteLine("All files are an exact match.");
                    }
                }
                else
                {
                    int nbSucessfullyCopied = 0;

                    // Pre-build a map: file ID -> destination folder, by scanning all dest subfolders
                    var idToDestFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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

                    // Process each origin folder, matching it to a destination folder by shared file ID
                    for (int i = 0; i < originFolders.Count; i++)
                    {
                        string originFolder = originFolders[i];
                        DrawProgressBar(i + 1, originFolders.Count);

                        string? matchedDestFolder = null;
                        string? matchedFid = null;
                        foreach (string f in Directory.GetFiles(originFolder, "*.*", System.IO.SearchOption.TopDirectoryOnly))
                        {
                            string? fid = getId(Path.GetFileName(f));
                            if (string.IsNullOrEmpty(fid))
                            {
                                continue;
                            }

                            if (idToDestFolder.TryGetValue(fid, out string? dest))
                            {
                                matchedDestFolder = dest;
                                matchedFid = fid;
                                Console.WriteLine("\nMatch found for " + originFolder);
                                break;
                            }

                            // Fallback: match by 12-character ID prefix (covers base↔update/DLC ID variants)
                            string prefix = GetTitlePrefix(fid);
                            var kvp = idToDestFolder.FirstOrDefault(
                                kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                            if (kvp.Key != null)
                            {
                                matchedDestFolder = kvp.Value;
                                matchedFid = fid;
                                Console.WriteLine("\nMatch found (prefix) for " + originFolder);
                                break;
                            }
                        }

                        if (matchedDestFolder != null)
                        {
                            string expectedPrefix = GetTitlePrefix(matchedFid);
                            nbSucessfullyCopied = +SynchronizeFolders(originFolder, matchedDestFolder, expectedPrefix, mtpMode);
                        }
                    }

                    // Process loose files directly in originPath
                    MoveOriginFilesToDestination(originPath, idToDestFolder, mtpMode);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\nError occurred: {ex.Message}");
                Environment.ExitCode = 1;
            }

            WaitForKeyPressIfInteractive(args);
        }

        // Parses the command-line arguments into individual settings used to control the sync operation.
        // Returns: a tuple containing originPath, destinationPath, compareMode, uploadAll, sortMode, flattenMode, tagMode, and matchFolderName.
        static (string? originPath, string? destinationPath, bool compareMode, bool uploadAll, bool sortMode, bool flattenMode, bool tagMode, string? matchFolderName, bool ulaunchMode, string? ulaunchSdCardFolder, bool ageratingMode, bool recursive, bool sphairaMode, string? sphairaSdCardFolder) ParseCommandLineArguments(
            string[] args) // the array of command-line argument strings.
        {
            string? originPath = null;
            string? destinationPath = null;
            bool compareMode = false;
            bool uploadAll = false;
            bool sortMode = false;
            bool flattenMode = false;
            bool tagMode = false;
            string? matchFolderName = null;
            bool ulaunchMode = false;
            string? ulaunchSdCardFolder = null;
            bool ageratingMode = false;
            bool recursive = false;
            bool sphairaMode = false;
            string? sphairaSdCardFolder = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].ToLower();
                switch (arg)
                {
                    case "-o":
                    case "--origin":
                        if (i + 1 < args.Length)
                        {
                            originPath = args[++i];
                        }
                        break;

                    case "-d":
                    case "--destination":
                        if (i + 1 < args.Length)
                        {
                            destinationPath = args[++i];
                        }
                        break;

                    case "-c":
                    case "--compare":
                        compareMode = true;
                        break;

                    case "-all":
                    case "--all":
                        uploadAll = true;
                        break;

                    case "-s":
                    case "--sort":
                        sortMode = true;
                        break;

                    case "-f":
                    case "--flatten":
                        flattenMode = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        {
                            destinationPath = args[++i];
                        }
                        break;

                    case "-t":
                    case "--type":
                        tagMode = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        {
                            destinationPath = args[++i];
                        }
                        break;

                    case "-m":
                    case "--match":
                        if (i + 1 < args.Length)
                        {
                            matchFolderName = args[++i];
                        }
                        break;

                    case "-verbose":
                    case "--verbose":
                        Verbose = true;
                        break;

                    case "-ulaunch":
                    case "--ulaunch":
                        ulaunchMode = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        {
                            ulaunchSdCardFolder = args[++i];
                        }
                        break;

                    case "-sphaira":
                    case "--sphaira":
                        sphairaMode = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        {
                            sphairaSdCardFolder = args[++i];
                        }
                        break;

                    case "-agerating":
                    case "--agerating":
                        ageratingMode = true;
                        break;

                    case "-r":
                    case "--recursive":
                        recursive = true;
                        break;

                    case "-h":
                    case "--help":
                        ShowHelp();
                        return (null, null, false, false, false, false, false, null, false, null, false, false, false, null);

                    default:
                        // If not using named parameters, assume first two args are origin and destination
                        if (args.Length == 2 && i == 0)
                        {
                            originPath = args[0];
                            destinationPath = args[1];
                            return (originPath, destinationPath, false, false, false, false, false, null, false, null, false, false, false, null);
                        }
                        break;
                }
            }

            return (originPath, destinationPath, compareMode, uploadAll, sortMode, flattenMode, tagMode, matchFolderName, ulaunchMode, ulaunchSdCardFolder, ageratingMode, recursive, sphairaMode, sphairaSdCardFolder);
        }

        // Prints usage instructions and all available command-line options to the console.
        static void ShowHelp()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  CopyUpdates.exe -o <origin> -d <destination> [-c]");
            Console.WriteLine("  CopyUpdates.exe <origin> <destination>");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  -o, --origin       Origin folder (contains subfolders of game files)");
            Console.WriteLine("  -d, --destination  Destination folder (contains subfolders of game files)");
            Console.WriteLine("  -c, --compare      Compare mode: scan for missing or size-mismatched files and replace them");
            Console.WriteLine("  -all, --all        Upload all games to the Switch, not just updates and DLCs");
            Console.WriteLine("                     Base games are copied only when they are not already installed.");
            Console.WriteLine("  -s, --sort         Sort local games into _Installed / _NotInstalled subfolders");
            Console.WriteLine("                     based on what is currently installed on the Switch (requires -o MTP path and -d local path).");
            Console.WriteLine("  -m, --match        Find all subfolders named <name> inside -d and move games not found on the Switch");
            Console.WriteLine("                     to a _NotInstalled sibling folder. Installed games stay where they are.");
            Console.WriteLine("                     Requires -o MTP path and -d local path. Example: -m _SDCARD1");
            Console.WriteLine("  -f, --flatten      Move base and update files out of game subfolders into the closest parent folder that starts with an underscore.");
            Console.WriteLine("                     DLC files are left in place. Requires -d <path>.");
            Console.WriteLine("  -t, --type         Append [UPD] or [DLC] to filenames missing a content-type tag.");
            Console.WriteLine("                     BASE files (title ID ends in 000) are left unchanged. Requires -d <path>.");
            Console.WriteLine("  -sdcard <name>     Preview an import to rating/player-count folders named _SDCARD<number>.");
            Console.WriteLine("                     Add -apply to preview again and confirm moves; requires -o and -d.");
            Console.WriteLine("  -verbose           Print the reason every skipped file was not uploaded.");
            Console.WriteLine("  -h, --help         Show this help message");
            Console.WriteLine();
            Console.WriteLine("Sync mode (default):");
            Console.WriteLine("  Matches each origin subfolder to a destination subfolder by shared file ID.");
            Console.WriteLine("  A file is copied when no file with the same ID exists in the destination,");
            Console.WriteLine("  or when the source version [vN] is higher than all destination versions.");
            Console.WriteLine("  Older destination versions are sent to the Recycle Bin before copying.");
            Console.WriteLine("  Empty files are skipped.");
            Console.WriteLine();
            Console.WriteLine("Compare mode (-c):");
            Console.WriteLine("  Scans every file in the origin by ID and locates its counterpart in the destination.");
            Console.WriteLine("  Reports files with no match or a size difference greater than 3000 bytes,");
            Console.WriteLine("  and automatically replaces mismatched files.");
            Console.WriteLine();
            Console.WriteLine("File naming convention:");
            Console.WriteLine("  Files must embed a bracketed ID and optional version, e.g.");
            Console.WriteLine("  Game Title [0100XXXXXXXX0000][v131072].nsp");
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  CopyUpdates.exe -o \"\\4: Installed games\" -d T:\\Backup\\         (Download updates from Switch via DBI: origin starts with \\)");
            Console.WriteLine("  CopyUpdates.exe -o C:\\NewGames\\ -d \"\\5: SD Card install\"       (Upload updates to Switch via DBI: dest starts with \\)");
            Console.WriteLine("  CopyUpdates.exe -o C:\\NewGames\\ -d C:\\AllMyGames\\               (local: no backslash prefix)");
            Console.WriteLine("  CopyUpdates.exe -s -o \"\\4: Installed games\" -d C:\\AllMyGames\\     (Sort local games into _Installed / _NotInstalled subfolders)");
            Console.WriteLine("  CopyUpdates.exe -f C:\\_AllMyGames\\                                           (careful with that feature, underscore is important)");
            Console.WriteLine();
            Console.WriteLine("If no arguments are provided, the application runs in interactive mode.");
            Console.WriteLine();
            Console.WriteLine("uLaunch mode (-ulaunch):");
            Console.WriteLine("  Scans -o <input_dir> and generates uLaunch .m.json menu files into -d <output_dir>.");
            Console.WriteLine("  Each immediate subfolder of input_dir becomes a top-level uLaunch folder entry.");
            Console.WriteLine("  Sub-subfolders recurse into nested uLaunch folders.");
            Console.WriteLine("  Copy the output to /ulaunch/menu/ on your Switch SD card.");
            Console.WriteLine("  Example: CopyUpdates.exe -ulaunch -o C:\\Games\\ -d C:\\ulaunch_out\\");
            Console.WriteLine();
            Console.WriteLine("uLaunch SD card mode (-ulaunch <folder_name>):");
            Console.WriteLine("  Scans -o <input_dir> recursively for all directories named <folder_name>.");
            Console.WriteLine("  Each found directory is classified as SINGLE or COOP by checking whether");
            Console.WriteLine("  a parent path segment is \"1\" (single player) or \"COOP\" (co-op).");
            Console.WriteLine("  Generates two top-level uLaunch folders: SINGLE and COOP.");
            Console.WriteLine("  Example: CopyUpdates.exe -ulaunch _SDCARD1 -o T:\\Backups\\titles\\ -d C:\\ulaunch_out\\");
            Console.WriteLine();
            Console.WriteLine("Sphaira mode (-sphaira [folder_name]):");
            Console.WriteLine("  Scans -o <input_dir> for base games and classifies each as \"coop\" or \"single\"");
            Console.WriteLine("  by checking whether a parent path segment is \"1\" (single) or \"COOP\" (co-op).");
            Console.WriteLine("  Generates a single settings.json file into -d <output_dir>.");
            Console.WriteLine("  Copy settings.json to /switch/sphaira/ on your Switch SD card.");
            Console.WriteLine("  Optional <folder_name>: restrict scan to directories with that name (e.g. _SDCARD1).");
            Console.WriteLine("  Example: CopyUpdates.exe -sphaira _SDCARD1 -o T:\\Backups\\titles\\ -d C:\\sphaira_out\\");
            Console.WriteLine("  Example: CopyUpdates.exe -sphaira -o T:\\Backups\\titles\\ -d C:\\sphaira_out\\");
            Console.WriteLine();
            Console.WriteLine("Age rating mode (-agerating):");
            Console.WriteLine("  Sorts game folders and loose files under -o into a directory tree at -d");
            Console.WriteLine("  organised by number of players (1 / COOP) and ESRB rating (EVERYONE / EVERYONE 10+ / TEEN / MATURE / UNKNOWN).");
            Console.WriteLine("  Game metadata is looked up by title ID from the community titledb JSON (downloaded automatically).");
            Console.WriteLine("  -r  Also process sub-directories recursively.");
            Console.WriteLine("  Example: CopyUpdates.exe -agerating -o C:\\Games\\ -d C:\\Sorted\\");
        }

        // Checks that both the origin and destination directories exist on disk.
        // Returns: true if both directories exist; false if either is missing (an error message is printed).
        static bool ValidatePaths(
            string originPath,      // path of the origin directory.
            string destinationPath) // path of the destination directory.
        {
            if (!Directory.Exists(originPath))
            {
                Console.WriteLine($"Error: Origin directory does not exist: {originPath}");
                return false;
            }

            if (!Directory.Exists(destinationPath))
            {
                Console.WriteLine($"Error: Destination directory does not exist: {destinationPath}");
                return false;
            }

            return true;
        }

        // Prompts the user to enter a folder path and validates it, looping until a valid path is given.
        // Returns: the validated folder path entered by the user.
        static string GetValidFolderPath(
            string prompt,  // the message displayed to the user.
            bool mustExist) // when true, the entered path must refer to an existing directory.
        {
            while (true)
            {
                Console.Write(prompt);
                string? path = Console.ReadLine()?.Trim();

                if (string.IsNullOrEmpty(path))
                {
                    Console.WriteLine("Path cannot be empty. Please try again or press Ctrl+C to exit.");
                    continue;
                }

                if (mustExist && !Directory.Exists(path))
                {
                    Console.WriteLine("Directory does not exist. Please try again or press Ctrl+C to exit.");
                    continue;
                }

                return path;
            }
        }

        // Renders a text progress bar to the console showing how many items have been processed.
        static void DrawProgressBar(
            int current,      // the number of items processed so far.
            int total,        // the total number of items to process.
            int barSize = 40) // the width of the progress bar in characters (default: 40).
        {
            int progress = (int)((double)current / total * barSize);
            int percentage = (int)((double)current / total * 100);

            //Console.Write("\r[");
            //Console.Write(new string('#', progress));
            //Console.Write(new string('-', barSize - progress));
            //Console.Write($"] {percentage}%");
        }

        // Waits for a key press before exiting, but only when the application is running in interactive mode.
        static void WaitForKeyPressIfInteractive(
            string[] args) // the original command-line arguments; an empty array means interactive mode.
        {
            // Only wait for key press if running in interactive mode
            if (args.Length == 0)
            {
                Console.WriteLine("\nPress any key to exit...");
                Console.ReadKey();
            }
        }
    }
}
