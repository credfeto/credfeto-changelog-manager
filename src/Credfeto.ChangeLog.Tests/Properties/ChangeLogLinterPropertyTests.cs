using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogLinterPropertyTests : LoggingFolderCleanupTestBase, IDisposable
{
    private const long ITERATIONS = 500;

    private readonly ITestOutputHelper _output;
    private readonly ServiceProvider _serviceProvider;

    public ChangeLogLinterPropertyTests(ITestOutputHelper output)
        : base(output)
    {
        this._output = output;
        ServiceCollection services = new();
        services.AddChangeLog();
        this._serviceProvider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        this._serviceProvider.Dispose();
    }

    [Fact]
    public async Task LintNeverThrowsAnUnexpectedExceptionOrHangsForAnyInputAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();
        IChangeLogLinter linter = this._serviceProvider.GetRequiredService<IChangeLogLinter>();

        await ChangeLogGenerators.ArbitraryText.SampleAsync(
            assert: async text =>
            {
                string changeLogFileName = Path.Combine(this.TempFolder, $"{Guid.NewGuid():N}.md");
                await File.WriteAllTextAsync(
                    path: changeLogFileName,
                    contents: text,
                    encoding: Encoding.UTF8,
                    cancellationToken: cancellationTokenSource.Token
                );

                Exception? exception = await Record.ExceptionAsync(() =>
                    PropertyChecks.RunWithTimeoutAsync(
                        action: async () =>
                            await linter.LintAsync(
                                changeLogFileName: changeLogFileName,
                                language: ChangeLogTestHelper.EnglishLanguage,
                                cancellationToken: cancellationTokenSource.Token
                            ),
                        cancellationToken: cancellationTokenSource.Token
                    )
                );

                Assert.True(
                    condition: PropertyChecks.IsExpectedOutcome(exception),
                    userMessage: PropertyChecks.Describe(exception)
                );
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }
}
