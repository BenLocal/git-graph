using GitGraph.App.Services;
using GitGraph.App.ViewModels;
using GitGraph.Core.Diff;
using GitGraph.Core.Workspaces;

namespace GitGraph.App.Tests;

public sealed class SyntaxHighlighterTests
{
    [Theory]
    [InlineData("<script>", "const count = 42")]
    [InlineData("<script setup lang=\"ts\">", "const count: number = 42")]
    public void Vue_diff_colours_template_expressions_scripts_and_styles_on_both_sides(string script, string code)
    {
        var before = $$$"""
            <template>
              <button @click="count++">{{ count }}</button>
            </template>
            {{{script}}}
            {{{code}}}
            </script>
            <style scoped>
            button { color: red; }
            </style>
            """;
        var after = before.Replace("count", "total").Replace("42", "43").Replace("red", "blue");
        var syntax = SyntaxHighlighter.Highlight("Counter.vue", TextDiff.Build(before, after));

        foreach (var old in new[] { true, false })
        {
            var lines = (old ? before : after).Split('\n');
            var name = old ? "count" : "total";
            var template = syntax.Line(old, 2);
            Assert.NotNull(template);
            Assert.Equal(2, template.Count(span => lines[1].Substring(span.Start, span.Length) == name));
            foreach (var number in new[] { 5, 8 })
            {
                var spans = syntax.Line(old, number);
                Assert.NotNull(spans);
                Assert.Contains(spans, span => span.Dark != spans[0].Dark && span.Light != spans[0].Light);
            }
        }
    }

    [Fact]
    public void JavaScript_template_literals_preserve_comment_colours_on_both_sides()
    {
        const string prefix = """
            // Lookup
            export function lookup(id) {
                return client.get(`/items/${id}`)
            }
            // Lookup
            """;
        var diff = TextDiff.Build(prefix + "\nlookup(1);\n", prefix + "\nlookup(2);\n");
        var syntax = SyntaxHighlighter.Highlight("api.js", diff);

        var comment = syntax.Line(old: false, 1);
        Assert.NotNull(comment);
        Assert.Equal(comment, syntax.Line(old: true, 5));
        Assert.Equal(comment, syntax.Line(old: false, 5));
    }

    [Theory]
    [InlineData("Dockerfile", "FROM alpine:3.20")]
    [InlineData("containers/Dockerfile", "FROM alpine:3.20")]
    [InlineData("Dockerfile.dev", "FROM alpine:3.20")]
    [InlineData("Containerfile", "FROM alpine:3.20")]
    [InlineData("Containerfile.dev", "FROM alpine:3.20")]
    [InlineData("app.dockerfile", "FROM alpine:3.20")]
    [InlineData("Makefile", "TARGET := app")]
    [InlineData("build/Makefile", "TARGET := app")]
    [InlineData("makefile", "TARGET := app")]
    [InlineData("GNUmakefile", "TARGET := app")]
    [InlineData("OCamlMakefile", "TARGET := app")]
    [InlineData("Makefile.local", "TARGET := app")]
    [InlineData("build.mk", "TARGET := app")]
    [InlineData("build.mak", "TARGET := app")]
    public void Extensionless_build_files_have_syntax_colours(string path, string code)
    {
        var colours = SyntaxHighlighter.HighlightLines(path, [(1, code), (2, "# Build configuration")]);

        Assert.True(colours.TryGetValue(1, out var tokens), $"No syntax colours for {path}");
        Assert.NotEmpty(tokens!);
        Assert.True(colours.TryGetValue(2, out var comment), $"No comment colours for {path}");
        Assert.Contains(tokens!, token => token.Dark != comment![0].Dark && token.Light != comment[0].Light);
    }

    [Fact]
    public void Zig_files_have_syntax_colours()
    {
        // TextMateSharp has no Zig grammar; the app embeds one.
        var colours = SyntaxHighlighter.HighlightLines("src/main.zig", [(1, "pub fn main() void {}"), (2, "// Entry point")]);

        Assert.True(colours.TryGetValue(1, out var code), "No syntax colours for Zig code");
        Assert.True(colours.TryGetValue(2, out var comment), "No syntax colours for a Zig comment");
        Assert.Contains(code!, token => token.Dark != comment![0].Dark && token.Light != comment[0].Light);
    }

    [Fact]
    public void Diff_cache_keeps_extensionless_languages_separate()
    {
        const string text = "FROM alpine\nTARGET := app\n";
        var diff = TextDiff.Build("", text);
        var expected = SyntaxHighlighter.HighlightLines("Makefile", [(1, "FROM alpine"), (2, "TARGET := app")]);

        SyntaxHighlighter.Highlight("Dockerfile", diff);
        var actual = SyntaxHighlighter.Highlight("Makefile", diff);

        Assert.True(expected.TryGetValue(2, out var spans));
        Assert.Equal(spans, actual.Line(old: false, 2));
    }

    [Fact]
    public void Build_filename_does_not_assign_its_grammar_to_other_files_with_the_same_suffix()
    {
        SyntaxHighlighter.HighlightLines("Dockerfile.dev", [(1, "FROM alpine")]);
        Assert.Empty(SyntaxHighlighter.HighlightLines("notes.dev", [(1, "FROM alpine")]));
        Assert.Empty(SyntaxHighlighter.HighlightLines("README", [(1, "FROM alpine")]));
    }

    [Theory]
    [InlineData("Dockerfile", "FROM alpine:3.20\n# Build image\n")]
    [InlineData("Makefile", "TARGET := app\n# Build project\n")]
    [InlineData("main.zig", "pub fn main() void {}\n// Entry point\n")]
    public async Task Opening_build_files_populates_the_editors_syntax(string name, string text)
    {
        using var repo = new TempRepo();
        repo.Write(name, text);
        var host = new FakeHost();
        using var workspace = new WorkspaceViewModel(new WorkspaceConfig { Name = "Syntax test" }, host);
        using var folder = new FolderTabViewModel(repo.Path, workspace, host);

        folder.SelectedNode = new FileNodeViewModel(folder, Path.Combine(repo.Path, name), name, isDirectory: false);
        await folder.Loads.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(text, folder.FileText);
        Assert.NotNull(folder.FileSyntax);
        Assert.NotEmpty(folder.FileSyntax[1]);
        Assert.NotEmpty(folder.FileSyntax[2]);
        Assert.Empty(host.Errors);
    }
}
