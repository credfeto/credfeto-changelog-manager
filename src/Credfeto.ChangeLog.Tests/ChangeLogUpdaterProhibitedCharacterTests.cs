using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Constants;
using Credfeto.ChangeLog.Exceptions;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Services;
using Credfeto.ChangeLog.Tests.TestHelpers;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests;

public sealed class ChangeLogUpdaterProhibitedCharacterTests : LoggingFolderCleanupTestBase
{
    private const string MESSAGE_WITH_EM_DASH = "Fixed \u2014 thing";

    private static readonly ChangeLogLanguage Language = new ChangeLogLanguageFactory().Get(
        ChangeLogLanguageFactory.English
    );

    public ChangeLogUpdaterProhibitedCharacterTests(ITestOutputHelper output)
        : base(output) { }

    private string ChangeLogPath => Path.Combine(path1: this.TempFolder, path2: "CHANGELOG.md");

    [Theory]
    [InlineData("Fixed \u2014 thing", "U+2014 EM DASH at column 7 (replace it with '-')")]
    [InlineData("It’s fixed", "U+2019 RIGHT SINGLE QUOTATION MARK at column 3 (replace it with ''')")]
    [InlineData("Fixed thing", "U+00A0 NO-BREAK SPACE at column 6 (replace it with ' ')")]
    [InlineData("Fixed​thing", "U+200B ZERO WIDTH SPACE at column 6 (remove it)")]
    [InlineData("Fixed‮thing", "U+202E RIGHT-TO-LEFT OVERRIDE at column 6 (remove it)")]
    [InlineData("Fixed\u0007thing", "U+0007 CONTROL CHARACTER at column 6 (remove it)")]
    public static async Task AddEntryWithAProhibitedCharacterIsRejectedAsync(string message, string description)
    {
        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(TemplateFile.Build(Language), Language);

        ChangeLogEntryProhibitedCharacterException exception =
            Assert.Throws<ChangeLogEntryProhibitedCharacterException>(() =>
                ChangeLogUpdater.AddEntry(document: document, type: "Added", message: message)
            );

        Assert.Contains(
            expectedSubstring: description,
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "plain ASCII",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task EveryProhibitedCharacterIsNamedAsync()
    {
        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(TemplateFile.Build(Language), Language);

        ChangeLogEntryProhibitedCharacterException exception =
            Assert.Throws<ChangeLogEntryProhibitedCharacterException>(() =>
                ChangeLogUpdater.AddEntry(document: document, type: "Added", message: "“a”")
            );

        Assert.Contains(
            expectedSubstring: "U+201C LEFT DOUBLE QUOTATION MARK at column 1 (replace it with '\"'), U+201D RIGHT DOUBLE QUOTATION MARK at column 3 (replace it with '\"')",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task AddEntryWithATabIsAddedAsync()
    {
        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(TemplateFile.Build(Language), Language);

        ChangeLogDocument updated = ChangeLogUpdater.AddEntry(document: document, type: "Added", message: "a\tb");

        Assert.NotSame(expected: document, actual: updated);
    }

    [Fact]
    public async Task AddEntryAsyncWithAProhibitedCharacterLeavesTheFileUnchangedAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddChangeLog().BuildServiceProvider();
        IChangeLogUpdater updater = services.GetRequiredService<IChangeLogUpdater>();
        await updater.CreateEmptyAsync(
            changeLogFileName: this.ChangeLogPath,
            language: Language,
            cancellationToken: this.CancellationToken()
        );
        string before = await File.ReadAllTextAsync(
            path: this.ChangeLogPath,
            cancellationToken: this.CancellationToken()
        );

        await Assert.ThrowsAsync<ChangeLogEntryProhibitedCharacterException>(() =>
            this.AddEntryWithEmDashAsync(updater)
        );

        string after = await File.ReadAllTextAsync(
            path: this.ChangeLogPath,
            cancellationToken: this.CancellationToken()
        );
        Assert.Equal(expected: before, actual: after);
    }

    [Fact]
    public async Task AddEntryAsyncWithAProhibitedCharacterDoesNotCreateAMissingFileAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddChangeLog().BuildServiceProvider();
        IChangeLogUpdater updater = services.GetRequiredService<IChangeLogUpdater>();

        await Assert.ThrowsAsync<ChangeLogEntryProhibitedCharacterException>(() =>
            this.AddEntryWithEmDashAsync(updater)
        );

        Assert.False(
            condition: File.Exists(this.ChangeLogPath),
            userMessage: "A rejected entry must not create the file"
        );
    }

    [Fact]
    public async Task ByteOrderMarkAtTheStartOfTheFileIsAllowedAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddChangeLog().BuildServiceProvider();
        IChangeLogUpdater updater = services.GetRequiredService<IChangeLogUpdater>();
        IChangeLogLinter linter = services.GetRequiredService<IChangeLogLinter>();
        await this.WriteWithByteOrderMarkAsync(TemplateFile.Build(Language));

        await updater.AddEntryAsync(
            changeLogFileName: this.ChangeLogPath,
            language: Language,
            type: "Added",
            message: "Plain entry",
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(
            await linter.LintAsync(
                changeLogFileName: this.ChangeLogPath,
                language: Language,
                cancellationToken: this.CancellationToken()
            )
        );
    }

    [Fact]
    public async Task ByteOrderMarkInsideAnEntryFailsLintAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddChangeLog().BuildServiceProvider();
        IChangeLogLinter linter = services.GetRequiredService<IChangeLogLinter>();
        string changeLog = TemplateFile
            .Build(Language)
            .Replace(
                oldValue: "### Added",
                newValue: "### Added\n- Plain﻿entry",
                comparisonType: StringComparison.Ordinal
            );
        await this.WriteWithByteOrderMarkAsync(changeLog);

        LintError error = Assert.Single(
            await linter.LintAsync(
                changeLogFileName: this.ChangeLogPath,
                language: Language,
                cancellationToken: this.CancellationToken()
            )
        );

        Assert.Contains(
            expectedSubstring: "U+FEFF ZERO WIDTH NO-BREAK SPACE at column 8 (remove it)",
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    private Task WriteWithByteOrderMarkAsync(string content)
    {
        return File.WriteAllTextAsync(
            path: this.ChangeLogPath,
            contents: content,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            cancellationToken: this.CancellationToken()
        );
    }

    private Task AddEntryWithEmDashAsync(IChangeLogUpdater updater)
    {
        return updater.AddEntryAsync(
            changeLogFileName: this.ChangeLogPath,
            language: Language,
            type: "Added",
            message: MESSAGE_WITH_EM_DASH,
            cancellationToken: this.CancellationToken()
        );
    }
}
