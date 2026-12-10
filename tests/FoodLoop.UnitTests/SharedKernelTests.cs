using FoodLoop.SharedKernel;

namespace FoodLoop.UnitTests;

public sealed class SharedKernelTests
{
    [Fact]
    public void ResultSuccess_ShouldExposeValueAndNoError()
    {
        var result = Result.Success(42);

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Equal(Error.None, result.Error);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void ResultFailure_ShouldThrowWhenAccessingValue()
    {
        var error = new Error("Test.Failure", "Expected failure.");
        var result = Result.Failure<int>(error);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsFailure);
        Assert.Equal(error, result.Error);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }
}
