using GitGraph.Core.Workspaces;

namespace GitGraph.Core.Tests;

public sealed class WorkspaceStoreTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "gitgraph-state-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Custom_commands_are_saved_and_read_back()
    {
        var store = new WorkspaceStore(_file);
        var state = store.Load();
        state.CustomCommands.Add(new CustomCommand { Name = "Run tests", Scope = "Commit", Command = "make test REV=${sha}", Confirm = true });
        store.Save(state);

        var command = Assert.Single(new WorkspaceStore(_file).Load().CustomCommands);
        Assert.Equal(("Run tests", "Commit", "make test REV=${sha}", true), (command.Name, command.Scope, command.Command, command.Confirm));
    }

    [Fact]
    public void Legacy_folder_browser_fields_in_state_json_are_ignored_when_loading()
    {
        File.WriteAllText(_file, """
        {
          "activeWorkspaceId": "ws1",
          "compactFolders": false,
          "folderViews": {
            "/tmp/repo": {
              "expanded": ["src"],
              "selected": "src/Program.cs",
              "treeWidth": 280
            }
          },
          "workspaces": [
            {
              "id": "ws1",
              "name": "Main",
              "folders": ["/tmp/repo"],
              "openTabs": ["folder:/tmp/repo", "/tmp/repo"],
              "activeTab": "folder:/tmp/repo",
              "collapsedFolders": ["/tmp/repo"],
              "foldersSectionCollapsed": true
            }
          ]
        }
        """);

        var state = new WorkspaceStore(_file).Load();
        var ws = Assert.Single(state.Workspaces);
        Assert.Equal("ws1", state.ActiveWorkspaceId);
        Assert.Equal(["/tmp/repo"], ws.Folders);
        Assert.Equal(["folder:/tmp/repo", "/tmp/repo"], ws.OpenTabs);
    }
}
