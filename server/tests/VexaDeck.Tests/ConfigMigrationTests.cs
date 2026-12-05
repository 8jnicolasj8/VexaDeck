using System.Text.Json;
using System.Text.Json.Nodes;
using VexaDeck.Server.Services;
using Xunit;

namespace VexaDeck.Tests;

public sealed class ConfigMigrationTests
{
    private const string LegacyJson = """
    {
      "version": 1,
      "server": { "httpPort": 47801, "httpsPort": 47800, "telemetryIntervalMs": 1000 },
      "host": { "serverId": "legacy-id", "pcName": "Legacy-PC", "pcColor": "#00FF9C", "pcIcon": "monitor" },
      "defaultProfileId": "mi-board",
      "profiles": [
        {
          "id": "mi-board",
          "name": "Mi tablero",
          "accent": "#00FF9C",
          "grid": { "cols": 4, "rows": 3 },
          "pages": [
            {
              "id": "p1",
              "name": "Principal",
              "buttons": [
                {
                  "id": "custom-1",
                  "type": "action",
                  "label": "Custom",
                  "icon": { "kind": "lucide", "value": "star" },
                  "pos": { "row": 0, "col": 0, "rowSpan": 1, "colSpan": 1 },
                  "action": { "kind": "hotkey", "params": { "keys": ["ctrl", "k"] } }
                }
              ]
            }
          ]
        }
      ],
      "disabledProfiles": ["spotify"],
      "alerts": [],
      "scripts": []
    }
    """;

    [Fact]
    public void LegacyKeysAreRenamedBeforeDeserialization()
    {
        var normalized = ConfigService.NormalizeLegacyJson(LegacyJson);
        var root = JsonNode.Parse(normalized)!.AsObject();

        Assert.Null(root["profiles"]);
        Assert.NotNull(root["boards"]);
        Assert.Equal("mi-board", root["defaultBoardId"]!.GetValue<string>());
        Assert.Null(root["disabledProfiles"]);
        Assert.Contains("spotify", root["disabledBoards"]!.AsArray().Select(node => node!.GetValue<string>()));
    }

    [Fact]
    public void MigrationKeepsUserBoardAndWritesBackup()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vexadeck-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var configPath = Path.Combine(directory, "config.json");
            File.WriteAllText(configPath, LegacyJson);
            var service = new ConfigService(directory, new ActionSchemaService());

            var backupPath = Path.Combine(directory, "config.bak.json");
            Assert.True(File.Exists(backupPath));
            Assert.Equal(LegacyJson, File.ReadAllText(backupPath));

            var config = service.Read();
            Assert.Equal(3, config.Version);
            Assert.Equal("mi-board", config.DefaultBoardId);
            Assert.Contains("spotify", config.DisabledBoards);
            var board = Assert.Single(config.Boards, item => item.Id == "mi-board");
            var button = Assert.Single(board.Pages[0].Buttons);
            Assert.Equal("Custom", button.Label);
            Assert.Equal("hotkey", button.Action!.Kind);

            // v3 modes are seeded without touching the user's deck.
            Assert.Contains(config.Modes, mode => mode.Id == ModeTemplates.NormalId);
            Assert.Contains(config.Modes, mode => mode.Id == ModeTemplates.GamingId);
            Assert.Contains(config.Modes, mode => mode.Id == ModeTemplates.CreationId);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProtocolV3VectorsPass()
    {
        var path = FindRepositoryFile("protocol", "v3.vectors.json");
        Assert.NotNull(path);
        Assert.Equal(0, ProtocolV3SelfTest.Run(path!));
    }

    private static string? FindRepositoryFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine([directory.FullName, .. parts]);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        return null;
    }
}
