using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Exceptions;
using Credfeto.ChangeLog.Services;
using Credfeto.ChangeLog.Tests.TestHelpers;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure.Mocks;
using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests;

public sealed class ChangeLogCheckerTests : LoggingFolderCleanupTestBase, IDisposable
{
    private static readonly Encoding FixtureEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly ServiceProvider _serviceProvider;
    private readonly IChangeLogChecker _checker;
    private readonly ChangeLogLanguage _language;

    public ChangeLogCheckerTests(ITestOutputHelper output)
        : base(output)
    {
        ServiceCollection services = new();
        services.AddChangeLog();
        this._serviceProvider = services.BuildServiceProvider();
        this._checker = this._serviceProvider.GetRequiredService<IChangeLogChecker>();
        this._language = this
            ._serviceProvider.GetRequiredService<IChangeLogLanguageFactory>()
            .Get(ChangeLogLanguageFactory.English);
    }

    public void Dispose()
    {
        this._serviceProvider.Dispose();
    }

    private const string CHANGE_LOG_WITH_RELEASES = """
        # Changelog
        All notable changes to this project will be documented in this file.

        ## [Unreleased]
        ### Added
        - Some unreleased item

        ## [1.0.0] - 2024-01-01
        ### Added
        - First release item

        ## [0.0.0] - Project created
        """;

    private const string CHANGE_LOG_ONLY_UNRELEASED = """
        # Changelog
        All notable changes to this project will be documented in this file.

        ## [Unreleased]
        ### Added
        - Some unreleased item
        """;

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenNoReleasesExist()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        (string changeLogPath, string branchName) = await CreateRepoWithChangeLogAsync(
            this.TempFolder,
            CHANGE_LOG_ONLY_UNRELEASED,
            cancellationToken
        );

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: branchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when changelog has no releases");
    }

    [Fact]
    public Task ChangeLogModifiedInReleaseSectionThrowsWhenFileDoesNotExist()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        return Assert.ThrowsAsync<InvalidChangeLogException>(async () =>
        {
            await this._checker.ChangeLogModifiedInReleaseSectionAsync(
                changeLogFileName: Path.Combine(
                    Path.GetTempPath(),
                    Path.GetRandomFileName(),
                    "nonexistent-CHANGELOG.md"
                ),
                originBranchName: "origin/main",
                language: this._language,
                cancellationToken: cancellationToken
            );
        });
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenHeadIsAtSameShaAsOrigin()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        (string changeLogPath, string branchName) = await CreateRepoWithChangeLogAsync(
            this.TempFolder,
            CHANGE_LOG_WITH_RELEASES,
            cancellationToken
        );

        // HEAD equals origin tip → should return false
        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: branchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when HEAD is at the same SHA as origin branch");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionThrowsWhenBranchDoesNotExist()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        (string changeLogPath, _) = await CreateRepoWithChangeLogAsync(
            this.TempFolder,
            CHANGE_LOG_WITH_RELEASES,
            cancellationToken
        );

        await Assert.ThrowsAsync<BranchMissingException>(async () =>
        {
            await this._checker.ChangeLogModifiedInReleaseSectionAsync(
                changeLogFileName: changeLogPath,
                originBranchName: "nonexistent/branch",
                language: this._language,
                cancellationToken: cancellationToken
            );
        });
    }

    [Fact]
    public async Task ChangeLogNotInDiffReturnsTrueForReleaseSectionCheck()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Add a second commit that changes a different file (not the changelog)
            string readmePath = Path.Combine(this.TempFolder, "README.md");
            await File.WriteAllTextAsync(readmePath, "# Updated README", FixtureEncoding, cancellationToken);
            Commands.Stage(repo, readmePath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Add README", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(result, userMessage: "Expected true when changelog was not modified at all since origin");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenOnlyUnreleasedSectionChanged()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            const string UPDATED_CHANGE_LOG = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item
                - Another unreleased item

                ## [1.0.0] - 2024-01-01
                ### Added
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(changeLogPath, UPDATED_CHANGE_LOG, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Add unreleased item", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(
            result,
            userMessage: "Expected true (no release-section modification) when only the unreleased section was changed"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenReleaseSectionModified()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Modify the RELEASE section (lines after ## [1.0.0])
            const string UPDATED_CHANGE_LOG_RELEASE_MODIFIED = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item

                ## [1.0.0] - 2024-01-01
                ### Added
                - First release item
                - Sneaked in item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(
                changeLogPath,
                UPDATED_CHANGE_LOG_RELEASE_MODIFIED,
                FixtureEncoding,
                cancellationToken
            );
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify release section", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when the release section was modified");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenUnreleasedLineContainsConsecutiveCarriageReturns()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // A "\r\r" inside a line used to split the patch into an empty line, which made CompareHunk throw
            string updatedChangeLog = CHANGE_LOG_WITH_RELEASES.Replace(
                oldValue: "- Some unreleased item",
                newValue: "- Some\r\runreleased item",
                comparisonType: StringComparison.Ordinal
            );

            await File.WriteAllTextAsync(changeLogPath, updatedChangeLog, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Add carriage returns to unreleased item", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(
            result,
            userMessage: "Expected true when only an unreleased line was changed to contain consecutive carriage returns"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenReleaseLineGainsTextAfterLoneCarriageReturn()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // A lone "\r" is content within a patch line: text after it must not be split off and ignored
            string updatedChangeLog = CHANGE_LOG_WITH_RELEASES.Replace(
                oldValue: "- First release item",
                newValue: "- First release item\rSneaked in text",
                comparisonType: StringComparison.Ordinal
            );

            await File.WriteAllTextAsync(changeLogPath, updatedChangeLog, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify release line after a carriage return", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(
            result,
            userMessage: "Expected false when a release line was changed by adding text after a lone carriage return"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenUnreleasedItemRemoved()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Remove the unreleased item (- line in diff)
            const string UPDATED_CHANGE_LOG_ITEM_REMOVED = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added

                ## [1.0.0] - 2024-01-01
                ### Added
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(
                changeLogPath,
                UPDATED_CHANGE_LOG_ITEM_REMOVED,
                FixtureEncoding,
                cancellationToken
            );
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Remove unreleased item", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(
            result,
            userMessage: "Expected true (no release-section modification) when an unreleased item was removed"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenChangelogModifiedWithoutTrailingNewline()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // The raw literal takes the source checkout's line endings; match the update's explicit "\n" endings so
        // only the intended lines differ.
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES.ReplaceLineEndings("\n"));
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Write file without trailing newline - this triggers "\ No newline at end of file" in git diff
            const string UPDATED_CHANGE_LOG_NO_NEWLINE =
                "# Changelog\nAll notable changes to this project will be documented in this file.\n\n"
                + "## [Unreleased]\n### Added\n- Some unreleased item\n- Another item\n\n"
                + "## [1.0.0] - 2024-01-01\n### Added\n- First release item\n\n"
                + "## [0.0.0] - Project created";

            byte[] bytes = Encoding.UTF8.GetBytes(UPDATED_CHANGE_LOG_NO_NEWLINE);
            await File.WriteAllBytesAsync(changeLogPath, bytes, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Update changelog without trailing newline", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        // The change is in the unreleased section, should return true (OK)
        Assert.True(
            result,
            userMessage: "Expected true when changelog modification is in unreleased section (no trailing newline case)"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenOnlyUnreleasedSectionAddedAndTrailingNewlineRemoved()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Initial content WITH trailing newline (to establish baseline)
        const string INITIAL_CHANGE_LOG =
            "# Changelog\n\n## [Unreleased]\n### Added\n- Item\n\n## [1.0.0] - 2024-01-01\n### Added\n- First\n\n## [0.0.0] - Created\n";
        byte[] initialBytes = Encoding.UTF8.GetBytes(INITIAL_CHANGE_LOG);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                initialBytes,
                cancellationToken
            );

        using (repo)
        {
            // Updated content WITHOUT trailing newline, with an extra item in unreleased
            const string UPDATED_CHANGE_LOG =
                "# Changelog\n\n## [Unreleased]\n### Added\n- Item\n- Extra item\n\n## [1.0.0] - 2024-01-01\n### Added\n- First\n\n## [0.0.0] - Created";
            byte[] bytes = Encoding.UTF8.GetBytes(UPDATED_CHANGE_LOG);
            await File.WriteAllBytesAsync(changeLogPath, bytes, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Add item and remove trailing newline", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(result, userMessage: "Expected true when unreleased section modified and trailing newline removed");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenEditImmediatelyBeforeReleaseHeader()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Modify only the blank line immediately preceding the "## [1.0.0]" release header (line 8)
            const string UPDATED_CHANGE_LOG = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item
                <!-- note -->
                ## [1.0.0] - 2024-01-01
                ### Added
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(changeLogPath, UPDATED_CHANGE_LOG, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify line immediately before release header", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(result, userMessage: "Expected true when the edit ends exactly one line above the release header");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenReleaseHeaderLineModified()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Modify the release header line (line 8) itself
            const string UPDATED_CHANGE_LOG = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item

                ## [1.0.0] - 2024-01-02
                ### Added
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(changeLogPath, UPDATED_CHANGE_LOG, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify release header line", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when the edit touches the release header line itself");
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenReleaseHeaderModifiedAfterLoneCarriageReturn()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // The lone "\r" splits a line for the parser but not for git, so the release heading is git line 5 but
        // parser line 7; the edit must be measured against git's numbering
        const string INITIAL_CHANGE_LOG =
            "# Changelog\r\r## [Unreleased]\n### Added\n- Item\n\n## [1.0.0] - 2024-01-01\n### Added\n- First\n\n## [0.0.0] - Project created\n";
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                Encoding.UTF8.GetBytes(INITIAL_CHANGE_LOG),
                cancellationToken
            );

        using (repo)
        {
            string updatedChangeLog = INITIAL_CHANGE_LOG.Replace(
                oldValue: "## [1.0.0] - 2024-01-01",
                newValue: "## [1.0.0] - 2024-01-02",
                comparisonType: StringComparison.Ordinal
            );

            await File.WriteAllBytesAsync(changeLogPath, Encoding.UTF8.GetBytes(updatedChangeLog), cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify release header after a lone carriage return", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(
            result,
            userMessage: "Expected false when the release header line is edited in a changelog with a lone carriage return before it"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenLineDeletedImmediatelyAfterReleaseHeader()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            // Delete the "### Added" line immediately after the release header (pure-deletion hunk, L == 0),
            // whose preceding line in the new file is the release header itself
            const string UPDATED_CHANGE_LOG = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item

                ## [1.0.0] - 2024-01-01
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(changeLogPath, UPDATED_CHANGE_LOG, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Delete line immediately after release header", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(
            result,
            userMessage: "Expected false when a pure-deletion hunk (L == 0) whose insertion point is the release header line is treated as touching the released section"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenOriginMainCutsReleaseAfterBranchPoint()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            await DivergeBranchAndOriginMainAsync(
                repo: repo,
                changeLogPath: changeLogPath,
                originBranchName: originBranchName,
                cancellationToken: cancellationToken
            );
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(
            result,
            userMessage: "Expected true: the branch only changed Unreleased, even though origin/main cut a release after the branch point"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenBranchModifiesReleasedSectionAfterOriginAdvances()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            await DivergeBranchWithReleasedSectionEditAndOriginMainAsync(
                repo: repo,
                changeLogPath: changeLogPath,
                originBranchName: originBranchName,
                cancellationToken: cancellationToken
            );
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(
            result,
            userMessage: "Expected false: the branch modified the released section, even though origin/main also advanced"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionThrowsWhenNoCommonAncestorExists()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        byte[] changeLogBytes = Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES);
        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                this.TempFolder,
                changeLogBytes,
                cancellationToken
            );

        using (repo)
        {
            PointOriginBranchAtUnrelatedHistory(repo: repo, originBranchName: originBranchName);
        }

        await Assert.ThrowsAsync<MergeBaseNotFoundException>(async () =>
        {
            await this._checker.ChangeLogModifiedInReleaseSectionAsync(
                changeLogFileName: changeLogPath,
                originBranchName: originBranchName,
                language: this._language,
                cancellationToken: cancellationToken
            );
        });
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsFalseWhenChangeLogAddedSinceOriginBranch()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        Directory.CreateDirectory(this.TempFolder);
        string readmePath = Path.Combine(this.TempFolder, "README.md");
        await File.WriteAllTextAsync(readmePath, "# Readme", FixtureEncoding, cancellationToken);

        string changeLogPath = Path.Combine(this.TempFolder, "CHANGELOG.md");

        using (Repository repo = new(Repository.Init(this.TempFolder)))
        {
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());

            Commands.Stage(repo, readmePath);
            Commit initialCommit = repo.Commit("Initial commit without a changelog", author, author);
            repo.Branches.Add("origin/main", initialCommit);

            // The whole file is new on this branch, so the diff covers the released section too
            await File.WriteAllTextAsync(changeLogPath, CHANGE_LOG_WITH_RELEASES, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            repo.Commit("Add changelog", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: "origin/main",
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(
            result,
            userMessage: "Expected false when the changelog, including a released section, was added since the origin branch"
        );
    }

    [Fact]
    public async Task ChangeLogModifiedInReleaseSectionReturnsTrueWhenChangeLogInSubFolderOnlyUnreleasedChanged()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        string docsFolder = Path.Combine(this.TempFolder, "docs");
        Directory.CreateDirectory(docsFolder);
        string changeLogPath = Path.Combine(docsFolder, "CHANGELOG.md");
        await File.WriteAllTextAsync(changeLogPath, CHANGE_LOG_WITH_RELEASES, FixtureEncoding, cancellationToken);

        using (Repository repo = new(Repository.Init(this.TempFolder)))
        {
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());

            Commands.Stage(repo, changeLogPath);
            Commit initialCommit = repo.Commit("Initial commit", author, author);
            repo.Branches.Add("origin/main", initialCommit);

            const string UPDATED_CHANGE_LOG = """
                # Changelog
                All notable changes to this project will be documented in this file.

                ## [Unreleased]
                ### Added
                - Some unreleased item
                - Another unreleased item

                ## [1.0.0] - 2024-01-01
                ### Added
                - First release item

                ## [0.0.0] - Project created
                """;

            await File.WriteAllTextAsync(changeLogPath, UPDATED_CHANGE_LOG, FixtureEncoding, cancellationToken);
            Commands.Stage(repo, changeLogPath);
            repo.Commit("Add unreleased item", author, author);
        }

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: changeLogPath,
            originBranchName: "origin/main",
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.True(
            result,
            userMessage: "Expected true when only the unreleased section of a changelog in a sub folder was changed"
        );
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReleaseSectionEditIsInvalidWhetherTheRepositoryIsReachedDirectlyOrThroughALinkAsync(
        bool throughLink,
        bool relativeLinkTarget
    )
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string repositoryFolder = Path.Combine(this.TempFolder, "repository");

        (string changeLogPath, string originBranchName) = await CreateRepoWithReleaseSectionEditAsync(
            repositoryFolder: repositoryFolder,
            cancellationToken: cancellationToken
        );

        string checkedPath = throughLink
            ? Path.Combine(
                this.LinkToRepository(repositoryFolder: repositoryFolder, relativeLinkTarget: relativeLinkTarget),
                "CHANGELOG.md"
            )
            : changeLogPath;

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: checkedPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when the release section was modified: " + checkedPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParentFolderIsAppliedAfterFollowingALinkAsync(bool throughLink)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string repositoryFolder = Path.Combine(this.TempFolder, "repository");

        (_, string originBranchName) = await CreateRepoWithReleaseSectionEditAsync(
            repositoryFolder: repositoryFolder,
            cancellationToken: cancellationToken
        );

        // elsewhere/link/../CHANGELOG.md reads as elsewhere/CHANGELOG.md, which does not exist, but the OS follows
        // the link into repository/docs first, so the ".." lands on the repository's changelog
        string docs = Path.Combine(repositoryFolder, "docs");
        Directory.CreateDirectory(docs);
        string folder = throughLink ? this.LinkFromElsewhere(docs) : docs;
        string checkedPath = Path.Combine(folder, "..", "CHANGELOG.md");

        bool result = await this._checker.ChangeLogModifiedInReleaseSectionAsync(
            changeLogFileName: checkedPath,
            originBranchName: originBranchName,
            language: this._language,
            cancellationToken: cancellationToken
        );

        Assert.False(result, userMessage: "Expected false when the release section was modified: " + checkedPath);
    }

    [Fact]
    public async Task ChangeLogOutsideTheRepositoryWorkingFolderIsRejectedAsync()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string repositoryFolder = Path.Combine(this.TempFolder, "repository");
        string elsewhere = Path.Combine(this.TempFolder, "elsewhere");
        Directory.CreateDirectory(elsewhere);

        (string changeLogPath, string originBranchName) = await CreateRepoWithReleaseSectionEditAsync(
            repositoryFolder: repositoryFolder,
            cancellationToken: cancellationToken
        );

        // The working folder git reports no longer holds the changelog the check was given
        using (Repository repo = new(repositoryFolder))
        {
            repo.Config.Set("core.worktree", elsewhere);
        }

        InvalidChangeLogException exception = await Assert.ThrowsAsync<InvalidChangeLogException>(async () =>
        {
            await this._checker.ChangeLogModifiedInReleaseSectionAsync(
                changeLogFileName: changeLogPath,
                originBranchName: originBranchName,
                language: this._language,
                cancellationToken: cancellationToken
            );
        });

        Assert.StartsWith(
            expectedStartString: "Changelog \"" + changeLogPath + "\" is not inside the repository working folder \"",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    private string LinkToRepository(string repositoryFolder, bool relativeLinkTarget)
    {
        string link = Path.Combine(this.TempFolder, "linked");
        Directory.CreateSymbolicLink(
            path: link,
            pathToTarget: relativeLinkTarget ? Path.GetFileName(repositoryFolder) : repositoryFolder
        );

        return link;
    }

    private string LinkFromElsewhere(string target)
    {
        string elsewhere = Path.Combine(this.TempFolder, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        string link = Path.Combine(elsewhere, "link");
        Directory.CreateSymbolicLink(path: link, pathToTarget: target);

        return link;
    }

    private static async Task<(string ChangeLogPath, string OriginBranchName)> CreateRepoWithReleaseSectionEditAsync(
        string repositoryFolder,
        CancellationToken cancellationToken
    )
    {
        // Both versions use "\n" endings whatever the checkout's, so only the sneaked-in line differs
        string released = CHANGE_LOG_WITH_RELEASES.ReplaceLineEndings("\n");
        string edited = released.Replace(
            oldValue: "- First release item\n",
            newValue: "- First release item\n- Sneaked in item\n",
            comparisonType: StringComparison.Ordinal
        );

        (string changeLogPath, string originBranchName, Repository repo) =
            await GitRepositoryHelpers.CreateRepoWithOriginBranchAsync(
                repositoryFolder,
                Encoding.UTF8.GetBytes(released),
                cancellationToken
            );

        using (repo)
        {
            await File.WriteAllBytesAsync(changeLogPath, Encoding.UTF8.GetBytes(edited), cancellationToken);
            Commands.Stage(repo, changeLogPath);
            Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
            repo.Commit("Modify release section", author, author);
        }

        return (changeLogPath, originBranchName);
    }

    private static void PointOriginBranchAtUnrelatedHistory(Repository repo, string originBranchName)
    {
        Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
        Blob blob = repo.ObjectDatabase.CreateBlob(new MemoryStream(Encoding.UTF8.GetBytes(CHANGE_LOG_WITH_RELEASES)));
        TreeDefinition treeDefinition = new TreeDefinition().Add("CHANGELOG.md", blob, Mode.NonExecutableFile);
        Tree orphanTree = repo.ObjectDatabase.CreateTree(treeDefinition);
        Commit orphanCommit = repo.ObjectDatabase.CreateCommit(
            author: author,
            committer: author,
            message: "Unrelated orphan history",
            tree: orphanTree,
            parents: [],
            prettifyMessage: false
        );

        Branch originBranch = repo.Branches[originBranchName];
        repo.Refs.UpdateTarget(originBranch.Reference, orphanCommit.Id);
    }

    private static ValueTask DivergeBranchAndOriginMainAsync(
        Repository repo,
        string changeLogPath,
        string originBranchName,
        in CancellationToken cancellationToken
    )
    {
        // The PR's own change: an item added to Unreleased only
        const string PR_CHANGE_LOG = """
            # Changelog
            All notable changes to this project will be documented in this file.

            ## [Unreleased]
            ### Added
            - Some unreleased item
            - PR's new item

            ## [1.0.0] - 2024-01-01
            ### Added
            - First release item

            ## [0.0.0] - Project created
            """;

        return DivergeBranchAndOriginMainCoreAsync(
            repo: repo,
            changeLogPath: changeLogPath,
            originBranchName: originBranchName,
            featureBranchChangeLog: PR_CHANGE_LOG,
            featureBranchCommitMessage: "Add unreleased item on feature branch",
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask DivergeBranchWithReleasedSectionEditAndOriginMainAsync(
        Repository repo,
        string changeLogPath,
        string originBranchName,
        in CancellationToken cancellationToken
    )
    {
        // The PR's own change: a real violation, an item sneaked into the already-released section
        const string PR_CHANGE_LOG_RELEASE_MODIFIED = """
            # Changelog
            All notable changes to this project will be documented in this file.

            ## [Unreleased]
            ### Added
            - Some unreleased item

            ## [1.0.0] - 2024-01-01
            ### Added
            - First release item
            - Sneaked in item

            ## [0.0.0] - Project created
            """;

        return DivergeBranchAndOriginMainCoreAsync(
            repo: repo,
            changeLogPath: changeLogPath,
            originBranchName: originBranchName,
            featureBranchChangeLog: PR_CHANGE_LOG_RELEASE_MODIFIED,
            featureBranchCommitMessage: "Sneak change into released section on feature branch",
            cancellationToken: cancellationToken
        );
    }

    private static async ValueTask DivergeBranchAndOriginMainCoreAsync(
        Repository repo,
        string changeLogPath,
        string originBranchName,
        string featureBranchChangeLog,
        string featureBranchCommitMessage,
        CancellationToken cancellationToken
    )
    {
        string featureBranchName = repo.Head.FriendlyName;
        Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());

        await File.WriteAllTextAsync(changeLogPath, featureBranchChangeLog, FixtureEncoding, cancellationToken);
        Commands.Stage(repo, changeLogPath);
        repo.Commit(featureBranchCommitMessage, author, author);

        // origin/main advances independently, cutting a release from what was
        // Unreleased at the point this branch diverged
        Branch originBranch = repo.Branches[originBranchName];
        Commands.Checkout(repo, originBranch);

        const string MAIN_RELEASE_CUT_CHANGE_LOG = """
            # Changelog
            All notable changes to this project will be documented in this file.

            ## [Unreleased]

            ## [1.1.0] - 2024-02-01
            ### Added
            - Some unreleased item

            ## [1.0.0] - 2024-01-01
            ### Added
            - First release item

            ## [0.0.0] - Project created
            """;
        await File.WriteAllTextAsync(changeLogPath, MAIN_RELEASE_CUT_CHANGE_LOG, FixtureEncoding, cancellationToken);
        Commands.Stage(repo, changeLogPath);
        repo.Commit("Cut release 1.1.0 on main", author, author);

        // this branch never rebased onto main's release cut
        Commands.Checkout(repo, featureBranchName);
    }

    private static async Task<(string ChangeLogPath, string BranchName)> CreateRepoWithChangeLogAsync(
        string tempDir,
        string changeLogContent,
        CancellationToken cancellationToken
    )
    {
        Directory.CreateDirectory(tempDir);
        string changeLogPath = Path.Combine(tempDir, "CHANGELOG.md");
        await File.WriteAllTextAsync(changeLogPath, changeLogContent, FixtureEncoding, cancellationToken);

        string repoPath = Repository.Init(tempDir);

        using Repository repo = new(repoPath);
        repo.Config.Set("user.name", "Test User");
        repo.Config.Set("user.email", "test@example.com");

        Commands.Stage(repo, changeLogPath);
        Signature author = new("Test User", "test@example.com", MockDateTimeSources.Past.GetUtcNow());
        repo.Commit("Initial commit", author, author);

        string branchName = repo.Head.FriendlyName;
        return (changeLogPath, branchName);
    }
}
