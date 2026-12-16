using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogReleaseNotesPropertyTests : LoggingFolderCleanupTestBase, IDisposable
{
    private const long ITERATIONS = 200;

    private readonly ITestOutputHelper _output;
    private readonly IChangeLogReader _reader;
    private readonly ServiceProvider _serviceProvider;

    public ChangeLogReleaseNotesPropertyTests(ITestOutputHelper output)
        : base(output)
    {
        this._output = output;
        ServiceCollection services = new();
        services.AddChangeLog();
        this._serviceProvider = services.BuildServiceProvider();
        this._reader = this._serviceProvider.GetRequiredService<IChangeLogReader>();
    }

    public void Dispose()
    {
        this._serviceProvider.Dispose();
    }

    [Fact]
    public async Task ExtractingAnExistingReleaseReturnsExactlyThatReleasesEntriesAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        await ChangeLogGenerators
            .CanonicalWithMixedLineEndings.Where(sample => !sample.Model.Releases.IsEmpty)
            .SampleAsync(
                assert: async sample =>
                {
                    string changeLogFileName = await PropertyChecks.WriteChangeLogAsync(
                        folder: this.TempFolder,
                        text: sample.Text,
                        cancellationToken: cancellationTokenSource.Token
                    );

                    foreach (CanonicalRelease release in sample.Model.Releases)
                    {
                        string notes = await this._reader.ExtractReleaseNotesFromFileAsync(
                            changeLogFileName: changeLogFileName,
                            version: release.Version,
                            language: ChangeLogTestHelper.EnglishLanguage,
                            cancellationToken: cancellationTokenSource.Token
                        );

                        Assert.Equal(expected: CanonicalChangeLogRenderer.ExpectedReleaseNotes(release), actual: notes);
                    }
                },
                writeLine: this._output.WriteLine,
                iter: ITERATIONS
            );
    }
}
