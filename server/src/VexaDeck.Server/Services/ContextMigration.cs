namespace VexaDeck.Server.Services;

internal sealed record ContextMigrationResult(AppConfig Config, List<string> Conflicts);

/// <summary>
/// Config v4: app → board moved out of every mode into the global <c>appMap</c>.
/// The migration keeps the first assignment for each process (mode order), records
/// the discarded ones and assigns each board its mode when it is unambiguous.
/// </summary>
internal static class ContextMigration
{
    public const int Version = 4;

    public static ContextMigrationResult Apply(AppConfig config)
    {
        var legacyRules = config.Modes.Any(mode => mode.Deck?.AppBoards is { Count: > 0 });
        var legacyMatches = config.Boards.Any(board => board.Match?.Processes is { Count: > 0 });
        if (config.Version >= Version && config.AppMap is not null && !legacyRules && !legacyMatches)
        {
            return new(config, []);
        }

        var rules = new List<AppBoardRule>();
        var conflicts = new List<string>();
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(IEnumerable<string>? processes, string boardId, string source)
        {
            if (processes is null || string.IsNullOrWhiteSpace(boardId)) return;
            foreach (var raw in processes)
            {
                var process = ContextResolver.Normalize(raw);
                if (process.Length == 0) continue;
                if (owners.TryGetValue(process, out var existing))
                {
                    if (!string.Equals(existing, boardId, StringComparison.Ordinal))
                    {
                        conflicts.Add($"- `{process}`: se conservó **{existing}** y se descartó **{boardId}** (origen: {source}).");
                    }
                    continue;
                }
                owners[process] = boardId;
                rules.Add(new AppBoardRule([process], boardId));
            }
        }

        foreach (var rule in config.AppMap ?? []) Add(rule.Processes, rule.BoardId, "appMap existente");

        foreach (var mode in config.Modes)
        {
            foreach (var rule in mode.Deck?.AppBoards ?? []) Add(rule.Processes, rule.BoardId, $"modo {mode.Name} (appBoards)");
        }

        foreach (var board in config.Boards)
        {
            Add(board.Match?.Processes, board.Id, "asignación heredada del tablero");
        }

        // A board belongs to the only mode that used it; ambiguity leaves it null.
        var boards = config.Boards.Select(board =>
        {
            if (!string.IsNullOrWhiteSpace(board.ModeId)) return board;
            var candidates = config.Modes
                .Where(mode => mode.Deck?.DefaultBoardId == board.Id ||
                               (mode.Deck?.AppBoards?.Any(rule => rule.BoardId == board.Id) ?? false))
                .Select(mode => mode.Id)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return candidates.Count == 1 ? board with { ModeId = candidates[0] } : board;
        }).ToList();

        var modes = config.Modes
            .Select(mode => mode.Deck?.AppBoards is { Count: > 0 }
                ? mode with { Deck = mode.Deck with { AppBoards = [] } }
                : mode)
            .ToList();

        // Legacy assignments are now in appMap; keeping them would create a
        // second source of truth the resolver no longer reads.
        boards = boards.Select(board => board.Match is null ? board : board with { Match = null }).ToList();

        return new(config with
        {
            Version = Version,
            AppMap = rules,
            Boards = boards,
            Modes = modes
        }, conflicts);
    }
}
