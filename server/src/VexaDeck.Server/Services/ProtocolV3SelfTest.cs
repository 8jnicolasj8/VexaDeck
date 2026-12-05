using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VexaDeck.Server.Services;

/// <summary>
/// Validates protocol/v3.vectors.json without a JSON Schema dependency. The
/// schema is the published contract; this test guards the exact fields the
/// Android app and Studio rely on. Run with <c>VexaDeck.exe --verify-v3</c>.
/// </summary>
internal static class ProtocolV3SelfTest
{
    private static readonly HashSet<string> KnownTypes =
    [
        "welcome", "config.updated", "mode.set", "mode.changed", "board.changed",
        "board.pin", "media.state", "media.cmd", "telemetry", "alert", "view",
        "resync", "action", "clipboard.send", "clipboard.getHistory",
        "clipboard.changed", "clipboard.history", "state.update", "layout.reorder", "error"
    ];

    private static readonly HashSet<string> WidgetTypes =
    [
        "nowplaying", "mixer", "telemetry", "clock", "activeapp", "quickkeys",
        "audiooutput", "clipboard", "timer"
    ];

    private static readonly HashSet<string> Severities = ["info", "warn", "critical"];
    private static readonly HashSet<string> ErrorCodes =
    [
        "unauthorized", "unverified", "mode_not_found", "action_failed",
        "unsupported_message", "rate_limited", "invalid_request"
    ];

    public static int Run(string path)
    {
        var failures = new List<string>();
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                   ?? throw new JsonException("root is not an object");
        }
        catch (Exception ex)
        {
            WriteReport([$"no se pudo leer {path}: {ex.Message}"], 0);
            return 1;
        }

        if (root["config"] is not JsonObject sampleConfig)
        {
            WriteReport(["falta el objeto config de ejemplo"], 0);
            return 1;
        }

        var cases = root["cases"] as JsonArray ?? [];
        var passed = 0;
        foreach (var item in cases)
        {
            if (item is not JsonObject test) continue;
            var name = test["name"]?.GetValue<string>() ?? "sin nombre";
            var expected = test["valid"]?.GetValue<bool>() ?? false;
            if (test["message"] is not JsonObject message)
            {
                failures.Add($"{name}: falta message");
                continue;
            }

            var resolved = ResolveConfig(message, sampleConfig);
            var errors = Validate(resolved);
            var valid = errors.Count == 0;
            if (valid != expected)
            {
                failures.Add($"{name}: esperaba {(expected ? "válido" : "inválido")} y fue {(valid ? "válido" : "inválido")} ({string.Join("; ", errors)})");
            }
            else
            {
                passed++;
            }
        }

        WriteReport(failures, passed);
        return failures.Count == 0 ? 0 : 1;
    }

    private static JsonObject ResolveConfig(JsonObject message, JsonObject config)
    {
        var clone = message.DeepClone().AsObject();
        if (clone["d"] is not JsonObject data) return clone;
        foreach (var key in new[] { "config" })
        {
            if (data[key] is JsonObject value && value["$ref"]?.GetValue<string>() == "config")
            {
                data[key] = config.DeepClone();
            }
        }
        return clone;
    }

    private static List<string> Validate(JsonObject message)
    {
        var errors = new List<string>();
        if (message["v"]?.GetValue<int>() != 3) errors.Add("v debe ser 3");
        var type = message["t"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(type)) return [.. errors, "t vacío"];
        if (!KnownTypes.Contains(type)) return [.. errors, $"t desconocido: {type}"];
        if (message["d"] is not JsonObject data) return [.. errors, "d debe ser objeto"];

        switch (type)
        {
            case "welcome":
                Require(data, "config", "activeModeId", "serverId", "pcName", "protocol", "caps", "configRevision", errors);
                if (data["config"] is JsonObject config) ValidateConfig(config, errors);
                break;
            case "config.updated":
                Require(data, "config", "configRevision", errors);
                if (data["config"] is JsonObject updated) ValidateConfig(updated, errors);
                break;
            case "media.state":
                Require(data, "source", "app", "title", "artist", "status", "positionMs", "durationMs", "capturedAt", errors);
                if (data["status"]?.GetValue<string>() is { } status && status is not ("playing" or "paused" or "stopped" or "none"))
                    errors.Add($"status inválido: {status}");
                if (data["positionMs"] is JsonValue position && position.TryGetValue<double>(out var p) && p < 0)
                    errors.Add("positionMs negativo");
                break;
            case "media.cmd":
                Require(data, "cmd", errors);
                if (data["cmd"]?.GetValue<string>() is { } cmd && cmd is not ("playpause" or "next" or "prev" or "seek" or "shuffle" or "repeat"))
                    errors.Add($"cmd inválido: {cmd}");
                break;
            case "telemetry":
                Require(data, "ts", "m", errors);
                if (data["m"] is not JsonObject) errors.Add("m debe ser objeto");
                break;
            case "alert":
                Require(data, "alertId", "severity", "text", errors);
                if (data["severity"]?.GetValue<string>() is { } severity && !Severities.Contains(severity))
                    errors.Add($"severity inválida: {severity}");
                break;
            case "mode.set":
                Require(data, "modeId", errors);
                break;
            case "mode.changed":
                Require(data, "modeId", "by", errors);
                if (data["by"]?.GetValue<string>() is { } by && by is not ("device" or "studio" or "auto"))
                    errors.Add($"by inválido: {by}");
                break;
            case "board.changed":
                Require(data, "boardId", errors);
                break;
            case "board.pin":
                if (!data.ContainsKey("boardId")) errors.Add("falta boardId");
                break;
            case "clipboard.send":
                Require(data, "text", errors);
                if (data["text"]?.GetValue<string>() is { Length: > 10240 })
                    errors.Add("text excede 10 KB");
                break;
            case "clipboard.changed":
                Require(data, "text", "ts", errors);
                break;
            case "clipboard.history":
                Require(data, "items", errors);
                break;
            case "layout.reorder":
                Require(data, "profileId", "pageId", "buttons", errors);
                break;
            case "error":
                Require(data, "code", errors);
                if (data["code"]?.GetValue<string>() is { } code && !ErrorCodes.Contains(code))
                    errors.Add($"code inválido: {code}");
                break;
        }
        return errors;
    }

    private static void ValidateConfig(JsonObject config, List<string> errors)
    {
        Require(config, "version", "server", "host", "revision", "defaultBoardId", "boards", "defaultModeId", "modes", "media", errors);
        if (config["version"]?.GetValue<int>() is < 3) errors.Add("config.version < 3");
        if (config["host"] is not JsonObject host)
        {
            errors.Add("config.host debe ser objeto");
        }
        else
        {
            Require(host, "serverId", "pcName", "pcColor", "pcIcon", errors);
            if (host["pcColor"]?.GetValue<string>() is { } color && !Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                errors.Add($"pcColor inválido: {color}");
        }

        if (config["boards"] is not JsonArray boards || boards.Count == 0)
        {
            errors.Add("config.boards vacío");
        }
        else
        {
            foreach (var boardNode in boards)
            {
                if (boardNode is not JsonObject board) { errors.Add("board no es objeto"); continue; }
                Require(board, "id", "name", "grid", "pages", errors);
                if (board["pages"] is not JsonArray pages || pages.Count == 0)
                {
                    errors.Add($"board {board["id"]} sin páginas");
                }
            }
        }

        if (config["modes"] is not JsonArray modes || modes.Count == 0)
        {
            errors.Add("config.modes vacío");
            return;
        }

        foreach (var modeNode in modes)
        {
            if (modeNode is not JsonObject mode) { errors.Add("mode no es objeto"); continue; }
            Require(mode, "id", "name", "accent", "home", "deck", "telemetryBar", "screen", errors);
            if (mode["accent"]?.GetValue<string>() is { } accent && !Regex.IsMatch(accent, "^#[0-9A-Fa-f]{6}$"))
                errors.Add($"mode.accent inválido: {accent}");
            if (mode["telemetryBar"] is JsonArray bar && bar.Count > 6)
                errors.Add($"mode {mode["id"]} tiene más de 6 métricas");
            if (mode["home"] is not JsonObject home)
            {
                errors.Add($"mode {mode["id"]} sin home");
                continue;
            }
            Require(home, "cols", "rows", "widgets", errors);
            if (home["widgets"] is not JsonArray widgets) continue;
            foreach (var widgetNode in widgets)
            {
                if (widgetNode is not JsonObject widget) { errors.Add("widget no es objeto"); continue; }
                Require(widget, "id", "type", "pos", "config", errors);
                if (widget["type"]?.GetValue<string>() is { } widgetType && !WidgetTypes.Contains(widgetType))
                    errors.Add($"widget.type inválido: {widgetType}");
                if (widget["pos"] is JsonObject pos) Require(pos, "col", "row", "w", "h", errors);
            }
        }
    }

    private static void Require(JsonObject node, params object[] args)
    {
        var errors = (List<string>)args[^1];
        for (var i = 0; i < args.Length - 1; i++)
        {
            var key = (string)args[i];
            if (!node.ContainsKey(key) || node[key] is null) errors.Add($"falta {key}");
        }
    }

    private static void WriteReport(List<string> failures, int passed)
    {
        var lines = new List<string>
        {
            $"VexaDeck protocol v3 — {passed} vectores OK, {failures.Count} fallas",
            $"fecha: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}"
        };
        lines.AddRange(failures.Select(failure => "FALLA " + failure));
        try
        {
            var target = Path.Combine(AppContext.BaseDirectory, "protocol-v3-verify.log");
            File.WriteAllLines(target, lines);
        }
        catch { }
        foreach (var line in lines) Console.WriteLine(line);
    }
}
