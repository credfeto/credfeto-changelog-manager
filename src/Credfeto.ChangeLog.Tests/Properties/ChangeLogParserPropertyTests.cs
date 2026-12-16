using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogParserPropertyTests : TestBase, IDisposable
{
    private const long ITERATIONS = 1000;

    private readonly ITestOutputHelper _output;
    private readonly ServiceProvider _serviceProvider;

    public ChangeLogParserPropertyTests(ITestOutputHelper output)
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
    public async Task ParseNeverThrowsAnUnexpectedExceptionOrHangsForAnyInputAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();
        IChangeLogParser parser = this._serviceProvider.GetRequiredService<IChangeLogParser>();

        await ChangeLogGenerators.ArbitraryText.SampleAsync(
            assert: async text =>
            {
                Exception? exception = await Record.ExceptionAsync(() =>
                    PropertyChecks.RunWithTimeoutAsync(
                        action: async () =>
                            await parser.ParseAsync(
                                content: text,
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
