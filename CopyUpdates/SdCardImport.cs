using System.Text.Json;
using System.Text.RegularExpressions;

namespace CopyUpdates
{
    internal static class SdCardImport
    {
        private const string TitleDbUrl = "https://raw.githubusercontent.com/blawar/titledb/master/US.en.json";
        private static readonly Regex TitleIdPattern = new Regex(@"\[([0-9a-fA-F]{16})\]", RegexOptions.Compiled);
        private static readonly Regex CardNamePattern = new Regex(@"^_SDCARD[1-9][0-9]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private record SourceFile(string Path, string Id, string Kind);
        private record MovePlan(string Source, string Destination, string GroupId);

        public static void Run(string[] args)
        {
            try
            {
                RunCore(args);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or HttpRequestException or TaskCanceledException)
            {
                Console.Error.WriteLine($"SD card import failed: {ex.Message}");
                Environment.ExitCode = 1;
            }
        }

        private static void RunCore(string[] args)
        {
            string? origin = null;
            string? destination = null;
            string? cardName = null;
            bool apply = false;
            for (int i = 0; i < args.Length; i++)
            {
                string option = args[i].ToLowerInvariant();
                if (option == "-apply" || option == "--apply")
                {
                    apply = true;
                }
                else if (option == "-sdcard" || option == "--sdcard" || option == "-o" || option == "--origin" || option == "-d" || option == "--destination")
                {
                    if (++i >= args.Length || args[i].StartsWith('-'))
                        throw new ArgumentException($"Missing value for {option}.");
                    if (option == "-sdcard" || option == "--sdcard") cardName = args[i];
                    else if (option == "-o" || option == "--origin") origin = args[i];
                    else destination = args[i];
                }
                else
                {
                    throw new ArgumentException($"Unknown SD card import option: {args[i]}");
                }
            }

            if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(destination) || !IsValidCardName(cardName))
                throw new ArgumentException("Use -sdcard _SDCARD<number> -o <source> -d <library> [-apply].");

            origin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(origin));
            destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            if (!Directory.Exists(origin) || !Directory.Exists(destination))
                throw new ArgumentException("Both source and library directories must already exist.");
            if (IsSameOrInside(origin, destination) || IsSameOrInside(destination, origin))
                throw new ArgumentException("Source and library must not overlap.");
            EnsureNoReparsePoints(origin);
            EnsureNoReparsePoints(destination);

            var review = new List<string>();
            var files = new List<SourceFile>();
            foreach (string path in EnumerateFiles(origin, review))
            {
                string name = Path.GetFileName(path);
                string extension = Path.GetExtension(name);
                if (!extension.Equals(".nsp", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".nsz", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".xci", StringComparison.OrdinalIgnoreCase))
                {
                    review.Add($"{path}: unsupported file type");
                    continue;
                }

                MatchCollection ids = TitleIdPattern.Matches(name);
                if (ids.Count != 1)
                {
                    review.Add($"{path}: expected exactly one bracketed 16-digit title ID");
                    continue;
                }
                string id = ids[0].Groups[1].Value.ToUpperInvariant();
                bool baseTag = name.Contains("[BASE]", StringComparison.OrdinalIgnoreCase);
                bool updateTag = name.Contains("[UPD]", StringComparison.OrdinalIgnoreCase);
                bool dlcTag = name.Contains("[DLC]", StringComparison.OrdinalIgnoreCase);
                if ((baseTag ? 1 : 0) + (updateTag ? 1 : 0) + (dlcTag ? 1 : 0) > 1 ||
                    (baseTag && !id.EndsWith("000", StringComparison.Ordinal)) ||
                    (updateTag && !id.EndsWith("800", StringComparison.Ordinal)) ||
                    (dlcTag && (id.EndsWith("000", StringComparison.Ordinal) || id.EndsWith("800", StringComparison.Ordinal))))
                {
                    review.Add($"{path}: content tag conflicts with title ID");
                    continue;
                }
                string kind = baseTag || (!updateTag && !dlcTag && id.EndsWith("000", StringComparison.Ordinal)) ? "BASE" :
                    updateTag || (!dlcTag && id.EndsWith("800", StringComparison.Ordinal)) ? "UPD" : "DLC";
                files.Add(new SourceFile(path, id, kind));
            }

            var games = LoadGames();
            var plan = new List<MovePlan>();
            foreach (var group in files.GroupBy(f => f.Id.Substring(0, 12)))
            {
                string[] baseIds = group.Where(f => f.Kind == "BASE").Select(f => f.Id).Distinct().ToArray();
                if (baseIds.Length != 1)
                {
                    foreach (var file in group) review.Add($"{file.Path}: expected one unambiguous base title ID in the source group");
                    continue;
                }
                var category = FindCategory(games, baseIds[0]);
                if (category == null)
                {
                    foreach (var file in group) review.Add($"{file.Path}: missing or conflicting player-count/rating metadata for {baseIds[0]}");
                    continue;
                }
                string targetDirectory = Path.Combine(destination, category.Value.Players, category.Value.Rating, cardName!);
                EnsureNoReparsePoints(targetDirectory);
                foreach (var file in group)
                    plan.Add(new MovePlan(file.Path, Path.Combine(targetDirectory, Path.GetFileName(file.Path)), group.Key));
            }

            var collisions = plan.GroupBy(p => p.Destination, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1 || File.Exists(g.Key) || Directory.Exists(g.Key))
                .SelectMany(g => g.Select(p => p.GroupId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in plan.Where(p => collisions.Contains(p.GroupId)))
                review.Add($"{item.Source}: a destination in this title group already exists or is shared by multiple source files");
            plan.RemoveAll(p => collisions.Contains(p.GroupId));

            foreach (var item in plan.OrderBy(p => p.Destination, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"MOVE: {item.Source}\n  -> {item.Destination}");
            foreach (string item in review.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"REVIEW: {item}");
            Console.WriteLine($"Planned: {plan.Count}; review: {review.Count}.");
            if (!apply)
            {
                Console.WriteLine("Preview only. No game files were moved. Add -apply to preview again and confirm moves.");
                return;
            }
            if (plan.Count == 0)
            {
                Console.WriteLine("No files to move.");
                return;
            }
            Console.Write("Type MOVE to move the planned files: ");
            if (!string.Equals(Console.ReadLine(), "MOVE", StringComparison.Ordinal))
            {
                Console.WriteLine("Cancelled. No game files were moved.");
                return;
            }
            foreach (var item in plan)
            {
                string targetDirectory = Path.GetDirectoryName(item.Destination)!;
                try
                {
                    EnsureNoReparsePoints(item.Source);
                    EnsureNoReparsePoints(targetDirectory);
                    Directory.CreateDirectory(targetDirectory);
                    File.Move(item.Source, item.Destination);
                    Console.WriteLine($"Moved: {item.Source} -> {item.Destination}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Failed to move {item.Source}: {ex.Message}");
                    Environment.ExitCode = 1;
                }
            }
        }

        private static bool IsSameOrInside(string path, string parent) =>
            path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        internal static bool IsValidCardName(string? name) => name != null && CardNamePattern.IsMatch(name);

        internal static void EnsureNoReparsePoints(string path)
        {
            string? current = Path.GetFullPath(path);
            while (current != null)
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Symbolic links and junctions are not supported: {current}");
                current = Path.GetDirectoryName(current);
            }
        }

        private static IEnumerable<string> EnumerateFiles(string root, List<string> review)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    FileAttributes attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        review.Add($"{entry}: symbolic links and junctions require manual review");
                    else if ((attributes & FileAttributes.Directory) != 0)
                        pending.Push(entry);
                    else
                        yield return entry;
                }
            }
        }

        internal static List<Game> LoadGames()
        {
            string localPath = Path.Combine(AppContext.BaseDirectory, "US.en.json");
            string json;
            if (File.Exists(localPath))
            {
                Console.WriteLine($"Metadata: {localPath}");
                json = File.ReadAllText(localPath);
            }
            else
            {
                Console.WriteLine("Downloading public title metadata; no local filenames are sent.");
                using var client = new HttpClient();
                json = client.GetStringAsync(TitleDbUrl).GetAwaiter().GetResult();
            }
            var entries = JsonSerializer.Deserialize<Dictionary<string, Game>>(json);
            if (entries == null || entries.Count == 0)
                throw new JsonException("Title metadata is empty.");
            return entries.Values.ToList();
        }

        internal static (string Players, string Rating)? FindCategory(IEnumerable<Game> games, string baseId)
        {
            var matches = games.Where(g => string.Equals(g.Id, baseId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var categories = matches.Select(GetCategory).Distinct().ToArray();
            return matches.Length == 0 || categories.Length != 1 ? null : categories[0];
        }

        private static (string Players, string Rating)? GetCategory(Game game)
        {
            if (game.NumberOfPlayers == null || game.NumberOfPlayers < 1 || game.Rating == null || game.Rating < 1 || game.Rating > 21)
                return null;
            string players = game.NumberOfPlayers == 1 ? "1" : "COOP";
            string rating = game.Rating < 10 ? "EVERYONE" : game.Rating < 13 ? "EVERYONE 10+" : game.Rating < 17 ? "TEEN" : "MATURE";
            return (players, rating);
        }
    }
}
