using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogUpdaterPropertyTests : LoggingFolderCleanupTestBase, IDisposable
{
    private const long ITERATIONS = 200;

    private readonly ITestOutputHelper _output;
    private readonly ServiceProvider _serviceProvider;
    private readonly IChangeLogUpdater _updater;

    public ChangeLogUpdaterPropertyTests(ITestOutputHelper output)
        : base(output)
    {
        this._output = output;
        ServiceCollection services = new();
        services.AddChangeLog();
        this._serviceProvider = services.BuildServiceProvider();
        this._updater = this._serviceProvider.GetRequiredService<IChangeLogUpdater>();
    }

    public void Dispose()
    {
        this._serviceProvider.Dispose();
    }

    [Fact]
    public async Task AddingThenRemovingAnEntryRestoresTheOriginalFileAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        // Model entries are lower case, so a capitalised message can never collide with, or prefix, one of them
        Gen<(CanonicalChangeLog Model, string Text, int SectionKey, string Message)> cases = Gen.Select(
            ChangeLogGenerators.CanonicalWithConsistentLineEndings,
            Gen.Int[0, 1000],
            Gen.String[Gen.Char.AlphaNumeric, 0, 20],
            (sample, sectionKey, suffix) => (sample.Model, sample.Text, sectionKey, "Zebra" + suffix)
        );

        await cases.SampleAsync(
            assert: async sample =>
            {
                string sectionName = sample.Model.Unreleased[sample.SectionKey % sample.Model.Unreleased.Length].Name;
                string changeLogFileName = await PropertyChecks.WriteChangeLogAsync(
                    folder: this.TempFolder,
                    text: sample.Text,
                    cancellationToken: cancellationTokenSource.Token
                );

                await this._updater.AddEntryAsync(
                    changeLogFileName: changeLogFileName,
                    language: ChangeLogTestHelper.EnglishLanguage,
                    type: sectionName,
                    message: sample.Message,
                    cancellationToken: cancellationTokenSource.Token
                );

                await AssertUnreleasedSectionContainsEntryAsync(
                    changeLogFileName: changeLogFileName,
                    sectionName: sectionName,
                    message: sample.Message,
                    cancellationToken: cancellationTokenSource.Token
                );

                await this._updater.RemoveEntryAsync(
                    changeLogFileName: changeLogFileName,
                    language: ChangeLogTestHelper.EnglishLanguage,
                    type: sectionName,
                    message: sample.Message,
                    cancellationToken: cancellationTokenSource.Token
                );

                string restored = await PropertyChecks.ReadChangeLogAsync(
                    changeLogFileName: changeLogFileName,
                    cancellationToken: cancellationTokenSource.Token
                );
                Assert.Equal(expected: sample.Text, actual: restored);
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }

    [Fact]
    public async Task EnsuringUnreleasedSectionsTwiceGivesTheSameFileAsEnsuringThemOnceAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        Gen<string> texts = Gen.OneOf<string>(
            ChangeLogGenerators.CanonicalWithConsistentLineEndings.Select(sample => sample.Text),
            ChangeLogGenerators.CanonicalWithMixedLineEndings.Select(sample => sample.Text),
            ChangeLogGenerators.ShapedText
        );

        int checkedCases = 0;
        int checkedCasesWithReleases = 0;

        await texts.SampleAsync(
            assert: async text =>
            {
                (bool wasChecked, bool hadReleases) = await this.CheckEnsuringIsIdempotentAsync(
                    text: text,
                    cancellationToken: cancellationTokenSource.Token
                );

                if (wasChecked)
                {
                    Interlocked.Increment(ref checkedCases);
                }

                if (hadReleases)
                {
                    Interlocked.Increment(ref checkedCasesWithReleases);
                }
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );

        // Guards against the skips below silently turning the property into one that checks nothing
        Assert.True(
            checkedCases > ITERATIONS / 10 && checkedCasesWithReleases > ITERATIONS / 10,
            userMessage: $"Only {checkedCases} cases checked, {checkedCasesWithReleases} with releases"
        );
    }

    private async ValueTask<(bool Checked, bool HadReleases)> CheckEnsuringIsIdempotentAsync(
        string text,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument? original = await TryParseAsync(text);

        if (original is null)
        {
            return (Checked: false, HadReleases: false);
        }

        string changeLogFileName = await PropertyChecks.WriteChangeLogAsync(
            folder: this.TempFolder,
            text: text,
            cancellationToken: cancellationToken
        );

        string? once = await this.TryEnsureUnreleasedSectionsAsync(
            changeLogFileName: changeLogFileName,
            cancellationToken: cancellationToken
        );

        if (once is null)
        {
            return (Checked: false, HadReleases: false);
        }

        string? twice = await this.TryEnsureUnreleasedSectionsAsync(
            changeLogFileName: changeLogFileName,
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: once, actual: twice);
        Assert.NotNull(twice);

        ChangeLogDocument ensured = await ChangeLogTestHelper.ParseAsync(content: twice);
        Assert.NotNull(ensured.Unreleased);
        Assert.Equal(
            expected: ChangeLogTestHelper.EnglishLanguage.SectionOrder,
            actual: ensured
                .Unreleased.Sections.Take(ChangeLogTestHelper.EnglishLanguage.SectionOrder.Length)
                .Select(section => section.Name),
            comparer: StringComparer.Ordinal
        );

        return (Checked: true, HadReleases: !original.Releases.IsEmpty);
    }

    // Input the library rejects with one of its own exceptions has nothing to check.
    private static ValueTask<ChangeLogDocument?> TryParseAsync(string text)
    {
        return PropertyChecks.TryAsync(() => ChangeLogTestHelper.ParseAsync(content: text));
    }

    // Input the library rejects with one of its own exceptions has no sections to ensure.
    private ValueTask<string?> TryEnsureUnreleasedSectionsAsync(
        string changeLogFileName,
        CancellationToken cancellationToken
    )
    {
        return PropertyChecks.TryAsync(async () =>
        {
            await this._updater.EnsureUnreleasedSectionsAsync(
                changeLogFileName: changeLogFileName,
                language: ChangeLogTestHelper.EnglishLanguage,
                cancellationToken: cancellationToken
            );

            return await PropertyChecks.ReadChangeLogAsync(
                changeLogFileName: changeLogFileName,
                cancellationToken: cancellationToken
            );
        });
    }

    private static async ValueTask AssertUnreleasedSectionContainsEntryAsync(
        string changeLogFileName,
        string sectionName,
        string message,
        CancellationToken cancellationToken
    )
    {
        string text = await PropertyChecks.ReadChangeLogAsync(
            changeLogFileName: changeLogFileName,
            cancellationToken: cancellationToken
        );
        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(content: text);
        Assert.NotNull(document.Unreleased);
        Assert.Contains(
            expected: "- " + message,
            collection: document
                .Unreleased.Sections.Single(section => StringComparer.Ordinal.Equals(x: section.Name, y: sectionName))
                .Entries,
            comparer: StringComparer.Ordinal
        );
    }
}
