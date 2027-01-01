using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Cmd.Tests;

public sealed class ProgramProhibitedCharacterTests : TestBase
{
    private const string UNRELEASED_ENTRY = "{unreleased}";
    private const string RELEASED_ENTRY = "{released}";

    private const string CHANGE_LOG_TEMPLATE = """
        # Changelog
        All notable changes to this project will be documented in this file.

        ## [Unreleased]
        ### Security
        ### Added
        {unreleased}
        ### Fixed
        ### Changed
        ### Deprecated
        ### Removed
        ### Deployment Changes

        ## [0.0.1] - 2024-01-01
        ### Added
        {released}
        """;

    private const string PLAIN_UNRELEASED = "- Feature";
    private const string PLAIN_RELEASED = "- Initial release";

    private static string ChangeLog(string unreleased, string released)
    {
        return CHANGE_LOG_TEMPLATE
            .Replace(oldValue: UNRELEASED_ENTRY, newValue: unreleased, comparisonType: StringComparison.Ordinal)
            .Replace(oldValue: RELEASED_ENTRY, newValue: released, comparisonType: StringComparison.Ordinal);
    }

    private static async Task<string> CreateTempChangeLogAsync(string content)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".md");
        await File.WriteAllTextAsync(
            path: path,
            contents: content,
            encoding: Encoding.UTF8,
            cancellationToken: Xunit.TestContext.Current.CancellationToken
        );

        return path;
    }

    private static Task<string> ReadAsync(string path)
    {
        return File.ReadAllTextAsync(path: path, cancellationToken: Xunit.TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("Fixed \u2014 thing")]
    [InlineData("Fixed​thing")]
    [InlineData("Fixed‮thing")]
    public static async Task Main_AddEntryWithAProhibitedCharacter_ReturnsErrorAndLeavesTheFileUnchangedAsync(
        string message
    )
    {
        string tempFile = await CreateTempChangeLogAsync(
            ChangeLog(unreleased: PLAIN_UNRELEASED, released: PLAIN_RELEASED)
        );

        try
        {
            string before = await ReadAsync(tempFile);

            int result = await Credfeto.ChangeLog.Cmd.Program.Main([
                "--changelog",
                tempFile,
                "--add",
                "Added",
                "--message",
                message,
            ]);

            Assert.Equal(expected: 1, actual: result);
            Assert.Equal(expected: before, actual: await ReadAsync(tempFile));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Theory]
    [InlineData(PLAIN_UNRELEASED, PLAIN_RELEASED, 0)]
    [InlineData("- Feature \u2013 one", PLAIN_RELEASED, 1)]
    [InlineData(PLAIN_UNRELEASED, "- Initial release", 1)]
    [InlineData(PLAIN_UNRELEASED, "- Initial⁦release", 1)]
    public static async Task Main_Lint_FailsOnlyWhenAnEntryHasAProhibitedCharacterAsync(
        string unreleased,
        string released,
        int expectedResult
    )
    {
        string tempFile = await CreateTempChangeLogAsync(ChangeLog(unreleased: unreleased, released: released));

        try
        {
            int result = await Credfeto.ChangeLog.Cmd.Program.Main(["--changelog", tempFile, "--lint"]);

            Assert.Equal(expected: expectedResult, actual: result);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public static async Task Main_LintWithFix_ReplacesFixableCharactersAndPassesAsync()
    {
        string tempFile = await CreateTempChangeLogAsync(
            ChangeLog(unreleased: "- “Feature” \u2013 one…", released: "- Initial release")
        );

        try
        {
            int result = await Credfeto.ChangeLog.Cmd.Program.Main(["--changelog", tempFile, "--lint", "--fix"]);

            string content = await ReadAsync(tempFile);
            Assert.Equal(expected: 0, actual: result);
            Assert.Contains(
                expectedSubstring: "- \"Feature\" - one...",
                actualString: content,
                comparisonType: StringComparison.Ordinal
            );
            Assert.Contains(
                expectedSubstring: "- Initial release",
                actualString: content,
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public static async Task Main_LintWithFixAndAnInvisibleCharacter_ReturnsErrorAndKeepsTheCharacterAsync()
    {
        string tempFile = await CreateTempChangeLogAsync(
            ChangeLog(unreleased: "- Feature​one", released: PLAIN_RELEASED)
        );

        try
        {
            int result = await Credfeto.ChangeLog.Cmd.Program.Main(["--changelog", tempFile, "--lint", "--fix"]);

            Assert.Equal(expected: 1, actual: result);
            Assert.Contains(
                expectedSubstring: "- Feature​one",
                actualString: await ReadAsync(tempFile),
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
