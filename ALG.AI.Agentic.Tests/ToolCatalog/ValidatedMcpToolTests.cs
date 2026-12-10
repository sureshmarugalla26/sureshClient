using System.Text.Json;
using MCPClient.API.Models;
using MCPClient.API.Services.Validation;
using Microsoft.Extensions.AI;

namespace ALG.AI.Agentic.Tests.ToolCatalog;

/// <summary>Spec 0003 AC6: <see cref="ValidatedMcpTool"/> over any <see cref="AIFunction"/>, with the invalidation callback.</summary>
public sealed class ValidatedMcpToolTests
{
    private int _failures;
    private int _innerCalls;

    [Fact]
    public async Task InvokeAsync_ShouldCallbackOnceAndRethrowSameInstance_WhenInnerThrows()
    {
        // Arrange
        var failure = new InvalidOperationException("tool failed");
        var tool = Wrap(AIFunctionFactory.Create(() => Throw(failure), "Fails"));

        // Act
        var thrown = await Record.ExceptionAsync(() => tool.InvokeAsync(new AIFunctionArguments()).AsTask());

        // Assert
        Assert.Same(failure, thrown);
        Assert.Equal(1, _failures);
    }

    [Fact]
    public async Task InvokeAsync_ShouldRethrowWithoutCallback_WhenInnerIsCancelled()
    {
        // Arrange
        var cancelled = new OperationCanceledException("cancelled");
        var tool = Wrap(AIFunctionFactory.Create(() => Throw(cancelled), "Cancels"));

        // Act
        var thrown = await Record.ExceptionAsync(() => tool.InvokeAsync(new AIFunctionArguments()).AsTask());

        // Assert
        Assert.Same(cancelled, thrown);
        Assert.Equal(0, _failures);
    }

    [Fact]
    public async Task InvokeAsync_ShouldReturnInnerResultWithoutCallback_WhenInnerSucceeds()
    {
        // Arrange
        var inner = AIFunctionFactory.Create(() => "ok", "Succeeds");
        var tool = Wrap(inner);

        // Act
        var result = await tool.InvokeAsync(new AIFunctionArguments());
        var direct = await inner.InvokeAsync(new AIFunctionArguments());

        // Assert
        Assert.Equal(Render(direct), Render(result));
        Assert.Equal("\"ok\"", Render(result));
        Assert.Equal(0, _failures);
    }

    [Fact]
    public async Task InvokeAsync_ShouldReturnValidationError_WithoutInvokingInnerOrCallback()
    {
        // Arrange: a required parameter that the call omits.
        var tool = Wrap(AIFunctionFactory.Create(
            (string hotelCode) =>
            {
                _innerCalls++;
                return hotelCode;
            },
            "NeedsHotelCode"));

        // Act
        var result = await tool.InvokeAsync(new AIFunctionArguments());

        // Assert
        var message = Assert.IsType<string>(result);
        Assert.Contains("hotelCode", message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, _innerCalls);
        Assert.Equal(0, _failures);
        Assert.DoesNotContain("\"required\"", tool.JsonSchema.GetRawText(), StringComparison.Ordinal);
    }

    private ValidatedMcpTool Wrap(AIFunction inner) => new(
        inner,
        new McpToolValidator(new TestLogger<McpToolValidator>()),
        new TestLogger<ValidatedMcpTool>(),
        () => _failures++);

    private static string Throw(Exception exception) => throw exception;

    private static string Render(object? value) => value switch
    {
        JsonElement element => element.GetRawText(),
        null => "null",
        _ => JsonSerializer.Serialize(value)
    };
}
